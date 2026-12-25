using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        internal SignatureHeldModel HeldAppearance;
    }

    // Cache the live components rather than copying geometry. The animation and
    // material drivers keep updating their transforms and per-emitter properties.
    internal sealed class SignatureHeldModel : MonoBehaviour
    {
        public SignatureHeldModel(IntPtr ptr) : base(ptr) { }
        private struct Item
        {
            internal Renderer Renderer;
            internal Material Material;
            internal MeshFilter Geometry;
            internal bool TwoSided;
            internal int Queue, Order, Sub, Index, Phase;
            internal bool SoftStrip, Arc;
        }
        private readonly List<Item> items = new List<Item>();
        private bool dirty = true;
        private void OnTransformChildrenChanged() { dirty = true; }

        private void Rebuild()
        {
            dirty = false;
            items.Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                var materials = r.sharedMaterials;
                for (int j = 0; j < materials.Length; ++j)
                {
                    var m = materials[j];
                    if (!m || !m.shader || !m.shader.name.StartsWith("GFL2Refit/Held",StringComparison.Ordinal)) continue;
                    int phase=m.shader.name=="GFL2Refit/HeldTransparent" || m.shader.name=="GFL2Refit/HeldPremul" ? 2 :
                        m.shader.name=="GFL2Refit/HeldSurface" || m.shader.name=="GFL2Refit/HeldTwoSided" ? 1 : 3;
                    items.Add(new Item {Renderer=r,Material=m,Geometry=phase==1?r.GetComponent<MeshFilter>():null,
                        TwoSided=m.shader.name=="GFL2Refit/HeldTwoSided",Queue=m.renderQueue,Order=r.sortingOrder,Sub=j,Index=items.Count,Phase=phase,
                        SoftStrip=phase==3 && m.GetFloat("_UseGIFlatten")>1.5f, Arc=m.shader.name=="GFL2Refit/HeldWorldArc"});
                }
            }
            items.Sort((a,b) =>
            {
                int cmp = a.Queue.CompareTo(b.Queue);
                if (cmp == 0) cmp = a.Order.CompareTo(b.Order);
                return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
            });
            // In the source's transparent stack the shell separates interior
            // light from exterior glints. Keep the same ordering in the main
            // camera. Only the outer lights need the separate radiance target.
            // Soft cards sample the surface; never bind it for both read/write.
            int lastShell=items.FindLastIndex(item=>item.Phase==2);
            var lease=GetComponent<SignatureVisualLease>();
            bool twin=lastShell>=0 && lease && lease.HasLayeredBody &&
                items.Exists(v=>v.Phase==3 && v.Order>0);
            for (int i=0;i<items.Count;i++)
            {
                var item=items[i];
                if (item.Phase!=3) continue;
                // 38220: the two submissions of each interior light cover the
                // same pixels. Fold their blend into one shading operation.
                if (item.Material.HasProperty("_Tutorial"))
                {
                    bool paired=twin && !item.SoftStrip && !item.Arc &&
                        item.Renderer.GetComponentInParent<SignatureVisualLease>()==lease;
                    item.Material.SetFloat("_Tutorial",paired ? 1 : 0);
                }
                if (i<lastShell && !item.SoftStrip && !item.Arc) item.Phase=2;
                items[i]=item;
            }
        }

        private static readonly int AlphaThreshold=Shader.PropertyToID("_AoeSelectColor");
        // Submit only the opaque geometry for which the character's existing
        // shadow material is a true silhouette. Cutouts use the native item
        // depth pass in the character atlas instead of casting a solid card.
        internal void SubmitOpaqueShadows(Camera camera, Material back, Material both)
        {
            if (dirty) Rebuild();
            foreach (var item in items)
            {
                if (item.Phase!=1 || !item.Geometry || !item.Material || !item.Renderer ||
                    !item.Renderer.enabled || !item.Renderer.gameObject.activeInHierarchy) continue;
                var mesh=item.Geometry.sharedMesh;
                if (!mesh || item.Sub>=mesh.subMeshCount || mesh.GetIndexCount(item.Sub)==0) continue;
                var proxy=item.TwoSided ? both : back;
                if (!proxy) continue;
                if (item.Material.HasProperty(AlphaThreshold) && item.Material.GetVector(AlphaThreshold).w>0f) continue;
                Graphics.DrawMesh(mesh,item.Renderer.localToWorldMatrix,proxy,item.Renderer.gameObject.layer,
                    camera,item.Sub,null,ShadowCastingMode.ShadowsOnly,false,null,LightProbeUsage.Off,null);
            }
        }

        internal void Draw(CommandBuffer buffer, int phase = 0, RenderTexture depthSource = null)
        {
            if (dirty) Rebuild();
            for (int i=0;i<items.Count;++i)
            {
                var v=items[i];
                if (phase != 0 && (phase<0 ? v.Phase!=1 : phase!=v.Phase)) continue;
                if (!v.Renderer || !v.Material || !v.Renderer.enabled || !v.Renderer.gameObject.activeInHierarchy) continue;
                if (phase<0)
                {
                    int pass=phase==-2?2:1;
                    if (v.Material.passCount>pass && Gfl2Cast.Is<MeshRenderer>(v.Renderer))
                        buffer.DrawRenderer(v.Renderer,v.Material,v.Sub,pass);
                    continue;
                }
                if (depthSource && v.SoftStrip && v.Material.GetTexture("_RampMap")!=depthSource)
                    v.Material.SetTexture("_RampMap",depthSource);
                if (depthSource && v.Arc)
                {
                    var arc=v.Material.GetVector("_DissolveTex_ST");
                    if (arc.w!=depthSource.height)
                    {
                        arc.w=depthSource.height;
                        v.Material.SetVector("_DissolveTex_ST",arc);
                    }
                }
                int count=v.Phase==1 ? 1 : v.Material.passCount;
                for (int pass=0;pass<count;++pass)
                    buffer.DrawRenderer(v.Renderer,v.Material,v.Sub,pass);
            }
        }
    }

    // Owned by a single portrait camera frame. The linear target shares the
    // portrait's depth buffer: fingers can occlude the prop, but a later
    // full-body colour composite cannot erase a visible luminous surface.
    internal sealed class SignatureHeldLayer : IDisposable
    {
        private readonly RenderTexture color, surface;
        private readonly RenderTexture[] levels = new RenderTexture[4];
        private readonly Material[] steps = new Material[7];
        private Material final;
        private readonly int samples;
        internal static bool Supported => SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) &&
            SignatureVisual.RefitShader("HeldComposite") && SignatureVisual.RefitShader("HeldSurface") &&
            SignatureVisual.RefitShader("HeldFxLinearAdd") && SignatureVisual.RefitShader("HeldFxLinearAlpha") &&
            SignatureVisual.RefitShader("HeldTransparent") && SignatureVisual.RefitShader("HeldTwoSided") &&
            SignatureVisual.RefitShader("Bloom");

        private static RenderTexture Target(int width,int height,int samples)
        {
            var target=new RenderTexture(width,height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
            {
                name="Refit held appearance", antiAliasing=samples, wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Bilinear, hideFlags=HideFlags.HideAndDontSave
            };
            if (!target.Create()) { Object.Destroy(target); throw new InvalidOperationException("Cannot initialize held preview target"); }
            return target;
        }

        internal bool Matches(int width,int height,int aa) =>
            color && color.IsCreated() && (ReferenceEquals(surface,null) || (surface && surface.IsCreated())) &&
            color.width==width && color.height==height && samples==aa;

        internal SignatureHeldLayer(int width,int height,int aa,bool world = false)
        {
            samples = aa;
            try
            {
                color = Target(width,height,aa);
                if (world) surface = Target(width,height,aa);
                var blur = SignatureVisual.RefitShader("Bloom");
                for (int i=0;i<levels.Length;++i)
                    levels[i]=Target(Mathf.Max(2,width>>(i+1)),Mathf.Max(2,height>>(i+1)),1);
                for (int i=0;i<steps.Length;++i)
                {
                    var m = steps[i] = new Material(blur) { hideFlags=HideFlags.HideAndDontSave };
                    m.SetTexture("_BaseMap", i==0 ? color : levels[i<4 ? i-1 : 7-i]);
                    if (world && i==0) m.SetTexture("_RMOTex",surface);
                    m.SetVector("_BaseColor",new Vector4(.58f,0,world ? 1 : 0,.92f));
                }
                final = new Material(SignatureVisual.RefitShader(world ? "WorldComposite" : "HeldComposite")) { hideFlags=HideFlags.HideAndDontSave };
                SignatureVisual.SetGrade(final);
                final.SetTexture("_BaseMap",color);
                if (world) final.SetTexture("_RMOTex",surface);
                final.SetTexture("_BumpMap",levels[0]);
                final.SetVector("_BaseColor",new Vector4(world ? .46f : .58f,world && QualitySettings.activeColorSpace==ColorSpace.Gamma ? 1 : 0,0,.92f));
            }
            catch { Dispose(); throw; }
        }

        internal void Record(Camera cam,SignatureHeldModel model,CommandBuffer draw,CommandBuffer present, Mesh triangle)
        {
            Begin(cam,draw,color);
            model.Draw(draw);
            Finish(cam,draw,present,triangle);
        }

        internal void RecordGroup(Camera cam,List<SignatureHeldModel> models,CommandBuffer draw,
            CommandBuffer present,Mesh triangle)
        {
            Begin(cam,draw,color);
            for (int phase=1;phase<=3;++phase)
                for (int i=0;i<models.Count;++i) models[i].Draw(draw,phase);
            Finish(cam,draw,present,triangle);
        }

        internal void RecordWorld(Camera cam, List<CommanderView> views, CommandBuffer draw, Mesh triangle)
        {
            // Render solids across all actors, then inner light and shells in
            // source order. The outer effects still share the camera's depth.
            Begin(cam,draw,surface);
            for (int i=0;i<views.Count;++i) views[i].RecordDisplay(draw,1,cam);
            for (int i=0;i<views.Count;++i)
                if (views[i].FirstPerson) views[i].RecordDisplay(draw,-2,cam);
            for (int i=0;i<views.Count;++i) views[i].RecordDisplay(draw,2,cam);
            Begin(cam,draw,color);
            for (int i=0;i<views.Count;++i) views[i].RecordDisplay(draw,3,cam,surface);
            Finish(cam,draw,draw,triangle);
        }

        private static void Begin(Camera cam,CommandBuffer draw,RenderTexture target)
        {
            draw.SetRenderTarget(new RenderTargetIdentifier(target),BuiltinRenderTextureType.CameraTarget);
            draw.SetViewport(cam.pixelRect);
            draw.ClearRenderTarget(false,true,Color.clear);
            draw.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
        }

        private void Finish(Camera cam,CommandBuffer draw,CommandBuffer present,Mesh triangle)
        {
            for (int k=0;k<4;++k)
                draw.Blit(k==0 ? color : levels[k-1],levels[k],steps[k],k==0?0:1);
            for (int k=3;k>0;--k)
                draw.Blit(levels[k],levels[k-1],steps[7-k],2);
            draw.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
            present.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            present.SetViewport(new Rect(0,0,color.width,color.height));
            present.DrawMesh(triangle,Matrix4x4.identity,final,0,0);
            present.SetViewport(cam.pixelRect);
        }

        private static void Release(RenderTexture t) { if (t) { t.Release(); Object.Destroy(t); } }
        public void Dispose()
        {
            Release(color);
            Release(surface);
            foreach (var t in levels) Release(t);
            foreach (var m in steps) if (m) Object.Destroy(m);
            if (final) Object.Destroy(final);
        }
    }
}
