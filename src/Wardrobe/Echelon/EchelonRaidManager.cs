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
using DemoFrame = Gfl2.ExiliumProgression.Client.DemoFrame;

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
        [JsonIgnore] internal int requestedTier;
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
        public int demoTier;
        public string location;
        public EchelonSlotPayload[] slots;
    }

    [Serializable]
    internal sealed class EchelonGeneratedMemberDto
    {
        [JsonIgnore] internal int confirmedTier;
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
        public string itemsJson;
        public bool englishMail;
    }

    internal sealed partial class EchelonRaidManager : IDisposable
    {
        private static EchelonRaidManager activeInstance;
        internal static Player TransitCommander416()
        {
            var game = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (game == null || !ReferenceEquals(activeInstance?.currentWorld, game) ||
                EchelonRuntime.LootSettledForCurrentRaid) return null;
            var commander = game.MainPlayer;
            return commander != null && commander.IsYourPlayer && commander.HealthController?.IsAlive == true
                ? commander : null;
        }
        private static FieldInfo SpawnerBotCreatorField => EftReflectionBindings.SpawnerBotCreatorField;
        private static FieldInfo SpawnerDeadBodiesField => EftReflectionBindings.SpawnerDeadBodiesField;
        private static FieldInfo SpawnerAllPlayersField => EftReflectionBindings.SpawnerAllPlayersField;
        private static FieldInfo SpawnerInSpawnProcessField => EftReflectionBindings.SpawnerInSpawnProcessField;
        private static FieldInfo OwnerLocationField => EftReflectionBindings.OwnerLocationField;
        private static readonly FieldInfo SpawnerAllBotZonesField = AccessTools.Field(typeof(BotSpawner), "_allBotZones");
        private static readonly FieldInfo SpawnerOpenedZonesField = AccessTools.Field(typeof(BotSpawner), "_openedZones");
        private static readonly FieldInfo SpawnerZonesPatrolsField = AccessTools.Field(typeof(BotSpawner), "_zonesPatrols");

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
        private EscortPreparation pendingPreparation;
        private AIBossPlayer activeAiBossCommander;
        private readonly Dictionary<EchelonMemberState, float> pendingBladeSpawns = new Dictionary<EchelonMemberState, float>();
        private float nextBladeCheck;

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
        private static FieldInfo shootDataOwnerField;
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
            voiceAlertsEnemiesConfig = plugin.Config.Bind("Echelon", "TacticalVoiceAlertsEnemies", false,
                "有声指令惊动敌人\n开启后，通过长按 Y 战术轮盘发出的有声指令会同步向附近敌方 AI 广播语音声源（停火静音手势不受影响）。");
            commandWheelHoldSecondsConfig = plugin.Config.Bind("Echelon", "CommandWheelHoldSeconds", 0.13f,
                new ConfigDescription(
                    "指令轮盘长按时间\n长按 Y 呼出战术指令轮盘所需的按住时长（秒，原版为 0.20s）。轻按 Y 仍正常触发原版快捷语音。",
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
                var loseTarget = AccessTools.DeclaredMethod(typeof(BotAimingData), nameof(BotAimingData.LoseTarget), Type.EmptyTypes);
                if (loseTarget != null)
                {
                    harmony.Patch(
                        loseTarget,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(KeepCombatAimPrefix416)));
                }
                var addEnemy = AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddEnemy), new[] { typeof(IPlayer), typeof(EBotEnemyCause) });
                if (addEnemy != null)
                {
                    harmony.Patch(
                        addEnemy,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotsGroupAddEnemyPrefix)),
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBotsGroupAddEnemyPostfix)));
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
                var hiddenInsideAlive = AccessTools.DeclaredMethod(
                    typeof(SearchController),
                    nameof(SearchController.HiddenInsideAnotherAlivePlayer),
                    new[] { typeof(ItemAddress) });
                if (hiddenInsideAlive != null)
                {
                    harmony.Patch(
                        hiddenInsideAlive,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnSearchHiddenInsideAlivePlayerPrefix)));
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

                var fikaCoopGameType = AccessTools.TypeByName("Fika.Core.Main.GameMode.CoopGame");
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
                    shootDataOwnerField = AccessTools.Field(shootDataType, "_owner");
                    if (shootDataOwnerField != null)
                    {
                        try { shootDataOwnerRef = AccessTools.FieldRefAccess<BotOwner>(shootDataType, "_owner"); } catch { }
                    }
                    var shootMethod = AccessTools.DeclaredMethod(shootDataType, "Shoot", Type.EmptyTypes);
                    if (shootDataOwnerField != null && shootMethod != null)
                    {
                        harmony.Patch(
                            shootMethod,
                            prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnShootDataShootPrefix)),
                            postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(ConfirmTrigger416)));
                    }
                }

                // HarmonyX can run SAIN's ShootData prefix even when ours returns false.
                // That prefix presses the firearm directly. Gate the actual press too.
                var triggerMethod = AccessTools.DeclaredMethod(typeof(Player.FirearmController),
                    nameof(Player.FirearmController.SetTriggerPressed), new[] { typeof(bool) });
                if (triggerMethod != null)
                    harmony.Patch(triggerMethod, prefix: new HarmonyMethod(typeof(EchelonRaidManager),
                        nameof(GuardEscortTrigger416)) { priority = HarmonyLib.Priority.Last });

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
                var showDropdown = AccessTools.DeclaredMethod(
                    typeof(EFT.UI.Gestures.GesturesQuickPanel),
                    nameof(EFT.UI.Gestures.GesturesQuickPanel.ShowDropdown),
                    Type.EmptyTypes);
                if (showDropdown != null)
                {
                    harmony.Patch(
                        showDropdown,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnGesturesShowDropdownPrefix)));
                }
                var closeDropdown = AccessTools.DeclaredMethod(
                    typeof(GamePlayerOwner),
                    nameof(GamePlayerOwner.CloseMumbleDropdown),
                    Type.EmptyTypes);
                if (closeDropdown != null)
                {
                    harmony.Patch(
                        closeDropdown,
                        prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnCloseMumbleDropdownPrefix)));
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
                var mumbleDropdown = AccessTools.DeclaredMethod(
                    typeof(GamePlayerOwner),
                    nameof(GamePlayerOwner.MumbleDropdown),
                    new[] { typeof(bool) });
                if (mumbleDropdown != null)
                {
                    harmony.Patch(
                        mumbleDropdown,
                        transpiler: new HarmonyMethod(typeof(EchelonRaidManager), nameof(TranspileMumbleDropdown)));
                }

                LobbyBridge?.InstallPatches(harmony);
                EchelonRuntime.InstallObservers416(harmony);
                Rescue?.InstallPatches(harmony);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional patch setup warning: " + e.GetBaseException().Message);
            }
            try
            {
                var canShoot = AccessTools.DeclaredMethod(typeof(AIUtility), nameof(AIUtility.CanShoot),
                    new[] { typeof(BotOwner), typeof(EnemyInfo) });
                if (canShoot == null) throw new MissingMethodException("AIUtility.CanShoot(BotOwner, EnemyInfo)");
                harmony.Patch(canShoot, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBladeCanShootPrefix)));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[Melee] Sight source patch unavailable: " + e.GetBaseException().Message);
            }
        }

        public void Dispose()
        {
            EchelonRuntime.OnMedicRemoteStim -= HandleMedicRemoteStimVoice;
            CancelRaidTasks();
            EchelonRuntime.ClearRaidState();
            EchelonRuntime.ResetObservers416();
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
            if (ReferenceEquals(activeInstance, this))
                activeInstance = null;
        }

        internal void DrawGui()
        {
            Rescue?.DrawOnGui();
            DrawTacticalCommandHud();
        }

        private void CancelRaidTasks()
        {
            pendingPreparation = null;
            pendingBladeSpawns.Clear();
            nextBladeCheck = 0f;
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

            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool inBattleRaid = gw != null && !(gw is HideoutGameWorld);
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

            if (!ReferenceEquals(currentWorld, gw))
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
                DemoRoleSkills.Tick(null);
                CloseCommandWheel();
                ClearCustomInteractionMenu();
                return;
            }

            if (!spawnTriggeredForWorld)
            {
                // GameWorld and the host's PMC are available while EFT is still loading
                // the first waves. Only profile and resource work may run in this window.
                if (raidCts == null && CanPrepareEscorts(gw, mainPlayer))
                {
                    raidCts = new CancellationTokenSource();
                    if (ShouldSpawnOnThisMachine())
                        BeginEscortPreparation(gw, mainPlayer, raidCts.Token);
                }

                // Placement, team binding and native activation still require the final
                // spawn, live zones and the original 1.6 s raid-start settle window.
                if (IsRaidReadyForEscortSpawn(mainPlayer, out _))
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
                DemoRoleSkills.Tick(null);
                CloseCommandWheel();
                return;
            }

            EchelonRuntime.EnsureSainReads416();
            TickPostActivationBindings(mainPlayer);
            Gfl2.ExiliumProgression.Client.DemoFrameArmor.Tick();
            SyncDynamicFriendlyAlliesPeriodic(gw, mainPlayer);
            Rescue?.Tick(mainPlayer);
            DemoRoleSkills.Tick(mainPlayer);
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
                    requestedTier = DemoFrame.NormalizeTier(cfg.DemoTier),
                    seat = seat,
                    dollId = dollId,
                    nickname = charName,
                    loadoutMode = "signature",
                    buildId = "",
                    armoryTpl = "",
                    snapshotJson = ""
                });
            }
            return result;
        }

        private List<EchelonSlotPayload> BuildRequestedSlots(Player mainPlayer)
        {
            return BuildRequestedSlotsForProfile(mainPlayer?.ProfileId, includeUndeployed: false);
        }

        private sealed class EscortPreparation
        {
            internal Player Commander;
            internal string Location;
            internal List<EchelonSlotPayload> Slots;
            internal Task<List<(EchelonGeneratedMemberDto Dto, Profile Profile)>> Loading;

            internal bool Matches(Player player, string location, List<EchelonSlotPayload> slots)
            {
                if (!ReferenceEquals(player, Commander) || !string.Equals(Location, location, StringComparison.OrdinalIgnoreCase)
                    || slots.Count != Slots.Count) return false;
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i].seat != Slots[i].seat || slots[i].dollId != Slots[i].dollId ||
                        slots[i].requestedTier != Slots[i].requestedTier)
                        return false;
                return true;
            }
        }

        private static bool CanPrepareEscorts(GameWorld gw, Player player)
        {
            if (player.Side == EPlayerSide.Savage || string.IsNullOrEmpty(player.ProfileId)
                || string.IsNullOrEmpty(gw.LocationId) || !Singleton<AbstractGame>.Instantiated
                || Singleton<AbstractGame>.Instance == null || !Singleton<ObjectsFactory>.Instantiated) return false;
            var status = Singleton<AbstractGame>.Instance.Status;
            return status == GameStatus.Running || status == GameStatus.Runned
                || status == GameStatus.Starting || status == GameStatus.Started;
        }

        private void BeginEscortPreparation(GameWorld gw, Player mainPlayer, CancellationToken token)
        {
            try
            {
                var slots = BuildRequestedSlots(mainPlayer);
                if (slots.Count == 0 || token.IsCancellationRequested) return;
                pendingPreparation = new EscortPreparation
                {
                    Commander = mainPlayer, Location = gw.LocationId, Slots = slots,
                    Loading = PrepareEscortsAsync(gw.LocationId, slots, token)
                };
            }
            catch (Exception error)
            {
                Rendering.Plugin.Log?.LogWarning("[Escort416] Early preparation unavailable: " + error.Message);
            }
        }

        private async Task<List<(EchelonGeneratedMemberDto Dto, Profile Profile)>> PrepareEscortsAsync(
            string locId, List<EchelonSlotPayload> slots, CancellationToken token)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                EchelonPrepareResponse resp = LobbyBridge?.TryConsumePreparedRaid(locId, slots);
                Rendering.Plugin.Log?.LogInfo($"[Escort416] prepare map={locId} seats={slots.Count} source={(resp == null ? "server" : "lobby")}");
                if (resp == null)
                {
                    var reqPayload = new EchelonPreparePayload
                    {
                        protocol = 1,
                        demoTier = slots[0].requestedTier,
                        location = locId,
                        slots = slots.ToArray()
                    };

                    string reqJson = JsonConvert.SerializeObject(reqPayload);
                    string respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/prepare-raid", reqJson);
                    token.ThrowIfCancellationRequested();
                    resp = string.IsNullOrEmpty(respJson) ? null : JsonConvert.DeserializeObject<EchelonPrepareResponse>(respJson);
                }

                // Conflict 2 Fix: ALWAYS await growth profiles even when LobbyBridge pre-cache hits,
                // so body-frame Lv.1-6 skills, HP curves, and Bulwark Lv.1 +20% HP are never skipped!
                var growth = EchelonRuntime.WaitForGrowthProfiles?.Invoke();
                if (growth != null) await growth;
                await SwitchToMainThread();
                token.ThrowIfCancellationRequested();

                if (resp?.members == null || resp.members.Length == 0)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Server returned 0 prepared members (error=" + (resp?.error ?? "none") + ").");
                    return null;
                }

                var objectsFactory = Singleton<ObjectsFactory>.Instantiated ? Singleton<ObjectsFactory>.Instance : null;
                if (objectsFactory == null) return null;

                // The old 4.1.6 server has no echo and equips the entire squad at rank three.
                int confirmedTier = DemoFrame.NormalizeTier(resp.demoTier);
                if (confirmedTier == 5 && slots[0].requestedTier != 5)
                {
                    Rendering.Plugin.Log?.LogWarning("[Escort416] Discarded a stale Lv.5 squad response.");
                    return null;
                }
                if (confirmedTier != slots[0].requestedTier)
                    Rendering.Plugin.Log?.LogWarning($"[Escort416] Requested Lv.{slots[0].requestedTier}, server supplied Lv.{confirmedTier}.");

                // Do not bind actors here. A different mod may still claim a seat during loading.
                var orderedMembers = new List<EchelonGeneratedMemberDto>(slots.Count);
                foreach (var slot in slots)
                {
                    var entry = Array.Find(resp.members, x => x != null && x.seat == slot.seat &&
                        string.Equals(x.dollId, slot.dollId, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(x.profileJson));
                    if (entry != null) orderedMembers.Add(entry);
                }
                if (orderedMembers.Count == 0) return null;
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
                        var descriptor = dto.profileJson.ParseJsonTo<ProfileDescriptor>();
                        if (descriptor == null) continue;
                        if (descriptor.Info != null)
                        {
                            descriptor.Info.MemberCategory = EMemberCategory.UniqueId;
                            descriptor.Info.SelectedMemberCategory = EMemberCategory.UniqueId;
                        }
                        dto.confirmedTier = confirmedTier;
                        DemoFrame.PrepareProfile(descriptor, dto.dollId, confirmedTier);
                        profile = new Profile(descriptor);
                    }
                    catch (Exception pe)
                    {
                        Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Skipping malformed doll profile JSON: " + pe.Message);
                        continue;
                    }

                    CustomizationFallback.SanitizeProfile(profile);

                    if (EchelonRuntime.EscortFixActive416)
                    {
                        EchelonRuntime.NotePreparedEscortSeat416(profile.Id, dto.seat);
                    }

                    ICollection<ResourceKey> keys = profile.GetAllPrefabPaths(false)?.ToList();
                    if (keys != null && keys.Count > 0)
                    {
                        CustomizationFallback.FilterValidResources(ref keys);
                        if (keys != null) allResourceKeys.AddRange(keys.Where(k => k != null && !string.IsNullOrEmpty(k.path)));
                    }
                    try
                    {
                        EchelonRuntime.CollectExtraPreloadResourceKeys?.Invoke(profile, allResourceKeys);
                    }
                    catch { }

                    preparedList.Add((dto, profile));
                }

                if (preparedList.Count == 0 || token.IsCancellationRequested)
                    return null;

                Rendering.Plugin.Log?.LogInfo($"[Escort416] profiles map={locId} seats={preparedList.Count} ms={timer.ElapsedMilliseconds}");
                timer.Restart();
                if (allResourceKeys.Count > 0)
                {
                    var distinctKeys = allResourceKeys
                        .GroupBy(k => k.path, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToArray();

                    await objectsFactory.LoadBundlesAndCreatePools(
                        ObjectsFactory.PoolsCategory.Raid,
                        ObjectsFactory.AssemblyType.Local,
                        distinctKeys,
                        JobYieldPriority.Immediate,
                        new Progress<InitLevelProgress>(),
                        token);
                    await SwitchToMainThread();
                }

                token.ThrowIfCancellationRequested();
                Rendering.Plugin.Log?.LogInfo($"[Escort416] resources map={locId} ms={timer.ElapsedMilliseconds}");
                return preparedList;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
            catch (Exception error)
            {
                Rendering.Plugin.Log?.LogWarning($"[Escort416] Preparation failed on {locId}: {error.GetBaseException().Message}");
                return null;
            }
        }

        private static void ActivateEscort(BotSpawner spawner, BotOwner bot, BotCreationData data, Action<BotOwner> onCreated)
        {
            // The 40743 creator can finish its Task before the actual spawn callback.
            // Only the synchronous callback consumes _inSpawnProcess. Pair it here so a
            // delayed, cancelled or dropped request never borrows another wave's slot.
            var field = SpawnerInSpawnProcessField;
            int before = (int)field.GetValue(spawner);
            field.SetValue(spawner, before + 1);
            try
            {
                spawner.ActivateBotCallback(bot, data, b =>
                {
                    // Account for this live escort only. Zero means unlimited in EFT.
                    if (spawner.MaxBots > 0 && spawner.MaxBots < int.MaxValue)
                        spawner.MaxBots++;
                    onCreated(b);
                }, false, Stopwatch.StartNew());
            }
            catch
            {
                // A failing OnBotCreated subscriber can interrupt EFT before its decrement.
                int current = (int)field.GetValue(spawner);
                if (current > before) field.SetValue(spawner, current - 1);
                throw;
            }
        }

        private async Task SpawnEchelonSafeAsync(GameWorld gw, Player mainPlayer, CancellationToken token)
        {
            try
            {
                var early = pendingPreparation;
                pendingPreparation = null;
                if (mainPlayer == null || mainPlayer.Side == EPlayerSide.Savage || token.IsCancellationRequested)
                    return;

                var slots = BuildRequestedSlots(mainPlayer);
                if (slots.Count == 0)
                {
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] No active deployable escort slots configured for this raid.");
                    return;
                }

                string locId = string.IsNullOrEmpty(gw.LocationId) ? "factory4_day" : gw.LocationId;
                bool reuse = early != null && early.Matches(mainPlayer, locId, slots);
                var timer = Stopwatch.StartNew();
                Rendering.Plugin.Log?.LogInfo($"[Escort416] ready map={locId} matched={reuse} loaded={reuse && early.Loading.IsCompleted}");
                var preparedList = reuse ? await early.Loading : null;
                await SwitchToMainThread();
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(gw, currentWorld) || gw == null || !ReferenceEquals(gw.MainPlayer, mainPlayer)) return;
                // A failed early request gets one normal attempt when the raid is ready.
                if (preparedList == null)
                    preparedList = await PrepareEscortsAsync(locId, slots, token);
                await SwitchToMainThread();
                if (preparedList == null || token.IsCancellationRequested || !ReferenceEquals(gw, currentWorld)
                    || gw == null || mainPlayer == null || !ReferenceEquals(gw.MainPlayer, mainPlayer) || !mainPlayer.HealthController.IsAlive)
                    return;

                var botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
                var botsController = botGame?.BotsController;
                var botSpawner = botsController?.BotSpawner;
                if (botSpawner == null) return;
                var botCreator = SpawnerBotCreatorField?.GetValue(botSpawner) as IBotCreator;
                var deadBodies = SpawnerDeadBodiesField?.GetValue(botSpawner) as DeadBodiesController;
                var allPlayers = SpawnerAllPlayersField?.GetValue(botSpawner) as List<Player>;
                if (botCreator == null) return;
                if (SpawnerInSpawnProcessField == null)
                    throw new MissingFieldException("BotSpawner", "_inSpawnProcess");

                // A discarded preload must never change the active world's damage or armor rules.
                DemoFrame.BeginRaid(preparedList[0].Dto.confirmedTier);
                Rendering.Plugin.Log?.LogInfo($"[Escort416] deploy map={locId} seats={preparedList.Count} tier={DemoFrame.Tier} waitMs={timer.ElapsedMilliseconds}");
                foreach (var (dto, profile) in preparedList)
                {
                    AppearanceLifecycle.RememberProfileRole(profile);
                    string eqId = profile.Inventory?.Equipment?.Id.ToString() ?? dto.equipmentId ?? "";
                    owner.RegisterLocalEscortImmediate(profile.Id, eqId, dto.nickname, dto.seat);
                    EchelonRuntime.PreRegisterExpectedMember(profile.Id, eqId, dto.seat);
                }
                owner.RequestImmediateSync();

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

                var submitted = new HashSet<int>();
                bool dispatchFinished = false;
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
                    BotCreationData creationData = await BotCreationData.Create(dataParams, botCreator, 0, botSpawner);
                    await SwitchToMainThread();
                    token.ThrowIfCancellationRequested();
                    if (creationData == null || !submitted.Add(dto.seat)) continue;

                    creationData.AddProfile(profile);
                    creationData.AddPosition(spawnPos, corePointId);

                    var posNote = new PositionNote(spawnPos, corePointId, false);
                    var seatTimer = Stopwatch.StartNew();

                    BotsGroup GroupResolver(BotOwner bot, BotZone zone)
                    {
                        token.ThrowIfCancellationRequested();
                        if (sharedSquadGroup == null)
                        {
                            var initialEnemies = botSpawner.GetBotEnemiesList(bot)?.ToList() ?? new List<BotOwner>();
                            sharedSquadGroup = new BotsGroup(zone, botGame, bot, initialEnemies, deadBodies, allPlayers ?? new List<Player>(), false);
                            ConfigureAlliedBotsGroup(sharedSquadGroup, gw, mainPlayer);
                            botSpawner.Groups?.AddNoKey(sharedSquadGroup, zone);
                            EchelonRuntime.AlliedBotsGroup = sharedSquadGroup;
                            SyncBidirectionalHostility(gw, mainPlayer);
                            if (dispatchFinished) sharedSquadGroup.Lock();
                        }
                        else
                        {
                            sharedSquadGroup.AddMember(bot, false);
                        }
                        return sharedSquadGroup;
                    }

                    bool callbackInvoked = false;
                    void OnBotCreatedCallback(BotOwner botOwner)
                    {
                        if (callbackInvoked || token.IsCancellationRequested || gw == null || !ReferenceEquals(gw, currentWorld)) return;
                        callbackInvoked = true;
                        try
                        {
                            Rendering.Plugin.Log?.LogInfo($"[Escort416] callback map={locId} seat={dto.seat} ms={seatTimer.ElapsedMilliseconds}");
                            ActivateEscort(botSpawner, botOwner, creationData, b =>
                            {
                                FinalizeActivatedDoll(b, dto, mainPlayer, squadGroupId, aiBossCommander, sharedSquadGroup);
                            });
                        }
                        catch (Exception actEx)
                        {
                            Rendering.Plugin.Log?.LogError("[GFL2-Echelon] Bot activation callback error: " + actEx);
                        }
                    }

                    Rendering.Plugin.Log?.LogInfo($"[Escort416] submit map={locId} seat={dto.seat} ms={timer.ElapsedMilliseconds}");
                    EchelonRuntime.IsSpawningEscort = true;
                    try
                    {
                        await botCreator.ActivateBot(profile, posNote, closestZone, false, GroupResolver, OnBotCreatedCallback, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception error)
                    {
                        Rendering.Plugin.Log?.LogWarning($"[Escort416] Activation failed on {locId} seat={dto.seat}: {error.GetBaseException().Message}");
                    }
                    finally
                    {
                        EchelonRuntime.IsSpawningEscort = false;
                    }
                    await SwitchToMainThread();
                    await Task.Delay(180, token);
                    await SwitchToMainThread();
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
                        if (ReferenceEquals(p, mainPlayer) || !p.IsAI || EchelonRuntime.IsProtectedFriendly(p))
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
            BotsGroup squadGroup)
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
                if (EchelonRuntime.RoleOf(memberState) == EchelonRole.Melee)
                    pendingBladeSpawns[memberState] = nowUnscaled + 3f;

                // Immediate frame-0 Host-Proximity Spawn Lock: if ABPS (PmcSpawnHookPatch / TryToSpawnInZonePatch),
                // SPT, or SWAG relocated this PMC Doll to a distant map spawn point, snap her right beside Host now
                // BEFORE ORBIT GhostSpawnActivationPatch (>135m sleep) or StandBy can evaluate distance!
                EnforcePostSpawnHostProximity(memberState, mainPlayer);

                TryBindDollPostActivation(memberState, mainPlayer, aiBossCommander);
                owner.RefreshBodyAppearanceImmediate(botPlayer.PlayerBody, botPlayer.ProfileId);
                Banter.NotifyDollDeployed(memberState);
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Reserve] seat={memberState.Seat} secure={EchelonRuntime.SecureAmmoCount(botPlayer)}");

                NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{EchelonWheelText.Member(memberState)} deployed. Hold Y for orders · F nearby for pack or revive." : $"【艾莫号通讯】{memberState.Nickname} 已部署（长按 Y 呼出战术轮盘 · 近身 F 调取携行包/紧急施救）"));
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
                if (!(SpawnerBotCreatorField?.GetValue(botSpawner) is IBotCreator))
                    return false;
                var allZones = SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[];
                if (allZones != null)
                {
                    for (int i = 0; i < allZones.Length; i++)
                    {
                        if (allZones[i] != null)
                            return true;
                    }
                }
                var zp = SpawnerZonesPatrolsField?.GetValue(botSpawner) as System.Collections.IDictionary;
                if (zp != null && zp.Count > 0)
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
                SanitizeZoneArray(SpawnerOpenedZonesField?.GetValue(botSpawner) as BotZone[]);
                SanitizeZoneArray(SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[]);
                if (SpawnerZonesPatrolsField?.GetValue(botSpawner) is System.Collections.IDictionary zp)
                {
                    foreach (var key in zp.Keys)
                    {
                        if (key is BotZone bz && bz != null)
                            SanitizeSingleBotZone(bz);
                    }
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

            try { ScanCandidates(SpawnerOpenedZonesField?.GetValue(botSpawner) as BotZone[]); } catch { }
            if (bestZone == null)
            {
                try { ScanCandidates(SpawnerAllBotZonesField?.GetValue(botSpawner) as BotZone[]); } catch { }
            }
            if (bestZone == null)
            {
                try
                {
                    if (SpawnerZonesPatrolsField?.GetValue(botSpawner) is System.Collections.IDictionary zp)
                    {
                        var zList = new List<BotZone>();
                        foreach (var k in zp.Keys) if (k is BotZone bz && bz != null) zList.Add(bz);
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

            if (horizSq > 8.5f * 8.5f || vertGap > 2.20f || (!m.InitialSpawnProximityChecked && blockedByWall && horizSq > 4.2f * 4.2f))
            {
                m.Commander = mainPlayer;
                if (EchelonRuntime.ForceSafeTeleportToCommander(m, Time.time))
                {
                    m.InitialSpawnProximityChecked = true;
                    m.PostSpawnAnchorUntil = 0f;
                }
            }
            else
            {
                // Once confirmed spawned cleanly beside Host, release post-spawn anchor immediately so normal hallway movement is never snapped back!
                m.InitialSpawnProximityChecked = true;
                m.PostSpawnAnchorUntil = 0f;
            }
        }

        private void TickPostActivationBindings(Player mainPlayer)
        {
            float nowUnscaled = Time.unscaledTime;
            bool checkBlades = pendingBladeSpawns.Count != 0 && nowUnscaled >= nextBladeCheck;
            if (checkBlades) nextBladeCheck = nowUnscaled + 0.25f;
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m == null || !m.IsAlive) continue;
                if (nowUnscaled <= m.PostSpawnAnchorUntil)
                    EnforcePostSpawnHostProximity(m, mainPlayer);
                if (!m.PostActivationBound)
                    TryBindDollPostActivation(m, mainPlayer, activeAiBossCommander);
                if (checkBlades && !m.IsDowned && pendingBladeSpawns.TryGetValue(m, out float warnAt))
                    CheckBladeSpawn(m, nowUnscaled, warnAt);
            }
        }

        private void CheckBladeSpawn(EchelonMemberState m, float now, float warnAt)
        {
            var bot = m.BotOwner;
            if (bot == null || bot.BotState == EBotState.Disposed)
            {
                pendingBladeSpawns.Remove(m);
                return;
            }
            string status;
            try
            {
                if (bot.BotState == EBotState.Active)
                {
                    pendingBladeSpawns.Remove(m);
                    return;
                }
                status = PrepareBladeSensors(m, bot);
                if (status == null)
                {
                    pendingBladeSpawns[m] = now + 3f;
                    return;
                }
            }
            catch (Exception e)
            {
                if (now < warnAt) return;
                status = e.ToString();
            }
            if (now < warnAt) return;
            pendingBladeSpawns[m] = now + 30f;
            Rendering.Plugin.Log?.LogWarning($"[Melee] {m.CharacterSlug} state={bot.BotState} waiting={status}");
        }

        // EFT 40743 only finishes weapon readiness when a firearm is equipped. A knife
        // completes the selector, but leaves BotOwner.UpdateManual waiting in PreActive.
        private static string PrepareBladeSensors(EchelonMemberState m, BotOwner bot)
        {
            if (bot.BotState != EBotState.PreActive) return "PreActive";
            var wm = bot.WeaponManager;
            if (wm?.Melee == null || wm.Selector == null) return "weapon manager";
            if (wm.IsReady) return "native activation";
            if (wm.ShootController != null || wm.Selector.IsChanging ||
                !(m.Player.HandsController is IKnifeController knife)) return "knife hands";
            if (!HasBladeOnlyLoadout(m.Player, knife)) return "pure blade loadout";

            if (!ReferenceEquals(wm.Melee.KnifeController, knife))
                wm.UpdateHandsController(knife, out _);
            if (!wm.IsMelee || !wm.Selector.IsWeaponReady ||
                !ReferenceEquals(wm.Melee.KnifeController, knife)) return "knife selector";

            var sensor = bot.LookSensor;
            var look = bot.Settings?.FileSettings?.Look;
            if (sensor == null || look == null) return "look settings";
            var root = bot.WeaponRoot;
            if (!HasBladePosition(root) || !HasBladePosition(bot.MyHead)) return "weapon root or head";

            // LookSensor.Init requires CurrentWeapon.Template. Match the non-firearm
            // setup and native range floors without reading a nonexistent gun. The
            // sensor's cached fireport may have no Transform on a scabbard-only bot.
            sensor._weaponRootTransform = root;
            sensor._canLookThroughGrassBySettings = look.LOOK_THROUGH_GRASS;
            sensor.SetLookThroughGrass(look.LOOK_THROUGH_GRASS);
            sensor.MaxShootDist = 30f;
            sensor._weaponShootDistMaxSqr = sensor.MaxShootDist * sensor.MaxShootDist;
            sensor._preferedFireDist = 20f;
            m.Player.BeingHitAction -= sensor.OnGetHit;
            if (!look.LOOK_THROUGH_GRASS && look.LOOK_THROUGH_PERIOD_BY_HIT > 0f)
                m.Player.BeingHitAction += sensor.OnGetHit;
            wm.IsReady = true;
            return null;
        }

        private static bool HasBladePosition(BifacialTransform bone)
        {
            if (bone == null || (bone.UseImitation ? bone._positionImitator == null : bone.Original == null))
                return false;
            return bone.position.sqrMagnitude < float.PositiveInfinity;
        }

        internal static bool HasBladeOnlyLoadout(Player player, IKnifeController knife)
        {
            var eq = player.Equipment;
            return eq != null && knife.Item != null &&
                ReferenceEquals(eq.GetSlot(EquipmentSlot.Scabbard)?.ContainedItem, knife.Item) &&
                eq.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem == null &&
                eq.GetSlot(EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem == null &&
                eq.GetSlot(EquipmentSlot.Holster)?.ContainedItem == null;
        }

        // BotMemory.AddEnemy also checks visibility directly through bot.Fireport.
        // Leave the player's bone wrappers intact for subsequent equipment changes.
        private static bool OnBladeCanShootPrefix(BotOwner bot, EnemyInfo enemyInfo, ref bool __result)
        {
            if (!EchelonRuntime.TryGetMemberByBot(bot, out var m) || !m.IsAlive ||
                EchelonRuntime.RoleOf(m) != EchelonRole.Melee ||
                !(m.Player.HandsController is IKnifeController knife) || !HasBladeOnlyLoadout(m.Player, knife))
                return true;
            var port = bot.Fireport;
            if (port != null && (port.AccumulatePositionAndRotation ||
                (port.UseImitation ? port._positionImitator != null : port.Original != null)))
                return true;

            var root = bot.WeaponRoot;
            __result = enemyInfo != null && HasBladePosition(root) && AIUtility.CanShoot(root.position, enemyInfo);
            return false;
        }

        private static void TryBindDollPostActivation(EchelonMemberState m, Player mainPlayer, AIBossPlayer aiBossCommander)
        {
            if (m == null || m.PostActivationBound) return;
            var botOwner = m.BotOwner;
            if (botOwner == null || mainPlayer == null) return;
            // Wait until BotOwner.PreActivate has attached BotsGroup, PatrollingData, Tactic, and Settings
            if (botOwner.BotsGroup?.BotZone == null || botOwner.PatrollingData == null || botOwner.Tactic == null)
                return;
            if (botOwner.Settings?.FileSettings == null)
                return;
            var privateSettings = EchelonRuntime.EnsurePrivateBotFileSettings(botOwner);
            if (privateSettings == null)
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
                if (privateSettings.Mind != null)
                {
                    privateSettings.Mind.CAN_STAND_BY = false;
                    botOwner.Settings.GetAlwaysFriendlyBotTypes()?.Clear();
                    botOwner.Settings.GetFriendlyBotTypes()?.Clear();
                    botOwner.Settings.GetFriendNoWarnBotTypes()?.Clear();
                    botOwner.Settings.GetWarnBotTypes()?.Clear();
                }
                if (privateSettings.Shoot != null)
                {
                    privateSettings.Shoot.VALIDATE_MALFUNCTION_CHANCE = 0;
                }
                if (botOwner.WeaponManager?.Malfunctions != null)
                {
                    botOwner.WeaponManager.Malfunctions._ignoreMalfunction = true;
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
                if (!(c is CharacterController) && cachedHitColliderLayer >= 0 && c.gameObject.layer == cachedHitColliderLayer)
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
                    if (friend == null || ReferenceEquals(friend, dollPlayer)) continue;
                    if (!ReferenceEquals(friend, mainPlayer) && !EchelonRuntime.IsProtectedFriendly(friend))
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
            if (!p.IsAI || ReferenceEquals(p, mainPlayer) || EchelonRuntime.IsProtectedFriendly(p) || EchelonRuntime.IsForbiddenNeutralTarget(p))
                return false;
            if (ReferenceEquals(enemyGroup, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(enemyGroup))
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
                var orbitBrainLayer = AccessTools.TypeByName("Orbit.Brain.OrbitBrainLayer");
                if (orbitBrainLayer != null)
                {
                    var isExcluded = AccessTools.DeclaredMethod(orbitBrainLayer, "IsExcludedRole", new[] { typeof(BotOwner) });
                    if (isExcluded != null)
                    {
                        harmony.Patch(isExcluded, postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitIsExcludedRolePostfix)));
                    }
                }

                var orbitManager = AccessTools.TypeByName("Orbit.Core.OrbitManager");
                if (orbitManager != null)
                {
                    var addAgent = AccessTools.DeclaredMethod(orbitManager, "AddAgent", new[] { typeof(BotOwner) });
                    if (addAgent != null)
                    {
                        harmony.Patch(addAgent, prefix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnOrbitAddAgentPrefix)));
                    }
                }

                var dormancy = AccessTools.TypeByName("Orbit.Systems.DormancySystem");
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

        private static void OnBotsGroupAddMemberPostfix(BotsGroup __instance, BotOwner ally)
        {
            try
            {
                if (__instance == null || ally == null || EchelonRuntime.AlliedBotsGroup == null) return;
                if (ReferenceEquals(__instance, EchelonRuntime.AlliedBotsGroup)) return;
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

        private static readonly System.Reflection.FieldInfo SelectorHolsterField =
            AccessTools.Field(typeof(BotWeaponSelector), "_holsterItem");
        private static readonly System.Reflection.FieldInfo SelectorMeleeField =
            AccessTools.Field(typeof(BotWeaponSelector), "_melee");
        private static readonly System.Reflection.FieldInfo SelectorMainWeaponSlotField =
            AccessTools.Field(typeof(BotWeaponSelector), "_mainWeapon");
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

                var meleeItem = SelectorMeleeField.GetValue(__instance) as Item;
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
                Comfort.Common.Callback<IHandsController> safeCallback = result =>
                {
                    if (System.Threading.Interlocked.Exchange(ref completed, 1) != 0) return;
                    try
                    {
                        if (onSpawn != null)
                            onSpawn(result);
                        else if (SelectorOnWeaponTakenMethod != null)
                            SelectorOnWeaponTakenMethod.Invoke(__instance, new object[] { result });
                        else
                            __instance.IsChanging = false;
                    }
                    catch
                    {
                        __instance.IsChanging = false;
                    }
                };

                try
                {
                    var hands = player.HandsController;
                    if (hands != null && ReferenceEquals(hands.Item, meleeItem))
                        safeCallback(new Comfort.Common.Result<IHandsController>(hands));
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

        private static bool OnSearchHiddenInsideAlivePlayerPrefix(ItemAddress address, ref bool __result)
        {
            try
            {
                var owner = address?.Container?.ParentItem?.Owner;
                if (owner is Player.PlayerInventoryController pic &&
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

                var fromOwner = item?.Owner as Player.PlayerInventoryController;
                var toOwner = to?.Container?.ParentItem?.Owner as Player.PlayerInventoryController;
                var ctrlOwner = itemController as Player.PlayerInventoryController;

                bool involvesCommander =
                    ReferenceEquals(fromOwner?.Player, main) ||
                    ReferenceEquals(toOwner?.Player, main) ||
                    ReferenceEquals(ctrlOwner?.Player, main);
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
            return EchelonRuntime.FindReachableTacticalNavPoint(mainPlayer.Position, mainPlayer.LookDirection, ang, 1.85f, 2.4f);
        }

        private static void TickFallbackMovementForUnboundMembers()
        {
            float nowUnscaled = Time.unscaledTime;
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m == null || !m.IsAlive || m.BotOwner == null || m.Commander == null)
                    continue;

                // If BigBrain is active AND actively polling this specific Doll's layers, let BigBrain drive cleanly
                if (EchelonRuntime.BigBrainBridgeActive && (nowUnscaled - m.LastBigBrainPollTime) <= 1.25f)
                    continue;

                if (m.IsDowned)
                {
                    EchelonRuntime.EnforceDownedDollImmobilization(m);
                    continue;
                }

                if (m.HasUrgentRescueTask && m.IsPrimaryRescuer && m.RescueTargetPlayer != null)
                {
                    EchelonRuntime.ExecuteRescueLogic(m);
                    continue;
                }

                if (EchelonRuntime.HasActiveTacticalAction(m))
                {
                    EchelonRuntime.TickTacticalAction(m);
                    continue;
                }

                // Match BigBrain: 165 Urgent -> 155 HoldFire -> 125 CombatOrder -> 112 Melee -> 61 AreaSweep -> 38 PeaceFollow
                bool urgentControl = EchelonRuntime.EvaluateEchelonUrgentControl(m);
                if (urgentControl)
                {
                    bool urgentMove = Time.time < m.UrgentRegroupUntil ||
                                      m.LeashRecallActive ||
                                      m.AssaultPerimeterRecallActive ||
                                      m.Order == EchelonOrder.PushAssault;
                    EchelonRuntime.TickCompanionMovement(m, urgentMove);
                    continue;
                }

                if (EchelonRuntime.ShouldEnforceHoldFireLayer(m))
                {
                    try { m.BotOwner.ShootData?.EndShoot(); } catch { }
                    EchelonRuntime.TickCompanionMovement(m, false);
                    continue;
                }

                if (EchelonRuntime.ShouldRunCombatOrderLayer(m))
                {
                    EchelonRuntime.TickCombatOrder(m);
                    continue;
                }

                if (EchelonRuntime.ShouldRunMeleeTacticsHook != null && EchelonRuntime.ShouldRunMeleeTacticsHook(m))
                {
                    EchelonRuntime.TickMeleeTacticsHook?.Invoke(m);
                    continue;
                }

                if (m.Order == EchelonOrder.AreaSweep)
                {
                    if (EchelonRuntime.CanWalkSweep(m)) EchelonRuntime.TickSweep(m);
                    continue;
                }

                bool inCombat = m.BotOwner.Memory != null && (m.BotOwner.Memory.HaveEnemy || m.BotOwner.Memory.IsUnderFire);
                if (inCombat || EchelonRuntime.HasVanguardFollowContact(m))
                    continue;

                EchelonRuntime.TickCompanionMovement(m, false);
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
                // A higher priority layer can take control without polling the sweep layer at all.
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.Order == EchelonOrder.AreaSweep && m.IsAlive && now - m.SweepLastWalkAt > 1f)
                        EchelonRuntime.PauseSweep(m, "other-layer");
                }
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
            // One dispatch gives its seats the same point and deadline. A later
            // solo assault must not inherit an earlier group's clear or timeout.
            int pending = 0;
            for (int i = 0; i < members.Count; ++i)
            {
                var m = members[i];
                if (m == null || !m.IsAlive || m.IsDowned || m.Order != EchelonOrder.PushAssault) continue;
                if (EchelonRuntime.DeferAutoRegroup416(m, now)) m.AssaultClearSince = -1f;
                else pending |= 1 << i;
            }
            for (int i = 0; pending != 0 && i < members.Count; ++i)
            {
                if ((pending & (1 << i)) == 0) continue;
                var leader = members[i];
                int group = 0;
                bool reached = false;
                for (int j = i; j < members.Count; ++j)
                {
                    if ((pending & (1 << j)) == 0) continue;
                    var peer = members[j];
                    if (j != i && (peer.AssaultObjectiveUntil != leader.AssaultObjectiveUntil ||
                        peer.AssaultObjectivePoint != leader.AssaultObjectivePoint)) continue;
                    group |= 1 << j;
                    reached |= peer.AssaultPointReached;
                }
                pending &= ~group;
                TickAssaultAutoReturn416(gw, now, leader, group, reached);
            }
        }

        private void TickAssaultAutoReturn416(GameWorld gw, float now, EchelonMemberState leader, int group, bool anyReached)
        {
            var members = EchelonRuntime.ActiveMembers;
            var sweepCenter = leader.AssaultObjectivePoint;
            bool expired = leader.AssaultObjectiveUntil > 0f && now >= leader.AssaultObjectiveUntil;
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

            else leader.AssaultClearSince = -1f;

            if (areaClear || expired)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if ((group & (1 << i)) == 0) continue;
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
                    NotificationManagerClass_Notify(ExiliumLanguage.Choice("【艾莫号通讯】目标区域已肃清，突击队员归队！", "[Elmo] Area clear. Assault team regrouping."));
                    if (!leader.HoldFire)
                        Banter.PlayDollAcknowledge(leader, EPhraseTrigger.Clear);
                }
            }
        }

        internal static int SpokenReplyMask416(Player mainPlayer, int? assigned)
        {
            int responders = 0;
            foreach (var member in EchelonRuntime.ActiveMembers)
            {
                if (member == null || !member.IsAlive || member.IsDowned || member.HoldFire ||
                    member.Seat < 1 || member.Seat > 4 || !ReferenceEquals(member.Commander, mainPlayer)) continue;
                int bit = 1 << (member.Seat - 1);
                if (!assigned.HasValue || (assigned.Value & bit) != 0) responders |= bit;
            }
            return responders;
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
                    inst.spokenOrderSeats = null;
                    SquadInteractiveDirector.Instance?.CancelSpokenReplies();
                    return;
                case EPhraseTrigger.Fire:
                    inst.DispatchWheelAction(mainPlayer, EchelonTarget.Squad, EchelonWheelActionKind.WeaponsFree, fromVoicePhrase: true);
                    break;
                case EPhraseTrigger.FollowMe:
                case EPhraseTrigger.Regroup:
                case EPhraseTrigger.GetBack:
                    inst.IssueSquadOrder(mainPlayer, EchelonOrder.RegroupUrgent, (ExiliumLanguage.Active ? "[Elmo] Squad regrouping." : "【艾莫号通讯】全小队收拢随行！"), fromVoicePhrase: true);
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

            int? assigned = inst.spokenOrderSeats;
            inst.spokenOrderSeats = null;
            int responders = SpokenReplyMask416(mainPlayer, assigned);
            if (responders == 0)
            {
                SquadInteractiveDirector.Instance?.CancelSpokenReplies();
                return;
            }
            SquadInteractiveDirector.Instance?.HandleCommanderSpokenPhrase(mainPlayer, phrase, responders);
        }

        internal static void AcknowledgeClassSkill(EchelonMemberState member, EchelonRole role)
        {
            // Reuse approved combat acknowledgements until dedicated clips are available.
            var manager = activeInstance;
            if (manager == null || member?.IsAlive != true || member.IsDowned) return;
            string key = role == EchelonRole.Sniper ? "Cmd_CalloutEnemy" :
                role == EchelonRole.Melee ? "Order_PushAssault" : "Order_FollowFire";
            var phrase = role == EchelonRole.Sniper ? EPhraseTrigger.OnFirstContact : EPhraseTrigger.OnFight;
            if (member.Commander != null && SquadInteractiveDirector.Instance != null)
                SquadInteractiveDirector.Instance.HandleSingleDollOrder(member.Commander, member, key, phrase);
            else
                manager.Banter.PlayDollAcknowledge(member, phrase);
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
                        main, medic, "Cmd_NeedSupply", EPhraseTrigger.Covering);
                }
                else
                {
                    Banter.PlayDollAcknowledge(medic, EPhraseTrigger.Covering);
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
            if (mask == 0) { NotificationManagerClass_Notify(hasSupport ? (ExiliumLanguage.Active ? "Snipers covering your movement." : "狙击队员随行掩护") : (ExiliumLanguage.Active ? "No units available for this order." : "当前没有可执行此指令的队员")); return; }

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
                if (noAssaultRoute > 0) NotificationManagerClass_Notify((ExiliumLanguage.Active ? "No reachable assault positions. Choose another spot." : "突击点附近没有可达的空位，请重新指点"));
                return;
            }

            string roeTag = anyHoldFire ? (ExiliumLanguage.Active ? " · Hold fire" : " · 静默禁射") : "";
            if (order == EchelonOrder.MoveToPoint)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Move", targetPoint, (ExiliumLanguage.Active ? "Move to Point" : "前进落位") + roeTag, new Color(0.35f, 0.88f, 1.0f, 0.95f), 5.5f);
                toast ??= ExiliumLanguage.Active ? $"[Elmo] Squad moving to the marked point ({aimDist:F0} m{roeTag})." : $"【艾莫号通讯】全小队向准星点前进落位（{aimDist:F0}m{roeTag}）！";
            }
            else if (order == EchelonOrder.PushAssault)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Assault", targetPoint, (ExiliumLanguage.Active ? "Assault" : "突击清扫"), new Color(1.0f, 0.45f, 0.22f, 0.96f), 6.0f);
                toast ??= ExiliumLanguage.Active ? $"[Elmo] Weapons free. Assaulting the marked area ({aimDist:F0} m). Regroup when clear." : $"【艾莫号通讯】全小队解除禁射，突入准星区域清扫（{aimDist:F0}m，肃清后自动归队）！";
            }
            else if (order == EchelonOrder.HoldPosition)
            {
                if (!aimNearSelf)
                {
                    EchelonRuntime.SetOrderBeacon(appliedMask, "Hold", targetPoint, EchelonWheelText.Label("定点驻守") + roeTag, new Color(1.0f, 0.82f, 0.28f, 0.95f), 5.5f);
                    toast ??= ExiliumLanguage.Active ? $"[Elmo] Squad holding the marked point ({aimDist:F0} m{roeTag})." : $"【艾莫号通讯】全小队推进至准星点架枪死守（{aimDist:F0}m{roeTag}）！";
                }
                else
                {
                    toast ??= ExiliumLanguage.Active ? $"[Elmo] Squad holding here{roeTag}." : $"【艾莫号通讯】全小队就地架枪驻守{roeTag}！";
                }
            }
            else
            {
                toast ??= ExiliumLanguage.Active ? $"[Elmo] Squad regrouping{roeTag}." : $"【艾莫号通讯】全小队收拢随行{roeTag}！";
            }

            if (noAssaultRoute > 0) toast += ExiliumLanguage.Active
                ? $" (No route for {noAssaultRoute}. Previous orders retained.)"
                : $"（{noAssaultRoute} 人无可达空位，维持原命令）";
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
            if (currentMenu != null && !ReferenceEquals(currentMenu, customInteractionMenu))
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
            if (!ReferenceEquals(focusedDoll, target) ||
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

        private EchelonMemberState FindLookedAtDoll(Player mainPlayer, float maxDist)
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
                if (downed && !Rescue.CanPlayerReviveDoll(mainPlayer, m)) continue;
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
                Actions = new List<InteractionAction>(1)
            };

            if (doll.IsDowned)
            {
                menu.Actions.Add(new InteractionAction
                {
                    Name = (ExiliumLanguage.Active ? $"Revive · {EchelonWheelText.Member(doll)} ({Mathf.Max(1, remainSec)}s)" : $"紧急施救 · {doll.Nickname}（剩余 {Mathf.Max(1, remainSec)}s）"),
                    TargetName = doll.Nickname,
                    Disabled = false,
                    Action = () =>
                    {
                        ClearCustomInteractionMenu();
                        Rescue?.BeginPlayerReviveDoll(mainPlayer, doll);
                    }
                });
                menu.InitSelected();
                return menu;
            }

            menu.Actions.Add(new InteractionAction
            {
                Name = (ExiliumLanguage.Active ? $"Open pack · {EchelonWheelText.Member(doll)}" : $"调取携行包 · {doll.Nickname}"),
                TargetName = doll.Nickname,
                Disabled = false,
                Action = () => OpenDollBackpackSafe(mainPlayer, gpo, doll)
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
                    ReferenceEquals(cachedPlayerOwner.AvailableInteractionState.Value, customInteractionMenu))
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
                var backpack = bpSlot?.ContainedItem as CompoundItem;
                if (backpack == null)
                {
                    NotificationManagerClass_Notify(EchelonWheelText.Member(doll) + ExiliumLanguage.Choice(" 当前未配发战术携行包", " has no tactical pack."));
                    return;
                }

                if (doll.Player.InventoryController == null || doll.Player.InventoryController.Locked)
                {
                    NotificationManagerClass_Notify(EchelonWheelText.Member(doll) + ExiliumLanguage.Choice(" 正在执行换弹或使用道具，请稍后再打开携行包", " is reloading or using an item. Try again shortly."));
                    return;
                }

                // Recursively mark backpack, all nested containers, and all items as searched & known (deduped)
                if (mainPlayer.SearchController is IPlayerSearchController psc)
                {
                    var sc = mainPlayer.SearchController as SearchController;
                    try
                    {
                        if (backpack is SearchableItem rootSearchable && (sc == null || !sc.IsSearched(rootSearchable)))
                            psc.SetItemAsSearched(rootSearchable);
                        foreach (var item in backpack.GetAllItems())
                        {
                            if (item == null) continue;
                            if (item is SearchableItem nestedSearchable && (sc == null || !sc.IsSearched(nestedSearchable)))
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

        // ===================== HARMONY PATCHES: ALLIANCE & LOOT EXTRACTION =====================
        private static bool OnBotsGroupAddEnemyPrefix(BotsGroup __instance, IPlayer person, ref bool __result, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance == null || person == null)
                    return true;

                // Ghost De-Aggro: hostile groups must NEVER re-acquire aggro onto a downed Commander or downed Doll!
                if (!ReferenceEquals(__instance, EchelonRuntime.AlliedBotsGroup) && EchelonRescueSystem.IsActorDowned(person))
                {
                    __result = false;
                    return false;
                }

                // BTR (Sakura / Truck-Senpai) must NEVER add the Commander, human teammates, or escort units as enemies!
                if (!ReferenceEquals(__instance, EchelonRuntime.AlliedBotsGroup) &&
                    EchelonRuntime.IsProtectedFriendly(person) &&
                    EchelonRuntime.IsBtrGroup(__instance))
                {
                    __result = false;
                    return false;
                }

                if (EchelonRuntime.AlliedBotsGroup != null && ReferenceEquals(__instance, EchelonRuntime.AlliedBotsGroup))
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
                if (ReferenceEquals(__instance, EchelonRuntime.AlliedBotsGroup) || EchelonRuntime.IsBtrGroup(__instance))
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
                bool aggroedOurSide = ReferenceEquals(person, main) || isSameSquadHuman || EchelonRuntime.IsEchelonProfile(person.ProfileId);
                if (!aggroedOurSide) return;

                var members = EchelonRuntime.ActiveMembers;
                BotOwner reporter = null;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.Player != null && m.IsAlive && !m.IsDowned)
                    {
                        if (reporter == null) reporter = m.BotOwner;
                        if (ReferenceEquals(m.Player, person) || __instance.IsEnemy(m.Player))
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

        private static bool KeepCombatAimPrefix416(BotAimingData __instance)
        {
            if (EchelonRuntime.ActiveMembers.Count == 0 || __instance == null) return true;
            try
            {
                var owner = __instance._owner;
                if (owner != null && EchelonRuntime.TryGetMemberByBot(owner, out var member) &&
                    EchelonRuntime.KeepCombatAim416(member, __instance))
                {
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool PreferDefenderPrefix(BotMemory __instance, ref EnemyInfo __0)
        {
            if (__instance != null && !EchelonRuntime.InternalGoalWrite416 &&
                EchelonRuntime.ActiveMembers.Count > 0)
            {
                try
                {
                    var owner = __instance._owner;
                    if (owner != null && EchelonRuntime.TryGetMemberByBot(owner, out var member) &&
                        EchelonRuntime.ShouldProtectGoalEnemy416(member, __instance._goalEnemy, __0))
                    {
                        return false;
                    }
                }
                catch { }
            }
            if (__0 != null && EchelonRuntime.IsBtrBot(__0.Owner) && EchelonRuntime.IsProtectedFriendly(__0.Person))
            {
                __0 = null;
                return true;
            }
            __0 = EchelonRuntime.PreferVisibleDefender(__0);
            return true;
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

                var btrSupportEnemy = AccessTools.DeclaredMethod(typeof(BotBTRService), nameof(BotBTRService.AddEnemyIfSupportPurchased), new[] { typeof(IPlayer) });
                if (btrSupportEnemy != null) harmony.Patch(btrSupportEnemy, prefix: skipIPlayer);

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
                var haveCard = AccessTools.DeclaredMethod(typeof(BossZryachiy), nameof(BossZryachiy.HaveCard), new[] { typeof(IPlayer) });
                if (haveCard != null)
                {
                    harmony.Patch(
                        haveCard,
                        postfix: new HarmonyMethod(typeof(EchelonRaidManager), nameof(OnBossZryachiyHaveCardPostfix)));
                }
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
                    m?.Commander != null && !ReferenceEquals(m.Commander, __0))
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
            try { EchelonRuntime.NoteSquadHit416(__instance, damageInfo); }
            catch (Exception ex) { Rendering.Plugin.Log?.LogDebug("[Escort] Hit observer: " + ex.Message); }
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
            if (counter.Conditional is Quest quest && quest.Conditions != null)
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
                    counter.Template is ConditionCounterCreator ccc &&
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
                if (ReferenceEquals(__instance, mainPlayer) || EchelonRuntime.IsProtectedFriendly(__instance))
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
                var equippedTpls = __instance.Inventory?.EquippedInSlotsTemplateIds ?? new List<string>();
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
                var aggPlayer = aggressor as Player ?? (!string.IsNullOrEmpty(aggressor.ProfileId) ? gw.GetAlivePlayerByProfileID(aggressor.ProfileId) : null);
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
                        mergedZones,
                        false,
                        __instance.IsAI);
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
                if (gw?.MainPlayer == null || !ReferenceEquals(__instance, gw.MainPlayer))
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
                }
                var carriedItems = new List<JsonType.FlatItem>();
                void AddLoot(Item item) => AppendCarriedTree(itemFactory, item, excluded, carriedItems);
                var carrierNames = new List<string>();

                void CollectCarriedItems(EchelonMemberState member)
                {
                    if (!extracted || member.Player == null || ((!member.IsAlive || member.IsDowned) && !allowDowned)) return;
                    var gear = member.Player.Equipment ?? throw new InvalidOperationException("No escort equipment");
                    foreach (var slot in new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets })
                    {
                        bool quick = slot != EquipmentSlot.Backpack;
                        if (quick && member.PromotedFromBackpackItemIds.Count == 0) continue;
                        if (!(gear.GetSlot(slot)?.ContainedItem is CompoundItem bag) || bag.Grids == null) continue;
                        foreach (var grid in bag.Grids)
                        {
                            if (grid?.Items == null) continue;
                            foreach (var item in grid.Items)
                                if (item != null && (!quick || member.PromotedFromBackpackItemIds.Contains(item.Id))) AddLoot(item);
                        }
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
                    var flatItems = carriedItems.ToArray();
                    if (flatItems != null && flatItems.Length > 0)
                    {
                        carriedItemsJson = SPT.Common.Utils.Json.Serialize(flatItems);
                        carrierNamesArr = carrierNames.ToArray();
                    }
                }
            }

            if (!extracted || EchelonRuntime.ActiveMembers.Count == 0 || string.IsNullOrEmpty(carriedItemsJson)) return;
            EchelonRuntime.LootSettledForCurrentRaid = true;
            DemoRoleSkills.Tick(null);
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
            string issue = LootSettlementIssue416(response);
            if (issue != null)
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] settle-loot " + issue + ". Delivery unconfirmed.");
        }

        private static string LootSettlementIssue416(string response)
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
                var grids = (container as CompoundItem)?.Grids;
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


        private static string ExtractSlug(string dollId)
        {
            if (string.IsNullOrEmpty(dollId)) return "";
            string[] parts = dollId.Split('.');
            return parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase) ? parts[1] : parts[0];
        }

        private static void GuardEscortTrigger416(Player.FirearmController __instance, ref bool __0)
        {
            if (!__0 || EchelonRuntime.ActiveMembers.Count == 0) return;
            var player = __instance._player;
            if (player == null || !EchelonRuntime.TryGetMember(player.ProfileId, out var member) ||
                !ReferenceEquals(member.Player, player)) return;
            if (!ReferenceEquals(player.HandsController, __instance))
            {
                __0 = false;
                return;
            }
            if (!EchelonRuntime.ShouldSuppressTrigger416(member)) return;
            __0 = false;
            // Both EFT and SAIN latch Shooting before pressing. The original method
            // will release the trigger; don't call EndShoot recursively or reset cooldown.
            var shoot = member.BotOwner?.ShootData;
            if (shoot != null && ReferenceEquals(shoot.ShootController, __instance))
                shoot.Shooting = false;
        }

        private static void ConfirmTrigger416(ShootData __instance, ref bool __result)
        {
            if (__result && !__instance.Shooting && EchelonRuntime.ActiveMembers.Count > 0 &&
                EchelonRuntime.TryGetMemberByBot(__instance._owner, out var member) &&
                ReferenceEquals(member.BotOwner.ShootData, __instance))
                __result = false;
        }

        private static bool OnShootDataShootPrefix(object __instance, ref bool __result)
        {
            try
            {
                if (__instance != null && (shootDataOwnerRef != null || shootDataOwnerField != null) && EchelonRuntime.ActiveMembers.Count > 0)
                {
                    var bot = shootDataOwnerRef != null ? shootDataOwnerRef(__instance) : shootDataOwnerField.GetValue(__instance) as BotOwner;
                    if (bot != null && EchelonRuntime.TryGetMemberByBot(bot, out var member) &&
                        (member.IsBagOpenByCommander || EchelonRuntime.ShouldSuppressTrigger416(member)))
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
                            DrawSingleBeacon(m.TacticalWaypoint, (ExiliumLanguage.Active ? $"{EchelonWheelText.Member(m)} · Taking position" : $"{m.Nickname} 架枪落位中"), new Color(0.68f, 0.56f, 1.0f, 0.92f), 0.92f, 0f);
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
                            DrawSingleBeacon(m.SniperPriorityZonePoint, (ExiliumLanguage.Active ? $"{EchelonWheelText.Member(m)} · Priority zone" : $"{m.Nickname} 优先狙杀区"), new Color(0.96f, 0.28f, 0.42f, 0.94f), 0.92f, m.SniperPriorityZoneRadius);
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
