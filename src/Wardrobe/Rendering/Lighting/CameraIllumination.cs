using System;
using System.Collections.Generic;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    /// Evaluates the current camera's native indoor ambient and unrepresented direct lights
    /// using a matte receiver, then restores the visible material albedo for area and tube lights.
    internal sealed class CameraIllumination : IDisposable
    {
        // Native render owners are constructed on the Unity thread. Keep the IDs local to that lifetime.
        private readonly int p501_CorneaParallax = Shader.PropertyToID("_CorneaParallax");
        private readonly int p501_DstActorDepth = Shader.PropertyToID("_DstActorDepth");
        private readonly int p501_DstEdgeMotion = Shader.PropertyToID("_DstEdgeMotion");
        private readonly int p501_DstLayeredAlbedo = Shader.PropertyToID("_DstLayeredAlbedo");
        private readonly int p501_DstLayeredDepth = Shader.PropertyToID("_DstLayeredDepth");
        private readonly int p501_DstPriorRaw = Shader.PropertyToID("_DstPriorRaw");
        private readonly int p501_DstReceiverSun = Shader.PropertyToID("_DstReceiverSun");
        private readonly int p501_DstSceneBase = Shader.PropertyToID("_DstSceneBase");
        private readonly int p501_DstSubjectColour = Shader.PropertyToID("_DstSubjectColour");
        private readonly int p501_DstSubjectDepth = Shader.PropertyToID("_DstSubjectDepth");
        private readonly int p501_DstVisibleNormal = Shader.PropertyToID("_DstVisibleNormal");
        private readonly int p501_FinalTint = Shader.PropertyToID("_FinalTint");
        private readonly int p501_MainTex = Shader.PropertyToID("_MainTex");
        private readonly int p501_ShadowIntensity = Shader.PropertyToID("_ShadowIntensity");
        private readonly int p501_SpecularIntensity = Shader.PropertyToID("_SpecularIntensity");
        private readonly int p501_SpecularParallax = Shader.PropertyToID("_SpecularParallax");
        private readonly int p501_Specularmap = Shader.PropertyToID("_Specularmap");
        private readonly Camera camera;
        private readonly Material stableSolar,incident,layeredL1;
        private bool layeredRequired;
        private int layeredIdle;
        private readonly ReceiverFrame receiverFrame;
        private bool lastHands,lastWasHead;
        private RenderTexture neutralScratch;
        private readonly RenderTargetIdentifier[] incidentTargets=new RenderTargetIdentifier[2];
        private int lastRow;
        internal bool Enhanced {get;private set;}
        internal bool HasIncident {get;private set;}
        internal bool HasAmbient {get;private set;}
        internal bool HasNeutral {get;private set;}
        private bool measureDiffuse;
        private readonly Material resolve,scopedResolve,mark,restore,solarPass,layeredPass,resetStencil;
        private readonly MaterialPropertyBlock solarInputs=new MaterialPropertyBlock();
        private readonly RenderTexture[] sunFrames=new RenderTexture[3];
        private int sunFrame=-1,sunIndex;
        private Vector2 lastHead,lastBody;
        private Vector3 lastPosition,lastDir,lastAnchor;private Quaternion lastRotation;private double lastTime,olderTime;private float lastFov;
        internal RenderTexture ResolvedSun {get;private set;}
        internal RenderTexture LayeredSun {get{return layeredSun;}}
        private RenderTexture layeredSun;
        private readonly MaterialPropertyBlock layeredInputs=new MaterialPropertyBlock();
        private Material ambientMaterial;
        private Material neutralMaterial;
        private readonly Texture2D clearSpec;
        private readonly MaterialPropertyBlock inputs=new MaterialPropertyBlock(),geometry=new MaterialPropertyBlock(),stencilProps=new MaterialPropertyBlock();
        private readonly CommandBuffer start=new CommandBuffer{name="Character native diffuse receiver"};
        private readonly CommandBuffer finish=new CommandBuffer{name="Character native irradiance"};
        private readonly CommandBuffer late=new CommandBuffer{name="Character albedo for native area lights"};
        private RenderTexture initial,complete,ambient,result,flatResult,actorSurface,surfaceNormals;
        private readonly RenderTargetIdentifier[] receiverTargets=new RenderTargetIdentifier[3];
        private readonly RenderTargetIdentifier[] markedTargets={BuiltinRenderTextureType.GBuffer0,BuiltinRenderTextureType.GBuffer2};
        private static readonly int Albedo=Shader.PropertyToID("_DstSceneAlbedo");
        internal static readonly int HeadSphereGlobalId=Shader.PropertyToID("_DstHeadSphereVec0"),HeadForwardLdrGlobalId=Shader.PropertyToID("_DstHeadFwdLdr0");
        private ICharacterRenderAnchor lastStartAnchor;private bool hasStartAnchor;
        private SubjectEnvironment recordState;private RenderTexture recordSun;private int recordWidth,recordHeight;
        private bool recordFlattenFace=true;
        private int flatResultIdleFrames;
        private readonly List<Rect> scissorRects=new List<Rect>(8);
        // Redline 1 sentinel: G=-1 marks "invalid/outside scissor solar sample" (NEVER Color.clear where G=0 means 0% black sunlight!)
        private static readonly Color InvalidSunSentinel=new Color(1f,-1f,0f,0f);
        // Redline 1 sentinel: A=-1 marks "no host diffuse sample -> fall back to SH"
        private static readonly Color InvalidDiffuseSentinel=new Color(0f,0f,0f,-1f);
        internal RenderTexture Result {get{return result;}}
        internal RenderTexture TaggedSurface => Enhanced ? actorSurface : null;
        internal RenderTexture FlattenedResult {get{return HasNeutral && flatResult!=null?flatResult:result;}}
        internal int DrawCount {get;private set;}
        private bool HasScissor {get{return scissorRects.Count>0;}}
        private void SetScissorRects(IReadOnlyList<Rect> rects){
            scissorRects.Clear();
            if(rects!=null){for(int i=0;i<rects.Count;i++)scissorRects.Add(rects[i]);}
        }
        private void DrawProceduralScissored(CommandBuffer cb,Material mat,MaterialPropertyBlock props){
            bool canScissor = WardrobeIl2CppCompat.HasCbScissorRect && scissorRects.Count>0;
            if(canScissor){
                for(int i=0;i<scissorRects.Count;i++){
                    cb.EnableScissorRect(scissorRects[i]);
                    cb.DrawProcedural(Matrix4x4.identity,mat,0,MeshTopology.Triangles,3,1,props);
                    cb.DisableScissorRect();
                }
            }else{
                cb.DrawProcedural(Matrix4x4.identity,mat,0,MeshTopology.Triangles,3,1,props);
            }
        }
        internal static void WriteActorGlobals(CommandBuffer cb,ICharacterRenderAnchor rig,float ldrFill){
            var head=rig?.LightHead;
            if(head!=null){
                Vector3 up=rig.Direction(Vector3.up),fwd=rig.Direction(Vector3.forward),c=head.position+up*0.045f;
                cb.SetGlobalVector(HeadSphereGlobalId,new Vector4(c.x,c.y,c.z,1f));
                cb.SetGlobalVector(HeadForwardLdrGlobalId,new Vector4(fwd.x*0.24f,fwd.y*0.24f,fwd.z*0.24f,ldrFill));
            }else{
                cb.SetGlobalVector(HeadSphereGlobalId,Vector4.zero);
                cb.SetGlobalVector(HeadForwardLdrGlobalId,new Vector4(0f,0f,0f,ldrFill));
            }
        }
        internal CameraIllumination(Camera cam,SharedRenderShaders shaders,BattleLighting lighting){
            if(lighting!=null){
                try{
                    receiverFrame=new ReceiverFrame();
                    stableSolar=new Material(lighting.Sun);
                    incident=new Material(lighting.Diffuse);
                    layeredL1=new Material(lighting.Layered);
                }catch(Exception ex){
                    receiverFrame?.Dispose();receiverFrame=null;
                    if(stableSolar!=null)Object.Destroy(stableSolar);
                    if(incident!=null)Object.Destroy(incident);
                    if(layeredL1!=null)Object.Destroy(layeredL1);
                    Plugin.Log.LogWarning("L1 pass unavailable; using compatibility path: "+ex.Message);
                }
            }
            camera=cam;scopedResolve=new Material(shaders.ScopedSceneIrradiance);resetStencil=new Material(shaders.ResetCharacterStencil);layeredPass=new Material(shaders.LayeredSolar);resolve=new Material(shaders.SceneIrradiance);solarPass=new Material(shaders.SolarConfidence);mark=new Material(shaders.MarkReceiver);restore=new Material(shaders.RestoreReceiver);
            clearSpec=new Texture2D(1,1,TextureFormat.RGBA32,false,true);clearSpec.SetPixel(0,0,Color.clear);clearSpec.Apply(false,true);
            cam.AddCommandBuffer(CameraEvent.BeforeLighting,start);
            cam.AddCommandBuffer(CameraEvent.BeforeForwardOpaque,finish);
            cam.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque,late);
        }
        private static void Target(ref RenderTexture v,int w,int h,string name,int depth=0,RenderTextureFormat format=RenderTextureFormat.ARGBHalf){
            if(v!=null && v.width==w && v.height==h && v.IsCreated())return;
            Release(ref v);
            v=new RenderTexture(w,h,depth,format,RenderTextureReadWrite.Linear){name=name,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            if(!v.Create())throw new InvalidOperationException("Could not allocate "+name);
        }
        internal void Clear(){start.Clear();finish.Clear();late.Clear();lastStartAnchor=null;hasStartAnchor=false;HasIncident=HasAmbient=HasNeutral=false;}
        internal void ReserveReceiver(SubjectEnvironment state)=>receiverFrame.Register(state);
        internal void DrawReceiver(SkinnedMeshRenderer renderer,int sub,Material pass,SubjectEnvironment state,int slot,Color headBounce){
            if(pass==null)return;
            float ldrFill=camera!=null&&!camera.allowHDR?1f:0f;
            var anchor=state?.Anchor;
            bool hands=slot==3;
            bool changed=!hasStartAnchor||!Gfl2Ref.Same(lastStartAnchor,anchor);
            bool head=headBounce.g>0f;
            if(changed || (Enhanced && (hands!=lastHands || head!=lastWasHead))){
                if(Enhanced){
                    int actor=receiverFrame.Register(state);
                    lastRow=head?receiverFrame.HeadRow(actor,headBounce):actor;
                }
                lastWasHead=head;
                // W only carries the tag during the private matte pass. The actual
                // map GBuffer path keeps its normal LDR/HDR fill and stencil.
                WriteActorGlobals(start,anchor,Enhanced?lastRow*16f+(hands?8f:0f):ldrFill);
                lastHands=hands;lastStartAnchor=anchor;hasStartAnchor=true;
            }
            start.DrawRenderer(renderer,pass,sub,0);DrawCount++;
        }
        private void Mark(CommandBuffer cb,Material shader){
            float near=Mathf.Max(1e-4f,camera.nearClipPlane),far=Mathf.Max(near+1f,camera.farClipPlane);
            Vector4 proj=Gfl2Bool.UsesReversedZBuffer()
                ?new Vector4(0,0,1f/far,1f/near-1f/far)
                :new Vector4(0,0,1f/near,1f/far-1f/near);
            geometry.SetVector(p501_FinalTint,proj);
            if(shader==mark)cb.SetRenderTarget(markedTargets,BuiltinRenderTextureType.CameraTarget);
            else cb.SetRenderTarget(BuiltinRenderTextureType.GBuffer0);
            cb.SetViewport(camera.pixelRect);
            DrawProceduralScissored(cb,shader,geometry);
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);cb.SetViewport(camera.pixelRect);
        }
        internal void ResetStencil(CommandBuffer commands){
            stencilProps.SetVector(p501_FinalTint,new Vector4(0,0,0,Gfl2Bool.UsesReversedZBuffer()?1:-1));
            DrawProceduralScissored(commands,resetStencil,stencilProps);
        }
        internal void EndReceiver(bool needLayeredSun){
            layeredRequired=!Enhanced || needLayeredSun;
            if(Enhanced)receiverFrame.Publish();
            Mark(start,mark);
            if(measureDiffuse && !Enhanced)start.Blit(BuiltinRenderTextureType.CameraTarget,initial);
            start.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);start.SetViewport(camera.pixelRect);
            BuildFinish();
            HasIncident=measureDiffuse;
        }
        internal void RecordDepthOnly(int width,int height,IReadOnlyList<Rect> actorScissors=null){
            SelectPath(false);
            Clear();DrawCount=0;
            SetScissorRects(actorScissors);
            Target(ref actorSurface,width,height,"Character visible surface",32);
            Target(ref ambient,width,height,"Character receiver scratch");
            Target(ref surfaceNormals,width,height,"Character visible normals",0,RenderTextureFormat.ARGB32);
            geometry.SetTexture(p501_MainTex,actorSurface);geometry.SetTexture(p501_DstActorDepth,actorSurface,RenderTextureSubElement.Depth);
            stencilProps.SetTexture(p501_MainTex,actorSurface);stencilProps.SetTexture(p501_DstActorDepth,actorSurface,RenderTextureSubElement.Depth);
            receiverTargets[0]=actorSurface;receiverTargets[1]=ambient;receiverTargets[2]=surfaceNormals;
            start.SetRenderTarget(receiverTargets,actorSurface);start.SetViewport(camera.pixelRect);
            start.ClearRenderTarget(true,true,Color.clear);start.SetViewProjectionMatrices(camera.worldToCameraMatrix,camera.projectionMatrix);
        }
        internal void EndDepthOnly(){start.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);start.SetViewport(camera.pixelRect);}
        private static Vector2 Uv(Camera cam,Vector3 p){var q=cam.WorldToViewportPoint(p);return new Vector2(q.x,1-q.y);}
        private RenderTexture ResolveSun(int w,int h,SubjectEnvironment state,RenderTexture source){
            if(source==null){sunFrame=-1;return null;}
            bool singleFrame=!BattleLighting.Reproject || PerformanceProfile.ForceSingleFrameSun;
            bool resize=sunFrames[0]==null||sunFrames[0].width!=w||sunFrames[0].height!=h;
            bool historyRebuilt=!singleFrame && (sunFrames[1]==null || sunFrames[2]==null || sunFrames[1].width!=w || sunFrames[1].height!=h || sunFrames[2].width!=w || sunFrames[2].height!=h);
            if(singleFrame){
                if(resize)Target(ref sunFrames[0],w,h,"Character solar visibility 0");
                for(int i=1;i<sunFrames.Length;i++)if(sunFrames[i]!=null)Release(ref sunFrames[i]);
            }else if(resize || historyRebuilt){
                for(int i=0;i<sunFrames.Length;i++)Target(ref sunFrames[i],w,h,"Character solar visibility "+i);
            }
            var anchor=state.Anchor.ShadowCenter;var head=Uv(camera,state.Anchor.LightHead.position);var body=Uv(camera,anchor);
            var pos=camera.transform.position;var rotation=camera.transform.rotation;double now=Time.unscaledTimeAsDouble;
            bool stable=!singleFrame && Enhanced && BattleLighting.Reproject && receiverFrame.Ready;
            // A change of the closest actor must not discard other actors' history.
            // In L1 each row tests its own continuity and the actual solar direction.
            bool reset=singleFrame||resize||historyRebuilt||sunFrame<0||Time.frameCount-sunFrame>1||now-lastTime>.6||
                (!stable && ((pos-lastPosition).sqrMagnitude>.8f||(anchor-lastAnchor).sqrMagnitude>.35f||
                 Quaternion.Angle(rotation,lastRotation)>13||Mathf.Abs(camera.fieldOfView-lastFov)>2||
                 Vector3.Dot(lastDir,state.Direction)<.993f));
            if(singleFrame){
                sunIndex=0;
                // Bind black dummy textures when _SpecularParallax==0 to avoid D3D11 simultaneous SRV+RTV hazards on sunFrames[0].
                solarInputs.SetTexture(p501_MainTex,source);solarInputs.SetTexture(p501_Specularmap,Texture2D.blackTexture);solarInputs.SetTexture(p501_DstPriorRaw,Texture2D.blackTexture);
            }else{
                if(sunFrame!=Time.frameCount)sunIndex=(sunIndex+1)%3;
                var last=sunFrames[(sunIndex+2)%3];var prior=sunFrames[(sunIndex+1)%3];
                if(reset){finish.SetRenderTarget(last);finish.ClearRenderTarget(false,true,InvalidSunSentinel);finish.SetRenderTarget(prior);finish.ClearRenderTarget(false,true,InvalidSunSentinel);}
                solarInputs.SetTexture(p501_MainTex,source);solarInputs.SetTexture(p501_Specularmap,last);solarInputs.SetTexture(p501_DstPriorRaw,prior);
            }
            solarInputs.SetTexture(p501_DstSubjectColour,actorSurface);solarInputs.SetTexture(p501_DstSubjectDepth,actorSurface,RenderTextureSubElement.Depth);
            var dh=head-lastHead;var db=body-lastBody;
            // Projection of the object is checked per pixel. Large motion or new light positions get no history.
            solarInputs.SetFloat(p501_SpecularIntensity,db.x);solarInputs.SetFloat(p501_CorneaParallax,db.y);float span=(float)(now-olderTime);
            float temporalWeight=reset?0:1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,.24f,span));
            solarInputs.SetFloat(p501_SpecularParallax,temporalWeight);
            if(stable){
                // The global motion texture available here belongs to the preceding frame.
                // Real camera poses are stored for both historical samples independently.
                solarInputs.SetFloat(p501_SpecularParallax,reset?0:receiverFrame.Weight);
                solarInputs.SetTexture(p501_DstEdgeMotion,receiverFrame.Data);
                solarInputs.SetFloat(p501_ShadowIntensity,BattleLighting.Definition);
            }else{
                var motion=(camera.depthTextureMode&DepthTextureMode.MotionVectors)!=0?Shader.GetGlobalTexture("_CameraMotionVectorsTexture")?.TryCast<RenderTexture>():null;
                bool valid=motion!=null&&motion.IsCreated()&&motion.width==w&&motion.height==h;
                solarInputs.SetFloat(p501_ShadowIntensity,valid?1:0);
                if(valid)solarInputs.SetTexture(p501_DstEdgeMotion,motion);
            }
            finish.SetGlobalTexture("_DstCameraDepth",BuiltinRenderTextureType.ResolvedDepth);
            float near=camera.nearClipPlane,far=camera.farClipPlane;
            var projection=Gfl2Bool.UsesReversedZBuffer()
                ?new Vector4(0,0,1/near-1/far,1/far)
                :new Vector4(0,0,1/far-1/near,1/near);
            var velocity=(dh+db)*.5f;
            solarInputs.SetVector(p501_FinalTint,new Vector4(velocity.x,velocity.y,projection.w,projection.z));
            finish.SetRenderTarget(sunFrames[sunIndex]);finish.SetViewport(camera.pixelRect);
            if(HasScissor)finish.ClearRenderTarget(false,true,InvalidSunSentinel);
            DrawProceduralScissored(finish,stable?stableSolar:solarPass,solarInputs);
            // Only verified texels from the same continuous foreground surface can
            // supply a missing layered receiver. Keep frequent outdoor samples exact.
            if(layeredRequired){
                layeredIdle=0;
                Target(ref layeredSun,w,h,"Self-depth character sunlight");
                layeredInputs.SetTexture(p501_MainTex,sunFrames[sunIndex]);
                layeredInputs.SetTexture(p501_DstLayeredAlbedo,actorSurface);
                layeredInputs.SetTexture(p501_DstLayeredDepth,actorSurface,RenderTextureSubElement.Depth);
                layeredInputs.SetVector(p501_FinalTint,new Vector4(0,0,projection.w,projection.z));
                finish.SetRenderTarget(layeredSun);finish.SetViewport(camera.pixelRect);
                if(HasScissor)finish.ClearRenderTarget(false,true,InvalidSunSentinel);
                DrawProceduralScissored(finish,Enhanced?layeredL1:layeredPass,layeredInputs);
            }else if(layeredSun!=null && ++layeredIdle>90){
                // Pure first-person opaque geometry never samples the layered fallback.
                Release(ref layeredSun);layeredIdle=0;
            }
            sunFrame=Time.frameCount;lastHead=head;lastBody=body;lastPosition=pos;lastRotation=rotation;lastAnchor=anchor;lastDir=state.Direction;olderTime=lastTime;lastTime=now;lastFov=camera.fieldOfView;
            return sunFrames[sunIndex];
        }
        private void SelectPath(bool use){
            bool active=use && receiverFrame!=null && stableSolar!=null && incident!=null;
            if(Enhanced==active)return;
            Enhanced=active;
            receiverFrame?.Break();
            sunFrame=-1;
            inputs.Clear();solarInputs.Clear();
            if(active){Release(ref initial);Release(ref complete);}
        }
        // RenderStack only. The private receiver's MRT1 is write-only in source
        // lighting. Reuse this camera's Lit until its AfterForwardOpaque clear.
        // Never put a borrowed texture into an owning field or a history slot.
        private bool CanBorrowReceiverScratch(RenderTexture lit){
            try{
                return lit.IsCreated() && lit.format==RenderTextureFormat.ARGBHalf &&
                    camera.GetComponent<HBAO_Core>()==null;
            }catch(Exception){return false;}
        }
        internal void Record(int width,int height,SubjectEnvironment state,RenderTexture sunMask,bool needFlattenFace,IReadOnlyList<Rect> actorScissors,bool useL1,Light sun,RenderTexture lit,bool useLowLight,bool allowReceiverReuse=false){
            // Depth, solar visibility and layer tags are independent of screen diffuse.
            measureDiffuse=!BattleLighting.UseSourceLighting;
            needFlattenFace&=measureDiffuse;
            SelectPath(useL1 && lit!=null && lit.antiAliasing==1 && lit.width==width && lit.height==height);
            neutralScratch=Enhanced && needFlattenFace?lit:null;
            if(Enhanced)receiverFrame.Begin(camera,width,height,sun,sunMask!=null,useLowLight,state.Sky);
            Clear();DrawCount=0;
            recordState=state;recordSun=sunMask;recordWidth=width;recordHeight=height;
            recordFlattenFace=needFlattenFace;SetScissorRects(actorScissors);
            if(measureDiffuse && !Enhanced){
                Target(ref initial,width,height,"Scene before native lights");Target(ref complete,width,height,"Scene after native lights");
            }
            RenderTexture receiverScratch;
            // Enhanced has already checked Lit's dimensions and sample count.
            // A camera owning an ambient target keeps its original lifecycle.
            if(allowReceiverReuse && !measureDiffuse && Enhanced && ambient==null && CanBorrowReceiverScratch(lit))
                receiverScratch=lit;
            else
            {
                Target(ref ambient,width,height,"Native directional ambient");
                receiverScratch=ambient;
            }
            if(measureDiffuse)Target(ref result,width,height,"Measured diffuse irradiance");
            if(needFlattenFace){flatResultIdleFrames=0;Target(ref flatResult,width,height,"Character flattened indirect light");}
            else if(flatResult!=null && ++flatResultIdleFrames>180){Release(ref flatResult);flatResultIdleFrames=0;}
            Target(ref actorSurface,width,height,"Visible character albedo and depth",32);
            Target(ref surfaceNormals,width,height,"Visible character normals",0,RenderTextureFormat.ARGB32);
            geometry.SetTexture(p501_MainTex,actorSurface);geometry.SetTexture(p501_DstActorDepth,actorSurface,RenderTextureSubElement.Depth);
            geometry.SetTexture(p501_DstVisibleNormal,surfaceNormals);
            stencilProps.SetTexture(p501_MainTex,actorSurface);stencilProps.SetTexture(p501_DstActorDepth,actorSurface,RenderTextureSubElement.Depth);
            receiverTargets[0]=actorSurface;receiverTargets[1]=receiverScratch;receiverTargets[2]=surfaceNormals;
            start.SetRenderTarget(receiverTargets,actorSurface);start.SetViewport(camera.pixelRect);
            start.ClearRenderTarget(true,true,Color.clear);start.SetViewProjectionMatrices(camera.worldToCameraMatrix,camera.projectionMatrix);
        }
        private void BuildFinish(){
            if(measureDiffuse && !Enhanced)finish.Blit(BuiltinRenderTextureType.CameraTarget,complete);
            ResolvedSun=ResolveSun(recordWidth,recordHeight,recordState,recordSun);
            finish.SetGlobalTexture(Albedo,BuiltinRenderTextureType.GBuffer0);
            if(measureDiffuse){
                if(Enhanced)ResolveIncident(recordState);
                else ResolveField(recordState,false);
            }
            Mark(finish,restore);Mark(late,restore);
        }
        private bool ReadAmbient(RenderTexture target,bool face){
            finish.SetRenderTarget(target);finish.SetViewport(camera.pixelRect);
            finish.ClearRenderTarget(false,true,Color.clear);
            // A recorded DrawMesh keeps its material reference until execution.
            if(face)return EftAmbientBridge.RecordScreenAmbient(finish,camera,ref neutralMaterial,clearSpec,surfaceNormals,true,scissorRects);
            return EftAmbientBridge.RecordScreenAmbient(finish,camera,ref ambientMaterial,clearSpec,surfaceNormals,face,scissorRects);
        }
        private void IncidentPass(SubjectEnvironment state,RenderTexture field,RenderTexture neutral,RenderTexture dest,bool valid,float definition){
            inputs.SetTexture(p501_MainTex,neutral!=null?(Texture)neutral:Texture2D.blackTexture);
            inputs.SetTexture(p501_Specularmap,field);
            inputs.SetTexture(p501_DstSceneBase,receiverFrame.Data);
            inputs.SetTexture(p501_DstReceiverSun,ResolvedSun!=null?(Texture)ResolvedSun:Texture2D.blackTexture);
            inputs.SetTexture(p501_DstSubjectColour,actorSurface);
            inputs.SetTexture(p501_DstSubjectDepth,actorSurface,RenderTextureSubElement.Depth);
            inputs.SetFloat(p501_ShadowIntensity,definition);
            // Bit 0 requests the neutral field, bit 1 extends only measured dark irradiance.
            int flags=(neutral!=null?1:0)|(receiverFrame.UseLowLight?2:0);
            inputs.SetVector(p501_FinalTint,new Vector4(QualitySettings.activeColorSpace==ColorSpace.Gamma?1:0,flags,
                valid?Mathf.Max(.01f,state.EffectiveReferenceWhite):-1f,state.EyeIlluminance));
            if(recordFlattenFace && dest==result){
                incidentTargets[0]=result;
                incidentTargets[1]=flatResult;
                finish.SetRenderTarget(incidentTargets,BuiltinRenderTextureType.CameraTarget);
            }else finish.SetRenderTarget(dest);
            finish.SetViewport(camera.pixelRect);
            if(HasScissor)finish.ClearRenderTarget(false,true,InvalidDiffuseSentinel);
            DrawProceduralScissored(finish,incident,inputs);
        }
        internal float StrandShare(SubjectEnvironment state){
            return Enhanced && HasNeutral && ResolvedSun!=null && HasIncident?receiverFrame.StrandShare(state):0f;
        }
        private void ResolveIncident(SubjectEnvironment state){
            // The camera's Lit target is unused until it is cleared at AfterForwardOpaque.
            // At BeforeForwardOpaque borrow it for the neutral probe. A single MRT
            // resolve writes the body and face fields, each to its own persistent RT.
            bool regular=ReadAmbient(ambient,false);
            bool neutral=recordFlattenFace && regular && ReadAmbient(neutralScratch,true);
            HasAmbient=regular;
            HasNeutral=neutral;
            IncidentPass(state,ambient,neutral?neutralScratch:null,result,regular,neutral?BattleLighting.Definition:0f);
        }
        private void ResolveField(SubjectEnvironment state,bool scoped){
            int width=recordWidth,height=recordHeight;var sunMask=recordSun;
            bool hasAmbient=ReadAmbient(ambient,false);
            HasAmbient=hasAmbient;
            inputs.SetTexture(p501_DstSubjectColour,actorSurface);inputs.SetTexture(p501_DstSubjectDepth,actorSurface,RenderTextureSubElement.Depth);
            inputs.SetTexture(p501_MainTex,complete);inputs.SetTexture(p501_Specularmap,ambient);inputs.SetTexture(p501_DstSceneBase,initial);
            if(ResolvedSun!=null)inputs.SetTexture(p501_DstReceiverSun,ResolvedSun);
            inputs.SetFloat(p501_ShadowIntensity,sunMask!=null?state.MainColor.grayscale:-1);
            float whiteOrDisabled=hasAmbient?Mathf.Max(.01f,state.EffectiveReferenceWhite):-1f;
            inputs.SetVector(p501_FinalTint,new Vector4(QualitySettings.activeColorSpace==ColorSpace.Gamma?1:0,sunMask!=null?state.LocalBudget:state.DirectBudget,whiteOrDisabled,state.EyeIlluminance));
            Color extraFill=hasAmbient?state.MeasuredBounceFill:state.BakedSky;
            inputs.SetFloat(p501_SpecularIntensity,extraFill.r);inputs.SetFloat(p501_CorneaParallax,extraFill.g);inputs.SetFloat(p501_SpecularParallax,extraFill.b);
            finish.SetRenderTarget(result);finish.SetViewport(camera.pixelRect);
            if(HasScissor)finish.ClearRenderTarget(false,true,InvalidDiffuseSentinel);
            DrawProceduralScissored(finish,scoped?scopedResolve:resolve,inputs);
            if(!recordFlattenFace)return;
            // Restore the authored face GI flattening before the original surface
            // shader consumes the host field. Direct light budgets and room stencil
            // remain identical to the regular receiver.
            Target(ref flatResult,width,height,"Character flattened indirect light");
            bool hasFlat=hasAmbient && ReadAmbient(ambient,true);
            HasNeutral=hasFlat;
            if(!hasFlat)return;
            finish.SetRenderTarget(flatResult);finish.SetViewport(camera.pixelRect);
            if(HasScissor)finish.ClearRenderTarget(false,true,InvalidDiffuseSentinel);
            DrawProceduralScissored(finish,scoped?scopedResolve:resolve,inputs);
        }
        private static void Release(ref RenderTexture t){if(t!=null){t.Release();Object.Destroy(t);t=null;}}
        public void Dispose(){
            if(camera!=null){camera.RemoveCommandBuffer(CameraEvent.BeforeLighting,start);camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,finish);camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque,late);}
            receiverFrame?.Dispose();
            if(neutralMaterial!=null)Object.Destroy(neutralMaterial);
            if(layeredL1!=null)Object.Destroy(layeredL1);
            if(stableSolar!=null)Object.Destroy(stableSolar);
            if(incident!=null)Object.Destroy(incident);
            start.Release();finish.Release();late.Release();Release(ref initial);Release(ref complete);Release(ref ambient);Release(ref result);Release(ref flatResult);Release(ref actorSurface);Release(ref surfaceNormals);
            for(int i=0;i<sunFrames.Length;i++)Release(ref sunFrames[i]);Release(ref layeredSun);Object.Destroy(layeredPass);Object.Destroy(resetStencil);Object.Destroy(solarPass);Object.Destroy(resolve);Object.Destroy(scopedResolve);Object.Destroy(mark);Object.Destroy(restore);Object.Destroy(ambientMaterial);Object.Destroy(clearSpec);
        }
    }
}
