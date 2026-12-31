using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    internal sealed class NativeLibrary : IDisposable
    {
        internal static int SelfColorMaxEdge = 2048;
        internal static int EscortColorMaxEdge = 1024;
        internal static int EnemyColorMaxEdge = 1024;
        internal static bool CapPlayableColorTo1024 = false;

        internal struct ColorViewKey : IEquatable<ColorViewKey>
        {
            internal Texture Src;
            internal int Width;
            internal int Height;
            internal int FirstMip;
            internal bool EyeSampler;
            internal GraphicsFormat Format;
            public bool Equals(ColorViewKey other) { return Gfl2Ref.Same(Src, other.Src) && Width == other.Width && Height == other.Height && FirstMip == other.FirstMip && EyeSampler == other.EyeSampler && Format == other.Format; }
            public override bool Equals(object obj) { return obj is ColorViewKey k && Equals(k); }
            public override int GetHashCode() { unchecked { int h = !ReferenceEquals(Src, null) ? Src.GetHashCode() : 0; h = (h * 397) ^ Width; h = (h * 397) ^ Height; h = (h * 397) ^ FirstMip; h = (h * 397) ^ (EyeSampler ? 1 : 0); return (h * 397) ^ (int)Format; } }
        }
        internal sealed class PackScope
        {
            internal AssetBundle Source,Battle;
            internal Material[] Adapters;
            internal readonly List<Material> ExtraAdapters=new List<Material>();
            internal Material ConsolidatedShadowSupportBack, ConsolidatedShadowSupportOff;
            internal Material ConsolidatedNativeCasterBaseBack, ConsolidatedNativeCasterBaseOff;
            internal readonly Material[] ConsolidatedNativeCasterBack=new Material[5];
            internal readonly Material[] ConsolidatedNativeCasterOff=new Material[5];
            internal int ConsolidatedNativeCasterPassBack=-1, ConsolidatedNativeCasterPassOff=-1;
            internal SharedBattleBindings BattleBindings;
            internal bool IsEnemyPack;
            internal int ColorMaxEdge;
            internal bool UnverifiedLighting;
            internal readonly HashSet<Object> Objects=new HashSet<Object>();
            internal readonly HashSet<ColorViewKey> ColorKeys=new HashSet<ColorViewKey>();
        }
        [Serializable]
        internal sealed class SharedBattleBindings
        {
            public Dictionary<string,string> battleRamps;
            public Dictionary<string,string> battleFields;
        }
        internal sealed class Surface
        {
            internal PackScope Scope;
            internal List<DelayedColor501> Deferred501;
            internal Material Material;
            internal Material World,Battle,BattleScreen;
            internal Material Receiver,PrepassGBuffer,PrepassDepth,TransDepth;
            internal Material TaggedReceiver;
            internal Material CasterMaterial;internal readonly Material[] PerLightCaster=new Material[5];
            internal int Caster;
            internal bool ReceivesScreenShadow, NeedsSurfaceDepth, IsEye;
            internal int Base,Outline,HairShadow,FaceShadow,Fringe,Back,Front,LiquidBack,TransOutline,Under,UnderOutline,HairBattle,FaceSign;
            internal bool Transparent;
            internal int LiquidAnchor=-1;
            internal Vector3 LiquidLocal;
            internal float LiquidFill;
            internal bool Glint;
            internal bool IsStrandHair,UsesHairLight,UsesStocking,UsesBodySkin,UsesFaceSkin;
            // P3-1 / P3-2 metadata
            internal bool NoShadowCaster;
            internal bool IsAlphaTest;
            internal bool CullOff;
            internal bool IsPhysicalAccessory;
            internal bool MergeExempt;
            internal string MergeSignature;
        }
        // Read when the camera's draw cache is built. Rebuild it after changing this for A/B tests.
        internal static bool UseAuthoredRaidRamps = true;

        private static bool IsRaidRamp(Texture texture, string expectedName)
        {
            return texture != null && texture.name == expectedName &&
                texture.dimension == TextureDimension.Tex2D && texture.width == 256 && texture.height == 16 &&
                texture.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat && texture.mipmapCount == 1 &&
                texture.filterMode == FilterMode.Bilinear &&
                texture.wrapModeU == TextureWrapMode.Clamp && texture.wrapModeV == TextureWrapMode.Clamp;
        }

        internal static Material CreateDrawMaterial(Surface s, bool battle, bool world, bool rawSun, bool shaping)
        {
            if (s == null) return null;
            bool screen = world && !rawSun;
            var variant = battle ? (screen ? s.BattleScreen : s.Battle) : (screen ? s.World : s.Material);
            var draw = new Material(variant);

            // Live equipment previews also use the battle shader. Change only the raid camera copy.
            if (!shaping || !UseAuthoredRaidRamps || !world || !battle || !s.ReceivesScreenShadow ||
                s.IsEye || s.IsStrandHair || s.UsesHairLight || s.Material == null ||
                !s.Material.HasProperty("_RampMap") || !draw.HasProperty("_RampMap"))
                return draw;

            // The baker changes only main-light RGB (rows 0..3) in this palette family.
            // Keep the battle face field, shader variant, shadows and all other bindings.
            const string name = "RampMap_Linear_RGBAHalf";
            var original = s.Material.GetTexture("_RampMap");
            if (IsRaidRamp(original, name) &&
                IsRaidRamp(draw.GetTexture("_RampMap"), name + " (battle diffuse bands)"))
                draw.SetTexture("_RampMap", original);
            return draw;
        }
        internal readonly Dictionary<Material,Surface> Surfaces=new Dictionary<Material,Surface>();
        private readonly Dictionary<int,Surface> surfacesById=new Dictionary<int,Surface>();
        internal bool TryGetSurface(Material m, out Surface surf)
        {
            if (m == null) { surf = null; return false; }
            if(!Surfaces.TryGetValue(m,out surf) && !surfacesById.TryGetValue(m.GetInstanceID(),out surf))return false;
            if(surf?.Deferred501!=null)Prepare501(surf);
            return true;
        }
        private readonly Dictionary<ColorViewKey,Texture> srgbViews=new Dictionary<ColorViewKey,Texture>();
        private readonly Dictionary<ColorViewKey,int> srgbRefs=new Dictionary<ColorViewKey,int>();
        private readonly HashSet<Material> noShadowFoldedClones=new HashSet<Material>();
        private readonly HashSet<Material> noShadowMicroClones=new HashSet<Material>();
        private readonly HashSet<Material> consolidatedShadowBackSet=new HashSet<Material>();
        private readonly HashSet<Material> consolidatedShadowOffSet=new HashSet<Material>();
        private readonly Dictionary<Material,Material> foldedCloneBySource=new Dictionary<Material,Material>();
        private readonly Dictionary<Material,Material> microCloneBySource=new Dictionary<Material,Material>();
        private Material consolidatedPrepassDepthBack, consolidatedPrepassDepthOff;
        private static readonly ShaderTagId LightModeTagId=new ShaderTagId("LightMode");
        private static readonly string[] SupportNonShadowPasses={"DEFERRED","FORWARD_DELTA","Meta","ForwardBase","ForwardAdd","FORWARDBASE","FORWARDADD","Always","FORWARD","FORWARD_ADD","OUTLINE","FRONT","BACK","FRONT_ADD","BACK_ADD"};
        private bool supportsR11G11B10;
        private readonly bool r11IsFmtSupported;
        private readonly bool r11LegacySupported;
        private int r11RejNoSup, r11RejSlot, r11RejLeaf, r11RejQueue, r11RejAt, r11RejSt, r11RejTr, r11RejEm, r11RejBt, r11RejName, r11RejNull;
        private readonly List<string> r11Samples = new List<string>(8);
        private readonly List<Object> owned=new List<Object>();
        private AssetBundle bundle,battle,coverageAssets,enemyShaders,charShaders,sharedBattleMaps;
        private string commonRoot;
        private bool enemyShadersChecked,charShadersChecked,sharedBattleMapsChecked;
        private PackScope scope;

        private sealed class EnemyNativeManifest
        {
            public int version;
            public Dictionary<string,EnemyNativeMaterial> materials;
        }
        private sealed class EnemyNativeMaterial
        {
            public string name;
            public string shaderLeaf;
            public int renderQueue=-1;
            public bool physicalAccessory;
            public string liquidAnchor;
            public string[] keywords;
            public string[] disabledPasses;
            public string[] sourceTextures;
            public string[] colorTextures;
            public Dictionary<string,float[]> texTransforms;
            public Dictionary<string,float> floats;
            public Dictionary<string,int> ints;
            public Dictionary<string,float[]> colors;
        }
        private static NativeLibrary shared;
        private readonly Dictionary<Material,PackScope> scopes=new Dictionary<Material,PackScope>();
        private AssetBundle receivers;
        private Shader receiverShader,prepassGBufferShader,prepassDepthShader;
        internal Cubemap StudioCube;
        internal Shader Composite,Prepare,DepthCopy;
        internal Tarkov.CharacterRendering.SharedRenderShaders Host {get;private set;}
        internal SourceEnvironments Environments {get;private set;}
        private readonly Dictionary<string,RenderTexture> lookups=new Dictionary<string,RenderTexture>();
        private readonly Dictionary<string,RenderTexture> sceneLookups=new Dictionary<string,RenderTexture>();
        internal RenderTexture Lut {get{return Lookup(Environments.Preview);}}
        private Texture2D neutralCurve,identityCurve;
        internal Vector3 Direction;
        internal Color MainColor;
        internal float Reflection;
        internal SphericalHarmonicsL2[] StudioSH;
        internal float Saturation,Contrast;
        private float[] film;
        private Material decodeColor;
        internal Shader ColorTransfer {get{return decodeColor.shader;}}
        internal NativeLayer Layer {get;private set;}
        internal BattleLighting Lighting {get;private set;}

        internal static NativeLibrary Acquire(string common,string directory,Material[] adapters,bool isEnemyPack=false,int colorMaxEdge=0){
            if(shared==null)shared=new NativeLibrary(common);
            shared.AttachPack(directory,adapters,isEnemyPack,colorMaxEdge);return shared;
        }
        internal static void ReleaseSharedCamera(Camera camera){shared?.Layer?.ReleaseCamera(camera);}
        internal static void ShutdownShared(){if(shared!=null){shared.Dispose();shared=null;}}
        internal static string FormatColorViewLedger()
        {
            var inst = shared;
            if (inst == null || inst.srgbViews == null) return "ColorViews=0";
            int total = 0, rgba16 = 0, r11 = 0, hi2048 = 0, lo1024 = 0, dupSrc = 0;
            long totalBytes = 0, rgba16Bytes = 0, r11Bytes = 0, hiBytes = 0;
            var seenSrc = new HashSet<int>();
            foreach (var kv in inst.srgbViews)
            {
                var k = kv.Key;
                total++;
                int bpp = k.Format == GraphicsFormat.R16G16B16A16_SFloat ? 8
                        : k.Format == GraphicsFormat.B10G11R11_UFloatPack32 ? 4 : 4;
                var rt = kv.Value?.TryCast<RenderTexture>();
                bool hasMips = rt != null && Gfl2Bool.RenderTextureUseMipMap(rt) && rt.mipmapCount > 1;
                long baseBytes = (long)k.Width * k.Height * bpp;
                long bytes = hasMips ? (baseBytes * 4L) / 3L : baseBytes;
                totalBytes += bytes;
                if (k.Format == GraphicsFormat.R16G16B16A16_SFloat) { rgba16++; rgba16Bytes += bytes; }
                else if (k.Format == GraphicsFormat.B10G11R11_UFloatPack32) { r11++; r11Bytes += bytes; }
                if (k.Width > 1024 || k.Height > 1024) { hi2048++; hiBytes += bytes; }
                else lo1024++;
                if (k.Src != null && !seenSrc.Add(k.Src.GetInstanceID())) dupSrc++;
            }
            const double mib = 1048576.0;
            return string.Format("ColorViews={0}({1:F1}MiB) f16={2}({3:F1}MiB) r11={4}({5:F1}MiB) >1k={6}({7:F1}MiB) <=1k={8} dupSrc={9}",
                total, totalBytes / mib, rgba16, rgba16Bytes / mib, r11, r11Bytes / mib, hi2048, hiBytes / mib, lo1024, dupSrc);
        }
        private void AttachPack(string directory,Material[] adapters,bool isEnemyPack,int colorMaxEdge=0,bool[] used501=null){
            if (adapters == null) throw new ArgumentNullException(nameof(adapters));
            if (adapters.Length == 0) return;
            var group=new PackScope{Adapters=adapters,IsEnemyPack=isEnemyPack,ColorMaxEdge=colorMaxEdge};scope=group;
            try{
                string origBundle=Path.Combine(directory,"original-d3d11.bundle");
                if(File.Exists(origBundle)){
                    group.UnverifiedLighting=!string.Equals(Path.GetFullPath(directory),Path.GetFullPath(commonRoot),StringComparison.OrdinalIgnoreCase);
                    group.Source=BundleLease.Open(origBundle);
                    group.Battle=BundleLease.Open(Path.Combine(directory,"battle-surfaces.bundle"));
                    for(int i=0;i<adapters.Length;i++){
                        var adapter=adapters[i];scopes.Add(adapter,group);
                        building501=(used501!=null&&!used501[i])?new List<DelayedColor501>(2):null;
                        BindSurface(adapter);
                        building501=null;
                    }
                }else{
                    string charJson=Path.Combine(directory,"character-native.json");
                    bool isCharManifest=File.Exists(charJson);
                    string manifestPath=isCharManifest?charJson:Path.Combine(directory,"enemy-native.json");
                    if(!File.Exists(manifestPath))throw new FileNotFoundException("Missing native surface manifest",manifestPath);
                    if(isCharManifest)EnsureCharacterShaders();
                    else EnsureEnemyShaders();
                    var manifest=Newtonsoft.Json.JsonConvert.ReadNativeManifest501<EnemyNativeManifest>(manifestPath);
                    var byName=new Dictionary<string,EnemyNativeMaterial>(StringComparer.OrdinalIgnoreCase);
                    if(manifest?.materials!=null)foreach(var kv in manifest.materials)if(kv.Value!=null)byName[kv.Key]=kv.Value;
                    string sharedBindPath=Path.Combine(directory,"shared-tex-bindings.json");
                    if(File.Exists(sharedBindPath)){
                        group.BattleBindings=Newtonsoft.Json.JsonConvert.DeserializeObject<SharedBattleBindings>(File.ReadAllText(sharedBindPath));
                        if((group.BattleBindings?.battleRamps!=null && group.BattleBindings.battleRamps.Count>0) ||
                           (group.BattleBindings?.battleFields!=null && group.BattleBindings.battleFields.Count>0))
                            EnsureSharedBattleMaps();
                    }
                    string mapsBundle=Path.Combine(directory,"battle-maps.bundle");
                    if(File.Exists(mapsBundle))group.Battle=BundleLease.OpenOutfit(mapsBundle);
                    else{
                        string legacyBattle=Path.Combine(directory,"battle-surfaces.bundle");
                        if(File.Exists(legacyBattle))group.Battle=BundleLease.Open(legacyBattle);
                    }
                    for(int i=0;i<adapters.Length;i++){
                        var adapter=adapters[i];scopes.Add(adapter,group);
                        building501=(used501!=null&&!used501[i])?new List<DelayedColor501>(2):null;
                        BindEnemySurface(adapter,byName,isCharManifest);
                        building501=null;
                    }
                }
            }catch{ReleasePack(group);throw;}finally{building501=null;scope=null;}
        }
        private void EnsureSharedBattleMaps(){
            if(sharedBattleMapsChecked)return;
            sharedBattleMapsChecked=true;
            try{
                string p=Path.Combine(commonRoot,"shared-battle-maps.bundle");
                if(File.Exists(p))sharedBattleMaps=BundleLease.Open(p);
            }catch(Exception e){
                Plugin.Log.LogWarning("Shared battle-maps bundle fallback: "+e.Message);
            }
        }
        private void EnsureCharacterShaders(){
            if(charShadersChecked)return;
            charShadersChecked=true;
            try{
                string sharedPath=Path.Combine(commonRoot,"shared-character-shaders.bundle");
                if(File.Exists(sharedPath)){
                    charShaders=BundleLease.Open(sharedPath);
                    Plugin.Log.LogInfo("Loaded unified shared character D3D11 + battlefield shader bundle.");
                }
            }catch(Exception e){
                Plugin.Log.LogWarning("Shared character shader bundle fallback: "+e.Message);
            }
        }
        private void EnsureEnemyShaders(){
            if(enemyShadersChecked)return;
            enemyShadersChecked=true;
            try{
                string pluginRoot=Path.GetDirectoryName(commonRoot);
                string sharedPath=Path.Combine(pluginRoot,"Enemies","shared-enemy-shaders.bundle");
                if(File.Exists(sharedPath)){
                    enemyShaders=BundleLease.Open(sharedPath);
                    Plugin.Log.LogInfo("Loaded shared enemy D3D11 + battlefield shader bundle.");
                }
            }catch(Exception e){
                Plugin.Log.LogWarning("Shared enemy shader bundle fallback to common shaders: "+e.Message);
            }
        }
        private Shader SharedOrigShader(string stem,bool preferChar){
            AssetBundle pri=preferChar?charShaders:enemyShaders;
            AssetBundle sec=preferChar?enemyShaders:charShaders;
            Shader sh=pri!=null?pri.LoadAsset<Shader>("assets/destroyer/original/shaders/"+stem+".shader"):null;
            if(sh==null && sec!=null)sh=sec.LoadAsset<Shader>("assets/destroyer/original/shaders/"+stem+".shader");
            if(sh==null)sh=bundle!=null?bundle.LoadAsset<Shader>("assets/destroyer/original/shaders/"+stem+".shader"):null;
            if(sh==null||!sh.isSupported)throw new InvalidDataException("Unsupported shared native shader "+stem);
            return sh;
        }
        private Shader SharedWorldShader(string stem,bool preferChar){
            AssetBundle pri=preferChar?charShaders:enemyShaders;
            AssetBundle sec=preferChar?enemyShaders:charShaders;
            Shader sh=pri!=null?pri.LoadAsset<Shader>("assets/destroyer/original/world-"+stem+".shader"):null;
            if(sh==null && sec!=null)sh=sec.LoadAsset<Shader>("assets/destroyer/original/world-"+stem+".shader");
            if(sh==null)sh=bundle!=null?bundle.LoadAsset<Shader>("assets/destroyer/original/world-"+stem+".shader"):null;
            if(sh==null||!sh.isSupported)throw new InvalidDataException("Unsupported shared world shader "+stem);
            return sh;
        }
        private Shader SharedBattleShader(string leaf,bool preferChar){
            AssetBundle pri=preferChar?charShaders:enemyShaders;
            AssetBundle sec=preferChar?enemyShaders:charShaders;
            Shader sh=pri!=null?pri.LoadAsset<Shader>("assets/destroyer/battle/"+leaf+".shader"):null;
            if(sh==null && sec!=null)sh=sec.LoadAsset<Shader>("assets/destroyer/battle/"+leaf+".shader");
            if(sh==null)sh=battle!=null?battle.LoadAsset<Shader>("assets/destroyer/battle/"+leaf+".shader"):null;
            if(sh==null||!sh.isSupported)throw new InvalidDataException("Unsupported shared battle shader "+leaf);
            return sh;
        }
        internal void DetachPack(Material[] adapters){
            if(adapters==null)return;
            foreach(var adapter in adapters)
                if(!ReferenceEquals(adapter,null) && scopes.TryGetValue(adapter,out var group)){
                    ReleasePack(group);
                    return;
                }
        }
        // A failed attach can own bundles before the first adapter is registered.
        // Only undo registrations belonging to this attempt.
        private void ReleasePack(PackScope group){
            foreach(var adapter in group.Adapters){
                if(ReferenceEquals(adapter,null) || !scopes.TryGetValue(adapter,out var owner) || owner!=group)continue;
                Surfaces.Remove(adapter);if(adapter!=null)surfacesById.Remove(adapter.GetInstanceID());scopes.Remove(adapter);
                foldedCloneBySource.Remove(adapter);microCloneBySource.Remove(adapter);
            }
            for(int i=0;i<group.ExtraAdapters.Count;i++){
                var extra=group.ExtraAdapters[i];
                if(extra==null)continue;
                Surfaces.Remove(extra);surfacesById.Remove(extra.GetInstanceID());scopes.Remove(extra);
                noShadowFoldedClones.Remove(extra);noShadowMicroClones.Remove(extra);
            }
            group.ExtraAdapters.Clear();
            if(group.ConsolidatedShadowSupportBack!=null){
                consolidatedShadowBackSet.Remove(group.ConsolidatedShadowSupportBack);
                scopes.Remove(group.ConsolidatedShadowSupportBack);
                group.ConsolidatedShadowSupportBack=null;
            }
            if(group.ConsolidatedShadowSupportOff!=null){
                consolidatedShadowOffSet.Remove(group.ConsolidatedShadowSupportOff);
                scopes.Remove(group.ConsolidatedShadowSupportOff);
                group.ConsolidatedShadowSupportOff=null;
            }
            group.ConsolidatedNativeCasterBaseBack=group.ConsolidatedNativeCasterBaseOff=null;
            Array.Clear(group.ConsolidatedNativeCasterBack,0,group.ConsolidatedNativeCasterBack.Length);
            Array.Clear(group.ConsolidatedNativeCasterOff,0,group.ConsolidatedNativeCasterOff.Length);
            group.ConsolidatedNativeCasterPassBack=group.ConsolidatedNativeCasterPassOff=-1;
            foreach(var key in group.ColorKeys){
                if(srgbRefs.TryGetValue(key,out int rc)){
                    if(rc<=1){
                        srgbRefs.Remove(key);
                        if(srgbViews.TryGetValue(key,out var view)){
                            srgbViews.Remove(key);owned.Remove(view);
                            var rt=view?.TryCast<RenderTexture>();if(rt!=null)rt.Release();
                            if(view!=null)Object.Destroy(view);
                        }else DropPending501(key);
                    }else srgbRefs[key]=rc-1;
                }
            }
            group.ColorKeys.Clear();
            foreach(var obj in group.Objects){owned.Remove(obj);var rt=obj?.TryCast<RenderTexture>();if(rt!=null)rt.Release();if(obj!=null)Object.Destroy(obj);}
            group.Objects.Clear();BundleLease.Close(group.Source);BundleLease.Close(group.Battle);
        }
        // Unity's Windows D3D shader target covers both APIs. "original-d3d11"
        // names the source bundle, not a requirement for a D3D11 device.
        internal static bool SupportsColorDevice(GraphicsDeviceType device)
        {
            if (device == GraphicsDeviceType.Direct3D12) return true;
            return device == GraphicsDeviceType.Direct3D11;
        }

        private NativeLibrary(string directory)
        {
            commonRoot=directory;
            try
            {
                var device = SystemInfo.graphicsDeviceType;
                if (!SupportsColorDevice(device))
                    throw new NotSupportedException("Unsupported GF2 colour device: " + device);
                if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                    throw new NotSupportedException("GF2 HDR colour requires ARGBHalf on " + device);
                r11IsFmtSupported = SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, FormatUsage.Render) &&
                                    SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, FormatUsage.Sample);
                r11LegacySupported = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float);
                supportsR11G11B10 = r11IsFmtSupported;
                if (!supportsR11G11B10 && r11LegacySupported)
                {
                    // Probe real hardware creation once in case IsFormatSupported reports conservative false on D3D11.
                    var probeDesc = new RenderTextureDescriptor(4, 4, GraphicsFormat.B10G11R11_UFloatPack32, 0)
                        { useMipMap = true, autoGenerateMips = false, mipCount = 2, msaaSamples = 1 };
                    var probe = new RenderTexture(probeDesc);
                    try { supportsR11G11B10 = probe.Create() && probe.mipmapCount == 2; }
                    catch { supportsR11G11B10 = false; }
                    finally { if (probe != null) { probe.Release(); Object.Destroy(probe); } }
                }
                ReadStudio(Path.Combine(directory,"select-player.light"));
                receivers=BundleLease.Open(Path.Combine(directory,"eft-receiver.bundle"));
                if(receivers==null)throw new InvalidDataException("Missing EFT receiver passes");
                receiverShader=receivers.LoadAsset<Shader>("assets/character-render/receiver/surface-receiver.shader");
                prepassGBufferShader=receivers.LoadAsset<Shader>("assets/character-render/receiver/prepass-gbuffer.shader");
                prepassDepthShader=receivers.LoadAsset<Shader>("assets/character-render/receiver/prepass-depth.shader");
                if(receiverShader==null||!receiverShader.isSupported||prepassGBufferShader==null||!prepassGBufferShader.isSupported||prepassDepthShader==null||!prepassDepthShader.isSupported)
                    throw new InvalidDataException("Clean-room EFT G-buffer/receiver shaders are unsupported.");
                bundle=BundleLease.Open(Path.Combine(directory,"original-d3d11.bundle"));
                if(bundle==null)throw new InvalidDataException("Source shader bundle could not be loaded.");
                battle=BundleLease.Open(Path.Combine(directory,"battle-surfaces.bundle"));
                if(battle==null)throw new InvalidDataException("Battlefield lighting shaders could not be loaded.");
                StudioCube=bundle.LoadAsset<Cubemap>("assets/destroyer/original/selectplayer.cubemap");
                Composite=ShaderAsset("composite");
                Prepare=ShaderAsset("prepare");
                Host=new Tarkov.CharacterRendering.SharedRenderShaders(Path.Combine(Path.GetDirectoryName(directory),"character-render-shared.bundle"));
                DepthCopy=ShaderAsset("depth");
                decodeColor=Own(new Material(ShaderAsset("linearcolor")));
                if(StudioCube==null)throw new InvalidDataException("Missing authored studio reflection probe.");
                Environments=new SourceEnvironments(directory);
                foreach(var grade in Environments.Grades)if(grade!=Environments.Preview)Lookup(grade);
                coverageAssets=BundleLease.Open(Path.Combine(directory,"destroyer-29186-head.bundle"));
                var coverage=Own(new Material(coverageAssets.LoadAsset<Shader>("assets/destroyer/portraitcoverage.shader")));
                Lighting=BattleLighting.Open(directory);
                Layer=new NativeLayer(this,coverage);
                Plugin.Log.LogInfo("Original GF2 colour layer ready on "+device+", studio probe "+StudioCube.width+"px / "+StudioCube.mipmapCount+" mips, original 32-step UnrealFilmic LUT, R11G11B10="+supportsR11G11B10+" (isFmt="+r11IsFmtSupported+", legacy="+r11LegacySupported+").");
            }
            catch {Dispose();throw;}
        }

        internal Material Caster(Surface s,int slot)
        {
            if(s.PerLightCaster[slot]==null){scope=s.Scope;try{s.PerLightCaster[slot]=slot==0?s.CasterMaterial:Own(new Material(s.CasterMaterial));}finally{scope=null;}}
            return s.PerLightCaster[slot];
        }
        private Shader ShaderAsset(string stem)
        {
            var shader=(scope==null?bundle:scope.Source).LoadAsset<Shader>("assets/destroyer/original/"+stem+".shader");
            if(shader==null||!shader.isSupported)throw new InvalidDataException("Unsupported native render stage "+stem);
            return shader;
        }
        private void ReadStudio(string file)
        {
            using(var f=File.OpenRead(file))using(var r=new BinaryReader(f))
            {
                if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DSTLGT01")throw new InvalidDataException("Unknown studio profile");
                Direction=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()).normalized;
                MainColor=new Color(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),1)*r.ReadSingle();
                Reflection=r.ReadSingle();Saturation=r.ReadSingle();Contrast=r.ReadSingle();
                film=new float[5];for(int i=0;i<5;i++)film[i]=r.ReadSingle();
                StudioSH=new SphericalHarmonicsL2[4];
                for(int i=0;i<4;i++)for(int band=0;band<3;band++)for(int j=0;j<9;j++)StudioSH[i][band,j]=r.ReadSingle();
                if(f.Position!=f.Length)throw new InvalidDataException("Trailing studio profile data");
            }
        }
        private T Own<T>(T obj) where T:Object {owned.Add(obj);if(scope!=null)scope.Objects.Add(obj);return obj;}
        private T OwnShared<T>(T obj) where T:Object {owned.Add(obj);return obj;}

        private static bool IsFacialMaterialName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            // Classify the source material role, not tokens inside an actor or prop name.
            // Both the original and runtime bundles use these terminal role names.
            return name.EndsWith("_faceuber", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("_eyelashuber", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("_eyenew", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("_eyenewadd", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("_eyenewmul", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMicroNoShadowMaterial(string name, string leaf, Surface surface, Material m)
        {
            if (surface == null) return false;
            if (surface.IsEye || surface.Glint || surface.Transparent || surface.LiquidBack >= 0)
                return true;
            if (string.Equals(leaf, "eye", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "eyeblend_add", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "eyeblend_multiply", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "ubertrans", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "wobble_liquid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "uv_effect_uvall_fast_2", StringComparison.OrdinalIgnoreCase))
                return true;
            if (m != null && m.renderQueue >= 2500)
                return true;
            if (!string.IsNullOrEmpty(name))
            {
                if (name.IndexOf("_eyelash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("eyelash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_eyebrow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_eyenew", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_teeth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_tongue", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_cornea", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_tear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_glint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("_lens", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        internal static void DisableShadowCasterPass(Material m)
        {
            if (m == null || m.shader == null) return;
            m.SetShaderPassEnabled("ShadowCaster", false);
            var sh = m.shader;
            int pc = m.passCount;
            for (int p = 0; p < pc; p++)
            {
                string pn = m.GetPassName(p);
                string lm = sh.FindPassTagValue(p, LightModeTagId).name;
                if (string.Equals(pn, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lm, "ShadowCaster", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(pn)) m.SetShaderPassEnabled(pn, false);
                    if (!string.IsNullOrEmpty(lm)) m.SetShaderPassEnabled(lm, false);
                }
            }
        }

        private static void EnableOnlyShadowCasterPass(Material m)
        {
            if (m == null || m.shader == null) return;
            var sh = m.shader;
            int pc = m.passCount;
            for (int p = 0; p < pc; p++)
            {
                string pn = m.GetPassName(p);
                string lm = sh.FindPassTagValue(p, LightModeTagId).name;
                bool isShadow = string.Equals(pn, "ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(lm, "ShadowCaster", StringComparison.OrdinalIgnoreCase);
                if (!isShadow)
                {
                    if (!string.IsNullOrEmpty(pn)) m.SetShaderPassEnabled(pn, false);
                    if (!string.IsNullOrEmpty(lm)) m.SetShaderPassEnabled(lm, false);
                }
                else
                {
                    if (!string.IsNullOrEmpty(pn)) m.SetShaderPassEnabled(pn, true);
                    if (!string.IsNullOrEmpty(lm)) m.SetShaderPassEnabled(lm, true);
                }
            }
            for (int i = 0; i < SupportNonShadowPasses.Length; i++)
                m.SetShaderPassEnabled(SupportNonShadowPasses[i], false);
            // Consolidated ShadowProxy duplicates folded opaque submeshes strictly for shadow casting.
            // Disabling MotionVectors prevents Unity from rasterizing duplicate shadow-proxy triangles
            // into _CameraMotionVectorsTexture.
            m.SetShaderPassEnabled("MotionVectors", false);
            m.SetShaderPassEnabled("ShadowCaster", true);
            m.SetOverrideTag("RenderType", "ShadowProxy");
        }

        private void EnsureConsolidatedShadowMaterials(Material companionTemplate, Material nativeUberTemplate, int nativeCasterPass, bool cullOff)
        {
            var group = scope;
            if (group == null) return;
            if (cullOff)
            {
                if (group.ConsolidatedShadowSupportOff == null && companionTemplate != null)
                {
                    var sm = Own(new Material(companionTemplate) { name = "Destroyer Consolidated ShadowProxy (Off)" });
                    sm.DisableKeyword("_ALPHATEST_ON");
                    if (sm.HasProperty("_UseAlphaTest")) sm.SetFloat("_UseAlphaTest", 0f);
                    if (sm.HasProperty("_Cull")) sm.SetFloat("_Cull", 0f);
                    if (sm.HasProperty("_BaseMap")) sm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    if (sm.HasProperty("_MainTex")) sm.SetTexture("_MainTex", Texture2D.whiteTexture);
                    sm.renderQueue = 2000;
                    EnableOnlyShadowCasterPass(sm);
                    group.ConsolidatedShadowSupportOff = sm;
                    consolidatedShadowOffSet.Add(sm);
                    scopes[sm] = group;
                }
                if (group.ConsolidatedNativeCasterBaseOff == null && nativeUberTemplate != null && nativeCasterPass >= 0)
                {
                    var nm = Own(new Material(nativeUberTemplate) { name = "Destroyer Consolidated NativeCaster (Off)" });
                    nm.DisableKeyword("_ALPHATEST_ON");
                    if (nm.HasProperty("_UseAlphaTest")) nm.SetFloat("_UseAlphaTest", 0f);
                    if (nm.HasProperty("_Cull")) nm.SetFloat("_Cull", 0f);
                    if (nm.HasProperty("_BaseMap")) nm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    if (nm.HasProperty("_MainTex")) nm.SetTexture("_MainTex", Texture2D.whiteTexture);
                    group.ConsolidatedNativeCasterBaseOff = nm;
                    group.ConsolidatedNativeCasterPassOff = nativeCasterPass;
                }
                if (consolidatedPrepassDepthOff == null && prepassDepthShader != null)
                {
                    var dm = OwnShared(new Material(prepassDepthShader) { name = "Destroyer Consolidated PrepassDepth (Off)" });
                    dm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    dm.SetFloat("_Cull", 0f);
                    dm.SetVector("_DstRecCfg", new Vector4(-1f, 0f, 0f, 0f));
                    consolidatedPrepassDepthOff = dm;
                }
            }
            else
            {
                if (group.ConsolidatedShadowSupportBack == null && companionTemplate != null)
                {
                    var sm = Own(new Material(companionTemplate) { name = "Destroyer Consolidated ShadowProxy (Back)" });
                    sm.DisableKeyword("_ALPHATEST_ON");
                    if (sm.HasProperty("_UseAlphaTest")) sm.SetFloat("_UseAlphaTest", 0f);
                    if (sm.HasProperty("_Cull")) sm.SetFloat("_Cull", 2f);
                    if (sm.HasProperty("_BaseMap")) sm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    if (sm.HasProperty("_MainTex")) sm.SetTexture("_MainTex", Texture2D.whiteTexture);
                    sm.renderQueue = 2000;
                    EnableOnlyShadowCasterPass(sm);
                    group.ConsolidatedShadowSupportBack = sm;
                    consolidatedShadowBackSet.Add(sm);
                    scopes[sm] = group;
                }
                if (group.ConsolidatedNativeCasterBaseBack == null && nativeUberTemplate != null && nativeCasterPass >= 0)
                {
                    var nm = Own(new Material(nativeUberTemplate) { name = "Destroyer Consolidated NativeCaster (Back)" });
                    nm.DisableKeyword("_ALPHATEST_ON");
                    if (nm.HasProperty("_UseAlphaTest")) nm.SetFloat("_UseAlphaTest", 0f);
                    if (nm.HasProperty("_Cull")) nm.SetFloat("_Cull", 2f);
                    if (nm.HasProperty("_BaseMap")) nm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    if (nm.HasProperty("_MainTex")) nm.SetTexture("_MainTex", Texture2D.whiteTexture);
                    group.ConsolidatedNativeCasterBaseBack = nm;
                    group.ConsolidatedNativeCasterPassBack = nativeCasterPass;
                }
                if (consolidatedPrepassDepthBack == null && prepassDepthShader != null)
                {
                    var dm = OwnShared(new Material(prepassDepthShader) { name = "Destroyer Consolidated PrepassDepth (Back)" });
                    dm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                    dm.SetFloat("_Cull", 2f);
                    dm.SetVector("_DstRecCfg", new Vector4(-1f, 0f, 0f, 0f));
                    consolidatedPrepassDepthBack = dm;
                }
            }
        }

        internal Material GetConsolidatedShadowSupport(Material anyPackAdapter, bool cullOff)
        {
            if (anyPackAdapter == null || !scopes.TryGetValue(anyPackAdapter, out var group) || group == null)
                return null;
            return cullOff ? group.ConsolidatedShadowSupportOff : group.ConsolidatedShadowSupportBack;
        }

        internal Material GetConsolidatedPrepassDepth(bool cullOff)
        {
            return cullOff ? consolidatedPrepassDepthOff : consolidatedPrepassDepthBack;
        }

        internal Material GetConsolidatedNativeCaster(Material supportShadowMat, int lightSlot, bool cullOff, out int passIndex)
        {
            passIndex = -1;
            if (supportShadowMat == null || !scopes.TryGetValue(supportShadowMat, out var group) || group == null)
                return null;
            var arr = cullOff ? group.ConsolidatedNativeCasterOff : group.ConsolidatedNativeCasterBack;
            var baseMat = cullOff ? group.ConsolidatedNativeCasterBaseOff : group.ConsolidatedNativeCasterBaseBack;
            passIndex = cullOff ? group.ConsolidatedNativeCasterPassOff : group.ConsolidatedNativeCasterPassBack;
            if (baseMat == null || passIndex < 0 || (uint)lightSlot >= (uint)arr.Length) return null;
            if (arr[lightSlot] == null)
            {
                scope = group;
                try { arr[lightSlot] = lightSlot == 0 ? baseMat : Own(new Material(baseMat)); }
                finally { scope = null; }
            }
            return arr[lightSlot];
        }

        internal bool IsConsolidatedShadowMaterial(Material m, out bool cullOff)
        {
            if (m != null)
            {
                if (consolidatedShadowBackSet.Contains(m)) { cullOff = false; return true; }
                if (consolidatedShadowOffSet.Contains(m)) { cullOff = true; return true; }
            }
            cullOff = false;
            return false;
        }

        internal bool IsNoShadowFoldedClone(Material m)
        {
            return m != null && noShadowFoldedClones.Contains(m);
        }

        internal bool IsNoShadowMicroClone(Material m)
        {
            return m != null && noShadowMicroClones.Contains(m);
        }

        internal Material GetOrCreateNoShadowSupportClone(Material original, bool foldedIntoConsolidated)
        {
            if (original == null || !Surfaces.TryGetValue(original, out var surf) || surf == null || !scopes.TryGetValue(original, out var group) || group == null)
                return original;
            var cache = foldedIntoConsolidated ? foldedCloneBySource : microCloneBySource;
            if (cache.TryGetValue(original, out var existing) && existing != null)
                return existing;
            var clone = new Material(original)
            {
                name = original.name + (foldedIntoConsolidated ? " (folded-noshadow)" : " (micro-noshadow)")
            };
            DisableShadowCasterPass(clone);
            owned.Add(clone);
            group.Objects.Add(clone);
            group.ExtraAdapters.Add(clone);
            Surfaces[clone] = surf;
            surfacesById[clone.GetInstanceID()] = surf;
            scopes[clone] = group;
            if (foldedIntoConsolidated) noShadowFoldedClones.Add(clone);
            else noShadowMicroClones.Add(clone);
            cache[original] = clone;
            return clone;
        }

        private static int _shaderPropTypeIcall = -1;
        private static int _matPropNamesIcall = -1;

        private static bool HasShaderPropertyTypeIcall()
        {
            if (_shaderPropTypeIcall < 0)
            {
                bool ok =
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Shader::GetPropertyCount_Injected") != IntPtr.Zero &&
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Shader::GetPropertyType_Injected") != IntPtr.Zero &&
                    Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Shader::GetPropertyNameId_Injected") != IntPtr.Zero;
                _shaderPropTypeIcall = ok ? 1 : 0;
            }
            return _shaderPropTypeIcall == 1;
        }

        private static bool HasMaterialPropertyNamesIcall()
        {
            if (_matPropNamesIcall < 0)
            {
                bool ok = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Material::GetPropertyNamesImpl_Injected") != IntPtr.Zero;
                _matPropNamesIcall = ok ? 1 : 0;
            }
            return _matPropNamesIcall == 1;
        }

        // Exact ShaderPropertyType.Color properties extracted from shared-character-shaders,
        // original-d3d11, and shared-enemy-shaders (zero overlap with Vector properties).
        private static readonly int[] KnownNativeColorPropertyIds =
        {
            Shader.PropertyToID("_AoeSelectColor"),
            Shader.PropertyToID("_BackColor"),
            Shader.PropertyToID("_BaseColor"),
            Shader.PropertyToID("_CaustiColor"),
            Shader.PropertyToID("_Color"),
            Shader.PropertyToID("_CommonShadowColor"),
            Shader.PropertyToID("_CorneaColor"),
            Shader.PropertyToID("_DarkColor"),
            Shader.PropertyToID("_DissolveColor"),
            Shader.PropertyToID("_DissolveEdgeColor"),
            Shader.PropertyToID("_EmissionColor"),
            Shader.PropertyToID("_FinalTint"),
            Shader.PropertyToID("_FoamColor"),
            Shader.PropertyToID("_FresnelColor"),
            Shader.PropertyToID("_HolographicColor"),
            Shader.PropertyToID("_InsideBaseColor"),
            Shader.PropertyToID("_IrisColor"),
            Shader.PropertyToID("_MainColor"),
            Shader.PropertyToID("_OnHitColor"),
            Shader.PropertyToID("_OutlineColor"),
            Shader.PropertyToID("_OutlineShadowColor"),
            Shader.PropertyToID("_RampColor1"),
            Shader.PropertyToID("_RampColor2"),
            Shader.PropertyToID("_RampColor3"),
            Shader.PropertyToID("_RimColor"),
            Shader.PropertyToID("_ScleraColor"),
            Shader.PropertyToID("_ShadowColor"),
            Shader.PropertyToID("_SpecColor"),
            Shader.PropertyToID("_StockingCenterColor"),
            Shader.PropertyToID("_StockingFalloffColor"),
            Shader.PropertyToID("_Tint"),
            Shader.PropertyToID("_TopColor"),
            Shader.PropertyToID("_TutorialColor"),
        };

        private static void ConvertMaterialColorsToLinear(Material m)
        {
            if (m == null || m.shader == null || QualitySettings.activeColorSpace != ColorSpace.Gamma)
                return;
            if (!HasShaderPropertyTypeIcall())
            {
                for (int i = 0; i < KnownNativeColorPropertyIds.Length; i++)
                {
                    int id = KnownNativeColorPropertyIds[i];
                    if (!m.HasProperty(id)) continue;
                    var c = m.GetColor(id);
                    var lin = c.linear;
                    lin.a = c.a;
                    m.SetVector(id, lin);
                }
                return;
            }
            int count = m.shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                if (m.shader.GetPropertyType(i) == ShaderPropertyType.Color)
                {
                    int id = m.shader.GetPropertyNameId(i);
                    var c = m.GetColor(id);
                    var lin = c.linear;
                    lin.a = c.a;
                    m.SetVector(id, lin);
                }
            }
        }

        private static void AppendMaterialState(System.Text.StringBuilder sb, Material m)
        {
            if (m == null || m.shader == null) { sb.Append("null;"); return; }
            var sh = m.shader;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.Append(sh.GetInstanceID()).Append('|').Append(m.renderQueue).Append('|');
            var kws = m.shaderKeywords;
            if (kws != null && kws.Length > 0)
            {
                var sorted = new string[kws.Length];
                Array.Copy(kws, sorted, kws.Length);
                Array.Sort(sorted, StringComparer.Ordinal);
                for (int i = 0; i < sorted.Length; i++) sb.Append(sorted[i]).Append(',');
            }
            sb.Append('|');
            if (!HasShaderPropertyTypeIcall())
            {
                if (HasMaterialPropertyNamesIcall())
                {
                    try
                    {
                        void AppendSortedNames(MaterialPropertyType pt, Action<int> writer)
                        {
                            var raw = m.GetPropertyNames(pt);
                            if (raw == null || raw.Length == 0) return;
                            var names = new string[raw.Length];
                            for (int k = 0; k < raw.Length; k++) names[k] = raw[k];
                            Array.Sort(names, StringComparer.Ordinal);
                            for (int k = 0; k < names.Length; k++)
                            {
                                int id = Shader.PropertyToID(names[k]);
                                sb.Append(id).Append('=');
                                writer(id);
                                sb.Append(';');
                            }
                        }
                        AppendSortedNames(MaterialPropertyType.Texture, id =>
                        {
                            var tex = m.GetTexture(id);
                            sb.Append(tex != null ? tex.GetInstanceID() : 0);
                            var sc = m.GetTextureScale(id);
                            var of = m.GetTextureOffset(id);
                            sb.Append('(')
                              .Append((sc.x == 0f ? 0f : sc.x).ToString("R", inv)).Append(',')
                              .Append((sc.y == 0f ? 0f : sc.y).ToString("R", inv)).Append(',')
                              .Append((of.x == 0f ? 0f : of.x).ToString("R", inv)).Append(',')
                              .Append((of.y == 0f ? 0f : of.y).ToString("R", inv)).Append(')');
                        });
                        AppendSortedNames(MaterialPropertyType.Vector, id =>
                        {
                            var v = m.GetVector(id);
                            sb.Append((v.x == 0f ? 0f : v.x).ToString("R", inv)).Append(',')
                              .Append((v.y == 0f ? 0f : v.y).ToString("R", inv)).Append(',')
                              .Append((v.z == 0f ? 0f : v.z).ToString("R", inv)).Append(',')
                              .Append((v.w == 0f ? 0f : v.w).ToString("R", inv));
                        });
                        AppendSortedNames(MaterialPropertyType.Int, id => sb.Append(m.GetInt(id)));
                        AppendSortedNames(MaterialPropertyType.Float, id =>
                        {
                            float fv = m.GetFloat(id);
                            if (fv == 0f) fv = 0f;
                            sb.Append(fv.ToString("R", inv));
                        });
                        return;
                    }
                    catch
                    {
                        _matPropNamesIcall = 0;
                    }
                }
                sb.Append("matid:").Append(m.GetInstanceID()).Append(';');
                return;
            }
            int propCount = sh.GetPropertyCount();
            for (int i = 0; i < propCount; i++)
            {
                int id = sh.GetPropertyNameId(i);
                var pType = sh.GetPropertyType(i);
                sb.Append(id).Append('=');
                switch (pType)
                {
                    case ShaderPropertyType.Texture:
                        var tex = m.GetTexture(id);
                        sb.Append(tex != null ? tex.GetInstanceID() : 0);
                        var sc = m.GetTextureScale(id);
                        var of = m.GetTextureOffset(id);
                        sb.Append('(')
                          .Append((sc.x == 0f ? 0f : sc.x).ToString("R", inv)).Append(',')
                          .Append((sc.y == 0f ? 0f : sc.y).ToString("R", inv)).Append(',')
                          .Append((of.x == 0f ? 0f : of.x).ToString("R", inv)).Append(',')
                          .Append((of.y == 0f ? 0f : of.y).ToString("R", inv)).Append(')');
                        break;
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        var v = m.GetVector(id);
                        sb.Append((v.x == 0f ? 0f : v.x).ToString("R", inv)).Append(',')
                          .Append((v.y == 0f ? 0f : v.y).ToString("R", inv)).Append(',')
                          .Append((v.z == 0f ? 0f : v.z).ToString("R", inv)).Append(',')
                          .Append((v.w == 0f ? 0f : v.w).ToString("R", inv));
                        break;
                    case ShaderPropertyType.Int:
                        sb.Append(m.GetInt(id));
                        break;
                    default:
                        float fv = m.GetFloat(id);
                        if (fv == 0f) fv = 0f;
                        sb.Append(fv.ToString("R", inv));
                        break;
                }
                sb.Append(';');
            }
        }

        internal string GetCanonicalMergeSignature(Material companion)
        {
            if (companion == null || !Surfaces.TryGetValue(companion, out var s) || s == null || s.MergeExempt)
                return null;
            if (s.MergeSignature != null)
                return s.MergeSignature;
            var sb = new System.Text.StringBuilder(1024);
            sb.Append(s.Base).Append(',').Append(s.Outline).Append(',').Append(s.HairShadow).Append(',')
              .Append(s.FaceShadow).Append(',').Append(s.Fringe).Append(',').Append(s.Back).Append(',')
              .Append(s.Front).Append(',').Append(s.LiquidBack).Append(',').Append(s.TransOutline).Append(',')
              .Append(s.Under).Append(',').Append(s.UnderOutline).Append(',').Append(s.HairBattle).Append(',')
              .Append(s.FaceSign).Append(',').Append(s.Caster).Append('|')
              .Append(s.ReceivesScreenShadow ? '1' : '0')
              .Append(s.NeedsSurfaceDepth ? '1' : '0')
              .Append(s.Transparent ? '1' : '0')
              .Append(s.IsStrandHair ? '1' : '0')
              .Append(s.UsesBodySkin ? '1' : '0')
              .Append(s.UsesFaceSkin ? '1' : '0')
              .Append(s.NoShadowCaster ? '1' : '0')
              .Append(s.IsAlphaTest ? '1' : '0')
              .Append(s.CullOff ? '1' : '0')
              .Append('#');
            AppendMaterialState(sb, s.Material);
            sb.Append("#B#");
            if (s.Battle != null && !Gfl2Ref.Same(s.Battle, s.Material))
            {
                sb.Append(s.Battle.shader != null ? s.Battle.shader.GetInstanceID() : 0).Append('|');
                if (s.Battle.HasProperty("_RampMap")) { var r = s.Battle.GetTexture("_RampMap"); sb.Append(r != null ? r.GetInstanceID() : 0); }
                sb.Append('|');
                if (s.Battle.HasProperty("_BlendTex")) { var b = s.Battle.GetTexture("_BlendTex"); sb.Append(b != null ? b.GetInstanceID() : 0); }
            }
            sb.Append("#R#");
            if (s.PrepassGBuffer != null) AppendMaterialState(sb, s.PrepassGBuffer);
            else if (s.Receiver != null) AppendMaterialState(sb, s.Receiver);
            sb.Append("#C#");
            AppendMaterialState(sb, companion);
            s.MergeSignature = sb.ToString();
            return s.MergeSignature;
        }

        internal bool AnyAdapterReferencedByLayer(Material[] adapters)
        {
            if (Layer == null || adapters == null || adapters.Length == 0) return false;
            if (Layer.ReferencesAnyMaterial(adapters)) return true;
            PackScope group = null;
            for (int i = 0; i < adapters.Length; i++)
                if (adapters[i] != null && scopes.TryGetValue(adapters[i], out group) && group != null) break;
            if (group == null || group.ExtraAdapters.Count == 0) return false;
            return Layer.ReferencesAnyMaterial(group.ExtraAdapters);
        }

        private void RecordR11Reject(string reason, Material m, string slotName, Texture src, string extra = null)
        {
            if (r11Samples.Count >= 8) return;
            string mn = m != null ? m.name : "null";
            string tn = src != null ? src.name : "null";
            string fmt = src != null ? src.graphicsFormat.ToString() : "?";
            r11Samples.Add(string.IsNullOrEmpty(extra)
                ? $"{mn}/{slotName}={tn}({fmt}):{reason}"
                : $"{mn}/{slotName}={tn}({fmt}):{reason}[{extra}]");
        }

        private bool SlotNeedsAlpha(Material m, string leaf, string slotName, Texture src)
        {
            var t2d = src?.TryCast<Texture2D>();
            if (t2d != null && !Gfl2Bool.HasAlphaChannel(t2d.graphicsFormat))
                return false;
            if (!string.Equals(slotName, "_BaseMap", StringComparison.Ordinal) &&
                !string.Equals(slotName, "_MainTex", StringComparison.Ordinal))
            {
                r11RejSlot++; RecordR11Reject("slot", m, slotName, src); return true;
            }
            if (!string.Equals(leaf, "uber", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(leaf, "eye", StringComparison.OrdinalIgnoreCase))
            {
                r11RejLeaf++; RecordR11Reject("leaf", m, slotName, src, leaf); return true;
            }
            if (m == null) { r11RejNull++; return true; }
            if (m.renderQueue >= 2450) { r11RejQueue++; RecordR11Reject("rq", m, slotName, src, m.renderQueue.ToString()); return true; }
            if (m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest") > 0.5f))
            {
                r11RejAt++; RecordR11Reject("at", m, slotName, src); return true;
            }
            if (IsStencilMasked(m)) { r11RejSt++; RecordR11Reject("st", m, slotName, src); return true; }
            if (m.HasProperty("_Transparent") && m.GetFloat("_Transparent") > 0.5f)
            {
                r11RejTr++; RecordR11Reject("tr", m, slotName, src, m.GetFloat("_Transparent").ToString("0.###")); return true;
            }
            if (m.HasProperty("_EmissiveIntensity") && m.GetFloat("_EmissiveIntensity") > 0.001f)
            {
                r11RejEm++; RecordR11Reject("em", m, slotName, src, m.GetFloat("_EmissiveIntensity").ToString("0.###")); return true;
            }
            if (m.HasProperty("_BangsTrans") && m.GetFloat("_BangsTrans") > 0.001f)
            {
                r11RejBt++; RecordR11Reject("bt", m, slotName, src, m.GetFloat("_BangsTrans").ToString("0.###")); return true;
            }
            string tn = src != null ? src.name : null;
            if (!string.IsNullOrEmpty(tn))
            {
                if (tn.EndsWith("_da", StringComparison.OrdinalIgnoreCase) ||
                    tn.IndexOf("_da_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    tn.IndexOf("_alpha", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r11RejName++; RecordR11Reject("name", m, slotName, src); return true;
                }
            }
            return false;
        }

        // Refit and bridge references shade the eyes on a 2688 x 1512 grid
        // before 1920 x 1080 presentation. At 1:1 the projected iris often
        // loses an entire mip. Retain the same footprint (-log2(1.4)) only
        // on the three native optical passes. Crossfade mips as gaze changes.
        private const float IrisLodBias = -.48542683f;
        private static bool IsEyeMap(string shader, string slot)
        {
            // Some faces supply a separate parallax/specular map on the
            // iris material, others use the shader's constant black default.
            if (shader == "eye") return slot == "_MainTex" || slot == "_Specularmap";
            return slot == "_MainTex" && (shader == "eyeblend_add" || shader == "eyeblend_multiply");
        }

        private Texture NativeColorTexture(Texture src, bool needsAlpha, bool eyeSampler)
        {
            if(QualitySettings.activeColorSpace==ColorSpace.Linear || GraphicsFormatUtility.IsSRGBFormat(src.graphicsFormat))return src;
            var t=src?.TryCast<Texture2D>();if(t==null)throw new InvalidDataException("Expected a 2D source colour map");
            if(!Gfl2Bool.HasAlphaChannel(t.graphicsFormat))needsAlpha=false;
            bool isEnemy = scope != null && scope.IsEnemyPack;
            int maxEdge = (scope != null && scope.ColorMaxEdge > 0)
                ? Mathf.Clamp(scope.ColorMaxEdge, 512, 2048)
                : (isEnemy
                    ? Mathf.Clamp(EnemyColorMaxEdge, 512, 2048)
                    : (CapPlayableColorTo1024 ? 1024 : Mathf.Clamp(SelfColorMaxEdge, 512, 2048)));
            // Resolve actual mip slice and target format before cache lookup so shared <=1024px textures
            // deduplicate across enemy/playable packs and TextureQuality mip-limit changes never hit stale views.
            int baseMip=Mathf.Clamp(t.activeMipmapLimit,0,t.mipmapCount-1);
            int firstMip=baseMip;
            int width=Mathf.Max(1,t.width>>firstMip),height=Mathf.Max(1,t.height>>firstMip),mips=t.mipmapCount-firstMip;
            while((width>maxEdge || height>maxEdge) && firstMip<t.mipmapCount-1){
                firstMip++;
                width=Mathf.Max(1,t.width>>firstMip);height=Mathf.Max(1,t.height>>firstMip);mips=t.mipmapCount-firstMip;
            }
            int gpuMipOffset=firstMip-baseMip;
            // P1-4: Opaque color maps decode to 32-bit B10G11R11_UFloatPack32 (50% VRAM & bandwidth, zero banding);
            // alpha-carrying maps keep 64-bit R16G16B16A16_SFloat (ARGBHalf).
            if (!needsAlpha && !supportsR11G11B10) r11RejNoSup++;
            GraphicsFormat targetFmt = (!needsAlpha && supportsR11G11B10)
                ? GraphicsFormat.B10G11R11_UFloatPack32
                : GraphicsFormat.R16G16B16A16_SFloat;
            var key = new ColorViewKey { Src = src, Width = width, Height = height, FirstMip = firstMip, EyeSampler = eyeSampler, Format = targetFmt };
            if (TryReuseColorView(key, out var cached)) return cached;
            if (targetFmt == GraphicsFormat.B10G11R11_UFloatPack32)
            {
                // An alpha-capable decode can also satisfy RGB, never the reverse.
                var f16Key = key;
                f16Key.Format = GraphicsFormat.R16G16B16A16_SFloat;
                if (TryReuseColorView(f16Key, out cached, retireLost: false)) return cached;
            }

            var view = CreateColorView(t, key, mips, gpuMipOffset);
            if (view != null) return view;
            if (targetFmt == GraphicsFormat.B10G11R11_UFloatPack32)
            {
                supportsR11G11B10=false;
                r11RejNoSup++;
                Plugin.Log?.LogWarning("R11G11B10 mip-chain RT create failed for "+t.name+"; falling back to RGBA16F.");
                return NativeColorTexture(src, true, eyeSampler);
            }
            AdaptiveMemoryGovernor.NotifyAllocationFailure("ColorView:" + t.name + " " + width + "x" + height);
            throw new InvalidDataException("Source mip chain could not be decoded for "+t.name);
        }

        private bool TryReuseColorView(ColorViewKey key, out Texture result, bool retireLost = true)
        {
            if (!srgbViews.TryGetValue(key, out result)) return TryPending501(key,out result);
            var rt = result != null ? result.TryCast<RenderTexture>() : null;
            if (result != null && (rt == null || rt.IsCreated()))
            {
                Claim501(key);
                return true;
            }

            // A compatibility probe must leave the other format's lifetime alone.
            if (!retireLost) return false;

            // Old materials reference the lost object. Retire their claims before
            // reusing this key so detaching them cannot destroy its replacement.
            srgbViews.Remove(key);
            if (srgbRefs.TryGetValue(key, out int remaining))
            {
                srgbRefs.Remove(key);
                foreach (var holder in scopes.Values)
                    if (holder.ColorKeys.Remove(key) && --remaining == 0) break;
            }
            owned.Remove(result);
            if (rt != null) { rt.Release(); Object.Destroy(rt); }
            return false;
        }

        // Keep material object identity, creation order and per-pack ownership. An
        // unallocated descriptor is never published in the physical-view table.
        internal sealed class DelayedColor501
        {
            internal ColorViewKey Key;
            internal RenderTexture View;
            internal Texture2D Source;
            internal uint Stamp;
            internal int Mips,GpuFirst,SourceW,SourceH;
            internal GraphicsFormat SourceFormat;
            internal FilterMode OriginalFilter;
            internal int OriginalU,OriginalV,OriginalAniso;
            internal float OriginalBias;
            internal bool Ready,Creating,Retired;
            internal void Detach(bool ready)
            {
                Ready=ready;Retired=!ready;
                Key=default;Source=null;View=null;
            }
        }
        private readonly Dictionary<ColorViewKey,DelayedColor501> delayed501 = new Dictionary<ColorViewKey,DelayedColor501>();
        private readonly HashSet<(int w,int h,int mips,GraphicsFormat fmt)> tested501 =
            new HashSet<(int,int,int,GraphicsFormat)>();
        private List<DelayedColor501> building501;

        internal static NativeLibrary AcquireForMesh501(string common,string directory,Material[] adapters,
            bool isEnemyPack,int colorMaxEdge,bool[] used)
        {
            if(used==null || adapters==null || used.Length!=adapters.Length)
                return Acquire(common,directory,adapters,isEnemyPack,colorMaxEdge);
            if(shared==null)shared=new NativeLibrary(common);
            shared.AttachPack(directory,adapters,isEnemyPack,colorMaxEdge,used);
            return shared;
        }

        private static int Limit501(Texture2D t)
        {
            return Mathf.Clamp(t.activeMipmapLimit,0,t.mipmapCount-1);
        }
        private bool MayDelay501(Texture2D t,RenderTexture view,ColorViewKey key,int mips,int gpuFirst)
        {
            if(building501==null || scope==null || key.Width*key.Height<65536 ||
               !tested501.Contains((key.Width,key.Height,mips,key.Format)))return false;
            try{
                return !view.IsCreated() && !t.isReadable && !t.streamingMipmaps &&
                    t.mipmapCount==mips+key.FirstMip && Limit501(t)==key.FirstMip-gpuFirst;
            }catch(Exception){return false;}
        }
        private DelayedColor501 Plan501(Texture2D t,RenderTexture view,ColorViewKey key,int mips,int gpuFirst)
        {
            if(!MayDelay501(t,view,key,mips,gpuFirst))return null;
            try{
                return new DelayedColor501{
                    Source=t,View=view,Key=key,Mips=mips,GpuFirst=gpuFirst,
                    Stamp=t.updateCount,SourceW=t.width,SourceH=t.height,SourceFormat=t.graphicsFormat,
                    OriginalFilter=t.filterMode,OriginalBias=t.mipMapBias,OriginalAniso=t.anisoLevel,
                    OriginalU=(int)t.wrapModeU,OriginalV=(int)t.wrapModeV
                };
            }catch(Exception){return null;}
        }

        private void Claim501(ColorViewKey key)
        {
            if(scope!=null && scope.ColorKeys.Add(key)){
                try{srgbRefs[key]=(srgbRefs.TryGetValue(key,out int n)?n:0)+1;}
                catch{scope.ColorKeys.Remove(key);throw;}
            }
        }
        private void Require501(DelayedColor501 p)
        {
            if(p.Ready)return;
            var key=p.Key;
            var t=p.Source;
            var v=p.View;
            if(p.Retired || p.Creating || t==null || v==null || !delayed501.TryGetValue(key,out var ownedPlan) ||
               !ReferenceEquals(ownedPlan,p) || !srgbRefs.TryGetValue(key,out int n) || n<1)
                {
                    throw new InvalidDataException("Detached character color reservation");}
            p.Creating=true;
            bool allocated=false;
            try{
                if(t.width!=p.SourceW || t.height!=p.SourceH || t.mipmapCount!=p.Mips+key.FirstMip ||
                   t.graphicsFormat!=p.SourceFormat || t.updateCount!=p.Stamp || Limit501(t)!=key.FirstMip-p.GpuFirst ||
                   t.streamingMipmaps || t.isReadable || QualitySettings.activeColorSpace==ColorSpace.Linear ||
                   t.filterMode!=p.OriginalFilter || t.mipMapBias!=p.OriginalBias || t.anisoLevel!=p.OriginalAniso ||
                   (int)t.wrapModeU!=p.OriginalU || (int)t.wrapModeV!=p.OriginalV)
                    throw new InvalidDataException("A reserved color source changed before first use");
                // The RT may have been created by Unity in the meantime. Never mistake
                // that for a populated view. Decode all authored mips before publishing.
                bool automatic=v.IsCreated();
                allocated=true;
                if((!automatic && !v.Create()) || v.mipmapCount!=p.Mips || v.width!=key.Width ||
                   v.height!=key.Height || v.graphicsFormat!=key.Format){
                    AdaptiveMemoryGovernor.NotifyAllocationFailure("ColorView:deferred");
                    throw new InvalidDataException("Could not activate character color target");
                }
                SetEyeSampling501(t,v,key,p.Mips);
                Transfer501(t,v,key.Width,key.Height,p.Mips,p.GpuFirst);
                srgbViews.Add(key,v);
                if(!delayed501.Remove(key)){
                    srgbViews.Remove(key);
                    throw new InvalidDataException("Detached character color during transfer");
                }
                allocated=false;
                p.Detach(true);
            }
            finally{
                p.Creating=false;
                if(allocated)v.Release();
            }
        }
        private void Prepare501(Surface s)
        {
            var list=s?.Deferred501;
            if(list==null)return;
            for(int i=0;i<list.Count;i++)Require501(list[i]);
            s.Deferred501=null;
        }
        internal void PrepareNamed501(Material m)
        {
            if(m!=null && Surfaces.TryGetValue(m,out var s))Prepare501(s);
        }
        internal void PrepareMesh501(Material[] mats,bool[] mask)
        {
            if(mats==null || delayed501.Count==0)return;
            bool all=mask==null || mask.Length!=mats.Length;
            for(int i=0;i<mats.Length;i++){
                if(!all && !mask[i])continue;
                if(mats[i]!=null && Surfaces.TryGetValue(mats[i],out var s))Prepare501(s);
            }
        }
        private void PrepareDonor501(Surface s)
        {
            if(s.Deferred501!=null && s.Caster>=0 && scope!=null &&
                (scope.ConsolidatedNativeCasterBaseBack==null||scope.ConsolidatedNativeCasterBaseOff==null))
                Prepare501(s);
        }
        private bool TryPending501(ColorViewKey key,out Texture result)
        {
            result=null;
            if(!delayed501.TryGetValue(key,out var p))return false;
            var view=p.View;
            if(building501!=null){
                if(!building501.Contains(p))building501.Add(p);
            }else Require501(p);
            Claim501(key);
            result=view;return true;
        }
        private void DropPending501(ColorViewKey key)
        {
            if(!delayed501.TryGetValue(key,out var p))return;
            delayed501.Remove(key);
            var v=p.View;
            p.Detach(false);
            owned.Remove(v);
            if(v!=null){
                if(v.IsCreated())v.Release();
                Object.Destroy(v);
            }
        }
        private static void SetEyeSampling501(Texture2D t,RenderTexture view,ColorViewKey key,int mips)
        {
                if (key.EyeSampler && mips > 1 && t.filterMode != FilterMode.Point)
                {
                    view.filterMode = FilterMode.Trilinear;
                    view.mipMapBias = t.mipMapBias + IrisLodBias;
                }
        }
        private void Transfer501(Texture2D t,RenderTexture view,int width,int height,int mips,int gpuMipOffset)
        {
                var cb = new CommandBuffer();
                try
                {
                    cb.name = "Destroyer source texture transfer";
                    var props = new MaterialPropertyBlock();
                    props.SetTexture("_MainTex",t);
                    for (int mip=0; mip<mips; mip++)
                    {
                        props.SetVector("_FinalTint",new Vector4(0,0,mip+gpuMipOffset,0));
                        cb.SetRenderTarget(view,mip);
                        cb.SetViewport(new Rect(0,0,Mathf.Max(1,width>>mip),Mathf.Max(1,height>>mip)));
                        cb.DrawProcedural(Matrix4x4.identity,decodeColor,0,MeshTopology.Triangles,3,1,props);
                    }
                    Graphics.ExecuteCommandBuffer(cb);
                }
                finally { cb.Release(); }
        }

        private RenderTexture CreateColorView(Texture2D t, ColorViewKey key, int mips, int gpuMipOffset)
        {
            // Unity's gamma player can force an explicitly requested BC7 sRGB view back to UNorm.
            // Decode each authored mip once before filtering. Alpha and data textures retain their original encoding.
            int width = key.Width, height = key.Height;
            var desc = new RenderTextureDescriptor(width,height,key.Format,0)
                {useMipMap=mips>1,autoGenerateMips=false,mipCount=mips,msaaSamples=1};
            var view = new RenderTexture(desc);
            bool published = false;
            try
            {
                view.name = t.name+" (native linear)";
                view.wrapModeU = t.wrapModeU;
                view.wrapModeV = t.wrapModeV;
                view.filterMode = t.filterMode;
                view.anisoLevel = t.anisoLevel;
                view.mipMapBias = t.mipMapBias;
                var pending=Plan501(t,view,key,mips,gpuMipOffset);
                if(pending==null){
                    if (!view.Create() || view.mipmapCount != mips) return null;
                    SetEyeSampling501(t,view,key,mips);
                    Transfer501(t,view,width,height,mips,gpuMipOffset);
                    if(view.graphicsFormat==key.Format)tested501.Add((width,height,mips,key.Format));
                    srgbViews.Add(key,view);
                }else{
                    building501.Add(pending);
                    delayed501.Add(key,pending);
                }
                try
                {
                    owned.Add(view);
                    scope?.ColorKeys.Add(key);
                    srgbRefs[key] = 1;
                }
                catch
                {
                    owned.Remove(view);
                    if(pending==null)srgbViews.Remove(key);else delayed501.Remove(key);
                    scope?.ColorKeys.Remove(key);
                    srgbRefs.Remove(key);
                    throw;
                }
                published = true;
                return view;
            }
            finally
            {
                // DetachPack can only see published keys. Roll back locally,
                // including a rejected R11 allocation before trying F16.
                if (!published)
                {
                    try { view.Release(); }
                    finally { Object.Destroy(view); }
                }
            }
        }

        private Material BattleVariant(string leaf,Material input){
            var sh=(scope==null?battle:scope.Battle).LoadAsset<Shader>("assets/destroyer/battle/"+leaf+".shader");
            if(sh==null||!sh.isSupported)throw new InvalidDataException("Unsupported battlefield surface "+leaf);
            var result=Own(new Material(sh));result.CopyPropertiesFromMaterial(input);result.shaderKeywords=input.shaderKeywords;result.renderQueue=input.renderQueue;result.name=input.name;
            return result;
        }
        private static bool IsStencilMasked(Material mat)
        {
            if(mat==null || !mat.HasProperty("_StencilComp"))return false;
            float comp=mat.GetFloat("_StencilComp");
            return comp!=0f && comp!=(float)CompareFunction.Always;
        }

        private Material CreateHostStageMaterial(
            Shader stageShader,
            string matName,
            Texture baseTex, Vector2 baseScale, Vector2 baseOffset,
            Texture bumpTex, Vector2 bumpScaleVec, Vector2 bumpOffsetVec,
            Color srgbColor, float cullMode, float cutoff, float bumpStrength, float sphereNormalBlend, float areaAlbedoScale)
        {
            var hm=Own(new Material(stageShader){name=matName});
            hm.SetTexture("_BaseMap",baseTex!=null?baseTex:Texture2D.whiteTexture);
            hm.SetTextureScale("_BaseMap",baseScale);
            hm.SetTextureOffset("_BaseMap",baseOffset);
            if(bumpTex!=null){
                hm.SetTexture("_BumpMap",bumpTex);
                hm.SetTextureScale("_BumpMap",bumpScaleVec);
                hm.SetTextureOffset("_BumpMap",bumpOffsetVec);
            }
            hm.SetColor("_BaseColor",srgbColor);
            hm.SetFloat("_Cull",cullMode);
            hm.SetVector("_DstRecCfg",new Vector4(cutoff,bumpStrength,sphereNormalBlend,areaAlbedoScale));
            return hm;
        }

        private static bool IsTranslucentDepthEligible(string name, Color rawBaseColor)
        {
            if (rawBaseColor.a < 0.35f) return false;
            if (string.IsNullOrEmpty(name)) return true;
            if (IsFacialMaterialName(name)) return false;
            // Use underscore-delimited tokens where short substrings could collide with character names
            // (e.g. "c_HelenSSR01_..." contains "lenS").
            return name.IndexOf("saihong", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("_glass", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("_goggle", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("_lens", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("jingpian", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("_glint", StringComparison.OrdinalIgnoreCase) < 0 &&
                   name.IndexOf("_visor", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private void PopulateHostStages(Material companion,Surface surface,string leaf,Color rawBaseColor,EnemyNativeMaterial author=null)
        {
            var m=surface.Material;
            bool isEye=leaf=="eye";
            surface.IsEye=isEye;
            if(leaf=="ubertrans")
            {
                if(prepassDepthShader!=null && IsTranslucentDepthEligible(companion.name, rawBaseColor))
                {
                    Texture tBaseTex=null;
                    Vector2 tBaseScale=Vector2.one,tBaseOffset=Vector2.zero;
                    string bSlot=companion.HasProperty("_BaseMap")&&companion.GetTexture("_BaseMap")!=null?"_BaseMap":
                        (companion.HasProperty("_MainTex")&&companion.GetTexture("_MainTex")!=null?"_MainTex":"_BaseMap");
                    if(companion.HasProperty(bSlot)){
                        tBaseTex=companion.GetTexture(bSlot);
                        tBaseScale=companion.GetTextureScale(bSlot);
                        tBaseOffset=companion.GetTextureOffset(bSlot);
                    }
                    if(tBaseTex==null && m.HasProperty("_BaseMap"))tBaseTex=m.GetTexture("_BaseMap");
                    float tCull=m.HasProperty("_Cull")?m.GetFloat("_Cull"):0f;
                    bool tAlphaTest=(m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest")>0.5f) || m.IsKeywordEnabled("_ALPHATEST_ON");
                    float authoredCut=m.HasProperty("_Cutoff")?m.GetFloat("_Cutoff"):0.5f;
                    float transDepthCutoff=Mathf.Clamp(tAlphaTest?Mathf.Max(0.35f,authoredCut):0.35f, 0.35f, 0.90f);
                    surface.TransDepth=CreateHostStageMaterial(prepassDepthShader,companion.name+" (trans-depth)",
                        tBaseTex,tBaseScale,tBaseOffset,null,Vector2.one,Vector2.zero,
                        rawBaseColor,tCull,transDepthCutoff,0f,0f,0f);
                }
                return;
            }
            if(leaf!="uber" && !isEye)return;

            Texture baseTex=null;
            Vector2 baseScale=Vector2.one,baseOffset=Vector2.zero;
            Texture bumpTex=null;
            Vector2 bumpScaleVec=Vector2.one,bumpOffsetVec=Vector2.zero;
            float cullMode=isEye?2f:(m.HasProperty("_Cull")?m.GetFloat("_Cull"):0f);
            float cutoff=-1f;
            float bumpStrength=0f;
            float sphereBlend=0f;
            float role=4f; // protected face and eye data

            if(isEye){
                if(companion.HasProperty("_MainTex")){
                    baseTex=companion.GetTexture("_MainTex");
                    baseScale=companion.GetTextureScale("_MainTex");
                    baseOffset=companion.GetTextureOffset("_MainTex");
                }
                if(baseTex==null && m.HasProperty("_MainTex"))baseTex=m.GetTexture("_MainTex");
                rawBaseColor=Color.white;
                sphereBlend=0.72f;
            }else{
                string bSlot=companion.HasProperty("_BaseMap")&&companion.GetTexture("_BaseMap")!=null?"_BaseMap":
                    (companion.HasProperty("_MainTex")&&companion.GetTexture("_MainTex")!=null?"_MainTex":"_BaseMap");
                if(companion.HasProperty(bSlot)){
                    baseTex=companion.GetTexture(bSlot);
                    baseScale=companion.GetTextureScale(bSlot);
                    baseOffset=companion.GetTextureOffset(bSlot);
                }
                if(baseTex==null && m.HasProperty("_BaseMap"))baseTex=m.GetTexture("_BaseMap");

                if(companion.HasProperty("_BumpMap") && companion.GetTexture("_BumpMap")!=null){
                    bumpTex=companion.GetTexture("_BumpMap");
                    bumpScaleVec=companion.GetTextureScale("_BumpMap");
                    bumpOffsetVec=companion.GetTextureOffset("_BumpMap");
                }else if(m.HasProperty("_BumpMap")){
                    bumpTex=m.GetTexture("_BumpMap");
                }

                bool alphaTest=(m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest")>0.5f) || m.IsKeywordEnabled("_ALPHATEST_ON");
                cutoff=alphaTest?(m.HasProperty("_Cutoff")?Mathf.Clamp(m.GetFloat("_Cutoff"),0.02f,0.98f):0.5f):-1f;

                // Strictly restrict head-sphere normal blending to actual facial materials.
                // Body _skinuber materials also carry _UseGIFlatten=1, so keying off _UseGIFlatten
                // previously bent neck/chest GBuffer normals 68% downward toward the ground (-Y).
                // A generic Uber material with no disabled pass list also exposes FaceShadow.
                bool isFace=IsFacialMaterialName(companion.name) ||
                    (surface.FaceShadow>=0 && m.IsKeywordEnabled("_USE_BLEND_TEX"));
                bool isHair=surface.IsStrandHair ||
                    companion.name.EndsWith("_hairuber",StringComparison.OrdinalIgnoreCase) ||
                    companion.name.EndsWith("_fringeuber",StringComparison.OrdinalIgnoreCase);

                bumpStrength=(bumpTex!=null && !isFace)?(isHair?0.14f:0.34f):0f;
                sphereBlend=isFace?0.68f:(isHair?0.36f:0f);
                bool skin=companion.name.EndsWith("_skinuber",StringComparison.OrdinalIgnoreCase);
                // Baked variants can strip _RAMPMAP from the runtime keyword table.
                // Resolve authored roles before optional variant data, without changing
                // the original normal map, sphere deformation, or shader keywords.
                bool cloth=companion.name.IndexOf("_cloth",StringComparison.OrdinalIgnoreCase)>=0;
                bool hosiery=companion.name.IndexOf("_silkstock",StringComparison.OrdinalIgnoreCase)>=0;
                bool ramp=(author?.keywords!=null && Array.IndexOf(author.keywords,"_RAMPMAP")>=0) ||
                    (author?.floats!=null && author.floats.TryGetValue("_UseRampMap",out var useRamp) && useRamp>.5f) ||
                    (m.HasProperty("_UseRampMap") && m.GetFloat("_UseRampMap")>.5f) || m.IsKeywordEnabled("_RAMPMAP");
                role=isFace?4f:surface.IsPhysicalAccessory?1f:isHair?2f:skin?3f:
                    !ramp?1f:hosiery?6f:cloth?5f:1f;
            }

            // Some masks share the face SDF and some clothing uses skinuber.
            // Keep the existing receiver role for shadows, but protect their dye.
            surface.UsesFaceSkin=role==4f && companion.name.EndsWith("_faceuber",StringComparison.OrdinalIgnoreCase) &&
                !companion.name.EndsWith("_shetou_faceuber",StringComparison.OrdinalIgnoreCase);
            surface.UsesBodySkin=role==3f &&
                companion.name.IndexOf("_silkstock",StringComparison.OrdinalIgnoreCase)<0 &&
                companion.name.IndexOf("_cloth",StringComparison.OrdinalIgnoreCase)<0 &&
                !companion.name.EndsWith("_bodyneiku_skinuber",StringComparison.OrdinalIgnoreCase);
            surface.UsesHairLight=role==2f;
            surface.UsesStocking=role==6f;
            surface.Receiver=CreateHostStageMaterial(receiverShader,companion.name+" (receiver)",
                baseTex,baseScale,baseOffset,bumpTex,bumpScaleVec,bumpOffsetVec,rawBaseColor,cullMode,cutoff,bumpStrength,sphereBlend,1.0f);

            if(Lighting!=null && !surface.Scope.UnverifiedLighting)
                surface.TaggedReceiver=CreateHostStageMaterial(Lighting.Receiver,companion.name+" (L1 receiver)",
                    baseTex,baseScale,baseOffset,bumpTex,bumpScaleVec,bumpOffsetVec,rawBaseColor,cullMode,cutoff,bumpStrength,sphereBlend,role);

            // Opaque bangs can use the eye stencil in the colour pass. Outside
            // the face they still own the deferred surface. Do not inherit a
            // road or wall normal from behind a visible lock of hair.
            bool opaqueFringe=surface.UsesHairLight && !isEye &&
                companion.name.EndsWith("_fringeuber",StringComparison.OrdinalIgnoreCase);
            if(!surface.Transparent && (!surface.NeedsSurfaceDepth || opaqueFringe)){
                surface.PrepassGBuffer=CreateHostStageMaterial(prepassGBufferShader,companion.name+" (gbuffer)",
                    baseTex,baseScale,baseOffset,bumpTex,bumpScaleVec,bumpOffsetVec,rawBaseColor,cullMode,cutoff,bumpStrength,sphereBlend,0.88f);
                // Keep the original depth-only and face stencil contracts.
                if(!isEye && !surface.NeedsSurfaceDepth){
                    surface.PrepassDepth=CreateHostStageMaterial(prepassDepthShader,companion.name+" (depth)",
                        baseTex,baseScale,baseOffset,null,Vector2.one,Vector2.zero,rawBaseColor,cullMode,cutoff,0f,0f,0f);
                }
            }
        }
        private void BindSurface(Material companion)
        {
            string path="assets/destroyer/original/materials/"+companion.name.ToLowerInvariant()+".mat";
            var template=scope.Source.LoadAsset<Material>(path);
            if(template==null || template.shader==null||!template.shader.isSupported)throw new InvalidDataException("Unsupported source material "+companion.name);
            var m=Own(new Material(template){name=companion.name+" native"});
            var colorSlots=new HashSet<string>(m.GetTag("DSTColorTextures",false,"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
            string origLeaf=m.shader.name.Substring(m.shader.name.LastIndexOf('/')+1);
            foreach(var n in m.GetTag("DSTSourceTextures",false,"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))
            {
                var tex=companion.HasProperty(n)?companion.GetTexture(n):null;
                if(tex==null)tex=template.GetTexture(n);
                if(tex==null)throw new InvalidDataException("Unresolved source texture "+companion.name+"/"+n);
                m.SetTexture(n,colorSlots.Contains(n)?NativeColorTexture(tex,SlotNeedsAlpha(m,origLeaf,n,tex),IsEyeMap(origLeaf,n)):tex);
            }
            Color rawBaseColor=companion.HasProperty("_BaseColor")?companion.GetColor("_BaseColor"):
                (template.HasProperty("_BaseColor")?template.GetColor("_BaseColor"):Color.white);
            // Give the original program the same uniform colour values it receives in a linear player.
            ConvertMaterialColorsToLinear(m);
            var disabled=new HashSet<string>(m.GetTag("DSTDisabledPasses",false,"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
            Func<string,int> pass=n=>disabled.Contains(n)?-1:m.FindPass(n);
            var surface=new Surface{Scope=scope,Deferred501=building501!=null&&building501.Count!=0?building501:null,Material=m,Base=pass("GFCharForward"),Outline=pass("GFOutline"),HairShadow=pass("GFHairShadow"),
                FaceShadow=pass("GFCharFaceShadow"),Fringe=pass("GFCharHairTransE"),Back=pass("GFCharTransBack"),Front=pass("GFCharTransFront"),TransOutline=pass("GFCharTransOutline")};
            surface.LiquidBack=pass("GFLiquidTransBack");
            if(m.GetTag("DSTPhysicalAccessory",false,"")=="1"){m.SetFloat("_GlobalSfxIntensityScale",1f);surface.IsPhysicalAccessory=true;}
            if(surface.LiquidBack>=0){
                var parts=m.GetTag("DSTLiquidAnchor",false,"").Split(' ');
                if(parts.Length!=5)throw new InvalidDataException("Missing native liquid renderer origin "+companion.name);
                var invariant=System.Globalization.CultureInfo.InvariantCulture;
                surface.LiquidAnchor=int.Parse(parts[0],invariant);
                surface.LiquidLocal=new Vector3(float.Parse(parts[1],invariant),float.Parse(parts[2],invariant),float.Parse(parts[3],invariant));
                surface.LiquidFill=m.GetFloat("_FillAmount")*float.Parse(parts[4],invariant);
            }
            surface.Under=pass("GFCharUnderBG");surface.UnderOutline=pass("GFCharUnderBGOutline");
            surface.HairBattle=pass("GFCharHairTransBattle");surface.FaceSign=pass("GFCharFaceSign");
            surface.Transparent=surface.Front>=0;
            surface.NeedsSurfaceDepth=IsStencilMasked(companion) || IsStencilMasked(m) || surface.Transparent;
            string leaf=m.shader.name.Substring(m.shader.name.LastIndexOf('/')+1);
            surface.IsAlphaTest=m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest")>0.5f);
            surface.CullOff=m.HasProperty("_Cull") && m.GetFloat("_Cull")<0.5f;
            surface.NoShadowCaster=IsMicroNoShadowMaterial(companion.name,leaf,surface,m);
            if(surface.NoShadowCaster){
                surface.Caster=-1;
                DisableShadowCasterPass(companion);
            }else{
                surface.Caster=pass("ShadowCaster");
                if(surface.Caster>=0)surface.CasterMaterial=Own(new Material(m));
            }
            surface.ReceivesScreenShadow=leaf=="uber"||leaf=="eye"||leaf=="ubertrans";
            if(surface.ReceivesScreenShadow) {
                surface.World=Own(new Material(ShaderAsset("world-"+leaf)));
                surface.World.CopyPropertiesFromMaterial(m);surface.World.shaderKeywords=m.shaderKeywords;
                surface.World.name=m.name+" (map)";surface.World.renderQueue=m.renderQueue;
                surface.World.DisableKeyword("_MAIN_LIGHT_SHADOWS_CASCADE");
                bool strands=m.IsKeywordEnabled("_ANISOTROPIC_SPECULAR") &&
                    m.HasProperty("_UseSpecularUV2") && m.GetFloat("_UseSpecularUV2")>.5f &&
                    (!m.HasProperty("_UseBlendTex") || m.GetFloat("_UseBlendTex")<.5f) && leaf!="eye";
                surface.IsStrandHair=strands;
                surface.Battle=BattleVariant((strands?"strand-":"")+leaf,m);
                surface.BattleScreen=BattleVariant((strands?"strand-screen-":"screen-")+leaf,surface.World);
                if(surface.FaceShadow>=0 && m.IsKeywordEnabled("_USE_BLEND_TEX") && m.HasProperty("_BlendTex")){
                    var field=scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/facefields/"+companion.name.ToLowerInvariant()+".asset");
                    if(field!=null){surface.Battle.SetTexture("_BlendTex",field);surface.BattleScreen.SetTexture("_BlendTex",field);}
                }
                if(!strands && m.HasProperty("_RampMap") && m.GetTexture("_RampMap")!=null){
                    var ramp=scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/ramps/"+companion.name.ToLowerInvariant()+".asset");
                    if(ramp==null)throw new InvalidDataException("Missing battlefield diffuse palette for "+companion.name);
                    surface.Battle.SetTexture("_RampMap",ramp);surface.BattleScreen.SetTexture("_RampMap",ramp);
                }
            }else if(leaf=="eyeblend_add"){
                // This is an authored corneal reflection, not a diffuse surface.
                // Its original shader already responds to the incident direction.
                surface.Glint=true;
                surface.World=surface.Battle=surface.BattleScreen=m;
            }else{surface.World=surface.Battle=surface.BattleScreen=m;}
            if(surface.Base<0&&!surface.Transparent)throw new InvalidDataException("Missing source forward pass "+companion.name);
            PopulateHostStages(companion,surface,leaf,rawBaseColor);
            surface.MergeExempt=surface.IsEye || surface.Glint || surface.FaceShadow>=0 || surface.FaceSign>=0 ||
                surface.LiquidAnchor>=0 || surface.IsPhysicalAccessory || IsFacialMaterialName(companion.name);
            if(!surface.NoShadowCaster && !surface.Transparent && !surface.NeedsSurfaceDepth && !surface.IsAlphaTest && leaf=="uber"){
                PrepareDonor501(surface);
                EnsureConsolidatedShadowMaterials(companion,m,surface.Caster,false);
                EnsureConsolidatedShadowMaterials(companion,m,surface.Caster,true);
            }
            Surfaces.Add(companion,surface);
            surfacesById[companion.GetInstanceID()]=surface;
        }

        private void BindEnemySurface(Material companion,Dictionary<string,EnemyNativeMaterial> byName,bool preferChar=false)
        {
            if(companion==null)return;
            byName.TryGetValue(companion.name,out var info);
            string leaf=info!=null&&!string.IsNullOrEmpty(info.shaderLeaf)?info.shaderLeaf.ToLowerInvariant():"uber";
            if(leaf!="uber"&&leaf!="ubertrans"&&leaf!="eye"&&leaf!="eyeblend_add"&&leaf!="eyeblend_multiply"&&leaf!="uv_effect_uvall_fast_2"&&leaf!="wobble_liquid")leaf="uber";
            var sh=SharedOrigShader(leaf,preferChar);
            var m=Own(new Material(sh){name=companion.name+" native"});

            if(info!=null){
                if(info.floats!=null)foreach(var kv in info.floats)if(m.HasProperty(kv.Key))m.SetFloat(kv.Key,kv.Value);
                if(info.ints!=null)foreach(var kv in info.ints)if(m.HasProperty(kv.Key))m.SetInt(kv.Key,kv.Value);
                if(info.colors!=null)foreach(var kv in info.colors)if(kv.Value!=null&&kv.Value.Length>=4&&m.HasProperty(kv.Key))
                    m.SetColor(kv.Key,new Color(kv.Value[0],kv.Value[1],kv.Value[2],kv.Value[3]));
                if(info.keywords!=null)foreach(var kw in info.keywords)if(!string.IsNullOrEmpty(kw))m.EnableKeyword(kw);
                if(info.renderQueue>=0)m.renderQueue=info.renderQueue;
                else m.renderQueue=companion.renderQueue;
            }else{
                m.CopyPropertiesFromMaterial(companion);
                m.shaderKeywords=companion.shaderKeywords;
                m.renderQueue=companion.renderQueue;
            }

            var colorSlots=new HashSet<string>(info?.colorTextures??Array.Empty<string>(),StringComparer.Ordinal);
            var srcTexList=info?.sourceTextures??new[]{"_BaseMap","_MainTex","_BumpMap","_RMOTex","_RampMap","_BlendTex","_EmissionMap"};
            foreach(var n in srcTexList){
                if(string.IsNullOrEmpty(n)||!m.HasProperty(n))continue;
                Texture tex=companion.HasProperty(n)?companion.GetTexture(n):null;
                if(tex==null&&n=="_BaseMap"&&companion.HasProperty("_MainTex"))tex=companion.GetTexture("_MainTex");
                if(tex==null)continue;
                m.SetTexture(n,colorSlots.Contains(n)?NativeColorTexture(tex,SlotNeedsAlpha(m,leaf,n,tex),IsEyeMap(leaf,n)):tex);
                if(info?.texTransforms!=null&&info.texTransforms.TryGetValue(n,out var st)&&st!=null&&st.Length>=4){
                    m.SetTextureScale(n,new Vector2(st[0],st[1]));
                    m.SetTextureOffset(n,new Vector2(st[2],st[3]));
                }
            }
            if((leaf=="uber"||leaf=="ubertrans") && m.HasProperty("_UseRampMap") && m.GetFloat("_UseRampMap")>0.5f &&
               m.HasProperty("_RampMap") && m.GetTexture("_RampMap")!=null && !m.IsKeywordEnabled("_RAMPMAP")){
                m.EnableKeyword("_RAMPMAP");
            }

            Color rawEnemyBaseColor=m.HasProperty("_BaseColor")?m.GetColor("_BaseColor"):
                (companion.HasProperty("_BaseColor")?companion.GetColor("_BaseColor"):Color.white);
            ConvertMaterialColorsToLinear(m);

            var disabled=new HashSet<string>(info?.disabledPasses??Array.Empty<string>(),StringComparer.OrdinalIgnoreCase);
            Func<string,int> pass=n=>disabled.Contains(n)?-1:m.FindPass(n);
            var surface=new Surface{Scope=scope,Deferred501=building501!=null&&building501.Count!=0?building501:null,Material=m,Base=pass("GFCharForward"),Outline=pass("GFOutline"),HairShadow=pass("GFHairShadow"),
                FaceShadow=pass("GFCharFaceShadow"),Fringe=pass("GFCharHairTransE"),Back=pass("GFCharTransBack"),Front=pass("GFCharTransFront"),TransOutline=pass("GFCharTransOutline")};
            surface.LiquidBack=pass("GFLiquidTransBack");
            if(info!=null && info.physicalAccessory){m.SetFloat("_GlobalSfxIntensityScale",1f);surface.IsPhysicalAccessory=true;}
            if(surface.LiquidBack>=0 && info!=null && !string.IsNullOrEmpty(info.liquidAnchor)){
                var parts=info.liquidAnchor.Split(' ');
                if(parts.Length==5){
                    var invariant=System.Globalization.CultureInfo.InvariantCulture;
                    surface.LiquidAnchor=int.Parse(parts[0],invariant);
                    surface.LiquidLocal=new Vector3(float.Parse(parts[1],invariant),float.Parse(parts[2],invariant),float.Parse(parts[3],invariant));
                    surface.LiquidFill=m.GetFloat("_FillAmount")*float.Parse(parts[4],invariant);
                }
            }
            surface.Under=pass("GFCharUnderBG");surface.UnderOutline=pass("GFCharUnderBGOutline");
            surface.HairBattle=pass("GFCharHairTransBattle");surface.FaceSign=pass("GFCharFaceSign");
            surface.Transparent=surface.Front>=0;
            surface.NeedsSurfaceDepth=IsStencilMasked(companion) || IsStencilMasked(m) || surface.Transparent;
            surface.IsAlphaTest=m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest")>0.5f);
            // Only a one-sided overlay baked from ubertrans into an alpha-tested uber
            // needs to skip the opaque host depth substitute. Full-body alpha cutouts
            // still depend on their normal queue and native depth for visibility.
            if (scope.IsEnemyPack && surface.IsAlphaTest && !surface.Transparent && leaf == "uber" &&
                companion.name.EndsWith("_ubertrans", StringComparison.OrdinalIgnoreCase) &&
                m.HasProperty("_Cull") && m.GetFloat("_Cull") > .5f)
            {
                companion.SetOverrideTag("RenderType","Transparent");
                companion.renderQueue = 3000;
            }
            surface.CullOff=m.HasProperty("_Cull") && m.GetFloat("_Cull")<0.5f;
            surface.NoShadowCaster=IsMicroNoShadowMaterial(companion.name,leaf,surface,m);
            if(surface.NoShadowCaster){
                surface.Caster=-1;
                DisableShadowCasterPass(companion);
            }else{
                surface.Caster=pass("ShadowCaster");
                if(surface.Caster>=0)surface.CasterMaterial=Own(new Material(m));
            }
            surface.ReceivesScreenShadow=leaf=="uber"||leaf=="eye"||leaf=="ubertrans";

            if(surface.ReceivesScreenShadow){
                surface.World=Own(new Material(SharedWorldShader(leaf,preferChar)));
                surface.World.CopyPropertiesFromMaterial(m);surface.World.shaderKeywords=m.shaderKeywords;
                surface.World.name=m.name+" (map)";surface.World.renderQueue=m.renderQueue;
                surface.World.DisableKeyword("_MAIN_LIGHT_SHADOWS_CASCADE");
                bool strands=m.IsKeywordEnabled("_ANISOTROPIC_SPECULAR") &&
                    m.HasProperty("_UseSpecularUV2") && m.GetFloat("_UseSpecularUV2")>.5f &&
                    (!m.HasProperty("_UseBlendTex") || m.GetFloat("_UseBlendTex")<.5f) && leaf!="eye";
                surface.IsStrandHair=strands;

                var bSh=SharedBattleShader((strands?"strand-":"")+leaf,preferChar);
                surface.Battle=Own(new Material(bSh));surface.Battle.CopyPropertiesFromMaterial(m);
                surface.Battle.shaderKeywords=m.shaderKeywords;surface.Battle.renderQueue=m.renderQueue;surface.Battle.name=m.name;

                var bsSh=SharedBattleShader((strands?"strand-screen-":"screen-")+leaf,preferChar);
                surface.BattleScreen=Own(new Material(bsSh));surface.BattleScreen.CopyPropertiesFromMaterial(surface.World);
                surface.BattleScreen.shaderKeywords=surface.World.shaderKeywords;surface.BattleScreen.renderQueue=surface.World.renderQueue;surface.BattleScreen.name=surface.World.name;

                string lowMat=companion.name.ToLowerInvariant();
                if(surface.FaceShadow>=0 && m.IsKeywordEnabled("_USE_BLEND_TEX") && m.HasProperty("_BlendTex")){
                    Texture2D field=null;
                    if(sharedBattleMaps!=null && scope?.BattleBindings?.battleFields!=null && scope.BattleBindings.battleFields.TryGetValue(lowMat,out var fPath) && !string.IsNullOrEmpty(fPath))
                        field=sharedBattleMaps.LoadAsset<Texture2D>(fPath);
                    if(field==null && scope?.Battle!=null)
                        field=scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/facefields/"+lowMat+".asset");
                    if(field!=null){surface.Battle.SetTexture("_BlendTex",field);surface.BattleScreen.SetTexture("_BlendTex",field);}
                }
                if(!strands && m.HasProperty("_RampMap") && m.GetTexture("_RampMap")!=null){
                    Texture2D ramp=null;
                    if(sharedBattleMaps!=null && scope?.BattleBindings?.battleRamps!=null && scope.BattleBindings.battleRamps.TryGetValue(lowMat,out var rPath) && !string.IsNullOrEmpty(rPath))
                        ramp=sharedBattleMaps.LoadAsset<Texture2D>(rPath);
                    if(ramp==null && scope?.Battle!=null)
                        ramp=scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/ramps/"+lowMat+".asset");
                    if(ramp!=null){surface.Battle.SetTexture("_RampMap",ramp);surface.BattleScreen.SetTexture("_RampMap",ramp);}
                }
            }else if(leaf=="eyeblend_add"){
                surface.Glint=true;
                surface.World=surface.Battle=surface.BattleScreen=m;
            }else{
                surface.World=surface.Battle=surface.BattleScreen=m;
            }
            if(surface.Base<0&&!surface.Transparent)return;
            PopulateHostStages(companion,surface,leaf,rawEnemyBaseColor,info);
            surface.MergeExempt=surface.IsEye || surface.Glint || surface.FaceShadow>=0 || surface.FaceSign>=0 ||
                surface.LiquidAnchor>=0 || surface.IsPhysicalAccessory || IsFacialMaterialName(companion.name);
            if(!surface.NoShadowCaster && !surface.Transparent && !surface.NeedsSurfaceDepth && !surface.IsAlphaTest && leaf=="uber"){
                PrepareDonor501(surface);
                EnsureConsolidatedShadowMaterials(companion,m,surface.Caster,false);
                EnsureConsolidatedShadowMaterials(companion,m,surface.Caster,true);
            }
            Surfaces.Add(companion,surface);
            surfacesById[companion.GetInstanceID()]=surface;
        }

        private Texture2D Curve(bool identity)
        {
            const int n=128;
            var tex=Own(new Texture2D(n,1,TextureFormat.RGBAHalf,false,true));
            var pixels=new Color[n];
            for(int i=0;i<n;i++){float v=identity?i/(float)n:.5f;pixels[i]=new Color(v,v,v,1);}
            tex.SetPixels(pixels);tex.wrapMode=TextureWrapMode.Clamp;tex.filterMode=FilterMode.Bilinear;tex.Apply(false,true);return tex;
        }
        internal RenderTexture Lookup(SourceEnvironment scene,bool sceneReferred=false)
        {
            RenderTexture lut;
            var cache=sceneReferred?sceneLookups:lookups;
            if(!cache.TryGetValue(scene.id,out lut) || lut==null || !lut.IsCreated()){
                if(lut!=null){
                    owned.Remove(lut);
                    lut.Release();
                    Object.Destroy(lut);
                }
                lut=CreateLut(Environments.LutBuilder,scene.post,sceneReferred);
                cache[scene.id]=lut;
            }
            return lut;
        }
        private RenderTexture CreateLut(Shader shader,AuthoredPost profile,bool sceneReferred)
        {
            const int n=32;
            var m=Own(new Material(shader));
            if(!sceneReferred && profile.tone==3)m.EnableKeyword("_TONEMAP_UNREAL_FILMIC");
            else if(!sceneReferred && profile.tone==2)m.EnableKeyword("_TONEMAP_ACES");else if(!sceneReferred && profile.tone==1)m.EnableKeyword("_TONEMAP_NEUTRAL");
            m.SetFloat("_FilmSlope",profile.film[0]);m.SetFloat("_FilmToe",profile.film[1]);m.SetFloat("_FilmShoulder",profile.film[2]);m.SetFloat("_FilmBlackClip",profile.film[3]);m.SetFloat("_FilmWhiteClip",profile.film[4]);
            m.SetVector("_Lut_Params",new Vector4(n,.5f/(n*n),.5f/n,n/(float)(n-1)));
            var one=new Vector4(1,1,1,0);
            m.SetVector("_ColorBalance",one);m.SetVector("_ColorFilter",SourceEnvironments.Rgb(profile.filter).linear);
            m.SetVector("_ChannelMixerRed",new Vector4(1,0,0,0));m.SetVector("_ChannelMixerGreen",new Vector4(0,1,0,0));m.SetVector("_ChannelMixerBlue",new Vector4(0,0,1,0));
            m.SetVector("_HueSatCon",new Vector4(profile.hue/360f,1f+profile.saturation*.01f,1f+profile.contrast*.01f,0));
            m.SetVector("_Lift",Vector4.zero);m.SetVector("_Gamma",one);m.SetVector("_Gain",one);
            m.SetVector("_Shadows",one);m.SetVector("_Midtones",one);m.SetVector("_Highlights",one);
            m.SetVector("_ShaHiLimits",new Vector4(0,.3f,.55f,1f));
            var half=new Vector4(.5f,.5f,.5f,0);m.SetVector("_SplitShadows",half);m.SetVector("_SplitHighlights",half);
            if(identityCurve==null){identityCurve=Curve(true);neutralCurve=Curve(false);}
            var identity=identityCurve;var neutral=neutralCurve;
            foreach(var key in new[]{"_CurveMaster","_CurveRed","_CurveGreen","_CurveBlue"})m.SetTexture(key,identity);
            foreach(var key in new[]{"_CurveHueVsHue","_CurveHueVsSat","_CurveSatVsSat","_CurveLumVsSat"})m.SetTexture(key,neutral);
            var lut=Own(new RenderTexture(n*n,n,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Destroyer source studio LUT",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp});
            if(!lut.Create())throw new NotSupportedException("Could not allocate the original HDR LUT");
            var old=RenderTexture.active;
            try {Graphics.Blit(null,lut,m,0);}finally{RenderTexture.active=old;}
            return lut;
        }
        public void Dispose()
        {
            if(Layer!=null){Layer.Dispose();Layer=null;}
            foreach(var p in delayed501.Values)p.Detach(false);
            delayed501.Clear();tested501.Clear();building501=null;
            foreach(var o in owned){var rt=o?.TryCast<RenderTexture>();if(rt!=null)rt.Release();if(o!=null)Object.Destroy(o);}
            owned.Clear();Surfaces.Clear();surfacesById.Clear();scopes.Clear();srgbViews.Clear();srgbRefs.Clear();lookups.Clear();sceneLookups.Clear();
            noShadowFoldedClones.Clear();noShadowMicroClones.Clear();foldedCloneBySource.Clear();microCloneBySource.Clear();
            consolidatedShadowBackSet.Clear();consolidatedShadowOffSet.Clear();
            consolidatedPrepassDepthBack=consolidatedPrepassDepthOff=null;
            if(Environments!=null){Environments.Dispose();Environments=null;}
            if(Lighting!=null){Lighting.Dispose();Lighting=null;}
            if(Host!=null){Host.Dispose();Host=null;}
            if(coverageAssets!=null){BundleLease.Close(coverageAssets);coverageAssets=null;}
            if(sharedBattleMaps!=null){BundleLease.Close(sharedBattleMaps);sharedBattleMaps=null;sharedBattleMapsChecked=false;}
            if(charShaders!=null){BundleLease.Close(charShaders);charShaders=null;charShadersChecked=false;}
            if(enemyShaders!=null){BundleLease.Close(enemyShaders);enemyShaders=null;enemyShadersChecked=false;}
            if(receivers!=null){BundleLease.Close(receivers);receivers=null;}
            if(battle!=null){BundleLease.Close(battle);battle=null;}
            if(bundle!=null){BundleLease.Close(bundle);bundle=null;}
        }
    }
}
