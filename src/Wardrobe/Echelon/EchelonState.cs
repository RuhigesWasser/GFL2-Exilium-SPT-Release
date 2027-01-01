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
        public float NextDoorCheck;
        internal float MedsIdleSince = -1f;
        public bool ReturnFire;
        public bool HoldFire;
        public Vector3 HoldAnchor;
        public Vector3 TacticalWaypoint;
        public Queue<Vector3> SweepRoute;
        public float SweepNodeUntil;
        internal float SweepLastWalkAt;
        internal string SweepPauseReason;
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
        internal string LastHeadRollEnemyId = "";
        internal float LastHeadRollAt = -99f;
        internal bool LastHeadRollWantHead;
        public float LastRescueSmokeAt = -99f;
        internal float NextRescueSmokeAttempt;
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
        internal FollowCombatStep CombatStep;
        internal readonly EchelonFeedback416 Feedback = new EchelonFeedback416();
        internal readonly EscortIntent416 Intent = new EscortIntent416();
        internal int FollowContactFrame = -1;
        internal bool FollowContact;
        public bool AssaultPerimeterRecallActive;
        public float LastCombatEngageTime = -99f;
        internal float NextFireWaitLog;
        internal float CqbSightStartTime = -1f;
        internal string CqbSightEnemyId = "";
        internal bool FriendlyBlocked;
        public bool TrackingFireTarget(string id) => !FriendlyBlocked && !string.IsNullOrEmpty(id) && CqbSightEnemyId == id;
        internal float NextEmptyReloadAttempt;
        internal float NextReloadWarning;
        public Player ReportedHostile;
        public Vector3 ReportedPosition;
        public float ReportValidUntil;
        public bool IsBagOpenByCommander;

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
        public float LastTeleportTime = -99f;
        public float NextStealthRelocateRetryTime;
        public float GrenadeBusyUntil = -1f;
        public float GrenadeAnimUntil = -1f;
        public float LastBigBrainPollTime = -99f;
        public float SpawnedAtUnscaledTime = -99f;
        public float PostSpawnAnchorUntil = -99f;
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
        public string CurrentReviverProfileId = "";
        public float ReviveChannelStartTime = -1f;
        public float ReAggroHostilesAt = -1f;

        public bool HasUrgentRescueTask;
        public Player RescueTargetPlayer;
        public bool IsPrimaryRescuer;
        public Vector3 RescueLastProgressPos;
        public float RescueStuckSince;
        internal float LastHostileHitAt = float.NegativeInfinity;
        internal float RescueRetryAt;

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
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string> cachedEquipmentIdStrings =
            new System.Runtime.CompilerServices.ConditionalWeakTable<object, string>();
        private static readonly List<EchelonMemberState> aliveDefendersCache = new List<EchelonMemberState>(4);
        private static int aliveDefendersFrame = -1;
        private static readonly MethodInfo CloneCategoryMethod =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        internal static T CopyCategory<T>(T category) where T : class =>
            category == null ? null : (T)CloneCategoryMethod.Invoke(category, null);
        private static readonly FieldInfo BotSettingsFileField =
            typeof(BotSettings).GetField("_fileSettings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo BotCurrentFileField =
            typeof(BotCurrentSettings).GetField("_fileSettings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BotSettings, BotSettingsComponents> privateBotFileSettings =
            new System.Runtime.CompilerServices.ConditionalWeakTable<BotSettings, BotSettingsComponents>();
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
            if (privateBotFileSettings.TryGetValue(settings, out var existing) && existing != null)
            {
                try
                {
                    if (!ReferenceEquals(settings.FileSettings, existing))
                        BotSettingsFileField?.SetValue(settings, existing);
                    if (settings.Current != null && BotCurrentFileField != null &&
                        !ReferenceEquals(BotCurrentFileField.GetValue(settings.Current), existing))
                    {
                        BotCurrentFileField.SetValue(settings.Current, existing);
                    }
                    bool ok = ReferenceEquals(settings.FileSettings, existing) &&
                              (settings.Current == null ||
                               (BotCurrentFileField != null && ReferenceEquals(BotCurrentFileField.GetValue(settings.Current), existing)));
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
                        (orig.Core == null || (copy.Core != null && !ReferenceEquals(copy.Core, orig.Core))) &&
                        (orig.Look == null || (copy.Look != null && !ReferenceEquals(copy.Look, orig.Look))) &&
                        (orig.Mind == null || (copy.Mind != null && !ReferenceEquals(copy.Mind, orig.Mind))) &&
                        (orig.Aiming == null || (copy.Aiming != null && !ReferenceEquals(copy.Aiming, orig.Aiming))) &&
                        (orig.Shoot == null || (copy.Shoot != null && !ReferenceEquals(copy.Shoot, orig.Shoot))) &&
                        (orig.Scattering == null || (copy.Scattering != null && !ReferenceEquals(copy.Scattering, orig.Scattering))) &&
                        (orig.Move == null || (copy.Move != null && !ReferenceEquals(copy.Move, orig.Move))) &&
                        (orig.Grenade == null || (copy.Grenade != null && !ReferenceEquals(copy.Grenade, orig.Grenade))) &&
                        (orig.Cover == null || (copy.Cover != null && !ReferenceEquals(copy.Cover, orig.Cover))) &&
                        (orig.Patrol == null || (copy.Patrol != null && !ReferenceEquals(copy.Patrol, orig.Patrol))) &&
                        (orig.Hearing == null || (copy.Hearing != null && !ReferenceEquals(copy.Hearing, orig.Hearing))) &&
                        (orig.Lay == null || (copy.Lay != null && !ReferenceEquals(copy.Lay, orig.Lay))) &&
                        (orig.Boss == null || (copy.Boss != null && !ReferenceEquals(copy.Boss, orig.Boss))) &&
                        (orig.Change == null || (copy.Change != null && !ReferenceEquals(copy.Change, orig.Change)));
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
                            currentOk = ReferenceEquals(BotCurrentFileField.GetValue(settings.Current), copy);
                        }
                    }
                    if (!ReferenceEquals(settings.FileSettings, copy) || !currentOk)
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
                    privateBotFileSettings.Remove(settings);
                    privateBotFileSettings.Add(settings, copy);
                    if (orig.Aiming != null && copy.Aiming != null)
                    {
                        try
                        {
                            var aimingTypes = bot.AimingManager?._aimingTypes;
                            if (aimingTypes != null)
                            {
                                foreach (var candidate in aimingTypes.Values)
                                {
                                    if (candidate is BotAimingData solver &&
                                        ReferenceEquals(solver._owner, bot) &&
                                        ReferenceEquals(solver._settings, settings) &&
                                        ReferenceEquals(solver.AimingSettings, orig.Aiming))
                                    {
                                        solver.AimingSettings = copy.Aiming;
                                    }
                                }
                            }
                        }
                        catch { }
                    }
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
        public static event Action<EchelonMemberState> OnMedicRemoteStim;
        public static float CommanderLastHitTime = -99f;
        internal static void NotifyRegroup(BotOwner bot) => OnRegroup?.Invoke(bot);
        internal static void NotifyStealthEntered(BotOwner bot) => OnStealthEntered?.Invoke(bot);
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
            try { member.BotOwner?.ShootData?.EndShoot(); } catch { }
            CancelIntent416(member);
            ClearTacticalAndCombatOrders(member);
            try { OnMemberDowned?.Invoke(member); } catch { }
        }

        internal static void NotifyCommanderDowned()
        {
            try { OnCommanderDowned?.Invoke(); } catch { }
        }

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
        public static Func<EchelonMemberState, float, EnemyInfo> SainFiringTarget { get; set; }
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
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, DefenderChoice> defenderChoices =
            new System.Runtime.CompilerServices.ConditionalWeakTable<BotOwner, DefenderChoice>();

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
            if (!(IsEchelonProfile(original.Person.ProfileId) || ReferenceEquals(original.Person, activeList[0].Commander)))
                return original;

            bool useSainVision = SainSeesDefender != null;
            bool origVisible = useSainVision
                ? SainSeesDefender.Invoke(bot, original.Person.ProfileId)
                : SainVisible416(bot, original);

            if (TryGetMember(original.Person.ProfileId, out var origMember) &&
                origMember.IsAlive && !origMember.IsDowned &&
                RoleOf(origMember) == EchelonRole.Defender && origVisible)
            {
                return original;
            }

            // CQB self-defense protection: never force an enemy to turn away from a visible <=8m threat.
            if (origVisible && original.Distance <= 8.0f)
                return original;

            var infos = bot.EnemiesController?.EnemyInfos;
            if (infos == null) return original;

            float maxAllowedDist = 30.0f;
            if (origVisible)
                maxAllowedDist = Mathf.Min(maxAllowedDist, original.Distance + 10.0f);

            float now = Time.time;
            var choice = defenderChoices.GetOrCreateValue(bot);
            EnemyInfo stickyCandidate = null;
            EnemyInfo nearest = null;
            EchelonMemberState selected = null;
            for (int i = 0; i < defenders.Count; i++)
            {
                var m = defenders[i];
                if (m == null || !m.IsAlive || m.IsDowned || m.Player == null ||
                    !infos.TryGetValue(m.Player, out var candidate) || candidate == null)
                    continue;
                if (candidate.Distance > maxAllowedDist) continue;
                bool visibleToEnemy = useSainVision
                    ? SainSeesDefender.Invoke(bot, m.ProfileId)
                    : SainVisible416(bot, candidate);
                if (!visibleToEnemy) continue;
                if (ReferenceEquals(choice.Member, m))
                    stickyCandidate = candidate;
                if (nearest == null || candidate.Distance < nearest.Distance)
                {
                    nearest = candidate;
                    selected = m;
                }
            }

            if (stickyCandidate != null)
            {
                if (now < choice.SwitchCooldownUntil || ReferenceEquals(choice.Member, selected))
                    return stickyCandidate;
            }

            if (nearest == null)
            {
                if (choice.Member != null)
                {
                    choice.Member = null;
                    choice.SwitchCooldownUntil = now + 1.5f;
                }
                return original;
            }

            if (now < choice.SwitchCooldownUntil)
                return original;

            if (!ReferenceEquals(choice.Member, selected))
            {
                choice.Member = selected;
                choice.SwitchCooldownUntil = now + 1.5f;
            }
            return nearest;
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
        /// Explicit HoldFire is absolute. Only ReturnFire yields on a personal close threat or a casualty.
        /// Exclude sniper range checks here
        /// so a distant `GoalEnemy` never hijacks a Weapons-Free Sniper into the stealth layer above SAIN!
        /// </summary>
        public static bool ShouldEnforceHoldFireLayer(EchelonMemberState member)
        {
            if (member == null || !member.IsAlive || member.IsDowned)
                return false;

            if (member.HoldFire) return true;
            if (!member.ReturnFire || Time.time - LastSquadHitTime <= 8f)
                return false;

            // Under ReturnFire, personally taking fire unlocks counter-fire immediately;
            // deployed SniperOverwatch reloading/healing yields Layer 155 so SAIN self-preservation can run.
            if (member.ReturnFire)
            {
                if (member.BotOwner?.Memory?.IsUnderFire == true)
                    return false;
                if (IsOverwatchActive(member) &&
                    (member.BotOwner?.WeaponManager?._currentWeaponInfo?.Reload?.Reloading == true ||
                     member.BotOwner?.Medecine?.Using == true))
                {
                    return false;
                }
            }

            if (AnyMemberDowned())
                return false;

            try
            {
                const float unlockDist = 8f;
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
            if (member == null) return false;
            if (!member.IsAlive || member.IsDowned) return true;

            if (member.HoldFire || member.IsBagOpenByCommander || member.HasUrgentRescueTask && member.IsPrimaryRescuer ||
                EmergencyRegroup416(member)) return true;
            if (!EscortFixActive416 && RoleOf(member) == EchelonRole.Sniper &&
                member.BotOwner?.Memory?.GoalEnemy?.Distance > SniperRange(member))
                return true;

            return ShouldEnforceHoldFireLayer(member);
        }

        public static int GetWallBlockerMask()
        {
            if (cachedWallMask < 0)
            {
                int m = LayerMask.GetMask("HighPolyWithTerrainCollider", "LowPolyCollider", "Terrain", "DoorLowPolyCollider");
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
            if (member == null || !ClaimAction416(member)) return;
            if (member.Intent.Search || member.Intent.Contact != null || member.CombatStep.Active)
                CancelIntent416(member);
            if (member.IsPrimaryRescuer)
            {
                try { member.BotOwner?.ShootData?.EndShoot(); } catch { }
            }
            ExecuteRescueLogicHook?.Invoke(member);
        }

        public static void ClearRaidState()
        {
            ResetEscortFixCache416();
            Gfl2.ExiliumProgression.Client.ExiliumCombatEngine.ResetRaid();
            EchelonSquadBrain416.Reset();
            CommanderLastHitTime = -99f;
            LastSquadHitTime = float.NegativeInfinity;
            byProfileId.Clear();
            preSpawnSeatByProfile.Clear();
            preSpawnSeatByEquipment.Clear();
            activeList.Clear();
            aliveDefendersCache.Clear();
            aliveDefendersFrame = -1;
            IsSpawningEscort = false;
            RosterVersion++;
            selfCareDiagNextLogByBot.Clear();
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
            OnRaidStateCleared?.Invoke();
        }

        internal static void NotePreparedEscortSeat416(string profileId, int seat)
        {
            if (!string.IsNullOrEmpty(profileId) && seat > 0)
                preSpawnSeatByProfile[profileId] = seat;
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
            foreach (var old in activeList)
            {
                if (ReferenceEquals(old, state) || (old.Seat != state.Seat && old.ProfileId != state.ProfileId)) continue;
                CancelIntent416(old);
                DemoRoleSkills.Forget(old);
                byProfileId.Remove(old.ProfileId);
                preSpawnSeatByProfile.Remove(old.ProfileId);
                if (!string.IsNullOrEmpty(old.EquipmentId)) preSpawnSeatByEquipment.Remove(old.EquipmentId);
            }
            byProfileId[state.ProfileId] = state;
            preSpawnSeatByProfile[state.ProfileId] = state.Seat;
            if (!string.IsNullOrEmpty(state.EquipmentId))
                preSpawnSeatByEquipment[state.EquipmentId] = state.Seat;

            activeList.RemoveAll(m => m.ProfileId == state.ProfileId || m.Seat == state.Seat);
            activeList.Add(state);
            activeList.Sort((a, b) => a.Seat.CompareTo(b.Seat));
            aliveDefendersFrame = -1;
            RosterVersion++;
        }

        public static int RosterVersion { get; private set; }
        public static bool IsSpawningEscort { get; internal set; }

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
                if (ReferenceEquals(m.BotOwner, bot))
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
            if (!string.IsNullOrEmpty(profileId) && preSpawnSeatByProfile.TryGetValue(profileId, out seat))
                return true;
            if (!string.IsNullOrEmpty(equipmentId) && preSpawnSeatByEquipment.TryGetValue(equipmentId, out seat))
                return true;
            seat = 0;
            return false;
        }

        private static string GetCachedEquipmentId(IPlayer candidate)
        {
            var eq = candidate?.PlayerBody?.Equipment;
            if (eq == null) return null;
            if (cachedEquipmentIdStrings.TryGetValue(eq, out var idStr))
                return idStr;
            idStr = eq.Id.ToString();
            cachedEquipmentIdStrings.Remove(eq);
            cachedEquipmentIdStrings.Add(eq, idStr);
            return idStr;
        }

        public static bool IsProtectedFriendly(IPlayer candidate)
        {
            if (candidate == null) return false;
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (gw?.MainPlayer != null && ReferenceEquals(candidate, gw.MainPlayer))
                return true;
            string pid = candidate.ProfileId;
            if (IsEchelonProfile(pid))
                return true;
            if (!candidate.IsAI)
                return true;
            var app = DestroyerAppearance.Instance;
            if (app != null && app.IsFriendlyActor(pid, GetCachedEquipmentId(candidate), candidate as Player))
                return true;
            return false;
        }

        public static bool IsForbiddenNeutralTarget(IPlayer candidate)
        {
            if (candidate == null) return false;
            if (IsProtectedFriendly(candidate)) return true;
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
            if (!ReferenceEquals(btrBot, null) && btrBot != null && ReferenceEquals(btrBot, bot))
                return true;
            return bot.Profile?.Info?.Settings?.Role == WildSpawnType.shooterBTR;
        }

        public static bool IsBtrGroup(BotsGroup group)
        {
            if (group == null) return false;
            var btrBot = EFT.Vehicle.BtrController.Instance?.BotShooterBtr;
            if (!ReferenceEquals(btrBot, null) && btrBot != null && ReferenceEquals(btrBot.BotsGroup, group))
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
            if (gw?.MainPlayer != null && ReferenceEquals(player, gw.MainPlayer))
                return IsCommanderDowned;
            return TryGetMember(player.ProfileId, out var m) && m.IsDowned;
        }

        private static Vector3[] sharedPathCorners = new Vector3[64];

        private static float MeasurePathLength(NavMeshPath path)
        {
            if (path == null) return float.MaxValue;
            int count = path.GetCornersNonAlloc(sharedPathCorners);
            if (count >= sharedPathCorners.Length)
            {
                var full = path.corners;
                if (full == null || full.Length < 2) return 0f;
                if (full.Length > sharedPathCorners.Length && full.Length <= 512)
                    sharedPathCorners = new Vector3[full.Length + 16];
                float fullLen = 0f;
                for (int i = 1; i < full.Length; i++)
                    fullLen += Vector3.Distance(full[i - 1], full[i]);
                return fullLen;
            }
            if (count < 2) return 0f;
            float len = 0f;
            for (int i = 1; i < count; i++)
                len += Vector3.Distance(sharedPathCorners[i - 1], sharedPathCorners[i]);
            return len;
        }

        internal static Vector3 FindHoldCover(BotOwner bot, Vector3 waypoint)
        {
            var points = bot?.Covers?.GetClosePoints(waypoint, 3f);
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

        private static bool IsCandidateSafeAndReachable(Vector3 anchorNav, Vector3 rawCandidate, float sampleRadius, float maxPathMultiple, out Vector3 safeNavPos)
        {
            safeNavPos = anchorNav;
            if (!NavMesh.SamplePosition(rawCandidate, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
                return false;

            // Reject snapping onto upper rafters / catwalks or basements across floors!
            if (Mathf.Abs(hit.position.y - anchorNav.y) > 1.35f)
                return false;

            int wallMask = EchelonTacticalSight.SolidMask;
            Vector3 eyeAnchor = anchorNav + Vector3.up * 0.95f;
            Vector3 eyeCand = hit.position + Vector3.up * 0.95f;
            if ((eyeCand - eyeAnchor).sqrMagnitude > 0.04f &&
                Physics.Linecast(eyeAnchor, eyeCand, wallMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            // Reject points embedded inside brick walls, doorframes, lockers, crates, or oxygen tanks!
            if (Physics.CheckCapsule(
                    hit.position + Vector3.up * 0.48f,
                    hit.position + Vector3.up * 1.38f,
                    0.26f,
                    wallMask,
                    QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            // Verify a genuine, short, unbroken NavMesh walk path back to anchorNav!
            sharedNavPath.ClearCorners();
            RaidPerfProfiler.AddNavPath();
            if (!NavMesh.CalculatePath(hit.position, anchorNav, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete)
            {
                return false;
            }

            float directDist = Vector3.Distance(hit.position, anchorNav);
            float pathLen = MeasurePathLength(sharedNavPath);
            if (pathLen > Mathf.Max(4.0f, directDist * maxPathMultiple + 1.2f))
                return false;

            safeNavPos = hit.position;
            return true;
        }

        /// <summary>
        /// Wall-proof, multi-floor-proof, capsule-verified NavMesh resolver used by initial raid spawn,
        /// corridor formation targets, emergency unstuck teleports, and rescue warps.
        /// Guarantees Dolls NEVER spawn inside walls or pace endlessly against sealed corridor partitions.
        /// </summary>
        public static Vector3 FindReachableTacticalNavPoint(
            Vector3 anchorPos,
            Vector3 referenceForward,
            float preferredAngleDeg,
            float preferredDist,
            float maxPathMultiple = 2.6f)
        {
            Vector3 fwd = referenceForward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            else fwd.Normalize();

            Vector3 anchorNav = anchorPos;
            if (NavMesh.SamplePosition(anchorPos, out NavMeshHit aHit, 2.4f, NavMesh.AllAreas) &&
                Mathf.Abs(aHit.position.y - anchorPos.y) <= 1.5f)
            {
                anchorNav = aHit.position;
            }

            // 1. Try the exact preferred tactical angle & distance first
            Vector3 prefDir = Quaternion.Euler(0f, preferredAngleDeg, 0f) * fwd;
            if (IsCandidateSafeAndReachable(anchorNav, anchorNav + prefDir * preferredDist, 1.55f, maxPathMultiple, out Vector3 bestPos))
                return bestPos;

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
                    if (IsCandidateSafeAndReachable(anchorNav, anchorNav + dir * rad, 1.15f, maxPathMultiple, out bestPos))
                        return bestPos;
                }
            }

            // 3. Ultimate fallback in ultra-tight doorway: Commander's own verified NavMesh spot
            return anchorNav;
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
                RaidPerfProfiler.AddNavPath();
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
                !NavMesh.Raycast(pos, slot, out _, NavMesh.AllAreas);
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
            EchelonRaidManager.NotificationManagerClass_Notify(m.Nickname + "：突击路线受阻，正在归队");
            return true;
        }

        private static bool HasAssaultPath(BotMover mover, Vector3 slot) =>
            mover != null && mover.HasPathAndNoComplete && mover.TargetPoint is Vector3 destination &&
            (destination - slot).sqrMagnitude <= 0.5f * 0.5f;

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

        private static bool IsCommanderAimingOrInFirefight(EchelonMemberState member, float now)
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
            if (member != null && (now - member.LastCombatEngageTime) <= 4.5f)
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
                Vector3 escapePt = FindReachableTacticalNavPoint(cmdPos, lookFwd, escapeSide * 84f, 3.9f, 2.4f);
                if (IsPointInsideFrontFiringCone(cmdPos, lookFwd, escapePt, 6.2f, 36f))
                    escapePt = FindReachableTacticalNavPoint(cmdPos, lookFwd, escapeSide * 118f, 3.8f, 2.4f);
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

            Vector3 resolved = FindReachableTacticalNavPoint(cmdPos, refFwd, angleDeg, dist, 2.6f);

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
                    resolved = FindReachableTacticalNavPoint(cmdPos, lookFwd, safeAngle, dist, 2.6f);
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

            private static void CompileFastDelegates(
                Type botCompType, Type actType, Type layerEnumType, Type botActionIface,
                Type toggleType, Type moverType, Type decisionType, Type enemyCtrlType, Type adsType)
            {
                try
                {
                    var pPid = Expression.Parameter(typeof(string), "pid");
                    var vComp = Expression.Variable(botCompType, "c");
                    var call = Expression.Call(getSainMethod, pPid, vComp);
                    var body = Expression.Block(
                        new[] { vComp },
                        Expression.Condition(call, Expression.Convert(vComp, typeof(object)), Expression.Constant(null, typeof(object))));
                    getSainFast = Expression.Lambda<Func<string, object>>(body, pPid).Compile();
                }
                catch { getSainFast = null; }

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
                    if (getSainMethod == null) return;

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

            private static object TryGetBotComponent(BotOwner bot)
            {
                if (!available || bot == null) return null;
                string pid = bot.ProfileId;
                if (string.IsNullOrEmpty(pid)) return null;
                if (getSainFast != null)
                {
                    try
                    {
                        object compFast = getSainFast(pid);
                        if (compFast == null) return null;
                        if (compFast is UnityEngine.Object uoFast && uoFast == null) return null;
                        return compFast;
                    }
                    catch
                    {
                        getSainFast = null;
                    }
                }
                args2[0] = pid;
                args2[1] = null;
                try
                {
                    object okObj = getSainMethod.Invoke(null, args2);
                    object comp = args2[1];
                    args2[0] = null;
                    args2[1] = null;
                    if (!(okObj is bool ok) || !ok || comp == null) return null;
                    if (comp is UnityEngine.Object uo && uo == null) return null;
                    return comp;
                }
                catch
                {
                    args2[0] = null;
                    args2[1] = null;
                    return null;
                }
            }

            internal static object ReadComponent416(BotOwner bot)
            {
                EnsureInitialized();
                return TryGetBotComponent(bot);
            }

            internal static bool HasComponent(BotOwner bot)
            {
                EnsureInitialized();
                return TryGetBotComponent(bot) != null;
            }

            public static bool ReleaseSainControl(BotOwner bot, bool onlyIfActive, bool resetDecisions, bool clearEnemy, bool dropAds)
            {
                EnsureInitialized();
                if (!available || bot == null) return false;
                try
                {
                    var comp = TryGetBotComponent(bot);
                    if (comp == null) return false;

                    var act = botActivationFast != null ? botActivationFast(comp) : botActivationProp.GetValue(comp, null);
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
                ResetDoorAndSprintBlock416(bot);
                var mover = bot.Mover;
                var player = bot.GetPlayer;
                if (mover == null || player == null) return;
                Vector3 pos = player.Position;
                float now = Time.time;
                mover.Pause = false;
                mover.PositionOnWayInner = pos;
                mover._prevLinkPos = pos;
                mover._prevSuccessLinkedFrom = pos;
                mover._lastGoodCastPoint = pos;
                mover._lastGoodCastPointTime = now;
                mover._prevPosLinkedTime = 0f;
                mover._lastTimePosChanged = now;
                mover.SetPlayerToNavMesh(pos);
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
            CancelIntent416(member);
            float now = Time.time;
            bool leftSweep = member.Order != EchelonOrder.AreaSweep && member.SweepRoute != null;
            if (leftSweep && member.SweepRoute.Count > 0)
                Rendering.Plugin.Log?.LogInfo($"[Echelon/Sweep] t={now:F1} seat={member.Seat} cancelled by={member.Order} left={member.SweepRoute.Count}");
            if (member.Order != EchelonOrder.AreaSweep) member.SweepRoute = null;
            member.SweepObserverActive = false;
            ClearTacticalAndCombatOrders(member);
            ClearSniperPriorityZone(member);
            if (leftSweep) ReleaseSweepObserversIfFinished();
            member.MedicRequestedUntil = 0f;
            member.CommandIssuedTime = now;
            member.OrderedDistance = member.Commander == null ? 0f :
                member.Order == EchelonOrder.PushAssault ? Vector3.Distance(member.Commander.Position, member.AssaultObjectivePoint) :
                member.Order == EchelonOrder.MoveToPoint ? Vector3.Distance(member.Commander.Position, member.TacticalWaypoint) :
                member.Order == EchelonOrder.AreaSweep ? Vector3.Distance(member.Commander.Position, member.SweepOrigin) : 0f;
            member.LeashRecallActive = false;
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

            var bot = member.BotOwner;
            if (bot == null) return;

            bool clearedGoal = clearAllEnemies;
            try
            {
                if (clearAllEnemies)
                {
                    bot.ShootData?.EndShoot();
                    SetGoalEnemyScoped416(bot.Memory, null);
                }
                else if (clearDistantEnemy && bot.Memory?.GoalEnemy != null)
                {
                    var ge = bot.Memory.GoalEnemy;
                    if (!ge.IsVisible || ge.Distance > 16f)
                    {
                        SetGoalEnemyScoped416(bot.Memory, null);
                        clearedGoal = true;
                    }
                }
            }
            catch { }

            EnsureEchelonMovementAuthority(
                bot,
                forceResync: true,
                resetSainDecisions: true,
                clearSainEnemy: clearedGoal,
                dropSainAds: clearAllEnemies);
            try { bot.Mover?.Stop(); } catch { }
        }

        public static bool HasVanguardFollowContact(EchelonMemberState m)
        {
            if (!m.IsWeaponsFreeVanguardFollow(RoleOf(m)) || m.Commander == null || m.IsDowned || m.HasUrgentRescueTask ||
                m.IsBagOpenByCommander || m.LeashRecallActive || Time.time < m.UrgentRegroupUntil) return false;

            // Both BigBrain layers and SAIN's personality getter can poll several times in one frame.
            if (m.FollowContactFrame != Time.frameCount)
            {
                m.FollowContactFrame = Time.frameCount;
                m.FollowContact = HasActiveCloseThreat(m.BotOwner, m.Commander.Position, 20f, 3f, false) ||
                    SainHasNearbyContact?.Invoke(m) == true;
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
                        if (ei == null || !ei.IsVisible || ei.Distance > bestDist) continue;
                        if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                        best = ei;
                        bestDist = ei.Distance;
                    }
                }

                var sainThreat = SainTryFindCloseContact?.Invoke(member, visibleRadius, heardRadius);
                if (sainThreat != null && sainThreat.Person?.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(sainThreat.Person))
                {
                    if (best == null || (sainThreat.IsVisible && sainThreat.Distance < bestDist))
                        best = sainThreat;
                }

                if (best != null)
                {
                    if (bot.Memory != null)
                    {
                        var cur = bot.Memory.GoalEnemy;
                        if (cur == null ||
                            cur.Person?.HealthController?.IsAlive != true ||
                            (!cur.IsVisible && best.IsVisible) ||
                            cur.Distance > best.Distance + 3f)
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
                    float enemyDistToAnchor = Vector3.Distance(ge.CurrPosition, anchorPos);
                    if (ge.IsVisible && (ge.Distance <= 32f || enemyDistToAnchor <= maxAnchorDist + 10f))
                        return true;
                    if (ge.HaveSeen && (Time.time - ge.TimeLastSeen) <= maxSeenAge && enemyDistToAnchor <= maxAnchorDist)
                        return true;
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

            if ((member.CombatStep.Active || member.Intent.Contact != null || member.Intent.Search) &&
                (member.Order != EchelonOrder.Follow || member.HasUrgentRescueTask ||
                member.IsBagOpenByCommander || member.MedicRequestedUntil > Time.time || member.HoldFire ||
                member.CombatOrder != EchelonCombatOrderType.None)) CancelIntent416(member);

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
                                       HasActiveCloseThreat(member.BotOwner, member.Commander.Position, 18f, 3.0f, false));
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

            bool assigned = !EscortFixActive416 && member.Order == EchelonOrder.Follow && PlanFollow416(member, now);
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
                        member.AssaultPerimeterRecallActive = false;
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
                float leashOutPre = FollowLimit416(member, cmdMovingFast, assigned);
                float leashBackPre = cmdMovingFast ? 7.5f : 10.0f;
                if (distToCmd > leashOutPre) member.LeashRecallActive = true;
                else if (member.LeashRecallActive && distToCmd <= leashBackPre) member.LeashRecallActive = false;
            }
            else
            {
                member.LeashRecallActive = false;
                member.AssaultPerimeterRecallActive = false;
            }

            // Formation hysteresis is not a new order. Yield only if 125 can
            // actually run, and keep hard regroup and assault boundaries intact.
            if (!member.AssaultPerimeterRecallActive &&
                (!member.LeashRecallActive || member.Order == EchelonOrder.Follow && !EmergencyRegroup416(member)) &&
                ShouldRunCombatOrderLayer(member))
            {
                member.LeashRecallActive = false;
                return false;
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
                        member.BotOwner.WeaponManager?._currentWeaponInfo?.Reload?.Reloading == true ||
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
                        if (!HasActiveCloseThreat(member.BotOwner, member.AssaultObjectivePoint, 26f, 6.0f, false))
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

            if (assigned) return true;

            // Vanguard Weapons-Free follow yields to SAIN on local contact within follow leash.
            if (HasVanguardFollowContact(member)) return false;

            // Non-Vanguard follow discipline (D4 / Conflict 6):
            // Never chase or open fire freely at long range; ONLY yield brief defensive cover/return-fire
            // when personally under fire, Commander was just hit, or a hostile is in close contact (<=24m)
            // with 2.5s hysteresis so a target ducking behind a corner for 0.1s doesn't yank Dolls into the open!
            if (ShouldEnforceHoldFireLayer(member)) return true;
            var mem = member.BotOwner.Memory;
            if (mem == null) return true;
            // A stale under-fire flag with no live threat must not strand the squad.
            if (mem.IsUnderFire && mem.GoalEnemy?.Person?.HealthController?.IsAlive == true &&
                !IsForbiddenNeutralTarget(mem.GoalEnemy.Person) &&
                (mem.GoalEnemy.IsVisible || mem.GoalEnemy.HaveSeen && now - mem.GoalEnemy.TimeLastSeen <= 3f))
                return false;

            // Universal close CQB release for ALL roles (scans EnemyInfos + SAIN and syncs GoalEnemy)
            if (HasCloseCqbContact(member, cmdMovingFast ? 15f : 18f, 8f, out _)) return false;

            var goalEnemy = mem.GoalEnemy;
            bool closeContactWithHysteresis =
                goalEnemy != null &&
                goalEnemy.Person != null &&
                goalEnemy.Person.HealthController?.IsAlive == true &&
                !IsForbiddenNeutralTarget(goalEnemy.Person) &&
                goalEnemy.Distance <= (cmdMovingFast ? 18f : 24f) &&
                (goalEnemy.IsVisible || (goalEnemy.HaveSeen && (now - goalEnemy.TimeLastSeen) <= 2.5f));
            if (closeContactWithHysteresis) return false;

            if ((now - CommanderLastHitTime) <= 3.0f &&
                HasActiveCloseThreat(member.BotOwner, member.Commander.Position, 28f, 3.0f, false))
                return false;

            return true;
        }

        private enum EchelonEngageState
        {
            None = 0,
            WatchingThreat = 1,
            Shooting = 2,
            Aiming = 3
        }

        private static bool WeaponRaised(EchelonEngageState state) =>
            state == EchelonEngageState.Shooting || state == EchelonEngageState.Aiming;

        public static float OverwatchDistance(int tier) => EchelonOrders.SniperRange(tier, true);

        public static float SniperRange(EchelonMemberState member) =>
            EchelonOrders.SniperRange(RoleTier?.Invoke(member) ?? 1, IsOverwatchActive(member));

        // Keep a visible but obstructed contact as a fallback, behind clear shots in the same zone.
        private static bool BetterFiringLane(EnemyInfo candidate, EnemyInfo current) =>
            current == null || (candidate.CanShoot != current.CanShoot ? candidate.CanShoot : candidate.Distance < current.Distance);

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
                            if (ei == null || !ei.IsVisible || ei.Distance > cqbDist || !BetterFiringLane(ei, cqbSelf)) continue;
                            if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                            cqbSelf = ei;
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
                            if (ei == null || !ei.IsVisible || (!ei.CanShoot && ei.Distance > 14f) || ei.Distance > bestZoneDist) continue;
                            if (ei.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(ei.Person)) continue;
                            if (IsPointInsideSniperPriorityZone(member, ei.CurrPosition) && BetterFiringLane(ei, bestInZone))
                                bestInZone = ei;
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
                bool geValid = ge != null && ge.IsVisible && (ge.CanShoot || ge.Distance <= 12f) && ge.Distance <= maxDist &&
                               ge.Person != null && ge.Person.HealthController != null && ge.Person.HealthController.IsAlive &&
                               !IsForbiddenNeutralTarget(ge.Person);
                bool blocked = geValid && member?.FriendlyBlocked == true && member.CqbSightEnemyId == ge.Person.ProfileId;
                if (geValid && !blocked && ge.CanShoot && (!prioritizeSweepZone || IsPointInsideActiveSweepZone(ge.CurrPosition)))
                {
                    return ge;
                }

                var infos = bot.EnemiesController?.EnemyInfos;
                if (infos == null || infos.Count == 0) return geValid ? ge : null;

                EnemyInfo bestInSweep = null;
                EnemyInfo bestAny = geValid && !blocked ? ge : null;

                foreach (var kv in infos)
                {
                    var ei = kv.Value;
                    if (ei == null || !ei.IsVisible || (!ei.CanShoot && ei.Distance > 12f) || ei.Distance > maxDist)
                        continue;
                    if (ei.Person == null || ei.Person.HealthController == null || !ei.Person.HealthController.IsAlive)
                        continue;
                    if (IsForbiddenNeutralTarget(ei.Person))
                        continue;
                    // A friendly crossed the previous shot. Only switch to a clear alternative;
                    // otherwise keep aiming and let the normal muzzle check retry.
                    if (blocked)
                    {
                        if (ReferenceEquals(ei, ge) || !ei.CanShoot) continue;
                        var root = member.Player?.PlayerBones?.WeaponRoot;
                        var chest = ei.Person.PlayerBones?.Ribcage;
                        if (root == null || chest?.Original == null || bot.ShootData == null ||
                            !EchelonTacticalSight.Clear(root.position, chest.position) ||
                            bot.ShootData.CheckFriendlyFire(root.position, chest.position)) continue;
                    }
                    if (prioritizeSweepZone && IsPointInsideActiveSweepZone(ei.CurrPosition) && BetterFiringLane(ei, bestInSweep))
                        bestInSweep = ei;
                    if (BetterFiringLane(ei, bestAny))
                        bestAny = ei;
                }
                EnemyInfo bestFound = bestInSweep ?? bestAny ?? (blocked ? ge : null);
                if (bestFound == null && SainTryFindVisibleInZone != null && IsOverwatchActive(member))
                {
                    if (prioritizeSweepZone)
                        bestFound = SainTryFindVisibleInZone.Invoke(member, ActiveSweepCenter, ActiveSweepRadius, maxDist);
                    if (bestFound == null)
                        bestFound = SainTryFindVisibleInZone.Invoke(member, bot.Position, 0f, maxDist);
                }
                return bestFound;
            }
            catch
            {
                return null;
            }
        }

        private const float PostExitRadius = 2.45f;

        public static bool IsOverwatchActive(EchelonMemberState m) =>
            m != null && m.Lock == EchelonLock.SniperOverwatch && m.WaypointAnchorReached &&
            !m.HasUrgentRescueTask && !m.IsDowned && m.IsAlive &&
            (m.Player.Position - m.TacticalWaypoint).sqrMagnitude <= PostExitRadius * PostExitRadius;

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
            if (parts == null || !parts.TryGetValue(BodyPartType.head, out var head) || head?.CanShoot != true)
                return false;
            var vision = target._allPartsVision;
            if (vision == null || !vision.TryGetValue(BodyPartType.head, out var seen) || seen?.Visible != true)
                return false;
            point = head.Position;
            return point.sqrMagnitude > 0.01f;
        }

        private static bool TryCombatOrigins416(EchelonMemberState m, BotOwner bot, out Vector3 eye, out Vector3 muzzle)
        {
            eye = default;
            muzzle = default;
            if (m == null || bot == null) return false;
            Vector3 botPos = bot.Position;
            if (bot.LookSensor != null)
            {
                try
                {
                    Vector3 ssp = bot.LookSensor.ShootStartPos;
                    if (ValidPoint416(ssp) && (ssp - botPos).sqrMagnitude <= 9f)
                        eye = ssp;
                }
                catch { }
                if (!ValidPoint416(eye))
                {
                    Vector3 hp = bot.LookSensor.HeadPoint;
                    if (ValidPoint416(hp) && (hp - botPos).sqrMagnitude <= 9f)
                        eye = hp;
                }
            }
            if (!ValidPoint416(eye))
            {
                var headBone = m.Player?.PlayerBones?.Head;
                eye = headBone?.Original != null ? headBone.position : (botPos + Vector3.up * 1.45f);
            }
            if (m.Player?.HandsController is Player.FirearmController gun && gun.CurrentFireport?.Original != null)
            {
                Vector3 fp = gun.CurrentFireport.position;
                if (ValidPoint416(fp) && (fp - botPos).sqrMagnitude <= 9f)
                    muzzle = fp;
            }
            if (!ValidPoint416(muzzle) && bot.Fireport?.Original != null)
            {
                Vector3 bfp = bot.Fireport.position;
                if (ValidPoint416(bfp) && (bfp - botPos).sqrMagnitude <= 9f)
                    muzzle = bfp;
            }
            if (!ValidPoint416(muzzle))
            {
                var rootBone = m.Player?.PlayerBones?.WeaponRoot;
                muzzle = rootBone?.Original != null ? rootBone.position : (botPos + Vector3.up * 1.35f);
            }
            return ValidPoint416(eye) && ValidPoint416(muzzle);
        }

        private static bool TryVerifiedPart416(
            EchelonMemberState m,
            BotOwner bot,
            EnemyInfo target,
            BodyPartType key,
            Vector3 eye,
            Vector3 muzzle,
            bool refresh,
            bool requireMuzzleClear,
            out Vector3 point,
            out bool allyBlocked)
        {
            point = default;
            allyBlocked = false;
            if (bot?.ShootData == null || target == null || !target.IsVisible) return false;
            var parts = target._allParts;
            var visions = target._allPartsVision;
            if (parts == null || visions == null) return false;
            if (!visions.TryGetValue(key, out var vision) || vision == null || !vision.Visible) return false;
            if (!parts.TryGetValue(key, out var part) || part == null) return false;

            if (refresh && !part.CanShoot)
            {
                try { part.CheckCanShoot(bot, vision, true); }
                catch { return false; }
            }
            if (!target.IsVisible || !vision.Visible || !part.CanShoot) return false;

            Vector3 anchor = target.CurrPosition;
            Vector3 primary = part.Position;
            Vector3 offset;
            try { offset = part.GetPartPositionWithOffset(); }
            catch { offset = primary; }

            bool TestCandidate(Vector3 pt, bool nativeOffset, out bool blockedByAlly)
            {
                blockedByAlly = false;
                if (!ValidPoint416(pt) || !((pt - anchor).sqrMagnitude <= 3.25f * 3.25f)) return false;
                Vector3 allyOrigin = requireMuzzleClear ? muzzle : eye;
                if (bot.ShootData.CheckFriendlyFire(allyOrigin, pt) || AllyOnLine416(m, allyOrigin, pt))
                {
                    blockedByAlly = true;
                    return false;
                }
                if (requireMuzzleClear)
                {
                    if (!EchelonTacticalSight.Clear(muzzle, pt)) return false;
                    // When part.CanShoot is already verified by EFT on HighPolyWithTerrainMask and
                    // muzzle -> offset is clear, allow offset even if eye ray touches a composer/door edge.
                    if (!EchelonTacticalSight.Clear(eye, pt) && !nativeOffset) return false;
                    return true;
                }
                // Pass 2 (raise-weapon / aim-ready): let AimAndFire raise and align the barrel when
                // EFT already verified part.CanShoot; ClearMuzzle416 still gates the actual trigger pull.
                return EchelonTacticalSight.Clear(eye, pt) ||
                    (nativeOffset && !Physics.Linecast(eye, pt, LayersMaskController.HighPolyWithTerrainMask));
            }

            if (TestCandidate(primary, false, out bool a1))
            {
                point = primary;
                return true;
            }
            if (a1) allyBlocked = true;

            if ((offset - primary).sqrMagnitude > 0.0004f)
            {
                if (TestCandidate(offset, true, out bool a2))
                {
                    point = offset;
                    return true;
                }
                if (a2) allyBlocked = true;
            }
            else if (TestCandidate(primary, true, out bool a3))
            {
                point = primary;
                return true;
            }
            else if (a3)
            {
                allyBlocked = true;
            }

            return false;
        }

        internal static bool TrySelectVerifiedAimPoint416(
            EchelonMemberState m,
            EnemyInfo target,
            out Vector3 point,
            out string blockReason)
        {
            point = default;
            blockReason = "obstructed";
            var bot = m?.BotOwner;
            if (m == null || bot == null || target == null || !target.IsVisible) return false;

            int frame = Time.frameCount;
            var intent = m.Intent;
            if (intent.VerifiedAimFrame == frame && ReferenceEquals(intent.VerifiedAimTarget, target))
            {
                point = intent.VerifiedAimPoint;
                blockReason = intent.VerifiedAimBlockReason ?? "obstructed";
                return intent.VerifiedAimOk;
            }

            bool Cache(bool ok, Vector3 pt, string reason, out Vector3 outPt, out string outReason)
            {
                intent.VerifiedAimFrame = frame;
                intent.VerifiedAimTarget = target;
                intent.VerifiedAimPoint = pt;
                intent.VerifiedAimOk = ok;
                intent.VerifiedAimBlockReason = reason;
                outPt = pt;
                outReason = reason;
                return ok;
            }

            if (!TryCombatOrigins416(m, bot, out Vector3 eye, out Vector3 muzzle))
                return Cache(false, default, "obstructed", out point, out blockReason);

            float now = Time.time;
            bool refresh = false;
            if (!target.CanShoot && now >= intent.NextPartRefreshAt)
            {
                intent.NextPartRefreshAt = now + 0.06f;
                refresh = true;
            }

            bool wantHead = false;
            try
            {
                var role = RoleOf(m);
                int tier = RoleTier?.Invoke(m) ?? 1;
                bool deployed = IsOverwatchActive(m);
                float headChance = RoleHeadshotChance(role, tier, deployed);
                if (headChance > 0.001f)
                {
                    string enemyPid = target.Person?.ProfileId ?? "";
                    if (!string.Equals(m.LastHeadRollEnemyId, enemyPid, StringComparison.Ordinal) ||
                        (now - m.LastHeadRollAt) >= 1.2f)
                    {
                        m.LastHeadRollEnemyId = enemyPid;
                        m.LastHeadRollAt = now;
                        m.LastHeadRollWantHead = headChance >= 0.999f || UnityEngine.Random.value <= headChance;
                    }
                    wantHead = headChance >= 0.999f || m.LastHeadRollWantHead;
                }
            }
            catch { }

            bool anyAllyBlocked = false;
            bool SelectPass(bool requireMuzzleClear, out Vector3 chosenPt)
            {
                chosenPt = default;
                bool triedHead = false;
                bool TryKey(BodyPartType k, out Vector3 pt)
                {
                    if (TryVerifiedPart416(m, bot, target, k, eye, muzzle, refresh, requireMuzzleClear, out pt, out bool ab))
                        return true;
                    if (ab) anyAllyBlocked = true;
                    return false;
                }

                // 1. Headshot priority roll (preserves Lv3/Lv5 and role differences)
                if (wantHead)
                {
                    triedHead = true;
                    if (TryKey(BodyPartType.head, out chosenPt)) return true;
                }

                // 2. Exposed torso
                if (TryKey(BodyPartType.body, out chosenPt)) return true;

                // 3. Explicit visible-head fallback when torso is obstructed
                if (!triedHead && TryKey(BodyPartType.head, out chosenPt)) return true;

                // 4. Other visible shootable parts: LastPartToShoot first (avoids flicker), then remaining limbs
                BodyPartType? lastLimb = null;
                var lastPart = target.LastPartToShoot;
                if (lastPart != null)
                {
                    var lk = lastPart.BodyPartType;
                    if (lk == BodyPartType.leftArm || lk == BodyPartType.rightArm ||
                        lk == BodyPartType.leftLeg || lk == BodyPartType.rightLeg)
                    {
                        lastLimb = lk;
                        if (TryKey(lk, out chosenPt)) return true;
                    }
                }
                if (lastLimb != BodyPartType.leftArm && TryKey(BodyPartType.leftArm, out chosenPt)) return true;
                if (lastLimb != BodyPartType.rightArm && TryKey(BodyPartType.rightArm, out chosenPt)) return true;
                if (lastLimb != BodyPartType.leftLeg && TryKey(BodyPartType.leftLeg, out chosenPt)) return true;
                if (lastLimb != BodyPartType.rightLeg && TryKey(BodyPartType.rightLeg, out chosenPt)) return true;
                return false;
            }

            // Pass 1: prefer any visible shootable part with both sightline and muzzle immediately clear.
            if (SelectPass(true, out Vector3 pass1Pt))
                return Cache(true, pass1Pt, null, out point, out blockReason);

            // Pass 2: if a lowered/unturned barrel blocked Pass 1 while EFT confirms part.CanShoot,
            // allow AimAndFire to raise and align the weapon; ClearMuzzle416 still gates trigger pull.
            if (!anyAllyBlocked && SelectPass(false, out Vector3 pass2Pt))
                return Cache(true, pass2Pt, null, out point, out blockReason);

            return Cache(false, default, anyAllyBlocked ? "friendly-fire" : "obstructed", out point, out blockReason);
        }

        internal static Vector3 ResolveTrackingPoint416(EnemyInfo target)
        {
            Vector3 anchor = target.CurrPosition;
            try
            {
                Vector3 vis = target.GetVisiblePartToShoot();
                if (ValidPoint416(vis) && (vis - anchor).sqrMagnitude <= 3.25f * 3.25f)
                    return vis;
            }
            catch { }
            return anchor + Vector3.up * 1.25f;
        }

        private static Vector3 ResolveAimPointWithHeadPriority(EchelonMemberState member, EnemyInfo target)
        {
            try
            {
                var role = RoleOf(member);
                int tier = RoleTier?.Invoke(member) ?? 1;
                bool deployed = IsOverwatchActive(member);
                float headChance = RoleHeadshotChance(role, tier, deployed);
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

            // Preserve tiered head preference. When the torso is exposed, avoid
            // rerolling a different limb each frame and restarting EFT's aim solver.
            if (target.IsVisible && target.CanShoot && target._allPartsVision != null &&
                target._allPartsVision.TryGetValue(BodyPartType.body, out var seen) && seen?.Visible == true &&
                target._allParts != null && target._allParts.TryGetValue(BodyPartType.body, out var body) &&
                body?.CanShoot == true)
            {
                Vector3 center = body.Position;
                if (ValidPoint416(center) && (center - target.CurrPosition).sqrMagnitude <= 3.25f * 3.25f)
                {
                    // The visible sample may sit just above a railing. In that case
                    // let EFT choose the exposed offset instead of aiming into cover.
                    var bone = member.Player?.PlayerBones?.WeaponRoot;
                    if (bone != null && EchelonTacticalSight.Clear(bone.position, center)) return center;
                }
            }
            // Fall back to the native visible sample for partial cover.
            Vector3 vis = target.GetVisiblePartToShoot();
            if (vis.sqrMagnitude > 0.01f) return vis;
            Vector3 fallback = target.GetPartToShoot();
            return fallback.sqrMagnitude > 0.01f ? fallback : (target.CurrPosition + Vector3.up * 1.25f);
        }

        internal static int SecureAmmoCount(Player player)
        {
            var box = player?.Equipment?.GetSlot(EquipmentSlot.SecuredContainer)?.ContainedItem as CompoundItem;
            if (box == null) return 0;
            int rounds = 0;
            foreach (var item in box.GetAllItems())
                if (item is Ammo ammo) rounds += ammo.StackObjectsCount;
            return rounds;
        }

        // BotReload can submit a magazine fill and still return false on this tick.
        // Wait for the inventory transaction instead of submitting it again every frame.
        private static void ReloadEmptyWeapon(EchelonMemberState m, BotOwner bot)
        {
            var reload = bot.WeaponManager?._currentWeaponInfo?.Reload;
            if (reload == null || Time.time < m.NextEmptyReloadAttempt) return;
            m.NextEmptyReloadAttempt = Time.time + 0.5f;
            if (reload.Reloading)
            {
                reload.CheckReloadLongTime();
                return;
            }
            bot.ShootData?.EndShoot();
            if (reload.TryReload() || reload.Reloading || bot.WeaponManager?._currentWeaponInfo?.Reload != reload) return;
            if (!reload.NoAmmoForReloadCached)
                reload.TryUploadMagazine();
            if (reload.NoAmmoForReloadCached && Time.time >= m.NextReloadWarning)
            {
                m.NextReloadWarning = Time.time + 15f;
                Rendering.Plugin.Log?.LogWarning($"[Echelon/Reload] seat={m.Seat} no compatible loose ammo found, rounds={reload.BulletCount}, secure={SecureAmmoCount(m.Player)}, order={m.Order}");
            }
        }

        // EFT and SAIN both distinguish a newly accepted trigger press from a held burst.
        // Preserve the 18f `<` local assignment shape expected by third-party Combat.ExtendPointFire transpilers.
        private static EchelonEngageState AimAndFire(EchelonMemberState m, BotOwner bot, Vector3 aimPos,
            EnemyInfo target, bool allowPointFire = false, bool burstOn = true)
        {
            try
            {
                var shoot = bot.ShootData;
                var wm = bot.WeaponManager;
                var aiming = bot.AimingManager?.CurrentAiming;
                var mem = bot.Memory;
                float now = Time.time;
                bool pointFire = allowPointFire && target != null && target.Distance < 18f;
                if (shoot == null && wm == null && aiming == null && mem == null && now < 0f)
                    return EchelonEngageState.None;
                return FireChecked416(m, bot, aimPos, target, allowPointFire, burstOn, pointFire);
            }
            catch
            {
                try { bot.ShootData?.EndShoot(); } catch { }
                return EchelonEngageState.None;
            }
        }

        private static EchelonEngageState WaitingForFire(EchelonMemberState m, EnemyInfo target, string reason)
        {
            float now = Time.time;
            if (target != null && now >= m.NextFireWaitLog && now - m.LastCombatEngageTime > 1f &&
                (m.CombatOrder == EchelonCombatOrderType.FocusFire ||
                 (m.CqbSightStartTime > 0f && now - m.CqbSightStartTime >= 1f)))
            {
                m.NextFireWaitLog = now + 5f;
                Rendering.Plugin.Log?.LogDebug($"[Echelon/FireWait] seat={m.Seat} order={m.Order} combat={m.CombatOrder} reason={reason} distance={target.Distance:F1} canShoot={target.CanShoot}");
            }
            return EchelonEngageState.Aiming;
        }

        /// <summary>
        /// Allows Dolls under Echelon control (HoldPosition, MoveToPoint, SniperOverwatch, tight Follow leash, Assault transit)
        /// to accurately acquire, aim, watch angles, reload, and fire on visible threats without ever yielding
        /// leg control to SAIN's roaming/flanking layers.
        /// </summary>
        private static EchelonEngageState TickEchelonCombatEngagement(EchelonMemberState member, bool isMoving)
        {
            var bot = member?.BotOwner;
            if (bot == null) return EchelonEngageState.None;

            if (ShouldEnforceHoldFireLayer(member) || EmergencyRegroup416(member) ||
                RoleOf(member) == EchelonRole.Melee || member.HasUrgentRescueTask && member.IsPrimaryRescuer)
            {
                member.Intent.Target = null;
                member.FriendlyBlocked = false;
                try { bot.ShootData?.EndShoot(); } catch { }
                return EchelonEngageState.None;
            }

            try
            {
                var role = RoleOf(member);
                bool deployedOverwatch = IsOverwatchActive(member);
                float maxDist = isMoving ? 34f : 78f;
                if (deployedOverwatch)
                {
                    maxDist = OverwatchDistance(RoleTier?.Invoke(member) ?? 1);
                }
                else if (member.Order == EchelonOrder.Follow && role != EchelonRole.Vanguard)
                {
                    // Non-Vanguard follow discipline (D4): defensive counter-fire on close contact or under fire
                    bool reactive = bot.Memory?.IsUnderFire == true || (Time.time - CommanderLastHitTime) <= 3.0f;
                    maxDist = reactive ? 45f : 26f;
                }
                else if (role == EchelonRole.Sniper)
                {
                    maxDist = Mathf.Min(maxDist, 100f);
                }
                if (member.HasSniperPriorityZone && !isMoving) maxDist = SniperRange(member);
                var assigned = member.Intent.Frame == Time.frameCount && !member.LeashRecallActive &&
                    !member.AssaultPerimeterRecallActive && member.Order == EchelonOrder.Follow &&
                    member.UrgentRegroupUntil <= Time.time && member.MedicRequestedUntil <= Time.time
                    ? member.Intent.Contact : null;
                var target = assigned != null && PersonalContact416(member, assigned)
                    ? assigned : FindBestVisibleThreat(bot, maxDist);
                // Native vision and SAIN can update on different frames. Only accept
                // the shooter's own confirmed contact, within this order's existing leash.
                if (target == null && !member.HasSniperPriorityZone && !deployedOverwatch)
                    target = SainFiringTarget?.Invoke(member, maxDist);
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

                if (target != null && PersonalContact416(member, target))
                {
                    member.Intent.Target = target;
                    SetGoalEnemyScoped416(bot.Memory, target);

                    string targetPid = target.Person?.ProfileId ?? "";
                    if (!string.Equals(member.CqbSightEnemyId, targetPid, StringComparison.Ordinal))
                    {
                        member.CqbSightEnemyId = targetPid;
                        member.CqbSightStartTime = Time.time;
                    }

                    if (!TrySelectVerifiedAimPoint416(member, target, out Vector3 aimPos, out string blockReason))
                    {
                        bot.ShootData?.EndShoot();
                        member.FriendlyBlocked = true;
                        member.Intent.WatchFrame = Time.frameCount;
                        bot.Steering?.LookToPoint(ResolveTrackingPoint416(target), CombatTurnSpeed416(member));
                        WaitingForFire(member, target, blockReason);
                        return EchelonEngageState.WatchingThreat;
                    }

                    member.FriendlyBlocked = false;
                    bot.Sprint(false, false);
                    if (member.Player?.Physical?.Sprinting == true) member.Player.EnableSprint(false);
                    return AimAndFire(member, bot, aimPos, target, allowPointFire: true);
                }

                var prevGoal = bot.Memory?.GoalEnemy;
                if (prevGoal != null && prevGoal.Person != null && Hostile416(member, prevGoal.Person) &&
                    prevGoal.HaveSeen && (Time.time - prevGoal.TimeLastSeen) <= 2.0f)
                {
                    member.Intent.WatchFrame = Time.frameCount;
                }
                member.Intent.Target = null;
                member.FriendlyBlocked = false;
                member.CqbSightEnemyId = "";
                member.CqbSightStartTime = -1f;
                bot.ShootData?.EndShoot();

                // Immediate CQB turn-to-sound so moving/holding Dolls never keep LookToMovingDirection() against a <=8m flanker
                if (closeHeard != null)
                {
                    Vector3 heardPos = member.Intent.ClueUntil > Time.time ? member.Intent.Clue : Vector3.zero;
                    if (heardPos.sqrMagnitude > 0.01f)
                    {
                        member.Intent.WatchFrame = Time.frameCount;
                        bot.Steering?.LookToPoint(heardPos);
                        return EchelonEngageState.WatchingThreat;
                    }
                }

                if (!isMoving && !member.HasSniperPriorityZone && member.Intent.ClueUntil > Time.time &&
                    member.Intent.ClueAt >= member.CommandIssuedTime && Hostile416(member, member.Intent.Source))
                {
                    member.Intent.WatchFrame = Time.frameCount;
                    bot.Steering?.LookToPoint(member.Intent.Clue);
                    return EchelonEngageState.WatchingThreat;
                }
                // A spotter report provides a bearing, never permission to shoot or leave the order.
                if (member.ReportValidUntil > Time.time && !member.HasSniperPriorityZone &&
                    member.ReportedHostile != null && member.ReportedHostile.HealthController?.IsAlive == true &&
                    !IsForbiddenNeutralTarget(member.ReportedHostile))
                {
                    member.Intent.WatchFrame = Time.frameCount;
                    bot.Steering?.LookToPoint(member.ReportedPosition + Vector3.up * 1.25f);
                    return EchelonEngageState.WatchingThreat;
                }

                // When holding ground (not moving), watch the last-known threat angle for 8 seconds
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
                            member.Intent.WatchFrame = Time.frameCount;
                            bot.Steering?.LookToPoint(watchPos + Vector3.up * 1.25f);
                            return EchelonEngageState.WatchingThreat;
                        }
                    }
                }
            }
            catch { }

            return EchelonEngageState.None;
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
                    if (p.HandsController is Player.FirearmController fc)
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
                    if (hc is Player.BaseGrenadeHandsController)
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

        public static void IssueReliableBotMove(
            BotOwner bot,
            Vector3 targetPos,
            bool slowAtEnd,
            bool shouldSprint = false,
            float targetPose = 1f,
            float moveSpeed = 1f)
        {
            if (bot == null) return;
            try
            {
                float now = Time.time;
                EnsureEchelonMovementAuthority(bot);
                if (bot.Mover != null && bot.Mover.Pause)
                    bot.Mover.Pause = false;

                bool assaultSlot = TryGetMemberByBot(bot, out var member) && member.Order == EchelonOrder.PushAssault &&
                    (targetPos - member.AssaultSlot).sqrMagnitude < 0.01f;
                if (member != null)
                {
                    if (member.Intent.MoveFrame == Time.frameCount) return;
                    member.Intent.MoveFrame = Time.frameCount;
                }
                Vector3 dest = targetPos;
                if (!assaultSlot && NavMesh.SamplePosition(targetPos, out NavMeshHit navHit, 2.5f, NavMesh.AllAreas) &&
                    Mathf.Abs(navHit.position.y - targetPos.y) <= 2.0f)
                {
                    dest = navHit.position;
                }

                // Preserve genuine Shut-door interaction/approach for ALL orders; clear stale NearDoor back to Default.
                if (EnsureMoverReady416(bot, dest, now))
                    return;

                int frame = Time.frameCount;
                bool allowLookToMove = member == null ||
                    (member.Intent.WatchFrame != frame && member.Intent.AimFrame != frame);
                bool medUsing = bot.Medecine?.Using == true;
                if (medUsing || member?.Intent.AimFrame == frame || bot.ShootData?.Shooting == true)
                    shouldSprint = false;

                // Immediately exit prone before GoToPoint: BotLay.GetUp(bool) obeys _nextPosibleGetUp delay,
                // and BotPathFinderCorePoints.PreStartWay aborts movement whenever BotLay.IsLay == true!
                if (!medUsing && bot.BotLay != null && bot.BotLay.IsLay)
                    bot.BotLay.IsLay = false;

                bot.SetPose(targetPose);
                bool followLeg = member != null && member.Order == EchelonOrder.Follow && !member.CombatStep.Active &&
                    !member.HasUrgentRescueTask && member.MedicRequestedUntil <= now &&
                    member.TacticalAction == EchelonTacticalActionType.None && member.CombatOrder == EchelonCombatOrderType.None;
                var trip = followLeg ? FollowTrips.GetOrCreateValue(member) : null;
                if (!shouldSprint)
                {
                    bot.Sprint(false, false);
                    var player = bot.GetPlayer;
                    if (player != null && (player.Physical?.Sprinting == true || player.IsSprintEnabled ||
                        player.MovementContext?.IsSprintEnabled == true))
                        player.EnableSprint(false);
                }
                else if (!followLeg)
                {
                    if (allowLookToMove) bot.Steering?.LookToMovingDirection();
                    if (bot.Mover != null && !bot.Mover.Sprinting)
                        bot.Mover.Sprint(true, false);
                }
                bot.Mover?.SetTargetMoveSpeed(moveSpeed);
                bool reuse = followLeg && shouldSprint && bot.Mover != null &&
                    TryReuseFollow416(member, trip, dest, now);
                if (reuse) dest = trip.Destination;
                if (member != null && member.Feedback.ActionId == 0) member.Feedback.Begin(++member.Intent.Order, null);
                bool repair = member?.Feedback.NeedsRepath == true;
                long receipt = member?.Feedback.RequestMove(bot.Position, dest, now, .85f, followLeg) ?? 0;
                bool accepted = true;
                if (assaultSlot)
                {
                    // Never pass mustHaveWay:true (EFT immediately visibly teleports the bot on path failure).
                    if (!HasAssaultPath(bot.Mover, dest))
                        accepted = bot.GoToPoint(dest, true, 0.85f, getUpWithCheck: true, mustHaveWay: false,
                            mustGetUp: false, onlyShortTrie: false, force: true) == NavMeshPathStatus.PathComplete;
                }
                else
                {
                    // Use full CorePoint hierarchical pathing (onlyShortTrie:false) so long-range MoveToPoint,
                    // SniperOverwatch, Follow, AreaSweep, and Rescue routes never truncate beyond short direct queries.
                    bool needForce = bot.Mover == null || !bot.Mover.HasPathAndNoComplete ||
                                     !(bot.Mover.TargetPoint is Vector3 curTarget) ||
                                     (curTarget - dest).sqrMagnitude > 1.0f;
                    if (needForce || !followLeg || repair)
                        accepted = bot.GoToPoint(dest, slowAtEnd, 0.85f, getUpWithCheck: true, mustHaveWay: false,
                            mustGetUp: false, onlyShortTrie: false, force: needForce || repair) == NavMeshPathStatus.PathComplete;
                }
                if (followLeg && !reuse)
                {
                    accepted = bot.Mover != null && CommitFollow416(member, bot, dest, now);
                    trip.Path = accepted ? bot.Mover.ActualPathController.CurPath : null;
                    trip.Destination = dest;
                    trip.Issued = now;
                }
                if (member != null && receipt != 0)
                    member.Feedback.ResolveMove(receipt, accepted, now);
                if (followLeg && shouldSprint && accepted)
                    SustainFollowRun416(member, bot, dest, now, allowLookToMove);
                if (member != null && now >= member.NextDoorCheck)
                {
                    member.NextDoorCheck = now + 0.25f;
                    var opener = bot.DoorOpener;
                    var links = opener?.FindCurrentDoorLinks();
                    if (links == null || opener.Interacting) return;
                    Vector3 doorGoTo = bot.Mover != null && bot.Mover.HasPathAndNoComplete &&
                        (bot.Mover.RealDestPoint - bot.Position).sqrMagnitude > 0.04f
                        ? bot.Mover.RealDestPoint : dest;
                    foreach (var link in links)
                    {
                        var door = link?.Door;
                        if (door == null || door.DoorState != EFT.Interactive.EDoorState.Shut ||
                            opener.GetSDistToDoor(link) > 4.5f * 4.5f ||
                            !opener.WantPassTheDoor(doorGoTo, link)) continue;
                        member.NextDoorCheck = now + 1.5f;
                        member.Player.ExecuteInteraction(door, new EFT.Interactive.InteractionResult(EInteractionType.Open));
                        break;
                    }
                }
            }
            catch { }
        }

        private static void ResetUnstuckTracker(EchelonMemberState member)
        {
            if (member == null) return;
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
                var p = players[i] as Player;
                if (p == null || ReferenceEquals(p, member.Commander) || ReferenceEquals(p, member.Player)) continue;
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

                // 2. Unpause & resync mover, then step laterally onto clean NavMesh to shake loose from furniture/corners
                EnsureEchelonMovementAuthority(bot, forceResync: true, resetSainDecisions: false, dropSainAds: false);
                Vector3 botPos = member.Player.Position;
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

        private static bool ApplySilentRelocation(EchelonMemberState member, Vector3 stealthPos, Vector3 desiredGoal, float now)
        {
            try
            {
                EnsureEchelonMovementAuthority(member.BotOwner, forceResync: false, resetSainDecisions: true, clearSainEnemy: false, dropSainAds: true);
                ResetDoorAndSprintBlock416(member.BotOwner);
                var mover = member.BotOwner?.Mover;
                if (mover != null)
                {
                    try { mover.Pause = false; } catch { }
                    try { mover.Stop(); } catch { }
                    try { mover.Teleport(stealthPos); } catch { }
                }
                try { member.Player.Teleport(stealthPos, false); } catch { }
                if (!((member.Player.Position - stealthPos).sqrMagnitude <= 1.5f * 1.5f)) return false;
                FollowTrips.Remove(member);
                if (mover != null)
                {
                    ResyncBotMoverFromSain(member.BotOwner);
                }
                member.LastTeleportTime = now;
                member.LastProgressPos = stealthPos;
                member.LastProgressTime = now;
                member.ActiveMoveProgressPos = stealthPos;
                member.ActiveMoveStuckSince = -1f;
                member.UnpathableSince = -1f;
                member.UnstuckBestGoalDist = Vector3.Distance(stealthPos, desiredGoal);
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
            Vector3 goalNav = NavMesh.SamplePosition(desiredGoal, out NavMeshHit goalHit, 3.0f, NavMesh.AllAreas)
                ? goalHit.position : desiredGoal;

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
                        if (Physics.CheckCapsule(cand + Vector3.up * 0.35f, cand + Vector3.up * 1.65f, 0.32f, wallMask, QueryTriggerInteraction.Ignore))
                            continue;
                        if (!IsPositionHiddenFromPlayer(cam, cand, wallMask)) continue;
                        if (HasNearbyHostile(member, cand, 9.5f) || IsOccupiedFollowSlot(member, cand, cmdPos, Time.time)) continue;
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
                    if (Physics.CheckCapsule(cand + Vector3.up * 0.35f, cand + Vector3.up * 1.65f, 0.32f, wallMask, QueryTriggerInteraction.Ignore))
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
        ///   - Detects BOTH unpathable routes (NavMesh PathInvalid / short PathPartial >= 5.5s) AND
        ///     pathable-but-stalled movement (no meaningful goal progress >= 12s).
        ///   - Stage 1 (>= 4.5s): non-teleport recovery (open nearby closed doors + lateral NavMesh repath).
        ///   - Stage 2: strictly hidden (outside player FOV or behind solid cover) relocation to a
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
                               (distToCmd >= 60f || (distToCmd > 30f && Mathf.Abs(botPos.y - cmdPos.y) > 6.5f));

            // Never interrupt an active close/mid-range gunfight unless genuinely stranded across the map
            bool inActiveFight = !severelyFar &&
                                 (member.BotOwner.Memory?.GoalEnemy?.IsVisible == true ||
                                  member.BotOwner.Memory?.IsUnderFire == true ||
                                  (now - member.LastCombatEngageTime) < 4.5f);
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
                Vector3 goalSample = NavMesh.SamplePosition(desiredGoal, out NavMeshHit gHit, 3.0f, NavMesh.AllAreas)
                    ? gHit.position : desiredGoal;
                bool calcOk = NavMesh.CalculatePath(botPos, goalSample, NavMesh.AllAreas, sharedNavPath);
                lastPathStatus = calcOk ? sharedNavPath.status : NavMeshPathStatus.PathInvalid;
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

            // Stage 1: Silent non-teleport recovery first (door open + lateral NavMesh repath)
            if ((unpathableDur >= 3.5f || physStuckDur >= 4.5f || noGoalProgressDur >= 6.5f) &&
                (now - member.LastUnstuckNudgeTime) >= 4.5f)
            {
                TrySoftUnstuckRecovery(member, desiredGoal, now);
            }

            bool needRelocate =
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

            if (now - member.LastTeleportTime < 16.0f)
                return false;

            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            int wallMask = GetWallBlockerMask();

            // Source concealment guard: NEVER vanish a Doll while the player is actively watching her within 42m
            bool sourceHidden = IsPositionHiddenFromPlayer(cam, botPos, wallMask) ||
                                (cam != null && (botPos - cam.transform.position).sqrMagnitude > 42f * 42f);
            if (!sourceHidden)
                return false;

            if (now < member.NextStealthRelocateRetryTime)
                return false;

            if (TryFindStealthUnstuckPoint(member, desiredGoal, followLike, cam, wallMask, out Vector3 stealthPos))
            {
                member.NextStealthRelocateRetryTime = 0f;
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
            float rearAngle = (member.Seat % 2 == 1) ? -150f : 150f;
            float rearDist = 1.65f + (member.Seat - 1) * 0.35f;
            Vector3 safePos = FindReachableTacticalNavPoint(cmdPos, lookFwd, rearAngle, rearDist, 2.4f);
            return ApplySilentRelocation(member, safePos, cmdPos, now);
        }

        public static void TickCompanionMovement(EchelonMemberState member, bool isUrgentOverride)
        {
            if (member == null || !member.IsAlive || member.BotOwner == null || member.Commander == null)
                return;

            if (member.IsDowned || member.HasUrgentRescueTask && member.IsPrimaryRescuer ||
                !ClaimAction416(member)) return;
            long profStart = RaidPerfProfiler.Begin();
            try
            {
                TickCompanionMovementCore(member, isUrgentOverride);
            }
            finally
            {
                RaidPerfProfiler.EndEchelon(profStart);
            }
        }

        private static void TickCompanionMovementCore(EchelonMemberState member, bool isUrgentOverride)
        {
            var bot = member.BotOwner;
            float now = Time.time;

            // Only recover hands after EFT has finished the medical operation.
            if (member.Player.HandsController is Player.MedsController meds && bot.Medecine?.Using == false)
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
                if (sniper == null || !sniper.IsAlive || sniper.IsDowned || sniper.Lock != EchelonLock.SniperOverwatch ||
                    !TryGetMember(sniper.ProfileId, out var currentSniper) || !ReferenceEquals(currentSniper, sniper) ||
                    !ReferenceEquals(sniper.Commander, member.Commander))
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
            if (member.HoldFire && bot.Memory?.GoalEnemy?.IsVisible != true && now >= member.NextStealthCheck)
            {
                member.NextStealthCheck = now + 1f;
                bot.BotLight?.TurnOff(false, true);
                bot.NightVision?.ToggleOnIfNeed();
            }
            if (member.MedicRequestedUntil > now)
            {
                bool arrivedAtCmd = (member.Player.Position - member.Commander.Position).sqrMagnitude <= 2.0f * 2.0f;
                var medEngage = TickEchelonCombatEngagement(member, isMoving: !arrivedAtCmd);
                bool medShooting = WeaponRaised(medEngage) || (now - member.LastCombatEngageTime) < 0.75f;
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
                    if (!medShooting && TryLocalTraversal(member, member.Commander.Position, now)) return;
                    if (now >= member.NextMoveCommandTime)
                    {
                        member.NextMoveCommandTime = now + 0.5f;
                        bool medUsing = bot.Medecine?.Using == true;
                        IssueReliableBotMove(bot, member.Commander.Position, true, !medShooting && !medUsing);
                    }
                }
                return;
            }
            // HoldPosition and MoveToPoint ("定点驻守") remain anchored at their assigned post until
            // the Commander issues a new order (e.g. Regroup), rather than auto-recalling when the
            // Commander walks >60m away. Unreachable waypoints are still clamped by TryAutoUnstuckIfNeeded.

            if (member.Order == EchelonOrder.HoldPosition || member.Order == EchelonOrder.MoveToPoint)
            {
                Vector3 anchor = member.Order == EchelonOrder.HoldPosition ? member.HoldAnchor : member.TacticalWaypoint;
                float distToAnchor = Vector3.Distance(member.Player.Position, anchor);
                float moveThreshold = member.WaypointAnchorReached ? PostExitRadius : 1.75f;
                if (distToAnchor > moveThreshold)
                {
                    member.WaypointAnchorReached = false;
                    try { bot.DoorOpener?.UpdateDoorInteractionStatus(); } catch { }
                    var engage = TickEchelonCombatEngagement(member, isMoving: true);
                    if (engage == EchelonEngageState.WatchingThreat)
                        member.Intent.WatchFrame = Time.frameCount;
                    bool recentlyShooting = WeaponRaised(engage) || (now - member.LastCombatEngageTime) < 0.75f;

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
                    if (engage == EchelonEngageState.None && member.Intent.WatchFrame != Time.frameCount &&
                        member.Intent.AimFrame != Time.frameCount)
                    {
                        try { bot.Steering?.LookToMovingDirection(); } catch { }
                    }
                }
                else
                {
                    member.WaypointAnchorReached = true;
                    ResetUnstuckTracker(member);
                    bot.Sprint(false, false);
                    bot.Mover?.Stop();
                    var engage = TickEchelonCombatEngagement(member, isMoving: false);
                    if (WeaponRaised(engage))
                    {
                        bot.SetPose(0.95f);
                    }
                    else if (engage == EchelonEngageState.WatchingThreat)
                    {
                        bot.SetPose(0.65f);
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
            // preempts EchelonSweepLayer under HoldFire/ReturnFire, instead of pulling them into Follow.
            if (member.Order == EchelonOrder.AreaSweep && !isUrgentOverride)
            {
                if (CanWalkSweep(member))
                {
                    TickSweepCore416(member);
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

            if (!isUrgentOverride && ExecuteFollowPlan416(member, now)) return;
            EndCombatStep(member);
            if (EmergencyRegroup416(member) && TryEmergencyRegroup416(member, now)) return;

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
            bool inCombatOrAds = IsCommanderAimingOrInFirefight(member, now);

            // Only trigger muzzle-clear sidestep when a following Doll actually stands inside the Commander's tight front cone;
            // short cooldown prevents ping-ponging across the sightline when the player tracks a moving target.
            bool insideMuzzleCone = mirrorCommander && !assault &&
                                    distToCmd > 0.45f && distToCmd < 5.6f && toBot.sqrMagnitude > 0.05f && cmdLookSq > 0.01f &&
                                    Vector3.Angle(cmdLookNorm, toBot) < 22f;
            bool blockingMuzzle = insideMuzzleCone && (now - member.LastMuzzleSidestepAt) >= 0.45f;

            // Cache & stagger formation NavMesh resolution so 4 escort Dolls NEVER trigger up to 100
            // synchronous NavMesh.CalculatePath + Linecast + CheckCapsule calls per frame!
            if (formationComputeFrame != Time.frameCount)
            {
                formationComputeFrame = Time.frameCount;
                formationComputesThisFrame = 0;
            }
            bool orderChanged = !member.HasCachedFormationGoal ||
                                member.LastFormationOrder != member.Order ||
                                (member.Order == EchelonOrder.PushAssault && (member.AssaultObjectivePoint - member.LastFormationAssaultPoint).sqrMagnitude > 0.25f);

            // Decouple Follow formation from in-place camera rotation!
            // Defender & Medic stay rock-steady in flank/rear cover while Commander aims, peeks, or fights in place;
            // formation only refreshes on genuine Commander travel beyond role-specific displacement hysteresis.
            float cmdMoveThresh = member.Order == EchelonOrder.Follow
                ? (isMedic ? 4.5f : (isDefender ? (inCombatOrAds ? 4.4f : 3.0f) : 2.2f))
                : 0.75f;
            bool freeTravel = !assault && member.Order == EchelonOrder.Follow && member.Lock == EchelonLock.None &&
                !member.IsDowned && !member.HasUrgentRescueTask && !member.IsBagOpenByCommander &&
                member.MedicRequestedUntil <= now && member.MeleeChargeUntil <= now &&
                member.TacticalAction == EchelonTacticalActionType.None && member.CombatOrder == EchelonCombatOrderType.None;
            var trip = FollowTrips.GetOrCreateValue(member);
            bool pursuit = freeTravel && Pursuit416(trip.Pursuing, distToCmd);
            if (trip.Order != member.CommandIssuedTime || trip.Pursuing != pursuit)
            {
                trip.Order = member.CommandIssuedTime;
                trip.Pursuing = pursuit;
                trip.Tracking = false;
                trip.Path = null;
                orderChanged = true;
                member.NextMoveCommandTime = now;
            }
            var travel = member.Commander.Velocity;
            travel.y = 0f;
            bool pullingAway = freeTravel && !pursuit && !member.HoldFire && distToCmd >= 5.5f &&
                Vector3.Dot(travel, toBot) < -1.25f * distToCmd;
            if (pullingAway) cmdMoveThresh = 1.25f;
            bool cmdMovedEnough = (cmdPos - member.LastFormationCmdPos).sqrMagnitude >= cmdMoveThresh * cmdMoveThresh;
            bool recentMuzzleEscape = (now - member.LastMuzzleSidestepAt) < 1.35f &&
                                      member.HasCachedFormationGoal &&
                                      (botPos - member.CachedFormationGoal).sqrMagnitude > 1.2f * 1.2f;
            bool combatStationaryHold = member.Order == EchelonOrder.Follow &&
                                        !pullingAway && !isUrgentOverride &&
                                        !insideMuzzleCone &&
                                        !recentMuzzleEscape &&
                                        !orderChanged &&
                                        inCombatOrAds &&
                                        ((isDefender && distToCmd >= 2.0f && distToCmd <= 9.5f) ||
                                         (isMedic && distToCmd <= 9f));

            bool dueForRefresh = pursuit
                ? now >= member.NextFormationComputeTime
                : (!assault && !combatStationaryHold && now >= member.NextFormationComputeTime &&
                   (blockingMuzzle || cmdMovedEnough || isUrgentOverride));
            bool mustComputeNow = orderChanged || (dueForRefresh && (pursuit || blockingMuzzle || isUrgentOverride || formationComputesThisFrame < 1));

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
                    // Follow the accessible point beneath the commander on long legs.
                    // Return to individual offsets before reaching that point.
                    UpdateCommanderFormationHeading(member.Commander, cmdLookNorm);
                    if (NavMesh.SamplePosition(cmdPos, out var anchorHit, 2.5f, NavMesh.AllAreas) &&
                        Mathf.Abs(anchorHit.position.y - cmdPos.y) <= 1.5f)
                        goal = anchorHit.position;
                    else if (NavMesh.SamplePosition(cmdPos, out anchorHit, 12f, NavMesh.AllAreas))
                        goal = anchorHit.position;
                    else
                        goal = cmdPos;
                }
                else goal = ComputeFormationPoint(member, sidestepFromMuzzle: blockingMuzzle);
                if (!pursuit && member.Order == EchelonOrder.Follow && IsOccupiedFollowSlot(member, goal, cmdPos, now))
                    goal = SeparateFormation416(member, cmdPos, goal, cmdLookNorm, now);
                if (blockingMuzzle)
                    member.LastMuzzleSidestepAt = now;
                member.CachedFormationGoal = goal;
                member.HasCachedFormationGoal = true;
                member.LastFormationCmdPos = cmdPos;
                member.LastFormationCmdLook = cmdLookNorm;
                member.LastFormationOrder = member.Order;
                member.LastFormationAssaultPoint = member.AssaultObjectivePoint;
                // Stagger seats slightly (0.45s + seat*0.05s) so the 4 Dolls naturally spread across frames
                member.NextFormationComputeTime = now + (pullingAway ? .24f + (member.Seat & 3) * .025f :
                    blockingMuzzle ? .45f : .45f + (member.Seat & 3) * .05f);
            }
            else if (combatStationaryHold)
            {
                goal = botPos;
            }
            else
            {
                goal = member.CachedFormationGoal;
            }

            float distToGoal = Vector3.Distance(botPos, goal);
            float followMoveDeadzone = isMedic ? 3.0f : (isDefender ? 2.4f : 1.85f);
            float urgentMoveDeadzone = (isMedic || isDefender) ? 1.50f : 1.15f;
            if (pullingAway) followMoveDeadzone = urgentMoveDeadzone;
            if (pursuit) followMoveDeadzone = urgentMoveDeadzone = 2.6f;

            if (assault ? !atSlot : (!combatStationaryHold && (distToGoal > followMoveDeadzone || blockingMuzzle || recentMuzzleEscape || (isUrgentOverride && distToGoal > urgentMoveDeadzone))))
            {
                try { bot.DoorOpener?.UpdateDoorInteractionStatus(); } catch { }
                var engage = TickEchelonCombatEngagement(member, isMoving: true);
                if (engage == EchelonEngageState.WatchingThreat)
                    member.Intent.WatchFrame = Time.frameCount;
                bool recentlyShooting = WeaponRaised(engage) || member.Intent.AimFrame == Time.frameCount ||
                    (now - member.LastCombatEngageTime) < .75f;
                if (recentlyShooting && bot.Mover?.Sprinting == true)
                    bot.Mover.Sprint(false, false);
                if (recentlyShooting && member.Player?.Physical?.Sprinting == true)
                    member.Player.EnableSprint(false);

                if (distToGoal > 2.6f)
                {
                    UpdateActiveMoveStuckTracker(member, now);
                    if (TryAutoUnstuckIfNeeded(member, assault ? goal : cmdPos, now))
                        return;
                }
                else
                {
                    ResetUnstuckTracker(member);
                }

                bool traveling = freeTravel && !recentlyShooting && engage == EchelonEngageState.None &&
                    !member.HoldFire && !blockingMuzzle && !recentMuzzleEscape;
                bool routeFollow = freeTravel && !recentlyShooting && !blockingMuzzle && !recentMuzzleEscape;
                bool allowLookToMove = engage == EchelonEngageState.None &&
                    member.Intent.WatchFrame != Time.frameCount &&
                    member.Intent.AimFrame != Time.frameCount;
                if (routeFollow && RouteFollow416(member, bot, goal, now,
                    allowSprint: traveling, allowTraversal: traveling, allowLookToMove: allowLookToMove))
                    return;
                if (routeFollow && member.Feedback.TakeFollowWaypoint(now, out var viaPoint))
                    goal = viaPoint;
                if (now >= member.NextMoveCommandTime || blockingMuzzle)
                {
                    member.NextMoveCommandTime = now + (blockingMuzzle ? 0.22f : 0.40f);
                    if (assault && RecoverBlockedAssault(member, now, recentlyShooting || IsMemberBusyWithGrenade(member) ||
                        bot.DoorOpener?.Interacting == true)) return;
                    bool medUsing = bot.Medecine?.Using == true;
                    bool breachSprint = member.Order == EchelonOrder.PushAssault && now < member.AssaultObjectiveUntil && !member.AssaultPointReached && distToGoal > 3.8f;
                    bool cmdSprinting = mirrorCommander && !assault && member.Commander.Physical?.Sprinting == true;
                    bool stealthFollow = mirrorCommander && !assault && member.HoldFire && !isUrgentOverride && distToCmd < 16f && !cmdSprinting;
                    bool shouldSprint = !medUsing && !stealthFollow && !recentlyShooting &&
                                        (isUrgentOverride || breachSprint || distToGoal > 6.5f || cmdSprinting);
                    if (assault && distToGoal <= 5f) shouldSprint = false;
                    if (!medUsing && bot.BotLay != null && bot.BotLay.IsLay && (shouldSprint || distToGoal > 2.2f))
                    {
                        try { bot.BotLay.IsLay = false; } catch { }
                    }
                    float pose = stealthFollow ? Mathf.Clamp(member.Commander.PoseLevel, 0.12f, 1f) : 1f;
                    float speed = stealthFollow ? Mathf.Clamp(member.Commander.Speed, 0.45f, 1f) : 1f;
                    if (traveling && pullingAway && travel.sqrMagnitude > 1f && !medUsing)
                    {
                        var direction = travel.normalized;
                        var lead = Mathf.Min(2.8f, 1.1f + travel.magnitude * .4f);
                        if (IsCandidateSafeAndReachable(goal, goal + direction * lead, .4f, 1.3f, out var next) &&
                            !IsOccupiedFollowSlot(member, next, cmdPos, now) &&
                            !IsPointInsideFrontFiringCone(cmdPos, cmdLookNorm, next, 6.5f, 36f)) goal = next;
                        if (Vector3.Dot(direction, goal - botPos) > 4f) shouldSprint = true;
                    }
                    if (traveling && !shouldSprint) speed = Mathf.Lerp(.72f, 1f, Mathf.InverseLerp(2f, 6.5f, distToGoal));
                    IssueReliableBotMove(bot, goal, false, shouldSprint, pose, speed);
                }
                if (allowLookToMove)
                {
                    try { bot.Steering?.LookToMovingDirection(); } catch { }
                }
            }
            else
            {
                ResetUnstuckTracker(member);
                bot.Sprint(false, false);
                bot.Mover?.Stop();
                var engage = TickEchelonCombatEngagement(member, isMoving: false);
                if (WeaponRaised(engage))
                {
                    bot.SetPose(0.95f);
                }
                else if (engage == EchelonEngageState.WatchingThreat)
                {
                    bot.SetPose(0.65f);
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
        private static readonly Dictionary<int, float> selfCareDiagNextLogByBot = new Dictionary<int, float>();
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
            if (!(med is MedKit)) return false;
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
            if (CanMedKitCureHeavyBleed(aid._curUsingMeds)) return true;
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
            if (CanMedKitCureHeavyBleed(aid._curUsingMeds))
            {
                if (list != null && list.Count > 1 && !ReferenceEquals(list[0], aid._curUsingMeds))
                {
                    int curIdx = list.IndexOf(aid._curUsingMeds);
                    if (curIdx > 0)
                    {
                        list[curIdx] = list[0];
                        list[0] = aid._curUsingMeds;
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
            aid._curUsingMeds = best;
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
            var bp = eq.GetSlot(EquipmentSlot.Backpack)?.ContainedItem as CompoundItem;
            if (bp?.Grids == null) return false;

            var targets = new List<CompoundItem>(2);
            if (eq.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem is CompoundItem rig) targets.Add(rig);
            if (eq.GetSlot(EquipmentSlot.Pockets)?.ContainedItem is CompoundItem pockets) targets.Add(pockets);
            if (targets.Count == 0) return false;

            var candidates = new List<MedKit>();
            bool blockPersistentPack = member != null && !member.AllowPackAiSelfUse;
            foreach (var g in bp.Grids)
            {
                if (g?.Items == null) continue;
                foreach (var it in g.Items)
                {
                    if (!(it is MedKit mk) || mk.MedKitComponent == null || mk.MedKitComponent.HpResource < 1f) continue;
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
                    candItem, ic, targets, ItemManipulator.EMoveItemOrder.PrioritizeTargetsOrder, simulate: true);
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

        private static void LogSelfCareBlockedThrottled(BotOwner bot, string reason, ActiveHealthController ahc)
        {
            if (bot == null) return;
            float now = Time.unscaledTime;
            if (selfCareDiagNextLogByBot.TryGetValue(bot.Id, out float nextAt) && now < nextAt) return;
            selfCareDiagNextLogByBot[bot.Id] = now + 5.0f;
            var aid = bot.Medecine?.FirstAid;
            var surg = bot.Medecine?.SurgicalKit;
            string partStr = "null";
            bool partDestroyed = false;
            bool partBleeding = false;
            if (aid?._bodyPartToHeal is EBodyPart p)
            {
                partStr = p.ToString();
                partDestroyed = ahc != null && ahc.IsBodyPartDestroyed(p);
                partBleeding = HasBleedingOnPart(ahc, p);
            }
            bool haveEnemy = bot.Memory?.HaveEnemy == true;
            bool underFire = bot.Memory?.IsUnderFire == true;
            var ge = bot.Memory?.GoalEnemy;
            bool enemyVis = ge != null && ge.IsVisible;
            float enemyDist = ge != null ? ge.Distance : -1f;
            float seenAge = ge != null ? Mathf.Max(0f, Time.time - ge.TimeLastSeen) : -1f;
            var curMed = aid?._curUsingMeds;
            string medInfo = curMed != null
                ? $"{curMed.TemplateId}({(curMed.MedKitComponent != null ? curMed.MedKitComponent.HpResource.ToString("F0") : "noKit")})"
                : "none";
            bool inHandsMeds = bot.GetPlayer?.HandsController is Player.MedsController;
            Rendering.Plugin.Log?.LogDebug(
                $"[GFL2-Echelon][MED-SELF] bot={bot.Profile?.Nickname} reason={reason} haveEnemy={haveEnemy} vis={enemyVis} " +
                $"eDist={enemyDist:F1}m seenAge={seenAge:F1}s underFire={underFire} using={bot.Medecine?.Using == true} " +
                $"handsMeds={inHandsMeds} med={medInfo} part={partStr} destroyed={partDestroyed} partBleed={partBleeding} " +
                $"aidHave2Do={aid?.Have2Do == true} aidIsBleed={aid?.IsBleeding == true} surgHaveWork={surg?.HaveWork == true}");
        }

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
                    if (aid?._bodyPartToHeal is EBodyPart part && ahc != null &&
                        ahc.IsBodyPartDestroyed(part) && !HasBleedingOnPart(ahc, part))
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
                        string why = !hasHbMed ? "aid_no_hb_med" : (triedAid ? "aid_not_started" : "aid_no_work");
                        LogSelfCareBlockedThrottled(bot, why, ahc);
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

                var reload = bot.WeaponManager?._currentWeaponInfo?.Reload;
                if (reload != null && !reload.Reloading)
                {
                    int cur = reload.BulletCount;
                    int max = reload.MaxBulletCount;
                    if (max > 0 && cur < max * 0.65f && reload.CanReload(false))
                        reload.Reload();
                }
            }
            catch
            {
            }
        }
    }
}
