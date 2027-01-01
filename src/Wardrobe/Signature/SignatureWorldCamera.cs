using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using CameraManager = EFT.CameraControl.CameraManager;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        private GameWorld appearanceWorld;
        private HideoutPlayer localHideout;
        private readonly List<CommanderView> visibleLooks = new List<CommanderView>(8);
        private SignatureWorldCamera appearanceCamera, opticAppearanceCamera;

        // A view can be drawn by both cameras, but masks and render targets belong
        // to a single camera pass. A nested render may also be a probe or preview.
        private sealed class AppearancePass
        {
            internal Camera Source;
            internal SignatureWorldCamera Output;
            internal CommanderView Capture;
            internal readonly List<CommanderView> Views = new List<CommanderView>(8);
            internal bool Main, Ready;

            internal void Pause()
            {
                Capture?.AfterHostOutput(Source);
                Capture=null;
                for (int i=0;i<Views.Count;++i) Views[i].CloseFrame();
                Output?.Clear();
            }

            internal void Clear()
            {
                Pause();
                Views.Clear();
                Output=null;
                Source=null;
                Main=Ready=false;
            }
        }

        private readonly List<AppearancePass> appearancePasses = new List<AppearancePass>(3);
        private int appearanceDepth, appearanceFrame=-1;
        private AppearancePass ActiveAppearance => appearanceDepth>0 ? appearancePasses[appearanceDepth-1] : null;
        // Also used by the existing continuity tests in the isolated client.
        private List<CommanderView> cameraLooks => ActiveAppearance?.Views ?? visibleLooks;
        internal string CurrentReflectionSource => commanderView?.ProbeDescription ?? "none";

        private void ClearWorldAppearances()
        {
            CloseWorldAppearanceFrame();
            ReleaseHeldShadow();
            appearanceCamera?.Dispose();
            opticAppearanceCamera?.Dispose();
            appearanceCamera=opticAppearanceCamera=null;
            ResetCommanderView();
            ClearWorldDolls();
            appearanceWorld=null;
            localHideout=null;
        }

        private void CloseWorldAppearanceFrame()
        {
            while (appearanceDepth>0) appearancePasses[--appearanceDepth].Clear();
            visibleLooks.Clear();
            appearanceFrame=-1;
        }

        private void TrimWorldCameras(Camera main)
        {
            if (appearanceDepth!=0) return;
            if (appearanceCamera!=null && (appearanceCamera.Camera!=main || appearanceCamera.Expired))
            {
                appearanceCamera.Dispose();
                appearanceCamera=null;
            }
            if (opticAppearanceCamera!=null &&
                (!opticAppearanceCamera.Camera || opticAppearanceCamera.Expired ||
                 !Rendering.EftSceneBridge.IsOpticCamera(opticAppearanceCamera.Camera)))
            {
                opticAppearanceCamera.Dispose();
                opticAppearanceCamera=null;
            }
        }

        private SignatureWorldCamera AppearanceOutput(Camera cam,bool main)
        {
            var output=main?appearanceCamera:opticAppearanceCamera;
            if (output!=null && output.Camera==cam) return output;
            output?.Dispose();
            if (main) appearanceCamera=null;
            else opticAppearanceCamera=null;
            output=new SignatureWorldCamera(cam,BindWorldLighting);
            if (main) appearanceCamera=output;
            else opticAppearanceCamera=output;
            return output;
        }

        private Rendering.SubjectEnvironment ActorLight(PlayerBody body)
        {
            if (!body) return null;
            int id=body.GetInstanceID();
            if (originals.TryGetValue(id,out var rig) && bodyPacks.TryGetValue(id,out var pack))
                return pack?.OriginalLibrary?.Layer?.WorldLighting(rig);
            return null;
        }

        // Expose only after automatic culling. The actor lighting pass also runs
        // on the native optic camera and can replace textures during pre-cull.
        private void BindWorldLighting(Camera cam)
        {
            var pass=ActiveAppearance;
            if (pass==null || pass.Source!=cam || pass.Output==null) return;
            pass.Ready=true;
            var vision=Rendering.RaidVision.Read(cam);
            for (int i=0;i<pass.Views.Count;++i)
            {
                var view=pass.Views[i];
                view.ExposeForManualPass();
                try { view.RefreshWorldLight(ActorLight(view.OwnerBody),vision); }
                catch (Exception ex)
                {
                    WarnOnce("world-light:"+ex.GetType().Name,"Appearance lighting fallback: "+ex.Message);
                }
            }
        }

        private bool WorldAppearanceCamera(Camera cam)
        {
            return appearanceWorld && isActiveAndEnabled && wardrobe?.IsOpen!=true && cam &&
                cam.cameraType==CameraType.Game && Rendering.EftSceneBridge.IsRaidWorldCamera(cam) &&
                ReferenceEquals(appearanceWorld,Comfort.Common.Singleton<GameWorld>.Instance);
        }

        private void CollectAppearancePass(AppearancePass pass,bool resume)
        {
            visibleLooks.Clear();
            var cam=pass.Source;
            if (!WorldAppearanceCamera(cam) || (cam==CameraManager.Instance.Camera)!=pass.Main) return;

            if (!pass.Main)
            {
                // Preserve R15's local image producer. No local foreground geometry,
                // image of this target, or user's view model may be submitted here.
                pass.Capture=commanderView;
                pass.Capture?.BeforeHostOutput(cam);
            }
            CollectWorldDolls(cam,visibleLooks);
            if (!pass.Main || !CanShowCommanderView(commanderLocal)) return;
            if (!resume && commanderPlans!=null && commanderPlans.Enabled && commanderView!=null &&
                !commanderView.Parked && !commanderView.Current())
                RefreshLocalPresentation(commanderLocal);
            if (commanderView!=null && commanderView.Root && commanderView.Current())
                visibleLooks.Add(commanderView);
        }

        private void ResumeWorldCamera(AppearancePass pass)
        {
            if (pass==null || !pass.Source) return;
            // A child camera temporarily used the world skeleton. Return the
            // lower body to the parent's palette before it continues rendering.
            bool mainView=pass.Main && CameraManager.Exist && pass.Source==CameraManager.Instance.Camera;
            lowerBody?.ForCamera(mainView);
            heldShadow?.ForCamera(mainView);
            CollectAppearancePass(pass,true);
            for (int i=pass.Views.Count-1;i>=0;--i)
            {
                var view=pass.Views[i];
                if (visibleLooks.Contains(view) && view.ResumeAfterCamera(pass.Source,pass.Ready)) continue;
                view.CloseFrame();
                pass.Views.RemoveAt(i);
            }
            // Soft effects can reference the child's surface. Re-record the parent
            // even when membership did not change, restoring its own depth source.
            if (pass.Views.Count!=0 && pass.Output!=null)
            {
                pass.Output.Record(pass.Views);
                if (pass.Ready) BindWorldLighting(pass.Source);
            }
            visibleLooks.Clear();
        }

        private void EndWorldCamera(Camera cam)
        {
            if (appearanceDepth==0) return;
            int index=appearanceDepth-1;
            while (index>=0 && !ReferenceEquals(appearancePasses[index].Source,cam)) --index;
            if (index<0) return;
            try
            {
                while (appearanceDepth>index) appearancePasses[--appearanceDepth].Clear();
                ResumeWorldCamera(ActiveAppearance);
            }
            catch (Exception ex)
            {
                CloseWorldAppearanceFrame();
                WarnOnce("world-camera-return:"+ex.GetType().Name,"Nested cosmetic restore skipped: "+ex);
            }
        }

        private void BeginCommanderCamera(Camera cam)
        {
            try
            {
                if (appearanceDepth!=0 && appearanceFrame!=Time.frameCount) CloseWorldAppearanceFrame();
                bool world=WorldAppearanceCamera(cam);
                if (!world && appearanceDepth==0) return;
                ActiveAppearance?.Pause();
                if (appearancePasses.Count==appearanceDepth) appearancePasses.Add(new AppearancePass());
                var pass=appearancePasses[appearanceDepth++];
                pass.Source=cam;
                appearanceFrame=Time.frameCount;
                if (!world) return;
                pass.Main=cam==CameraManager.Instance.Camera;
                CollectAppearancePass(pass,false);
                if (visibleLooks.Count==0) return;
                pass.Output=AppearanceOutput(cam,pass.Main);
                for (int i=0;i<visibleLooks.Count;++i)
                {
                    var view=visibleLooks[i];
                    if (!view.WorldModel || !view.Current()) continue;
                    try
                    {
                        if (view.Begin(cam)) pass.Views.Add(view);
                        else view.CloseFrame();
                    }
                    catch (Exception ex)
                    {
                        view.CloseFrame();
                        WarnOnce("world-view:"+ex.GetType().Name,"Appearance draw skipped: "+ex);
                    }
                }
                visibleLooks.Clear();
                if (pass.Views.Count==0) return;
                pass.Output.Record(pass.Views);
                if (pass.Main && commanderView!=null && pass.Views.Contains(commanderView)) CommanderFirstPersonDrawCount++;
            }
            catch (Exception ex)
            {
                CloseWorldAppearanceFrame();
                commanderView?.AfterHostOutput(cam);
                WarnOnce("world-camera:"+ex.GetType().Name,"World cosmetic fallback: "+ex);
            }
        }
    }

    // The scene draws its light sprites after transparent geometry.
    // Composite the local first-person surface after that stage, retaining
    // the original early depth pass and the normal world order for actors.
    internal sealed class SignatureWorldCamera : IDisposable
    {
        private const CameraEvent Event=CameraEvent.BeforeForwardAlpha;
        internal readonly Camera Camera;
        private const CameraEvent ForegroundEvent=CameraEvent.AfterForwardAlpha;
        private readonly CommandBuffer buffer,depth,foreground;
        private readonly List<CommanderView> actors=new List<CommanderView>(8);
        private readonly List<CommanderView> local=new List<CommanderView>(1);
        private CameraEvent depthEvent;
        private readonly Mesh triangle;
        private readonly UnityEngine.Camera.CameraCallback beforeDraw;
        private SignatureHeldLayer layer;
        private float last;
        internal bool Expired => Time.unscaledTime-last>2f;
        internal static bool Supported => SignatureHeldLayer.Supported &&
            SignatureVisual.RefitShader("WorldComposite") && SignatureVisual.RefitShader("HeldWorldAdd");

        internal SignatureWorldCamera(Camera camera,UnityEngine.Camera.CameraCallback bindLight)
        {
            Camera=camera;
            buffer=new CommandBuffer { name="GFL2 world appearance HDR" };
            depth=new CommandBuffer { name="GFL2 world opaque depth" };
            depthEvent=DepthStage();
            camera.AddCommandBuffer(depthEvent,depth);
            triangle=new Mesh {name="GFL2 appearance triangle",hideFlags=HideFlags.HideAndDontSave};
            triangle.vertices=new[]{new Vector3(-1,-1,0),new Vector3(3,-1,0),new Vector3(-1,3,0)};
            triangle.triangles=new[]{0,1,2};
            triangle.UploadMeshData(true);
            Camera.AddCommandBuffer(Event,buffer);
            foreground=new CommandBuffer { name="GFL2 first-person appearance HDR" };
            Camera.AddCommandBuffer(ForegroundEvent,foreground);
            beforeDraw=cam=>{ if (ReferenceEquals(cam,Camera)) bindLight(cam); };
            UnityEngine.Camera.onPreRender+=beforeDraw;
        }

        private CameraEvent DepthStage() => Camera.actualRenderingPath==RenderingPath.DeferredShading
            ? CameraEvent.AfterGBuffer : CameraEvent.BeforeForwardOpaque;

        internal void Record(List<CommanderView> views)
        {
            Clear();
            int w=Camera.targetTexture?Camera.targetTexture.width:Camera.scaledPixelWidth;
            int h=Camera.targetTexture?Camera.targetTexture.height:Camera.scaledPixelHeight;
            int samples=Camera.targetTexture ? Camera.targetTexture.antiAliasing :
                Camera.actualRenderingPath==RenderingPath.DeferredShading || !Camera.allowMSAA
                ? 1 : Mathf.Max(1,QualitySettings.antiAliasing);
            if (w<1 || h<1) throw new InvalidOperationException("No camera target");
            if (layer==null || !layer.Matches(w,h,samples))
            {
                layer?.Dispose();
                layer=new SignatureHeldLayer(w,h,samples,true);
            }
            last=Time.unscaledTime;
            var evt=DepthStage();
            if (evt!=depthEvent)
            {
                Camera.RemoveCommandBuffer(depthEvent,depth);
                Camera.AddCommandBuffer(evt,depth);
                depthEvent=evt;
            }
            depth.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            depth.SetViewport(Camera.pixelRect);
            depth.SetViewProjectionMatrices(Camera.worldToCameraMatrix,Camera.projectionMatrix);
            for(int i=0;i<views.Count;i++) views[i].RecordDisplay(depth,-1,Camera);
            for(int i=0;i<views.Count;i++)
                (views[i].FirstPerson ? local : actors).Add(views[i]);
            DrawGroup(actors,buffer);
            DrawGroup(local,foreground);
        }

        private void DrawGroup(List<CommanderView> views, CommandBuffer buffer)
        {
            if(views.Count==0)return;
            layer.RecordWorld(Camera,views,buffer,triangle);
            for(int i=0;i<views.Count;i++) views[i].RecordHostImage(Camera,buffer);
            for(int i=0;i<views.Count;++i) views[i].DrawPulseCards(buffer);
        }

        internal void Clear()
        {
            actors.Clear();
            local.Clear();
            buffer.Clear();
            foreground.Clear();
            depth.Clear();
        }
        public void Dispose()
        {
            UnityEngine.Camera.onPreRender-=beforeDraw;
            if (Camera) Camera.RemoveCommandBuffer(Event,buffer);
            if (Camera) Camera.RemoveCommandBuffer(ForegroundEvent,foreground);
            if (Camera) Camera.RemoveCommandBuffer(depthEvent,depth);
            depth.Release();
            buffer.Release();
            foreground.Release();
            layer?.Dispose();
            if (triangle) Object.Destroy(triangle);
        }
    }
}
