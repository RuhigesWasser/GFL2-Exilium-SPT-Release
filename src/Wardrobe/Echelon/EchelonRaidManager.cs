using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.Ballistics;
using EFT.Communications;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.UI;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.AI;

#pragma warning disable 0649
namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        public static void NotifyClassSkill(EchelonMemberState member, EchelonRole role) =>
            EchelonRaidManager.AcknowledgeClassSkill(member, role);
    }

    [Serializable]
    internal sealed class EchelonSlotPayload
    {
        public int seat;
        public string dollId;
        public string nickname;
        public string loadoutMode;
        public string buildId;
        public string armoryTpl;
        public string snapshotJson;
        // Local cache key only. The wire format deliberately has one tier for the whole team.
        [NonSerialized] internal int presetTier;

        // Slot lists are captured in seat order. A different loadout can have the
        // same serialized length, especially after swapping a single attachment.
        internal bool Matches(EchelonSlotPayload other) =>
            other != null && seat == other.seat && dollId == other.dollId && nickname == other.nickname &&
            presetTier == other.presetTier &&
            loadoutMode == other.loadoutMode && buildId == other.buildId && armoryTpl == other.armoryTpl &&
            snapshotJson == other.snapshotJson;

        internal static bool SameRoster(List<EchelonSlotPayload> previous, List<EchelonSlotPayload> current)
        {
            if (previous == null || current == null || previous.Count != current.Count) return false;
            for (int i = 0; i < current.Count; ++i)
                if (current[i] == null || !current[i].Matches(previous[i])) return false;
            return true;
        }
    }

    [Serializable]
    internal sealed class EchelonPreparePayload
    {
        public int protocol = 1;
        public int demoTier;
        public string location;
        public EchelonSlotPayload[] slots;
    }

    [Serializable]
    internal sealed class EchelonGeneratedMemberDto
    {
        [NonSerialized] internal int preparedTier;
        public int seat;
        public int aid;
        public string profileId;
        public string equipmentId;
        public string dollId;
        public string nickname;
        public string profileJson;
        public string[] initialItemIds;
        public string[] persistentPackItemIds;
        public bool allowPackAiSelfUse = true;
        public bool resolvedSignatureWeapon = true;
    }

    [Serializable]
    internal sealed class EchelonPrepareResponse
    {
        public int protocol;
        public int demoTier;
        public string error;
        public EchelonGeneratedMemberDto[] members;
    }

    [Serializable]
    internal sealed class EchelonSettlePayload
    {
        public int protocol = 1;
        public string raidId;
        public string[] escortNames;
        public bool englishMail;
        public string itemsJson;
    }

    [Serializable]
    internal sealed class DollPackRaidReportPayload
    {
        public string dollId;
        public bool survived;
        public string survivingItemsJson;
    }

    [Serializable]
    internal sealed class EchelonPackSettlePayload
    {
        public int protocol = 1;
        public string raidId;
        public bool commanderExtracted;
        public DollPackRaidReportPayload[] dolls;
    }

    internal sealed partial class EchelonRaidManager : IDisposable
    {
        private static EchelonRaidManager activeInstance;
        private static EftFieldBinding SpawnerBotCreatorField => EftReflectionBindings.SpawnerBotCreatorField;
        private static EftFieldBinding SpawnerDeadBodiesField => EftReflectionBindings.SpawnerDeadBodiesField;
        private static EftFieldBinding SpawnerAllPlayersField => EftReflectionBindings.SpawnerAllPlayersField;
        private static EftFieldBinding SpawnerInSpawnProcessField => EftReflectionBindings.SpawnerInSpawnProcessField;
        private static EftFieldBinding OwnerLocationField => EftReflectionBindings.OwnerLocationField;
        private static readonly EftFieldBinding SpawnerAllBotZonesField = EftFieldBinding.Bind(typeof(BotSpawner), "_allBotZones", unwrapArray: true);
        private static readonly EftFieldBinding SpawnerOpenedZonesField = EftFieldBinding.Bind(typeof(BotSpawner), "_openedZones");
        private static readonly EftFieldBinding SpawnerZonesPatrolsField = EftFieldBinding.Bind(typeof(BotSpawner), "_zonesPatrols");

        private static bool fikaChecked;
        private static PropertyInfo fikaIsClientProp;
        private static PropertyInfo fikaIsServerProp;

        private readonly DestroyerAppearance owner;
        private readonly Harmony harmony = new Harmony("local.gfl2.wardrobe.echelon");
        private readonly ConcurrentQueue<Action> mainThreadQueue = new ConcurrentQueue<Action>();
        private int mainThreadId;

        private GameWorld currentWorld;
        private float worldDetectedAt;
        private float raidLiveSince = -1f;
        private float nextEscortZoneProbeAt;
        private bool spawnTriggeredForWorld;
        private CancellationTokenSource raidCts;
        private AIBossPlayer activeAiBossCommander;

        private EftGamePlayerOwner cachedPlayerOwner;
        private AvailableInteractionState customInteractionMenu;
        private EchelonMemberState focusedDoll;
        private float nextInteractionCheck;
        private float nextDynamicAllySyncTime;
        private float nextSweepClearCheckAt;
        private GUIStyle hudBoxStyle;
        private GUIStyle hudTextStyle;
        private GUIStyle beaconTextStyle;
        private Texture2D hudBgTex;
        private static EftFieldBinding shootDataOwnerField;
        private static AccessTools.FieldRef<object, BotOwner> shootDataOwnerRef;
        private struct BeaconGuiCacheEntry
        {
            public float NextLosAt;
            public Vector3 LastCamPos;
            public Vector3 LastWorldPt;
            public bool LosClear;
            public string Label;
            public Color32 Color;
            public int RadiusInt;
            public int DistInt;
            public bool Clamped;
            public string Arrow;
            public string CachedText;
        }
        private static readonly List<BeaconGuiCacheEntry> beaconGuiCache = new List<BeaconGuiCacheEntry>(8);
        private readonly HashSet<string> creditedKillVictimIds = new HashSet<string>(StringComparer.Ordinal);

        [ThreadStatic] private static bool inEscortKillCreditScope;
        [ThreadStatic] private static bool escortKillVictimIsBoss;
        private static readonly MongoID LightkeeperTraderId = new MongoID("638f541a29ffd1183d187f57");

        internal DestroyerAppearance Owner => owner;
        internal EchelonBanterEngine Banter { get; }
        internal EchelonLobbyGroupBridge LobbyBridge { get; }
        internal EchelonRescueSystem Rescue { get; }

        internal void EnqueueMainThread(Action action)
        {
            if (action != null)
                mainThreadQueue.Enqueue(action);
        }

        private readonly struct MainThreadSwitchAwaitable : INotifyCompletion
        {
            private readonly EchelonRaidManager manager;
            public MainThreadSwitchAwaitable(EchelonRaidManager mgr) { manager = mgr; }
            public MainThreadSwitchAwaitable GetAwaiter() => this;
            public bool IsCompleted => manager == null || (manager.mainThreadId != 0 && Thread.CurrentThread.ManagedThreadId == manager.mainThreadId);
            public void OnCompleted(Action continuation)
            {
                if (continuation == null) return;
                if (manager == null) { continuation(); return; }
                manager.mainThreadQueue.Enqueue(continuation);
            }
            public void GetResult() { }
        }

        private MainThreadSwitchAwaitable SwitchToMainThread() => new MainThreadSwitchAwaitable(this);

        internal EchelonRaidManager(DestroyerAppearance plugin)
        {
            owner = plugin;
            voiceAlertsEnemiesConfig = plugin.Config.BindLocalized("Echelon", "TacticalVoiceAlertsEnemies", false,
                "开启后，通过长按 Y 战术轮盘发出的有声指令会同步向附近敌方 AI 广播语音声源（停火静音手势不受影响）。");
            commandWheelHoldSecondsConfig = plugin.Config.BindLocalized("Echelon", "CommandWheelHoldSeconds", 0.13f,
                new ConfigDescription(
                    "长按 Y 呼出战术指令轮盘所需的按住时长（秒，原版为 0.20s）。轻按 Y 仍正常触发原版快捷语音。",
                    new AcceptableValueRange<float>(0.08f, 0.35f)));
            activeInstance = this;
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            EchelonRuntime.OnRaidStateCleared = ClearFriendlyCollisionCaches;
            EchelonRuntime.OnMemberReplaced += RetireEscortAssignment501;
            EchelonRuntime.OnMemberDowned += RetireEscortAssignment501;
            EchelonRuntime.OnMedicRemoteStim += HandleMedicRemoteStimVoice;
            EchelonSettings.EnsureLoaded();
            Banter = new EchelonBanterEngine(plugin);
            LobbyBridge = new EchelonLobbyGroupBridge(this);
            Rescue = new EchelonRescueSystem(this);
            InstallPatches();
        }

        private void InstallPatches()
        {
            // Rescue has its own native-health guards and no optional AI bridge dependency.
            Rescue?.InstallPatches(harmony);
            EchelonEnemyTracking.Install(harmony);
            EchelonTransit.Install(harmony);
            try
            {
                harmony.Patch(AccessTools.PropertySetter(typeof(BotMemory), nameof(BotMemory.GoalEnemy)),
                    prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(PreferDefenderPrefix)));
                var evalPlayerHostility = AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                    new[] { typeof(BotGroupInnerHostilityData), typeof(PlayerHostilityData) });
                if (evalPlayerHostility != null)
                {
                    HostilityValues.Install(harmony,
                        evalPlayerHostility,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluatePlayerHostilityPostfix)),
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluatePlayerHostilityPrefix)));
                }
                var evalBotHostility = AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                    new[] { typeof(BotGroupInnerHostilityData), typeof(BotHostilityData) });
                if (evalBotHostility != null)
                {
                    HostilityValues.Install(harmony,
                        evalBotHostility,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluateBotHostilityPostfix)),
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluateBotHostilityPrefix)));
                }
                var updateHostility = AccessTools.Method(typeof(BotGroupHostility), nameof(BotGroupHostility.UpdatePlayerHostilityCollection),
                    new[] { typeof(IPlayer), typeof(HostilityEvaluationResult) });
                if (updateHostility != null)
                {
                    HostilityValues.Install(harmony,
                        updateHostility,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnHostilityUpdatePrefix)),
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnHostilityUpdatePostfix)));
                }
                var moverGoPos = AccessTools.Method(typeof(BotMover), nameof(BotMover.GoToPoint),
                    new[] { typeof(Vector3), typeof(bool), typeof(float), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
                if (moverGoPos != null)
                {
                    harmony.Patch(
                        moverGoPos,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotMoverGoToPointPosPrefix)));
                }
                var moverGoNav = AccessTools.Method(typeof(BotMover), nameof(BotMover.GoToPoint),
                    new[] { typeof(CustomNavigationPoint), typeof(bool), typeof(bool) });
                if (moverGoNav != null)
                {
                    harmony.Patch(
                        moverGoNav,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotMoverGoToPointNavPrefix)));
                }
                var moverStop = AccessTools.Method(typeof(BotMover), nameof(BotMover.Stop), Type.EmptyTypes);
                if (moverStop != null)
                {
                    harmony.Patch(
                        moverStop,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotMoverStopPrefix)));
                }
                var ownerSprint = AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Sprint),
                    new[] { typeof(bool), typeof(bool) });
                if (ownerSprint != null)
                {
                    harmony.Patch(
                        ownerSprint,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotOwnerSprintPrefix)));
                }
                // Patrol and follow actions can call the mover without going through BotOwner.
                try
                {
                    var directSprint = AccessTools.DeclaredMethod(typeof(BotMover), nameof(BotMover.Sprint),
                        new[] { typeof(bool), typeof(bool) });
                    if (directSprint == null || directSprint.IsStatic || directSprint.ReturnType != typeof(void))
                        throw new MissingMethodException("BotMover.Sprint(bool,bool)");
                    harmony.Patch(directSprint, prefix: new HarmonyMethod(typeof(EchelonRuntime),
                        nameof(EchelonRuntime.BeforeFollowSprint501)) { priority = Priority.Last });
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort follow sprint hook ready.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Follow sprint hook unavailable: " + ex.GetType().Name);
                }
                // Only active, explicitly authorised follow steps can change
                // horizontal motion. A missing native hook leaves path recovery intact.
                try
                {
                    var motion = AccessTools.DeclaredMethod(typeof(EFT.MovementState), "ApplyMotion",
                        new[] { typeof(Vector3).MakeByRefType(), typeof(float) });
                    if (motion == null || motion.IsStatic) throw new MissingMethodException("MovementState.ApplyMotion");
                    harmony.Patch(motion, prefix: new HarmonyMethod(typeof(EchelonRuntime),
                        nameof(EchelonRuntime.BeforeFollowMotion501)) { priority = Priority.Last });
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort follow state hook ready.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Follow state hook unavailable: " + ex.GetType().Name);
                }
                try
                {
                    var input = AccessTools.DeclaredMethod(typeof(EFT.MovementContext), "ApplyMotion",
                        new[] { typeof(Vector3), typeof(float) });
                    if (input == null || input.IsStatic) throw new MissingMethodException("MovementContext.ApplyMotion");
                    harmony.Patch(input, prefix: new HarmonyMethod(typeof(EchelonRuntime),
                        nameof(EchelonRuntime.BeforeFollowContext501)) { priority = Priority.Last });
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort follow context hook ready.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Follow context hook unavailable: " + ex.GetType().Name);
                }
                // BotSteering.ManualFixedUpdate shares its IL2CPP body with environment
                // and rendering initializers on 48982. Steering has a unique body.
                try
                {
                    var turn = AccessTools.DeclaredMethod(typeof(BotSteering), nameof(BotSteering.Steering), Type.EmptyTypes);
                    if (turn == null) throw new MissingMethodException("BotSteering.Steering");
                    harmony.Patch(turn, prefix: new HarmonyMethod(typeof(EchelonRaidManager),
                        nameof(OnEscortCombatTurnPrefix)) { priority = Priority.Last });
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort combat steering enabled.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Keeping managed escort steering: " + ex.GetType().Name);
                }
                try
                {
                    var lose = AccessTools.DeclaredMethod(typeof(BotAimingData), nameof(BotAimingData.LoseTarget), Type.EmptyTypes);
                    if (lose == null) throw new MissingMethodException("BotAimingData.LoseTarget");
                    harmony.Patch(lose, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEscortLoseAimPrefix)));
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort aim continuity enabled.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Escort aim continuity unavailable: " + ex.GetType().Name);
                }
                try
                {
                    var sector = AccessTools.DeclaredMethod(typeof(LookSensor), nameof(LookSensor.IsPointInVisibleSector), new[] { typeof(Vector3) });
                    if (sector == null) throw new MissingMethodException("LookSensor.IsPointInVisibleSector");
                    harmony.Patch(sector, postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnLookSensorVisibleSectorPostfix)));
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort close-range eye-sector correction enabled.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Escort close-range eye-sector correction unavailable: " + ex.GetType().Name);
                }
                try
                {
                    var nativeAim = AccessTools.DeclaredMethod(typeof(global::Aiming), nameof(global::Aiming.UpdateNodeByBrain), new[] { typeof(AimingResultParams) });
                    if (nativeAim == null) throw new MissingMethodException("Aiming.UpdateNodeByBrain");
                    harmony.Patch(nativeAim, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEscortNativeAimNodePrefix)));
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort native aim node isolation enabled.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Escort native aim node isolation unavailable: " + ex.GetType().Name);
                }
                try
                {
                    var nativeShoot = AccessTools.DeclaredMethod(typeof(global::Shoot), nameof(global::Shoot.UpdateNodeByBrain), new[] { typeof(CoreActionResultParams) });
                    if (nativeShoot == null) throw new MissingMethodException("Shoot.UpdateNodeByBrain");
                    harmony.Patch(nativeShoot, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEscortNativeShootNodePrefix)));
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Escort native shoot node isolation enabled.");
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Escort native shoot node isolation unavailable: " + ex.GetType().Name);
                }

                var addMember = AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddMember), new[] { typeof(BotOwner), typeof(bool) });
                if (addMember != null)
                {
                    harmony.Patch(
                        addMember,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotsGroupAddMemberPostfix)));
                }

                // Non-Melee weapon selector lock (prevents gun-using Dolls like Florence from ever pulling knives in CQB)
                var weaponSelectorType = typeof(BotWeaponSelector);
                var changeToMelee = AccessTools.DeclaredMethod(weaponSelectorType, nameof(BotWeaponSelector.ChangeToMelee), Type.EmptyTypes);
                if (changeToMelee != null)
                {
                    harmony.Patch(
                        changeToMelee,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotWeaponSelectorChangeToMeleePrefix)));
                }
                var tryChangeToSlot = AccessTools.DeclaredMethod(weaponSelectorType, nameof(BotWeaponSelector.TryChangeToSlot));
                if (tryChangeToSlot != null)
                {
                    harmony.Patch(
                        tryChangeToSlot,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotWeaponSelectorTryChangeToSlotPrefix)));
                }
                var findItemsInSlots = AccessTools.DeclaredMethod(weaponSelectorType, nameof(BotWeaponSelector.FindItemsInSlots));
                if (findItemsInSlots != null)
                {
                    harmony.Patch(
                        findItemsInSlots,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotWeaponSelectorFindItemsPostfix)));
                }
                var setSlotItem = AccessTools.DeclaredMethod(weaponSelectorType, nameof(BotWeaponSelector.SetSlotItem));
                if (setSlotItem != null)
                {
                    harmony.Patch(
                        setSlotItem,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotWeaponSelectorSetSlotItemPrefix)));
                }

                // Living teammate backpack access unlock + RMT discard-limit bypass between Commander and Echelon Dolls
                // EFT 1.3.5.1 IL2CPP inlines SearchController.HiddenInsideAnotherAlivePlayer into TryFindChangedContainer.
                var tryFindChanged = AccessTools.DeclaredMethod(
                    typeof(SearchController),
                    nameof(SearchController.TryFindChangedContainer),
                    new[] { typeof(ItemAddress), typeof(ItemInfo).MakeByRefType() });
                if (tryFindChanged != null)
                {
                    harmony.Patch(
                        tryFindChanged,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnTryFindChangedContainerPrefix)));
                }
                var destroyOverLimit = AccessTools.DeclaredMethod(
                    typeof(ItemManipulator),
                    nameof(ItemManipulator.DestroyOverLimitAndChangeLimits),
                    new[] { typeof(Item), typeof(int), typeof(ItemAddress), typeof(ItemController) });
                if (destroyOverLimit != null)
                {
                    harmony.Patch(
                        destroyOverLimit,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnDestroyOverLimitAndChangeLimitsPrefix)));
                }

                // Soft reflection isolation from ORBIT roaming/dormancy/ghost-spawn blinding
                InstallOrbitCompatibilityPatches();

                // Ensure BTR (Sakura / Truck-Senpai) never blacklists, betrays, or fires upon the Commander or escort units
                InstallBtrFriendlyProtectionPatches();

                // Let escort Dolls inherit Commander's Lightkeeper DSP status so shared GroupId never turns Zryachiy hostile
                InstallZryachiyDspProtectionPatch();

                // Strictly patch ONLY concrete NON-GENERIC classes (LocalGame, CoopGame & Player) to avoid Mono 4.7.2 generic-trampoline JIT crashes!
                var localStop = AccessTools.DeclaredMethod(typeof(LocalGame), nameof(LocalGame.Stop));
                if (localStop != null && !localStop.ContainsGenericParameters && !localStop.DeclaringType.IsGenericType)
                {
                    harmony.Patch(
                        localStop,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnLocalGameStopPrefix)));
                }

                var fikaCoopGameType = WardrobeIl2CppCompat.FindTypeSafe("Fika.Core.Main.GameMode.CoopGame");
                if (fikaCoopGameType != null && !fikaCoopGameType.IsGenericType)
                {
                    var coopStop = AccessTools.DeclaredMethod(fikaCoopGameType, "Stop");
                    if (coopStop != null && !coopStop.ContainsGenericParameters && !coopStop.DeclaringType.IsGenericType)
                    {
                        harmony.Patch(
                            coopStop,
                            prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnLocalGameStopPrefix)));
                    }
                }

                var playerSessionEnd = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.OnGameSessionEnd));
                if (playerSessionEnd != null)
                {
                    harmony.Patch(
                        playerSessionEnd,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnPlayerGameSessionEndPrefix)));
                }

                // Escort Kill Quest Credit + Non-Boss Fail-Condition Shield (concrete NON-GENERIC Player & ConditionCounterManager!)
                var playerKilledByAggressor = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.OnBeenKilledByAggressor));
                if (playerKilledByAggressor != null)
                {
                    harmony.Patch(
                        playerKilledByAggressor,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnPlayerKilledByAggressorPostfix)));
                }

                var condCounterTest = AccessTools.DeclaredMethod(
                    typeof(ConditionCounterManager),
                    nameof(ConditionCounterManager.Test),
                    new[] { typeof(int), typeof(TaskConditionCounter), typeof(ConditionCheck[]) });
                if (condCounterTest != null)
                {
                    harmony.Patch(
                        condCounterTest,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnConditionCounterTestPrefix)),
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnConditionCounterTestPostfix)));
                }

                // Commander / Co-op Friend Instant Counter-Aggro when hit by any hostile sniper/ambusher
                var manageAggressor = AccessTools.DeclaredMethod(typeof(Player), "ManageAggressor");
                if (manageAggressor != null)
                {
                    harmony.Patch(
                        manageAggressor,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnPlayerManageAggressorPostfix)));
                }
                // 48982 declares a separate LocalPlayer override. A fully absorbed hit may skip ApplyDamageInfo.
                var localAggressor = AccessTools.DeclaredMethod(typeof(LocalPlayer), "ManageAggressor");
                if (localAggressor != null && localAggressor.DeclaringType == typeof(LocalPlayer))
                    harmony.Patch(localAggressor,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnLocalCommanderAggressorPostfix)));
                EchelonResponseMetrics.Install(harmony);
                EchelonRuntime.InstallHearing501(harmony,
                    message => Rendering.Plugin.Log?.LogInfo(message),
                    message => Rendering.Plugin.Log?.LogWarning(message));

                // Hardware-level trigger & grenade safety lock for Hold-Fire (`静默禁射`) ROE
                var shootDataType = AccessTools.TypeByName("ShootData");
                if (shootDataType != null && !shootDataType.IsGenericType)
                {
                    shootDataOwnerField = EftFieldBinding.Bind(shootDataType, "_owner");
                    var shootMethod = AccessTools.DeclaredMethod(shootDataType, "Shoot", Type.EmptyTypes);
                    if (shootDataOwnerField != null && shootMethod != null)
                    {
                        harmony.Patch(
                            shootMethod,
                            prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnShootDataShootPrefix))
                            { priority = Priority.First }
                        );
                    }
                }

                var grenadeCtrlType = AccessTools.TypeByName("BotGrenadeController");
                if (grenadeCtrlType != null && !grenadeCtrlType.IsGenericType)
                {
                    var doThrowMethod = AccessTools.DeclaredMethod(grenadeCtrlType, "DoThrow", Type.EmptyTypes);
                    if (doThrowMethod != null)
                    {
                        harmony.Patch(
                            doThrowMethod,
                            prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotGrenadeDoThrowPrefix)),
                            postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotGrenadeDoThrowPostfix)));
                    }
                }

                harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerOwner), nameof(PlayerOwner.TranslateAxes)),
                    prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(CaptureWheelLook)));

                // Scheme A Hold-Y tactical wheel hijack + click/ADS suppression while wheel is open
                // EFT 1.3.5.1 IL2CPP inlines GesturesQuickPanel.ShowDropdown() and GamePlayerOwner.CloseMumbleDropdown();
                // patch the non-inlined native targets directly.
                var mumbleDropdown50 = AccessTools.DeclaredMethod(
                    typeof(GamePlayerOwner),
                    nameof(GamePlayerOwner.MumbleDropdown),
                    new[] { typeof(bool) });
                if (mumbleDropdown50 != null)
                {
                    harmony.Patch(
                        mumbleDropdown50,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnMumbleDropdownPrefix)));
                }
                var showDropdownPanel = AccessTools.DeclaredMethod(
                    typeof(EFT.UI.Gestures.GesturesDropdownPanel),
                    nameof(EFT.UI.Gestures.GesturesDropdownPanel.ShowDropdown),
                    Type.EmptyTypes);
                if (showDropdownPanel != null)
                {
                    harmony.Patch(
                        showDropdownPanel,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnGesturesDropdownPanelShowPrefix)));
                }
                var translateCmd = AccessTools.DeclaredMethod(
                    typeof(GamePlayerOwner),
                    "TranslateCommand",
                    new[] { typeof(EFT.InputSystem.ECommand) });
                if (translateCmd != null)
                {
                    harmony.Patch(
                        translateCmd,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnPlayerOwnerWheelCommandPrefix)));
                }

                LobbyBridge?.InstallPatches(harmony);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional patch setup warning: " + e.GetBaseException().Message);
            }
            var plugins = Chainloader.PluginInfos;
            if (plugins.TryGetValue("me.sol.sain", out var sain) && sain?.Instance != null &&
                plugins.TryGetValue("xyz.drakia.bigbrain", out var bigBrain) && bigBrain?.Instance != null)
            {
                if (EchelonSainCompatibility501.Install(harmony,
                    message => Rendering.Plugin.Log?.LogInfo(message),
                    message => Rendering.Plugin.Log?.LogWarning(message)))
                {
                    EchelonSainSound501.Install(harmony, sain.Instance,
                        message => Rendering.Plugin.Log?.LogInfo(message),
                        message => Rendering.Plugin.Log?.LogWarning(message));
                    try
                    {
                        EchelonSainTactics501.Active = new EchelonSainTactics501(sain.Instance,
                            message => Rendering.Plugin.Log?.LogWarning(message));
                        Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] SAIN rc4 position scoring active (sight, cover, route).");
                    }
                    catch (Exception ex)
                    {
                        EchelonSainTactics501.Active = null;
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Keeping native position selection: " + ex.GetType().Name);
                    }
                    try
                    {
                        EchelonRuntime.SainTurn = new EchelonSainTurn501(sain.Instance);
                        Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] SAIN rc4 bounded escort turn available.");
                    }
                    catch (Exception ex)
                    {
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Keeping native turn: " + ex.GetType().Name);
                    }
                    if (EchelonSainVisionGuard501.TryInstall(harmony, sain.Instance, message => Rendering.Plugin.Log?.LogWarning(message)))
                        Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] SAIN rc4 single-observer vision recovery enabled.");
                    try
                    {
                        EchelonRuntime.SainHeading = new EchelonSainHeading501();
                        Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Read-only SAIN player weapon direction available.");
                    }
                    catch (Exception ex)
                    {
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Keeping native muzzle direction: " + ex.GetBaseException().GetType().Name);
                    }
                }
            }
            DemoMelee.InstallSightPatch(harmony);
        }

        public void Dispose()
        {
            EchelonRuntime.OnMedicRemoteStim -= HandleMedicRemoteStimVoice;
            EchelonRuntime.OnMemberReplaced -= RetireEscortAssignment501;
            EchelonRuntime.OnMemberDowned -= RetireEscortAssignment501;
            CancelRaidTasks();
            EchelonRuntime.ClearRaidState();
            Rescue?.Dispose();
            LobbyBridge?.Dispose();
            Banter?.Dispose();
            if (hudBgTex != null)
            {
                UnityEngine.Object.Destroy(hudBgTex);
                hudBgTex = null;
            }
            hudBoxStyle = null;
            EchelonRuntime.ResetHearing501();
            EchelonSainSound501.Reset();
            EchelonSainCompatibility501.Reset();
            EchelonSainVisionGuard501.Reset();
            EchelonRuntime.SainHeading = null;
            EchelonRuntime.SainTurn = null;
            EchelonSainTactics501.Active = null;
            try { harmony.UnpatchSelf(); } catch { }
            if (Gfl2Ref.Same(activeInstance, this))
            {
                HostilityValues.Reset();
                activeInstance = null;
            }
        }

        internal void DrawGui()
        {
            Rescue?.DrawOnGui();
            DrawTacticalCommandHud();
        }

        private void CancelSpawnTasks()
        {
            pendingPreparation = null;
            if (raidCts != null)
            {
                try { raidCts.Cancel(); raidCts.Dispose(); } catch { }
                raidCts = null;
            }
            CancelNativeRaidTasks();
            EchelonRuntime.IsSpawningEscort = false;
        }

        private void CancelRaidTasks()
        {
            CancelSpawnTasks();
            if (activeAiBossCommander != null)
            {
                try { activeAiBossCommander.Dispose(); } catch { }
                activeAiBossCommander = null;
            }
            while (mainThreadQueue.TryDequeue(out _)) { }
            creditedKillVictimIds.Clear();
            ClearCustomInteractionMenu();
            cachedPlayerOwner = null;
        }

        private void PumpMainThreadQueue()
        {
            int budget = 16;
            while (budget-- > 0 && mainThreadQueue.TryDequeue(out var work))
            {
                try { work?.Invoke(); }
                catch (Exception e) { Rendering.Plugin.Log?.LogError("[GFL2-Echelon] Main-thread continuation error: " + e); }
            }
        }

        internal void Tick()
        {
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            PumpMainThreadQueue();
            EchelonSettings.PollBuilds();

            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool inBattleRaid = IsLiveObject(gw) && !Gfl2Cast.Is<HideoutGameWorld>(gw);
            if (!inBattleRaid)
            {
                if (!ReferenceEquals(currentWorld, null))
                {
                    CancelRaidTasks();
                    EchelonRuntime.ClearRaidState();
                    Rescue?.ResetRaid();
                    Banter.ResetRaid();
                    currentWorld = null;
                    raidLiveSince = -1f;
                    nextSweepClearCheckAt = 0f;
                    spawnTriggeredForWorld = false;
                }
                return;
            }

            if (!TryObserveEscortWorld(gw, out bool newWorld)) return;
            if (newWorld)
            {
                CancelRaidTasks();
                EchelonRuntime.ClearRaidState();
                Rescue?.ResetRaid();
                Banter.ResetRaid();
                currentWorld = gw;
                worldDetectedAt = Time.unscaledTime;
                raidLiveSince = -1f;
                nextEscortZoneProbeAt = 0f;
                nextSweepClearCheckAt = 0f;
                spawnTriggeredForWorld = false;
                EchelonRuntime.CurrentRaidId = Guid.NewGuid().ToString("N");
            }

            var mainPlayer = gw.MainPlayer;
            if (mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
            {
                EchelonRuntime.ResetSquadSound501();
                CloseCommandWheel();
                ClearCustomInteractionMenu();
                return;
            }
            EchelonRuntime.TickSquadSound501(mainPlayer);

            // Wait until the raid has genuinely transitioned to GameStatus.Started, HostGameController has placed
            // MainPlayer at the final server SpawnPoint (HandsController live), and BotSpawner zones are populated,
            // plus a 1.6s settle window so ABPS/SAIN/ORBIT/MCS finish raid-start setup cleanly.
            if (!spawnTriggeredForWorld)
            {
                if (raidCts == null && CanPrepareEscorts(gw, mainPlayer))
                {
                    raidCts = new CancellationTokenSource();
                    if (ShouldSpawnOnThisMachine())
                        BeginEscortPreparation(gw, mainPlayer, raidCts.Token);
                }
                if (IsRaidReadyForEscortSpawn(mainPlayer, out var candidateSpawner) &&
                    HasLiveEscortZone(candidateSpawner, Time.unscaledTime, ref nextEscortZoneProbeAt))
                {
                    if (raidLiveSince < 0f)
                        raidLiveSince = Time.unscaledTime;
                    if (Time.unscaledTime - raidLiveSince >= 1.6f)
                    {
                        spawnTriggeredForWorld = true;
                        if (ShouldSpawnOnThisMachine())
                        {
                            raidCts ??= new CancellationTokenSource();
                            _ = SpawnEchelonSafeAsync(gw, mainPlayer, raidCts.Token);
                        }
                        else
                        {
                            pendingPreparation = null;
                            raidCts?.Cancel();
                            CancelNativeRaidTasks();
                        }
                    }
                }
                else
                {
                    raidLiveSince = -1f;
                }
            }

            // A despawned last escort must not leave the commander in a permanent downed state.
            if (EchelonRuntime.ActiveMembers.Count != 0 || EchelonRuntime.IsCommanderDowned)
                Rescue?.Tick(mainPlayer);
            DemoRoleSkills.Tick(mainPlayer);
            EchelonResponseMetrics.Tick();
            if (EchelonRuntime.ActiveMembers.Count == 0)
            {
                CloseCommandWheel();
                return;
            }

            TickPostActivationBindings(mainPlayer);
            DemoFrameArmor.Tick();
            SyncDynamicFriendlyAlliesPeriodic(gw, mainPlayer);
            TickSweepClearAutoReturn(gw, mainPlayer);
            foreach (var member in EchelonRuntime.ActiveMembers)
                EchelonRuntime.RefreshContacts(member, gw);
            EchelonRuntime.RefreshDefenderPressure();

            // Per-Doll heartbeat fallback: drives any Doll whose BigBrain custom layer hasn't polled within 1.25s
            // (eliminates any possibility of a "dual-blind vacuum" even if BigBrain is absent or brain strategy swaps!)
            TickFallbackMovementForUnboundMembers();

            if (!EchelonRuntime.IsCommanderDowned)
            {
                TickCommandWheel(mainPlayer);
                TickProximityInteraction(mainPlayer);
            }
            else
            {
                CloseCommandWheel();
                ClearCustomInteractionMenu();
            }
            EchelonRuntime.RefreshTacticalBeacons();
            Banter.Tick(mainPlayer);
        }

        internal static bool IsRemoteFikaClient()
        {
            if (!fikaChecked)
            {
                fikaChecked = true;
                if (Chainloader.PluginInfos.TryGetValue("com.fika.core", out var fikaInfo) && fikaInfo?.Instance != null)
                {
                    var utilType = fikaInfo.Instance.GetType().Assembly.GetType("Fika.Core.Main.Utils.FikaBackendUtils", false);
                    if (utilType != null)
                    {
                        fikaIsClientProp = AccessTools.Property(utilType, "IsClient");
                        fikaIsServerProp = AccessTools.Property(utilType, "IsServer");
                    }
                }
            }

            if (fikaIsServerProp != null && fikaIsClientProp != null)
            {
                try
                {
                    bool isServer = (bool)fikaIsServerProp.GetValue(null, null);
                    bool isClient = (bool)fikaIsClientProp.GetValue(null, null);
                    if (isClient && !isServer)
                        return true;
                }
                catch { }
            }
            return false;
        }

        private static bool ShouldSpawnOnThisMachine()
        {
            if (!EchelonSettings.Current.MasterEnabled)
            {
                Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] MasterEnabled is false; skipping Echelon raid spawn.");
                return false;
            }

            // Fika Co-op safety: ONLY spawn AI on Raid Host / Standalone Single-Player, NEVER on remote Fika client!
            if (IsRemoteFikaClient())
            {
                Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Running as remote Fika client; skipping host AI spawn.");
                return false;
            }

            return true;
        }

        internal List<EchelonSlotPayload> BuildRequestedSlotsForProfile(string selfProfileId, bool includeUndeployed = false)
        {
            var cfg = EchelonSettings.Current;
            var result = new List<EchelonSlotPayload>(WardrobeAssignments.EscortSeats);
            if (!includeUndeployed && !cfg.MasterEnabled)
                return result;
            int tier = DemoEscortRoster.NormalizeTier(cfg.DemoTier);

            // Soft-compatibility with MiyakoCarryService: check if MCS already spawned/registered escorts for MainPlayer
            var occupiedMcsSeats = new HashSet<int>();
            if (cfg.YieldToMcsWhenActive && !string.IsNullOrEmpty(selfProfileId) && owner.HasActiveMcsEscorts(selfProfileId, occupiedMcsSeats))
            {
                if (occupiedMcsSeats.Count >= WardrobeAssignments.EscortSeats)
                    return result;
            }

            for (int seat = 1; seat <= WardrobeAssignments.EscortSeats; seat++)
            {
                if (occupiedMcsSeats.Contains(seat))
                    continue;

                var slotCfg = EchelonSettings.GetSlot(seat);
                if (!includeUndeployed && !slotCfg.DeployEnabled)
                    continue;

                string targetKey = "escort." + seat;
                string[] pool = owner.Assignments.GetCustomPool(targetKey);
                if (pool == null || pool.Length == 0)
                    continue;

                string dollId = pool[0];
                if (string.IsNullOrEmpty(dollId) || dollId == WardrobeAssignments.Original)
                    continue;

                var choice = owner.Catalog.FindPlayable(dollId);
                string charName = choice?.Character?.name ?? ("战术人形 #" + seat);
                int parenIdx = charName.IndexOf('(');
                if (parenIdx > 0) charName = charName.Substring(0, parenIdx).Trim();
                int fullParenIdx = charName.IndexOf('（');
                if (fullParenIdx > 0) charName = charName.Substring(0, fullParenIdx).Trim();

                result.Add(new EchelonSlotPayload
                {
                    presetTier = tier,
                    seat = seat,
                    dollId = dollId,
                    nickname = charName,
                    loadoutMode = string.IsNullOrEmpty(slotCfg.LoadoutMode) ? "signature" : slotCfg.LoadoutMode,
                    buildId = slotCfg.BuildId ?? "",
                    armoryTpl = slotCfg.ArmoryWeaponTpl ?? "",
                    snapshotJson = string.Equals(slotCfg.LoadoutMode, "captured_kit", StringComparison.OrdinalIgnoreCase)
                        ? (slotCfg.CapturedKitJson ?? "")
                        : (string.Equals(slotCfg.LoadoutMode, "captured_weapon", StringComparison.OrdinalIgnoreCase) ? (slotCfg.CapturedWeaponJson ?? "") : "")
                });
            }
            return result;
        }

        private List<EchelonSlotPayload> BuildRequestedSlots(Player mainPlayer)
        {
            return BuildRequestedSlotsForProfile(mainPlayer?.ProfileId, includeUndeployed: false);
        }

        private async Task SpawnEchelonSafeAsync(GameWorld gw, Player mainPlayer, CancellationToken token)
        {
            try
            {
                if (mainPlayer == null || mainPlayer.Side == EPlayerSide.Savage)
                    return;

                string locId = gw.LocationId;
                // Begin the deadline only after EFT reaches Started. Slow map
                // loading must not use up the roster's time budget. This stage
                // owns no native bot yet and must never issue a second request
                // while the old server roster could still be in flight.
                List<(EchelonGeneratedMemberDto Dto, Profile Profile)> preparedList;
                try
                {
                    preparedList = await ReadyEscortsAsync(gw, mainPlayer, locId, token)
                        .WaitAsync(TimeSpan.FromMinutes(2), token);
                }
                catch (TimeoutException)
                {
                    await SwitchToMainThread();
                    if (raidCts == null || raidCts.Token != token || !CurrentEscortRaid(gw, mainPlayer, token, locId)) return;
                    Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Roster preparation timed out after raid start on {locId}. No seats submitted.");
                    CancelSpawnTasks();
                    return;
                }
                await SwitchToMainThread();
                if (preparedList == null || !CurrentEscortRaid(gw, mainPlayer, token, locId)) return;

                var botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
                var botsController = botGame?.BotsController;
                var botSpawner = botsController?.BotSpawner;
                if (botsController == null || botSpawner == null)
                    return;

                var botCreator = botSpawner._botCreator;
                var deadBodies = botSpawner._deadBodiesController;
                if (botCreator == null)
                    return;

                foreach (var (dto, profile) in preparedList)
                {
                    AppearanceLifecycle.RememberProfileRole(profile);
                    string eqId = profile.Inventory?.Equipment?.Id.ToString() ?? dto.equipmentId ?? "";
                    owner.RegisterLocalEscortImmediate(profile.Id, eqId, dto.nickname, dto.seat);
                    EchelonRuntime.PreRegisterExpectedMember(profile.Id, eqId, dto.seat);
                }
                owner.RequestImmediateSync();
                nativeRaidTasks ??= new Il2CppSystem.Threading.CancellationTokenSource();
                Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Spawning {preparedList.Count} tactical doll(s) on {locId} (MaxBots={botSpawner.MaxBots}).");

                // 2. Spawn each Doll safely on the NavMesh around Commander
                BotsGroup sharedSquadGroup = null;
                var aiBossCommander = new AIBossPlayer(mainPlayer);
                activeAiBossCommander = aiBossCommander;
                string squadGroupId = !string.IsNullOrEmpty(mainPlayer.Profile?.Info?.GroupId)
                    ? mainPlayer.Profile.Info.GroupId
                    : ("Gfl2Echelon_" + mainPlayer.ProfileId);
                if (mainPlayer.Profile?.Info != null && string.IsNullOrEmpty(mainPlayer.Profile.Info.GroupId))
                    mainPlayer.Profile.Info.GroupId = squadGroupId;

                var submitted = new HashSet<int>();
                bool dispatchFinished = false;
                foreach (var (dto, profile) in preparedList)
                {
                    if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;

                    Vector3 spawnPos = ComputeInitialSpawnPoint(mainPlayer, dto.seat);
                    BotZone closestZone = null;
                    // Revalidate a shared zone only once per seat. A delayed retry
                    // must see any patrol changes made while waiting.
                    var scannedZones = new HashSet<IntPtr>();
                    var usableZones = new HashSet<IntPtr>();
                    for (int zRetry = 0; zRetry < 8 && closestZone == null && !token.IsCancellationRequested; zRetry++)
                    {
                        scannedZones.Clear();
                        usableZones.Clear();
                        bool useNative = SanitizeAllBotZones(botSpawner, scannedZones, usableZones);
                        closestZone = ResolveSafeBotZoneNearHost(botSpawner, spawnPos, usableZones, useNative);
                        if (closestZone == null)
                        {
                            await Task.Delay(650, token);
                            await SwitchToMainThread();
                            if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;
                            spawnPos = ComputeInitialSpawnPoint(mainPlayer, dto.seat);
                        }
                    }
                    if (closestZone == null)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Could not resolve a live BotZone for seat {dto.seat} on {locId}; skipping seat.");
                        continue;
                    }


                    int corePointId = 0;
                    try
                    {
                        var closestCover = botsController.CoversData?.GetClosest(spawnPos);
                        if (closestCover?.CorePointInGame != null)
                            corePointId = closestCover.CorePointInGame.Id;
                    }
                    catch { }

                    // Pass ShallBeGroupParams(false, false, 0) so ActivateBotCallback does NOT promote Doll #1 to IamBoss=true
                    // (which would prevent aiBossCommander.OfferBot from binding Doll #1 to Commander!).
                    var spawnParams = new BotSpawnParams
                    {
                        Id_spawn = "Gfl2Echelon",
                        ShallBeGroup = new ShallBeGroupParams(false, false, 0)
                    };
                    WildSpawnType role = profile.Info?.Settings?.Role ?? (mainPlayer.Side == EPlayerSide.Bear ? WildSpawnType.pmcBEAR : WildSpawnType.pmcUSEC);
                    BotDifficulty diff = profile.Info?.Settings?.BotDifficulty ?? BotDifficulty.hard;
                    var dataParams = new GetProfileDataParams(mainPlayer.Side, role, diff, 0f, spawnParams, false);

                    // Pass count: 0 so EFT skips IBotCreator.GenerateProfile and uses our pre-built Doll Profile cleanly!
                    BotCreationData creationData;
                    try
                    {
                        var creation = BotCreationData.Create(dataParams, botCreator, 0, botSpawner);
                        await AwaitEscortSeatAsync(creation, token);
                        await SwitchToMainThread();
                        if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;
                        creationData = creation.Result;
                        if (creationData == null || !submitted.Add(dto.seat)) continue;
                        creationData.AddProfile(profile);
                        creationData.AddPosition(spawnPos, corePointId);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception error)
                    {
                        await SwitchToMainThread();
                        if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Creation failed on {locId} seat {dto.seat}: {error.GetBaseException().Message}");
                        continue;
                    }

                    var posNote = new PositionNote(spawnPos, corePointId, false);
                    BotsGroup GroupResolver(BotOwner bot, BotZone zone, BotSpawnBossAndGroupParams _)
                    {
                        if (Thread.CurrentThread.ManagedThreadId != mainThreadId) return null;
                        if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return null;
                        if (sharedSquadGroup == null)
                        {
                            constructingAlliedGroup = true;
                            try
                            {
                                sharedSquadGroup = new BotsGroup(zone, botGame, bot, deadBodies, false);
                            }
                            finally
                            {
                                constructingAlliedGroup = false;
                            }
                            EchelonRuntime.AlliedBotsGroup = sharedSquadGroup;
                            ConfigureAlliedBotsGroup(sharedSquadGroup, gw, mainPlayer);
                            botSpawner.Groups?.AddNoKey(sharedSquadGroup, zone);
                            SyncBidirectionalHostility(gw, mainPlayer);
                            if (dispatchFinished) sharedSquadGroup.Lock();
                        }
                        // Do NOT call sharedSquadGroup.AddMember(bot, false) before BotOwner.PreActivate;
                        // PreActivate binds bot.BotsGroup = sharedSquadGroup and Activate() calls AddMember(bot, true).
                        return sharedSquadGroup;
                    }

                    int callbackInvoked = 0, finalized = 0;
                    void OnActivated(BotOwner bot)
                    {
                        if (token.IsCancellationRequested) return;
                        if (Thread.CurrentThread.ManagedThreadId != mainThreadId)
                        {
                            EnqueueMainThread(() => OnActivated(bot));
                            return;
                        }
                        if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner) || !IsLiveObject(bot)) return;
                        var activatedPlayer = bot.GetPlayer;
                        if (!IsLiveObject(activatedPlayer)) return;
                        string activatedId = activatedPlayer.ProfileId;
                        if (string.IsNullOrEmpty(activatedId) || activatedId != profile.Id || Interlocked.Exchange(ref finalized, 1) != 0) return;
                        FinalizeActivatedDoll(bot, activatedPlayer, activatedId, dto, mainPlayer, squadGroupId, aiBossCommander, sharedSquadGroup, spawnPos);
                        // Zero is unlimited. Only account for an actual activation, never for a submission.
                        try
                        {
                            int cap = botSpawner.MaxBots;
                            if (cap > 0 && cap < int.MaxValue) botSpawner.MaxBots = cap + 1;
                        }
                        catch (Exception capEx)
                        {
                            Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Could not update AI limit after activation: {capEx.Message}");
                        }
                    }

                    void OnBotCreatedCallback(BotOwner botOwner)
                    {
                        if (token.IsCancellationRequested) return;
                        if (Thread.CurrentThread.ManagedThreadId != mainThreadId)
                        {
                            EnqueueMainThread(() => OnBotCreatedCallback(botOwner));
                            return;
                        }
                        if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner) || !IsLiveObject(botOwner) ||
                            !IsLiveObject(botOwner.GetPlayer) || botOwner.GetPlayer.ProfileId != profile.Id ||
                            Interlocked.Exchange(ref callbackInvoked, 1) != 0) return;
                        try
                        {
                            ActivatePreparedEscort(botSpawner, botOwner, creationData, (Il2CppSystem.Action<BotOwner>)OnActivated);
                        }
                        catch (Exception actEx)
                        {
                            Rendering.Plugin.Log?.LogError("[GFL2-Echelon] Bot activation callback error: " + actEx);
                        }
                    }

                    EchelonRuntime.IsSpawningEscort = true;
                    try
                    {
                        var activation = botCreator.ActivateBot(
                            profile, posNote, closestZone,
                            new BotSpawnBossAndGroupParams(false, false),
                            (Il2CppSystem.Func<BotOwner, BotZone, BotSpawnBossAndGroupParams, BotsGroup>)GroupResolver,
                            (Il2CppSystem.Action<BotOwner>)OnBotCreatedCallback,
                            nativeRaidTasks.Token);
                        await AwaitEscortSeatAsync(activation, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception error)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Activation failed on {locId} seat {dto.seat}: {error.GetBaseException().Message}");
                    }
                    finally
                    {
                        await SwitchToMainThread();
                        if (!token.IsCancellationRequested && raidCts != null && raidCts.Token == token)
                            EchelonRuntime.IsSpawningEscort = false;
                    }
                    if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;
                    await Task.Delay(180, token);
                    await SwitchToMainThread();
                    // This may be the last seat. Do not fall through to Lock()
                    // on a squad from the previous world after the wait.
                    if (!CurrentEscortRaid(gw, mainPlayer, token, locId, botSpawner)) return;
                }
                dispatchFinished = true;
                if (sharedSquadGroup != null)
                    sharedSquadGroup.Lock();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogError("[GFL2-Echelon] SpawnEchelonSafeAsync failed safely: " + e);
            }
        }

        private static void ConfigureAlliedBotsGroup(BotsGroup group, GameWorld gw, Player mainPlayer)
        {
            if (group == null) return;
            try
            {
                if (gw?.AllAlivePlayersList != null)
                {
                    for (int i = 0; i < gw.AllAlivePlayersList.Count; i++)
                    {
                        var p = gw.AllAlivePlayersList[i];
                        if (p == null) continue;
                        if (Gfl2Ref.Same(p, mainPlayer) || !p.IsAI || EchelonRuntime.IsProtectedFriendly(p))
                        {
                            group.RemoveEnemy(p, EBotEnemyCause.initCauseEnemy);
                            group.AddAlly(p);
                        }
                    }
                }
            }
            catch { }
        }

        private void FinalizeActivatedDoll(
            BotOwner botOwner,
            Player botPlayer,
            string activatedId,
            EchelonGeneratedMemberDto dto,
            Player mainPlayer,
            string squadGroupId,
            AIBossPlayer aiBossCommander,
            BotsGroup squadGroup,
            Vector3 requestedSpawnPos = default)
        {

            try
            {
                void EnableEscortStamina()
                {
                    if (botPlayer.Physical?.Stamina != null) botPlayer.Physical.Stamina.ForceMode = true;
                    if (botPlayer.Physical?.HandsStamina != null) botPlayer.Physical.HandsStamina.ForceMode = true;
                }

                void AssignEscortTeam()
                {
                    if (botPlayer.Profile?.Info != null)
                    {
                        botPlayer.Profile.Info.GroupId = squadGroupId;
                        botPlayer.Profile.Info.TeamId = squadGroupId;
                    }
                    if (squadGroup != null && mainPlayer != null)
                    {
                        try
                        {
                            squadGroup.RemoveEnemy(botPlayer, EBotEnemyCause.initCauseEnemy);
                            squadGroup.AddAlly(botPlayer);
                            var gwNow = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                            SyncBidirectionalHostility(gwNow, mainPlayer);
                        }
                        catch { }
                    }
                }

                // The native activation callback is single-use. Body, gear and AI components
                // may still be initializing, so none of them may prevent roster registration.
                void TrySetup(string stage, System.Action apply)
                {
                    try { apply(); }
                    catch (Exception ex)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Seat {dto.seat} {stage} failed: {ex.Message}");
                    }
                }
                string equipmentId = dto.equipmentId ?? "";
                TrySetup("equipment lookup", () => equipmentId = botPlayer.PlayerBody?.Equipment?.Id.ToString() ?? equipmentId);
                float nowUnscaled = Time.unscaledTime;
                var memberState = new EchelonMemberState
                {
                    Seat = dto.seat,
                    ProfileId = activatedId,
                    EquipmentId = equipmentId,
                    LastProgressPos = requestedSpawnPos,
                    DollId = dto.dollId ?? "",
                    CharacterSlug = ExtractSlug(dto.dollId),
                    Nickname = dto.nickname ?? ("战术人形 #" + dto.seat),
                    Player = botPlayer,
                    BotOwner = botOwner,
                    Commander = mainPlayer,
                    LastProgressTime = Time.time,
                    SpawnedAtUnscaledTime = nowUnscaled,
                    PostSpawnAnchorUntil = nowUnscaled + 8.5f
                };
                if (dto.persistentPackItemIds != null)
                {
                    for (int i = 0; i < dto.persistentPackItemIds.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(dto.persistentPackItemIds[i]))
                            memberState.PersistentPackItemIds.Add(dto.persistentPackItemIds[i]);
                    }
                }
                memberState.AllowPackAiSelfUse = dto.allowPackAiSelfUse;
                memberState.ResolvedSignatureWeapon = dto.resolvedSignatureWeapon;
                if (dto.initialItemIds != null)
                {
                    for (int i = 0; i < dto.initialItemIds.Length; i++)
                    {
                        string iid = dto.initialItemIds[i];
                        if (!string.IsNullOrEmpty(iid) && !memberState.PersistentPackItemIds.Contains(iid))
                            memberState.InitialItemIds.Add(iid);
                    }
                }
                void CaptureLiveInitialItems()
                {
                    var equipment = botPlayer.InventoryController?.Inventory?.Equipment;
                    if (equipment == null) return;
                    foreach (var eqItem in equipment.GetAllItems())
                    {
                        if (eqItem != null && !string.IsNullOrEmpty(eqItem.Id) && !memberState.PersistentPackItemIds.Contains(eqItem.Id))
                            memberState.InitialItemIds.Add(eqItem.Id);
                    }
                }

                // The server snapshot already excludes packed supplies. Keep it even if
                // looking up extra items generated on the client fails mid-enumeration.
                EchelonRuntime.RegisterActivatedMember(memberState);
                TrySetup("melee activation", () => DemoMelee.TrackSpawn(memberState));
                TrySetup("initial inventory", CaptureLiveInitialItems);
                TrySetup("position", () => memberState.LastProgressPos = botPlayer.Position);
                TrySetup("stamina", EnableEscortStamina);
                TrySetup("team", AssignEscortTeam);
                void LogDeployment()
                {
                    float initDist = mainPlayer != null ? Vector3.Distance(botPlayer.Position, mainPlayer.Position) : -1f;
                    float reqDist = (mainPlayer != null && requestedSpawnPos.sqrMagnitude > 0.01f)
                        ? Vector3.Distance(requestedSpawnPos, mainPlayer.Position) : -1f;
                    Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Deployed {memberState.Nickname} ({initDist:F1}m from Commander, req={reqDist:F1}m, zone={botOwner.SpawnBotZone?.NameZone ?? "null"}).");
                }

                // Immediate frame-0 Host-Proximity Spawn Lock: if ABPS (PmcSpawnHookPatch / TryToSpawnInZonePatch),
                // SPT, or SWAG relocated this PMC Doll to a distant map spawn point, snap her right beside Host now
                // BEFORE ORBIT GhostSpawnActivationPatch (>135m sleep) or StandBy can evaluate distance!
                TrySetup("deployment log", LogDeployment);
                TrySetup("spawn proximity", () => EnforcePostSpawnHostProximity(memberState, mainPlayer));
                TrySetup("AI binding", () => TryBindDollPostActivation(memberState, mainPlayer, aiBossCommander));
                TrySetup("appearance", () => owner.RefreshBodyAppearanceImmediate(botPlayer.PlayerBody, activatedId));
                Banter.NotifyDollDeployed(memberState);

                if (Rescue?.CanOfferRevive == true)
                    NotificationManagerClass_Notify(ExiliumLanguage.Active
                        ? $"[Elmo] {ExiliumLanguage.Display(memberState.Nickname)} deployed. Hold Y for orders · F nearby for raid backpack or revive."
                        : $"【艾莫号通讯】{memberState.Nickname} 已部署（长按 Y 呼出战术轮盘 · 近身 F 调取战局背包或施救）");
                else
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"[Elmo] {ExiliumLanguage.Display(memberState.Nickname)} deployed. Hold Y for orders · F nearby for raid backpack." : $"【艾莫号通讯】{memberState.Nickname} 已部署（长按 Y 呼出战术轮盘 · 近身 F 调取战局背包）"));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] FinalizeActivatedDoll warning: " + e.Message);
            }
        }

        private static bool IsRaidReadyForEscortSpawn(Player mainPlayer, out BotSpawner botSpawner)
        {
            botSpawner = null;
            if (mainPlayer == null || mainPlayer.HandsController == null)
                return false;

            if (Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance != null)
            {
                if (Singleton<AbstractGame>.Instance.Status != GameStatus.Started)
                    return false;
            }
            else
            {
                return false;
            }

            if (!Singleton<IBotGame>.Instantiated)
                return false;
            botSpawner = Singleton<IBotGame>.Instance?.BotsController?.BotSpawner;
            if (botSpawner == null)
                return false;

            try
            {
                return botSpawner._botCreator != null;
            }
            catch { }
            return false;
        }

        // Empty lists are cheap and can populate on the very next frame. Only back off
        // after a failed pass over stale entries or a concurrent collection change.
        private static bool HasLiveEscortZone(BotSpawner botSpawner, float now, ref float nextProbeAt)
        {
            if (now < nextProbeAt) return false;
            bool stale = false;
            try
            {
                var zones = botSpawner._allBotZones;
                if (zones != null)
                    for (int i = 0; i < zones.Length; ++i)
                    {
                        if (IsLiveObject(zones[i])) return true;
                        stale = true;
                    }
                var opened = botSpawner._openedZones;
                if (opened != null)
                {
                    var en = opened.GetEnumerator();
                    while (en.MoveNext())
                    {
                        if (IsLiveObject(en.Current)) return true;
                        stale = true;
                    }
                }
                var patrols = botSpawner._zonesPatrols;
                if (patrols != null)
                {
                    var en = patrols.Values.GetEnumerator();
                    while (en.MoveNext())
                    {
                        if (IsLiveObject(en.Current)) return true;
                        stale = true;
                    }
                }
            }
            catch { stale = true; }
            if (stale) nextProbeAt = now + 0.20f;
            return false;
        }

        // Native GetClosestZone can visit every zone. If any of them is still loading,
        // restrict this attempt to the verified candidates without editing shared lists.
        private static bool SanitizeAllBotZones(BotSpawner botSpawner, HashSet<IntPtr> seen, HashSet<IntPtr> usable)
        {
            if (botSpawner == null) return false;
            bool useNative = true;
            try
            {
                // _zonesPatrols maps every point in a zone to that same zone.
                // Scanning every value previously visited P points P times.
                void Visit(BotZone zone)
                {
                    if (!IsLiveObject(zone)) { useNative = false; return; }
                    if (!seen.Add(zone.Pointer)) return;
                    if (SanitizeSingleBotZone50(zone)) usable.Add(zone.Pointer);
                    else useNative = false;
                }
                var opened = botSpawner._openedZones;
                if (opened != null)
                {
                    var en = opened.GetEnumerator();
                    while (en.MoveNext()) Visit(en.Current);
                }
                var zones = botSpawner._allBotZones;
                if (zones != null)
                    for (int z = 0; z < zones.Length; ++z) Visit(zones[z]);
                var patrols = botSpawner._zonesPatrols;
                if (patrols != null)
                {
                    var ven = patrols.Values.GetEnumerator();
                    while (ven.MoveNext()) Visit(ven.Current);
                }
                return useNative;
            }
            catch { return false; }
        }

        private static bool SanitizeSingleBotZone50(BotZone zone)
        {
            try
            {
                var ways = zone.PatrolWays;
                if (ways == null) return true;
                bool prune = false;
                for (int w = 0; w < ways.Length; ++w)
                {
                    var way = ways[w];
                    if (ReferenceEquals(way, null)) { prune = true; continue; }
                    if (!IsLiveObject(way)) return false;
                    var points = way.Points;
                    if (points == null || points.Count == 0) return false;
                    for (int p = points.Count - 1; p >= 0; --p)
                    {
                        var point = points[p];
                        // Keep the previous cleanup of null/destroyed point references.
                        // A live point with a missing transform may recover on retry.
                        if (!ReferenceEquals(point, null) && point.WasCollected) return false;
                        if (ReferenceEquals(point, null) || !IsLiveObject(point))
                            points.RemoveAt(p);
                        else if (!IsLiveObject(point.transform))
                            return false;
                    }
                    if (points.Count == 0) prune = true;
                }
                if (prune)
                {
                    var clean = new List<PatrolWay>(ways.Length);
                    for (int w = 0; w < ways.Length; ++w)
                    {
                        var way = ways[w];
                        if (IsLiveObject(way) && way.Points?.Count > 0) clean.Add(way);
                    }
                    zone.PatrolWays = clean.ToArray();
                }
                return true;
            }
            catch { return false; }
        }

        private static BotZone ResolveSafeBotZoneNearHost(BotSpawner botSpawner, Vector3 targetPos, HashSet<IntPtr> usable, bool useNative)
        {
            if (botSpawner == null) return null;

            // 1. Try native GetClosestZone after PatrolPoint sanitization
            if (usable.Count == 0) return null;
            if (useNative)
            try
            {
                var nativeZone = botSpawner.GetClosestZone(targetPos, out _);
                if (IsLiveObject(nativeZone) && usable.Contains(nativeZone.Pointer))
                    return nativeZone;
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Native GetClosestZone threw (using safe zone scan fallback): " + e.GetBaseException().Message);
            }

            // 2. Crash-proof manual scan across _openedZones and _allBotZones
            BotZone bestZone = null;
            float bestDistSq = float.MaxValue;

            void ScanCandidates(IEnumerable<BotZone> candidates)
            {
                if (candidates == null) return;
                foreach (var z in candidates)
                {
                    if (!IsLiveObject(z) || !usable.Contains(z.Pointer)) continue;
                    try
                    {
                        if (z.SnipeZone) continue;
                        float zoneBestSq = float.MaxValue;
                        if (z.PatrolWays != null)
                        {
                            for (int w = 0; w < z.PatrolWays.Length; w++)
                            {
                                var way = z.PatrolWays[w];
                                if (way == null || way.Points == null) continue;
                                for (int p = 0; p < way.Points.Count; p++)
                                {
                                    var pt = way.Points[p];
                                    if (pt == null) continue;
                                    try
                                    {
                                        float dSq = (pt.Position - targetPos).sqrMagnitude;
                                        if (dSq < zoneBestSq) zoneBestSq = dSq;
                                    }
                                    catch { }
                                }
                            }
                        }
                        if (z.SpawnPoints != null)
                        {
                            for (int s = 0; s < z.SpawnPoints.Length; s++)
                            {
                                var sp = z.SpawnPoints[s];
                                if (sp == null) continue;
                                try
                                {
                                    float dSq = (sp.Position - targetPos).sqrMagnitude;
                                    if (dSq < zoneBestSq) zoneBestSq = dSq;
                                }
                                catch { }
                            }
                        }
                        if (zoneBestSq >= float.MaxValue * 0.5f)
                        {
                            Vector3 c = z.CenterOfSpawnPoints;
                            if (c.sqrMagnitude > 0.01f)
                                zoneBestSq = (c - targetPos).sqrMagnitude;
                            else
                                zoneBestSq = (z.transform.position - targetPos).sqrMagnitude;
                        }
                        if (zoneBestSq < bestDistSq)
                        {
                            bestDistSq = zoneBestSq;
                            bestZone = z;
                        }
                    }
                    catch { }
                }
            }

            try
            {
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.HashSet<BotZone>>(SpawnerOpenedZonesField?.GetValue(botSpawner), out var oz50))
                {
                    var oList = new List<BotZone>();
                    var en = oz50.GetEnumerator();
                    while (en.MoveNext()) if (en.Current != null) oList.Add(en.Current);
                    ScanCandidates(oList);
                }
            }
            catch { }
            if (bestZone == null)
            {
                try { ScanCandidates(SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[]); } catch { }
            }
            if (bestZone == null)
            {
                try
                {
                    if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.Dictionary<PatrolPoint, BotZone>>(SpawnerZonesPatrolsField?.GetValue(botSpawner), out var zp50))
                    {
                        var zList = new List<BotZone>();
                        var seen = new HashSet<IntPtr>();
                        var ven = zp50.Values.GetEnumerator();
                        while (ven.MoveNext())
                        {
                            var zone = ven.Current;
                            if (IsLiveObject(zone) && seen.Add(zone.Pointer)) zList.Add(zone);
                        }
                        ScanCandidates(zList);
                    }
                }
                catch { }
            }
            return bestZone;
        }

        private static void EnforcePostSpawnHostProximity(EchelonMemberState m, Player mainPlayer)
        {
            if (m == null || !m.IsAlive || m.Player == null || mainPlayer == null)
                return;
            if (m.Order != EchelonOrder.Follow || m.IsDowned)
                return;

            try
            {
                if (!m.Player.gameObject.activeSelf)
                    m.Player.gameObject.SetActive(true);
                if (m.BotOwner?.StandBy != null)
                {
                    m.BotOwner.StandBy.CanDoStandBy = false;
                    m.BotOwner.StandBy.Activate();
                }
            }
            catch { }

            Vector3 botPos = m.Player.Position;
            Vector3 cmdPos = mainPlayer.Position;
            float horizSq = (new Vector2(botPos.x - cmdPos.x, botPos.z - cmdPos.z)).sqrMagnitude;
            float vertGap = Mathf.Abs(botPos.y - cmdPos.y);

            bool blockedByWall = false;
            if (horizSq > 2.2f * 2.2f)
            {
                try
                {
                    blockedByWall = Physics.Linecast(
                        cmdPos + Vector3.up * 0.95f,
                        botPos + Vector3.up * 0.95f,
                        EchelonRuntime.GetWallBlockerMask(),
                        QueryTriggerInteraction.Ignore);
                }
                catch { }
            }

            bool stackedOverlap = (horizSq < 0.65f * 0.65f && vertGap < 1.2f);
            if (!stackedOverlap)
            {
                var all = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < all.Count; i++)
                {
                    var other = all[i];
                    if (other == null || other == m || !other.IsAlive || other.Player == null) continue;
                    // Only adjust higher-seat Doll so overlapping members never swap simultaneously
                    if (other.Seat >= m.Seat) continue;
                    Vector3 op = other.Player.Position;
                    float dx = botPos.x - op.x;
                    float dz = botPos.z - op.z;
                    if ((dx * dx + dz * dz) < 0.72f * 0.72f && Mathf.Abs(botPos.y - op.y) < 1.2f)
                    {
                        stackedOverlap = true;
                        break;
                    }
                }
            }

            bool needOverlapSep = stackedOverlap &&
                m.OverlapSepAttempts < 3 &&
                (Time.unscaledTime - m.LastOverlapSepAttemptAt) >= 1.5f;

            if (horizSq > 8.5f * 8.5f || vertGap > 2.20f || (!m.InitialSpawnProximityChecked && blockedByWall && horizSq > 4.2f * 4.2f) || needOverlapSep)
            {
                // If Commander spawned in an unbaked off-NavMesh expansion pocket (e.g. EFT 1.0 Interchange outer rocks)
                // while this Doll is already standing on the nearest walkable NavMesh edge, NEVER pull her off NavMesh!
                if (!needOverlapSep &&
                    !NavMesh.SamplePosition(cmdPos, out _, 6.0f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(botPos, out _, 2.0f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(cmdPos, out NavMeshHit cmdNavEdge, 65.0f, NavMesh.AllAreas))
                {
                    if ((botPos - cmdNavEdge.position).sqrMagnitude <= 10.0f * 10.0f)
                    {
                        m.InitialSpawnProximityChecked = true;
                        if (m.PostActivationBound &&
                            m.BotOwner?.BotState == EBotState.Active &&
                            (Time.unscaledTime - m.SpawnedAtUnscaledTime) >= 3.0f)
                        {
                            m.PostSpawnAnchorUntil = 0f;
                        }
                        return;
                    }
                }

                if (!needOverlapSep && (Time.unscaledTime - m.LastPostSpawnSnapAt) < 1.0f)
                    return;

                m.Commander = mainPlayer;
                m.LastPostSpawnSnapAt = Time.unscaledTime;
                if (needOverlapSep)
                {
                    m.LastOverlapSepAttemptAt = Time.unscaledTime;
                    m.OverlapSepAttempts++;
                }
                float beforeDist = Vector3.Distance(botPos, mainPlayer.Position);
                if (EchelonRuntime.ForceSafeTeleportToCommander(m, Time.time))
                {
                    float afterDist = Vector3.Distance(m.Player.Position, mainPlayer.Position);
                    string reason = needOverlapSep && horizSq <= 8.5f * 8.5f ? "overlap-sep" : $"was {Mathf.Sqrt(horizSq):F1}m away";
                    Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Post-spawn proximity snap for {m.Nickname}: {reason} -> after={afterDist:F1}m.");
                    m.InitialSpawnProximityChecked = true;
                    if (!needOverlapSep && beforeDist - afterDist < 1.5f)
                    {
                        m.PostSpawnSnapStallCount++;
                        if (m.PostSpawnSnapStallCount >= 2)
                            m.PostSpawnAnchorUntil = 0f;
                    }
                    else
                    {
                        m.PostSpawnSnapStallCount = 0;
                    }
                }
            }
            else
            {
                m.InitialSpawnProximityChecked = true;
                // Keep post-spawn proximity guard active until bot is fully Active and settled (>=3s),
                // so any post-PreActivate / NavMeshLinker relocation is immediately snapped back beside Host.
                if (m.PostActivationBound &&
                    m.BotOwner?.BotState == EBotState.Active &&
                    (Time.unscaledTime - m.SpawnedAtUnscaledTime) >= 3.0f)
                {
                    m.PostSpawnAnchorUntil = 0f;
                }
            }
        }

        private void TickPostActivationBindings(Player mainPlayer)
        {
            float nowUnscaled = Time.unscaledTime;
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m == null) continue;
                try
                {
                    if (!m.IsAlive) continue;
                    DemoMelee.CheckSpawn(m, nowUnscaled);
                    if (nowUnscaled <= m.PostSpawnAnchorUntil)
                    {
                        // A nearby bot can despawn during overlap checks. Still try this member's binding.
                        try { EnforcePostSpawnHostProximity(m, mainPlayer); }
                        catch (Exception ex)
                        {
                            WarnMemberTick(m, "anchor", ex, nowUnscaled, ref m.NextAnchorWarningAt);
                        }
                    }
                    if (!m.PostActivationBound)
                        TryBindDollPostActivation(m, mainPlayer, activeAiBossCommander);
                }
                catch (Exception ex)
                {
                    WarnMemberTick(m, "binding", ex, nowUnscaled, ref m.NextBindingWarningAt);
                }
            }
        }

        private static void WarnMemberTick(EchelonMemberState m, string phase, Exception ex, float now, ref float nextWarningAt)
        {
            // A partially initialized or despawning bot must not stop the rest of the squad.
            if (now < nextWarningAt) return;
            nextWarningAt = now + 10f;
            Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] {phase} failed for seat {m.Seat} ({m.CharacterSlug}): {ex}");
        }

        private static void TryBindDollPostActivation(EchelonMemberState m, Player mainPlayer, AIBossPlayer aiBossCommander)
        {
            if (m == null || m.PostActivationBound) return;
            var botOwner = m.BotOwner;
            if (botOwner == null || mainPlayer == null) return;
            // Wait until BotOwner.PreActivate has attached BotsGroup, PatrollingData, Tactic, and Settings
            if (botOwner.BotsGroup?.BotZone == null || botOwner.PatrollingData == null || botOwner.Tactic == null)
                return;

            m.PostActivationBound = true;
            try
            {
                if (botOwner.Memory != null)
                    botOwner.Memory.DeleteInfoAboutEnemy(mainPlayer);
            }
            catch { }

            try
            {
                // Never allow EFT distance StandBy to freeze/sleep our Echelon Dolls!
                if (botOwner.StandBy != null)
                {
                    botOwner.StandBy.CanDoStandBy = false;
                    botOwner.StandBy.Activate();
                }
                var privateSettings = EchelonRuntime.EnsurePrivateBotFileSettings(botOwner);
                if (privateSettings?.Mind != null)
                {
                    privateSettings.Mind.CAN_STAND_BY = false;
                    botOwner.Settings.GetAlwaysFriendlyBotTypes()?.Clear();
                    botOwner.Settings.GetFriendlyBotTypes()?.Clear();
                    botOwner.Settings.GetFriendNoWarnBotTypes()?.Clear();
                    botOwner.Settings.GetWarnBotTypes()?.Clear();
                }
            }
            catch { }

            EnforceNonMeleeWeaponLock(m);

            try
            {
                if (aiBossCommander != null && botOwner.BotFollower != null)
                    aiBossCommander.OfferBot(botOwner);
            }
            catch { }

            IgnoreFriendlyBodyCollisions(m.Player, mainPlayer);
        }

        private static bool IsNonMeleeEchelonDoll(BotOwner bot)
        {
            if (bot == null) return false;
            if (!EchelonRuntime.TryGetMemberByBot(bot, out var member)) return false;
            var role = EchelonRuntime.RoleOf(member);
            if (role == EchelonRole.Melee) return false;
            string slug = member.CharacterSlug;
            if (string.Equals(slug, "charolic", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "krolik", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "ullrid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "phaetusa", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "igla", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "sextans", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        private static void EnforceNonMeleeWeaponLock(EchelonMemberState m)
        {
            if (m?.BotOwner == null || !m.IsAlive) return;
            try
            {
                if (!IsNonMeleeEchelonDoll(m.BotOwner)) return;
                var wm = m.BotOwner.WeaponManager;
                var sel = wm?.Selector;
                if (sel == null) return;
                if (sel.CanChangeToMeleeWeapons)
                    sel.CanChangeToMeleeWeapons = false;
                if (wm.IsMelee)
                    sel.ChangeToMain();
            }
            catch { }
        }

        private void SyncDynamicFriendlyAlliesPeriodic(GameWorld gw, Player mainPlayer)
        {
            if (Time.unscaledTime < nextDynamicAllySyncTime) return;
            nextDynamicAllySyncTime = Time.unscaledTime + 3.0f;
            if (gw?.AllAlivePlayersList == null || EchelonRuntime.AlliedBotsGroup == null) return;

            ConfigureAlliedBotsGroup(EchelonRuntime.AlliedBotsGroup, gw, mainPlayer);
            SyncBidirectionalHostility(gw, mainPlayer);
            // Keep living contacts, including distant ones. BotsGroup owns removals:
            // OnEnemyRemove notifies SAIN before EFT compacts each member's list.
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m?.Player != null && m.IsAlive)
                {
                    IgnoreFriendlyBodyCollisions(m.Player, mainPlayer);
                    EnforceNonMeleeWeaponLock(m);
                }
            }
        }

        private static readonly HashSet<long> ignoredFriendlyPairs = new HashSet<long>();
        private static readonly Dictionary<int, Collider[]> cachedBodyColliders = new Dictionary<int, Collider[]>(16);
        private static int cachedHitColliderLayer = -2;

        internal static void ClearFriendlyCollisionCaches()
        {
            HostilityValues.Clear();
            if (activeInstance != null)
            {
                activeInstance.CloseCommandWheel();
            }
            ignoredFriendlyPairs.Clear();
            cachedBodyColliders.Clear();
        }

        private static Collider[] GetCachedMovementColliders(Player p)
        {
            if (p == null) return null;
            int id = p.GetInstanceID();
            if (cachedBodyColliders.TryGetValue(id, out var existing))
                return existing;
            if (cachedHitColliderLayer == -2)
                cachedHitColliderLayer = LayerMask.NameToLayer("HitCollider");
            var raw = p.GetComponentsInChildren<Collider>(true);
            if (raw == null || raw.Length == 0)
            {
                cachedBodyColliders[id] = Array.Empty<Collider>();
                return Array.Empty<Collider>();
            }
            var filtered = new List<Collider>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c == null || c.isTrigger) continue;
                if (!Gfl2Cast.Is<CharacterController>(c) && cachedHitColliderLayer >= 0 && c.gameObject.layer == cachedHitColliderLayer)
                    continue;
                filtered.Add(c);
            }
            var arr = filtered.Count > 0 ? filtered.ToArray() : Array.Empty<Collider>();
            cachedBodyColliders[id] = arr;
            return arr;
        }

        private static long MakeOrderedPairKey(int idA, int idB)
        {
            int lo = idA < idB ? idA : idB;
            int hi = idA < idB ? idB : idA;
            return ((long)(uint)lo << 32) | (uint)hi;
        }

        private static void IgnoreFriendlyBodyCollisions(Player dollPlayer, Player mainPlayer)
        {
            if (dollPlayer == null) return;
            try
            {
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (gw?.AllAlivePlayersList == null) return;

                int dollId = dollPlayer.GetInstanceID();
                Collider[] dollCols = null;

                for (int pIdx = 0; pIdx < gw.AllAlivePlayersList.Count; pIdx++)
                {
                    var friend = gw.AllAlivePlayersList[pIdx];
                    if (friend == null || Gfl2Ref.Same(friend, dollPlayer)) continue;
                    if (!Gfl2Ref.Same(friend, mainPlayer) && !EchelonRuntime.IsProtectedFriendly(friend))
                        continue;

                    long pairKey = MakeOrderedPairKey(dollId, friend.GetInstanceID());
                    if (ignoredFriendlyPairs.Contains(pairKey))
                        continue;

                    if (dollCols == null)
                    {
                        dollCols = GetCachedMovementColliders(dollPlayer);
                        if (dollCols == null || dollCols.Length == 0) return;
                    }
                    var friendCols = GetCachedMovementColliders(friend);
                    if (friendCols == null || friendCols.Length == 0) continue;

                    for (int i = 0; i < dollCols.Length; i++)
                    {
                        var dc = dollCols[i];
                        if (dc == null) continue;
                        for (int j = 0; j < friendCols.Length; j++)
                        {
                            var fc = friendCols[j];
                            if (fc == null) continue;
                            Physics.IgnoreCollision(dc, fc, true);
                        }
                    }
                    ignoredFriendlyPairs.Add(pairKey);
                }
            }
            catch { }
        }

        internal void ReRegisterRevivedDollHostility(Player dollPlayer, Player mainPlayer)
        {
            if (dollPlayer != null && mainPlayer != null)
            {
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                SyncBidirectionalHostility(gw, mainPlayer);
            }
        }

        internal static bool IsWildHostileToCommander(Player p, BotsGroup enemyGroup, Player mainPlayer)
        {
            if (p == null || enemyGroup == null || mainPlayer == null) return false;
            if (!p.IsAI || Gfl2Ref.Same(p, mainPlayer) || EchelonRuntime.IsProtectedFriendly(p) || EchelonRuntime.IsForbiddenNeutralTarget(p))
                return false;
            if (Gfl2Ref.Same(enemyGroup, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(enemyGroup))
                return false;

            // Never promote faction differences, Savage side, or warning-zone neutrality into open warfare.
            // Only mirror groups that ALREADY hold confirmed hostility against the Commander, an active Doll,
            // or are already registered as hostile to our AlliedBotsGroup.
            if (enemyGroup.IsEnemy(mainPlayer))
                return true;
            if (EchelonRuntime.AlliedBotsGroup != null && EchelonRuntime.AlliedBotsGroup.IsEnemy(p))
                return true;

            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m?.Player != null && m.IsAlive && !m.IsDowned && enemyGroup.IsEnemy(m.Player))
                    return true;
            }
            return false;
        }

        private static void SyncBidirectionalHostility(GameWorld gw, Player mainPlayer)
        {
            try
            {
                if (gw?.AllAlivePlayersList == null || mainPlayer == null || EchelonRuntime.AlliedBotsGroup == null)
                    return;

                var alliedGroup = EchelonRuntime.AlliedBotsGroup;
                var members = EchelonRuntime.ActiveMembers;
                var syncedGroups = new HashSet<BotsGroup>();
                for (int i = 0; i < gw.AllAlivePlayersList.Count; i++)
                {
                    var p = gw.AllAlivePlayersList[i];
                    if (p == null || !p.IsAI || p.HealthController?.IsAlive != true) continue;
                    var enemyGroup = p.AIData?.BotOwner?.BotsGroup;
                    if (!IsWildHostileToCommander(p, enemyGroup, mainPlayer))
                        continue;

                    if (!alliedGroup.IsEnemy(p))
                        alliedGroup.AddEnemy(p, EBotEnemyCause.initial);

                    if (!syncedGroups.Add(enemyGroup))
                        continue;

                    for (int mIdx = 0; mIdx < members.Count; mIdx++)
                    {
                        var m = members[mIdx];
                        if (m?.Player == null || !m.IsAlive || m.IsDowned) continue;
                        if (!enemyGroup.IsEnemy(m.Player))
                            enemyGroup.AddEnemy(m.Player, EBotEnemyCause.initial);
                    }
                }
            }
            catch { }
        }

        private static bool IsEchelonBotOwner(BotOwner bot)
        {
            if (bot == null) return false;
            try
            {
                if (EchelonRuntime.IsEchelonProfile(bot.ProfileId)) return true;
                return string.Equals(bot.SpawnProfileData?.SpawnParams?.Id_spawn, "Gfl2Echelon", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        private void InstallOrbitCompatibilityPatches()
        {
            // No hard reference to ORBIT. A changed method in one subsystem must not
            // disable isolation from all the other subsystems.
            var bot = new[] { typeof(BotOwner) };
            var brain = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Brain.OrbitBrainLayer");
            var manager = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Core.OrbitManager");
            var dormancy = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Systems.DormancySystem");
            PatchOrbit(brain, "IsExcludedRole", bot, "System.Boolean", nameof(OnOrbitIsExcludedRolePostfix), true);
            PatchOrbit(manager, "AddAgent", bot, "Orbit.Entities.Agent", nameof(OnOrbitSkipBotPrefix));
            PatchOrbit(dormancy, "RegisterSpawn", bot, "System.Void", nameof(OnOrbitSkipBotPrefix));
            PatchOrbit(dormancy, "RegisterFirstActivation", bot, "System.Void", nameof(OnOrbitSkipBotPrefix));
            PatchOrbit(dormancy, "DeferSpawnProximity", bot, "System.Boolean", nameof(OnOrbitDeferProximityPrefix));
            PatchOrbit(dormancy, "DeferSpawnContact", new[] { typeof(EnemyInfo), typeof(bool), typeof(string) },
                "System.Boolean", nameof(OnOrbitDeferContactPrefix));
        }

        private void PatchOrbit(Type type, string methodName, Type[] arguments, string returnType, string handler, bool postfix = false)
        {
            if (type == null) return;
            try
            {
                var target = type.GetMethod(methodName, BindingFlags.DeclaredOnly | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.ExactBinding, null, arguments, null);
                if (target == null || target.ReturnType.FullName != returnType || target.ContainsGenericParameters)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Unrecognized ORBIT signature " + type.FullName + "." + methodName);
                    return;
                }
                var patch = new HarmonyMethod(typeof(EchelonRaidManager), handler);
                if (postfix) harmony.Patch(target, postfix: patch);
                else harmony.Patch(target, prefix: patch);
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Could not isolate ORBIT " + methodName + " (" + ex.GetBaseException().GetType().Name + ")");
            }
        }

        private static void OnOrbitIsExcludedRolePostfix(BotOwner botOwner, ref bool __result)
        {
            if (!__result && IsEchelonBotOwner(botOwner))
                __result = true;
        }


        private static bool OnOrbitSkipBotPrefix(BotOwner bot)
        {
            return !IsEchelonBotOwner(bot);
        }

        private static bool OnOrbitDeferProximityPrefix(BotOwner bot, ref bool __result)
        {
            if (IsEchelonBotOwner(bot))
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool OnOrbitDeferContactPrefix(EnemyInfo enemy, ref bool __result)
        {
            if (enemy != null &&
                (IsEchelonBotOwner(enemy.Owner) ||
                 (enemy.Person != null && EchelonRuntime.IsEchelonProfile(enemy.Person.ProfileId))))
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static void OnBotsGroupAddMemberPostfix(BotsGroup __instance, BotOwner member)
        {
            var ally = member;
            try
            {
                if (__instance == null || ally == null || EchelonRuntime.AlliedBotsGroup == null) return;
                if (Gfl2Ref.Same(__instance, EchelonRuntime.AlliedBotsGroup)) return;
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                if (main == null) return;
                var p = ally.GetPlayer;
                if (p == null || !IsWildHostileToCommander(p, __instance, main)) return;

                if (!EchelonRuntime.AlliedBotsGroup.IsEnemy(p))
                    EchelonRuntime.AlliedBotsGroup.AddEnemy(p, EBotEnemyCause.initial);
                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.Player != null && m.IsAlive && !m.IsDowned && !__instance.IsEnemy(m.Player))
                        __instance.AddEnemy(m.Player, EBotEnemyCause.initial);
                }
            }
            catch { }
        }

        private static bool OnBotWeaponSelectorChangeToMeleePrefix(object __instance)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot != null && IsNonMeleeEchelonDoll(bot))
                {
                    if (__instance is BotWeaponSelector sel)
                    {
                        sel.CanChangeToMeleeWeapons = false;
                        if (bot.WeaponManager?.IsMelee == true)
                            sel.ChangeToMain();
                    }
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnBotWeaponSelectorTryChangeToSlotPrefix(object __instance, EquipmentSlot slot, ref bool __result)
        {
            if (slot != EquipmentSlot.Scabbard || EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot != null && IsNonMeleeEchelonDoll(bot))
                {
                    if (__instance is BotWeaponSelector sel)
                        sel.CanChangeToMeleeWeapons = false;
                    __result = false;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static readonly EftFieldBinding SelectorHolsterField =
            EftFieldBinding.Bind(typeof(BotWeaponSelector), "_holsterItem");
        private static readonly EftFieldBinding SelectorMeleeField =
            EftFieldBinding.Bind(typeof(BotWeaponSelector), "_melee");
        private static readonly EftFieldBinding SelectorMainWeaponSlotField =
            EftFieldBinding.Bind(typeof(BotWeaponSelector), "_mainWeapon");
        private static readonly System.Reflection.MethodInfo SelectorOnWeaponTakenMethod =
            AccessTools.DeclaredMethod(typeof(BotWeaponSelector), "OnWeaponTaken");

        private static bool OnBotWeaponSelectorSetSlotItemPrefix(
            BotWeaponSelector __instance,
            Comfort.Common.Callback<IHandsController> onSpawn)
        {
            if (__instance == null || SelectorHolsterField == null || SelectorMeleeField == null || SelectorMainWeaponSlotField == null)
                return true;
            object prevMainSlot = null;
            bool prevCanMelee = false;
            bool mutated = false;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot == null || !EchelonRuntime.IsEchelonProfile(bot.ProfileId))
                    return true;

                __instance.FindItemsInSlots(false);
                if (__instance.FirstPrimaryWeaponItem != null || __instance.SecondPrimaryWeaponItem != null)
                    return true;
                if (SelectorHolsterField.GetValue(__instance) != null)
                    return true;

                var meleeItem = Gfl2Cast.As<Item>(SelectorMeleeField.GetValue(__instance));
                if (meleeItem == null)
                    return true;

                // Pure-blade melee Doll with no firearms: equip Scabbard directly instead of hitting EFT's
                // missing-firearm error path (which leaves IsChanging stuck true and WeaponReady false).
                var player = bot.GetPlayer;
                if (player == null)
                    return true;

                prevMainSlot = SelectorMainWeaponSlotField.GetValue(__instance);
                prevCanMelee = __instance.CanChangeToMeleeWeapons;
                mutated = true;

                SelectorMainWeaponSlotField.SetValue(__instance, EquipmentSlot.Scabbard);
                __instance.CanChangeToMeleeWeapons = true;
                __instance.IsChanging = true;

                int completed = 0;
                Comfort.Common.Callback<IHandsController> safeCallback = (Action<Comfort.Common.Result<IHandsController>>)(result =>
                {
                    if (System.Threading.Interlocked.Exchange(ref completed, 1) != 0) return;
                    try
                    {
                        if (onSpawn != null)
                            onSpawn.Invoke(result);
                        else if (SelectorOnWeaponTakenMethod != null)
                            SelectorOnWeaponTakenMethod.Invoke(__instance, new object[] { result });
                        else
                            __instance.IsChanging = false;
                    }
                    catch
                    {
                        __instance.IsChanging = false;
                    }
                });

                try
                {
                    var hands = player.HandsController;
                    if (hands != null && WardrobeIl2CppCompat.SameNative(hands.Item, meleeItem))
                        safeCallback.Invoke(new Comfort.Common.Result<IHandsController>(hands));
                    else
                        player.SetSlotItem(EquipmentSlot.Scabbard, safeCallback);
                }
                catch
                {
                    SelectorMainWeaponSlotField.SetValue(__instance, prevMainSlot);
                    __instance.CanChangeToMeleeWeapons = prevCanMelee;
                    __instance.IsChanging = false;
                    return true;
                }
                return false;
            }
            catch
            {
                if (mutated)
                {
                    try
                    {
                        SelectorMainWeaponSlotField.SetValue(__instance, prevMainSlot);
                        __instance.CanChangeToMeleeWeapons = prevCanMelee;
                    }
                    catch { }
                }
                __instance.IsChanging = false;
            }
            return true;
        }

        private static void OnBotWeaponSelectorFindItemsPostfix(object __instance)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot != null && IsNonMeleeEchelonDoll(bot) && __instance is BotWeaponSelector sel)
                {
                    sel.CanChangeToMeleeWeapons = false;
                }
            }
            catch { }
        }

        private static bool OnTryFindChangedContainerPrefix(
            SearchController __instance,
            ItemAddress __0,
            ref ItemInfo __1,
            ref bool __result)
        {
            try
            {
                var owner = __0?.Container?.ParentItem?.Owner;
                if (Gfl2Cast.Is<Player.PlayerInventoryController>(owner, out var pic) &&
                    pic.Player != null &&
                    EchelonRuntime.IsEchelonProfile(pic.Player.ProfileId))
                {
                    // Bypass the inlined HiddenInsideAnotherAlivePlayer guard for living Echelon Dolls
                    // while preserving normal container-known / container-searched checks root-to-leaf.
                    var chain = new List<ItemAddress>(6);
                    var cur = __0;
                    while (cur != null && chain.Count < 16)
                    {
                        chain.Add(cur);
                        var parentItem = cur.Container?.ParentItem;
                        cur = parentItem?.CurrentAddress;
                    }
                    for (int i = chain.Count - 1; i >= 0; i--)
                    {
                        var loc = chain[i];
                        if (loc == null || Gfl2Cast.Is<OwnerItself>(loc)) continue;
                        var container = loc.Container;
                        var parentItem = container?.ParentItem;
                        if (parentItem == null) continue;
                        if (!__instance.IsItemKnown(parentItem, null))
                        {
                            __1 = parentItem.GetInfo();
                            __result = true;
                            return false;
                        }
                        if (Gfl2Cast.Is<ISearchableContainer>(container) &&
                            Gfl2Cast.Is<SearchableItem>(parentItem, out var searchable) &&
                            !__instance.IsSearched(searchable))
                        {
                            __1 = searchable.GetSearchableInfo();
                            __result = true;
                            return false;
                        }
                    }
                    __1 = null;
                    __result = false;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnSearchHiddenInsideAlivePlayerPrefix(ItemAddress address, ref bool __result)
        {
            try
            {
                var owner = address?.Container?.ParentItem?.Owner;
                if (Gfl2Cast.Is<Player.PlayerInventoryController>(owner, out var pic) &&
                    pic.Player != null &&
                    EchelonRuntime.IsEchelonProfile(pic.Player.ProfileId))
                {
                    __result = false;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnDestroyOverLimitAndChangeLimitsPrefix(
            Item item,
            ItemAddress to,
            ItemController itemController,
            ref Diz.LanguageExtensions.OperationResult<IDestroyResult> __result)
        {
            try
            {
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                if (main == null || EchelonRuntime.ActiveMembers.Count == 0) return true;

                var fromOwner = Gfl2Cast.As<Player.PlayerInventoryController>(item?.Owner);
                var toOwner = Gfl2Cast.As<Player.PlayerInventoryController>(to?.Container?.ParentItem?.Owner);
                var ctrlOwner = Gfl2Cast.As<Player.PlayerInventoryController>(itemController);

                bool involvesCommander =
                    Gfl2Ref.Same(fromOwner?.Player, main) ||
                    Gfl2Ref.Same(toOwner?.Player, main) ||
                    Gfl2Ref.Same(ctrlOwner?.Player, main);
                bool involvesEchelon =
                    (fromOwner?.Player != null && EchelonRuntime.IsEchelonProfile(fromOwner.Player.ProfileId)) ||
                    (toOwner?.Player != null && EchelonRuntime.IsEchelonProfile(toOwner.Player.ProfileId));

                if (involvesCommander && involvesEchelon)
                {
                    __result = new Diz.LanguageExtensions.OperationResult<IDestroyResult>(new IgnoreDiscardLimitsResult());
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static Vector3 ComputeInitialSpawnPoint(Player mainPlayer, int seat)
        {
            float[] angles = { -75f, 75f, -135f, 135f };
            float ang = angles[Mathf.Clamp(seat - 1, 0, 3)];
            return EchelonRuntime.FindReachableTacticalNavPoint(
                mainPlayer.Position, mainPlayer.LookDirection, ang, 1.85f, 2.4f,
                minOtherMemberSep: 1.25f, reserveForSeat: seat, minCommanderSep: 0.95f);
        }

        private static void TickFallbackMovementForUnboundMembers()
        {
            float nowUnscaled = Time.unscaledTime;
            var list = EchelonRuntime.ActiveMembers;
            var prevIssuing = EchelonRuntime.MovementIssuer;
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var m = list[i];
                    if (m == null) continue;
                    bool opened = false;
                    try
                    {
                        opened = m.Cycle.Open(m, Time.frameCount, Time.time);
                        if (!opened) continue;
                        if (m.Cycle.Invalidated) EchelonSquadBrain501.Release(m);
                        ObserveMovement501(m);
                        EchelonRuntime.MovementIssuer = m.BotOwner;
                        DemoMelee.BeforeBladeMovement(m);
                        if (EchelonRuntime.TryEmergencyRegroup(m) || EchelonRuntime.EmergencyRegroupPending(m))
                        {
                            m.Cycle.Take(EscortLayer501.Regroup);
                            m.CombatMovementFrame = -2;
                            continue;
                        }
                        if (EchelonRuntime.TickCommittedPursuit(m))
                        {
                            m.Cycle.Take(EscortLayer501.Pursuit);
                            continue;
                        }
                        if (EchelonRuntime.TryRespondToCommanderFire(m))
                        {
                            m.Cycle.Take(EscortLayer501.Response);
                            continue;
                        }
                        if (EchelonRuntime.TickClueSearch501(m)) continue;
                        TickFallbackMovement(m, nowUnscaled);
                    }
                    catch (Exception ex)
                    {
                        if (opened)
                        {
                            m.Cycle.Cancel();
                            m.CombatMovementFrame = -2;
                        }
                        WarnMemberTick(m, "movement", ex, nowUnscaled, ref m.NextMovementWarningAt);
                    }
                    finally
                    {
                        if (opened)
                        {
                            try
                            {
                                if (m.Cycle.Layer != EscortLayer501.Pursuit) EchelonSquadBrain501.Release(m);
                                EchelonRuntime.CloseInterruptedSearch501(m);
                                EchelonRuntime.UpdateFollowDrive501(m);
                            }
                            finally { m.Cycle.Close(); }
                        }
                    }
                }
            }
            finally
            {
                EchelonRuntime.MovementIssuer = prevIssuing;
            }
        }

        // A fallen actor or replacement may miss the next planning tick.
        // Revoke both the movement and weapon receipts at the event.
        internal static void RetireEscortAssignment501(EchelonMemberState m)
        {
            EchelonRuntime.ReleaseFollowDrive501(m);
            EchelonSquadBrain501.Release(m);
            m.Cycle.Cancel();
        }

        private static void ObserveMovement501(EchelonMemberState m)
        {
            if (m.Feedback.MoveId == 0 || m.Player == null) return;
            m.Feedback.ObserveMove(m.Feedback.MoveId, m.Player.Position, Time.time,
                m.BotOwner?.DoorOpener?.Interacting == true || m.BotOwner?.Medecine?.Using == true);
            if (!m.Cycle.MovementChange(out bool blocked)) return;
            if (blocked) m.NextMoveCommandTime = 0f;
            if (m.Cycle.SquadId != 0)
                EchelonSquadBrain501.Report(m, m.Cycle.SquadId, Time.time, !blocked, blocked);
        }

        private static void TickFallbackMovement(EchelonMemberState m, float nowUnscaled)
        {
            if (!m.IsAlive || m.BotOwner == null || m.Commander == null)
                return;

            bool continuing = m.CombatMovementOrder == m.Order &&
                unchecked((uint)(Time.frameCount - m.CombatMovementFrame)) <= 1u;
            m.CombatMovementFrame = -2;
            var next = SelectFallbackLayer501(m, nowUnscaled);
            if (next == EscortLayer501.CombatOrder)
            {
                // Check a mark with no lane before synchronising native memory.
                // SyncFocusFireTarget can otherwise displace a clear local contact.
                if (EchelonRuntime.TryUnavailableMark(m, out var alternate))
                {
                    if (!m.Cycle.Running || m.Cycle.Take(next))
                        EchelonRuntime.ExecuteMarkFallback501(m, alternate);
                    return;
                }
                if (!EchelonRuntime.ShouldRunCombatOrderLayer(m)) next = SelectFieldLayer501(m);
            }
            if (m.Cycle.Running && !m.Cycle.Take(next)) return;
            switch (next)
            {
                case EscortLayer501.Down:
                    EchelonRuntime.EnforceDownedDollImmobilization(m);
                    return;
                case EscortLayer501.Rescue:
                    EchelonRuntime.ExecuteRescueLogic(m);
                    return;
                case EscortLayer501.Bridge:
                    return;
                case EscortLayer501.Tactical:
                    EchelonRuntime.TickTacticalAction(m);
                    return;
                case EscortLayer501.Urgent:
                    EchelonRuntime.TickCompanionMovement(m, Time.time < m.UrgentRegroupUntil ||
                        m.LeashRecallActive || m.AssaultPerimeterRecallActive || m.Order == EchelonOrder.PushAssault);
                    return;
                case EscortLayer501.Silent:
                    try { m.BotOwner.ShootData?.EndShoot(); } catch { }
                    EchelonRuntime.TickCompanionMovement(m, false);
                    return;
                case EscortLayer501.CombatOrder:
                    EchelonRuntime.TickCombatOrder(m);
                    return;
                case EscortLayer501.Melee:
                    EchelonRuntime.TickMeleeTacticsHook?.Invoke(m);
                    return;
                case EscortLayer501.Sweep:
                    if (EchelonRuntime.CanWalkSweep(m)) EchelonRuntime.AdvanceSweep(m);
                    else if (m.BotOwner.Memory != null && CanTransferMovement(m) && m.SweepRadius > 0f)
                    {
                        m.SweepNodeUntil = 0f;
                        YieldCombatMovement(m, continuing);
                    }
                    EchelonRuntime.TickYieldedCombat(m);
                    return;
                case EscortLayer501.LocalCombat:
                    YieldCombatMovement(m, continuing);
                    EchelonRuntime.TickYieldedCombat(m);
                    return;
                case EscortLayer501.Inspect:
                case EscortLayer501.Formation:
                    EchelonRuntime.TickCompanionMovement(m, false);
                    return;
            }
        }

        // Only the seat loop may evaluate these predicates. Several advance order
        // timers, abort an expired tactical action or change the recall flag.
        private static EscortLayer501 SelectFallbackLayer501(EchelonMemberState m, float nowUnscaled)
        {
            if (m.IsDowned) return EscortLayer501.Down;
            if (m.HasUrgentRescueTask && m.IsPrimaryRescuer && m.RescueTargetPlayer != null)
                return EscortLayer501.Rescue;
            if (m.IsBagOpenByCommander) return EscortLayer501.Inspect;
            if (m.Order != EchelonOrder.Follow && !m.HoldFire && HasLiveBrainBridge(m, nowUnscaled))
                return EscortLayer501.Bridge;
            if (EchelonRuntime.HasActiveTacticalAction(m)) return EscortLayer501.Tactical;
            if (EchelonRuntime.EvaluateEchelonUrgentControl(m)) return EscortLayer501.Urgent;
            if (EchelonRuntime.ShouldEnforceHoldFireLayer(m)) return EscortLayer501.Silent;
            if (m.CombatOrder != EchelonCombatOrderType.None) return EscortLayer501.CombatOrder;
            return SelectFieldLayer501(m);
        }

        private static EscortLayer501 SelectFieldLayer501(EchelonMemberState m)
        {
            if (EchelonRuntime.ShouldRunMeleeTacticsHook?.Invoke(m) == true) return EscortLayer501.Melee;
            if (m.Order == EchelonOrder.AreaSweep) return EscortLayer501.Sweep;
            return CanTransferMovement(m) && CanYieldCombatMovement(m) ?
                EscortLayer501.LocalCombat : EscortLayer501.Formation;
        }

        private static bool HasLiveBrainBridge(EchelonMemberState m, float now)
        {
            float age = now - m.LastBigBrainPollTime;
            return EchelonRuntime.BigBrainBridgeActive && age >= 0f && age <= 1.25f;
        }

        // Only read fields from Harmony prefixes. Evaluating tactical actions can cancel
        // an order or change the bot's enemy and belongs to the regular update above.
        private static bool CanTransferMovement(EchelonMemberState m) =>
            m.Commander != null && !m.IsDowned && !m.HasUrgentRescueTask && !m.IsBagOpenByCommander &&
            m.MedicRequestedUntil <= Time.time && !m.LeashRecallActive && !m.AssaultPerimeterRecallActive &&
            Time.time >= m.UrgentRegroupUntil && m.TacticalAction == EchelonTacticalActionType.None;

        private static bool CanYieldCombatMovement(EchelonMemberState m)
        {
            if (m.Order == EchelonOrder.MoveToPoint)
                return m.Lock == EchelonLock.SniperOverwatch && m.WaypointAnchorReached;

            var memory = m.BotOwner.Memory;
            bool responding = memory?.IsUnderFire == true ||
                EchelonRuntime.HasRecentCombatTarget(memory?.GoalEnemy, m.Order == EchelonOrder.PushAssault ? 6f : 2.5f);
            if (m.Order == EchelonOrder.PushAssault)
                return Time.time < m.AssaultObjectiveUntil && m.AssaultObjectivePoint.sqrMagnitude > 0.01f && responding;
            return m.Order == EchelonOrder.Follow &&
                (m.Player.Position - m.Commander.Position).sqrMagnitude <= 12f * 12f &&
                (responding || EchelonRuntime.HasVanguardFollowContact(m));
        }

        private static void YieldCombatMovement(EchelonMemberState m, bool continuing)
        {
            if (!continuing) m.CombatMovementOrigin = m.Player.Position;
            m.CombatMovementOrder = m.Order;
            m.CombatHoldFire = m.HoldFire;
            m.CombatReturnFire = m.ReturnFire;
            m.MovementCombatOrder = m.CombatOrder;
            m.CombatMovementFrame = Time.frameCount;
            m.NextMoveCommandTime = 0f;
            m.HasCachedFormationGoal = false;
        }

        private static bool InSweepZone(EchelonMemberState m, Vector3 p)
        {
            Vector3 offset = p - m.SweepOrigin;
            return Mathf.Abs(offset.y) <= EchelonRuntime.SweepHeight &&
                   offset.x * offset.x + offset.z * offset.z <= m.SweepRadius * m.SweepRadius;
        }

        internal static bool AllowsCombatMovement(EchelonMemberState m, Vector3 destination, bool isDestination)
        {
            // EFT may tick just before us. A grant lasts through that tick only, and belongs
            // to one member and one order. A new order revokes it even within the same frame.
            if (unchecked((uint)(Time.frameCount - m.CombatMovementFrame)) > 1u ||
                m.Order != m.CombatMovementOrder || m.HoldFire != m.CombatHoldFire ||
                m.ReturnFire != m.CombatReturnFire || m.CombatOrder != m.MovementCombatOrder ||
                !CanTransferMovement(m)) return false;
            switch (m.Order)
            {
                case EchelonOrder.Follow:
                    // Keep a local engagement tick for every role. Only the vanguard can
                    // use the generic firing step; other roles have their own movement rules.
                    return (m.Player.Position - m.Commander.Position).sqrMagnitude <= 12f * 12f &&
                        (!isDestination || (EchelonRuntime.RoleOf(m) == EchelonRole.Vanguard &&
                        (destination - m.Commander.Position).sqrMagnitude <= 18f * 18f));
                case EchelonOrder.MoveToPoint:
                    return m.Lock == EchelonLock.SniperOverwatch && m.WaypointAnchorReached &&
                           (!isDestination || (destination - m.TacticalWaypoint).sqrMagnitude <= 4.5f * 4.5f);
                case EchelonOrder.AreaSweep:
                    if (!(m.SweepRadius > 0f)) return false;
                    if (!isDestination || InSweepZone(m, destination)) return true;
                    // Cover on the way in is local to the first contact. Once inside,
                    // the sweep floor and perimeter are the only valid destinations.
                    var offset = destination - m.CombatMovementOrigin;
                    return !InSweepZone(m, m.Player.Position) && !InSweepZone(m, m.CombatMovementOrigin) &&
                           Mathf.Abs(offset.y) <= EchelonRuntime.SweepHeight && offset.sqrMagnitude <= 4.5f * 4.5f;
                case EchelonOrder.PushAssault:
                    if (Time.time >= m.AssaultObjectiveUntil) return false;
                    if (!isDestination) return true;
                    float limit = Mathf.Max(40f, m.OrderedDistance + 22f);
                    if ((destination - m.Commander.Position).sqrMagnitude > limit * limit) return false;
                    return m.AssaultPointReached
                        ? (destination - m.AssaultObjectivePoint).sqrMagnitude <= 22f * 22f
                        : (destination - m.CombatMovementOrigin).sqrMagnitude <= 11f * 11f;
                default:
                    return false;
            }
        }

        private void TickSweepClearAutoReturn(GameWorld gw, Player mainPlayer)
        {
            if (gw?.AllAlivePlayersList == null || mainPlayer == null) return;
            float now = Time.time;
            if (now < nextSweepClearCheckAt) return;
            nextSweepClearCheckAt = now + 0.25f;
            var members = EchelonRuntime.ActiveMembers;

            // Release any Sniper SweepObserver / OverwatchSweepAligned state if all AreaSweep walkers finished or were reassigned
            if (EchelonRuntime.ActiveSweepMode != EchelonSweepMode.None)
            {
                EchelonRuntime.ReleaseSweepObserversIfFinished();
            }
            else
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i]?.SweepObserverActive == true || members[i]?.OverwatchSweepAligned == true)
                    {
                        EchelonRuntime.ReleaseSweepObserversIfFinished();
                        break;
                    }
                }
            }
            bool anySweeping = false;
            bool anyReached = false;
            bool anyExpired = false;
            Vector3 sweepCenter = Vector3.zero;
            EchelonMemberState leader = null;

            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned || m.Order != EchelonOrder.PushAssault) continue;
                anySweeping = true;
                if (leader == null) leader = m;
                if (m.AssaultObjectivePoint.sqrMagnitude > 0.01f) sweepCenter = m.AssaultObjectivePoint;
                if (m.AssaultPointReached) anyReached = true;
                if (m.AssaultObjectiveUntil > 0f && now >= m.AssaultObjectiveUntil) anyExpired = true;
            }
            if (!anySweeping) return;

            bool areaClear = false;
            if (anyReached && sweepCenter.sqrMagnitude > 0.01f)
            {
                bool hostileNear = false;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.BotOwner?.Memory != null && m.IsAlive && !m.IsDowned && (m.BotOwner.Memory.HaveEnemy || m.BotOwner.Memory.IsUnderFire))
                    {
                        if (m.BotOwner.Memory.IsUnderFire)
                        {
                            hostileNear = true;
                            break;
                        }
                        var ge = m.BotOwner.Memory.GoalEnemy;
                        if (ge != null && ge.Person != null && ge.Person.HealthController != null && ge.Person.HealthController.IsAlive && ge.Distance <= 32f)
                        {
                            hostileNear = true;
                            break;
                        }
                    }
                }
                if (!hostileNear)
                {
                    for (int pIdx = 0; pIdx < gw.AllAlivePlayersList.Count; pIdx++)
                    {
                        var p = gw.AllAlivePlayersList[pIdx];
                        if (p == null || !p.IsAI || p.HealthController == null || !p.HealthController.IsAlive) continue;
                        if (EchelonRuntime.IsForbiddenNeutralTarget(p)) continue;
                        if (Vector3.Distance(p.Position, sweepCenter) <= 26f)
                        {
                            hostileNear = true;
                            break;
                        }
                    }
                }
                if (!hostileNear)
                {
                    if (leader.AssaultClearSince < 0f) leader.AssaultClearSince = now;
                    else if (now - leader.AssaultClearSince >= 3.2f) areaClear = true;
                }
                else
                {
                    leader.AssaultClearSince = -1f;
                }
            }

            if (areaClear || anyExpired)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null || !m.IsAlive || m.IsDowned || m.Order != EchelonOrder.PushAssault) continue;
                    m.Order = EchelonOrder.Follow;
                    m.AssaultObjectiveUntil = 0f;
                    m.AssaultPointReached = false;
                    m.AssaultClearSince = -1f;
                    m.UrgentRegroupUntil = now + 4.5f;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: false);
                    try { m.BotOwner?.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Protect, false, -1f); } catch { }
                }
                if (areaClear)
                {
                    NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】目标区域已肃清，全小队归建随行！", "[Elmo] Area clear. Squad regrouping."));
                    if (leader != null)
                        Banter.PlayDollAcknowledge(leader, EPhraseTrigger.Clear);
                }
            }
        }

        // Only seats which actually accepted a spoken order may answer it. A zero
        // mask means dispatch failed. Non-order chatter leaves this unset.
        private int? spokenOrderSeats;
        internal static void NotifyCommanderTacticalPhrase(Player mainPlayer, EPhraseTrigger phrase)
        {
            var inst = activeInstance;
            if (inst == null || mainPlayer == null || EchelonRuntime.ActiveMembers.Count == 0 || EchelonRuntime.IsCommanderDowned)
                return;

            inst.spokenOrderSeats = 0;
            switch (phrase)
            {
                case EPhraseTrigger.NeedMedkit:
                    if (!inst.RequestMedic(mainPlayer, fromVoicePhrase: true))
                        inst.RequestSupplyDelivery(mainPlayer, EchelonSupplyCategory.Medical, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.NeedAmmo:
                    inst.RequestSupplyDelivery(mainPlayer, EchelonSupplyCategory.Ammo, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.NeedFrag:
                    inst.RequestSupplyDelivery(mainPlayer, EchelonSupplyCategory.Grenade, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.NeedWeapon:
                    inst.RequestSupplyDelivery(mainPlayer, EchelonSupplyCategory.Provisions, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.Silence:
                case EPhraseTrigger.HoldFire:
                    inst.DispatchWheelAction(mainPlayer, EchelonTarget.Squad, EchelonWheelActionKind.HoldFire, fromVoicePhrase: true);
                    SquadInteractiveDirector.Instance?.CancelSpokenReplies();
                    return;
                case EPhraseTrigger.Fire:
                    inst.DispatchWheelAction(mainPlayer, EchelonTarget.Squad, EchelonWheelActionKind.WeaponsFree, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.FollowMe:
                case EPhraseTrigger.Regroup:
                case EPhraseTrigger.GetBack:
                    inst.IssueSquadOrder(mainPlayer, EchelonOrder.RegroupUrgent, ExiliumLanguage.Choice("【艾莫号通讯】全小队收拢随行！", "[Elmo] Squad regrouping."), fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.GoForward:
                case EPhraseTrigger.Look:
                    inst.IssueSquadOrder(mainPlayer, EchelonOrder.MoveToPoint, null, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.HoldPosition:
                case EPhraseTrigger.Stop:
                case EPhraseTrigger.GetInCover:
                    inst.IssueSquadOrder(mainPlayer, EchelonOrder.HoldPosition, null, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.Gogogo:
                    inst.IssueSquadOrder(mainPlayer, EchelonOrder.PushAssault, null, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.Spreadout:
                    inst.BeginAreaSweep(mainPlayer, EchelonTarget.Squad, EchelonSweepMode.AroundPlayer, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.Suppress:
                case EPhraseTrigger.CoverMe:
                    inst.IssueFocusFireOrSuppressOrder(mainPlayer, EchelonTarget.Squad, forceSuppress: true, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.LocateHostiles:
                case EPhraseTrigger.SniperPhrase:
                case EPhraseTrigger.InTheFront:
                    inst.IssueFocusFireOrSuppressOrder(mainPlayer, EchelonTarget.Squad, forceFocus: true, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.OpenDoor:
                    inst.IssueDoorOpenOrBreachOrder(mainPlayer, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.LeftFlank:
                case EPhraseTrigger.RightFlank:
                    inst.IssueFlankOrder(mainPlayer, left: phrase == EPhraseTrigger.LeftFlank, fromVoicePhrase: true);
                    break;
                default:
                    inst.spokenOrderSeats = null;
                    break;
            }

            // Respect HoldFire stealth silence: skip loud Doll spoken replies when all alive escort members are in HoldFire
            var liveMembers = EchelonRuntime.ActiveMembers;
            bool squadSilentHoldFire = false;
            if (liveMembers.Count > 0)
            {
                bool hasLive = false;
                bool allSilent = true;
                for (int i = 0; i < liveMembers.Count; i++)
                {
                    var m = liveMembers[i];
                    if (m == null || !m.IsAlive || m.IsDowned) continue;
                    hasLive = true;
                    if (!m.HoldFire) { allSilent = false; break; }
                }
                squadSilentHoldFire = hasLive && allSilent;
            }
            int? assigned = inst.spokenOrderSeats;
            inst.spokenOrderSeats = null;
            if (squadSilentHoldFire || assigned == 0)
            {
                SquadInteractiveDirector.Instance?.CancelSpokenReplies();
                return;
            }
            SquadInteractiveDirector.Instance?.HandleCommanderSpokenPhrase(mainPlayer, phrase, assigned ?? 0);
        }

        internal static void AcknowledgeClassSkill(EchelonMemberState member, EchelonRole role)
        {
            // Reuse approved combat acknowledgements until dedicated clips are available.
            var manager = activeInstance;
            if (manager == null || member?.IsAlive != true || member.IsDowned) return;
            const string key = "QuickAck";
            const EPhraseTrigger phrase = EPhraseTrigger.None;
            if (member.Commander != null && SquadInteractiveDirector.Instance != null)
                SquadInteractiveDirector.Instance.HandleSingleDollOrder(member.Commander, member, key, phrase);
            else
                manager.Banter.PlayDollAcknowledge(member, EPhraseTrigger.Roger);
        }

        private void HandleMedicRemoteStimVoice(EchelonMemberState medic)
        {
            if (medic == null || !medic.IsAlive || medic.IsDowned) return;
            try
            {
                var main = currentWorld?.MainPlayer;
                if (main != null && SquadInteractiveDirector.Instance != null)
                {
                    SquadInteractiveDirector.Instance.HandleSingleDollOrder(
                        main, medic, "QuickAck", EPhraseTrigger.None);
                }
                else
                {
                    Banter.PlayDollAcknowledge(medic, EPhraseTrigger.Roger);
                }
            }
            catch { }
        }

        internal void IssueSquadOrder(Player mainPlayer, EchelonOrder order, string toast, bool fromVoicePhrase = false, EchelonTarget target = EchelonTarget.Squad, int overrideSeatMask = 0)
        {
            var members = EchelonRuntime.ActiveMembers;
            int aliveCount = 0;
            int appliedMask = 0;
            bool allHoldFire = true;
            int noAssaultRoute = 0;
            bool anyHoldFire = false;
            EchelonMemberState responder = null;
            float now = Time.time;

            float aimDist = 0f;
            bool aimNearSelf = order == EchelonOrder.HoldPosition;
            bool offensive = order == EchelonOrder.PushAssault;
            int mask = EchelonRuntime.SelectSeats(target, offensive);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;
            Vector3 targetPoint = Vector3.zero;
            if (offensive || order == EchelonOrder.MoveToPoint)
            {
                var kind = offensive ? EchelonWheelActionKind.PushAssault : EchelonWheelActionKind.MoveToPoint;
                if (!TryOrderPoint(mainPlayer, kind, out targetPoint, out aimDist)) return;
                aimNearSelf = aimDist <= 4.5f;
            }
            bool hasSupport = false;
            if (order == EchelonOrder.PushAssault)
            {
                int support = EchelonRuntime.SelectSeats(target);
                if (overrideSeatMask != 0) support &= overrideSeatMask;
                foreach (var m in members)
                {
                    if ((support & (1 << (m.Seat - 1))) == 0 || EchelonRuntime.RoleOf(m) != EchelonRole.Sniper) continue;
                    m.Lock = EchelonLock.None;
                    m.Order = EchelonOrder.Follow;
                    m.GuardAnchor = null;
                    EchelonRuntime.OnOrderIssued(m, true, m.HoldFire);
                    hasSupport = true;
                }
            }
            if (mask == 0) { NotificationManagerClass_Notify(hasSupport ? ExiliumLanguage.Choice("狙击队员随行掩护", "Snipers covering your movement.") : ExiliumLanguage.Choice("当前没有可执行此指令的队员", "No units available for this order.")); return; }

            Vector3 lookFwd = mainPlayer.LookDirection;
            lookFwd.y = 0f;
            if (lookFwd.sqrMagnitude < 0.001f) lookFwd = Vector3.forward;
            else lookFwd.Normalize();

            int pendingAssaultMask = order == EchelonOrder.PushAssault ? mask : 0;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                int seatBit = m != null ? (1 << (m.Seat - 1)) : 0;
                if (m == null || (mask & seatBit) == 0) continue;
                if (order == EchelonOrder.PushAssault)
                {
                    pendingAssaultMask &= ~seatBit;
                    if (!EchelonRuntime.TryAssignAssaultSlot(m, targetPoint, lookFwd, false, pendingAssaultMask))
                    {
                        noAssaultRoute++;
                        continue;
                    }
                }
                m.Lock = EchelonLock.None;
                m.GuardAnchor = null;
                aliveCount++;
                appliedMask |= seatBit;
                if (responder == null) responder = m;

                m.AssaultPointReached = false;
                m.AssaultClearSince = -1f;
                m.WaypointAnchorReached = false;

                float spreadAng = (m.Seat % 2 == 1 ? -60f : 60f) + (m.Seat > 2 ? (m.Seat % 2 == 1 ? -45f : 45f) : 0f);
                float spreadDist = members.Count <= 1 ? 0.25f : 1.55f;

                if (order == EchelonOrder.RegroupUrgent)
                {
                    m.Order = EchelonOrder.Follow;
                    m.UrgentRegroupUntil = now + 7.5f;
                    EchelonRuntime.NotifyRegroup(m.BotOwner);
                    m.AssaultObjectiveUntil = 0f;
                    if (m.HoldFire) anyHoldFire = true;
                    else allHoldFire = false;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: !m.HoldFire, clearAllEnemies: m.HoldFire);
                    try
                    {
                        m.BotOwner?.Tactic?.SetTactic(m.HoldFire ? BotsGroup.BotCurrentTactic.Ambush : BotsGroup.BotCurrentTactic.Protect, false, -1f);
                    }
                    catch { }
                }
                else if (order == EchelonOrder.MoveToPoint)
                {
                    m.Order = EchelonOrder.MoveToPoint;
                    m.TacticalWaypoint = EchelonRuntime.FindReachableTacticalNavPoint(targetPoint, lookFwd, spreadAng, spreadDist, 2.6f);
                    m.TacticalWaypoint = EchelonRuntime.FindHoldCover(m.BotOwner, m.TacticalWaypoint);
                    m.AnchorWatchDirection = Quaternion.Euler(0f, 90f * (m.Seat - 1), 0f) * lookFwd;
                    m.WaypointAnchorReached = Vector3.Distance(m.Player.Position, m.TacticalWaypoint) <= 1.85f;
                    m.UrgentRegroupUntil = 0f;
                    m.AssaultObjectiveUntil = 0f;
                    if (m.HoldFire) anyHoldFire = true;
                    else allHoldFire = false;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: m.HoldFire);
                    try
                    {
                        m.BotOwner?.Tactic?.SetTactic(m.HoldFire ? BotsGroup.BotCurrentTactic.Ambush : BotsGroup.BotCurrentTactic.Protect, false, -1f);
                        if (!m.WaypointAnchorReached)
                            EchelonRuntime.IssueReliableBotMove(m.BotOwner, m.TacticalWaypoint, true, !m.HoldFire && aimDist > 5.0f, 1f, 1f);
                    }
                    catch { }
                }
                else if (order == EchelonOrder.HoldPosition)
                {
                    m.Order = EchelonOrder.HoldPosition;
                    m.HoldAnchor = aimNearSelf
                        ? EchelonRuntime.FindReachableTacticalNavPoint(m.Player.Position, lookFwd, 0f, 0.15f, 2.0f)
                        : EchelonRuntime.FindReachableTacticalNavPoint(targetPoint, lookFwd, spreadAng, spreadDist, 2.6f);
                    m.AnchorWatchDirection = Quaternion.Euler(0f, 90f * (m.Seat - 1), 0f) * lookFwd;
                    m.WaypointAnchorReached = aimNearSelf || Vector3.Distance(m.Player.Position, m.HoldAnchor) <= 1.85f;
                    m.UrgentRegroupUntil = 0f;
                    m.AssaultObjectiveUntil = 0f;
                    if (m.HoldFire) anyHoldFire = true;
                    else allHoldFire = false;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: m.HoldFire);
                    try
                    {
                        m.BotOwner?.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Ambush, false, -1f);
                        if (!m.WaypointAnchorReached)
                            EchelonRuntime.IssueReliableBotMove(m.BotOwner, m.HoldAnchor, true, !m.HoldFire && aimDist > 5.0f, 1f, 1f);
                    }
                    catch { }
                }
                else if (order == EchelonOrder.PushAssault)
                {
                    // Sweep & Clear explicitly authorizes Weapons Free!
                    m.ReturnFire = false;
                    m.HoldFire = false;
                    allHoldFire = false;
                    m.Order = EchelonOrder.PushAssault;
                    m.UrgentRegroupUntil = 0f;
                    m.AnchorWatchDirection = lookFwd;
                    m.AssaultObjectivePoint = targetPoint;
                    float duration = Mathf.Max(28f, aimDist / 3f + 10f);
                    m.AssaultObjectiveUntil = now + duration;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: false, clearAllEnemies: false);
                    try
                    {
                        m.BotOwner?.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Attack, true, duration);
                    }
                    catch { }
                }
                else
                {
                    m.Order = order;
                    m.UrgentRegroupUntil = 0f;
                    m.AssaultObjectiveUntil = 0f;
                    if (m.HoldFire) anyHoldFire = true;
                    else allHoldFire = false;
                    EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: m.HoldFire);
                }
                // Give the preceding squadmate a head start through a shared doorway.
                m.NextMoveCommandTime = order == EchelonOrder.PushAssault ? now + 0.5f * (aliveCount - 1) : 0f;
            }

            if (aliveCount == 0)
            {
                if (noAssaultRoute > 0) NotificationManagerClass_Notify(ExiliumLanguage.Choice("突击点附近没有可达的空位，请重新指点", "No reachable assault positions. Choose another spot."));
                return;
            }

            string roeTag = anyHoldFire ? ExiliumLanguage.Choice(" · 静默禁射", " · Hold fire") : "";
            if (order == EchelonOrder.MoveToPoint)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Move", targetPoint, ExiliumLanguage.Choice("前进落位", "Move to Point") + roeTag, new Color(0.35f, 0.88f, 1.0f, 0.95f), 5.5f);
                toast = toast ?? (ExiliumLanguage.Active ? $"[Elmo] Squad moving to point ({aimDist:F0}m{roeTag})." : $"【艾莫号通讯】全小队向准星点前进落位（{aimDist:F0}m{roeTag}）！");
            }
            else if (order == EchelonOrder.PushAssault)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Assault", targetPoint, ExiliumLanguage.Choice("突击清扫", "Assault"), new Color(1.0f, 0.45f, 0.22f, 0.96f), 6.0f);
                toast = toast ?? (ExiliumLanguage.Active ? $"[Elmo] Weapons free. Assaulting ({aimDist:F0}m) then regrouping." : $"【艾莫号通讯】全小队解除禁射，突入准星区域清扫（{aimDist:F0}m，肃清后自动归队）！");
            }
            else if (order == EchelonOrder.HoldPosition)
            {
                if (!aimNearSelf)
                {
                    EchelonRuntime.SetOrderBeacon(appliedMask, "Hold", targetPoint, ExiliumLanguage.Choice("定点驻守", "Hold at Point") + roeTag, new Color(1.0f, 0.82f, 0.28f, 0.95f), 5.5f);
                    toast = toast ?? (ExiliumLanguage.Active ? $"[Elmo] Squad moving to hold point ({aimDist:F0}m{roeTag})." : $"【艾莫号通讯】全小队推进至准星点架枪死守（{aimDist:F0}m{roeTag}）！");
                }
                else
                {
                    toast = toast ?? (ExiliumLanguage.Active ? $"[Elmo] Squad holding here{roeTag}." : $"【艾莫号通讯】全小队就地架枪驻守{roeTag}！");
                }
            }
            else
            {
                toast = toast ?? (ExiliumLanguage.Active ? $"[Elmo] Squad regrouping{roeTag}." : $"【艾莫号通讯】全小队收拢随行{roeTag}！");
            }

            if (noAssaultRoute > 0) toast += (ExiliumLanguage.Active ? $" ({noAssaultRoute} keeping previous orders, no route)" : $"（{noAssaultRoute} 人无可达空位，维持原命令）");
            NotificationManagerClass_Notify(toast);
            if (fromVoicePhrase) spokenOrderSeats = appliedMask;
            if (!fromVoicePhrase)
            {
                EInteraction gesture = order == EchelonOrder.HoldPosition
                    ? EInteraction.HoldGesture
                    : (order == EchelonOrder.PushAssault || order == EchelonOrder.MoveToPoint
                        ? EInteraction.ThereGesture
                        : EInteraction.ComeWithMeGesture);
                string orderKey = order == EchelonOrder.HoldPosition
                    ? "Order_HoldPosition"
                    : (order == EchelonOrder.PushAssault
                        ? "Order_PushAssault"
                        : (order == EchelonOrder.MoveToPoint ? "Order_MoveToPoint" : "Order_EmergencyRegroup"));
                EPhraseTrigger cmdrFb = order == EchelonOrder.HoldPosition
                    ? EPhraseTrigger.HoldPosition
                    : (order == EchelonOrder.PushAssault
                        ? EPhraseTrigger.Gogogo
                        : (order == EchelonOrder.MoveToPoint ? EPhraseTrigger.GoForward : EPhraseTrigger.FollowMe));
                bool isMajor = order == EchelonOrder.PushAssault || order == EchelonOrder.RegroupUrgent;
                string wingCat = order == EchelonOrder.HoldPosition ? "Defense" : (order == EchelonOrder.PushAssault ? "Assault" : "Movement");
                if (allHoldFire)
                {
                    for (int i = 0; i < members.Count; i++)
                    {
                        var m = members[i];
                        if (m != null && (appliedMask & (1 << (m.Seat - 1))) != 0)
                        {
                            try { m.Player?.HandsController?.ShowGesture(EInteraction.OkGesture); } catch { }
                        }
                    }
                }
                EmitCommanderOrderFeedback(mainPlayer, gesture, orderKey, cmdrFb, isMajor, wingCat,
                    appliedMask, silent: allHoldFire, fallbackResponder: responder);
            }
        }

        // ===================== PROXIMITY [F] REVIVE & BACKPACK INTERACTION =====================
        private bool focusedDollWasDowned;
        private int focusedDollRemainSec = -1;

        private void TickProximityInteraction(Player mainPlayer)
        {
            if (Time.unscaledTime < nextInteractionCheck)
                return;
            nextInteractionCheck = Time.unscaledTime + 0.12f;

            if (Rescue?.IsPlayerRevivingDoll == true)
            {
                ClearCustomInteractionMenu();
                return;
            }

            if (cachedPlayerOwner == null || cachedPlayerOwner.Player != mainPlayer)
                cachedPlayerOwner = mainPlayer.GetComponentInChildren<EftGamePlayerOwner>(true) ?? mainPlayer.GetComponent<EftGamePlayerOwner>();
            if (cachedPlayerOwner == null || cachedPlayerOwner.AvailableInteractionState == null)
                return;

            // Never override native EFT doors / crates / corpses / switches!
            var currentMenu = cachedPlayerOwner.AvailableInteractionState.Value;
            if (currentMenu != null && !Gfl2Ref.Same(currentMenu, customInteractionMenu))
            {
                focusedDoll = null;
                return;
            }

            EchelonMemberState target = FindLookedAtDoll(mainPlayer, 2.75f);
            if (target == null)
            {
                ClearCustomInteractionMenu();
                return;
            }

            int remSec = target.IsDowned ? Mathf.Max(0, Mathf.CeilToInt(target.BleedoutExpireTime - Time.time)) : -1;
            if (!Gfl2Ref.Same(focusedDoll, target) ||
                currentMenu == null ||
                customInteractionMenu == null ||
                focusedDollWasDowned != target.IsDowned ||
                (target.IsDowned && Mathf.Abs(remSec - focusedDollRemainSec) >= 2))
            {
                focusedDoll = target;
                focusedDollWasDowned = target.IsDowned;
                focusedDollRemainSec = remSec;
                customInteractionMenu = BuildDollInteractionMenu(mainPlayer, cachedPlayerOwner, target, remSec);
                cachedPlayerOwner.AvailableInteractionState.Value = customInteractionMenu;
            }
            // Renew only while the actual F prompt is visible. Expiry covers a
            // missed 120 ms poll without latching the follower after a menu change.
            if (!target.IsDowned && customInteractionMenu != null &&
                Gfl2Ref.Same(cachedPlayerOwner.AvailableInteractionState.Value, customInteractionMenu))
                target.BackpackPromptUntil = Time.unscaledTime + 0.26f;
        }

        private static EchelonMemberState FindLookedAtDoll(Player mainPlayer, float maxDist)
        {
            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            Vector3 origin = cam != null ? cam.transform.position : (mainPlayer.Position + Vector3.up * 1.5f);
            Vector3 fwd = cam != null ? cam.transform.forward : mainPlayer.LookDirection;

            EchelonMemberState best = null;
            float bestScore = float.MaxValue;
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m == null || !m.IsAlive || m.Player == null) continue;
                bool downed = m.IsDowned;
                Vector3 anchor = m.Player.Position + Vector3.up * (downed ? 0.55f : 1.05f);
                Vector3 delta = anchor - origin;
                float d = delta.magnitude;
                float allowDist = downed ? 3.05f : maxDist;
                if (d > allowDist || d < 0.12f) continue;
                float angle = Vector3.Angle(fwd, delta / d);
                float allowAng = downed ? 34f : 25f;
                if (angle > allowAng) continue;
                float score = (downed ? -10f : 0f) + d + angle * 0.05f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = m;
                }
            }
            return best;
        }

        private AvailableInteractionState BuildDollInteractionMenu(Player mainPlayer, EftGamePlayerOwner gpo, EchelonMemberState doll, int remainSec)
        {
            var menu = new AvailableInteractionState
            {
                Actions = new Il2CppSystem.Collections.Generic.List<InteractionAction>(1)
            };

            if (doll.IsDowned)
            {
                menu.Actions.Add(new InteractionAction
                {
                    Name = (ExiliumLanguage.Active ? $"Revive · {ExiliumLanguage.Display(doll.Nickname)} ({Mathf.Max(1, remainSec)}s left)" : $"紧急施救 · {doll.Nickname}（剩余 {Mathf.Max(1, remainSec)}s）"),
                    TargetName = ExiliumLanguage.Display(doll.Nickname),
                    Disabled = false,
                    Action = (Il2CppSystem.Action)(() =>
                    {
                        ClearCustomInteractionMenu();
                        Rescue?.BeginPlayerReviveDoll(mainPlayer, doll);
                    }
                    )
                });
                menu.InitSelected();
                return menu;
            }

            menu.Actions.Add(new InteractionAction
            {
                Name = (ExiliumLanguage.Active ? $"Open raid backpack · {ExiliumLanguage.Display(doll.Nickname)}" : $"调取战局背包 · {doll.Nickname}"),
                TargetName = ExiliumLanguage.Display(doll.Nickname),
                Disabled = false,
                Action = (Il2CppSystem.Action)(() => OpenDollBackpackSafe(mainPlayer, gpo, doll))
            });

            menu.InitSelected();
            return menu;
        }

        private void ClearCustomInteractionMenu()
        {
            focusedDoll = null;
            focusedDollWasDowned = false;
            focusedDollRemainSec = -1;
            if (customInteractionMenu != null)
            {
                if (cachedPlayerOwner?.AvailableInteractionState != null &&
                    Gfl2Ref.Same(cachedPlayerOwner.AvailableInteractionState.Value, customInteractionMenu))
                {
                    cachedPlayerOwner.AvailableInteractionState.Value = null;
                }
                customInteractionMenu = null;
            }
        }

        private void OpenDollBackpackSafe(Player mainPlayer, EftGamePlayerOwner gpo, EchelonMemberState doll)
        {
            try
            {
                ClearCustomInteractionMenu();
                if (mainPlayer == null || gpo == null || doll == null || !doll.IsAlive || doll.IsDowned || doll.Player == null)
                    return;

                var bpSlot = doll.Player.Equipment?.GetSlot(EquipmentSlot.Backpack);
                var backpack = Gfl2Cast.As<CompoundItem>(bpSlot?.ContainedItem);
                if (backpack == null)
                {
                    NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(doll.Nickname)} has no pack equipped." : $"{doll.Nickname} 当前未配发战术携行包"));
                    return;
                }

                if (doll.Player.InventoryController == null || doll.Player.InventoryController.Locked)
                {
                    NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(doll.Nickname)} is reloading or using an item. Try again shortly." : $"{doll.Nickname} 正在执行换弹或使用道具，请稍后再打开携行包"));
                    return;
                }

                // Recursively mark backpack, all nested containers, and all items as searched & known (deduped)
                if (mainPlayer.SearchController is IPlayerSearchController psc)
                {
                    var sc = Gfl2Cast.As<SearchController>(mainPlayer.SearchController);
                    try
                    {
                        if (Gfl2Cast.Is<SearchableItem>(backpack, out var rootSearchable) && (sc == null || !sc.IsSearched(rootSearchable)))
                            psc.SetItemAsSearched(rootSearchable);
                        foreach (var item in backpack.GetAllItems())
                        {
                            if (item == null) continue;
                            if (Gfl2Cast.Is<SearchableItem>(item, out var nestedSearchable) && (sc == null || !sc.IsSearched(nestedSearchable)))
                                psc.SetItemAsSearched(nestedSearchable);
                            if (sc == null || !sc.IsItemKnown(item, item.CurrentAddress))
                                psc.SetItemAsKnown(item, true);
                        }
                    }
                    catch { }
                }

                doll.IsBagOpenByCommander = true;
                EchelonRuntime.EnsureEchelonMovementAuthority(doll.BotOwner, forceResync: true, resetSainDecisions: true, dropSainAds: true);
                try { doll.BotOwner?.ShootData?.EndShoot(); } catch { }
                EchelonRuntime.StopCommandMovement(doll.BotOwner);
                if (SquadInteractiveDirector.Instance != null)
                    SquadInteractiveDirector.Instance.HandleDollBackpackEvent(mainPlayer, doll, opened: true);
                else
                    Banter.PlayDollAcknowledge(doll, EPhraseTrigger.Ready);

                gpo.ShowInventoryScreenLoot(backpack, () =>
                {
                    if (doll != null)
                    {
                        doll.IsBagOpenByCommander = false;
                        try
                        {
                            if (doll.BotOwner != null)
                            {
                                EchelonRuntime.ResetHeavyBleedSupplyCheck(doll.BotOwner);
                                doll.BotOwner.Medecine?.RefreshCurMeds();
                                if (!EchelonRuntime.HasUsableHeavyBleedMedKit(doll.BotOwner.Medecine?.FirstAid))
                                    EchelonRuntime.PromoteBackpackMedsToQuickSlots(doll.BotOwner);
                            }
                        }
                        catch { }
                        SquadInteractiveDirector.Instance?.HandleDollBackpackEvent(mainPlayer, doll, opened: false);
                    }
                }, true);
            }
            catch (Exception e)
            {
                if (doll != null) doll.IsBagOpenByCommander = false;
                Rendering.Plugin.Log?.LogError("[GFL2-Echelon] OpenDollBackpackSafe error: " + e);
            }
        }

        private static bool OnEscortCombatTurnPrefix(BotSteering __instance)
        {
            if (__instance == null || EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                var bot = __instance._owner;
                if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var m) &&
                    Gfl2Ref.Same(bot.Steering, __instance))
                    return !EchelonRuntime.TryApplyCombatTurn(m);
            }
            catch { }
            return true;
        }

        private static bool OnEscortLoseAimPrefix(BotAimingData __instance)
        {
            if (__instance == null || EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                var bot = __instance._owner;
                if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var m))
                    return !EchelonRuntime.KeepCombatAim(m, __instance);
            }
            catch { }
            return true;
        }

        private static void OnLookSensorVisibleSectorPostfix(LookSensor __instance, Vector3 __0, ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal || __result || __instance == null || EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                var bot = __instance._botOwner;
                if (bot == null || !EchelonRuntime.TryGetMemberByBot(bot, out var m) || !m.IsAlive || m.IsDowned) return;
                var eye = __instance.HeadPoint;
                var pos = bot.Position;
                if (!((eye - pos).sqrMagnitude < 9f)) return;
                var delta = __0 - eye;
                float sq = delta.sqrMagnitude;
                float horizSq = delta.x * delta.x + delta.z * delta.z;
                if (!(sq > 0.0001f && sq <= 20.25f && horizSq <= 16f)) return;
                var look = bot.LookDirection;
                float lookSq = look.sqrMagnitude;
                if (!(lookSq > 0.0001f)) return;
                float cosLimit = bot.NightVision?.UsingNow == true ? __instance.VISIBLE_ANGLE_NIGHTVISION :
                    bot.BotLight?.IsEnable == true ? __instance.VISIBLE_ANGLE_LIGHT : __instance.VISIBLE_ANGLE;
                if (Vector3.Dot(look, delta) >= cosLimit * Mathf.Sqrt(lookSq * sq))
                    __result = true;
            }
            catch { }
        }

        private static bool TryBlockNativeCombatNode(BotOwner bot, string stage)
        {
            if (bot == null || !EchelonRuntime.TryGetMemberByBot(bot, out var m)) return false;
            if (m.Order != EchelonOrder.Follow && HasLiveBrainBridge(m, Time.unscaledTime)) return false;
            EchelonContactStats.Note(m, stage);
            return true;
        }

        private static bool OnEscortNativeAimNodePrefix(global::Aiming __instance)
        {
            if (__instance == null || EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                if (TryBlockNativeCombatNode(__instance._owner, "nativeAimSkip")) return false;
            }
            catch { }
            return true;
        }

        private static bool OnEscortNativeShootNodePrefix(global::Shoot __instance)
        {
            if (__instance == null || EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                if (TryBlockNativeCombatNode(__instance._owner, "nativeShootSkip")) return false;
            }
            catch { }
            return true;
        }

        internal void RestoreEscortFacing()
        {
            var members = EchelonRuntime.ActiveMembers;
            float now = Time.time;
            for (int i = 0; i < members.Count; ++i)
            {
                try
                {
                    var m = members[i];
                    if (m == null || (!m.HasAimPoint && now >= m.CueUntil)) continue;
                    var bot = m.BotOwner;
                    if (bot == null || bot.Steering == null ||
                        !EchelonRuntime.TryGetMemberByBot(bot, out var registered) ||
                        !ReferenceEquals(m, registered)) continue;
                    EchelonRuntime.RestoreCombatFacing(m);
                }
                catch { /* A seat can be released between Update and FixedUpdate. */ }
            }
        }

        internal static bool OnRaidThread =>
            activeInstance?.mainThreadId == Thread.CurrentThread.ManagedThreadId;

        private static bool constructingAlliedGroup;

        internal static bool TryGetHostilityOverride(IBotsGroup ownedGroup, IPlayer person, out BotHostilityStatus overrideStatus, out string overrideRule)
        {
            overrideStatus = BotHostilityStatus.Undefined;
            overrideRule = null;
            if (person == null) return false;
            try
            {
                bool isAlliedGroup = constructingAlliedGroup ||
                    (EchelonRuntime.AlliedBotsGroup != null && ownedGroup != null && Gfl2Ref.Same(ownedGroup, EchelonRuntime.AlliedBotsGroup));

                if (isAlliedGroup)
                {
                    var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                    var main = gw?.MainPlayer;
                    if ((main != null && Gfl2Ref.Same(person, main)) || EchelonRuntime.IsProtectedFriendly(person))
                    {
                        overrideStatus = BotHostilityStatus.Ally;
                        overrideRule = "gfl2_echelon_ally";
                        return true;
                    }
                    // The live alliance check above already failed on this call.
                    if (OnRaidThread ? EchelonRuntime.HasNeutralRole(person) :
                        EchelonRuntime.IsForbiddenNeutralTarget(person))
                    {
                        overrideStatus = BotHostilityStatus.Neutral;
                        overrideRule = "gfl2_echelon_neutral";
                        return true;
                    }
                    return false;
                }

                // Non-Allied group: Ghost De-Aggro for downed Commander/Dolls + BTR friendly protection
                if (EchelonRescueSystem.IsActorDowned(person))
                {
                    overrideStatus = BotHostilityStatus.Neutral;
                    overrideRule = "gfl2_downed_deaggro";
                    return true;
                }

                // Only BTR groups need the dynamic friend check. Resolve the group first
                // so ordinary bot pairs do not marshal profile and squad IDs every tick.
                bool onMain = OnRaidThread;
                if (ownedGroup != null && (onMain || EchelonRuntime.IsProtectedFriendly(person)))
                {
                    var concreteGroup = ownedGroup.TryCast<BotsGroup>();
                    if (concreteGroup != null && EchelonRuntime.IsBtrGroup(concreteGroup) &&
                        (!onMain || EchelonRuntime.IsProtectedFriendly(person)))
                    {
                        overrideStatus = BotHostilityStatus.Neutral;
                        overrideRule = "gfl2_btr_friendly";
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool OnEvaluatePlayerHostilityPrefix(
            BotGroupInnerHostilityData botGroupInnerHostilityData,
            PlayerHostilityData playerHostilityData,
            ref HostilityEvaluationResult __result)
        {
            if (botGroupInnerHostilityData == null || playerHostilityData == null) return true;
            if (TryGetHostilityOverride(botGroupInnerHostilityData.OwnedGroup, playerHostilityData.Player, out var st, out var rule))
            {
                __result = new HostilityEvaluationResult(st, rule);
                return false;
            }
            return true;
        }

        private static bool OnEvaluateBotHostilityPrefix(
            BotGroupInnerHostilityData botGroupInnerHostilityData,
            BotHostilityData botHostilityData,
            ref HostilityEvaluationResult __result)
        {
            if (botGroupInnerHostilityData == null || botHostilityData == null) return true;
            if (TryGetHostilityOverride(botGroupInnerHostilityData.OwnedGroup, botHostilityData.Player, out var st, out var rule))
            {
                __result = new HostilityEvaluationResult(st, rule);
                return false;
            }
            return true;
        }

        // EFT 48982 keeps the evaluation by value, updates a copy, then indexes the
        // dictionary named by the original result even if the update returns false.
        // Resolve retention before that copy. A protective prefix always wins.
        private static void OnEvaluatePlayerHostilityPostfix(
            BotGroupInnerHostilityData botGroupInnerHostilityData,
            PlayerHostilityData playerHostilityData,
            ref HostilityEvaluationResult __result, bool __runOriginal)
        {
            if (!__runOriginal || botGroupInnerHostilityData == null || playerHostilityData == null ||
                !CanRetainEvaluatedHostility(__result)) return;
            RetainEvaluatedHostility(botGroupInnerHostilityData, playerHostilityData.Player, ref __result);
        }

        private static void OnEvaluateBotHostilityPostfix(
            BotGroupInnerHostilityData botGroupInnerHostilityData,
            BotHostilityData botHostilityData,
            ref HostilityEvaluationResult __result, bool __runOriginal)
        {
            if (!__runOriginal || botGroupInnerHostilityData == null || botHostilityData == null ||
                !CanRetainEvaluatedHostility(__result)) return;
            RetainEvaluatedHostility(botGroupInnerHostilityData, botHostilityData.Player, ref __result);
        }

        private static bool CanRetainEvaluatedHostility(HostilityEvaluationResult status) =>
            status != null && EchelonRuntime.ActiveMembers.Count != 0 &&
            status.Hostility is BotHostilityStatus.Warn or BotHostilityStatus.Neutral;

        private static void RetainEvaluatedHostility(
            BotGroupInnerHostilityData data, IPlayer player, ref HostilityEvaluationResult result)
        {
            if (player == null) return;
            try
            {
                var group = data.OwnedGroup?.TryCast<BotsGroup>();
                if (group == null) return;
                var next = result.Hostility;
                if (EchelonRuntime.RetainAttacker(group, player, next) || EchelonRuntime.RetainDefender(group, player, next))
                    // Evaluation wrappers may be shared by the interop adapter. Replace, never mutate.
                    result = new HostilityEvaluationResult(BotHostilityStatus.Enemy, "gfl2_retain_hostile");
            }
            catch { } // A despawning group must not interrupt EFT's hostility sweep.
        }

        private static bool ShouldBlockVanillaBrainMove(BotMover mover, Vector3 targetPos, bool isDestination = true)
        {
            if (mover == null || EchelonRuntime.ActiveMembers.Count == 0)
                return false;
            try
            {
                var bot = mover._owner;
                if (bot == null || Gfl2Ref.Same(bot, EchelonRuntime.MovementIssuer) ||
                    !EchelonRuntime.TryGetMemberByBot(bot, out var m) || !m.IsAlive)
                    return false;

                if (m.CommanderResponseFrame == Time.frameCount || EchelonRuntime.EmergencyRegroupPending(m)) return true;
                // Follow routes are issued only by our per-seat MovementIssuer above.
                // A local engagement grant or live bridge must not allow a second chase.
                if (m.Order == EchelonOrder.Follow && (isDestination || OwnsFollowRoute501(m, mover, Time.frameCount)))
                    return true;
                return !HasLiveBrainBridge(m, Time.unscaledTime) && !AllowsCombatMovement(m, targetPos, isDestination);
            }
            catch { }
            return false;
        }

        // A local engagement grant can coexist with a short escort-authored
        // route. An outside Stop or sprint toggle must not undo that leg. EFT
        // may run before the next seat tick, but never extend a stale grant.
        private static bool OwnsFollowRoute501(EchelonMemberState m, BotMover mover, int frame)
        {
            if (unchecked((uint)(frame - m.Cycle.Frame)) > 1u ||
                m.Cycle.Layer is not (EscortLayer501.LocalCombat or EscortLayer501.CombatOrder or
                    EscortLayer501.Pursuit or EscortLayer501.Response or EscortLayer501.Formation or EscortLayer501.Search) ||
                m.Feedback.MoveId == 0 ||
                m.Feedback.Movement is not (EchelonFeedback501.MoveStage.Accepted or EchelonFeedback501.MoveStage.Advancing))
                return false;
            return !m.IsDowned && !m.HoldFire && !m.HasUrgentRescueTask && !m.IsBagOpenByCommander &&
                m.TacticalAction == EchelonTacticalActionType.None &&
                m.CombatOrder != EchelonCombatOrderType.SuppressPoint &&
                (m.Cycle.Layer != EscortLayer501.CombatOrder ||
                    (m.CombatOrder == EchelonCombatOrderType.FocusFire && Time.time < m.CombatOrderUntil)) &&
                mover != null && mover.HasPathAndNoComplete && !mover.Pause &&
                m.BotOwner?.DoorOpener?.Interacting != true && m.BotOwner?.Medecine?.Using != true;
        }

        private static bool ShouldBlockResponseSprint(BotOwner bot)
        {
            if (bot == null || EchelonRuntime.ActiveMembers.Count == 0 || Gfl2Ref.Same(bot, EchelonRuntime.MovementIssuer))
                return false;
            try
            {
                if (!EchelonRuntime.TryGetMemberByBot(bot, out var m) || !m.IsAlive) return false;
                int frame = Time.frameCount;
                if (m.CommanderResponseFrame == frame || m.AimPostureFrame == frame ||
                    EchelonRuntime.EmergencyRegroupPending(m) ||
                    (m.Order == EchelonOrder.Follow && OwnsFollowRoute501(m, bot.Mover, frame))) return true;

                // EFT can request a sprint before this seat's next tick. TryEmergencyRegroup
                // stamps every seat at tick entry. Never renew a previous aim from this hook.
                int previous = frame - 1;
                if (frame > 0 && m.EmergencyRegroupCheckedFrame == previous && !m.HoldFire && !m.IsDowned &&
                    !m.HasUrgentRescueTask && !m.LeashRecallActive && !m.AssaultPerimeterRecallActive &&
                    Time.time >= m.UrgentRegroupUntil && bot.Medecine?.Using != true)
                {
                    if (m.CommanderResponseFrame == previous) return true;
                    if (Time.time < m.CueUntil && m.CommandIssuedTime <= m.CueUntil - 0.1801f) return true;
                    if (m.Order == EchelonOrder.Follow && m.Lock == EchelonLock.None && m.PursuedEnemy != null &&
                        (m.AimPostureFrame == previous || m.PursuitMove.Active || m.ReturningFromPursuit))
                        return true;
                }
                if (frame <= 0 || m.EmergencyRegroupCheckedFrame != previous || m.AimPostureFrame != previous ||
                    m.LastAimUpdateFrame != previous || !m.HasAimPoint || m.TrackingEnemy == null ||
                    (EchelonRuntime.BigBrainBridgeActive && m.LastBigBrainPollTime == Time.unscaledTime) ||
                    m.HoldFire || m.ReturnFire || m.Lock != EchelonLock.None || m.CommandIssuedTime >= Time.time ||
                    m.CombatOrder != EchelonCombatOrderType.None || m.GrenadeBusyUntil > Time.time ||
                    m.GrenadeAnimUntil > Time.time || m.MeleeChargeUntil > Time.time || !CanTransferMovement(m))
                    return false;
                float pointSq = m.LastAimPoint.sqrMagnitude;
                if (!(pointSq > 0.01f && pointSq < float.MaxValue)) return false;

                if (m.Order == EchelonOrder.Follow)
                {
                    // A stationary close contact still permits a new route. Any departure
                    // or an expired/revoked combat grant immediately releases the sprint.
                    if (m.CombatMovementFrame != previous || m.PursuingCommander || m.FollowingDeparture ||
                        m.ClosingFormationGap || m.WaitingForFollowSlot || !AllowsCombatMovement(m, default, false) ||
                        m.Commander.Physical?.Sprinting != false || !(m.Commander.Velocity.sqrMagnitude <= 0.01f))
                        return false;
                }
                else
                {
                    if (!m.WaypointAnchorReached ||
                        (m.Order != EchelonOrder.HoldPosition && m.Order != EchelonOrder.MoveToPoint)) return false;
                    var anchor = m.Order == EchelonOrder.HoldPosition ? m.HoldAnchor : m.TacticalWaypoint;
                    if (!((m.Player.Position - anchor).sqrMagnitude <= 2.45f * 2.45f)) return false;
                }

                var target = m.TrackingEnemy;
                if (!Gfl2Ref.Same(bot.Memory?.GoalEnemy, target) || !target.IsVisible || !target.CanShoot ||
                    bot.Mover?.HasPathAndNoComplete != false || m.Player.Physical?.Sprinting != false ||
                    !(m.Player.Velocity.sqrMagnitude <= 0.01f) || bot.Medecine?.Using == true) return false;
                var person = target.Person;
                return person?.HealthController?.IsAlive == true && !EchelonRuntime.IsPlayerDowned(person) &&
                    !EchelonRuntime.IsForbiddenNeutralTarget(person) && bot.BotsGroup?.IsAlly(person) == false;
            }
            catch { return false; }
        }

        private static bool OnBotMoverGoToPointPosPrefix(BotMover __instance, Vector3 pos, ref NavMeshPathStatus __result)
        {
            if (ShouldBlockVanillaBrainMove(__instance, pos))
            {
                __result = NavMeshPathStatus.PathComplete;
                return false;
            }
            return true;
        }

        private static bool OnBotMoverGoToPointNavPrefix(BotMover __instance, CustomNavigationPoint targetPoint, ref NavMeshPathStatus __result)
        {
            Vector3 pos = targetPoint != null ? targetPoint.Position : Vector3.zero;
            if (ShouldBlockVanillaBrainMove(__instance, pos))
            {
                __result = NavMeshPathStatus.PathComplete;
                return false;
            }
            return true;
        }

        private static bool OnBotMoverStopPrefix(BotMover __instance)
        {
            if (__instance == null) return true;
            var bot = __instance._owner;
            return bot == null || !ShouldBlockVanillaBrainMove(__instance, bot.Position, isDestination: false);
        }

        private static bool OnBotOwnerSprintPrefix(BotOwner __instance, bool val)
        {
            if (val) return !ShouldBlockResponseSprint(__instance);
            if (__instance == null || val) return true;
            return !ShouldBlockVanillaBrainMove(__instance.Mover, __instance.Position, isDestination: false);
        }

        private static void OnHostilityUpdatePrefix(BotGroupHostility __instance, IPlayer player, HostilityEvaluationResult status, out bool __state)
        {
            // Observe only for the mirror. Never skip or rewrite the caller's collection update.
            __state = player != null && status?.Hostility == BotHostilityStatus.Enemy &&
                      __instance?.OwnedGroup?.IsEnemy(player) == true;
        }

        private static void OnHostilityUpdatePostfix(BotGroupHostility __instance, IPlayer player, HostilityEvaluationResult status, bool __result, bool __state)
        {
            if (__instance == null || player == null || status == null || status.Hostility != BotHostilityStatus.Enemy)
                return;
            var grp = __instance.OwnedGroup;
            if (grp == null) return;
            // These inputs are passed by value. The mirror rejects either case
            // unconditionally. Avoid converting Rule for a discarded notification.
            if (!__result || __state) return;
            string rule = status.Rule ?? string.Empty;
            var cause = (rule.IndexOf("init", StringComparison.OrdinalIgnoreCase) >= 0 || rule.IndexOf("default", StringComparison.OrdinalIgnoreCase) >= 0)
                ? EBotEnemyCause.initial
                : EBotEnemyCause.byKill;
            OnBotsGroupAddEnemyPostfix(grp, player, cause, __result, __state);
        }

        // ===================== HARMONY PATCHES: ALLIANCE & LOOT EXTRACTION =====================
        private static bool OnBotsGroupAddEnemyPrefix(BotsGroup __instance, IPlayer person, ref bool __result, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance == null || person == null)
                    return true;

                // Ghost De-Aggro: hostile groups must NEVER re-acquire aggro onto a downed Commander or downed Doll!
                if (!Gfl2Ref.Same(__instance, EchelonRuntime.AlliedBotsGroup) && EchelonRescueSystem.IsActorDowned(person))
                {
                    __result = false;
                    return false;
                }

                // BTR (Sakura / Truck-Senpai) must NEVER add the Commander, human teammates, or escort units as enemies!
                if (!Gfl2Ref.Same(__instance, EchelonRuntime.AlliedBotsGroup) &&
                    EchelonRuntime.IsProtectedFriendly(person) &&
                    EchelonRuntime.IsBtrGroup(__instance))
                {
                    __result = false;
                    return false;
                }

                if (EchelonRuntime.AlliedBotsGroup != null && Gfl2Ref.Same(__instance, EchelonRuntime.AlliedBotsGroup))
                {
                    // Our AlliedBotsGroup must NEVER add Commander, human teammates, other Dolls/MCS escorts, or neutral Santa/BTR as enemies!
                    if (EchelonRuntime.IsForbiddenNeutralTarget(person))
                    {
                        __result = false;
                        return false;
                    }
                }

                __state = __instance.IsEnemy(person);
            }
            catch { }
            return true;
        }

        private static void OnBotsGroupAddEnemyPostfix(BotsGroup __instance, IPlayer person, EBotEnemyCause cause, bool __result, bool __state)
        {
            // Only mirror newly-accepted hostility! Rejected calls (e.g. downed target, DSP neutral Zryachiy,
            // USE_ADD_TO_ENEMY_VALIDATION, BTR) and already-registered duplicates must NEVER fan out.
            if (EscortMirror.Forwarding || !__result || __state) return;
            try
            {
                if (__instance == null || person == null || EchelonRuntime.AlliedBotsGroup == null)
                    return;
                if (Gfl2Ref.Same(__instance, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(__instance))
                    return;
                if (!__instance.IsEnemy(person))
                    return;

                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                if (main == null) return;

                // Only mirror hostility directed at Commander, verified same-squad co-op humans, or our Dolls.
                bool isSameSquadHuman = !person.IsAI &&
                                        !string.IsNullOrEmpty(main.GroupId) &&
                                        string.Equals(person.GroupId, main.GroupId, StringComparison.Ordinal);
                bool aggroedOurSide = Gfl2Ref.Same(person, main) || isSameSquadHuman || EchelonRuntime.IsEchelonProfile(person.ProfileId);
                if (!aggroedOurSide) return;

                var members = EchelonRuntime.ActiveMembers;
                BotOwner reporter = null;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.Player != null && m.IsAlive && !m.IsDowned)
                    {
                        if (reporter == null) reporter = m.BotOwner;
                        if (Gfl2Ref.Same(m.Player, person) || __instance.IsEnemy(m.Player))
                            continue;
                        EscortMirror.Forwarding = true;
                        try { __instance.AddEnemy(m.Player, EBotEnemyCause.addCauseGroup); }
                        finally { EscortMirror.Forwarding = false; }
                    }
                }

                // Only actively report hostile positions when triggered by a real combat/alert cause (NOT map-wide spawn init!)
                // AND the hostile is within 45m — prevents Dolls from receiving wallhack aggro onto freshly spawned bots across the map!
                bool activeCombatCause =
                    cause == EBotEnemyCause.byKill ||
                    cause == EBotEnemyCause.followGetHit ||
                    cause == EBotEnemyCause.warn ||
                    cause == EBotEnemyCause.callBot ||
                    cause == EBotEnemyCause.callForHelp1 ||
                    cause == EBotEnemyCause.callForHelp2 ||
                    cause == EBotEnemyCause.zryachiyLogic ||
                    cause == EBotEnemyCause.pmcBossKill ||
                    cause == EBotEnemyCause.tagillaFindENemy ||
                    cause == EBotEnemyCause.tagillaAlarm ||
                    cause == EBotEnemyCause.attackBTR;

                Vector3 cmdPos = main.Position;
                for (int mIdx = 0; mIdx < __instance.MembersCount; mIdx++)
                {
                    var hostileBot = __instance.Member(mIdx);
                    var hostilePlayer = hostileBot?.GetPlayer;
                    if (hostilePlayer != null && !EchelonRuntime.IsForbiddenNeutralTarget(hostilePlayer))
                    {
                        if (!EchelonRuntime.AlliedBotsGroup.IsEnemy(hostilePlayer))
                        {
                            EscortMirror.Forwarding = true;
                            try { EchelonRuntime.AlliedBotsGroup.AddEnemy(hostilePlayer, cause); }
                            finally { EscortMirror.Forwarding = false; }
                        }
                        if (activeCombatCause && reporter != null &&
                            ((hostilePlayer.Position - cmdPos).sqrMagnitude <= 45f * 45f ||
                             (hostilePlayer.Position - reporter.Position).sqrMagnitude <= 45f * 45f))
                        {
                            try { EchelonRuntime.AlliedBotsGroup.ReportAboutEnemy(hostilePlayer, EEnemyPartVisibleType.Sence, reporter); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static class EscortMirror
        {
            [ThreadStatic] internal static bool Forwarding;
        }

        private static void PreferDefenderPrefix(ref EnemyInfo __0)
        {
            if (__0 != null && EchelonRuntime.IsBtrBot(__0.Owner) && EchelonRuntime.IsProtectedFriendly(__0.Person))
            {
                __0 = null;
                return;
            }
            __0 = EchelonRuntime.PreferVisibleDefender(__0);
        }

        private void InstallBtrFriendlyProtectionPatches()
        {
            try
            {
                var skipPlayer = new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBtrProtectedPlayerSkipPrefix));
                var skipIPlayer = new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBtrProtectedIPlayerSkipPrefix));

                var btrHit = AccessTools.DeclaredMethod(typeof(EFT.Vehicle.BTRVehicle), nameof(EFT.Vehicle.BTRVehicle.HitFromPlayer), new[] { typeof(Player) });
                if (btrHit != null) harmony.Patch(btrHit, prefix: skipPlayer);

                var btrBlacklist = AccessTools.DeclaredMethod(typeof(EFT.Vehicle.BTRVehicle), nameof(EFT.Vehicle.BTRVehicle.AddPlayerToBlackList), new[] { typeof(Player) });
                if (btrBlacklist != null) harmony.Patch(btrBlacklist, prefix: skipPlayer);

                var btrBetrayer = AccessTools.DeclaredMethod(typeof(BotBTRService), nameof(BotBTRService.AddBetrayer), new[] { typeof(Player) });
                if (btrBetrayer != null) harmony.Patch(btrBetrayer, prefix: skipPlayer);


                var btrBeingHit = AccessTools.DeclaredMethod(typeof(ShooterBTRLayersStrategy), nameof(ShooterBTRLayersStrategy.ProcessBTRBeingHit), new[] { typeof(IPlayer) });
                if (btrBeingHit != null) harmony.Patch(btrBeingHit, prefix: skipIPlayer);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] BTR friendly protection patch warning: " + e.GetBaseException().Message);
            }
        }

        private static bool OnBtrProtectedPlayerSkipPrefix(Player __0)
        {
            try
            {
                if (__0 != null && EchelonRuntime.IsProtectedFriendly(__0))
                    return false;
            }
            catch { }
            return true;
        }

        private static bool OnBtrProtectedIPlayerSkipPrefix(IPlayer __0)
        {
            try
            {
                if (__0 != null && EchelonRuntime.IsProtectedFriendly(__0))
                    return false;
            }
            catch { }
            return true;
        }

        private void InstallZryachiyDspProtectionPatch()
        {
            try
            {
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Zryachiy DSP protection patch warning: " + e.GetBaseException().Message);
            }
        }

        private static void OnBossZryachiyHaveCardPostfix(IPlayer __0, ref bool __result)
        {
            if (__result || __0 == null) return;
            try
            {
                if (EchelonRuntime.TryGetMember(__0.ProfileId, out var m) &&
                    m?.Commander != null && !Gfl2Ref.Same(m.Commander, __0))
                {
                    var tx = m.Commander.FindRadioTransmitter();
                    if (tx?.Handler != null && tx.Handler.Status == RadioTransmitterStatus.Green)
                        __result = true;
                }
            }
            catch { }
        }

        private static void OnLocalCommanderAggressorPostfix(LocalPlayer __instance, DamageInfo __0)
        {
            if (__instance != null && Gfl2Ref.Same(__instance, DemoRoleSkills.Commander))
                EchelonRuntime.NoteCommanderFire(__instance, __0);
        }

        private static void OnPlayerManageAggressorPostfix(Player __instance, DamageInfo damageInfo)
        {
            try
            {
                if (__instance == null) return;
                // A bleeding tick can retain the original aggressor. It is not a new
                // attack and must not renew the squad alert or the escort's quiet time.
                if (damageInfo == null || DamageHelper.IsBleeding(damageInfo.DamageType)) return;
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                if (main == null) return;
                if (Gfl2Ref.Same(__instance, main))
                {
                    EchelonRuntime.NoteCommanderFire(__instance, damageInfo);
                    return;
                }
                EchelonRuntime.NoteSquadHit501(__instance, damageInfo);
            }
            catch { }
        }

        // ===================== ESCORT KILL QUEST CREDIT + NON-BOSS FAIL SHIELD =====================
        private static bool IsBossVictimRole(WildSpawnType role)
        {
            try
            {
                if (WildSpawnTypeExtension.IsBoss(role) || WildSpawnTypeExtension.CountAsBossForStatistics(role))
                    return true;
            }
            catch { }
            return role == WildSpawnType.followerBigPipe ||
                   role == WildSpawnType.followerBirdEye ||
                   role == WildSpawnType.bossPartisan ||
                   role == WildSpawnType.bossZryachiy;
        }

        private static bool IsQuestFailCounter(TaskConditionCounter counter)
        {
            if (counter?.Template == null) return false;
            if (Gfl2Cast.Is<Quest>(counter.Conditional, out var quest) && quest.Conditions != null)
            {
                if (quest.Conditions.TryGetValue(EQuestStatus.Fail, out var failList) && failList != null)
                    return failList.Contains(counter.Template);
            }
            return false;
        }

        private static bool OnConditionCounterTestPrefix(TaskConditionCounter counter, out int __state)
        {
            __state = -1;
            if (!inEscortKillCreditScope || counter == null)
                return true;

            try
            {
                // Rule: Escort kills NEVER trigger quest Fail conditions unless the victim is a Boss!
                if (!escortKillVictimIsBoss && IsQuestFailCounter(counter))
                    return false;

                __state = counter.Value;
            }
            catch { }
            return true;
        }

        private static void OnConditionCounterTestPostfix(TaskConditionCounter counter, int __state)
        {
            if (!inEscortKillCreditScope || __state <= 0 || counter == null)
                return;

            try
            {
                // Prevent an escort's weapon/stance mismatch from wiping out the Commander's own streak progress!
                if (counter.Value == 0 &&
                    Gfl2Cast.Is<ConditionCounterCreator>(counter.Template, out var ccc) &&
                    ccc.isResetOnConditionFailed &&
                    !IsQuestFailCounter(counter))
                {
                    counter.Value = __state;
                }
            }
            catch { }
        }

        private static void OnPlayerKilledByAggressorPostfix(
            Player __instance,
            IPlayer aggressor,
            DamageInfo damageInfo,
            EBodyPart bodyPart,
            EDamageType lethalDamageType)
        {
            try
            {
                var mgr = activeInstance;
                if (mgr == null || __instance == null || aggressor == null)
                    return;
                if (!EchelonRuntime.IsEchelonProfile(aggressor.ProfileId))
                    return;

                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var mainPlayer = gw?.MainPlayer;
                if (mainPlayer == null || mainPlayer.StatisticsManager == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
                    return;
                if (Gfl2Ref.Same(__instance, mainPlayer) || EchelonRuntime.IsProtectedFriendly(__instance))
                    return;

                string victimPid = __instance.ProfileId ?? "";
                if (!string.IsNullOrEmpty(victimPid) && !mgr.creditedKillVictimIds.Add(victimPid))
                    return;

                var victimProfile = __instance.Profile;
                var victimInfo = victimProfile?.Info;
                var victimSettings = victimInfo?.Settings;
                EPlayerSide victimSide = victimInfo != null ? victimInfo.Side : __instance.Side;
                WildSpawnType victimRole = victimSettings != null ? victimSettings.Role : WildSpawnType.assault;
                bool isBoss = IsBossVictimRole(victimRole);

                float distance = Vector3.Distance(aggressor.Position, __instance.Position);
                int hour = __instance.CurrentHour;
                var equippedTpls = __instance.Inventory?.EquippedInSlotsTemplateIds ?? new Il2CppSystem.Collections.Generic.List<string>();
                HealthEffects victimEffects = __instance.HealthController?.BodyPartEffects;

                // Merge Commander + Escort trigger zones so zone-based kill quests count seamlessly!
                var mergedZones = new List<string>(8);
                if (mainPlayer.TriggerZones != null)
                {
                    for (int i = 0; i < mainPlayer.TriggerZones.Count; i++)
                    {
                        string z = mainPlayer.TriggerZones[i];
                        if (!string.IsNullOrEmpty(z) && !mergedZones.Contains(z))
                            mergedZones.Add(z);
                    }
                }
                var aggPlayer = Gfl2Cast.As<Player>(aggressor) ?? (!string.IsNullOrEmpty(aggressor.ProfileId) ? gw.GetAlivePlayerByProfileID(aggressor.ProfileId) : null);
                if (aggPlayer?.TriggerZones != null)
                {
                    for (int i = 0; i < aggPlayer.TriggerZones.Count; i++)
                    {
                        string z = aggPlayer.TriggerZones[i];
                        if (!string.IsNullOrEmpty(z) && !mergedZones.Contains(z))
                            mergedZones.Add(z);
                    }
                }
                if (__instance.TriggerZones != null)
                {
                    for (int i = 0; i < __instance.TriggerZones.Count; i++)
                    {
                        string z = __instance.TriggerZones[i];
                        if (!string.IsNullOrEmpty(z) && !mergedZones.Contains(z))
                            mergedZones.Add(z);
                    }
                }

                if (damageInfo.Weapon == null && aggPlayer?.HandsController?.Item != null)
                    damageInfo.Weapon = aggPlayer.HandsController.Item;

                // Guard Lightkeeper standing against accidental non-Boss escort kills (e.g. Make Amends / Getting Acquainted)
                double? savedLkStanding = null;
                Profile.TraderInfo lkTrader = null;
                if (!isBoss && mainPlayer.Profile?.TradersInfo != null &&
                    mainPlayer.Profile.TradersInfo.TryGetValue(LightkeeperTraderId, out lkTrader) && lkTrader != null)
                {
                    savedLkStanding = lkTrader.Standing;
                }

                inEscortKillCreditScope = true;
                escortKillVictimIsBoss = isBoss;
                try
                {
                    mainPlayer.StatisticsManager.OnEnemyKill(
                        damageInfo,
                        lethalDamageType,
                        bodyPart,
                        victimSide,
                        victimRole,
                        victimProfile?.AccountId ?? "",
                        victimPid,
                        victimProfile?.Nickname ?? "",
                        victimInfo?.GroupId ?? "",
                        victimInfo?.Level ?? 1,
                        victimSettings?.Experience ?? 0,
                        distance,
                        hour,
                        equippedTpls,
                        victimEffects,
                        WardrobeIl2CppCompat.ToIl2CppList(mergedZones),
                        false,
                        __instance.IsAI,
                        new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(0));
                }
                finally
                {
                    inEscortKillCreditScope = false;
                    escortKillVictimIsBoss = false;
                    if (!isBoss && savedLkStanding.HasValue && lkTrader != null && lkTrader.Standing < savedLkStanding.Value)
                    {
                        try { lkTrader.SetStanding(savedLkStanding.Value); } catch { }
                    }
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Escort kill credit hook warning: " + e.Message);
            }
        }

        private static void OnLocalGameStopPrefix(string profileId, ExitStatus exitStatus)
        {
            try
            {
                activeInstance?.TrySettleCarriedLootBeforeStop(profileId, exitStatus);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogError("[GFL2-Echelon] Loot settlement guard caught exception: " + e);
            }
        }

        private static void OnPlayerGameSessionEndPrefix(Player __instance, ExitStatus exitStatus)
        {
            try
            {
                if (__instance == null) return;
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (gw?.MainPlayer == null || !Gfl2Ref.Same(__instance, gw.MainPlayer))
                    return;
                activeInstance?.TrySettleCarriedLootBeforeStop(__instance.ProfileId, exitStatus);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogError("[GFL2-Echelon] SessionEnd loot settlement guard caught exception: " + e);
            }
        }

        private void TrySettleCarriedLootBeforeStop(string stoppingProfileId, ExitStatus status)
        {
            if (EchelonRuntime.LootSettledForCurrentRaid)
                return;

            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = gw?.MainPlayer;
            if (main != null && !string.IsNullOrEmpty(stoppingProfileId) && main.ProfileId != stoppingProfileId)
                return;

            bool extracted = status == ExitStatus.Survived || status == ExitStatus.Runner || status == ExitStatus.Transit;
            string carriedItemsJson = "";
            string[] carrierNamesArr = Array.Empty<string>();
            string raidId = string.IsNullOrEmpty(EchelonRuntime.CurrentRaidId) ? Guid.NewGuid().ToString("N") : EchelonRuntime.CurrentRaidId;

            if (EchelonRuntime.ActiveMembers.Count > 0)
            {
                var itemFactory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;

                // Collect every Item ID currently on Commander (including Secure Container!) to guarantee 0 duplication!
                var commanderItemIds = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var equipment = main?.Inventory?.Equipment;
                    // Do not settle against an incomplete player inventory. Leave
                    // the other shutdown hook free to retry the same raid.
                    if (extracted && (equipment == null || itemFactory == null))
                    {
                        WarnLootOnce(ref lastInventoryWarning, "Deferring loot settlement, player inventory or item factory unavailable.");
                        return;
                    }
                    if (equipment != null)
                    {
                        foreach (var ci in equipment.GetAllItems())
                        {
                            if (ci != null && !string.IsNullOrEmpty(ci.Id))
                                commanderItemIds.Add(ci.Id);
                            else if (extracted)
                            {
                                WarnLootOnce(ref lastInventoryWarning, "Deferring loot settlement, incomplete player item IDs.");
                                return;
                            }
                        }
                    }
                }
                catch (Exception error)
                {
                    if (extracted)
                    {
                        WarnLootOnce(ref lastInventoryWarning, "Deferring loot settlement, player inventory unavailable: " + error.Message);
                        return;
                    }
                }

                bool allowDowned = EchelonSettings.Current.RecoverLootFromDownedDolls;
                var members = EchelonRuntime.ActiveMembers;
                // A loadout item can move to another seat. Include even downed
                // members and unavailable bags before considering the first drop.
                var excluded = new HashSet<string>(commanderItemIds, StringComparer.Ordinal);
                foreach (var member in members)
                {
                    if (member == null) continue;
                    excluded.UnionWith(member.InitialItemIds);
                    excluded.UnionWith(member.PersistentPackItemIds);
                }
                var carriedItems = new List<JsonType.FlatItem>();
                void AddLoot(Item item) => AppendCarriedTree(itemFactory, item, excluded, carriedItems);
                var carrierNames = new List<string>();
                var packReports = new List<DollPackRaidReportPayload>(members.Count);

                void CollectCarriedItems(EchelonMemberState m)
                {
                    bool dollSurvived = m.IsAlive && !m.IsDowned;
                    var survivingPackRoots = new List<Item>();

                    if (m.Player != null && (m.IsAlive || allowDowned))
                    {
                        var seenIds = new HashSet<string>(StringComparer.Ordinal);
                        var gear = m.Player.Equipment;
                        if (gear == null) throw new InvalidOperationException("Escorted player's equipment is not available.");
                        var bp = Gfl2Cast.As<CompoundItem>(gear?.GetSlot(EquipmentSlot.Backpack)?.ContainedItem);
                        if (bp?.Grids != null)
                        {
                            foreach (var grid in bp.Grids)
                            {
                                if (grid?.Items == null) continue;
                                foreach (var topItem in grid.Items)
                                {
                                    if (topItem == null || commanderItemIds.Contains(topItem.Id) || !seenIds.Add(topItem.Id))
                                        continue;
                                    if (m.PersistentPackItemIds.Contains(topItem.Id))
                                    {
                                        if (extracted && (dollSurvived || allowDowned))
                                            survivingPackRoots.Add(topItem);
                                        continue;
                                    }
                                    if (extracted && !m.InitialItemIds.Contains(topItem.Id))
                                        AddLoot(topItem);
                                }
                            }
                        }

                        // Recover surviving persistent-pack or backpack-promoted meds from TacticalVest / Pockets
                        // so PromoteBackpackMedsToQuickSlots never causes permanent item loss on extraction.
                        if (m.PersistentPackItemIds.Count > 0 || m.PromotedFromBackpackItemIds.Count > 0)
                        {
                            var quickSlots = new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets };
                            for (int sIdx = 0; sIdx < quickSlots.Length; sIdx++)
                            {
                                var container = Gfl2Cast.As<CompoundItem>(gear?.GetSlot(quickSlots[sIdx])?.ContainedItem);
                                if (container?.Grids == null) continue;
                                foreach (var grid in container.Grids)
                                {
                                    if (grid?.Items == null) continue;
                                    foreach (var topItem in grid.Items)
                                    {
                                        if (topItem == null || commanderItemIds.Contains(topItem.Id) || !seenIds.Add(topItem.Id))
                                            continue;
                                        if (m.PersistentPackItemIds.Contains(topItem.Id))
                                        {
                                            if (extracted && (dollSurvived || allowDowned))
                                                survivingPackRoots.Add(topItem);
                                            continue;
                                        }
                                        if (extracted && m.PromotedFromBackpackItemIds.Contains(topItem.Id) &&
                                            !m.InitialItemIds.Contains(topItem.Id))
                                            AddLoot(topItem);
                                    }
                                }
                            }
                        }
                    }

                    string survivingJson = "[]";
                    if (itemFactory != null && survivingPackRoots.Count > 0)
                    {
                        var flatPack = itemFactory.TreeToFlatItems(WardrobeIl2CppCompat.ToIl2CppList(survivingPackRoots).Cast<Il2CppSystem.Collections.Generic.IEnumerable<Item>>());
                        if (flatPack != null && flatPack.Length > 0)
                            survivingJson = SPT.Common.Utils.Json.Serialize(flatPack);
                    }
                    if (!string.IsNullOrEmpty(m.DollId))
                    {
                        packReports.Add(new DollPackRaidReportPayload
                        {
                            dollId = m.DollId,
                            survived = dollSurvived || allowDowned,
                            survivingItemsJson = survivingJson
                        });
                    }
                }

                for (int i = 0; i < members.Count; i++)
                {
                    var member = members[i];
                    if (member == null) continue;
                    int before = carriedItems.Count;
                    // One immediate reread for a transient slot or enumeration error.
                    // The raid-wide ID set already owns any earlier successful items.
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        try
                        {
                            CollectCarriedItems(member);
                            break;
                        }
                        catch (Exception error)
                        {
                            if (attempt == 1)
                                Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Seat {member.Seat} loot scan interrupted: {error.Message}");
                        }
                    }
                    if (carriedItems.Count > before) carrierNames.Add(member.Nickname);
                }


                if (extracted && itemFactory != null && carriedItems.Count > 0)
                {
                    var flatItems = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<JsonType.FlatItem>(carriedItems.ToArray());
                    if (flatItems != null && flatItems.Length > 0)
                    {
                        carriedItemsJson = SPT.Common.Utils.Json.Serialize(flatItems);
                        carrierNamesArr = carrierNames.ToArray();
                    }
                }
            }

            // If ExiliumProgression unified AAR handler is present, hand off carried loot for single-mail consolidation
            var unifiedHandler = EchelonRuntime.UnifiedAfterActionHandler;
            if (unifiedHandler != null)
            {
                EchelonRuntime.LootSettledForCurrentRaid = true;
                try
                {
                    if (unifiedHandler(stoppingProfileId, status, carriedItemsJson, carrierNamesArr))
                        return;
                }
                catch (Exception ex)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] UnifiedAfterActionHandler error, falling back to legacy settle-loot: " + ex.Message);
                }
            }

            if (!extracted || EchelonRuntime.ActiveMembers.Count == 0 || string.IsNullOrEmpty(carriedItemsJson))
                return;

            EchelonRuntime.LootSettledForCurrentRaid = true;
            var settleReq = new EchelonSettlePayload
            {
                protocol = 1,
                raidId = raidId,
                escortNames = carrierNamesArr,
                itemsJson = carriedItemsJson
            };
            if (ExiliumLanguage.Active)
            {
                settleReq.englishMail = true;
                settleReq.escortNames = carrierNamesArr.Select(ExiliumLanguage.Display).ToArray();
            }

            // Submit before teardown. The SPT client already retries transport failures.
            string response;
            try
            {
                response = RequestHandler.PostJson("/character-appearance/v1/echelon/settle-loot", JsonConvert.SerializeObject(settleReq));
            }
            catch (Exception)
            {
                // Neither the exception nor an error body is safe to log verbatim.
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] settle-loot request failed. Delivery unconfirmed.");
                return;
            }
            string issue = LootSettlementIssue50(response);
            if (issue != null)
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] settle-loot " + issue + ". Delivery unconfirmed.");
        }

        private static string LootSettlementIssue50(string response)
        {
            if (string.IsNullOrWhiteSpace(response)) return "empty response";
            JObject receipt;
            try { receipt = JObject.Parse(response); }
            catch (Newtonsoft.Json.JsonException) { return "invalid JSON"; }

            var error = receipt["error"];
            if (error != null && error.Type != JTokenType.Null && !string.IsNullOrWhiteSpace(error.ToString()))
                return "server error";
            // Earlier servers reserve a raid ID before sending mail. A duplicate
            // alone therefore cannot prove delivery or justify a fresh submission.
            var duplicate = receipt["duplicate"];
            if (duplicate?.Type == JTokenType.Boolean && (bool)duplicate) return "duplicate request";
            var protocol = receipt["protocol"];
            var count = receipt["count"];
            if ((duplicate != null && duplicate.Type != JTokenType.Boolean) ||
                protocol?.Type != JTokenType.Integer || protocol.ToString() != "1" ||
                count?.Type != JTokenType.Integer || !int.TryParse(count.ToString(), out int delivered) || delivered < 0)
                return "unexpected response";
            return delivered == 0 ? "zero items" : null;
        }

        private string lastInventoryWarning, lastAssemblyWarning;

        private static void WarnLootOnce(ref string lastRaid, string message)
        {
            string raid = EchelonRuntime.CurrentRaidId ?? "";
            if (lastRaid == raid) return;
            lastRaid = raid;
            Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] " + message);
        }

        // An item in a bag grid is independent. A magazine, cartridge or weapon
        // mod in a slot is not. Consult the actual grids only for contested trees.
        private static HashSet<(string Parent, string Child)> CarriedGridEdges(Item root,
            Dictionary<string, (JsonType.FlatItem Node, string Parent)> tree)
        {
            var entries = new HashSet<(string Parent, string Child)>();
            var pending = new Stack<Item>();
            pending.Push(root);
            while (pending.Count != 0)
            {
                var container = pending.Pop();
                var grids = Gfl2Cast.As<CompoundItem>(container)?.Grids;
                if (grids == null) continue;
                string parentId = container.Id;
                foreach (var grid in grids)
                {
                    var items = grid?.Items;
                    if (items == null) continue;
                    foreach (var child in items)
                    {
                        string id = child?.Id;
                        if (string.IsNullOrEmpty(id) || !tree.TryGetValue(id, out var entry) ||
                            !entries.Add((parentId, id)) || entry.Parent != parentId) continue;
                        pending.Push(child);
                    }
                }
            }
            return entries;
        }

        private void AppendCarriedTree(ItemFactory factory, Item root, HashSet<string> excluded,
            List<JsonType.FlatItem> output)
        {
            try
            {
                string rootId = root.Id;
                if (string.IsNullOrEmpty(rootId) || excluded.Contains(rootId)) return;
                var nodes = factory.TreeToFlatItems(new[] { root });
                if (nodes == null || nodes.Length == 0) return;
                var tree = new Dictionary<string, (JsonType.FlatItem Node, string Parent)>(nodes.Length, StringComparer.Ordinal);
                List<(string Id, string Parent)> duplicates = null;
                bool contested = false;
                foreach (var node in nodes)
                {
                    if (node == null) return;
                    string id = node._id.ToString();
                    if (string.IsNullOrEmpty(id)) return;
                    string parent = node.StringParentId;
                    if (!tree.TryAdd(id, (node, parent)))
                    {
                        duplicates ??= new List<(string Id, string Parent)>();
                        duplicates.Add((id, parent));
                        contested = true;
                    }
                    if (excluded.Contains(id)) contested = true;
                }
                // Only the loot root may refer to an external pack or rig.
                if (!tree.TryGetValue(rootId, out var top) ||
                    (!string.IsNullOrEmpty(top.Parent) && tree.ContainsKey(top.Parent))) return;
                foreach (var id in tree.Keys)
                {
                    string at = id;
                    int remaining = tree.Count;
                    while (at != rootId)
                    {
                        if (--remaining <= 0 || !tree.TryGetValue(at, out var current) || string.IsNullOrEmpty(current.Parent))
                            return;
                        at = current.Parent;
                    }
                }

                HashSet<string> removed = null;
                if (contested)
                {
                    var gridEdges = CarriedGridEdges(root, tree);
                    removed = new HashSet<string>(StringComparer.Ordinal);
                    void RejectBranch(string id, bool assembly = false)
                    {
                        string branch = id;
                        while (branch != rootId && !gridEdges.Contains((tree[branch].Parent, branch)))
                            branch = tree[branch].Parent;
                        if (assembly || branch != id)
                            WarnLootOnce(ref lastAssemblyWarning, "Loot assembly conflict, skipping the affected item and its attachments.");
                        removed.Add(branch);
                    }
                    foreach (var id in tree.Keys)
                        if (excluded.Contains(id)) RejectBranch(id);

                    if (duplicates != null)
                    {
                        // Multiple grids may list the same object. Keep the first
                        // complete copy, but never merge parts from different guns.
                        var repeats = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var (id, parent) in duplicates)
                        {
                            repeats[id] = repeats.GetValueOrDefault(id) + 1;
                            if (parent == tree[id].Parent) continue;
                            if (!gridEdges.Contains((tree[id].Parent, id))) RejectBranch(id, true);
                            if (!gridEdges.Contains((parent, id)))
                            {
                                if (string.IsNullOrEmpty(parent) || !tree.ContainsKey(parent)) return;
                                RejectBranch(parent, true);
                            }
                        }
                        foreach (var id in tree.Keys)
                        {
                            string parent = tree[id].Parent;
                            if (gridEdges.Contains((parent, id))) continue;
                            // Each slotted part must appear once per parent copy.
                            int expected = id == rootId ? 0 : repeats.GetValueOrDefault(parent);
                            if (repeats.GetValueOrDefault(id) != expected) RejectBranch(id, true);
                        }
                    }
                    if (removed.Contains(rootId)) return;
                }

                // Preserve EFT's original slot, grid coordinates and stack indices.
                // Do not promote the children of a removed item to independent roots.
                foreach (var entry in tree)
                {
                    if (removed != null)
                    {
                        string at = entry.Key;
                        while (at != rootId && !removed.Contains(at)) at = tree[at].Parent;
                        if (at != rootId) continue;
                    }
                    excluded.Add(entry.Key);
                    output.Add(entry.Value.Node);
                }
            }
            catch (Exception error)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Ignoring unreadable loot tree: " + error.Message);
            }
        }

        internal static string ExtractSlug(string dollId)
        {
            if (string.IsNullOrEmpty(dollId)) return "";
            string[] parts = dollId.Split('.');
            return parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase) ? parts[1] : parts[0];
        }

        private static bool OnShootDataShootPrefix(object __instance, ref bool __result)
        {
            try
            {
                if (__instance != null && (shootDataOwnerRef != null || shootDataOwnerField != null) && EchelonRuntime.ActiveMembers.Count > 0)
                {
                    var bot = shootDataOwnerRef != null ? shootDataOwnerRef(__instance) : Gfl2Cast.As<BotOwner>(shootDataOwnerField.GetValue(__instance));
                    if (bot == null || !EchelonRuntime.TryGetMemberByBot(bot, out var member)) return true;
                    if (member.IsBagOpenByCommander || EchelonRuntime.ShouldSuppressBotFire(member)
                         // The native brain may still hold a previous GoalEnemy
                         // while its group has already switched this actor to Ally.
                         || EchelonRuntime.IsForbiddenNeutralTarget(bot.Memory?.GoalEnemy?.Person)
                         // A native layer can also request a burst between two escort ticks.
                         || (member.DriftContact != null && Gfl2Ref.Same(member.DriftContact, bot.Memory?.GoalEnemy) &&
                             Time.time >= member.DriftAt && Time.time - member.DriftAt <= .25f)
                         || (member.RetiredContact != null && Gfl2Ref.Same(member.RetiredContact, bot.Memory?.GoalEnemy))
                         || (unchecked((uint)(Time.frameCount - member.OffAxisFrame)) <= 1u &&
                             member.TrackingEnemy != null && Gfl2Ref.Same(member.TrackingEnemy, bot.Memory?.GoalEnemy))
                        )
                    {
                        try { bot.ShootData?.EndShoot(); } catch { }
                        __result = false;
                        return false;
                    }
                    if (!member.Cycle.AllowTriggerEntry(Time.frameCount))
                    {
                        __result = false;
                        return false;
                    }
                }
            }
            catch { }
            return true;
        }

        private static bool OnBotGrenadeDoThrowPrefix(object __instance, ref bool __result)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0) return true;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var member))
                {
                    bool explicitGrenadeOrder =
                        (member.TacticalAction == EchelonTacticalActionType.ThrowGrenade ||
                         member.TacticalAction == EchelonTacticalActionType.BreachAndClear) &&
                        Time.time < member.TacticalActionUntil;
                    if (member.IsBagOpenByCommander || (!explicitGrenadeOrder && EchelonRuntime.ShouldSuppressBotFire(member)))
                    {
                        __result = false;
                        return false;
                    }
                    // Respect AllowPackAiSelfUse=false: block autonomous throwing of Commander-packed grenades
                    if (!member.AllowPackAiSelfUse &&
                        !explicitGrenadeOrder &&
                        member.PersistentPackItemIds.Count > 0)
                    {
                        var activeNade = bot.WeaponManager?.Grenades?.grenade;
                        if (activeNade != null && member.PersistentPackItemIds.Contains(activeNade.Id))
                        {
                            __result = false;
                            return false;
                        }
                    }
                }
            }
            catch { }
            return true;
        }

        private static void OnBotGrenadeDoThrowPostfix(object __instance, bool __result)
        {
            if (!__result || EchelonRuntime.ActiveMembers.Count == 0) return;
            try
            {
                var bot = (__instance as BotData)?._owner;
                if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var member))
                {
                    // Lock out all squad/stuck teleports ONLY after DoThrow actually started a grenade throw!
                    member.GrenadeBusyUntil = Mathf.Max(member.GrenadeBusyUntil, Time.time + 4.5f);
                    member.GrenadeAnimUntil = Mathf.Max(member.GrenadeAnimUntil, Time.time + 2.0f);
                    WardrobeVoiceEvents.NotifyFriendlyGrenadeThrown(
                        member.ProfileId,
                        member.Player != null ? member.Player.Position : bot.Position);
                }
            }
            catch { }
        }

        private void DrawTacticalCommandHud()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (currentWorld == null || EchelonRuntime.ActiveMembers.Count == 0 || EchelonRuntime.IsCommanderDowned) return;
            var mainPlayer = currentWorld.MainPlayer;
            if (mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive) return;

            float nowUnscaled = Time.unscaledTime;
            var beacons = EchelonRuntime.ActiveBeacons;
            bool anyOverwatchInTransit = false;
            bool anySniperPriority = false;
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned) continue;
                if (m.Lock == EchelonLock.SniperOverwatch && !m.WaypointAnchorReached && m.TacticalWaypoint.sqrMagnitude > 0.01f)
                    anyOverwatchInTransit = true;
                if (m.HasSniperPriorityZone && m.SniperPriorityZonePoint.sqrMagnitude > 0.01f)
                    anySniperPriority = true;
            }
            bool showBeacons = beacons.Count > 0 || anyOverwatchInTransit || (wheelOpen && anySniperPriority);
            if (!showBeacons && !wheelOpen) return;

            if (hudBgTex == null)
            {
                hudBgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                hudBgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.86f));
                hudBgTex.Apply(false, true);
            }
            if (hudBoxStyle == null)
            {
                hudBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    normal = { background = hudBgTex },
                    padding = new RectOffset(14, 14, 8, 8)
                };
            }
            if (hudTextStyle == null)
            {
                hudTextStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    richText = true,
                    normal = { textColor = new Color(0.92f, 0.95f, 0.98f, 1f) }
                };
            }
            if (beaconTextStyle == null)
            {
                beaconTextStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    normal = { textColor = Color.white }
                };
            }

            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;

            // 1. Multi-Slot 3D World-Space Tactical Beacons (with off-screen edge clamping & radius tag)
            if (showBeacons && cam != null)
            {
                float sw = Screen.width;
                float sh = Screen.height;
                float cx = sw * 0.5f;
                float cy = sh * 0.5f;
                const float boxW = 236f;
                const float boxH = 32f;
                const float marginX = 132f;
                const float marginY = 42f;

                int beaconDrawIdx = 0;
                Vector3 camPosNow = cam.transform.position;
                float beaconNow = Time.unscaledTime;
                void DrawSingleBeacon(Vector3 pt, string label, Color col, float fadeAlpha, float radiusM)
                {
                    int slotIdx = beaconDrawIdx++;
                    while (beaconGuiCache.Count <= slotIdx) beaconGuiCache.Add(default);
                    var bc = beaconGuiCache[slotIdx];
                    Vector3 worldPt = pt + Vector3.up * 0.55f;
                    bool needLos = beaconNow >= bc.NextLosAt ||
                        (camPosNow - bc.LastCamPos).sqrMagnitude > 0.25f ||
                        (worldPt - bc.LastWorldPt).sqrMagnitude > 0.04f;
                    if (needLos)
                    {
                        bc.LosClear = EchelonTacticalSight.Clear(camPosNow, worldPt);
                        bc.NextLosAt = beaconNow + 0.10f;
                        bc.LastCamPos = camPosNow;
                        bc.LastWorldPt = worldPt;
                    }
                    if (!bc.LosClear)
                    {
                        if (EchelonTacticalHud.Instance?.ShowBeaconThroughWalls == false) { beaconGuiCache[slotIdx] = bc; return; }
                        fadeAlpha *= 0.30f;
                    }
                    Vector3 sp = cam.WorldToScreenPoint(worldPt);
                    float guiX, guiY;
                    bool clamped = false;
                    string arrow = "";
                    if (sp.z <= 0.25f)
                    {
                        clamped = true;
                        Vector2 dir = new Vector2(-(sp.x - cx), (sp.y - cy));
                        if (dir.sqrMagnitude < 0.001f) dir = Vector2.up;
                        dir.Normalize();
                        EchelonTacticalHud.ClampRayToScreenEdge(cx, cy, dir, sw, sh, marginX, marginY, out guiX, out guiY, out arrow);
                    }
                    else
                    {
                        guiX = sp.x;
                        guiY = sh - sp.y;
                        if (guiX < marginX || guiX > sw - marginX || guiY < marginY || guiY > sh - marginY)
                        {
                            clamped = true;
                            Vector2 dir = new Vector2(guiX - cx, guiY - cy);
                            if (dir.sqrMagnitude < 0.001f) dir = Vector2.down;
                            dir.Normalize();
                            EchelonTacticalHud.ClampRayToScreenEdge(cx, cy, dir, sw, sh, marginX, marginY, out guiX, out guiY, out arrow);
                        }
                    }

                    int distInt = Mathf.RoundToInt(Vector3.Distance(mainPlayer.Position, pt));
                    int radiusInt = radiusM > 1f ? Mathf.RoundToInt(radiusM) : 0;
                    Color32 col32 = col;
                    if (bc.CachedText == null || bc.DistInt != distInt || bc.RadiusInt != radiusInt ||
                        bc.Clamped != clamped || !string.Equals(bc.Arrow, arrow, StringComparison.Ordinal) ||
                        !string.Equals(bc.Label, label, StringComparison.Ordinal) ||
                        bc.Color.r != col32.r || bc.Color.g != col32.g || bc.Color.b != col32.b)
                    {
                        string hex = ColorUtility.ToHtmlStringRGB(col);
                        string radiusTag = radiusInt > 0 ? $" <color=#94A3B8>R{radiusInt}m</color>" : "";
                        string prefix = clamped ? $"<color=#FACC15>{arrow}</color> " : "";
                        bc.CachedText = $"{prefix}<color=#{hex}>◆ {label}</color>{radiusTag}  <color=#CBD5E1>{distInt}m</color>";
                        bc.DistInt = distInt; bc.RadiusInt = radiusInt; bc.Clamped = clamped;
                        bc.Arrow = arrow; bc.Label = label; bc.Color = col32;
                    }
                    beaconGuiCache[slotIdx] = bc;
                    Color prevColor = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(fadeAlpha));
                    var bRect = new Rect(guiX - boxW * 0.5f, guiY - boxH * 0.5f, boxW, boxH);
                    GUI.Box(bRect, GUIContent.none, hudBoxStyle);
                    GUI.Label(bRect, bc.CachedText, beaconTextStyle);
                    GUI.color = prevColor;
                }

                int overwatchSeats = 0;
                int prioritySeats = 0;
                for (int i = 0; i < beacons.Count; i++)
                {
                    var b = beacons[i];
                    if (b == null || nowUnscaled >= b.ExpireUnscaledTime) continue;
                    if (b.Category == "Overwatch") overwatchSeats |= b.SeatMask;
                    else if (b.Category == "SniperPriority") prioritySeats |= b.SeatMask;
                    float fade = Mathf.Clamp01((b.ExpireUnscaledTime - nowUnscaled) / 0.9f);
                    DrawSingleBeacon(b.Point, b.Label, b.Color, fade, b.RadiusMeters);
                }

                if (anyOverwatchInTransit)
                {
                    for (int i = 0; i < members.Count; i++)
                    {
                        var m = members[i];
                        if (m != null && (overwatchSeats & (1 << (m.Seat - 1))) == 0 && m.IsAlive && !m.IsDowned && m.Lock == EchelonLock.SniperOverwatch && !m.WaypointAnchorReached && m.TacticalWaypoint.sqrMagnitude > 0.01f)
                        {
                            DrawSingleBeacon(m.TacticalWaypoint, (ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Taking position" : $"{m.Nickname} 架枪落位中"), new Color(0.68f, 0.56f, 1.0f, 0.92f), 0.92f, 0f);
                        }
                    }
                }

                if (wheelOpen && anySniperPriority)
                {
                    for (int i = 0; i < members.Count; i++)
                    {
                        var m = members[i];
                        if (m != null && (prioritySeats & (1 << (m.Seat - 1))) == 0 && m.IsAlive && !m.IsDowned && m.HasSniperPriorityZone && m.SniperPriorityZonePoint.sqrMagnitude > 0.01f)
                        {
                            DrawSingleBeacon(m.SniperPriorityZonePoint, (ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Priority zone" : $"{m.Nickname} 优先狙杀区"), new Color(0.96f, 0.28f, 0.42f, 0.94f), 0.92f, m.SniperPriorityZoneRadius);
                        }
                    }
                }
            }

            if (wheelOpen) DrawCommandWheel();
        }

        internal static void NotificationManagerClass_Notify(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                NotificationManager.DisplayMessageNotification(
                    message,
                    ENotificationDurationType.Default,
                    ENotificationIconType.Friend,
                    null);
            }
            catch { }
        }
    }
}
