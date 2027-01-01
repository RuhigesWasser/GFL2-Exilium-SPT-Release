using System;
using System.Collections.Generic;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // One lighting state per rig; all submeshes and cameras see the same sample in a frame.
    internal sealed class SubjectEnvironment : IDisposable
    {
        private readonly SourceEnvironments set;
        private static readonly Vector3[] ProbeDirections={Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
        private readonly Color[] sampledAmbient=new Color[6];
        private readonly ReflectionMixer reflections;
        private readonly Shader blendShader;
        private ReflectionMixer mixedSurface;
        private readonly EnvironmentReflection environmentReflection;
        private readonly List<ReflectionProbeBlendInfo> probes=new List<ReflectionProbeBlendInfo>();
        private readonly Vector4[] emitterDirs=new Vector4[4];
        private readonly Vector4[] emitterColors=new Vector4[4];
        internal readonly ICharacterRenderAnchor Anchor;
        internal readonly EnvironmentMixer Mix;
        private readonly EnvironmentMixer daylight;
        internal readonly SourceEnvironment WorldPost;
        internal readonly float[] GradeWeights;
        internal SphericalHarmonicsL2 SH;
        // Keep measured illumination independent from the stylized render output.
        private SphericalHarmonicsL2 measuredSH;
        internal SphericalHarmonicsL2 DaylightSource;
        internal bool EscortSheltered;
        internal bool DuskEscort;
        internal float DuskSky;
        internal Color SceneRoomBounce;
        internal float SceneSkyAmbient;
        // A normalized first moment of the same measured environment. Only
        // the weapon's missing indirect component uses this, never direct light.
        internal Vector3 SceneRoomDirection;
        internal double VisibilityClock=-1d;
        private Color measuredSun,measuredBounce;
        internal Texture Reflection;
        internal Vector4 ReflectionDecode;
        internal Color MainColor,PaintedSun,BakedSky,MeasuredBounceFill;
        internal Color AuthoredSkyKey,AuthoredModelKey;
        internal Vector3 AuthoredModelDirection;
        internal float AuthoredModelAmbient;
        internal float AuthoredSkyAmbient;
        internal float DirectBudget,LocalBudget,EyeIlluminance,ActiveEyeSparkle;
        // These signals only affect the optional dark range on raid cameras.
        // Reuse one smooth exposure per actor for hair and reflected materials.
        internal float HighlightSupport=1f,LocalSupport,KeySupport=1f;
        // Real-world receivers only. Sensors, inspection, saved portraits and
        // other cameras retain the unmodified probe, even within this frame.
        private SphericalHarmonicsL2 raidSH;
        private bool hasIncident;
        private float shapeTotal,shapeCrowding;
        // Account for real light occupancy per rig, before per-layer masking.
        // Two emitters can coexist with the camera and muzzle. Under a larger
        // rig keep all four real lights and carry the soft component in SH.
        internal float SoftFill;
        internal SphericalHarmonicsL2 CharacterProbe {
            get{
                var s=RaidProbe;
                s[0,0]+=SoftFill;s[1,0]+=.99183f*SoftFill;s[2,0]+=.977402f*SoftFill;
                return s;
            }
        }
        internal SphericalHarmonicsL2 RaidProbe => hasIncident ? raidSH : SH;
        internal float IncidentAmbient,PortraitEnergy,IndirectSupport=1f;
        internal float OpeningSample,Opening;
        private Color raidBounce;
        internal Color RaidBounce => hasIncident?raidBounce:MeasuredBounceFill;
        internal float GlossGate => hasIncident ? Mathf.Max(IndirectSupport,
            RaidRelight.Band(0f,.028f,DirectBudget/Mathf.Max(.01f,ReferenceWhite))) : 1f;
        private void UpdateIncident(float fraction,float local,float sky,ref SphericalHarmonicsL2 env,
            SphericalHarmonicsL2 authored,bool reshape)
        {
            // A narrow window often misses all the upward sky rays. Only
            // the indirect term sees this estimate. Do not open solar shadows,
            // alter the authored scene selection, or count a lamp as daylight.
            float aperture=Mathf.Max(Sky,Opening);
            float y=RaidRelight.Incident(local,sky,aperture);
            float a=hasIncident?fraction:1f;
            IncidentAmbient=Mathf.LerpUnclamped(IncidentAmbient,y,a);
            // No global ambient floor. A local sample or an actual aperture
            // must exist. Only indirect adaptation consumes this signal.
            DuskSky=Mathf.LerpUnclamped(DuskSky,Mathf.Min(y,Mathf.Max(0f,sky)*aperture),a);
            IndirectSupport=RaidRelight.Support(IncidentAmbient/Mathf.Max(.01f,ReferenceWhite));
            env=RaidRelight.Map(env,authored,y,RaidRelight.Support(y/Mathf.Max(.01f,ReferenceWhite)),reshape);
        }
        private void UpdateShaping(bool active,float alpha)
        {
            if(!active){DuskSky=0f;hasIncident=false;IndirectSupport=1f;PortraitEnergy=IncidentAmbient=shapeTotal=shapeCrowding=SoftFill=0f;return;}
            float white=Mathf.Max(.01f,ReferenceWhite);
            float energy=RaidRelight.Shape(IncidentAmbient/white,Mathf.Max(Sky,Opening),MainColor.grayscale/white,LocalBudget/white,white);
            shapeTotal=hasIncident?Mathf.LerpUnclamped(shapeTotal,energy,alpha):energy;
            float pressure=0f;
            int occupied=0;
            for(int i=0;i<4;i++){
                var slot=LocalLights[i];
                if(!(slot.Weight>0f) || LocalResponse.DiffuseOnly[i])continue;
                occupied++;
                pressure+=RaidRelight.Unit(slot.Weight);
            }
            float crowd=RaidRelight.Band(1f,2.4f,pressure);
            shapeCrowding=hasIncident?Mathf.LerpUnclamped(shapeCrowding,crowd,alpha):crowd;
            if(occupied>=3)shapeCrowding=1f;
            PortraitEnergy=shapeTotal*(1f-shapeCrowding);
            SoftFill=.32f*shapeTotal*shapeCrowding;
            // Retain genuine local bounce but remove the old indoor floor.
            float y=RaidRelight.Y(SH);
            float gain=y>.000001f?Mathf.Min(1f,RaidRelight.Y(raidSH)/y):0f;
            raidBounce=MeasuredBounceFill*gain+new Color(SoftFill,.99183f*SoftFill,.977402f*SoftFill,0);
            hasIncident=true;
        }
        // Surface-only alternative. Hair, portraits and sensors keep using
        // Reflection and ReflectionDecode without any exposure change.
        internal Texture SurfaceCube;
        internal Vector4 SurfaceDecode;
        internal float OvercastSupport;
        internal float SurfaceSupport => OvercastLighting.Support(HighlightSupport,OvercastSupport);
        private void TrackLowLight(float fraction){
            // EFT's very weak directional light still drives the authored bright
            // ramp. Shape it in linear light, without checking clock, map or tint.
            // Use the same energy in the reflection meter; room lamps stay local.
            float white=Mathf.Max(.01f,ReferenceWhite);
            float key=SanitizeUnit((MainColor.r*.2126f+MainColor.g*.7152f+MainColor.b*.0722f)/white);
            float response=Mathf.SmoothStep(.085f,1f,Mathf.InverseLerp(.018f,.165f,key));
            KeySupport=Mathf.LerpUnclamped(KeySupport,response,fraction);
            float sunPart=Mathf.Max(0f,DirectBudget-LocalBudget)/white;
            float y=SanitizeUnit(EyeIlluminance-sunPart*(1f-KeySupport));
            float highlight=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.005f,.088f,y));
            float lamp=LocalBudget>0f && !float.IsInfinity(LocalBudget)
                ? .80f*LocalBudget/(LocalBudget+Mathf.Max(.001f,ReferenceWhite*.052f)) : 0f;
            HighlightSupport=Mathf.LerpUnclamped(HighlightSupport,highlight,fraction);
            LocalSupport=Mathf.LerpUnclamped(LocalSupport,lamp,fraction);
        }
        internal Vector3 Direction,CastVector;
        internal float ShadowStrength,Sky,DirectVisibility=1;
        internal bool IsPortrait,IsLocal;
        internal string ProfileId;internal Transform OwnerRoot;internal EFT.Player OwnerPlayer;
        internal float SunVisibility=1,NextSunQuery,ReplayVisibility=1;
        internal double ReplayReadAt=-100;
        internal readonly int[] ReplayLightIds=new int[4];
        internal readonly float[] ReplayLocalVisibility={1,1,1,1};
        internal Vector3 SunQueryPoint,SunQueryDir;
        internal float ShadowRadius=2f;
        internal readonly SpotCookies Cookies=new SpotCookies();
        internal SunAperture Aperture;
        internal readonly LocalLightSet LocalLights=new LocalLightSet();
        internal readonly ReceiverLights LocalResponse=new ReceiverLights();
        internal readonly float ReferenceWhite;
        internal float NextSkyQuery,SkyOpenness;
        internal Vector3 SkyPosition;
        internal double NextWorldRefresh,LastApertureIndoorCheck,LastActualRefreshAt,LastLocalLightAt;
        // A held surface can use a borrowed sample without turning its owner into a fresh donor.
        private double borrowedLightingAt;
        internal double LastLightingSampleAt => Math.Max(LastActualRefreshAt,borrowedLightingAt);
        internal Vector3 LastRefreshHead;
        internal bool WorldInitialized;
        internal float LastInterior;
        internal int References;internal int WorldFrame=-1;
        internal Transform CorpseCheckedRoot;
        internal int CorpseCheckedSeq=-1;
        internal bool IsCorpseCached;
        internal int CachedShadowCenterSeq=-1;
        internal Vector3 CachedShadowCenter;
        internal Renderer ProbeRenderer;
        private readonly Dictionary<Renderer,int> receivers=new Dictionary<Renderer,int>();
        internal int ReceiverMask {get;private set;}
        internal void SetReceiver(Renderer r,int slot,bool present){
            if(present)receivers[r]=slot;else receivers.Remove(r);
            ProbeRenderer=null;ReceiverMask=0;int priority=5;
            foreach(var pair in receivers){
                if(pair.Key==null)continue;
                ReceiverMask|=1<<pair.Key.gameObject.layer;
                int rank=pair.Value==2?0:pair.Value==0?1:pair.Value==1?2:3;
                if(rank<priority || (rank==priority && pair.Key.GetInstanceID()<ProbeRenderer.GetInstanceID())){
                    ProbeRenderer=pair.Key;priority=rank;
                }
            }
        }
        // EFT can change a donor layer or put its body in ShadowsOnly without rebinding.
        // Select the four analytical lights for the parts that can actually receive colour.
        internal void RefreshReceiverMask(){
            int mask=0;
            foreach(var pair in receivers){
                var r=pair.Key;
                if(r==null || !r.enabled || r.forceRenderingOff)continue;
                var go=r.gameObject;
                int bit=1<<go.layer;
                // A live receiver already contributes this bit. Still re-read each
                // renderer's layer and rebuild the union on every pass.
                if((mask&bit)!=0 || !go.activeInHierarchy || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                mask|=bit;
            }
            if(mask!=0)ReceiverMask=mask;
        }
        private int stamp=-1;
        private double lastTime;
        private readonly AuthoredPost livePost,studioPost;
        private readonly float[] studioWeights;

        internal SubjectEnvironment(ICharacterRenderAnchor anchor,NativeLibrary library)
        {
            LocalLights.ReceiverVisibility=LocalResponse.Reach;
            Anchor=anchor;set=library.Environments;ReferenceWhite=library.MainColor.maxColorComponent;Mix=set.NewMixer();daylight=set.NewMixer();
            blendShader=library.Host.CubemapBlend;
            reflections=new ReflectionMixer(blendShader);environmentReflection=new EnvironmentReflection(library.Host);
            GradeWeights=new float[set.Grades.Count];
            WorldPost=new SourceEnvironment{id="world",post=new AuthoredPost{name="Continuous world lighting",bloomTints=new float[9],fogColor=new float[3]}};
            livePost=WorldPost.post;studioPost=WardrobeJson.FromJson<AuthoredPost>(WardrobeJson.ToJson(set.Preview.post));
            studioWeights=new float[set.Profiles.Length];studioWeights[Array.IndexOf(set.Profiles,set.Preview)]=1;
        }
        internal void UpdateStudio(Camera camera,double now){
            UpdateShaping(false,1f);
            stamp=Time.frameCount;lastTime=now;
            OvercastSupport=0f;SurfaceCube=null;SurfaceDecode=default;DaylightSource=default;SceneRoomBounce=Color.black;
            SceneRoomDirection=Vector3.zero;
            SceneSkyAmbient=0f;
            var scene=set.Preview;var light=scene.lighting;var probe=light.samples[0];
            WorldPost.post=studioPost;Array.Clear(GradeWeights,0,GradeWeights.Length);
            int profile=Array.IndexOf(set.Profiles,scene);GradeWeights[set.GradeIndices[profile]]=1;
            Mix.RestoreWeights(studioWeights,now);
            MainColor=PaintedSun=SourceEnvironments.LinearKey(light);
            var basis=Quaternion.LookRotation(-camera.transform.forward,camera.transform.up);
            Direction=basis*SourceEnvironments.Vec(light.dir).normalized;CastVector=Direction;
            var irradiance=new SphericalHarmonicsL2();
            for(int c=0;c<3;c++)for(int j=0;j<9;j++)irradiance[c,j]=probe.sh[c*9+j];
            SH=measuredSH=RaidLightMemory.Rotate(irradiance,basis);
            Reflection=set.TextureFor(probe.cube);ReflectionDecode=new Vector4(probe.gain,1,0,0);
            ShadowStrength=light.shadowStrength;Sky=DirectVisibility=1;LocalBudget=0;
            DirectBudget=MainColor.grayscale;EyeIlluminance=Mathf.Clamp01((DirectBudget+SH[0,0])/Mathf.Max(.01f,ReferenceWhite));
        }
        private Color MeasureRoomBounce(SphericalHarmonicsL2 sky,out Vector3 direction,out float skyY,out Color least){
            sky.Evaluate(ProbeDirections,sampledAmbient);
            // Read each existing +/- axis sample once. Opposite directions
            // cancel both the isotropic and the second-order lobes.
            Color px=sampledAmbient[0],nx=sampledAmbient[1],py=sampledAmbient[2],
                nySample=sampledAmbient[3],pz=sampledAmbient[4],nz=sampledAmbient[5];
            least=px;
            if(nx.grayscale<least.grayscale)least=nx;
            if(py.grayscale<least.grayscale)least=py;
            if(nySample.grayscale<least.grayscale)least=nySample;
            if(pz.grayscale<least.grayscale)least=pz;
            if(nz.grayscale<least.grayscale)least=nz;
            float leastY=RaidRelight.Positive(least.r*.2126f+least.g*.7152f+least.b*.0722f);
            skyY=RaidRelight.Y(sky);
            direction=DuskResponse.RoomDirection(px-nx,py-nySample,pz-nz,skyY);
            float y=Mathf.Max(leastY,skyY*.32f);
            if(!(y>1e-6f))return Color.black;
            float r,g,b;
            if(leastY>.001f){r=least.r/leastY;g=least.g/leastY;b=least.b/leastY;}
            else if(skyY>.001f){r=Mathf.Max(0f,sky[0,0])/skyY;g=Mathf.Max(0f,sky[1,0])/skyY;b=Mathf.Max(0f,sky[2,0])/skyY;}
            else{r=g=b=1f;}
            r=Mathf.Clamp(r,.58f,1.46f);g=Mathf.Clamp(g,.58f,1.46f);b=Mathf.Clamp(b,.58f,1.46f);
            float ny=Mathf.Max(.001f,r*.2126f+g*.7152f+b*.0722f);
            return new Color(y*(r/ny),y*(g/ny),y*(b/ny),1f);
        }
        internal void Update(EnvironmentSample sample,float openness,Renderer renderer,Light sun,int frame,double now,bool map=true,RaidLightSample saved=null,SubjectEnvironment reflectionDonor=null,CommandBuffer asyncCubeCb=null,int maxCubeSize=128)
        {
            if(stamp==frame)return;
            bool first=stamp<0 || now<lastTime;
            double elapsed=first?0:now-lastTime;
            bool doorway=map && !IsPortrait && RaidWorldReady.IsBattleRaid && BattleLighting.ReadyForWorld &&
                BattleLighting.LowLight;
            float follow=first?1f:TemporalResponse.Fraction(elapsed,.30f);
            float apertureStep=doorway && !first
                ? TemporalResponse.Fraction(elapsed,openness>Sky?.096f:.18f) : follow;
            stamp=frame;lastTime=now;
            WorldPost.post=livePost;
            if(!map && saved!=null)Mix.RestoreWeights(saved.weights,now);else Mix.Update(sample.Hour,sample.Cloud,sample.Interior,now);
            // Sunlight entering a room keeps the source game's outdoor solar white point.
            // Intensity and masking still come from EFT. Local coloured lights take their own path.
            daylight.Update(sample.Hour,sample.Cloud,0f,now);
            Color referenceSun=Color.black;
            float referenceAmbient=0;
            for(int i=0;i<daylight.Count;i++)if(daylight[i]>0){
                var light=set.Profiles[i].lighting;referenceSun+=SourceEnvironments.LinearKey(light)*daylight[i];
                var probe=light.samples[light.samples.Length-1];
                referenceAmbient+=(probe.sh[0]*.2126f+probe.sh[9]*.7152f+probe.sh[18]*.0722f)*daylight[i];
            }
            AuthoredSkyKey=referenceSun;AuthoredSkyAmbient=Mathf.Max(.00001f,referenceAmbient);
            Sky=first?openness:Mathf.LerpUnclamped(Sky,openness,apertureStep);
            Opening=first?OpeningSample:Mathf.LerpUnclamped(Opening,OpeningSample,apertureStep);
            var targetSH=new SphericalHarmonicsL2();var key=Color.clear;float strength=0;
            bool hasMapSun=sun!=null&&sun.isActiveAndEnabled&&sun.intensity>0;
            Vector3 desired=map?(sun!=null?-sun.transform.forward:Direction.sqrMagnitude>.5f?Direction:Vector3.up):Vector3.up;
            float directionWeight=0;Vector3 modelDirection=Vector3.zero;
            if(ProbeRenderer!=null)renderer=ProbeRenderer;
            Array.Clear(GradeWeights,0,GradeWeights.Length);
            var post=WorldPost.post;
            post.bloom=post.threshold=post.bloomClamping=post.bloomContrast=post.bloomExposure=post.bloomMix=post.bloomSourceMix=0;
            post.ao=post.aoRadius=post.aoPower=post.aoFalloff=0;
            Array.Clear(post.bloomTints,0,post.bloomTints.Length);
            // Sampling quality is a camera property. Optical strengths remain continuous.
            var quality=set.WorldSampling;post.aoScale=quality.aoScale;post.bloomHigh=quality.bloomHigh;post.toon=quality.toon;post.bloomType=quality.bloomType;
            for(int i=0;i<Mix.Count;i++){
                float w=Mix[i];if(w<=0)continue;
                var scene=set.Profiles[i];var light=scene.lighting;var authored=scene.post;
                key+=SourceEnvironments.LinearKey(light)*w;strength+=light.shadowStrength*w;
                modelDirection+=SourceEnvironments.Vec(light.dir).normalized*w;
                var v=hasMapSun?-sun.transform.forward:SourceEnvironments.Vec(light.dir);
                if(!map && v.sqrMagnitude>.000001f){
                    desired=directionWeight<=0?v.normalized:Vector3.Slerp(desired,v.normalized,w/(directionWeight+w)).normalized;
                    directionWeight+=w;
                }
                set.ProbePair(i,Sky,out var a,out var b,out float f);
                for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                    int k=9*c+j;targetSH[c,j]+=Mathf.LerpUnclamped(a.sh[k],b.sh[k],f)*w;
                }
                GradeWeights[set.GradeIndices[i]]+=w;
                post.ao+=w*authored.ao;post.aoRadius+=w*authored.aoRadius;post.aoPower+=w*authored.aoPower;post.aoFalloff+=w*authored.aoFalloff;
                post.bloom+=w*authored.bloom;post.threshold+=w*authored.threshold;post.bloomClamping+=w*authored.bloomClamping;
                post.bloomContrast+=w*authored.bloomContrast;post.bloomExposure+=w*authored.bloomExposure;
                post.bloomMix+=w*authored.bloomMix;post.bloomSourceMix+=w*authored.bloomSourceMix;
                for(int j=0;j<9;j++)post.bloomTints[j]+=w*authored.bloomTints[j];
            }
            DaylightSource=targetSH;
            AuthoredModelKey=key;AuthoredModelDirection=modelDirection.sqrMagnitude>.001f?modelDirection.normalized:Vector3.up;
            AuthoredModelAmbient=Mathf.Max(.00001f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
            SphericalHarmonicsL2 rawUnityProbe=default;
            bool hasRawUnityProbe=false;
            bool adapt=map && !IsPortrait && BattleLighting.ReadyForWorld && RaidWorldReady.IsBattleRaid;
            var relit=default(SphericalHarmonicsL2);
            var profileSH=targetSH;
            float skyDc=0f;
            if(map){
                // A physically black probe is meaningful in an unlit room.
                bool measured=EftAmbientBridge.TryGetSkyHarmonics(out var actual);
                if(measured)targetSH=actual;
                else{
                    var ambient=RenderSettings.ambientProbe;
                    if(ambient[0,0]+ambient[1,0]+ambient[2,0]>0){actual=targetSH=ambient;measured=true;}
                }
                // Sample before indoor fallbacks, local light injection and grade selection.
                Vector3 roomDirection=Vector3.zero;
                Color least=Color.black;
                Color roomBounce=measured?MeasureRoomBounce(actual,out roomDirection,out skyDc,out least):Color.black;
                SceneRoomBounce=first?roomBounce:Color.LerpUnclamped(SceneRoomBounce,roomBounce,follow);
                SceneRoomDirection=first?roomDirection:Vector3.LerpUnclamped(SceneRoomDirection,roomDirection,follow);
                SceneSkyAmbient=first?skyDc:Mathf.LerpUnclamped(SceneSkyAmbient,skyDc,follow);
                if(LightmapSettings.lightProbes!=null&&LightmapSettings.lightProbes.count>0){
                    LightProbes.GetInterpolatedProbe(Anchor.LightHead.position,renderer,out rawUnityProbe);
                    hasRawUnityProbe=true;
                    targetSH=rawUnityProbe;
                    float probeLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
                    if(measured){
                        // 室外/半室外（Sky > 0.15）但地图静态探针未烘焙天空光时，按天空开阔度平滑补齐至 AmbientLight 球谐
                        if(Sky>0.15f && skyDc>0.01f && probeLum<skyDc*Sky*0.65f){
                            float blend=Mathf.Clamp01((Sky-0.15f)/0.65f)*0.85f;
                            for(int c=0;c<3;c++)for(int j=0;j<9;j++)
                                targetSH[c,j]=Mathf.LerpUnclamped(targetSH[c,j],actual[c,j]*Sky,blend);
                            probeLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
                        }
                        // 室内未烘焙黑探针（如工厂/实验室靠延迟 _AmbientIBL 照明）的温和底光兜底，随实际天空亮度在夜间自动归零
                        float minIndoorProbeFloor=Mathf.Max(0.065f,ReferenceWhite*0.13f);
                        if(probeLum<minIndoorProbeFloor){
                            float actGray=Mathf.Max(least.grayscale,skyDc*0.32f);
                            if(actGray>0.012f){
                                float needed=Mathf.Min(ReferenceWhite*0.13f,actGray*0.48f)-probeLum;
                                if(needed>0.002f){
                                    Color tint=least.maxColorComponent>0.001f?(least/least.maxColorComponent):Color.white;
                                    targetSH.AddAmbientLight(tint*needed);
                                    probeLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
                                }
                            }
                        }
                    }
                    // 纯室内无天空球谐地图（如工厂/实验室/海关厂房，或 OpticCamera / 超出 22m 接收范围不走延迟 _AmbientIBL）的温和漫射底光兜底，避免 ACES 压成死黑剪影
                    float pureIndoorFloor=Mathf.Min(0.068f,ReferenceWhite*0.13f);
                    if(probeLum<pureIndoorFloor && (!measured || Sky<0.25f)){
                        targetSH.AddAmbientLight(new Color(0.92f,0.95f,1.0f,1f)*(pureIndoorFloor-probeLum));
                    }
                }else{
                    // Baked local probes already include shelter. Only the unlocalized
                    // sky field needs visibility from the receiver's own position.
                    var bounce=new SphericalHarmonicsL2();
                    if(measured){
                        bounce.AddAmbientLight(new Color(Mathf.Max(least.r,0),Mathf.Max(least.g,0),Mathf.Max(least.b,0),1));
                    }
                    for(int c=0;c<3;c++)for(int j=0;j<9;j++)targetSH[c,j]=Mathf.LerpUnclamped(bounce[c,j],targetSH[c,j],Sky);
                }
                // Harmonize EFT's near-zero ground hemisphere with GFL2's character bounce floor
                // only when upper-hemisphere irradiance isn't already bright daylight.
                float liftCeil=Mathf.Max(0.05f,ReferenceWhite*0.46f);
                for(int c=0;c<3;c++){
                    float dc=targetSH[c,0]-targetSH[c,6];
                    float l1y=targetSH[c,1];
                    float zenith=dc+l1y;
                    float nadir=dc-l1y;
                    if(zenith>0.0001f && zenith<liftCeil && nadir<zenith*0.50f){
                        float gate=1f-zenith/liftCeil;
                        float groundLift=(zenith*0.50f-Mathf.Max(0f,nadir))*gate;
                        targetSH[c,0]+=groundLift*0.44f;
                        targetSH[c,1]-=groundLift*0.40f;
                    }
                }
                // Soft-knee compress overly bright outdoor ambient probes before SH smoothing
                float ambLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
                float ambKnee=ReferenceWhite*0.34f;
                if(ambLum>ambKnee && ambKnee>0.001f){
                    float excess=ambLum-ambKnee;
                    float headroom=ReferenceWhite*0.20f;
                    float compressedAmb=ambKnee+(excess*headroom)/(excess+headroom);
                    float ambScale=compressedAmb/ambLum;
                    for(int c=0;c<3;c++)for(int j=0;j<9;j++)targetSH[c,j]*=ambScale;
                }
                if(adapt){
                    relit=targetSH;
                    UpdateIncident(apertureStep,hasRawUnityProbe?RaidRelight.Y(rawUnityProbe):0f,
                        measured?RaidRelight.Y(actual):0f,ref relit,profileSH,true);
                }
                var ambientOnly=targetSH;
                float preR=targetSH[0,0],preG=targetSH[1,0],preB=targetSH[2,0];
                LocalResponse.AddDiffuse(LocalLights,Anchor.LightHead.position,ReferenceWhite,ref targetSH);
                EftSceneBridge.AccumulateOverflowVertexFill(Anchor.LightHead.position,ReceiverMask,LocalLights,ReferenceWhite,ref targetSH);
                // Recombine diffuse-only and overflow lamps unscaled, after
                // adapting ambient. All normal/cookie/spot slots stay spatial.
                if(adapt)for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                    float t=relit[c,j]+(targetSH[c,j]-ambientOnly[c,j]);
                    if(float.IsNaN(t)||float.IsInfinity(t))t=0f;
                    raidSH[c,j]=hasIncident&&!first?Mathf.LerpUnclamped(raidSH[c,j],t,follow):t;
                }
                var addedDiffuse=new Color(Mathf.Max(0f,targetSH[0,0]-preR),Mathf.Max(0f,targetSH[1,0]-preG),Mathf.Max(0f,targetSH[2,0]-preB),1f);
                measuredBounce=first?addedDiffuse:Color.LerpUnclamped(measuredBounce,addedDiffuse,follow);
                var host=hasMapSun?SunColor(sun):Color.black;
                strength*=hasMapSun && sun.shadows!=LightShadows.None?Mathf.Clamp01(sun.shadowStrength):0f;
                float intensity=host.r*.2126f+host.g*.7152f+host.b*.0722f;
                float authored=key.r*.2126f+key.g*.7152f+key.b*.0722f;
                key=intensity>.000001f?host*Mathf.Min(1f,authored/intensity):Color.black;
            }else if(saved!=null){
                key=new Color(saved.key.x,saved.key.y,saved.key.z,1);var basis=RaidLightMemory.Basis(Anchor);
                desired=basis*saved.direction;CastVector=basis*saved.cast;
                var local=new SphericalHarmonicsL2();
                for(int c=0;c<3;c++)for(int j=0;j<9;j++)local[c,j]=saved.irradiance[c*9+j];
                targetSH=RaidLightMemory.Rotate(local,basis);DirectVisibility=saved.visibility;
            }
            for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                float tsh=targetSH[c,j];
                if(float.IsNaN(tsh)||float.IsInfinity(tsh))tsh=0f;
                float msh=measuredSH[c,j];
                if(float.IsNaN(msh)||float.IsInfinity(msh))msh=tsh;
                measuredSH[c,j]=Mathf.LerpUnclamped(msh,tsh,follow);
            }
            SH=measuredSH;
            key=SanitizeColor(key);key.a=1;measuredSun=first?key:Color.LerpUnclamped(SanitizeColor(measuredSun),key,follow);MainColor=SanitizeColor(measuredSun);ShadowStrength=SanitizeUnit(strength);
            var unityProbe=hasRawUnityProbe?rawUnityProbe:RenderSettings.ambientProbe;
            float bounceCap=Mathf.Max(0.025f,ReferenceWhite*0.20f);
            float indoorShelterWeight=1f-Mathf.Clamp01((Sky-0.25f)/0.60f);
            float shFloorR=Mathf.Max(0f,SH[0,0]-SH[0,6])*0.55f*indoorShelterWeight;
            float shFloorG=Mathf.Max(0f,SH[1,0]-SH[1,6])*0.55f*indoorShelterWeight;
            float shFloorB=Mathf.Max(0f,SH[2,0]-SH[2,6])*0.55f*indoorShelterWeight;
            MeasuredBounceFill=map
                ?new Color(
                    Mathf.Min(bounceCap,Mathf.Max(shFloorR,measuredBounce.r*0.35f)),
                    Mathf.Min(bounceCap,Mathf.Max(shFloorG,measuredBounce.g*0.35f)),
                    Mathf.Min(bounceCap,Mathf.Max(shFloorB,measuredBounce.b*0.35f)),
                    1f)
                :Color.clear;
            var localFill=map?MeasuredBounceFill:Color.clear;
            BakedSky=new Color(Mathf.Max(0,unityProbe[0,0])+localFill.r,Mathf.Max(0,unityProbe[1,0])+localFill.g,Mathf.Max(0,unityProbe[2,0])+localFill.b,1);
            float nearbyEnergy=0;
            for(int k=0;k<4;k++){
                var l=LocalLights[k];if(l.Source==null || LocalResponse.DiffuseOnly[k])continue;
                float fall=LocalLightSet.Falloff(l.Source,Anchor.LightHead.position);
                nearbyEnergy+=((Color)l.Color).grayscale*l.Weight*LocalResponse.Contribution(k)*fall/(1+fall*LocalResponse.Shoulder[k]);
            }
            float directWeight=map && Aperture!=null && Aperture.Texture!=null?Aperture.At(Anchor.LightHead.position):DirectVisibility;
            LocalBudget=nearbyEnergy;DirectBudget=nearbyEnergy+MainColor.grayscale*directWeight;
            UpdateShaping(adapt,first?1f:TemporalResponse.Fraction(elapsed,.08f));
            float shDcLum=Mathf.Max(0,SH[0,0]*.2126f+SH[1,0]*.7152f+SH[2,0]*.0722f);
            EyeIlluminance=Mathf.Clamp01((DirectBudget+shDcLum)/Mathf.Max(.01f,ReferenceWhite));
            float meterFollow=first?1f:TemporalResponse.Fraction(elapsed,.050f);
            TrackLowLight(meterFollow);
            // Use the unshadowed key, filtered on the same clock as the actor's
            // irradiance. A sunlit scene seen through trees isn't overcast.
            float skyTarget=map && !IsPortrait && BattleLighting.ReadyForWorld && RaidWorldReady.IsBattleRaid ? OvercastLighting.Measure(skyDc, Sky, sample.Interior, MainColor.grayscale) : 0f;
            // MainColor and Sky have already been filtered. A second slow
            // filter would briefly crush metals at the end of a cloud transition.
            OvercastSupport=map ? Mathf.Lerp(OvercastSupport,skyTarget,meterFollow) : 0f;
            float sceneY=MainColor.r*.2126f+MainColor.g*.7152f+MainColor.b*.0722f;
            float referenceY=referenceSun.r*.2126f+referenceSun.g*.7152f+referenceSun.b*.0722f;
            PaintedSun=referenceY>.00001f?referenceSun*(sceneY/referenceY):MainColor;
            if(!map && (saved==null || saved.surfaceResponse<3))PaintedSun=MainColor;
            // Soft-knee compress solar + ambient peak irradiance so pale GFL2 skin, white hair,
            // and light outfits never clip to pure white under bright EFT sun + Prism auto-exposure.
            PaintedSun*=SolarHighlightScale(MainColor,ReferenceWhite);
            float sunLum=PaintedSun.r*.2126f+PaintedSun.g*.7152f+PaintedSun.b*.0722f;
            float totalKeyAndAmb=shDcLum+sunLum;
            float whiteKnee=Mathf.Max(0.05f,ReferenceWhite*0.54f);
            if(map && totalKeyAndAmb>whiteKnee && sunLum>0.0001f){
                float over=totalKeyAndAmb-whiteKnee;
                float span=Mathf.Max(0.05f,ReferenceWhite*0.26f);
                float targetTotal=whiteKnee+(over*span)/(over+span);
                float allowedSun=Mathf.Max(sunLum*0.38f,targetTotal-shDcLum);
                PaintedSun*=Mathf.Clamp(allowedSun/sunLum,0.38f,1f);
            }
            // When the live EFT light crosses zero, its screen shadow pass stops.
            // The exposure meter still needs its filtered energy, but the direct
            // term must not reappear at full visibility when the mask is absent.
            // Do not treat a missing light reference as a zero sample.
            if(map && !IsPortrait && sun!=null && sun.intensity<=0f && RaidWorldReady.IsBattleRaid)
                PaintedSun=Color.black;
            PaintedSun=SanitizeColor(PaintedSun);
            PaintedSun.a=1f;
            if(float.IsNaN(desired.x)||float.IsNaN(desired.y)||float.IsNaN(desired.z)||desired.sqrMagnitude<1e-6f)desired=Vector3.up;
            Direction=map||first?desired.normalized:Vector3.Slerp(Direction.sqrMagnitude>1e-6f?Direction:Vector3.up,desired,follow).normalized;
            SurfaceCube=null;
            if(reflectionDonor!=null && reflectionDonor.Reflection!=null){
                CopyReflectionFrom(reflectionDonor);
                return;
            }
            reflections.Begin();
            probes.Clear();
            float localWeight=0;
            var mapReflection=map?Shader.GetGlobalTexture("_MyGlobalReflectionProbe"):null;
            bool hasSkyMap=mapReflection!=null && mapReflection.dimension==TextureDimension.Cube && Sky>0.08f;
            bool restore=hasSkyMap && OvercastSupport>.0001f;
            // Only a mixture of local and global probes needs another blend.
            // A single calibrated cube is reused, including all of its mips.
            bool mixSurface=false;
            // Bound uncalibrated indoor EFT ReflectionProbes by measured character illuminance
            // and sky openness so distant room skylight probes cannot paint cyan glass rims onto
            // strand hair (which consumes cb1[14].x directly at sharp mips) in dark/warm rooms.
            float probeEnergyScale=map?Mathf.Clamp(EyeIlluminance*1.25f+0.26f,0.28f,1.05f):1f;
            float indoorProbeRetention=map?Mathf.Lerp(0.42f,1.0f,Mathf.Clamp01(Sky/0.45f))*Mathf.Clamp01(EyeIlluminance*1.25f+0.32f):1f;
            if(map && renderer!=null){
                renderer.GetClosestReflectionProbes(probes);
                for(int pi=0;pi<probes.Count;pi++){
                    var item=probes[pi];var probe=item.probe;
                    if(probe!=null&&probe.texture!=null&&item.weight>0&&(probe.textureHDRDecodeValues.x>0||probe.intensity<=0))
                        localWeight+=item.weight;
                }
                mixSurface=restore && (localWeight>0f || mixedSurface!=null);
                if(mixSurface){
                    if(mixedSurface==null)mixedSurface=new ReflectionMixer(blendShader);
                    mixedSurface.Begin();
                }
                float normalizer=Mathf.Max(1f,localWeight);
                float retainedLocal=0f;
                for(int pi=0;pi<probes.Count;pi++){
                    var item=probes[pi];var probe=item.probe;
                    if(probe!=null && probe.texture!=null && item.weight>0 && (probe.textureHDRDecodeValues.x>0||probe.intensity<=0)){
                        var hdr=probe.textureHDRDecodeValues;
                        hdr.x=Mathf.Min(hdr.x,Mathf.Max(0.08f,ReferenceWhite*probeEnergyScale));
                        float w=(item.weight/normalizer)*indoorProbeRetention;
                        reflections.Add(probe.texture,hdr,w);
                        if(mixSurface)mixedSurface.Add(probe.texture,hdr,w);
                        retainedLocal+=w;
                    }
                }
                localWeight=retainedLocal;
            }
            float remainder=Mathf.Max(0,1f-localWeight);
            float receiverGain=map?Mathf.Lerp(0.38f,0.56f,Mathf.Clamp01(EyeIlluminance*0.80f+Sky*0.25f)):1f;
            if(remainder>0){
                Texture environment;float materialGain=1f;
                if(hasSkyMap){
                    float response=EftAmbientBridge.GetBottomShadeOffset(mapReflection);
                    environment=environmentReflection.FromGlobal(mapReflection,new Vector4(1,1,0,0),SH,response,now,asyncCubeCb,maxCubeSize);
                    // FromGlobal has already bounded the six hemispheres by the
                    // measured irradiance. Correct only that input, before local
                    // HDR probes are mixed. Never scale a borrowed cube twice.
                    float weatherGain=EftAmbientBridge.GetWetnessReflectionGain(mapReflection);
                    materialGain=weatherGain*probeEnergyScale;
                    if(restore){
                        float gain=OvercastLighting.MapGain(weatherGain,probeEnergyScale,receiverGain,OvercastSupport);
                        var surface=new Vector4(gain,1,0,0);
                        if(mixSurface)mixedSurface.Add(environment,surface,remainder);
                        else { SurfaceCube=environment;SurfaceDecode=surface; }
                    }
                }else{
                    int emitCount=0;
                    Vector3 headPos=Anchor.LightHead.position;
                    for(int li=0;li<4;li++){
                        var ls=LocalLights[li];
                        if(ls.Source==null || ls.Weight<=0f || LocalResponse.Visible[li]<=0.001f)continue;
                        float fall=LocalLightSet.Falloff(ls.Source,headPos);
                        Color lc=ls.Color*(ls.Weight*LocalResponse.Contribution(li)*fall/(1f+fall*LocalResponse.Shoulder[li]));
                        if(lc.maxColorComponent<=0.002f)continue;
                        Vector3 lDir=ls.Source.type==LightType.Directional?-ls.Source.transform.forward:(ls.Source.transform.position-headPos).normalized;
                        emitterDirs[emitCount]=new Vector4(lDir.x,lDir.y,lDir.z,0f);
                        emitterColors[emitCount]=new Vector4(lc.r,lc.g,lc.b,1f);
                        emitCount++;
                    }
                    environment=environmentReflection.FromSceneRig(SH,Direction,MainColor*directWeight,emitterDirs,emitterColors,emitCount,now);
                }
                reflections.Add(environment,new Vector4(materialGain,1,0,0),remainder);
            }
            Reflection=reflections.Resolve(now,out ReflectionDecode,asyncCubeCb,maxCubeSize);
            if(mixSurface)SurfaceCube=mixedSurface.Resolve(now,out SurfaceDecode,asyncCubeCb,maxCubeSize);
            if(SurfaceCube!=null){
                SurfaceDecode.x*=receiverGain;
                SurfaceDecode=ReflectionMixer.SanitizeDecode(SurfaceDecode);
            }
            ReflectionDecode.x*=receiverGain;
            ReflectionDecode=ReflectionMixer.SanitizeDecode(ReflectionDecode);
        }
        private static float SanitizeUnit(float v){return (float.IsNaN(v)||float.IsInfinity(v))?0f:Mathf.Clamp01(v);}
        private static Color SanitizeColor(Color c){
            float r=(float.IsNaN(c.r)||float.IsInfinity(c.r))?0f:Mathf.Max(0f,c.r);
            float g=(float.IsNaN(c.g)||float.IsInfinity(c.g))?0f:Mathf.Max(0f,c.g);
            float b=(float.IsNaN(c.b)||float.IsInfinity(c.b))?0f:Mathf.Max(0f,c.b);
            return new Color(r,g,b,1f);
        }
        /// <summary>
        /// Redline 2: Zero-raycast, zero-cubemap-bake cold-start initializer used when a newly visible distant
        /// actor is rate-limited behind MaxBotRefreshesPerFrame and no same-environment (indoor/outdoor) donor exists.
        /// Guarantees sunlit outdoor enemies spotted from a dark indoor room are bright and accurate on Frame 1!
        /// </summary>
        internal void InitializeColdStartFast(EnvironmentSample sample,Light sun,double now,Texture fallbackCube)
        {
            bool indoor=sample.Interior>0.5f;
            Sky=indoor?0.15f:0.90f;
            SunVisibility=DirectVisibility=indoor?0.0f:1.0f;
            WorldPost.post=livePost;
            Mix.Update(sample.Hour,sample.Cloud,sample.Interior,now);
            daylight.Update(sample.Hour,sample.Cloud,0f,now);
            Array.Clear(GradeWeights,0,GradeWeights.Length);
            Color referenceSun=Color.black,key=Color.clear;
            float strength=0f;
            for(int i=0;i<daylight.Count;i++)if(daylight[i]>0){
                referenceSun+=SourceEnvironments.LinearKey(set.Profiles[i].lighting)*daylight[i];
            }
            for(int i=0;i<Mix.Count;i++){
                float w=Mix[i];if(w<=0)continue;
                var light=set.Profiles[i].lighting;
                key+=SourceEnvironments.LinearKey(light)*w;
                strength+=light.shadowStrength*w;
                GradeWeights[set.GradeIndices[i]]+=w;
            }
            AuthoredSkyKey=referenceSun;
            AuthoredModelKey=key;
            var targetSH=new SphericalHarmonicsL2();
            bool hasSky=EftAmbientBridge.TryGetSkyHarmonics(out var actual);
            SceneRoomDirection=Vector3.zero;
            SceneSkyAmbient=0f;
            SceneRoomBounce=hasSky?MeasureRoomBounce(actual,out SceneRoomDirection,out SceneSkyAmbient,out _):Color.black;
            if(hasSky)targetSH=actual;
            else targetSH=RenderSettings.ambientProbe;
            if(indoor){
                for(int c=0;c<3;c++)for(int j=0;j<9;j++)targetSH[c,j]*=0.35f;
            }
            float probeLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
            float minFloor=Mathf.Max(0.065f,ReferenceWhite*0.13f);
            if(probeLum<minFloor && hasSky){
                float skyDc=Mathf.Max(0f,actual[0,0]*.2126f+actual[1,0]*.7152f+actual[2,0]*.0722f);
                if(skyDc>0.015f){
                    targetSH.AddAmbientLight(Color.white*Mathf.Min(minFloor-probeLum,skyDc*0.35f));
                    probeLum=Mathf.Max(0f,targetSH[0,0]*.2126f+targetSH[1,0]*.7152f+targetSH[2,0]*.0722f);
                }
            }
            float pureIndoorFloor=Mathf.Min(0.068f,ReferenceWhite*0.13f);
            if(probeLum<pureIndoorFloor && (indoor || !hasSky)){
                targetSH.AddAmbientLight(new Color(0.92f,0.95f,1.0f,1f)*(pureIndoorFloor-probeLum));
            }
            DaylightSource=default;
            SH=measuredSH=targetSH;
            bool hasMapSun=sun!=null&&sun.isActiveAndEnabled&&sun.intensity>0;
            Direction=hasMapSun?-sun.transform.forward:Vector3.up;
            var host=hasMapSun?SunColor(sun):Color.black;
            strength*=hasMapSun && sun.shadows!=LightShadows.None?Mathf.Clamp01(sun.shadowStrength):0f;
            float intensity=host.r*.2126f+host.g*.7152f+host.b*.0722f;
            float authored=key.r*.2126f+key.g*.7152f+key.b*.0722f;
            key=intensity>.000001f?host*Mathf.Min(1f,authored/intensity):Color.black;
            key.a=1f;
            MainColor=measuredSun=key;
            ShadowStrength=strength;
            float sceneY=MainColor.r*.2126f+MainColor.g*.7152f+MainColor.b*.0722f;
            float referenceY=referenceSun.r*.2126f+referenceSun.g*.7152f+referenceSun.b*.0722f;
            PaintedSun=(referenceY>.00001f?referenceSun*(sceneY/referenceY):MainColor)*SolarHighlightScale(MainColor,ReferenceWhite);
            PaintedSun.a=1f;
            float shDcLum=Mathf.Max(0,SH[0,0]*.2126f+SH[1,0]*.7152f+SH[2,0]*.0722f);
            LocalBudget=0f;
            // Cold spawns have no measured local probe yet. Stay conservative
            // under a roof until the first real sample; never invent a key.
            UpdateShaping(false,1f);Opening=OpeningSample=0f;
            if(!IsPortrait && BattleLighting.ReadyForWorld && RaidWorldReady.IsBattleRaid){
                raidSH=SH;
                UpdateIncident(1f,0f,hasSky?RaidRelight.Y(actual):0f,ref raidSH,default,false);
                raidBounce=Color.clear;
                hasIncident=true;
            }
            DirectBudget=MainColor.grayscale*DirectVisibility;
            EyeIlluminance=Mathf.Clamp01((DirectBudget+shDcLum)/Mathf.Max(.01f,ReferenceWhite));
            CastVector=Direction*(DirectVisibility>0.01f?1f:0f);
            TrackLowLight(1f);
            // The cold path borrows a raw cube, never a calibrated surface.
            OvercastSupport=0f;SurfaceCube=null;
            BakedSky=new Color(Mathf.Max(0,SH[0,0]),Mathf.Max(0,SH[1,0]),Mathf.Max(0,SH[2,0]),1f);
            MeasuredBounceFill=Color.clear;
            var mapRefl=Shader.GetGlobalTexture("_MyGlobalReflectionProbe");
            Reflection=(mapRefl!=null && mapRefl.dimension==TextureDimension.Cube)?mapRefl:fallbackCube;
            ReflectionDecode=new Vector4(Mathf.Lerp(0.35f,0.55f,EyeIlluminance),1f,0f,0f);
            LastInterior=sample.Interior;
        }
        private static Color SunColor(Light l){
            var actual=l.color.linear*l.intensity;
            if(l.useColorTemperature && GraphicsSettings.lightsUseColorTemperature)actual*=Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature);
            return actual;
        }
        internal static float SolarHighlightScale(Color solar,float referenceWhite){
            float luminance=.2126f*solar.r+.7152f*solar.g+.0722f*solar.b;
            float bright=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.32f,.78f,luminance/Mathf.Max(.0001f,referenceWhite)));
            return Mathf.Lerp(1f,.68f,bright);
        }
        internal void CopyLightingFrom(SubjectEnvironment donor){
            if(donor==null || ReferenceEquals(donor,this))return;
            borrowedLightingAt=donor.LastLightingSampleAt;
            DaylightSource=donor.DaylightSource;
            SceneRoomBounce=donor.SceneRoomBounce;
            SceneRoomDirection=donor.SceneRoomDirection;
            SceneSkyAmbient=donor.SceneSkyAmbient;
            SH=measuredSH=donor.SH;
            MainColor=measuredSun=donor.MainColor;
            PaintedSun=donor.PaintedSun;
            BakedSky=donor.BakedSky;
            MeasuredBounceFill=donor.MeasuredBounceFill;
            measuredBounce=donor.measuredBounce;
            AuthoredSkyKey=donor.AuthoredSkyKey;
            AuthoredModelKey=donor.AuthoredModelKey;
            AuthoredModelDirection=donor.AuthoredModelDirection;
            AuthoredModelAmbient=donor.AuthoredModelAmbient;
            AuthoredSkyAmbient=donor.AuthoredSkyAmbient;
            DirectBudget=donor.DirectBudget;
            LocalBudget=donor.LocalBudget;
            EyeIlluminance=donor.EyeIlluminance;
            HighlightSupport=donor.HighlightSupport;
            raidSH=donor.raidSH;hasIncident=donor.hasIncident;
            Opening=donor.Opening;
            IncidentAmbient=donor.IncidentAmbient;IndirectSupport=donor.IndirectSupport;
            shapeTotal=donor.shapeTotal;shapeCrowding=donor.shapeCrowding;SoftFill=donor.SoftFill;
            PortraitEnergy=donor.PortraitEnergy;raidBounce=donor.raidBounce;
            OvercastSupport=donor.OvercastSupport;
            DuskSky=donor.DuskSky;
            LocalSupport=donor.LocalSupport;
            KeySupport=donor.KeySupport;
            ActiveEyeSparkle=donor.ActiveEyeSparkle;
            Direction=donor.Direction;
            CastVector=donor.CastVector;
            ShadowStrength=donor.ShadowStrength;
            Sky=donor.Sky;
            SunVisibility=donor.SunVisibility;
            DirectVisibility=donor.DirectVisibility;
            CopyReflectionFrom(donor);
            WorldPost.post=donor.WorldPost.post;
            if(GradeWeights.Length==donor.GradeWeights.Length)
                Array.Copy(donor.GradeWeights,GradeWeights,GradeWeights.Length);
        }
        private void CopyReflectionFrom(SubjectEnvironment donor){
            Reflection=donor.Reflection;
            ReflectionDecode=donor.ReflectionDecode;
            SurfaceCube=donor.SurfaceCube;
            SurfaceDecode=donor.SurfaceDecode;
        }
        public void Dispose(){mixedSurface?.Dispose();Aperture?.Dispose();Cookies.Dispose();reflections.Dispose();environmentReflection.Dispose();}
    }
}
