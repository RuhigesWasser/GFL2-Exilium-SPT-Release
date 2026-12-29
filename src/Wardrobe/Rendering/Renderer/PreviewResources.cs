using System.Collections.Generic;
using EFT.UI;
using Prism.Utils;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer
{
    // EFT owns the CameraImage texture. Retain its identity for every consumer.
    // The bridge, traders and other custom stages retain their own render targets.
    internal static class PreviewResources
    {
        private static TonemapType DefaultStudioTonemap = TonemapType.Filmic;
        private static Vector3 DefaultStudioTone = new Vector3(7f, 0.3f, 1f);
        private static float DefaultStudioExposureUpper = 6f;
        private static bool DefaultStudioUseExposure = false;
        private static Color DefaultStudioRimColor = new Color(0.51690996f, 0.67846847f, 0.9056604f, 1f);
        private static bool baselineResolved;

        private sealed class View
        {
            internal CameraImage Image;
            internal RenderTexture Texture;
            internal int Width, Height, Antialiasing;
            internal RawImage Raw;
            internal FilterMode Filter;
            internal TextureWrapMode Wrap;
            internal int Aniso;
            internal bool Changed, Pending, Blocked;
            internal int NextWidth, NextHeight, NextAA;
            internal RenderTextureDescriptor PendingDescriptor;
            internal bool HasMips,AutoMips,HiRes,NextHi;
            internal float MipBias;
            internal CameraWindow Window;
            internal Vector2 VisibleSize;
            internal void StopWindow(Camera camera){
                if(Window!=null){Window.End(camera);Window.Restore();}
                VisibleSize=Vector2.zero;
            }
            internal void Capture(CameraImage image, RenderTexture rt){
                Image=image;Texture=rt;Raw=image!=null?image.GetComponent<RawImage>():null;
                Width=rt.width;Height=rt.height;Antialiasing=Mathf.Max(1,rt.antiAliasing);
                HasMips=Gfl2Bool.RenderTextureUseMipMap(rt);AutoMips=Gfl2Bool.RenderTextureAutoGenerateMips(rt);MipBias=rt.mipMapBias;HiRes=NextHi=false;
                Filter=rt.filterMode;Wrap=rt.wrapMode;Aniso=rt.anisoLevel;Changed=Pending=Blocked=false;
            }
        }

        private sealed class StudioState
        {
            internal bool Active;
            internal bool HasLightSwitcher;
            internal bool HasInventoryStudioRig;
            internal bool AllowMSAA;
            internal RenderingPath RenderingPath;
            internal RenderTexture StandaloneTexture;
            internal int StandaloneAntialiasing;
            internal PrismEffects Prism;
            internal bool HasPrism;
            internal TonemapType TonemapType;
            internal Vector3 ToneValues;
            internal float ExposureUpperLimit;
            internal bool UseExposure;
            internal Light RimLight, MainLight, HairLight;
            internal bool HasRimColor, HasMainShadows, HasHairShadows;
            internal Color RimColor;
            internal LightShadows MainShadows, HairShadows;
        }

        private static readonly Dictionary<Camera,View> views=new Dictionary<Camera,View>();
        private static readonly Dictionary<Camera,StudioState> studioStates=new Dictionary<Camera,StudioState>();
        private static readonly HashSet<Camera> known=new HashSet<Camera>();
        // Legacy stage plugins write to MaxEdge when registering their own camera.
        // Keep those writes local to legacy views, never to EFT's CameraImage budget.
        internal static int MaxEdge=PortraitSampling.Automatic;
        private static int menuMaxEdge=PortraitSampling.Automatic;
        internal static void Configure(int limit){
            menuMaxEdge=limit;
            MaxEdge=limit>=6912?2160:limit;
        }
        private static int previewFrameStamp=-1,previewCamerasThisFrame,previewCamerasLastFrame;
        private static Camera firstCamera;
        internal static bool MultiPreviewActive { get { return previewCamerasLastFrame > 1 || previewCamerasThisFrame > 1; } }
        internal static bool LoadingOrMultiPreviewActive {
            get {
                return MultiPreviewActive ||
                    (Comfort.Common.Singleton<EFT.GameWorld>.Instantiated && !Rendering.RaidWorldReady.IsReady);
            }
        }
        private static RawImage presentationImage;
        private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        internal static void SetPresentationImage(RawImage image){presentationImage=image;}
        private static Vector2 DisplayPixels(RectTransform rect){
            if(rect==null)return Vector2.zero;
            rect.GetWorldCorners(corners);var canvas=rect.GetComponentInParent<Canvas>();
            Camera uiCamera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
            Vector2 a=RectTransformUtility.WorldToScreenPoint(uiCamera,corners[0]);
            Vector2 b=RectTransformUtility.WorldToScreenPoint(uiCamera,corners[2]);
            return new Vector2(Mathf.Abs(b.x-a.x),Mathf.Abs(b.y-a.y));
        }
        internal static void End(Camera camera){
            if(camera!=null && views.TryGetValue(camera,out var view))
                view.Window?.End(camera);
        }
        internal static Vector2 OutlineSize(Camera camera, Vector2 fallback){
            if(!views.TryGetValue(camera,out var v))return fallback;
            if(v.VisibleSize.x>1f && v.VisibleSize.y>1f){
                Vector2 size=v.VisibleSize;
                return size*Mathf.Max(1f,1080f/size.y);
            }
            if(v.Image!=null || v.Texture==null)return fallback;
            // Independently presented full scenes already have their own display RT.
            float h=Mathf.Min(v.Height,Mathf.Max(1080f,Screen.height));
            return new Vector2(v.Width*h/v.Height,h);
        }
        internal static Vector2 DisplaySize(Camera camera){
            if(presentationImage!=null && presentationImage.isActiveAndEnabled && presentationImage.texture==camera.targetTexture){
                var size=DisplayPixels(presentationImage.rectTransform);if(size.x>1&&size.y>1)return size;
            }
            if(views.TryGetValue(camera,out var v)&&v.Image!=null){
                var size=DisplayPixels(v.Image.GetComponent<RectTransform>());if(size.x>1&&size.y>1)return size;
            }
            return new Vector2(Mathf.Max(1,camera.pixelWidth),Mathf.Max(1,camera.pixelHeight));
        }

        private static Light FindStageLight(Transform stageRoot, string relativePath)
        {
            if (stageRoot == null) return null;
            var node = stageRoot.Find(relativePath);
            return node != null ? node.GetComponent<Light>() : null;
        }

        private static void EnsureInventoryBaseline(Camera currentCam)
        {
            if (baselineResolved || currentCam == null) return;
            // Never call FindObjectOfType per frame (on MainMenu with MenuOverhaul, InventoryScreen
            // is inactive so FindObjectOfType scanned every Unity object in the scene every frame,
            // dropping MainMenu to ~20 FPS). Passively capture only when an actual InventoryScreen
            // camera renders; DefaultStudio* constants already hold the exact verified baseline.
            if (currentCam.GetComponentInParent<InventoryScreen>() == null) return;
            if (studioStates.TryGetValue(currentCam, out var refState) && refState.Active) return;
            var prism = currentCam.GetComponent<PrismEffects>();
            if (prism != null)
            {
                DefaultStudioTonemap = prism.tonemapType;
                DefaultStudioTone = prism.toneValues;
                DefaultStudioExposureUpper = prism.exposureUpperLimit;
                DefaultStudioUseExposure = prism.useExposure;
            }
            var rim = FindStageLight(currentCam.transform.parent, "PlayerMVObjectLights/Main Light (2)");
            if (rim != null) DefaultStudioRimColor = rim.color;
            baselineResolved = true;
        }

        private static void ApplyStudio(Camera cam, bool managedView)
        {
            if (cam == null || cam.orthographic) return;
            StudioState s;
            if (!studioStates.TryGetValue(cam, out s))
            {
                var stage = cam.transform.parent;
                bool inventoryRig = stage != null && stage.Find("PlayerMVObjectLights") != null;
                s = new StudioState
                {
                    HasLightSwitcher = cam.GetComponent<CameraLightSwitcher>() != null,
                    HasInventoryStudioRig = inventoryRig,
                    Prism = inventoryRig ? cam.GetComponent<PrismEffects>() : null,
                    RimLight = inventoryRig ? FindStageLight(stage, "PlayerMVObjectLights/Main Light (2)") : null,
                    MainLight = inventoryRig ? FindStageLight(stage, "PlayerMVObjectLights/Main Light") : null,
                    HairLight = inventoryRig ? FindStageLight(stage, "PlayerMVObjectLights/Hair Light") : null
                };
                studioStates[cam] = s;
            }
            if (s.HasInventoryStudioRig) EnsureInventoryBaseline(cam);
            if (!s.Active)
            {
                s.AllowMSAA = Gfl2Bool.CameraAllowMSAA(cam);
                s.RenderingPath = cam.renderingPath;
                if (s.HasInventoryStudioRig)
                {
                    if (s.Prism != null)
                    {
                        s.TonemapType = s.Prism.tonemapType;
                        s.ToneValues = s.Prism.toneValues;
                        s.ExposureUpperLimit = s.Prism.exposureUpperLimit;
                        s.UseExposure = s.Prism.useExposure;
                        s.HasPrism = true;
                    }
                    if (s.RimLight != null) { s.RimColor = s.RimLight.color; s.HasRimColor = true; }
                    if (s.MainLight != null) { s.MainShadows = s.MainLight.shadows; s.HasMainShadows = true; }
                    if (s.HairLight != null) { s.HairShadows = s.HairLight.shadows; s.HasHairShadows = true; }
                }
                s.Active = true;
            }
            if (Gfl2Bool.CameraAllowMSAA(cam)) cam.allowMSAA = false;
            if (s.HasLightSwitcher && cam.renderingPath != RenderingPath.DeferredShading)
                cam.renderingPath = RenderingPath.DeferredShading;
            if (!managedView && cam.targetTexture != null && cam.targetTexture.antiAliasing > 1)
            {
                var rt = cam.targetTexture;
                s.StandaloneTexture = rt;
                s.StandaloneAntialiasing = rt.antiAliasing;
                rt.Release();
                rt.antiAliasing = 1;
                rt.Create();
                cam.targetTexture = null;
                cam.targetTexture = rt;
            }
            // Only normalize PrismEffects and stage lights on PlayerMVObjectLights rigs
            // (such as MenuOverhaul's cloned MainMenuPlayerModelView). Other preview stages
            // (Matchmaker, AcceptScreen, TimeHasCome, Reconnection) author their own high-key
            // Lights + RomB tonemapper and must keep their paired weapon exposure intact.
            if (!s.HasInventoryStudioRig) return;
            if (s.Prism != null)
            {
                if (s.Prism.tonemapType != DefaultStudioTonemap) { s.TonemapType = s.Prism.tonemapType; s.HasPrism = true; s.Prism.tonemapType = DefaultStudioTonemap; }
                if (s.Prism.toneValues != DefaultStudioTone) { s.ToneValues = s.Prism.toneValues; s.HasPrism = true; s.Prism.toneValues = DefaultStudioTone; }
                if (!Mathf.Approximately(s.Prism.exposureUpperLimit, DefaultStudioExposureUpper)) { s.ExposureUpperLimit = s.Prism.exposureUpperLimit; s.HasPrism = true; s.Prism.exposureUpperLimit = DefaultStudioExposureUpper; }
                if (s.Prism.useExposure != DefaultStudioUseExposure) { s.UseExposure = s.Prism.useExposure; s.HasPrism = true; s.Prism.useExposure = DefaultStudioUseExposure; }
            }
            if (s.RimLight != null && s.RimLight.color != DefaultStudioRimColor)
            {
                s.RimColor = s.RimLight.color;
                s.HasRimColor = true;
                s.RimLight.color = DefaultStudioRimColor;
            }
            if (s.MainLight != null && s.MainLight.shadows != LightShadows.None)
            {
                s.MainShadows = s.MainLight.shadows;
                s.HasMainShadows = true;
                s.MainLight.shadows = LightShadows.None;
            }
            if (s.HairLight != null && s.HairLight.shadows != LightShadows.None)
            {
                s.HairShadows = s.HairLight.shadows;
                s.HasHairShadows = true;
                s.HairLight.shadows = LightShadows.None;
            }
        }

        private static void RestoreStudio(Camera cam)
        {
            StudioState s;
            if (cam == null || !studioStates.TryGetValue(cam, out s) || !s.Active) return;
            s.Active = false;
            cam.allowMSAA = s.AllowMSAA;
            cam.renderingPath = s.RenderingPath;
            if (s.StandaloneTexture != null && cam.targetTexture == s.StandaloneTexture &&
                s.StandaloneAntialiasing > 1 && s.StandaloneTexture.antiAliasing != s.StandaloneAntialiasing)
            {
                s.StandaloneTexture.Release();
                s.StandaloneTexture.antiAliasing = s.StandaloneAntialiasing;
                s.StandaloneTexture.Create();
                cam.targetTexture = null;
                cam.targetTexture = s.StandaloneTexture;
            }
            s.StandaloneTexture = null;
            s.StandaloneAntialiasing = 0;
            if (!s.HasInventoryStudioRig) return;
            if (s.HasPrism && s.Prism != null)
            {
                s.Prism.tonemapType = s.TonemapType;
                s.Prism.toneValues = s.ToneValues;
                s.Prism.exposureUpperLimit = s.ExposureUpperLimit;
                s.Prism.useExposure = s.UseExposure;
            }
            if (s.HasRimColor && s.RimLight != null) s.RimLight.color = s.RimColor;
            if (s.HasMainShadows && s.MainLight != null) s.MainLight.shadows = s.MainShadows;
            if (s.HasHairShadows && s.HairLight != null) s.HairLight.shadows = s.HairShadows;
        }

        internal static void RegisterCamera(Camera camera){if(camera!=null)known.Add(camera);}
        internal static bool IsCamera(Camera camera){return camera!=null&&known.Contains(camera);}
        internal static void UnregisterCamera(Camera camera){
            if(ReferenceEquals(camera,null))return;
            if(camera==null){PruneDeadCameras();return;}
            DefaultPortraitFraming.CloseView(camera);
            Restore(camera);
            known.Remove(camera);
            views.Remove(camera);
            studioStates.Remove(camera);
        }
        internal static void PruneDeadCameras(){
            DefaultPortraitFraming.PruneDead();
            Rendering.EftSceneBridge.PruneDeadKeys(studioStates,s=>{s.Active=false;s.StandaloneTexture=null;});
            Rendering.EftSceneBridge.PruneDeadKeys(views,v=>{v.StopWindow(null);v.Pending=false;});
            known.RemoveWhere(c=>c==null);
            if(firstCamera==null)firstCamera=null;
        }
        internal static void Register(CameraImage image){
            if(image==null||image.targetCamera==null)return;
            var cam=image.targetCamera;RegisterCamera(cam);var rt=cam.targetTexture;if(rt==null)return;
            if(!views.TryGetValue(cam,out var v))views[cam]=v=new View();
            if(v.Texture!=rt){v.StopWindow(cam);v.Capture(image,rt);}
            else if(v.Image!=image){
                // A new owner needs its own measurement, even on the same RT.
                // Keep the original texture settings for eventual restoration.
                v.Pending=false;
                v.StopWindow(cam);
                v.Image=image;v.Raw=image.GetComponent<RawImage>();
            }
        }
        internal static void Unregister(CameraImage image){
            if(image!=null)UnregisterCamera(image.targetCamera);
        }
        // Unity allocates the deferred depth target before onPreCull. A resize
        // inside that event gives the first frame a colour/depth size mismatch.
        // Delay only the allocation, never the character draw, to the next Update.
        private static bool hasPending;
        private static void Queue(View v,int w,int h,int aa,bool hi=false){
            v.NextHi=hi;
            v.Pending=!v.Blocked && (v.Texture.width!=w || v.Texture.height!=h || v.Texture.antiAliasing!=aa || v.HiRes!=hi);
            if(!v.Pending)return;
            v.PendingDescriptor=v.Texture.descriptor;
            v.NextWidth=w;v.NextHeight=h;v.NextAA=aa;hasPending=true;
        }
        internal static void CommitPending(){
            if(!hasPending)return;
            hasPending=false;
            foreach(var pair in views){
                var v=pair.Value;
                if(!v.Pending)continue;
                v.Pending=false;
                var cam=pair.Key;
                var rt=v.Texture;
                if(!cam || !v.Image || !v.Image.isActiveAndEnabled || v.Image.targetCamera!=cam || !rt || cam.targetTexture!=rt ||
                    !v.Raw || v.Raw.texture!=rt || Rendering.RaidWorldReady.IsBattleRaid)continue;
                // EFT can recreate the same texture in place after pre-cull.
                // Discard the stale plan before detaching or releasing its target.
                if(!rt.descriptor.Equals(v.PendingDescriptor)){
                    // Do not restore the old owner's size on close, either.
                    v.StopWindow(cam);
                    v.Capture(v.Image,rt);
                    continue;
                }
                int w=rt.width,h=rt.height,aa=rt.antiAliasing;
                cam.targetTexture=null;
                try{
                    if(CreateSurface(v,v.NextWidth,v.NextHeight,v.NextAA,v.NextHi)){
                        v.Changed=true;
                        v.HiRes=v.NextHi;
                    }else{
                        // Keep the previous working size instead of retrying every frame.
                        v.Blocked=true;
                        CreateSurface(v,w,h,aa,v.HiRes);
                        Rendering.Plugin.Log?.LogWarning("Keeping previous preview resolution on "+cam.name);
                    }
                }finally{
                    cam.targetTexture=rt;
                    cam.ResetAspect();
                }
            }
        }
        private static void DescribeSurface(View v,int width,int height,int samples,bool fourTimes){
            var rt=v.Texture;
            rt.width=width;rt.height=height;rt.antiAliasing=samples;
            rt.useMipMap=fourTimes || v.HasMips;
            rt.autoGenerateMips=fourTimes || v.AutoMips;
            // Selecting mip 1 at 4x avoids skipping thin strands between bilinear samples.
            rt.mipMapBias=fourTimes?-1f:v.MipBias;
        }
        private static bool CreateSurface(View v,int width,int height,int samples,bool fourTimes){
            try{
                v.Texture.Release();
                DescribeSurface(v,width,height,samples,fourTimes);
                return v.Texture.Create();
            }catch(System.Exception ex){
                Rendering.Plugin.Log?.LogWarning("Character preview allocation: "+ex.Message);
                return false;
            }
        }
        private static void MenuPreview(Camera cam,View v){
            if(!v.Image || !v.Raw || v.Raw.texture!=v.Texture || cam.orthographic || cam.usePhysicalProperties){
                v.Pending=false;
                v.StopWindow(cam);
                return;
            }
            if(menuMaxEdge==0){
                v.StopWindow(cam);
                Queue(v,v.Width,v.Height,1);
                return;
            }
            if(v.Window==null)v.Window=new CameraWindow();
            bool allowCrop = cam.GetComponent<RenderStackStructure.Core.RenderStackBehavior>() == null &&
                             !Rendering.EftRenderStackBridge.TryFindCameraRenderer(cam, out _);
            var size=v.Window.Measure(v.Raw,out Rect uv,allowCrop);
            if(size.x<16 || size.y<16){v.Pending=false;v.StopWindow(cam);return;}
            v.VisibleSize=new Vector2(size.x/Mathf.Clamp(Mathf.Abs(uv.width),.0625f,1f),
                size.y/Mathf.Clamp(Mathf.Abs(uv.height),.0625f,1f));
            var plan=PortraitSampling.Size(size.x,size.y,uv.width,uv.height,menuMaxEdge,
                SystemInfo.maxTextureSize,SystemInfo.graphicsMemorySize,MultiPreviewActive);
            var rt=v.Texture;
            Queue(v,plan.x,plan.y,1,plan.y>3*v.VisibleSize.y);
            if(rt.filterMode!=FilterMode.Bilinear || rt.wrapMode!=TextureWrapMode.Clamp){
                rt.filterMode=FilterMode.Bilinear;rt.wrapMode=TextureWrapMode.Clamp;v.Changed=true;
            }
            v.Window.Present(cam,v.HiRes?rt.width/2:rt.width,v.HiRes?rt.height/2:rt.height);
        }
        internal static float Prepare(Camera cam, bool studio=true){
            if(cam==null)return 1f;
            int fCount=Time.frameCount;
            // A view can be rendered more than once during layout or costume changes.
            // It still owns just one set of buffers. Count distinct cameras only.
            if(previewFrameStamp!=fCount){
                previewCamerasLastFrame=previewFrameStamp==fCount-1?previewCamerasThisFrame:0;
                previewCamerasThisFrame=1;
                firstCamera=cam;
                previewFrameStamp=fCount;
            }else if(firstCamera!=cam || !studio || Rendering.RaidWorldReady.IsBattleRaid){
                previewCamerasThisFrame=2;
            }
            View v;
            if(!views.TryGetValue(cam,out v) && cam.targetTexture!=null && !cam.orthographic){
                var autoRt=cam.targetTexture;
                CameraImage matchedImg=null;
                foreach(var ci in Object.FindObjectsByType<CameraImage>(FindObjectsSortMode.None)){
                    if(ci!=null && ci.targetCamera==cam){matchedImg=ci;break;}
                }
                v=new View();v.Capture(matchedImg,autoRt);
                views[cam]=v;
            }else if(v!=null&&cam.targetTexture!=null&&v.Texture!=cam.targetTexture){
                var currentRt=cam.targetTexture;
                v.StopWindow(cam);
                v.Capture(v.Image,currentRt);
            }
            bool managed=v!=null&&v.Texture!=null&&v.Texture==cam.targetTexture;
            if(studio)ApplyStudio(cam,managed);else RestoreStudio(cam);
            if(!managed)return 1f;
            if(studio && !Rendering.RaidWorldReady.IsBattleRaid){
                MenuPreview(cam,v);
            }else{
                v.Pending=false;
                v.StopWindow(cam);
                // Retain the in-raid equipment preview policy.
                LivePreview(cam,v,studio);
            }
            // GFOutline adds a constant clip-Z displacement. Match the physical depth
            // separation of the loading portrait without moving the native camera plane
            // through the character. Orthographic depth is linear; perspective is 1/Z.
            float far=cam.farClipPlane,near=cam.nearClipPlane;
            float referenceNear=Mathf.Min(.7f,far*.1f);
            float depthRatio=(far-referenceNear)/(far-near);
            return cam.orthographic?depthRatio:depthRatio*near/referenceNear;
        }
        private static void LivePreview(Camera cam,View v,bool studio){
            float baseW=v.Width,baseH=v.Height;
            float scale=1f;
            if(MaxEdge>0){
                bool wardrobeOpen=WardrobeUI.Current!=null && WardrobeUI.Current.IsOpen;
                int configured=MaxEdge;
                bool multi=MultiPreviewActive;
                int hwMax=SystemInfo.maxTextureSize>0?Mathf.Min(SystemInfo.maxTextureSize,4096):4096;
                int capEdge=wardrobeOpen?Mathf.Min(configured,1680):(multi?Mathf.Min(configured,2160):Mathf.Min(configured,2560));
                int effectiveEdge=Mathf.Min(hwMax,capEdge);
                scale=Mathf.Min(1f,effectiveEdge/(float)Mathf.Max(v.Width,v.Height));
                if(v.Image!=null){
                    var displayed=DisplayPixels(v.Image.GetComponent<RectTransform>());
                    if(displayed.x>16f && displayed.y>16f){
                        var rawImg=v.Image.GetComponent<UnityEngine.UI.RawImage>();
                        // Prevent narrow uvRect crops from exploding deferred+TAA+Bloom RT pixel count to 15+ MP!
                        float minUv=wardrobeOpen?0.55f:0.35f;
                        float ssFactor=wardrobeOpen?1.25f:1.50f;
                        float uvW=rawImg!=null?Mathf.Max(minUv,Mathf.Abs(rawImg.uvRect.width)):1f;
                        float uvH=rawImg!=null?Mathf.Max(minUv,Mathf.Abs(rawImg.uvRect.height)):1f;
                        int dispW=Mathf.Max(1,Mathf.RoundToInt(displayed.x/uvW));
                        int dispH=Mathf.Max(1,Mathf.RoundToInt(displayed.y/uvH));
                        float rawW=dispW*ssFactor,rawH=dispH*ssFactor;
                        float edgeCap=Mathf.Min(1f,effectiveEdge/Mathf.Max(rawW,rawH));
                        float maxArea=(wardrobeOpen?0.52f:(multi?0.75f:0.60f))*effectiveEdge*effectiveEdge;
                        float areaCap=Mathf.Min(1f,Mathf.Sqrt(maxArea/Mathf.Max(1f,rawW*rawH)));
                        baseW=rawW;baseH=rawH;scale=Mathf.Min(edgeCap,areaCap);
                    }
                }
            }
            int width=Mathf.Max(1,Mathf.RoundToInt(baseW*scale)),height=Mathf.Max(1,Mathf.RoundToInt(baseH*scale));
            int aa=studio&&!cam.orthographic?1:v.Antialiasing;
            if(v.HiRes||v.Texture.width!=width||v.Texture.height!=height||v.Texture.antiAliasing!=aa){
                v.Changed=true;v.Texture.Release();
                DescribeSurface(v,width,height,aa,false);
                v.HiRes=false;
                v.Texture.filterMode=FilterMode.Bilinear;
                v.Texture.wrapMode=TextureWrapMode.Clamp;
                if(v.Texture.anisoLevel<4)v.Texture.anisoLevel=4;
                v.Texture.Create();
                cam.targetTexture=null;cam.targetTexture=v.Texture;
                cam.ResetAspect();
            }else if(v.Texture.filterMode!=FilterMode.Bilinear){
                v.Texture.filterMode=FilterMode.Bilinear;
                v.Texture.wrapMode=TextureWrapMode.Clamp;
            }
        }
        internal static void Restore(Camera cam){
            if(ReferenceEquals(cam,null))return;
            if(cam==null){PruneDeadCameras();return;}
            RestoreStudio(cam);
            View v;if(!views.TryGetValue(cam,out v))return;
            v.StopWindow(cam);
            v.Pending=false;
            if(!v.Changed||v.Texture==null||v.Texture!=cam.targetTexture)return;
            v.Changed=false;
            v.Texture.filterMode=v.Filter;v.Texture.wrapMode=v.Wrap;v.Texture.anisoLevel=v.Aniso;
            if(!v.HiRes && v.Texture.width==v.Width&&v.Texture.height==v.Height&&v.Texture.antiAliasing==v.Antialiasing)return;
            if(!Rendering.RaidWorldReady.IsBattleRaid && v.Image && Camera.current==cam){
                Queue(v,v.Width,v.Height,v.Antialiasing);
                return;
            }
            cam.targetTexture=null;
            v.Texture.Release();
            DescribeSurface(v,v.Width,v.Height,v.Antialiasing,false);
            v.HiRes=false;
            cam.targetTexture=v.Texture;cam.ResetAspect();
        }
        internal static void Reset(){
            foreach(var cam in new List<Camera>(studioStates.Keys))RestoreStudio(cam);
            foreach(var cam in new List<Camera>(views.Keys))Restore(cam);
            studioStates.Clear();views.Clear();known.Clear();baselineResolved=false;
            hasPending=false;
            previewFrameStamp=-1;previewCamerasThisFrame=previewCamerasLastFrame=0;firstCamera=null;
        }
    }
}
