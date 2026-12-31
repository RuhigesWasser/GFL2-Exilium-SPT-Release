using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering
{
    // Borrowed texture references for the current camera after its opaque colour pass.
    // Read Coverage.a for visible geometry. The two incident maps are linear light,
    // not albedo or visibility masks. Negative alpha disables the host sample.
    internal readonly struct RaidLightingView
    {
        internal readonly int Frame;
        internal readonly RenderTexture Coverage,Body,Face,Solar;
        internal readonly bool MaterialLighting;
        internal RaidLightingView(int frame,RenderTexture coverage,CameraIllumination source)
        {
            Frame=frame;
            Coverage=coverage;
            Body=source?.Result;
            Face=source?.FlattenedResult;
            Solar=source?.ResolvedSun;
            MaterialLighting=source!=null && source.Enhanced;
        }
    }

    // The optional receiver changes the meaning of the positive alpha of _DstSceneDiffuse.
    // Only the audited GFL2 programs can use this fast path. Other consumers keep the
    // original measured gain, including old add-eye programs that multiply their RGB by it.
    internal sealed class BattleLighting : IDisposable
    {
        internal const string BundleName = "gfl2-raid-lighting-l1.bundle";
        // This is also the shader ABI revision. A pre-MRT test bundle must
        // never be allowed to leave the face output unwritten.
        internal const string BundleSha256 = "741A5AF283AC12F67E836DE8B15F6DCF5BD928F8C445F6FD74EB0FCF7943AE6A";
        private static volatile int compatible;
        private static string root, reason;
        private static int generation;
        internal static float Definition { get; private set; }
        internal static float RaidExposureEv { get; private set; }
        private static bool sourceLighting;
        // Keep the old probe-only fallback for clients without a compatible host bundle.
        internal static bool Match416 => sourceLighting && ReadyForWorld && RaidWorldReady.IsBattleRaid;
        internal static bool UseSourceLighting => sourceLighting && !ReadyForWorld && RaidWorldReady.IsBattleRaid;
        // The old 5.0 default compensated its darker, probe-only grade. Retain
        // the user's offset from that default. No changes to stored settings.
        internal static float WorldEv => Match416 ? RaidExposureEv - .55f : RaidExposureEv;
        internal static bool Enabled { get; private set; }
        internal static bool Reproject { get; private set; }
        internal static bool ResponsiveLights { get; private set; }
        internal static bool LowLight { get; private set; }
        internal static bool ReadyForWorld => Enabled && compatible==1;
        internal const string ContourName="gfl2-raid-contour-l2.bundle";
        internal const string ContourSha256="CC3D5AF73A543EF1550FD845EAA783E68858FDB523391314C6B6019AF249BDD1";
        private AssetBundle assets,contourAssets;
        internal Shader Contour { get; private set; }
        internal Shader Receiver { get; private set; }
        internal Shader Sun { get; private set; }
        internal Shader Diffuse { get; private set; }
        internal Shader Layered { get; private set; }

        internal static void Initialize(string directory, ConfigFile config)
        {
            sourceLighting = config.BindLocalized("Rendering", "Gfl2RaidLighting", true,
                "启用与 4.1.6 对齐的战局受光、材质反射及曝光。关闭沿用旧版屏幕环境光路径，重启游戏生效。").Value;
            Enabled = config.BindLocalized("Rendering", "BattleLightingL1", true,
                "启用本地战局光影。关闭后使用原有路径，重启游戏生效。").Value;
            Reproject = config.BindLocalized("Rendering", "SunHistoryL1", true,
                "战局主相机使用独立历史矩阵过滤日照。关闭可对照原有阴影，重启游戏生效。").Value;
            ResponsiveLights = config.BindLocalized("Rendering", "LocalLightResponseL2", true,
                "战局局部灯响应、曝光、手部采光、外观投影和亮边修正。关闭后使用 L1 路线，重启游戏生效。").Value;
            var low = config.BindLocalized("Rendering", "LowLightResponseL3", true,
                "战局暗处连续衰减。少前模式按角色室内状态、天空遮挡和实际探针调整环境光。关闭可对照原有暗部。");
            LowLight = low.Value;
            low.SettingChanged += (s,e) => LowLight = low.Value;
            var level = config.BindLocalized("Rendering", "DiffuseDefinition", 0.80f,
                new ConfigDescription("调整战局内发束、衣物的受光和半影。0 保留原曲线，0.8 为默认值。仅作用于角色。",
                    new AcceptableValueRange<float>(0f, 1f)));
            Definition = Level(level.Value);
            level.SettingChanged += (s,e) => Definition = Level(level.Value);
            var raidExp = config.BindLocalized("Rendering", "RaidBrightnessEv",
                0.55f,
                new ConfigDescription("调整战局内角色整体亮度补偿（EV 档位，实时生效；对齐模式 0.55 为中性，旧版 0 为中性，仅作用于局内角色，不影响主界面与藏身处）。",
                    new AcceptableValueRange<float>(-0.6f, 1.5f)));
            RaidExposureEv = ClampEv(raidExp.Value);
            raidExp.SettingChanged += (s, e) => RaidExposureEv = ClampEv(raidExp.Value);
            compatible = 0;
            reason = null;
            int serial = Interlocked.Increment(ref generation);
            if(!Enabled)return;
            root = Path.GetFullPath(directory);
            if(!File.Exists(Path.Combine(root, BundleName))) {
                reason = "optional bundle not installed"; compatible = -1;return;
            }
            // I/O and hashing run while the main menu loads. Never block camera callbacks.
            ThreadPool.QueueUserWorkItem(_ => {
                string error = null;
                try {
                    Verify(directory,BundleName,BundleSha256);
                    Verify(directory,"Materials/original-d3d11.bundle","1C17934290A528B856BD875700369638AFDA00D164558EA168534497746B8297");
                    Verify(directory,"character-render-shared.bundle","3D6F346D2545CBB423157C4A2F6F640921CFC32A53DBBAED6F5E2A50567F8463");
                    Verify(directory,"Materials/eft-receiver.bundle","C915B313E023E59C7FC79CC38B9F0ADB02213606DB18F655F5796A09D2D11EB0");
                    Verify(directory,"Materials/battle-surfaces.bundle","9B2632BED433E8D4364A2F638D8240E67B6E3861DE3A6093A604DC0CBDD05953");
                    Verify(directory,"Materials/shared-character-shaders.bundle","78AD18D89EA163DE08742E9FECCD2F198D90390569DE6CCA14061AC6DBC50AAC");
                    Verify(directory,"Enemies/shared-enemy-shaders.bundle","FF9840F66589FF147F8613026DA88BA8581FC1608C84375BC75ECA0A1D143F5B");
                }catch(Exception ex){error=ex.Message;}
                if(serial!=generation)return;
                reason=error;compatible=error==null?1:-1;
            });
        }
        // Only a directional key which is large relative to the local probe
        // can donate light. No constant floor and no dependence on the hair dye.
        internal static float StrandShare(SubjectEnvironment subject)
        {
            Color k=subject.PaintedSun;
            var sh=subject.SH;
            float y=k.r*.2126f+k.g*.7152f+k.b*.0722f;
            float room=Mathf.Max(.009f,sh[0,0]*.2126f+sh[1,0]*.7152f+sh[2,0]*.0722f);
            float exposure=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.035f,.21f,y));
            float contrast=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.5f,6.5f,y/room));
            return Definition*.38f*contrast*exposure;
        }

        private static float Level(float value)=>float.IsNaN(value)||float.IsInfinity(value)?0f:Mathf.Clamp01(value);
        private static float ClampEv(float value)=>float.IsNaN(value)||float.IsInfinity(value)?0f:Mathf.Clamp(value,-0.6f,1.5f);
        private static void Verify(string directory,string file,string expected)
        {
            string path=Path.Combine(directory,file);
            using(var stream=File.OpenRead(path))
            using(var hash=SHA256.Create()){
                string actual=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
                if(actual!=expected)throw new InvalidDataException("unknown shader package "+file);
            }
        }

        internal static BattleLighting Open(string materials)
        {
            if(!Enabled)return null;
            var value=new BattleLighting();
            try{
                if(compatible!=1)throw new InvalidDataException(reason??"shader check not ready");
                if(!string.Equals(Path.GetFullPath(materials),Path.Combine(root,"Materials"),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("unrecognized character directory");
                if(!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))throw new NotSupportedException("RGBAFloat");
                value.assets=BundleLease.Open(Path.Combine(root,BundleName));
                if(!value.assets)throw new InvalidDataException("lighting bundle unavailable");
                value.Receiver=value.Read("receiver");
                value.Diffuse=value.Read("diffuse");
                value.Sun=value.Read("sun");
                value.Layered=value.Read("layered");
                value.OpenContour();
                Plugin.Log.LogInfo("L1 battle lighting ready: verified character shaders, definition="+Definition+", stable shadows="+Reproject);
                return value;
            }catch(Exception ex){
                value.Dispose();
                Plugin.Log.LogWarning("L1 inactive; retaining legacy character lighting: "+ex.Message);
                return null;
            }
        }
        private void OpenContour()
        {
            if (!ResponsiveLights || !File.Exists(Path.Combine(root,ContourName))) return;
            try
            {
                Verify(root,ContourName,ContourSha256);
                contourAssets=BundleLease.Open(Path.Combine(root,ContourName));
                var s=contourAssets?contourAssets.LoadAsset<Shader>("assets/gfl2/lighting/l2/contour.shader"):null;
                if(!s || !s.isSupported || s.name!="Hidden/GFL2/RaidL2/contour")
                    throw new InvalidDataException("invalid contour program");
                Contour=s;
                Plugin.Log.LogInfo("L2 material contour ready");
            }
            catch(Exception ex)
            {
                Plugin.Log.LogWarning("Keeping the original world composite: "+ex.Message);
                if(contourAssets)BundleLease.Close(contourAssets);
                contourAssets=null;
            }
        }
        private Shader Read(string name)
        {
            var s=assets.LoadAsset<Shader>("assets/gfl2/lighting/l1/"+name+".shader");
            if(!s||!s.isSupported||s.name!="Hidden/GFL2/RaidL1/"+name)throw new InvalidDataException("unsupported L1 "+name);
            return s;
        }
        public void Dispose(){
            if(contourAssets)BundleLease.Close(contourAssets);
            if(assets)BundleLease.Close(assets);
            contourAssets=assets=null;
        }
    }
}
