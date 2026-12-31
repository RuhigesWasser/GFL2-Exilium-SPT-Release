using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;
using UnityEngine.AI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Gfl2.Destroyer
{
    public enum EchelonOrder
    {
        Follow = 0,
        HoldPosition = 1,
        PushAssault = 2,
        RegroupUrgent = 3,
        MoveToPoint = 4,
        AreaSweep = 6
    }

    public sealed class EchelonMemberState
    {
        public int Seat;
        public string ProfileId = "";
        public string EquipmentId = "";
        public string DollId = "";
        public string CharacterSlug = "";
        public string Nickname = "";
        public Player Player;
        public BotOwner BotOwner;
        public Player Commander;
        public readonly HashSet<string> InitialItemIds = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> PersistentPackItemIds = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> PromotedFromBackpackItemIds = new HashSet<string>(StringComparer.Ordinal);
        public bool AllowPackAiSelfUse = true;
        public bool ResolvedSignatureWeapon = true;

        public EchelonOrder Order = EchelonOrder.Follow;
        public EchelonLock Lock;
        public EchelonMemberState GuardAnchor;
        public float MedicRequestedUntil;
        // Refreshed by the active melee action, including close-protection intercepts.
        public float MeleeChargeUntil;
        public float NextStealthCheck;
        internal float NextLightAttempt, NextNightVisionAttempt;
        public float NextDoorCheck;
        internal float MedsIdleSince = -1f;
        public bool ReturnFire;
        public bool HoldFire;
        public Vector3 HoldAnchor;
        public Vector3 TacticalWaypoint;
        public Queue<Vector3> SweepRoute;
        public float SweepNodeUntil;
        internal Vector3 SweepOrigin;
        internal float SweepRadius;
        public float SweepPauseUntil;
        public int SweepSkippedNodes;
        public bool SweepObserverActive;
        public bool OverwatchSweepAligned;
        public Vector3 SavedOverwatchWatchDirection;
        public bool HasSniperPriorityZone;
        public Vector3 SniperPriorityZonePoint;
        public float SniperPriorityZoneRadius;
        public float PreferredFlankSide;
        public float LastMuzzleSidestepAt = -99f;
        internal float BackpackPromptUntil;
        internal string LastHeadRollEnemyId = "";
        internal float LastHeadRollAt = -99f;
        internal bool LastHeadRollWantHead;
        public float LastRescueSmokeAt = -99f;
        internal float LastHostileHitAt = float.NegativeInfinity;
        internal IPlayer LastReportedAttacker;
        internal float NextHitReportAt;
        internal int CommanderResponseFrame = -1;
        internal int CommanderResponseId;
        internal int ObservedReport501;
        internal float ReportOrder501;
        internal int ContinuingFireId = -1;
        internal bool RejoiningInCombat;
        internal int LastResponseScanId = -1;
        internal float NextResponseScanAt;
        internal float NextResponseMoveAt;
        internal Vector3 ResponseCover;
        internal Vector3 ResponseAnchor501;
        internal int ResponseAngle501;
        internal bool SearchedReport501;
        internal float RescueRetryAt;
        internal float NextRescueSmokeAttempt;
        internal float NextEmergencyRegroupAt;
        internal int EmergencyRegroupProbe;
        internal int EmergencyRegroupCheckedFrame = -1;
        internal int EmergencyRegroupHeldFrame = -1;
        internal LookAllData ContactLook;
        internal float NextPriorityProbeAt, LastPriorityProbeAt;
        internal int PriorityProbeAlert;
        internal IPlayer InitiativeTarget;
        internal float InitiativeUntil;
        internal float NextContactAt, CueUntil, NextRepairAt, LastProbeAt;
        internal float LaneBlockedSince = -1f, NextLocalStepAt;
        internal float NextAlternateScan;
        internal int LastBlockedFrame = -2;
        internal int ContactAlert;
        internal Vector3 ContactCue;
        internal IPlayer LastRepair;
        public EchelonTacticalActionType TacticalAction;
        public float TacticalActionUntil;
        public Vector3 TacticalActionTarget;
        public EFT.InventoryLogic.ThrowWeapType TacticalGrenadeType;
        public bool TacticalGrenadeThrown;
        public int TacticalThrowAttempts;
        public float LastGrenadeOrderAt = -99f;
        public EFT.Interactive.Door TacticalDoor;
        public EchelonBreachRole BreachRole;
        public EchelonMemberState BreachPartner;
        public float BreachDoorOpenedAt = -1f;
        public float NextBreachInteractAt;
        public EFT.InventoryLogic.Item PendingSupplyItem;
        public EchelonSupplyCategory PendingSupplyCategory;
        public int PendingSupplyDropCount;
        public bool SupplyDropInFlight;
        public int SupplyDropSeq;
        public EchelonCombatOrderType CombatOrder;
        public float CombatOrderUntil;
        public Vector3 CombatOrderPoint;
        public Player FocusTargetPlayer;
        public float LastFocusSyncAt = -99f;
        public bool SuppressInitDone;
        public Vector3 AnchorWatchDirection;
        public bool WaypointAnchorReached;
        public Vector3 AssaultObjectivePoint;
        internal Vector3 AssaultSlot;
        internal float AssaultBestRemaining;
        internal float AssaultProgressAt;
        internal float AssaultMoveCheckAt;
        internal bool AssaultRetried;
        public float AssaultObjectiveUntil;
        public float OrderedDistance;
        public bool AssaultPointReached;
        public float AssaultClearSince = -1f;
        public float UrgentRegroupUntil;
        public float CommandIssuedTime = -99f;
        public bool LeashRecallActive;
        internal int FollowContactFrame = -1;
        internal bool FollowContact;
        internal float FollowJogAt = float.NegativeInfinity;
        public bool AssaultPerimeterRecallActive;
        public float LastCombatEngageTime = -99f;
        internal float CqbSightStartTime = -1f;
        internal string CqbSightEnemyId = "";
        internal float NextCloseThreatReview;
        internal EnemyInfo TrackingEnemy;
        internal Vector3 LastAimPoint;
        internal int LastAimUpdateFrame = -1;
        internal bool HasAimPoint;
        internal int AimPostureFrame = -1;
        // A personal visual observation only. Never fed back into the aim solver or AI memory.
        internal struct CornerWatch
        {
            internal EnemyInfo Contact;
            internal Vector3 Point, Offset, PreviousCorner;
            internal float SeenAt, CommandAt, PreviousLossAt;
            internal EchelonOrder Order;
            internal EchelonRole Role;
            internal bool ReturnFire, Lost, Repeated, Cancelled;
        }
        internal CornerWatch Watch;
        internal EchelonMind501 Mind;
        internal readonly EchelonCycle501 Cycle = new EchelonCycle501();
        internal EchelonFeedback501 Feedback => Cycle.Feedback;
        internal struct LaneSample
        {
            internal EnemyInfo Target;
            internal int Frame;
            internal Vector3 Point;
            internal bool Clear;
            internal bool Native;
            internal BodyPartType Part;
        }
        internal LaneSample PrimaryLane, AlternateLane;
        internal EnemyInfo LastTeamLaneVeto501;
        internal EnemyInfo LastClosedLane;
        internal float NextPartCheck;
        internal int LastAimCreditFrame = -1;
        internal BotAimingData LastAimController;
        internal float AimCredit, LastAimCreditAt;
        internal ELookObstacleType LastAimObstacle;
        internal EnemyInfo OpeningTarget;
        internal float LastClearSightAt = -99f;
        internal bool OpeningSpent;
        internal bool RiflePostureUsed;
        internal int OffAxisFrame = -2;
        internal EnemyInfo FacingEnemy;
        internal Vector3 FacingPoint;
        internal float LastFixedAngle;
        internal int LastFixedFrame = -2;
        internal int FacingFrame = -2;
        internal float FacingAt, FacingCommand;
        internal EchelonOrder FacingOrder;
        internal EchelonCombatOrderType FacingCombatOrder;
        internal EnemyInfo RetiredContact;
        internal EnemyInfo DriftContact;
        internal float DriftAt;
        internal float OffAxisSince, LastOffAxisAt, NextReaimAt;
        internal EnemyInfo SolidLateTarget;
        internal int SolidLateStreak;
        internal float SolidLateAt;
        public bool IsBagOpenByCommander;
        internal readonly CombatPursuitMoveState PursuitMove = new();
        internal EnemyInfo PursuedEnemy;
        internal Vector3 PursuedAt;
        internal float PursuedSeenAt, PursuedCommand, PursuitRest;
        internal bool ReturningFromPursuit, PursuitTakeoverPending;
        internal float NextPursuitReturnAt;
        internal EchelonRole PursuitRole;

        public Vector3 LastProgressPos;
        public float LastProgressTime;
        public Vector3 ActiveMoveProgressPos;
        public float ActiveMoveStuckSince = -1f;
        public float NextUnstuckPathCheckTime;
        public float UnpathableSince = -1f;
        public float LastUnstuckNudgeTime = -99f;
        public float UnstuckBestGoalDist = float.PositiveInfinity;
        public float UnstuckGoalProgressAt = -1f;
        public EchelonOrder UnstuckTrackedOrder;
        public Vector3 UnstuckTrackedGoal;
        public float NextMoveCommandTime;
        public Vector3 CachedFormationGoal;
        public bool HasCachedFormationGoal;
        public Vector3 LastFormationCmdPos;
        public Vector3 LastFormationCmdLook;
        public EchelonOrder LastFormationOrder;
        public Vector3 LastFormationAssaultPoint;
        public float NextFormationComputeTime;
        internal FollowProgress FollowProgress;
        internal bool PursuingCommander;
        internal bool FollowingDeparture;
        internal bool ClosingFormationGap;
        internal bool WaitingForFollowSlot;
        internal int CombatMovementFrame = -2;
        internal EchelonOrder CombatMovementOrder;
        internal Vector3 CombatMovementOrigin;
        internal bool CombatHoldFire, CombatReturnFire;
        internal EchelonCombatOrderType MovementCombatOrder;
        public float LastTeleportTime = -99f;
        public float NextStealthRelocateRetryTime;
        public float GrenadeBusyUntil = -1f;
        public float GrenadeAnimUntil = -1f;
        public float LastBigBrainPollTime = -99f;
        internal float NextAnchorWarningAt;
        internal float NextBindingWarningAt;
        internal float NextMovementWarningAt;
        public float SpawnedAtUnscaledTime = -99f;
        public float PostSpawnAnchorUntil = -99f;
        public float LastPostSpawnSnapAt = -99f;
        public int PostSpawnSnapStallCount;
        public float LastOverlapSepAttemptAt = -99f;
        public int OverlapSepAttempts;
        public bool InitialSpawnProximityChecked;
        public bool PostActivationBound;
        public bool ConflictingLayersPruned;
        public int LastPrunedLayerCount;
        public float NextHijackerPruneTime;

        // Mutual Rescue & Downed state (shared zero-reflection between DestroyerAppearance.dll and Gfl2.Echelon.BigBrain.dll)
        public bool IsDowned;
        public float DownedAtTime;
        public float BleedoutExpireTime;
        public float InvulnerableUntil;
        public bool AllowGenuineDeath;
        public int DownedCountThisRaid;
        internal int LastStandUses;
        public string CurrentReviverProfileId = "";
        public float ReviveChannelStartTime = -1f;
        public float ReAggroHostilesAt = -1f;

        public bool HasUrgentRescueTask;
        public Player RescueTargetPlayer;
        public bool IsPrimaryRescuer;
        public Vector3 RescueLastProgressPos;
        public float RescueStuckSince;

        internal bool IsAssaultMoveStalled(float now, float remaining, bool busy)
        {
            if (busy || now - AssaultMoveCheckAt > 2f)
            {
                AssaultBestRemaining = float.PositiveInfinity;
                AssaultProgressAt = now;
            }
            AssaultMoveCheckAt = now;
            if (remaining > 0f && remaining + 0.6f < AssaultBestRemaining)
            {
                AssaultBestRemaining = remaining;
                AssaultProgressAt = now;
            }
            return now - AssaultProgressAt >= 5f;
        }

        public bool IsWeaponsFreeVanguardFollow(EchelonRole role) =>
            role == EchelonRole.Vanguard && Order == EchelonOrder.Follow && !HoldFire && !ReturnFire && Lock == EchelonLock.None;

        public bool IsAlive => Player != null && Player.HealthController != null && Player.HealthController.IsAlive;
    }

    // Public static bridge so both DestroyerAppearance.dll and optional Gfl2.Echelon.BigBrain.dll
    // share live state with zero circular references and zero hard BigBrain dependency.
    public static partial class EchelonRuntime
    {
        private static readonly Dictionary<string, EchelonMemberState> byProfileId = new Dictionary<string, EchelonMemberState>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> preSpawnSeatByProfile = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int> preSpawnSeatByEquipment = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<EchelonMemberState> activeList = new List<EchelonMemberState>(4);
        private static readonly NavMeshPath sharedNavPath = new NavMeshPath();
        private static readonly List<EchelonMemberState> aliveDefendersCache = new List<EchelonMemberState>(4);
        private static int aliveDefendersFrame = -1;
        internal static T CopyCategory<T>(T category) where T : Il2CppSystem.Object =>
            category == null ? null : category.MemberwiseClone()?.TryCast<T>();
        private static readonly EftFieldBinding BotSettingsFileField =
            EftFieldBinding.Bind(typeof(BotSettings), "_FileSettings_k__BackingField");
        private static readonly EftFieldBinding BotCurrentFileField =
            EftFieldBinding.Bind(typeof(BotCurrentSettings), "_FileSettings_k__BackingField");
        private static readonly Dictionary<IntPtr, BotSettingsComponents> privateBotFileSettings =
            new Dictionary<IntPtr, BotSettingsComponents>(16);
        private static int cachedWallMask = -1;

        /// <summary>
        /// Isolates an Echelon Doll's EFT BotSettingsComponents via .Copy() once so mutating
        /// CAN_STAND_BY, VisibleDistance, AccuratySpeed, ScatteringPerMeter, or TIME_TO_FORGOR
        /// NEVER pollutes EFT's shared (WildSpawnType, BotDifficulty) template used by hostile bots!
        /// </summary>
        public static BotSettingsComponents EnsurePrivateBotFileSettings(BotOwner bot)
        {
            var settings = bot?.Settings;
            if (settings == null || settings.FileSettings == null) return null;
            if (privateBotFileSettings.TryGetValue(settings.Pointer, out var existing) && existing != null)
            {
                try
                {
                    if (!WardrobeIl2CppCompat.SameNative(settings.FileSettings, existing))
                        BotSettingsFileField?.SetValue(settings, existing);
                    if (settings.Current != null && BotCurrentFileField != null &&
                        !WardrobeIl2CppCompat.SameNative(BotCurrentFileField.GetValue(settings.Current), existing))
                    {
                        BotCurrentFileField.SetValue(settings.Current, existing);
                    }
                    bool ok = WardrobeIl2CppCompat.SameNative(settings.FileSettings, existing) &&
                              (settings.Current == null ||
                               (BotCurrentFileField != null && WardrobeIl2CppCompat.SameNative(BotCurrentFileField.GetValue(settings.Current), existing)));
                    return ok ? existing : null;
                }
                catch
                {
                    return null;
                }
            }

            try
            {
                var orig = settings.FileSettings;
                var copy = orig.Copy();
                if (copy != null)
                {
                    // EFT 4.1.6 Copy() shares sub-settings categories and omits ScatteringClosePerMeter
                    // from the Core copy constructor. Deep-clone all 14 category structs from orig so
                    // mutating any Doll setting can NEVER pollute EFT's shared difficulty template.
                    copy.Core = CopyCategory(orig.Core);
                    copy.Look = CopyCategory(orig.Look);
                    copy.Mind = CopyCategory(orig.Mind);
                    copy.Aiming = CopyCategory(orig.Aiming);
                    copy.Shoot = CopyCategory(orig.Shoot);
                    copy.Scattering = CopyCategory(orig.Scattering);
                    copy.Move = CopyCategory(orig.Move);
                    copy.Grenade = CopyCategory(orig.Grenade);
                    copy.Cover = CopyCategory(orig.Cover);
                    copy.Patrol = CopyCategory(orig.Patrol);
                    copy.Hearing = CopyCategory(orig.Hearing);
                    copy.Lay = CopyCategory(orig.Lay);
                    copy.Boss = CopyCategory(orig.Boss);
                    copy.Change = CopyCategory(orig.Change);

                    bool isolated =
                        (orig.Core == null || (copy.Core != null && !WardrobeIl2CppCompat.SameNative(copy.Core, orig.Core))) &&
                        (orig.Look == null || (copy.Look != null && !WardrobeIl2CppCompat.SameNative(copy.Look, orig.Look))) &&
                        (orig.Mind == null || (copy.Mind != null && !WardrobeIl2CppCompat.SameNative(copy.Mind, orig.Mind))) &&
                        (orig.Aiming == null || (copy.Aiming != null && !WardrobeIl2CppCompat.SameNative(copy.Aiming, orig.Aiming))) &&
                        (orig.Shoot == null || (copy.Shoot != null && !WardrobeIl2CppCompat.SameNative(copy.Shoot, orig.Shoot))) &&
                        (orig.Scattering == null || (copy.Scattering != null && !WardrobeIl2CppCompat.SameNative(copy.Scattering, orig.Scattering))) &&
                        (orig.Move == null || (copy.Move != null && !WardrobeIl2CppCompat.SameNative(copy.Move, orig.Move))) &&
                        (orig.Grenade == null || (copy.Grenade != null && !WardrobeIl2CppCompat.SameNative(copy.Grenade, orig.Grenade))) &&
                        (orig.Cover == null || (copy.Cover != null && !WardrobeIl2CppCompat.SameNative(copy.Cover, orig.Cover))) &&
                        (orig.Patrol == null || (copy.Patrol != null && !WardrobeIl2CppCompat.SameNative(copy.Patrol, orig.Patrol))) &&
                        (orig.Hearing == null || (copy.Hearing != null && !WardrobeIl2CppCompat.SameNative(copy.Hearing, orig.Hearing))) &&
                        (orig.Lay == null || (copy.Lay != null && !WardrobeIl2CppCompat.SameNative(copy.Lay, orig.Lay))) &&
                        (orig.Boss == null || (copy.Boss != null && !WardrobeIl2CppCompat.SameNative(copy.Boss, orig.Boss))) &&
                        (orig.Change == null || (copy.Change != null && !WardrobeIl2CppCompat.SameNative(copy.Change, orig.Change)));
                    if (!isolated || BotSettingsFileField == null)
                        return null;

                    object prevCurrent = settings.Current != null && BotCurrentFileField != null
                        ? BotCurrentFileField.GetValue(settings.Current)
                        : null;
                    BotSettingsFileField.SetValue(settings, copy);
                    bool currentOk = true;
                    if (settings.Current != null)
                    {
                        if (BotCurrentFileField == null)
                        {
                            currentOk = false;
                        }
                        else
                        {
                            BotCurrentFileField.SetValue(settings.Current, copy);
                            currentOk = WardrobeIl2CppCompat.SameNative(BotCurrentFileField.GetValue(settings.Current), copy);
                        }
                    }
                    if (!WardrobeIl2CppCompat.SameNative(settings.FileSettings, copy) || !currentOk)
                    {
                        try
                        {
                            BotSettingsFileField.SetValue(settings, orig);
                            if (settings.Current != null && BotCurrentFileField != null && prevCurrent != null)
                                BotCurrentFileField.SetValue(settings.Current, prevCurrent);
                        }
                        catch { }
                        return null;
                    }
                    if (privateBotFileSettings.Count > 128) privateBotFileSettings.Clear();
                    privateBotFileSettings[settings.Pointer] = copy;
                    return copy;
                }
            }
            catch { }
            // Never hand out the shared difficulty template for mutation.
            return null;
        }
        private static readonly float[] SweepAnglesPos = { 180f, 145f, -145f, 95f, -95f, 50f, -50f, 0f };
        private static readonly float[] SweepAnglesNeg = { 180f, -145f, 145f, -95f, 95f, -50f, 50f, 0f };
        private static int formationComputeFrame = -1;
        private static int formationComputesThisFrame;
        internal static Action OnRaidStateCleared;

        public static bool BigBrainBridgeActive { get; set; }
        public static BotsGroup AlliedBotsGroup { get; internal set; }
        public static string CurrentRaidId { get; internal set; } = "";
        public static bool LootSettledForCurrentRaid { get; internal set; }

        // Optional external hook registered by GFL2.ExiliumProgression.Client to unify carried-loot
        // settlement with single-cluster post-raid AAR mail (prevents duplicate mails).
        // Args: (stoppingProfileId, exitStatus, carriedItemsJson, carrierNames) -> handled
        public static Func<string, ExitStatus, string, string[], bool> UnifiedAfterActionHandler { get; set; }
        // Args: (rescuerProfileId, patientProfileId, patientWasCommander)
        public static event Action<string, string, bool> OnReviveCompleted;
        public static event Action OnCommanderDowned;
        public static event Action<EchelonMemberState> OnMemberDowned;
        public static event Action<BotOwner> OnRegroup;
        public static event Action<BotOwner> OnStealthEntered;
        public static event Action<Player> OnCommanderLastStand;
        public static event Action<EchelonMemberState> OnMedicRemoteStim;
        public static float CommanderLastHitTime = -99f;
        internal static void NotifyRegroup(BotOwner bot) => OnRegroup?.Invoke(bot);
        internal static void NotifyStealthEntered(BotOwner bot) => OnStealthEntered?.Invoke(bot);
        internal static void NotifyCommanderLastStand(Player commander)
        {
            try { OnCommanderLastStand?.Invoke(commander); } catch { }
        }
        public static void NotifyMedicRemoteStim(EchelonMemberState medic)
        {
            try { OnMedicRemoteStim?.Invoke(medic); } catch { }
        }

        internal static void NotifyReviveCompleted(string rescuerProfileId, string patientProfileId, bool patientWasCommander)
        {
            try { OnReviveCompleted?.Invoke(rescuerProfileId ?? "", patientProfileId ?? "", patientWasCommander); } catch { }
        }

        internal static void NotifyMemberDowned(EchelonMemberState member)
        {
            member.MeleeChargeUntil = 0f;
            try { OnMemberDowned?.Invoke(member); } catch { }
        }

        internal static void NotifyCommanderDowned()
        {
            try { OnCommanderDowned?.Invoke(); } catch { }
        }

        internal static bool CommanderLastStandUsed;
        public static bool IsCommanderDowned { get; internal set; }
        public static float CommanderDownedAtTime { get; internal set; }
        public static float CommanderBleedoutExpireTime { get; internal set; }
        public static float CommanderInvulnerableUntil { get; internal set; }
        public static bool AllowCommanderGenuineDeath { get; internal set; }
        public static int CommanderRevivesUsed { get; internal set; }
        public static string CommanderCurrentReviverName { get; internal set; } = "";
        public static float CommanderReviveProgress01 { get; internal set; }
        public static Action<EchelonMemberState> ExecuteRescueLogicHook { get; set; }

        // SeatMask == 0 denotes a shared marker, e.g. a grenade or the current sweep.
        public sealed class TacticalBeacon
        {
            internal int SeatMask;
            public string Category = "";
            public Vector3 Point;
            public string Label = "";
            public Color Color = Color.cyan;
            public float ExpireUnscaledTime;
            public float RadiusMeters;
        }

        public static readonly List<TacticalBeacon> ActiveBeacons = new List<TacticalBeacon>(6);
        private static TacticalBeacon LastBeacon => ActiveBeacons.Count == 0 ? null : ActiveBeacons[ActiveBeacons.Count - 1];
        public static Vector3 LastBeaconPoint => LastBeacon?.Point ?? Vector3.zero;
        public static string LastBeaconLabel => LastBeacon?.Label ?? "";
        public static Color LastBeaconColor => LastBeacon?.Color ?? Color.cyan;
        public static float LastBeaconExpireUnscaledTime => LastBeacon?.ExpireUnscaledTime ?? 0f;

        // Global active AreaSweep zone shared with deployed Sniper Overwatch for sector synergy
        public static EchelonSweepMode ActiveSweepMode { get; internal set; }
        public static Vector3 ActiveSweepCenter { get; internal set; }
        public static float ActiveSweepRadius { get; internal set; }

        public static bool IsPointInsideActiveSweepZone(Vector3 worldPos)
        {
            if (ActiveSweepMode == EchelonSweepMode.None || ActiveSweepRadius <= 1f) return false;
            Vector3 diff = worldPos - ActiveSweepCenter;
            return (diff.x * diff.x + diff.z * diff.z) <= (ActiveSweepRadius * ActiveSweepRadius) &&
                   Mathf.Abs(diff.y) <= SweepHeight &&
                   !Physics.Linecast(ActiveSweepCenter + Vector3.up, worldPos + Vector3.up,
                       EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        public static bool IsPointInsideSniperPriorityZone(EchelonMemberState m, Vector3 worldPos)
        {
            if (m == null || !m.HasSniperPriorityZone || m.SniperPriorityZoneRadius <= 1f) return false;
            Vector3 diff = worldPos - m.SniperPriorityZonePoint;
            return (diff.x * diff.x + diff.z * diff.z) <= (m.SniperPriorityZoneRadius * m.SniperPriorityZoneRadius) && Mathf.Abs(diff.y) <= 12f;
        }

        public static void ClearSniperPriorityZone(EchelonMemberState m)
        {
            if (m == null) return;
            bool wasActive = m.HasSniperPriorityZone;
            m.HasSniperPriorityZone = false;
            m.SniperPriorityZonePoint = Vector3.zero;
            m.SniperPriorityZoneRadius = 0f;
            if (!wasActive) return;

            for (int i = 0; i < activeList.Count; i++)
            {
                var other = activeList[i];
                if (other != null && other.IsAlive && !other.IsDowned && other.HasSniperPriorityZone)
                    return;
            }
            RemoveTacticalBeacon("SniperPriority");
        }

        public static void SetTacticalBeacon(
            string category,
            Vector3 point,
            string label,
            Color color,
            float durationSeconds,
            float radiusMeters = 0f)
        {
            SetOrderBeacon(0, category, point, label, color, durationSeconds, radiusMeters);
        }

        internal static void SetOrderBeacon(int seatMask, string category, Vector3 point, string label,
            Color color, float durationSeconds, float radiusMeters = 0f)
        {
            if (string.IsNullOrEmpty(category) || !ValidBeaconPoint(point)) return;
            float now = Time.unscaledTime;
            // A new order replaces only its recipients. Keep the rest of the group at
            // the previous point, and put refreshed markers last for FIFO eviction.
            int recipients = seatMask;
            for (int i = ActiveBeacons.Count - 1; i >= 0; i--)
            {
                var b = ActiveBeacons[i];
                if (b == null || now >= b.ExpireUnscaledTime)
                {
                    ActiveBeacons.RemoveAt(i);
                    continue;
                }
                bool same = b.Category == category;
                if (!same && !(IsDestination(b.Category) && IsDestination(category))) continue;
                if (seatMask != 0 && b.SeatMask != 0)
                {
                    b.SeatMask &= ~seatMask;
                    bool merge = same && b.Label == label && (b.Point - point).sqrMagnitude <= 0.01f &&
                                 b.RadiusMeters == radiusMeters;
                    if (b.SeatMask != 0 && !merge) continue;
                    recipients |= b.SeatMask;
                }
                ActiveBeacons.RemoveAt(i);
            }
            if (ActiveBeacons.Count >= 6) ActiveBeacons.RemoveAt(0);
            ActiveBeacons.Add(new TacticalBeacon
            {
                SeatMask = recipients, Category = category, Point = point, Label = label ?? "",
                Color = color, ExpireUnscaledTime = now + Mathf.Max(1.5f, durationSeconds), RadiusMeters = radiusMeters
            });
        }

        private static bool IsDestination(string category) =>
            category == "Move" || category == "Flank" || category == "Hold" ||
            category == "Assault" || category == "Overwatch";

        private static bool ValidBeaconPoint(Vector3 point)
        {
            float sq = point.sqrMagnitude;
            return sq >= 0.01f && sq < float.PositiveInfinity;
        }

        private static bool StillAssigned(string category, EchelonMemberState m)
        {
            switch (category)
            {
                case "Move":
                case "Flank": return m.Order == EchelonOrder.MoveToPoint && m.Lock == EchelonLock.None;
                case "Hold": return m.Order == EchelonOrder.HoldPosition && m.Lock == EchelonLock.None;
                case "Assault": return m.Order == EchelonOrder.PushAssault;
                case "Overwatch": return m.Lock == EchelonLock.SniperOverwatch;
                case "SniperPriority": return m.HasSniperPriorityZone;
                case "Combat": return m.CombatOrder != EchelonCombatOrderType.None;
                case "Door": return m.TacticalAction == EchelonTacticalActionType.OpenDoor ||
                                    m.TacticalAction == EchelonTacticalActionType.BreachAndClear;
                default: return true;
            }
        }

        // Update once before both the world meshes and the IMGUI labels are drawn.
        internal static void RefreshTacticalBeacons()
        {
            if (ActiveBeacons.Count == 0) return;
            int live = 0;
            foreach (var m in activeList)
                if (m != null && !m.IsDowned && m.IsAlive) live |= 1 << (m.Seat - 1);
            PruneTacticalBeacons(Time.unscaledTime, live);
        }

        private static void PruneTacticalBeacons(float now, int live)
        {
            for (int i = ActiveBeacons.Count - 1; i >= 0; i--)
            {
                var b = ActiveBeacons[i];
                if (b == null || now >= b.ExpireUnscaledTime || !ValidBeaconPoint(b.Point))
                {
                    ActiveBeacons.RemoveAt(i);
                    continue;
                }
                if (b.SeatMask == 0) continue;
                b.SeatMask &= live;
                foreach (var m in activeList)
                {
                    if (m == null) continue;
                    int seat = 1 << (m.Seat - 1);
                    if ((b.SeatMask & seat) != 0 && !StillAssigned(b.Category, m))
                        b.SeatMask &= ~seat;
                }
                if (b.SeatMask == 0) ActiveBeacons.RemoveAt(i);
            }
        }

        public static void RemoveTacticalBeacon(string category)
        {
            if (string.IsNullOrEmpty(category)) return;
            for (int i = ActiveBeacons.Count - 1; i >= 0; i--)
            {
                if (ActiveBeacons[i] == null || string.Equals(ActiveBeacons[i].Category, category, StringComparison.Ordinal))
                    ActiveBeacons.RemoveAt(i);
            }
        }

        public static IReadOnlyList<EchelonMemberState> ActiveMembers => activeList;

        // Progression owns the character roster and may be absent or still loading.
        public static Func<System.Threading.Tasks.Task> WaitForGrowthProfiles { get; set; }
        public static Action<IReadOnlyList<string>> PrepareSquadRoster { get; set; }
        public static Action<ProfileDescriptor, string> PrepareGrowthProfile { get; set; }
        public static Func<EchelonMemberState, int> RoleTier { get; set; }
        public static Func<EchelonMemberState, int> FrameTier { get; set; }
        public static Func<EchelonMemberState, bool> SignatureWeaponActive { get; set; }
        public static Func<EchelonMemberState, (float vertRecoil, float horizRecoil, float spread)> SignatureWeaponKeyMultipliers { get; set; }
        public static Func<EchelonMemberState, float> ReviveDurationMultiplier { get; set; }
        public static Func<float> CommanderReviveDurationMultiplier { get; set; }
        public static Action<Profile, ICollection<ResourceKey>> CollectExtraPreloadResourceKeys { get; set; }
        public static Func<EchelonMemberState, EchelonRole> ResolveRole { get; set; }
        public static Func<bool> IsProgressionActive { get; set; }
        public static bool RoleBonusesEnabled => IsProgressionActive == null || IsProgressionActive();
        public static Func<EchelonMemberState, bool> HasMedicReviveBonus { get; set; }
        public static Func<EchelonMemberState, bool> ShouldRunMeleeTacticsHook { get; set; }
        public static Action<EchelonMemberState> TickMeleeTacticsHook { get; set; }
        public static EchelonRole RoleOf(EchelonMemberState m) => ResolveRole?.Invoke(m) ?? EchelonRole.Unknown;
        public static Func<EchelonMemberState, bool> SainHasNearbyContact { get; set; }
        public static Func<EchelonMemberState, float, float, EnemyInfo> SainTryFindCloseContact { get; set; }
        public static Func<EchelonMemberState, Vector3, float, float, EnemyInfo> SainTryFindVisibleInZone { get; set; }
        public static Func<BotOwner, string, bool> SainSeesDefender { get; set; }
        private static Vector3 commanderFormationAnchorPos;
        private static Vector3 commanderTravelHeading = Vector3.forward;
        private static bool hasCommanderFormationAnchor;
        private sealed class DefenderChoice
        {
            internal EchelonMemberState Member;
            internal float SwitchCooldownUntil;
        }
        private static readonly Dictionary<IntPtr, DefenderChoice> defenderChoices =
            new Dictionary<IntPtr, DefenderChoice>(64);

        private static void RefreshAliveDefendersCache()
        {
            int frame = Time.frameCount;
            if (aliveDefendersFrame == frame) return;
            aliveDefendersFrame = frame;
            aliveDefendersCache.Clear();
            for (int i = 0; i < activeList.Count; i++)
            {
                var m = activeList[i];
                if (m != null && m.IsAlive && !m.IsDowned && m.Player != null && RoleOf(m) == EchelonRole.Defender)
                    aliveDefendersCache.Add(m);
            }
        }

        internal static void InvalidateAliveDefendersCache() => aliveDefendersFrame = -1;

        public static IReadOnlyList<EchelonMemberState> AliveDefenders
        {
            get
            {
                if (activeList.Count == 0)
                {
                    if (aliveDefendersCache.Count > 0) aliveDefendersCache.Clear();
                    return aliveDefendersCache;
                }
                RefreshAliveDefendersCache();
                return aliveDefendersCache;
            }
        }

        public static bool HasAliveDefender()
        {
            if (activeList.Count == 0) return false;
            RefreshAliveDefendersCache();
            return aliveDefendersCache.Count > 0;
        }

        public static bool IsMeleeOrBossCqbProtected(BotOwner bot)
        {
            if (bot == null) return false;
            if (bot.WeaponManager?.IsMelee == true) return true;
            var role = bot.Profile?.Info?.Settings?.Role;
            if (!role.HasValue) return false;
            switch (role.Value)
            {
                case WildSpawnType.bossTagilla:
                case WildSpawnType.followerTagilla:
                case WildSpawnType.infectedTagilla:
                case WildSpawnType.bossTagillaAgro:
                case WildSpawnType.sectantWarrior:
                case WildSpawnType.sectantPriest:
                case WildSpawnType.sectantPredvestnik:
                case WildSpawnType.sectantPrizrak:
                case WildSpawnType.sectantOni:
                    return true;
                default:
                    return false;
            }
        }

        public static EnemyInfo PreferVisibleDefender(EnemyInfo original)
        {
            if (!RoleBonusesEnabled || original?.Person == null || original.Owner == null || activeList.Count == 0)
                return original;
            var defenders = AliveDefenders;
            if (defenders.Count == 0)
                return original;
            var bot = original.Owner;
            if (IsBtrBot(bot) || IsProtectedFriendly(bot.GetPlayer) || IsMeleeOrBossCqbProtected(bot))
                return original;
            if (!(IsEchelonProfile(original.Person.ProfileId) || Gfl2Ref.Same(original.Person, activeList[0].Commander)))
                return original;
            var group = bot.BotsGroup;
            if (group == null || group.IsAlly(original.Person) || !group.IsEnemy(original.Person) ||
                IsForbiddenNeutralTarget(bot.GetPlayer)) return original;

            bool useSainVision = SainSeesDefender != null;
            // A lagging second observer must not force a switch away from a visible existing goal.
            bool origVisible = original.IsVisible;

            if (TryGetMember(original.Person.ProfileId, out var origMember) &&
                origMember.IsAlive && !origMember.IsDowned &&
                RoleOf(origMember) == EchelonRole.Defender && origVisible)
            {
                return original;
            }


            var infos = bot.EnemiesController?.EnemyInfos;
            if (infos == null) return original;


            float now = Time.time;
            if (!defenderChoices.TryGetValue(bot.Pointer, out var choice))
            {
                if (defenderChoices.Count > 256) defenderChoices.Clear();
                choice = new DefenderChoice();
                defenderChoices[bot.Pointer] = choice;
            }
            EnemyInfo stickyCandidate = null;
            EnemyInfo nearest = null;
            EchelonMemberState selected = null;
            for (int i = 0; i < defenders.Count; i++)
            {
                var m = defenders[i];
                if (m == null || !m.IsAlive || m.IsDowned || m.Player == null ||
                    !infos.TryGetValue(m.Player, out var candidate) || candidate == null)
                    continue;
                if (!Gfl2Ref.Same(candidate.Owner, bot) || !Gfl2Ref.Same(candidate.Person, m.Player) ||
                    !group.IsEnemy(m.Player) || group.IsAlly(m.Player)) continue;
                // Optional perception may only veto a redirect. Native visibility is mandatory.
                bool visibleToEnemy = candidate.IsVisible &&
                    (!useSainVision || SainSeesDefender.Invoke(bot, m.ProfileId));
                if (!visibleToEnemy) continue;
                if (Gfl2Ref.Same(choice.Member, m))
                    stickyCandidate = candidate;
                if (nearest == null || candidate.Distance < nearest.Distance)
                {
                    nearest = candidate;
                    selected = m;
                }
            }

            if (stickyCandidate != null)
            {
                if (now < choice.SwitchCooldownUntil || Gfl2Ref.Same(choice.Member, selected))
                    return stickyCandidate;
            }

            // Debounce only between two visible defenders. Losing the last visible
            // candidate immediately gives native selection back, with no re-entry delay.
            if (!Gfl2Ref.Same(choice.Member, selected))
            {
                choice.Member = selected;
                choice.SwitchCooldownUntil = selected == null ? 0f : now + 0.75f;
            }
            return nearest ?? original;
        }

        // Preserve an existing reverse contact only in the attacking group and
        // only during the actual commander's damage alert. An Ally change always wins.
        internal static bool RetainDefender(BotsGroup group, IPlayer person, BotHostilityStatus next)
        {
            if ((next != BotHostilityStatus.Warn && next != BotHostilityStatus.Neutral) ||
                group == null || person == null || commanderAttacker == null || Time.time >= commanderAlertUntil)
                return false;
            try
            {
                if (!RoleBonusesEnabled || !IsEchelonProfile(person.ProfileId) || Gfl2Ref.Same(group, AlliedBotsGroup))
                    return false;
                var shooter = commanderAttacker;
                var bot = shooter.AIData?.BotOwner;
                if (bot == null || !Gfl2Ref.Same(bot.BotsGroup, group) || !Gfl2Ref.Same(bot.GetPlayer, shooter) ||
                    shooter.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(shooter) || IsPlayerDowned(shooter) ||
                    IsBtrGroup(group) || IsMeleeOrBossCqbProtected(bot) || !group.IsEnemy(person) || group.IsAlly(person) ||
                    AlliedBotsGroup == null || !AlliedBotsGroup.IsEnemy(shooter) || AlliedBotsGroup.IsAlly(shooter))
                    return false;
                if (!TryGetMember(person.ProfileId, out var seat) || !Gfl2Ref.Same(seat.Player, person) ||
                    !seat.IsAlive || seat.IsDowned || RoleOf(seat) != EchelonRole.Defender ||
                    seat.Commander == null || group.IsAlly(seat.Commander)) return false;
                EchelonContactStats.Note(seat, "defRetain");
                return true;
            }
            catch { return false; }
        }

        private static float nextDefenderReview;
        private static int reviewedAlert;
        internal static void RefreshDefenderPressure()
        {
            var shooter = commanderAttacker;
            float now = Time.time;
            if (shooter == null || now >= commanderAlertUntil ||
                (now < nextDefenderReview && reviewedAlert == commanderResponseId)) return;
            reviewedAlert = commanderResponseId;
            nextDefenderReview = now + 0.2f;
            try
            {
                if (!RoleBonusesEnabled || AliveDefenders.Count == 0 ||
                    shooter.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(shooter) || IsPlayerDowned(shooter) ||
                    AlliedBotsGroup == null || !AlliedBotsGroup.IsEnemy(shooter) || AlliedBotsGroup.IsAlly(shooter)) return;
                var bot = shooter.AIData?.BotOwner;
                var group = bot?.BotsGroup;
                if (group == null || !Gfl2Ref.Same(bot.GetPlayer, shooter) || Gfl2Ref.Same(group, AlliedBotsGroup) ||
                    IsBtrGroup(group) || IsMeleeOrBossCqbProtected(bot)) return;
                var memory = bot.Memory;
                var goal = memory?.GoalEnemy;
                if (goal?.Person == null || !Gfl2Ref.Same(goal.Owner, bot) ||
                    !(Gfl2Ref.Same(goal.Person, activeList[0].Commander) || IsEchelonProfile(goal.Person.ProfileId)) ||
                    group.IsAlly(goal.Person) || !group.IsEnemy(goal.Person)) return;
                // Keep enemy vision independent of whether the defender is facing the shooter.
                // Registration is not a visibility grant. EFT must see the defender itself.
                var defenders = AliveDefenders;
                for (int i = 0; i < defenders.Count; i++)
                {
                    var seat = defenders[i];
                    if (seat.IsDowned || !seat.IsAlive || seat.Player == null || seat.BotOwner == null ||
                        group.IsAlly(seat.Player) || group.IsAlly(seat.Commander)) continue;
                    if (Gfl2Ref.Same(goal.Person, seat.Player) && goal.IsVisible)
                    {
                        EchelonContactStats.Note(seat, "defHeld");
                        return;
                    }
                    RepairOpponentContact(seat, shooter);
                    if (bot.EnemiesController?.EnemyInfos?.TryGetValue(seat.Player, out var info) != true || info == null)
                        EchelonContactStats.Note(seat, "defMissing");
                    else if (!info.IsVisible) EchelonContactStats.Note(seat, "defHidden");
                    else EchelonContactStats.Note(seat, "defVisible");
                }
                if (!Gfl2Ref.Same(goal, memory.GoalEnemy)) return;
                var redirected = PreferVisibleDefender(goal);
                if (redirected == null || Gfl2Ref.Same(redirected, goal)) return;
                memory.GoalEnemy = redirected;
                if (Gfl2Ref.Same(memory.GoalEnemy, redirected) && TryGetMember(redirected.Person.ProfileId, out var picked))
                    EchelonContactStats.Note(picked, "defRedirect");
            }
            catch { } // A despawning enemy must never abort the squad tick.
        }

        internal static float LastSquadHitTime = float.NegativeInfinity;

        internal static int SelectSeats(EchelonTarget target, bool offensive = false)
        {
            int mask = 0;
            foreach (var m in activeList)
                if (m.IsAlive && !m.IsDowned && EchelonOrders.AcceptsOrder(RoleOf(m), m.Lock, target, offensive, ResolveRole == null))
                    mask |= 1 << (m.Seat - 1);
            return mask;
        }

        public static bool AnyMemberDowned()
        {
            if (IsCommanderDowned) return true;
            for (int i = 0; i < activeList.Count; i++)
            {
                var m = activeList[i];
                if (m != null && m.IsAlive && m.IsDowned)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure stealth/defensive ROE gate for Priority 155 (`EchelonHoldFireLayer`):
        /// ONLY active when the Doll is explicitly in `HoldFire` or unprovoked `ReturnFire` (unlocking on &lt;= 4.5m
        /// point-blank CQB threat or downed ally). Intentionally excludes the non-overwatch Sniper `&gt;100m` shot cap
        /// so a distant `GoalEnemy` never hijacks a Weapons-Free Sniper into the stealth layer above SAIN!
        /// </summary>
        public static bool ShouldEnforceHoldFireLayer(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive || member.IsDowned)
                return false;

            // Explicit cease fire is independent of the defensive exceptions for return fire.
            if (member.HoldFire) return true;
            if (!member.HoldFire && (!member.ReturnFire || Time.time - LastSquadHitTime <= 8f))
                return false;

            // Under ReturnFire, personally taking fire unlocks counter-fire immediately;
            // deployed SniperOverwatch reloading/healing yields Layer 155 so SAIN self-preservation can run.
            if (!member.HoldFire && member.ReturnFire)
            {
                if (member.BotOwner?.Memory?.IsUnderFire == true)
                    return false;
                if (IsOverwatchActive(member) &&
                    (member.BotOwner?.WeaponManager?.Reload?.Reloading == true ||
                     member.BotOwner?.Medecine?.Using == true))
                {
                    return false;
                }
            }

            if (AnyMemberDowned())
                return false;

            try
            {
                float unlockDist = member.HoldFire ? 4.5f : 8.0f;
                var ge = member.BotOwner?.Memory?.GoalEnemy;
                if (ge != null && ge.Person != null && ge.Person.HealthController != null &&
                    ge.Person.HealthController.IsAlive && !IsForbiddenNeutralTarget(ge.Person) &&
                    ge.IsVisible && ge.Distance <= unlockDist)
                {
                    return false;
                }
                var infos = member.BotOwner?.EnemiesController?.EnemyInfos;
                if (infos != null && infos.Count > 0)
                {
                    foreach (var kv in infos)
                    {
                        var ei = kv.Value;
                        if (ei == null || !ei.IsVisible || ei.Distance > unlockDist) continue;
                        if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                        if (member.BotOwner.Memory != null && member.BotOwner.Memory.GoalEnemy == null)
                            member.BotOwner.Memory.GoalEnemy = ei;
                        return false;
                    }
                }
                var sainClose = SainTryFindCloseContact?.Invoke(member, unlockDist, 0f);
                if (sainClose != null && sainClose.IsVisible && sainClose.Distance <= unlockDist)
                    return false;
            }
            catch { }

            return true;
        }

        /// <summary>
        /// Hardware trigger &amp; grenade safety gate (`ShootData.Shoot` / `BotGrenadeController.DoThrow`):
        /// enforces stealth ROE and the current follow or overwatch range limit.
        /// </summary>
        public static bool ShouldSuppressBotFire(EchelonMemberState member)
        {
            if (member != null && (member.HoldFire || member.IsDowned || !member.IsAlive ||
                (member.HasUrgentRescueTask && member.IsPrimaryRescuer))) return true;
            if (member == null || !member.IsAlive || member.IsDowned)
                return false;

            if (EmergencyRegroupPending(member)) return true;
            var target = member.BotOwner?.Memory?.GoalEnemy;
            // The native brain may request a burst before our next engagement tick.
            if (NativeTeamLaneBlocked501(member, target)) return true;
            // A native trigger may run before the order tick, or after cover has closed.
            if (target != null && member.CombatOrder == EchelonCombatOrderType.FocusFire &&
                Time.time < member.CombatOrderUntil && !HasDirectLane(member, target)) return true;
            // The native brain can replace its goal between our update and Shoot().
            // Only a visible, shootable immediate threat can displace a tracked attacker.
            if (Time.time < commanderAlertUntil && !Gfl2Ref.Same(target?.Person, commanderAttacker) &&
                HasDirectLane(member, CommanderTrackTarget(member)) &&
                !(target != null && target.IsVisible && target.CanShoot && target.Distance <= 10f &&
                  target.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(target.Person)))
                return true;
            if (Time.time < commanderAlertUntil && target != null && Gfl2Ref.Same(target.Person, commanderAttacker) &&
                member.Order != EchelonOrder.Follow && !HasDirectLane(member, target)) return true;
            if (Time.time < commanderAlertUntil && target != null && Gfl2Ref.Same(target.Person, commanderAttacker) &&
                ((member.Order == EchelonOrder.Follow && member.Lock == EchelonLock.None &&
                  (member.CombatOrder == EchelonCombatOrderType.None || Time.time >= member.CombatOrderUntil ||
                   CanAnswerDuringFocus(member))) || CanAnswerFromAssignment(member, target)))
                return !IsCommanderFireTarget(member, target) || !CommanderReadyToShoot(member) || ShouldEnforceHoldFireLayer(member);
            if (RoleOf(member) == EchelonRole.Sniper && target?.Distance > SniperRange(member))
                return true;

            return ShouldEnforceHoldFireLayer(member);
        }

        public static int GetWallBlockerMask()
        {
            if (cachedWallMask < 0)
            {
                int m = LayerMask.GetMask("HighPolyCollider", "LowPolyCollider", "Terrain", "DoorLowPolyCollider");
                cachedWallMask = m != 0 ? m : ((1 << 11) | (1 << 12) | (1 << 18));
            }
            return cachedWallMask;
        }

        public static bool HasAnyStandingRescuer()
        {
            for (int i = 0; i < activeList.Count; i++)
            {
                var m = activeList[i];
                if (m != null && m.IsAlive && !m.IsDowned)
                    return true;
            }
            return false;
        }

        public static void ExecuteRescueLogic(EchelonMemberState member)
        {
            ExecuteRescueLogicHook?.Invoke(member);
        }

        public static void ClearRaidState()
        {
            ResetSquadSound501();
            ResetCommanderFire();
            EchelonSquadBrain501.Reset();
            DemoRoleSkills.ResetRaid();
            CommanderLastStandUsed = false;
            CommanderLastHitTime = -99f;
            LastSquadHitTime = float.NegativeInfinity;
            byProfileId.Clear();
            preSpawnSeatByProfile.Clear();
            preSpawnSeatByEquipment.Clear();
            activeList.Clear();
            aliveDefendersCache.Clear();
            aliveDefendersFrame = -1;
            privateBotFileSettings.Clear();
            defenderChoices.Clear();
            nextDefenderReview = 0f;
            reviewedAlert = 0;
            DemoMelee.ResetRaid();
            DemoFrameArmor.ResetRaid();
            DemoFrame.ResetRaid();
            IsSpawningEscort = false;
            RosterVersion++;
            selfCareNextPromoteByBot.Clear();
            selfCarePendingPromoteSeqByBot.Clear();
            selfCarePendingPromoteAtByBot.Clear();
            selfCareSupplyCheckedAtByBot.Clear();
            selfCarePromoteSeqCounter = 0;
            AlliedBotsGroup = null;
            CurrentRaidId = "";
            LootSettledForCurrentRaid = false;
            IsCommanderDowned = false;
            CommanderDownedAtTime = 0f;
            CommanderBleedoutExpireTime = 0f;
            CommanderInvulnerableUntil = 0f;
            AllowCommanderGenuineDeath = false;
            CommanderRevivesUsed = 0;
            CommanderCurrentReviverName = "";
            CommanderReviveProgress01 = 0f;
            ActiveBeacons.Clear();
            ActiveSweepMode = EchelonSweepMode.None;
            ActiveSweepCenter = Vector3.zero;
            ActiveSweepRadius = 0f;
            formationComputeFrame = -1;
            formationComputesThisFrame = 0;
            hasCommanderFormationAnchor = false;
            commanderFormationAnchorPos = Vector3.zero;
            commanderTravelHeading = Vector3.forward;
            ClearAllSeatReservations();
            OnRaidStateCleared?.Invoke();
        }

        internal static void PreRegisterExpectedMember(string profileId, string equipmentId, int seat)
        {
            if (!string.IsNullOrEmpty(profileId))
                preSpawnSeatByProfile[profileId] = seat;
            if (!string.IsNullOrEmpty(equipmentId))
                preSpawnSeatByEquipment[equipmentId] = seat;
        }

        internal static void RegisterActivatedMember(EchelonMemberState state)
        {
            if (state == null || string.IsNullOrEmpty(state.ProfileId)) return;
            // Evict at registration. The same seat can change twice between two skill ticks.
            for (int i = activeList.Count - 1; i >= 0; --i)
            {
                var old = activeList[i];
                if (old.ProfileId != state.ProfileId && old.Seat != state.Seat) continue;
                activeList.RemoveAt(i);
                if (ReferenceEquals(old, state)) continue;
                byProfileId.Remove(old.ProfileId);
                if (preSpawnSeatByProfile.TryGetValue(old.ProfileId, out var slot) && slot == old.Seat)
                    preSpawnSeatByProfile.Remove(old.ProfileId);
                if (!string.IsNullOrEmpty(old.EquipmentId) &&
                    preSpawnSeatByEquipment.TryGetValue(old.EquipmentId, out slot) && slot == old.Seat)
                    preSpawnSeatByEquipment.Remove(old.EquipmentId);
                OnMemberReplaced?.Invoke(old);
            }
            byProfileId[state.ProfileId] = state;
            preSpawnSeatByProfile[state.ProfileId] = state.Seat;
            if (!string.IsNullOrEmpty(state.EquipmentId))
                preSpawnSeatByEquipment[state.EquipmentId] = state.Seat;

            activeList.Add(state);
            activeList.Sort((a, b) => a.Seat.CompareTo(b.Seat));
            aliveDefendersFrame = -1;
            RosterVersion++;
        }

        public static int RosterVersion { get; private set; }
        internal static event Action<EchelonMemberState> OnMemberReplaced;
        public static bool IsSpawningEscort { get; internal set; }

        internal static bool HasDownedMember()
        {
            // Inspect the same index as TryGetMember. A seat can still be in
            // transition, and a cached count can lag a revive or a replacement.
            foreach (var entry in byProfileId)
                if (entry.Value != null && entry.Value.IsDowned)
                    return true;
            return false;
        }

        public static bool TryGetMember(string profileId, out EchelonMemberState state)
        {
            if (!string.IsNullOrEmpty(profileId) && byProfileId.TryGetValue(profileId, out state) && state != null)
                return true;
            state = null;
            return false;
        }

        public static bool TryGetMemberByBot(BotOwner bot, out EchelonMemberState state)
        {
            int count = activeList.Count;
            if (count == 0 || ReferenceEquals(bot, null))
            {
                state = null;
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                var m = activeList[i];
                if (Gfl2Ref.Same(m.BotOwner, bot))
                {
                    state = m;
                    return true;
                }
            }
            state = null;
            return false;
        }

        public static bool IsEchelonProfile(string profileId)
        {
            return !string.IsNullOrEmpty(profileId) &&
                   (byProfileId.ContainsKey(profileId) || preSpawnSeatByProfile.ContainsKey(profileId));
        }

        public static bool TryGetEscortSeat(string profileId, string equipmentId, out int seat)
        {
            // Match AppearanceSync.FindEscort. A copied equipment tree is not
            // proof of identity once the actor has its own profile.
            if (!string.IsNullOrEmpty(profileId))
                return preSpawnSeatByProfile.TryGetValue(profileId, out seat);
            if (!string.IsNullOrEmpty(equipmentId) && preSpawnSeatByEquipment.TryGetValue(equipmentId, out seat))
                return true;
            seat = 0;
            return false;
        }

        private static string GetEquipmentFallbackId(IPlayer candidate, string profileId)
        {
            // Both identity lookups only use gear when no profile ID is available.
            if (!string.IsNullOrEmpty(profileId)) return null;
            // A different equipment object can reuse a native address during a raid.
            var eq = candidate?.PlayerBody?.Equipment;
            return eq == null ? null : eq.Id.ToString();
        }

        public static bool IsProtectedFriendly(IPlayer candidate)
        {
            if (candidate == null) return false;
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.MainPlayer != null && WardrobeIl2CppCompat.SameNative(candidate, gw.MainPlayer))
                return true;
            string pid = candidate.ProfileId;
            if (IsEchelonProfile(pid))
                return true;
            if (!candidate.IsAI)
                return true;
            var app = DestroyerAppearance.Instance;
            if (app != null && app.IsFriendlyActor(pid, GetEquipmentFallbackId(candidate, pid), Gfl2Cast.As<Player>(candidate)))
                return true;
            return false;
        }

        public static bool IsForbiddenNeutralTarget(IPlayer candidate)
        {
            if (candidate == null) return false;
            if (IsProtectedFriendly(candidate)) return true;
            return HasNeutralRole(candidate);
        }

        internal static bool HasNeutralRole(IPlayer candidate)
        {
            var role = candidate.Profile?.Info?.Settings?.Role;
            if (!role.HasValue) return false;
            return role.Value == WildSpawnType.gifter ||
                   role.Value == WildSpawnType.shooterBTR ||
                   role.Value == WildSpawnType.peacefullZryachiyEvent;
        }

        public static bool IsBtrBot(BotOwner bot)
        {
            if (bot == null) return false;
            var btrBot = EFT.Vehicle.BtrController.Instance?.BotShooterBtr;
            if (!ReferenceEquals(btrBot, null) && btrBot != null && Gfl2Ref.Same(btrBot, bot))
                return true;
            return bot.Profile?.Info?.Settings?.Role == WildSpawnType.shooterBTR;
        }

        public static bool IsBtrGroup(BotsGroup group)
        {
            if (group == null) return false;
            var btrBot = EFT.Vehicle.BtrController.Instance?.BotShooterBtr;
            if (!ReferenceEquals(btrBot, null) && btrBot != null && Gfl2Ref.Same(btrBot.BotsGroup, group))
                return true;
            return group.HaveMemberWithRole(WildSpawnType.shooterBTR);
        }

        internal static Func<IPlayer, bool> IsActorDownedHook;

        public static bool IsPlayerDowned(IPlayer player)
        {
            if (player == null) return false;
            try
            {
                if (IsActorDownedHook != null)
                    return IsActorDownedHook(player);
            }
            catch { }
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.MainPlayer != null && Gfl2Ref.Same(player, gw.MainPlayer))
                return IsCommanderDowned;
            return TryGetMember(player.ProfileId, out var m) && m.IsDowned;
        }

        private static Il2CppStructArray<Vector3> sharedPathCorners = new Il2CppStructArray<Vector3>(64);

        private static float MeasurePathLength(NavMeshPath path)
        {
            if (path == null) return float.MaxValue;
            // Avoid unstripped rebuilt BlittableArrayWrapper delegate in GetCornersNonAlloc;
            // path.corners uses the direct native method pointer in EFT 1.3.5.1.
            var full = path.corners;
            if (full == null || full.Length < 2) return 0f;
            float fullLen = 0f;
            for (int i = 1; i < full.Length; i++)
                fullLen += Vector3.Distance(full[i - 1], full[i]);
            return fullLen;
        }

        internal static Vector3 FindHoldCover(BotOwner bot, Vector3 waypoint)
        {
            var points = GetReadyCoverPoints(bot, waypoint, 3f);
            if (points == null) return waypoint;
            float shortest = float.MaxValue;
            Vector3 best = waypoint;
            foreach (var point in points)
            {
                if (point == null) continue;
                float d = (point.Position - waypoint).sqrMagnitude;
                if (d >= shortest || !IsCandidateSafeAndReachable(waypoint, point.Position, 0.8f, 2.6f, out var pos))
                    continue;
                shortest = d;
                best = pos;
            }
            return best;
        }

        internal static Il2CppSystem.Collections.Generic.List<CustomNavigationPoint> GetReadyCoverPoints(
            BotOwner bot, Vector3 center, float radius)
        {
            // EFT registers the bot before its first manual update populates the personal voxel map.
            // GetClosePoints logs its own errors, so defer optional cover selection until then.
            if (!EchelonRaidManager.IsLiveObject(bot) || bot.BotState != EBotState.Active) return null;
            var covers = bot.Covers;
            var voxels = bot.VoxelesPersonalData;
            if (covers == null || covers.WasCollected || voxels == null || voxels.WasCollected ||
                !EchelonRaidManager.IsLiveObject(voxels._data) || voxels.CurVoxel == null) return null;
            var points = voxels._allPoints;
            return points == null || points.Count == 0 ? null : covers.GetClosePoints(center, radius);
        }

        private static readonly Vector3[] reservedSeatPositions = new Vector3[4];
        private static readonly float[] reservedSeatUntil = new float[4];

        private struct NavCandidateCounters
        {
            public int SampleFail, HeightFail, LineFail, CapsuleFail, PathFail, LenFail, Occupied;
        }

        internal static void ReserveSeatPlacement(int seat, Vector3 pos, float durationSeconds = 12f)
        {
            int idx = seat - 1;
            if (idx < 0 || idx >= reservedSeatPositions.Length) return;
            reservedSeatPositions[idx] = pos;
            reservedSeatUntil[idx] = Time.unscaledTime + durationSeconds;
        }

        internal static void ClearSeatReservation(int seat)
        {
            int idx = seat - 1;
            if (idx < 0 || idx >= reservedSeatUntil.Length) return;
            reservedSeatUntil[idx] = 0f;
        }

        private static void ClearAllSeatReservations()
        {
            for (int i = 0; i < reservedSeatUntil.Length; i++)
            {
                reservedSeatPositions[i] = Vector3.zero;
                reservedSeatUntil[i] = 0f;
            }
        }


        private static bool IsCandidateSafeAndReachable(Vector3 anchorNav, Vector3 rawCandidate, float sampleRadius, float maxPathMultiple, out Vector3 safeNavPos)
        {
            NavCandidateCounters unused = default;
            return IsCandidateSafeAndReachable(anchorNav, rawCandidate, sampleRadius, maxPathMultiple, out safeNavPos, ref unused);
        }

        private static bool IsCandidateSafeAndReachable(Vector3 anchorNav, Vector3 rawCandidate, float sampleRadius, float maxPathMultiple, out Vector3 safeNavPos, ref NavCandidateCounters stats)
        {
            safeNavPos = anchorNav;
            if (!NavMesh.SamplePosition(rawCandidate, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
            {
                stats.SampleFail++;
                return false;
            }
            return ValidateProjectedSlot(anchorNav, hit, maxPathMultiple, out safeNavPos, ref stats);
        }

        private static bool ValidateProjectedSlot(Vector3 anchorNav, NavMeshHit hit, float maxPathMultiple,
            out Vector3 safeNavPos, ref NavCandidateCounters stats)
        {
            safeNavPos = anchorNav;
            // Reject snapping onto upper rafters / catwalks or basements across floors!
            if (Mathf.Abs(hit.position.y - anchorNav.y) > 1.35f)
            {
                stats.HeightFail++;
                return false;
            }

            int wallMask = EchelonTacticalSight.SolidMask;
            Vector3 eyeAnchor = anchorNav + Vector3.up * 0.95f;
            Vector3 eyeCand = hit.position + Vector3.up * 0.95f;
            if ((eyeCand - eyeAnchor).sqrMagnitude > 0.04f &&
                Physics.Linecast(eyeAnchor, eyeCand, wallMask, QueryTriggerInteraction.Ignore))
            {
                stats.LineFail++;
                return false;
            }

            // Reject points embedded inside brick walls, doorframes, lockers, crates, or oxygen tanks!
            if (Gfl2Bool.CheckCapsule(
                    hit.position + Vector3.up * 0.48f,
                    hit.position + Vector3.up * 1.38f,
                    0.26f,
                    wallMask,
                    QueryTriggerInteraction.Ignore))
            {
                stats.CapsuleFail++;
                return false;
            }

            // Verify a genuine, short, unbroken NavMesh walk path back to anchorNav!
            sharedNavPath.ClearCorners();
            if (!NavMesh.CalculatePath(hit.position, anchorNav, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete)
            {
                stats.PathFail++;
                return false;
            }

            float directDist = Vector3.Distance(hit.position, anchorNav);
            float pathLen = MeasurePathLength(sharedNavPath);
            if (pathLen > Mathf.Max(4.0f, directDist * maxPathMultiple + 1.2f))
            {
                stats.LenFail++;
                return false;
            }

            safeNavPos = hit.position;
            return true;
        }

        private static bool IsTooCloseToOtherEscort(Vector3 cand, Vector3 anchorPos, EchelonMemberState exclude, int excludeSeat, float minSepSq, float minAnchorSepSq)
        {
            if (minAnchorSepSq > 0.001f)
            {
                Vector3 da = cand - anchorPos;
                da.y = 0f;
                if (da.sqrMagnitude < minAnchorSepSq) return true;
            }
            if (minSepSq <= 0.001f) return false;
            for (int i = 0; i < activeList.Count; i++)
            {
                var other = activeList[i];
                if (other == null || other == exclude || !other.IsAlive || other.Player == null) continue;
                if (excludeSeat > 0 && other.Seat == excludeSeat) continue;
                Vector3 d = other.Player.Position - cand;
                d.y = 0f;
                if (d.sqrMagnitude < minSepSq) return true;
            }
            float nowUnscaled = Time.unscaledTime;
            for (int s = 0; s < reservedSeatUntil.Length; s++)
            {
                if (reservedSeatUntil[s] <= nowUnscaled) continue;
                int seatNum = s + 1;
                if ((excludeSeat > 0 && seatNum == excludeSeat) || (exclude != null && seatNum == exclude.Seat)) continue;
                Vector3 d = reservedSeatPositions[s] - cand;
                d.y = 0f;
                if (d.sqrMagnitude < minSepSq) return true;
            }
            return false;
        }

        private static bool TryFindGroundedRadialSlot(
            Vector3 anchorPos,
            Vector3 fwd,
            float preferredAngleDeg,
            int reserveForSeat,
            EchelonMemberState excludeMember,
            float minSepSq,
            float minCmdSepSq,
            out Vector3 groundedPos)
        {
            groundedPos = anchorPos;
            int wallMask = EchelonTacticalSight.SolidMask;
            float seatRot = reserveForSeat > 0 ? (reserveForSeat - 1) * 90f : 0f;
            float[] radii = { 1.85f, 2.75f, 3.65f };
            float[] offsets = { 0f, 35f, -35f, 75f, -75f, 120f, -120f, 180f };
            Vector3 eyeAnchor = anchorPos + Vector3.up * 1.05f;
            for (int r = 0; r < radii.Length; r++)
            {
                float rad = radii[r];
                for (int a = 0; a < offsets.Length; a++)
                {
                    float ang = (a == 0 && r == 0) ? preferredAngleDeg : (preferredAngleDeg + seatRot + offsets[a]);
                    Vector3 dir = Quaternion.Euler(0f, ang, 0f) * fwd;
                    Vector3 probe = anchorPos + dir * rad;
                    if (!Physics.Raycast(probe + Vector3.up * 3.0f, Vector3.down, out var floor, 7.5f, wallMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (floor.normal.y < 0.45f) continue;
                    Vector3 cand = floor.point;
                    if (Mathf.Abs(cand.y - anchorPos.y) > 2.4f) continue;
                    if (IsTooCloseToOtherEscort(cand, anchorPos, excludeMember, reserveForSeat, minSepSq, minCmdSepSq))
                        continue;
                    if (Physics.Linecast(eyeAnchor, cand + Vector3.up * 1.05f, wallMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (Gfl2Bool.CheckCapsule(cand + Vector3.up * 0.72f, cand + Vector3.up * 1.55f, 0.24f, wallMask, QueryTriggerInteraction.Ignore))
                        continue;
                    groundedPos = cand;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Wall-proof, multi-floor-proof, capsule-verified NavMesh resolver used by initial raid spawn,
        /// corridor formation targets, emergency unstuck teleports, and rescue warps.
        /// Guarantees Dolls NEVER spawn inside walls or stack on Commander's 0.0m spot.
        /// </summary>
        public static Vector3 FindReachableTacticalNavPoint(
            Vector3 anchorPos,
            Vector3 referenceForward,
            float preferredAngleDeg,
            float preferredDist,
            float maxPathMultiple = 2.6f,
            float minOtherMemberSep = 0f,
            EchelonMemberState excludeMember = null,
            int reserveForSeat = 0,
            float minCommanderSep = 0f)
        {

            Vector3 fwd = referenceForward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            else fwd.Normalize();

            int seatKey = reserveForSeat > 0 ? reserveForSeat : (excludeMember != null ? excludeMember.Seat : 0);
            Vector3 anchorNav = anchorPos;
            bool anchorOnNav = false;
            if (NavMesh.SamplePosition(anchorPos, out NavMeshHit aHit, 2.4f, NavMesh.AllAreas) &&
                Mathf.Abs(aHit.position.y - anchorPos.y) <= 1.5f)
            {
                anchorNav = aHit.position;
                anchorOnNav = true;
            }
            else if (NavMesh.SamplePosition(anchorPos, out NavMeshHit aHitWide, 6.0f, NavMesh.AllAreas) &&
                     Mathf.Abs(aHitWide.position.y - anchorPos.y) <= 2.4f)
            {
                anchorNav = aHitWide.position;
                anchorOnNav = true;
            }
            else if (NavMesh.SamplePosition(anchorPos, out NavMeshHit aHitSlope, 12.0f, NavMesh.AllAreas) &&
                     Mathf.Abs(aHitSlope.position.y - anchorPos.y) <= 4.0f)
            {
                anchorNav = aHitSlope.position;
                anchorOnNav = true;
            }

            float minSepSq = minOtherMemberSep > 0f ? minOtherMemberSep * minOtherMemberSep : 0f;
            float minCmdSepSq = minCommanderSep > 0f ? minCommanderSep * minCommanderSep : 0f;
            Vector3 crowdedFallback = Vector3.zero;
            bool hasCrowdedFallback = false;
            NavCandidateCounters stats = default;

            // 1. Try the exact preferred tactical angle & distance first
            Vector3 prefDir = Quaternion.Euler(0f, preferredAngleDeg, 0f) * fwd;
            // Follow goals have a short claim while the mover accepts them. Keep that
            // rule on the fallback rings too, without changing spawn or rescue placement.
            bool formation = anchorOnNav && reserveForSeat == 0 && minCommanderSep == 0f &&
                minOtherMemberSep == FollowSlotSpacing && excludeMember?.Player != null &&
                !excludeMember.PursuingCommander && IsFreeFollow(excludeMember, Time.time);
            if (formation)
            {
                if (TryProjectFollowSlot(excludeMember, anchorPos, anchorNav, fwd, preferredAngleDeg, preferredDist, out var projected) &&
                    ValidateProjectedSlot(anchorNav, projected, maxPathMultiple, out var slot, ref stats))
                    return slot;
            }
            else
            if (IsCandidateSafeAndReachable(anchorNav, anchorNav + prefDir * preferredDist, 1.55f, maxPathMultiple, out Vector3 bestPos, ref stats))
            {
                if (!IsTooCloseToOtherEscort(bestPos, anchorPos, excludeMember, seatKey, minSepSq, minCmdSepSq))
                {
                    if (reserveForSeat > 0) ReserveSeatPlacement(reserveForSeat, bestPos);
                    return bestPos;
                }
                stats.Occupied++;
                crowdedFallback = bestPos;
                hasCrowdedFallback = true;
            }

            // 2. Sweep progressively tighter radii across safe angles (favoring rear/flank in tight Factory hallways)
            // Zero-allocation static sweep tables
            float r0 = Mathf.Min(preferredDist, 2.2f);
            float[] sweepAngles = preferredAngleDeg < 0f ? SweepAnglesNeg : SweepAnglesPos;

            for (int r = 0; r < 3; r++)
            {
                float rad = r == 0 ? r0 : (r == 1 ? 1.45f : 0.90f);
                for (int a = 0; a < sweepAngles.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, sweepAngles[a], 0f) * fwd;
                    if (formation)
                    {
                        if (NavMesh.SamplePosition(anchorNav + dir * rad, out var hit, 1.15f, NavMesh.AllAreas) &&
                            !IsOccupiedFollowSlot(excludeMember, hit.position, anchorPos, Time.time) &&
                            ValidateProjectedSlot(anchorNav, hit, maxPathMultiple, out var slot, ref stats))
                            return slot;
                        continue;
                    }
                    if (IsCandidateSafeAndReachable(anchorNav, anchorNav + dir * rad, 1.15f, maxPathMultiple, out var ringPos, ref stats))
                    {
                        if (!IsTooCloseToOtherEscort(ringPos, anchorPos, excludeMember, seatKey, minSepSq, minCmdSepSq))
                        {
                            if (reserveForSeat > 0) ReserveSeatPlacement(reserveForSeat, ringPos);
                            return ringPos;
                        }
                        stats.Occupied++;
                        if (!hasCrowdedFallback) { crowdedFallback = ringPos; hasCrowdedFallback = true; }
                    }
                }
            }

            // The wider fallback below places newly spawned actors. A nearby follower
            // needs a complete local path and should retry when the doorway opens.
            if (formation) return WaitForFollowSlot(excludeMember);
            int slopeTried = 0, slopeSampleFail = 0, slopeCapsuleFail = 0, slopePathFail = 0;
            Vector3 finalPos = anchorNav;
            bool foundSeparated = false;

            // 2b. Sloped/rocky outdoor fallback (e.g. Interchange PowerStation hillside where steep terrain
            // clips the low +0.48m capsule): verify NavMesh reachability + elevated torso clearance + member separation.
            if (anchorOnNav)
            {
                int wallMask = EchelonTacticalSight.SolidMask;
                for (int r = 0; r < 2 && !foundSeparated; r++)
                {
                    float rad = r == 0 ? Mathf.Max(1.6f, preferredDist) : 2.8f;
                    for (int a = 0; a < sweepAngles.Length; a++)
                    {
                        slopeTried++;
                        Vector3 dir = Quaternion.Euler(0f, sweepAngles[a], 0f) * fwd;
                        if (!NavMesh.SamplePosition(anchorNav + dir * rad, out NavMeshHit slopeHit, 2.2f, NavMesh.AllAreas))
                        {
                            slopeSampleFail++;
                            continue;
                        }
                        if (Mathf.Abs(slopeHit.position.y - anchorNav.y) > 2.2f)
                            continue;
                        if (Gfl2Bool.CheckCapsule(slopeHit.position + Vector3.up * 0.72f, slopeHit.position + Vector3.up * 1.55f, 0.24f, wallMask, QueryTriggerInteraction.Ignore))
                        {
                            slopeCapsuleFail++;
                            continue;
                        }
                        sharedNavPath.ClearCorners();
                        if (!NavMesh.CalculatePath(slopeHit.position, anchorNav, NavMesh.AllAreas, sharedNavPath) ||
                            sharedNavPath.status != NavMeshPathStatus.PathComplete)
                        {
                            slopePathFail++;
                            continue;
                        }
                        if (!IsTooCloseToOtherEscort(slopeHit.position, anchorPos, excludeMember, seatKey, minSepSq, minCmdSepSq))
                        {
                            finalPos = slopeHit.position;
                            foundSeparated = true;
                            break;
                        }
                        stats.Occupied++;
                        if (!hasCrowdedFallback) { crowdedFallback = slopeHit.position; hasCrowdedFallback = true; }
                    }
                }
            }

            // 2c. Wide same-floor NavMesh ring when immediate spawn hillside/expansion has sparse/missing NavMesh
            if (!foundSeparated && (minSepSq > 0.001f || minCmdSepSq > 0.001f))
            {
                int wallMask = EchelonTacticalSight.SolidMask;
                float seatRot = seatKey > 0 ? (seatKey - 1) * 90f : 0f;
                float[] wideRadii = { 3.8f, 6.5f, 10.5f, 15.0f, 22.0f, 30.0f };
                for (int r = 0; r < wideRadii.Length && !foundSeparated; r++)
                {
                    float rad = wideRadii[r];
                    float sampleRad = rad >= 15.0f ? 4.5f : 2.8f;
                    float maxDy = rad >= 15.0f ? 6.0f : 3.2f;
                    for (int a = 0; a < 12; a++)
                    {
                        Vector3 dir = Quaternion.Euler(0f, seatRot + a * 30f, 0f) * fwd;
                        if (!NavMesh.SamplePosition(anchorPos + dir * rad, out NavMeshHit wideHit, sampleRad, NavMesh.AllAreas))
                            continue;
                        if (Mathf.Abs(wideHit.position.y - anchorPos.y) > maxDy)
                            continue;
                        if (Gfl2Bool.CheckCapsule(wideHit.position + Vector3.up * 0.72f, wideHit.position + Vector3.up * 1.55f, 0.24f, wallMask, QueryTriggerInteraction.Ignore))
                            continue;
                        if (IsTooCloseToOtherEscort(wideHit.position, anchorPos, excludeMember, seatKey, minSepSq, minCmdSepSq))
                            continue;
                        finalPos = wideHit.position;
                        foundSeparated = true;
                        break;
                    }
                }
            }

            // 2c-2. Far nearest-edge NavMesh fallback (e.g. EFT 1.0 outer map expansion pockets with no NavMesh within 15-30m):
            // NEVER drop a bot onto unbaked off-NavMesh terrain if valid NavMesh exists within 65m!
            if (!foundSeparated && NavMesh.SamplePosition(anchorPos, out NavMeshHit farEdge, 65.0f, NavMesh.AllAreas))
            {
                int wallMask = EchelonTacticalSight.SolidMask;
                float seatRot = seatKey > 0 ? (seatKey - 1) * 90f : 0f;
                Vector3 farPos = farEdge.position;
                bool placedFar = false;
                if (minSepSq > 0.001f || minCmdSepSq > 0.001f)
                {
                    float[] edgeRadii = { 1.6f, 2.8f, 4.2f };
                    for (int r = 0; r < edgeRadii.Length && !placedFar; r++)
                    {
                        for (int a = 0; a < 8; a++)
                        {
                            Vector3 dir = Quaternion.Euler(0f, seatRot + a * 45f, 0f) * fwd;
                            if (!NavMesh.SamplePosition(farEdge.position + dir * edgeRadii[r], out NavMeshHit edgeHit, 2.2f, NavMesh.AllAreas))
                                continue;
                            if (Mathf.Abs(edgeHit.position.y - farEdge.position.y) > 2.5f)
                                continue;
                            if (Gfl2Bool.CheckCapsule(edgeHit.position + Vector3.up * 0.72f, edgeHit.position + Vector3.up * 1.55f, 0.24f, wallMask, QueryTriggerInteraction.Ignore))
                                continue;
                            if (IsTooCloseToOtherEscort(edgeHit.position, anchorPos, excludeMember, seatKey, minSepSq, minCmdSepSq))
                                continue;
                            farPos = edgeHit.position;
                            placedFar = true;
                            break;
                        }
                    }
                }
                finalPos = farPos;
                foundSeparated = true;
            }

            // 2d. Grounded physical per-seat radial separation when spawn terrain has NO nearby NavMesh
            // (prevents all 4 Dolls from stacking at 0.0m on Commander in off-NavMesh expansion pockets).
            if (!foundSeparated && (minSepSq > 0.001f || minCmdSepSq > 0.001f))
            {
                if (TryFindGroundedRadialSlot(anchorPos, fwd, preferredAngleDeg, seatKey, excludeMember, minSepSq, minCmdSepSq, out Vector3 groundSlot))
                {
                    finalPos = groundSlot;
                    foundSeparated = true;
                }
            }

            if (!foundSeparated && hasCrowdedFallback)
            {
                finalPos = crowdedFallback;
            }


            if (reserveForSeat > 0) ReserveSeatPlacement(reserveForSeat, finalPos);
            return finalPos;
        }

        internal static bool TryAssignAssaultSlot(EchelonMemberState member, Vector3 objective, Vector3 heading, bool retry, int ignoreReserveMask = 0)
        {
            if (!NavMesh.SamplePosition(member.Player.Position, out var start, 1.25f, NavMesh.AllAreas))
                return false;

            heading.y = 0f;
            heading = heading.sqrMagnitude > 0.001f ? heading.normalized : Vector3.forward;
            // Rotate the search order per seat. The outer ring also offers slots along a narrow corridor.
            for (int i = 0; i <= 16; i++)
            {
                float angle = ((member.Seat - 1) * 2 + i) * 45f;
                float radius = i < 8 ? 2.2f : i < 16 ? 3.6f : 0f;
                var raw = objective + Quaternion.Euler(0f, angle, 0f) * heading * radius;
                if (!IsCandidateSafeAndReachable(objective, raw, 1f, 2.8f, out var slot)) continue;
                if (retry && (slot - member.AssaultSlot).sqrMagnitude < 1.5f * 1.5f) continue;
                bool reserved = false;
                foreach (var other in activeList)
                {
                    if (other != member && (ignoreReserveMask & (1 << (other.Seat - 1))) == 0 &&
                        other.IsAlive && !other.IsDowned && other.Order == EchelonOrder.PushAssault &&
                        Time.time < other.AssaultObjectiveUntil && (other.AssaultSlot - slot).sqrMagnitude < 2f * 2f)
                    { reserved = true; break; }
                }
                if (reserved) continue;
                if (!NavMesh.CalculatePath(start.position, slot, NavMesh.AllAreas, sharedNavPath) ||
                    sharedNavPath.status != NavMeshPathStatus.PathComplete) continue;

                member.AssaultSlot = slot;
                member.AssaultRetried = retry;
                member.AssaultPointReached = false;
                member.AssaultBestRemaining = float.PositiveInfinity;
                member.AssaultProgressAt = member.AssaultMoveCheckAt = Time.time;
                member.HasCachedFormationGoal = false;
                return true;
            }
            return false;
        }

        private static bool AtAssaultSlot(EchelonMemberState member)
        {
            var pos = member.Player.Position;
            var slot = member.AssaultSlot;
            return (pos - slot).sqrMagnitude <= 1.6f * 1.6f && Mathf.Abs(pos.y - slot.y) < 1f &&
                !Gfl2Bool.NavMeshRaycast(pos, slot, out _, NavMesh.AllAreas);
        }

        // Remaining route length distinguishes advancing around a corner from repeatedly circling it.
        private static bool RecoverBlockedAssault(EchelonMemberState m, float now, bool busy)
        {
            var mover = m.BotOwner.Mover;
            float remaining = HasAssaultPath(mover, m.AssaultSlot) ? mover.DistDestination : 0f;
            if (!m.IsAssaultMoveStalled(now, remaining, busy)) return false;
            if (!m.AssaultRetried && TryAssignAssaultSlot(m, m.AssaultObjectivePoint, m.AnchorWatchDirection, true))
                return true;

            m.Order = EchelonOrder.Follow;
            m.AssaultObjectiveUntil = 0f;
            m.AssaultPointReached = false;
            OnOrderIssued(m, false, false);
            m.BotOwner.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Protect, false, -1f);
            EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Display(m.Nickname) + ExiliumLanguage.Choice("：突击路线受阻，正在归队", " · Assault route blocked, regrouping"));
            return true;
        }

        private static bool HasAssaultPath(BotMover mover, Vector3 slot)
        {
            if (mover == null || !mover.HasPathAndNoComplete) return false;
            var end = mover.TargetPoint;
            return end != null && end.HasValue && (end.Value - slot).sqrMagnitude <= 0.5f * 0.5f;
        }

        private static void UpdateCommanderFormationHeading(Player cmd, Vector3 cmdLookNorm)
        {
            if (cmd == null) return;
            Vector3 cmdPos = cmd.Position;
            if (!hasCommanderFormationAnchor)
            {
                commanderFormationAnchorPos = cmdPos;
                commanderTravelHeading = cmdLookNorm;
                hasCommanderFormationAnchor = true;
                return;
            }
            Vector3 delta = cmdPos - commanderFormationAnchorPos;
            delta.y = 0f;
            float distSq = delta.sqrMagnitude;
            if (distSq >= 2.2f * 2.2f)
            {
                commanderTravelHeading = delta / Mathf.Sqrt(distSq);
                commanderFormationAnchorPos = cmdPos;
            }
        }

        private static bool IsCommanderAimingOrInFirefight(EchelonMemberState member, float now, bool closing = false)
        {
            var cmd = member?.Commander;
            if (cmd != null)
            {
                try
                {
                    if (cmd.ProceduralWeaponAnimation != null && cmd.ProceduralWeaponAnimation.IsAiming)
                        return true;
                }
                catch { }
            }
            if ((now - CommanderLastHitTime) <= 4.5f || (now - LastSquadHitTime) <= 4.5f)
                return true;
            if (member != null && FollowShotHold501(member, now, closing))
                return true;
            var mem = member?.BotOwner?.Memory;
            if (mem != null && (mem.IsUnderFire || mem.GoalEnemy?.IsVisible == true))
                return true;
            return false;
        }

        private static bool IsPointInsideFrontFiringCone(Vector3 cmdPos, Vector3 cmdLookNorm, Vector3 pt, float maxDist, float halfAngleDeg)
        {
            Vector3 toPt = pt - cmdPos;
            toPt.y = 0f;
            float dSq = toPt.sqrMagnitude;
            if (dSq < 0.04f || dSq > maxDist * maxDist) return false;
            return Vector3.Angle(cmdLookNorm, toPt) < halfAngleDeg;
        }

        private const float FollowSlotSpacing = 1.05f;

        private static bool IsClaimedFollowSlot(EchelonMemberState member, Vector3 candidate, float now)
        {
            for (int i = 0; i < activeList.Count; i++)
            {
                var other = activeList[i];
                if (other == null || other == member || !other.HasCachedFormationGoal ||
                    other.PursuingCommander || other.LastFormationOrder != EchelonOrder.Follow) continue;
                Vector3 d = candidate - other.CachedFormationGoal;
                if (Mathf.Abs(d.y) > 1.5f) continue;
                d.y = 0f;
                if (d.sqrMagnitude >= FollowSlotSpacing * FollowSlotSpacing ||
                    other.GrenadeBusyUntil > now || !IsFreeFollow(other, now) ||
                    !other.IsAlive || !Gfl2Ref.Same(member.Commander, other.Commander)) continue;

                // Give the mover one refresh to accept a goal. Then only an actual
                // path to the same slot keeps it reserved.
                if (other.NextFormationComputeTime + 0.2f > now ||
                    HasAssaultPath(other.BotOwner?.Mover, other.CachedFormationGoal)) return true;
            }

            return false;
        }

        private static bool IsOccupiedFollowSlot(EchelonMemberState member, Vector3 candidate, Vector3 center, float now) =>
            IsClaimedFollowSlot(member, candidate, now) ||
            IsTooCloseToOtherEscort(candidate, center, member, member.Seat, FollowSlotSpacing * FollowSlotSpacing, 0f);

        // Resolve conflicts before asking the regular path solver. Check the projected
        // point, since a wall can fold different angles onto the same NavMesh edge.
        private static bool TryProjectFollowSlot(EchelonMemberState member, Vector3 center, Vector3 anchorNav,
            Vector3 forward, float angle, float radius, out NavMeshHit projected)
        {
            float now = Time.time;
            projected = default;
            float side = angle < 0f ? -1f : 1f;
            float step = side * (Mathf.Abs(angle) > 110f ? -22f : 22f);
            bool flankAvailable = false;
            for (int probe = 0; probe < 8; probe++)
            {
                // If the preferred flank is off the mesh, try single file before
                // checking the remaining angles. Each candidate is sampled at most once.
                int i = probe;
                if (probe > 0 && !flankAvailable) i = probe < 5 ? probe + 3 : probe - 4;
                bool rear = i >= 4;
                float testAngle = rear ? side * 168f : angle + step * i;
                float testRadius = rear ? 2.1f + (i - 4) * 1.25f : radius;
                Vector3 point = anchorNav + (Quaternion.Euler(0f, testAngle, 0f) * forward) * testRadius;
                // Most rear slots in a corridor are already taken. Skip those samples,
                // and recheck spacing whenever a projection actually moves the point.
                if (rear && IsOccupiedFollowSlot(member, point, center, now)) continue;
                if (!NavMesh.SamplePosition(point, out projected, 1.55f, NavMesh.AllAreas) ||
                    Mathf.Abs(projected.position.y - anchorNav.y) > 1.35f) continue;
                if (probe == 0) flankAvailable = true;
                if ((rear && (projected.position - point).sqrMagnitude < 0.000001f) ||
                    !IsOccupiedFollowSlot(member, projected.position, center, now)) return true;
            }
            return false;
        }

        private static Vector3 WaitForFollowSlot(EchelonMemberState member)
        {
            member.WaitingForFollowSlot = true;
            return member.Player.Position;
        }

        private static Vector3 FindFollowSlot(EchelonMemberState member, Vector3 center, Vector3 forward,
            float angle, float radius, float pathLimit)
        {
            member.WaitingForFollowSlot = false;
            return FindReachableTacticalNavPoint(center, forward, angle, radius, pathLimit, FollowSlotSpacing, member);
        }

        public static Vector3 ComputeFormationPoint(EchelonMemberState member) => ComputeFormationPoint(member, sidestepFromMuzzle: false);

        public static Vector3 ComputeFormationPoint(EchelonMemberState member, bool sidestepFromMuzzle)
        {
            if (member?.Commander == null)
                return member?.Player != null ? member.Player.Position : Vector3.zero;

            if (member.Order == EchelonOrder.HoldPosition && member.HoldAnchor.sqrMagnitude > 0.01f)
                return member.HoldAnchor;

            if (member.Order == EchelonOrder.MoveToPoint && member.TacticalWaypoint.sqrMagnitude > 0.01f)
                return member.TacticalWaypoint;

            Vector3 cmdPos = member.Commander.Position;
            Vector3 lookFwd = member.Commander.LookDirection;
            lookFwd.y = 0f;
            if (lookFwd.sqrMagnitude < 0.001f) lookFwd = Vector3.forward;
            else lookFwd.Normalize();

            UpdateCommanderFormationHeading(member.Commander, lookFwd);

            if (member.Order == EchelonOrder.PushAssault && Time.time < member.AssaultObjectiveUntil)
            {
                float commanderLimit = Mathf.Max(40f, member.OrderedDistance + 22f);
                bool overCommanderLeash = member.AssaultPerimeterRecallActive &&
                                          (member.AssaultSlot - cmdPos).sqrMagnitude > (commanderLimit - 8f) * (commanderLimit - 8f);
                if (!overCommanderLeash)
                    return member.AssaultSlot;
            }

            Vector3 botPos = member.Player != null ? member.Player.Position : cmdPos;
            Vector3 toBot = botPos - cmdPos;
            toBot.y = 0f;
            float botDist = toBot.magnitude;

            float defaultSide = member.Seat % 2 == 1 ? -1f : 1f;
            if (Mathf.Abs(member.PreferredFlankSide) < 0.5f)
                member.PreferredFlankSide = defaultSide;

            // Keep same side of Commander's live muzzle whenever bot is near/in front of Commander
            // so Defender/Medic NEVER walk horizontally across the Commander's ±35 deg firing line to swap sides!
            float crossWithLook = Vector3.Cross(lookFwd, toBot).y; // > 0 => bot is on Commander's RIGHT (+angle), < 0 => LEFT (-angle)
            if (sidestepFromMuzzle)
            {
                float escapeSide = Mathf.Abs(crossWithLook) > 0.05f ? (crossWithLook >= 0f ? 1f : -1f) : member.PreferredFlankSide;
                member.PreferredFlankSide = escapeSide;
                Vector3 escapePt = FindFollowSlot(member, cmdPos, lookFwd, escapeSide * 84f, 3.9f, 2.4f);
                if (member.WaitingForFollowSlot || IsPointInsideFrontFiringCone(cmdPos, lookFwd, escapePt, 6.2f, 36f) ||
                    escapeSide * Vector3.Cross(lookFwd, escapePt - cmdPos).y < -0.10f)
                {
                    escapePt = FindFollowSlot(member, cmdPos, lookFwd, escapeSide * 118f, 3.8f, 2.4f);
                    if (IsPointInsideFrontFiringCone(cmdPos, lookFwd, escapePt, 6.2f, 36f) ||
                        escapeSide * Vector3.Cross(lookFwd, escapePt - cmdPos).y < -0.10f)
                        return WaitForFollowSlot(member);
                }
                return escapePt;
            }

            Vector3 refFwd = member.Order == EchelonOrder.Follow ? commanderTravelHeading : lookFwd;
            float angleDeg;
            float dist;
            switch (member.Seat)
            {
                case 1: angleDeg = -118f; dist = 3.9f; break;
                case 2: angleDeg = +118f; dist = 3.9f; break;
                case 3: angleDeg = -150f; dist = 5.2f; break;
                default: angleDeg = +150f; dist = 5.2f; break;
            }

            var role = RoleOf(member);
            if (member.Order == EchelonOrder.Follow)
            {
                float side = member.PreferredFlankSide;
                if (botDist > 0.5f && botDist < 9.5f && Mathf.Abs(crossWithLook) > 0.15f)
                {
                    // Preserve whichever lateral side of the player's current sightline the Doll already occupies
                    side = crossWithLook >= 0f ? 1f : -1f;
                    member.PreferredFlankSide = side;
                }

                if (role == EchelonRole.Medic)
                {
                    angleDeg = side * 142f;
                    dist = 3.8f;
                }
                else if (role == EchelonRole.Defender)
                {
                    // Wide lateral-flank cover slot well outside Commander's ±35 deg front firing cone
                    angleDeg = side * 74f;
                    dist = 4.0f;
                }
                else if (role == EchelonRole.Vanguard)
                {
                    angleDeg = side * 78f;
                    dist = 4.2f;
                }
                if (member.Seat > 2 && role != EchelonRole.Unknown) dist += 0.9f;
            }
            if (member.Order == EchelonOrder.PushAssault)
            {
                angleDeg = (member.Seat % 2 == 1) ? -42f : +42f;
                dist = 5.8f + (member.Seat > 2 ? 1.8f : 0f);
            }

            Vector3 resolved = FindFollowSlot(member, cmdPos, refFwd, angleDeg, dist, 2.6f);
            if (member.WaitingForFollowSlot) return resolved;

            // Safety anti-crossing guard for Defender & Medic in Follow:
            // If the candidate falls inside Commander's ±36 deg front cone OR would require walking across
            // the front sightline from the opposite side, anchor laterally on the Doll's SAME side of lookFwd.
            if (member.Order == EchelonOrder.Follow && (role == EchelonRole.Defender || role == EchelonRole.Medic))
            {
                Vector3 toResolved = resolved - cmdPos;
                toResolved.y = 0f;
                float crossResolved = Vector3.Cross(lookFwd, toResolved).y;
                bool wouldCrossFrontLine =
                    botDist > 0.5f && botDist < 9.5f &&
                    Mathf.Abs(crossWithLook) > 0.15f &&
                    crossWithLook * crossResolved < -0.10f &&
                    (Vector3.Dot(lookFwd, toBot) > -0.5f || Vector3.Dot(lookFwd, toResolved) > 0.2f);

                if (wouldCrossFrontLine || IsPointInsideFrontFiringCone(cmdPos, lookFwd, resolved, 6.5f, 36f))
                {
                    float safeAngle = role == EchelonRole.Medic ? member.PreferredFlankSide * 142f : member.PreferredFlankSide * 84f;
                    resolved = FindFollowSlot(member, cmdPos, lookFwd, safeAngle, dist, 2.6f);
                    if (member.WaitingForFollowSlot) return resolved;
                }

                // Prefer nearby cover for Medic/Defender when settling, provided the cover stays outside front firing cone
                // and on the same side of the Commander's muzzle line.
                if (member.BotOwner != null)
                {
                    Vector3 cover = FindHoldCover(member.BotOwner, resolved);
                    Vector3 toCover = cover - cmdPos;
                    toCover.y = 0f;
                    bool coverCrossesFront =
                        botDist > 0.5f && botDist < 9.5f &&
                        Mathf.Abs(crossWithLook) > 0.15f &&
                        crossWithLook * Vector3.Cross(lookFwd, toCover).y < -0.10f &&
                        Vector3.Dot(lookFwd, toCover) > 0.2f;
                    if ((cover - resolved).sqrMagnitude <= 2.6f * 2.6f &&
                        !coverCrossesFront &&
                        (cover - resolved).sqrMagnitude > 0.001f &&
                        !IsOccupiedFollowSlot(member, cover, cmdPos, Time.time) &&
                        !IsPointInsideFrontFiringCone(cmdPos, lookFwd, cover, 6.5f, 36f))
                    {
                        resolved = cover;
                    }
                }
            }

            return resolved;
        }

        // ===================== SAIN 4.5.1 ZERO-DEPENDENCY HANDOFF BRIDGE =====================
        // CRITICAL FIX: In EFT AICoreStrategy.Update(), layers iterate in descending priority and
        // short-circuit on the first active layer. When a higher-priority GFL2_Echelon* layer
        // preempts SAIN's CombatSoloLayer / CombatSquadLayer / SAINAvoidThreatLayer, SAINLayer.IsActive()
        // is NEVER called, so SAINLayer.CheckActiveChanged(false) NEVER clears BotComponent.ActiveLayer!
        // That leaves BotComponent.SAINLayersActive == true forever, causing SAIN's BotMoverManualUpdatePatch
        // to suppress EFT BotMover.ManualUpdate() while SAINMoverClass continues driving the Doll away!
        // This bridge cleanly hands control from SAIN back to EFT BotMover on the exact same frame.
        private static class EchelonSainBridge
        {
            private static bool initialized;
            private static bool available;
            private static MethodInfo getSainMethod;
            private static MethodInfo getSainByPlayerMethod;
            private static Func<IPlayer, object> getSainByPlayerFast;
            private static PropertyInfo componentOwnerProp;
            private static Func<object, object> componentOwnerFast;
            private static PropertyInfo botActivationProp;
            private static PropertyInfo moverProp;
            private static PropertyInfo decisionProp;
            private static PropertyInfo enemyControllerProp;
            private static PropertyInfo adsControllerProp;
            private static PropertyInfo sainLayersActiveProp;
            private static PropertyInfo sainLayersActiveToggleProp;
            private static MethodInfo setActiveLayerMethod;
            private static MethodInfo setCurrentActionMethod;
            private static MethodInfo toggleCheckMethod;
            private static MethodInfo moverStopMethod;
            private static MethodInfo resetDecisionsMethod;
            private static MethodInfo clearEnemyMethod;
            private static MethodInfo setAdsMethod;
            private static object esainLayerNone;

            private static readonly object[] args1 = new object[1];
            private static readonly object[] args2 = new object[2];

            // C2: Precompiled zero-boxing typed delegates for hot SAIN 4.5.1 bridge calls (with safe reflection fallback)
            private static Func<string, object> getSainFast;
            private static Func<object, object> botActivationFast;
            private static Func<object, object> moverFast;
            private static Func<object, object> decisionFast;
            private static Func<object, object> enemyControllerFast;
            private static Func<object, object> adsControllerFast;
            private static Func<object, bool> sainLayersActiveFast;
            private static Func<object, object> sainLayersActiveToggleFast;
            private static Action<object> setActiveLayerNoneFast;
            private static Action<object> setCurrentActionNullFast;
            private static Action<object, bool, float> toggleCheckFast;
            private static Action<object> moverStopFast;
            private static Action<object, bool> resetDecisionsFast;
            private static Action<object> clearEnemyFast;
            private static Action<object, bool, bool> setAdsFast;

            private static Func<object, object> CompileObjGetter(PropertyInfo prop, Type ownerType)
            {
                if (prop == null || ownerType == null) return null;
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var body = Expression.Convert(Expression.Property(Expression.Convert(p, ownerType), prop), typeof(object));
                    return Expression.Lambda<Func<object, object>>(body, p).Compile();
                }
                catch { return null; }
            }

            private static Action<object> CompileVoidAction(MethodInfo method, Type ownerType)
            {
                if (method == null || ownerType == null) return null;
                try
                {
                    var p = Expression.Parameter(typeof(object), "o");
                    var body = Expression.Call(Expression.Convert(p, ownerType), method);
                    return Expression.Lambda<Action<object>>(body, p).Compile();
                }
                catch { return null; }
            }

            private static Func<TKey, object> CompileLookup<TKey>(MethodInfo lookup, Type botCompType)
            {
                if (lookup == null) return null;
                try
                {
                    var key = Expression.Parameter(typeof(TKey), "key");
                    var vComp = Expression.Variable(botCompType, "c");
                    var call = Expression.Call(lookup, key, vComp);
                    var body = Expression.Block(
                        new[] { vComp },
                        Expression.Condition(call, Expression.Convert(vComp, typeof(object)), Expression.Constant(null, typeof(object))));
                    return Expression.Lambda<Func<TKey, object>>(body, key).Compile();
                }
                catch { return null; }
            }

            private static void CompileFastDelegates(
                Type botCompType, Type actType, Type layerEnumType, Type botActionIface,
                Type toggleType, Type moverType, Type decisionType, Type enemyCtrlType, Type adsType)
            {
                getSainFast = CompileLookup<string>(getSainMethod, botCompType);
                getSainByPlayerFast = CompileLookup<IPlayer>(getSainByPlayerMethod, botCompType);
                componentOwnerFast = CompileObjGetter(componentOwnerProp, botCompType);
                botActivationFast = CompileObjGetter(botActivationProp, botCompType);
                moverFast = CompileObjGetter(moverProp, botCompType);
                decisionFast = CompileObjGetter(decisionProp, botCompType);
                enemyControllerFast = CompileObjGetter(enemyControllerProp, botCompType);
                adsControllerFast = CompileObjGetter(adsControllerProp, botCompType);
                sainLayersActiveToggleFast = CompileObjGetter(sainLayersActiveToggleProp, actType);

                if (sainLayersActiveProp != null && sainLayersActiveProp.PropertyType == typeof(bool))
                {
                    try
                    {
                        var p = Expression.Parameter(typeof(object), "a");
                        var body = Expression.Property(Expression.Convert(p, actType), sainLayersActiveProp);
                        sainLayersActiveFast = Expression.Lambda<Func<object, bool>>(body, p).Compile();
                    }
                    catch { sainLayersActiveFast = null; }
                }

                if (setActiveLayerMethod != null)
                {
                    try
                    {
                        var p = Expression.Parameter(typeof(object), "a");
                        var body = Expression.Call(Expression.Convert(p, actType), setActiveLayerMethod, Expression.Constant(esainLayerNone, layerEnumType));
                        setActiveLayerNoneFast = Expression.Lambda<Action<object>>(body, p).Compile();
                    }
                    catch { setActiveLayerNoneFast = null; }
                }

                if (setCurrentActionMethod != null && botActionIface != null)
                {
                    try
                    {
                        var p = Expression.Parameter(typeof(object), "a");
                        var body = Expression.Call(Expression.Convert(p, actType), setCurrentActionMethod, Expression.Constant(null, botActionIface));
                        setCurrentActionNullFast = Expression.Lambda<Action<object>>(body, p).Compile();
                    }
                    catch { setCurrentActionNullFast = null; }
                }

                if (toggleCheckMethod != null && toggleType != null)
                {
                    try
                    {
                        var pObj = Expression.Parameter(typeof(object), "t");
                        var pVal = Expression.Parameter(typeof(bool), "v");
                        var pTime = Expression.Parameter(typeof(float), "tm");
                        var body = Expression.Call(Expression.Convert(pObj, toggleType), toggleCheckMethod, pVal, pTime);
                        toggleCheckFast = Expression.Lambda<Action<object, bool, float>>(body, pObj, pVal, pTime).Compile();
                    }
                    catch { toggleCheckFast = null; }
                }

                moverStopFast = CompileVoidAction(moverStopMethod, moverType);
                clearEnemyFast = CompileVoidAction(clearEnemyMethod, enemyCtrlType);

                if (resetDecisionsMethod != null && decisionType != null)
                {
                    try
                    {
                        var pObj = Expression.Parameter(typeof(object), "d");
                        var pForce = Expression.Parameter(typeof(bool), "f");
                        var body = Expression.Call(Expression.Convert(pObj, decisionType), resetDecisionsMethod, pForce);
                        resetDecisionsFast = Expression.Lambda<Action<object, bool>>(body, pObj, pForce).Compile();
                    }
                    catch { resetDecisionsFast = null; }
                }

                if (setAdsMethod != null && adsType != null)
                {
                    try
                    {
                        var pObj = Expression.Parameter(typeof(object), "ad");
                        var pVal = Expression.Parameter(typeof(bool), "v");
                        var pForce = Expression.Parameter(typeof(bool), "f");
                        var body = Expression.Call(Expression.Convert(pObj, adsType), setAdsMethod, pVal, pForce);
                        setAdsFast = Expression.Lambda<Action<object, bool, bool>>(body, pObj, pVal, pForce).Compile();
                    }
                    catch { setAdsFast = null; }
                }
            }

            private static void EnsureInitialized()
            {
                if (initialized) return;
                initialized = true;
                try
                {
                    Assembly sainAsm = null;
                    var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < assemblies.Length; i++)
                    {
                        var a = assemblies[i];
                        if (a != null && string.Equals(a.GetName().Name, "SAIN", StringComparison.OrdinalIgnoreCase))
                        {
                            sainAsm = a;
                            break;
                        }
                    }
                    if (sainAsm == null) return;

                    var enableType = sainAsm.GetType("SAIN.SAINEnableClass", false);
                    var botCompType = sainAsm.GetType("SAIN.Components.BotComponent", false);
                    var actType = sainAsm.GetType("SAIN.SAINComponent.Classes.SAINActivationClass", false);
                    var layerEnumType = sainAsm.GetType("SAIN.Models.Enums.ESAINLayer", false);
                    var botActionIface = sainAsm.GetType("SAIN.Layers.IBotAction", false);
                    var toggleType = sainAsm.GetType("SAIN.Helpers.Events.ToggleEvent", false);
                    var moverType = sainAsm.GetType("SAIN.SAINComponent.Classes.Mover.SAINMoverClass", false);
                    var decisionType = sainAsm.GetType("SAIN.SAINComponent.Classes.Decision.SAINDecisionClass", false);
                    var enemyCtrlType = sainAsm.GetType("SAIN.SAINComponent.Classes.EnemyClasses.SAINEnemyController", false);
                    var adsType = sainAsm.GetType("SAIN.SAINComponent.Classes.WeaponFunction.AimDownSightsController", false);

                    if (enableType == null || botCompType == null || actType == null || layerEnumType == null)
                        return;

                    getSainMethod = enableType.GetMethod(
                        "GetSAIN",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(string), botCompType.MakeByRefType() },
                        null);
                    getSainByPlayerMethod = enableType.GetMethod(
                        "GetSAIN", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(IPlayer), botCompType.MakeByRefType() }, null);
                    componentOwnerProp = botCompType.GetProperty("BotOwner", BindingFlags.Public | BindingFlags.Instance);
                    if ((getSainByPlayerMethod == null && getSainMethod == null) || componentOwnerProp?.CanRead != true)
                        return;

                    botActivationProp = botCompType.GetProperty("BotActivation", BindingFlags.Public | BindingFlags.Instance);
                    moverProp = botCompType.GetProperty("Mover", BindingFlags.Public | BindingFlags.Instance);
                    decisionProp = botCompType.GetProperty("Decision", BindingFlags.Public | BindingFlags.Instance);
                    enemyControllerProp = botCompType.GetProperty("EnemyController", BindingFlags.Public | BindingFlags.Instance);
                    adsControllerProp = botCompType.GetProperty("AimDownSightsController", BindingFlags.Public | BindingFlags.Instance);

                    sainLayersActiveProp = actType.GetProperty("SAINLayersActive", BindingFlags.Public | BindingFlags.Instance);
                    sainLayersActiveToggleProp = actType.GetProperty("SAINLayersActiveToggle", BindingFlags.Public | BindingFlags.Instance);
                    setActiveLayerMethod = actType.GetMethod("SetActiveLayer", BindingFlags.Public | BindingFlags.Instance, null, new[] { layerEnumType }, null);
                    if (botActionIface != null)
                        setCurrentActionMethod = actType.GetMethod("SetCurrentAction", BindingFlags.Public | BindingFlags.Instance, null, new[] { botActionIface }, null);

                    if (toggleType != null)
                        toggleCheckMethod = toggleType.GetMethod("CheckToggle", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(bool), typeof(float) }, null);
                    if (moverType != null)
                        moverStopMethod = moverType.GetMethod("Stop", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (decisionType != null)
                        resetDecisionsMethod = decisionType.GetMethod("ResetDecisions", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(bool) }, null);
                    if (enemyCtrlType != null)
                        clearEnemyMethod = enemyCtrlType.GetMethod("ClearEnemy", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (adsType != null)
                        setAdsMethod = adsType.GetMethod("SetADS", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(bool), typeof(bool) }, null);

                    esainLayerNone = Enum.ToObject(layerEnumType, 0);
                    available = botActivationProp != null && setActiveLayerMethod != null;
                    if (available)
                        CompileFastDelegates(botCompType, actType, layerEnumType, botActionIface, toggleType, moverType, decisionType, enemyCtrlType, adsType);
                }
                catch
                {
                    available = false;
                }
            }

            private static object Lookup<TKey>(TKey key, ref Func<TKey, object> fast, MethodInfo method) where TKey : class
            {
                if (fast != null)
                {
                    try { return fast(key); }
                    // An owner can disappear during registration. Do not retry the same lookup or
                    // permanently send every other member through reflection for a transient failure.
                    catch (Exception ex) when (IsDelegateBindingFailure(ex)) { fast = null; }
                    catch { return null; }
                }
                args2[0] = key;
                args2[1] = null;
                try
                {
                    return method.Invoke(null, args2) is bool ok && ok ? args2[1] : null;
                }
                catch { return null; }
                finally
                {
                    args2[0] = null;
                    args2[1] = null;
                }
            }

            private static bool IsDelegateBindingFailure(Exception ex) =>
                ex is MemberAccessException || ex is InvalidCastException ||
                ex is InvalidProgramException || ex is System.Security.VerificationException;

            private static object ReadComponent(object component, ref Func<object, object> fast, PropertyInfo property)
            {
                if (fast != null)
                {
                    try { return fast(component); }
                    catch (Exception ex) when (IsDelegateBindingFailure(ex)) { fast = null; }
                }
                return property.GetValue(component, null);
            }

            private static bool IsCurrentOwner(object component, BotOwner bot)
            {
                if (component == null || (component is UnityEngine.Object unity && unity == null)) return false;
                var owner = ReadComponent(component, ref componentOwnerFast, componentOwnerProp);
                return Gfl2Ref.Same(owner, bot);
            }

            private static object TryGetBotComponent(BotOwner bot)
            {
                if (!available || bot == null) return null;
                object comp = null;
                // A zone migration can leave the two lookups briefly out of sync.
                // Both must prove ownership before we touch any decision or movement.
                if (getSainByPlayerMethod != null)
                {
                    comp = Lookup<IPlayer>(bot, ref getSainByPlayerFast, getSainByPlayerMethod);
                    if (IsCurrentOwner(comp, bot)) return comp;
                    comp = null;
                }
                if (comp == null && getSainMethod != null)
                {
                    string pid = bot.ProfileId;
                    if (string.IsNullOrEmpty(pid)) return null;
                    comp = Lookup(pid, ref getSainFast, getSainMethod);
                }
                if (!IsCurrentOwner(comp, bot)) return null;
                return comp;
            }

            public static bool ReleaseSainControl(BotOwner bot, bool onlyIfActive, bool resetDecisions, bool clearEnemy, bool dropAds)
            {
                EnsureInitialized();
                if (!available || bot == null) return false;
                try
                {
                    var comp = TryGetBotComponent(bot);
                    if (comp == null) return false;

                    var act = ReadComponent(comp, ref botActivationFast, botActivationProp);
                    if (act == null) return false;

                    bool wasActive = false;
                    if (sainLayersActiveFast != null)
                    {
                        wasActive = sainLayersActiveFast(act);
                    }
                    else if (sainLayersActiveProp != null)
                    {
                        var val = sainLayersActiveProp.GetValue(act, null);
                        if (val is bool b) wasActive = b;
                    }

                    if (onlyIfActive && !wasActive && !resetDecisions && !clearEnemy)
                        return false;

                    if (wasActive || !onlyIfActive)
                    {
                        if (setActiveLayerNoneFast != null)
                            setActiveLayerNoneFast(act);
                        else
                        {
                            args1[0] = esainLayerNone;
                            setActiveLayerMethod.Invoke(act, args1);
                            args1[0] = null;
                        }

                        if (sainLayersActiveToggleProp != null && toggleCheckMethod != null)
                        {
                            var toggle = sainLayersActiveToggleFast != null ? sainLayersActiveToggleFast(act) : sainLayersActiveToggleProp.GetValue(act, null);
                            if (toggle != null)
                            {
                                if (toggleCheckFast != null)
                                    toggleCheckFast(toggle, false, Time.time);
                                else
                                {
                                    args2[0] = false;
                                    args2[1] = Time.time;
                                    toggleCheckMethod.Invoke(toggle, args2);
                                    args2[0] = null;
                                    args2[1] = null;
                                }
                            }
                        }

                        if (setCurrentActionMethod != null)
                        {
                            if (setCurrentActionNullFast != null)
                                setCurrentActionNullFast(act);
                            else
                            {
                                args1[0] = null;
                                setCurrentActionMethod.Invoke(act, args1);
                            }
                        }

                        if (moverProp != null && moverStopMethod != null)
                        {
                            var sainMover = moverFast != null ? moverFast(comp) : moverProp.GetValue(comp, null);
                            if (sainMover != null)
                            {
                                if (moverStopFast != null) moverStopFast(sainMover);
                                else moverStopMethod.Invoke(sainMover, null);
                            }
                        }

                        if (dropAds && adsControllerProp != null && setAdsMethod != null)
                        {
                            var ads = adsControllerFast != null ? adsControllerFast(comp) : adsControllerProp.GetValue(comp, null);
                            if (ads != null)
                            {
                                if (setAdsFast != null)
                                    setAdsFast(ads, false, true);
                                else
                                {
                                    args2[0] = false;
                                    args2[1] = true;
                                    setAdsMethod.Invoke(ads, args2);
                                    args2[0] = null;
                                    args2[1] = null;
                                }
                            }
                        }
                    }

                    if (resetDecisions && decisionProp != null && resetDecisionsMethod != null)
                    {
                        var dec = decisionFast != null ? decisionFast(comp) : decisionProp.GetValue(comp, null);
                        if (dec != null)
                        {
                            if (resetDecisionsFast != null)
                                resetDecisionsFast(dec, true);
                            else
                            {
                                args1[0] = true;
                                resetDecisionsMethod.Invoke(dec, args1);
                                args1[0] = null;
                            }
                        }
                    }

                    if (clearEnemy && enemyControllerProp != null && clearEnemyMethod != null)
                    {
                        var ec = enemyControllerFast != null ? enemyControllerFast(comp) : enemyControllerProp.GetValue(comp, null);
                        if (ec != null)
                        {
                            if (clearEnemyFast != null) clearEnemyFast(ec);
                            else clearEnemyMethod.Invoke(ec, null);
                        }
                    }

                    return wasActive;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Re-links EFT's native BotMover back onto the NavMesh at the Doll's live world position
        /// after SAIN's custom SAINMoverClass yields control (prevents stuck/frozen BotMover state).
        /// </summary>
        public static void ResyncBotMoverFromSain(BotOwner bot)
        {
            if (bot == null) return;
            try
            {
                var mover = bot.Mover;
                var player = bot.GetPlayer;
                if (mover == null || player == null) return;
                Vector3 pos = player.Position;
                float now = Time.time;
                mover.Pause = false;
                bool onNav = NavMesh.SamplePosition(pos, out NavMeshHit navHit, 2.5f, NavMesh.AllAreas) &&
                             Mathf.Abs(navHit.position.y - pos.y) <= 2.0f;
                Vector3 linkPos = onNav ? navHit.position : pos;
                mover.PositionOnWayInner = linkPos;
                mover._prevLinkPos = linkPos;
                mover._lastTimePosChanged = now;
                if (onNav)
                {
                    mover._prevSuccessLinkedFrom = linkPos;
                    mover._lastGoodCastPoint = linkPos;
                    mover._lastGoodCastPointTime = now;
                    mover._prevPosLinkedTime = 0f;
                    mover.SetPlayerToNavMesh(linkPos, Vector3.zero, out _);
                }
            }
            catch { }
        }

        /// <summary>
        /// Guarantees EFT's native BotMover owns movement whenever any GFL2 Echelon layer or command is active.
        /// If SAIN was previously active (or forceResync is requested), cleanly deactivates SAIN's layer state
        /// BEFORE re-linking EFT's BotMover so SAIN's BotMoverManualUpdatePatch &amp; StopSetToNavMeshPatch never block it.
        /// </summary>
        public static void EnsureEchelonMovementAuthority(
            BotOwner bot,
            bool forceResync = false,
            bool resetSainDecisions = false,
            bool clearSainEnemy = false,
            bool dropSainAds = false)
        {
            if (bot == null) return;
            bool releasedFromSain = EchelonSainBridge.ReleaseSainControl(
                bot,
                onlyIfActive: !forceResync,
                resetDecisions: resetSainDecisions,
                clearEnemy: clearSainEnemy,
                dropAds: dropSainAds);
            if (releasedFromSain || forceResync)
                ResyncBotMoverFromSain(bot);
        }

        /// <summary>
        /// Unified command-entry reset invoked whenever the Commander issues ANY tactical order
        /// (Hold-Y command wheel, voice phrase, or sweep-clear auto-return).
        /// Immediately cancels stale SAIN combat decisions/paths and hands movement cleanly to Echelon.
        /// </summary>
        public static void OnOrderIssued(EchelonMemberState member, bool clearDistantEnemy, bool clearAllEnemies)
        {
            if (member == null || !member.IsAlive) return;
            ResetMovementOrderState(member);
            ApplyOrderToBot(member, clearDistantEnemy, clearAllEnemies);
        }

        private static void ResetMovementOrderState(EchelonMemberState member)
        {
            float now = Time.time;
            bool leftSweep = member.Order != EchelonOrder.AreaSweep && member.SweepRoute != null;
            if (member.Order != EchelonOrder.AreaSweep) member.SweepRoute = null;
            member.SweepObserverActive = false;
            ClearTacticalAndCombatOrders(member);
            ClearSniperPriorityZone(member);
            if (leftSweep) ReleaseSweepObserversIfFinished();
            member.MedicRequestedUntil = 0f;
            member.CommandIssuedTime = now;
            EchelonSquadBrain501.Release(member);
            member.Cycle.Cancel();
            // A newly issued order or completed relocation invalidates a
            // pursuit even when two orders share the same Time.time stamp.
            member.PursuitMove.Clear();
            member.PursuedEnemy = null;
            member.PursuedAt = default;
            member.PursuedSeenAt = float.NegativeInfinity;
            member.PursuitTakeoverPending = member.ReturningFromPursuit = false;
            member.PursuitRest = member.NextPursuitReturnAt = member.NextAlternateScan = 0f;
            member.Mind = default;
            member.CueUntil = 0f;
            member.Watch = default;
            member.Watch.Cancelled = true;
            member.CombatMovementFrame = -2;
            member.OrderedDistance = member.Commander == null ? 0f :
                member.Order == EchelonOrder.PushAssault ? Vector3.Distance(member.Commander.Position, member.AssaultObjectivePoint) :
                member.Order == EchelonOrder.MoveToPoint ? Vector3.Distance(member.Commander.Position, member.TacticalWaypoint) :
                member.Order == EchelonOrder.AreaSweep ? Vector3.Distance(member.Commander.Position, member.SweepOrigin) : 0f;
            member.LeashRecallActive = false;
            member.PursuingCommander = false;
            member.FollowingDeparture = false;
            member.FollowJogAt = float.NegativeInfinity;
            member.ClosingFormationGap = false;
            member.WaitingForFollowSlot = false;
            member.AssaultPerimeterRecallActive = false;
            member.NextStealthRelocateRetryTime = 0f;
            if (member.Order != EchelonOrder.PushAssault)
            {
                member.AssaultObjectiveUntil = 0f;
                member.AssaultPointReached = false;
                member.AssaultClearSince = -1f;
            }
            if (member.Order != EchelonOrder.HoldPosition && member.Order != EchelonOrder.MoveToPoint)
                member.WaypointAnchorReached = false;
            if (member.Lock != EchelonLock.SniperOverwatch)
                member.OverwatchSweepAligned = false;
            if (member.Order != EchelonOrder.Follow)
                member.UrgentRegroupUntil = 0f;
            ResetUnstuckTracker(member);
            member.NextMoveCommandTime = 0f;
            member.HasCachedFormationGoal = false;
            member.NextFormationComputeTime = 0f;
        }

        private static void ApplyOrderToBot(EchelonMemberState member, bool clearDistantEnemy, bool clearAllEnemies)
        {
            var bot = member.BotOwner;
            if (bot == null) return;

            bool clearedGoal = clearAllEnemies;
            try
            {
                if (clearAllEnemies)
                {
                    if (bot.Memory != null) bot.Memory.GoalEnemy = null;
                }
                else if (clearDistantEnemy && bot.Memory?.GoalEnemy != null)
                {
                    var ge = bot.Memory.GoalEnemy;
                    if (!ge.IsVisible || ge.Distance > 16f)
                    {
                        bot.Memory.GoalEnemy = null;
                        clearedGoal = true;
                    }
                }
            }
            catch { }

            if (clearedGoal)
            {
                member.NextCloseThreatReview = 0f;
                StopEngagementBurst(member, bot);
            }
            EnsureEchelonMovementAuthority(
                bot,
                forceResync: true,
                resetSainDecisions: true,
                clearSainEnemy: clearedGoal,
                dropSainAds: clearAllEnemies);
            StopCommandMovement(bot);
        }

        // Orders and backpack interactions can start outside the movement tick.
        // Their Stop must pass through the same hook as our own GoToPoint.
        internal static void StopCommandMovement(BotOwner bot)
        {
            var previous = MovementIssuer;
            MovementIssuer = bot;
            try { bot?.Mover?.Stop(); } catch { }
            finally { MovementIssuer = previous; }
        }

        internal static bool HasRecentCombatTarget(EnemyInfo goal, float seconds)
        {
            if (goal?.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(goal.Person))
                return false;
            if (goal.IsVisible) return true;
            float age = Time.time - goal.TimeLastSeen;
            return goal.HaveSeen && age >= 0f && age <= seconds;
        }

        public static bool HasVanguardFollowContact(EchelonMemberState m)
        {
            if (!m.IsWeaponsFreeVanguardFollow(RoleOf(m)) || m.Commander == null || m.IsDowned || m.HasUrgentRescueTask ||
                m.IsBagOpenByCommander || m.LeashRecallActive || Time.time < m.UrgentRegroupUntil) return false;

            // Both BigBrain layers and SAIN's personality getter can poll several times in one frame.
            if (m.FollowContactFrame != Time.frameCount)
            {
                m.FollowContactFrame = Time.frameCount;
                m.FollowContact = HasActiveCloseThreat(m.BotOwner, m.Commander.Position, 20f, 3f, false);
            }
            return m.FollowContact;
        }

        public static bool HasCloseCqbContact(EchelonMemberState member, float visibleRadius, float heardRadius, out EnemyInfo threat)
        {
            threat = null;
            if (member == null || !member.IsAlive || member.IsDowned || member.IsBagOpenByCommander || member.BotOwner == null)
                return false;
            if (ShouldEnforceHoldFireLayer(member))
                return false;

            try
            {
                var bot = member.BotOwner;
                EnemyInfo best = null;
                float bestDist = visibleRadius;
                var infos = bot.EnemiesController?.EnemyInfos;
                if (infos != null && infos.Count > 0)
                {
                    foreach (var kv in infos)
                    {
                        var ei = kv.Value;
                        if (ei == null || !ei.IsVisible || ei.Distance > visibleRadius) continue;
                        // A closer head behind a wall is a contact, not a reason to abandon a clear lane.
                        if (best != null && (ei.CanShoot == best.CanShoot ? ei.Distance > bestDist : !ei.CanShoot)) continue;
                        if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                        best = ei;
                        bestDist = ei.Distance;
                    }
                }

                // This result may cancel a formation order and write GoalEnemy.
                // Request sight only and reject an audio-only reply even if the
                // provider does not implement the radius filter.
                var sainThreat = SainTryFindCloseContact?.Invoke(member, visibleRadius, 0f);
                if (sainThreat != null && sainThreat.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(sainThreat.Person))
                {
                    if (sainThreat.IsVisible && sainThreat.Distance <= visibleRadius &&
                        (best == null || (sainThreat.CanShoot == best.CanShoot ? sainThreat.Distance < bestDist : sainThreat.CanShoot)))
                        best = sainThreat;
                }

                if (best != null)
                {
                    if (bot.Memory != null)
                    {
                        var cur = bot.Memory.GoalEnemy;
                        if (cur == null ||
                            cur.Person?.HealthController?.IsAlive != true ||
                            IsForbiddenNeutralTarget(cur.Person) ||
                            (!cur.IsVisible && best.IsVisible) ||
                            (best.IsVisible && best.CanShoot && !cur.CanShoot) ||
                            (cur.Distance > best.Distance + 3f && (!cur.IsVisible ||
                              (best.IsVisible && (!cur.CanShoot || best.CanShoot)))))
                        {
                            bot.Memory.GoalEnemy = best;
                        }
                    }
                    threat = best;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool HasActiveCloseThreat(BotOwner bot, Vector3 anchorPos, float maxAnchorDist, float maxSeenAge, bool acceptUnderFire = true)
        {
            if (bot?.Memory == null) return false;
            try
            {
                if (acceptUnderFire && bot.Memory.IsUnderFire) return true;
                var ge = bot.Memory.GoalEnemy;
                if (ge != null && ge.Person != null && ge.Person.HealthController != null &&
                    ge.Person.HealthController.IsAlive && !IsForbiddenNeutralTarget(ge.Person))
                {
                    if (ge.IsVisible)
                    {
                        if (ge.Distance <= 32f || Vector3.Distance(ge.CurrPosition, anchorPos) <= maxAnchorDist + 10f)
                            return true;
                    }
                    else if (ge.HaveSeen)
                    {
                        float age = Time.time - ge.TimeLastSeen;
                        var last = ge.EnemyLastPosition;
                        if (age >= 0f && age <= maxSeenAge && last.sqrMagnitude > 0.01f &&
                            (last - anchorPos).sqrMagnitude <= maxAnchorDist * maxAnchorDist)
                            return true;
                    }
                }
                var infos = bot.EnemiesController?.EnemyInfos;
                if (infos != null && infos.Count > 0)
                {
                    foreach (var kv in infos)
                    {
                        var ei = kv.Value;
                        if (ei == null || !ei.IsVisible || ei.Person == null ||
                            ei.Person.HealthController == null || !ei.Person.HealthController.IsAlive)
                            continue;
                        if (IsForbiddenNeutralTarget(ei.Person)) continue;
                        if (ei.Distance <= 28f || Vector3.Distance(ei.CurrPosition, anchorPos) <= maxAnchorDist)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Single source of truth determining whether Echelon's high-priority tactical layer owns
        /// a Doll's movement (shared by both Gfl2.Echelon.BigBrain.dll and non-BigBrain fallback).
        /// </summary>
        public static bool EvaluateEchelonUrgentControl(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive || member.IsDowned || member.Commander == null || member.BotOwner == null)
                return false;

            if (member.IsBagOpenByCommander || member.MedicRequestedUntil > Time.time)
                return true;

            float now = Time.time;
            float distToCmd = Vector3.Distance(member.Player.Position, member.Commander.Position);

            // 1. Explicit Regroup / Order transition lock (immediately breaks on <=10m CQB ambush, or <=5.5m & >=1.8s)
            if (now < member.UrgentRegroupUntil)
            {
                bool immediateCqb = !member.HoldFire && HasCloseCqbContact(member, 10f, 6f, out _);
                bool canEarlyEngage = immediateCqb ||
                                      (member.Order == EchelonOrder.Follow &&
                                       !member.HoldFire &&
                                       (now - member.CommandIssuedTime) >= 1.8f &&
                                       distToCmd <= 5.5f &&
                                       HasActiveCloseThreat(member.BotOwner, member.Commander.Position, 18f, 3.0f));
                if (!canEarlyEngage)
                    return true;
                member.UrgentRegroupUntil = 0f;
            }

            // Update Follow & PushAssault leash/perimeter recall flags BEFORE the Priority-125 CombatOrder
            // check so an active FocusFire/SuppressPoint never masks an out-of-leash recall.
            bool cmdMovingFast = member.Commander.Physical != null && member.Commander.Physical.Sprinting;
            if (!cmdMovingFast)
            {
                Vector3 cv = member.Commander.Velocity;
                cmdMovingFast = (cv.x * cv.x + cv.z * cv.z) > 5.0f; // > ~2.24 m/s sustained jog/sprint
            }
            if (member.Order == EchelonOrder.Follow && cmdMovingFast) member.FollowJogAt = now;

            if (member.Order == EchelonOrder.PushAssault)
            {
                bool hasObjPre = now < member.AssaultObjectiveUntil && member.AssaultObjectivePoint.sqrMagnitude > 0.01f;
                if (hasObjPre)
                {
                    member.LeashRecallActive = false;
                    if (!member.AssaultPointReached && AtAssaultSlot(member)) member.AssaultPointReached = true;
                    if (member.AssaultPointReached)
                    {
                        float distToObjPre = Vector3.Distance(member.Player.Position, member.AssaultObjectivePoint);
                        float commanderLimitPre = Mathf.Max(40f, member.OrderedDistance + 22f);
                        if (distToObjPre > 22.0f || distToCmd > commanderLimitPre)
                            member.AssaultPerimeterRecallActive = true;
                        else if (member.AssaultPerimeterRecallActive && distToObjPre <= 11.0f && distToCmd <= commanderLimitPre - 8f)
                            member.AssaultPerimeterRecallActive = false;
                    }
                    else
                    {
                        float approachLimit = Mathf.Max(40f, member.OrderedDistance + 22f);
                        if (distToCmd > approachLimit) member.AssaultPerimeterRecallActive = true;
                        else if (distToCmd <= approachLimit - 8f) member.AssaultPerimeterRecallActive = false;
                    }
                }
                else
                {
                    // Expired PushAssault falls through to Follow leash: clear stale assault flags cleanly.
                    member.AssaultPerimeterRecallActive = false;
                    member.AssaultPointReached = false;
                    float leashOutExp = cmdMovingFast ? 14.0f : 20.0f;
                    float leashBackExp = cmdMovingFast ? 7.5f : 10.0f;
                    if (distToCmd > leashOutExp) member.LeashRecallActive = true;
                    else if (member.LeashRecallActive && distToCmd <= leashBackExp) member.LeashRecallActive = false;
                }
            }
            else if (member.Order == EchelonOrder.Follow)
            {
                member.AssaultPerimeterRecallActive = false;
                float leashOutPre = cmdMovingFast ? 14.0f : 20.0f;
                float leashBackPre = cmdMovingFast ? 7.5f : 10.0f;
                if (distToCmd > leashOutPre) member.LeashRecallActive = true;
                else if (member.LeashRecallActive && distToCmd <= leashBackPre) member.LeashRecallActive = false;
            }
            else
            {
                member.LeashRecallActive = false;
                member.AssaultPerimeterRecallActive = false;
            }

            // 2. Explicit Priority-125 Combat Orders (Crosshair Focus-Fire / Point Suppression):
            // Yield UrgentLayer (165) when this Doll has an executable FocusFire/SuppressPoint order and is NOT
            // recalled by Regroup/Leash/BagOpen/MedicRequest, so Layer 125 is never shadowed by Hold/Move/Follow.
            // For mobile FocusFire that temporarily loses LOS, also yield 165 to SAIN (40..99) within leash so
            // SAIN peeks/flanks instead of oscillating 165<->125!
            if (!member.LeashRecallActive && !member.AssaultPerimeterRecallActive && HasActiveCombatOrder(member))
            {
                if (ShouldRunCombatOrderLayer(member))
                    return false;
                if (member.CombatOrder == EchelonCombatOrderType.FocusFire &&
                    member.Order != EchelonOrder.HoldPosition &&
                    member.Order != EchelonOrder.MoveToPoint)
                {
                    return false;
                }
            }

            // 3. HoldPosition: 100% Echelon authority at all times — Dolls NEVER abandon their post to SAIN!
            // Stationary/angle-watching combat is handled directly inside TickCompanionMovement.
            if (member.Order == EchelonOrder.HoldPosition)
                return true;

            // 3. MoveToPoint (including SniperOverwatch & GuardSniper):
            // Hybrid Sniper Overwatch (D1): normally locked tightly by Layer 165 with zero drift;
            // only yields briefly to SAIN self-preservation while actively under fire / reloading / healing
            // within 4.5m of the overwatch post (with CanShiftCoverPosition=false), then immediately snaps back!
            if (member.Order == EchelonOrder.MoveToPoint)
            {
                if (member.Lock == EchelonLock.SniperOverwatch &&
                    member.WaypointAnchorReached &&
                    !member.HoldFire &&
                    (member.Player.Position - member.TacticalWaypoint).sqrMagnitude <= 4.5f * 4.5f)
                {
                    bool selfPreserve =
                        member.BotOwner.Memory?.IsUnderFire == true ||
                        member.BotOwner.WeaponManager?.Reload?.Reloading == true ||
                        member.BotOwner.Medecine?.Using == true;
                    if (selfPreserve)
                        return false;
                }
                return true;
            }

            if (member.Order == EchelonOrder.AreaSweep) return false;

            // 4. PushAssault: Reliably advance to AssaultObjectivePoint, then allow SAIN room-clearing
            // Retain the 22m objective perimeter, including at distant designated points.
            if (member.Order == EchelonOrder.PushAssault)
            {
                bool hasObj = now < member.AssaultObjectiveUntil && member.AssaultObjectivePoint.sqrMagnitude > 0.01f;
                if (hasObj)
                {
                    if (member.AssaultPerimeterRecallActive)
                        return true;

                    // Yield Layer 165 to Priority-112 Pure-Blade Melee Tactics when a melee Doll has an active charge target.
                    if (ShouldRunMeleeTacticsHook != null && ShouldRunMeleeTacticsHook(member))
                        return false;

                    if (!member.AssaultPointReached)
                    {
                        var ge = member.BotOwner.Memory?.GoalEnemy;
                        bool pointBlankContact = (ge != null && ge.IsVisible && ge.Distance <= 11f) ||
                                                 HasCloseCqbContact(member, 11f, 6f, out _);
                        if (!pointBlankContact)
                            return true;
                    }
                    else
                    {
                        if (!HasActiveCloseThreat(member.BotOwner, member.AssaultObjectivePoint, 26f, 6.0f))
                            return true;
                    }
                    return false;
                }
            }

            // 5. Follow: Dynamic tactical combat bubble with hysteresis!
            // Tightens to 14m when Commander is sprinting/repositioning; 20m during firefights;
            // prevents SAIN from chasing distant/unseen map-wide enemies away from the Commander!
            if (member.LeashRecallActive)
                return true;

            // Yield to Priority-112 Melee Tactics for close-protection intercepts within leash.
            if (ShouldRunMeleeTacticsHook != null && ShouldRunMeleeTacticsHook(member))
                return false;

            if (PrioritizeCommanderFire(member)) return true;
            // Vanguard Weapons-Free follow yields to SAIN on local contact within follow leash.
            if (HasVanguardFollowContact(member)) return false;

            // Non-Vanguard follow discipline (D4 / Conflict 6):
            // Never chase or open fire freely at long range; ONLY yield brief defensive cover/return-fire
            // when personally under fire, Commander was just hit, or a hostile is in close contact (<=24m)
            // with 2.5s hysteresis so a target ducking behind a corner for 0.1s doesn't yank Dolls into the open!
            if (ShouldEnforceHoldFireLayer(member)) return true;
            var mem = member.BotOwner.Memory;
            if (mem == null) return true;
            if (mem.IsUnderFire) return false;

            // Universal close CQB release for ALL roles (scans EnemyInfos + SAIN and syncs GoalEnemy)
            if (HasCloseCqbContact(member, cmdMovingFast ? 15f : 18f, 8f, out _)) return false;

            var goalEnemy = mem.GoalEnemy;
            float contactRadius = cmdMovingFast ? 18f : 24f;
            // At jogging pace tiny velocity changes used to let a hidden contact
            // between 18 and 24m repeatedly seize and drop formation movement.
            // Only delay widening the memory radius. A visible threat, incoming
            // fire, a close contact and a player order retain immediate priority.
            if (member.Order == EchelonOrder.Follow && goalEnemy?.IsVisible == false &&
                now >= member.FollowJogAt && now - member.FollowJogAt < .65f)
                contactRadius = 18f;
            bool closeContactWithHysteresis = HasRecentCombatTarget(goalEnemy, 2.5f) &&
                (goalEnemy.IsVisible ? goalEnemy.Distance <= contactRadius :
                    goalEnemy.EnemyLastPosition.sqrMagnitude > 0.01f &&
                    (goalEnemy.EnemyLastPosition - member.Player.Position).sqrMagnitude <= contactRadius * contactRadius);
            if (closeContactWithHysteresis) return false;

            if ((now - CommanderLastHitTime) <= 3.0f &&
                HasActiveCloseThreat(member.BotOwner, member.Commander.Position, 28f, 3.0f))
                return false;

            return true;
        }

        private enum EchelonEngageState
        {
            None = 0,
            WatchingThreat = 1,
            Shooting = 2,
            Aiming = 3,
            TriggerAccepted = 4
        }

        private static bool OwnsAimPosture(EchelonEngageState state) =>
            state == EchelonEngageState.Aiming || state == EchelonEngageState.TriggerAccepted ||
            state == EchelonEngageState.Shooting;

        public static float OverwatchDistance(int tier) => EchelonOrders.SniperRange(tier, true);

        public static float SniperRange(EchelonMemberState member) =>
            EchelonOrders.SniperRange(RoleTier?.Invoke(member) ?? 1, IsOverwatchActive(member));

        private static EnemyInfo FindBestVisibleThreat(BotOwner bot, float maxDist)
        {
            if (bot == null) return null;
            try
            {
                TryGetMemberByBot(bot, out var member);
                bool hasSniperPriority = member != null && member.HasSniperPriorityZone && member.SniperPriorityZoneRadius > 1f;
                bool prioritizeSweepZone = !hasSniperPriority &&
                                           ActiveSweepMode != EchelonSweepMode.None &&
                                           IsOverwatchActive(member);

                // 1. Self-defense override when Sniper Priority Zone is active: immediate <=12m CQB threat always takes top priority
                if (hasSniperPriority)
                {
                    EnemyInfo cqbSelf = null;
                    float cqbDist = 12.5f;
                    var infosCqb = bot.EnemiesController?.EnemyInfos;
                    if (infosCqb != null)
                    {
                        foreach (var kv in infosCqb)
                        {
                            var ei = kv.Value;
                            if (ei == null || !ei.IsVisible || ei.Distance > cqbDist) continue;
                            if (!ei.CanShoot) continue;
                            if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                            cqbSelf = ei;
                            cqbDist = ei.Distance;
                        }
                    }
                    if (cqbSelf == null && SainTryFindVisibleInZone != null)
                    {
                        var sainCqbSelf = SainTryFindVisibleInZone.Invoke(member, bot.Position, 0f, cqbDist);
                        if (sainCqbSelf != null && sainCqbSelf.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(sainCqbSelf.Person))
                            cqbSelf = sainCqbSelf;
                    }
                    if (cqbSelf != null) return cqbSelf;

                    // 2. Priority Attack Zone scan: check BOTH EFT EnemyInfos and SAIN visible enemies inside the marked zone!
                    EnemyInfo bestInZone = null;
                    float bestZoneDist = maxDist;
                    if (infosCqb != null)
                    {
                        foreach (var kv in infosCqb)
                        {
                            var ei = kv.Value;
                            if (ei == null || !ei.IsVisible || ei.Distance > bestZoneDist || !ei.CanShoot) continue;
                            if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                            if (IsPointInsideSniperPriorityZone(member, ei.CurrPosition))
                            {
                                bestInZone = ei;
                                bestZoneDist = ei.Distance;
                            }
                        }
                    }
                    if (bestInZone == null && SainTryFindVisibleInZone != null)
                    {
                        var sainZone = SainTryFindVisibleInZone.Invoke(member, member.SniperPriorityZonePoint, member.SniperPriorityZoneRadius, maxDist);
                        if (sainZone != null && sainZone.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(sainZone.Person))
                            bestInZone = sainZone;
                    }
                    if (bestInZone != null) return bestInZone;

                    // 3. No visible enemy inside the Priority Zone: stay silently aimed at the zone unless personally under fire!
                    if (bot.Memory?.IsUnderFire != true)
                        return null;
                }

                var ge = bot.Memory?.GoalEnemy;
                // Keep an uninterrupted ordinary aim if only the native memory slot changed.
                // Re-read the live contact. Never reattach a removed enemy or override an order.
                var previous = member?.TrackingEnemy;
                if (previous != null && !Gfl2Ref.Same(ge, previous) && member.HasAimPoint &&
                    unchecked((uint)(Time.frameCount - member.AimPostureFrame)) <= 1u &&
                    !prioritizeSweepZone && !hasSniperPriority && member.CombatOrder == EchelonCombatOrderType.None &&
                    member.CommanderResponseId == 0 && previous.Person != null &&
                    bot.EnemiesController?.EnemyInfos != null &&
                    bot.EnemiesController.EnemyInfos.TryGetValue(previous.Person, out var contact) &&
                    Gfl2Ref.Same(contact, previous) && previous.IsVisible && previous.CanShoot &&
                    previous.Distance <= maxDist && previous.Person.HealthController?.IsAlive == true &&
                    !IsForbiddenNeutralTarget(previous.Person) &&
                    !(ge != null && ge.IsVisible && ge.CanShoot && ge.Distance <= 12f &&
                      ge.Distance + 3f < previous.Distance))
                    ge = previous;
                bool geValid = ge != null && ge.IsVisible && ge.Distance <= maxDist &&
                               (member == null || !Gfl2Ref.Same(member.RetiredContact, ge) ||
                                   RegisteredContact(member, ge)) &&
                               ge.Person != null && ge.Person.HealthController != null && ge.Person.HealthController.IsAlive &&
                               !IsForbiddenNeutralTarget(ge.Person);
                if (geValid && (!prioritizeSweepZone || IsPointInsideActiveSweepZone(ge.CurrPosition)))
                {
                    if (member == null || (member.CombatOrder != EchelonCombatOrderType.None && Time.time < member.CombatOrderUntil))
                        return ge;
                    if (ge.CanShoot)
                    {
                        // Periodically challenge a clear lock only for a materially closer CQB contact.
                        // Keep the current enemy as fallback, including when it is outside this smaller scan.
                        if (prioritizeSweepZone || ge.Distance <= 3f || Time.time < member.NextCloseThreatReview)
                            return ge;
                        maxDist = Mathf.Min(12f, ge.Distance - 3f);
                    }
                    else if (member.CqbSightStartTime < 0f && Time.time < member.NextCloseThreatReview)
                    {
                        // A newly obstructed shot gets one immediate search. A watched contact can wait.
                        return ge;
                    }
                    member.NextCloseThreatReview = Time.time + 0.2f;
                }

                var infos = bot.EnemiesController?.EnemyInfos;
                if (infos == null || infos.Count == 0) return geValid ? ge : null;

                EnemyInfo watchOnly = geValid && !ge.CanShoot ? ge : null;
                if (watchOnly != null) geValid = false;
                // The loop already rejects distances above maxDist. Include the exact boundary for new locks.
                const float emptyDistance = float.PositiveInfinity;
                EnemyInfo bestInSweep = null;
                float bestSweepDist = emptyDistance;
                EnemyInfo bestAny = geValid ? ge : null;
                float bestAnyDist = geValid ? ge.Distance : emptyDistance;

                foreach (var kv in infos)
                {
                    var ei = kv.Value;
                    if (ei == null || !ei.IsVisible || ei.Distance > maxDist
                        )
                        continue;
                    if (ei.Person == null || ei.Person.HealthController == null || !ei.Person.HealthController.IsAlive)
                        continue;
                    if (IsForbiddenNeutralTarget(ei.Person))
                        continue;
                    if (!ei.CanShoot)
                    {
                        if (watchOnly == null || ei.Distance < watchOnly.Distance) watchOnly = ei;
                        continue;
                    }
                    if (prioritizeSweepZone && IsPointInsideActiveSweepZone(ei.CurrPosition) && ei.Distance < bestSweepDist)
                    {
                        bestInSweep = ei;
                        bestSweepDist = ei.Distance;
                    }
                    if (ei.Distance < bestAnyDist)
                    {
                        bestAny = ei;
                        bestAnyDist = ei.Distance;
                    }
                }
                EnemyInfo bestFound = bestInSweep ?? bestAny;
                if (bestFound == null && SainTryFindVisibleInZone != null && IsOverwatchActive(member))
                {
                    if (prioritizeSweepZone)
                        bestFound = SainTryFindVisibleInZone.Invoke(member, ActiveSweepCenter, ActiveSweepRadius, maxDist);
                    if (bestFound == null)
                        bestFound = SainTryFindVisibleInZone.Invoke(member, bot.Position, 0f, maxDist);
                }
                if (bestFound == null) return watchOnly;
                return bestFound;
            }
            catch
            {
                return null;
            }
        }

        public static bool IsOverwatchActive(EchelonMemberState m) =>
            m != null && m.IsAlive && !m.IsDowned && m.Lock == EchelonLock.SniperOverwatch && m.WaypointAnchorReached;

        public static bool IsMeleeCharging(EchelonMemberState m) =>
            m != null && m.IsAlive && !m.IsDowned && !m.HoldFire && RoleOf(m) == EchelonRole.Melee &&
            Time.time < m.MeleeChargeUntil;

        private static readonly float[] OverwatchHeadChances = { 0.20f, 0.32f, 0.45f, 0.60f, 0.80f, 1.00f };
        private static readonly float[] FollowHeadChances = { 0.00f, 0.00f, 0.00f, 0.05f, 0.10f, 0.15f };
        private static readonly float[] VanguardHeadChances = { 0.00f, 0.05f, 0.10f, 0.16f, 0.22f, 0.28f };

        public static float RoleHeadshotChance(EchelonRole role, int tier, bool deployedOverwatch)
        {
            if (tier <= 0) return 0f;
            int idx = Mathf.Clamp(tier, 1, 6) - 1;
            if (role == EchelonRole.Sniper)
                return deployedOverwatch ? OverwatchHeadChances[idx] : FollowHeadChances[idx];
            if (role == EchelonRole.Vanguard)
                return VanguardHeadChances[idx];
            return 0f;
        }

        internal static bool TryVisibleHead(EnemyInfo target, out Vector3 point)
        {
            point = default;
            if (target == null || !target.IsVisible)
                return false;
            var parts = target._allParts;
            if (parts == null || !parts.TryGetValue(BodyPartType.head, out var head) || head == null)
                return false;
            var vision = target._allPartsVision;
            if (vision == null || !vision.TryGetValue(BodyPartType.head, out var seen) || seen == null || !seen.Visible || !seen.CanShoot)
                return false;
            point = head.Position;
            return point.sqrMagnitude > 0.01f;
        }

        private static Vector3 ResolveAimPointWithHeadPriority(EchelonMemberState member, EnemyInfo target)
        {
            try
            {
                var role = RoleOf(member);
                int tier = RoleTier?.Invoke(member) ?? 1;
                bool deployed = member.Lock == EchelonLock.SniperOverwatch && member.WaypointAnchorReached;
                float headChance = EchelonSkillEffects.IsVanguardBurst(member.BotOwner)
                    ? 0.65f : RoleHeadshotChance(role, tier, deployed);
                if (headChance > 0.001f)
                {
                    float now = Time.time;
                    string enemyPid = target.Person?.ProfileId ?? "";
                    if (!string.Equals(member.LastHeadRollEnemyId, enemyPid, StringComparison.Ordinal) ||
                        (now - member.LastHeadRollAt) >= 1.2f)
                    {
                        member.LastHeadRollEnemyId = enemyPid;
                        member.LastHeadRollAt = now;
                        member.LastHeadRollWantHead = headChance >= 0.999f || UnityEngine.Random.value <= headChance;
                    }
                    if ((headChance >= 0.999f || member.LastHeadRollWantHead) &&
                        TryVisibleHead(target, out var headPoint)) return headPoint;
                }
            }
            catch { }

            // Prefer a stable, currently exposed torso over reselecting a random limb each tick.
            if (target.IsVisible && target.CanShoot && target._allPartsVision != null &&
                target._allPartsVision.TryGetValue(BodyPartType.body, out var view) && view != null &&
                view.Visible && view.CanShoot && target._allParts != null &&
                target._allParts.TryGetValue(BodyPartType.body, out var body) && body != null)
            {
                Vector3 center = body.Position;
                if (center.sqrMagnitude > 0.01f && center.sqrMagnitude < float.MaxValue) return center;
            }
            // Fall back to EFT's selected part when the torso is not exposed.
            Vector3 vis = target.GetVisiblePartToShoot();
            if (vis.sqrMagnitude > 0.01f) return vis;
            Vector3 fallback = target.GetPartToShoot();
            return fallback.sqrMagnitude > 0.01f ? fallback : (target.CurrPosition + Vector3.up * 1.25f);
        }

        /// <summary>
        /// Allows Dolls under Echelon control (HoldPosition, MoveToPoint, SniperOverwatch, tight Follow leash, Assault transit)
        /// to accurately acquire, aim, watch angles, reload, and fire on visible threats without ever yielding
        /// leg control to SAIN's roaming/flanking layers.
        /// </summary>
        private static EchelonEngageState TickEchelonCombatEngagement(EchelonMemberState member, bool isMoving)
        {
            if (member == null) return EchelonEngageState.None;
            var plan = new CombatDecision501(member);
            var state = EvaluateEngagement(member, isMoving, ref plan);
            var result = plan.Commit(member);
            if (plan.ListenerTurn)
            {
                if (result == LookResult501.Applied) EchelonContactStats.Note(member, "heardLook");
                else return EchelonEngageState.None;
            }
            if (plan.Look == LookSource501.CloseSound && result != LookResult501.Applied)
                return EchelonEngageState.None;
            return state;
        }

        private static EchelonEngageState EvaluateEngagement(EchelonMemberState member, bool isMoving,
            ref CombatDecision501 plan)
        {
            var bot = member?.BotOwner;
            if (bot == null) return EchelonEngageState.None;

            if (ShouldEnforceHoldFireLayer(member))
            {
                member.Watch.Cancelled = true;
                StopEngagementBurst(member, bot);
                return EchelonEngageState.None;
            }

            try
            {
                var role = RoleOf(member);
                bool deployedOverwatch = member.Lock == EchelonLock.SniperOverwatch && member.WaypointAnchorReached;
                float maxDist = isMoving ? 34f : 78f;
                if (deployedOverwatch)
                {
                    maxDist = OverwatchDistance(RoleTier?.Invoke(member) ?? 1);
                }
                else if (member.Order == EchelonOrder.Follow)
                {
                    // Search and engage across the same radius even before the first incoming round.
                    maxDist = role == EchelonRole.Vanguard ? Mathf.Max(maxDist, 65f) : 45f;
                    if (role == EchelonRole.Sniper) maxDist = Mathf.Min(maxDist, SniperRange(member));
                }
                else if (role == EchelonRole.Sniper)
                {
                    maxDist = Mathf.Min(maxDist, 100f);
                }
                if (member.HasSniperPriorityZone && !isMoving) maxDist = SniperRange(member);
                // A direct hit is a separate event. Keep normal acquisition ranges unchanged.
                var responseTarget = CommanderTrackTarget(member);
                bool reacting = responseTarget != null || (Time.time < commanderTurnUntil && PrioritizeCommanderFire(member));
                // Limit only the search for an immediate challenger to a shootable attacker.
                // A sound report / obstructed weapon must never blind an otherwise free escort.
                bool attackerLane = HasDirectLane(member, responseTarget);
                if (attackerLane) maxDist = 10f;
                if (responseTarget != null)
                    EchelonResponseMetrics.Mark(member, "visible");
                else if (reacting)
                {
                    var contacts = bot.EnemiesController?.EnemyInfos;
                    EchelonResponseMetrics.Mark(member, contacts?.ContainsKey(commanderAttacker) == true ? "no_sight" : "no_contact");
                }
                // Only defer the general close-contact scan, never the shooter's per-frame visibility checks.
                bool steadyLock = attackerLane && member.LastResponseScanId == commanderResponseId &&
                    Time.time < member.NextResponseScanAt && Gfl2Ref.Same(bot.Memory?.GoalEnemy, responseTarget);
                var target = steadyLock ? responseTarget : FindBestVisibleThreat(bot, maxDist);
                // Do not find a distant source with the sensor and then reject
                // that same verified contact under the ordinary sweep radius.
                if (target == null && !reacting && member.Order == EchelonOrder.Follow &&
                    member.CombatOrder == EchelonCombatOrderType.None && !member.ReturnFire &&
                    !member.HasUrgentRescueTask && member.Lock == EchelonLock.None &&
                    Time.time < member.Mind.InspectedUntil && member.Mind.Inspected is EnemyInfo inspected &&
                    inspected.IsVisible && inspected.Distance <= (role == EchelonRole.Sniper ? SniperRange(member) : 100f) &&
                    inspected.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(inspected.Person) &&
                    !IsPlayerDowned(inspected.Person) && RegisteredContact(member, inspected) &&
                    bot.BotsGroup?.IsAlly(inspected.Person) == false && bot.BotsGroup.IsEnemy(inspected.Person))
                {
                    maxDist = Mathf.Max(maxDist, inspected.Distance);
                    target = inspected;
                }
                // A bridge can return an older observation. Never let it override EFT's current sight or allegiance.
                if (target != null && SainTryFindVisibleInZone != null &&
                    !steadyLock &&
                    (!target.IsVisible || target.Distance > maxDist || target.Person?.HealthController?.IsAlive != true ||
                     IsForbiddenNeutralTarget(target.Person)))
                    target = null;
                EnemyInfo closeHeard = null;
                if (target == null)
                {
                    float sainVisCap = member.HasSniperPriorityZone ? 12.5f : Mathf.Min(maxDist, isMoving ? 16f : 22f);
                    var sainCqb = SainTryFindCloseContact?.Invoke(member, sainVisCap, 8f);
                    if (sainCqb != null && sainCqb.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(sainCqb.Person))
                    {
                        if (sainCqb.IsVisible && sainCqb.Distance <= sainVisCap)
                            target = sainCqb;
                        else if (sainCqb.Distance <= 8.5f)
                            closeHeard = sainCqb;
                    }
                }

                // During ordinary follow only, finish an effective burst rather
                // than oscillating between nearly equivalent distant targets.
                // A fresh attacker, close threat, mark or lost lane always wins.
                var recent = member.TrackingEnemy;
                if (!reacting && member.Order == EchelonOrder.Follow && member.Lock == EchelonLock.None &&
                    member.CombatOrder == EchelonCombatOrderType.None && ActiveSweepMode == EchelonSweepMode.None &&
                    !member.HasSniperPriorityZone && member.Feedback.RecentEffectiveHit(Time.time) &&
                    !member.Feedback.RepeatedRefusal(Time.time) && target?.IsVisible == true && target.Distance > 10f &&
                    recent?.IsVisible == true && !Gfl2Ref.Same(target, recent) && recent.Distance <= maxDist &&
                    recent.Distance <= target.Distance * 1.25f && member.Feedback.BelongsTo(recent.Person) &&
                    RegisteredContact(member, recent) && HasDirectLane(member, recent))
                {
                    target = recent;
                    EchelonContactStats.Note(member, "keepEffective");
                }
                // Native CanShoot can be stale in either direction. When the current gun is
                // occluded, prefer another confirmed lane over watching the same obstruction.
                if (!attackerLane && target != null && !member.HasSniperPriorityZone &&
                    member.CombatOrder == EchelonCombatOrderType.None && ActiveSweepMode == EchelonSweepMode.None &&
                    Time.time >= member.NextAlternateScan && !HasDirectLane(member, target))
                {
                    member.NextAlternateScan = Time.time + 0.12f;
                    var open = FindDirectAlternative(member, maxDist);
                    if (open != null)
                    {
                        target = open;
                        EchelonContactStats.Note(member, "swapLane");
                    }
                }
                // Do not turn away from an immediate, shootable threat at arm's length.
                if (responseTarget != null && !(target != null && (target.Distance <= 10f || !attackerLane) &&
                    HasDirectLane(member, target)))
                    target = responseTarget;
                bool answering = responseTarget != null && Gfl2Ref.Same(target, responseTarget);
                if (answering && !steadyLock && Gfl2Ref.Same(bot.Memory?.GoalEnemy, responseTarget))
                {
                    member.LastResponseScanId = commanderResponseId;
                    member.NextResponseScanAt = Time.time + 0.12f;
                }
                else if (reacting && !answering)
                    member.NextResponseScanAt = 0f;
                if (reacting && target != null && !answering)
                    EchelonResponseMetrics.Mark(member, "close");
                if (target != null)
                    return EvaluateTarget(member, target, reacting, answering, ref plan);

                if (member.TrackingEnemy != null || bot.ShootData?.Shooting == true)
                    StopEngagementBurst(member, bot);
                // A SAIN bearing is still only a sound. Keep the visible SAIN
                // contact path above, but never let an unseen one brake a runner.
                if (closeHeard != null && (isMoving || Time.time < member.CueUntil ||
                    ShouldWatchCommanderBearing(member) || !FreeToListen501(member)))
                {
                    // Consume the poll without offering a look. Otherwise the old
                    // LastHeardPlace can appear new immediately after an impact.
                    var muted = closeHeard.EnemyLastPosition + Vector3.up * 1.25f;
                    ReceiveClue501(member, LookSource501.CloseSound, ref muted, closeHeard);
                    closeHeard = null;
                }
                if (isMoving || closeHeard != null || Time.time < member.CueUntil || Time.time < commanderTurnUntil)
                    member.Watch.Cancelled = true;

                if (!isMoving && closeHeard == null && Time.time >= member.CueUntil &&
                    !ShouldWatchCommanderBearing(member) && TryNativeSound501(member, out _, out var soundPoint))
                {
                    plan.OfferBearing(soundPoint, true);
                    if (plan.ListenerTurn)
                    {
                        member.Watch.Cancelled = true;
                        return EchelonEngageState.WatchingThreat;
                    }
                }
                // Only a free seat may take the optional close bearing.
                if (closeHeard != null)
                {
                    Vector3 heardPos = closeHeard.EnemyLastPosition;
                    if (heardPos.sqrMagnitude > 0.01f)
                    {
                        plan.Offer(LookSource501.CloseSound, heardPos + Vector3.up * 1.25f, closeHeard);
                        if (plan.Look != LookSource501.None) return EchelonEngageState.WatchingThreat;
                    }
                }

                if (ShouldWatchCommanderBearing(member))
                {
                    // Use the reported origin only. A new bearing never gives sight or a firing lane.
                    plan.Offer(LookSource501.Impact, commanderFireOrigin + Vector3.up * 1.25f);
                    if (plan.Look != LookSource501.None) return EchelonEngageState.WatchingThreat;
                }
                if (Time.time < member.CueUntil)
                {
                    plan.Offer(LookSource501.Cue, member.ContactCue);
                    if (plan.Look != LookSource501.None) return EchelonEngageState.WatchingThreat;
                }
                // When holding ground (not moving), watch the last-known threat angle for 8 seconds
                if (OrdinaryCornerWatch(member, role))
                {
                    if (!isMoving && TryWatchLastContact(member, bot, role, out var watchPoint))
                    {
                        plan.Offer(LookSource501.Memory, watchPoint);
                        return EchelonEngageState.WatchingThreat;
                    }
                    return EchelonEngageState.None;
                }
                member.Watch.Cancelled = true;
                if (!isMoving && bot.Memory?.GoalEnemy != null)
                {
                    var ge = bot.Memory.GoalEnemy;
                    if (ge.Person != null && ge.Person.HealthController != null && ge.Person.HealthController.IsAlive &&
                        !IsForbiddenNeutralTarget(ge.Person) &&
                        ge.HaveSeen && (Time.time - ge.TimeLastSeen) <= 8.0f && ge.Distance <= 58f &&
                        (!member.HasSniperPriorityZone || ge.Distance <= 14f || IsPointInsideSniperPriorityZone(member, ge.EnemyLastPosition)))
                    {
                        Vector3 watchPos = ge.EnemyLastPosition;
                        if (watchPos.sqrMagnitude > 0.01f)
                        {
                            plan.Offer(LookSource501.Memory, watchPos + Vector3.up * 1.25f);
                            return EchelonEngageState.WatchingThreat;
                        }
                    }
                }
            }
            catch
            {
                StopEngagementBurst(member, bot);
            }

            return EchelonEngageState.None;
        }

        // Exclude coarse movement hulls spanning windows. Include intact transparent
        // collision surfaces: a visual contact alone cannot authorize a shot through one.
        private static bool ClearFiringRay(Vector3 origin, Vector3 point) =>
            point.sqrMagnitude > 0.0001f && point.sqrMagnitude < float.MaxValue &&
            (point - origin).sqrMagnitude < float.MaxValue &&
            !Physics.Linecast(origin, point, EchelonTacticalSight.SightMask | (1 << 30), QueryTriggerInteraction.Ignore);

        private static Vector3 FireOrigin(BotOwner bot)
        {
            var port = bot.Fireport;
            if (port != null && (port.AccumulatePositionAndRotation ||
                (port.UseImitation ? port._positionImitator != null : port.Original != null)))
            {
                Vector3 muzzle = port.position;
                if (muzzle.sqrMagnitude > 0.0001f && (muzzle - bot.Position).sqrMagnitude < 9f) return muzzle;
            }
            return bot.GetPlayer?.PlayerBones?.WeaponRoot != null
                ? bot.GetPlayer.PlayerBones.WeaponRoot.position : bot.Position + Vector3.up * 1.35f;
        }

        private static bool HasDirectLane(EchelonMemberState member, EnemyInfo target) =>
            TryDirectPoint(member, target, out var point) && !RecheckTeamLane501(member, target, point);

        // Share the actual point between order arbitration and aiming. Two slots
        // cover a mark and a damage source without repeated queries in one frame.
        private static bool TryDirectPoint(EchelonMemberState member, EnemyInfo target, out Vector3 point)
        {
            point = default;
            if (member?.BotOwner == null || target == null || !target.IsVisible) return false;
            bool nativeLane = target.CanShoot;
            if (target.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(target.Person) ||
                IsPlayerDowned(target.Person) || member.BotOwner.BotsGroup?.IsAlly(target.Person) == true) return false;
            if (LostMarkedHostility(member, target)) return false;
            int frame = Time.frameCount;
            if (member.PrimaryLane.Frame == frame && Gfl2Ref.Same(member.PrimaryLane.Target, target))
            {
                point = member.PrimaryLane.Point;
                if (member.PrimaryLane.Native == nativeLane)
                    return member.PrimaryLane.Clear && (nativeLane || member.BotOwner.BotsGroup?.IsEnemy(target.Person) == true);
                if (!nativeLane) return false;
            }
            if (member.AlternateLane.Frame == frame && Gfl2Ref.Same(member.AlternateLane.Target, target))
            {
                point = member.AlternateLane.Point;
                if (member.AlternateLane.Native == nativeLane)
                    return member.AlternateLane.Clear && (nativeLane || member.BotOwner.BotsGroup?.IsEnemy(target.Person) == true);
                if (!nativeLane) return false;
            }

            Vector3 from = FireOrigin(member.BotOwner);
            if (!nativeLane)
            {
                // The combined flag can lag behind a part just exposed at a
                // doorway. Require a current native test and TWO clear rays.
                // Never infer a lane from the target's root or last position.
                bool open = false;
                BodyPartType part = BodyPartType.body;
                if (!Gfl2Ref.Same(member.LastClosedLane, target) || Time.time >= member.NextPartCheck)
                {
                    member.LastClosedLane = target;
                    member.NextPartCheck = Time.time + .06f;
                    open = VerifyExposedPart(member, target, part, from, true, out point);
                    if (!open)
                    {
                        part = BodyPartType.head;
                        open = VerifyExposedPart(member, target, part, from, true, out point);
                    }
                    if (open) member.NextPartCheck = Time.time;
                    EchelonContactStats.Note(member, open ? "partLane" : "partBlocked");
                }
                if (!open) EchelonContactStats.Note(member, "nativeClosed");
                else if (TeamLaneBlocked501(member, from, point))
                {
                    open = false;
                    EchelonContactStats.Note(member, "ally");
                }
                member.AlternateLane = member.PrimaryLane;
                member.PrimaryLane = new EchelonMemberState.LaneSample
                    { Frame = frame, Target = target, Point = point, Clear = open, Part = part };
                return open;
            }
            Vector3 anchor = target.CurrPosition;
            point = ResolveAimPointWithHeadPriority(member, target);
            bool clear = AtContact(point, anchor) && ClearFiringRay(from, point);
            if (!clear)
            {
                // Native visibility can be for an exposed edge of a part whose center is covered.
                // GetVisiblePartToShoot incorporates EFT's cached local ray offset.
                Vector3 exposed = target.GetVisiblePartToShoot();
                if (AtContact(exposed, anchor) && ClearFiringRay(from, exposed))
                {
                    point = exposed;
                    clear = true;
                }
                else if (target._allPartsVision != null && target._allPartsVision.TryGetValue(BodyPartType.body, out var seen) &&
                    seen != null && seen.Visible && seen.CanShoot && target._allParts != null &&
                    target._allParts.TryGetValue(BodyPartType.body, out var chest) && chest != null &&
                    AtContact(chest.Position, anchor) && ClearFiringRay(from, chest.Position))
                {
                    point = chest.Position;
                    clear = true;
                }
                else if (TryVisibleHead(target, out var head) && AtContact(head, anchor) && ClearFiringRay(from, head))
                {
                    point = head;
                    clear = true;
                }
                EchelonContactStats.Note(member, clear ? "openPart" : !AtContact(point, anchor) ? "staleContact" : "solid");
            }
            if (clear && TeamLaneBlocked501(member, from, point))
            {
                clear = false;
                EchelonContactStats.Note(member, "ally");
            }
            member.AlternateLane = member.PrimaryLane;
            member.PrimaryLane = new EchelonMemberState.LaneSample { Frame = frame, Target = target, Point = point, Clear = clear, Native = true };
            return clear;
        }

        private static bool VerifyExposedPart(EchelonMemberState m, EnemyInfo t, BodyPartType key,
            Vector3 muzzle, bool refresh, out Vector3 point)
        {
            point = default;
            var bot = m.BotOwner;
            if (bot.LookSensor == null || bot.BotsGroup?.IsEnemy(t.Person) != true ||
                t._allPartsVision == null || !t._allPartsVision.TryGetValue(key, out var view) ||
                view == null || !view.Visible || t._allParts == null ||
                !t._allParts.TryGetValue(key, out var part) || part == null) return false;
            var eye = bot.LookSensor.HeadPoint;
            point = part.Position;
            if (!ValidBearing(eye) || !((eye - bot.Position).sqrMagnitude <= 9f) ||
                !AtContact(point, t.CurrPosition)) return false;
            if (refresh) view.CheckCanShoot(bot, part, true);
            return t.IsVisible && view.Visible && view.CanShoot &&
                ClearFiringRay(eye, point) && ClearFiringRay(muzzle, point);
        }

        private static bool StillExposed(EchelonMemberState m, EnemyInfo target, Vector3 aim)
        {
            var sample = m.PrimaryLane;
            if (!Gfl2Ref.Same(sample.Target, target)) sample = m.AlternateLane;
            return sample.Frame == Time.frameCount && !sample.Native && sample.Clear &&
                Gfl2Ref.Same(sample.Target, target) && (sample.Point - aim).sqrMagnitude < .0001f &&
                VerifyExposedPart(m, target, sample.Part, FireOrigin(m.BotOwner), false, out var point) &&
                (point - aim).sqrMagnitude < .0001f;
        }

        private static bool LostMarkedHostility(EchelonMemberState member, EnemyInfo target) =>
            member.CombatOrder == EchelonCombatOrderType.FocusFire && Time.time < member.CombatOrderUntil &&
            Gfl2Ref.Same(member.FocusTargetPlayer, target.Person) && member.BotOwner.BotsGroup?.IsEnemy(target.Person) != true;

        // Match the scale of EFT's normal point adjustment. The native controller still
        // owns its aim timer and recalculation thresholds. Reject NaN or a foreign point.
        private static bool MatchesAimPoint(Vector3 active, Vector3 intended)
        {
            Vector3 d = active - intended;
            return d.y >= -1.2f && d.y <= 1.2f && d.x * d.x + d.z * d.z <= 0.49f;
        }

        // This runs only after the normal reaction, aim, visibility, muzzle
        // and friendly-fire checks. Never create a shot here or press the
        // weapon directly. A released latch must pass all gates again.
        private static bool WaitForTrigger501(EchelonMemberState member, bool held)
        {
            if (!EchelonResponseMetrics.ObservesLaunches501) return false;
            var feedback = member.Feedback;
            float now = Time.time;
            var review = feedback.ReviewTrigger501(now, held);
            if (review == EchelonFeedback501.TriggerReview501.Normal) return false;
            if (review == EchelonFeedback501.TriggerReview501.Wait)
            {
                EchelonContactStats.Note(member, "triggerWait");
                return true;
            }
            var bot = member.BotOwner;
            var trigger = bot.ShootData;
            var wm = bot.WeaponManager;
            if (trigger == null || wm == null || wm.Reload?.Reloading == true || wm.IsChangingWeapon) return true;
            var controller = wm.ShootController;
            var weapon = controller?.Item;
            bool same = Gfl2Cast.Is<Player.FirearmController>(member.Player?.HandsController, out var hands) &&
                weapon != null && Gfl2Ref.Same(hands.Item, weapon);
            bool pressed = same && hands.IsTriggerPressed;
            bool blocked = controller?.IsOverlap == true;
            bool malfunction = same && hands.Malfunction;
            // A slow action is allowed to finish. These checks never change
            // the native bolt, nextFingerDownCan, cadence or ammunition.
            if (!blocked && !malfunction && weapon != null &&
                (weapon.BoltAction || !controller.CanPressTrigger()) &&
                feedback.WaitForCycle501(now, weapon.BoltAction,
                    wm.IsNowAutomatic ? weapon.FireRate : weapon.SingleFireRate))
            {
                EchelonContactStats.Note(member, "triggerCycle");
                return true;
            }
            bool refused = review == EchelonFeedback501.TriggerReview501.Refused;
            if (!refused && feedback.MarkMissing501()) EchelonContactStats.Note(member, "triggerNoLaunch");
            bool release = held || pressed;
            feedback.ReviewedTrigger501(now, release || blocked || malfunction);
            if (held) trigger.EndShoot();
            if (pressed && hands.IsTriggerPressed) hands.SetTriggerPressed(false);
            if (release)
                EchelonContactStats.Note(member, refused ? "triggerRefusalRecover" : "triggerRecover");
            if (blocked || malfunction)
            {
                EchelonContactStats.Note(member, blocked ? "triggerObstructed" : "triggerFault");
                return true;
            }
            // HaveBullets can describe the spare ammo even on a dry gun.
            // Ask the native reloader only when the in-hand gun really is
            // empty, and never inspect or reload the under-barrel launcher.
            if (same && !hands.IsInLauncherMode() && weapon.ChamberAmmoCount == 0 &&
                weapon.GetCurrentMagazineCount() == 0 && wm.Reload != null)
            {
                EchelonContactStats.Note(member, "triggerDry");
                wm.Reload.TryReload();
                return true;
            }
            return release;
        }

        // CalcTimeShoot also runs for non-escort bots. Only the synchronous solve of
        // this particular actor and visible target may receive an opening reduction.
        [System.ThreadStatic] private static EchelonMemberState openingMember;
        [System.ThreadStatic] private static BotAimingData openingSolver;

        // Optional classification. Do not infer equipment from a name, a slot or the class alone.
        private static bool IsEquippedSingleRifle(EchelonMemberState m)
        {
            try
            {
                var role = RoleOf(m);
                return (role == EchelonRole.Sniper || role == EchelonRole.Medic) &&
                    DemoEscortRoster.Lookup(m.CharacterSlug).WeaponClass == "RF" &&
                    m.BotOwner?.WeaponManager?.IsNowAutomatic == false &&
                    CommanderCategory.Resolve(m.Player?.HandsController?.Item) == 3;
            }
            catch { return false; } // Keep the stock trigger rules on missing optional metadata.
        }

        // Prepare only during an unready opening solve. Never postpone a valid trigger request.
        private static void PrepareRifleOpening(EchelonMemberState m, EnemyInfo target, Vector3 point)
        {
            if (m.RiflePostureUsed || !(target.Distance > 10f && target.Distance <= 45f) ||
                m.Order != EchelonOrder.Follow || m.Lock != EchelonLock.None ||
                m.CombatOrder != EchelonCombatOrderType.None || m.TacticalAction != EchelonTacticalActionType.None ||
                m.HasUrgentRescueTask || m.MedicRequestedUntil > Time.time ||
                m.LeashRecallActive || Time.time < m.UrgentRegroupUntil ||
                m.IsBagOpenByCommander || m.IsDowned || m.HoldFire || !m.IsAlive) return;
            try
            {
                var bot = m.BotOwner;
                if (bot?.ShootData == null || bot.ShootData.Shooting || !bot.ShootData.CanShootByState ||
                    bot.Medecine?.Using == true || IsMemberBusyWithGrenade(m) ||
                    !Gfl2Ref.Same(bot.Memory?.GoalEnemy, target) || !IsEquippedSingleRifle(m)) return;
                var from = FireOrigin(bot);
                var direction = point - from;
                float horizontal = direction.x * direction.x + direction.z * direction.z;
                if (!(horizontal > .01f && horizontal < float.MaxValue)) return;
                var v = m.Player.Velocity;
                float lateral = v.z * direction.x - v.x * direction.z;
                bool crossing = lateral * lateral > .25f * horizontal;
                bool turning = Vector3.Angle(bot.LookDirection, direction) > 4f;
                if ((!crossing && !turning) || bot.ShootData.CheckFriendlyFire(from, point)) return;
                // Prime steering before NodeUpdate. Keep the final native endpoint authoritative.
                // A lateral sprint may have restarted since our first tracking frame.
                var steering = bot.Steering;
                if (steering == null) return;
                if (crossing && bot.Mover?.Sprinting == true) bot.Sprint(false, false);
                steering.LookToPoint(point);
                m.RiflePostureUsed = true;
            }
            catch { } // Missing optional motion data must not prevent the normal aim or trigger.
        }

        internal static float OpeningAimDuration(BotAimingData solver, float duration)
        {
            var member = openingMember;
            if (member == null || solver == null || !Gfl2Ref.Same(solver, openingSolver) ||
                !(duration > 0.12f && duration <= 5f) || member.OpeningSpent ||
                !Gfl2Ref.Same(member.OpeningTarget, member.BotOwner?.Memory?.GoalEnemy))
                return duration;

            // Scale fresh durations, never the running clock, dispersion, or burst cadence.
            int tier = RoleTier?.Invoke(member) ?? 3;
            float scale = tier >= 5 ? 0.60f : 0.75f;
            float floor = tier >= 5 ? 0.12f : 0.18f;
            float reduced = duration * scale;
            if (reduced < floor) reduced = floor;
            if (reduced >= duration) return duration;
            EchelonContactStats.Note(member, "openingAim");
            return reduced;
        }

        // The player-designated and automatic paths must obey the same sight and trigger checks.
        private static EchelonEngageState TickSelectedTarget(EchelonMemberState member, EnemyInfo target,
            bool reacting = false, bool answering = false)
        {
            var plan = new CombatDecision501(member);
            var state = EvaluateTarget(member, target, reacting, answering, ref plan);
            plan.Commit(member);
            return state;
        }

        private static EchelonEngageState EvaluateTarget(EchelonMemberState member, EnemyInfo target,
            bool reacting, bool answering, ref CombatDecision501 plan)
        {
            var bot = member.BotOwner;
            bool switched = !Gfl2Ref.Same(member.TrackingEnemy, target);
            bool displaced = bot.Memory != null && !Gfl2Ref.Same(bot.Memory.GoalEnemy, target);
            member.Cycle.Bind(member.Cycle.SquadId, target.Person);
            if (reacting) EchelonResponseMetrics.Mark(member, answering ? "answer_sample" : "answer_other", Time.frameCount);
            if (switched || displaced)
            {
                if (bot.ShootData?.Shooting == true && (displaced || member.TrackingEnemy != null))
                    bot.ShootData.EndShoot();
                // A memory-only handoff can leave the same native sight intact. Check it below.
                if (switched || reacting) member.HasAimPoint = false;
                member.TrackingEnemy = target;
            }
            if (switched)
            {
                if (!Gfl2Ref.Same(member.Watch.Contact, target)) member.Watch = default;
                member.OffAxisFrame = -2;
                member.DriftContact = null;
                member.NextReaimAt = 0f;
            }
            if (target.IsVisible && bot.Memory != null && bot.Memory.IsPeace)
                bot.Memory.IsPeace = false;
            EchelonContactStats.NearLock(member, target);
            if (displaced && !switched) EchelonContactStats.Note(member, "repointedGoal");
            if (switched) EchelonContactStats.Note(member, "lock");
            if (answering)
            {
                if (!switched && displaced) EchelonResponseMetrics.Mark(member, "native_override");
                EchelonResponseMetrics.Mark(member, !switched && displaced ? "retarget" : "lock");
            }
            if (displaced)
                bot.Memory.GoalEnemy = target;

            // Cancel an existing sprint immediately. Waiting for the next movement command
            // can delay aiming by a full movement interval even with a perfectly clear shot.
            if (!reacting && (member.AimPostureFrame != Time.frameCount - 1 || switched))
                bot.Sprint(false, false);
            member.AimPostureFrame = Time.frameCount;
            var wm = bot.WeaponManager;
            if (wm != null && !wm.HaveBullets)
            {
                member.Watch.Cancelled = true;
                EchelonContactStats.Note(member, "reload");
                if (answering) EchelonResponseMetrics.Mark(member, "answer_reload");
                if (reacting) EchelonResponseMetrics.Mark(member, "reload");
                // A dry magazine ends this burst, not a live visual contact.
                // Discard the aim point and recheck both lane and aim after reload.
                StopEngagementBurst(member, bot, keepContact: target.IsVisible);
                try
                {
                    var reload = wm.Reload;
                    if (reload != null && !reload.Reloading)
                    {
                        reload.TryReload();
                        if (!reload.Reloading) reload.TryFillMagazines();
                    }
                }
                catch { }
                if (target.IsVisible)
                    plan.Offer(LookSource501.Personal, target.CurrPosition + Vector3.up * 1.25f, target);
                return EchelonEngageState.WatchingThreat;
            }

            bool direct = TryDirectPoint(member, target, out var aimPos);
            if (direct && target.IsVisible) RememberWatchPoint(member, target, aimPos);
            if (!direct || wm == null || bot.ShootData == null)
            {
                if (!target.IsVisible)
                {
                    EchelonContactStats.Note(member, "no_sight");
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_noSight");
                    StopEngagementBurst(member, bot);
                    return EchelonEngageState.WatchingThreat;
                }
                // Keep the visual goal and track its live bearing while the muzzle is obstructed.
                // A blocked target cannot accumulate the CQB emergency-fire timer.
                member.CqbSightEnemyId = "";
                member.CqbSightStartTime = -1f;
                if (bot.ShootData?.Shooting == true)
                    bot.ShootData.EndShoot();
                member.HasAimPoint = false;
                if (!direct) ReleaseTeamTrigger501(member);
                // Do not let a distant blocked goal pin a moving post's gaze away
                // from the report. Keep close threats and all usable lanes first.
                if (!direct && !answering && member.Order != EchelonOrder.Follow && target.Distance > 10f &&
                    !Gfl2Ref.Same(target.Person, commanderAttacker) && ShouldWatchCommanderBearing(member))
                    plan.Offer(LookSource501.Impact, commanderFireOrigin + Vector3.up * 1.25f);
                else
                {
                    var visiblePoint = target.CurrPosition + Vector3.up * 1.25f;
                    if (!direct) RememberWatchPoint(member, target, visiblePoint);
                    plan.Offer(LookSource501.Personal, visiblePoint, target, CombatTurnSpeed(member));
                }
                if (!direct) EchelonContactStats.Note(member, "lane");
                if (answering) EchelonResponseMetrics.Mark(member, direct ? "answer_busy" : "answer_noLane");
                if (wm == null || bot.ShootData == null) EchelonContactStats.Note(member, "weaponMissing");
                if (target.CanShoot && !direct && !(member.PrimaryLane.Frame == Time.frameCount &&
                    Gfl2Ref.Same(member.PrimaryLane.Target, target))) EchelonContactStats.Note(member, "policyClosed");
                if (reacting) EchelonResponseMetrics.Mark(member, direct ? "blocked" : "no_lane");
                return EchelonEngageState.WatchingThreat;
            }
            plan.ReserveWeapon();
            string targetPid = target.Person?.ProfileId ?? "";
            if (member.CqbSightStartTime < 0f || !string.Equals(member.CqbSightEnemyId, targetPid, StringComparison.Ordinal))
            {
                member.CqbSightEnemyId = targetPid;
                member.CqbSightStartTime = Time.time;
            }

            var aiming = bot.AimingManager?.CurrentAiming;
            if (aiming != null)
            {
                // A second order can run in the same frame. Do not advance the native
                // solver twice or fire a second request with the first order's aim.
                if (member.LastAimUpdateFrame == Time.frameCount)
                    return EchelonEngageState.Aiming;
                member.LastAimUpdateFrame = Time.frameCount;
                var native = aiming.TryCast<BotAimingData>();
                var obstacle = target.GetAimObstacleType();
                bool resume = false;
                // The native NoTarget -> RecalcTarget path sets the real point, but can
                // leave EndTargetPoint pointing at the last enemy for the entire turn.
                bool refreshEnd = native != null && (switched || displaced ||
                    native.Status == AimStatus.NoTarget || native._nextShootRecalc);
                if (member.HasAimPoint && native != null)
                {
                    var activeAim = native.AimTarget;
                    bool noTarget = native.Status == AimStatus.NoTarget;
                    bool noAim = noTarget || !activeAim.AttackEnemy;
                    if (answering && noAim) EchelonResponseMetrics.Mark(member, noTarget ? "answer_noTarget" : "answer_nonCombat");
                    if (answering && native._nextShootRecalc) EchelonResponseMetrics.Mark(member, "answer_recalc");
                    if (noAim) EchelonContactStats.Note(member, noTarget ? "noNativeTarget" : "nonCombatAim");
                    // Native movement can release sight between two uninterrupted, valid
                    // ticks on the same enemy. Carry only time the solver already earned.
                    resume = noTarget && !switched && !displaced && !native._nextShootRecalc &&
                        member.LastAimCreditFrame == Time.frameCount - 1 && Time.time >= member.LastAimCreditAt &&
                        Time.time - member.LastAimCreditAt <= 0.12f && Gfl2Ref.Same(native, member.LastAimController) &&
                        member.LastAimObstacle == obstacle && (member.LastAimPoint - aimPos).sqrMagnitude <= 0.04f &&
                        !bot.ShootData.Shooting && wm.Reload?.Reloading != true;
                    bool differentPoint = !MatchesAimPoint(activeAim.Point, member.LastAimPoint);
                    if (noAim || differentPoint || activeAim.BotToTargetObstacleType != obstacle)
                    {
                        EchelonContactStats.Note(member, noAim ? "lostStatus" : differentPoint ? "lostPoint" : "lostObstacle");
                        if (answering && !noAim) EchelonResponseMetrics.Mark(member, differentPoint ? "answer_lostPoint" : "answer_lostObstacle");
                        if (reacting) EchelonResponseMetrics.Mark(member, "aim_reset");
                    }
                    else if ((activeAim.Point - member.LastAimPoint).sqrMagnitude > 0.0025f)
                        EchelonContactStats.Note(member, "aimDrift");
                }
                // RecalcTarget starts a solution. Subsequent SetTarget calls also update
                // EndTargetPoint for stationary enemies, without restarting a stable aim.
                if (!Gfl2Ref.Same(member.OpeningTarget, target) || Time.time - member.LastClearSightAt > 2.5f)
                {
                    // A fresh EnemyInfo for the same person must not grant another opening.
                    if (Time.time - member.LastClearSightAt > 2.5f ||
                        !Gfl2Ref.Same(member.OpeningTarget?.Person, target.Person))
                    {
                        member.RiflePostureUsed = false;
                        member.OpeningSpent = false;
                    }
                    member.OpeningTarget = target;
                }
                member.LastClearSightAt = Time.time;
                if (!EchelonResponseMetrics.ObservesLaunches501 && bot.ShootData.Shooting) member.OpeningSpent = true;
                var previousMember = openingMember;
                var previousSolver = openingSolver;
                bool opening = native != null && !member.OpeningSpent && !native._nextShootRecalc && wm.Reload?.Reloading != true &&
                    wm.ShootController != null && wm.Selector?.IsWeaponReady == true;
                if (opening && !reacting && !aiming.IsReady)
                    PrepareRifleOpening(member, target, aimPos);
                openingMember = opening ? member : null;
                openingSolver = opening ? native : null;
                try
                {
                    aiming.SetTarget(BotAimTarget.Enemy(aimPos, obstacle));
                    member.LastAimCreditFrame = -1;
                    if (resume && native.Status != AimStatus.NoTarget && native.AimTarget.AttackEnemy &&
                        MatchesAimPoint(native.AimTarget.Point, aimPos) && Gfl2Ref.Same(bot.Memory?.GoalEnemy, target))
                    {
                        float credit = Mathf.Min(member.AimCredit, Time.time - member.CqbSightStartTime);
                        if (credit > native._curBetterAimTime && credit < float.MaxValue)
                        {
                            native._curBetterAimTime = credit;
                            EchelonContactStats.Note(member, "resumedAim");
                            if (answering) EchelonResponseMetrics.Mark(member, "answer_resumed");
                        }
                    }
                    // Rebuild from the solver's own offset and the newly accepted point.
                    // Never overwrite the tier's spread, readiness, or reaction deadline.
                    if (refreshEnd && native.Status != AimStatus.NoTarget && native.AimTarget.AttackEnemy &&
                        MatchesAimPoint(native.AimTarget.Point, aimPos) && Gfl2Ref.Same(bot.Memory?.GoalEnemy, target))
                        native.UpdateEndTargetPoint();
                    member.HasAimPoint = true;
                    member.LastAimPoint = aimPos;
                    bot.AimingManager.NodeUpdate();
                }
                finally
                {
                    openingMember = previousMember;
                    openingSolver = previousSolver;
                }

                // Native and optional AI callbacks may have changed the goal during the aim update.
                var memory = bot.Memory;
                if (memory == null || !Gfl2Ref.Same(memory.GoalEnemy, target) ||
                    !target.IsVisible || (!target.CanShoot
                        && !StillExposed(member, target, aimPos)
                    ) || target.Person?.HealthController?.IsAlive != true ||
                    IsForbiddenNeutralTarget(target.Person) || member.IsDowned || member.IsBagOpenByCommander ||
                    ShouldEnforceHoldFireLayer(member)
                    || !member.IsAlive || (member.HasUrgentRescueTask && member.IsPrimaryRescuer)
                    || LostMarkedHostility(member, target) || IsPlayerDowned(target.Person) ||
                       bot.BotsGroup?.IsAlly(target.Person) == true || (answering && !IsCommanderFireTarget(member, target))
                    )
                {
                    if (reacting) EchelonResponseMetrics.Mark(member,
                        !Gfl2Ref.Same(memory?.GoalEnemy, target) ? "lost_goal" :
                        !target.IsVisible ? "no_sight" : !target.CanShoot ? "no_lane" : "blocked");
                    if (answering) EchelonResponseMetrics.Mark(member,
                        !Gfl2Ref.Same(memory?.GoalEnemy, target) ? "answer_lostGoal" :
                        !target.IsVisible ? "answer_noSight" : !target.CanShoot ? "answer_noLane" : "answer_busy");
                    StopEngagementBurst(member, bot);
                    return EchelonEngageState.WatchingThreat;
                }
                if (!Gfl2Ref.Same(aiming, bot.AimingManager?.CurrentAiming) || target.GetAimObstacleType() != obstacle ||
                    (native != null && (native.Status == AimStatus.NoTarget || !native.AimTarget.AttackEnemy ||
                        native.AimTarget.BotToTargetObstacleType != obstacle || !MatchesAimPoint(native.AimTarget.Point, aimPos))))
                {
                    if (bot.ShootData?.Shooting == true) bot.ShootData.EndShoot();
                    member.HasAimPoint = false;
                    EchelonContactStats.Note(member, "lostAim");
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_postLost");
                    if (reacting) EchelonResponseMetrics.Mark(member, "aim_reset");
                    return EchelonEngageState.Aiming;
                }
                Vector3 weaponRoot = bot.GetPlayer?.PlayerBones?.WeaponRoot != null
                    ? bot.GetPlayer.PlayerBones.WeaponRoot.position
                    : (bot.Position + Vector3.up * 1.35f);
                EchelonContactStats.Note(member, "aim");
                // Let the body turn during the reaction interval, before trigger permission.
                // Ready describes the aim solver, not the actor's heading. Continue
                // steering through an accepted burst even when movement is delegated.
                Vector3 endPoint = aiming.EndTargetPoint;
                // A stale solve is not a steering target. Keep the same world point
                // through native fixed steering, even if the patrol brain ran last.
                float solveAngle = ValidBearing(endPoint) ? Vector3.Angle(endPoint - weaponRoot, aimPos - weaponRoot) : 180f;
                bool validEnd = solveAngle < 30f;
                var facingPoint = aiming.IsReady && solveAngle < 18f ? endPoint : aimPos;
                if (!member.Cycle.TryAttend(Time.frameCount)) return EchelonEngageState.Aiming;
                RememberCombatFacing(member, target, facingPoint);
                bot.Steering?.LookToPoint(facingPoint, CombatTurnSpeed(member));
                // Native sight can reset even while the tier's reaction timer is running.
                // Save only a still-settling solution, never readiness or trigger state.
                if (!aiming.IsReady && !bot.ShootData.Shooting && wm.HaveBullets && wm.Reload?.Reloading != true &&
                    native != null && !native._nextShootRecalc && native._curBetterAimTime > 0f &&
                    native._curBetterAimTime < float.MaxValue)
                {
                    member.LastAimCreditFrame = Time.frameCount;
                    member.LastAimCreditAt = Time.time;
                    member.LastAimObstacle = obstacle;
                    member.LastAimController = native;
                    member.AimCredit = native._curBetterAimTime;
                }
                if (answering)
                {
                    EchelonResponseMetrics.Mark(member, "aim", Vector3.Angle(bot.LookDirection, aimPos - weaponRoot));
                    if (aiming.IsReady) EchelonResponseMetrics.Mark(member, "ready");
                    if (!CommanderReadyToShoot(member))
                    {
                        // Reaction and settling run concurrently. Releasing an idle trigger can
                        // reschedule the next finger-down and resetting sight loses CQB progress.
                        if (bot.ShootData.Shooting) bot.ShootData.EndShoot();
                        EchelonContactStats.Note(member, "cooldown");
                        EchelonResponseMetrics.Mark(member, "answer_cooldown");
                        EchelonResponseMetrics.Mark(member, "cooldown");
                        return EchelonEngageState.Aiming;
                    }
                }
                bool emergencyPointFire =
                    !aiming.IsReady &&
                    target.Distance <= 10f &&
                    target.IsVisible &&
                    member.CqbSightStartTime >= 0f &&
                    (Time.time - member.CqbSightStartTime) >= (target.Distance <= 5f ?
                        ((RoleTier?.Invoke(member) ?? 3) >= 5 ? 0.12f : 0.20f) : 0.35f) &&
                    Vector3.Angle(bot.LookDirection, aimPos - weaponRoot) < 18f;

                var trigger = bot.ShootData;
                if (trigger == null || !wm.HaveBullets || wm.Reload?.Reloading == true)
                {
                    if (trigger?.Shooting == true) trigger.EndShoot();
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_reload");
                    if (reacting) EchelonResponseMetrics.Mark(member, "reload");
                    return EchelonEngageState.WatchingThreat;
                }
                if (!aiming.IsReady && !emergencyPointFire)
                {
                    bool turning = Vector3.Angle(bot.LookDirection, aimPos - weaponRoot) >= 18f;
                    EchelonContactStats.Note(member, turning ? "turn" : "not_ready");
                    if (answering) EchelonResponseMetrics.Mark(member, turning ? "answer_turn" : "answer_notReady");
                    if (turning) RecoverTurn(member, aimPos - weaponRoot, false, false);
                    if (reacting) EchelonResponseMetrics.Mark(member, "not_ready");
                    if (trigger.Shooting) trigger.EndShoot();
                    return EchelonEngageState.Aiming;
                }
                Vector3 ffPoint = aiming.IsReady ? aiming.RealTargetPoint : aimPos;
                // Recheck after native callbacks, including a sustained burst. Neither
                // the actual target nor the solver's endpoint may have moved behind cover.
                Vector3 muzzle = FireOrigin(bot);
                // A still-alive player wrapper or a wall-free ray is insufficient after
                // native callbacks have replaced the goal's EnemyInfo. Never enumerate
                // the full roster on the sustained-fire path.
                if (!RegisteredContact(member, target) || !AtContact(aimPos, target.CurrPosition))
                {
                    member.RetiredContact = target;
                    member.LastAimCreditFrame = -1;
                    member.NextCloseThreatReview = 0f;
                    EchelonContactStats.Note(member, "staleContact");
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_stale");
                    if (reacting) EchelonResponseMetrics.Mark(member, "lost_goal");
                    StopEngagementBurst(member, bot);
                    return EchelonEngageState.WatchingThreat;
                }
                member.RetiredContact = null;
                if (!AlignedForFire(member, target, aimPos, ffPoint, endPoint, weaponRoot, muzzle, aiming.IsReady, answering))
                {
                    if (reacting) EchelonResponseMetrics.Mark(member, "not_ready");
                    return EchelonEngageState.Aiming;
                }
                Vector3 endCheck = aiming.IsReady && validEnd ? ClampEndpointToTargetPlane(muzzle, ffPoint, endPoint) : endPoint;
                if (!ClearFiringRay(muzzle, aimPos) ||
                    ((ffPoint - aimPos).sqrMagnitude > 0.0001f && !ClearFiringRay(muzzle, ffPoint)) ||
                    (aiming.IsReady && validEnd && (endCheck - ffPoint).sqrMagnitude > 0.0001f &&
                        !ClearFiringRay(muzzle, endCheck)))
                {
                    if (trigger.Shooting) trigger.EndShoot();
                    if (Gfl2Ref.Same(member.PrimaryLane.Target, target)) member.PrimaryLane.Clear = false;
                    if (Gfl2Ref.Same(member.AlternateLane.Target, target)) member.AlternateLane.Clear = false;
                    member.CqbSightStartTime = -1f;
                    if (aiming.IsReady && validEnd && (endCheck - ffPoint).sqrMagnitude > 0.0001f)
                        RecoverBlockedAimEndpoint(member, bot, target, native, obstacle);
                    EchelonContactStats.Note(member, "solidLate");
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_solid");
                    if (reacting) EchelonResponseMetrics.Mark(member, answering ? "solid" : "no_lane");
                    return EchelonEngageState.WatchingThreat;
                }
                member.SolidLateTarget = null;
                member.SolidLateStreak = 0;
                if (
                    TeamLaneBlocked501(member, muzzle, aimPos, weaponRoot, ffPoint, validEnd ? endCheck : ffPoint, true) ||
                    trigger.CheckFriendlyFire(weaponRoot, ffPoint)
                    || ((muzzle - weaponRoot).sqrMagnitude > 0.0001f && trigger.CheckFriendlyFire(muzzle, ffPoint))
                    || (validEnd && (endPoint - ffPoint).sqrMagnitude > 0.0001f && trigger.CheckFriendlyFire(muzzle, endPoint))
                    )
                {
                    CloseTeamLane501(member, target);
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_ally");
                    if (reacting) EchelonResponseMetrics.Mark(member, "ally");
                    StopEngagementBurst(member, bot, keepAim: true);
                    ReleaseTeamTrigger501(member);
                    return EchelonEngageState.WatchingThreat;
                }
                if (!trigger.Shooting)
                {
                    if (WaitForTrigger501(member, false)) return EchelonEngageState.Aiming;
                    if (wm.ShootController == null || wm.Selector?.IsWeaponReady != true || !trigger.CanShootByState)
                    {
                        EchelonContactStats.Note(member, "weaponBusy");
                        if (answering) EchelonResponseMetrics.Mark(member, "answer_busy");
                        if (reacting) EchelonResponseMetrics.Mark(member, "blocked");
                        return EchelonEngageState.Aiming;
                    }
                    if (trigger.nextFingerDownCan > 0f && Time.time <= trigger.nextFingerDownCan)
                    {
                        EchelonContactStats.Note(member, "triggerCooldown");
                        if (answering) EchelonResponseMetrics.Mark(member, "answer_cooldown");
                        if (reacting) EchelonResponseMetrics.Mark(member, "cooldown");
                        return EchelonEngageState.Aiming;
                    }
                    if (!member.Cycle.TryTrigger(Time.frameCount)) return EchelonEngageState.Aiming;
                    long request = member.Feedback.RequestFire(target.Person, Time.time);
                    member.LastAimCreditFrame = -1;
                    EchelonContactStats.Note(member, "request");
                    if (reacting) EchelonResponseMetrics.Mark(member, "request");
                    if (answering) EchelonResponseMetrics.Mark(member, "answer_request");
                    bool accepted;
                    try { accepted = trigger.Shoot(); }
                    finally { member.Cycle.EndTrigger(); }
                    member.Feedback.ResolveFire(request, accepted, Time.time);
                    if (accepted && !EchelonResponseMetrics.ObservesLaunches501) member.OpeningSpent = true;
                    if (answering && accepted) EchelonResponseMetrics.Mark(member, "answer_accepted");
                    if (answering && !accepted) EchelonResponseMetrics.Mark(member, "answer_rejected");
                    // A native rejection after losing the firearm can leave the burst flag set.
                    if (!accepted && wm.ShootController == null) trigger.EndShoot();
                    if (accepted) EchelonContactStats.Note(member, "accepted");
                    else EchelonContactStats.Note(member, "rejected");
                    if (reacting) EchelonResponseMetrics.Mark(member, accepted ? "accepted" : "rejected");
                    if (!accepted) return EchelonEngageState.Aiming;
                    if (!trigger.Shooting) return EchelonEngageState.TriggerAccepted;
                }
                // On 5.0.1 a held native trigger alone is not a launch. Only
                // Fired advances LastCombatEngageTime when the observer is live.
                if (EchelonResponseMetrics.ObservesLaunches501)
                {
                    if (!member.Feedback.RecentLaunch501(Time.time))
                    {
                        WaitForTrigger501(member, true);
                        return EchelonEngageState.TriggerAccepted;
                    }
                    if (reacting) EchelonResponseMetrics.Mark(member, "shooting");
                    return EchelonEngageState.Shooting;
                }
                if (reacting) EchelonResponseMetrics.Mark(member, "shooting");
            }
            else
            {
                StopEngagementBurst(member, bot);
                bot.Steering?.LookToPoint(aimPos);
                return EchelonEngageState.WatchingThreat;
            }

            // Legacy path or missing ballistics observer. Never recover a
            // missing launch without a working observation channel.
            member.LastCombatEngageTime = Time.time;
            return EchelonEngageState.Shooting;
        }

        private static void StopEngagementBurst(EchelonMemberState member, BotOwner bot, bool keepAim = false, bool keepContact = false)
        {
            if (!keepAim)
            {
                if (!keepContact) member.TrackingEnemy = null;
                member.HasAimPoint = false;
                member.DriftContact = null;
                member.SolidLateTarget = null;
                member.SolidLateStreak = 0;
            }
            member.CqbSightEnemyId = "";
            member.CqbSightStartTime = -1f;
            try
            {
                if (!keepAim || bot?.ShootData?.Shooting == true) bot?.ShootData?.EndShoot();
            }
            catch { }
        }

        // Clamp only endpoints that overshoot behind the target plane along the firing ray;
        // any solid obstruction between muzzle and target plane along the offset line still blocks.
        private static Vector3 ClampEndpointToTargetPlane(Vector3 muzzle, Vector3 targetPoint, Vector3 endPoint)
        {
            Vector3 toTarget = targetPoint - muzzle;
            Vector3 toEnd = endPoint - muzzle;
            float targetSq = toTarget.sqrMagnitude;
            if (!(targetSq > 0.01f)) return endPoint;
            float depthDot = toEnd.x * toTarget.x + toEnd.y * toTarget.y + toEnd.z * toTarget.z;
            if (!(depthDot > targetSq)) return endPoint;
            float scale = targetSq / depthDot;
            return muzzle + toEnd * scale;
        }

        private static void RecoverBlockedAimEndpoint(
            EchelonMemberState member, BotOwner bot, EnemyInfo target, BotAimingData native, ELookObstacleType obstacle)
        {
            float now = Time.time;
            bool consecutive = member.SolidLateTarget != null &&
                Gfl2Ref.Same(member.SolidLateTarget, target) &&
                now >= member.SolidLateAt && (now - member.SolidLateAt) <= 0.25f;
            member.SolidLateTarget = target;
            member.SolidLateAt = now;
            member.SolidLateStreak = consecutive ? member.SolidLateStreak + 1 : 1;
            if (native == null) return;
            var look = bot.LookDirection;
            if (look.sqrMagnitude > 0.0001f) native._startLookDir = look;
            native.RecalcOffset(false, obstacle == ELookObstacleType.Smoke);
            if (member.SolidLateStreak >= 2)
                native._offsetBadShoots = Vector3.zero;
            native.UpdateEndTargetPoint();
            EchelonContactStats.Note(member, "solidRecover");
        }

        public static void EnforceDownedDollImmobilization(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive || !member.IsDowned)
                return;
            try
            {
                var bot = member.BotOwner;
                if (bot != null)
                {
                    EnsureEchelonMovementAuthority(bot, forceResync: false, resetSainDecisions: false, clearSainEnemy: false, dropSainAds: true);
                    bot.ShootData?.EndShoot();
                    bot.Sprint(false, false);
                    bot.Mover?.Stop();
                    bot.SetPose(0f);
                }

                var p = member.Player;
                if (p != null)
                {
                    p.EnableSprint(false);
                    if (Gfl2Cast.Is<Player.FirearmController>(p.HandsController, out var fc))
                        fc.SetTriggerPressed(false);

                    var mc = p.MovementContext;
                    if (mc != null)
                    {
                        mc.PlayerAnimatorEnableSprint(false, true);
                        mc.PlayerAnimatorEnableInert(false);
                        mc.SetCharacterMovementSpeed(0f, true);
                        mc.PlayerAnimatorSetCharacterMovementSpeed(0f);
                        mc.PlayerAnimatorSetMovementDirection(Vector2.zero);
                        if (!mc.IsInPronePose && mc.CanProne)
                            mc.IsInPronePose = true;
                        else if (!mc.IsInPronePose)
                            mc.SetPoseLevel(0f, true);
                    }
                }
            }
            catch { }
        }

        public static bool IsMemberThrowingGrenadeNow(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive) return false;
            if (Time.time < member.GrenadeAnimUntil) return true;
            try
            {
                var g = member.BotOwner?.WeaponManager?.Grenades;
                if (g != null && (g.ThrowindNow || g.ReadyToThrow))
                    return true;
                var hc = member.Player?.HandsController;
                if (hc != null)
                {
                    if (Gfl2Cast.Is<Player.BaseGrenadeHandsController>(hc))
                        return true;
                    string hcType = hc.GetType().Name;
                    if (hcType.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsMemberBusyWithGrenade(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive) return false;
            if (Time.time < member.GrenadeBusyUntil) return true;
            if (IsMemberThrowingGrenadeNow(member))
            {
                member.GrenadeBusyUntil = Mathf.Max(member.GrenadeBusyUntil, Time.time + 3.2f);
                return true;
            }
            return false;
        }

        // A synchronous callback for a different bot must still respect its own order.
        [ThreadStatic] internal static BotOwner MovementIssuer;
        public static void IssueReliableBotMove(
            BotOwner bot,
            Vector3 targetPos,
            bool slowAtEnd,
            bool shouldSprint = false,
            float targetPose = 1f,
            float moveSpeed = 1f)
            => IssueReliableBotMoveCore(bot, targetPos, slowAtEnd, shouldSprint, targetPose, moveSpeed, false);

        private static void IssueReliableBotMoveCore(BotOwner bot, Vector3 targetPos, bool slowAtEnd,
            bool shouldSprint, float targetPose, float moveSpeed, bool allowPursuitReuse,
            bool followLeg = false, bool rollingLeg = false)
        {
            if (bot == null) return;
            var prevIssuing = MovementIssuer;
            MovementIssuer = bot;
            try
            {
                if (followLeg && (bot.DoorOpener?.Interacting == true || bot.Medecine?.Using == true))
                {
                    if (bot.Mover?.Sprinting == true) bot.Sprint(false, false);
                    return;
                }
                EnsureEchelonMovementAuthority(bot);
                bool pursuitRequested = allowPursuitReuse || rollingLeg;
                allowPursuitReuse = pursuitRequested;
                if (bot.Mover != null && bot.Mover.Pause)
                {
                    allowPursuitReuse = false;
                    bot.Mover.Pause = false;
                }

                bool assaultSlot = TryGetMemberByBot(bot, out var member) && member.Order == EchelonOrder.PushAssault &&
                    (targetPos - member.AssaultSlot).sqrMagnitude < 0.01f;
                Vector3 dest = targetPos;
                // A missing path gets one short, already sampled corner on the
                // same route. Do not snap it again to another floor or slot.
                if (followLeg && member != null && bot.Mover?.HasPathAndNoComplete == false &&
                    IsFreeFollow(member, Time.time) && member.Feedback.TakeFollowWaypoint(Time.time, out var via))
                {
                    dest = via;
                    pursuitRequested = allowPursuitReuse = shouldSprint = false;
                }
                else
                if (!assaultSlot && NavMesh.SamplePosition(targetPos, out NavMeshHit navHit, 2.5f, NavMesh.AllAreas) &&
                    Mathf.Abs(navHit.position.y - targetPos.y) <= 2.0f)
                {
                    dest = navHit.position;
                }

                bool medUsing = bot.Medecine?.Using == true;
                if (medUsing) shouldSprint = false;
                if (member?.Cycle.OwnsAttention(Time.frameCount) == true) shouldSprint = false;

                // Immediately exit prone before GoToPoint: BotLay.GetUp(bool) obeys _nextPosibleGetUp delay,
                // and BotPathFinderCorePoints.PreStartWay aborts movement whenever BotLay.IsLay == true!
                if (!medUsing && bot.BotLay != null && bot.BotLay.IsLay)
                    bot.BotLay.IsLay = false;

                bot.SetPose(targetPose);
                if (shouldSprint) bot.Steering?.LookToMovingDirection();
                bool afterPath = pursuitRequested && shouldSprint && !slowAtEnd && !assaultSlot &&
                    member != null && (member.PursuingCommander || rollingLeg) && !member.HoldFire && !member.ReturnFire;
                float sprintOrder = afterPath ? member.CommandIssuedTime : 0f;
                bool completeLeg = false, reusedLeg = false;
                Vector3 sprintGoal = dest;
                if ((!afterPath || !allowPursuitReuse) && member != null) member.FollowProgress.Sprint.Active = false;
                if (!afterPath)
                {
                    bot.Sprint(shouldSprint, true);
                    bot.Mover?.SetTargetMoveSpeed(moveSpeed);
                }
                if (assaultSlot)
                {
                    member.FollowProgress.ForgetPursuitRoute();
                    // Never pass mustHaveWay:true (EFT immediately visibly teleports the bot on path failure).
                    if (!HasAssaultPath(bot.Mover, dest))
                    {
                        float issuedAt = Time.time;
                        long ticket = member.Player != null ? member.Feedback.RequestMove(member.Player.Position, dest, issuedAt) : 0;
                        bool accepted = false;
                        try
                        {
                            accepted = bot.GoToPoint(dest, true, 0.85f, getUpWithCheck: true, mustHaveWay: false,
                                mustGetUp: false, onlyShortTrie: false, force: true) == NavMeshPathStatus.PathComplete;
                        }
                        finally { member.Feedback.ResolveMove(ticket, accepted, issuedAt); }
                    }
                }
                else
                {
                    // Use full CorePoint hierarchical pathing (onlyShortTrie:false) so long-range MoveToPoint,
                    // SniperOverwatch, Follow, AreaSweep, and Rescue routes never truncate beyond short direct queries.
                    bool needForce = bot.Mover == null || !bot.Mover.HasPathAndNoComplete ||
                                     bot.Mover.TargetPoint == null || !bot.Mover.TargetPoint.HasValue ||
                                     (bot.Mover.TargetPoint.Value - dest).sqrMagnitude > 1.0f;
                    float issuedAt = Time.time;
                    reusedLeg = TryReusePursuitRoute(member, dest, afterPath && allowPursuitReuse, issuedAt, rollingLeg);
                    if (!reusedLeg)
                    {
                        bool traceFollow = (followLeg || rollingLeg) && member != null;
                        if (traceFollow) ++member.Feedback.FollowPathIssues;
                        bool wantedBefore = traceFollow && bot.Mover?.Sprinting == true;
                        bool runningBefore = traceFollow && member.Player?.Physical?.Sprinting == true;
                        long ticket = member?.Player != null ? member.Feedback.RequestMove(member.Player.Position, dest,
                            issuedAt, followLeg: followLeg) : 0;
                        try
                        {
                            var status = bot.GoToPoint(dest, slowAtEnd, 0.85f, getUpWithCheck: true, mustHaveWay: false,
                                mustGetUp: false, onlyShortTrie: false, force: needForce);
                            completeLeg = status == NavMeshPathStatus.PathComplete;
                            RememberPursuitRoute(member, dest, status, issuedAt);
                            if (wantedBefore && bot.Mover?.Sprinting == false) ++member.Feedback.FollowSprintDrops;
                            if (runningBefore && member.Player?.Physical?.Sprinting == false) ++member.Feedback.FollowPhysicalDrops;
                            if (afterPath && completeLeg && member.CommandIssuedTime == sprintOrder)
                                sprintGoal = BindFollowPath501(member, bot.Mover, dest, needForce ? .85f : 1f);
                        }
                        finally { member?.Feedback.ResolveMove(ticket, completeLeg, issuedAt); }
                    }
                    else
                    {
                        ++member.Feedback.FollowPathReuses;
                        completeLeg = true;
                        sprintGoal = member.FollowProgress.PursuitGoal;
                    }
                    if (!completeLeg && member != null) member.FollowProgress.Sprint.Active = false;
                }
                if (member != null && Time.time >= member.NextDoorCheck)
                {
                    member.NextDoorCheck = Time.time + 0.25f;
                    var opener = bot.DoorOpener;
                    var links = opener?.FindCurrentDoorLinks();
                    if (links != null && !opener.Interacting)
                    {
                        Vector3 doorGoTo = bot.Mover != null && bot.Mover.HasPathAndNoComplete &&
                            (bot.Mover.RealDestPoint - bot.Position).sqrMagnitude > 0.04f
                            ? bot.Mover.RealDestPoint : dest;
                        foreach (var link in links)
                        {
                            var door = link?.Door;
                            if (door == null || door.DoorState != EFT.Interactive.EDoorState.Shut ||
                                opener.GetSDistToDoor(link) > 4.5f * 4.5f ||
                                !opener.WantPassTheDoor(doorGoTo, link)) continue;
                            member.NextDoorCheck = Time.time + 1.5f;
                            member.Player.ExecuteInteraction(door, new EFT.Interactive.InteractionResult(EInteractionType.Open));
                            break;
                        }
                    }
                }
                if (afterPath && allowPursuitReuse && completeLeg && member.CommandIssuedTime == sprintOrder &&
                    IsFreeFollow(member, Time.time) && bot.DoorOpener?.Interacting != true && bot.Medecine?.Using != true)
                {
                    bot.Mover?.SetTargetMoveSpeed(moveSpeed);
                    StartPursuitSprint(member, sprintGoal, reusedLeg, Time.time, rollingLeg);
                }
            }
            catch { }
            finally { MovementIssuer = prevIssuing; }
        }

        private static void ResetUnstuckTracker(EchelonMemberState member)
        {
            if (member == null) return;
            member.FollowProgress = default;
            ResetPathProgress(member);
        }

        private static void ResetPathProgress(EchelonMemberState member)
        {
            member.ActiveMoveStuckSince = -1f;
            member.UnpathableSince = -1f;
            member.UnstuckBestGoalDist = float.PositiveInfinity;
            member.UnstuckGoalProgressAt = -1f;
        }

        private static bool IsPositionHiddenFromPlayer(Camera cam, Vector3 worldPos, int wallMask)
        {
            if (cam == null) return true;
            Vector3 camPos = cam.transform.position;
            Vector3 torso = worldPos + Vector3.up * 1.15f;
            Vector3 vp = cam.WorldToViewportPoint(torso);
            if (vp.z <= 0.1f || vp.x < -0.06f || vp.x > 1.06f || vp.y < -0.06f || vp.y > 1.06f)
                return true;

            // Inside player camera frustum: require full wall/cover occlusion at both torso and lower-body height
            bool torsoBlocked = Physics.Linecast(camPos, torso, wallMask, QueryTriggerInteraction.Ignore);
            if (!torsoBlocked) return false;
            bool lowerBlocked = Physics.Linecast(camPos, worldPos + Vector3.up * 0.45f, wallMask, QueryTriggerInteraction.Ignore);
            return lowerBlocked;
        }

        private static bool HasNearbyHostile(EchelonMemberState member, Vector3 point, float minClearDist)
        {
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var players = gw?.RegisteredPlayers;
            if (players == null) return false;
            float minSq = minClearDist * minClearDist;
            for (int i = 0; i < players.Count; i++)
            {
                var p = Gfl2Cast.As<Player>(players[i]);
                if (p == null || Gfl2Ref.Same(p, member.Commander) || Gfl2Ref.Same(p, member.Player)) continue;
                if (p.HealthController == null || !p.HealthController.IsAlive) continue;
                if (!p.IsAI || IsEchelonProfile(p.ProfileId) || IsForbiddenNeutralTarget(p)) continue;
                if ((p.Position - point).sqrMagnitude < minSq) return true;
            }
            return false;
        }

        private static void TrySoftUnstuckRecovery(EchelonMemberState member, Vector3 desiredGoal, float now)
        {
            var bot = member.BotOwner;
            if (bot == null) return;
            member.LastUnstuckNudgeTime = now;
            try
            {
                // This local recovery can snap an off-mesh bot to the nearest
                // edge. Distant followers have to pass the normal concealment
                // and cooldown checks before any relocation.
                if (IsFreeFollow(member, now) &&
                    Vector3.Distance(member.Player.Position, member.Commander.Position) >= FollowProgress.RecoveryDistance &&
                    !NavMesh.SamplePosition(member.Player.Position, out _, 1.5f, NavMesh.AllAreas))
                    return;
                // 1. Force-open any shut unlocked door within 4.2m blocking the bot
                var opener = bot.DoorOpener;
                var links = opener?.FindCurrentDoorLinks();
                if (links != null && !opener.Interacting)
                {
                    foreach (var link in links)
                    {
                        var door = link?.Door;
                        if (door == null || door.DoorState != EFT.Interactive.EDoorState.Shut) continue;
                        if (opener.GetSDistToDoor(link) <= 4.2f * 4.2f)
                        {
                            member.Player.ExecuteInteraction(door, new EFT.Interactive.InteractionResult(EInteractionType.Open));
                            break;
                        }
                    }
                }

                // 2. Unpause & resync mover; if bot is physically stranded off-NavMesh, step back onto nearest NavMesh edge immediately
                EnsureEchelonMovementAuthority(bot, forceResync: true, resetSainDecisions: false, dropSainAds: false);
                Vector3 botPos = member.Player.Position;
                if (!NavMesh.SamplePosition(botPos, out _, 1.5f, NavMesh.AllAreas))
                {
                    if (NavMesh.SamplePosition(botPos, out NavMeshHit edgeHit, 8.0f, NavMesh.AllAreas) ||
                        NavMesh.SamplePosition(botPos, out edgeHit, 25.0f, NavMesh.AllAreas))
                    {
                        if (ApplySilentRelocation(member, edgeHit.position, desiredGoal, now))
                            return;
                    }
                }
                Vector3 toGoal = desiredGoal - botPos;
                toGoal.y = 0f;
                if (toGoal.sqrMagnitude < 0.01f) toGoal = member.Player.LookDirection;
                toGoal.y = 0f;
                if (toGoal.sqrMagnitude < 0.01f) toGoal = Vector3.forward;
                toGoal.Normalize();

                float sideAngle = ((int)(now * 10f) + member.Seat) % 2 == 0 ? 68f : -68f;
                Vector3 sidePoint = FindReachableTacticalNavPoint(botPos, toGoal, sideAngle, 2.6f, 2.2f);
                IssueReliableBotMove(bot, sidePoint, false, false, 1f, 1f);
                member.NextMoveCommandTime = now + 0.85f;
            }
            catch { }
        }

        private static bool ApplySilentRelocation(EchelonMemberState member, Vector3 stealthPos, Vector3 desiredGoal,
            float now, bool verifyArrival = false, bool groundedOnly = false)
        {
            var prevIssuing = MovementIssuer;
            MovementIssuer = member.BotOwner;
            try
            {
                // A validated emergency floor may have no baked mesh on this level.
                // A second, broader sample could snap the player onto a different floor.
                if (!groundedOnly)
                {
                    if (NavMesh.SamplePosition(stealthPos, out NavMeshHit destNavHit, 2.5f, NavMesh.AllAreas))
                        stealthPos = destNavHit.position;
                    else if (NavMesh.SamplePosition(member.Player.Position, out _, 2.0f, NavMesh.AllAreas))
                        return false;
                }

                EnsureEchelonMovementAuthority(member.BotOwner, forceResync: false, resetSainDecisions: true, clearSainEnemy: false, dropSainAds: true);
                var mover = member.BotOwner?.Mover;
                if (mover != null)
                {
                    try { mover.Pause = false; } catch { }
                    try { mover.Stop(); } catch { }
                    if (!groundedOnly)
                        try { mover.AllowTeleport(); mover.Teleport(stealthPos, false); } catch { }
                }
                try { member.Player.Teleport(stealthPos, false); } catch { }
                if (mover != null && !groundedOnly)
                {
                    ResyncBotMoverFromSain(member.BotOwner);
                }
                Vector3 actualPos = member.Player.Position;
                // Spawn adjustment has its own drift and retry policy. For a
                // rejected follow recovery, do not consume the 16s cooldown.
                if (verifyArrival && (actualPos - stealthPos).sqrMagnitude > 1.5f * 1.5f)
                    return false;
                member.FollowProgress = default;
                member.LastTeleportTime = now;
                member.LastProgressPos = actualPos;
                member.LastProgressTime = now;
                member.ActiveMoveProgressPos = actualPos;
                member.ActiveMoveStuckSince = -1f;
                member.UnpathableSince = -1f;
                member.UnstuckBestGoalDist = Vector3.Distance(actualPos, desiredGoal);
                member.UnstuckGoalProgressAt = now;
                member.LeashRecallActive = false;
                member.NextMoveCommandTime = 0f;
                member.HasCachedFormationGoal = false;
                member.NextFormationComputeTime = 0f;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                MovementIssuer = prevIssuing;
            }
        }

        private static readonly float[] StealthCmdRings = { 11.5f, 15.5f, 19.5f, 24.0f };
        private static readonly float[] StealthCmdAngles = { 180f, 150f, -150f, 120f, -120f, 90f, -90f, 55f, -55f, 0f };
        private static readonly float[] StealthLocalRings = { 4.5f, 7.5f, 10.5f };
        private static readonly float[] StealthLocalAngles = { 0f, 35f, -35f, 75f, -75f, 120f, -120f, 180f };

        private static bool TryFindStealthUnstuckPoint(
            EchelonMemberState member,
            Vector3 desiredGoal,
            bool returnToCommander,
            Camera cam,
            int wallMask,
            out Vector3 bestPos)
        {
            bestPos = Vector3.zero;
            Vector3 botPos = member.Player.Position;
            Vector3 cmdPos = member.Commander.Position;
            Vector3 goalNav;
            float followDistance = Vector3.Distance(botPos, cmdPos);
            bool catchUp = returnToCommander && followDistance >= FollowProgress.RecoveryDistance &&
                           IsFreeFollow(member, Time.time);
            if (catchUp)
            {
                // The player may be outside the baked area. A raw off-mesh goal
                // invalidates every candidate even when a walkable edge is nearby.
                if (!TryFollowAnchor(cmdPos, out goalNav)) return false;
            }
            else
            {
                goalNav = NavMesh.SamplePosition(desiredGoal, out NavMeshHit goalHit, 3.0f, NavMesh.AllAreas)
                    ? goalHit.position : desiredGoal;
            }

            if (returnToCommander)
            {
                Vector3 viewFwd = cam != null ? cam.transform.forward : member.Commander.LookDirection;
                viewFwd.y = 0f;
                if (viewFwd.sqrMagnitude < 0.001f) viewFwd = Vector3.forward;
                else viewFwd.Normalize();

                for (int r = 0; r < StealthCmdRings.Length; r++)
                {
                    float dist = StealthCmdRings[r];
                    for (int a = 0; a < StealthCmdAngles.Length; a++)
                    {
                        Vector3 dir = Quaternion.Euler(0f, StealthCmdAngles[a], 0f) * viewFwd;
                        Vector3 probe = cmdPos + dir * dist;
                        if (!NavMesh.SamplePosition(probe, out NavMeshHit navHit, 2.6f, NavMesh.AllAreas)) continue;
                        Vector3 cand = navHit.position;
                        if (Mathf.Abs(cand.y - cmdPos.y) > 3.8f) continue;
                        float dCmd = Vector3.Distance(cand, cmdPos);
                        if (dCmd < 9.0f || dCmd > 28.0f) continue;
                        if (catchUp && (dCmd + 3f > followDistance ||
                            IsTooCloseToOtherEscort(cand, cmdPos, member, member.Seat, 1.5f * 1.5f, 0f))) continue;
                        if (Gfl2Bool.CheckCapsule(cand + Vector3.up * 0.35f, cand + Vector3.up * 1.65f, 0.32f, wallMask, QueryTriggerInteraction.Ignore))
                            continue;
                        if (!IsPositionHiddenFromPlayer(cam, cand, wallMask)) continue;
                        if (HasNearbyHostile(member, cand, 9.5f)) continue;
                        if (!NavMesh.CalculatePath(cand, goalNav, NavMesh.AllAreas, sharedNavPath) ||
                            sharedNavPath.status != NavMeshPathStatus.PathComplete)
                            continue;
                        bestPos = cand;
                        return true;
                    }
                }
                return false;
            }

            // Local obstacle-escape search for MoveToPoint / HoldPosition / PushAssault / AreaSweep:
            // never pulls the doll back to Commander, and never warps directly onto an assault objective.
            Vector3 toGoal = goalNav - botPos;
            toGoal.y = 0f;
            if (toGoal.sqrMagnitude < 0.01f) toGoal = member.Player.LookDirection;
            toGoal.y = 0f;
            if (toGoal.sqrMagnitude < 0.01f) toGoal = Vector3.forward;
            toGoal.Normalize();

            bool isAssault = member.Order == EchelonOrder.PushAssault;
            for (int r = 0; r < StealthLocalRings.Length; r++)
            {
                float dist = StealthLocalRings[r];
                for (int a = 0; a < StealthLocalAngles.Length; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, StealthLocalAngles[a], 0f) * toGoal;
                    Vector3 probe = botPos + dir * dist;
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit navHit, 2.2f, NavMesh.AllAreas)) continue;
                    Vector3 cand = navHit.position;
                    if (Mathf.Abs(cand.y - botPos.y) > 2.6f) continue;
                    if (isAssault && Vector3.Distance(cand, goalNav) < 3.5f) continue;
                    if (Vector3.Distance(botPos, cmdPos) >= 6.5f && Vector3.Distance(cand, cmdPos) < 6.5f) continue;
                    if (Gfl2Bool.CheckCapsule(cand + Vector3.up * 0.35f, cand + Vector3.up * 1.65f, 0.32f, wallMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if (!IsPositionHiddenFromPlayer(cam, cand, wallMask)) continue;
                    if (HasNearbyHostile(member, cand, 9.5f)) continue;
                    if (!NavMesh.CalculatePath(cand, goalNav, NavMesh.AllAreas, sharedNavPath) ||
                        sharedNavPath.status != NavMeshPathStatus.PathComplete)
                        continue;
                    bestPos = cand;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Automatic, zero-UI, zero-pop-in stuck recovery replacing manual teleport commands:
        ///   - Distinguishes invalid routes, blocked movers and falling behind a moving Commander.
        ///   - Tries nearby doors and lateral paths for local obstacles.
        ///   - Allows hidden relocation (outside player FOV or behind solid cover) to a
        ///     NavMesh-complete, enemy-free point (>= 9m from Commander for Follow/Medic, local escape for orders),
        ///     so the Doll naturally walks out from behind a corner/flank on foot with zero immersion break.
        /// </summary>
        public static bool TryAutoUnstuckIfNeeded(EchelonMemberState member, Vector3 desiredGoal, float now)
        {
            if (member == null || !member.IsAlive || member.IsDowned || member.IsBagOpenByCommander ||
                member.HasUrgentRescueTask || member.Commander == null || member.BotOwner?.Mover == null)
                return false;

            if (IsMemberBusyWithGrenade(member))
            {
                member.LastProgressTime = now;
                ResetUnstuckTracker(member);
                return false;
            }

            Vector3 botPos = member.Player.Position;
            Vector3 cmdPos = member.Commander.Position;
            float distToCmd = Vector3.Distance(botPos, cmdPos);
            // BigBrain may arrive before the outer tick. Keep the stealth path
            // out of both the hard-distance case and the entire relocation frame.
            if (distToCmd >= EmergencyRegroupDistance || member.EmergencyRegroupHeldFrame == Time.frameCount)
                return false;
            float distToGoal = Vector3.Distance(botPos, desiredGoal);
            bool followLike = member.MedicRequestedUntil > now ||
                              member.Order == EchelonOrder.Follow ||
                              member.Order == EchelonOrder.RegroupUrgent;
            float arriveThresh = followLike ? 2.8f : 1.65f;
            if (distToGoal <= arriveThresh)
            {
                ResetUnstuckTracker(member);
                return false;
            }

            bool freeFollow = IsFreeFollow(member, now);
            bool catchUp = freeFollow && distToCmd >= FollowProgress.RecoveryDistance;
            bool trackRoute = freeFollow && member.PursuingCommander;
            // A moving formation also owns a live route. Reset only the long-gap
            // timer here, otherwise we discard its sprint and route every frame.
            if (!catchUp && (trackRoute || (freeFollow && member.FollowingDeparture)))
                member.FollowProgress.StopChaseTimer();
            else if (!catchUp) member.FollowProgress = default;
            if (catchUp && !member.FollowProgress.IsContinuous(now))
                ResetPathProgress(member);
            Vector3 prevProgressPos = member.LastProgressPos;
            Vector3 moveDelta = botPos - prevProgressPos;
            bool movedPhysically = moveDelta.sqrMagnitude > 1.44f;
            bool movedTowardGoal = movedPhysically &&
                                   (desiredGoal - prevProgressPos).sqrMagnitude > 0.04f &&
                                   Vector3.Dot(moveDelta.normalized, (desiredGoal - prevProgressPos).normalized) > 0.35f;
            if (movedPhysically)
            {
                member.LastProgressPos = botPos;
                member.LastProgressTime = now;
            }

            // Track whether the Doll is actually closing distance to her active goal (catches corner-pacing loops).
            // In followLike orders, Commander moving >2.5m must NOT reset stuck/unpathable timers while the Doll is trapped!
            if (member.UnstuckGoalProgressAt < 0f ||
                member.UnstuckTrackedOrder != member.Order ||
                (!followLike && (desiredGoal - member.UnstuckTrackedGoal).sqrMagnitude > 6.25f))
            {
                member.UnstuckTrackedOrder = member.Order;
                member.UnstuckTrackedGoal = desiredGoal;
                member.UnstuckBestGoalDist = distToGoal;
                member.UnstuckGoalProgressAt = now;
                member.UnpathableSince = -1f;
            }
            else
            {
                if (followLike)
                    member.UnstuckTrackedGoal = desiredGoal;
                if (distToGoal + 1.2f < member.UnstuckBestGoalDist)
                {
                    member.UnstuckBestGoalDist = distToGoal;
                    member.UnstuckGoalProgressAt = now;
                    member.UnpathableSince = -1f;
                }
                else if (followLike && movedTowardGoal && member.UnpathableSince < 0f)
                {
                    member.UnstuckBestGoalDist = distToGoal;
                    member.UnstuckGoalProgressAt = now;
                }
            }

            bool severelyFar = followLike &&
                               (distToCmd > 65f || (distToCmd > 30f && Mathf.Abs(botPos.y - cmdPos.y) > 6.5f));

            // Ordinary stealth recovery yields to ongoing actions. The Demo's
            // hard separation limit is handled before the movement layers.
            bool inActiveFight = (freeFollow || !severelyFar) &&
                                 (member.BotOwner.Memory?.GoalEnemy?.IsVisible == true ||
                                  member.BotOwner.Memory?.IsUnderFire == true ||
                                  (now - member.LastCombatEngageTime) < 4.5f);
            if (freeFollow && (inActiveFight || member.BotOwner.Medecine?.Using == true ||
                               member.BotOwner.DoorOpener?.Interacting == true))
            {
                ResetUnstuckTracker(member);
                return false;
            }
            if (catchUp && distToCmd < EmergencyRegroupDistance)
                member.FollowProgress.ObservePursuit(botPos, cmdPos, now);
            bool lagging = catchUp && member.FollowProgress.NeedsRecovery(distToCmd, now);
            if (freeFollow && member.PursuingCommander && member.HasCachedFormationGoal &&
                (member.CachedFormationGoal - botPos).sqrMagnitude <= 2.6f * 2.6f)
            {
                // The edge is a legitimate destination until the Commander
                // reaches walkable ground. Never nudge away from it.
                ResetPathProgress(member);
                return false;
            }
            if (inActiveFight)
            {
                member.UnstuckGoalProgressAt = now;
                member.UnpathableSince = -1f;
                return false;
            }

            // Throttled NavMesh reachability probe (1.25s per Doll)
            NavMeshPathStatus lastPathStatus = NavMeshPathStatus.PathComplete;
            Vector3 partialEndCorner = Vector3.zero;
            bool hasPartialCorner = false;
            if (now >= member.NextUnstuckPathCheckTime)
            {
                member.NextUnstuckPathCheckTime = now + 1.25f;
                Vector3 goalSample;
                // Check the route we actually issued, even if the Commander is off-mesh.
                if (freeFollow && member.PursuingCommander && member.HasCachedFormationGoal)
                    goalSample = member.CachedFormationGoal;
                else
                    goalSample = NavMesh.SamplePosition(desiredGoal, out NavMeshHit gHit, 3.0f, NavMesh.AllAreas)
                        ? gHit.position : desiredGoal;
                bool calcOk = NavMesh.CalculatePath(botPos, goalSample, NavMesh.AllAreas, sharedNavPath);
                lastPathStatus = calcOk ? sharedNavPath.status : NavMeshPathStatus.PathInvalid;
                if (trackRoute && member.FollowProgress.ObserveRoute(
                        botPos, goalSample, lastPathStatus == NavMeshPathStatus.PathComplete
                            ? MeasurePathLength(sharedNavPath) : 0f, now))
                {
                    lagging = false;
                    member.UnstuckGoalProgressAt = now;
                }
                bool unpathable = !calcOk || lastPathStatus == NavMeshPathStatus.PathInvalid;
                if (!unpathable && lastPathStatus == NavMeshPathStatus.PathPartial)
                {
                    var corners = sharedNavPath.corners;
                    if (corners != null && corners.Length > 0)
                    {
                        partialEndCorner = corners[corners.Length - 1];
                        hasPartialCorner = true;
                        if ((partialEndCorner - goalSample).sqrMagnitude > 3.5f * 3.5f)
                            unpathable = true;
                    }
                    else
                    {
                        unpathable = true;
                    }
                }
                if (unpathable)
                {
                    if (member.UnpathableSince < 0f) member.UnpathableSince = now;
                }
                else
                {
                    member.UnpathableSince = -1f;
                }
            }

            float noGoalProgressDur = now - member.UnstuckGoalProgressAt;
            float unpathableDur = member.UnpathableSince > 0f ? (now - member.UnpathableSince) : 0f;
            float physStuckDur = member.ActiveMoveStuckSince > 0f ? (now - member.ActiveMoveStuckSince) : 0f;

            // Local recovery (door open + lateral NavMesh repath)
            if ((unpathableDur >= 3.5f || physStuckDur >= 4.5f || noGoalProgressDur >= 6.5f) &&
                (now - member.LastUnstuckNudgeTime) >= 4.5f)
            {
                TrySoftUnstuckRecovery(member, desiredGoal, now);
            }

            bool needRelocate =
                catchUp ? lagging :
                (severelyFar && noGoalProgressDur >= 6.0f) ||
                (unpathableDur >= 5.5f && noGoalProgressDur >= 5.0f) ||
                (noGoalProgressDur >= 12.0f && physStuckDur >= 8.5f) ||
                (noGoalProgressDur >= 15.0f);

            if (!needRelocate)
                return false;

            // If a HoldPosition/MoveToPoint target itself is permanently unreachable even from Commander
            // (e.g. aimed through glass into a locked room), clamp quietly to the nearest reachable corner.
            if (!followLike && unpathableDur >= 8.5f &&
                (member.Order == EchelonOrder.HoldPosition || member.Order == EchelonOrder.MoveToPoint) &&
                hasPartialCorner && (partialEndCorner - desiredGoal).sqrMagnitude <= 12f * 12f)
            {
                Vector3 goalSample = NavMesh.SamplePosition(desiredGoal, out NavMeshHit gHit2, 3.0f, NavMesh.AllAreas)
                    ? gHit2.position : desiredGoal;
                bool cmdCanReach = NavMesh.CalculatePath(cmdPos, goalSample, NavMesh.AllAreas, sharedNavPath) &&
                                   sharedNavPath.status == NavMeshPathStatus.PathComplete;
                if (!cmdCanReach)
                {
                    if (member.Order == EchelonOrder.HoldPosition) member.HoldAnchor = partialEndCorner;
                    else member.TacticalWaypoint = partialEndCorner;
                    ResetUnstuckTracker(member);
                    return false;
                }
            }

            if (now - member.LastTeleportTime < 16.0f || now < member.NextStealthRelocateRetryTime)
                return false;

            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            if (catchUp && cam == null)
            {
                member.NextStealthRelocateRetryTime = now + 0.35f;
                return false;
            }
            int wallMask = GetWallBlockerMask();

            // Source concealment guard: NEVER vanish a Doll while the player is actively watching her within 42m,
            // EXCEPT when the Doll is physically stranded off-NavMesh while the goal is back on walkable NavMesh.
            bool botOffNavGoalOnNav =
                !catchUp &&
                unpathableDur >= 4.0f && distToCmd >= 10.0f &&
                !NavMesh.SamplePosition(botPos, out _, 2.0f, NavMesh.AllAreas) &&
                NavMesh.SamplePosition(desiredGoal, out _, 3.5f, NavMesh.AllAreas);
            bool sourceHidden = botOffNavGoalOnNav ||
                                IsPositionHiddenFromPlayer(cam, botPos, wallMask) ||
                                (cam != null && (botPos - cam.transform.position).sqrMagnitude > 42f * 42f);
            if (!sourceHidden)
            {
                if (catchUp) member.NextStealthRelocateRetryTime = now + 0.35f;
                return false;
            }

            if (TryFindStealthUnstuckPoint(member, desiredGoal, followLike, cam, wallMask, out Vector3 stealthPos))
            {
                member.NextStealthRelocateRetryTime = 0f;
                if (catchUp)
                {
                    if (ApplySilentRelocation(member, stealthPos, desiredGoal, now, verifyArrival: true))
                        return true;
                    member.NextStealthRelocateRetryTime = now + 1f;
                    return false;
                }
                return ApplySilentRelocation(member, stealthPos, desiredGoal, now);
            }

            member.NextStealthRelocateRetryTime = now + 2.5f;
            return false;
        }

        public static bool ForceSafeTeleportToCommander(EchelonMemberState member, float now)
        {
            if (member == null || !member.IsAlive || member.Commander == null || member.Player == null)
                return false;

            // NEVER teleport a Doll mid-grenade pin-pull/throw (prevents self-bombing Commander & squad!)
            if (IsMemberBusyWithGrenade(member))
            {
                member.LastProgressTime = now;
                ResetUnstuckTracker(member);
                return false;
            }

            Vector3 cmdPos = member.Commander.Position;
            Vector3 lookFwd = member.Commander.LookDirection;
            float[] rearAngles = { -110f, 110f, -155f, 155f };
            float rearAngle = rearAngles[Mathf.Clamp(member.Seat - 1, 0, 3)];
            float rearDist = 1.75f + (member.Seat - 1) * 0.35f;
            Vector3 safePos = FindReachableTacticalNavPoint(
                cmdPos, lookFwd, rearAngle, rearDist, 2.4f,
                minOtherMemberSep: 1.25f, excludeMember: member,
                reserveForSeat: member.Seat, minCommanderSep: 0.90f);
            return ApplySilentRelocation(member, safePos, cmdPos, now);
        }

        public static void TickCompanionMovement(EchelonMemberState member, bool isUrgentOverride)
        {
            if (member == null || !member.IsAlive || member.BotOwner == null || member.Commander == null)
                return;

            // BigBrain can call us before the fallback loop. Let this member cancel
            // its own sprint while the response blocks outside movement commands.
            var previousIssuer = MovementIssuer;
            MovementIssuer = member.BotOwner;
            try
            {
                TickCompanionMovementCore(member, isUrgentOverride);
            }
            finally
            {
                MovementIssuer = previousIssuer;
            }
        }

        private static void TickCompanionMovementCore(EchelonMemberState member, bool isUrgentOverride)
        {
            if (EmergencyRegroupPending(member)) return;
            if (!member.Cycle.Running && TryRespondToCommanderFire(member)) return;
            var bot = member.BotOwner;
            float now = Time.time;

            // Only recover hands after EFT has finished the medical operation.
            if (Gfl2Cast.Is<Player.MedsController>(member.Player.HandsController, out var meds) && bot.Medecine?.Using == false)
            {
                if (member.MedsIdleSince < 0f) member.MedsIdleSince = now;
                else if (now - member.MedsIdleSince >= 1.5f)
                {
                    meds.FastForwardCurrentState();
                    bot.WeaponManager?.Selector?.ChangeToMain();
                    member.MedsIdleSince = now;
                }
            }
            else member.MedsIdleSince = -1f;

            // Always ensure SAIN has yielded movement authority before issuing any EFT BotMover commands!
            EnsureEchelonMovementAuthority(bot);

            if (ShouldSuppressBotFire(member))
            {
                try { bot.ShootData?.EndShoot(); } catch { }
            }

            if (member.IsBagOpenByCommander)
            {
                ResetUnstuckTracker(member);
                bot.Sprint(false, false);
                bot.Mover?.Stop();
                bot.Steering?.LookToPoint(member.Commander.Position + Vector3.up * 1.45f);
                return;
            }

            if (member.Lock == EchelonLock.GuardSniper)
            {
                var sniper = member.GuardAnchor;
                if (sniper == null || !sniper.IsAlive || sniper.IsDowned || sniper.Lock != EchelonLock.SniperOverwatch)
                {
                    member.Lock = EchelonLock.None;
                    member.GuardAnchor = null;
                    member.Order = EchelonOrder.Follow;
                    OnOrderIssued(member, clearDistantEnemy: true, clearAllEnemies: member.HoldFire);
                }
                else if (now >= member.NextFormationComputeTime)
                {
                    member.NextFormationComputeTime = now + 1f;
                    // Anchor onto the Sniper's stable post + watch direction (not sniper.Player.LookDirection,
                    // which rotates 360 deg during Overwatch and caused GuardSniper to orbit in circles!).
                    Vector3 sniperAnchor = sniper.TacticalWaypoint.sqrMagnitude > 0.01f
                        ? sniper.TacticalWaypoint
                        : sniper.Player.Position;
                    Vector3 sniperRefFwd = sniper.AnchorWatchDirection.sqrMagnitude > 0.01f
                        ? sniper.AnchorWatchDirection
                        : (member.AnchorWatchDirection.sqrMagnitude > 0.01f ? member.AnchorWatchDirection : Vector3.forward);
                    member.TacticalWaypoint = FindReachableTacticalNavPoint(
                        sniperAnchor,
                        sniperRefFwd,
                        member.Seat % 2 == 0 ? 95f : -95f,
                        2.5f,
                        2f);
                }
            }
            if (member.HoldFire && now >= member.NextStealthCheck && bot.Memory?.GoalEnemy?.IsVisible != true)
            {
                member.NextStealthCheck = now + 1f;
                // An unequipped device can throw from inside its native controller.
                // Back off that device only. Movement and medical orders still run this frame.
                if (now >= member.NextLightAttempt)
                {
                    try { bot.BotLight?.TurnOff(false, true); }
                    catch (Exception) { member.NextLightAttempt = now + 30f; }
                }
                if (now >= member.NextNightVisionAttempt)
                {
                    try { bot.NightVision?.ToggleOnIfNeed(); }
                    catch (Exception) { member.NextNightVisionAttempt = now + 30f; }
                }
            }
            if (member.MedicRequestedUntil > now)
            {
                bool arrivedAtCmd = (member.Player.Position - member.Commander.Position).sqrMagnitude <= 2.0f * 2.0f;
                var medEngage = TickEchelonCombatEngagement(member, isMoving: !arrivedAtCmd);
                bool medShooting = OwnsAimPosture(medEngage) || (now - member.LastCombatEngageTime) < 0.75f;
                if (arrivedAtCmd)
                {
                    ResetUnstuckTracker(member);
                    bot.Sprint(false);
                    bot.Mover?.Stop();
                }
                else
                {
                    UpdateActiveMoveStuckTracker(member, now);
                    if (TryAutoUnstuckIfNeeded(member, member.Commander.Position, now))
                        return;
                    if (now >= member.NextMoveCommandTime)
                    {
                        member.NextMoveCommandTime = now + 0.5f;
                        bool medUsing = bot.Medecine?.Using == true;
                        IssueReliableBotMove(bot, member.Commander.Position, true, !medShooting && !medUsing);
                    }
                }
                return;
            }
            // Hold and Move stay anchored within the outer regroup boundary.
            // Unreachable waypoints are still clamped by TryAutoUnstuckIfNeeded.

            if (member.Order == EchelonOrder.HoldPosition || member.Order == EchelonOrder.MoveToPoint)
            {
                Vector3 anchor = member.Order == EchelonOrder.HoldPosition ? member.HoldAnchor : member.TacticalWaypoint;
                float distToAnchor = Vector3.Distance(member.Player.Position, anchor);
                float moveThreshold = member.WaypointAnchorReached ? 2.45f : 1.75f;
                if (distToAnchor > moveThreshold)
                {
                    member.WaypointAnchorReached = false;
                    try { bot.DoorOpener?.UpdateDoorInteractionStatus(); } catch { }
                    var engage = TickEchelonCombatEngagement(member, isMoving: true);
                    bool recentlyShooting = OwnsAimPosture(engage) || (now - member.LastCombatEngageTime) < 0.75f;

                    UpdateActiveMoveStuckTracker(member, now);
                    if (TryAutoUnstuckIfNeeded(member, anchor, now))
                        return;
                    if (now >= member.NextMoveCommandTime)
                    {
                        member.NextMoveCommandTime = now + 0.40f;
                        bool medUsing = bot.Medecine?.Using == true;
                        bool mirrorPosture = ShouldMirrorCommander(member);
                        bool quiet = member.HoldFire && distToAnchor < 14f && (!mirrorPosture || member.Commander.Physical?.Sprinting != true);
                        bool shouldSprint = !medUsing && !quiet && !recentlyShooting && distToAnchor > 5.0f;
                        float pose = quiet && mirrorPosture && member.Commander.PoseLevel < 0.55f ? 0.35f : 1f;
                        float speed = quiet ? 0.78f : 1f;
                        IssueReliableBotMove(bot, anchor, true, shouldSprint, pose, speed);
                    }
                    if (engage == EchelonEngageState.None)
                    {
                        try
                        {
                            if (!member.Cycle.OwnsAttention(Time.frameCount))
                                bot.Steering?.LookToMovingDirection();
                        }
                        catch { }
                    }
                }
                else
                {
                    member.WaypointAnchorReached = true;
                    ResetUnstuckTracker(member);
                    bot.Sprint(false, false);
                    bot.Mover?.Stop();
                    var engage = TickEchelonCombatEngagement(member, isMoving: false);
                    if (OwnsAimPosture(engage))
                    {
                        bot.SetPose(0.95f);
                    }
                    else if (engage == EchelonEngageState.WatchingThreat)
                    {
                        bot.SetPose(bot.Memory?.GoalEnemy?.IsVisible == true ? 1f : 0.65f);
                    }
                    else
                    {
                        SyncStealthOrIdlePose(bot, member, defaultPose: 0.85f);
                        if (member.HasSniperPriorityZone && member.SniperPriorityZonePoint.sqrMagnitude > 0.01f)
                        {
                            // Silently hold sightline over the assigned Priority Attack Zone (never shoot at empty air!)
                            Vector3 toZone = (member.SniperPriorityZonePoint + Vector3.up * 1.15f) - (bot.Position + Vector3.up * 1.35f);
                            Vector3 flatZone = new Vector3(toZone.x, 0f, toZone.z);
                            if (flatZone.sqrMagnitude > 0.01f)
                            {
                                float zoneScan = 10f * Mathf.Sin(now * 0.55f + member.Seat);
                                Vector3 aimed = Quaternion.Euler(0f, zoneScan, 0f) * toZone.normalized;
                                bot.Steering?.LookToDirection(aimed);
                            }
                            else
                            {
                                bot.Steering?.LookToPoint(member.SniperPriorityZonePoint + Vector3.up * 1.15f);
                            }
                        }
                        else if (member.Lock == EchelonLock.SniperOverwatch)
                        {
                            if (member.OverwatchSweepAligned && ActiveSweepMode != EchelonSweepMode.None && ActiveSweepCenter.sqrMagnitude > 0.01f)
                            {
                                Vector3 toSweep = ActiveSweepCenter - bot.Position;
                                toSweep.y = 0f;
                                if (toSweep.sqrMagnitude > 0.01f)
                                {
                                    float scan = 20f * Mathf.Sin(now * 0.65f + member.Seat);
                                    bot.Steering?.LookToDirection(Quaternion.Euler(0f, scan, 0f) * toSweep.normalized);
                                }
                            }
                            else
                            {
                                // Directionless 360-degree full panoramic Sniper Overwatch sweep
                                float yaw = (now * 36f + member.Seat * 90f) % 360f;
                                bot.Steering?.LookToDirection(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
                            }
                        }
                        else
                        {
                            if (member.AnchorWatchDirection.sqrMagnitude <= 0.01f)
                            {
                                Vector3 fwd = member.Player.LookDirection;
                                fwd.y = 0f;
                                if (fwd.sqrMagnitude <= 0.01f) fwd = member.Commander.LookDirection;
                                fwd.y = 0f;
                                member.AnchorWatchDirection = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
                            }
                            Vector3 watchDir = member.AnchorWatchDirection;
                            float scan = 18f * Mathf.Sin(now * 0.65f + member.Seat);
                            bot.Steering?.LookToDirection(Quaternion.Euler(0f, scan, 0f) * watchDir);
                        }
                        TryOutOfCombatSelfCare(bot);
                    }
                }
                return;
            }

            // Keep AreaSweep Dolls on their own sweep/hold behavior even when EchelonHoldFireLayer (155)
            // preempts EchelonSweepLayer (39) under HoldFire/ReturnFire, instead of pulling them into Follow.
            if (member.Order == EchelonOrder.AreaSweep && !isUrgentOverride)
            {
                if (CanWalkSweep(member))
                {
                    AdvanceSweep(member);
                }
                else
                {
                    ResetUnstuckTracker(member);
                    bot.Sprint(false, false);
                    bot.Mover?.Stop();
                    SyncStealthOrIdlePose(bot, member, defaultPose: 0.85f);
                }
                return;
            }

            bool mirrorCommander = ShouldMirrorCommander(member);
            float assaultCmdLimit = Mathf.Max(40f, member.OrderedDistance + 22f);
            bool assaultCmdRecall = member.Order == EchelonOrder.PushAssault &&
                                    member.AssaultPerimeterRecallActive &&
                                    (member.AssaultSlot - member.Commander.Position).sqrMagnitude > (assaultCmdLimit - 8f) * (assaultCmdLimit - 8f);
            bool assault = member.Order == EchelonOrder.PushAssault && now < member.AssaultObjectiveUntil && !assaultCmdRecall;
            bool atSlot = assault && AtAssaultSlot(member);
            if (atSlot) member.AssaultPointReached = true;

            Vector3 botPos = member.Player.Position;
            Vector3 cmdPos = member.Commander.Position;
            float distToCmd = Vector3.Distance(botPos, cmdPos);

            Vector3 toBot = botPos - cmdPos;
            toBot.y = 0f;
            Vector3 cmdLook = member.Commander.LookDirection;
            cmdLook.y = 0f;
            float cmdLookSq = cmdLook.sqrMagnitude;
            Vector3 cmdLookNorm = cmdLookSq > 0.001f ? (cmdLook / Mathf.Sqrt(cmdLookSq)) : Vector3.forward;

            var role = RoleOf(member);
            bool isDefender = role == EchelonRole.Defender;
            bool isMedic = role == EchelonRole.Medic;
            bool follow = IsFreeFollow(member, now);
            bool pursuit = follow && distToCmd > (member.PursuingCommander ? 10f : 14f);
            // This decides formation only. Check the current combat result in
            // openRun below, after this frame's engagement has been evaluated.
            bool inCombatOrAds = IsCommanderAimingOrInFirefight(member, now, pursuit);

            // Only trigger muzzle-clear sidestep when a following Doll actually stands inside the Commander's tight front cone;
            // short cooldown prevents ping-ponging across the sightline when the player tracks a moving target.
            bool insideMuzzleCone = mirrorCommander && !assault &&
                                    distToCmd > 0.45f && distToCmd < 5.6f && toBot.sqrMagnitude > 0.05f && cmdLookSq > 0.01f &&
                                    Vector3.Angle(cmdLookNorm, toBot) < 22f;
            bool blockingMuzzle = insideMuzzleCone && (now - member.LastMuzzleSidestepAt) >= 0.45f;

            // P0-1: Cache & stagger formation NavMesh resolution so 4 escort Dolls NEVER trigger up to 100
            // synchronous NavMesh.CalculatePath + Linecast + CheckCapsule calls per frame!
            if (formationComputeFrame != Time.frameCount)
            {
                formationComputeFrame = Time.frameCount;
                formationComputesThisFrame = 0;
            }
            bool orderChanged = !member.HasCachedFormationGoal ||
                                member.LastFormationOrder != member.Order ||
                                (member.Order == EchelonOrder.PushAssault && (member.AssaultObjectivePoint - member.LastFormationAssaultPoint).sqrMagnitude > 0.25f);
            // Standing over the backpack prompt is not an instruction to
            // dodge the player. Moving, firing, aiming and threats take priority.
            if (follow && member.BackpackPromptUntil > Time.unscaledTime &&
                !isUrgentOverride && !inCombatOrAds && distToCmd <= 2.95f &&
                member.Commander.Velocity.sqrMagnitude <= 0.25f &&
                !(Gfl2Cast.Is<Player.FirearmController>(member.Commander.HandsController, out var firearm) && firearm.IsTriggerPressed))
            {
                if (bot.Mover?.HasPathAndNoComplete == true)
                {
                    bot.Sprint(false, false);
                    bot.Mover.Stop();
                }
                member.FollowingDeparture = false;
                member.ClosingFormationGap = false;
                member.FollowProgress = default;
                ResetUnstuckTracker(member);
                return;
            }
            if (!follow) member.FollowProgress = default;
            bool pullingAway = follow && CommanderPullingAway(member, toBot, distToCmd);
            if (!follow || pursuit || orderChanged) member.WaitingForFollowSlot = false;
            if (member.WaitingForFollowSlot && now < member.NextFormationComputeTime)
                blockingMuzzle = false;
            if (!follow || pursuit || orderChanged || inCombatOrAds
                )
                member.FollowingDeparture = false;
            bool startingMove = follow && !pursuit && !orderChanged && !inCombatOrAds &&
                                !member.FollowingDeparture && StartingFollowMove(member, toBot);
            if (pursuit != member.PursuingCommander)
            {
                member.PursuingCommander = pursuit;
                member.NextMoveCommandTime = now;
                orderChanged = true;
            }

            // Decouple Follow formation from in-place camera rotation!
            // Defender & Medic stay rock-steady in flank/rear cover while Commander aims, peeks, or fights in place;
            // formation only refreshes on genuine Commander travel beyond role-specific displacement hysteresis.
            float cmdMoveThresh = member.Order == EchelonOrder.Follow
                ? (isMedic ? 4.5f : (isDefender ? (inCombatOrAds ? 4.4f : 3.0f) : 2.2f))
                : 0.75f;
            if ((pullingAway || member.FollowingDeparture) && !pursuit) cmdMoveThresh = 1.25f;
            bool cmdMovedEnough = (cmdPos - member.LastFormationCmdPos).sqrMagnitude >= cmdMoveThresh * cmdMoveThresh;
            bool recentMuzzleEscape = (now - member.LastMuzzleSidestepAt) < 1.35f &&
                                      member.HasCachedFormationGoal &&
                                      (botPos - member.CachedFormationGoal).sqrMagnitude > 1.2f * 1.2f;
            bool combatStationaryHold = member.Order == EchelonOrder.Follow &&
                                        !pullingAway &&
                                        !isUrgentOverride &&
                                        !insideMuzzleCone &&
                                        !recentMuzzleEscape &&
                                        !orderChanged &&
                                        inCombatOrAds &&
                                        ((isDefender && distToCmd >= 2.0f && distToCmd <= 9.5f) ||
                                         (isMedic && distToCmd <= 10.5f));

            bool dueForRefresh = !assault && !combatStationaryHold && now >= member.NextFormationComputeTime &&
                                 (blockingMuzzle || cmdMovedEnough || isUrgentOverride);
            if (pursuit || member.WaitingForFollowSlot) dueForRefresh = now >= member.NextFormationComputeTime;
            // A new muzzle obstruction invalidates the cached destination, even during a normal refresh cooldown.
            else if (startingMove || (follow && blockingMuzzle)) dueForRefresh = true;
            bool mustComputeNow = orderChanged || (dueForRefresh && (blockingMuzzle || isUrgentOverride || formationComputesThisFrame < 1));

            Vector3 goal;
            if (assault)
            {
                goal = member.AssaultSlot;
                member.HasCachedFormationGoal = false;
            }
            else if (mustComputeNow)
            {
                formationComputesThisFrame++;
                if (pursuit)
                {
                    UpdateCommanderFormationHeading(member.Commander, cmdLookNorm);
                    goal = FollowRunTarget(cmdPos, botPos);
                }
                else
                    goal = ComputeFormationPoint(member, sidestepFromMuzzle: blockingMuzzle);
                if (blockingMuzzle)
                    member.LastMuzzleSidestepAt = now;
                member.CachedFormationGoal = goal;
                member.HasCachedFormationGoal = true;
                member.LastFormationCmdPos = cmdPos;
                member.LastFormationCmdLook = cmdLookNorm;
                member.LastFormationOrder = member.Order;
                member.LastFormationAssaultPoint = member.AssaultObjectivePoint;
                // Stagger seats slightly (0.45s + seat*0.05s) so the 4 Dolls naturally spread across frames
                member.NextFormationComputeTime = now + (blockingMuzzle ? 0.45f : (0.45f + (member.Seat & 3) * 0.05f));
                if (startingMove)
                {
                    member.FollowingDeparture = true;
                    member.NextMoveCommandTime = now;
                }
                if ((pullingAway || member.FollowingDeparture) && !pursuit && !member.HoldFire)
                    member.NextFormationComputeTime = now + 0.24f + (member.Seat & 3) * 0.025f;
            }
            else if (combatStationaryHold)
            {
                goal = botPos;
            }
            else
            {
                goal = member.CachedFormationGoal;
            }

            if (follow && member.WaitingForFollowSlot)
            {
                // A blocked escape is a stop, not a request to run into the wall every tick.
                if (mustComputeNow) member.NextFormationComputeTime = now + 0.85f + (member.Seat & 3) * 0.05f;
                goal = botPos;
                blockingMuzzle = recentMuzzleEscape = false;
            }
            float distToGoal = Vector3.Distance(botPos, goal);
            float followMoveDeadzone = isMedic ? 3.0f : (isDefender ? 2.4f : 1.85f);
            float urgentMoveDeadzone = (isMedic || isDefender) ? 1.50f : 1.15f;
            if (pursuit) followMoveDeadzone = urgentMoveDeadzone = 2.6f;
            else if (member.FollowingDeparture) followMoveDeadzone = 1f;
            else if (pullingAway) followMoveDeadzone = urgentMoveDeadzone;
            var travel = member.Commander.Velocity;
            travel.y = 0f;
            // Automatic recall lasts down to 7.5 m during travel. At 10 m the
            // chase hands movement to rolling formation, including on that layer.
            bool automaticRecall = member.LeashRecallActive && now >= member.UrgentRegroupUntil &&
                !member.AssaultPerimeterRecallActive && !member.HoldFire && !member.ReturnFire;
            bool rolling = follow && !pursuit && (!isUrgentOverride || automaticRecall) &&
                !member.WaitingForFollowSlot && !inCombatOrAds && !insideMuzzleCone && !recentMuzzleEscape &&
                travel.sqrMagnitude >= 0.4f * 0.4f &&
                (member.FollowingDeparture || distToGoal > followMoveDeadzone);
            if (rolling)
            {
                // Keep following through a cached endpoint while the leader is travelling.
                if (!member.FollowingDeparture) member.NextMoveCommandTime = now;
                member.FollowingDeparture = true;
            }
            else member.ClosingFormationGap = false;

            // The nearest walkable edge can be right under the Doll while the
            // Commander is tens of metres away. Keep measuring the gap at that edge.
            bool waitingAtEdge = pursuit && distToGoal <= 2.6f;
            if (waitingAtEdge && mustComputeNow && TryAutoUnstuckIfNeeded(member, cmdPos, now)) return;

            if (assault ? !atSlot : (!combatStationaryHold && (
                rolling ||
                distToGoal > followMoveDeadzone || blockingMuzzle || recentMuzzleEscape || (isUrgentOverride && distToGoal > urgentMoveDeadzone))))
            {
                try { bot.DoorOpener?.UpdateDoorInteractionStatus(); } catch { }
                var engage = TickEchelonCombatEngagement(member, isMoving: true);
                bool recentlyShooting = OwnsAimPosture(engage) || (now - member.LastCombatEngageTime) < 0.75f;

                if (distToGoal > 2.6f)
                {
                    UpdateActiveMoveStuckTracker(member, now);
                    if (TryAutoUnstuckIfNeeded(member, assault ? goal : cmdPos, now))
                        return;
                }
                else
                {
                    if (!waitingAtEdge)
                        ResetUnstuckTracker(member);
                }

                bool openRun = !member.HoldFire && !member.ReturnFire &&
                    !blockingMuzzle && !recentMuzzleEscape && !inCombatOrAds && !recentlyShooting &&
                    engage == EchelonEngageState.None;
                bool freePursuit = pursuit && openRun && (!isUrgentOverride || member.LeashRecallActive ||
                    now < member.UrgentRegroupUntil);
                bool rollingRun = rolling && openRun && distToCmd > 6f;
                if (!freePursuit && !rollingRun) member.FollowProgress.Sprint.Active = false;
                else if (now < member.NextMoveCommandTime)
                    CheckPursuitSprint(member, now, false);
                if (now >= member.NextMoveCommandTime || blockingMuzzle)
                {
                    member.NextMoveCommandTime = now + (blockingMuzzle ? 0.22f : 0.40f);
                    if (assault && RecoverBlockedAssault(member, now, recentlyShooting || IsMemberBusyWithGrenade(member) ||
                        bot.DoorOpener?.Interacting == true)) return;
                    bool medUsing = bot.Medecine?.Using == true;
                    bool breachSprint = member.Order == EchelonOrder.PushAssault && now < member.AssaultObjectiveUntil && !member.AssaultPointReached && distToGoal > 3.8f;
                    bool cmdSprinting = mirrorCommander && !assault && member.Commander.Physical?.Sprinting == true;
                    bool stealthFollow = mirrorCommander && !assault && member.HoldFire && !isUrgentOverride && distToCmd < 16f && !cmdSprinting;
                    bool shouldSprint = !medUsing && !stealthFollow && !recentlyShooting && (isUrgentOverride || breachSprint || distToGoal > 6.5f || cmdSprinting);
                    if (assault && distToGoal <= 5f) shouldSprint = false;
                    if (!medUsing && bot.BotLay != null && bot.BotLay.IsLay && (shouldSprint || distToGoal > 2.2f))
                    {
                        try { bot.BotLay.IsLay = false; } catch { }
                    }
                    float pose = stealthFollow ? Mathf.Clamp(member.Commander.PoseLevel, 0.12f, 1f) : 1f;
                    float speed = stealthFollow ? Mathf.Clamp(member.Commander.Speed, 0.45f, 1f) : 1f;
                    if (follow && !recentlyShooting && !medUsing && !stealthFollow && !blockingMuzzle &&
                        TryLocalTraversal(member, cmdPos, now))
                    {
                        member.FollowProgress.Sprint.Active = false;
                        return;
                    }
                    if (rolling && !medUsing && !recentlyShooting && engage == EchelonEngageState.None)
                    {
                        goal = RollingDestination(member, goal, travel, cmdLookNorm, now, out var pace);
                        if (!stealthFollow) speed = pace;
                        shouldSprint |= member.ClosingFormationGap;
                        if (rollingRun && shouldSprint) speed = 1f;
                    }
                    bool allowPursuitReuse = freePursuit && shouldSprint;
                    bool followLeg = pursuit && !recentlyShooting && !blockingMuzzle && !recentMuzzleEscape &&
                        !member.HoldFire && !member.ReturnFire && engage == EchelonEngageState.None;
                    IssueReliableBotMoveCore(bot, goal, false, shouldSprint, pose, speed, allowPursuitReuse, followLeg,
                        rollingLeg: rollingRun && shouldSprint && !medUsing);
                }
                if (engage == EchelonEngageState.None)
                {
                    try
                    {
                        if (!member.Cycle.OwnsAttention(Time.frameCount))
                            bot.Steering?.LookToMovingDirection();
                    }
                    catch { }
                }
            }
            else
            {
                member.FollowingDeparture = false;
                if (!waitingAtEdge)
                    ResetUnstuckTracker(member);
                // A broken pane can leave two disconnected edges even when the gap is clear.
                bool checkGap = waitingAtEdge && follow && !member.HoldFire &&
                    now - member.LastCombatEngageTime >= 0.75f && bot.Medecine?.Using != true;
                var engage = checkGap ? TickEchelonCombatEngagement(member, isMoving: false) : EchelonEngageState.None;
                if (checkGap && engage == EchelonEngageState.None && TryLocalTraversal(member, cmdPos, now)) return;
                bot.Sprint(false, false);
                bot.Mover?.Stop();
                if (!checkGap) engage = TickEchelonCombatEngagement(member, isMoving: false);
                if (OwnsAimPosture(engage))
                {
                    bot.SetPose(0.95f);
                }
                else if (engage == EchelonEngageState.WatchingThreat)
                {
                    bot.SetPose(bot.Memory?.GoalEnemy?.IsVisible == true ? 1f : 0.65f);
                }
                else
                {
                    SyncStealthOrIdlePose(bot, member, defaultPose: 1.0f);
                    Vector3 idleLook = mirrorCommander && !assault
                        ? member.Commander.LookDirection
                        : (member.AnchorWatchDirection.sqrMagnitude > 0.01f ? member.AnchorWatchDirection : member.Player.LookDirection);
                    bot.Steering?.LookToDirection(idleLook);
                    TryOutOfCombatSelfCare(bot);
                }
            }
        }

        /// <summary>
        /// True only when a Doll is actively following the Commander without an independent order
        /// (HoldPosition, MoveToPoint, PushAssault, AreaSweep) or lock (SniperOverwatch, GuardSniper).
        /// Assigned/anchored Dolls must not mirror the Commander's crouch, prone, sprint, stealth speed, or camera rotation.
        /// </summary>
        public static bool ShouldMirrorCommander(EchelonMemberState member)
        {
            return member != null &&
                   member.Lock == EchelonLock.None &&
                   member.Order == EchelonOrder.Follow;
        }

        private static void SyncStealthOrIdlePose(BotOwner bot, EchelonMemberState member, float defaultPose)
        {
            if (bot == null || member == null) return;
            try
            {
                if (!ShouldMirrorCommander(member) || member.Commander == null)
                {
                    if (bot.Medecine?.Using != true && bot.BotLay != null && bot.BotLay.IsLay)
                        bot.BotLay.IsLay = false;
                    // Garrisoned Dolls (HoldPosition / MoveToPoint, incl. sniper/guard locks)
                    // stay standing at defaultPose even under HoldFire; other independent orders
                    // hold a steady pose driven solely by their own HoldFire state, never
                    // bobbing up/down when the Commander crouches, stands, or goes prone.
                    bool keepStanding = member.Order == EchelonOrder.HoldPosition || member.Order == EchelonOrder.MoveToPoint;
                    bot.SetPose(!keepStanding && member.HoldFire ? Mathf.Min(defaultPose, 0.6f) : defaultPose);
                    return;
                }
                bool cmdProne = member.Commander.IsInPronePose;
                if (member.HoldFire)
                {
                    if (cmdProne)
                    {
                        // BotLay.TryLay() rejects going prone when HaveEnemy==false (IF_NO_ENEMY==false on PMCs);
                        // BotLay.IsLay setter directly drives Mover.DoProne(true) safely when CanProne is true.
                        if (bot.BotLay != null && !bot.BotLay.IsLay &&
                            (bot.BotLay.CanProne || member.Player?.MovementContext?.CanProne == true))
                            bot.BotLay.IsLay = true;
                        bot.SetPose(0f);
                        return;
                    }
                    if (bot.BotLay != null && bot.BotLay.IsLay)
                        bot.BotLay.IsLay = false;
                    bot.SetPose(Mathf.Clamp(member.Commander.PoseLevel, 0.12f, 0.85f));
                    return;
                }

                if (bot.BotLay != null && bot.BotLay.IsLay)
                    bot.BotLay.IsLay = false;
                float desiredPose = member.Commander.PoseLevel < 0.45f ? Mathf.Clamp(member.Commander.PoseLevel, 0.15f, 0.45f) : defaultPose;
                bot.SetPose(desiredPose);
            }
            catch { }
        }

        private static void UpdateActiveMoveStuckTracker(EchelonMemberState member, float now)
        {
            Vector3 pos = member.Player.Position;
            if (member.ActiveMoveStuckSince < 0f)
            {
                member.ActiveMoveProgressPos = pos;
                member.ActiveMoveStuckSince = now;
                return;
            }
            if ((pos - member.ActiveMoveProgressPos).sqrMagnitude > 0.55f)
            {
                member.ActiveMoveProgressPos = pos;
                member.ActiveMoveStuckSince = now;
            }
        }

        private static readonly EBodyPart[] SelfCareParts =
        {
            EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg
        };
        private static readonly Dictionary<int, float> selfCareNextPromoteByBot = new Dictionary<int, float>();
        private static readonly Dictionary<int, int> selfCarePendingPromoteSeqByBot = new Dictionary<int, int>();
        private static readonly Dictionary<int, float> selfCarePendingPromoteAtByBot = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> selfCareSupplyCheckedAtByBot = new Dictionary<int, float>();
        private static int selfCarePromoteSeqCounter;
        private const float PromotePendingTimeoutSec = 10.0f;
        private const float SupplyCheckValidSec = 5.0f;

        public static bool IsMedPromotionPending(BotOwner bot)
        {
            if (bot == null) return false;
            int botId = bot.Id;
            if (!selfCarePendingPromoteSeqByBot.ContainsKey(botId)) return false;
            if (selfCarePendingPromoteAtByBot.TryGetValue(botId, out float startedAt) &&
                (Time.unscaledTime - startedAt) < PromotePendingTimeoutSec)
                return true;
            selfCarePendingPromoteSeqByBot.Remove(botId);
            selfCarePendingPromoteAtByBot.Remove(botId);
            return false;
        }

        private static bool IsMedInventoryTemporarilyBlocked(BotOwner bot)
        {
            if (bot == null) return true;
            if (TryGetMemberByBot(bot, out var member) && member != null && member.IsBagOpenByCommander) return true;
            var ic = bot.GetPlayer?.InventoryController;
            return ic == null || ic.Locked;
        }

        internal static void ResetHeavyBleedSupplyCheck(BotOwner bot)
        {
            if (bot == null) return;
            selfCareSupplyCheckedAtByBot.Remove(bot.Id);
            selfCareNextPromoteByBot.Remove(bot.Id);
        }

        /// <summary>
        /// Ensures a Lv.3+ support_medic's self-triage fallback does not burn a field-care charge before
        /// quick-slots are refreshed and any promotable backpack heavy-bleed MedKit finishes moving.
        /// Returns true if fallback should be deferred (med found, promotion pending/submitted, or inventory temporarily blocked).
        /// </summary>
        public static bool TryDeferSelfTriageForMedSupply(BotOwner bot)
        {
            if (bot == null || bot.Medecine == null) return true;
            var aid = bot.Medecine.FirstAid;
            if (HasUsableHeavyBleedMedKit(aid)) return true;
            if (IsMedPromotionPending(bot)) return true;
            int botId = bot.Id;
            float nowU = Time.unscaledTime;
            if (selfCareSupplyCheckedAtByBot.TryGetValue(botId, out float checkedAt) &&
                (nowU - checkedAt) < SupplyCheckValidSec)
                return false;
            if (IsMedInventoryTemporarilyBlocked(bot)) return true;

            try { bot.Medecine.RefreshCurMeds(); } catch { }
            if (HasUsableHeavyBleedMedKit(aid)) return true;
            if (PromoteBackpackMedsToQuickSlots(bot, requireHeavyBleed: true)) return true;

            selfCareSupplyCheckedAtByBot[botId] = nowU;
            selfCareNextPromoteByBot[botId] = nowU + SupplyCheckValidSec;
            return false;
        }

        public static bool CanMedKitCureHeavyBleed(Meds med)
        {
            if (!Gfl2Cast.Is<MedKit>(med)) return false;
            var hec = med.GetItemComponent<HealthEffectsComponent>();
            if (hec?.DamageEffects == null || !hec.DamageEffects.TryGetValue(EDamageEffectType.HeavyBleeding, out var spec))
                return false;
            var kit = med.MedKitComponent;
            if (kit == null) return false;
            float cost = spec.Cost > 0 ? spec.Cost : 1f;
            return kit.HpResource >= cost;
        }

        public static bool HasUsableHeavyBleedMedKit(BotFirstAid aid)
        {
            if (aid == null) return false;
            if (CanMedKitCureHeavyBleed(aid.CurUsingMeds)) return true;
            var list = aid._medsList;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
                if (CanMedKitCureHeavyBleed(list[i])) return true;
            return false;
        }

        private static bool TrySelectHeavyBleedMedKit(BotFirstAid aid)
        {
            if (aid == null) return false;
            var list = aid._medsList;
            var curMedUsing = aid.CurUsingMeds;
            if (CanMedKitCureHeavyBleed(curMedUsing))
            {
                if (list != null && list.Count > 1 && !Gfl2Ref.Same(list[0], curMedUsing))
                {
                    int curIdx = list.IndexOf(curMedUsing);
                    if (curIdx > 0)
                    {
                        list[curIdx] = list[0];
                        list[0] = curMedUsing;
                    }
                }
                return true;
            }
            if (list == null) return false;
            Meds best = null;
            int bestIdx = -1;
            float bestHp = -1f;
            for (int i = 0; i < list.Count; i++)
            {
                var cand = list[i];
                if (!CanMedKitCureHeavyBleed(cand)) continue;
                float hp = cand.MedKitComponent != null ? cand.MedKitComponent.HpResource : 0f;
                if (hp > bestHp) { bestHp = hp; best = cand; bestIdx = i; }
            }
            if (best == null) return false;
            if (bestIdx > 0)
            {
                list[bestIdx] = list[0];
                list[0] = best;
            }
            aid.CurUsingMeds = best;
            return true;
        }

        internal static bool PromoteBackpackMedsToQuickSlots(BotOwner bot, bool requireHeavyBleed = false)
        {
            if (bot == null || bot.Medecine?.Using == true) return false;
            if (IsMedPromotionPending(bot)) return false;
            if (TryGetMemberByBot(bot, out var member) && member != null && member.IsBagOpenByCommander) return false;
            var player = bot.GetPlayer;
            if (player == null) return false;
            var eq = player.Equipment;
            var ic = player.InventoryController;
            if (eq == null || ic == null || ic.Locked) return false;
            var bp = Gfl2Cast.As<CompoundItem>(eq.GetSlot(EquipmentSlot.Backpack)?.ContainedItem);
            if (bp?.Grids == null) return false;

            var targets = new List<CompoundItem>(2);
            if (Gfl2Cast.Is<CompoundItem>(eq.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem, out var rig)) targets.Add(rig);
            if (Gfl2Cast.Is<CompoundItem>(eq.GetSlot(EquipmentSlot.Pockets)?.ContainedItem, out var pockets)) targets.Add(pockets);
            if (targets.Count == 0) return false;

            var candidates = new List<MedKit>();
            bool blockPersistentPack = member != null && !member.AllowPackAiSelfUse;
            foreach (var g in bp.Grids)
            {
                if (g?.Items == null) continue;
                foreach (var it in g.Items)
                {
                    if (!Gfl2Cast.Is<MedKit>(it, out var mk) || mk.MedKitComponent == null || mk.MedKitComponent.HpResource < 1f) continue;
                    if (blockPersistentPack && member.PersistentPackItemIds.Contains(mk.Id)) continue;
                    if (requireHeavyBleed && !CanMedKitCureHeavyBleed(mk)) continue;
                    candidates.Add(mk);
                }
            }
            if (candidates.Count == 0) return false;

            // Prefer heavy-bleed-capable MedKits first, then highest HpResource; try in order so a 2x2 Grizzly
            // that does not fit in remaining cells never blocks a 1x1 AFAK/IFAK that does.
            candidates.Sort((a, b) =>
            {
                bool aHb = CanMedKitCureHeavyBleed(a);
                bool bHb = CanMedKitCureHeavyBleed(b);
                if (aHb != bHb) return bHb.CompareTo(aHb);
                float aHp = a.MedKitComponent != null ? a.MedKitComponent.HpResource : 0f;
                float bHp = b.MedKitComponent != null ? b.MedKitComponent.HpResource : 0f;
                return bHp.CompareTo(aHp);
            });

            // Move at most one MedKit per call so async transactions never race for the same cell.
            for (int i = 0; i < candidates.Count; i++)
            {
                var candItem = candidates[i];
                var res = ItemManipulator.QuickFindAppropriatePlace(
                    candItem, ic, WardrobeIl2CppCompat.ToIl2CppList(targets).Cast<Il2CppSystem.Collections.Generic.IEnumerable<CompoundItem>>(), ItemManipulator.EMoveItemOrder.PrioritizeTargetsOrder, simulate: true);
                if (res.Failed || res.Value == null) continue;

                // Record pending token BEFORE submitting so synchronous callbacks and cross-caller races are handled safely.
                int botId = bot.Id;
                int seq = ++selfCarePromoteSeqCounter;
                selfCarePendingPromoteSeqByBot[botId] = seq;
                selfCarePendingPromoteAtByBot[botId] = Time.unscaledTime;
                string promotedId = candItem.Id;
                try
                {
                    ic.TryRunNetworkTransaction(res, op =>
                    {
                        try
                        {
                            bool ok = op != null && op.Succeed;
                            if (ok)
                            {
                                if (member != null && !string.IsNullOrEmpty(promotedId))
                                    member.PromotedFromBackpackItemIds.Add(promotedId);
                                bool safeToRefresh = bot != null && bot.GetPlayer != null &&
                                    bot.HealthController?.IsAlive == true &&
                                    bot.Medecine != null && !bot.Medecine.Using &&
                                    !(TryGetMemberByBot(bot, out var mNow) && mNow != null && mNow.IsBagOpenByCommander);
                                if (safeToRefresh)
                                {
                                    bot.Medecine.RefreshCurMeds();
                                    LogSelfCareBlockedThrottled(bot, "promote_bp_succeeded", bot.GetPlayer?.ActiveHealthController);
                                }
                                else
                                {
                                    // Defer refresh to next safe self-care tick instead of touching meds mid-use or while bag is open.
                                    selfCareNextPromoteByBot.Remove(botId);
                                    selfCareSupplyCheckedAtByBot.Remove(botId);
                                }
                            }
                            else
                            {
                                selfCareSupplyCheckedAtByBot[botId] = Time.unscaledTime;
                                if (bot != null)
                                    LogSelfCareBlockedThrottled(bot, "promote_bp_failed", bot.GetPlayer?.ActiveHealthController);
                            }
                        }
                        catch { }
                        finally
                        {
                            if (selfCarePendingPromoteSeqByBot.TryGetValue(botId, out int cur) && cur == seq)
                            {
                                selfCarePendingPromoteSeqByBot.Remove(botId);
                                selfCarePendingPromoteAtByBot.Remove(botId);
                            }
                        }
                    });
                    return true;
                }
                catch
                {
                    if (selfCarePendingPromoteSeqByBot.TryGetValue(botId, out int cur) && cur == seq)
                    {
                        selfCarePendingPromoteSeqByBot.Remove(botId);
                        selfCarePendingPromoteAtByBot.Remove(botId);
                    }
                    selfCareSupplyCheckedAtByBot[botId] = Time.unscaledTime;
                    return false;
                }
            }
            return false;
        }

        private static bool HasBleedingOnPart(ActiveHealthController ahc, EBodyPart part)
        {
            return ahc != null &&
                   (ahc.FindActiveEffect<IHeavyBleeding>(part) != null ||
                    ahc.FindActiveEffect<ILightBleeding>(part) != null);
        }

        private static bool HasAnyActiveHeavyBleeding(ActiveHealthController ahc)
        {
            if (ahc == null) return false;
            if (ahc.FindActiveEffect<IHeavyBleeding>(EBodyPart.Common) != null) return true;
            for (int i = 0; i < SelfCareParts.Length; i++)
                if (ahc.FindActiveEffect<IHeavyBleeding>(SelfCareParts[i]) != null) return true;
            return false;
        }

        static partial void LogSelfCareBlockedThrottled(BotOwner bot, string reason, ActiveHealthController ahc);

        private static void TryOutOfCombatSelfCare(BotOwner bot)
        {
            try
            {
                var ahc = bot.GetPlayer?.ActiveHealthController;
                bool heavyBleed = HasAnyActiveHeavyBleeding(ahc);
                if (!heavyBleed)
                    selfCareSupplyCheckedAtByBot.Remove(bot.Id);

                bool heavyBleedOnly = false;
                if (bot.Memory != null && (bot.Memory.HaveEnemy || bot.Memory.IsUnderFire))
                {
                    bool safeForBleed = false;
                    if (heavyBleed && !bot.Memory.IsUnderFire)
                    {
                        var ge = bot.Memory.GoalEnemy;
                        safeForBleed = ge == null || (!ge.IsVisible && (ge.Distance > 24f || (Time.time - ge.TimeLastSeen) > 4.0f));
                    }
                    if (!safeForBleed)
                    {
                        if (heavyBleed)
                            LogSelfCareBlockedThrottled(bot, "blocked_combat", ahc);
                        return;
                    }
                    heavyBleedOnly = true;
                }

                // Keep energy & hydration topped up so Dolls never suffer exhaustion debuffs in long raids
                if (!heavyBleedOnly && ahc != null)
                {
                    try
                    {
                        if (ahc.Energy.Current < 75f) ahc.ChangeEnergy(100f);
                        if (ahc.Hydration.Current < 75f) ahc.ChangeHydration(100f);
                    }
                    catch { }
                }

                if (bot.Medecine != null && !bot.Medecine.Using)
                {
                    var aid = bot.Medecine.FirstAid;
                    var surg = bot.Medecine.SurgicalKit;
                    // The IL2CPP getter boxes a fresh Nullable on every read, even for None.
                    // Reuse only across the adjacent null check on the raid thread. Read
                    // again after HasValue and each native health call can change the target.
                    var selectedPart = aid?._bodyPartToHeal;
                    if (selectedPart != null &&
                        (EchelonRaidManager.OnRaidThread ? selectedPart : aid._bodyPartToHeal).HasValue && ahc != null &&
                        ahc.IsBodyPartDestroyed(aid._bodyPartToHeal.Value) && !HasBleedingOnPart(ahc, aid._bodyPartToHeal.Value))
                    {
                        aid._bodyPartToHeal = null;
                        aid.FindDamagedPart();
                    }
                    else if (heavyBleed && aid != null && aid._bodyPartToHeal == null && !aid.Have2Do)
                    {
                        aid.FindDamagedPart();
                    }

                    bool hasHbMed = true;
                    if (heavyBleed && aid != null)
                    {
                        hasHbMed = TrySelectHeavyBleedMedKit(aid);
                        if (!hasHbMed)
                        {
                            if (IsMedPromotionPending(bot))
                            {
                                LogSelfCareBlockedThrottled(bot, "promote_bp_pending", ahc);
                                return;
                            }
                            float nowU = Time.unscaledTime;
                            if (!selfCareNextPromoteByBot.TryGetValue(bot.Id, out float nextP) || nowU >= nextP)
                            {
                                if (IsMedInventoryTemporarilyBlocked(bot))
                                {
                                    // Temporary lock or open backpack: retry shortly instead of burning the full 5s cooldown.
                                    selfCareNextPromoteByBot[bot.Id] = nowU + 0.5f;
                                    LogSelfCareBlockedThrottled(bot, "promote_bp_deferred", ahc);
                                    return;
                                }
                                bot.Medecine.RefreshCurMeds();
                                hasHbMed = TrySelectHeavyBleedMedKit(aid);
                                if (!hasHbMed)
                                {
                                    if (PromoteBackpackMedsToQuickSlots(bot, requireHeavyBleed: true))
                                    {
                                        // Do not re-select on the same frame as an async submit; wait for callback refresh next tick.
                                        LogSelfCareBlockedThrottled(bot, "promote_bp_submitted", ahc);
                                        return;
                                    }
                                    selfCareSupplyCheckedAtByBot[bot.Id] = nowU;
                                    selfCareNextPromoteByBot[bot.Id] = nowU + SupplyCheckValidSec;
                                }
                            }
                        }
                    }

                    bool triedAid = false;
                    // Stop active heavy bleeding BEFORE field surgery (and avoid calling FirstAid on a depleted MedKit
                    // whose HpResource is below the heavy-bleed cost, which otherwise stalls in a 30s Using loop).
                    if (heavyBleed && hasHbMed && aid?.Have2Do == true)
                    {
                        triedAid = true;
                        aid.TryApplyToCurrentPart();
                        if (bot.Medecine.Using) return;
                    }
                    if (heavyBleed && !bot.Medecine.Using)
                    {
                        LogSelfCareBlockedThrottled(bot, !hasHbMed ? "aid_no_hb_med" : (triedAid ? "aid_not_started" : "aid_no_work"), ahc);
                        if (heavyBleedOnly) return;
                    }
                    if (heavyBleedOnly) return;
                    if (!heavyBleed && surg?.HaveWork == true)
                    {
                        surg.ApplyToCurrentPart();
                        if (bot.Medecine.Using) return;
                    }
                    if (!triedAid && !heavyBleed && aid?.Have2Do == true)
                    {
                        triedAid = true;
                        aid.TryApplyToCurrentPart();
                        if (bot.Medecine.Using) return;
                    }
                }
                else if (bot.Medecine != null && bot.Medecine.Using && heavyBleed)
                {
                    LogSelfCareBlockedThrottled(bot, "aid_using", ahc);
                }

                if (heavyBleedOnly) return;

                if (bot.WeaponManager?.Reload != null && !bot.WeaponManager.Reload.Reloading)
                {
                    int cur = bot.WeaponManager.Reload.BulletCount;
                    int max = bot.WeaponManager.Reload.MaxBulletCount;
                    if (max > 0 && cur < max * 0.65f && bot.WeaponManager.Reload.CanReload(false))
                        bot.WeaponManager.Reload.Reload();
                }
            }
            catch
            {
            }
        }
    }
}
