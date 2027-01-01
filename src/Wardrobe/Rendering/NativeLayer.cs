using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    internal sealed class NativeLayer : IDisposable
    {
        private readonly CharacterOcclusion occlusion;
        private sealed class Entry
        {
            internal SkinnedMeshRenderer R;internal int InstanceId;internal ICharacterRenderAnchor Rig;internal SubjectEnvironment State;internal int Slot;
            internal Material[] Support;internal NativeLibrary.Surface[] Source;
            internal bool LightingCompatible,NeedsLayeredSun;
            internal int[] ConsolidatedShadowSubs;
            internal bool[] ConsolidatedShadowCullOff;
            internal bool[] SubFoldedInShadow;
            internal bool[] SubMicroNoShadow;
            internal Transform LeftEye,RightEye;
        }
        private sealed class DrawItem
        {
            internal Entry E;internal int Sub,RenderQueue;internal Material M;internal NativeLibrary.Surface Source;internal bool SkipOutline,SkipSecondaryPasses;
        }
        private sealed class DrawItemComparer : IComparer<DrawItem>
        {
            internal static readonly DrawItemComparer Instance=new DrawItemComparer();
            public int Compare(DrawItem a,DrawItem b)
            {
                int cmp=a.RenderQueue.CompareTo(b.RenderQueue);
                if(cmp!=0)return cmp;
                cmp=a.Sub.CompareTo(b.Sub);
                if(cmp!=0)return cmp;
                cmp=a.E.Slot.CompareTo(b.E.Slot);
                return cmp!=0?cmp:a.E.InstanceId.CompareTo(b.E.InstanceId);
            }
        }
        private struct SubmeshMeta
        {
            internal bool HasOutlineBias,HasScreenPix,HasSceneDiffuse,FlattenFace,HasReflectionIntensity,HasLampCookies,HasNativeSun,HasSunVolume;
            internal float AuthoredOutlineBias,AuthoredSpecular,AuthoredReflectionIntensity;
            internal bool HasStrandLobe;
            internal float AuthoredAnisotropy,LastAnisotropy;
            internal Vector4 BoundScreenPix,LastStrandLampScale;
            internal Texture BoundSceneDiffuse,BoundLampCookies,BoundNativeSun,BoundSunVolume,BoundPriorSun;
            internal float LastOutlineBias,LastSpecular,LastReflection,LastStrandShare;
            internal float AuthoredFaceWidth,LastFaceWidth;
            internal sbyte MainShadowState,AddShadowState;
            internal int LightingVersion;
        }
        private sealed class DrawData
        {
            internal Entry E;internal Material[] Mats;internal SubmeshMeta[] Meta;internal DrawItem[] Draws;internal ComputeBuffer Fragment,SurfaceFragment;
            internal Texture BoundCube,BoundSurfaceCube;
            internal readonly Vector4[] Data=new Vector4[33];
            internal Vector3 LastMainDir;
            internal Color LastMainColor;
            internal Vector4 LastCastVec,LastThresholdVec;
            internal int LastLightCount=-1;
            internal float LastFaceSoftening,LastDaylight;
            internal Vector3 LastFaceAxis;
            internal int LastLightsHash;
            internal int LightingVersion;
            internal void Release(){foreach(var m in Mats)if(m!=null)Object.Destroy(m);if(Fragment!=null)Fragment.Release();if(SurfaceFragment!=null)SurfaceFragment.Release();}
        }
        private sealed class Frame
        {
            internal Camera Cam;internal RenderTexture Lit,Aux,Coverage;internal Material Compose,PreviewGrade;internal bool UsedCameraColor;internal WorldSurfaceComposite WorldSurface;
            internal Action<Shader,RenderTexture> BindContour;
            internal SourcePostFrame Post;internal DepthTextureMode InitialDepth;
            internal int ShadedFrame=-1,AOVisits;internal bool World,RawSun,DepthReady,BattleResponse,Simple,Shaping;internal PrismEffects Prism;internal Behaviour ScopeTonemap;internal string PreviewSource;
            internal SourceShadowAtlas Shadows;internal CameraIllumination SceneLight;
            internal CommandBuffer Prepass,Color,Present;
            internal SignatureHeldLayer Held;
            internal List<SignatureHeldModel> HeldGroup;
            internal bool PrepassHooked;
            internal readonly Dictionary<int,DrawData> Data=new Dictionary<int,DrawData>();
            internal readonly List<DrawItem> Items=new List<DrawItem>();
            internal readonly Dictionary<Material,int> Saved=new Dictionary<Material,int>();
            internal readonly Dictionary<Material,int> SavedQueues=new Dictionary<Material,int>();
            internal void Release()
            {
                RestorePasses(this);
                if(Cam!=null){
                    if(PrepassHooked && Prepass!=null)Cam.RemoveCommandBuffer(CameraEvent.AfterGBuffer,Prepass);
                    Cam.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque,Color);
                    if(Present!=null)Cam.RemoveCommandBuffer(CameraEvent.AfterImageEffects,Present);
                    if((InitialDepth&DepthTextureMode.Depth)==0 && Cam.depthTextureMode==(InitialDepth|DepthTextureMode.Depth))Cam.depthTextureMode=InitialDepth;
                }
                PrepassHooked=false;
                if(SceneLight!=null)SceneLight.Dispose();
                if(Prepass!=null)Prepass.Release();if(Color!=null)Color.Release();if(Present!=null)Present.Release();
                Held?.Dispose();Held=null;
                foreach(var v in Data.Values)v.Release();Data.Clear();
                ReleaseTarget(ref Lit);ReleaseTarget(ref Aux);if(Post!=null)Post.Dispose();if(Shadows!=null)Shadows.Dispose();if(WorldSurface!=null)WorldSurface.Dispose();
                if(Compose!=null)Object.Destroy(Compose);if(PreviewGrade!=null)Object.Destroy(PreviewGrade);
            }
        }

        private static readonly string[] AutoPasses={"DEFERRED","FORWARD_DELTA","Meta","ForwardBase","ForwardAdd","FORWARDBASE","FORWARDADD","Always","FORWARD","FORWARD_ADD","OUTLINE","FRONT","BACK","FRONT_ADD","BACK_ADD"};
        private static readonly RenderTargetIdentifier[] DeferredGBufferHdr={BuiltinRenderTextureType.GBuffer0,BuiltinRenderTextureType.GBuffer1,BuiltinRenderTextureType.GBuffer2,BuiltinRenderTextureType.CameraTarget};
        private static readonly RenderTargetIdentifier[] DeferredGBufferLdr={BuiltinRenderTextureType.GBuffer0,BuiltinRenderTextureType.GBuffer1,BuiltinRenderTextureType.GBuffer2,BuiltinRenderTextureType.GBuffer3};
        private static readonly int GlobalOutlineBias=Shader.PropertyToID("GlobalCharOutlineZBias"),MaterialOutlineBias=Shader.PropertyToID("_OutlineZBias");
        private static readonly int MainPosition=Shader.PropertyToID("_D8inLightPosition"),MainColor=Shader.PropertyToID("_D8inLightColor"),
            Threshold=Shader.PropertyToID("_D8adowThresholdLightDirection"),Count=Shader.PropertyToID("_D8ditionalLightsCount"),
            Positions=Shader.PropertyToID("_D8ditionalLightsPosition"),Colors=Shader.PropertyToID("_D8ditionalLightsColor"),
            Attenuation=Shader.PropertyToID("_D8ditionalLightsAttenuation"),Directions=Shader.PropertyToID("_D8ditionalLightsSpotDir"),
            Cube=Shader.PropertyToID("_DST8_SpecCube0");
        private static readonly int ShadowTexture=Shader.PropertyToID("_D8inLightShadowmapTexture"),ShadowMatrices=Shader.PropertyToID("_D8inLightWorldToShadow"),
            ShadowParams=Shader.PropertyToID("_D8inLightShadowParams"),ShadowSize=Shader.PropertyToID("_D8inLightShadowmapSize"),
            CascadeDepthBias=Shader.PropertyToID("_D8scadeDepthBiasArray"),CascadeNormalBias=Shader.PropertyToID("_D8scadeNormalBiasArray");
        private static readonly int AnisotropyId=Shader.PropertyToID("_Anisotropy");
        private static readonly int FillAmountId=Shader.PropertyToID("_FillAmount"),ScreenPixId=Shader.PropertyToID("_DstScreenPix"),
            SceneDiffuseId=Shader.PropertyToID("_DstSceneDiffuse"),SpecularIntensityId=Shader.PropertyToID("_SpecularIntensity"),
            ReflectionIntensityId=Shader.PropertyToID("_ReflectionIntensity"),LampCookiesId=Shader.PropertyToID("_DstLampCookies"),
            NativeSunId=Shader.PropertyToID("_DstNativeSun"),SunVolumeId=Shader.PropertyToID("_DstSunVolume"),
            PriorSunId=Shader.PropertyToID("_DstPriorSun"),HairCastVectorId=Shader.PropertyToID("_DstHairCastVector");
        private static readonly Matrix4x4[] ScreenReceiverMatrices=MakeReceiverMatrices();
        private static readonly int LocalShadowTexture=Shader.PropertyToID("_D8ditionalLightsShadowmapTexture"),LocalShadowMatrices=Shader.PropertyToID("_D8ditionalLightsWorldToShadow"),
            LocalShadowParams=Shader.PropertyToID("_D8ditionalShadowParams"),LocalShadowSize=Shader.PropertyToID("_D8ditionalShadowmapSize");
        private readonly Matrix4x4[] localMatrices=new Matrix4x4[4],sourceSunMatrices=new Matrix4x4[5];
        private readonly Vector4[] localShadowWeights=new Vector4[4];
        private const int MaxBotRefreshesPerFrame=3;
        // Default-OFF live diagnostic isolators for raid wireframe/black-line A/B testing (zero default impact).
        internal static bool DiagSkipOutline, DiagSkipHostIrradiance, DiagSkipNativeShadows, DiagUseOriginalShader, DiagDisableAOProtect, DiagSkipPrepass;
        private int botRefreshFrame=-1,botRefreshesThisFrame;
        private readonly List<SubjectEnvironment> activeDonors=new List<SubjectEnvironment>(32);
        private readonly Dictionary<SubjectEnvironment,List<Entry>> subjectEntries=new Dictionary<SubjectEnvironment,List<Entry>>();
        private readonly List<KeyValuePair<Entry,float>> prepassCandidates=new List<KeyValuePair<Entry,float>>(64);
        private readonly HashSet<int> prepassEntryIds=new HashSet<int>();
        private readonly HashSet<int> receiverEntryIds=new HashSet<int>();
        private readonly HashSet<int> coverageConsolidatedDrawn=new HashSet<int>();
        private readonly List<Rect> raidScissorRects=new List<Rect>(16);
        private readonly Dictionary<Shader,int> supportPassMaskCache=new Dictionary<Shader,int>(64);
        private static readonly ShaderTagId LightModeTagId=new ShaderTagId("LightMode");
        private static readonly int[] BoxEdgeA={0,2,4,6, 0,1,4,5, 0,1,2,3};
        private static readonly int[] BoxEdgeB={1,3,5,7, 2,3,6,7, 4,5,6,7};
        private readonly Vector3[] scissorViewCorners=new Vector3[8];
        private readonly float[] scissorCornerDepths=new float[8];
        private static Matrix4x4[] MakeReceiverMatrices()
        {
            // The source tests that the comparison coordinate lies inside the atlas. An equally
            // weighted set of identical screen visibility samples must pass this native bounds check.
            var m=Matrix4x4.zero;m.SetColumn(3,new Vector4(.5f,.5f,.5f,1f));
            return new[]{m,m,m,m,m};
        }
        private readonly NativeLibrary source;private readonly Material coverage;
        private readonly Dictionary<ICharacterRenderAnchor,SubjectEnvironment> subjects=new Dictionary<ICharacterRenderAnchor,SubjectEnvironment>();
        private readonly Dictionary<int,Entry> entries=new Dictionary<int,Entry>();
        private readonly Dictionary<Camera,Frame> frames=new Dictionary<Camera,Frame>();
        private readonly Plane[] planes=new Plane[6];
        private readonly List<Entry> visible=new List<Entry>();private readonly List<int> dead=new List<int>();
        private readonly Vector4[] strandColours=new Vector4[4];
        private readonly Vector4[] skinColours=new Vector4[4];
        private readonly Vector4[] lightsPos=new Vector4[4],lightsCol=new Vector4[4],lightsAtt=new Vector4[4],lightsDir=new Vector4[12];
        private readonly Light[] chosen=new Light[4];
        private readonly RaidLightMemory memory;private readonly RaidCameraColor battleColor;private readonly RaidVisibilityProbe visibilityProbe;
        private SubjectEnvironment castingSubject;
        private readonly List<Renderer> hiddenCasters=new List<Renderer>();
        private readonly Mesh triangle;private bool hooked,failed;private int lastPrunedFrame=-300,lastApertureSweepFrame=-1;
        private readonly Action<CommandBuffer,Vector3,int> recordNativeCastersAction;
        private readonly Action<bool> excludeCharacterCastersAction;
        private readonly Dictionary<int,(Shader shader,bool isEyeBlend)> eyeBlendShaderCache=new Dictionary<int,(Shader,bool)>(64);
        private static readonly RenderTargetIdentifier[] mrtPair=new RenderTargetIdentifier[2];
        private Camera lastInvCam;
        private bool lastInvCamResult;
        private int beforeCallSeq;

        private bool IsInventoryCamera(Camera cam)
        {
            if(cam==null || cam.targetTexture==null)return false;
            if(ReferenceEquals(cam,lastInvCam))return lastInvCamResult;
            lastInvCam=cam;
            lastInvCamResult=cam.name.IndexOf("inventory",StringComparison.OrdinalIgnoreCase)>=0;
            return lastInvCamResult;
        }
        private bool IsEyeBlendShader(Shader sh)
        {
            if(sh==null)return false;
            int id=sh.GetInstanceID();
            if(eyeBlendShaderCache.TryGetValue(id,out var cached) && ReferenceEquals(cached.shader,sh))
                return cached.isEyeBlend;
            if(eyeBlendShaderCache.Count>256)eyeBlendShaderCache.Clear();
            bool val=sh.name.IndexOf("eyeblend",StringComparison.Ordinal)>=0;
            eyeBlendShaderCache[id]=(sh,val);
            return val;
        }
        private Vector3 GetShadowCenter(SubjectEnvironment st)
        {
            if(st.CachedShadowCenterSeq==beforeCallSeq)return st.CachedShadowCenter;
            st.CachedShadowCenterSeq=beforeCallSeq;
            return st.CachedShadowCenter=st.Anchor.ShadowCenter;
        }
        private bool IsCorpseState(SubjectEnvironment st)
        {
            if(st.OwnerPlayer?.HealthController!=null)return !st.OwnerPlayer.HealthController.IsAlive;
            var root=st.OwnerRoot;
            if(root==null)return false;
            if(st.CorpseCheckedSeq!=beforeCallSeq || !ReferenceEquals(st.CorpseCheckedRoot,root))
            {
                st.CorpseCheckedSeq=beforeCallSeq;
                st.CorpseCheckedRoot=root;
                st.IsCorpseCached=root.GetComponent<EFT.Interactive.Corpse>()!=null;
            }
            return st.IsCorpseCached;
        }

        internal NativeLayer(NativeLibrary source, Material coverage)
        {
            if(coverage==null)throw new InvalidDataException("Visible-depth coverage is required by the native colour layer.");
            this.source=source;this.coverage=coverage;occlusion=new CharacterOcclusion(source.Host.CharacterOcclusion);memory=new RaidLightMemory(source.Environments.Profiles.Length);battleColor=new RaidCameraColor(source.Host);visibilityProbe=new RaidVisibilityProbe(source.Host.ProbeVisibility);
            recordNativeCastersAction=RecordNativeCasters;
            excludeCharacterCastersAction=ExcludeCharacterCasters;
            triangle=new Mesh{name="Destroyer host composite"};triangle.vertices=new[]{new Vector3(-1,-1,0),new Vector3(3,-1,0),new Vector3(-1,3,0)};
            triangle.triangles=new[]{0,1,2};triangle.UploadMeshData(true);
        }
        internal bool Active { get { return !failed; } }
        internal bool ShadowMaterials(OriginalRig rig,out Material back,out Material both)
        {
            back=both=null;
            if (rig==null || !subjects.TryGetValue(rig,out var state) || state.IsPortrait ||
                !subjectEntries.TryGetValue(state,out var list)) return false;
            foreach (var entry in list)
            {
                if(entry.Support==null)continue;
                foreach (var m in entry.Support)
                {
                    if (m==null) continue;
                    if (back==null) back=source.GetConsolidatedShadowSupport(m,false);
                    if (both==null) both=source.GetConsolidatedShadowSupport(m,true);
                    if (back!=null && both!=null) return true;
                }
            }
            return back || both;
        }
        internal SubjectEnvironment WorldLighting(OriginalRig rig) =>
            !failed && rig!=null && subjects.TryGetValue(rig,out var e) && !e.IsPortrait && e.WorldInitialized ? e : null;
        internal bool CanShade(Camera cam,bool raid)
        {
            return !failed && cam!=null && !cam.stereoEnabled && cam.cameraType==CameraType.Game &&
                (raid || cam.targetTexture!=null || PreviewResources.IsCamera(cam));
        }
        internal bool ReferencesAnyMaterial(Material[] mats)
        {
            return ReferencesAnyMaterial((IList<Material>)mats);
        }
        internal bool ReferencesAnyMaterial(IList<Material> mats)
        {
            if(mats==null || mats.Count==0 || entries.Count==0)return false;
            foreach(var entry in entries.Values)
            {
                if(entry.R==null || entry.Support==null)continue;
                for(int i=0;i<entry.Support.Length;i++)
                {
                    var sup=entry.Support[i];
                    if(ReferenceEquals(sup,null) || sup==null)continue;
                    for(int j=0;j<mats.Count;j++)
                        if(ReferenceEquals(sup,mats[j]))return true;
                }
            }
            return false;
        }
        private static bool HasInvalidSurface(Entry entry)
        {
            if(entry?.Source==null || entry.Source.Length==0)return true;
            bool anyValid=false;
            for(int i=0;i<entry.Source.Length;i++)
            {
                var s=entry.Source[i];
                if(s==null)continue;
                if(s.Material==null)return true;
                anyValid=true;
            }
            return !anyValid;
        }
        internal void Register(SkinnedMeshRenderer r,ICharacterRenderAnchor rig,int slot,bool isPortrait,EFT.Player player,Transform ownerRoot,bool isLocal,string profileId)
        {
            if(failed || r==null || rig==null)return;
            Unregister(r);
            var mats=r.sharedMaterials;
            if(mats==null || mats.Length==0)return;
            var sharedMesh=r.sharedMesh;
            int meshSubCount=sharedMesh!=null?sharedMesh.subMeshCount:-1;
            var mapped=new NativeLibrary.Surface[mats.Length];
            bool[] foldedInShadow=null;
            bool[] microNoShadow=null;
            List<int> consolidatedSubs=null;
            List<bool> consolidatedCullOff=null;
            bool anyMapped=false,lightingCompatible=true,needsLayeredSun=false;
            for(int i=0;i<mats.Length;i++)
            {
                var m=mats[i];
                if(m!=null && source.IsConsolidatedShadowMaterial(m,out bool cullOff))
                {
                    if(consolidatedSubs==null){consolidatedSubs=new List<int>(2);consolidatedCullOff=new List<bool>(2);}
                    consolidatedSubs.Add(i);
                    consolidatedCullOff.Add(cullOff);
                    continue;
                }
                if(meshSubCount>=0 && (i>=meshSubCount || sharedMesh.GetIndexCount(i)==0))continue;
                if(m!=null && source.Surfaces.TryGetValue(m,out var surf) && surf!=null && surf.Material!=null)
                {
                    mapped[i]=surf;
                    // Surface bindings change only when an entry is rebuilt. Keep shader
                    // compatibility and layer requirements off the per-camera draw loop.
                    lightingCompatible &= !surf.Scope.UnverifiedLighting &&
                        (surf.Receiver==null || surf.TaggedReceiver!=null);
                    needsLayeredSun |= surf.NeedsSurfaceDepth;
                    anyMapped=true;
                    if(source.IsNoShadowFoldedClone(m))
                    {
                        if(foldedInShadow==null)foldedInShadow=new bool[mats.Length];
                        foldedInShadow[i]=true;
                    }
                    else if(source.IsNoShadowMicroClone(m))
                    {
                        if(microNoShadow==null)microNoShadow=new bool[mats.Length];
                        microNoShadow[i]=true;
                    }
                }
            }
            if(!anyMapped)return;
            if(!subjects.TryGetValue(rig,out var state)){state=new SubjectEnvironment(rig,source){IsPortrait=isPortrait,IsLocal=isLocal,ProfileId=profileId,OwnerRoot=ownerRoot,OwnerPlayer=player};subjects.Add(rig,state);}
            state.ShadowRadius=Mathf.Max(state.ShadowRadius,Mathf.Clamp(r.localBounds.extents.magnitude*r.transform.lossyScale.magnitude/Mathf.Sqrt(3f),2f,4f));
            if(!isPortrait)battleColor.Watching=true;
            state.SetReceiver(r,slot,true);state.References++;int rid=r.GetInstanceID();
            var newEntry=new Entry{
                R=r,InstanceId=rid,Rig=rig,State=state,Slot=slot,Support=mats,Source=mapped,
                LightingCompatible=lightingCompatible,NeedsLayeredSun=needsLayeredSun,
                ConsolidatedShadowSubs=consolidatedSubs!=null?consolidatedSubs.ToArray():null,
                ConsolidatedShadowCullOff=consolidatedCullOff!=null?consolidatedCullOff.ToArray():null,
                SubFoldedInShadow=foldedInShadow,
                SubMicroNoShadow=microNoShadow,
                LeftEye=(isPortrait&&slot==2)?EftSceneBridge.FindSkeletonBone(r,"Destroyer::Face_Eye_L"):null,
                RightEye=(isPortrait&&slot==2)?EftSceneBridge.FindSkeletonBone(r,"Destroyer::Face_Eye_R"):null
            };
            entries[rid]=newEntry;
            if(!subjectEntries.TryGetValue(state,out var list)){list=new List<Entry>(4);subjectEntries.Add(state,list);}
            list.Add(newEntry);
            if(!hooked){CharacterOcclusionHook.Register(this);Camera.onPreCull+=Before;Camera.onPostRender+=After;hooked=true;}
        }
        internal void Unregister(SkinnedMeshRenderer r)
        {
            if(ReferenceEquals(r,null))return;
            int id=r.GetInstanceID();
            if(!RemoveEntry(id))return;
            var empty=new List<Camera>();
            foreach(var f in frames.Values){DrawData draw;if(f.Data.TryGetValue(id,out draw)){draw.Release();f.Data.Remove(id);}if(f.Prepass!=null)f.Prepass.Clear();f.Color.Clear();if(f.Present!=null)f.Present.Clear();if(f.Data.Count==0)empty.Add(f.Cam);}
            foreach(var cam in empty)ReleaseCamera(cam);
            if(entries.Count==0)Idle();
        }
        internal void ReleaseCamera(Camera camera){
            if(ReferenceEquals(camera,null))return;
            if(camera!=null){
                if(frames.TryGetValue(camera,out var frame) && frames.Remove(camera))frame.Release();
            }else{
                EftSceneBridge.PruneDeadKeys(frames,stale=>stale.Release());
            }
            EftSceneBridge.ReleaseCamera(camera);
            PreviewResources.Restore(camera);
        }
        private bool RemoveEntry(int id)
        {
            if(!entries.TryGetValue(id,out var entry))return false;
            entries.Remove(id);entry.State.SetReceiver(entry.R,entry.Slot,false);
            if(subjectEntries.TryGetValue(entry.State,out var list))list.Remove(entry);
            if(--entry.State.References==0){subjectEntries.Remove(entry.State);entry.State.Dispose();subjects.Remove(entry.Rig);
                if(!entry.State.IsPortrait){memory.Save();battleColor.RememberLatest();battleColor.Watching=subjects.Values.Any(s=>!s.IsPortrait);}}
            return true;
        }
        private void Before(Camera cam)
        {
            if(failed||cam==null||cam.cameraType!=CameraType.Game)return;
            long profStart=RaidPerfProfiler.Begin();
            Frame f=null;
            try
            {
                int curFrame=Time.frameCount;
                beforeCallSeq++;
                if(curFrame!=lastApertureSweepFrame){
                    lastApertureSweepFrame=curFrame;
                    foreach(var st in subjects.Values)st.Aperture?.CompleteIfStale(curFrame);
                }
                if(curFrame-lastPrunedFrame>=300){
                    lastPrunedFrame=curFrame;
                    EftSceneBridge.PruneDeadKeys(frames,stale=>stale.Release());
                    EftSceneBridge.PruneDeadCameras();
                    PreviewResources.PruneDeadCameras();
                    if(supportPassMaskCache.Count>1024)supportPassMaskCache.Clear();
                }
                frames.TryGetValue(cam,out f);
                if(f!=null){if(f.SceneLight!=null)f.SceneLight.Clear();f.ShadedFrame=-1;RestorePasses(f);if(f.Prepass!=null)f.Prepass.Clear();f.Color.Clear();if(f.Present!=null)f.Present.Clear();f.Items.Clear();}
                bool raid=EftSceneBridge.IsRaidWorldCamera(cam);
                if(raid && !RaidWorldReady.IsReady){EftSceneBridge.PrepareCameraSolarMask(cam,false,null);return;}
                bool portrait=!raid && (cam.targetTexture!=null||PreviewResources.IsCamera(cam));
                // Other preview, thermal/replacement and editor cameras keep EFT's regular material path.
                if(!CanShade(cam,raid)){if(raid)EftSceneBridge.PrepareCameraSolarMask(cam,false,null);return;}
                bool optic=raid && EftSceneBridge.IsOpticCamera(cam);
                GeometryUtility.CalculateFrustumPlanes(cam,planes);visible.Clear();dead.Clear();
                foreach(var kv in entries)
                {
                    var r=kv.Value.R;
                    if(r==null || HasInvalidSurface(kv.Value)){dead.Add(kv.Key);continue;}
                    var st=kv.Value.State;
                    if(st.IsPortrait!=portrait || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy || r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)
                        continue;
                    if(optic && st.IsLocal && st.OwnerPlayer!=null && st.OwnerPlayer.FirstPersonPointOfView)
                        continue;
                    if((cam.cullingMask&(1<<r.gameObject.layer))!=0 && GeometryUtility.TestPlanesAABB(planes,r.bounds))
                        visible.Add(kv.Value);
                }
                if(dead.Count>0){
                    foreach(var id in dead){RemoveEntry(id);foreach(var state in frames.Values){DrawData d;if(state.Data.TryGetValue(id,out d)){d.Release();state.Data.Remove(id);}}}
                    List<Camera> emptyCams=null;
                    foreach(var state in frames.Values){
                        if(state.Cam==null || (state.Data.Count==0 && !(ReferenceEquals(state.Cam,cam) && visible.Count>0)))
                            (emptyCams ?? (emptyCams=new List<Camera>(2))).Add(state.Cam);
                    }
                    if(emptyCams!=null){
                        for(int i=0;i<emptyCams.Count;i++){
                            var staleCam=emptyCams[i];
                            if(ReferenceEquals(staleCam,cam))f=null;
                            ReleaseCamera(staleCam);
                        }
                    }
                    if(entries.Count==0){Idle();return;}
                }
                if(visible.Count==0){
                    if(raid)EftSceneBridge.PrepareCameraSolarMask(cam,false,null);
                    if(portrait){
                        if(IsInventoryCamera(cam))
                            PortraitOcclusion.Update(cam,0f);
                        DefaultPortraitFraming.Native(cam);
                    }
                    if(!raid&&f!=null)ReleaseCamera(cam);
                    return;
                }
                if(portrait && IsInventoryCamera(cam))
                    PortraitOcclusion.Update(cam,MeasureVisibleEyeWidth(cam));
                bool nativeGearFraming=visible[0].Rig is OriginalRig gearRig && gearRig.WearsTarkovGear;
                if(portrait && nativeGearFraming)DefaultPortraitFraming.Native(cam);
                else if(portrait && DefaultPortraitFraming.NeedsMeasure(cam,visible[0].Rig)){
                    Entry head=null,feet=null,body=null;var rig=visible[0].Rig;
                    foreach(var entry in entries.Values){
                        if(!ReferenceEquals(entry.Rig,rig)||entry.R==null||!entry.R.enabled)continue;
                        if(entry.Slot==2)head=entry;else if(entry.Slot==1)feet=entry;else if(entry.Slot==0)body=entry;
                    }
                    if(head!=null&&feet!=null){
                        var face=Array.ConvertAll(head.Source,s=>s!=null && s.Material!=null && s.Material.name.IndexOf("_faceuber",StringComparison.OrdinalIgnoreCase)>=0);
                        DefaultPortraitFraming.Measure(cam,head.R,face,feet.R,body?.R);
                    }
                }
                if(portrait && !nativeGearFraming)DefaultPortraitFraming.Apply(cam);
                var receiver=visible[0].State;
                SubjectEnvironment observer=null;
                if(!raid){
                    foreach(var item in visible)if(item.State.IsLocal){receiver=item.State;break;}
                }else{
                    SubjectEnvironment thirdPersonLocal=null,closestOther=null;
                    float closestDistSqr=float.PositiveInfinity;
                    Vector3 observerPos=cam.transform.position;
                    for(int vi=0;vi<visible.Count;vi++){
                        var st=visible[vi].State;
                        if(st.IsLocal){
                            if(!optic)observer=st;
                            if(st.OwnerPlayer==null || !st.OwnerPlayer.FirstPersonPointOfView){thirdPersonLocal=st;break;}
                        }else{
                            float d2=(GetShadowCenter(st)-observerPos).sqrMagnitude;
                            if(d2<closestDistSqr){closestDistSqr=d2;closestOther=st;}
                        }
                    }
                    if(thirdPersonLocal!=null)receiver=thirdPersonLocal;
                    else if(closestOther!=null && (optic || cam.transform.forward.y>-0.42f))receiver=closestOther;
                    else{foreach(var item in visible)if(item.State.IsLocal){receiver=item.State;break;}}
                }
                var live=raid?receiver:LiveSubject(receiver);
                float outlineDepthScale=portrait?PreviewResources.Prepare(cam,live==null):(optic?Mathf.Clamp(Mathf.Tan(cam.fieldOfView*0.5f*Mathf.Deg2Rad)/Mathf.Tan(30f*Mathf.Deg2Rad),0.16f,1f):1f);
                const float globalOutlineBaseline=0.38f;
                Shader.SetGlobalFloat(GlobalOutlineBias,globalOutlineBaseline);
                float globalOutlineBias=globalOutlineBaseline;
                if(f!=null && (f.World!=raid||f.Simple!=CharacterRenderPolicy.SimplifiedLighting)){f.Release();frames.Remove(cam);f=null;}
                if(f==null){f=NewFrame(cam,raid);frames.Add(cam,f);}
                int width=cam.targetTexture!=null?cam.targetTexture.width:Mathf.Max(1,cam.scaledPixelWidth);
                int height=cam.targetTexture!=null?cam.targetTexture.height:Mathf.Max(1,cam.scaledPixelHeight);
                if(portrait&&cam.targetTexture==null){width=Mathf.Max(Screen.width,Mathf.CeilToInt(cam.pixelRect.xMax));height=Mathf.Max(Screen.height,Mathf.CeilToInt(cam.pixelRect.yMax));}
                int samples=cam.targetTexture!=null?cam.targetTexture.antiAliasing:cam.actualRenderingPath==RenderingPath.DeferredShading||!cam.allowMSAA?1:Mathf.Max(1,QualitySettings.antiAliasing);
                EnsureTarget(ref f.Lit,width,height,samples);
                // P0-4: Drop dead f.Aux MRT target in raid (GTAO/Fog/TAA/Bloom all off in raid -> zero reads!)
                if(raid)ReleaseTarget(ref f.Aux);
                else EnsureTarget(ref f.Aux,width,height,samples,RenderTextureFormat.ARGB32);
                var sun=MainLight(live!=null);
                var actor=live??receiver;
                double now=Time.unscaledTimeAsDouble;
                Vector3 camPos=cam.transform.position;
                bool needWorldSample=live!=null||raid;
                if(!needWorldSample){
                    for(int vi=0;vi<visible.Count;vi++)
                        if(LiveSubject(visible[vi].State)!=null){needWorldSample=true;break;}
                }
                var worldInputs=needWorldSample?source.Environments.WorldReader.Read():default;
                float fovScale = Mathf.Clamp(60f / Mathf.Max(4f, cam.fieldOfView), 1f, 12f);
                var mask=!DiagSkipNativeShadows && !f.Simple && raid && sun!=null?EftSceneBridge.PrepareCameraSolarMask(cam,true,sun):null;
                if(!raid || mask==null)EftSceneBridge.PrepareCameraSolarMask(cam,false,null);
                if(mask!=null&&(mask.width!=width||mask.height!=height))mask=null;
                bool hasScreenSunMask = mask != null;
                if(live!=null){
                    RefreshWorld(live,worldInputs,sun,now,camPos,live,fovScale,f.Color,hasScreenSunMask);
                    if(live.IsLocal)memory.Capture(live,worldInputs,now,battleColor.Live,battleColor.UsesTone,battleColor.HighlightRange(now));
                }else{
                    actor.UpdateStudio(cam,now);
                }
                foreach(var entry in visible){
                    var own=raid?entry.State:LiveSubject(entry.State);
                    if(own!=null)RefreshWorld(own,worldInputs,sun,now,camPos,actor,fovScale,f.Color,hasScreenSunMask);
                    else if(entry.State!=actor){
                        entry.State.UpdateStudio(cam,now);
                    }
                }
                bool deferred=cam.actualRenderingPath==RenderingPath.DeferredShading;
                // P0-3: OpticCamera never consumes CameraIllumination diffuse (entryUseHostDiffuse is false for optic);
                // skip allocating 10 full-size RTs + 7 fullscreen passes completely when ADSing!
                var vision=raid?RaidVision.Read(cam):default;
                float faceStrength=raid && !f.Simple && !DiagUseOriginalShader && BattleLighting.Enabled &&
                    !vision.Intensified && !vision.Thermal ? BattleLighting.EscortFaceBounce : 0f;
                bool winter=faceStrength>0f && EscortDaylight.Winter;
                bool useHost=!DiagSkipHostIrradiance&&!f.Simple&&raid&&!optic&&cam.allowHDR&&deferred;
                // The optical view has no full-screen host diffuse pass. Its
                // world cosmetics still need their own opaque silhouette and
                // depth in the shadow maps already consumed by this camera.
                bool opticShadows=optic && !f.Simple && !DiagSkipNativeShadows && !DiagUseOriginalShader &&
                    source.Lighting!=null && BattleLighting.Enabled && BattleLighting.ResponsiveLights &&
                    QualitySettings.shadows!=ShadowQuality.Disable && DestroyerAppearance.Instance &&
                    DestroyerAppearance.Instance.HasWorldCosmeticSubject(cam);
                if(opticShadows)DestroyerAppearance.Instance.RegisterWorldCosmeticShadows(cam,this);
                bool depthOnly=f.Simple&&raid&&deferred;
                float scissorCovPct=100f;
                raidScissorRects.Clear();
                if(raid)ComputeActorScissorRects(cam,visible,width,height,raidScissorRects,out scissorCovPct);
                int prepassDrawCount=RecordDeferredPrepass(f,cam,raid,deferred,optic,fovScale,camPos,mask);
                float invFovSq = 1f / (fovScale * fovScale);
                receiverEntryIds.Clear();
                int receiverDrawCount=0;
                if(useHost||depthOnly){
                    // Only run the second face-flattening pass when a close face slot (<=22m optical, same zone) actually enters host diffuse!
                    bool needFlattenFace=false;
                    bool useL1=useHost && source.Lighting!=null && BattleLighting.Enabled && !DiagUseOriginalShader && samples==1;
                    // External legacy packs may still use numeric gain in the fourth channel.
                    for(int j=0;useL1 && j<visible.Count;j++)useL1=visible[j].LightingCompatible;
                    if(useL1 && BattleLighting.ResponsiveLights && DestroyerAppearance.Instance)
                        DestroyerAppearance.Instance.RegisterWorldCosmeticShadows(cam,this);
                    bool needLayeredSun=false;
                    if(!depthOnly){
                        for(int vi=0;vi<visible.Count;vi++){
                            var ve=visible[vi];
                            if(ve.Slot!=2)continue;
                            var st=ve.State;
                            float optD2=(GetShadowCenter(st)-camPos).sqrMagnitude * invFovSq;
                            if(optD2>484f)continue;
                            bool sameZone=st==actor || (actor!=null && (GetShadowCenter(st)-GetShadowCenter(actor)).sqrMagnitude<=625f && Mathf.Abs(st.Sky-actor.Sky)<=0.35f);
                            if(sameZone || (useL1 && st.DuskEscort && vision.UseLowLight && !vision.Thermal)){needFlattenFace=true;break;}
                        }
                    }
                    if(f.SceneLight==null)f.SceneLight=new CameraIllumination(cam,source.Host,source.Lighting);
                    if(depthOnly)f.SceneLight.RecordDepthOnly(width,height,raidScissorRects);
                    else f.SceneLight.Record(width,height,actor,mask,needFlattenFace,raidScissorRects,useL1,sun,f.Lit,vision.UseLowLight);
                    // P1-2: Tightly scope DrawReceiver to local player, primary actor, and close actors (<=22m optical);
                    // mid/far actors NEVER enter DrawReceiver and obey Redline 1 (raw mask or analytical sun, zero blackening!)
                    const float receiverOpticalRangeSqr = 484f; // 22m
                    // Reserve real actors first so temporary head rows can never displace one.
                    if(useHost && f.SceneLight.Enhanced && faceStrength>0f){
                        foreach(var candidate in visible){
                            var state=candidate.State;
                            if(!state.IsLocal && state!=actor &&
                               (GetShadowCenter(state)-camPos).sqrMagnitude*invFovSq>receiverOpticalRangeSqr)continue;
                            foreach(var part in candidate.Source){
                                if(part?.Receiver==null || part.TaggedReceiver==null || !part.ReceivesOn(candidate.Slot))continue;
                                f.SceneLight.ReserveReceiver(state);
                                break;
                            }
                        }
                    }
                    foreach(var receiverEntry in visible){
                        var rState=receiverEntry.State;
                        if(raid && !rState.IsLocal && rState!=actor){
                            float opticalDistSqr=(GetShadowCenter(rState)-camPos).sqrMagnitude * invFovSq;
                            if(opticalDistSqr>receiverOpticalRangeSqr)continue;
                        }
                        Color headBounce=receiverEntry.Slot==2 && useHost && f.SceneLight.Enhanced
                            ? EscortDaylight.ForHead(rState,winter,faceStrength) : default;
                        bool drewAny=false;
                        for(int sub=0;sub<receiverEntry.Source.Length;sub++){
                            if(receiverEntry.Source[sub]?.Receiver!=null && receiverEntry.Source[sub].ReceivesOn(receiverEntry.Slot)){
                                var surface=receiverEntry.Source[sub];
                                f.SceneLight.DrawReceiver(receiverEntry.R,sub,
                                    f.SceneLight.Enhanced?surface.TaggedReceiver:surface.Receiver,rState,receiverEntry.Slot,headBounce);
                                drewAny=true;
                                receiverDrawCount++;
                            }
                        }
                        if(drewAny){
                            receiverEntryIds.Add(receiverEntry.InstanceId);
                            needLayeredSun|=receiverEntry.NeedsLayeredSun;
                        }
                    }
                    if(depthOnly)f.SceneLight.EndDepthOnly();else f.SceneLight.EndReceiver(needLayeredSun);
                }else if(f.SceneLight!=null){
                    f.SceneLight.Clear();
                }
                // The closest NPC can own the shadow atlas, but a local first-person view
                // must not switch the entire character LUT when that NPC enters the frustum.
                var gradeActor=observer??actor;
                var scene=gradeActor.WorldPost;
                var turn=portrait && live!=null?RaidLightMemory.Basis(receiver.Anchor)*Quaternion.Inverse(RaidLightMemory.Basis(live.Anchor)):Quaternion.identity;
                var sh=portrait && live!=null?RaidLightMemory.Rotate(actor.SH,turn):actor.SH;
                Vector3 dir=turn*actor.Direction;
                if(portrait){
                    string selected=live!=null?"live raid":"local GF2 authored studio";
                    if(f.PreviewSource!=selected){f.PreviewSource=selected;Plugin.Log.LogInfo("Character preview lighting: "+selected);}
                }

                bool rawSun=!DiagSkipNativeShadows && !f.Simple && raid && mask==null && f.Shadows.Available && QualitySettings.shadows!=ShadowQuality.Disable;
                bool needsSun=rawSun && Mathf.Max(actor.MainColor.r,Mathf.Max(actor.MainColor.g,actor.MainColor.b))>.0005f && actor.ShadowStrength>0;
                SourceShadowAtlas worldAtlas=null;
                if(!f.Simple && portrait && live!=null && EFT.CameraControl.CameraManager.Exist){
                    var realCamera=EFT.CameraControl.CameraManager.Instance.Camera;
                    if(realCamera!=null&&frames.TryGetValue(realCamera,out var current)&&current.World)worldAtlas=current.Shadows;
                    var fromWorld=Matrix4x4.TRS(GetShadowCenter(receiver),turn,Vector3.one)*Matrix4x4.Translate(-GetShadowCenter(live));
                    f.Shadows.BeginPreview(cam,worldAtlas,fromWorld.inverse,recordNativeCastersAction);
                    if(worldAtlas!=null&&worldAtlas.HasSun){rawSun=true;needsSun=true;}
                }else if(raid&&!f.Simple)f.Shadows.Begin(cam,recordNativeCastersAction,excludeCharacterCastersAction);

                if(needsSun){
                    if(raid)f.Shadows.CaptureSun(GetShadowCenter(actor),actor.ShadowRadius,dir,sun!=null?sun.cullingMask:cam.cullingMask);
                    for(int q=0;q<sourceSunMatrices.Length;q++)sourceSunMatrices[q]=f.Shadows.WorldToSun;
                }
                // The authored studio owns portrait lighting. Battlefield palette
                // adaptation is only needed in the raid or a live equipment view.
                bool battleResponse=!DiagUseOriginalShader && (raid||live!=null);
                // A night sensor may be enabled on an existing camera. Recreate
                // only its cached material set when crossing the mode boundary.
                bool shapeRaid=raid && !f.Simple && battleResponse && BattleLighting.ReadyForWorld &&
                    RaidWorldReady.IsBattleRaid && vision.UseLowLight && !vision.Thermal;
                if(rawSun!=f.RawSun || battleResponse!=f.BattleResponse || shapeRaid!=f.Shaping){f.Shaping=shapeRaid;foreach(var draw in f.Data.Values)draw.Release();f.Data.Clear();f.RawSun=rawSun;f.BattleResponse=battleResponse;}
                bool sunField=!f.Simple && battleResponse && live!=null && actor.Aperture!=null && actor.Aperture.Texture!=null;
                var previewToWorld=portrait && live!=null
                    ? Matrix4x4.TRS(GetShadowCenter(live),Quaternion.Inverse(turn),Vector3.one)*Matrix4x4.Translate(-GetShadowCenter(receiver))
                    : Matrix4x4.identity;
                Vector2 dispSize=portrait?PreviewResources.DisplaySize(cam):Vector2.zero;
                Vector2 pixelSize=raid
                    ? new Vector2(width,height)
                    : new Vector2(Mathf.Max(width,Mathf.Max(1920f,dispSize.x*1.65f)),Mathf.Max(height,Mathf.Max(1080f,dispSize.y*1.35f)));
                // GFOutline reads the final presentation size, distinct from the
                // supersampled surface on which it is rasterized.
                if(portrait && live==null && !RaidWorldReady.IsBattleRaid)
                    pixelSize=PreviewResources.OutlineSize(cam,pixelSize);
                Vector4 screenPixVec=new Vector4(pixelSize.x,pixelSize.y,1f+1f/pixelSize.x,1f+1f/pixelSize.y);
                float shadowDist=Mathf.Max(25f,QualitySettings.shadowDistance);
                float shadowDistSqr=shadowDist*shadowDist;
                SubjectEnvironment cachedLightActor=null;
                int cachedLightLayer=-1,cachedLightCount=0,cachedLightsHash=0;
                bool cachedLocalShadows=false;
                bool followWorldLights=raid && useHost && f.SceneLight.Enhanced && BattleLighting.ResponsiveLights;
                bool lowLight=raid && useHost && f.SceneLight.Enhanced && f.BattleResponse && vision.UseLowLight;
                bool ordinaryRaid=raid && !f.Simple && battleResponse && BattleLighting.ReadyForWorld &&
                    !vision.Thermal && !vision.Intensified;
                // The four atlas slots are keyed by light. Reserve the primary actor's
                // spots before nearby escorts request the same projections.
                if(ordinaryRaid && followWorldLights && !DiagSkipNativeShadows && EchelonRuntime.ActiveMembers.Count!=0){
                    for(int i=0;i<4;i++){
                        var slot=actor.LocalLights[i];
                        if(slot.Weight>0f && !actor.LocalResponse.DiffuseOnly[i] && actor.LocalResponse.Visible[i]>1e-5f)
                            f.Shadows.Spot(slot.Source,true);
                    }
                }
                // Estimate projected cheek width in render pixels once per view.
                float faceProjection=.075f*height*Mathf.Abs(cam.projectionMatrix.m11);
                Vector3 towardsViewer=shapeRaid?-cam.transform.forward:default;
                Vector3 modellingDir=shapeRaid?cam.transform.rotation*new Vector3(.3099755f,.4226183f,-.8516507f):default;
                bool needsContour=false;
                for(int vi=0;vi<visible.Count;vi++)
                {
                    var e=visible[vi];
                    var entryLive=raid?e.State:LiveSubject(e.State);
                    var entryActor=entryLive??e.State;
                    var entryTurn=portrait&&entryLive!=null?RaidLightMemory.Basis(e.Rig)*Quaternion.Inverse(RaidLightMemory.Basis(entryActor.Anchor)):Quaternion.identity;
                    var entrySh=portrait&&entryLive!=null?RaidLightMemory.Rotate(entryActor.SH,entryTurn):entryActor.SH;
                    if(shapeRaid)entrySh=entryActor.CharacterProbe;
                    var entryDir=entryTurn*entryActor.Direction;
                    bool entrySunField=!f.Simple&&battleResponse&&entryLive!=null&&entryActor.Aperture!=null&&entryActor.Aperture.Texture!=null&&
                        (entryActor.IsLocal||!raid||(GetShadowCenter(entryActor)-camPos).sqrMagnitude<=169f);
                    bool entryNeedsSun=needsSun&&entryActor==actor;
                    var entryPreviewToWorld=portrait&&entryLive!=null?Matrix4x4.TRS(GetShadowCenter(entryActor),Quaternion.Inverse(entryTurn),Vector3.one)*Matrix4x4.Translate(-e.Rig.ShadowCenter):Matrix4x4.identity;
                    var dd=DataFor(f,e);
                    if(entryActor.Aperture!=null&&!f.Simple)entryActor.Aperture.Write(dd.Data,entryPreviewToWorld,entrySunField);
                    else {for(int k=24;k<32;k++)dd.Data[k]=Vector4.zero;dd.Data[28].w=1;}
                    // REDLINE 1: Strict per-entry coupling of screen sun shadows & host diffuse to actual Prepass / Receiver membership!
                    // Distant actors beyond EFT's real shadow distance (or skipped from Prepass) ALWAYS get dd.Data[28].z = 0
                    // and shade cleanly via PaintedSun * DirectVisibility + SH + Reflection (mathematically immune to turning black!).
                    float entryDistSqr=raid?(GetShadowCenter(entryActor)-camPos).sqrMagnitude:0f;
                    float entryOpticalDistSqr=entryDistSqr*invFovSq;
                    bool entryInPrepass=!raid || prepassEntryIds.Contains(e.InstanceId);
                    bool entryInReceiver=useHost && receiverEntryIds.Contains(e.InstanceId);
                    bool entryUseScreenSun=mask!=null && entryInPrepass && (entryInReceiver || entryDistSqr<=shadowDistSqr);
                    bool spatialSun=entrySunField || entryNeedsSun || entryUseScreenSun;
                    bool sameHostZone=entryActor==actor || (actor!=null &&
                        (GetShadowCenter(entryActor)-GetShadowCenter(actor)).sqrMagnitude<=625f &&
                        Mathf.Abs(entryActor.Sky-actor.Sky)<=0.35f);
                    bool entryUseHostDiffuse=entryInReceiver && !optic && sameHostZone && entryOpticalDistSqr<=484f;
                    bool escort=ordinaryRaid && !entryActor.IsLocal && EchelonRuntime.TryGetMember(entryActor.ProfileId,out _);
                    bool adjust=escort && vision.UseLowLight && (lowLight || optic);
                    if(adjust)entryActor.EscortSheltered=EscortIndoorLight.Sheltered(
                        entryActor.EscortSheltered,entryActor.Sky,entryActor.DirectVisibility);
                    bool sheltered=adjust && entryActor.EscortSheltered;
                    // In the enhanced receiver the probe/screen handoff happens
                    // once per pixel with one weight shared across all body slots.
                    // A binary ceiling hint must not switch texture sources.
                    if(adjust && entryInReceiver && !optic && f.SceneLight.Enhanced &&
                       entryOpticalDistSqr<=484f)
                        entryUseHostDiffuse=true;
                    else if(sheltered && (f.SceneLight==null || !f.SceneLight.Enhanced))
                        entryUseHostDiffuse=false;
                    if(shapeRaid && e.Slot!=3 &&
                       !(entryActor.IsLocal && entryActor.OwnerPlayer!=null && entryActor.OwnerPlayer.FirstPersonPointOfView))
                        DuskResponse.Probe(ref entrySh,entryActor);
                    Color fill=e.Slot==2?EscortDaylight.ForHead(entryActor,winter,faceStrength):default;
                    if(!entryUseHostDiffuse){
                        entrySh[0,0]+=fill.r;
                        entrySh[1,0]+=fill.g;
                        entrySh[2,0]+=fill.b;
                        vision.ApplyToProbe(ref entrySh);
                    }
                    dd.Data[32]=new Vector4(entryUseHostDiffuse?1:0,0,rawSun && entryNeedsSun?1:0,raid && (battleResponse || spatialSun)?1:0);
                    dd.Data[28].z=entryUseScreenSun?1:0;
                    dd.Data[28].w=battleResponse?entryActor.DirectVisibility:1;
                    // One observer-independent response per actor. Source texture ramps,
                    // strand orientation and highlight width remain authored values.
                    float glossGate=shapeRaid?entryActor.GlossGate:1f;
                    float support=(lowLight || adjust)?entryActor.HighlightSupport:1f;
                    // The head keeps the original strand, eye and face response.
                    // A real sky can light surfaces even when the key is zero.
                    bool skySurface=ordinaryRaid && e.Slot!=2 && entryActor.SurfaceCube!=null;
                    float surfaceSupport=skySurface && (lowLight || adjust) ? entryActor.SurfaceSupport : support;
                    SetActor(dd,entryActor,entrySh,(Mathf.Lerp(.12f,1f,support)*glossGate),Mathf.Lerp(.12f,1f,surfaceSupport)*glossGate,skySurface,entryInReceiver);
                    // Battle shaders ALWAYS apply exact 1x visibility inside PS (screen mask -> SunVolume -> cb[28].w DirectVisibility);
                    // never double-multiply PaintedSun by DirectVisibility on the CPU when battleResponse is active!
                    float directScale=(battleResponse || spatialSun)?1f:entryActor.DirectVisibility;
                    float shadow=entryActor.ShadowStrength;
                    var cast=entryTurn*entryActor.CastVector;
                    Vector4 castVec=new Vector4(cast.x,cast.y,cast.z,0);
                    bool hasCastDir=cast.sqrMagnitude>.000001f;
                    Vector4 thresholdVec=hasCastDir?(Vector4)cast.normalized:Vector4.zero;
                    int entryLayer=e.R.gameObject.layer;
                    int count;
                    bool localShadows;
                    int lightsHash;
                    if(!portrait && entryActor==cachedLightActor && entryLayer==cachedLightLayer){
                        count=cachedLightCount;
                        localShadows=cachedLocalShadows;
                        lightsHash=cachedLightsHash;
                    }else{
                        count=f.Simple?0:Nearby(e,entryActor,entryTurn,portrait,entryLive!=null);
                        if(shapeRaid){
                            float front=Vector3.Dot(towardsViewer,entryActor.Direction);
                            float solarRatio=entryActor.MainColor.grayscale/Mathf.Max(.01f,entryActor.ReferenceWhite);
                            float energy=RaidRelight.ViewEnergy(entryActor.PortraitEnergy,solarRatio,
                                entryActor.Sky,front);
                            count=AddShaping(count,modellingDir,energy);
                        }
                        if(!f.Simple)RaidPerfProfiler.AddNearbyCall();
                        localShadows=false;
                        bool shareSpots=escort && followWorldLights && entryDistSqr<=144f;
                        if(!DiagSkipNativeShadows&&!f.Simple&&(entryActor==actor || shareSpots)&&(raid || worldAtlas!=null)){
                            for(int q=0;q<4;q++){
                                int tile=q<count?f.Shadows.Spot(chosen[q],followWorldLights):-1;
                                localMatrices[q]=tile>=0?f.Shadows.MatrixFor(tile):Matrix4x4.identity;
                                localShadowWeights[q]=tile>=0?new Vector4(chosen[q].shadowStrength,chosen[q].shadows==LightShadows.Soft?1f:0f,0,0):Vector4.zero;
                                localShadows|=tile>=0;
                            }
                        }
                        lightsHash=ComputeLocalLightsHash(count,followWorldLights);
                        if(!portrait){
                            cachedLightActor=entryActor;
                            cachedLightLayer=entryLayer;
                            cachedLightCount=count;
                            cachedLocalShadows=localShadows;
                            cachedLightsHash=lightsHash;
                        }
                    }
                    float strandReflScale=raid?Mathf.Lerp(0.18f,0.38f,Mathf.Clamp01(entryActor.EyeIlluminance*0.85f)):1f;
                    float surfaceSpecScale=raid?Mathf.Lerp(0.84f,0.96f,Mathf.Clamp01(entryActor.EyeIlluminance*0.80f+entryActor.Sky*0.20f)):1.0f;
                    Color scaledPaintedSun=entryActor.PaintedSun*directScale;
                    if(lowLight || adjust)scaledPaintedSun*=entryActor.KeySupport;
                    float hairSun=adjust && e.Slot==2 ? DuskResponse.Hair(entryActor,spatialSun) : 1f;
                    float faceSoftening=(adjust?.8f:1f)*(1f-.22f*Mathf.Clamp01(fill.g/.05f));
                    float daylight=shapeRaid && entryUseHostDiffuse && e.Slot!=3 &&
                        !(entryActor.IsLocal && entryActor.OwnerPlayer!=null && entryActor.OwnerPlayer.FirstPersonPointOfView)
                        ? DaylightResponse.Strength(entryActor) : 0f;
                    Vector3 faceAxis=entryDir;
                    float contactWeight=daylight>0f && e.Slot==2
                        ? daylight*ContactResponse.Strength(entryActor) : 0f;
                    float profileSide=0f;
                    if(shapeRaid && e.Slot==2 && entryActor.PortraitEnergy>.00001f && count>0){
                        // Use the head's projected axis. Camera pitch cannot
                        // flip the SDF or turn on a light at the terminator.
                        Vector3 h=entryActor.Anchor.Direction(Vector3.forward);
                        float facing=(h.x*entryDir.x+h.z*entryDir.z) /
                            Mathf.Sqrt(Mathf.Max(.01f,(h.x*h.x+h.z*h.z)*(entryDir.x*entryDir.x+entryDir.z*entryDir.z)));
                        // Shape the authored face plane, never convert an actor-wide
                        // fraction of occluded sun into a shadowless camera light.
                        float structure=daylight*RaidRelight.Band(-.01f,.49f,facing);
                        profileSide=ContactResponse.Lateral(facing);
                        faceAxis=DaylightResponse.FaceAxis(entryDir,h,structure);
                    }
                    // P1-6: Dirty-check per-actor lighting uniforms so stationary/throttled actors skip 95% of native SetVector/SetVectorArray writes!
                    // Skip the local first-person hand mesh. Third-person skin
                    // on the neck, ears and hands follows the same curve as the face.
                    int skinBits=shapeRaid && e.Slot!=3 && count>0
                        ? SkinLightColour.Active(entryActor.LocalResponse.SkinColourMask,chosen,lightsPos,count) : 0;
                    if(skinBits!=0)lightsHash=unchecked(lightsHash*397 ^ skinBits);
                    bool lightingChanged=Mathf.Abs(dd.LastDaylight-daylight)>.0005f ||
                        (dd.LastFaceAxis-faceAxis).sqrMagnitude>1e-8f ||
                        Mathf.Abs(dd.LastFaceSoftening-faceSoftening)>.002f ||
                        dd.LastLightCount!=count || dd.LastLightsHash!=lightsHash ||
                        (dd.LastMainDir-entryDir).sqrMagnitude>1e-8f ||
                        Mathf.Abs(dd.LastMainColor.r-scaledPaintedSun.r)>1e-4f ||
                        Mathf.Abs(dd.LastMainColor.g-scaledPaintedSun.g)>1e-4f ||
                        Mathf.Abs(dd.LastMainColor.b-scaledPaintedSun.b)>1e-4f ||
                        (dd.LastCastVec-castVec).sqrMagnitude>1e-8f ||
                        (hasCastDir && (dd.LastThresholdVec-thresholdVec).sqrMagnitude>1e-8f);
                    if(lightingChanged){
                        dd.LastLightCount=count;dd.LastLightsHash=lightsHash;dd.LastMainDir=entryDir;
                        dd.LastDaylight=daylight;dd.LastFaceAxis=faceAxis;
                        dd.LastFaceSoftening=faceSoftening;
                        dd.LastMainColor=scaledPaintedSun;dd.LastCastVec=castVec;dd.LastThresholdVec=thresholdVec;
                        dd.LightingVersion++;
                    }
                    int curLightVer=dd.LightingVersion;
                    // Redline 3: Use optical equivalent distance (dist / fovScale) for outline & secondary pass LOD so zoomed scopes keep 100% detail!
                    bool lodCrowd=EftSceneBridge.EnemyCrowdLod && raid && !entryActor.IsLocal;
                    float outMaxSq=PerformanceProfile.OutlineMaxDistSq;
                    float outCrowdSq=PerformanceProfile.OutlineCrowdMaxDistSq;
                    float secMaxSq=PerformanceProfile.SecondaryPassMaxDistSq;
                    float secCrowdSq=PerformanceProfile.SecondaryPassCrowdMaxDistSq;
                    bool skipOutline=DiagSkipOutline || (lodCrowd && (outMaxSq<=0f || (visible.Count>6 && entryOpticalDistSqr>outCrowdSq) || entryOpticalDistSqr>outMaxSq));
                    bool skipSecondaryPasses=lodCrowd && ((visible.Count>6 && entryOpticalDistSqr>secCrowdSq) || entryOpticalDistSqr>secMaxSq);
                    var curSharedMesh=e.R.sharedMesh;
                    Vector4 lampScale=Vector4.one;bool strandLightsReady=false;
                    int curSubCount=curSharedMesh!=null?curSharedMesh.subMeshCount:-1;
                    for(int i=0;i<e.Source.Length;i++){
                        var mat=dd.Mats[i];
                        ref var meta=ref dd.Meta[i];
                        var liquid=e.Source[i];
                        if(liquid==null || mat==null)continue;
                        if(meta.AuthoredFaceWidth>0f){
                            var head=e.Rig.LightHead;
                            float span=head?faceProjection/Mathf.Max(.05f,Vector3.Distance(camPos,head.position)):0f;
                            float faceWidth=RaidRelight.FaceTransition(meta.AuthoredFaceWidth,span,
                                entryActor.IndirectSupport,entryActor.LocalBudget,entryActor.ReferenceWhite,BattleLighting.Definition);
                            if(liquid.UsesFaceSkin && contactWeight>0f){
                                float closeness=RaidRelight.Band(34f,96f,span);
                                float defined=Mathf.Min(faceWidth,Mathf.Max(.023f,.67f*faceWidth));
                                faceWidth+=(defined-faceWidth)*closeness*contactWeight*(1f-profileSide);
                            }
                            if(Mathf.Abs(meta.LastFaceWidth-faceWidth)>.0001f){
                                mat.SetFloat(BlendWidthId,faceWidth);
                                meta.LastFaceWidth=faceWidth;
                            }
                        }
                        if(curSubCount>=0 && (i>=curSubCount || curSharedMesh.GetIndexCount(i)==0))continue;
                        // Only per-camera face material copies on an active scoped raid cue.
                        if (raid && e.Slot==2) RaidCheekTint.BindCamera(e.InstanceId,e.R,mat,liquid.Material);
                        if(liquid.LiquidAnchor>=0 && e.Rig is OriginalRig sourceRig){
                            var pivot=sourceRig.SourcePoint(liquid.LiquidAnchor,liquid.LiquidLocal);
                            mat.SetFloat(FillAmountId,liquid.LiquidFill+e.R.localToWorldMatrix.GetColumn(3).y-pivot.y);
                        }
                        if((portrait || raid) && meta.HasOutlineBias){
                            // GFOutline applies the sum of the configured global and authored
                            // local values. Only this camera's material instance is adjusted.
                            float outBias=(globalOutlineBias+meta.AuthoredOutlineBias)*outlineDepthScale-globalOutlineBias;
                            if(Mathf.Abs(meta.LastOutlineBias-outBias)>1e-6f || float.IsNaN(meta.LastOutlineBias)){
                                meta.LastOutlineBias=outBias;
                                mat.SetFloat(MaterialOutlineBias,outBias);
                            }
                        }
                        if(meta.HasScreenPix && meta.BoundScreenPix!=screenPixVec){
                            meta.BoundScreenPix=screenPixVec;
                            mat.SetVector(ScreenPixId,screenPixVec);
                        }
                        if(entryUseHostDiffuse && meta.HasSceneDiffuse){
                            Texture diffTex=meta.FlattenFace?f.SceneLight.FlattenedResult:f.SceneLight.Result;
                            if(!ReferenceEquals(meta.BoundSceneDiffuse,diffTex)){
                                meta.BoundSceneDiffuse=diffTex;
                                mat.SetTexture(SceneDiffuseId,diffTex);
                            }
                        }
                        if(meta.HasStrandLobe){
                            float intensity=meta.AuthoredAnisotropy*(Mathf.Lerp(.12f,1f,support)*glossGate);
                            if(Mathf.Abs(meta.LastAnisotropy-intensity)>1e-5f || float.IsNaN(meta.LastAnisotropy)){
                                meta.LastAnisotropy=intensity;
                                mat.SetFloat(AnisotropyId,intensity);
                            }
                        }
                        if(liquid.Glint){
                            // EyeBlend already shades the painted glints by the incident angle.
                            // The room/raid exposure is not a second specular mask. Keep the
                            // original portrait response and the transient contribution of gunfire.
                            float incident=Mathf.Clamp01(entryActor.EyeIlluminance);
                            float flash=Mathf.Min(1f-incident,Mathf.Clamp01(entryActor.ActiveEyeSparkle*.85f));
                            float specVal=meta.AuthoredSpecular*((portrait?incident:glossGate)+flash);
                            if(Mathf.Abs(meta.LastSpecular-specVal)>1e-5f || float.IsNaN(meta.LastSpecular)){
                                meta.LastSpecular=specVal;
                                mat.SetFloat(SpecularIntensityId,specVal);
                            }
                        }
                        if(meta.HasReflectionIntensity){
                            float reflVal=meta.AuthoredReflectionIntensity*(liquid.IsStrandHair?strandReflScale:surfaceSpecScale);
                            if(Mathf.Abs(meta.LastReflection-reflVal)>1e-5f || float.IsNaN(meta.LastReflection)){
                                meta.LastReflection=reflVal;
                                mat.SetFloat(ReflectionIntensityId,reflVal);
                            }
                        }
                        // A shared skin/cloth material must see the same daylight white
                        // point as the face. Local lamp colours stay in their own inputs.
                        float share=entryUseHostDiffuse && entryUseScreenSun && e.Slot!=3 && liquid.UsesHairLight?
                            f.SceneLight.StrandShare(entryActor):0f;
                        if(liquid.IsStrandHair && hairSun<1f)share=1f-(1f-share)*hairSun;
                        bool strandLights=meta.HasStrandLobe && (lowLight || adjust) && count>0;
                        if(strandLights && !strandLightsReady){
                            lampScale=StrandLampScale(entryActor,camPos,count);
                            for(int n=0;n<4;n++){
                                if(adjust)lampScale[n]=DuskResponse.Lamp(lampScale[n],support,entryActor);
                                var lit=lightsCol[n];float k=lampScale[n];
                                strandColours[n]=new Vector4(lit.x*k,lit.y*k,lit.z*k,lit.w);
                            }
                            strandLightsReady=true;
                        }
                        Vector4 scale=strandLights?lampScale:Vector4.one;
                        if(meta.LightingVersion!=curLightVer || Mathf.Abs(meta.LastStrandShare-share)>1e-5f ||
                            (meta.LastStrandLampScale-scale).sqrMagnitude>1e-9f){
                            meta.LastStrandLampScale=scale;
                            meta.LightingVersion=curLightVer;
                            meta.LastStrandShare=share;
                            Color key=scaledPaintedSun;
                            key.r*=1-share;key.g*=1-share;key.b*=1-share;
                            var colours=strandLights?strandColours:lightsCol;
                            if(skinBits!=0 && ((liquid.UsesFaceSkin && meta.AuthoredFaceWidth>0f) || liquid.UsesBodySkin) &&
                               !liquid.IsEye && !liquid.Glint && !liquid.Transparent && !liquid.UsesStocking &&
                               !liquid.IsStrandHair && !liquid.UsesHairLight && !liquid.IsPhysicalAccessory)
                                colours=SkinLightColour.Apply(colours,skinColours,skinBits);
                            bool sculpt=meta.AuthoredFaceWidth>0f && liquid.UsesFaceSkin && daylight>0f;
                            float keyGain=DaylightResponse.MaterialKey(liquid,sculpt,daylight);
                            key.r*=keyGain;key.g*=keyGain;key.b*=keyGain;
                            SetLighting(mat,sculpt?faceAxis:entryDir,key,count,colours);
                            if(f.BattleResponse){
                                mat.SetVector(HairCastVectorId,meta.FlattenFace?castVec*faceSoftening:castVec);
                                if(hasCastDir)mat.SetVector(Threshold,sculpt ? (Vector4)faceAxis : thresholdVec);
                            }
                        }
                        if(f.BattleResponse){
                            if(entryActor.Cookies.Atlas!=null && meta.HasLampCookies && !ReferenceEquals(meta.BoundLampCookies,entryActor.Cookies.Atlas)){
                                meta.BoundLampCookies=entryActor.Cookies.Atlas;
                                mat.SetTexture(LampCookiesId,entryActor.Cookies.Atlas);
                            }
                            if(entryUseScreenSun && meta.HasNativeSun){
                                // Redline 1: Only entries actually rendered into DrawReceiver sample ResolvedSun/LayeredSun;
                                // mid-range Prepass-only entries bind raw EFT mask directly!
                                Texture sunTex=entryInReceiver && liquid.NeedsSurfaceDepth?f.SceneLight.LayeredSun:
                                    entryInReceiver && f.SceneLight.ResolvedSun!=null?f.SceneLight.ResolvedSun:mask;
                                if(!ReferenceEquals(meta.BoundNativeSun,sunTex)){
                                    meta.BoundNativeSun=sunTex;
                                    mat.SetTexture(NativeSunId,sunTex);
                                }
                            }
                            if(entrySunField && meta.HasSunVolume){
                                Texture curVol=entryActor.Aperture.Texture,prevVol=entryActor.Aperture.Previous;
                                if(!ReferenceEquals(meta.BoundSunVolume,curVol)){meta.BoundSunVolume=curVol;mat.SetTexture(SunVolumeId,curVol);}
                                if(!ReferenceEquals(meta.BoundPriorSun,prevVol)){meta.BoundPriorSun=prevVol;mat.SetTexture(PriorSunId,prevVol);}
                            }
                        }
                        if(liquid.ReceivesScreenShadow){
                            if(entryNeedsSun){
                                if(meta.MainShadowState!=1){mat.EnableKeyword("_MAIN_LIGHT_SHADOWS");meta.MainShadowState=1;}
                                mat.SetTexture(ShadowTexture,f.Shadows.Sun,RenderTextureSubElement.Depth);
                                mat.SetMatrixArray(ShadowMatrices,sourceSunMatrices);int size=f.Shadows.Sun.width;
                                mat.SetVector(ShadowSize,new Vector4(1f/size,1f/size,size,size));mat.SetVector(ShadowParams,new Vector4(shadow,0,0,0));
                                float bias=-(2f*entryActor.ShadowRadius/size);
                                mat.SetVector(CascadeDepthBias,Vector4.one*bias);mat.SetVector(CascadeNormalBias,Vector4.one*bias);
                            }else if(meta.MainShadowState!=-1){
                                mat.DisableKeyword("_MAIN_LIGHT_SHADOWS");
                                meta.MainShadowState=-1;
                            }
                            if(localShadows){
                                if(meta.AddShadowState!=1){mat.EnableKeyword("_ADDITIONAL_LIGHT_SHADOWS");meta.AddShadowState=1;}
                                mat.SetTexture(LocalShadowTexture,f.Shadows.LocalMap,RenderTextureSubElement.Depth);
                                mat.SetMatrixArray(LocalShadowMatrices,localMatrices);mat.SetVectorArray(LocalShadowParams,localShadowWeights);
                                int size=f.Shadows.LocalMap.width;mat.SetVector(LocalShadowSize,new Vector4(1f/size,1f/size,size,size));
                            }else if(meta.AddShadowState!=-1){
                                mat.DisableKeyword("_ADDITIONAL_LIGHT_SHADOWS");
                                meta.AddShadowState=-1;
                            }
                        }
                        var drawItem=dd.Draws[i];
                        drawItem.RenderQueue=mat.renderQueue;
                        drawItem.SkipOutline=skipOutline;
                        if(liquid.UsesStocking && !skipOutline && liquid.Outline>=0)needsContour=true;
                        drawItem.SkipSecondaryPasses=skipSecondaryPasses;
                        f.Items.Add(drawItem);
                    }
                }
                f.Items.Sort(DrawItemComparer.Instance);
                if(raid&&!f.Simple)visibilityProbe.Request(actor,f.Shadows,now);
                if(!f.Simple&&(raid || worldAtlas!=null)){castingSubject=receiver;f.Shadows.Assemble(f.Color,followWorldLights || opticShadows);castingSubject=null;}
                MRT(f.Color,cam,f.Lit,f.Aux,true);
                if(useHost||depthOnly)f.SceneLight.ResetStencil(f.Color);
                RenderOpaque(f.Color,f.Items);
                f.Color.SetRenderTarget(new RenderTargetIdentifier(f.Lit),BuiltinRenderTextureType.CameraTarget);
                coverageConsolidatedDrawn.Clear();
                foreach(var d in f.Items){
                    if(d.Source.Transparent || IsEyeBlendShader(d.M.shader))continue;
                    if(d.E.SubFoldedInShadow!=null && d.Sub<d.E.SubFoldedInShadow.Length && d.E.SubFoldedInShadow[d.Sub]){
                        if(coverageConsolidatedDrawn.Add(d.E.InstanceId) && d.E.ConsolidatedShadowSubs!=null){
                            var cm=d.E.R.sharedMesh;
                            int cmSubs=cm!=null?cm.subMeshCount:-1;
                            for(int ci=0;ci<d.E.ConsolidatedShadowSubs.Length;ci++){
                                int csub=d.E.ConsolidatedShadowSubs[ci];
                                if(cmSubs<0 || (csub<cmSubs && cm.GetIndexCount(csub)>0))
                                    f.Color.DrawRenderer(d.E.R,coverage,csub,0);
                            }
                        }
                        continue;
                    }
                    f.Color.DrawRenderer(d.E.R,coverage,d.Sub,0);
                }
                var shaded=f.Post.OpaquePass(f.Color,cam,scene,f.Lit,f.Aux,f.DepthReady);
                MRT(f.Color,cam,shaded,f.Aux,false);
                if(shaded!=f.Lit)f.Color.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
                RenderTransparent(f.Color,f.Items);
                f.Coverage=shaded;f.ShadedFrame=Time.frameCount;
                var display=portrait&&live!=null?battleColor.ForPreview(true):null;
                bool opticInheritsMainTonemap=false;
                if(optic&&cam.allowHDR){
                    opticInheritsMainTonemap=battleColor.UsesTone;
                    if(!opticInheritsMainTonemap&&EFT.CameraControl.CameraManager.Exist){
                        var mainCam=EFT.CameraControl.CameraManager.Instance.Camera;
                        if(mainCam!=null&&frames.TryGetValue(mainCam,out var mainFrame)&&
                           mainFrame.Prism!=null&&mainFrame.Prism.isActiveAndEnabled&&mainFrame.Prism.useTonemap){
                            opticInheritsMainTonemap=true;
                        }
                    }
                }
                bool hostTonemap=(f.Prism!=null&&f.Prism.isActiveAndEnabled&&f.Prism.useTonemap)||
                                 (f.ScopeTonemap!=null&&f.ScopeTonemap.isActiveAndEnabled)||
                                 opticInheritsMainTonemap;
                f.Post.SceneReferred=raid?hostTonemap:
                    display!=null && (live!=null?battleColor.UsesTone:memory.Value.displayOwnsTone);
                Vector2 highlights=!f.Post.SceneReferred?Vector2.zero:live!=null?battleColor.HighlightRange(now):
                    memory.Value!=null?memory.Value.highlightRange:Vector2.zero;
                f.Post.HostBloom=raid;
                f.Post.ExposureOffsetEv=BattleLighting.ExposureFor(raid && !DiagUseOriginalShader, vision);
                f.Post.Finish(f.Color,cam,scene,shaded,shaded,f.Aux,triangle,gradeActor,raid?raidScissorRects:null);
                if(raid){
                    if (f.BindContour!=null)
                    {
                        bool enable=followWorldLights && needsContour;
                        f.BindContour(enable ? source.Lighting.Contour : null, enable ? f.SceneLight.TaggedSurface : null);
                    }
                    f.WorldSurface.Record(f.Color,cam,f.Post.Output,shaded,highlights,raidScissorRects);
                    // Populate Deferred Depth for translucent clothing (ubertrans coats/skirts/stockings)
                    // strictly AFTER opaque+transparent color compositing so opaque limbs behind them are
                    // never clipped, while DLSS DepthIn and MotionVectors see the outer garment depth.
                    bool wroteTransDepth=false;
                    for(int ti=0;ti<f.Items.Count;ti++){
                        var td=f.Items[ti];
                        var tmat=td.Source.TransDepth;
                        if(tmat==null)continue;
                        if(!wroteTransDepth){
                            f.Color.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                            f.Color.SetViewport(cam.pixelRect);
                            f.Color.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
                            wroteTransDepth=true;
                        }
                        f.Color.DrawRenderer(td.E.R,tmat,td.Sub,0);
                    }
                    // Clear character face/fringe/hair stencil bits so EFT's subsequent ForwardAlpha
                    // glass, collimators, visors, and MBOIT windows see clean scene stencil.
                    if(useHost||depthOnly)f.SceneLight.ResetStencil(f.Color);
                    RaidPerfProfiler.RecordNativeFrameStats(visible.Count,f.Items.Count,prepassDrawCount,receiverDrawCount,raidScissorRects.Count,scissorCovPct);
                }
                else{
                    bool gamma=QualitySettings.activeColorSpace==ColorSpace.Gamma;
                    f.UsedCameraColor=display!=null;
                    if(f.UsedCameraColor){
                        f.PreviewGrade.SetTexture("_MainTex",f.Post.Output);f.PreviewGrade.SetTexture("_Specularmap",display);
                        f.PreviewGrade.SetVector("_FinalTint",new Vector4(gamma?1:0,1,highlights.x,highlights.y));
                        // FinalPost has already consumed Graded. It can now hold display-space
                        // colour, preserving a separate coverage input for the UI composite.
                        f.Color.SetRenderTarget(f.Post.Graded);f.Color.SetViewport(new Rect(0,0,width,height));
                        f.Color.DrawProcedural(Matrix4x4.identity,f.PreviewGrade,0,MeshTopology.Triangles,3);
                    }
                    f.Compose.SetTexture("_MainTex",f.UsedCameraColor?f.Post.Graded:f.Post.Output);f.Compose.SetTexture("_Specularmap",shaded);
                    f.Compose.SetVector("_FinalTint",new Vector4(gamma&&!f.UsedCameraColor?1:0,0,0,0));
                    PresentToCamera(f.Present,cam,f.Compose,triangle,raid?cam.pixelWidth:width,raid?cam.pixelHeight:height);
                    // EFT's `Transparent/DepthZwriteDithered` eyewear shader writes ZWrite=1 on 52% dithered lens pixels
                    // (occluding `coverage` in `f.Color`) while its Pass 5 multiplies `CameraTarget.a` down to ~0.27,
                    // letting UI background pine trees bleed through glasses on MenuScreen/OverallScreen!
                    // Using `this.coverage` (`Hidden/Destroyer/PortraitCoverage`, hardware `colMask = 1` Alpha-Only,
                    // `ZTest Equal`, `ZWrite Off`) on worn EFT gear renderers restores `CameraTarget.a = 1.0` on every
                    // visible dithered lens pixel while touching 0 bits of RGB!
                    if(cam.targetTexture!=null && coverage!=null){
                        RecordPortraitWornGearAlphaRestore(f.Present,cam);
                    }
                    // A camera can see more than one equipped portrait. Collect each
                    // rig once even when several of its clothing slots are visible.
                    var props=f.HeldGroup;
                    props?.Clear();
                    if(cam.targetTexture!=null)for (int v=0;v<visible.Count;++v)
                    {
                        if (!(visible[v].Rig is OriginalRig rigWithProp))continue;
                        var staged=rigWithProp.PerformanceLayer;
                        if(staged && staged.isActiveAndEnabled && (cam.cullingMask & (1<<staged.gameObject.layer))!=0){
                            if(props==null)f.HeldGroup=props=new List<SignatureHeldModel>(4);
                            if(!props.Contains(staged))props.Add(staged);
                        }
                        var prop=rigWithProp.HeldAppearance;
                        if(!prop || !prop.isActiveAndEnabled ||
                           (cam.cullingMask & (1<<prop.gameObject.layer))==0)continue;
                        if(props==null) f.HeldGroup=props=new List<SignatureHeldModel>(4);
                        if(!props.Contains(prop))props.Add(prop);
                    }
                    if (props!=null && props.Count!=0)
                    {
                        try
                        {
                            if (f.Held == null || !f.Held.Matches(width,height,samples))
                            {
                                f.Held?.Dispose();
                                f.Held=new SignatureHeldLayer(width,height,samples);
                            }
                            if(props.Count==1) f.Held.Record(cam,props[0],f.Color,f.Present,triangle);
                            else f.Held.RecordGroup(cam,props,f.Color,f.Present,triangle);
                        }
                        catch (Exception error) { Plugin.Log.LogWarning("Refit held layer: " + error.Message); }
                        finally {props.Clear();}
                    }
                    else if (f.Held != null) { f.Held.Dispose(); f.Held=null; }
                }
                f.Color.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);f.Color.SetViewport(cam.pixelRect);
                foreach(var e in visible){
                    for(int si=0;si<e.Support.Length;si++){
                        var supMat=e.Support[si];
                        HideAutoPasses(f,supMat);
                        if(raid && supMat!=null && si<e.Source.Length && e.Source[si]?.TransDepth!=null &&
                           supMat.renderQueue>2500 && !f.SavedQueues.ContainsKey(supMat)){
                            f.SavedQueues[supMat]=supMat.renderQueue;
                            supMat.renderQueue=2450;
                        }
                    }
                }
            }
            catch(Exception ex)
            {
                failed=true;
                if(f!=null){if(f.Prepass!=null)f.Prepass.Clear();f.Color.Clear();if(f.Present!=null)f.Present.Clear();RestorePasses(f);}
                Plugin.Log.LogError("Native character rendering reverted to the compatible EFT path: "+ex);
                Idle();
            }
            finally
            {
                RaidPerfProfiler.EndNativeBefore(profStart);
            }
        }

        // Consumer code runs after AfterForwardOpaque. Never fall back to another
        // camera or to a previous view. No private matte or stale history is exposed.
        private bool TryCurrentFrame(Camera cam,out Frame f){
            f=null;
            return !failed && cam!=null && frames.TryGetValue(cam,out f) && f.World &&
                f.ShadedFrame==Time.frameCount && f.Items.Count!=0 && f.Coverage!=null;
        }
        internal bool TryGetRaidLighting(Camera cam,out RaidLightingView view){
            view=default;
            if(!TryCurrentFrame(cam,out var f))return false;
            var incident=f.SceneLight;
            view=new RaidLightingView(f.ShadedFrame,f.Coverage,incident!=null && incident.HasIncident?incident:null);
            return true;
        }
        internal void ProtectSurfaceAO(Camera cam,Material effect,CommandBuffer queue){
            if(DiagDisableAOProtect || !TryCurrentFrame(cam,out var f))return;
            if(occlusion.Apply(effect,f.Coverage,queue))f.AOVisits++;
        }
        private static Light MainLight(bool raid)
        {
            if(!raid)return null;
            var s=TODSkyProvider.IsAvailable&&TODSkyProvider.Instance!=null?TODSkyProvider.Instance.LightObject:RenderSettings.sun;
            if(s!=null&&s.type==LightType.Directional&&s.isActiveAndEnabled&&s.intensity>0)return s;
            var other=RenderSettings.sun;
            if(other!=null && other.isActiveAndEnabled && other.intensity>0)return other;
            return s!=null&&s.type==LightType.Directional?s:null;
        }
        private SubjectEnvironment LiveSubject(SubjectEnvironment preview){
            if(!RaidWorldReady.IsBattleRaid)return null;
            foreach(var subject in subjects.Values)if(!subject.IsPortrait&&!(subject.OwnerPlayer is EFT.HideoutPlayer)&&subject.ProbeRenderer!=null&&subject.Anchor.LightHead!=null&&
                ((!string.IsNullOrEmpty(preview.ProfileId)&&subject.ProfileId==preview.ProfileId)||(preview.IsLocal&&subject.IsLocal)))return subject;
            return null;
        }
        private void UpdateSubjectLocalLights(SubjectEnvironment state, Vector3 eye, Light sun, double now, bool isPriority, float distSqr)
        {
            state.LastLocalLightAt = now;
            state.RefreshReceiverMask();
            bool enhanced=source.Lighting!=null && BattleLighting.ResponsiveLights && !CharacterRenderPolicy.SimplifiedLighting;
            state.LocalResponse.Configure(state.LocalLights,enhanced,enhanced?battleColor.LocalWhitePoint:0f);
            var center=GetShadowCenter(state);
            float radius=CharacterRenderPolicy.SimplifiedLighting?0f:(eye-center).magnitude;
            state.LocalResponse.Prepare(state.Anchor, state.OwnerRoot, now, !isPriority && distSqr > 144f);
            if(enhanced && state.IsLocal && state.OwnerPlayer!=null && state.OwnerPlayer.FirstPersonPointOfView){
                var bones=state.OwnerPlayer.PlayerBones;
                radius=state.LocalResponse.AddHands(center,radius,bones?.LeftPalm,bones?.RightPalm);
            }
            if(enhanced && !state.IsLocal && distSqr<=64f && EchelonRuntime.TryGetMember(state.ProfileId,out _))
                radius=state.LocalResponse.AddEscortLegs(state.Anchor,center,radius);
            state.LocalLights.SetReceiverBounds(center,radius);
            EftSceneBridge.RefreshSceneLightRegistry();
            // P1-5: Query O(1) 16m 2D spatial light grid instead of scanning all 500-1200 map lights!
            state.LocalLights.Update(EftSceneBridge.QueryNearbySceneLights(eye), sun, eye, state.ReceiverMask, Time.frameCount, now);
            state.LocalResponse.Update(state.LocalLights, state.Anchor, state.OwnerRoot, state.ReferenceWhite, now);
        }

        private float MeasureVisibleEyeWidth(Camera cam)
        {
            float widest=0f;
            for(int i=0;i<visible.Count;i++){
                var e=visible[i];
                if(e.LeftEye==null || e.RightEye==null)continue;
                Vector3 a=cam.WorldToViewportPoint(e.LeftEye.position);
                Vector3 b=cam.WorldToViewportPoint(e.RightEye.position);
                if(a.z>0f && b.z>0f)
                    widest=Mathf.Max(widest,Vector2.Distance(a,b));
            }
            return widest;
        }

        private int RecordDeferredPrepass(
            Frame f,Camera cam,bool raid,bool deferred,bool optic,float fovScale,Vector3 camPos,
            RenderTexture solarMask)
        {
            prepassEntryIds.Clear();
            if(!deferred){
                if(f.Prepass!=null)f.Prepass.Clear();
                return 0;
            }
            if(f.Prepass==null)
                f.Prepass=new CommandBuffer{name="Destroyer 0mm G-Buffer Prepass"};
            if(!f.PrepassHooked){
                cam.AddCommandBuffer(CameraEvent.AfterGBuffer,f.Prepass);
                f.PrepassHooked=true;
            }
            f.Prepass.Clear();

            int drawnSubs=0;
            if(!raid){
                // Portrait / Inventory deferred cameras: zero-MRT depth prepass occludes worn backpacks & rifles cleanly
                for(int i=0;i<visible.Count;i++){
                    var e=visible[i];
                    var cm=e.R.sharedMesh;
                    int cmSubs=cm!=null?cm.subMeshCount:-1;
                    if(e.ConsolidatedShadowSubs!=null){
                        for(int ci=0;ci<e.ConsolidatedShadowSubs.Length;ci++){
                            int csub=e.ConsolidatedShadowSubs[ci];
                            if(cmSubs>=0 && (csub>=cmSubs || cm.GetIndexCount(csub)==0))continue;
                            var dmat=source.GetConsolidatedPrepassDepth(e.ConsolidatedShadowCullOff[ci]);
                            if(dmat!=null){f.Prepass.DrawRenderer(e.R,dmat,csub,0);drawnSubs++;}
                        }
                    }
                    for(int sub=0;sub<e.Source.Length;sub++){
                        if(e.SubFoldedInShadow!=null && e.SubFoldedInShadow[sub])continue;
                        if(cmSubs>=0 && (sub>=cmSubs || cm.GetIndexCount(sub)==0))continue;
                        var mat=e.Source[sub]?.PrepassDepth;
                        if(mat!=null){f.Prepass.DrawRenderer(e.R,mat,sub,0);drawnSubs++;}
                    }
                }
                return drawnSubs;
            }

            if(solarMask!=null)
                EftSceneBridge.RecordSolarMaskDefaultClear(f.Prepass,solarMask);

            if(DiagSkipPrepass)
            {
                if(solarMask!=null){
                    f.Prepass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                    f.Prepass.SetViewport(cam.pixelRect);
                }
                return 0;
            }

            f.Prepass.SetRenderTarget(cam.allowHDR?DeferredGBufferHdr:DeferredGBufferLdr,BuiltinRenderTextureType.CameraTarget);
            f.Prepass.SetViewport(cam.pixelRect);

            float ldrFill=cam.allowHDR?0f:1f;
            ICharacterRenderAnchor lastRig=null;bool hasRig=false;
            float invFovSq=1f/(fovScale*fovScale);
            const float liveRangeSqr=1000000f;
            const float corpseRangeSqr=250000f;
            int nonLocalBudget=(!optic && EftSceneBridge.EnemyCrowdLod)?60:int.MaxValue;

            prepassCandidates.Clear();
            for(int i=0;i<visible.Count;i++){
                var e=visible[i];
                var st=e.State;
                if(st.IsLocal){
                    if(!hasRig||!ReferenceEquals(lastRig,e.Rig)){CameraIllumination.WriteActorGlobals(f.Prepass,e.Rig,ldrFill);lastRig=e.Rig;hasRig=true;}
                    bool drew=false;
                    for(int sub=0;sub<e.Source.Length;sub++){
                        var mat=e.Source[sub]?.PrepassGBuffer;
                        if(mat!=null){f.Prepass.DrawRenderer(e.R,mat,sub,0);drawnSubs++;drew=true;}
                    }
                    if(drew)prepassEntryIds.Add(e.InstanceId);
                    continue;
                }
                float distSqr=(GetShadowCenter(st)-camPos).sqrMagnitude;
                float opticalDistSqr=distSqr*invFovSq;
                bool isCorpse=IsCorpseState(st);
                if(opticalDistSqr>(isCorpse?corpseRangeSqr:liveRangeSqr))
                    continue;
                float sortKey=(isCorpse?1e12f:0f)+distSqr;
                prepassCandidates.Add(new KeyValuePair<Entry,float>(e,sortKey));
            }

            if(prepassCandidates.Count>nonLocalBudget)
                prepassCandidates.Sort((a,b)=>a.Value.CompareTo(b.Value));

            int drawCount=Mathf.Min(prepassCandidates.Count,nonLocalBudget);
            for(int i=0;i<drawCount;i++){
                var e=prepassCandidates[i].Key;
                if(!hasRig||!ReferenceEquals(lastRig,e.Rig)){CameraIllumination.WriteActorGlobals(f.Prepass,e.Rig,ldrFill);lastRig=e.Rig;hasRig=true;}
                bool drew=false;
                for(int sub=0;sub<e.Source.Length;sub++){
                    var mat=e.Source[sub]?.PrepassGBuffer;
                    if(mat!=null){f.Prepass.DrawRenderer(e.R,mat,sub,0);drawnSubs++;drew=true;}
                }
                if(drew)prepassEntryIds.Add(e.InstanceId);
            }

            f.Prepass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            f.Prepass.SetViewport(cam.pixelRect);
            return drawnSubs;
        }

        private void RefreshWorld(SubjectEnvironment state,EnvironmentSample env,Light sun,double now,Vector3 camPos,SubjectEnvironment primaryActor,float fovScale=1f,CommandBuffer asyncCubeCb=null,bool hasScreenSunMask=false){
            if(botRefreshFrame!=Time.frameCount){
                botRefreshFrame=Time.frameCount;
                botRefreshesThisFrame=0;
                activeDonors.Clear();
            }
            if(state.WorldFrame==Time.frameCount)return;state.WorldFrame=Time.frameCount;
            var eye=state.Anchor.LightHead.position;
            float distSqr=(GetShadowCenter(state)-camPos).sqrMagnitude;
            float opticalDistSqr=distSqr/(fovScale*fovScale);
            var localPlayer=state.OwnerPlayer;
            if(localPlayer!=null)env.Interior=localPlayer.Environment==EnvironmentType.Indoor?1:0;
            bool isPriority=state.IsLocal || state==primaryActor;
            bool escort=!state.IsLocal && EchelonRuntime.TryGetMember(state.ProfileId,out _);
            state.DuskEscort=escort;
            double elapsed=state.VisibilityClock<0?-1:now-state.VisibilityClock;
            state.VisibilityClock=now;
            bool crossing=state.WorldInitialized && Mathf.Abs(state.LastInterior-env.Interior)>.5f;
            if(crossing){state.NextSkyQuery=0;state.NextSunQuery=0;}
            if(state.Aperture!=null && !isPriority)state.Aperture.Suspend();
            if(state.WorldInitialized && !isPriority){
                state.DirectVisibility=DuskResponse.Track(state.DirectVisibility,state.SunVisibility,elapsed,.082f,.135f);
            }
            if(!isPriority){
                float moveGate=distSqr>225f?0.36f:0.09f;
                if(!crossing && state.WorldInitialized && state.NextWorldRefresh>0 && now<state.NextWorldRefresh &&
                   (eye-state.LastRefreshHead).sqrMagnitude<moveGate){
                    if((opticalDistSqr<=6400f && now-state.LastLocalLightAt>=0.032) || (opticalDistSqr<=22500f && now-state.LastLocalLightAt>=0.30))
                        UpdateSubjectLocalLights(state,eye,sun,now,false,distSqr);
                    activeDonors.Add(state);
                    return;
                }
                // In crowds, mid/far NPCs standing within 5m in the same indoor/outdoor zone
                // share a fresh neighbour's diffuse sky irradiance & reflection sample without duplicate raycasts,
                // while ALWAYS evaluating narrow-cone tactical flashlights independently per subject!
                if(!escort && visible.Count>6 && distSqr>81f){
                    for(int di=0;di<activeDonors.Count;di++){
                        var donor=activeDonors[di];
                        if(donor.WorldInitialized && now-donor.LastActualRefreshAt<0.22 &&
                           Mathf.Abs(donor.LastInterior-env.Interior)<0.5f &&
                           (donor.LastRefreshHead-eye).sqrMagnitude<=25.0f){
                            state.CopyLightingFrom(donor);
                            if(opticalDistSqr<=6400f || (!state.WorldInitialized && opticalDistSqr<=22500f) || (opticalDistSqr<=22500f && now-state.LastLocalLightAt>=0.30))
                                UpdateSubjectLocalLights(state,eye,sun,now,false,distSqr);
                            state.LastRefreshHead=eye;
                            state.LastInterior=env.Interior;
                            state.WorldInitialized=true;
                            state.NextWorldRefresh=now+0.20;
                            return;
                        }
                    }
                }
                // Cap non-local physics raycast & probe refreshes per frame so 30-50 simultaneous
                // bots spawning or rounding a corner never cause a raycast frame-time spike.
                // Reserve at most one extra slot for an overdue escort. Do not
                // transfer a neighbour's room state to a moving squad member.
                bool overdue=escort && (!state.WorldInitialized || now-state.LastActualRefreshAt>.16);
                if(botRefreshesThisFrame>=MaxBotRefreshesPerFrame+(overdue?1:0)){
                    if(!state.WorldInitialized){
                        // REDLINE 2: NEVER copy pitch-black indoor lighting from an indoor player/donor onto a sunlit outdoor enemy!
                        // Only borrow from a donor in the SAME indoor/outdoor environment; otherwise run zero-raycast InitializeColdStartFast!
                        SubjectEnvironment best=null;
                        float bestDist=float.PositiveInfinity;
                        if(primaryActor!=null && primaryActor.WorldInitialized && Mathf.Abs(primaryActor.LastInterior-env.Interior)<0.5f){
                            best=primaryActor;
                            bestDist=(primaryActor.LastRefreshHead-eye).sqrMagnitude;
                        }
                        for(int di=0;di<activeDonors.Count;di++){
                            var donor=activeDonors[di];
                            if(!donor.WorldInitialized || Mathf.Abs(donor.LastInterior-env.Interior)>=0.5f)continue;
                            float d2=(donor.LastRefreshHead-eye).sqrMagnitude;
                            if(d2<bestDist){bestDist=d2;best=donor;}
                        }
                        if(best!=null && !escort)state.CopyLightingFrom(best);
                        else state.InitializeColdStartFast(env,sun,now,source.StudioCube);
                        state.NextWorldRefresh=0;
                    }
                    if((opticalDistSqr<=6400f && now-state.LastLocalLightAt>=0.032) || (!state.WorldInitialized && opticalDistSqr<=22500f))
                        UpdateSubjectLocalLights(state,eye,sun,now,false,distSqr);
                    return;
                }
                botRefreshesThisFrame++;
            }
            bool largeMove=(eye-state.LastRefreshHead).sqrMagnitude>2.25f;
            state.LastRefreshHead=eye;
            double crowdPad=visible.Count>24?0.05:0.0;
            state.NextWorldRefresh=now+(distSqr<=144f?0.045:(distSqr<=400f?0.11:0.18))+crowdPad;
            UpdateSubjectLocalLights(state,eye,sun,now,isPriority,distSqr);
            float skyOpen=SkyVisibility(state,distSqr);
            // P1-3: Unlock 5-person squad reflection sharing within 10m in the same indoor/outdoor zone & sky openness
            // (eliminates 5x independent cubemap bakes while automatically splitting the moment a doll steps indoors!)
            SubjectEnvironment reflDonor=null;
            if(!isPriority && !escort){
                if(primaryActor!=null && primaryActor.Reflection!=null &&
                   Mathf.Abs(primaryActor.LastInterior-env.Interior)<0.5f &&
                   (GetShadowCenter(primaryActor)-GetShadowCenter(state)).sqrMagnitude<=100f &&
                   Mathf.Abs(primaryActor.Sky-skyOpen)<=0.20f)
                {
                    reflDonor=primaryActor;
                }
                else
                {
                    for(int di=0;di<activeDonors.Count;di++){
                        var d=activeDonors[di];
                        if(d.Reflection!=null && Mathf.Abs(d.LastInterior-env.Interior)<0.5f &&
                           (GetShadowCenter(d)-GetShadowCenter(state)).sqrMagnitude<=100f &&
                           Mathf.Abs(d.Sky-skyOpen)<=0.20f){
                            reflDonor=d;break;
                        }
                    }
                }
            }
            int maxCubeSize=isPriority && !escort?128:64;
            var queryDir=sun!=null?-sun.transform.forward:state.Direction;
            if(now>=state.NextSunQuery || (eye-state.SunQueryPoint).sqrMagnitude>.09f || Vector3.Dot(queryDir,state.SunQueryDir)<.997f){
                state.NextSunQuery=(float)now+(escort?.082f:.16f);state.SunQueryPoint=eye;state.SunQueryDir=queryDir;
                if(sun==null||!sun.isActiveAndEnabled)state.SunVisibility=1;
                else{
                    var root=state.OwnerRoot;int clear=0;
                    for(int i=0;i<3;i++)if(RayClear(Vector3.Lerp(eye,GetShadowCenter(state),i*.5f),queryDir,Mathf.Max(15,QualitySettings.shadowDistance),root,SunAperture.Occluders(sun.cullingMask)))clear++;
                    state.SunVisibility=clear/3f;
                }
            }
            if(!state.WorldInitialized || elapsed<0 || elapsed>.8)
                state.DirectVisibility=state.SunVisibility;
            else if(isPriority)
                state.DirectVisibility=DuskResponse.Track(state.DirectVisibility,state.SunVisibility,elapsed,.082f,.135f);
            if(state.Aperture!=null && (distSqr>100f || sun==null || !sun.isActiveAndEnabled || sun.intensity<=0 ||
               largeMove))state.Aperture.Suspend();
            state.Update(env,skyOpen,state.ProbeRenderer,sun,Time.frameCount,now,true,null,reflDonor,asyncCubeCb,maxCubeSize);
            bool primaryClose=(state==primaryActor || state.IsLocal) && distSqr<=100f;
            if(!CharacterRenderPolicy.SimplifiedLighting&&primaryClose&&state.Aperture==null)state.Aperture=new SunAperture();
            if(CharacterRenderPolicy.SimplifiedLighting&&state.Aperture!=null){state.Aperture.Dispose();state.Aperture=null;}
            bool indoorSheltered=skyOpen<=0.03f && state.SunVisibility<=0.01f && state.Aperture!=null && state.Aperture.Texture!=null && now-state.LastApertureIndoorCheck<1.5;
            if(!CharacterRenderPolicy.SimplifiedLighting&&primaryClose&&!indoorSheltered&&state.MainColor.maxColorComponent>.0001f && sun!=null){
                state.LastApertureIndoorCheck=now;
                state.Aperture.Update(GetShadowCenter(state),state.ShadowRadius,sun,state.Direction,state.OwnerRoot,now,hasScreenSunMask);
            }else if(state.Aperture!=null){
                state.Aperture.CompletePendingDiscard();
            }
            float sunEnergy=state.MainColor.grayscale*state.DirectVisibility;
            var resultant=state.Direction*sunEnergy;float total=sunEnergy;
            for(int i=0;i<4;i++){
                var slot=state.LocalLights[i];var local=slot.Source;
                if(local==null || state.LocalResponse.DiffuseOnly[i] || slot.Weight<=0)continue;
                float e=((Color)slot.Color).grayscale*slot.Weight*state.LocalResponse.Contribution(i)*LocalLightSet.Falloff(local,eye);
                var incoming=local.type==LightType.Directional?-local.transform.forward:(local.transform.position-eye).normalized;
                resultant+=incoming*e;total+=e;
            }
            float ambient=Mathf.Max(0,.2126f*state.SH[0,0]+.7152f*state.SH[1,0]+.0722f*state.SH[2,0]);
            var desiredCast=resultant/Mathf.Max(.0001f,total+ambient);
            double castStep=now-state.LastActualRefreshAt;
            state.CastVector=(!state.WorldInitialized || castStep>.8 || castStep<0)
                ? desiredCast : Vector3.Lerp(state.CastVector,desiredCast,TemporalResponse.Fraction(castStep,.10f));
            state.WorldInitialized=true;
            state.LastActualRefreshAt=now;
            state.LastInterior=env.Interior;
            activeDonors.Add(state);
        }
        private bool RayClear(Vector3 p,Vector3 ray,float distance,Transform self,int layers){
            int hits=Physics.RaycastNonAlloc(p,ray,skyHits,distance,layers,QueryTriggerInteraction.Ignore);
            for(int i=0;i<hits;i++){var tr=skyHits[i].transform;var collider=skyHits[i].collider;if(SunAperture.TransmitsCollider(collider))continue;if(tr!=null && (self==null||!tr.IsChildOf(self)))return false;}
            return true;
        }
        private int ComputeLocalLightsHash(int count,bool exact)
        {
            if(count<=0)return 0;
            unchecked{
                int h=count;
                for(int n=0;n<count;n++){
                    var p=lightsPos[n];var c=lightsCol[n];var a=lightsAtt[n];var d=lightsDir[n];
                    // No one-centimetre quantization of a normalized camera
                    // direction. Sub-degree tracking matters on glossy hair.
                    if(p.w==0f && c.x>0f && chosen[n]==null){
                        h=(h*397)^Mathf.RoundToInt(p.x*4096f);h=(h*397)^Mathf.RoundToInt(p.y*4096f);h=(h*397)^Mathf.RoundToInt(p.z*4096f);
                        h=(h*397)^Mathf.RoundToInt(c.x*8192f);
                    }
                    if(exact && chosen[n]!=null && chosen[n].type==LightType.Spot){
                        // Snapshot and light uniforms must agree on the pose of narrow moving cones.
                        h=(h*397)^p.x.GetHashCode();h=(h*397)^p.y.GetHashCode();h=(h*397)^p.z.GetHashCode();
                        h=(h*397)^d.x.GetHashCode();h=(h*397)^d.y.GetHashCode();h=(h*397)^d.z.GetHashCode();
                    }else{
                        h=(h*397)^Mathf.RoundToInt(d.x*100f);h=(h*397)^Mathf.RoundToInt(d.y*100f);h=(h*397)^Mathf.RoundToInt(d.z*100f);
                        h=(h*397)^Mathf.RoundToInt(p.x*100f);h=(h*397)^Mathf.RoundToInt(p.y*100f);h=(h*397)^Mathf.RoundToInt(p.z*100f);
                    }
                    h=(h*397)^Mathf.RoundToInt(c.x*1000f);h=(h*397)^Mathf.RoundToInt(c.y*1000f);h=(h*397)^Mathf.RoundToInt(c.z*1000f);
                    h=(h*397)^Mathf.RoundToInt(a.x*1000f);h=(h*397)^Mathf.RoundToInt(a.y*1000f);
                    // Cone angles and cookie roll may change with a stationary emitter.
                    h=(h*397)^a.z.GetHashCode();h=(h*397)^a.w.GetHashCode();
                    h=(h*397)^lightsDir[4+n].GetHashCode();h=(h*397)^lightsDir[8+n].GetHashCode();
                }
                return h;
            }
        }
        private static void AddOrMergeRect(List<Rect> rects,Rect r,float padOverlap)
        {
            if(r.width<=0f || r.height<=0f)return;
            for(int i=0;i<rects.Count;i++){
                Rect cur=rects[i];
                if(r.xMax+padOverlap>=cur.xMin && cur.xMax+padOverlap>=r.xMin &&
                   r.yMax+padOverlap>=cur.yMin && cur.yMax+padOverlap>=r.yMin)
                {
                    float x0=Mathf.Min(cur.xMin,r.xMin),y0=Mathf.Min(cur.yMin,r.yMin);
                    float x1=Mathf.Max(cur.xMax,r.xMax),y1=Mathf.Max(cur.yMax,r.yMax);
                    rects.RemoveAt(i);
                    AddOrMergeRect(rects,new Rect(x0,y0,x1-x0,y1-y0),padOverlap);
                    return;
                }
            }
            rects.Add(r);
        }
        private void ComputeActorScissorRects(Camera cam,List<Entry> vis,int w,int h,List<Rect> outRects,out float coveragePct)
        {
            outRects.Clear();
            coveragePct=100f;
            if(vis==null||vis.Count==0||w<64||h<64)return;
            Matrix4x4 viewM=cam.worldToCameraMatrix;
            Matrix4x4 projM=cam.projectionMatrix;
            float nearGuard=Mathf.Max(0.01f,cam.nearClipPlane+0.02f);
            const float pad=40f;

            for(int i=0;i<vis.Count;i++){
                var r=vis[i].R;
                if(r==null)continue;
                Bounds b=r.bounds;
                Vector3 c=b.center,ext=b.extents;
                if(ext.sqrMagnitude<1e-6f)ext=new Vector3(0.5f,0.9f,0.5f);
                bool anyInFront=false;
                for(int k=0;k<8;k++){
                    Vector3 worldCorner=new Vector3(
                        c.x+((k&1)!=0?ext.x:-ext.x),
                        c.y+((k&2)!=0?ext.y:-ext.y),
                        c.z+((k&4)!=0?ext.z:-ext.z));
                    Vector3 vp=viewM.MultiplyPoint3x4(worldCorner);
                    scissorViewCorners[k]=vp;
                    float depth=-vp.z;
                    scissorCornerDepths[k]=depth;
                    if(depth>nearGuard)anyInFront=true;
                }
                if(!anyInFront)continue;

                float minX=w,minY=h,maxX=0f,maxY=0f;
                bool hasProjected=false;
                void ProjectViewPoint(Vector3 v){
                    Vector4 clip=projM*new Vector4(v.x,v.y,v.z,1f);
                    if(Mathf.Abs(clip.w)<1e-5f)return;
                    float invW=1f/clip.w;
                    float px=(clip.x*invW*0.5f+0.5f)*w;
                    float py=(clip.y*invW*0.5f+0.5f)*h;
                    if(px<minX)minX=px;if(px>maxX)maxX=px;
                    if(py<minY)minY=py;if(py>maxY)maxY=py;
                    hasProjected=true;
                }

                for(int k=0;k<8;k++)
                    if(scissorCornerDepths[k]>nearGuard)ProjectViewPoint(scissorViewCorners[k]);

                // Exact near-plane edge clipping lets 1st-person hands/arms produce a tight bottom scissor rect
                // instead of bailing out to 100% fullscreen!
                for(int ei=0;ei<12;ei++){
                    int ia=BoxEdgeA[ei],ib=BoxEdgeB[ei];
                    float da=scissorCornerDepths[ia],db=scissorCornerDepths[ib];
                    if((da>nearGuard)!=(db>nearGuard)){
                        float t=(da-nearGuard)/(da-db);
                        ProjectViewPoint(Vector3.LerpUnclamped(scissorViewCorners[ia],scissorViewCorners[ib],t));
                    }
                }
                if(!hasProjected)continue;

                int x0=Mathf.Clamp(Mathf.FloorToInt(minX-pad),0,w);
                int x1=Mathf.Clamp(Mathf.CeilToInt(maxX+pad),0,w);
                int yA=Mathf.Clamp(Mathf.FloorToInt(minY-pad),0,h);
                int yB=Mathf.Clamp(Mathf.CeilToInt(maxY+pad),0,h);
                if(x1<=x0 || yB<=yA)continue;

                // Emit both bottom-up and top-down Y intervals (automatically merged if overlapping)
                // so D3D11 scissor coverage is 100% invariant across both CameraTarget and RenderTexture passes!
                AddOrMergeRect(outRects,new Rect(x0,yA,x1-x0,yB-yA),16f);
                AddOrMergeRect(outRects,new Rect(x0,h-yB,x1-x0,yB-yA),16f);
            }

            // Cap to at most 6 strictly pairwise-disjoint rects by merging lowest-waste pairs, then re-enforce zero overlap!
            while(outRects.Count>6){
                int bestA=0,bestB=1;
                float bestAdded=float.PositiveInfinity;
                for(int i=0;i<outRects.Count;i++){
                    Rect ri=outRects[i];
                    float ai=ri.width*ri.height;
                    for(int j=i+1;j<outRects.Count;j++){
                        Rect rj=outRects[j];
                        float ux0=Mathf.Min(ri.xMin,rj.xMin),uy0=Mathf.Min(ri.yMin,rj.yMin);
                        float ux1=Mathf.Max(ri.xMax,rj.xMax),uy1=Mathf.Max(ri.yMax,rj.yMax);
                        float added=(ux1-ux0)*(uy1-uy0)-ai-rj.width*rj.height;
                        if(added<bestAdded){bestAdded=added;bestA=i;bestB=j;}
                    }
                }
                Rect ra=outRects[bestA],rb=outRects[bestB];
                float mx0=Mathf.Min(ra.xMin,rb.xMin),my0=Mathf.Min(ra.yMin,rb.yMin);
                float mx1=Mathf.Max(ra.xMax,rb.xMax),my1=Mathf.Max(ra.yMax,rb.yMax);
                outRects.RemoveAt(bestB);
                outRects.RemoveAt(bestA);
                AddOrMergeRect(outRects,new Rect(mx0,my0,mx1-mx0,my1-my0),0f);
            }

            float totalArea=0f;
            for(int i=0;i<outRects.Count;i++)totalArea+=outRects[i].width*outRects[i].height;
            float fullArea=(float)w*h;
            if(outRects.Count==0 || totalArea>=0.78f*fullArea){
                outRects.Clear();
                coveragePct=100f;
                return;
            }
            coveragePct=100f*totalArea/fullArea;
        }
        private int AddShaping(int count,Vector3 dir,float energy)
        {
            if(!(energy>.00001f))return count;
            for(int n=0;n<4;n++){
                if(chosen[n]!=null || lightsCol[n].sqrMagnitude>0f)continue;
                lightsPos[n]=new Vector4(dir.x,dir.y,dir.z,0f);
                lightsCol[n]=new Vector4(energy,.99183f*energy,.977402f*energy,energy);
                lightsAtt[n]=new Vector4(0f,0f,0f,1f);
                lightsDir[n]=new Vector4(0f,0f,1f,0f);
                lightsDir[4+n]=lightsDir[8+n]=Vector4.zero;
                return Math.Max(count,n+1);
            }
            return count;
        }
        private int Nearby(Entry entry,SubjectEnvironment actor,Quaternion turn,bool portrait,bool live)
        {
            actor.ActiveEyeSparkle=0f;
            if(portrait&&!live)return 0;
            int count=0;var last=memory.Value;var basis=portrait&&!live?RaidLightMemory.Basis(entry.Rig):Quaternion.identity;
            for(int n=0;n<4;n++){
                lightsDir[4+n]=lightsDir[8+n]=Vector4.zero;
                chosen[n]=null;lightsCol[n]=lightsPos[n]=lightsDir[n]=Vector4.zero;lightsAtt[n]=new Vector4(0,1,0,1);
                if(!live){
                    if(last==null||last.color[n].sqrMagnitude<=.000001f)continue;
                    var p=last.position[n];Vector3 loc=basis*(Vector3)p+(p.w==0?Vector3.zero:entry.Rig.ShadowCenter);
                    lightsPos[n]=new Vector4(loc.x,loc.y,loc.z,p.w);lightsCol[n]=last.color[n];lightsAtt[n]=last.attenuation[n];lightsDir[n]=basis*(Vector3)last.spotDirection[n];
                }else{
                    var slot=actor.LocalLights[n];if(slot.Weight<=0 || actor.LocalResponse.DiffuseOnly[n] || actor.LocalResponse.Visible[n]<=.00001f)continue;
                    int layer=portrait?actor.ProbeRenderer.gameObject.layer:entry.R.gameObject.layer;
                    if(slot.Source!=null && (slot.Source.cullingMask&(1<<layer))==0)continue;
                    chosen[n]=slot.Source;var p=slot.Position;
                    Vector3 pos=(Vector3)p;
                    if(portrait)pos=p.w==0?turn*pos:entry.Rig.ShadowCenter+turn*(pos-GetShadowCenter(actor));
                    float response=actor.LocalResponse.Contribution(n);
                    lightsPos[n]=new Vector4(pos.x,pos.y,pos.z,p.w);lightsCol[n]=slot.Color*(slot.Weight*response);lightsAtt[n]=slot.Attenuation;lightsAtt[n].y=actor.LocalResponse.Shoulder[n];lightsDir[n]=turn*(Vector3)slot.Direction;
                    if(actor.Cookies.Set(n,slot.Source)){
                        float scale=.5f/Mathf.Max(.0001f,Mathf.Tan(slot.Source.spotAngle*.5f*Mathf.Deg2Rad));
                        Vector3 u=turn*slot.Source.transform.right*scale,v=turn*slot.Source.transform.up*scale;
                        lightsDir[4+n]=new Vector4(u.x,u.y,u.z,1);lightsDir[8+n]=new Vector4(v.x,v.y,v.z,0);
                    }
                }
                count=n+1;
            }
            if(live && !portrait && WeaponFireTracker.TrySampleMuzzleFlash(actor.Anchor.LightHead.position,out Vector3 flashPos,out Color flashCol,out float flashRange,out float eyeSparkle)){
                actor.ActiveEyeSparkle=eyeSparkle;
                int targetSlot=-1;
                for(int n=0;n<4;n++){if(lightsCol[n].sqrMagnitude<=1e-5f){targetSlot=n;break;}}
                if(targetSlot<0){
                    float weakest=flashCol.r*flashCol.r+flashCol.g*flashCol.g+flashCol.b*flashCol.b;
                    for(int n=0;n<4;n++){
                        float e=lightsCol[n].sqrMagnitude;
                        if(e<weakest){weakest=e;targetSlot=n;}
                    }
                }
                if(targetSlot>=0){
                    chosen[targetSlot]=null;
                    lightsPos[targetSlot]=new Vector4(flashPos.x,flashPos.y,flashPos.z,1f);
                    lightsCol[targetSlot]=new Vector4(flashCol.r,flashCol.g,flashCol.b,1f);
                    lightsAtt[targetSlot]=new Vector4(1f/Mathf.Max(0.25f,flashRange*flashRange),0.35f,0f,1f);
                    lightsDir[targetSlot]=new Vector4(0f,0f,1f,0f);
                    lightsDir[4+targetSlot]=lightsDir[8+targetSlot]=Vector4.zero;
                    if(targetSlot+1>count)count=targetSlot+1;
                }
            }
            return count;
        }
        private readonly RaycastHit[] skyHits=new RaycastHit[12];
        private static readonly Vector3[] SkyDirections=BuildSkyDirections(17);
        private static readonly Vector3[] SkyDirectionsFar=BuildSkyDirections(7);
        private static Vector3[] BuildSkyDirections(int count){
            var rays=new Vector3[count];rays[0]=Vector3.up;
            for(int i=1;i<rays.Length;i++){
                float y=(i-.5f)/(rays.Length-1),r=Mathf.Sqrt(1-y*y),azimuth=i*2.39996323f;
                rays[i]=new Vector3(Mathf.Cos(azimuth)*r,y,Mathf.Sin(azimuth)*r);
            }
            return rays;
        }
        private static readonly Vector3[] OpeningRays=BuildOpeningRays();
        private static Vector3[] BuildOpeningRays()
        {
            var rays=new Vector3[12];
            for(int i=0;i<rays.Length;i++){
                float a=i*(Mathf.PI/6f);
                rays[i]=new Vector3(Mathf.Cos(a),.08f,Mathf.Sin(a)).normalized;
            }
            return rays;
        }
        // A short ray through a window is insufficient on its own. The
        // second leg must actually see sky. Cache along with the hemisphere
        // and stop after two openings. No queries for distant crowds.
        private float OpeningVisibility(Vector3 pos,Transform owner,int mask,float sky)
        {
            if(sky>=.56f)return 0f;
            int hits=0;
            var start=pos-Vector3.up*.12f;
            foreach(var dir in OpeningRays){
                RaidPerfProfiler.AddSkyRays(1);
                if(!RayClear(start,dir,4.5f,owner,mask))continue;
                RaidPerfProfiler.AddSkyRays(1);
                if(RayClear(start+dir*4.5f,Vector3.up,35f,owner,mask) && ++hits==2)break;
            }
            // Light carried in from outdoors remains weaker than direct sky.
            return hits==0?0f:hits==1?.40f:.54f;
        }
        private float SkyVisibility(SubjectEnvironment state,float distSqr){
            Vector3 pos=state.Anchor.LightHead.position;
            if(Time.unscaledTime<state.NextSkyQuery && (pos-state.SkyPosition).sqrMagnitude<.16f)return state.SkyOpenness;
            var owner=state.OwnerRoot;
            int rayMask=SunAperture.GetSkyBlockerMask();
            bool farNpc=!state.IsLocal && distSqr>625f && !EchelonRuntime.TryGetMember(state.ProfileId,out _);
            var rays=farNpc?SkyDirectionsFar:SkyDirections;
            float interval=farNpc?.50f:(state.DuskEscort?.18f:.30f);
            if(CharacterRenderPolicy.SimplifiedLighting){
                // The cel character only needs an open-sky/covered classification.
                // A nearby wall must not darken it by its fractional hemisphere area.
                bool open=false;
                for(int ri=0;ri<rays.Length;ri++)if(RayClear(pos,rays[ri],1000f,owner,rayMask)){open=true;break;}
                state.SkyPosition=pos;state.NextSkyQuery=Time.unscaledTime+interval;
                state.OpeningSample=0f;return state.SkyOpenness=open?1:0;
            }
            int clear=0;
            float rayDist=Mathf.Clamp(QualitySettings.shadowDistance,35f,90f);
            for(int ri=0;ri<rays.Length;ri++){
                int count=Physics.RaycastNonAlloc(pos,rays[ri],skyHits,rayDist,rayMask,QueryTriggerInteraction.Ignore);
                RaidPerfProfiler.AddSkyRays(1);
                bool blocked=false;
                for(int i=0;i<count;i++){
                    if(SunAperture.TransmitsCollider(skyHits[i].collider))continue;
                    var t=skyHits[i].transform;
                    if(t!=null && (owner==null || !t.IsChildOf(owner))){blocked=true;break;}
                }
                if(!blocked)clear++;
            }
            state.SkyPosition=pos;state.NextSkyQuery=Time.unscaledTime+interval;
            float visibleSky=clear/(float)rays.Length;
            state.OpeningSample=!farNpc && !state.IsPortrait && BattleLighting.ReadyForWorld &&
                BattleLighting.LowLight && RaidWorldReady.IsBattleRaid
                ? OpeningVisibility(pos,owner,rayMask,visibleSky) : 0f;
            return state.SkyOpenness=visibleSky;
        }
        private static void MRT(CommandBuffer cb,Camera cam,RenderTexture color,RenderTexture auxiliary,bool clear){
            if(auxiliary!=null){
                mrtPair[0]=new RenderTargetIdentifier(color);
                mrtPair[1]=new RenderTargetIdentifier(auxiliary);
                cb.SetRenderTarget(mrtPair,BuiltinRenderTextureType.CameraTarget);
            }else
                cb.SetRenderTarget(new RenderTargetIdentifier(color),BuiltinRenderTextureType.CameraTarget);
            cb.SetViewport(cam.pixelRect);if(clear)cb.ClearRenderTarget(false,true,Color.clear);
        }
        private static void PresentToCamera(CommandBuffer cb,Camera cam,Material m,Mesh mesh,int w,int h){
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);cb.SetViewport(new Rect(0,0,w,h));
            cb.DrawMesh(mesh,Matrix4x4.identity,m,0,0);cb.SetViewport(cam.pixelRect);
        }
        // The authored strand ramp wraps an additional lamp into the unlit
        // hemisphere. In a dark scene a lamp behind the head can therefore
        // tint the entire fringe. Under backlight attenuate only the wrapped
        // material's local input. Keep the remaining visible rim, and never
        // use this factor on the sun, shadow visibility or other surfaces.
        private Vector4 StrandLampScale(SubjectEnvironment actor, Vector3 camera, int count)
        {
            Vector4 scale=Vector4.one;
            var head=actor.Anchor.LightHead;
            if(!head || actor.HighlightSupport>=.99999f)return scale;
            Vector3 point=head.position, view=camera-point;
            if(view.sqrMagnitude<.0025f)return scale;
            view.Normalize();
            for(int i=0;i<count;i++){
                if(lightsPos[i].w<=0 || lightsCol[i].sqrMagnitude<1e-10f)continue;
                Vector3 toLight=(Vector3)lightsPos[i]-point;
                if(toLight.sqrMagnitude<.0001f)continue;
                float back=-Vector3.Dot(view,toLight.normalized);
                float wrap=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.015f,.79f,back));
                scale[i]=1f-.96f*(1f-actor.HighlightSupport)*wrap;
            }
            return scale;
        }

        private void SetLighting(Material m,Vector3 dir,Color color,int count,Vector4[] localColours)
        {
            m.SetVector(MainPosition,new Vector4(dir.x,dir.y,dir.z,0));m.SetVector(MainColor,(Vector4)color);
            m.SetVector(Threshold,new Vector4(dir.x,dir.y,dir.z,0));m.SetVector(Count,new Vector4(count,0,0,0));
            if(count==0)return;
            m.SetVectorArray(Positions,lightsPos);m.SetVectorArray(Colors,localColours);
            m.SetVectorArray(Attenuation,lightsAtt);m.SetVectorArray(Directions,lightsDir);
        }
        private static readonly int BlendWidthId=Shader.PropertyToID("_BlendSmoothness");
        // Only the dedicated face distance field uses the angular transition.
        // Hair, eyes, makeup and material masks can have the same property name.
        private static float FaceWidth(NativeLibrary.Surface surface, Material src)
        {
            if(surface.FaceShadow<0 || surface.IsEye || surface.IsStrandHair ||
               !src.HasProperty(BlendWidthId) || !src.IsKeywordEnabled("_USE_BLEND_TEX") ||
               !src.HasProperty("_BlendTex") || !src.GetTexture("_BlendTex") ||
               !src.HasProperty("_UseGIFlatten") || src.GetFloat("_UseGIFlatten")<.5f)return 0f;
            float width=src.GetFloat(BlendWidthId);
            return width>0f && width<=1f?width:0f;
        }

        private DrawData DataFor(Frame f,Entry e)
        {
            DrawData d;int key=e.InstanceId;
            if(f.Data.TryGetValue(key,out d))return d;
            d=new DrawData{E=e,Mats=Array.ConvertAll(e.Source,s=>NativeLibrary.CreateDrawMaterial(s,f.BattleResponse,f.World,f.RawSun,f.Shaping)),Fragment=new ComputeBuffer(33,16,ComputeBufferType.Constant)};
            if(f.World && Array.Exists(e.Source,s=>s!=null && s.NeedsSurfaceDepth))d.SurfaceFragment=new ComputeBuffer(33,16,ComputeBufferType.Constant);
            d.Draws=new DrawItem[d.Mats.Length];
            d.Meta=new SubmeshMeta[d.Mats.Length];
            for(int i=0;i<d.Mats.Length;i++){
                var m=d.Mats[i];var surface=e.Source[i];
                if(m==null || surface==null)continue;
                var srcMat=surface.Material;
                d.Draws[i]=new DrawItem{E=e,Sub=i,RenderQueue=m.renderQueue,M=m,Source=surface};
                bool hasOutBias=m.HasProperty(MaterialOutlineBias);
                bool hasReflInt=m.HasProperty(ReflectionIntensityId);
                bool strand=surface.IsStrandHair && m.HasProperty(AnisotropyId);
                float originalLobe=strand?m.GetFloat(AnisotropyId):0f;
                d.Meta[i]=new SubmeshMeta{
                    AuthoredFaceWidth=f.Shaping && e.Slot==2?FaceWidth(surface,srcMat):0f,
                    HasOutlineBias=hasOutBias,
                    AuthoredOutlineBias=hasOutBias&&srcMat.HasProperty(MaterialOutlineBias)?srcMat.GetFloat(MaterialOutlineBias):0f,
                    HasScreenPix=m.HasProperty(ScreenPixId),
                    HasSceneDiffuse=m.HasProperty(SceneDiffuseId),
                    FlattenFace=surface.FaceShadow>=0 && srcMat.HasProperty("_UseGIFlatten") && srcMat.GetFloat("_UseGIFlatten")>.5f,
                    AuthoredSpecular=surface.Glint&&srcMat.HasProperty(SpecularIntensityId)?srcMat.GetFloat(SpecularIntensityId):0f,
                    HasReflectionIntensity=hasReflInt,
                    HasStrandLobe=strand,
                    AuthoredAnisotropy=originalLobe,
                    LastAnisotropy=originalLobe,LastStrandLampScale=Vector4.one,
                    AuthoredReflectionIntensity=hasReflInt&&srcMat.HasProperty(ReflectionIntensityId)?srcMat.GetFloat(ReflectionIntensityId):(hasReflInt?m.GetFloat(ReflectionIntensityId):1f),
                    HasLampCookies=m.HasProperty(LampCookiesId),
                    HasNativeSun=m.HasProperty(NativeSunId),
                    HasSunVolume=m.HasProperty(SunVolumeId),
                    LastOutlineBias=float.NaN,
                    LastSpecular=float.NaN,
                    LastReflection=float.NaN
                };
                m.SetConstantBuffer("Dst08PerFrag",surface.NeedsSurfaceDepth && d.SurfaceFragment!=null?d.SurfaceFragment:d.Fragment,0,528);m.EnableKeyword("_MRT");
                if(f.BattleResponse && (surface.Outline>=0 || surface.UnderOutline>=0 || surface.TransOutline>=0))
                    m.SetConstantBuffer("DstOutlineLight",d.Fragment,0,528);
                if(!f.World && surface.FaceShadow>=0 && srcMat.HasProperty("_BlendTex"))m.SetTexture("_BlendTex",srcMat.GetTexture("_BlendTex"));
                if(f.World && surface.ReceivesScreenShadow){
                    m.SetMatrixArray(ShadowMatrices,ScreenReceiverMatrices);m.SetVector(ShadowParams,new Vector4(1,0,0,0));
                    m.SetVector(ShadowSize,new Vector4(.25f,.25f,4,4));
                }
            }
            f.Data.Add(key,d);return d;
        }
        private void SetActor(DrawData item,SubjectEnvironment lighting,SphericalHarmonicsL2 sh,float reflection,float opaqueReflection,bool skySurface,bool inReceiver)
        {
            var e=item.E;var r=e.R;var data=item.Data;Matrix4x4 objectToWorld=r.localToWorldMatrix,worldToObject=r.worldToLocalMatrix;
            WriteMatrix(data,0,objectToWorld);WriteMatrix(data,4,worldToObject);
            data[9]=new Vector4(0,0,0,objectToWorld.determinant<0?-1:1);
            data[10]=new Vector4(0,4,1,0);data[11]=new Vector4(0,1,2,3);data[12]=Vector4.zero;data[13]=Vector4.one;
            data[15]=data[16]=new Vector4(1,1,0,0);
            Texture cube=skySurface?lighting.SurfaceCube:lighting.Reflection;
            data[14]=skySurface?lighting.SurfaceDecode:lighting.ReflectionDecode;
            data[14].x*=opaqueReflection;
            var surfaceDecode=lighting.ReflectionDecode;
            surfaceDecode.x*=reflection;
            PackSH(data,sh,1f);
            SetBuffers(item,e,worldToObject,cube,lighting.Reflection,surfaceDecode,inReceiver);
        }
        private static void PackSH(Vector4[] data,SphericalHarmonicsL2 sh,float intensity)
        {
            for(int c=0;c<3;c++){
                data[17+c]=intensity*new Vector4(sh[c,3],sh[c,1],sh[c,2],sh[c,0]-sh[c,6]);
                data[20+c]=intensity*new Vector4(sh[c,4],sh[c,5],3f*sh[c,6],sh[c,7]);
            }
            data[23]=new Vector4(sh[0,8]*intensity,sh[1,8]*intensity,sh[2,8]*intensity,1);
        }
        private static void WriteMatrix(Vector4[] data,int start,Matrix4x4 m){for(int i=0;i<4;i++)data[start+i]=m.GetColumn(i);}
        private static void SetBuffers(DrawData d,Entry e,Matrix4x4 inverse,Texture cube,Texture surfaceCube,Vector4 surfaceDecode,bool inReceiver)
        {
            if(e.Slot==2){
                Vector3 f=e.Rig.Direction(Vector3.forward),u=e.Rig.Direction(Vector3.up);
                if(Vector3.Cross(f,u).sqrMagnitude>.00001f)WriteMatrix(d.Data,4,Matrix4x4.TRS(e.Rig.LightHead.position,Quaternion.LookRotation(f,u),Vector3.one).inverse);
            }
            d.Fragment.SetData(d.Data);
            if(d.SurfaceFragment!=null){
                // These passes do not write their visible depth before the host takes
                // its sunlight sample. Resolve at their skinned world positions.
                var flags=d.Data[28];d.Data[28].z=0;
                if(d.Data[32].z>0){d.Data[28].x=0;d.Data[28].w=1;}
                // Layered direct visibility is independent of the ambient route.
                else if(inReceiver && flags.z>0)d.Data[28].z=1;
                // Transparent/stencil parts (including visors attached to a
                // body mesh) need the original probe and its matching decode.
                var opaqueDecode=d.Data[14];d.Data[14]=surfaceDecode;
                d.SurfaceFragment.SetData(d.Data);d.Data[28]=flags;d.Data[14]=opaqueDecode;
            }
            WriteMatrix(d.Data,4,inverse);
            if(!ReferenceEquals(d.BoundCube,cube) || !ReferenceEquals(d.BoundSurfaceCube,surfaceCube)){
                d.BoundCube=cube;d.BoundSurfaceCube=surfaceCube;
                for(int i=0;i<d.Mats.Length;i++)if(d.Mats[i]!=null)
                    d.Mats[i].SetTexture(Cube,d.SurfaceFragment!=null && e.Source[i].NeedsSurfaceDepth?surfaceCube:cube);
            }
        }
        private static void RenderOpaque(CommandBuffer cb,List<DrawItem> items)
        {
            foreach(var d in items)if(d.Source.Under>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.Under);
            foreach(var d in items)if(!d.SkipOutline && d.Source.UnderOutline>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.UnderOutline);
            foreach(var d in items)if(d.Source.Base>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.Base);
            foreach(var d in items)if(!d.SkipSecondaryPasses && d.Source.HairShadow>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.HairShadow);
            foreach(var d in items){
                if(d.SkipSecondaryPasses)continue;
                var s=d.Source;
                int pass=s.HairBattle>=0?s.HairBattle:s.FaceShadow>=0?s.FaceShadow:s.FaceSign>=0?s.FaceSign:s.Fringe;
                if(pass>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,pass);
            }
            foreach(var d in items)if(!d.SkipOutline && d.Source.Outline>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.Outline);
        }
        private void ExcludeCharacterCasters(bool hide){
            if(hide){
                hiddenCasters.Clear();
                foreach(var e in entries.Values)if(e.R!=null && !e.State.IsPortrait && !e.R.forceRenderingOff){
                    var caster=e.Slot==1 && e.State.IsLocal ? DestroyerAppearance.WorldLegCaster(e.R) : e.R;
                    if(caster!=e.R && !caster.forceRenderingOff){
                        hiddenCasters.Add(caster);
                        caster.forceRenderingOff=true;
                    }
                    hiddenCasters.Add(e.R);
                    e.R.forceRenderingOff=true;
                }
            }else{
                foreach(var r in hiddenCasters)if(r!=null)r.forceRenderingOff=false;hiddenCasters.Clear();
            }
        }
        private void RecordNativeCasters(CommandBuffer cb,Vector3 lightDirection,int slot)
        {
            if(castingSubject==null || !subjectEntries.TryGetValue(castingSubject,out var list))return;
            for(int k=0;k<list.Count;k++){
                var e=list[k];
                var caster=e.Slot==1 && e.State.IsLocal ? DestroyerAppearance.WorldLegCaster(e.R) : e.R;
                if(e.R==null || !e.R.enabled || e.R.forceRenderingOff || caster==null || !caster.enabled ||
                   caster.forceRenderingOff || !caster.gameObject.activeInHierarchy || caster.shadowCastingMode==ShadowCastingMode.Off)continue;
                var cm=caster.sharedMesh;
                int cmSubs=cm!=null?cm.subMeshCount:-1;
                if(e.ConsolidatedShadowSubs!=null){
                    for(int ci=0;ci<e.ConsolidatedShadowSubs.Length;ci++){
                        int csub=e.ConsolidatedShadowSubs[ci];
                        if(cmSubs>=0 && (csub>=cmSubs || cm.GetIndexCount(csub)==0))continue;
                        var supportShadowMat=(uint)csub<(uint)e.Support.Length?e.Support[csub]:null;
                        var cmat=source.GetConsolidatedNativeCaster(supportShadowMat,slot,e.ConsolidatedShadowCullOff[ci],out int cpass);
                        if(cmat!=null && cpass>=0){
                            cmat.SetVector("_LightDirection",lightDirection);
                            cb.DrawRenderer(caster,cmat,csub,cpass);
                        }
                    }
                }
                for(int i=0;i<e.Source.Length;i++){
                    if(e.SubFoldedInShadow!=null && e.SubFoldedInShadow[i])continue;
                    if(e.SubMicroNoShadow!=null && e.SubMicroNoShadow[i])continue;
                    if(cmSubs>=0 && (i>=cmSubs || cm.GetIndexCount(i)==0))continue;
                    var s=e.Source[i];if(s==null || s.Caster<0)continue;
                    var material=source.Caster(s,slot);material.SetVector("_LightDirection",lightDirection);
                    cb.DrawRenderer(caster,material,i,s.Caster);
                }
            }
        }
        private static void RenderTransparent(CommandBuffer cb,List<DrawItem> items){
            foreach(var d in items)if(d.Source.LiquidBack>=0)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.LiquidBack);
            // The active default PC renderer has no GFCharTransBack/GFCharTransOutline feature.
            // This outfit's transparent front pass is the ordinary UniversalForward pass.
            foreach(var d in items)if(d.Source.Transparent)cb.DrawRenderer(d.E.R,d.M,d.Sub,d.Source.Front);
        }
        private readonly List<Renderer> portraitGearScratch=new List<Renderer>(32);
        private readonly List<Material> portraitMatsScratch=new List<Material>(8);
        private readonly HashSet<Transform> portraitRootsScratch=new HashSet<Transform>();
        private void RecordPortraitWornGearAlphaRestore(CommandBuffer cb,Camera cam)
        {
            portraitRootsScratch.Clear();
            bool anyDrawn=false;
            for(int vi=0;vi<visible.Count;vi++){
                var root=visible[vi].State?.OwnerRoot;
                if(root==null || !portraitRootsScratch.Add(root))continue;
                portraitGearScratch.Clear();
                root.GetComponentsInChildren(false,portraitGearScratch);
                for(int ri=0;ri<portraitGearScratch.Count;ri++){
                    var r=portraitGearScratch[ri];
                    if(r==null || !r.enabled || r.forceRenderingOff || entries.ContainsKey(r.GetInstanceID()))continue;
                    if((cam.cullingMask&(1<<r.gameObject.layer))==0)continue;
                    if (visible[vi].Rig is OriginalRig refit &&
                        (refit.HeldAppearance && r.transform.IsChildOf(refit.HeldAppearance.transform) ||
                         refit.PerformanceLayer && r.transform.IsChildOf(refit.PerformanceLayer.transform))) continue;
                    portraitMatsScratch.Clear();
                    r.GetSharedMaterials(portraitMatsScratch);
                    if(portraitMatsScratch.Count==0)continue;
                    if(!anyDrawn){
                        cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                        cb.SetViewport(cam.pixelRect);
                        cb.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
                        anyDrawn=true;
                    }
                    for(int sub=0;sub<portraitMatsScratch.Count;sub++){
                        if(portraitMatsScratch[sub]!=null)cb.DrawRenderer(r,coverage,sub,0);
                    }
                }
            }
        }
        private Frame NewFrame(Camera cam,bool world)
        {
            var f=new Frame{Cam=cam,Prism=world?cam.GetComponent<PrismEffects>():null,ScopeTonemap=world?cam.GetComponent("Tonemapping") as Behaviour:null,World=world,InitialDepth=cam.depthTextureMode,Simple=CharacterRenderPolicy.SimplifiedLighting,Compose=world?null:new Material(source.Composite),PreviewGrade=world?null:new Material(source.Host.PreviewComposite),WorldSurface=world?new WorldSurfaceComposite(source.Host):null,Post=new SourcePostFrame(source,true),
                Shadows=CharacterRenderPolicy.SimplifiedLighting?null:new SourceShadowAtlas(source.DepthCopy,triangle),
                Color=new CommandBuffer{name="Destroyer original character shading"},Present=world?null:new CommandBuffer{name="Destroyer native portrait grading"}};
            // Older shared renderers still use the unmodified composite. Resolve once
            // per world camera so mixed installations require no per-frame reflection.
            if(world && source.Lighting!=null && source.Lighting.Contour)
                f.BindContour=(Action<Shader,RenderTexture>)Delegate.CreateDelegate(
                    typeof(Action<Shader,RenderTexture>),f.WorldSurface,"BindContour",false,false);
            cam.depthTextureMode|=DepthTextureMode.Depth;
            cam.AddCommandBuffer(WorldSurfaceComposite.IntegrationEvent,f.Color);
            if(f.Present!=null)cam.AddCommandBuffer(CameraEvent.AfterImageEffects,f.Present);
            return f;
        }
        private static void ReleaseTarget(ref RenderTexture t){if(t!=null){t.Release();Object.Destroy(t);t=null;}}
        private static void EnsureTarget(ref RenderTexture target,int w,int h,int samples,RenderTextureFormat format=RenderTextureFormat.ARGBHalf)
        {
            if(target!=null && target.width==w && target.height==h && target.antiAliasing==samples && target.IsCreated())return;
            ReleaseTarget(ref target);
            target=new RenderTexture(Mathf.Max(1,w),Mathf.Max(1,h),0,format,RenderTextureReadWrite.Linear)
                {name="Destroyer linear lighting",antiAliasing=samples,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            if(!target.Create())throw new NotSupportedException("Could not allocate the camera-matched native lighting target.");
        }
        private void HideAutoPasses(Frame f,Material m)
        {
            if(m==null || f.Saved.ContainsKey(m) || source.IsConsolidatedShadowMaterial(m,out _))return;
            var sh=m.shader;
            if(sh==null)return;
            if(!supportPassMaskCache.TryGetValue(sh,out int candidateMask)){
                candidateMask=0;
                int pc=m.passCount;
                for(int p=0;p<pc;p++){
                    string pn=m.GetPassName(p);
                    string lm=sh.FindPassTagValue(p,LightModeTagId).name;
                    for(int i=0;i<AutoPasses.Length;i++){
                        string ap=AutoPasses[i];
                        if(string.Equals(pn,ap,StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(lm,ap,StringComparison.OrdinalIgnoreCase))
                        {
                            candidateMask|=1<<i;
                        }
                    }
                }
                if(candidateMask==0)candidateMask=(1<<AutoPasses.Length)-1;
                supportPassMaskCache[sh]=candidateMask;
            }
            int mask=0;
            int bits=candidateMask;
            int togCount=0;
            long togStart=RaidPerfProfiler.Begin();
            for(int i=0;bits!=0;i++,bits>>=1){
                if((bits&1)==0)continue;
                if(m.GetShaderPassEnabled(AutoPasses[i])){
                    mask|=1<<i;m.SetShaderPassEnabled(AutoPasses[i],false);togCount++;
                }
            }
            if(togCount>0)RaidPerfProfiler.AddPassToggle(togCount,togStart);
            f.Saved[m]=mask;
        }
        private static void RestorePasses(Frame f)
        {
            int togCount=0;
            long togStart=RaidPerfProfiler.Begin();
            foreach(var kv in f.Saved)if(kv.Key!=null){
                int bits=kv.Value;
                for(int i=0;bits!=0;i++,bits>>=1)if((bits&1)!=0){kv.Key.SetShaderPassEnabled(AutoPasses[i],true);togCount++;}
            }
            if(togCount>0)RaidPerfProfiler.AddPassToggle(togCount,togStart);
            f.Saved.Clear();
            foreach(var kv in f.SavedQueues)if(kv.Key!=null)kv.Key.renderQueue=kv.Value;
            f.SavedQueues.Clear();
        }
        private void After(Camera cam){
            DefaultPortraitFraming.End(cam);
            if(frames.TryGetValue(cam,out var frame)){
                if(!frame.World)PreviewResources.End(cam);
                frame.DepthReady=true;
                RestorePasses(frame);
            }
        }
        private void Idle()
        {
            CharacterOcclusionHook.Remove(this);
            EftSceneBridge.ShutdownSolarBridge();
            memory.Save();
            if(hooked){Camera.onPreCull-=Before;Camera.onPostRender-=After;hooked=false;}
            foreach(var f in frames.Values){PreviewResources.Restore(f.Cam);f.Release();}frames.Clear();
        }
        public void Dispose(){Idle();occlusion.Dispose();battleColor.Dispose();visibilityProbe.Dispose();foreach(var state in subjects.Values)state.Dispose();subjects.Clear();subjectEntries.Clear();entries.Clear();if(triangle!=null)Object.Destroy(triangle);}
    }
}
