using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI;
using UnityEngine;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;

namespace Gfl2.Destroyer
{
    [DefaultExecutionOrder(-32000)]
    internal sealed class EarlyWeaponShiftRestorer : MonoBehaviour
    {
        public EarlyWeaponShiftRestorer(IntPtr ptr) : base(ptr) { }
        internal DestroyerAppearance Owner;
        private void FixedUpdate() { Owner?.RestoreWeaponShiftsBeforeSimulation(); }
        private void Update() { Owner?.RestoreWeaponShiftsBeforeSimulation(); }
        private void LateUpdate() { Owner?.RestoreVisibleDrivers(); }
        private void OnDisable() { Owner?.RestoreVisibleDrivers(); Owner?.RestoreWeaponShiftsBeforeSimulation(); }
    }

    [BepInPlugin("local.gfl2.destroyerappearance", DestroyerAppearance.PluginName, DestroyerAppearance.PluginVersion)]
    [BepInDependency("top.himesamanoyume.miyakocarryservice", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.terkoiz.freecam", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.janky.hollywoodcam", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(CompassAirdropBridge.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("me.sol.sain", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.chazut.orbit", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class DestroyerAppearanceBootstrap : BasePlugin
    {
        internal static DestroyerAppearanceBootstrap Current { get; private set; }
        internal static string PluginLocation { get; private set; }
        private GameObject _hostGo;

        public override void Load()
        {
            ExiliumLanguage.Initialize(loadSubtitles: true);
            Current = this;
            PluginLocation = typeof(DestroyerAppearanceBootstrap).Assembly.Location;
            WardrobeIl2CppCompat.RegisterTypes();
            _hostGo = new GameObject("Gfl2DestroyerAppearanceHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_hostGo);
            var host = _hostGo.AddComponent<DestroyerAppearance>();
            host.BindBootstrap(Log, Config, PluginLocation);
        }
    }

    public sealed partial class DestroyerAppearance : MonoBehaviour
    {
        public DestroyerAppearance(IntPtr ptr) : base(ptr) { }
        internal ManualLogSource Logger { get; private set; }
        internal ConfigFile Config { get; private set; }
        internal sealed class PluginInfoShim { public string Location { get; set; } }
        internal PluginInfoShim Info { get; private set; }
        private bool _bootstrapBound;

        internal void BindBootstrap(ManualLogSource log, ConfigFile cfg, string location)
        {
            if (_bootstrapBound) return;
            _bootstrapBound = true;
            Logger = log;
            Config = cfg;
            Info = new PluginInfoShim { Location = location };
            InitializePlugin();
        }
        internal const string PluginVersion = "0.27.1";
        internal const string PluginName = "GFL2 Character Wardrobe";
        private sealed class Change
        {
            public PlayerBody Owner;
            public AppearancePack Pack;
            public SkinnedMeshRenderer Renderer;
            public Mesh Before, After;
            public Material[] Materials;
            public Transform[] Bones;
            public Bounds Bounds;
            public SkinQuality Quality;
            public Binding Binding;
            public MaterialPropertyBlock OriginalBlock;
            public MaterialPropertyBlock[] OriginalMaterialBlocks;
            public bool Registered;
            public float[] OriginalWeights, FaceWeights;
            public bool DeathFaceApplied;
            public OriginalRig SourceRig;
            public Rendering.NativeLayer Native;
            public OutfitRenderer Dedicated;
            public int Slot;

            public void Restore()
            {
                if (Registered) { if (Native != null) Native.Unregister(Renderer); Registered = false; }
                if (Dedicated != null) { Dedicated.Dispose(); return; }
                if (Renderer == null) return;
                if (Renderer.sharedMesh != After) return;
                Renderer.bones = Bones;
                Renderer.sharedMesh = Before;
                if (OriginalWeights != null)
                    for (int i = 0; i < OriginalWeights.Length; i++) Renderer.SetBlendShapeWeight(i, OriginalWeights[i]);
                Renderer.sharedMaterials = Materials;
                Renderer.quality = Quality;
                Renderer.localBounds = Bounds;
                Renderer.SetPropertyBlock(OriginalBlock);
                for (int i = 0; i < OriginalMaterialBlocks.Length; i++) Renderer.SetPropertyBlock(OriginalMaterialBlocks[i], i);
            }
        }

        internal static DestroyerAppearance Instance;

        private sealed class BodyOwner
        {
            internal PlayerBody Body;
            internal string ProfileId, PreviewProfile;
            internal string BoundCharacterId;
            internal bool Own, Portrait, IsCorpse, WasDead, CorpseSettled, AllowCovenantVisual, CachedIsFriendly;
            internal float DeadSince, NextWearScan;
            internal int StationaryFrames;
            // Full body binds can replace renderers even after a ragdoll has stopped.
            internal bool CorpseRenderersDirty;
            internal Vector3 LastPelvisPos;
            internal Quaternion LastPelvisRot;
            internal Player CachedPlayer;
            internal ObservedPlayerView CachedObserved;
            internal bool OwnerHostResolved;
            internal bool GearSyncDirty = true;
            internal int LastDeadCheckFrame = -1;
            internal bool LastDeadResult;
            internal int LastGearSyncFrame = -1;
            internal readonly GameObject[] LastHeadSlotModels = new GameObject[4];
            internal readonly int[] LastHeadSlotChildCounts = new int[4];
            internal readonly Dictionary<int, LODGroup> CachedSlotLodGroups = new Dictionary<int, LODGroup>(4);
            internal int HeldStateFrame = -1;
            internal Transform CachedHeldRootA, CachedHeldRootB;
            internal EFT.InventoryLogic.Item CachedItemInHands;
            // A1: Safe steady-state fast-path tracking (invalidated on pack swap, death/revive, rebind, or periodic full audit)
            internal readonly List<int> FastSeenKeys = new List<int>(4);
            internal readonly List<int> FastLodKeys = new List<int>(4);
            internal AppearancePack FastPack;
            internal OriginalRig FastRig;
            internal bool FastDeadState;
            internal bool FastHitboxSyncState;
            internal int FastBodySkinCount;
            internal float NextFullAuditAt;
            internal void InvalidateFastBind()
            {
                FastPack = null;
                FastRig = null;
                FastBodySkinCount = -1;
                FastSeenKeys.Clear();
                FastLodKeys.Clear();
                NextFullAuditAt = 0f;
            }
        }

        private GameWorld lastPrefetchedRaidWorld;
        private bool wasInBattleRaid;
        private int lastHiddenWearScanFrame = -1;
        private float raidHandoffPinUntil = -1f;
        private bool raidHandoffGameStartedSeen;
        private readonly HashSet<string> raidHandoffPins = new HashSet<string>(StringComparer.Ordinal);
        private ConfigEntry<PerformanceTier> performanceTierConfig;
        private ConfigEntry<EAdaptiveGuardMode> adaptiveGuardModeConfig;
        private ConfigEntry<int> selfTexEdgeConfig;
        private ConfigEntry<int> escortTexEdgeConfig;
        private ConfigEntry<int> enemyTexEdgeConfig;
        private ConfigEntry<bool> teammateTex1024Config;
        private ConfigEntry<bool> enableEnemyAppearancesConfig;
        private ConfigEntry<bool> skipTherapistLegacySceneConfig;
        private ConfigEntry<int> customStageMaxPixelsConfig;
        private ConfigEntry<float> customStageMinScaleConfig;
        private ConfigEntry<float> customStageMaxScaleConfig;
        private ConfigEntry<int> customShadowDirMaxConfig;
        private ConfigEntry<int> customShadowSpotSizeConfig;
        private ConfigEntry<bool> customShadowAllowNear2xConfig;
        private ConfigEntry<bool> customForceSingleFrameSunConfig;
        private ConfigEntry<float> customEscortPhysFullDistConfig;
        private ConfigEntry<float> customEscortPhysHalfDistConfig;
        private ConfigEntry<int> customEnemyPhysBudgetConfig;
        private ConfigEntry<int> customBridgePhysicsModeConfig;
        private ConfigEntry<int> customSkinMeshPackMaxMiBConfig;
        private ConfigEntry<int> customAudioCacheMaxMiBConfig;
        private ConfigEntry<bool> customLoungeRespectMipConfig;
        private ConfigEntry<int> customLoungeMaxAnisoConfig;
        private ConfigEntry<int> customMirrorMaxPixelsConfig;
        private ConfigEntry<int> customMirrorMsaaConfig;
        private ConfigEntry<bool> customFullResidentPreloadConfig;
        private ConfigEntry<float> customOutlineMaxDistConfig;
        private ConfigEntry<float> customBone2MaxDistEnemyConfig;
        private ConfigEntry<int> customSchemaVersionConfig;
        private ConfigEntry<int> legacyMigrationVersionConfig;
        private readonly List<ConfigurationManagerAttributes> customPerfAttrs = new List<ConfigurationManagerAttributes>(28);
        private bool suppressPerfConfigEvents;
        private bool perfResolutionSettled;
        private int lastSettledScreenW;
        private int lastSettledScreenH;
        private int pendingScreenW;
        private int pendingScreenH;
        private int pendingScreenStreak;
        private bool lastSettledHadDxgi;
        private bool lastKnownInBattleRaid;
        private static GUIStyle perfStatusStyle;

        private readonly Dictionary<int, BodyOwner> bodies = new Dictionary<int, BodyOwner>();
        private int lastVisibleAliveNpcs;
        private AppearanceSync sync;
        private ConfigEntry<bool> remoteAppearances;
        private ConfigEntry<int> previewMaxEdge;
        private ConfigEntry<bool> enabledConfig;
        private string wardrobePreviewId;
        private readonly HashSet<string> vanillaPreviewProfileIds = new HashSet<string>(StringComparer.Ordinal);
        private ConfigEntry<bool> showWornGear;
        private WardrobeCatalog catalog;
        internal WardrobeAssignments Assignments { get; private set; }
        internal DollAffinityStore Affinity { get; private set; }
        private WardrobeActors actors;
        private WardrobeUI wardrobe;
        private VoiceSubtitleOverlay subtitles;
        private WardrobeVoiceEvents voiceEvents;
        private Gfl2InteractionEngine interactions;
        private EchelonRaidManager echelon;
        // Run once per physics step on the persistent mod host. The native
        // steering stub also serves unrelated environment and render methods.
        private void FixedUpdate() => echelon?.RestoreEscortFacing();
        private EchelonTacticalHud tacticalHud;
        private readonly CovenantBraceletRenderer covenantBracelets = new CovenantBraceletRenderer();
        private ConfigEntry<bool> enemyRenderLodConfig;
        private ConfigEntry<bool> enemyClothPhysicsConfig;
        internal CharacterAudio Audio { get; private set; }
        private ConfigEntry<string> choiceConfig;

        private readonly Dictionary<int, AppearancePack> bodyPacks = new Dictionary<int, AppearancePack>();
        private readonly Dictionary<int, List<SkinnedMeshRenderer>> bodyRenderers = new Dictionary<int, List<SkinnedMeshRenderer>>();
        private readonly Dictionary<int, Player> bodyPlayers = new Dictionary<int, Player>();
        private readonly Dictionary<int, ObservedPlayerView> bodyObserved = new Dictionary<int, ObservedPlayerView>();
        private readonly Dictionary<int, int> bodyVisibleFrame = new Dictionary<int, int>();
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> poseFrustum = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> opticPoseFrustum = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private readonly Dictionary<int, bool> pauldronMeshCache = new Dictionary<int, bool>(64);
        private readonly List<float> pauldronAlongScratch = new List<float>(1024);
        private readonly Dictionary<long, WornTorsoRigEnvelope> torsoEnvelopeCache = new Dictionary<long, WornTorsoRigEnvelope>(32);
        private readonly List<Renderer> slotRenderersScratchA = new List<Renderer>(16);
        private readonly List<Renderer> slotRenderersScratchB = new List<Renderer>(16);
        private readonly List<Vector3> torsoPointsScratch = new List<Vector3>(8192);
        private readonly List<Vector3> torsoOneMeshScratch = new List<Vector3>(4096);
        private Mesh gearBakeScratchMesh;

        private struct ShiftedWeapon
        {
            public Transform Target;
            public Vector3 SavedLocalPosition;
            public Quaternion SavedLocalRotation;
            public bool RestoreRotation;
            public Animator PreviewAnimator;
        }

        private struct SavedMotionVectorState
        {
            public MotionVectorGenerationMode Mode;
            public bool SkinnedMotionVectors;
            public bool IsSkinned;
        }

        private readonly List<ShiftedWeapon> shiftedWeapons = new List<ShiftedWeapon>();
        private readonly Dictionary<Renderer, SavedMotionVectorState> savedWeaponMotion = new Dictionary<Renderer, SavedMotionVectorState>(128);
        private readonly Dictionary<int, int> sanitizedWeaponChildCount = new Dictionary<int, int>(64);
        private EarlyWeaponShiftRestorer earlyShiftRestorer;
        private bool preSkinningLoopInstalled;
        private int lastPreSkinningFrame = -1;
        private int lastWeaponShiftFrame = -1;
        private float nextPreSkinningLoopVerifyAt;
        private static readonly EFT.InventoryLogic.EquipmentSlot[] HolsteredWeaponSlots =
        {
            EFT.InventoryLogic.EquipmentSlot.Holster,
            EFT.InventoryLogic.EquipmentSlot.Scabbard,
            EFT.InventoryLogic.EquipmentSlot.FirstPrimaryWeapon,
            EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon
        };

        internal WardrobeCatalog Catalog { get { return catalog; } }
        internal string ChoiceId { get { return choiceConfig.Value; } }
        internal string PreviewOrSelectedId { get { return wardrobePreviewId != null && wardrobePreviewId != WardrobeAssignments.Original ? wardrobePreviewId : choiceConfig.Value; } }

        private bool IsOwnSkinDirectory(string directory)
        {
            if (catalog == null || string.IsNullOrEmpty(directory)) return false;
            if (enabledConfig != null && enabledConfig.Value && catalog.TryGetSkinDirectory(choiceConfig?.Value, out string ownDir) &&
                string.Equals(ownDir, directory, StringComparison.OrdinalIgnoreCase))
                return true;
            string scavId = EffectiveOwnScavSelection();
            if (!string.IsNullOrEmpty(scavId) && catalog.TryGetSkinDirectory(scavId, out string scavDir) &&
                string.Equals(scavDir, directory, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }
        internal bool AppearanceEnabled { get { return enabledConfig.Value; } }
        internal bool ShowRemoteAppearances
        {
            get { return remoteAppearances.Value; }
            set { remoteAppearances.Value = value; Config.Save(); }
        }
        internal string SharedStatus { get { return sync.Available ? "已连接共享外观服务" : "本机外观可用 · 共享服务未连接"; } }

        private HarmonyLib.Harmony ambientPatch;
        private TarkovApplication application;
        private readonly Dictionary<int, Change> changed = new Dictionary<int, Change>();
        private readonly Dictionary<Renderer, OutfitRenderer> dedicatedSkins = new Dictionary<Renderer, OutfitRenderer>();
        private readonly List<OutfitRenderer> dedicatedSkinList = new List<OutfitRenderer>(64);
        private readonly List<Renderer> tempRenderers = new List<Renderer>(16);
        private readonly List<Renderer> gearInspectRenderers = new List<Renderer>(16);
        private readonly HashSet<AppearancePack> retainedPacks = new HashSet<AppearancePack>();
        private int cameraDepth, cameraFrame = -1;
        private bool skinsMasked;
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly HashSet<string> notices = new HashSet<string>();
        private readonly List<int> remove = new List<int>();
        private readonly Dictionary<int, OriginalRig> originals = new Dictionary<int, OriginalRig>();
        private readonly HashSet<int> liveBodies = new HashSet<int>();
        private static EftFieldBinding PreviewCancel => EftReflectionBindings.ViewCancelField;
        private static EftFieldBinding BodyLayer => EftReflectionBindings.BodyLayerField;
        private static EftFieldBinding BodyHoodedDress => EftReflectionBindings.BodyHoodedDressField;
        private float menuModelFaultSince;
        private int menuModelRetryCount;
        private struct WearRecord
        {
            public PlayerBody Body;
            public bool SavedForceOff;
            public bool IsWeaponSlot;
            public PlayerBody.SlotView WeaponSlot;
            public Transform WeaponRoot;
            public Transform WeaponParent;
        }
        private readonly Dictionary<Renderer, WearRecord> hiddenWear = new Dictionary<Renderer, WearRecord>();
        // TrackWearMask is the only writer. Mirror its immutable record at the same
        // time as hiddenWear, including transfers of an already tracked renderer.
        private readonly Dictionary<Renderer, WearRecord> hiddenWeaponRenderers = new Dictionary<Renderer, WearRecord>();
        private readonly Dictionary<Renderer, WearRecord> hiddenSkinLods = new Dictionary<Renderer, WearRecord>();
        private readonly List<Renderer> expiredWear = new List<Renderer>();

        private sealed class PendingPreviewMask
        {
            internal PlayerBody Body;
            internal float ExpireAt;
            internal readonly Dictionary<Renderer, bool> Renderers = new Dictionary<Renderer, bool>();

            internal void Hide(Renderer r)
            {
                // Different LOD entries can reference the same renderer. Keep the first snapshot.
                if (!Renderers.ContainsKey(r)) Renderers.Add(r, r.forceRenderingOff);
                r.forceRenderingOff = true;
            }

            internal bool TryTake(Renderer r, out bool saved)
            {
                if (!Renderers.TryGetValue(r, out saved)) return false;
                Renderers.Remove(r);
                return true;
            }

            internal void Restore()
            {
                foreach (var kv in Renderers)
                    if (kv.Key != null && kv.Key.forceRenderingOff) kv.Key.forceRenderingOff = kv.Value;
                Renderers.Clear();
            }
        }

        private readonly Dictionary<int, PendingPreviewMask> pendingPreviewMasks = new Dictionary<int, PendingPreviewMask>();
        private readonly HashSet<int> pendingImmediateBodies = new HashSet<int>();
        private readonly Dictionary<int, float> spawnGuardUntil = new Dictionary<int, float>();
        private readonly List<int> tempImmediateIds = new List<int>(16);
        private readonly List<int> expiredBodyIds = new List<int>();

        private sealed class NativeLod
        {
            internal SkinnedMeshRenderer Primary;
            internal LODGroup Group;
            internal LOD[] Original;
            internal LODFadeMode Fade;
            internal bool Cross;
            internal float SavedSize;
            internal void Restore()
            {
                if (Group != null)
                {
                    Group.SetLODs(Original);
                    Group.fadeMode = Fade;
                    Group.animateCrossFading = Cross;
                    if (SavedSize > 0f) Group.size = SavedSize;
                }
            }
        }

        private readonly Dictionary<int, NativeLod> nativeLods = new Dictionary<int, NativeLod>();
        private readonly HashSet<int> activeLods = new HashSet<int>();
        private static readonly HashSet<PlayerModelView> activeViews = new HashSet<PlayerModelView>();

        [HarmonyLib.HarmonyPatch(typeof(PlayerModelView), "OnLoadingCompleted")]
        private static class PlayerViewReady { private static void Postfix(PlayerModelView __instance) { try { if (__instance != null) activeViews.Add(__instance); } catch { } } }
        [HarmonyLib.HarmonyPatch(typeof(PlayerModelView), "Close")]
        private static class PlayerViewClosed { private static void Prefix(PlayerModelView __instance) { try { activeViews.Remove(__instance); } catch { } } }
        [HarmonyLib.HarmonyPatch(typeof(PlayerModelView), "Destroy")]
        private static class PlayerViewDestroyed { private static void Prefix(PlayerModelView __instance) { try { activeViews.Remove(__instance); } catch { } } }

        private static readonly EFT.InventoryLogic.EquipmentSlot[] WearSlots =
        {
            EFT.InventoryLogic.EquipmentSlot.Headwear, EFT.InventoryLogic.EquipmentSlot.FaceCover,
            EFT.InventoryLogic.EquipmentSlot.Eyewear, EFT.InventoryLogic.EquipmentSlot.Earpiece,
            EFT.InventoryLogic.EquipmentSlot.TacticalVest, EFT.InventoryLogic.EquipmentSlot.ArmorVest,
            EFT.InventoryLogic.EquipmentSlot.Backpack, EFT.InventoryLogic.EquipmentSlot.ArmBand
        };

        private float nextRefresh;

        private void InitializePlugin()
        {
            useGUILayout = false;
            Instance = this;
            Rendering.Plugin.Log = Logger;
            EftReflectionBindings.ValidateStartupBindings();
            sync = new AppearanceSync(Logger);

            // Production-clean configuration entries (persisted across cold restarts)
            choiceConfig = Config.BindLocalized("Wardrobe", "Selection", "gfl2.commandermale.cn29186.base.default", "本人当前选用的角色、衣装与部件搭配（由衣柜自动保存）。");
            enabledConfig = Config.BindLocalized("Appearance", "Enabled", true, "是否启用本人的少前2外观与配套语音（由衣柜自动保存）。");
            showWornGear = Config.BindLocalized("Appearance", "ShowWornGear", false, "是否在角色外观上叠加显示原版头盔、防弹衣和背包。");
            showWornGear.SettingChanged += (a, b) => nextRefresh = 0;
            remoteAppearances = Config.BindLocalized("Appearance", "ShowRemoteAppearances", true, "联机时是否显示已安装衣柜的其他真人队友所选外观。");
            previewMaxEdge = Config.BindLocalized("Performance", "PreviewMaxEdge", PortraitSampling.Automatic, new ConfigDescription("战局外人物预览长边。原默认值 2160 为自动高清，按实际显示面积和显存超采样。其余正数为手动上限，0 保留 EFT 原生尺寸。", new AcceptableValueRange<int>(0, 8192)));
            PreviewResources.Configure(previewMaxEdge.Value);
            previewMaxEdge.SettingChanged += (a, b) => PreviewResources.Configure(previewMaxEdge.Value);
            enemyRenderLodConfig = Config.BindLocalized("Performance", "EnemyRenderLOD", true, "敌方群体高性能渲染分级（关闭屏外蒙皮与远距冗余通道，提升同屏帧率）。");
            Rendering.EftSceneBridge.EnemyCrowdLod = enemyRenderLodConfig.Value;
            enemyRenderLodConfig.SettingChanged += (a, b) => Rendering.EftSceneBridge.EnemyCrowdLod = enemyRenderLodConfig.Value;
            enemyClothPhysicsConfig = Config.BindLocalized("Performance", "EnemyClothPhysics", false, new ConfigDescription("[即时生效] 是否为远距离敌方杂兵全程开启实时布料物理（近距离敌人、本人、护航与预览始终保持完整物理）。", null, new ConfigurationManagerAttributes { Order = 80 }));
            BindAndInitializePerformanceProfile();
            var syncHitboxesConfig = Config.BindLocalized("Gameplay", "SyncEnemyHitboxes", true, "按少前2模型真实身高对齐敌方受击判定框。");
            OriginalRig.SyncEnemyHitboxes = syncHitboxesConfig.Value;
            syncHitboxesConfig.SettingChanged += (a, b) => OriginalRig.SyncEnemyHitboxes = syncHitboxesConfig.Value;
            FacialConfig.Bind(Config);

            // Lock finalized production physics & rendering refinements ON cleanly
            Rendering.CharacterRenderPolicy.SimplifiedLighting = false;
            SecondaryPhysics.RestrainedHair = true;
            SecondaryPhysics.BreastIntensity = 1.0f;
            SecondaryPhysics.EnhancedSkirtCollision = true;
            SecondaryPhysics.AntiJitterAccessories = true;
            OriginalRig.NaturalUnarmedPose = true;
            OriginalRig.AdaptHolsteredWeapons = true;

            enabledConfig.SettingChanged += (a, b) => { nextRefresh = 0; sync.Invalidate(); };
            remoteAppearances.SettingChanged += (a, b) => nextRefresh = 0;

            earlyShiftRestorer = gameObject.AddComponent<EarlyWeaponShiftRestorer>();
            earlyShiftRestorer.Owner = this;
            InstallPreSkinningPlayerLoop();
            _preCullCb = (Camera.CameraCallback)PreparePose;
            _postRenderCb = (Camera.CameraCallback)FinishCamera;
            Camera.onPreCull += _preCullCb;
            Camera.onPostRender += _postRenderCb;

            try
            {
                Rendering.Plugin.Log = Logger;
                string pluginDir = Path.GetDirectoryName(Info.Location);
                Rendering.BattleLighting.Initialize(pluginDir,Config);
                Gfl2PhysicsCatalog.Load(pluginDir);
                catalog = new WardrobeCatalog(pluginDir);
                catalog.OriginalShaders = Config.BindLocalized("Rendering", "UseOriginalD3D11", true, "启用原版少前2着色彩色管线（重启客户端后生效）。").Value;
                catalog.IsSelfSkinDirectory = IsOwnSkinDirectory;

                var savedChoice = catalog.FindPlayable(choiceConfig.Value);
                if (savedChoice == null) choiceConfig.Value = catalog.FirstPlayable.Id;

                Assignments = new WardrobeAssignments(
                    Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.wardrobe.targets.json"),
                    id => catalog.Find(id) != null,
                    id => catalog.FindNonSelfPlayable(id) != null,
                    () => { ResetAllWearScans(); nextRefresh = 0; lastPose = -1; sync?.Invalidate(); },
                    msg => Logger.LogWarning(msg),
                    Path.Combine(pluginDir, "enemy-defaults.json"),
                    id => catalog.FindPlayable(id) != null);

                actors = new WardrobeActors(Assignments, sync, msg => Logger.LogWarning(msg));

                try { Audio = new CharacterAudio(this, pluginDir); }
                catch (Exception audioError) { Logger.LogWarning("Character audio unavailable; keeping EFT sounds: " + audioError.Message); }

                ambientPatch = new HarmonyLib.Harmony("local.gfl2.destroyerappearance.ambient");
                foreach (var patch in new[]
                {
                    typeof(Rendering.EftAmbientBridge),
                    typeof(PlayerViewReady), typeof(PlayerViewClosed), typeof(PlayerViewDestroyed),
                    typeof(Rendering.RaidColorHook), typeof(Rendering.RaidWorldReady),
                    typeof(Rendering.RenderStackOcclusionHook),
                    typeof(Rendering.CharacterOcclusionHook), typeof(Rendering.BufferedOcclusion)
                })
                {
                    try { ambientPatch.CreateClassProcessor(patch).Patch(); }
                    catch (Exception pe) { Logger.LogWarning("Optional hook skipped (" + patch.Name + "): " + pe.GetBaseException().Message); }
                }
                try
                {
                    ambientPatch.CreateClassProcessor(typeof(Rendering.RenderStackCameraRenderHook)).Patch();
                    Rendering.RenderStackCameraRenderHook.Installed = true;
                    Logger.LogInfo("[GFL2-RsHook] Patched RenderStack CameraRenderer.Render for post-jitter matrix/viewport sync.");
                }
                catch (Exception pe)
                {
                    Rendering.RenderStackCameraRenderHook.Installed = false;
                    Logger.LogWarning("[GFL2-RsHook] Optional CameraRenderer.Render hook skipped: " + pe.GetBaseException().Message);
                }

                AppearanceLifecycle.Install(ambientPatch);
                WeaponFireTracker.Install(ambientPatch);
                MiyakoHighlightBridge.Install(ambientPatch);
                ExternalCameraBridge.Install(ambientPatch);
                CompassAirdropBridge.Install(ambientPatch);

                subtitles = new VoiceSubtitleOverlay(this, Config, pluginDir, ambientPatch);
                Affinity = new DollAffinityStore(Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.wardrobe.affinity.json"), Config);
                interactions = new Gfl2InteractionEngine(this, pluginDir);
                voiceEvents = new WardrobeVoiceEvents(this);
                echelon = new EchelonRaidManager(this);
                // On IL2CPP the escort manager owns the raid callbacks, even without BigBrain.
                DemoFrame.Bind();
                DemoMelee.Bind();
                DemoFrameArmor.Bind();
                DemoRoleSkills.Bind();
                DemoWeaponAudio.Bind();
                tacticalHud = new EchelonTacticalHud(this, Config);
                wardrobe = new WardrobeUI(this, ambientPatch);

                foreach (var view in UnityEngine.Object.FindObjectsByType<PlayerModelView>(FindObjectsSortMode.None)) activeViews.Add(view);
                foreach (var body in UnityEngine.Object.FindObjectsByType<PlayerBody>(FindObjectsSortMode.None)) TrackBody(body, null, false, body.GetComponentInParent<Player>() == null);

                Logger.LogInfo("Loaded GFL2 Character Wardrobe v" + PluginVersion + " (" + catalog.PlayableCharacterCount + " playable characters, modular enemy defaults=" + Assignments.HasEnemyDefaults + ").");
            }
            catch (Exception e) { Logger.LogError("Appearance could not be loaded: " + e); }
        }

        private void EndSkinMask()
        {
            if (!skinsMasked) return;
            for (int i = 0; i < dedicatedSkinList.Count; i++) dedicatedSkinList[i].EndCamera();
            skinsMasked = false;
        }

        internal void ForceImmediateRefresh()
        {
            nextRefresh = 0f;
            lastPose = -1;
        }

        internal bool HasActiveMcsEscorts(string mainProfileId, HashSet<int> occupiedSeats)
        {
            return actors != null && actors.HasActiveMcsEscorts(mainProfileId, occupiedSeats);
        }

        internal void RequestImmediateSync()
        {
            sync?.RequestImmediateSync(
                CurrentProfile(),
                enabledConfig != null && enabledConfig.Value ? choiceConfig.Value : "",
                EffectiveOwnScavSelection() ?? "");
        }

        internal void RefreshBodyAppearanceImmediate(PlayerBody body, string profileId)
        {
            if (body != null)
            {
                TrackBody(body, profileId, false, false);
            }
            nextRefresh = 0f;
            lastPose = -1;
        }

        private void WarnOnce(string key, string msg)
        {
            if (notices.Add(key)) Logger.LogWarning(msg);
        }

        internal Profile CurrentProfile()
        {
            if (application == null) application = UnityEngine.Object.FindObjectOfType<TarkovApplication>();
            if (application == null) return null;
            var session = application.GetClientBackEndSession();
            return session == null ? null : session.Profile;
        }

        internal Profile CurrentScavProfile()
        {
            if (application == null) application = UnityEngine.Object.FindObjectOfType<TarkovApplication>();
            if (application == null) return null;
            var session = application.GetClientBackEndSession();
            return session == null ? null : session.ProfileOfPet;
        }

        private bool IsOwnScavPortraitOrBody(BodyOwner owner, string profileId, Profile scavProfile)
        {
            if (scavProfile == null) return false;
            if (!string.IsNullOrEmpty(profileId)) return profileId == scavProfile.Id;
            return owner?.Body != null && IsOwnView(owner.Body, scavProfile);
        }

        internal string EffectiveOwnScavSelection()
        {
            if (Assignments == null) return enabledConfig != null && enabledConfig.Value ? choiceConfig.Value : null;
            var mode = Assignments.GetOwnScavMode();
            if (mode == OwnScavMode.Original) return null;
            if (mode == OwnScavMode.SyncWithPmc) return enabledConfig != null && enabledConfig.Value ? choiceConfig.Value : null;
            return Assignments.GetEffectiveForTarget(WardrobeAssignments.OwnScav);
        }

        private static bool IsOwnView(PlayerBody body, Profile profile)
        {
            if (body == null || profile == null || profile.Inventory == null ||
                profile.Inventory.Equipment == null || body.Equipment == null) return false;
            return Gfl2Ref.Same(body.Equipment, profile.Inventory.Equipment) ||
                body.Equipment.Id.ToString() == profile.Inventory.Equipment.Id.ToString();
        }

        private bool IsOwnPortraitBody(BodyOwner owner, Profile profile)
        {
            if (owner.Body == null) return false;
            string id = PreviewOwner(owner);
            if (sync.FindEscort(id, owner.Body.Equipment?.Id) != null) return false;
            var scavProfile = CurrentScavProfile();
            if (IsOwnScavPortraitOrBody(owner, id, scavProfile)) return true;
            string localId = sync.SelfProfileId ?? profile?.Id;
            if (!string.IsNullOrEmpty(id)) return id == localId;
            return owner.Own || (profile != null && profile.Id == localId && IsOwnView(owner.Body, profile));
        }

        private static string PreviewOwner(BodyOwner owner)
        {
            return owner.PreviewProfile ?? AppearanceLifecycle.VisualOwner(owner.Body) ?? owner.ProfileId;
        }

        internal Profile WarehouseProfile()
        {
            var current = CurrentProfile();
            if (current == null || string.IsNullOrEmpty(sync.SelfProfileId) || current.Id == sync.SelfProfileId) return null;
            return sync.FindEscort(current.Id, null) != null ? current : null;
        }

        internal Profile PresentedProfile(Profile original)
        {
            if (original == null || original.Id != sync.SelfProfileId) return original;
            return WarehouseProfile() ?? original;
        }

        internal void RegisterLocalEscortImmediate(string profileId, string equipmentId, string nickname, int seat)
        {
            sync?.RegisterLocalEscortImmediate(profileId, equipmentId, nickname, seat);
            nextRefresh = 0;
        }

        internal void NotifyMatchmakerPreview(string profileId, string equipmentId)
        {
            if (catalog == null || sync == null || string.IsNullOrEmpty(profileId)) return;
            var profile = CurrentProfile();
            string localId = sync.SelfProfileId ?? profile?.Id;
            if (profileId == localId || profileId == CurrentScavProfile()?.Id) return;
            var escort = sync.FindEscort(profileId, equipmentId);
            bool knownSeatedEscort = escort != null && escort.seat > 0;
            bool knownRemote = sync.Resolve(profileId, equipmentId) != null;
            if (!knownSeatedEscort && !knownRemote)
            {
                sync.RequestImmediateSync(
                    profile,
                    enabledConfig.Value ? choiceConfig.Value : "",
                    EffectiveOwnScavSelection() ?? "");
                nextRefresh = 0;
            }
        }

        private string SelectionFor(BodyOwner owner, Profile profile)
        {
            if (owner.Body == null) return null;
            string equipment = owner.Body.Equipment == null ? null : owner.Body.Equipment.Id.ToString();
            string profileId = owner.Portrait ? PreviewOwner(owner) : owner.ProfileId;
            if (!string.IsNullOrEmpty(profileId) && vanillaPreviewProfileIds.Contains(profileId))
                return null;
            if (owner.Portrait)
            {
                var escort = sync.FindEscort(profileId, equipment);
                if (escort != null)
                {
                    var target = escort.seat > 0 && escort.seat <= WardrobeAssignments.EscortSeats ? "escort." + escort.seat : null;
                    if (target != null && Assignments.TryResolveActor(target, escort.profileId, out var assigned)) return assigned;
                    return remoteAppearances.Value ? sync.Resolve(escort.profileId, equipment) : null;
                }
            }
            bool own = owner.Portrait ? IsOwnPortraitBody(owner, profile) :
                owner.Own || (profile != null && profileId == profile.Id) || (!string.IsNullOrEmpty(profileId) && profileId == CurrentScavProfile()?.Id);
            bool isOwnScav = IsOwnScavPortraitOrBody(owner, profileId, CurrentScavProfile()) ||
                             (own && owner.Body.PlayerSide != null && owner.Body.PlayerSide.Value == EPlayerSide.Savage);
            if (own && owner.Portrait && wardrobePreviewId != null)
            {
                if (!isOwnScav || owner.Body.GetComponentInParent<InventoryPlayerModelWithStatsWindow>(true) != null)
                    return wardrobePreviewId == WardrobeAssignments.Original ? null : wardrobePreviewId;
            }
            if (isOwnScav)
                return EffectiveOwnScavSelection();
            return ResolveAppearance(profileId, equipment, own, owner.Body.PlayerSide.Value, owner.Portrait, owner.Body);
        }

        private string ResolveAppearance(string profileId, string equipment, bool own, EPlayerSide side, bool portrait = false, PlayerBody body = null)
        {
            if (own || actors?.IsLocal(profileId, equipment) == true)
            {
                if (side == EPlayerSide.Savage)
                    return EffectiveOwnScavSelection();
                return enabledConfig.Value ? choiceConfig.Value : null;
            }
            if (!portrait)
            {
                if (actors != null && actors.TryResolveWithFallback(body, profileId, equipment, side, out var assignment))
                {
                    // The turret owns this actor's transforms. The generic hostile
                    // fallback may classify it as a Scav before its role is observed.
                    // Check after resolution so a newly observed role also wins.
                    if (!string.IsNullOrEmpty(assignment) &&
                        KnownActorRole(profileId, equipment) == WildSpawnType.shooterBTR)
                        return null;
                    if (!PerformanceProfile.EnableEnemyAppearances && !string.IsNullOrEmpty(assignment) &&
                        !IsEscortActor(profileId, equipment) && !IsFriendlyActor(profileId, equipment, null))
                    {
                        return null;
                    }
                    return assignment;
                }
                var escort = sync.FindEscort(profileId, equipment);
                if (escort != null)
                {
                    var target = escort.seat > 0 && escort.seat <= WardrobeAssignments.EscortSeats ? "escort." + escort.seat : null;
                    if (target != null && Assignments != null && Assignments.TryResolveActor(target, escort.profileId, out var assigned)) return assigned;
                    return remoteAppearances.Value ? sync.Resolve(escort.profileId, equipment) : null;
                }
            }
            bool useRegistration = actors?.KnownAI(profileId) != true &&
                (side != EPlayerSide.Savage || !string.IsNullOrEmpty(profileId));
            string personal = useRegistration
                ? sync.Resolve(profileId, side == EPlayerSide.Savage ? null : equipment)
                : null;
            if (personal != null)
            {
                string remoteChoice = Assignments != null ? Assignments.ResolveRemotePlayer(personal, remoteAppearances.Value) :
                    (remoteAppearances.Value ? personal : null);
                var rc = catalog?.Find(remoteChoice);
                bool overriddenToSelfOnly = rc != null && rc.Character.selfOnly && remoteChoice != personal;
                return overriddenToSelfOnly ? null : remoteChoice;
            }
            return null;
        }

        private bool Selected(BodyOwner owner, Profile profile) { return catalog.Find(SelectionFor(owner, profile)) != null; }

        internal bool IsSelfProfile(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return false;
            if (sync != null && profileId == sync.SelfProfileId) return true;
            var cur = CurrentProfile();
            if (cur != null && profileId == cur.Id) return true;
            var scav = CurrentScavProfile();
            if (scav != null && profileId == scav.Id) return true;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            return world?.MainPlayer != null && profileId == world.MainPlayer.ProfileId;
        }

        internal bool IsEscortActor(string profileId, string equipment)
        {
            if (sync != null && sync.FindEscort(profileId, equipment) != null) return true;
            return actors != null && actors.IsEscort(profileId, equipment);
        }

        internal bool IsFriendlyActor(string profileId, string equipment, Player speakerPlayer)
        {
            if (sync != null && sync.FindEscort(profileId, equipment) != null) return true;
            if (actors != null && actors.IsFriendly(profileId, equipment, speakerPlayer)) return true;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = world?.MainPlayer;
            if (main != null && speakerPlayer != null && EchelonRaidManager.OnRaidThread)
            {
                // IL2CPP marshals a new string on every read. Only reuse inside this comparison.
                var groupId = main.GroupId;
                return !string.IsNullOrEmpty(groupId) && speakerPlayer.GroupId == groupId;
            }
            if (main != null && !string.IsNullOrEmpty(main.GroupId))
            {
                if (speakerPlayer != null && speakerPlayer.GroupId == main.GroupId) return true;
                if (speakerPlayer == null && !string.IsNullOrEmpty(profileId) && world.RegisteredPlayers != null)
                {
                    for (int i = 0; i < world.RegisteredPlayers.Count; i++)
                    {
                        var p = world.RegisteredPlayers[i];
                        if (p != null && p.ProfileId == profileId) return p.GroupId == main.GroupId;
                    }
                }
            }
            return false;
        }

        internal WildSpawnType? KnownActorRole(string profileId, string equipment)
        {
            return actors?.KnownActorRole(profileId, equipment) ?? AppearanceLifecycle.KnownRole(profileId);
        }

        internal WardrobeChoice AudioChoice(Player player)
        {
            if (player == null || catalog == null) return null;
            var body = player.PlayerBody;
            if (body != null && bodies.TryGetValue(body.GetInstanceID(), out var owner))
                return catalog.Find(SelectionFor(owner, CurrentProfile()));
            var equipment = body == null || body.Equipment == null ? null : body.Equipment.Id.ToString();
            return AudioChoice(player.ProfileId, equipment, player.IsYourPlayer, player.Side);
        }

        internal WardrobeChoice AudioChoice(string profileId, string equipment, bool own, EPlayerSide side)
        {
            return catalog?.Find(ResolveAppearance(profileId, equipment, own, side));
        }

        private AppearancePack SelectedPack(BodyOwner owner, Profile profile) { return catalog.Get(SelectionFor(owner, profile)); }

        private void ResetAllWearScans()
        {
            foreach (var bo in bodies.Values)
            {
                if (bo != null) { bo.NextWearScan = 0f; bo.GearSyncDirty = true; bo.InvalidateFastBind(); }
            }
        }

        internal void RegisterVanillaPreviewProfile(string profileId)
        {
            if (!string.IsNullOrEmpty(profileId))
                vanillaPreviewProfileIds.Add(profileId);
        }

        internal void PreviewVanillaEnemyRole(string roleTargetKey)
        {
            wardrobePreviewId = WardrobeAssignments.Original;
            wardrobe?.ShowVanillaEnemyPreview(roleTargetKey);
            ResetAllWearScans();
            nextRefresh = 0;
            lastPose = -1;
        }

        internal void PreviewWardrobeChoice(string id)
        {
            bool restoredCustomStage = wardrobe != null && wardrobe.RestoreOwnModelViewIfOverridden();
            if (id == wardrobePreviewId && !restoredCustomStage) return;
            if (id != null && id != WardrobeAssignments.Original)
            {
                var preview = catalog.Get(id);
                if (preview == null) throw new ArgumentException("Preview appearance is not installed.");
                preview.Materials(0);
            }
            // Refresh reads this id while rebinding the portrait. If it fails,
            // keep the previous selection retryable and let the next sweep repair
            // any partially changed renderers outside the UI callback.
            string previous = wardrobePreviewId;
            wardrobePreviewId = id;
            try
            {
                ResetAllWearScans();
                nextRefresh = 0;
                Refresh(id);
            }
            catch
            {
                wardrobePreviewId = previous;
                nextRefresh = 0;
                throw;
            }
            finally { lastPose = -1; }
        }

        internal void SelectAppearance(string id, bool enabled = true)
        {
            if (enabled && catalog.FindPlayable(id) == null) throw new ArgumentException("Appearance is not installed.");
            if (enabled) { var prepared = catalog.Get(id); prepared.Materials(0); choiceConfig.Value = id; }
            enabledConfig.Value = enabled; Config.Save(); sync.Invalidate();
            ResetAllWearScans();
            nextRefresh = 0; Refresh(); lastPose = -1;
        }

        internal void NotifyPlayerSpawned(Player player, string profileId)
        {
            if (player == null || player.PlayerBody == null || catalog == null) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world != null && !player.IsYourPlayer) actors?.ObserveImmediate(player, world);
            TrackBody(player.PlayerBody, profileId ?? player.ProfileId, player.IsYourPlayer, false);
        }

        internal void ForgetBody(PlayerBody body)
        {
            if (ReferenceEquals(body, null)) return;
            bodies.Remove(body.GetInstanceID()); ClearBody(body);
        }

        internal void CheckBodyVisible(PlayerBody body, ref bool visible)
        {
            if (visible || ReferenceEquals(body, null)) return;
            int id = body.GetInstanceID();
            if (bodyVisibleFrame.TryGetValue(id, out int vf) && Time.frameCount - vf <= 2)
                visible = true;
        }

        internal float GetHeadHeightOffset(PlayerBody body)
        {
            return body != null && originals.TryGetValue(body.GetInstanceID(), out var rig) && rig.Alive ? rig.HeadHeightOffset : 0f;
        }

        internal bool TryGetBodyRenderers(PlayerBody body, out List<SkinnedMeshRenderer> renderers)
        {
            if (!ReferenceEquals(body, null) && bodyRenderers.TryGetValue(body.GetInstanceID(), out renderers))
                return renderers != null && renderers.Count > 0;
            renderers = null;
            return false;
        }

        internal void ReleasePreview(Camera camera)
        {
            if (camera == null) return;
            Rendering.NativeLibrary.ReleaseSharedCamera(camera);
            Rendering.EftSceneBridge.ReleaseCamera(camera);
        }

        private int lastPose = -1;

        private void RestoreChange(Change change)
        {
            if (change.Dedicated != null)
            {
                dedicatedSkins.Remove(change.Renderer);
                dedicatedSkinList.Remove(change.Dedicated);
            }
            if (lowerBody != null && lowerBody.Owns(change.Renderer)) ReleaseLowerBody();
            if (heldShadow != null && heldShadow.Owns(change)) ReleaseHeldShadow();
            if (signatureRig != null && change.SourceRig == signatureRig && change.Slot < 3)
                ReleasePresentationSkin();
            change.Binding?.Hand?.Dispose();
            change.Restore();
        }

        private static readonly EFT.InventoryLogic.EquipmentSlot[] ExtraMascotHiddenSlots =
        {
            EFT.InventoryLogic.EquipmentSlot.Holster,
            EFT.InventoryLogic.EquipmentSlot.Scabbard,
            EFT.InventoryLogic.EquipmentSlot.FirstPrimaryWeapon,
            EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon,
            EFT.InventoryLogic.EquipmentSlot.Pockets,
            EFT.InventoryLogic.EquipmentSlot.SecuredContainer
        };

        private static string Leaf(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        private static Dictionary<string, Transform> Available(Skeleton skeleton, Transform[] stock)
        {
            var lookup = new Dictionary<string, Transform>(StringComparer.Ordinal);
            if (skeleton != null && skeleton.Bones != null)
                foreach (var pair in skeleton.Bones)
                    if (pair.Value != null) { lookup[Leaf(pair.Key)] = pair.Value; lookup[pair.Value.name] = pair.Value; }
            foreach (var bone in stock)
                if (bone != null) lookup[bone.name] = bone;
            return lookup;
        }

        private static int ResolveBodyLayer(PlayerBody body, SkinnedMeshRenderer donor, string where)
        {
            bool portrait = where == "character screen";
            if (donor != null)
            {
                int dl = donor.gameObject.layer;
                if (!portrait || (dl > 0 && dl != LayersMaskController.PlayerLayer))
                    return dl;
            }
            if (BodyLayer != null && body != null)
            {
                object raw = BodyLayer.GetValue(body);
                if (raw is int bodyLayer && bodyLayer > 0 && bodyLayer < 32 && (!portrait || bodyLayer != LayersMaskController.PlayerLayer))
                    return bodyLayer;
            }
            if (portrait)
            {
                if (body != null && body.SlotViews != null)
                {
                    foreach (var sv in body.SlotViews.GetValuesEnumerator())
                    {
                        var model = sv?.Model;
                        if (model == null) continue;
                        var r = model.GetComponentInChildren<Renderer>(true);
                        if (r != null && r.gameObject.layer > 0 && r.gameObject.layer != LayersMaskController.PlayerLayer)
                            return r.gameObject.layer;
                    }
                }
                if (NativeHeadLighting.PreviewLayer > 0 && NativeHeadLighting.PreviewLayer != LayersMaskController.PlayerLayer)
                    return NativeHeadLighting.PreviewLayer;
                if (LayersMaskController.WeaponPreview > 0)
                    return LayersMaskController.WeaponPreview;
            }
            return body != null ? body.gameObject.layer : 0;
        }

        private void SyncLocalFeetMeshForPov(PlayerBody body, bool firstPerson)
        {
            if (ReferenceEquals(body, null)) return;
            foreach (var c in changed.Values)
            {
                if (c.Slot != 1 || c.Owner != body || c.Renderer == null || c.Pack == null) continue;
                Mesh want = c.Pack.ResolveSlotMesh(1, firstPerson);
                if (want != null && c.Renderer.sharedMesh != want)
                    c.Renderer.sharedMesh = want;
            }
        }

        private void OnGUI()
        {
            if (ExternalCameraBridge.IsAnyUiHidden)
                return;
            tacticalHud?.DrawGui();
            echelon?.DrawGui();
        }
    }
}
