using System;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // Sample the battle camera's own global colour function. No world colour pixels or
    // scene-dependent spatial effects enter the lookup strip.
    [HarmonyPatch(typeof(EFT.GameWorld),nameof(EFT.GameWorld.OnGameStarted))]
    internal static class RaidWorldReady
    {
        private static EFT.GameWorld playable;
        private static bool IsHideoutWorld(EFT.GameWorld w) =>
            w != null && w.TryCast<global::HideoutGameWorld>() != null;
        private static void Postfix(EFT.GameWorld __instance){
            playable=__instance;
            RaidProfilePump.Begin(__instance);
            if(__instance!=null && !IsHideoutWorld(__instance))
                WardrobeUI.Current?.ReleaseForBattleRaid();
        }
        internal static bool IsReady {
            get {
                var world=Comfort.Common.Singleton<EFT.GameWorld>.Instantiated?Comfort.Common.Singleton<EFT.GameWorld>.Instance:null;
                return world!=null && (world==playable || IsHideoutWorld(world));
            }
        }
        internal static bool IsBattleRaid {
            get {
                var world=Comfort.Common.Singleton<EFT.GameWorld>.Instantiated?Comfort.Common.Singleton<EFT.GameWorld>.Instance:null;
                return world!=null && world==playable && !IsHideoutWorld(world);
            }
        }
    }
    [HarmonyPatch(typeof(PrismEffects),"OnRenderImageInternal")]
    internal static class RaidColorHook
    {
        private static void Postfix(PrismEffects __instance){
            var active=RaidCameraColor.Active;if(active!=null&&__instance!=null)active.Observe(__instance,__instance.m_Material);
        }
    }
    internal sealed class RaidCameraColor : IDisposable
    {
        internal static RaidCameraColor Active;
        private const int N=32;
        private readonly string file;
        private Material process;
        private readonly Material meter;
        private RenderTexture meterTarget;
        private readonly MaterialPropertyBlock meterInput=new MaterialPropertyBlock();
        private bool meterPending;
        private Vector2 limits=new Vector2(.18f,1f),targetLimits=new Vector2(.18f,1f);
        private double limitTime=-1;
        // Last valid exposure measurement for this world. Reading this must not
        // advance the camera filter once per subject.
        internal float LocalWhitePoint => Live && UsesTone && meterValid && limitTime>=0 ? limits.y : 0f;
        private bool renderStackAutoExposure;
        internal float LocalKnee => renderStackAutoExposure && meterValid && UsesTone && Live ? limits.x : 0f;
        internal Vector2 HighlightRange(double now){
            // Tone ownership and a usable measurement are separate. In particular,
            // adaptive photographic operators cannot be replayed on a neutral strip.
            if(!meterValid || !UsesTone || !Live)return Vector2.zero;
            if(limitTime<0){limitTime=now;return limits;}
            limits=Vector2.LerpUnclamped(limits,targetLimits,Tarkov.CharacterRendering.TemporalResponse.Fraction(now-limitTime,.10f));
            limitTime=now;return limits;
        }
        private Texture2D neutral,saved;
        private RenderTexture lookup;
        private RenderTexture rsScratch;
        private Texture2D meterReadbackTex;
        private Material rsAutoexposureMat;
        private readonly MaterialPropertyBlock rsAutoexposureProps=new MaterialPropertyBlock();
        private RenderStackStructure.Core.ImageEffectContext rsCtx;
        private RenderStackStructure.Core.CameraRenderer rsCtxOwner;
        private RenderStackStructure.Core.FeatureContext rsCtxFeature;
        private int missedSamples;
        // One dropped sample should not cause a flash. After ~1 s without
        // measurements, let the host tone mapper handle the shoulder alone.
        private void MissMeter(){
            if(meterValid && ++missedSamples>=3){
                meterValid=false;
                limitTime=-1;
            }
        }
        private void ClearRenderStackSample(){
            meterValid=lutValid=UsesTone=renderStackAutoExposure=false;
            limitTime=-1;
        }
        private double next,nextSave,bakedAt=-1,queuedAt=-1,savedAt=-1;
        internal bool Watching;
        private bool pending,disposed,rsBakeFailed,prismBakeFailed,meterFailed,storeFailed,lutValid,meterValid;
        private Camera witnessed;
        private PrismEffects cachedEffect;
        private Camera cachedEffectCam;
        private readonly Action<AsyncGPUReadbackRequest> readMeterCb,storeCb;
        internal bool UsesTone {get;private set;}

        private EFT.GameWorld witnessWorld;
        internal bool Live {
            get{
                return RaidWorldReady.IsBattleRaid && lutValid && lookup!=null && lookup.IsCreated() &&
                    witnessed!=null && EFT.CameraControl.CameraManager.Exist &&
                    Gfl2Ref.Same(witnessed,EFT.CameraControl.CameraManager.Instance.Camera) &&
                    Gfl2Ref.Same(witnessWorld,Comfort.Common.Singleton<EFT.GameWorld>.Instance);
            }
        }
        private readonly CommandBuffer cmd=new CommandBuffer{name="Sample battlefield exposure and colour"};
        private readonly bool[] enabledSpatial=new bool[SpatialKeywords.Length];
        private static readonly string[] SpatialKeywords={"PRISM_SIMPLE_BLOOM","PRISM_HDR_BLOOM","PRISM_USE_STABLEBLOOM","PRISM_USE_BLOOM","PRISM_BLOOM_SCREENBLEND","PRISM_UIBLUR","PRISM_DOF_LOWSAMPLE","PRISM_DOF_MEDSAMPLE","PRISM_DOF_USENEARBLUR","PRISM_USE_NIGHTVISION","_AOCUTOFF_ON","_SOURCE_GBUFFER"};
        private static readonly string[] SpatialStrength={"_BloomIntensity","_DirtIntensity","_VignetteIntensity","_FogIntensity","_GrainIntensity","_ChromaticIntensity","_SharpenAmount","_DofRadius","_DofUseLerp","_SunWeight","_AOIntensity","useNoise","useNightVision"};
        private static readonly string[] BlackInputs={"_Bloom1","_Bloom2","_Bloom3","_Bloom4","_BloomAcc","_RaysTexture","_DirtTex","_GrainTex","_BlurredScreenTex"};
        internal RaidCameraColor(Tarkov.CharacterRendering.SharedRenderShaders shaders){
            meter=new Material(shaders.ExposureHeadroom);
            readMeterCb=ReadMeter;storeCb=Store;
            file=Path.Combine(BepInEx.Paths.CachePath,"gfl2-destroyer-battle-colour-v1-"+QualitySettings.activeColorSpace+".bin");Active=this;
            try{
                if(File.Exists(file)&&new FileInfo(file).Length==N*N*N*8){
                    var data=File.ReadAllBytes(file);saved=new Texture2D(N*N,N,TextureFormat.RGBAHalf,false,true);
                    Gfl2Bool.LoadRawTextureData(saved,data);saved.Apply(false,true);saved.name="Last battlefield exposure and colour";
                }
            }catch(Exception){}
        }
        internal Texture ForPreview(bool live){
            if(live && !Live)return null;
            return lutValid && lookup!=null?(Texture)lookup:saved;
        }
        private void ResetWitnessState(Camera cam,EFT.GameWorld world){
            witnessed=cam;witnessWorld=world;
            lutValid=false;meterValid=false;UsesTone=false;
            limits=new Vector2(.18f,1f);targetLimits=new Vector2(.18f,1f);limitTime=-1;
            rsBakeFailed=false;prismBakeFailed=false;meterFailed=false;
            renderStackAutoExposure=false;
            missedSamples=0;
        }
        private void ApplyMeterSample(float k,float w){
            if(!UsesTone || !Live)return;
            if(!RaidExposure.TryResolve(k,w,QualitySettings.activeColorSpace==ColorSpace.Gamma,out float white)){
                MissMeter();
                return;
            }
            missedSamples=0;
            targetLimits=new Vector2(k,white);
            if(!meterValid){limits=targetLimits;limitTime=Time.unscaledTimeAsDouble;}
            meterValid=true;
        }
        private void RecordMeter(bool tone){
            // Keep the live inventory LUT. Source lighting needs no GPU readback
            // and no separate luminance remap on the character.
            if(!tone || BattleLighting.UseSourceLighting){meterValid=false;limitTime=-1;return;}
            bool gamma=QualitySettings.activeColorSpace==ColorSpace.Gamma;
            meterInput.SetTexture("_MainTex",lookup);
            meterInput.SetVector("_FinalTint",new Vector4(gamma?1:0,gamma?.74f:Mathf.GammaToLinearSpace(.74f),gamma?.96f:Mathf.GammaToLinearSpace(.96f),0));
            cmd.SetRenderTarget(meterTarget);cmd.SetViewport(new Rect(0,0,1,1));
            cmd.DrawProcedural(Matrix4x4.identity,meter,0,MeshTopology.Triangles,3,1,meterInput);
        }
        private void TryMeasureHeadroom(){
            if(!UsesTone || BattleLighting.UseSourceLighting)return;
            if(meterTarget==null||!meterTarget.IsCreated()){MissMeter();return;}
            var prev=RenderTexture.active;
            try{
                if(meterReadbackTex==null)
                    meterReadbackTex=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true){name="Character exposure headroom CPU"};
                RenderTexture.active=meterTarget;
                meterReadbackTex.ReadPixels(new Rect(0,0,1,1),0,0,false);
                var px=meterReadbackTex.GetPixel(0,0);
                meterFailed=false;
                ApplyMeterSample(px.r,px.g);
            }catch(Exception ex){
                MissMeter();
                if(!meterFailed)Plugin.Log?.LogWarning("Battlefield exposure headroom readback unavailable: "+ex.Message);
                meterFailed=true;
            }finally{RenderTexture.active=prev;}
        }
        private void EnsureLutTargets(){
            if(neutral!=null)return;
            neutral=new Texture2D(N*N,N,TextureFormat.RGBAHalf,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var image=new Color[N*N*N];
            for(int b=0;b<N;b++)for(int g=0;g<N;g++)for(int r=0;r<N;r++){
                float scale=2f/((N-1)*(N-1));
                image[g*N*N+b*N+r]=new Color(r*r*scale,g*g*scale,b*b*scale,1);
            }
            neutral.SetPixels(image);neutral.Apply(false,true);
            lookup=new RenderTexture(N*N,N,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Battlefield exposure and colour",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};lookup.Create();
            meterTarget=new RenderTexture(1,1,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){name="Character exposure headroom"};meterTarget.Create();
            rsScratch=new RenderTexture(N*N,N,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Battlefield RS colour scratch",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};rsScratch.Create();
        }
        private void Prepare(Shader sh){
            if(process==null||process.shader!=sh){if(process!=null)Object.Destroy(process);process=new Material(sh);}
            EnsureLutTargets();
        }
        internal void ObserveRenderStack(Camera cam){
            if(!Watching||disposed||cam==null||Time.unscaledTimeAsDouble<next||!EFT.CameraControl.CameraManager.Exist||!RaidWorldReady.IsBattleRaid)return;
            if(!WardrobeIl2CppCompat.SameNative(cam,EFT.CameraControl.CameraManager.Instance.Camera) || Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer==null)return;
            var world=Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            bool first=!WardrobeIl2CppCompat.SameNative(witnessed,cam)||!WardrobeIl2CppCompat.SameNative(witnessWorld,world);
            if(Live && world.MainPlayer.IsInventoryOpened)return;
            if(!EftRenderStackBridge.TryFindCameraRenderer(cam,out var cr) || cr==null){
                if(!first && renderStackAutoExposure){
                    next=Time.unscaledTimeAsDouble+.35;
                    MissMeter();
                }
                return;
            }
            var imgEffects=cr._imageEffects;
            var list=imgEffects!=null?imgEffects._imageEffects:null;
            if(list==null || list.Count==0){ClearRenderStackSample();return;}

            var old=RenderTexture.active;
            string curEffect="init";
            try{
                next=Time.unscaledTimeAsDouble+.35;
                if(first)ResetWitnessState(cam,world);
                EnsureLutTargets();
                if(rsCtx==null || !WardrobeIl2CppCompat.SameNative(rsCtxOwner,cr) || !WardrobeIl2CppCompat.SameNative(rsCtxFeature,cr._context)){
                    rsCtxOwner=cr;
                    rsCtxFeature=cr._context;
                    rsCtx=new RenderStackStructure.Core.ImageEffectContext(cr._context,cmd,imgEffects._injectionPoint);
                }

                cmd.Clear();
                cmd.Blit(neutral,rsScratch);
                RenderTexture curSrc=rsScratch,curDst=lookup;
                bool bakedTone=false,exposureReady=true,appliedExposure=false;
                int appliedCount=0;
                System.Collections.Generic.List<string> appliedNames=!lutValid?new System.Collections.Generic.List<string>(6):null;

                int n=list.Count;
                for(int i=0;i<n;i++){
                    var eff=list[i];
                    if(eff==null || !eff.IsEnabled)continue;

                    var ae=eff.TryCast<RenderStackStructure.ImageEffects.AutoexposureStructure.Autoexposure>();
                    if(ae!=null){
                        curEffect="Autoexposure";
                        var compMat=ae._composeMaterial;
                        var adaptTex=ae._adaptationTex;
                        if(compMat!=null && compMat.shader!=null && adaptTex!=null && adaptTex.IsCreated() && curSrc!=null && curDst!=null){
                            if(rsAutoexposureMat==null || rsAutoexposureMat.shader!=compMat.shader){
                                if(rsAutoexposureMat!=null)Object.Destroy(rsAutoexposureMat);
                                rsAutoexposureMat=new Material(compMat.shader);
                            }
                            rsAutoexposureMat.CopyPropertiesFromMaterial(compMat);
                            rsAutoexposureMat.shaderKeywords=compMat.shaderKeywords;
                            rsAutoexposureMat.SetTexture(RenderStackStructure.ImageEffects.AutoexposureStructure.Autoexposure.BrightnessTextureId,adaptTex);
                            rsAutoexposureProps.Clear();
                            RenderStackStructure.Utils.RenderStackUtils.BlitFullscreenTriangle(cmd,curSrc,curDst,rsAutoexposureMat,rsAutoexposureProps,0);
                            var tmp=curSrc;curSrc=curDst;curDst=tmp;
                            appliedCount++;
                            appliedExposure=true;
                            appliedNames?.Add("Autoexposure");
                        }else exposureReady=false;
                        continue;
                    }

                    var tm=eff.TryCast<RenderStackStructure.ImageEffects.TonemappingStructure.Tonemapping>();
                    if(tm!=null){
                        curEffect="Tonemapping";
                        rsCtx.Prepare(curSrc,curDst);
                        if(tm.Render(rsCtx)==RenderStackStructure.Core.RenderResult.Execute){
                            bakedTone=true;
                            var tmp=curSrc;curSrc=curDst;curDst=tmp;
                            appliedCount++;
                            appliedNames?.Add("Tonemapping("+(tm._profile!=null?tm._profile.TonemapType.ToString():"?")+")");
                        }
                        continue;
                    }

                    var pt=eff.TryCast<RenderStackStructure.ImageEffects.PhotographicTonemapperStructure.PhotographicTonemapper>();
                    if(pt!=null){
                        curEffect="PhotographicTonemapper";
                        var mode=pt.Mode;
                        if(mode!=RenderStackStructure.ImageEffects.PhotographicTonemapperStructure.Mode.AdaptiveReinhard &&
                           mode!=RenderStackStructure.ImageEffects.PhotographicTonemapperStructure.Mode.AdaptiveReinhardAutoWhite){
                            rsCtx.Prepare(curSrc,curDst);
                            if(pt.Render(rsCtx)==RenderStackStructure.Core.RenderResult.Execute){
                                bakedTone=true;
                                var tmp=curSrc;curSrc=curDst;curDst=tmp;
                                appliedCount++;
                                appliedNames?.Add("PhotographicTonemapper("+mode+")");
                            }
                        }
                        continue;
                    }

                    var cc=eff.TryCast<RenderStackStructure.ImageEffects.ColorCorrectionStructure.ColorCorrection>();
                    if(cc!=null){
                        curEffect="ColorCorrection";
                        rsCtx.Prepare(curSrc,curDst);
                        if(cc.Render(rsCtx)==RenderStackStructure.Core.RenderResult.Execute){
                            var tmp=curSrc;curSrc=curDst;curDst=tmp;
                            appliedCount++;
                            appliedNames?.Add("ColorCorrection");
                        }
                        continue;
                    }

                    string effTypeName=EftRenderStackBridge.GetIl2CppTypeName(eff);
                    if(effTypeName=="ColorCorrectionLut" || effTypeName=="ColorCorrectionCurves" || effTypeName=="BrightnessContrastGamma"){
                        curEffect=effTypeName;
                        rsCtx.Prepare(curSrc,curDst);
                        if(eff.Render(rsCtx)==RenderStackStructure.Core.RenderResult.Execute){
                            var tmp=curSrc;curSrc=curDst;curDst=tmp;
                            appliedCount++;
                            appliedNames?.Add(effTypeName);
                        }
                        continue;
                    }
                }

                curEffect="finalize";
                // An active but uninitialized exposure pass would meter unexposed
                // colours and overwrite the last valid LUT. Retry on the next sample.
                if(!exposureReady){MissMeter();return;}
                if(appliedCount==0){ClearRenderStackSample();return;}
                if(!WardrobeIl2CppCompat.SameNative(curSrc,lookup))
                    cmd.Blit(curSrc,lookup);

                RecordMeter(bakedTone);
                Graphics.ExecuteCommandBuffer(cmd);
                if(!bakedTone || appliedExposure!=renderStackAutoExposure){meterValid=false;limitTime=-1;}
                renderStackAutoExposure=appliedExposure;
                bool initialLut=!lutValid;
                witnessed=cam;witnessWorld=world;UsesTone=bakedTone;lutValid=true;
                rsBakeFailed=false;
                bakedAt=Time.unscaledTimeAsDouble;
                if(initialLut)Plugin.Log.LogInfo("Using RenderStack battlefield colour settings for inventory: tone="+UsesTone+", colorSpace="+QualitySettings.activeColorSpace+", chain=["+string.Join(" -> ",appliedNames)+"]");
            }catch(Exception ex){
                MissMeter();
                if(!rsBakeFailed)Plugin.Log.LogWarning("RenderStack battlefield camera colour unavailable ("+curEffect+"): "+ex);
                rsBakeFailed=true;
                next=Time.unscaledTimeAsDouble+1;
                return;
            }
            finally{RenderTexture.active=old;}

            if(UsesTone)TryMeasureHeadroom();
            if(!pending && !storeFailed && Gfl2Bool.SupportsAsyncGPUReadback() && Time.unscaledTimeAsDouble>=nextSave){
                nextSave=Time.unscaledTimeAsDouble+20;RememberLatest();
            }
        }
        internal void Observe(PrismEffects effect,Material original){
            if(!Watching||disposed||original==null||Time.unscaledTimeAsDouble<next||!EFT.CameraControl.CameraManager.Exist||!RaidWorldReady.IsBattleRaid)return;
            if(!WardrobeIl2CppCompat.SameNative(effect,cachedEffect) || cachedEffectCam==null){cachedEffect=effect;cachedEffectCam=effect.GetComponent<Camera>();}
            var cam=cachedEffectCam;if(!Gfl2Ref.Same(cam,EFT.CameraControl.CameraManager.Instance.Camera) || Comfort.Common.Singleton<EFT.GameWorld>.Instance.MainPlayer==null)return;
            var world=Comfort.Common.Singleton<EFT.GameWorld>.Instance;
            bool first=!Gfl2Ref.Same(witnessed,cam)||!Gfl2Ref.Same(witnessWorld,world);
            if(!first && prismBakeFailed)return;
            if(Live && world.MainPlayer.IsInventoryOpened)return;
            var old=RenderTexture.active;
            try{
                next=Time.unscaledTimeAsDouble+.35;
                if(first)ResetWitnessState(cam,world);
                Prepare(original.shader);
                process.CopyPropertiesFromMaterial(original);process.shaderKeywords=original.shaderKeywords;
                foreach(var name in SpatialStrength)process.SetFloat(name,0);
                foreach(var name in BlackInputs)process.SetTexture(name,Texture2D.blackTexture);
                process.SetTexture("_AOTex",Texture2D.whiteTexture);
                if(effect.useExposure && effect.AdaptationTexture!=null)process.SetTexture("_BrightnessTexture",effect.AdaptationTexture);
                cmd.Clear();
                for(int i=0;i<SpatialKeywords.Length;i++){
                    string key=SpatialKeywords[i];enabledSpatial[i]=Shader.IsKeywordEnabled(key);
                    process.DisableKeyword(key);if(enabledSpatial[i])cmd.DisableShaderKeyword(key);
                }
                cmd.Blit(neutral,lookup,process,0);
                for(int i=0;i<SpatialKeywords.Length;i++)if(enabledSpatial[i])cmd.EnableShaderKeyword(SpatialKeywords[i]);
                RecordMeter(effect.useTonemap);
                Graphics.ExecuteCommandBuffer(cmd);
                witnessed=cam;witnessWorld=world;UsesTone=effect.useTonemap;lutValid=true;
                if(!UsesTone || renderStackAutoExposure){meterValid=false;limitTime=-1;}
                renderStackAutoExposure=false;
                bakedAt=Time.unscaledTimeAsDouble;
                if(first)Plugin.Log.LogInfo("Using battlefield colour settings for inventory: tone="+effect.useTonemap+" "+effect.tonemapType+", exposure="+effect.useExposure+", gamma="+effect.useGammaCorrection+", LUT="+effect.useLut);
            }catch(Exception ex){prismBakeFailed=true;Plugin.Log.LogWarning("Battlefield camera colour unavailable: "+ex.Message);return;}
            finally{RenderTexture.active=old;}

            TryMeasureHeadroom();
            if(!pending && !storeFailed && Gfl2Bool.SupportsAsyncGPUReadback() && Time.unscaledTimeAsDouble>=nextSave){
                nextSave=Time.unscaledTimeAsDouble+20;RememberLatest();
            }
        }
        private void ReadMeter(AsyncGPUReadbackRequest request){
            meterPending=false;if(disposed||!Gfl2Bool.TryReadbackFloats(request,out var values)||values.Length<2)return;
            ApplyMeterSample(values[0],values[1]);
        }
        internal void RememberLatest(){
            if(pending||storeFailed||!lutValid||lookup==null||savedAt>=bakedAt||!Gfl2Bool.SupportsAsyncGPUReadback())return;
            try{pending=true;queuedAt=bakedAt;AsyncGPUReadback.Request(lookup,0,storeCb);}
            catch(Exception ex){pending=false;storeFailed=true;Plugin.Log?.LogWarning("Battlefield colour cache save unavailable: "+ex.Message);}
        }
        private void Store(AsyncGPUReadbackRequest request){
            pending=false;if(disposed||!Gfl2Bool.TryReadbackBytes(request,out var copy)||copy.Length!=N*N*N*8)return;
            try{
                AsyncFileReplace.Enqueue(file,copy,null,"CameraColor");
                savedAt=queuedAt;
            }catch(IOException){}
        }
        public void Dispose(){
            try{
                if(lutValid && lookup!=null && !storeFailed && bakedAt>savedAt && Gfl2Bool.SupportsAsyncGPUReadback()){
                    try{
                        var last=AsyncGPUReadback.Request(lookup,0);last.WaitForCompletion();
                        if(Gfl2Bool.TryReadbackBytes(last,out var data) && data.Length==N*N*N*8){
                            AsyncFileReplace.FlushPathSync(file,data,null,"CameraColor");
                            savedAt=bakedAt;
                        }
                    }
                    catch(Exception){}
                }else{
                    AsyncFileReplace.FlushPathSync(file);
                }
            }finally{
                disposed=true;if(Gfl2Ref.Same(Active,this))Active=null;
                cmd.Release();
                if(meter!=null)Object.Destroy(meter);
                if(meterTarget!=null){meterTarget.Release();Object.Destroy(meterTarget);}
                if(process!=null)Object.Destroy(process);
                if(rsScratch!=null){rsScratch.Release();Object.Destroy(rsScratch);}
                if(meterReadbackTex!=null)Object.Destroy(meterReadbackTex);
                if(rsAutoexposureMat!=null)Object.Destroy(rsAutoexposureMat);
                rsCtx=null;rsCtxOwner=null;rsCtxFeature=null;
                if(neutral!=null)Object.Destroy(neutral);
                if(saved!=null)Object.Destroy(saved);
                if(lookup!=null){lookup.Release();Object.Destroy(lookup);}
            }
        }
    }
}
