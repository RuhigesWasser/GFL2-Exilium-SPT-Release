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
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.AI;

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
    }

    [Serializable]
    internal sealed class EchelonPreparePayload
    {
        public int protocol = 1;
        public string location;
        public EchelonSlotPayload[] slots;
    }

    [Serializable]
    internal sealed class EchelonGeneratedMemberDto
    {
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
            EchelonRuntime.OnMedicRemoteStim += HandleMedicRemoteStimVoice;
            EchelonSettings.EnsureLoaded();
            Banter = new EchelonBanterEngine(plugin);
            LobbyBridge = new EchelonLobbyGroupBridge(this);
            Rescue = new EchelonRescueSystem(this);
            InstallPatches();
        }

        private void InstallPatches()
        {
            EchelonEnemyTracking.Install(harmony);
            try
            {
                harmony.Patch(AccessTools.PropertySetter(typeof(BotMemory), nameof(BotMemory.GoalEnemy)),
                    prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(PreferDefenderPrefix)));
                var evalPlayerHostility = AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                    new[] { typeof(BotGroupInnerHostilityData), typeof(PlayerHostilityData) });
                if (evalPlayerHostility != null)
                {
                    harmony.Patch(
                        evalPlayerHostility,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluatePlayerHostilityPrefix)));
                }
                var evalBotHostility = AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                    new[] { typeof(BotGroupInnerHostilityData), typeof(BotHostilityData) });
                if (evalBotHostility != null)
                {
                    harmony.Patch(
                        evalBotHostility,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnEvaluateBotHostilityPrefix)));
                }
                var updateHostility = AccessTools.Method(typeof(BotGroupHostility), nameof(BotGroupHostility.UpdatePlayerHostilityCollection),
                    new[] { typeof(IPlayer), typeof(HostilityEvaluationResult) });
                if (updateHostility != null)
                {
                    harmony.Patch(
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
                            prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnShootDataShootPrefix)));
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
                Rescue?.InstallPatches(harmony);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional patch setup warning: " + e.GetBaseException().Message);
            }
        }

        public void Dispose()
        {
            EchelonRuntime.OnMedicRemoteStim -= HandleMedicRemoteStimVoice;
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
            try { harmony.UnpatchSelf(); } catch { }
            if (Gfl2Ref.Same(activeInstance, this))
                activeInstance = null;
        }

        internal void DrawGui()
        {
            Rescue?.DrawOnGui();
            DrawTacticalCommandHud();
        }

        private void CancelRaidTasks()
        {
            if (raidCts != null)
            {
                try { raidCts.Cancel(); raidCts.Dispose(); } catch { }
                raidCts = null;
            }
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
            bool inBattleRaid = gw != null && !Gfl2Cast.Is<HideoutGameWorld>(gw);
            if (!inBattleRaid)
            {
                if (currentWorld != null)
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

            if (!Gfl2Ref.Same(currentWorld, gw))
            {
                CancelRaidTasks();
                EchelonRuntime.ClearRaidState();
                Rescue?.ResetRaid();
                Banter.ResetRaid();
                currentWorld = gw;
                worldDetectedAt = Time.unscaledTime;
                raidLiveSince = -1f;
                nextSweepClearCheckAt = 0f;
                spawnTriggeredForWorld = false;
                EchelonRuntime.CurrentRaidId = Guid.NewGuid().ToString("N");
            }

            var mainPlayer = gw.MainPlayer;
            if (mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
            {
                CloseCommandWheel();
                ClearCustomInteractionMenu();
                return;
            }

            // Wait until the raid has genuinely transitioned to GameStatus.Started, HostGameController has placed
            // MainPlayer at the final server SpawnPoint (HandsController live), and BotSpawner zones are populated,
            // plus a 1.6s settle window so ABPS/SAIN/ORBIT/MCS finish raid-start setup cleanly.
            if (!spawnTriggeredForWorld)
            {
                if (IsRaidReadyForEscortSpawn(mainPlayer, out _))
                {
                    if (raidLiveSince < 0f)
                        raidLiveSince = Time.unscaledTime;
                    if (Time.unscaledTime - raidLiveSince >= 1.6f)
                    {
                        spawnTriggeredForWorld = true;
                        if (ShouldSpawnOnThisMachine())
                        {
                            raidCts = new CancellationTokenSource();
                            _ = SpawnEchelonSafeAsync(gw, mainPlayer, raidCts.Token);
                        }
                    }
                }
                else
                {
                    raidLiveSince = -1f;
                }
            }

            if (EchelonRuntime.ActiveMembers.Count == 0)
            {
                CloseCommandWheel();
                return;
            }

            TickPostActivationBindings(mainPlayer);
            SyncDynamicFriendlyAlliesPeriodic(gw, mainPlayer);
            Rescue?.Tick(mainPlayer);
            TickSweepClearAutoReturn(gw, mainPlayer);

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

                var slots = BuildRequestedSlots(mainPlayer);
                if (slots.Count == 0 || token.IsCancellationRequested)
                {
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] No active deployable escort slots configured for this raid.");
                    return;
                }

                string locId = gw.LocationId;
                if (string.IsNullOrEmpty(locId)) locId = "factory4_day";

                EchelonPrepareResponse resp = LobbyBridge?.TryConsumePreparedRaid(locId, slots);
                if (resp == null)
                {
                    var reqPayload = new EchelonPreparePayload
                    {
                        protocol = 1,
                        location = locId,
                        slots = slots.ToArray()
                    };

                    string reqJson = JsonConvert.SerializeObject(reqPayload);
                    string respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/prepare-raid", reqJson);
                    resp = string.IsNullOrEmpty(respJson) ? null : JsonConvert.DeserializeObject<EchelonPrepareResponse>(respJson);
                }

                var growth = EchelonRuntime.WaitForGrowthProfiles?.Invoke();
                if (growth != null) await growth;
                await SwitchToMainThread();
                if (token.IsCancellationRequested || gw == null || mainPlayer == null || !mainPlayer.HealthController.IsAlive)
                    return;

                if (resp?.members == null || resp.members.Length == 0)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Server returned 0 prepared members (error=" + (resp?.error ?? "none") + ").");
                    return;
                }

                var objectsFactory = Singleton<ObjectsFactory>.Instantiated ? Singleton<ObjectsFactory>.Instance : null;
                var botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
                var botsController = botGame?.BotsController;
                var botSpawner = botsController?.BotSpawner;
                if (objectsFactory == null || botsController == null || botSpawner == null)
                    return;

                var botCreator = SpawnerBotCreatorField?.GetValue(botSpawner) as IBotCreator;
                var deadBodies = SpawnerDeadBodiesField?.GetValue(botSpawner) as DeadBodiesController;
                if (botCreator == null)
                    return;

                var orderedMembers = resp.members.Where(x => x != null && !string.IsNullOrEmpty(x.profileJson)).OrderBy(x => x.seat).ToList();
                var orderedDollIds = orderedMembers.Select(x => x.dollId ?? "").ToList();
                try { EchelonRuntime.PrepareSquadRoster?.Invoke(orderedDollIds); }
                catch (Exception rkEx) { Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] PrepareSquadRoster warning: " + rkEx.Message); }

                var preparedList = new List<(EchelonGeneratedMemberDto Dto, Profile Profile)>(orderedMembers.Count);
                var allResourceKeys = new List<ResourceKey>(64);

                foreach (var dto in orderedMembers)
                {
                    if (dto == null || string.IsNullOrEmpty(dto.profileJson)) continue;
                    Profile profile;
                    try
                    {
                        var descriptor = WardrobeIl2CppCompat.ParseEftJson<ProfileDescriptor>(dto.profileJson);
                        if (descriptor == null) continue;
                        if (descriptor.Info != null)
                        {
                            descriptor.Info.MemberCategory = EMemberCategory.UniqueId;
                            descriptor.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
                        }
                        EchelonRuntime.PrepareGrowthProfile?.Invoke(descriptor, dto.dollId);
                        // Only the local EFT copy gets a translated display name. Keep the
                        // prepared DTO, roster and escort synchronization keys unchanged.
                        if (ExiliumLanguage.Active && !string.IsNullOrEmpty(dto.nickname) && descriptor.Info?.Nickname == dto.nickname)
                            descriptor.Info.Nickname = ExiliumLanguage.Display(dto.nickname);
                        profile = new Profile(descriptor);
                    }
                    catch (Exception pe)
                    {
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Skipping malformed doll profile JSON: " + pe.Message);
                        continue;
                    }

                    CustomizationFallback.SanitizeProfile(profile);
                    AppearanceLifecycle.RememberProfileRole(profile);

                    string eqId = profile.Inventory?.Equipment?.Id.ToString() ?? dto.equipmentId ?? "";
                    owner.RegisterLocalEscortImmediate(profile.Id, eqId, dto.nickname, dto.seat);
                    EchelonRuntime.PreRegisterExpectedMember(profile.Id, eqId, dto.seat);

                    var ilKeys = profile.GetAllPrefabPaths(false);
                    if (ilKeys != null)
                    {
                        var ilList = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
                        var e = ilKeys.GetEnumerator();
                        while (e.MoveNext()) if (e.Current != null) ilList.Add(e.Current);
                        if (ilList.Count > 0)
                        {
                            var ilCol = ilList.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>();
                            CustomizationFallback.FilterValidResources(ref ilCol);
                            if (ilCol != null)
                            {
                                var e2 = ilCol.Cast<Il2CppSystem.Collections.Generic.IEnumerable<ResourceKey>>().GetEnumerator();
                                while (e2.MoveNext())
                                    if (e2.Current != null && !string.IsNullOrEmpty(e2.Current.path))
                                        allResourceKeys.Add(e2.Current);
                            }
                        }
                    }
                    try
                    {
                        EchelonRuntime.CollectExtraPreloadResourceKeys?.Invoke(profile, allResourceKeys);
                    }
                    catch { }

                    preparedList.Add((dto, profile));
                }

                if (preparedList.Count == 0 || token.IsCancellationRequested)
                    return;

                if (allResourceKeys.Count > 0)
                {
                    var distinctKeys = allResourceKeys
                        .GroupBy(k => k.path, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToArray();

                    var ilDistinct = WardrobeIl2CppCompat.ToIl2CppList(distinctKeys);
                    var loadTask = objectsFactory.LoadBundlesAndCreatePools(
                        ObjectsFactory.PoolsCategory.Raid,
                        ObjectsFactory.AssemblyType.Local,
                        ilDistinct.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(),
                        JobYieldPriority.Immediate,
                        null,
                        Il2CppSystem.Threading.CancellationToken.None);
                    await WardrobeIl2CppCompat.AwaitIl2CppTask(loadTask, token);
                    await SwitchToMainThread();
                }

                if (token.IsCancellationRequested || gw == null || mainPlayer == null || !mainPlayer.HealthController.IsAlive)
                    return;

                // Trigger appearance sync so Fika clients also pick up the new escort IDs immediately
                owner.RequestImmediateSync();

                int preSpawnMaxBots = 0;
                bool hasPreSpawnMaxBots = false;
                int spawnedCount = 0;
                try
                {
                    preSpawnMaxBots = botSpawner.MaxBots;
                    hasPreSpawnMaxBots = true;
                    botSpawner.MaxBots = Math.Max(preSpawnMaxBots + preparedList.Count, botSpawner.AllBotsWithLoaded + preparedList.Count + 4);
                }
                catch { }
                SanitizeAllBotZones(botSpawner);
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

                int remainingDolls = preparedList.Count;
                try
                {
                foreach (var (dto, profile) in preparedList)
                {
                    if (token.IsCancellationRequested || mainPlayer == null || !mainPlayer.HealthController.IsAlive)
                        break;

                    Vector3 spawnPos = ComputeInitialSpawnPoint(mainPlayer, dto.seat);
                    BotZone closestZone = null;
                    for (int zRetry = 0; zRetry < 8 && closestZone == null && !token.IsCancellationRequested; zRetry++)
                    {
                        SanitizeAllBotZones(botSpawner);
                        closestZone = ResolveSafeBotZoneNearHost(botSpawner, spawnPos);
                        if (closestZone == null)
                        {
                            await Task.Delay(650, token);
                            await SwitchToMainThread();
                            if (mainPlayer == null || !mainPlayer.HealthController.IsAlive) break;
                            spawnPos = ComputeInitialSpawnPoint(mainPlayer, dto.seat);
                        }
                    }
                    if (closestZone == null)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[GFL2-Echelon] Could not resolve a live BotZone for seat {dto.seat} on {locId}; skipping seat.");
                        remainingDolls--;
                        continue;
                    }

                    // Re-enforce MaxBots headroom right before ActivateBot in case ABPS/SWAG reset MaxBots mid-startup!
                    try
                    {
                        int minCap = botSpawner.AllBotsWithLoaded + remainingDolls + 3;
                        if (botSpawner.MaxBots < minCap)
                            botSpawner.MaxBots = minCap;
                    }
                    catch { }
                    remainingDolls--;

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

                    BotCreationData creationData = await BotCreationData.Create(dataParams, botCreator, 0, botSpawner);
                    await SwitchToMainThread();
                    if (token.IsCancellationRequested || creationData == null) continue;

                    creationData.AddProfile(profile);
                    creationData.AddPosition(spawnPos, corePointId);

                    var posNote = new PositionNote(spawnPos, corePointId, false);
                    bool inSpawnIncremented = false;
                    if (SpawnerInSpawnProcessField != null)
                    {
                        int curInSpawn = (int)SpawnerInSpawnProcessField.GetValue(botSpawner);
                        SpawnerInSpawnProcessField.SetValue(botSpawner, curInSpawn + 1);
                        inSpawnIncremented = true;
                    }

                    var spawnWorld = gw;
                    BotsGroup GroupResolver(BotOwner bot, BotZone zone, BotSpawnBossAndGroupParams _)
                    {
                        if (token.IsCancellationRequested || !Gfl2Ref.Same(currentWorld, spawnWorld))
                            return sharedSquadGroup;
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
                        }
                        // Do NOT call sharedSquadGroup.AddMember(bot, false) before BotOwner.PreActivate;
                        // PreActivate binds bot.BotsGroup = sharedSquadGroup and Activate() calls AddMember(bot, true).
                        return sharedSquadGroup;
                    }

                    bool callbackInvoked = false;
                    void OnBotCreatedCallback(BotOwner botOwner)
                    {
                        callbackInvoked = true;
                        if (token.IsCancellationRequested || !Gfl2Ref.Same(currentWorld, spawnWorld))
                            return;
                        try
                        {
                            var sw = Il2CppSystem.Diagnostics.Stopwatch.StartNew();
                            botSpawner.ActivateBotCallback(botOwner, creationData, (Il2CppSystem.Action<BotOwner>)(b =>
                            {
                                if (token.IsCancellationRequested || !Gfl2Ref.Same(currentWorld, spawnWorld))
                                    return;
                                spawnedCount++;
                                FinalizeActivatedDoll(b, dto, mainPlayer, squadGroupId, aiBossCommander, sharedSquadGroup, spawnPos);
                            }), false, sw);
                        }
                        catch (Exception actEx)
                        {
                            Rendering.Plugin.Log?.LogError("[GFL2-Echelon] Bot activation callback error: " + actEx);
                        }
                    }

                    EchelonRuntime.IsSpawningEscort = true;
                    var ilCts = new Il2CppSystem.Threading.CancellationTokenSource();
                    try
                    {
                        using (token.Register(() => { try { ilCts.Cancel(); } catch { } }))
                        {
                            var actTask = botCreator.ActivateBot(
                                profile, posNote, closestZone,
                                new BotSpawnBossAndGroupParams(false, false),
                                (Il2CppSystem.Func<BotOwner, BotZone, BotSpawnBossAndGroupParams, BotsGroup>)GroupResolver,
                                (Il2CppSystem.Action<BotOwner>)OnBotCreatedCallback,
                                ilCts.Token);
                            await WardrobeIl2CppCompat.AwaitIl2CppTask(actTask, token);
                        }
                    }
                    finally
                    {
                        try { ilCts.Dispose(); } catch { }
                        EchelonRuntime.IsSpawningEscort = false;
                        if (inSpawnIncremented && !callbackInvoked && SpawnerInSpawnProcessField != null)
                        {
                            try
                            {
                                int curInSpawn = (int)SpawnerInSpawnProcessField.GetValue(botSpawner);
                                SpawnerInSpawnProcessField.SetValue(botSpawner, Math.Max(0, curInSpawn - 1));
                            }
                            catch { }
                        }
                    }
                    await SwitchToMainThread();
                    await Task.Delay(180, token);
                    await SwitchToMainThread();
                }
                }
                finally
                {
                    if (hasPreSpawnMaxBots)
                    {
                        try
                        {
                            int targetCap = Math.Max(preSpawnMaxBots + spawnedCount, botSpawner.AllBotsWithLoaded);
                            if (botSpawner.MaxBots > targetCap)
                                botSpawner.MaxBots = targetCap;
                        }
                        catch { }
                    }
                }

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
            EchelonGeneratedMemberDto dto,
            Player mainPlayer,
            string squadGroupId,
            AIBossPlayer aiBossCommander,
            BotsGroup squadGroup,
            Vector3 requestedSpawnPos = default)
        {
            if (botOwner == null) return;
            var botPlayer = botOwner.GetPlayer;
            if (botPlayer == null) return;

            try
            {
                // Unlimited sprint & arm stamina so Dolls always keep pace with Commander
                if (botPlayer.Physical?.Stamina != null) botPlayer.Physical.Stamina.ForceMode = true;
                if (botPlayer.Physical?.HandsStamina != null) botPlayer.Physical.HandsStamina.ForceMode = true;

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

                float nowUnscaled = Time.unscaledTime;
                var memberState = new EchelonMemberState
                {
                    Seat = dto.seat,
                    ProfileId = botPlayer.ProfileId,
                    EquipmentId = botPlayer.PlayerBody?.Equipment?.Id.ToString() ?? dto.equipmentId ?? "",
                    DollId = dto.dollId ?? "",
                    CharacterSlug = ExtractSlug(dto.dollId),
                    Nickname = dto.nickname ?? ("战术人形 #" + dto.seat),
                    Player = botPlayer,
                    BotOwner = botOwner,
                    Commander = mainPlayer,
                    LastProgressPos = botPlayer.Position,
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
                // Also ensure live spawned root/equipped items (EXCEPT persistent player-packed supplies!) are registered in InitialItemIds
                if (botPlayer.InventoryController?.Inventory?.Equipment != null)
                {
                    foreach (var eqItem in botPlayer.InventoryController.Inventory.Equipment.GetAllItems())
                    {
                        if (eqItem != null && !string.IsNullOrEmpty(eqItem.Id) && !memberState.PersistentPackItemIds.Contains(eqItem.Id))
                            memberState.InitialItemIds.Add(eqItem.Id);
                    }
                }

                // Register member immediately BEFORE optional AI follower bindings, because ActivateBotCallback
                // fires before BotOwner.PreActivate populates BotsGroup/PatrollingData/Settings.
                EchelonRuntime.RegisterActivatedMember(memberState);
                float initDist = mainPlayer != null ? Vector3.Distance(botPlayer.Position, mainPlayer.Position) : -1f;
                float reqDist = (mainPlayer != null && requestedSpawnPos.sqrMagnitude > 0.01f)
                    ? Vector3.Distance(requestedSpawnPos, mainPlayer.Position) : -1f;
                Rendering.Plugin.Log?.LogInfo($"[GFL2-Echelon] Deployed {memberState.Nickname} ({initDist:F1}m from Commander, req={reqDist:F1}m, zone={botOwner.SpawnBotZone?.NameZone ?? "null"}).");

                // Immediate frame-0 Host-Proximity Spawn Lock: if ABPS (PmcSpawnHookPatch / TryToSpawnInZonePatch),
                // SPT, or SWAG relocated this PMC Doll to a distant map spawn point, snap her right beside Host now
                // BEFORE ORBIT GhostSpawnActivationPatch (>135m sleep) or StandBy can evaluate distance!
                EnforcePostSpawnHostProximity(memberState, mainPlayer);

                TryBindDollPostActivation(memberState, mainPlayer, aiBossCommander);
                owner.RefreshBodyAppearanceImmediate(botPlayer.PlayerBody, botPlayer.ProfileId);
                Banter.NotifyDollDeployed(memberState);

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
                var allZones = SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[];
                if (allZones != null)
                {
                    for (int i = 0; i < allZones.Length; i++)
                    {
                        if (allZones[i] != null)
                            return true;
                    }
                }
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.Dictionary<PatrolPoint, BotZone>>(SpawnerZonesPatrolsField?.GetValue(botSpawner), out var zp50) && zp50.Count > 0)
                    return true;
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Purges destroyed Unity PatrolPoint / PatrolWay references left inside BotZones by map-rework mods
        /// (e.g. Manimal-InterchangeRework, Factory_Rework, Icebreaker), preventing PatrolPoint.get_Position()
        /// -> Component.get_transform() NullReferenceExceptions during GetClosestZone and BotOwner patrolling!
        /// </summary>
        private static void SanitizeAllBotZones(BotSpawner botSpawner)
        {
            if (botSpawner == null) return;
            try
            {
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.HashSet<BotZone>>(SpawnerOpenedZonesField?.GetValue(botSpawner), out var oz50))
                {
                    var en = oz50.GetEnumerator();
                    while (en.MoveNext())
                        if (en.Current != null) SanitizeSingleBotZone(en.Current);
                }
                SanitizeZoneArray(SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[]);
                if (Gfl2Cast.Is<Il2CppSystem.Collections.Generic.Dictionary<PatrolPoint, BotZone>>(SpawnerZonesPatrolsField?.GetValue(botSpawner), out var zp50))
                {
                    var ven = zp50.Values.GetEnumerator();
                    while (ven.MoveNext())
                        if (ven.Current != null) SanitizeSingleBotZone(ven.Current);
                }
            }
            catch { }
        }

        private static void SanitizeZoneArray(BotZone[] zones)
        {
            if (zones == null) return;
            for (int i = 0; i < zones.Length; i++)
            {
                var z = zones[i];
                if (z != null)
                    SanitizeSingleBotZone(z);
            }
        }

        private static void SanitizeSingleBotZone(BotZone zone)
        {
            if (zone == null || zone.PatrolWays == null) return;
            try
            {
                bool anyWayNull = false;
                for (int w = 0; w < zone.PatrolWays.Length; w++)
                {
                    var way = zone.PatrolWays[w];
                    if (way == null)
                    {
                        anyWayNull = true;
                        continue;
                    }
                    if (way.Points != null)
                    {
                        for (int p = way.Points.Count - 1; p >= 0; p--)
                        {
                            var pt = way.Points[p];
                            bool dead = (pt == null);
                            if (!dead)
                            {
                                try { var _ = pt.transform; }
                                catch { dead = true; }
                            }
                            if (dead)
                                way.Points.RemoveAt(p);
                        }
                        if (way.Points.Count == 0)
                            anyWayNull = true;
                    }
                }
                if (anyWayNull)
                {
                    var cleanWays = new List<PatrolWay>(zone.PatrolWays.Length);
                    for (int w = 0; w < zone.PatrolWays.Length; w++)
                    {
                        var way = zone.PatrolWays[w];
                        if (way != null && way.Points != null && way.Points.Count > 0)
                            cleanWays.Add(way);
                    }
                    zone.PatrolWays = cleanWays.ToArray();
                }
            }
            catch { }
        }

        private static BotZone ResolveSafeBotZoneNearHost(BotSpawner botSpawner, Vector3 targetPos)
        {
            if (botSpawner == null) return null;

            // 1. Try native GetClosestZone after PatrolPoint sanitization
            try
            {
                var nativeZone = botSpawner.GetClosestZone(targetPos, out _);
                if (nativeZone != null)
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
                    if (z == null) continue;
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
                        var ven = zp50.Values.GetEnumerator();
                        while (ven.MoveNext()) if (ven.Current != null) zList.Add(ven.Current);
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

        private static bool IsWildHostileToCommander(Player p, BotsGroup enemyGroup, Player mainPlayer)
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
            if (EchelonRuntime.IsEchelonProfile(bot.ProfileId)) return true;
            try
            {
                return string.Equals(bot.SpawnProfileData?.SpawnParams?.Id_spawn, "Gfl2Echelon", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        private void InstallOrbitCompatibilityPatches()
        {
            try
            {
                var orbitBrainLayer = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Brain.OrbitBrainLayer");
                if (orbitBrainLayer != null)
                {
                    var isExcluded = AccessTools.DeclaredMethod(orbitBrainLayer, "IsExcludedRole", new[] { typeof(BotOwner) });
                    if (isExcluded != null)
                    {
                        harmony.Patch(isExcluded, postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitIsExcludedRolePostfix)));
                    }
                }

                var orbitManager = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Core.OrbitManager");
                if (orbitManager != null)
                {
                    var addAgent = AccessTools.DeclaredMethod(orbitManager, "AddAgent", new[] { typeof(BotOwner) });
                    if (addAgent != null)
                    {
                        harmony.Patch(addAgent, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitAddAgentPrefix)));
                    }
                }

                var dormancy = WardrobeIl2CppCompat.FindTypeSafe("Orbit.Systems.DormancySystem");
                if (dormancy != null)
                {
                    var regSpawn = AccessTools.DeclaredMethod(dormancy, "RegisterSpawn", new[] { typeof(BotOwner) });
                    if (regSpawn != null)
                        harmony.Patch(regSpawn, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitSkipBotPrefix)));

                    var regAct = AccessTools.DeclaredMethod(dormancy, "RegisterFirstActivation", new[] { typeof(BotOwner) });
                    if (regAct != null)
                        harmony.Patch(regAct, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitSkipBotPrefix)));

                    var deferProx = AccessTools.DeclaredMethod(dormancy, "DeferSpawnProximity", new[] { typeof(BotOwner) });
                    if (deferProx != null)
                        harmony.Patch(deferProx, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitDeferProximityPrefix)));

                    var deferContact = AccessTools.DeclaredMethod(dormancy, "DeferSpawnContact", new[] { typeof(EnemyInfo), typeof(bool), typeof(string) });
                    if (deferContact != null)
                        harmony.Patch(deferContact, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitDeferContactPrefix)));
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional ORBIT isolation patch warning: " + e.GetBaseException().Message);
            }
        }

        private static void OnOrbitIsExcludedRolePostfix(BotOwner botOwner, ref bool __result)
        {
            if (!__result && IsEchelonBotOwner(botOwner))
                __result = true;
        }

        private static bool OnOrbitAddAgentPrefix(BotOwner bot, ref object __result)
        {
            if (IsEchelonBotOwner(bot))
            {
                __result = null;
                return false;
            }
            return true;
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
            bool prevIssuing = EchelonRuntime.IsIssuingEchelonMove;
            EchelonRuntime.IsIssuingEchelonMove = true;
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var m = list[i];
                    if (m == null) continue;
                    try
                    {
                        TickFallbackMovement(m, nowUnscaled);
                    }
                    catch (Exception ex)
                    {
                        WarnMemberTick(m, "movement", ex, nowUnscaled, ref m.NextMovementWarningAt);
                    }
                }
            }
            finally
            {
                EchelonRuntime.IsIssuingEchelonMove = prevIssuing;
            }
        }

        private static void TickFallbackMovement(EchelonMemberState m, float nowUnscaled)
        {
            if (!m.IsAlive || m.BotOwner == null || m.Commander == null)
                return;

            // If BigBrain is active AND actively polling this specific Doll's layers, let BigBrain drive cleanly
            if (EchelonRuntime.BigBrainBridgeActive && (nowUnscaled - m.LastBigBrainPollTime) <= 1.25f)
                return;

            if (m.IsDowned)
            {
                EchelonRuntime.EnforceDownedDollImmobilization(m);
                return;
            }

            if (m.HasUrgentRescueTask && m.IsPrimaryRescuer && m.RescueTargetPlayer != null)
            {
                EchelonRuntime.ExecuteRescueLogic(m);
                return;
            }

            if (EchelonRuntime.HasActiveTacticalAction(m))
            {
                EchelonRuntime.TickTacticalAction(m);
                return;
            }

            // Match exact BigBrain priority ladder: 165 Urgent -> 155 HoldFire -> 125 CombatOrder -> 39 AreaSweep -> 38 PeaceFollow
            bool urgentControl = EchelonRuntime.EvaluateEchelonUrgentControl(m);
            if (urgentControl)
            {
                bool urgentMove = Time.time < m.UrgentRegroupUntil ||
                                  m.LeashRecallActive ||
                                  m.AssaultPerimeterRecallActive ||
                                  m.Order == EchelonOrder.PushAssault;
                EchelonRuntime.TickCompanionMovement(m, urgentMove);
                return;
            }

            if (EchelonRuntime.ShouldEnforceHoldFireLayer(m))
            {
                try { m.BotOwner.ShootData?.EndShoot(); } catch { }
                EchelonRuntime.TickCompanionMovement(m, false);
                return;
            }

            if (EchelonRuntime.ShouldRunCombatOrderLayer(m))
            {
                EchelonRuntime.TickCombatOrder(m);
                return;
            }

            if (EchelonRuntime.ShouldRunMeleeTacticsHook != null && EchelonRuntime.ShouldRunMeleeTacticsHook(m))
            {
                EchelonRuntime.TickMeleeTacticsHook?.Invoke(m);
                return;
            }

            if (m.Order == EchelonOrder.AreaSweep)
            {
                if (EchelonRuntime.CanWalkSweep(m)) EchelonRuntime.TickSweep(m);
                return;
            }

            bool inCombat = m.BotOwner.Memory != null && (m.BotOwner.Memory.HaveEnemy || m.BotOwner.Memory.IsUnderFire);
            if (inCombat || EchelonRuntime.HasVanguardFollowContact(m))
            {
                // Without BigBrain, keep Dolls moving with Commander whenever Commander pulls >12m away
                // instead of stalling on stale distant enemy memory!
                if (m.Order == EchelonOrder.Follow &&
                    (m.Player.Position - m.Commander.Position).sqrMagnitude > 12f * 12f)
                {
                    EchelonRuntime.TickCompanionMovement(m, false);
                }
                return;
            }

            EchelonRuntime.TickCompanionMovement(m, false);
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
                doll.BotOwner?.Mover?.Stop();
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

        private static bool constructingAlliedGroup;

        private static bool TryGetHostilityOverride(IBotsGroup ownedGroup, IPlayer person, out BotHostilityStatus overrideStatus, out string overrideRule)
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
                    if (EchelonRuntime.IsForbiddenNeutralTarget(person))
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

                if (ownedGroup != null && EchelonRuntime.IsProtectedFriendly(person))
                {
                    var concreteGroup = ownedGroup.TryCast<BotsGroup>();
                    if (concreteGroup != null && EchelonRuntime.IsBtrGroup(concreteGroup))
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

        private static bool ShouldBlockVanillaBrainMove(BotMover mover, Vector3 targetPos)
        {
            if (mover == null || EchelonRuntime.BigBrainBridgeActive || EchelonRuntime.IsIssuingEchelonMove || EchelonRuntime.ActiveMembers.Count == 0)
                return false;
            try
            {
                var bot = mover._owner;
                if (bot == null || !EchelonRuntime.TryGetMemberByBot(bot, out var m) || !m.IsAlive)
                    return false;

                if (m.IsDowned || m.HasUrgentRescueTask || EchelonRuntime.HasActiveTacticalAction(m) ||
                    EchelonRuntime.EvaluateEchelonUrgentControl(m) ||
                    EchelonRuntime.ShouldEnforceHoldFireLayer(m) ||
                    EchelonRuntime.ShouldRunCombatOrderLayer(m) ||
                    m.Order != EchelonOrder.Follow)
                {
                    return true;
                }

                bool inCombat = bot.Memory != null && (bot.Memory.HaveEnemy || bot.Memory.IsUnderFire);
                if (!inCombat)
                    return true;

                // Even in active combat without BigBrain, never let vanilla PMC brain override follow when Commander >12m away
                // or chase/patrol >38m away from Commander.
                if (m.Commander != null &&
                    ((m.Player.Position - m.Commander.Position).sqrMagnitude > 12f * 12f ||
                     (targetPos - m.Commander.Position).sqrMagnitude > 38f * 38f))
                {
                    return true;
                }
            }
            catch { }
            return false;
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
            return bot == null || !ShouldBlockVanillaBrainMove(__instance, bot.Position);
        }

        private static bool OnBotOwnerSprintPrefix(BotOwner __instance, bool val)
        {
            if (__instance == null || val) return true;
            return !ShouldBlockVanillaBrainMove(__instance.Mover, __instance.Position);
        }

        private static bool OnHostilityUpdatePrefix(BotGroupHostility __instance, IPlayer player, HostilityEvaluationResult status, ref bool __result, out bool __state)
        {
            __state = false;
            if (__instance == null || player == null || status == null)
                return true;
            var grp = __instance.OwnedGroup;
            if (grp == null) return true;

            // Rewrite disallowed Enemy transitions to Ally/Neutral instead of skipping UpdatePlayerHostilityCollection,
            // keeping BotGroupHostility's Enemies/Allies/Neutrals and LastHostilityStatus dictionaries 100% consistent!
            if (status.Hostility == BotHostilityStatus.Enemy &&
                TryGetHostilityOverride(grp.Cast<IBotsGroup>(), player, out var ovStatus, out var ovRule))
            {
                status.Hostility = ovStatus;
                status.Rule = ovRule;
                return true;
            }

            if (status.Hostility != BotHostilityStatus.Enemy)
                return true;
            __state = grp.IsEnemy(player);
            return true;
        }

        private static void OnHostilityUpdatePostfix(BotGroupHostility __instance, IPlayer player, HostilityEvaluationResult status, bool __result, bool __state)
        {
            if (__instance == null || player == null || status == null || status.Hostility != BotHostilityStatus.Enemy)
                return;
            var grp = __instance.OwnedGroup;
            if (grp == null) return;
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

        private static void OnPlayerManageAggressorPostfix(Player __instance, DamageInfo damageInfo)
        {
            try
            {
                if (__instance == null || EchelonRuntime.AlliedBotsGroup == null) return;
                var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = gw?.MainPlayer;
                if (main == null) return;

                bool hitProtected = Gfl2Ref.Same(__instance, main) || !__instance.IsAI || EchelonRuntime.IsEchelonProfile(__instance.ProfileId);
                if (!hitProtected) return;

                IPlayer attacker = damageInfo.Player?.iPlayer;
                if (attacker == null || EchelonRuntime.IsForbiddenNeutralTarget(attacker))
                    return;

                EchelonRuntime.LastSquadHitTime = Time.time;
                if (Gfl2Ref.Same(__instance, main)) EchelonRuntime.CommanderLastHitTime = Time.time;
                EchelonRuntime.AlliedBotsGroup.AddEnemy(attacker, EBotEnemyCause.addCauseGroup);
                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.BotOwner != null && m.IsAlive && !m.IsDowned)
                    {
                        try
                        {
                            EchelonRuntime.AlliedBotsGroup.ReportAboutEnemy(attacker, EEnemyPartVisibleType.Visible, m.BotOwner);
                            EchelonRuntime.AlliedBotsGroup.SetEnemyPos(attacker, attacker.Position, EEnemyPartVisibleType.Visible);
                        }
                        catch { }
                        break;
                    }
                }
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
                    if (main?.Inventory?.Equipment != null)
                    {
                        foreach (var ci in main.Inventory.Equipment.GetAllItems())
                        {
                            if (ci != null && !string.IsNullOrEmpty(ci.Id))
                                commanderItemIds.Add(ci.Id);
                        }
                    }
                }
                catch { }

                bool allowDowned = EchelonSettings.Current.RecoverLootFromDownedDolls;
                var rootCarriedItems = new List<Item>();
                var carrierNames = new List<string>();
                var packReports = new List<DollPackRaidReportPayload>(EchelonRuntime.ActiveMembers.Count);

                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m == null) continue;
                    bool dollSurvived = m.IsAlive && !m.IsDowned;
                    var survivingPackRoots = new List<Item>();

                    if (m.Player != null && (m.IsAlive || allowDowned))
                    {
                        int lootCountForThisDoll = 0;
                        var seenIds = new HashSet<string>(StringComparer.Ordinal);
                        var bp = Gfl2Cast.As<CompoundItem>(m.Player.Equipment?.GetSlot(EquipmentSlot.Backpack)?.ContainedItem);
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
                                    {
                                        rootCarriedItems.Add(topItem);
                                        lootCountForThisDoll++;
                                    }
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
                                var container = Gfl2Cast.As<CompoundItem>(m.Player.Equipment?.GetSlot(quickSlots[sIdx])?.ContainedItem);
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
                                        if (extracted && m.PromotedFromBackpackItemIds.Contains(topItem.Id) && !m.InitialItemIds.Contains(topItem.Id))
                                        {
                                            rootCarriedItems.Add(topItem);
                                            lootCountForThisDoll++;
                                        }
                                    }
                                }
                            }
                        }

                        if (lootCountForThisDoll > 0)
                            carrierNames.Add(m.Nickname);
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

                if (extracted && itemFactory != null && rootCarriedItems.Count > 0)
                {
                    var flatItems = itemFactory.TreeToFlatItems(WardrobeIl2CppCompat.ToIl2CppList(rootCarriedItems).Cast<Il2CppSystem.Collections.Generic.IEnumerable<Item>>());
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

            // Synchronous post during game-stop ensures mail reaches SPT Server BEFORE MainMenu loads!
            RequestHandler.PostJson("/character-appearance/v1/echelon/settle-loot", JsonConvert.SerializeObject(settleReq));
        }

        private static string ExtractSlug(string dollId)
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
                    if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var member) &&
                        (member.IsBagOpenByCommander || EchelonRuntime.ShouldSuppressBotFire(member)))
                    {
                        try { bot.ShootData?.EndShoot(); } catch { }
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
