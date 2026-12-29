using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // Per-camera targets and material instances. The passes, lookup layout, bloom pyramid,
    // fog units and GTAO dispatch sizes follow the CN 4.0.5136 PC render assembly.
    internal sealed class SourcePostFrame : IDisposable
    {
        private readonly NativeLibrary library;
        private readonly Material opaque,uber,final,prepare,bloomSetup,bloomDown,temporal;
        private readonly bool world;
        private readonly Material gradeBlend;
        private readonly Material[] grades;
        private readonly MaterialPropertyBlock gradeProperties=new MaterialPropertyBlock();
        private RenderTexture gradeScratch;
        private int gradeScratchIdleFrames;
        private readonly Material[] bloomUp=new Material[3];
        private readonly Material shaftDown,shaftAdd,shaftMask,sceneDecode;
        private readonly Material[] shaftBlur=new Material[3];
        private RenderTexture shaftA,shaftB,shaftRaw,shaftWorld,shaftMix;
        private Vector3 shaftSun;private bool worldShaft;
        private readonly RenderTexture[] down=new RenderTexture[5],up=new RenderTexture[3];
        private readonly Vector4[] heightFog=new Vector4[4];
        private readonly Dictionary<string,Color> black=new Dictionary<string,Color>();
        private RenderTexture aoMain,aoHorizontal,aoFinal;
        private readonly RenderTexture[] historyColor=new RenderTexture[2],historyLum=new RenderTexture[2],historyDepth=new RenderTexture[2];
        private int previousFrame=-2,writeIndex;private string previousProfile;
        private Vector3 previousPosition;private Quaternion previousRotation;
        private float previousFov;private Matrix4x4 previousViewProjection;
        private readonly Mesh fullscreen,fullscreenCullSafe;
        internal RenderTexture OpaqueColor,Straight,Graded,Output;
        private static readonly int DepthInput=Shader.PropertyToID("_DepthTexture");
        private static void BindCameraDepth(CommandBuffer cb,ComputeShader shader,int kernel,Camera camera){
            if(camera.actualRenderingPath==RenderingPath.DeferredShading){
                cb.SetComputeTextureParam(shader,kernel,DepthInput,BuiltinRenderTextureType.ResolvedDepth);
            }else if(camera.targetTexture!=null && camera.targetTexture.depth>0 && camera.targetTexture.antiAliasing==1){
                cb.SetComputeTextureParam(shader,kernel,DepthInput,camera.targetTexture,0,RenderTextureSubElement.Depth);
            }else{
                cb.SetComputeTextureParam(shader,kernel,DepthInput,BuiltinRenderTextureType.Depth);
            }
        }
        private bool warnedAO;
        internal bool UsedAO,UsedBloom,UsedFog,UsedTemporal,UsedShaft;
        internal string ActiveProfile;
        // Keep original exposure, grade, ramps and any user LUT. A live host tonemapper
        // must receive scene-referred colour rather than already display-mapped shadows.
        internal bool SceneReferred,HostBloom;
        private readonly ShadowTransitionHistory edgeHistory;
        internal RenderTexture EdgeResult {get;private set;}
        internal SourcePostFrame(NativeLibrary source,bool world)
        {
            if(world)edgeHistory=new ShadowTransitionHistory(source.Host.ShadowEdgeHistory);
            this.world=world;library=source;var set=source.Environments;
            if(world){
                gradeBlend=new Material(source.Host.AddColor);grades=new Material[set.Grades.Count];
                for(int i=0;i<grades.Length;i++)grades[i]=new Material(set.Uber);
            }
            opaque=new Material(set.Opaque);uber=new Material(set.Uber);final=new Material(set.Final);
            prepare=new Material(source.Prepare);
            bloomSetup=new Material(set.Bloom);bloomDown=new Material(set.Bloom);
            if(!world){
                temporal=new Material(set.Temporal);
                shaftDown=new Material(set.Shaft);shaftAdd=new Material(set.Shaft);shaftMask=new Material(source.Prepare);sceneDecode=new Material(source.ColorTransfer);
                for(int i=0;i<3;i++)shaftBlur[i]=new Material(set.Shaft);
            }
            var quadVertices=new[]{new Vector3(-1,-1,0),new Vector3(-1,1,0),new Vector3(1,-1,0),new Vector3(1,1,0)};
            fullscreen=new Mesh{name="Destroyer native post quad"};
            fullscreen.vertices=quadVertices;
            // DrawMesh uses Unity's RT-adjusted identity projection. The top vertex
            // consequently takes UV 1 on this D3D path, just like its Blit passes.
            // Use CW screen winding (0,2,1 / 2,3,1) after RT Y-flip for Cull-Off passes,
            // and a double-sided companion mesh for Cull-Back passes (UberPost / FinalPost / TAA) so
            // hardware backface culling discards the back pair at triangle setup (0 overdraw)
            // while guaranteeing 100% rasterization regardless of D3D11 invertCulling state.
            float top=1f;
            var quadUvs=new[]{new Vector2(0,1f-top),new Vector2(0,top),new Vector2(1,1f-top),new Vector2(1,top)};
            fullscreen.uv=quadUvs;
            fullscreen.triangles=new[]{0,2,1,2,3,1};fullscreen.UploadMeshData(true);
            fullscreenCullSafe=new Mesh{name="Destroyer native post quad (cull-safe)"};
            fullscreenCullSafe.vertices=quadVertices;
            fullscreenCullSafe.uv=quadUvs;
            fullscreenCullSafe.triangles=new[]{0,2,1,2,3,1,0,1,2,2,1,3};fullscreenCullSafe.UploadMeshData(true);
            for(int i=0;i<3;i++)bloomUp[i]=new Material(set.Bloom);
        }
        private static void Keyword(Material m,string key,bool on){if(on)m.EnableKeyword(key);else m.DisableKeyword(key);}
        internal void CaptureShaftInput(CommandBuffer cb,Camera camera,SourceEnvironment scene,Vector3 direction,int w,int h,Mesh triangle){
            worldShaft=false;UsedShaft=false;
            if(world||scene.post.shaftIntensity<=0f)return;
            shaftSun=camera.WorldToViewportPoint(camera.transform.position-direction*10000f);
            if(shaftSun.z>=0||shaftSun.x<-.5f||shaftSun.x>1.5f||shaftSun.y<-.5f||shaftSun.y>1.5f)return;
            Target(ref shaftRaw,w,h,RenderTextureFormat.ARGBHalf,"source shaft world feed");cb.Blit(BuiltinRenderTextureType.CameraTarget,shaftRaw);
            if(QualitySettings.activeColorSpace==ColorSpace.Gamma){
                Target(ref shaftWorld,w,h,RenderTextureFormat.ARGBHalf,"linear world shaft feed");
                sceneDecode.SetTexture("_MainTex",shaftRaw);sceneDecode.SetVector("_FinalTint",Vector4.zero);
                cb.SetRenderTarget(shaftWorld);cb.SetViewport(new Rect(0,0,w,h));cb.DrawMesh(triangle,Matrix4x4.identity,sceneDecode,0,0);
            }
            worldShaft=true;
        }
        private void RecordShaft(CommandBuffer cb,AuthoredPost p,RenderTexture coverage,Mesh triangle){
            UsedShaft=worldShaft;
            if(!worldShaft)return;
            int w=Straight.width,h=Straight.height;int shift=Mathf.Clamp(p.shaftScale,0,5);
            Target(ref shaftA,w>>shift,h>>shift,RenderTextureFormat.ARGBHalf,"source shaft A");
            Target(ref shaftB,w>>shift,h>>shift,RenderTextureFormat.ARGBHalf,"source shaft B");
            Target(ref shaftMix,w,h,RenderTextureFormat.ARGBHalf,"source surface plus shaft");
            var pos=new Vector4(shaftSun.x,shaftSun.y,shaftSun.z,1);
            var tint=new Vector4(p.shaftTint[0],p.shaftTint[1],p.shaftTint[2],p.shaftThreshold);
            var strength=new Vector4(p.shaftDepth,p.shaftIntensity,1,p.shaftMax);
            shaftDown.SetVector("_LightShaftParams1",pos);shaftDown.SetVector("_LightShaftParams2",tint);shaftDown.SetVector("_LightShaftParams3",strength);
            cb.Blit(QualitySettings.activeColorSpace==ColorSpace.Gamma?shaftWorld:shaftRaw,shaftA,shaftDown,0);
            var last=shaftA;var next=shaftB;
            for(int j=0;j<3;j++){
                var m=shaftBlur[j];m.SetVector("_LightShaftParams1",pos);m.SetVector("_LightShaftParams2",tint);m.SetVector("_LightShaftParams3",strength);
                m.SetVector("_LightShaftParams4",new Vector4(p.shaftSamples,j*p.shaftDistance,j,p.shaftBase));cb.Blit(last,next,m,1);
                var swap=last;last=next;next=swap;
            }
            cb.Blit(Straight,shaftMix);shaftAdd.SetTexture("_LightShaft_Texture",last);cb.Blit(last,shaftMix,shaftAdd,2);
            shaftMask.SetTexture("_MainTex",shaftMix);shaftMask.SetTexture("_Specularmap",coverage);shaftMask.SetVector("_FinalTint",new Vector4(0,1,0,0));
            cb.SetRenderTarget(Straight);cb.SetViewport(new Rect(0,0,w,h));cb.DrawMesh(triangle,Matrix4x4.identity,shaftMask,0,0);
        }
        private static void Drop(ref RenderTexture t){if(t!=null){t.Release();Object.Destroy(t);t=null;}}
        private static void Target(ref RenderTexture t,int w,int h,RenderTextureFormat format,string name,bool rw=false,int samples=1,int depth=0)
        {
            w=Mathf.Max(1,w);h=Mathf.Max(1,h);
            if(t!=null&&t.width==w&&t.height==h&&t.antiAliasing==samples&&t.IsCreated())return;
            Drop(ref t);
            t=new RenderTexture(w,h,depth,format,RenderTextureReadWrite.Linear){
                name="Destroyer "+name,antiAliasing=samples,enableRandomWrite=rw,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            if(!t.Create())throw new NotSupportedException("Cannot create native "+name);
        }
        private static Vector4 ZParams(Camera c)
        {
            float ratio=c.farClipPlane/c.nearClipPlane;
            float x=Gfl2Bool.UsesReversedZBuffer()?ratio-1f:1f-ratio;
            float y=Gfl2Bool.UsesReversedZBuffer()?1f:ratio;
            return new Vector4(x,y,x/c.farClipPlane,y/c.farClipPlane);
        }
        internal RenderTexture OpaquePass(CommandBuffer cb,Camera cam,SourceEnvironment scene,RenderTexture lit,RenderTexture normals,bool depthReady)
        {
            ActiveProfile=scene.post.name;var p=scene.post;var shader=library.Environments.Gtao;
            // In raids EFT's own deferred AO (composited via ProtectSurfaceAO) + GFL2 vertex/ILM AO
            // already shade contact creases; skipping redundant full-screen GTAO compute dispatches
            // in raids and multi-avatar squad previews eliminates 3 compute passes + UAV barriers per frame.
            bool allowComputeAO=!world && !PreviewResources.LoadingOrMultiPreviewActive;
            UsedAO=allowComputeAO&&depthReady&&p.ao>0f&&shader!=null&&SystemInfo.supportsComputeShaders&&
                Gfl2Bool.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8)&&Gfl2Bool.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32);
            if(allowComputeAO&&depthReady&&p.ao>0&&!UsedAO&&!warnedAO){warnedAO=true;Plugin.Log.LogWarning("This backend cannot dispatch the original PC GTAO kernels.");}
            UsedFog=!world&&(p.fogLinear||p.fogHeightEnabled);
            if(!UsedAO&&!UsedFog)return lit;
            int w=lit.width,h=lit.height;Target(ref OpaqueColor,w,h,RenderTextureFormat.ARGBHalf,"opaque source effects",false,lit.antiAliasing);
            var projection=GL.GetGPUProjectionMatrix(cam.projectionMatrix,true);
            if(UsedAO)RecordAO(cb,shader,cam,projection,normals,p,w,h);
            Keyword(opaque,"_SSAO",UsedAO);Keyword(opaque,"_MRT",true);
            Keyword(opaque,"_EXPONENTIAL_HEIGHT_FOG_OPAQUE_POST",UsedFog&&p.fogHeightEnabled);
            Keyword(opaque,"_LINEAR_FOG_ONLY",UsedFog&&p.fogLinear&&!p.fogHeightEnabled);
            opaque.SetTexture("_CameraColorTexture",lit);opaque.SetTexture("_CameraColorTextureExt",normals);
            if(UsedAO){opaque.SetTexture("_ScreenSpaceOcclusionTexture",aoFinal);opaque.SetFloat("_AOIntensity",p.ao);}
            opaque.SetMatrix("_ViewProjInv",(projection*cam.worldToCameraMatrix).inverse);
            float span=Mathf.Max(.0001f,p.fogFar-p.fogNear);
            opaque.SetVector("_GFFogParams",p.fogLinear?new Vector4(0,1,1f/span,-p.fogNear/span):new Vector4(0,1,-1,-100000));
            opaque.SetVector("_GFFogColor",SourceEnvironments.Rgb(p.fogColor).linear);
            opaque.SetVector("_GlobalSceneColor",Color.white);opaque.SetFloat("_GlobalSceneColorWeight",0f);
            if(p.fogHeightEnabled){
                float baseH=p.fogHeight*100,secondH=baseH+p.fogHeightOffset*100;
                float hLimit=float.MaxValue;if(p.fogDensity>0)hLimit=baseH+65536f;
                if(p.fogSecondDensity>0)hLimit=Mathf.Min(hLimit,secondH+65536f);
                float cameraH=Mathf.Min(cam.transform.position.y*100,hLimit);
                float f1=p.fogFalloff/1000f,f2=p.fogSecondFalloff/1000f;
                float d1=p.fogDensity/1000f,d2=p.fogSecondDensity/1000f;
                heightFog[0]=new Vector4(d1*Mathf.Pow(2f,Mathf.Clamp(-f1*(cameraH-baseH),-125f,126f)),f1,hLimit,p.fogStart*100f);
                heightFog[1]=new Vector4(d2*Mathf.Pow(2f,Mathf.Clamp(-f2*(cameraH-secondH),-125f,126f)),f2,d2,secondH);
                heightFog[2]=new Vector4(d1,baseH,1,0);
                Color tint=SourceEnvironments.Rgb(p.fogScatter).linear;heightFog[3]=new Vector4(tint.r,tint.g,tint.b,1f-p.fogMax);
                opaque.SetVectorArray("_ExponentialHeightFogParameters",heightFog);
            }
            cb.Blit(lit,OpaqueColor,opaque,0);return OpaqueColor;
        }
        private void RecordAO(CommandBuffer cb,ComputeShader cs,Camera cam,Matrix4x4 proj,RenderTexture extra,AuthoredPost p,int w,int h)
        {
            int f=Mathf.Max(1,p.aoScale),sw=(w+f-1)/f,sh=(h+f-1)/f;
            Target(ref aoMain,sw,sh,RenderTextureFormat.ARGB32,"GTAO horizons",true);
            Target(ref aoHorizontal,w,sh,RenderTextureFormat.ARGB32,"GTAO horizontal",true);
            Target(ref aoFinal,w,h,RenderTextureFormat.R8,"GTAO vertical",true);
            int a=cs.FindKernel("GTAOMain"),b=cs.FindKernel("BlurHorizontalMain"),c=cs.FindKernel("BlurVerticalMain");
            cb.SetComputeIntParam(cs,"_FrameIndex",world?0:Time.frameCount%64);
            cb.SetComputeIntParam(cs,"_DownsamplingFactor",f);
            cb.SetComputeVectorParam(cs,"_TextureSize",new Vector4(w,h,1f/w,1f/h));
            cb.SetComputeFloatParam(cs,"_SampleRadius",p.aoRadius);cb.SetComputeFloatParam(cs,"_DistributionPower",p.aoPower);
            cb.SetComputeFloatParam(cs,"_FalloffRange",p.aoFalloff);cb.SetComputeVectorParam(cs,"_ZBufferParams",ZParams(cam));
            cb.SetComputeMatrixParam(cs,"glstate_matrix_projection",proj);cb.SetComputeMatrixParam(cs,"unity_MatrixV",cam.worldToCameraMatrix);
            cb.SetComputeTextureParam(cs,a,"_CameraColorTextureExt",extra);BindCameraDepth(cb,cs,a,cam);
            cb.SetComputeTextureParam(cs,a,"_RW_GTAOTexture",aoMain);Dispatch(cb,cs,a,sw,sh,32,32);
            BindCameraDepth(cb,cs,b,cam);cb.SetComputeTextureParam(cs,b,"_GTAOTexture",aoMain);
            cb.SetComputeTextureParam(cs,b,"_RW_BlurTexture",aoHorizontal);Dispatch(cb,cs,b,w,sh,64,1);
            BindCameraDepth(cb,cs,c,cam);cb.SetComputeTextureParam(cs,c,"_GTAOTexture",aoHorizontal);
            cb.SetComputeTextureParam(cs,c,"_RW_FinalAOTexture",aoFinal);Dispatch(cb,cs,c,w,h,1,64);
        }
        private static void Dispatch(CommandBuffer cb,ComputeShader shader,int kernel,int w,int h,uint fallbackX,uint fallbackY)
        {
            uint x=fallbackX,y=fallbackY,z=1;
            if(WardrobeIl2CppCompat.HasComputeThreadGroupSizes)
                shader.GetKernelThreadGroupSizes(kernel,out x,out y,out z);
            if(x==0)x=fallbackX;
            if(y==0)y=fallbackY;
            cb.DispatchCompute(shader,kernel,(w+(int)x-1)/(int)x,(h+(int)y-1)/(int)y,1);
        }
        private static Color BloomTint(AuthoredPost p,int i)
        {
            int j=3*i;return new Color(p.bloomTints[j],p.bloomTints[j+1],p.bloomTints[j+2],0);
        }
        private void RecordBloom(CommandBuffer cb,AuthoredPost p,RenderTexture input,RenderTexture extra)
        {
            int w=input.width,h=input.height;RenderTexture last=input;
            bloomSetup.SetVector("_ParamsMobile",new Vector4(p.threshold,p.bloom,p.bloomClamping,0));
            bloomSetup.SetTexture("_CameraColorTextureExt",extra);Keyword(bloomSetup,"_MRT",true);
            Keyword(bloomSetup,"_BLOOM_USE_LUMINACE",p.bloomType==0);
            for(int i=0;i<5;i++){
                w=Mathf.Max(1,w>>1);h=Mathf.Max(1,h>>1);
                Target(ref down[i],w,h,RenderTextureFormat.ARGBHalf,"source bloom down "+i);
                cb.Blit(last,down[i],i==0?bloomSetup:bloomDown,i==0?(UsedTemporal?5:0):(p.bloomHigh?1:3));last=down[i];
            }
            for(int i=2;i>=0;i--){
                RenderTexture src=down[i+1];
                Target(ref up[i],src.width,src.height,RenderTextureFormat.ARGBHalf,"source bloom up "+i);
                var m=bloomUp[i];Color tint=BloomTint(p,i);
                m.SetVector("_ParamsMobileTintA",tint*(p.bloom*(p.bloomHigh?1f:2.5f)*(i==0?.5f:1f)));m.SetVector("_ParamsMobileTintB",tint);
                m.SetTexture("_MainTexLowMip",last);cb.Blit(src,up[i],m,p.bloomHigh?2:4);last=up[i];
            }
        }
        private void BindBloom(Material m,AuthoredPost p)
        {
            Keyword(m,"_BLOOM_TOON",UsedBloom && p.toon);Keyword(m,"_BLOOM_LQ",UsedBloom && !p.toon);
            if(!UsedBloom)return;
            m.SetFloat("_Bloom_RGBM",0);m.SetVector("_Bloom_ColorParams",new Vector4(p.bloomExposure,p.bloomContrast,p.bloomSourceMix,p.bloomMix));
            m.SetTexture("_Bloom_Texture",up[0]);m.SetTexture("_Bloom_Texture_Setup",down[0]);
        }
        private void ConfigureUber(Material m,SourceEnvironment scene,int w,int h,RenderTexture source,float extraExposureEv=0f)
        {
            var p=scene.post;var lookup=library.Lookup(scene,SceneReferred);var user=library.Environments.TextureFor(p.lookup);
            m.EnableKeyword("_HDR_GRADING");m.SetTexture("_CameraColorTexture",source);
            m.SetTexture("_InternalLut",lookup);m.SetVector("_Lut_Params",new Vector4(1f/lookup.width,1f/lookup.height,lookup.height-1f,Mathf.Pow(2f,p.exposure+extraExposureEv)));
            m.SetTexture("_UserLut",user!=null?user:Texture2D.blackTexture);
            m.SetVector("_UserLut_Params",user!=null?new Vector4(1f/user.width,1f/user.height,user.height-1f,p.lookupStrength):Vector4.zero);
            Color vc=SourceEnvironments.Rgb(p.vignetteColor);
            m.SetVector("_Vignette_Params1",new Vector4(vc.r,vc.g,vc.b,p.rounded?w/(float)h:1));
            m.SetVector("_Vignette_Params2",new Vector4(p.vignette[0],p.vignette[1],world?0f:p.vignette[2]*3f,p.vignette[3]*5f));
            m.SetFloat("_VignetteWhiteCapable",p.whiteCapable?1f:0f);
            m.SetFloat("_AlphaOutput",1);m.SetFloat("_Use_Distortion",0);m.SetFloat("_Use_GfEffect_Distortion",0);
            m.SetFloat("_FOWEnabled",0);m.SetFloat("_DarKovFOWEnabled",0);m.SetFloat("_VisionFogCameraEnabled",0);
            m.SetVector("_GF_PlayerLocalBrightnessParams",Vector4.zero);m.SetVector("_OutlineParams",Vector4.zero);
        }
        internal void ResetHistory(){previousFrame=-2;previousProfile=null;}
        private RenderTexture TemporalPass(CommandBuffer cb,Camera cam,SourceEnvironment scene,RenderTexture input,RenderTexture extra)
        {
            UsedTemporal=false;
            if(world)return input;
            if(!scene.post.taa || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf)){ResetHistory();return input;}
            int w=input.width,h=input.height,frame=Time.frameCount;
            bool cold=historyColor[0]==null || historyColor[0].width!=w || historyColor[0].height!=h ||
                previousProfile!=scene.id || frame-previousFrame>1 || frame<previousFrame ||
                (cam.transform.position-previousPosition).sqrMagnitude>4f || Quaternion.Angle(cam.transform.rotation,previousRotation)>30f || Mathf.Abs(cam.fieldOfView-previousFov)>3f;
            for(int i=0;i<2;i++){
                Target(ref historyColor[i],w,h,RenderTextureFormat.ARGBHalf,"temporal color "+i,false,1,16);
                Target(ref historyLum[i],w,h,RenderTextureFormat.RHalf,"temporal luminance "+i);
                Target(ref historyDepth[i],w,h,RenderTextureFormat.RHalf,"temporal depth "+i);
            }
            var proj=GL.GetGPUProjectionMatrix(cam.projectionMatrix,true);
            var vp=proj*cam.worldToCameraMatrix;
            if(frame!=previousFrame)writeIndex=1-writeIndex;
            int read=1-writeIndex;
            // EFT owns projection and depth. Use its actual pixel jitter and camera matrices
            // for the source camera-reprojection variant, including cameras with zero jitter.
            var stable=cam.nonJitteredProjectionMatrix;var current=cam.projectionMatrix;
            float dx=(current.m02-stable.m02)*w*.5f,dy=(current.m12-stable.m12)*h*.5f;
            if(Mathf.Abs(dx)>1.5f||Mathf.Abs(dy)>1.5f){dx=0;dy=0;}
            // Unjittered UI preview cameras (MenuScreen, Overall, Matchmaker loading) lack sub-pixel jitter
            // and skinning motion vectors; blending temporal history only blurs crisp 2x-SSAA cel outlines!
            if(Mathf.Abs(dx)<1e-4f && Mathf.Abs(dy)<1e-4f){ResetHistory();return input;}
            temporal.EnableKeyword("_MRT");Keyword(temporal,"_TAA_MEDIUM_QUALITY",scene.post.taaQuality==1);
            Keyword(temporal,"_TAA_HIGH_QUALITY",scene.post.taaQuality==2);Keyword(temporal,"_ENABLE_ALPHA",scene.post.taaAlpha);
            temporal.SetTexture("_CameraColorTexture",input);temporal.SetTexture("_CameraColorTextureExt",extra);
            temporal.SetTexture("_HistoryBuffer",historyColor[read]);temporal.SetTexture("_HistoryLuminance",historyLum[read]);
            temporal.SetTexture("_HistoryDepthTexture",historyDepth[read]);temporal.SetVector("_TextureSize",new Vector4(w,h,1f/w,1f/h));
            temporal.SetFloat("_Sharpen",scene.post.taaSharp);temporal.SetVector("_TAAOffsets",new Vector4(dx,dy,0,0));
            temporal.SetMatrix("_InvCameraViewProj",vp.inverse);temporal.SetMatrix("_PrevViewProjMatrix",cold?vp:previousViewProjection);
            if(cold){
                cb.Blit(input,historyColor[read]);cb.SetRenderTarget(historyLum[read]);cb.ClearRenderTarget(false,true,Color.clear);
                cb.Blit(input,historyDepth[read],temporal,1);
            }
            cb.SetRenderTarget(new[]{new RenderTargetIdentifier(historyColor[writeIndex]),new RenderTargetIdentifier(historyLum[writeIndex])},historyColor[writeIndex]);
            cb.SetViewport(new Rect(0,0,w,h));cb.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.identity);
            cb.DrawMesh(fullscreenCullSafe,Matrix4x4.identity,temporal,0,0);
            cb.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
            cb.Blit(input,historyDepth[writeIndex],temporal,1);
            previousPosition=cam.transform.position;previousRotation=cam.transform.rotation;previousFov=cam.fieldOfView;
            previousViewProjection=vp;previousFrame=frame;previousProfile=scene.id;
            bloomSetup.SetTexture("_LuminanceTexture",historyLum[writeIndex]);UsedTemporal=!cold;
            return cold?input:historyColor[writeIndex];
        }
        private static bool CanUseScissor(IReadOnlyList<Rect> scissorRects)
        {
            return WardrobeIl2CppCompat.HasCbScissorRect && scissorRects!=null && scissorRects.Count>0;
        }
        private void DrawPostQuad(CommandBuffer cb,RenderTexture dest,Material mat,int pass,int w,int h,IReadOnlyList<Rect> scissorRects,bool cullBackSafe=false)
        {
            var quad=cullBackSafe?fullscreenCullSafe:fullscreen;
            cb.SetRenderTarget(dest);
            cb.SetViewport(new Rect(0,0,w,h));
            cb.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.identity);
            if(CanUseScissor(scissorRects)){
                for(int i=0;i<scissorRects.Count;i++){
                    cb.EnableScissorRect(scissorRects[i]);
                    cb.DrawMesh(quad,Matrix4x4.identity,mat,0,pass);
                    cb.DisableScissorRect();
                }
            }else{
                cb.DrawMesh(quad,Matrix4x4.identity,mat,0,pass);
            }
        }
        private void GradeWorld(CommandBuffer cb,SubjectEnvironment actor,RenderTexture input,IReadOnlyList<Rect> scissorRects,float extraExposureEv)
        {
            int w=input.width,h=input.height;
            bool useScissor=CanUseScissor(scissorRects);
            float total=0;int count=0;int dominantIdx=0;float dominantWeight=-1f;
            for(int i=0;i<grades.Length;i++){
                float gw=actor.GradeWeights[i];
                if(gw>dominantWeight){dominantWeight=gw;dominantIdx=i;}
                if(gw>=0.08f){total+=gw;count++;}
            }
            if(count<=1 && gradeScratch!=null && ++gradeScratchIdleFrames>180){Drop(ref gradeScratch);gradeScratchIdleFrames=0;}
            if(count==0){
                if(dominantWeight<=.00001f)throw new InvalidOperationException("No active world grade");
                var singleMat=grades[dominantIdx];
                ConfigureUber(singleMat,library.Environments.Grades[dominantIdx],w,h,input,extraExposureEv);
                singleMat.SetTexture("_MainTex",input);
                BindBloom(singleMat,actor.WorldPost.post);
                if(useScissor)DrawPostQuad(cb,Graded,singleMat,0,w,h,scissorRects,cullBackSafe:true);
                else cb.Blit(input,Graded,singleMat,0);
                return;
            }
            if(count>1){
                gradeScratchIdleFrames=0;
                Target(ref gradeScratch,w,h,RenderTextureFormat.ARGBHalf,"grade blend input");
                cb.SetRenderTarget(Graded);
                if(useScissor){
                    for(int si=0;si<scissorRects.Count;si++){
                        cb.EnableScissorRect(scissorRects[si]);
                        cb.ClearRenderTarget(false,true,Color.clear);
                        cb.DisableScissorRect();
                    }
                }else{
                    cb.ClearRenderTarget(false,true,Color.clear);
                }
            }
            for(int i=0;i<grades.Length;i++){
                float weight=actor.GradeWeights[i];if(weight<0.08f)continue;
                var material=grades[i];
                ConfigureUber(material,library.Environments.Grades[i],w,h,input,extraExposureEv);
                material.SetTexture("_MainTex",input);
                BindBloom(material,actor.WorldPost.post);
                if(count==1){
                    if(useScissor)DrawPostQuad(cb,Graded,material,0,w,h,scissorRects,cullBackSafe:true);
                    else cb.Blit(input,Graded,material,0);
                    return;
                }
                if(useScissor)DrawPostQuad(cb,gradeScratch,material,0,w,h,scissorRects,cullBackSafe:true);
                else cb.Blit(input,gradeScratch,material,0);
                cb.SetRenderTarget(Graded,RenderBufferLoadAction.Load,RenderBufferStoreAction.Store);
                cb.SetViewport(new Rect(0,0,w,h));
                gradeProperties.SetTexture("_MainTex",gradeScratch);
                gradeProperties.SetVector("_FinalTint",new Vector4(weight/total,0,0,0));
                if(useScissor){
                    for(int si=0;si<scissorRects.Count;si++){
                        cb.EnableScissorRect(scissorRects[si]);
                        cb.DrawProcedural(Matrix4x4.identity,gradeBlend,0,MeshTopology.Triangles,3,1,gradeProperties);
                        cb.DisableScissorRect();
                    }
                }else{
                    cb.DrawProcedural(Matrix4x4.identity,gradeBlend,0,MeshTopology.Triangles,3,1,gradeProperties);
                }
            }
        }
        internal void Finish(CommandBuffer cb,Camera camera,SourceEnvironment scene,RenderTexture shaded,RenderTexture coverage,RenderTexture extra,Mesh triangle,SubjectEnvironment actor,IReadOnlyList<Rect> scissorRects=null)
        {
            int w=shaded.width,h=shaded.height;
            bool isRaidCam=world && EftSceneBridge.IsRaidWorldCamera(camera);
            bool useScissor=CanUseScissor(scissorRects);
            Target(ref Straight,w,h,RenderTextureFormat.ARGBHalf,"straight foreground");
            Target(ref Graded,w,h,RenderTextureFormat.ARGBHalf,"original UberPost");
            // P1-4: In raids Straight is never read after GradeWorld, so Output safely aliases Straight (saves 1 full-screen HDR RT/camera!)
            if(isRaidCam){
                if(!Gfl2Ref.Same(Output,Straight)){Drop(ref Output);Output=Straight;}
            }else{
                if(Gfl2Ref.Same(Output,Straight))Output=null;
                Target(ref Output,w,h,RenderTextureFormat.ARGBHalf,"original FinalPost");
            }
            prepare.SetTexture("_MainTex",shaded);prepare.SetTexture("_Specularmap",coverage);
            cb.SetRenderTarget(Straight);cb.SetViewport(new Rect(0,0,w,h));
            if(useScissor){
                for(int si=0;si<scissorRects.Count;si++){
                    cb.EnableScissorRect(scissorRects[si]);
                    cb.DrawMesh(triangle,Matrix4x4.identity,prepare,0,0);
                    cb.DisableScissorRect();
                }
            }else{
                cb.DrawMesh(triangle,Matrix4x4.identity,prepare,0,0);
            }
            if(!world)RecordShaft(cb,scene.post,coverage,triangle);
            // A uniform cel key needs no per-pixel shadow-history repair.
            // Keep the game camera anti-aliasing, without another character colour history.
            var input=isRaidCam?Straight:TemporalPass(cb,camera,scene,Straight,extra);
            EdgeResult=input;
            UsedBloom=!HostBloom && !PreviewResources.MultiPreviewActive && scene.post.bloom>0f;if(UsedBloom)RecordBloom(cb,scene.post,input,extra);
            float raidExposureEv=(isRaidCam && RaidWorldReady.IsBattleRaid)?BattleLighting.RaidExposureEv:0f;
            if(world)GradeWorld(cb,actor,input,scissorRects,raidExposureEv);
            else{
                ConfigureUber(uber,scene,w,h,input,0f);BindBloom(uber,scene.post);
                cb.Blit(input,Graded,uber,0);
            }
            final.SetTexture("_CameraColorTexture",Graded);
            final.SetTexture("_MainTex",Graded);
            if(useScissor){
                DrawPostQuad(cb,Output,final,0,w,h,scissorRects,cullBackSafe:true);
                cb.SetViewProjectionMatrices(camera.worldToCameraMatrix,camera.projectionMatrix);
            }else{
                cb.Blit(Graded,Output,final,0);
            }
        }
        internal Color Black(SourceEnvironment scene)
        {
            Color c;if(black.TryGetValue(scene.id,out c))return c;
            // Original colour lookup tables may raise black. Only bloom radiance above
            // this level should be added outside the visible geometry.
            var m=new Material(uber);var rt=RenderTexture.GetTemporary(1,1,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            var pixel=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);var active=RenderTexture.active;
            try{
                m.DisableKeyword("_BLOOM_TOON");m.SetTexture("_CameraColorTexture",Texture2D.blackTexture);
                Graphics.Blit(Texture2D.blackTexture,rt,m,0);RenderTexture.active=rt;pixel.ReadPixels(new Rect(0,0,1,1),0,0);
                c=pixel.GetPixel(0,0);black.Add(scene.id,c);return c;
            }finally{RenderTexture.active=active;RenderTexture.ReleaseTemporary(rt);Object.Destroy(pixel);Object.Destroy(m);}
        }
        public void Dispose()
        {
            foreach(var m in new[]{opaque,uber,final,prepare,bloomSetup,bloomDown,temporal,shaftDown,shaftAdd,shaftMask,sceneDecode})Object.Destroy(m);
            foreach(var m in shaftBlur)Object.Destroy(m);
            Drop(ref shaftA);Drop(ref shaftB);Drop(ref shaftRaw);Drop(ref shaftWorld);Drop(ref shaftMix);
            if(edgeHistory!=null)edgeHistory.Dispose();EdgeResult=null;
            if(fullscreen!=null)Object.Destroy(fullscreen);
            if(fullscreenCullSafe!=null)Object.Destroy(fullscreenCullSafe);
            for(int i=0;i<2;i++){Drop(ref historyColor[i]);Drop(ref historyLum[i]);Drop(ref historyDepth[i]);}
            foreach(var m in bloomUp)Object.Destroy(m);
            for(int i=0;i<down.Length;i++)Drop(ref down[i]);for(int i=0;i<up.Length;i++)Drop(ref up[i]);
            if(Gfl2Ref.Same(Output,Straight))Output=null;
            Drop(ref aoMain);Drop(ref aoHorizontal);Drop(ref aoFinal);Drop(ref OpaqueColor);Drop(ref Straight);Drop(ref Graded);Drop(ref Output);
            Drop(ref gradeScratch);if(gradeBlend!=null)Object.Destroy(gradeBlend);if(grades!=null)foreach(var m in grades)Object.Destroy(m);
        }
    }
}
