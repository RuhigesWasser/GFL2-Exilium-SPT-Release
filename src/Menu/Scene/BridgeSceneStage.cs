#pragma warning disable 0649
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    [Serializable]
    internal sealed class BridgeManifest
    {
        public string version;
        public string sceneFile;
        public string shaderBundle;
        public float[] stageWorldOffset = { 0f, -450f, 0f };
        public float[] ambientLinear = { 0.2474f, 0.2487f, 0.2342f };
        public float exposure = 1.04f;
        public float planarFloorLocalY = -0.955f;
        public BridgeExteriorFogDef exteriorFog;
        public BridgeReflProbeDef reflectionProbe;
        public List<BridgeReflProbeDef> reflectionProbes = new List<BridgeReflProbeDef>();
        public BridgeDirLightDef mainDirectionalLight;
        public BridgeSkyboxDef skybox;
        public BridgeCamPoseDef bridgeCamera;
        public BridgeHoloCamDef holoTableCamera;
        public BridgePoseDef adjutantPoint;
        public BridgePoseDef companionPoint;
        public Dictionary<string,string> standingProfiles;
        public float[] holoTableCenter = { -14.338f, -0.268f, -0.019f };
        public List<BridgeEscortSlotDef> escortPoints = new List<BridgeEscortSlotDef>();
        public List<BridgeRealtimeLightDef> realtimeLights = new List<BridgeRealtimeLightDef>();
    }

    [Serializable]
    internal sealed class BridgeExteriorFogDef
    {
        public float amount = 0.52f;
        public float[] colorSrgb = { 0.76f, 0.85f, 0.84f };
        public float interiorDepthAmount = 0.18f;
        public List<string> materialNames = new List<string>();
    }

    [Serializable]
    internal sealed class BridgeReflProbeDef
    {
        public string name;
        public float[] pos = { -21.74f, 1.72f, -0.27f };
        public float[] boxSize = { 77.658f, 10.0f, 30.469f };
        public float[] boxOffset = { -0.802f, 0.0f, 1.13f };
        public bool boxProjection;
        public int importance = 1;
        public float intensity = 0.66f;
        public string cubemapFile;
    }

    [Serializable]
    internal sealed class BridgeDirLightDef
    {
        public float[] dir = { 0.7714f, 0.6018f, 0.2067f };
        public float[] color = { 0.9395f, 0.949f, 0.9486f };
        public float intensity = 1.0f;
        public float shadowMaskBoost = 0.55f;
    }

    [Serializable]
    internal sealed class BridgeSkyboxDef
    {
        public string texFile;
        public float exposure = 1.0f;
        public float rotation = 266.0f;
        public float[] tint = { 0.9002f, 0.9098f, 0.8431f, 1.0f };
        public float[] fogColor = { 1.0f, 0.9978f, 0.8868f, 0.94f };
        public float fogMinAngle = -0.22f;
        public float fogMaxAngle = 0.36f;
    }

    [Serializable]
    internal sealed class BridgeCamPoseDef
    {
        public float[] pos;
        public float[] rot;
        public float fov = 48.6f;
    }

    [Serializable]
    internal sealed class BridgeHoloCamDef
    {
        public float[] pos;
        public float[] lookAt;
        public float fov = 42.0f;
    }

    [Serializable]
    internal sealed class BridgePoseDef
    {
        public float[] pos;
        public float[] rot;
    }

    [Serializable]
    internal sealed class BridgeEscortSlotDef
    {
        public int slot;
        public float[] pos;
        public float[] lookAt;
    }

    [Serializable]
    internal sealed class BridgeRealtimeLightDef
    {
        public string name;
        public string type = "point";
        public float[] pos;
        public float[] fwd;
        public float[] color;
        public float intensity = 1f;
        public float range = 8f;
        public float outerAngle = 90f;
        public float innerAngle = 45f;
    }

    internal sealed class BridgeCameraLightingGuard : MonoBehaviour
    {
        public BridgeCameraLightingGuard(IntPtr ptr) : base(ptr) { }
        public BridgeSceneStage Owner;
        private Vector4 _prevMainLightPos;
        private Vector4 _prevMainLightCol;
        private Vector4 _prevAddCount;

        internal static readonly int MainLightPosId = Shader.PropertyToID("_MainLightPosition");
        internal static readonly int MainLightColId = Shader.PropertyToID("_MainLightColor");
        internal static readonly int AddCountId = Shader.PropertyToID("_AdditionalLightsCount");
        internal static readonly int AddPosId = Shader.PropertyToID("_AdditionalLightsPosition");
        internal static readonly int AddColId = Shader.PropertyToID("_AdditionalLightsColor");
        internal static readonly int AddAttenId = Shader.PropertyToID("_AdditionalLightsAttenuation");
        internal static readonly int AddSpotId = Shader.PropertyToID("_AdditionalLightsSpotDir");

        private void OnPreCull()
        {
            if (Owner == null) return;
            _prevMainLightPos = Shader.GetGlobalVector(MainLightPosId);
            _prevMainLightCol = Shader.GetGlobalVector(MainLightColId);
            _prevAddCount = Shader.GetGlobalVector(AddCountId);

            Owner.UploadLightsToGlobalRegisters(includeBoxProjection: true);
            Owner.PlanarReflection?.RenderForStageCamera(Owner.StageCamera);
            Owner.UpdateContact();
            // Re-assert box-projected global registers in case any nested callback modified globals
            Owner.UploadLightsToGlobalRegisters(includeBoxProjection: true);
        }

        private void OnPostRender()
        {
            Shader.SetGlobalVector(MainLightPosId, _prevMainLightPos);
            Shader.SetGlobalVector(MainLightColId, _prevMainLightCol);
            Shader.SetGlobalVector(AddCountId, _prevAddCount);
        }
    }

    internal sealed partial class BridgeSceneStage : MonoBehaviour
    {
        public BridgeSceneStage(IntPtr ptr) : base(ptr) { }
        public const int BridgeLayer = 28;
        public const string FollowPmcKey = "$follow_pmc";
        private const BindingFlags AllFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int RmoTexId = Shader.PropertyToID("_RMOTex");
        private static readonly int DissolveTexId = Shader.PropertyToID("_DissolveTex");
        private static readonly int RampMapId = Shader.PropertyToID("_RampMap");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int RmoTexStId = Shader.PropertyToID("_RMOTex_ST");
        private static readonly int BumpMapStId = Shader.PropertyToID("_BumpMap_ST");
        private static readonly int DissolveTexStId = Shader.PropertyToID("_DissolveTex_ST");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int FinalTintId = Shader.PropertyToID("_FinalTint");
        private static readonly int EmissiveIntensityId = Shader.PropertyToID("_EmissiveIntensity");
        private static readonly int AoeSelectColorId = Shader.PropertyToID("_AoeSelectColor");
        private static readonly int DissolveIntensityId = Shader.PropertyToID("_DissolveIntensity");
        private static readonly int EnableHoloScanId = Shader.PropertyToID("_EnableHolographicScanline");
        private static readonly int HoloIntensityId = Shader.PropertyToID("_HolographicIntensity");
        private static readonly int HoloColorId = Shader.PropertyToID("_HolographicColor");
        private static readonly int HoloWidthId = Shader.PropertyToID("_HolographicWidth");
        private static readonly int TutorialColorId = Shader.PropertyToID("_TutorialColor");
        private static readonly int ConcealLerpId = Shader.PropertyToID("_ConcealLerp");
        private static readonly int TutorialId = Shader.PropertyToID("_Tutorial");
        private static readonly int OnHitColorId = Shader.PropertyToID("_OnHitColor");
        private static readonly int UseRampMapId = Shader.PropertyToID("_UseRampMap");
        private static readonly int UseGiFlattenId = Shader.PropertyToID("_UseGIFlatten");

        private ManualLogSource _log;
        private string _assetsDir;
        private AssetBundle _shaderBundle;
        private bool _ownsShaderBundle;
        private Material _alphaSealMat;
        private Mesh _alphaSealQuadMesh;
        private readonly RenderTexture[] _bloomPyramidRts = new RenderTexture[9];
        private readonly RenderTexture[] _frostedBlurRts = new RenderTexture[3];
        private readonly List<Material> _bloomMaterials = new List<Material>(12);
        private RenderTexture _bridgeProbeCubemap;
        private CommandBuffer _afterEverythingCmd;
        private CommandBuffer _lightGlobalsCmd;
        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4> _gpuLightPosBuf;
        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4> _gpuLightColBuf;
        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4> _gpuLightAttenBuf;
        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4> _gpuLightSpotBuf;
        private Canvas _hostUiCanvas;
        private int _lockedRenderW;
        private int _lockedRenderH;
        private int _pendingResizeW;
        private int _pendingResizeH;
        private int _pendingResizeStableFrames;
        public event Action<RenderTexture> OnDisplayTextureChanged;
        private readonly Dictionary<string, Shader> _shaders = new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Cubemap> _cubemaps = new Dictionary<string, Cubemap>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ReflectionProbe> _bridgeProbes = new List<ReflectionProbe>();
        private bool _hasNativeBc6hProbes;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private List<Mesh> _finalizeStaticMeshes;
        private readonly List<Material> _materials = new List<Material>();
        private readonly List<ParticleSystem> _vfxParticles = new List<ParticleSystem>();
        private readonly List<BridgeFloorMaterialEntry> _floorMaterials = new List<BridgeFloorMaterialEntry>();

        private Texture2D _whiteTex;
        private Texture2D _flatBumpTex;
        private Texture2D _midGreyTex;
        private Texture2D _softParticleTex;
        private BoxCollider _holoClickCollider;
        private MeshRenderer _skyDomeRenderer;
        private ReflectionProbe _bridgeProbe;

        public BridgeManifest Manifest { get; private set; }
        public GameObject StageRoot { get; private set; }
        public Camera StageCamera { get; private set; }
        public RenderTexture StageRenderTexture { get; private set; }
        public RenderTexture StageDisplayTexture { get; private set; }
        private RenderTextureDescriptor _displayDescriptor;
        private int _displayAniso;
        private float _displayMipBias;
        public RenderTexture StageFrostedBlurTexture => _frostedBlurRts[2] != null ? _frostedBlurRts[2] : StageDisplayTexture;
        public BridgePlanarReflection PlanarReflection { get; private set; }
        public bool IsLoaded { get; private set; }

        public Vector4 MainLightDirVec { get; private set; } = new Vector4(0.7714f, 0.6018f, 0.2067f, 1f);
        public Vector4 MainLightColorVec { get; private set; } = new Vector4(0.94f, 0.95f, 0.95f, 1f);
        public int GpuLightCount { get; private set; }
        public readonly Vector4[] GpuLightPos = new Vector4[32];
        public readonly Vector4[] GpuLightCol = new Vector4[32];
        public readonly Vector4[] GpuLightAtten = new Vector4[32];
        public readonly Vector4[] GpuLightSpot = new Vector4[32];
        private Vector4 _boxProjProbePos;
        private Vector4 _boxProjMin;
        private Vector4 _boxProjMax;

        private Vector3 _bridgeCamLocalPos;
        private Quaternion _bridgeCamLocalRot;
        private float _bridgeCamFov = 48.6f;

        private Vector3 _holoCamLocalPos;
        private Quaternion _holoCamLocalRot;
        private float _holoCamFov = 42.0f;
        private Vector3 _holoTableLocalCenter;

        public bool IsHoloModeTarget { get; private set; }
        public float HoloFlightProgress { get; private set; }
        public bool IsHoloMapSettled => IsHoloModeTarget && HoloFlightProgress >= 0.94f;

        private readonly Dictionary<string, Vector3> _sectorTableLocalOffsets = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);

        private sealed class SpawnedDollActor
        {
            internal AdjutantGaze Sight;
            internal StandingPose Stance;
            internal ResidentIdle Resident;
            public string ChoiceId;
            public int Anchor=-1;
            public bool AtTable=>Anchor>=0;
            public MapPost Post;
            public GameObject Root;
            public int OwnerBodyId;
            internal object Catalog,Variant;
            public object RigInstance;
            internal object WardrobePack;
            internal readonly SkinnedMeshRenderer[] Slots = new SkinnedMeshRenderer[3];
            private IDisposable _residentSkin;
            private bool _usingResident;
            internal Mesh BaseFaceMesh;
            private Mesh _residentFaceMesh;

            // Both StepPose and the idle expression run before the contact take's
            // own guard. Only the original head and its active skin clone can use
            // the cached channel indices, even if a replacement has the same count.
            internal bool HasCurrentFace()
            {
                var expected = _residentSkin == null ? BaseFaceMesh : _residentFaceMesh;
                return HeadRenderer && expected && FaceWeights != null &&
                    HeadRenderer.sharedMesh == expected && expected.blendShapeCount == FaceWeights.Length;
            }

            // A keyed resident clip takes ownership of the source joints after
            // StepPose. Bind at that boundary for both the adjutant and crew.
            // Switching the clip off must restore the simulated palette.
            internal void SetResidentSkin(bool enabled)
            {
                if (enabled == _usingResident) return;
                _usingResident = enabled;
                if (!enabled)
                {
                    _residentSkin?.Dispose();
                    _residentSkin = null;
                    _residentFaceMesh = null;
                    return;
                }
                try
                {
                    var bind = WardrobePack?.GetType().GetMethod("BindResidentSkin", AllFlags);
                    _residentSkin = bind?.Invoke(WardrobePack, new object[] { RigInstance, Slots, FaceWeights }) as IDisposable;
                    if (_residentSkin != null && HeadRenderer) _residentFaceMesh = HeadRenderer.sharedMesh;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[Bridge] Resident bindings unavailable for " + ChoiceId + ": " + ex.GetBaseException().Message);
                }
            }
            internal Transform[] Joints;
            internal Dictionary<string,int> JointIndex;
            public MethodInfo PoseMethod;
            public PropertyInfo AnimTimeProp;
            public object MotionInstance;
            public MethodInfo ApplyFacialEngineMethod;
            public MethodInfo FallbackApplyExprMethod;
            public SkinnedMeshRenderer HeadRenderer;
            public float[] FaceWeights;
            public readonly List<Tuple<object, SkinnedMeshRenderer>> RegisteredLayers = new List<Tuple<object, SkinnedMeshRenderer>>();
            private readonly object[] _poseArgs = new object[] { false, false, true, false, false, true, false, 0f };

            public void StepPose(bool skipSecondary = false, bool halfRateSecondary = false)
            {
                if (RigInstance == null || PoseMethod == null || Root == null || !Root.activeInHierarchy) return;
                try
                {
                    // CRITICAL FIX: fullBody = false!
                    // 1) Engages ApplyNaturalUnarmedArms -> lowers both arms & all 30 fingers naturally (ZERO invisible air-rifles!).
                    // 2) Runs SecondaryPhysics.Step() with body/glute collision capsules (tiered 60Hz / 30Hz / passive idle via PerformanceProfile).
                    _poseArgs[4] = skipSecondary;
                    _poseArgs[6] = halfRateSecondary;
                    PoseMethod.Invoke(RigInstance, _poseArgs);

                    if (MotionInstance != null && AnimTimeProp != null &&
                        HasCurrentFace())
                    {
                        float animTime = (float)AnimTimeProp.GetValue(RigInstance, null);
                        if (ApplyFacialEngineMethod != null)
                        {
                            ApplyFacialEngineMethod.Invoke(null, new object[]
                            {
                                MotionInstance, HeadRenderer, true, false, animTime, FaceWeights,
                                OwnerBodyId, "elmo_bridge", ChoiceId, null, false, true
                            });
                        }
                        else if (FallbackApplyExprMethod != null)
                        {
                            FallbackApplyExprMethod.Invoke(MotionInstance, new object[]
                            {
                                HeadRenderer, animTime, true, FaceWeights, false
                            });
                        }
                    }
                }
                catch { }
            }

            public void DestroyActor()
            {
                Catalog=Variant=null;
                if(Root)Root.SetActive(false);
                Post?.Release();
                foreach (var reg in RegisteredLayers)
                {
                    try
                    {
                        var unreg = reg.Item1.GetType().GetMethod("Unregister", AllFlags);
                        unreg?.Invoke(reg.Item1, new object[] { reg.Item2 });
                    }
                    catch { }
                }
                RegisteredLayers.Clear();
                SetResidentSkin(false);
                WardrobePack = null;
                if (RigInstance is IDisposable disp)
                {
                    try { disp.Dispose(); } catch { }
                }
                RigInstance = null;
                if (Root != null) Destroy(Root);
                Root = null;
            }
        }

        private SpawnedDollActor _adjutantActor;
        private readonly SpawnedDollActor[] _escortActors = new SpawnedDollActor[4];
        private float _nextActorSyncTime;
        private string _activeAdjutantDisplayName = "闪电";

        private Type _daType;
        private Type _echelonSettingsType;
        private Type _facialEngineType;

        public string ActiveAdjutantDisplayName => _activeAdjutantDisplayName;

        public sealed class CharacterOptionItem
        {
            public string ChoiceId;
            public string CharacterName;
            public string DisplayLabel;
            public string RoleId;
            public string CardId;
        }

        public bool Initialize(string pluginDir, ManualLogSource log)
        {
            _log = log;
            _assetsDir = Path.Combine(pluginDir, "Assets");
            string manifestPath = Path.Combine(_assetsDir, "bridge_manifest.json");
            string scenePath = Path.Combine(_assetsDir, "bridge_command_room.elmoscn");
            string shaderPath = Path.Combine(_assetsDir, "gfl2-mainmenu-bridge-shaders.bundle");

            if (!File.Exists(manifestPath) || !File.Exists(scenePath) || !File.Exists(shaderPath))
            {
                _log?.LogError($"[ElmoMainMenu] Missing bridge 3D assets in {_assetsDir}");
                return false;
            }

            try
            {
                Manifest = Il2CppBridge.DeserializeJson<BridgeManifest>(File.ReadAllText(manifestPath));
                CreateFallbackTextures();

                _shaderBundle = AssetBundle.LoadFromFile(shaderPath);
                if (_shaderBundle != null)
                {
                    _ownsShaderBundle = true;
                    foreach (var sh in Il2CppBridge.LoadAllShaders(_shaderBundle))
                    {
                        if (sh != null && !string.IsNullOrEmpty(sh.name))
                            _shaders[sh.name] = sh;
                    }
                }
                else
                {
                    _ownsShaderBundle = false;
                    foreach (var ab in Il2CppBridge.TryGetAllLoadedAssetBundles())
                    {
                        if (ab == null) continue;
                        foreach (var sh in Il2CppBridge.LoadAllShaders(ab))
                        {
                            if (sh != null && !string.IsNullOrEmpty(sh.name) && sh.name.StartsWith("ElmoLounge/", StringComparison.OrdinalIgnoreCase))
                                _shaders[sh.name] = sh;
                        }
                        if (_shaders.Count > 0) break;
                    }
                }

                StageRoot = new GameObject("GFL2_ElmoCommandBridgeStage");
                DontDestroyOnLoad(StageRoot);
                StageRoot.layer = BridgeLayer;
                StageRoot.transform.position = ToVec3(Manifest.stageWorldOffset, new Vector3(0f, -450f, 0f));

                BuildCameraAndLighting();
                BuildReflectionProbeComponent();
                EnsureStageRenderTexture();
                LoadBridgeBinaryScene(scenePath);
                BuildSkyDome();
                CalibrateBridgeWindows();
                ApplyDockLighting();
                SetLayerRecursively(StageRoot.transform, BridgeLayer);
                AttachContact();

                BakeReflectionProbeAndInitPlanarFloor();
                FinalizeStaticBridgeMeshes();

                IsLoaded = true;
                _portraitOwner=this;
                bool hasBloom = _shaders.ContainsKey("ElmoLounge/BridgePostBloom") && _bloomPyramidRts[0] != null;
                bool hasFwdProbe = (_hasNativeBc6hProbes && _bridgeProbes.Count > 0) || (_bridgeProbeCubemap != null && _bridgeProbe != null && _bridgeProbe.mode == ReflectionProbeMode.Custom);
                _log?.LogInfo($"[ElmoMainMenu] Loaded Command Bridge v{Plugin.PluginVersion} ({_meshes.Count} meshes, {_materials.Count} mats, {_textures.Count} tex, {_cubemaps.Count} BC6H cubes across {_bridgeProbes.Count} probes, {_vfxParticles.Count} live ParticleSystems, {_floorMaterials.Count} planar floor mats, fwdProbe={hasFwdProbe}, postBloom={hasBloom}).");
                return true;
            }
            catch (Exception ex)
            {
                _log?.LogError("[ElmoMainMenu] Failed loading 3D Command Bridge: " + ex);
                return false;
            }
        }

        private void CreateFallbackTextures()
        {
            _whiteTex = MakeSolidTex(Color.white, false);
            _midGreyTex = MakeSolidTex(new Color(0.5f, 0.5f, 0.5f, 0.5f), true);
            _flatBumpTex = MakeSolidTex(new Color(0.5f, 0.5f, 1.0f, 0.5f), true);
            _softParticleTex = BridgeVfxBuilder.BuildSoftParticleDotTexture();
        }

        private static Texture2D MakeSolidTex(Color c, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            t.SetPixels(new[] { c, c, c, c });
            t.Apply(false, true);
            return t;
        }

        public RenderTexture EnsureStageRenderTexture()
        {
            int cw = 0, ch = 0;
            if (_hostUiCanvas != null)
            {
                Rect pr = _hostUiCanvas.pixelRect;
                if (pr.width >= 640f && pr.height >= 360f)
                {
                    cw = Mathf.RoundToInt(pr.width);
                    ch = Mathf.RoundToInt(pr.height);
                }
            }

            int candW = Mathf.Max(640, Mathf.Max(Screen.width, cw));
            int candH = Mathf.Max(360, Mathf.Max(Screen.height, ch));

            // CRITICAL EFT DLSS/SSAA ANTI-THRASH GUARD:
            // EFT's SSAA/DLSS toggles Screen.width & UI camera pixelRect between internal scale (e.g. 2160x1215)
            // and native swapchain (2560x1440) within the frame loop. Ratchet immediately upward to full native
            // resolution, and only downsize if a genuinely smaller resolution persists stably for >= 30 frames!
            if (_lockedRenderW == 0 || candW > _lockedRenderW || candH > _lockedRenderH)
            {
                _lockedRenderW = Mathf.Max(_lockedRenderW, candW);
                _lockedRenderH = Mathf.Max(_lockedRenderH, candH);
                _pendingResizeStableFrames = 0;
            }
            else if (candW < _lockedRenderW || candH < _lockedRenderH)
            {
                // Ignore typical DLSS/FSR internal scaling ratios (0.50x..0.99x of _lockedRenderW)
                bool likelyDlssInternal = candW >= (_lockedRenderW / 2) &&
                                          Mathf.Abs((candW / (float)candH) - (_lockedRenderW / (float)_lockedRenderH)) < 0.03f;
                if (!likelyDlssInternal)
                {
                    if (candW == _pendingResizeW && candH == _pendingResizeH)
                    {
                        _pendingResizeStableFrames++;
                        if (_pendingResizeStableFrames >= 30)
                        {
                            _lockedRenderW = candW;
                            _lockedRenderH = candH;
                            _pendingResizeStableFrames = 0;
                        }
                    }
                    else
                    {
                        _pendingResizeW = candW;
                        _pendingResizeH = candH;
                        _pendingResizeStableFrames = 1;
                    }
                }
            }

            int displayW = Mathf.Max(640, _lockedRenderW);
            int displayH = Mathf.Max(360, _lockedRenderH);
            // The scene and adjutant share depth. Give them a common subpixel
            // grid, but keep the final HUD and the glow/blur radii in display units.
            ReadStageBudget(out float budget, out float minScale, out float maxScale);
            float limit = SystemInfo.maxTextureSize / (float)Mathf.Max(displayW, displayH);
            float factor = Mathf.Clamp(Mathf.Min(limit, Mathf.Sqrt(budget / ((float)displayW * displayH))), minScale, maxScale);
            int w = Mathf.Max(320, Mathf.RoundToInt(displayW * factor));
            int h = Mathf.Max(180, Mathf.RoundToInt(displayH * factor));
            float postScale = factor < 1f ? factor : Mathf.Clamp(2688f / displayW, 1f, 1.4f);

            bool needBloom = _shaders.TryGetValue("ElmoLounge/BridgePostBloom", out var existingBloomSh) && existingBloomSh != null;
            bool bloomReady = !needBloom || (_bloomPyramidRts[0] != null && _bloomPyramidRts[0].IsCreated() &&
                                             _frostedBlurRts[2] != null && _frostedBlurRts[2].IsCreated());
            if (StageRenderTexture != null && StageDisplayTexture != null &&
                StageRenderTexture.width == w && StageRenderTexture.height == h &&
                StageDisplayTexture.width == displayW && StageDisplayTexture.height == displayH &&
                bloomReady && _afterEverythingCmd != null)
            {
                return StageDisplayTexture;
            }

            // Hiding releases the resolve command and HDR storage, but the HUD keeps
            // the last resolved image. Only reuse that live, unmodified display.
            var oldDispRt = StageDisplayTexture;
            bool reuseDisplay = _afterEverythingCmd == null && oldDispRt != null && oldDispRt.IsCreated() &&
                oldDispRt.width == displayW && oldDispRt.height == displayH &&
                oldDispRt.descriptor.Equals(_displayDescriptor) &&
                oldDispRt.filterMode == FilterMode.Bilinear && oldDispRt.wrapModeU == TextureWrapMode.Clamp &&
                oldDispRt.wrapModeV == TextureWrapMode.Clamp && oldDispRt.anisoLevel == _displayAniso &&
                oldDispRt.mipMapBias == _displayMipBias;
            if (StageCamera != null)
            {
                if (_afterEverythingCmd != null)
                    StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
                StageCamera.targetTexture = null;
            }
            if (_afterEverythingCmd != null)
            {
                _afterEverythingCmd.Release();
                _afterEverythingCmd = null;
            }
            if (_lightGlobalsCmd != null)
            {
                _lightGlobalsCmd.Release();
                _lightGlobalsCmd = null;
            }
            _gpuLightPosBuf = null;
            _gpuLightColBuf = null;
            _gpuLightAttenBuf = null;
            _gpuLightSpotBuf = null;
            // The immutable clip-space quad is independent of the target size.
            // RebuildAfterEverythingResolveCommandBuffer creates it on first use.
            var oldHdrRt = StageRenderTexture;
            ReleaseBloomPyramidResources();

            StageRenderTexture = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR)
            {
                name = "ElmoBridgeStageHDR_RT",
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            StageRenderTexture.Create();

            if (!reuseDisplay)
            {
                StageDisplayTexture = new RenderTexture(displayW, displayH, 0, RenderTextureFormat.ARGB32)
                {
                    name = "ElmoBridgeStageOpaqueDisplay_RT",
                    antiAliasing = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                StageDisplayTexture.Create();
                _displayDescriptor = StageDisplayTexture.descriptor;
                _displayAniso = StageDisplayTexture.anisoLevel;
                _displayMipBias = StageDisplayTexture.mipMapBias;
            }

            if (_shaders.TryGetValue("ElmoLounge/BridgePostBloom", out var bloomSh) && bloomSh != null)
            {
                int w0 = Mathf.Clamp(Mathf.RoundToInt(displayW * postScale) / 2, 16, Mathf.Max(16, w / 2));
                int h0 = Mathf.Clamp(Mathf.RoundToInt(displayH * postScale) / 2, 16, Mathf.Max(16, h / 2));
                int w1 = Mathf.Max(8, w0 / 2), h1 = Mathf.Max(8, h0 / 2);
                int w2 = Mathf.Max(4, w1 / 2), h2 = Mathf.Max(4, h1 / 2);
                int w3 = Mathf.Max(2, w2 / 2), h3 = Mathf.Max(2, h2 / 2);

                _bloomPyramidRts[0] = CreateBloomRt("ElmoBridgeBloom_Down0", w0, h0);
                _bloomPyramidRts[1] = CreateBloomRt("ElmoBridgeBloom_Down1", w1, h1);
                _bloomPyramidRts[2] = CreateBloomRt("ElmoBridgeBloom_Down2", w2, h2);
                _bloomPyramidRts[3] = CreateBloomRt("ElmoBridgeBloom_Down3", w3, h3);
                _bloomPyramidRts[4] = CreateBloomRt("ElmoBridgeBloom_Up2", w2, h2);
                _bloomPyramidRts[5] = CreateBloomRt("ElmoBridgeBloom_Up1", w1, h1);
                _bloomPyramidRts[6] = CreateBloomRt("ElmoBridgeBloom_Up0", w0, h0);

                _bloomPyramidRts[7] = CreateBloomRt("ElmoBridgeBloom_Down4", Mathf.Max(1,w3/2), Mathf.Max(1,h3/2));
                _bloomPyramidRts[8] = CreateBloomRt("ElmoBridgeBloom_Up3", w3,h3);

                _frostedBlurRts[0] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Down0", w0, h0);
                _frostedBlurRts[1] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Down1", w1, h1);
                _frostedBlurRts[2] = CreateFrostedDisplayRt("ElmoBridgeFrosted_Blur", w2, h2);
            }

            if (StageCamera != null)
            {
                StageCamera.targetTexture = StageRenderTexture;
                RebuildAfterEverythingResolveCommandBuffer();
            }

            // Notify UI RawImage subscribers synchronously BEFORE destroying oldDispRt so RawImage NEVER
            // sees a destroyed texture (s_WhiteTexture) regardless of MonoBehaviour.Update() execution order!
            OnDisplayTextureChanged?.Invoke(StageDisplayTexture);

            if (oldHdrRt != null)
            {
                if (oldHdrRt.IsCreated()) oldHdrRt.Release();
                Destroy(oldHdrRt);
            }
            if (!reuseDisplay && oldDispRt != null)
            {
                oldDispRt.Release();
                Destroy(oldDispRt);
            }

            return StageDisplayTexture;
        }

        private static RenderTexture CreateBloomRt(string rtName, int rw, int rh)
        {
            var rt = new RenderTexture(rw, rh, 0, RenderTextureFormat.DefaultHDR)
            {
                name = rtName,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            rt.Create();
            return rt;
        }

        private static RenderTexture CreateFrostedDisplayRt(string rtName, int rw, int rh)
        {
            var rt = new RenderTexture(rw, rh, 0, RenderTextureFormat.ARGB32)
            {
                name = rtName,
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            rt.Create();
            return rt;
        }

        private void ReleaseBloomPyramidResources()
        {
            for (int i = 0; i < _bloomMaterials.Count; i++)
            {
                if (_bloomMaterials[i] != null)
                    Destroy(_bloomMaterials[i]);
            }
            _bloomMaterials.Clear();

            for (int i = 0; i < _bloomPyramidRts.Length; i++)
            {
                if (_bloomPyramidRts[i] != null)
                {
                    _bloomPyramidRts[i].Release();
                    Destroy(_bloomPyramidRts[i]);
                    _bloomPyramidRts[i] = null;
                }
            }

            for (int i = 0; i < _frostedBlurRts.Length; i++)
            {
                if (_frostedBlurRts[i] != null)
                {
                    _frostedBlurRts[i].Release();
                    Destroy(_frostedBlurRts[i]);
                    _frostedBlurRts[i] = null;
                }
            }
        }

        private Material CreateConfiguredBloomPassMat(
            Shader bloomShader,
            string matName,
            Texture baseTex,
            Texture secondaryTex,
            int dstW,
            int dstH,
            Vector4 paramsVec)
        {
            var m = new Material(bloomShader)
            {
                name = matName,
                hideFlags = HideFlags.HideAndDontSave
            };
            m.SetTexture(BaseMapId, baseTex);
            m.SetVector(BaseMapStId, new Vector4(1f / Mathf.Max(1, baseTex.width), 1f / Mathf.Max(1, baseTex.height), 0f, 0f));
            if (secondaryTex != null)
            {
                m.SetTexture(BumpMapId, secondaryTex);
                m.SetVector(BumpMapStId, new Vector4(1f / Mathf.Max(1, secondaryTex.width), 1f / Mathf.Max(1, secondaryTex.height), 0f, 0f));
            }
            else
            {
                m.SetTexture(BumpMapId, _whiteTex);
                m.SetVector(BumpMapStId, new Vector4(1f, 1f, 0f, 0f));
            }
            m.SetTexture(RmoTexId, _whiteTex);
            m.SetTexture(DissolveTexId, _whiteTex);
            m.SetTexture(RampMapId, _whiteTex);
            m.SetVector(FinalTintId, new Vector4(1f / Mathf.Max(1, dstW), 1f / Mathf.Max(1, dstH), 0f, 0f));
            m.SetVector(BaseColorId, paramsVec);
            m.SetFloat(ConcealLerpId, 0f);
            _bloomMaterials.Add(m);
            return m;
        }

        private void RebuildAfterEverythingResolveCommandBuffer()
        {
            if (StageCamera == null || StageRenderTexture == null || StageDisplayTexture == null) return;

            if (_alphaSealQuadMesh == null)
            {
                // Populate all 7 vertex streams (POSITION0, NORMAL0, COLOR0, TEXCOORD0..2, TANGENT0)
                // so D3D11 Input Assembler matches VS_Main's 7-channel ISGN with zero IA warnings!
                _alphaSealQuadMesh = new Mesh { name = "ElmoPostProcessQuad", hideFlags = HideFlags.HideAndDontSave };
                _alphaSealQuadMesh.vertices = new[]
                {
                    new Vector3(-1.5f, -1.5f, 0f),
                    new Vector3(-1.5f,  1.5f, 0f),
                    new Vector3( 1.5f,  1.5f, 0f),
                    new Vector3( 1.5f, -1.5f, 0f)
                };
                _alphaSealQuadMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
                _alphaSealQuadMesh.tangents = new[]
                {
                    new Vector4(1f, 0f, 0f, 1f),
                    new Vector4(1f, 0f, 0f, 1f),
                    new Vector4(1f, 0f, 0f, 1f),
                    new Vector4(1f, 0f, 0f, 1f)
                };
                _alphaSealQuadMesh.colors = new[]
                {
                    new Color(0f, 0f, 0f, 1f),
                    new Color(0f, 0f, 0f, 1f),
                    new Color(0f, 0f, 0f, 1f),
                    new Color(0f, 0f, 0f, 1f)
                };
                var quadUvs = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(1f, 0f)
                };
                _alphaSealQuadMesh.uv = quadUvs;
                _alphaSealQuadMesh.uv2 = quadUvs;
                _alphaSealQuadMesh.uv3 = quadUvs;
                _alphaSealQuadMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                _alphaSealQuadMesh.UploadMeshData(true);
            }

            BindContactPass();
            if (_afterEverythingCmd == null)
            {
                _afterEverythingCmd = new CommandBuffer { name = "ElmoBridge.PostBloomAndOpaqueDisplayRT" };
                EnsureProjectionShadow();
                StageCamera.AddCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
            }
            else
            {
                _afterEverythingCmd.Clear();
            }

            // CRITICAL TIMING: CameraEvent.AfterEverything runs strictly AFTER CharacterWardrobe NativeLayer's
            // CameraEvent.AfterImageEffects (Present) composites the full-color GFL2 Studio dolls onto StageRenderTexture,
            // and never mutates RenderTexture.active in C#!
            bool canUseBloom = _shaders.TryGetValue("ElmoLounge/BridgePostBloom", out var bloomSh) &&
                               bloomSh != null &&
                               _bloomPyramidRts[0] != null &&
                               _bloomPyramidRts[6] != null;

            if (canUseBloom)
            {
                for (int i = 0; i < _bloomMaterials.Count; i++)
                    if (_bloomMaterials[i] != null) Destroy(_bloomMaterials[i]);
                _bloomMaterials.Clear();

                var down4 = _bloomPyramidRts[7];
                var up3 = _bloomPyramidRts[8];
                var down0 = _bloomPyramidRts[0];
                var down1 = _bloomPyramidRts[1];
                var down2 = _bloomPyramidRts[2];
                var down3 = _bloomPyramidRts[3];
                var up2 = _bloomPyramidRts[4];
                var up1 = _bloomPyramidRts[5];
                var up0 = _bloomPyramidRts[6];

                Matrix4x4 ortho = Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f);
                _afterEverythingCmd.SetViewProjectionMatrices(Matrix4x4.identity, ortho);
                var scene = StageRenderTexture;
                var mDown0 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Prefilter0", scene, null, down0.width, down0.height, new Vector4(0.94f, 0.08f, 1f, 1f));
                var mDown1 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Down1", down0, null, down1.width, down1.height, Vector4.one);
                var mDown2 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Down2", down1, null, down2.width, down2.height, Vector4.one);
                var mDown3 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Down3", down2, null, down3.width, down3.height, Vector4.one);

                var mDown4 = CreateConfiguredBloomPassMat(bloomSh,"Bloom_Down4",down3,null,down4.width,down4.height,Vector4.one);
                var mUp3 = CreateConfiguredBloomPassMat(bloomSh,"Bloom_Up3",down4,down3,up3.width,up3.height,new Vector4(0f,0f,1.35f,0.74f));
                var mUp2 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Up2", up3, down2, up2.width, up2.height, new Vector4(0f, 0f, 1.35f, 0.82f));
                var mUp1 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Up1", up2, down1, up1.width, up1.height, new Vector4(0f, 0f, 1.35f, 0.78f));
                var mUp0 = CreateConfiguredBloomPassMat(bloomSh, "Bloom_Up0", up1, down0, up0.width, up0.height, new Vector4(0f, 0f, 1.30f, 0.75f));

                var mComp = CreateConfiguredBloomPassMat(bloomSh, "Bloom_CompositeOpaque", scene, up0, StageDisplayTexture.width, StageDisplayTexture.height, new Vector4(0.94f, 0.08f, 1f, 0.24f));

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(down0));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mDown0, 0, 0);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(down1));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mDown1, 0, 1);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(down2));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mDown2, 0, 1);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(down3));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mDown3, 0, 1);

                _afterEverythingCmd.SetRenderTarget(down4);
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mDown4, 0, 1);
                _afterEverythingCmd.SetRenderTarget(up3);
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mUp3, 0, 2);
                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(up2));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mUp2, 0, 2);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(up1));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mUp1, 0, 2);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(up0));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mUp0, 0, 2);

                _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(StageDisplayTexture));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mComp, 0, 3);
                if (_projectionMultiply != null)
                    _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, _projectionMultiply, 0, 2);

                RecordOpticScatter();

                // Live 3-octave 13-tap Gaussian/Tent Frosted-Glass Blur RT (1/8 res, ~8.5px kernel at 1440p) for V4 frosted UI panels!
                if (_frostedBlurRts[0] != null && _frostedBlurRts[1] != null && _frostedBlurRts[2] != null)
                {
                    var f0 = _frostedBlurRts[0];
                    var f1 = _frostedBlurRts[1];
                    var f2 = _frostedBlurRts[2];
                    var mf0 = CreateConfiguredBloomPassMat(bloomSh, "Frosted_Down0", StageDisplayTexture, null, f0.width, f0.height, Vector4.one);
                    var mf1 = CreateConfiguredBloomPassMat(bloomSh, "Frosted_Down1", f0, null, f1.width, f1.height, Vector4.one);
                    var mf2 = CreateConfiguredBloomPassMat(bloomSh, "Frosted_Blur", f1, null, f2.width, f2.height, Vector4.one);

                    _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(f0));
                    _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mf0, 0, 1);
                    _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(f1));
                    _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mf1, 0, 1);
                    _afterEverythingCmd.SetRenderTarget(new RenderTargetIdentifier(f2));
                    _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, mf2, 0, 1);
                }
                return;
            }

            if (_alphaSealMat == null)
            {
                var sh = Shader.Find("Hidden/Internal-Colored");
                if (sh != null)
                {
                    _alphaSealMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                    _alphaSealMat.SetInt("_SrcBlend", (int)BlendMode.One);
                    _alphaSealMat.SetInt("_DstBlend", (int)BlendMode.One);
                    _alphaSealMat.SetInt("_Cull", (int)CullMode.Off);
                    _alphaSealMat.SetInt("_ZWrite", 0);
                    _alphaSealMat.SetInt("_ZTest", (int)CompareFunction.Always);
                    if (_alphaSealMat.HasProperty("_Color"))
                        _alphaSealMat.SetColor("_Color", new Color(0f, 0f, 0f, 1f));
                }
            }

            var srcId = new RenderTargetIdentifier(StageRenderTexture);
            var dstId = new RenderTargetIdentifier(StageDisplayTexture);
            _afterEverythingCmd.Blit(srcId, dstId);
            if (_alphaSealMat != null && _alphaSealQuadMesh != null)
            {
                _afterEverythingCmd.SetRenderTarget(dstId);
                _afterEverythingCmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f));
                _afterEverythingCmd.DrawMesh(_alphaSealQuadMesh, Matrix4x4.identity, _alphaSealMat, 0, 0);
            }
        }

        internal void UploadLightsToGlobalRegisters(bool includeBoxProjection)
        {
            if (includeBoxProjection)
            {
                GpuLightPos[30] = _boxProjProbePos;
                GpuLightCol[30] = _boxProjMin;
                GpuLightAtten[30] = _boxProjMax;
            }
            else
            {
                GpuLightPos[30] = Vector4.zero;
                GpuLightCol[30] = Vector4.zero;
                GpuLightAtten[30] = Vector4.zero;
            }

            // Unity 6 IL2CPP strips Shader.SetGlobalVectorArrayImpl_Injected, while
            // CommandBuffer.SetGlobalVectorArray and Graphics.ExecuteCommandBuffer are unstripped native methods.
            if (_lightGlobalsCmd == null)
                _lightGlobalsCmd = new CommandBuffer { name = "ElmoBridge.LightGlobals" };
            int len = GpuLightPos.Length;
            if (_gpuLightPosBuf == null || _gpuLightPosBuf.Length != len)
            {
                _gpuLightPosBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(len);
                _gpuLightColBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(len);
                _gpuLightAttenBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(len);
                _gpuLightSpotBuf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(len);
            }
            for (int i = 0; i < len; i++)
            {
                _gpuLightPosBuf[i] = GpuLightPos[i];
                _gpuLightColBuf[i] = GpuLightCol[i];
                _gpuLightAttenBuf[i] = GpuLightAtten[i];
                _gpuLightSpotBuf[i] = GpuLightSpot[i];
            }
            _lightGlobalsCmd.Clear();
            _lightGlobalsCmd.SetGlobalVector(BridgeCameraLightingGuard.MainLightPosId, MainLightDirVec);
            _lightGlobalsCmd.SetGlobalVector(BridgeCameraLightingGuard.MainLightColId, MainLightColorVec);
            _lightGlobalsCmd.SetGlobalVector(BridgeCameraLightingGuard.AddCountId, new Vector4(GpuLightCount, 0f, 0f, 0f));
            _lightGlobalsCmd.SetGlobalVectorArray(BridgeCameraLightingGuard.AddPosId, _gpuLightPosBuf);
            _lightGlobalsCmd.SetGlobalVectorArray(BridgeCameraLightingGuard.AddColId, _gpuLightColBuf);
            _lightGlobalsCmd.SetGlobalVectorArray(BridgeCameraLightingGuard.AddAttenId, _gpuLightAttenBuf);
            _lightGlobalsCmd.SetGlobalVectorArray(BridgeCameraLightingGuard.AddSpotId, _gpuLightSpotBuf);
            Graphics.ExecuteCommandBuffer(_lightGlobalsCmd);
        }

        private void BuildCameraAndLighting()
        {
            _bridgeCamLocalPos = ToVec3(Manifest.bridgeCamera?.pos, new Vector3(-2.5268f, 2.0275f, 1.3499f));
            _bridgeCamLocalRot = ToQuat(Manifest.bridgeCamera?.rot, new Quaternion(0.04975f, -0.83724f, 0.10145f, 0.53503f));
            _bridgeCamFov = Manifest.bridgeCamera != null ? Manifest.bridgeCamera.fov : 48.6f;

            _holoTableLocalCenter = ToVec3(Manifest.holoTableCenter, new Vector3(-14.338f, -0.268f, -0.019f));
            _holoCamLocalPos = ToVec3(Manifest.holoTableCamera?.pos, new Vector3(-11.288f, 1.782f, 0.661f));
            Vector3 lookAt = ToVec3(Manifest.holoTableCamera?.lookAt, new Vector3(-14.518f, -0.288f, -0.379f));
            _holoCamLocalRot = Quaternion.LookRotation((lookAt - _holoCamLocalPos).normalized, Vector3.up);
            _holoCamFov = Manifest.holoTableCamera != null ? Manifest.holoTableCamera.fov : 42.0f;

            var camGo = new GameObject("ElmoBridgeCamera");
            camGo.transform.SetParent(StageRoot.transform, false);
            camGo.transform.localPosition = _bridgeCamLocalPos;
            camGo.transform.localRotation = _bridgeCamLocalRot;

            StageCamera = camGo.AddComponent<Camera>();
            StageCamera.renderingPath = RenderingPath.DeferredShading;
            StageCamera.clearFlags = CameraClearFlags.SolidColor;
            StageCamera.backgroundColor = new Color(0.06f, 0.08f, 0.11f, 1f);
            StageCamera.cullingMask = 1 << BridgeLayer;
            StageCamera.fieldOfView = _bridgeCamFov;
            // The projection fan passes close to the camera. Use the measured near plane.
            StageCamera.nearClipPlane = 0.30f;
            StageCamera.farClipPlane = 950f;
            StageCamera.allowHDR = true;
            StageCamera.allowMSAA = false;
            StageCamera.depth = -5f;

            var guard = camGo.AddComponent<BridgeCameraLightingGuard>();
            guard.Owner = this;

            if (Manifest.mainDirectionalLight != null)
            {
                Vector3 d = ToVec3(Manifest.mainDirectionalLight.dir, new Vector3(0.7714f, 0.6018f, 0.2067f)).normalized;
                Vector3 c = ToVec3(Manifest.mainDirectionalLight.color, new Vector3(0.94f, 0.95f, 0.95f)) * Manifest.mainDirectionalLight.intensity;
                MainLightDirVec = new Vector4(d.x, d.y, d.z, 1f);
                MainLightColorVec = new Vector4(Mathf.GammaToLinearSpace(c.x), Mathf.GammaToLinearSpace(c.y), Mathf.GammaToLinearSpace(c.z), 1f);
            }

            for (int i = 0; i < 32; i++)
            {
                GpuLightPos[i] = Vector4.zero;
                GpuLightCol[i] = Vector4.zero;
                GpuLightAtten[i] = new Vector4(1f, 0.35f, 0f, 1f);
                GpuLightSpot[i] = new Vector4(0f, -1f, 0f, 1f);
            }

            int cnt = 0;
            if (Manifest.realtimeLights != null)
            {
                for (int i = 0; i < Manifest.realtimeLights.Count && cnt < 28; i++)
                {
                    var ld = Manifest.realtimeLights[i];
                    if (ld == null || ld.intensity <= 0.02f || ld.range <= 0.2f) continue;

                    Vector3 wp = StageRoot.transform.TransformPoint(ToVec3(ld.pos, Vector3.zero));
                    Vector3 lFwd = ToVec3(ld.fwd, Vector3.down);
                    Vector3 wFwd = StageRoot.transform.TransformDirection(lFwd);
                    wFwd = wFwd.sqrMagnitude > 1e-5f ? wFwd.normalized : Vector3.down;

                    float rSrgb = (ld.color != null && ld.color.Length >= 3) ? Mathf.Clamp01(ld.color[0]) : 1f;
                    float gSrgb = (ld.color != null && ld.color.Length >= 3) ? Mathf.Clamp01(ld.color[1]) : 1f;
                    float bSrgb = (ld.color != null && ld.color.Length >= 3) ? Mathf.Clamp01(ld.color[2]) : 1f;
                    const float urpEnergyScale = 0.85f;
                    float rLin = Mathf.GammaToLinearSpace(rSrgb) * ld.intensity * urpEnergyScale;
                    float gLin = Mathf.GammaToLinearSpace(gSrgb) * ld.intensity * urpEnergyScale;
                    float bLin = Mathf.GammaToLinearSpace(bSrgb) * ld.intensity * urpEnergyScale;

                    bool isSpot = string.Equals(ld.type, "spot", StringComparison.OrdinalIgnoreCase);
                    float rng = Mathf.Max(0.35f, ld.range);
                    float invRangeSqr = 1f / (rng * rng);
                    float minDistSqr = rng <= 2.2f ? 0.16f : 0.34f;
                    float spotScale = 0f;
                    float spotOffset = 1f;
                    if (isSpot)
                    {
                        float outerHalfRad = Mathf.Clamp(ld.outerAngle, 12f, 176f) * 0.5f * Mathf.Deg2Rad;
                        float innerHalfRad = Mathf.Clamp(ld.innerAngle, 0f, ld.outerAngle - 2f) * 0.5f * Mathf.Deg2Rad;
                        float cosOuter = Mathf.Cos(outerHalfRad);
                        float cosInner = Mathf.Cos(innerHalfRad);
                        spotScale = 1f / Mathf.Max(cosInner - cosOuter, 0.002f);
                        spotOffset = -cosOuter * spotScale;
                    }

                    // ElmoLoungeShaders.hlsl:378 computes dot(spotD.xyz, -L) where L points surface->light, so spotD MUST be +wFwd!
                    GpuLightPos[cnt] = new Vector4(wp.x, wp.y, wp.z, isSpot ? 1f : 0f);
                    GpuLightCol[cnt] = new Vector4(rLin, gLin, bLin, 1.05f);
                    GpuLightAtten[cnt] = new Vector4(invRangeSqr, minDistSqr, spotScale, spotOffset);
                    GpuLightSpot[cnt] = new Vector4(wFwd.x, wFwd.y, wFwd.z, 0.86f);
                    cnt++;
                }
            }
            GpuLightCount = cnt;
        }

        private Cubemap GetOrLoadCubemap(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            if (_cubemaps.TryGetValue(fileName, out var cached)) return cached;

            string p = Path.Combine(_assetsDir, "textures", fileName);
            if (!File.Exists(p)) return null;

            try
            {
                byte[] raw = File.ReadAllBytes(p);
                if (raw.Length < 24 || Encoding.ASCII.GetString(raw, 0, 8) != "ELMOCUB1")
                    return null;

                int w = BitConverter.ToInt32(raw, 8);
                var fmt = (TextureFormat)BitConverter.ToInt32(raw, 12);
                int mips = Mathf.Max(1, BitConverter.ToInt32(raw, 16));
                int payloadLen = BitConverter.ToInt32(raw, 20);
                int avail = raw.Length - 24;
                if (w <= 0 || payloadLen <= 0 || avail < payloadLen)
                    return null;

                var cube = Il2CppBridge.CreateCubemapFromRaw(w, fmt, mips, raw, 24, payloadLen, fileName);
                if (cube == null) return null;
                _cubemaps[fileName] = cube;
                return cube;
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[ElmoMainMenu] BC6H Cubemap load warning ({fileName}): {ex.Message}");
                return null;
            }
        }

        private void BuildReflectionProbeComponent()
        {
            _bridgeProbes.Clear();
            _hasNativeBc6hProbes = false;

            // 1. Prefer MICA's 10 authored local ReflectionProbes + 7 pre-baked BC6H Linear HDR Cubemaps from 02Aimo_Command_Room_GFPC!
            if (Manifest.reflectionProbes != null && Manifest.reflectionProbes.Count > 0)
            {
                var probesRoot = new GameObject("ElmoBridgeAuthoredProbes");
                probesRoot.layer = BridgeLayer;
                probesRoot.transform.SetParent(StageRoot.transform, false);

                for (int i = 0; i < Manifest.reflectionProbes.Count; i++)
                {
                    var rp = Manifest.reflectionProbes[i];
                    if (rp == null || string.IsNullOrEmpty(rp.cubemapFile)) continue;
                    var cube = GetOrLoadCubemap(rp.cubemapFile);
                    if (cube == null) continue;

                    var pGo = new GameObject(string.IsNullOrEmpty(rp.name) ? $"BridgeProbe_{i}" : rp.name);
                    pGo.layer = BridgeLayer;
                    pGo.transform.SetParent(probesRoot.transform, false);
                    pGo.transform.localPosition = ToVec3(rp.pos, new Vector3(-21.74f, 1.72f, -0.27f));

                    var probe = pGo.AddComponent<ReflectionProbe>();
                    probe.mode = ReflectionProbeMode.Custom;
                    probe.customBakedTexture = cube;
                    probe.cullingMask = 1 << BridgeLayer;
                    probe.hdr = true;
                    probe.boxProjection = rp.boxProjection;
                    probe.center = ToVec3(rp.boxOffset, Vector3.zero);
                    probe.size = ToVec3(rp.boxSize, new Vector3(20f, 6f, 20f));
                    probe.importance = Mathf.Clamp(rp.importance, 1, 8);
                    probe.intensity = Mathf.Clamp(rp.intensity, 0.10f, 2.50f);
                    _bridgeProbes.Add(probe);
                }

                if (_bridgeProbes.Count > 0)
                {
                    _hasNativeBc6hProbes = true;
                    _bridgeProbe = _bridgeProbes[0];
                    // MICA authored Reflection Probe_all, qianmiandiban, liangbiandiban, dingbu & zuigaoceng with boxProjection=False;
                    // keep global slot [30] disabled so per-object blended local BC6H cubemaps sample exact authored directions!
                    _boxProjProbePos = Vector4.zero;
                    _boxProjMin = Vector4.zero;
                    _boxProjMax = Vector4.zero;
                    return;
                }
                Destroy(probesRoot);
            }

            // 2. Fallback: Single runtime Forward HDR probe + global slot [30] Box-Projection
            var rpDef = Manifest.reflectionProbe ?? new BridgeReflProbeDef();
            Vector3 probeLocalPos = ToVec3(rpDef.pos, new Vector3(-21.74f, 1.72f, -0.27f));
            Vector3 boxSize = ToVec3(rpDef.boxSize, new Vector3(77.658f, 10.0f, 30.469f));
            Vector3 boxOffset = ToVec3(rpDef.boxOffset, new Vector3(-0.802f, 0.0f, 1.13f));

            var probeGo = new GameObject("ElmoBridgeReflectionProbe");
            probeGo.layer = BridgeLayer;
            probeGo.transform.SetParent(StageRoot.transform, false);
            probeGo.transform.localPosition = probeLocalPos;

            _bridgeProbe = probeGo.AddComponent<ReflectionProbe>();
            _bridgeProbe.mode = ReflectionProbeMode.Realtime;
            _bridgeProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            _bridgeProbe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            _bridgeProbe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            _bridgeProbe.backgroundColor = new Color(0.11f, 0.14f, 0.16f, 1f);
            _bridgeProbe.cullingMask = 1 << BridgeLayer;
            _bridgeProbe.nearClipPlane = 0.25f;
            _bridgeProbe.farClipPlane = 920f;
            _bridgeProbe.resolution = 256;
            _bridgeProbe.hdr = true;
            _bridgeProbe.boxProjection = true;
            _bridgeProbe.center = boxOffset;
            _bridgeProbe.size = boxSize;
            _bridgeProbe.intensity = Mathf.Clamp(rpDef.intensity * 0.82f, 0.25f, 0.95f);

            Vector3 pWorld = probeGo.transform.position;
            Vector3 localCenter = probeLocalPos + boxOffset;
            Vector3 bMin = StageRoot.transform.TransformPoint(localCenter - boxSize * 0.5f);
            Vector3 bMax = StageRoot.transform.TransformPoint(localCenter + boxSize * 0.5f);
            _boxProjProbePos = new Vector4(pWorld.x, pWorld.y, pWorld.z, 1f);
            _boxProjMin = new Vector4(bMin.x, bMin.y, bMin.z, 0f);
            _boxProjMax = new Vector4(bMax.x, bMax.y, bMax.z, 0f);
        }

        private void BakeReflectionProbeAndInitPlanarFloor()
        {
            if (!_hasNativeBc6hProbes && _bridgeProbe != null)
            {
                bool skyWasOn = _skyDomeRenderer != null && _skyDomeRenderer.enabled;
                if (_skyDomeRenderer != null) _skyDomeRenderer.enabled = false;
                UploadLightsToGlobalRegisters(includeBoxProjection: false);

                // CRITICAL FORWARD CUBEMAP BAKE (<10ms synchronous one-shot):
                // EFT's project default DeferredShading renders black cubemaps for single-pass ForwardBase ElmoLounge shaders
                // (and ReflectionProbe.RenderProbe() no-ops when QualitySettings.realtimeReflectionProbes == false).
                // Rendering directly via a temporary RenderingPath.Forward camera into a trilinear HDR cubemap guarantees
                // rich metallic/glass IBL across all Command Bridge consoles, railings & panels on every EFT preset!
                bool forwardBaked = false;
                var capGo = new GameObject("ElmoBridgeForwardProbeCapture");
                try
                {
                    if (_bridgeProbeCubemap == null)
                    {
                        _bridgeProbeCubemap = new RenderTexture(_bridgeProbe.resolution, _bridgeProbe.resolution, 24, RenderTextureFormat.DefaultHDR)
                        {
                            name = "ElmoBridge_ForwardSpecCube0",
                            dimension = TextureDimension.Cube,
                            useMipMap = true,
                            autoGenerateMips = false,
                            filterMode = FilterMode.Trilinear
                        };
                        _bridgeProbeCubemap.Create();
                    }
                    var capCam = capGo.AddComponent<Camera>();
                    capCam.enabled = false;
                    capCam.transform.position = _bridgeProbe.transform.position;
                    capCam.nearClipPlane = _bridgeProbe.nearClipPlane;
                    capCam.farClipPlane = _bridgeProbe.farClipPlane;
                    capCam.cullingMask = 1 << BridgeLayer;
                    capCam.clearFlags = CameraClearFlags.SolidColor;
                    capCam.backgroundColor = _bridgeProbe.backgroundColor;
                    capCam.renderingPath = RenderingPath.Forward;
                    capCam.allowHDR = true;
                    capCam.allowMSAA = false;

                    if (capCam.RenderToCubemap(_bridgeProbeCubemap))
                    {
                        _bridgeProbeCubemap.GenerateMips();
                        _bridgeProbe.mode = ReflectionProbeMode.Custom;
                        _bridgeProbe.customBakedTexture = _bridgeProbeCubemap;
                        forwardBaked = true;
                    }
                }
                catch (Exception ex)
                {
                    _log?.LogWarning("[ElmoMainMenu] Forward ReflectionProbe capture fallback: " + ex.Message);
                }
                finally
                {
                    Destroy(capGo);
                }

                if (!forwardBaked)
                    _bridgeProbe.RenderProbe();

                UploadLightsToGlobalRegisters(includeBoxProjection: true);
                if (_skyDomeRenderer != null) _skyDomeRenderer.enabled = skyWasOn;
            }

            if (_floorMaterials.Count > 0)
            {
                var prGo = new GameObject("ElmoBridgePlanarReflection");
                prGo.layer = BridgeLayer;
                prGo.transform.SetParent(StageRoot.transform, false);
                PlanarReflection = prGo.AddComponent<BridgePlanarReflection>();
                PlanarReflection.Init(StageRoot.transform, Manifest.planarFloorLocalY, _floorMaterials, _skyDomeRenderer);
                PlanarReflection.BindGlazing(this,_dockPanes);
            }
        }

        private Texture2D GetOrLoadTexture(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            if (_textures.TryGetValue(fileName, out var cached)) return cached;

            string p = Path.Combine(_assetsDir, "textures", fileName);
            if (!File.Exists(p)) return null;

            try
            {
                using (var br = new BinaryReader(File.OpenRead(p)))
                {
                    byte[] raw = br.ReadBytes(32);
                    if (raw.Length < 32 || Encoding.ASCII.GetString(raw, 0, 8) != "ELMOTEX1")
                        return null;

                    int w = BitConverter.ToInt32(raw, 8);
                    int h = BitConverter.ToInt32(raw, 12);
                    var fmt = (TextureFormat)BitConverter.ToInt32(raw, 16);
                    int mips = BitConverter.ToInt32(raw, 20);
                    bool isLinear = raw[24] != 0;
                    bool clamp = raw[25] != 0;
                    int payloadLen = BitConverter.ToInt32(raw, 28);

                    var tex = new Texture2D(w, h, fmt, mips > 1, isLinear)
                    {
                        name = fileName,
                        wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 4
                    };
                    SceneArrayReader.ReadPixels(br, tex, payloadLen);
                    tex.Apply(false, true);
                    _textures[fileName] = tex;
                    return tex;
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[ElmoMainMenu] Texture load warning ({fileName}): {ex.Message}");
                return null;
            }
        }

        private void LoadBridgeBinaryScene(string binPath)
        {
            _finalizeStaticMeshes = new List<Mesh>();
            var roomRoot = new GameObject("BridgeArchitecture");
            roomRoot.layer = BridgeLayer;
            roomRoot.transform.SetParent(StageRoot.transform, false);

            _shaders.TryGetValue("ElmoLounge/RoomBakedGI", out var defaultShader);
            if (defaultShader == null) defaultShader = Shader.Find("Standard");
            _shaders.TryGetValue("ElmoLounge/Gfl2VfxAdd", out var vfxAddShader);
            _shaders.TryGetValue("ElmoLounge/Gfl2VfxAlpha", out var vfxAlphaShader);
            if (vfxAddShader == null) _shaders.TryGetValue("ElmoLounge/RoomAdditive", out vfxAddShader);

            Vector4 roomAmb = Manifest.ambientLinear != null && Manifest.ambientLinear.Length >= 3
                ? new Vector4(Manifest.ambientLinear[0], Manifest.ambientLinear[1], Manifest.ambientLinear[2], 0f)
                : new Vector4(0.2474f, 0.2487f, 0.2342f, 0f);
            float expVal = Mathf.Clamp(Manifest.exposure, 0.5f, 2.2f);
            float planeWorldY = StageRoot.transform.position.y + Manifest.planarFloorLocalY;

            var exteriorMatSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Manifest.exteriorFog?.materialNames != null)
            {
                foreach (var mn in Manifest.exteriorFog.materialNames)
                    if (!string.IsNullOrEmpty(mn)) exteriorMatSet.Add(mn);
            }
            float extFogAmt = Manifest.exteriorFog != null ? Mathf.Clamp(Manifest.exteriorFog.amount, 0f, 0.78f) : 0.52f;
            Vector3 extFogRgb = ToVec3(Manifest.exteriorFog?.colorSrgb, new Vector3(0.76f, 0.85f, 0.84f));
            Vector4 extFogVec = new Vector4(extFogRgb.x, extFogRgb.y, extFogRgb.z, 0f);

            float sunBoost = Manifest.mainDirectionalLight != null ? Mathf.Clamp(Manifest.mainDirectionalLight.shadowMaskBoost, 0f, 1.4f) : 0.24f;
            // The room shader converts _OnHitColor to linear at the light evaluation site.
            Vector3 sunSrgb = ToVec3(Manifest.mainDirectionalLight?.color, new Vector3(.9395f,.9490f,.9486f));
            Vector4 sunColorVec = new Vector4(sunSrgb.x,sunSrgb.y,sunSrgb.z,1f);

            using (var fs = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs, Encoding.UTF8))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(10));
                int scnVer = (magic.StartsWith("LOUNGESCN", StringComparison.Ordinal) && int.TryParse(magic.Substring(9), out var parsedVer)) ? parsedVer : 4;
                bool isV5 = scnVer >= 5;
                bool isV6 = scnVer >= 6;
                bool isV7 = scnVer >= 7;
                bool isV8 = scnVer >= 8;

                uint meshCount = br.ReadUInt32();
                uint matCount = br.ReadUInt32();
                uint instCount = br.ReadUInt32();
                uint colCount = br.ReadUInt32();
                uint vfxCount = br.ReadUInt32();
                uint animCount = br.ReadUInt32();
                uint lightCount = br.ReadUInt32();
                _ = animCount; _ = lightCount;

                var meshes = new Mesh[meshCount];
                for (uint i = 0; i < meshCount; i++)
                {
                    string mName = ReadStr(br);
                    uint vc = br.ReadUInt32();
                    uint subCount = br.ReadUInt32();

                    var pos = ReadVec3Array(br, vc);
                    var nrm = ReadVec3Array(br, vc);
                    var tan = ReadVec4Array(br, vc);
                    var col = ReadColorArray(br, vc);
                    var uv0 = ReadVec2Array(br, vc);
                    var uv1 = ReadVec2Array(br, vc);

                    var mesh = new Mesh { name = mName };
                    if (vc > 65535) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.vertices = pos;
                    mesh.normals = nrm;
                    mesh.tangents = tan;
                    mesh.colors = col;
                    mesh.uv = uv0;
                    mesh.uv2 = uv1;
                    mesh.subMeshCount = (int)subCount;
                    for (uint s = 0; s < subCount; s++)
                    {
                        uint idxCount = br.ReadUInt32();
                        mesh.SetTriangles(ReadIntArrayFromUInt32(br, idxCount), (int)s, false);
                    }
                    mesh.RecalculateBounds();
                    meshes[i] = mesh;
                    _meshes.Add(mesh);
                    _finalizeStaticMeshes.Add(mesh);
                }

                var mats = new Material[matCount];
                var matGiModes = new byte[matCount];
                var matPlanarWeights = new float[matCount];
                for (uint i = 0; i < matCount; i++)
                {
                    string matName = ReadStr(br);
                    string shaderName = ReadStr(br);
                    string baseTexName = ReadStr(br);
                    string bumpTexName = ReadStr(br);
                    string lmTexName = ReadStr(br);
                    string smoTexName = ReadStr(br);

                    byte smoMode = br.ReadByte();
                    byte giMode = br.ReadByte();
                    byte alphaClip = br.ReadByte();
                    byte emMode = br.ReadByte();

                    Vector4 baseSt = ReadVec4(br);
                    Vector4 baseCol = ReadVec4(br);
                    Vector4 emCol = ReadVec4(br);
                    float alphaCutoff = br.ReadSingle();
                    float smoothness = br.ReadSingle();
                    float metallic = br.ReadSingle();
                    float occStrength = br.ReadSingle();
                    float emBoost = br.ReadSingle();
                    float bumpScale = br.ReadSingle();
                    float roomExposure = br.ReadSingle();
                    float planarRefl = br.ReadSingle();
                    float uvScrollU = br.ReadSingle();
                    float uvScrollV = br.ReadSingle();
                    byte extType = isV5 ? br.ReadByte() : (byte)0;

                    if (!_shaders.TryGetValue(shaderName, out var sh) || sh == null)
                        sh = defaultShader;

                    var mat = new Material(sh) { name = matName };
                    var baseTex = GetOrLoadTexture(baseTexName);
                    var bumpTex = GetOrLoadTexture(bumpTexName);
                    var lmTex = GetOrLoadTexture(lmTexName);
                    var smoTex = GetOrLoadTexture(smoTexName);
                    byte effGi = (byte)((giMode == 1 && lmTex == null) ? 0 : giMode);
                    float effPlanar = 0f;

                    if (extType == 1)
                    {
                        string maskTexN = ReadStr(br);
                        string mask2TexN = ReadStr(br);
                        string turbTexN = ReadStr(br);
                        Vector4 maskSt = ReadVec4(br);
                        Vector4 mask2St = ReadVec4(br);
                        Vector4 turbSt = ReadVec4(br);
                        Vector4 panMainMask1 = ReadVec4(br);
                        Vector4 panMask2Turb = ReadVec4(br);
                        float turbPower = br.ReadSingle();
                        float vfxFlags = br.ReadSingle();
                        float fresnelPower = br.ReadSingle();
                        float maskPower = br.ReadSingle();
                        float alphaMode = br.ReadSingle();
                        if (isV8)
                        {
                            _ = ReadStr(br); // dissolve_tex
                            _ = ReadVec4(br); _ = ReadVec4(br); _ = ReadVec4(br); _ = ReadVec4(br);
                        }

                        // Mask off bit 7 (128 = Lounge Interior-Hull Exclusion) so Bridge 3D holograms never clip!
                        int cleanFlags = Mathf.RoundToInt(vfxFlags) & 127;

                        mat.SetTexture(BaseMapId, baseTex != null ? baseTex : _whiteTex);
                        mat.SetTexture(BumpMapId, GetOrLoadTexture(maskTexN) ?? _whiteTex);
                        mat.SetTexture(RmoTexId, GetOrLoadTexture(mask2TexN) ?? _whiteTex);
                        mat.SetTexture(DissolveTexId, GetOrLoadTexture(turbTexN) ?? _midGreyTex);
                        mat.SetTexture(RampMapId, _whiteTex);
                        mat.SetVector(BaseMapStId, baseSt);
                        mat.SetVector(BumpMapStId, maskSt);
                        mat.SetVector(RmoTexStId, mask2St);
                        mat.SetVector(DissolveTexStId, turbSt);
                        mat.SetVector(FinalTintId, panMainMask1);
                        mat.SetVector(AoeSelectColorId, panMask2Turb);
                        mat.SetVector(BaseColorId, baseCol);
                        mat.SetFloat(EmissiveIntensityId, 1.0f);
                        mat.SetFloat(DissolveIntensityId, turbPower);
                        mat.SetFloat(EnableHoloScanId, (float)cleanFlags);
                        mat.SetFloat(HoloIntensityId, fresnelPower);
                        mat.SetVector(HoloColorId, Vector4.one);
                        mat.SetFloat(HoloWidthId, maskPower > 0.05f ? maskPower : 1f);
                        mat.SetFloat(UseRampMapId, alphaMode);
                        Vector3 org = StageRoot.transform.position;
                        mat.SetVector(TutorialColorId, new Vector4(org.x, org.y, org.z, 0f));
                        effGi = 2;
                    }
                    else if (extType == 2)
                    {
                        // Full 1:1 Gfl2Water / Special Transparent material support (matching ElmoLoungeLoader.cs)
                        string wavesTexN = ReadStr(br);
                        string gradTexN = ReadStr(br);
                        string foamTexN = ReadStr(br);
                        Vector4 wave0 = ReadVec4(br);
                        Vector4 wave1 = ReadVec4(br);
                        Vector4 foamData = ReadVec4(br);
                        Vector4 specCol = ReadVec4(br);
                        Vector4 foamCol = ReadVec4(br);
                        float reflIntensity = br.ReadSingle();
                        if (isV8)
                        {
                            _ = ReadVec4(br); _ = ReadVec4(br); _ = ReadVec4(br);
                        }

                        var wavesTex = GetOrLoadTexture(wavesTexN);
                        var gradTex = GetOrLoadTexture(gradTexN);
                        var foamTex = GetOrLoadTexture(foamTexN);

                        mat.SetTexture(BaseMapId, _whiteTex);
                        mat.SetTexture(BumpMapId, wavesTex != null ? wavesTex : _flatBumpTex);
                        mat.SetTexture(RmoTexId, gradTex != null ? gradTex : _whiteTex);
                        mat.SetTexture(DissolveTexId, foamTex != null ? foamTex : _whiteTex);
                        mat.SetTexture(RampMapId, _whiteTex);

                        mat.SetVector(BaseMapStId, wave0);
                        mat.SetVector(RmoTexStId, wave1);
                        mat.SetVector(DissolveTexStId, foamData);
                        mat.SetVector(BaseColorId, baseCol);
                        mat.SetVector(AoeSelectColorId, specCol);
                        mat.SetVector(FinalTintId, foamCol);
                        mat.SetFloat(UseGiFlattenId, reflIntensity);
                        mat.SetFloat(EmissiveIntensityId, expVal * roomExposure);
                        effGi = 2;
                        effPlanar = 0f;
                    }
                    else
                    {
                        float effSmo = (smoMode == 3) ? 3f : (smoTex != null ? smoMode : 0f);
                        mat.SetTexture(BaseMapId, baseTex != null ? baseTex : _whiteTex);
                        mat.SetTexture(BumpMapId, bumpTex != null ? bumpTex : _flatBumpTex);
                        mat.SetTexture(RmoTexId, lmTex != null ? lmTex : _whiteTex);
                        mat.SetTexture(DissolveTexId, _whiteTex);
                        mat.SetTexture(RampMapId, smoTex != null ? smoTex : _whiteTex);

                        float effRoomExp = (effGi == 0 || effGi == 5) ? 1.0f : roomExposure;
                        Vector4 defaultRmoSt = (effGi == 0 || effGi == 5) ? roomAmb : new Vector4(1f, 1f, 0f, 0f);

                        mat.SetVector(BaseMapStId, baseSt);
                        mat.SetVector(RmoTexStId, defaultRmoSt);
                        mat.SetVector(BumpMapStId, new Vector4(effSmo, bumpTex != null ? 1f : 0f, effGi, alphaClip > 0 ? 1f : 0f));
                        mat.SetVector(BaseColorId, baseCol);
                        mat.SetVector(FinalTintId, new Vector4(smoothness, metallic, occStrength, alphaCutoff));
                        mat.SetFloat(EmissiveIntensityId, expVal * effRoomExp);
                        mat.SetVector(AoeSelectColorId, new Vector4(emCol.x * emBoost, emCol.y * emBoost, emCol.z * emBoost, bumpScale));

                        bool isAdditive = string.Equals(shaderName, "ElmoLounge/RoomAdditive", StringComparison.OrdinalIgnoreCase);
                        if (isAdditive)
                        {
                            mat.SetVector(DissolveTexStId, new Vector4(uvScrollU, uvScrollV, 0f, 1f));
                        }
                        else
                        {
                            effPlanar = planarRefl > 0.005f ? planarRefl : 0f;
                            mat.SetVector(DissolveTexStId, new Vector4(effPlanar, planeWorldY, 0.36f, 1.0f));
                        }
                        mat.SetFloat(DissolveIntensityId, 0f);
                        if (smoMode == 3)
                            mat.SetVector(AoeSelectColorId, new Vector4(emCol.x, emCol.y, emCol.z, bumpScale));
                        mat.SetFloat(UseRampMapId, emBoost > 0.0001f ? (float)emMode : 0f);
                        mat.SetFloat(UseGiFlattenId, Mathf.Clamp(emCol.w, 0.10f, 1.25f));

                        if (!isAdditive)
                        {
                            if (exteriorMatSet.Contains(matName))
                            {
                                // Authentic GFL2 ExponentialHeightFog & warm sunlit desert mesa vistas (BG/s_slg_planeEm*)!
                                mat.SetFloat(ConcealLerpId, extFogAmt);
                                mat.SetVector(TutorialColorId, extFogVec);
                                mat.SetFloat(TutorialId, 0.85f);
                                mat.SetVector(OnHitColorId, new Vector4(1.00f, 0.97f, 0.90f, 1f));
                                mat.SetVector(BaseColorId, new Vector4(1.08f, 1.05f, 0.96f, Mathf.Clamp(baseCol.w * 0.90f, 0.58f, 0.90f)));
                                mat.SetFloat(UseRampMapId, 2.0f);
                                mat.SetVector(AoeSelectColorId, new Vector4(0.36f, 0.36f, 0.30f, bumpScale));
                            }
                            else
                            {
                                // Keep _ConcealLerp = 0 on interior room materials so EvaluateRoomRealtimeLights stays 100% active!
                                mat.SetFloat(ConcealLerpId, 0f);
                                if (effGi == 1)
                                {
                                    mat.SetFloat(TutorialId, sunBoost);
                                    mat.SetVector(OnHitColorId, sunColorVec);
                                }
                                else if (effGi == 0)
                                {
                                    mat.SetFloat(TutorialId, sunBoost * 0.32f);
                                    mat.SetVector(OnHitColorId, sunColorVec);
                                }
                            }
                        }
                    }

                    mats[i] = mat;
                    matGiModes[i] = effGi;
                    matPlanarWeights[i] = effPlanar;
                    _materials.Add(mat);
                    if (effPlanar > 0.005f)
                        _floorMaterials.Add(new BridgeFloorMaterialEntry { Mat = mat, Weight = effPlanar });
                }

                // When all 10 local BC6H probes are present, leave probeAnchor null so Unity blends each MeshRenderer's true local probes!
                Transform probeAnchor = (!_hasNativeBc6hProbes && _bridgeProbe != null) ? _bridgeProbe.transform : null;
                bool measuredTable = BuildMeasuredTable(roomRoot.transform);
                var lmCloneCache = new Dictionary<string, Material>();
                for (uint i = 0; i < instCount; i++)
                {
                    string instName = ReadStr(br);
                    string furnNode = ReadStr(br);
                    int meshIdx = br.ReadInt32();
                    Vector3 pos = ReadVec3(br);
                    Quaternion rot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    Vector3 scl = ReadVec3(br);
                    Vector4 lmSt = ReadVec4(br);
                    uint mRefCount = br.ReadUInt32();
                    var mRefs = new int[mRefCount];
                    for (uint m = 0; m < mRefCount; m++) mRefs[m] = br.ReadInt32();

                    if (meshIdx < 0 || meshIdx >= meshes.Length) continue;
                    if (measuredTable && (furnNode == "HOLO_NATIVE_3D_TERRAIN" || furnNode == "HOLO_NATIVE_CONTOUR_TERRAIN")) continue;
                    bool isHoloMesh = furnNode != null && furnNode.IndexOf("HOLO_", StringComparison.OrdinalIgnoreCase) >= 0;

                    var go = new GameObject(instName);
                    go.layer = BridgeLayer;
                    go.transform.SetParent(roomRoot.transform, false);
                    go.transform.localPosition = pos;
                    go.transform.localRotation = rot;
                    go.transform.localScale = scl;

                    var mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = meshes[meshIdx];
                    if(instName.EndsWith("s_Aimo_floor_03a",StringComparison.OrdinalIgnoreCase) ||
                       instName.EndsWith("s_Aimo_floor_01",StringComparison.OrdinalIgnoreCase))
                        RegisterStandingDeck(mf.sharedMesh,StageRoot.transform.worldToLocalMatrix*go.transform.localToWorldMatrix,
                                             instName.EndsWith("floor_01",StringComparison.OrdinalIgnoreCase));

                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = isHoloMesh ? ReflectionProbeUsage.Off : ReflectionProbeUsage.BlendProbes;
                    if (!isHoloMesh && probeAnchor != null)
                        mr.probeAnchor = probeAnchor;

                    var assigned = new Material[mRefCount];
                    bool allDefaultPlaceholder = mRefCount > 0;
                    for (uint m = 0; m < mRefCount; m++)
                    {
                        int mi = mRefs[m];
                        if (mi < 0 || mi >= mats.Length) continue;
                        Material baseMat = mats[mi];
                        if (!string.Equals(baseMat.name, "Default-Material", StringComparison.OrdinalIgnoreCase))
                            allDefaultPlaceholder = false;

                        byte gm = matGiModes[mi];
                        if (gm == 1 && (Mathf.Abs(lmSt.x - 1f) > 1e-4f || Mathf.Abs(lmSt.y - 1f) > 1e-4f || Mathf.Abs(lmSt.z) > 1e-4f || Mathf.Abs(lmSt.w) > 1e-4f))
                        {
                            string key = mi + "_" + lmSt.ToString("F5");
                            if (!lmCloneCache.TryGetValue(key, out var cloned))
                            {
                                cloned = new Material(baseMat);
                                cloned.SetVector(RmoTexStId, lmSt);
                                lmCloneCache[key] = cloned;
                                _materials.Add(cloned);
                                if (matPlanarWeights[mi] > 0.005f)
                                    _floorMaterials.Add(new BridgeFloorMaterialEntry { Mat = cloned, Weight = matPlanarWeights[mi] });
                            }
                            assigned[m] = cloned;
                        }
                        else if (gm == 0 && lmSt.w == 0f && (lmSt.x + lmSt.y + lmSt.z) > 0.05f)
                        {
                            Vector4 baseAmb = baseMat.GetVector(RmoTexStId);
                            if ((lmSt - baseAmb).sqrMagnitude > 1e-5f)
                            {
                                string key = mi + "_amb_" + lmSt.ToString("F4");
                                if (!lmCloneCache.TryGetValue(key, out var cloned))
                                {
                                    cloned = new Material(baseMat);
                                    cloned.SetVector(RmoTexStId, lmSt);
                                    lmCloneCache[key] = cloned;
                                    _materials.Add(cloned);
                                }
                                assigned[m] = cloned;
                            }
                            else
                            {
                                assigned[m] = baseMat;
                            }
                        }
                        else
                        {
                            assigned[m] = baseMat;
                        }
                    }
                    if (allDefaultPlaceholder)
                    {
                        mf.sharedMesh = null;
                        Destroy(go);
                        continue;
                    }
                    mr.sharedMaterials = assigned;
                }

                ApplySurfaceBindings(roomRoot.transform,meshes);
                BuildDinergate(roomRoot.transform);
                for (uint i = 0; i < colCount; i++)
                {
                    string cid = ReadStr(br);
                    Vector3 cpos = ReadVec3(br);
                    Quaternion crot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    Vector3 csize = ReadVec3(br);
                    var cgo = new GameObject(cid);
                    cgo.layer = BridgeLayer;
                    cgo.transform.SetParent(roomRoot.transform, false);
                    cgo.transform.localPosition = cpos;
                    cgo.transform.localRotation = crot;
                    var box = cgo.AddComponent<BoxCollider>();
                    box.size = csize;
                    if (cid == "HOLO_SANDTABLE_CLICK_BOX")
                        _holoClickCollider = box;
                }

                // Spawn ALL 26 native GFL2 Bridge VFX emitters (9 volumetric window sunbeams, floating dust motes,
                // and all 11 native holographic sandtable layers on s_Aimo_table_02!)
                if (vfxCount > 0)
                {
                    var vfxRoot = new GameObject("BridgeNativeVfxRoot");
                    vfxRoot.layer = BridgeLayer;
                    vfxRoot.transform.SetParent(roomRoot.transform, false);
                    var specs = BridgeVfxBuilder.ReadVfxSpecs(br, vfxCount, isV5, isV6, isV7, isV8);
                    Vector3 stageOrigin = StageRoot.transform.position;
                    for (int i = 0; i < specs.Count; i++)
                    {
                        if (measuredTable && IsLegacyTableEffect(specs[i])) continue;
                        var ps = BridgeVfxBuilder.SpawnVfx(
                            vfxRoot.transform,
                            specs[i],
                            meshes,
                            GetOrLoadTexture,
                            _softParticleTex,
                            _whiteTex,
                            _midGreyTex,
                            vfxAddShader,
                            vfxAlphaShader,
                            _materials,
                            stageOrigin);
                        if (ps != null)
                            _vfxParticles.Add(ps);
                    }
                }
            }
        }

        private void BuildSkyDome()
        {
            var skyTex = GetOrLoadTexture(Manifest.skybox?.texFile);
            if (skyTex == null) return;

            var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "ElmoBridgeSkyDome";
            Destroy(dome.GetComponent<Collider>());
            dome.layer = BridgeLayer;
            dome.transform.SetParent(StageRoot.transform, false);
            dome.transform.localPosition = Vector3.zero;
            dome.transform.localScale = new Vector3(-900f, 900f, 900f);

            Material skyMat;
            if (_shaders.TryGetValue("ElmoLounge/Gfl2Skybox", out var skyShader) && skyShader != null)
            {
                // Exact PS_Gfl2Skybox bindings matching GFForSkyboxPanoramic in 02Aimo_Command_Room_GFPC:
                //   _BaseColor      = _Tint (sRGB x2.0)
                //   _AoeSelectColor = _CustomFog (warm cream-gold sunlit horizon RGB + w=fogStrength)
                //   _FinalTint      = (rotationRad, fogMinAngle, fogMaxAngle, exposure)
                skyMat = new Material(skyShader) { name = "ElmoBridgeSky" };
                skyMat.SetTexture(BaseMapId, skyTex);
                var sb = Manifest.skybox;
                var tint = (sb.tint != null && sb.tint.Length >= 3) ? sb.tint : new[] { 0.9002f, 0.9098f, 0.8431f, 1f };
                var fog = (sb.fogColor != null && sb.fogColor.Length >= 4) ? sb.fogColor : new[] { 1.0f, 0.9978f, 0.8868f, 0.94f };
                float rotRad = sb.rotation * Mathf.Deg2Rad;
                float exp = Mathf.Clamp(sb.exposure, 0.5f, 3.4f);

                skyMat.SetVector(BaseColorId, new Vector4(tint[0], tint[1], tint[2], 1f));
                skyMat.SetVector(AoeSelectColorId, new Vector4(fog[0], fog[1], fog[2], fog[3]));
                skyMat.SetVector(FinalTintId, new Vector4(rotRad, sb.fogMinAngle, sb.fogMaxAngle, exp));
            }
            else
            {
                skyMat = new Material(Shader.Find("Unlit/Texture")) { mainTexture = skyTex };
            }
            _materials.Add(skyMat);
            _skyDomeRenderer = dome.GetComponent<MeshRenderer>();
            _skyDomeRenderer.sharedMaterial = skyMat;
            _skyDomeRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _skyDomeRenderer.receiveShadows = false;
        }

        public Vector2 ProjectBeaconToViewport01(string locationId, Vector2 fallback01)
        {
            if (StageCamera == null || StageRoot == null) return fallback01;
            if (_sectorTableLocalOffsets.TryGetValue(locationId, out var localOff))
            {
                Vector3 worldPt = StageRoot.transform.TransformPoint(localOff);
                Vector3 vp = StageCamera.WorldToViewportPoint(worldPt);
                if (vp.z > 0.05f)
                    return new Vector2(vp.x,vp.y);
            }
            return fallback01;
        }

        public Vector2 ProjectHoloTableCenterToViewport01()
        {
            if (StageCamera == null || StageRoot == null) return new Vector2(0.62f, 0.46f);
            Vector3 w = StageRoot.transform.TransformPoint(RegionPoint(new Vector2(.5f,.5f)));
            Vector3 vp = StageCamera.WorldToViewportPoint(w);
            return vp.z > 0.1f ? new Vector2(vp.x, vp.y) : new Vector2(0.62f, 0.46f);
        }

        // The bridge outlives MenuScreen. Free its private camera surface and
        // the wardrobe's large per-camera buffers once on a visibility transition.
        // Keep the last display image bound to the HUD until the next live frame.
        private void ReleaseHiddenPortrait()
        {
            if (StageCamera && StageCamera.enabled) return;
            ReleaseWardrobeCamera(StageCamera);
            if (PlanarReflection) ReleaseWardrobeCamera(PlanarReflection.IdleCamera);
            ReleaseContact();
            DropProjectionTexture(ref _casterMask);
            DropProjectionTexture(ref _receiverMask);
            _projectionCommand?.Clear();
            if (_projectionMultiply != null) _projectionMultiply.SetTexture(BaseMapId, Texture2D.blackTexture);
            if (PlanarReflection) PlanarReflection.ReleaseHiddenTargets();
            if (_afterEverythingCmd != null)
            {
                if (StageCamera) StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
                _afterEverythingCmd.Release();
                _afterEverythingCmd = null;
            }
            ReleaseBloomPyramidResources();
            if (!StageRenderTexture) return;
            if (StageCamera && StageCamera.targetTexture == StageRenderTexture) StageCamera.targetTexture = null;
            if (RenderTexture.active == StageRenderTexture) RenderTexture.active = null;
            if (StageRenderTexture.IsCreated()) StageRenderTexture.Release();
        }

        private void ReleaseWardrobeCamera(Camera camera)
        {
            var assembly = _daType?.Assembly;
            if (assembly != null && !ReferenceEquals(camera, null))
            {
                var args = new object[] { camera };
                try
                {
                    assembly.GetType("Gfl2.Destroyer.Rendering.NativeLibrary")?
                        .GetMethod("ReleaseSharedCamera", AllFlags)?.Invoke(null, args);
                }
                catch (Exception ex)
                {
                    _log?.LogWarning("[Bridge] Optional wardrobe NativeLibrary camera release: " + ex.GetBaseException().Message);
                }
                try
                {
                    assembly.GetType("Gfl2.Destroyer.PreviewResources")?
                        .GetMethod("UnregisterCamera", AllFlags)?.Invoke(null, args);
                }
                catch (Exception ex)
                {
                    _log?.LogWarning("[Bridge] Optional wardrobe PreviewResources camera release: " + ex.GetBaseException().Message);
                }
            }
        }

        public void ReleaseForRaid()
        {
            DropFace();
            if (StageCamera && StageCamera.enabled) StageCamera.enabled = false;
            if (StageRoot && StageRoot.activeSelf) StageRoot.SetActive(false);
            ReleaseHiddenPortrait();
            if (StageDisplayTexture)
            {
                if (RenderTexture.active == StageDisplayTexture) RenderTexture.active = null;
                StageDisplayTexture.Release();
                Destroy(StageDisplayTexture);
                StageDisplayTexture = null;
            }
            if (_portraitOwner == this) _litSubject = null;
            if (_adjutantActor != null)
            {
                _adjutantActor.DestroyActor();
                _adjutantActor = null;
            }
            for (int i = 0; i < _escortActors.Length; i++)
            {
                if (_escortActors[i] != null)
                {
                    _escortActors[i].DestroyActor();
                    _escortActors[i] = null;
                }
            }
            _projectionActor = null;
            _projectionSurfaces.Clear();
            _nextActorSyncTime = 0f;
        }

        public void SetStageVisible(bool visible, Canvas hostUiCanvas)
        {
            if(!visible&&FaceBusy)EndFace(false);
            if (hostUiCanvas != null)
                _hostUiCanvas = hostUiCanvas;
            if (!IsLoaded || StageRoot == null || StageCamera == null) return;

            if (visible)
            {
                EnsureStageRenderTexture();
                if (StageRenderTexture && !StageRenderTexture.IsCreated())
                    StageRenderTexture.Create();
                if (StageRenderTexture && StageCamera.targetTexture != StageRenderTexture)
                    StageCamera.targetTexture = StageRenderTexture;
                AttachContact();
                if (_afterEverythingCmd == null)
                    RebuildAfterEverythingResolveCommandBuffer();
            }

            bool wasActive = StageRoot.activeSelf;
            if (wasActive != visible)
                StageRoot.SetActive(visible);
            if (StageCamera.enabled != visible)
                StageCamera.enabled = visible;

            if (!visible && (wasActive || StageCamera.targetTexture ||
                             (StageRenderTexture && StageRenderTexture.IsCreated()) ||
                             _bloomPyramidRts[0] != null || _frostedBlurRts[2] != null))
            {
                ReleaseHiddenPortrait();
            }
            if (visible && !wasActive)
            {
                if (_adjutantActor == null)
                {
                    _nextActorSyncTime = Time.unscaledTime + 1.5f;
                    SyncBridgeDollsWithWardrobe();
                }
                for (int i = 0; i < _vfxParticles.Count; i++)
                {
                    var ps = _vfxParticles[i];
                    if (ps != null && !ps.isPlaying)
                        ps.Play(true);
                }
            }

            if (!visible && (IsHoloModeTarget || HoloFlightProgress>0f))
            {
                FlyBackToBridge();
                HoloFlightProgress = 0f;
                ApplyCameraBlend(0f);
            }
        }

        public void FlyToHoloTable()
        {
            if (IsHoloModeTarget) return;
            IsHoloModeTarget = true;
            ElmoMainMenuApi.NotifyHoloMapMode(true);
        }

        public void FlyBackToBridge()
        {
            if (!IsHoloModeTarget) return;
            IsHoloModeTarget = false;
            ElmoMainMenuApi.NotifyHoloMapMode(false);
        }

        public bool HitSandtable(Vector2 vp)
        {
            if (StageCamera == null || _holoClickCollider == null || !IsLoaded) return false;
            return _holoClickCollider.Raycast(StageCamera.ViewportPointToRay(vp), out _, 40f);
        }

        private void Update()
        {
            if (!IsLoaded || StageRoot == null || !StageRoot.activeInHierarchy || StageCamera == null)
                return;

            EnsureStageRenderTexture();

            float target = IsHoloModeTarget ? 1f : 0f;
            if (!Mathf.Approximately(HoloFlightProgress, target))
            {
                HoloFlightProgress = Mathf.MoveTowards(HoloFlightProgress, target, Time.unscaledDeltaTime / 0.78f);
            }
            ApplyCameraBlend(HoloFlightProgress);

            TickMeasuredTable();
            TickChartLight();
            TickDinergate();
            UpdateOpticScatter();

            if (Time.unscaledTime >= _nextActorSyncTime)
            {
                _nextActorSyncTime = Time.unscaledTime + 1.5f;
                SyncBridgeDollsWithWardrobe();
            }
        }

        private static bool _perfProfileResolved;
        private static bool _perfFallbackLogged;
        private static PropertyInfo _piStageMaxPixels, _piStageMinScale, _piStageMaxScale, _piBridgePhysMode, _piPerfInit, _piPerfGen;
        private static int _cachedPerfGen = -1;
        private static float _cachedStageMaxPixels = 3686400f, _cachedStageMinScale = 0.75f, _cachedStageMaxScale = 1.0f;
        private static int _cachedBridgePhysMode = 1;

        private static void EnsurePerfProfileProps()
        {
            if (_perfProfileResolved) return;
            _perfProfileResolved = true;
            try
            {
                var t = Type.GetType("Gfl2.Destroyer.PerformanceProfile, DestroyerAppearance", false);
                if (t == null)
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        t = asm.GetType("Gfl2.Destroyer.PerformanceProfile", false);
                        if (t != null) break;
                    }
                }
                if (t != null)
                {
                    _piPerfInit = t.GetProperty("Initialized", BindingFlags.Public | BindingFlags.Static);
                    _piPerfGen = t.GetProperty("Generation", BindingFlags.Public | BindingFlags.Static);
                    _piStageMaxPixels = t.GetProperty("StageMaxPixels", BindingFlags.Public | BindingFlags.Static);
                    _piStageMinScale = t.GetProperty("StageMinScale", BindingFlags.Public | BindingFlags.Static);
                    _piStageMaxScale = t.GetProperty("StageMaxScale", BindingFlags.Public | BindingFlags.Static);
                    _piBridgePhysMode = t.GetProperty("BridgePhysicsMode", BindingFlags.Public | BindingFlags.Static);
                }
            }
            catch { }
        }

        private static bool IsPerfProfileReady()
        {
            EnsurePerfProfileProps();
            try
            {
                if (_piPerfInit != null && (bool)_piPerfInit.GetValue(null, null))
                {
                    int gen = _piPerfGen != null ? (int)_piPerfGen.GetValue(null, null) : 0;
                    if (gen != _cachedPerfGen || _cachedPerfGen < 0)
                    {
                        if (_piStageMaxPixels != null) _cachedStageMaxPixels = (float)_piStageMaxPixels.GetValue(null, null);
                        if (_piStageMinScale != null) _cachedStageMinScale = (float)_piStageMinScale.GetValue(null, null);
                        if (_piStageMaxScale != null) _cachedStageMaxScale = (float)_piStageMaxScale.GetValue(null, null);
                        if (_piBridgePhysMode != null) _cachedBridgePhysMode = (int)_piBridgePhysMode.GetValue(null, null);
                        _cachedPerfGen = gen;
                    }
                    return true;
                }
            }
            catch { }
            if (!_perfFallbackLogged)
            {
                _perfFallbackLogged = true;
                Plugin.Log?.LogInfo("[BridgeSceneStage] PerformanceProfile unavailable; using unified VRAM fallback thresholds (7168/11264/15000 MiB).");
            }
            return false;
        }

        private static void ReadStageBudget(out float budget, out float minScale, out float maxScale)
        {
            if (IsPerfProfileReady() && _piStageMaxPixels != null && _piStageMinScale != null && _piStageMaxScale != null)
            {
                budget = _cachedStageMaxPixels;
                minScale = _cachedStageMinScale;
                maxScale = _cachedStageMaxScale;
                return;
            }
            int videoMiB = SystemInfo.graphicsMemorySize;
            if (videoMiB >= 15000 && (Screen.width >= 3200 || Screen.height >= 1800))
            {
                budget = 8294400f; minScale = 1.0f; maxScale = 1.5f;
            }
            else if (videoMiB >= 11264)
            {
                budget = 3686400f; minScale = 0.75f; maxScale = 1.0f;
            }
            else
            {
                budget = 2073600f; minScale = 0.5f; maxScale = 1.0f;
            }
        }

        private static int ReadBridgePhysicsMode()
        {
            if (IsPerfProfileReady() && _piBridgePhysMode != null)
                return _cachedBridgePhysMode;
            int videoMiB = SystemInfo.graphicsMemorySize;
            if (videoMiB <= 0 || videoMiB < 7168) return 2;
            return videoMiB >= 15000 && (Screen.width >= 3200 || Screen.height >= 1800) ? 0 : 1;
        }

        private void LateUpdate()
        {
            if (!IsLoaded || StageRoot == null || !StageRoot.activeInHierarchy) return;
            _take?.Unapply();
            RestorePanelPose();
            RestoreAdjutantGaze();
            RestoreStance();
            int bpMode = ReadBridgePhysicsMode();
            _adjutantActor?.SetResidentSkin(NaturalStandingEnabled && ResidentMotionEnabled && _adjutantActor.Resident != null);
            _adjutantActor?.StepPose(skipSecondary: !FaceBusy && bpMode >= 2, halfRateSecondary: false);
            if(NaturalStandingEnabled && ResidentMotionEnabled && _adjutantActor?.Resident!=null)
                _adjutantActor.Resident.Apply(_adjutantActor,Time.unscaledDeltaTime);
            else ApplyStandingPose();
            ApplyAdjutantGaze();
            if(!ResidentMotionEnabled || _adjutantActor?.Resident==null)SettleHangingPanels();
            if(FaceBusy)UpdateFace(Mathf.Min(.12f,Time.unscaledDeltaTime));
            TickProjectionShadow();
            _rosterSeconds+=Mathf.Min(.1f,Time.unscaledDeltaTime);
            for (int i = 0; i < _escortActors.Length; i++)
                TickCrew(_escortActors[i], skipSecondary: bpMode >= 2, halfRateSecondary: bpMode == 1);
        }

        private void ApplyCameraBlend(float tRaw)
        {
            float t = tRaw < 0.5f ? 4f * tRaw * tRaw * tRaw : 1f - Mathf.Pow(-2f * tRaw + 2f, 3f) * 0.5f;

            Vector3 p0 = _bridgeCamLocalPos;
            Vector3 p2 = _holoCamLocalPos;
            Vector3 p1 = Vector3.Lerp(p0, p2, 0.48f) + new Vector3(0f, 0.82f, -0.35f);

            if (Plugin.CfgCameraBreathing != null && Plugin.CfgCameraBreathing.Value && t < 0.99f)
            {
                float bt = Time.unscaledTime;
                Vector3 breath = new Vector3(Mathf.Sin(bt * 0.65f) * 0.010f, Mathf.Sin(bt * 1.15f) * 0.008f, Mathf.Cos(bt * 0.52f) * 0.010f);
                // Reduce parallax when moving from the wide lens to the long lens.
                float lens = Mathf.Tan(.5f * _bridgeCamFov * Mathf.Deg2Rad) / Mathf.Tan(24.3f * Mathf.Deg2Rad);
                p0 += breath * (Mathf.Min(1f,lens) * (1f - t));
            }

            float u = 1f - t;
            Vector3 pos = u * u * p0 + 2f * u * t * p1 + t * t * p2;
            Quaternion rot = Quaternion.Slerp(_bridgeCamLocalRot, _holoCamLocalRot, t);
            float fov = Mathf.Lerp(_bridgeCamFov, _holoCamFov, t);

            StageCamera.transform.localPosition = pos;
            StageCamera.transform.localRotation = rot;
            StageCamera.fieldOfView = fov;
        }

        // =====================================================================
        // Reflection-safe DestroyerAppearance 3D Doll Spawner & Escort Reader
        // =====================================================================

        private void EnsureWardrobeTypes()
        {
            if (_daType != null) return;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (_daType == null)
                    _daType = asm.GetType("Gfl2.Destroyer.DestroyerAppearance", false);
                if (_echelonSettingsType == null)
                    _echelonSettingsType = asm.GetType("Gfl2.Destroyer.EchelonSettings", false);
                if (_facialEngineType == null)
                    _facialEngineType = asm.GetType("Gfl2.Destroyer.FacialExpressionEngine", false);
                if (_daType != null && _echelonSettingsType != null && _facialEngineType != null)
                    break;
            }
        }

        public List<CharacterOptionItem> GetAvailableAdjutantOptions()
        {
            var list=new List<CharacterOptionItem>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            try{
                EnsureWardrobeTypes();
                var da=_daType?.GetField("Instance",AllFlags)?.GetValue(null);
                var catalog=da==null?null:_daType.GetField("catalog",AllFlags)?.GetValue(da);
                var chars=catalog?.GetType().GetProperty("PlayableCharacters",AllFlags)?.GetValue(catalog) as IEnumerable;
                if(chars==null)return list;
                foreach(var ch in chars){
                    if(!IsBridgeDoll(ch))continue;
                    var type=ch.GetType();
                    string key=type.GetField("id",AllFlags)?.GetValue(ch)as string;
                    if(!seen.Add(key))continue;
                    string label=type.GetField("name",AllFlags)?.GetValue(ch)as string??key;
                    var id=RememberedLook(catalog,key)??FirstLook(ch,key);
                    if(id==null)continue;
                    list.Add(new CharacterOptionItem{RoleId=key,ChoiceId=id,CardId=id.Substring(0,id.LastIndexOf('.')),
                        CharacterName=label,DisplayLabel=label});
                }
            }catch(Exception e){_log?.LogWarning("[Bridge] Adjutant roster unavailable: "+e.Message);}
            return list;
        }

        public string GetActiveEscortSummary(out int activeCount)
        {
            activeCount = 0;
            var names = new List<string>(4);
            try
            {
                var ids = ResolveActiveEscortChoiceIds(out var displayNames);
                for (int i = 0; i < 4; i++)
                {
                    if (!string.IsNullOrEmpty(ids[i]))
                    {
                        activeCount++;
                        if (!string.IsNullOrEmpty(displayNames[i]))
                            names.Add(ExiliumLanguage.Display(displayNames[i]));
                    }
                }
            }
            catch { }
            if (activeCount == 0) return ExiliumLanguage.Display("暂无随行护航 (单人孤狼)");
            return ExiliumLanguage.Choice($"护航 {activeCount}/4: ", $"Escorts {activeCount}/4 · ") + string.Join(" · ", names.Take(3)) + (names.Count > 3 ? "…" : "");
        }

        public void ForceRefreshDolls()
        {
            _nextActorSyncTime = 0f;
            SyncBridgeDollsWithWardrobe();
        }

        private void SyncBridgeDollsWithWardrobe()
        {
            if(FaceBusy)return;
            try
            {
                EnsureWardrobeTypes();
                var da = _daType?.GetField("Instance", AllFlags)?.GetValue(null);
                var catalog = da != null ? _daType.GetField("catalog", AllFlags)?.GetValue(da) : null;
                if (da == null || catalog == null) return;

                string wantedAdj=ResolveRole(catalog,_previewRole??Plugin.CfgAdjutantChoiceId?.Value??DefaultDoll);
                if (_adjutantActor == null || _adjutantActor.ChoiceId != wantedAdj)
                {
                    if(_portraitOwner==this)_litSubject=null;
                    _adjutantActor?.DestroyActor();
                    Vector3 adjPos = ToVec3(Manifest.adjutantPoint?.pos, new Vector3(-3.86f, 0.660f, 0.30f));
                    Quaternion adjRot = ToQuat(Manifest.adjutantPoint?.rot, new Quaternion(0f, -0.69466f, 0f, 0.71934f));
                    _activeAdjutantDisplayName="—";
                    _adjutantActor = TrySpawnBridgeDoll(catalog, wantedAdj, "BridgeAdjutant", adjPos, adjRot, out string dispName);
                    if (!string.IsNullOrEmpty(dispName))
                        _activeAdjutantDisplayName = dispName;
                }

                string[] escortIds=SeatPlan(catalog, ResolveActiveEscortChoiceIds(out _), _adjutantActor?.ChoiceId);
                for (int i = 0; i < 4; i++)
                {
                    string eid = escortIds[i];
                    if (string.IsNullOrEmpty(eid))
                    {
                        if (_escortActors[i] != null)
                        {
                            _escortActors[i].DestroyActor();
                            _escortActors[i] = null;
                        }
                        continue;
                    }

                    int anchor=i;
                    if (_escortActors[i] == null || _escortActors[i].ChoiceId != eid || _escortActors[i].Anchor != anchor)
                    {
                        _escortActors[i]?.DestroyActor();
                        var point=Manifest.escortPoints?.FirstOrDefault(p=>p!=null&&p.slot==anchor);
                        Vector3 ePos=ToVec3(point?.pos,ChartSeats[anchor]);
                        Vector3 look=ToVec3(point?.lookAt,_holoTableLocalCenter);
                        Vector3 dir=Vector3.ProjectOnPlane(look-ePos,Vector3.up);
                        var eRot=dir.sqrMagnitude>.0001f?Quaternion.LookRotation(dir,Vector3.up):Quaternion.identity;
                        _escortActors[i]=TryBindMember(catalog,eid,"BridgeEscort_"+(i+1),ePos,eRot,anchor,out _);
                    }
                }
            }
            catch (Exception ex)
            {
                _log?.LogDebug("[ElmoMainMenu] Doll sync note: " + ex.Message);
            }
        }

        private string[] ResolveActiveEscortChoiceIds(out string[] charNames)
        {
            var ids = new string[4];
            charNames = new string[4];
            try
            {
                EnsureWardrobeTypes();
                var da = _daType?.GetField("Instance", AllFlags)?.GetValue(null);
                if (da == null) return ids;

                var catalog = _daType.GetField("catalog", AllFlags)?.GetValue(da);
                // Use the same physical seats as the PMC request. SeatPlan may hide a duplicate
                // portrait in the 3D scene, but neither that nor missing artwork costs a squad slot.
                var readSeats = _daType.GetMethod("GetRequestedEscortIds501", AllFlags, null, Type.EmptyTypes, null);
                if (readSeats != null)
                {
                    if (!(readSeats.Invoke(da, null) is string[] requested) || requested.Length != ids.Length)
                        return ids;
                    Array.Copy(requested, ids, ids.Length);
                    for (int i = 0; i < ids.Length; i++)
                    {
                        if (string.IsNullOrEmpty(ids[i])) continue;
                        DollChoice(catalog, ids[i], out var character);
                        charNames[i] = character?.GetType().GetField("name", AllFlags)?.GetValue(character) as string ?? ids[i];
                    }
                    return ids;
                }
                // A separately installed older wardrobe has no managed roster interface.
                var assignments = _daType.GetProperty("Assignments", AllFlags)?.GetValue(da)
                               ?? _daType.GetField("assignments", AllFlags)?.GetValue(da);

                bool masterOn = true;
                MethodInfo getSlotMi = null;
                if (_echelonSettingsType != null)
                {
                    var curCfg = _echelonSettingsType.GetProperty("Current", AllFlags)?.GetValue(null);
                    if (curCfg != null && curCfg.GetType().GetField("MasterEnabled", AllFlags)?.GetValue(curCfg) is bool mb)
                        masterOn = mb;
                    getSlotMi = _echelonSettingsType.GetMethod("GetSlot", AllFlags);
                }
                if (!masterOn) return ids;

                if(catalog==null || assignments==null)return ids;
                var resolve=assignments.GetType().GetMethod("GetEffectiveForTarget",AllFlags,null,new[]{typeof(string)},null);
                var rules=resolve==null?assignments.GetType().GetField("rules",AllFlags)?.GetValue(assignments) as IDictionary:null;

                for (int i = 0; i < 4; i++)
                {
                    bool deployOn = true;
                    if (getSlotMi != null)
                    {
                        var sc = getSlotMi.Invoke(null, new object[] { i + 1 });
                        if (sc != null && sc.GetType().GetField("DeployEnabled", AllFlags)?.GetValue(sc) is bool db)
                            deployOn = db;
                    }
                    if (!deployOn) continue;

                    string key = "escort." + (i + 1);
                    string raw=resolve==null?rules?[key] as string:resolve.Invoke(assignments,new object[]{key}) as string;
                    string id=DollChoice(catalog,raw,out var ch);
                    if(id==null)continue;
                    ids[i]=id;
                    charNames[i]=ch.GetType().GetField("name",AllFlags)?.GetValue(ch) as string??id;
                }
            }
            catch(Exception ex){_log?.LogDebug("[Bridge] Roster refresh: "+ex.GetBaseException().Message);}
            return ids;
        }

        private SpawnedDollActor TrySpawnBridgeDoll(
            object catalog,
            string choiceId,
            string actorName,
            Vector3 localPos,
            Quaternion localRot,
            out string characterShortName)
            =>TryBindMember(catalog,choiceId,actorName,localPos,localRot,-1,out characterShortName);

        private SpawnedDollActor TryBindMember(object catalog,string choiceId,string actorName,Vector3 localPos,
            Quaternion localRot,int seat,out string characterShortName)
        {
            characterShortName = null;
            GameObject rootGo=null;
            SpawnedDollActor actor=null;
            if (string.IsNullOrEmpty(choiceId) || catalog == null || DollChoice(catalog,choiceId,out _)==null) return null;

            try
            {
                EnsureWardrobeTypes();
                var catType = catalog.GetType();
                var choicesDict = catType.GetField("choices", AllFlags)?.GetValue(catalog) as IDictionary;
                if (choicesDict != null && choicesDict.Contains(choiceId))
                {
                    var wc = choicesDict[choiceId];
                    var chObj = wc?.GetType().GetField("Character", AllFlags)?.GetValue(wc);
                    characterShortName = chObj?.GetType().GetField("name", AllFlags)?.GetValue(chObj) as string;
                }

                var getPackMi = catType.GetMethod("Get", AllFlags, null, new[] { typeof(string) }, null);
                var pack = getPackMi?.Invoke(catalog, new object[] { choiceId });
                if (pack == null) return null;
                var packType = pack.GetType();

                var bindMi = packType.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "Bind" && m.GetParameters().Length == 3);
                var matsMi = packType.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "Materials" && m.GetParameters().Length == 1);
                var meshMi = packType.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "ResolveSlotMesh");

                packType.GetMethod("EnsureMeshReady", AllFlags)?.Invoke(pack, null);
                packType.GetMethod("EnsureMaterialsReady", AllFlags)?.Invoke(pack, null);
                matsMi?.Invoke(pack, new object[] { 0 });

                rootGo = new GameObject(actorName);
                rootGo.layer = BridgeLayer;
                rootGo.transform.SetParent(StageRoot.transform, false);
                rootGo.transform.localPosition = localPos;
                rootGo.transform.localRotation = localRot;
                // Match authentic GFL2 architectural stature relative to 02Aimo_Command_Room_GFPC 2F railing & 1F table
                float worldStatureScale = actorName == "BridgeAdjutant" ? 0.955f : 0.875f;
                rootGo.transform.localScale = Vector3.one * worldStatureScale;

                // Step 1: Build parented driver skeleton at exact Bind.inverse (Base HumanPelvis directly under rootGo)
                // so OriginalRig constructor calibrates against 100% pure unmodified Bind.inverse rest transforms!
                var lookup = BuildParentedRestSkeletonLookup(pack, packType, rootGo.transform);

                var createRigMi = packType.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "CreateOriginalRig");
                if (createRigMi == null) { Destroy(rootGo); return null; }

                int ownerBodyId = rootGo.GetInstanceID();
                var rigParams = createRigMi.GetParameters();
                var args = new object[rigParams.Length];
                args[0] = lookup;
                if (rigParams.Length > 1) args[1] = true; // portrait: true
                if (rigParams.Length > 2) args[2] = null;
                if (rigParams.Length > 3) args[3] = ownerBodyId;
                for (int p = 4; p < rigParams.Length; p++)
                    args[p] = rigParams[p].HasDefaultValue ? rigParams[p].DefaultValue : null;

                var rig = createRigMi.Invoke(pack, args);
                if (rig == null) { Destroy(rootGo); return null; }
                var rigType = rig.GetType();

                // Step 2: Now that OriginalRig is constructed, lower driver arms from horizontal T-pose (~68 deg down)
                // and gently adduct driver thighs (~2.8 deg inward) so OriginalRig.ApplyNaturalUnarmedArms engages at 100%
                // and places arms, wrists, fingers & legs in GFL2's exact unarmed feminine standing posture!
                ApplyNaturalStandingDriverPosture(rootGo.transform, lookup);

                var motionObj = packType.GetProperty("Motion", AllFlags)?.GetValue(pack)
                             ?? packType.GetField("Motion", AllFlags)?.GetValue(pack);

                actor = new SpawnedDollActor
                {
                    Anchor=seat,
                    Catalog=catalog,
                    Variant=_variantOwner!=null && !ReferenceEquals(_variantOwner.GetValue(pack),pack)?pack:null,
                    ChoiceId = choiceId,
                    Root = rootGo,
                    OwnerBodyId = ownerBodyId,
                    RigInstance = rig,
                    WardrobePack = pack,
                    PoseMethod = rigType.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "Pose" && m.GetParameters().Length == 8),
                    AnimTimeProp = rigType.GetProperty("AnimationTime", AllFlags),
                    MotionInstance = motionObj,
                    ApplyFacialEngineMethod = _facialEngineType?.GetMethods(AllFlags).FirstOrDefault(m => m.Name == "ApplyToRenderer" && m.GetParameters().Length == 12),
                    FallbackApplyExprMethod = motionObj?.GetType().GetMethods(AllFlags).FirstOrDefault(m => m.Name == "ApplyExpressions" && m.GetParameters().Length == 5)
                };

                var proxyBones = rigType.GetProperty("ProxyBones", AllFlags)?.GetValue(rig) as Transform[]
                              ?? rigType.GetField("proxy", AllFlags)?.GetValue(rig) as Transform[];
                var boneIds = rigType.GetProperty("BoneIds", AllFlags)?.GetValue(rig) as Dictionary<string, int>
                           ?? rigType.GetField("ids", AllFlags)?.GetValue(rig) as Dictionary<string, int>;
                if(actorName=="BridgeAdjutant"||actor.AtTable){
                    actor.Joints=proxyBones;actor.JointIndex=boneIds;
                    actor.Sight=BindAdjutantGaze(rootGo.transform,proxyBones,boneIds);
                    actor.Stance=BindStandingPose(actor,proxyBones,boneIds);
                }

                var origLib = packType.GetProperty("OriginalLibrary", AllFlags)?.GetValue(pack)
                           ?? packType.GetField("originalLibrary", AllFlags)?.GetValue(pack);
                var nativeLayer = origLib != null
                    ? (origLib.GetType().GetProperty("Layer", AllFlags)?.GetValue(origLib)
                       ?? origLib.GetType().GetField("layer", AllFlags)?.GetValue(origLib))
                    : null;
                var regLayerMi = nativeLayer?.GetType().GetMethods(AllFlags).FirstOrDefault(m => m.Name == "Register");

                for (int slot = 0; slot < 3; slot++)
                {
                    var binding = bindMi?.Invoke(pack, new object[] { slot, lookup, rig });
                    var mats = matsMi?.Invoke(pack, new object[] { slot }) as Material[];
                    if (binding == null || mats == null) continue;

                    var bType = binding.GetType();
                    var bones = bType.GetField("Bones", AllFlags)?.GetValue(binding) as Transform[]
                             ?? bType.GetProperty("Bones", AllFlags)?.GetValue(binding) as Transform[];
                    var mesh = MainMenuCast.As<Mesh>(meshMi?.Invoke(pack, new object[] { slot, false }));
                    if (bones == null || mesh == null) continue;

                    var slotGo = new GameObject($"DollSlot_{slot}");
                    slotGo.layer = BridgeLayer;
                    slotGo.transform.SetParent(rootGo.transform, false);

                    var smr = slotGo.AddComponent<SkinnedMeshRenderer>();
                    actor.Slots[slot] = smr;
                    if (proxyBones != null && boneIds != null && boneIds.TryGetValue("Root_M", out int rootIdx) && rootIdx >= 0 && rootIdx < proxyBones.Length)
                        smr.rootBone = proxyBones[rootIdx];
                    // Assign bones BEFORE sharedMesh so Unity 6000.5 SkinnedMeshRenderer always caches skinning matrices with the full bone palette.
                    smr.bones = bones;
                    smr.sharedMesh = mesh;
                    smr.sharedMaterials = mats;
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.skinnedMotionVectors = false;
                    smr.lightProbeUsage = LightProbeUsage.Off;
                    smr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    smr.shadowCastingMode = ShadowCastingMode.Off;
                    smr.receiveShadows = false;
                    smr.localBounds = new Bounds(Vector3.zero, new Vector3(4.5f, 4.5f, 4.5f));

                    if(slot==2 && actor.Sight!=null)BindIrisSurfaces(actor.Sight,mesh,bones,!actor.AtTable);
                    if (slot == 2 && mesh.blendShapeCount > 0)
                    {
                        actor.HeadRenderer = smr;
                        actor.FaceWeights = new float[mesh.blendShapeCount];
                        actor.BaseFaceMesh = mesh;
                    }

                    if (nativeLayer != null && regLayerMi != null)
                    {
                        var rps = regLayerMi.GetParameters();
                        var rargs = new object[rps.Length];
                        rargs[0] = smr;
                        rargs[1] = rig;
                        rargs[2] = slot;
                        if (rps.Length > 3) rargs[3] = true;
                        if (rps.Length > 4) rargs[4] = null;
                        if (rps.Length > 5) rargs[5] = rootGo.transform;
                        if (rps.Length > 6) rargs[6] = false;
                        if (rps.Length > 7) rargs[7] = "elmo_bridge_" + actorName;
                        regLayerMi.Invoke(nativeLayer, rargs);
                        actor.RegisteredLayers.Add(Tuple.Create(nativeLayer, smr));
                    }
                }

                SetLayerRecursively(rootGo.transform, BridgeLayer);

                // Pre-settle hair & cape SecondaryPhysics 20 steps so Frame 0 already drapes cleanly behind glutes & shoulders!
                for (int pre = 0; pre < 20; pre++)
                    actor.StepPose();

                if(actorName=="BridgeAdjutant" || actor.AtTable){
                    try{
                        actor.Resident=ResidentIdle.Load(this,Path.Combine(_assetsDir,"bridge_idle.bin"),actor,proxyBones,boneIds);
                        if(ResidentMotionEnabled && NaturalStandingEnabled && actor.Resident!=null){
                            actor.SetResidentSkin(true);
                            actor.Resident.Apply(actor,0);
                            if(actor.AtTable){
                                actor.Post=CreatePost(actor);
                                actor.Resident.BindLong(actor,proxyBones,boneIds);
                            }
                        }
                    }catch(Exception ex){
                        _log?.LogWarning("[Bridge] Resident pose unavailable for "+choiceId+": "+ex.Message);
                        if(!actor.AtTable){actor.SetResidentSkin(false);actor.Resident=null;}
                    }
                }
                return actor;
            }
            catch (Exception ex)
            {
                if(actor!=null)actor.DestroyActor();else if(rootGo)Destroy(rootGo);
                _log?.LogWarning($"[ElmoMainMenu] Failed spawning bridge doll '{choiceId}': {ex.Message}");
                return null;
            }
        }

        private static Dictionary<string, Transform> BuildParentedRestSkeletonLookup(object pack, Type packType, Transform actorRoot)
        {
            var lookup = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var nativeArr = packType.GetField("rig", AllFlags)?.GetValue(pack) as Array;

            if (nativeArr != null && nativeArr.Length > 0)
            {
                int n = nativeArr.Length;
                var elemType = nativeArr.GetValue(0).GetType();
                var nameFi = elemType.GetField("Name", AllFlags);
                var bindFi = elemType.GetField("Bind", AllFlags);
                var parentFi = elemType.GetField("Parent", AllFlags);

                var trs = new Transform[n];
                var parentIndices = new int[n];
                var restPosInActor = new Vector3[n];
                var restRotInActor = new Quaternion[n];

                for (int i = 0; i < n; i++)
                {
                    parentIndices[i] = -1;
                    object nb = nativeArr.GetValue(i);
                    if (nb == null) continue;
                    string bName = nameFi?.GetValue(nb) as string;
                    if (string.IsNullOrEmpty(bName)) continue;

                    Matrix4x4 restInActor = Matrix4x4.identity;
                    if (bindFi?.GetValue(nb) is Matrix4x4 bindMat)
                        restInActor = bindMat.inverse;
                    if (parentFi?.GetValue(nb) is int pIdx)
                        parentIndices[i] = pIdx;

                    restPosInActor[i] = new Vector3(restInActor.m03, restInActor.m13, restInActor.m23);
                    restRotInActor[i] = restInActor.rotation;

                    var bGo = new GameObject(bName);
                    bGo.layer = BridgeLayer;
                    bGo.transform.SetParent(actorRoot, false);
                    trs[i] = bGo.transform;
                    if (!lookup.ContainsKey(bName))
                        lookup[bName] = bGo.transform;
                }

                // Wire real parent-child limb chains while strictly keeping Base HumanPelvis directly under actorRoot
                // (required by OriginalRig.cs:382 holder.SetParent(nativePelvis.parent, false)!)
                for (int i = 0; i < n; i++)
                {
                    var t = trs[i];
                    if (t == null) continue;
                    bool isPelvis = string.Equals(t.name, "Base HumanPelvis", StringComparison.Ordinal);
                    int pIdx = parentIndices[i];
                    if (!isPelvis && pIdx >= 0 && pIdx < n && trs[pIdx] != null)
                        t.SetParent(trs[pIdx], false);
                    else
                        t.SetParent(actorRoot, false);
                }

                // Place every bone in topological parent-before-child order at exact Bind.inverse pose
                var placed = new bool[n];
                void PlaceRecursive(int idx)
                {
                    if (idx < 0 || idx >= n || placed[idx]) return;
                    int p = parentIndices[idx];
                    if (p >= 0 && p < n && p != idx && !placed[p])
                        PlaceRecursive(p);
                    placed[idx] = true;
                    var t = trs[idx];
                    if (t == null) return;
                    t.position = actorRoot.TransformPoint(restPosInActor[idx]);
                    t.rotation = actorRoot.rotation * restRotInActor[idx];
                    t.localScale = Vector3.one;
                }
                for (int i = 0; i < n; i++)
                    PlaceRecursive(i);
            }

            if (!lookup.ContainsKey("Base HumanPelvis"))
            {
                var pelGo = new GameObject("Base HumanPelvis");
                pelGo.layer = BridgeLayer;
                pelGo.transform.SetParent(actorRoot, false);
                pelGo.transform.localPosition = new Vector3(0f, 0.90f, 0f);
                pelGo.transform.localRotation = Quaternion.Euler(-90f, -90f, 0f);
                lookup["Base HumanPelvis"] = pelGo.transform;
            }

            return lookup;
        }

        private static void ApplyNaturalStandingDriverPosture(Transform actorRoot, Dictionary<string, Transform> lookup)
        {
            if (actorRoot == null || lookup == null) return;

            // 1. Swing driver arms down ~68 deg from EFT's horizontal T-pose so LocomotionPosture.ApplyUnarmedArm
            //    sees downDot > 0.90 (hangWeight == 1.00) and sculpts shoulders, elbows, wrists & all 30 fingers
            //    into GFL2's natural waist-draped unarmed standing posture!
            LowerDriverArmFromTPose(actorRoot, lookup, "Base HumanLUpperarm", "Base HumanLPalm");
            LowerDriverArmFromTPose(actorRoot, lookup, "Base HumanRUpperarm", "Base HumanRPalm");

            // 2. Gently adduct EFT's wide male T-pose leg stance inward to a natural feminine standing stance (~8.4cm half-span)
            AdductDriverLegStance(actorRoot, lookup, "Base HumanLThigh1", "Base HumanLFoot");
            AdductDriverLegStance(actorRoot, lookup, "Base HumanRThigh1", "Base HumanRFoot");
        }

        private static void LowerDriverArmFromTPose(Transform actorRoot, Dictionary<string, Transform> lookup, string upperName, string palmName)
        {
            if (!lookup.TryGetValue(upperName, out var upper) || !lookup.TryGetValue(palmName, out var palm) || upper == null || palm == null)
                return;

            Vector3 curVec = palm.position - upper.position;
            if (curVec.sqrMagnitude < 1e-4f) return;
            Vector3 curDir = curVec.normalized;
            Vector3 desDir = (curDir * 0.24f - actorRoot.up * 0.97f + actorRoot.forward * 0.05f).normalized;
            upper.rotation = Quaternion.FromToRotation(curDir, desDir) * upper.rotation;
        }

        private static void AdductDriverLegStance(Transform actorRoot, Dictionary<string, Transform> lookup, string thighName, string footName)
        {
            if (!lookup.TryGetValue(thighName, out var thigh) || !lookup.TryGetValue(footName, out var foot) || thigh == null || foot == null)
                return;

            Vector3 hipLocal = actorRoot.InverseTransformPoint(thigh.position);
            Vector3 footLocal = actorRoot.InverseTransformPoint(foot.position);
            if (Mathf.Abs(footLocal.x) <= 0.088f) return;

            Vector3 curLocalVec = footLocal - hipLocal;
            float legLen = curLocalVec.magnitude;
            if (legLen < 0.2f) return;

            float targetFootX = Mathf.Sign(footLocal.x) * 0.086f;
            float dx = targetFootX - hipLocal.x;
            float dz = footLocal.z - hipLocal.z;
            float dy = -Mathf.Sqrt(Mathf.Max(0.04f, legLen * legLen - dx * dx - dz * dz));
            Vector3 desLocalVec = new Vector3(dx, dy, dz);

            Vector3 curWorldDir = actorRoot.TransformDirection(curLocalVec.normalized);
            Vector3 desWorldDir = actorRoot.TransformDirection(desLocalVec.normalized);
            thigh.rotation = Quaternion.FromToRotation(curWorldDir, desWorldDir) * thigh.rotation;
        }

        private void FinalizeStaticBridgeMeshes()
        {
            var pending = _finalizeStaticMeshes;
            _finalizeStaticMeshes = null;
            if (pending == null || pending.Count == 0 || StageRoot == null)
                return;

            var referenced = new HashSet<Mesh>();
            var keepReadable = new HashSet<Mesh>();
            void KeepReadable(Mesh m)
            {
                if (m == null) return;
                referenced.Add(m);
                keepReadable.Add(m);
            }

            foreach (var mf in StageRoot.GetComponentsInChildren<MeshFilter>(true))
                if (mf != null && mf.sharedMesh != null) referenced.Add(mf.sharedMesh);
            foreach (var smr in StageRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr != null && smr.sharedMesh != null) referenced.Add(smr.sharedMesh);
            foreach (var mc in StageRoot.GetComponentsInChildren<MeshCollider>(true))
                if (mc != null) KeepReadable(mc.sharedMesh);
            foreach (var ps in StageRoot.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null) continue;
                Il2CppParticleCompat.KeepShapeMeshes(ps, KeepReadable);
            }
            foreach (var psr in StageRoot.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (psr == null) continue;
                KeepReadable(psr.mesh);
                int count = psr.meshCount;
                if (count > 0)
                {
                    var arr = new Mesh[count];
                    int got = psr.GetMeshes(arr);
                    for (int i = 0; i < got; i++)
                        KeepReadable(arr[i]);
                }
            }

            var seen = new HashSet<Mesh>();
            int destroyed = 0;
            int uploaded = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                var m = pending[i];
                if (m == null || !seen.Add(m)) continue;
                if (m == _antPose || m == _antRim) continue;
                if (!referenced.Contains(m))
                {
                    _meshes.Remove(m);
                    Destroy(m);
                    destroyed++;
                }
                else if (m.isReadable && !keepReadable.Contains(m))
                {
                    m.UploadMeshData(true);
                    uploaded++;
                }
            }

            if (destroyed > 0 || uploaded > 0)
                _log?.LogInfo($"[ElmoMainMenu] Finalized static bridge meshes: uploadedNonReadable={uploaded}, destroyedOrphans={destroyed}.");
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            if (root == null) return;
            root.gameObject.layer = layer;
            int childCount = root.childCount;
            for (int i = 0; i < childCount; i++)
                SetLayerRecursively(root.GetChild(i), layer);
        }

        private static Vector3 ToVec3(float[] a, Vector3 def) =>
            (a != null && a.Length >= 3) ? new Vector3(a[0], a[1], a[2]) : def;

        private static Quaternion ToQuat(float[] a, Quaternion def) =>
            (a != null && a.Length >= 4) ? new Quaternion(a[0], a[1], a[2], a[3]) : def;

        private static string ReadStr(BinaryReader br)
        {
            ushort len = br.ReadUInt16();
            return len == 0 ? "" : Encoding.UTF8.GetString(br.ReadBytes(len));
        }

        private static Vector3 ReadVec3(BinaryReader br) =>
            new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        private static Vector4 ReadVec4(BinaryReader br) =>
            new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        private static Vector2[] ReadVec2Array(BinaryReader br, uint count)
        {
            return SceneArrayReader.Read<Vector2>(br, count, 8);
        }

        private static Vector3[] ReadVec3Array(BinaryReader br, uint count)
        {
            return SceneArrayReader.Read<Vector3>(br, count, 12);
        }

        private static Vector4[] ReadVec4Array(BinaryReader br, uint count)
        {
            return SceneArrayReader.Read<Vector4>(br, count, 16);
        }

        private static Color[] ReadColorArray(BinaryReader br, uint count)
        {
            return SceneArrayReader.Read<Color>(br, count, 16);
        }

        private static int[] ReadIntArrayFromUInt32(BinaryReader br, uint count)
        {
            return SceneArrayReader.Read<int>(br, count, 4);
        }

        private void OnDestroy()
        {
            DropFace();
            if (StageCamera) StageCamera.enabled = false;
            ReleaseHiddenPortrait();
            if(_portraitOwner==this){_portraitOwner=null;_litSubject=null;}
            ReleaseContact();
            ReleaseProjectionShadow();
            _tableAir?.Dispose();
            _tableAir=null;
            _adjutantActor?.DestroyActor();
            for (int i = 0; i < _escortActors.Length; i++)
                _escortActors[i]?.DestroyActor();
            if (StageCamera != null)
            {
                if (_afterEverythingCmd != null)
                    StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, _afterEverythingCmd);
                StageCamera.targetTexture = null;
            }
            if (_afterEverythingCmd != null)
            {
                _afterEverythingCmd.Release();
                _afterEverythingCmd = null;
            }
            if (_lightGlobalsCmd != null)
            {
                _lightGlobalsCmd.Release();
                _lightGlobalsCmd = null;
            }
            _gpuLightPosBuf = null;
            _gpuLightColBuf = null;
            _gpuLightAttenBuf = null;
            _gpuLightSpotBuf = null;
            if (_alphaSealQuadMesh != null)
            {
                Destroy(_alphaSealQuadMesh);
                _alphaSealQuadMesh = null;
            }
            ReleaseBloomPyramidResources();
            if (_bridgeProbeCubemap != null)
            {
                _bridgeProbeCubemap.Release();
                Destroy(_bridgeProbeCubemap);
                _bridgeProbeCubemap = null;
            }
            if (StageRenderTexture != null)
            {
                if (StageRenderTexture.IsCreated()) StageRenderTexture.Release();
                Destroy(StageRenderTexture);
            }
            if (StageDisplayTexture != null)
            {
                StageDisplayTexture.Release();
                Destroy(StageDisplayTexture);
            }
            if (_alphaSealMat != null) Destroy(_alphaSealMat);
            foreach (var m in _materials) if (m != null) Destroy(m);
            foreach (var ms in _meshes) if (ms != null) Destroy(ms);
            _finalizeStaticMeshes = null;
            foreach (var kv in _textures) if (kv.Value != null) Destroy(kv.Value);
            foreach (var kv in _cubemaps) if (kv.Value != null) Destroy(kv.Value);
            _cubemaps.Clear();
            _bridgeProbes.Clear();
            if (_softParticleTex != null) Destroy(_softParticleTex);
            if (_whiteTex != null) Destroy(_whiteTex);
            if (_flatBumpTex != null) Destroy(_flatBumpTex);
            if (_midGreyTex != null) Destroy(_midGreyTex);
            if (_ownsShaderBundle && _shaderBundle != null) _shaderBundle.Unload(true);
            if (StageRoot != null) Destroy(StageRoot);
        }
    }

    internal sealed class HoloSectorNode
    {
        public string Id;
        public string MongoId;
        public string LocalizedName;
        public string Description;
        public float NormX;
        public float NormY;
        public int EscapeTimeLimit;
        public int MinPlayers;
        public int MaxPlayers;
        public bool Locked;
        public bool QuestLocked, LevelLocked;
        public bool TimeChoice, PmcAllowed, IsIcebreaker;
        public int MinLevel, MaxLevel;
        public bool DisabledForScav;
        public bool HasAccessKeyRequirement;
        public bool HasBosses;
        public bool IsModMap;
    }
}
