using UnityEngine;
using UnityEngine.Rendering;
using CameraManager = EFT.CameraControl.CameraManager;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        private static readonly int MarkTextureId=Shader.PropertyToID("_MarkTex");
        private static readonly int MarkLightId=Shader.PropertyToID("_MarkLightness");
        private static readonly int PrimaryMapId=Shader.PropertyToID("_BaseMap");
        private static readonly int ImageTintId=Shader.PropertyToID("_BaseColor");
        private static readonly int MarkMapId=Shader.PropertyToID("_RMOTex");
        private static readonly int MarkTintId=Shader.PropertyToID("_FinalTint");

        // The selected host view is authoritative. An auxiliary camera can keep
        // rendering in the background while a completely different view is live.
        private RenderTexture currentImage;
        private Material activeGlass;
        private bool markInSource;
        // Only draw on a real cosmetic window. Use the existing pane shader's
        // basic motif if the artist supplied a housing without a mark.
        private int WindowMotif => movingLease.ViewMotif>0 ? movingLease.ViewMotif : 1;
        private bool etched;

        // The host draws its second camera before rendering the viewmodel. Only
        // suppress local cosmetic source meshes for that one camera. Keep the
        // render target, view selection, character and other actors untouched.
        private readonly System.Collections.Generic.List<Renderer> captureHidden=
            new System.Collections.Generic.List<Renderer>(32);
        private Camera captureCamera;
        private int captureFrame;

        internal void BeforeHostOutput(Camera camera)
        {
            if (captureHidden.Count!=0 && (!captureCamera || Time.frameCount!=captureFrame || camera==captureCamera))
                RestoreHostOutput();
            if (!FirstPerson || Parked || !fitted || !camera || !HasOriginalWindow || !Root || !Root.activeInHierarchy ||
                !CameraManager.Exist || captureCamera) return;
            var manager=CameraManager.Instance.OpticCameraManager;
            if(manager==null || manager.Camera!=camera || !manager.CurrentOpticSight || !Current())return;
            var active=SelectedView(player.ProceduralWeaponAnimation);
            if(active==null || !active.Bone || !active.Bone.IsChildOf(tree) || !active.BoneRelatesToOptics ||
               !active.ScopePrefabCache || active.ScopePrefabCache.CurrentModOpticSight!=manager.CurrentOpticSight)
                return;
            captureCamera=camera;
            captureFrame=Time.frameCount;
            foreach (var r in originals)
            {
                if (!Visible(r,camera) || !r.transform.IsChildOf(tree) || imageLayers.Contains(r)) continue;
                captureHidden.Add(r);
                r.forceRenderingOff=true;
            }
        }

        internal void AfterHostOutput(Camera camera)
        {
            if (!ReferenceEquals(captureCamera,null) && (ReferenceEquals(camera,captureCamera) || !captureCamera))
                RestoreHostOutput();
        }

        private void RestoreHostOutput()
        {
            for(int i=0;i<captureHidden.Count;i++)
                if(captureHidden[i])captureHidden[i].forceRenderingOff=false;
            captureHidden.Clear();
            captureCamera=null;
        }

        private void BindHostImage(Camera main)
        {
            deliveredFrame=-1;
            deliveredLayer=null;
            currentImage=null;
            activeGlass=null;
            markInSource=false;
            etched=false;
            if (!FirstPerson || !frameReady || !HasOriginalWindow || lensMix<=.12f) return;
            var lease=movingLease;
            RenderTexture live=null;
            if (Lens==SignatureLens.Optical || Lens==SignatureLens.Sensor)
            {
                if (!lensGlass || !CameraManager.Exist) return;
                var manager=CameraManager.Instance.OpticCameraManager;
                if (manager==null) return;
                var source=manager.Camera;
                var selected=manager.CurrentOpticSight;
                if (!selected || selected.LensRenderer!=lensGlass || !selected.isActiveAndEnabled ||
                    !source || source==main || !source.isActiveAndEnabled) return;
                live=manager._renderTexture;
                if (!live || !live.IsCreated() || live.width<8 || live.height<8) return;
                activeGlass=lensGlass.sharedMaterial;
                var reticle=selected.ScopeData ? selected.ScopeData.Reticle : null;
                markInSource=reticle && reticle.Mesh && manager.OpticRetrice && manager.OpticRetrice.CanUpdate &&
                    manager.OpticRetrice.Renderer && manager.OpticRetrice.Renderer.sharedMesh==reticle.Mesh;
            }
            else if (Lens!=SignatureLens.BuiltIn && !(Lens==SignatureLens.Overlay && !lensGlass)) return;
            if (!lease.ViewImage)
            {
                var shader=SignatureVisual.RefitShader("HeldViewImage");
                if (!shader) return;
                lease.ViewImage=lease.Own(new Material(shader){name="Refit live pane",hideFlags=HideFlags.HideAndDontSave});
            }
            if (!lease.ViewSurface)
            {
                var c=lease.ViewLocal;
                var u=lease.ViewRight;
                var v=lease.ViewUp;
                if (u.sqrMagnitude<1e-9f || v.sqrMagnitude<1e-9f) return;
                // Vertices are in the artist's object space. The surface has no
                // independent pose, no frame and no renderer in any other camera.
                var mesh=new Mesh {name="Refit pane UV", hideFlags=HideFlags.HideAndDontSave};
                lease.Meshes.Add("view:image",mesh);
                var contour=lease.ViewContour;
                if (contour==null)
                {
                    mesh.vertices=new[]{c-u-v,c+u-v,c+u+v,c-u+v};
                    mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
                    mesh.triangles=new[]{0,1,2,0,2,3};
                }
                else
                {
                    var points=new Vector3[contour.Length+1];
                    var texcoords=new Vector2[points.Length];
                    var triangles=new int[3*contour.Length];
                    points[0]=c;
                    texcoords[0]=new Vector2(.5f,.5f);
                    for(int j=0;j<contour.Length;j++)
                    {
                        var p=contour[j];
                        points[j+1]=c+u*p.x+v*p.y;
                        texcoords[j+1]=(p+Vector2.one)*.5f;
                        triangles[3*j+1]=j+1;
                        triangles[3*j+2]=1+(j+1)%contour.Length;
                    }
                    mesh.vertices=points;
                    mesh.uv=texcoords;
                    mesh.triangles=triangles;
                }
                mesh.UploadMeshData(true);
                lease.ViewSurface=mesh;
            }
            currentImage=live;
            // Never double a valid native reticle, texture or sensor display.
            bool nativeTexture=activeGlass && activeGlass.HasProperty(MarkTextureId) && activeGlass.GetTexture(MarkTextureId);
            etched=!markInSource && !nativeTexture && Lens!=SignatureLens.Sensor;
        }

        private bool PreserveImageLayer(Renderer r)
        {
            // A piggyback collimator and the LPVO share the host tree. Retain
            // only the selected lens, never the inactive scope's back disc.
            if (currentImage || Lens==SignatureLens.BuiltIn) return false;
            if (!HasOriginalWindow) return r==lensGlass || imageLayers.Contains(r);
            return r==lensGlass && (Lens==SignatureLens.Overlay ||
                Lens==SignatureLens.Optical || Lens==SignatureLens.Sensor);
        }

        internal void RecordHostImage(Camera camera,CommandBuffer cb)
        {
            if ((!currentImage && !etched) || !FirstPerson || !frameReady || !HasOriginalWindow) return;
            if (currentImage && !currentImage.IsCreated()) return;
            var lease=movingLease;
            var mat=lease.ViewImage;
            var surface=lease.ViewSurface;
            if (!mat || !surface) return;
            var frame=lease.ViewFilter.transform;
            var transform=frame.localToWorldMatrix;
            var axis=transform.MultiplyVector(lease.ViewRight);
            var up=transform.MultiplyVector(lease.ViewUp);
            var x=Vector3.Dot(axis,camera.transform.right)<0?-1f:1f;
            var y=Vector3.Dot(up,camera.transform.up)<0?-1f:1f;
            var mark=!markInSource && !etched && activeGlass && activeGlass.HasProperty(MarkTextureId)?
                activeGlass.GetTexture(MarkTextureId):null;
            var origin=transform.MultiplyPoint3x4(lease.ViewLocal);
            if (camera.WorldToViewportPoint(origin).z<=camera.nearClipPlane) return;
            var spanX=axis.magnitude;
            var spanY=up.magnitude;
            var dim=Mathf.Max(.00001f,Mathf.Min(spanX,spanY));
            mat.SetTexture(PrimaryMapId,(Texture)currentImage ?? Texture2D.blackTexture);
            mat.SetTexture(MarkMapId,mark ? mark : Texture2D.blackTexture);
            mat.SetVector(ImageTintId,new Vector4(Mathf.SmoothStep(0,1,Mathf.InverseLerp(.14f,.84f,lensMix)),
                lease.ViewContour==null?lease.ViewShape:-lease.ViewShape,x,y));
            mat.SetVector(MarkTintId,new Vector4(mark ? -1 : etched ? WindowMotif : 0,
                currentImage ? 1 : 0,spanX/dim,spanY/dim));
            mat.SetVector("_AoeSelectColor",new Vector4(
                mark && activeGlass.HasProperty(MarkLightId)?activeGlass.GetFloat(MarkLightId):0,0,0,0));
            cb.DrawMesh(surface,transform,mat,0,0);
            if(currentImage && lensGlass)
            {
                deliveredLayer=lensGlass;
                deliveredFrame=Time.frameCount;
            }
        }
    }
}
