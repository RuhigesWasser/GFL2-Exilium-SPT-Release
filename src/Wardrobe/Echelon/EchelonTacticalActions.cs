using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    public enum EchelonTacticalActionType
    {
        None = 0,
        ThrowGrenade = 1,
        BreachAndClear = 2,
        OpenDoor = 3,
        DeliverSupply = 4
    }

    public enum EchelonBreachRole
    {
        None = 0,
        Breacher = 1,
        Flasher = 2
    }

    public enum EchelonCombatOrderType
    {
        None = 0,
        FocusFire = 1,
        SuppressPoint = 2
    }

    public static partial class EchelonRuntime
    {
        public static void ClearTacticalAndCombatOrders(EchelonMemberState m)
        {
            if (m == null) return;
            m.TacticalAction = EchelonTacticalActionType.None;
            m.TacticalActionUntil = 0f;
            m.TacticalGrenadeThrown = false;
            m.TacticalThrowAttempts = 0;
            m.TacticalDoor = null;
            m.BreachRole = EchelonBreachRole.None;
            m.BreachPartner = null;
            m.BreachDoorOpenedAt = -1f;
            m.NextBreachInteractAt = 0f;
            m.PendingSupplyItem = null;
            m.PendingSupplyCategory = EchelonSupplyCategory.Auto;
            m.PendingSupplyDropCount = 0;
            m.SupplyDropInFlight = false;
            m.SupplyDropSeq++;
            m.CombatOrder = EchelonCombatOrderType.None;
            m.CombatOrderUntil = 0f;
            m.FocusTargetPlayer = null;
            m.LastFocusSyncAt = -99f;
            m.SuppressInitDone = false;
        }

        public static bool HasActiveTacticalAction(EchelonMemberState m)
        {
            if (m == null || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask || m.IsBagOpenByCommander)
                return false;
            if (m.TacticalAction == EchelonTacticalActionType.None) return false;
            if (Time.time >= m.TacticalActionUntil)
            {
                ClearTacticalActionOnly(m);
                return false;
            }
            // Abort non-committed door/grenade actions immediately when ambushed point-blank (<=8m)
            bool abortable = m.TacticalAction == EchelonTacticalActionType.OpenDoor ||
                             (m.TacticalAction == EchelonTacticalActionType.ThrowGrenade && !m.TacticalGrenadeThrown && !IsMemberBusyWithGrenade(m));
            if (abortable && !m.HoldFire && HasCloseCqbContact(m, 8f, 5f, out _))
            {
                ClearTacticalActionOnly(m);
                return false;
            }
            return true;
        }

        // The dispatcher has confirmed a hostile at the commander's crosshair.
        // A renewed mark is a fresh bearing, not a fresh aim or movement action.
        internal static bool ApplyFocusMark(EchelonMemberState m, Player target, Vector3 point, float now)
        {
            var bot = m?.BotOwner;
            if (bot == null || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask || m.IsBagOpenByCommander ||
                ShouldEnforceHoldFireLayer(m) || target?.HealthController?.IsAlive != true ||
                IsPlayerDowned(target) || IsForbiddenNeutralTarget(target) || bot.BotsGroup?.IsAlly(target) == true ||
                AlliedBotsGroup?.IsAlly(target) == true) return false;

            bool renew = m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil &&
                         Gfl2Ref.Same(m.FocusTargetPlayer, target);
            bool moved = (point - m.CombatOrderPoint).sqrMagnitude >= 1f;
            m.CombatOrder = EchelonCombatOrderType.FocusFire;
            m.FocusTargetPlayer = target;
            m.CombatOrderPoint = point;
            m.CombatOrderUntil = now + 12f;
            if (!renew)
            {
                m.CommandIssuedTime = now;
                m.NextResponseMoveAt = now + 0.25f;
                m.ResponseCover = default;
                m.NextContactAt = 0f;
            }
            else if (!moved || now - m.LastFocusSyncAt < 0.35f) return true;

            m.LastFocusSyncAt = -99f;
            try
            {
                if (bot.Medecine?.Using == true || IsMemberBusyWithGrenade(m) || m.MedicRequestedUntil > now ||
                    m.TacticalAction != EchelonTacticalActionType.None) return true;
                // Do not drag a weapon off a live target between the order event and the
                // next selection tick. The latter arbitrates the mark and close threats.
                var current = bot.Memory?.GoalEnemy;
                if (current == null || !HasDirectLane(m, current))
                    bot.Steering?.LookToPoint(point + Vector3.up * 1.25f);
                SyncFocusFireTarget(m, target);
            }
            catch (Exception)
            {
                // A stale controller can retry the stored bearing on the next tick.
                // Keep dispatching the command to the remaining seats.
                EchelonContactStats.Note(m, "error");
            }
            return true;
        }

        public static bool HasActiveCombatOrder(EchelonMemberState m)
        {
            if (m == null || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask || m.IsBagOpenByCommander || ShouldEnforceHoldFireLayer(m))
                return false;
            if (m.CombatOrder == EchelonCombatOrderType.None) return false;
            if (Time.time >= m.CombatOrderUntil)
            {
                try { m.BotOwner?.ShootData?.EndShoot(); } catch { }
                m.CombatOrder = EchelonCombatOrderType.None;
                m.FocusTargetPlayer = null;
                m.SuppressInitDone = false;
                return false;
            }
            if (m.CombatOrder == EchelonCombatOrderType.FocusFire)
            {
                var t = m.FocusTargetPlayer;
                if (t == null || t.HealthController == null || !t.HealthController.IsAlive
                    || IsForbiddenNeutralTarget(t)
                    || IsPlayerDowned(t) || m.BotOwner?.BotsGroup?.IsAlly(t) == true
                    )
                {
                    try { m.BotOwner?.ShootData?.EndShoot(); } catch { }
                    m.CombatOrder = EchelonCombatOrderType.None;
                    m.FocusTargetPlayer = null;
                    return false;
                }
            }
            return true;
        }

        // Read only. The generic CQB query can change GoalEnemy before checking the
        // weapon ray, then the focus order would have to undo that change every tick.
        private static EnemyInfo FindDirectAlternative(EchelonMemberState m, float radius)
        {
            var bot = m.BotOwner;
            var contacts = bot.EnemiesController?.EnemyInfos;
            if (contacts == null || contacts.Count == 0) return null;
            EnemyInfo nearest = null;
            foreach (var pair in contacts)
            {
                var candidate = pair.Value;
                if (candidate == null || !candidate.IsVisible || !candidate.CanShoot ||
                    !(candidate.Distance <= radius) || (nearest != null && candidate.Distance >= nearest.Distance) ||
                    candidate.Person?.HealthController?.IsAlive != true || !Gfl2Ref.Same(candidate.Person, pair.Key) ||
                    IsForbiddenNeutralTarget(candidate.Person) || IsPlayerDowned(candidate.Person) ||
                    bot.BotsGroup?.IsAlly(candidate.Person) == true || !HasDirectLane(m, candidate)) continue;
                nearest = candidate;
            }
            return nearest;
        }

        private static void SyncFocusFireTarget(EchelonMemberState m, Player targetPlayer)
        {
            if (m?.BotOwner == null || targetPlayer == null) return;
            // Share each new bearing once. Repeating a sense report at 0.35 s
            // intervals competes with native sightings, including another seat's.
            if (m.LastFocusSyncAt >= 0f || AlliedBotsGroup == null) return;
            try
            {
                if (AlliedBotsGroup.IsAlly(targetPlayer) || !AlliedBotsGroup.IsEnemy(targetPlayer) ||
                    IsForbiddenNeutralTarget(targetPlayer) || IsPlayerDowned(targetPlayer)) return;
                m.LastFocusSyncAt = Time.time;
                var contacts = m.BotOwner.EnemiesController?.EnemyInfos;
                if (contacts != null && contacts.TryGetValue(targetPlayer, out var live) && live != null &&
                    Gfl2Ref.Same(live.Person, targetPlayer) && live.IsVisible) return;
                foreach (var other in activeList)
                {
                    if (other == null || other == m || !other.IsAlive || other.IsDowned) continue;
                    var seen = other.BotOwner?.EnemiesController?.EnemyInfos;
                    if (seen != null && seen.TryGetValue(targetPlayer, out var sight) && sight != null &&
                        Gfl2Ref.Same(sight.Person, targetPlayer) && sight.IsVisible) return;
                    if (other.CombatOrder == EchelonCombatOrderType.FocusFire &&
                        Gfl2Ref.Same(other.FocusTargetPlayer, targetPlayer) && other.LastFocusSyncAt >= 0f &&
                        Time.time - other.LastFocusSyncAt < 0.35f &&
                        (m.CombatOrderPoint - other.CombatOrderPoint).sqrMagnitude < 1f) return;
                }
                AlliedBotsGroup.ReportAboutEnemy(targetPlayer, EEnemyPartVisibleType.Sence, m.BotOwner);
                AlliedBotsGroup.SetEnemyPos(targetPlayer, m.CombatOrderPoint, EEnemyPartVisibleType.Sence);
                // Only TickSelectedTarget may change the goal after checking sight.
            }
            catch { }
        }

        /// <summary>
        /// Decides whether Priority 125 (`EchelonCombatOrderLayer`) should take direct aim/fire control:
        ///   - SuppressPoint: always owns firing until duration expires.
        ///   - FocusFire: the Demo tracks the marked angle and only elects a verified
        ///     target in the execution tick. Other builds can yield lost sight to SAIN.
        /// </summary>
        public static bool ShouldRunCombatOrderLayer(EchelonMemberState m)
        {
            if (!HasActiveCombatOrder(m)) return false;
            if (m.CombatOrder == EchelonCombatOrderType.SuppressPoint)
            {
                // Hard-block Sniper & Melee from blind air-suppression (Item 4): Snipers use SniperPriorityZone instead.
                var role = RoleOf(m);
                if (role == EchelonRole.Sniper || role == EchelonRole.Melee)
                {
                    m.CombatOrder = EchelonCombatOrderType.None;
                    m.SuppressInitDone = false;
                    return false;
                }
                return true;
            }

            if (m.CombatOrder == EchelonCombatOrderType.FocusFire)
            {
                var targetPlayer = m.FocusTargetPlayer;
                if (targetPlayer == null) return false;


                SyncFocusFireTarget(m, targetPlayer);

                var bot = m.BotOwner;
                if (bot == null) return false;
                // A sniper can reacquire a mark that came back into range. Do not
                // read a hidden player's live position to make a range decision.
                bool hasSight = false;
                var contacts = bot.EnemiesController?.EnemyInfos;
                if (contacts != null && contacts.TryGetValue(targetPlayer, out var sighting) &&
                    sighting != null && sighting.IsVisible && Gfl2Ref.Same(sighting.Person, targetPlayer))
                {
                    hasSight = true;
                    m.CombatOrderPoint = sighting.CurrPosition;
                }
                bool sniperRangeBlocked = RoleOf(m) == EchelonRole.Sniper &&
                                          (m.Lock != EchelonLock.SniperOverwatch || !m.WaypointAnchorReached) &&
                                          (m.CombatOrderPoint - m.Player.Position).sqrMagnitude > 100f * 100f;
                if (sniperRangeBlocked) return false;

                if (hasSight) return true;

                // A mobile escort needs a facing and a path even without an external combat layer.
                if (m.Order == EchelonOrder.Follow) return true;
                // Anchored Dolls (HoldPosition / MoveToPoint / SniperOverwatch) stay focused on the marked angle;
                // mobile Dolls yield to SAIN so they can flank, peek, or take cover when LOS breaks!
                return m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.MoveToPoint;
            }

            return false;
        }

        private static void ClearTacticalActionOnly(EchelonMemberState m)
        {
            if (m == null) return;
            m.TacticalAction = EchelonTacticalActionType.None;
            m.TacticalActionUntil = 0f;
            m.TacticalGrenadeThrown = false;
            m.TacticalThrowAttempts = 0;
            m.TacticalDoor = null;
            m.BreachRole = EchelonBreachRole.None;
            m.BreachPartner = null;
            m.BreachDoorOpenedAt = -1f;
            m.NextBreachInteractAt = 0f;
            m.PendingSupplyItem = null;
            m.PendingSupplyCategory = EchelonSupplyCategory.Auto;
            m.PendingSupplyDropCount = 0;
            m.SupplyDropInFlight = false;
            m.SupplyDropSeq++;
        }

        private static bool IsThrowTargetSafeForAllies(
            EchelonMemberState thrower,
            Vector3 targetPos,
            bool checkHuman10m,
            bool isBreachFlash = false)
        {
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var players = gw?.AllAlivePlayersList;
            if (players != null && (checkHuman10m || isBreachFlash))
            {
                // For Breach flash/stun thrown into a room, only reject if a human is standing right inside the blast zone (<3.5m);
                // for lethal Frag / open throws, strictly enforce >= 10m human clearance!
                float humanMinSq = isBreachFlash ? (3.5f * 3.5f) : (10.0f * 10.0f);
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null || p.HealthController == null || !p.HealthController.IsAlive) continue;
                    if (!p.IsAI && (p.Position - targetPos).sqrMagnitude < humanMinSq)
                        return false;
                }
            }
            if (!checkHuman10m || isBreachFlash) return true;
            for (int i = 0; i < activeList.Count; i++)
            {
                var ally = activeList[i];
                if (ally == null || !ally.IsAlive || ally.Player == null) continue;
                float minR = Gfl2Ref.Same(ally, thrower) ? 7.5f : 8.5f;
                if ((ally.Player.Position - targetPos).sqrMagnitude < minR * minR)
                    return false;
            }
            return true;
        }

        public static bool TryThrowTypedGrenade(
            EchelonMemberState m,
            ThrowWeapType preferredType,
            Vector3 targetPos,
            bool requireHumanSafe10m,
            bool isBreachFlash = false)
        {
            if (m == null || !m.IsAlive || m.IsDowned || m.BotOwner == null || m.Player == null) return false;
            if (isBreachFlash && preferredType == ThrowWeapType.frag_grenade) return false;
            var g = m.BotOwner.WeaponManager?.Grenades;
            if (g == null || g.ThrowindNow) return false;
            if (!g.HaveGrenadeOfType(preferredType)) return false;
            if (!IsThrowTargetSafeForAllies(m, targetPos, requireHumanSafe10m, isBreachFlash)) return false;

            try
            {
                g.CheckGrenadeWithType(preferredType);
                if (!g.HaveGrenade) return false;
                Vector3 from = g.StartThrow;
                if (from.sqrMagnitude < 0.01f) from = m.Player.Position + Vector3.up * 1.45f;
                float power = g.MaxPower > 1f ? g.MaxPower : 18f;
                float dist = Vector3.Distance(from, targetPos);

                // Include ang5 first for close/indoor/doorway throws (matches SAIN GrenadeThrowDecider indoor angles!)
                AIGreandeAng[] angles = (isBreachFlash || dist < 14f)
                    ? new[] { AIGreandeAng.ang5, AIGreandeAng.ang15, AIGreandeAng.ang25, AIGreandeAng.ang35, AIGreandeAng.ang45 }
                    : new[] { AIGreandeAng.ang15, AIGreandeAng.ang25, AIGreandeAng.ang35, AIGreandeAng.ang45, AIGreandeAng.ang5 };
                float minDistSqrt = isBreachFlash ? 1.5f : 3.5f;
                float minThrowPercent = isBreachFlash ? 0.55f : 0.66f;
                AIGreanageThrowData bestData = null;
                for (int i = 0; i < angles.Length; i++)
                {
                    var data = AIGrenadeHelper.CanThrowGrenade2(from, targetPos, power, angles[i], minDistSqrt, minThrowPercent);
                    if (data != null && data.CanThrow)
                    {
                        bestData = data;
                        break;
                    }
                }
                if (bestData == null) return false;

                bestData.GrenadeType = preferredType;
                if (!g.SetThrowData(bestData)) return false;
                m.BotOwner.Steering?.LookToPoint(targetPos);
                if (g.DoThrow())
                {
                    m.GrenadeBusyUntil = Mathf.Max(m.GrenadeBusyUntil, Time.time + 4.5f);
                    m.GrenadeAnimUntil = Mathf.Max(m.GrenadeAnimUntil, Time.time + 2.0f);
                    m.LastGrenadeOrderAt = Time.time;
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Medic-exclusive smoke cover before rushing under fire to revive a downed Commander or teammate (Section 2.5 / 6.2).
        /// </summary>
        public static bool TryMedicSmokeCoverBeforeRevive(EchelonMemberState rescuer, Player patient)
        {
            if (!RoleBonusesEnabled || rescuer == null || patient == null || !rescuer.IsAlive || rescuer.IsDowned) return false;
            if (RoleOf(rescuer) != EchelonRole.Medic) return false;
            float now = Time.time;
            if (now - rescuer.LastRescueSmokeAt < 15.0f) return false;
            if (now < rescuer.NextRescueSmokeAttempt) return false;

            var bot = rescuer.BotOwner;
            if (bot == null) return false;
            float distToPatient = Vector3.Distance(rescuer.Player.Position, patient.Position);
            if (distToPatient < 3.5f || distToPatient > 24.0f) return false;

            rescuer.NextRescueSmokeAttempt = now + 0.5f;
            // Use a teammate's visible contact near the patient if the medic has no direct view.
            var ge = bot.Memory?.GoalEnemy;
            if (ge == null || !ge.IsVisible)
            {
                for (int i = 0; i < activeList.Count; i++)
                {
                    var ally = activeList[i];
                    if (ally == null || !ally.IsAlive || ally.IsDowned) continue;
                    var seen = ally.BotOwner?.Memory?.GoalEnemy;
                    if (seen == null || !seen.IsVisible || seen.Person?.HealthController?.IsAlive != true ||
                        IsForbiddenNeutralTarget(seen.Person) || (seen.CurrPosition - patient.Position).sqrMagnitude > 9.5f * 9.5f) continue;
                    ge = seen;
                    break;
                }
            }
            bool underThreat = bot.Memory?.IsUnderFire == true ||
                               (ge != null && (ge.IsVisible || ge.Distance < 38f)) ||
                               (now - LastSquadHitTime) <= 6.0f;
            if (!underThreat) return false;

            Vector3 smokeTarget = patient.Position;
            if (ge != null && ge.IsVisible && ge.CurrPosition.sqrMagnitude > 0.01f)
            {
                Vector3 toThreat = ge.CurrPosition - patient.Position;
                float threatDist = toThreat.magnitude;
                if (threatDist > 4f)
                    smokeTarget = patient.Position + (toThreat / threatDist) * Mathf.Clamp(threatDist * 0.35f, 2.0f, 6.0f);
            }

            if (TryThrowTypedGrenade(rescuer, ThrowWeapType.smoke_grenade, smokeTarget, requireHumanSafe10m: false))
            {
                rescuer.LastRescueSmokeAt = now;
                EchelonRaidManager.NotificationManagerClass_Notify(ExiliumLanguage.Display(rescuer.Nickname) + ExiliumLanguage.Choice(" · 已向伤员方向投掷掩护烟雾！", " · Smoke out to cover the wounded."));
                return true;
            }
            return false;
        }

        /// <summary>
        /// Priority 170 (`EchelonTacticalActionLayer`) execution pump:
        ///   - ThrowGrenade: moves into throw window if needed, throws Frag/Flash/Smoke safely, optional smoke-retreat Follow.
        ///   - BreachAndClear: Defender breaches/opens door at hinge position -> Vanguard throws flash/frag into room -> 1.8s sync PushAssault!
        ///   - OpenDoor: nearest eligible Doll sprints to crosshair door and opens/breaches it.
        /// </summary>
        public static void TickTacticalAction(EchelonMemberState m)
        {
            if (!HasActiveTacticalAction(m)) return;
            var bot = m.BotOwner;
            if (bot == null) return;
            float now = Time.time;
            EnsureEchelonMovementAuthority(bot);

            if (m.TacticalAction == EchelonTacticalActionType.DeliverSupply)
            {
                TickDeliverSupply(m);
                return;
            }

            if (m.TacticalAction == EchelonTacticalActionType.ThrowGrenade)
            {
                if (m.TacticalGrenadeThrown)
                {
                    if (!IsMemberThrowingGrenadeNow(m))
                    {
                        bool smokeRetreat = m.TacticalGrenadeType == ThrowWeapType.smoke_grenade;
                        ClearTacticalActionOnly(m);
                        if (smokeRetreat && m.Commander != null)
                        {
                            m.Lock = EchelonLock.None;
                            m.GuardAnchor = null;
                            m.Order = EchelonOrder.Follow;
                            m.UrgentRegroupUntil = now + 5.0f;
                        }
                    }
                    return;
                }

                float dist = Vector3.Distance(m.Player.Position, m.TacticalActionTarget);
                if (dist > 28f)
                {
                    if (now >= m.NextMoveCommandTime)
                    {
                        m.NextMoveCommandTime = now + 0.45f;
                        IssueReliableBotMove(bot, m.TacticalActionTarget, false, true, 1f, 1f);
                    }
                    return;
                }

                bot.Sprint(false, false);
                bot.Mover?.Stop();
                bot.Steering?.LookToPoint(m.TacticalActionTarget);
                if (now < m.NextMoveCommandTime) return;
                m.NextMoveCommandTime = now + 0.45f;

                bool needSafe = m.TacticalGrenadeType != ThrowWeapType.smoke_grenade;
                if (TryThrowTypedGrenade(m, m.TacticalGrenadeType, m.TacticalActionTarget, needSafe))
                {
                    m.TacticalGrenadeThrown = true;
                    m.TacticalActionUntil = Mathf.Min(m.TacticalActionUntil, now + 2.8f);
                }
                else if (m.TacticalGrenadeType == ThrowWeapType.flash_grenade &&
                         TryThrowTypedGrenade(m, ThrowWeapType.stun_grenade, m.TacticalActionTarget, needSafe))
                {
                    m.TacticalGrenadeThrown = true;
                    m.TacticalActionUntil = Mathf.Min(m.TacticalActionUntil, now + 2.8f);
                }
                else
                {
                    m.TacticalThrowAttempts++;
                    if (m.TacticalThrowAttempts >= 3 || now >= m.TacticalActionUntil - 1.0f)
                    {
                        ClearTacticalActionOnly(m);
                        EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Grenade cancelled. Path blocked or allies too close." : $"{m.Nickname} · 投雷弹道受阻或友军过近，已取消投掷"));
                    }
                }
                return;
            }

            if (m.TacticalAction == EchelonTacticalActionType.OpenDoor)
            {
                var door = m.TacticalDoor;
                if (door == null || door.DoorState == EDoorState.Open || door.DoorState == EDoorState.Interacting)
                {
                    ClearTacticalActionOnly(m);
                    return;
                }
                if (door.DoorState == EDoorState.Locked || door.DoorState == EDoorState.None)
                {
                    ClearTacticalActionOnly(m);
                    EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Door locked." : $"{m.Nickname} · 房门已上锁，无法打开"));
                    return;
                }
                Vector3 standPos = ResolveDoorApproachPoint(door, m.Player.Position);
                float dist = Vector3.Distance(m.Player.Position, standPos);
                if (dist > 2.2f)
                {
                    if (now >= m.NextMoveCommandTime)
                    {
                        m.NextMoveCommandTime = now + 0.40f;
                        IssueReliableBotMove(bot, standPos, true, dist > 5.0f, 1f, 1f);
                    }
                    return;
                }
                bot.Sprint(false, false);
                bot.Mover?.Stop();
                TryOpenOrBreachDoor(m, door, preferBreach: false);
                ClearTacticalActionOnly(m);
                return;
            }

            if (m.TacticalAction == EchelonTacticalActionType.BreachAndClear)
            {
                var door = m.TacticalDoor;
                if (door == null || door.DoorState == EDoorState.Locked || door.DoorState == EDoorState.None)
                {
                    bool locked = door != null && door.DoorState == EDoorState.Locked;
                    bool isBreacher = m.BreachRole == EchelonBreachRole.Breacher;
                    ClearTacticalActionOnly(m);
                    if (locked && isBreacher)
                        EchelonRaidManager.NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(m.Nickname)} · Door locked. Breach cancelled." : $"{m.Nickname} · 目标房门已上锁，破门中止！"));
                    return;
                }

                if (m.BreachRole == EchelonBreachRole.Breacher)
                {
                    if (door.DoorState == EDoorState.Shut)
                    {
                        Vector3 breachPos = ResolveDoorApproachPoint(door, m.Player.Position);
                        float d = Vector3.Distance(m.Player.Position, breachPos);
                        if (d > 2.2f)
                        {
                            if (now >= m.NextMoveCommandTime)
                            {
                                m.NextMoveCommandTime = now + 0.35f;
                                IssueReliableBotMove(bot, breachPos, true, d > 4.5f, 1f, 1f);
                            }
                            return;
                        }
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        // Wait briefly for Flasher partner to stack up near the doorway before kicking open (max 4.5s).
                        var partner = m.BreachPartner;
                        if (partner != null && partner.IsAlive && !partner.IsDowned &&
                            partner.Player != null &&
                            partner.TacticalAction == EchelonTacticalActionType.BreachAndClear &&
                            (partner.Player.Position - breachPos).sqrMagnitude > 4.2f * 4.2f &&
                            (now - m.CommandIssuedTime) < 4.5f)
                        {
                            bot.Steering?.LookToPoint(door.transform.position + Vector3.up * 1.1f);
                            return;
                        }
                        if (now < m.NextBreachInteractAt)
                            return;
                        m.NextBreachInteractAt = now + 0.8f;
                        TryOpenOrBreachDoor(m, door, preferBreach: true);
                        m.BreachDoorOpenedAt = now;
                        if (partner != null) partner.BreachDoorOpenedAt = now;
                        return;
                    }

                    // Wait until the breach/open animation finishes swinging the door physically open (max 2.5s safety timeout)
                    if (m.BreachDoorOpenedAt < 0f) m.BreachDoorOpenedAt = now;
                    if (door.DoorState == EDoorState.Interacting && (now - m.BreachDoorOpenedAt) < 2.5f)
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        bot.Steering?.LookToPoint(m.TacticalActionTarget + Vector3.up * 1.2f);
                        return;
                    }

                    // Door is physically open: wait briefly for partner's flashbang + 1.8s fuse, then breach-assault into the room!
                    // Also handle the seat-order case where Flasher already transitioned to PushAssault earlier this frame.
                    bool partnerAlreadyEntered = m.BreachPartner != null &&
                                                 m.BreachPartner.TacticalAction != EchelonTacticalActionType.BreachAndClear &&
                                                 m.BreachPartner.Order == EchelonOrder.PushAssault;
                    bool partnerReady = m.BreachPartner == null || !m.BreachPartner.IsAlive || m.BreachPartner.IsDowned ||
                                        partnerAlreadyEntered || m.BreachPartner.TacticalGrenadeThrown ||
                                        (now - m.BreachDoorOpenedAt) >= 3.2f;
                    float enterAt = partnerAlreadyEntered
                        ? now
                        : ((m.BreachPartner != null && m.BreachPartner.TacticalGrenadeThrown)
                            ? (m.BreachPartner.LastGrenadeOrderAt + 1.8f)
                            : (m.BreachDoorOpenedAt + 0.45f));
                    if (partnerReady && now >= enterAt)
                    {
                        TransitionBreachMemberToAssault(m, m.TacticalActionTarget, now);
                    }
                    else
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        bot.Steering?.LookToPoint(m.TacticalActionTarget + Vector3.up * 1.2f);
                    }
                    return;
                }

                if (m.BreachRole == EchelonBreachRole.Flasher)
                {
                    Vector3 standPos = ResolveDoorApproachPoint(door, m.Player.Position, lateralOffset: 1.35f);
                    float d = Vector3.Distance(m.Player.Position, standPos);
                    if (d > 3.2f && door.DoorState == EDoorState.Shut)
                    {
                        if (now >= m.NextMoveCommandTime)
                        {
                            m.NextMoveCommandTime = now + 0.35f;
                            IssueReliableBotMove(bot, standPos, true, d > 5.0f, 1f, 1f);
                        }
                        return;
                    }

                    if (door.DoorState == EDoorState.Shut)
                    {
                        // If no Breacher alive, Flasher opens the door herself
                        if (m.BreachPartner == null || !m.BreachPartner.IsAlive || m.BreachPartner.IsDowned)
                        {
                            if (now >= m.NextBreachInteractAt)
                            {
                                m.NextBreachInteractAt = now + 0.8f;
                                TryOpenOrBreachDoor(m, door, preferBreach: true);
                                m.BreachDoorOpenedAt = now;
                            }
                        }
                        else
                        {
                            bot.Sprint(false, false);
                            bot.Mover?.Stop();
                            bot.Steering?.LookToPoint(door.transform.position + Vector3.up * 1.1f);
                        }
                        return;
                    }

                    if (m.BreachDoorOpenedAt < 0f) m.BreachDoorOpenedAt = now;
                    // CRITICAL: Never throw flashbang while the door is still swinging open (EDoorState.Interacting)!
                    if (door.DoorState == EDoorState.Interacting && (now - m.BreachDoorOpenedAt) < 2.5f)
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        bot.Steering?.LookToPoint(m.TacticalActionTarget + Vector3.up * 1.2f);
                        return;
                    }

                    if (!m.TacticalGrenadeThrown)
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        // Throw ONLY non-lethal Flash/Stun through doorway (never frag allies standing 5m outside!)
                        bool thrown =
                            TryThrowTypedGrenade(m, ThrowWeapType.flash_grenade, m.TacticalActionTarget, requireHumanSafe10m: false, isBreachFlash: true) ||
                            TryThrowTypedGrenade(m, ThrowWeapType.stun_grenade, m.TacticalActionTarget, requireHumanSafe10m: false, isBreachFlash: true);
                        m.TacticalGrenadeThrown = true;
                        if (thrown) m.LastGrenadeOrderAt = now;
                        else m.LastGrenadeOrderAt = now - 1.5f; // no flash/stun in rig -> enter quickly after 0.3s
                        return;
                    }

                    if (now >= m.LastGrenadeOrderAt + 1.8f && !IsMemberThrowingGrenadeNow(m))
                    {
                        TransitionBreachMemberToAssault(m, m.TacticalActionTarget, now);
                    }
                    else
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                        bot.Steering?.LookToPoint(m.TacticalActionTarget + Vector3.up * 1.2f);
                    }
                }
            }
        }

        private static void TransitionBreachMemberToAssault(EchelonMemberState m, Vector3 roomTarget, float now)
        {
            Vector3 look = roomTarget - m.Player.Position;
            look.y = 0f;
            if (look.sqrMagnitude < 0.01f) look = m.Player.LookDirection;
            else look.Normalize();

            m.Lock = EchelonLock.None;
            m.GuardAnchor = null;
            m.ReturnFire = false;
            m.HoldFire = false;
            m.Order = EchelonOrder.PushAssault;
            m.AssaultObjectivePoint = roomTarget;
            m.AssaultObjectiveUntil = now + 24.0f;
            m.AssaultPointReached = false;
            m.AssaultClearSince = -1f;
            m.AnchorWatchDirection = look;
            OnOrderIssued(m, clearDistantEnemy: false, clearAllEnemies: false);
            if (!TryAssignAssaultSlot(m, roomTarget, look, false))
            {
                m.AssaultSlot = FindReachableTacticalNavPoint(roomTarget, look, 0f, 0.5f, 2.6f);
                m.AssaultBestRemaining = float.PositiveInfinity;
                m.AssaultProgressAt = m.AssaultMoveCheckAt = now;
            }
            try { m.BotOwner?.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Attack, true, 24f); } catch { }
            if (m.BotOwner != null)
                IssueReliableBotMove(m.BotOwner, m.AssaultSlot, true, false, 1f, 1f);
        }

        private static Vector3 ResolveDoorApproachPoint(Door door, Vector3 fromPos, float lateralOffset = 0f)
        {
            Vector3 pos = door.transform.position;
            try
            {
                Vector3 breakPos = door.GetBreakInPosition(fromPos);
                if (breakPos.sqrMagnitude > 0.01f) pos = breakPos;
            }
            catch { }

            if (Mathf.Abs(lateralOffset) > 0.05f)
            {
                Vector3 toDoor = pos - fromPos;
                toDoor.y = 0f;
                if (toDoor.sqrMagnitude > 0.01f)
                {
                    Vector3 right = Vector3.Cross(Vector3.up, toDoor.normalized);
                    pos += right * lateralOffset;
                }
            }
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                return hit.position;
            return pos;
        }

        private static void TryOpenOrBreachDoor(EchelonMemberState m, Door door, bool preferBreach)
        {
            if (m?.Player == null || door == null) return;
            try
            {
                bool canBreach = preferBreach && door.CanBeBreached && door.DoorState == EDoorState.Shut;
                var action = canBreach ? EInteractionType.Breach : EInteractionType.Open;
                m.Player.ExecuteInteraction(door, new InteractionResult(action));
            }
            catch
            {
                try { m.Player.ExecuteInteraction(door, new InteractionResult(EInteractionType.Open)); } catch { }
            }
        }

        /// <summary>
        /// Priority 125 (`EchelonCombatOrderLayer`) execution pump:
        ///   - FocusFire: locks GoalEnemy onto Commander's marked hostile and engages immediately.
        ///   - SuppressPoint: pours controlled suppressing bursts at target cover/window for 5-8s via SuppressShoot + safe ShootData.
        /// </summary>
        public static void TickCombatOrder(EchelonMemberState m)
        {
            if (!HasActiveCombatOrder(m)) return;
            var bot = m.BotOwner;
            if (bot == null) return;
            float now = Time.time;

            if (m.CombatOrder == EchelonCombatOrderType.FocusFire)
            {
                var targetPlayer = m.FocusTargetPlayer;
                if (targetPlayer == null || targetPlayer.HealthController == null || !targetPlayer.HealthController.IsAlive)
                {
                    m.CombatOrder = EchelonCombatOrderType.None;
                    m.FocusTargetPlayer = null;
                    return;
                }

                try
                {
                    var immediate = FindDirectAlternative(m, 10f);
                    if (immediate != null &&
                        immediate.IsVisible && immediate.CanShoot && !Gfl2Ref.Same(immediate.Person, targetPlayer) &&
                        !IsPlayerDowned(immediate.Person) && bot.BotsGroup?.IsAlly(immediate.Person) != true &&
                        HasDirectLane(m, immediate))
                    {
                        TickSelectedTarget(m, immediate);
                        return;
                    }
                    SyncFocusFireTarget(m, targetPlayer);
                    if (bot.EnemiesController?.EnemyInfos != null &&
                        bot.EnemiesController.EnemyInfos.TryGetValue(targetPlayer, out var ei) && ei != null)
                    {
                        if (ei.IsVisible && Gfl2Ref.Same(ei.Person, targetPlayer))
                        {
                            m.CombatOrderPoint = ei.CurrPosition;
                            EnsureEchelonMovementAuthority(bot);
                            if (bot.BotLay != null && bot.BotLay.IsLay) bot.BotLay.IsLay = false;
                            if (ei.CanShoot && HasDirectLane(m, ei)) bot.Mover?.Stop();
                            var state = TickSelectedTarget(m, ei);
                            if (state == EchelonEngageState.WatchingThreat && (!ei.CanShoot || !HasDirectLane(m, ei)))
                                RepositionForMark(m, now);
                            return;
                        }
                    }
                    if (m.TrackingEnemy != null || bot.ShootData?.Shooting == true) StopEngagementBurst(m, bot);
                    if (m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.MoveToPoint)
                    {
                        bot.Sprint(false, false);
                        bot.Mover?.Stop();
                    }
                    RepositionForMark(m, now);
                    bot.Steering?.LookToPoint(m.CombatOrderPoint + Vector3.up * 1.25f);
                }
                catch { }
                return;
            }

            if (m.CombatOrder == EchelonCombatOrderType.SuppressPoint)
            {
                var role = RoleOf(m);
                if (role == EchelonRole.Sniper || role == EchelonRole.Melee)
                {
                    try { bot.ShootData?.EndShoot(); } catch { }
                    m.CombatOrder = EchelonCombatOrderType.None;
                    m.SuppressInitDone = false;
                    return;
                }
                EnsureEchelonMovementAuthority(bot);
                if (bot.BotLay != null && bot.BotLay.IsLay) bot.BotLay.IsLay = false;
                bot.Sprint(false, false);
                bot.Mover?.Stop();
                bot.SetPose(0.55f);

                // A point order cannot credit a projectile to the previous enemy.
                if (!m.Cycle.TryAttend(Time.frameCount)) return;
                m.Cycle.Bind(0, null);
                Vector3 suppressPt = m.CombatOrderPoint + Vector3.up * 0.95f;
                try
                {
                    if (!m.SuppressInitDone)
                    {
                        m.SuppressInitDone = true;
                        bot.SuppressShoot?.InitToPoint(suppressPt, bot.Memory?.CurCustomCoverPoint);
                    }
                    bot.SuppressShoot?.ManualUpdate();

                    var wm = bot.WeaponManager;
                    if (wm != null && !wm.HaveBullets)
                    {
                        bot.ShootData?.EndShoot();
                        wm.Reload?.TryReload();
                        return;
                    }

                    // Controlled rhythmic suppression bursts (0.65s on / 0.45s off) with strict friendly-fire safety check
                    bool burstOn = ((now - m.CommandIssuedTime) % 1.10f) < 0.65f;
                    Vector3 jitter = new Vector3(
                        Mathf.Sin(now * 3.1f + m.Seat) * 0.35f,
                        Mathf.Cos(now * 2.3f + m.Seat) * 0.22f,
                        Mathf.Sin(now * 2.7f - m.Seat) * 0.35f);
                    Vector3 aimPt = suppressPt + jitter;

                    var aiming = bot.AimingManager?.CurrentAiming;
                    if (aiming != null)
                    {
                        aiming.SetTarget(BotAimTarget.Enemy(aimPt, ELookObstacleType.None));
                        bot.AimingManager.NodeUpdate();
                        if (!HasActiveCombatOrder(m) || m.CombatOrder != EchelonCombatOrderType.SuppressPoint ||
                            !Gfl2Ref.Same(aiming, bot.AimingManager?.CurrentAiming) || wm?.Reload?.Reloading == true)
                        {
                            if (bot.ShootData?.Shooting == true) bot.ShootData.EndShoot();
                            return;
                        }
                        if (burstOn && aiming.IsReady && wm != null && wm.HaveBullets && bot.ShootData != null)
                        {
                            Vector3 weaponRoot = m.Player?.PlayerBones?.WeaponRoot != null
                                ? m.Player.PlayerBones.WeaponRoot.position
                                : (bot.Position + Vector3.up * 1.35f);
                            var port = FireOrigin(bot);
                            var real = aiming.RealTargetPoint;
                            var end = aiming.EndTargetPoint;
                            var solution = ValidBearing(end) ? ClampEndpointToTargetPlane(port, real, end) : real;
                            if (TeamLaneBlocked501(m, port, aimPt, weaponRoot, real, solution, true))
                            {
                                if (bot.ShootData.Shooting) bot.ShootData.EndShoot();
                                ReleaseTeamTrigger501(m);
                                EchelonContactStats.Note(m, "ally");
                                return;
                            }
                            if (!EchelonTacticalSight.Clear(weaponRoot, aiming.RealTargetPoint) ||
                                bot.ShootData.CheckFriendlyFire(weaponRoot, aiming.RealTargetPoint))
                            {
                                if (bot.ShootData.Shooting) bot.ShootData.EndShoot();
                                ReleaseTeamTrigger501(m);
                                return;
                            }
                            if (!bot.ShootData.Shooting)
                            {
                                if (!m.Cycle.TryTrigger(Time.frameCount)) return;
                                try { if (!bot.ShootData.Shoot()) return; }
                                finally { m.Cycle.EndTrigger(); }
                            }
                            if (bot.ShootData.Shooting) m.LastCombatEngageTime = now;
                        }
                        else
                        {
                            if (bot.ShootData?.Shooting == true) bot.ShootData.EndShoot();
                        }
                    }
                    else
                    {
                        bot.Steering?.LookToPoint(aimPt);
                        if (bot.ShootData?.Shooting == true) bot.ShootData.EndShoot();
                    }
                }
                catch { }
            }
        }
    }

    internal sealed partial class EchelonRaidManager
    {
        private static Player FindCrosshairHostile(Player mainPlayer, Ray ray, float maxDist, out Vector3 lockPoint) =>
            FindCrosshairTarget(mainPlayer, ray, maxDist, out lockPoint, out _);

        private static Player FindCrosshairTarget(Player mainPlayer, Ray ray, float maxDist,
            out Vector3 lockPoint, out bool protectedPoint)
        {
            protectedPoint = false;
            lockPoint = default;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var players = world?.AllAlivePlayersList;
            if (players == null) return null;
            Player best = null;
            float bestAngle = 7.5f;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || Gfl2Ref.Same(p, mainPlayer) || p.HealthController?.IsAlive != true) continue;
                if ((p.Position - mainPlayer.Position).sqrMagnitude > maxDist * maxDist) continue;
                EchelonTacticalSight.BodyPoints(p, out var chest, out var head);
                bool torso = EchelonTacticalSight.TryAimPart(ray, chest, ref bestAngle);
                bool face = head != chest && EchelonTacticalSight.TryAimPart(ray, head, ref bestAngle);
                if (!torso && !face) continue;
                // Evaluate the nearest angular hit before allowing automatic point
                // suppression. A protected actor under the crosshair is not empty ground.
                var enemyGroup = p.AIData?.BotOwner?.BotsGroup;
                protectedPoint = !p.IsAI || EchelonRuntime.IsEchelonProfile(p.ProfileId) ||
                    EchelonRuntime.IsPlayerDowned(p) || EchelonRuntime.IsForbiddenNeutralTarget(p) ||
                    EchelonRuntime.AlliedBotsGroup?.IsAlly(p) == true || enemyGroup == null ||
                    enemyGroup.IsAlly(mainPlayer) || !IsWildHostileToCommander(p, enemyGroup, mainPlayer);
                if (protectedPoint)
                {
                    best = null;
                    lockPoint = default;
                    continue;
                }
                lockPoint = face ? head : chest;
                best = p;
            }
            return best;
        }

        /// <summary>
        /// Priority 125 dispatcher: Crosshair Focus-Fire (if hostile under crosshair) OR Sustained Point Suppression (6.5s).
        /// </summary>
        private void IssueFocusFireOrSuppressOrder(
            Player mainPlayer,
            EchelonTarget target,
            int overrideSeatMask = 0,
            bool forceSuppress = false,
            bool forceFocus = false,
            bool fromVoicePhrase = false)
        {
            int mask = EchelonRuntime.SelectSeats(target);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;

            bool protectedPoint = false;
            Player focusEnemy = !forceSuppress ? FindCrosshairTarget(mainPlayer,
                EchelonTacticalSight.AimRay(mainPlayer), EchelonTacticalSight.FocusRange, out _, out protectedPoint) : null;
            if (protectedPoint)
            {
                NotificationManagerClass_Notify(ExiliumLanguage.Choice("准星处为非敌对目标，已取消指令", "Non-hostile target. Order cancelled."));
                return;
            }
            if (forceFocus && focusEnemy == null)
            {
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"No visible target within {EchelonTacticalSight.FocusRange:F0} m." : $"准星 {EchelonTacticalSight.FocusRange:F0} 米内未发现可见的敌方目标"));
                return;
            }

            float now = Time.time;
            int applied = 0;
            int appliedMask = 0;
            EchelonMemberState firstResponder = null;

            if (focusEnemy != null)
            {
                var known = focusEnemy.Position;
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    int bit = 1 << (m.Seat - 1);
                    if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned || EchelonRuntime.ShouldEnforceHoldFireLayer(m)) continue;
                    if (EchelonRuntime.RoleOf(m) == EchelonRole.Melee) continue;
                    if (!EchelonRuntime.ApplyFocusMark(m, focusEnemy, known, now)) continue;
                    applied++;
                    appliedMask |= bit;
                    if (firstResponder == null) firstResponder = m;
                }
                NotificationManagerClass_Notify(applied == 0
                    ? ExiliumLanguage.Choice("当前没有可响应集火的队员（请先解除停火）", "No units can focus fire. Cancel Hold Fire first.")
                    : (ExiliumLanguage.Active ? $"Focus fire ordered · Units: {applied}" : $"【集火标靶】已指示 {applied} 名队员集中火力打击目标！"));
                if (applied > 0)
                {
                    EchelonRuntime.SetOrderBeacon(appliedMask, "Combat", focusEnemy.Position, ExiliumLanguage.Choice("🎯 集火目标", "Focus target"), new Color(1.0f, 0.28f, 0.22f, 0.96f), 5.0f);
                    if (fromVoicePhrase) spokenOrderSeats = appliedMask;
                    if (!fromVoicePhrase)
                    {
                        EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "QuickAck",
                            EPhraseTrigger.Fire, isMajorOrder: true, wingmanCategory: "Assault",
                            targetSeatMask: appliedMask, silent: false, fallbackResponder: firstResponder);
                    }
                }
                return;
            }

            // Sustained Point Suppression (5-8s, default 6.5s)
            if (!TryOrderPoint(mainPlayer, EchelonWheelActionKind.FocusOrSuppress, out var suppressPt, out float aimDist)) return;
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned || EchelonRuntime.ShouldEnforceHoldFireLayer(m)) continue;
                var role = EchelonRuntime.RoleOf(m);
                if (role == EchelonRole.Melee || role == EchelonRole.Sniper) continue;
                m.CombatOrder = EchelonCombatOrderType.SuppressPoint;
                m.CombatOrderPoint = suppressPt;
                m.CombatOrderUntil = now + 6.5f;
                m.SuppressInitDone = false;
                m.CommandIssuedTime = now;
                applied++;
                appliedMask |= bit;
                if (firstResponder == null) firstResponder = m;
            }
            NotificationManagerClass_Notify(applied == 0
                ? ExiliumLanguage.Choice("当前没有可实施火力压制的队员", "No units available to suppress.")
                : (ExiliumLanguage.Active ? $"Suppressing · Units: {applied} ({aimDist:F0}m · 6.5s)" : $"【定点压制】{applied} 名队员正在向目标点倾泻压制火力（{aimDist:F0}m · 6.5s）！"));
            if (applied > 0)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Combat", suppressPt, ExiliumLanguage.Choice("🔥 定点压制", "Suppress here"), new Color(1.0f, 0.62f, 0.16f, 0.96f), 6.0f);
                if (fromVoicePhrase) spokenOrderSeats = appliedMask;
                if (!fromVoicePhrase)
                {
                    EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "Cover",
                        EPhraseTrigger.Suppress, isMajorOrder: true, wingmanCategory: "Cover",
                        targetSeatMask: appliedMask, silent: false, fallbackResponder: firstResponder);
                }
            }
        }

        /// <summary>
        /// Persistent Sniper Priority Attack Zone (Item 4):
        /// Snipers hold their current post/cover (never blindly rush or shoot empty air), watch the designated R=16m
        /// zone, and engage ONLY real visible hostiles inside the zone (plus <=12.5m CQB self-defense / personal under-fire).
        /// Stays active indefinitely until a new order is issued to that sniper.
        /// </summary>
        private void IssueSniperPriorityZoneOrder(
            Player mainPlayer,
            EchelonTarget target,
            int overrideSeatMask = 0,
            bool fromVoicePhrase = false)
        {
            if (mainPlayer == null) return;
            int mask = EchelonRuntime.SelectSeats(target);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;

            Player aimedEnemy = FindCrosshairHostile(mainPlayer,
                EchelonTacticalSight.AimRay(mainPlayer), EchelonTacticalSight.PriorityRange, out _);
            Vector3 zonePt;
            float aimDist;
            if (aimedEnemy != null)
            {
                zonePt = aimedEnemy.Position;
                aimDist = Vector3.Distance(mainPlayer.Position, zonePt);
            }
            else
            {
                if (!TryOrderPoint(mainPlayer, EchelonWheelActionKind.SniperPriorityZone, out zonePt, out aimDist)) return;
            }

            const float priorityZoneRadius = 16f;
            float now = Time.time;
            int applied = 0;
            int appliedMask = 0;
            EchelonMemberState firstResponder = null;

            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                if (EchelonRuntime.RoleOf(m) != EchelonRole.Sniper) continue;

                bool wasOverwatch = m.Lock == EchelonLock.SniperOverwatch;
                bool wasAnchored = m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.MoveToPoint;

                EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: false, clearAllEnemies: false);

                if (!wasOverwatch && !wasAnchored)
                {
                    m.Order = EchelonOrder.HoldPosition;
                    m.HoldAnchor = EchelonRuntime.FindHoldCover(m.BotOwner, m.Player.Position);
                    m.WaypointAnchorReached = Vector3.Distance(m.Player.Position, m.HoldAnchor) <= 2.2f;
                    m.UrgentRegroupUntil = 0f;
                    m.AssaultObjectiveUntil = 0f;
                }

                m.OverwatchSweepAligned = false;
                m.HoldFire = false;
                m.ReturnFire = false;
                m.HasSniperPriorityZone = true;
                m.SniperPriorityZonePoint = zonePt;
                m.SniperPriorityZoneRadius = priorityZoneRadius;
                m.CommandIssuedTime = now;

                Vector3 toZone = zonePt - m.Player.Position;
                toZone.y = 0f;
                if (toZone.sqrMagnitude > 0.01f)
                    m.AnchorWatchDirection = toZone.normalized;

                try
                {
                    m.BotOwner?.ShootData?.EndShoot();
                    m.BotOwner?.Tactic?.SetTactic(BotsGroup.BotCurrentTactic.Ambush, false, -1f);
                }
                catch { }

                applied++;
                appliedMask |= bit;
                if (firstResponder == null) firstResponder = m;
            }

            if (applied == 0)
            {
                NotificationManagerClass_Notify(ExiliumLanguage.Choice("当前没有可响应定点优先攻击的狙击队员", "No snipers available for this zone."));
                return;
            }

            EchelonRuntime.SetOrderBeacon(appliedMask,
                "SniperPriority",
                zonePt,
                ExiliumLanguage.Choice("🎯 狙击优先攻击区", "Sniper priority zone"),
                new Color(0.96f, 0.28f, 0.42f, 0.96f),
                8.5f,
                radiusMeters: priorityZoneRadius);

            NotificationManagerClass_Notify(
                (ExiliumLanguage.Active ? $"Snipers assigned: {applied} ({aimDist:F0}m · R{priorityZoneRadius:F0}m) until new orders." : $"【狙击优先攻击】{applied} 名狙击队员已锁定目标区域（{aimDist:F0}m · R{priorityZoneRadius:F0}m · 持续至下达新指令）！"));

            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "QuickAck",
                    EPhraseTrigger.Look, isMajorOrder: true, wingmanCategory: "Defense",
                    targetSeatMask: appliedMask, silent: false, fallbackResponder: firstResponder);
            }
        }

        /// <summary>
        /// Priority 170 dispatcher:
        ///   - If targeting Medic or forceSmoke: Medic throws smoke grenade at crosshair / retreat lane (Medic-exclusive!).
        ///   - If crosshair aims at a shut door (within 28m): Joint Defender + Vanguard Breach & Clear (excludes Medic!).
        ///   - Otherwise: Vanguard/Defender throws tactical frag/flash grenade at crosshair with >=10m human safety!
        /// </summary>
        private void IssueBreachOrGrenadeOrder(
            Player mainPlayer,
            EchelonTarget target,
            int overrideSeatMask = 0,
            bool forceSmoke = false,
            bool fromVoicePhrase = false)
        {
            int mask = EchelonRuntime.SelectSeats(target);
            if (overrideSeatMask != 0) mask &= overrideSeatMask;
            float now = Time.time;

            if (forceSmoke || target == EchelonTarget.Medic)
            {
                if (!TryOrderPoint(mainPlayer, EchelonWheelActionKind.SmokeCover, out var smokePt, out float dSmoke)) return;
                EchelonMemberState medicThrower = null;
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    int bit = 1 << (m.Seat - 1);
                    if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                    if (EchelonRuntime.RoleOf(m) != EchelonRole.Medic) continue;
                    if (m.BotOwner?.WeaponManager?.Grenades?.HaveGrenadeOfType(ThrowWeapType.smoke_grenade) == true)
                    {
                        medicThrower = m;
                        break;
                    }
                }
                if (medicThrower == null)
                {
                    NotificationManagerClass_Notify(ExiliumLanguage.Choice("医疗队员当前未携带烟雾弹", "Medics have no smoke grenades."));
                    return;
                }
                EchelonRuntime.ClearTacticalAndCombatOrders(medicThrower);
                medicThrower.TacticalAction = EchelonTacticalActionType.ThrowGrenade;
                medicThrower.TacticalGrenadeType = ThrowWeapType.smoke_grenade;
                medicThrower.TacticalActionTarget = smokePt;
                medicThrower.TacticalActionUntil = now + ThrowOrderDuration(medicThrower.Player.Position, smokePt);
                medicThrower.TacticalGrenadeThrown = false;
                EchelonRuntime.SetTacticalBeacon("Smoke", smokePt, ExiliumLanguage.Choice("☁ 烟雾掩护点", "Smoke here"), new Color(0.66f, 0.86f, 0.98f, 0.95f), 6.5f);
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(medicThrower.Nickname)} · Smoke out ({dSmoke:F0}m)" : $"{medicThrower.Nickname} · 正在向目标点拉烟掩护（{dSmoke:F0}m）！"));
                if (!fromVoicePhrase)
                {
                    EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "Cmd_CoverMe",
                        EPhraseTrigger.CoverMe, false, "Cover", 1 << (medicThrower.Seat - 1),
                        silent: false, singleResponder: medicThrower);
                }
                return;
            }

            // Check for Joint Breach & Clear on a shut door under crosshair (Defender + Vanguard, strictly NO Medic!)
            var shutDoor = EchelonTacticalSight.FindDoor(EchelonTacticalSight.AimRay(mainPlayer));
            if (shutDoor != null && shutDoor.DoorState == EDoorState.Shut)
            {
                if (TryDispatchJointBreachAndClear(mainPlayer, shutDoor, mask, fromVoicePhrase))
                    return;
            }

            // Otherwise dispatch a tactical Frag / Flash grenade throw at crosshair point
            if (!TryOrderPoint(mainPlayer, EchelonWheelActionKind.BreachOrGrenade, out var nadePt, out float dNade)) return;
            if ((nadePt - mainPlayer.Position).sqrMagnitude < 10.0f * 10.0f)
            {
                NotificationManagerClass_Notify(ExiliumLanguage.Choice("目标距离指挥官不足 10m，已拦截投雷防止误伤！", "Grenade cancelled. Target within 10 m of Commander."));
                return;
            }

            EchelonMemberState thrower = null;
            ThrowWeapType chosenType = ThrowWeapType.frag_grenade;
            ThrowWeapType[] priorityTypes = { ThrowWeapType.frag_grenade, ThrowWeapType.flash_grenade, ThrowWeapType.stun_grenade };
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                var role = EchelonRuntime.RoleOf(m);
                if (role == EchelonRole.Medic || role == EchelonRole.Sniper || role == EchelonRole.Melee) continue;
                var g = m.BotOwner?.WeaponManager?.Grenades;
                if (g == null) continue;
                for (int t = 0; t < priorityTypes.Length; t++)
                {
                    if (g.HaveGrenadeOfType(priorityTypes[t]))
                    {
                        thrower = m;
                        chosenType = priorityTypes[t];
                        break;
                    }
                }
                if (thrower != null) break;
            }

            if (thrower == null)
            {
                NotificationManagerClass_Notify(ExiliumLanguage.Choice("当前分队中没有携带破片/闪光弹的队员", "No frag or flash grenades available."));
                return;
            }

            EchelonRuntime.ClearTacticalAndCombatOrders(thrower);
            thrower.TacticalAction = EchelonTacticalActionType.ThrowGrenade;
            thrower.TacticalGrenadeType = chosenType;
            thrower.TacticalActionTarget = nadePt;
            thrower.TacticalActionUntil = now + ThrowOrderDuration(thrower.Player.Position, nadePt);
            thrower.TacticalGrenadeThrown = false;
            EchelonRuntime.SetTacticalBeacon(
                "Grenade",
                nadePt,
                chosenType == ThrowWeapType.frag_grenade ? ExiliumLanguage.Choice("💣 破片雷落点", "Frag here") : ExiliumLanguage.Choice("⚡ 闪光雷落点", "Flash here"),
                new Color(1.0f, 0.42f, 0.18f, 0.96f),
                5.0f);
            NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(thrower.Nickname)} · Grenade out ({dNade:F0}m)" : $"{thrower.Nickname} · 正在向目标投掷战术手雷（{dNade:F0}m）！"));
            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "QuickAck",
                    EPhraseTrigger.OnGrenade, isMajorOrder: true, wingmanCategory: "Assault",
                    targetSeatMask: 1 << (thrower.Seat - 1), silent: false, singleResponder: thrower);
            }
        }

        private bool TryDispatchJointBreachAndClear(Player mainPlayer, Door door, int mask, bool fromVoicePhrase)
        {
            EchelonMemberState breacher = null;
            EchelonMemberState flasher = null;

            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                var role = EchelonRuntime.RoleOf(m);
                if (role == EchelonRole.Medic || role == EchelonRole.Sniper || role == EchelonRole.Melee) continue;
                if (role == EchelonRole.Defender && breacher == null) breacher = m;
                else if (role == EchelonRole.Vanguard && flasher == null) flasher = m;
            }
            // Fallback: if no Defender, let first Vanguard breach and second Vanguard flash
            if (breacher == null)
            {
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    int bit = 1 << (m.Seat - 1);
                    if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned || Gfl2Ref.Same(m, flasher)) continue;
                    var role = EchelonRuntime.RoleOf(m);
                    if (role == EchelonRole.Vanguard || role == EchelonRole.Defender) { breacher = m; break; }
                }
            }
            // Standalone / Demo fallback (no class roles): allow any eligible alive member to breach + optional 2nd to flash
            if (breacher == null && flasher == null && EchelonRuntime.ResolveRole == null)
            {
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    int bit = 1 << (m.Seat - 1);
                    if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                    if (breacher == null) breacher = m;
                    else if (flasher == null) { flasher = m; break; }
                }
            }
            if (breacher == null && flasher == null) return false;
            if (breacher == null) { breacher = flasher; flasher = null; }

            Vector3 camFwd = mainPlayer.LookDirection;
            camFwd.y = 0f;
            if (camFwd.sqrMagnitude < 0.001f) camFwd = Vector3.forward;
            else camFwd.Normalize();
            Vector3 roomCenter = door.transform.position + camFwd * 4.2f;
            if (NavMesh.SamplePosition(roomCenter, out NavMeshHit roomHit, 3.5f, NavMesh.AllAreas))
                roomCenter = roomHit.position;

            float now = Time.time;
            int appliedMask = 0;

            EchelonRuntime.ClearTacticalAndCombatOrders(breacher);
            breacher.Lock = EchelonLock.None;
            breacher.GuardAnchor = null;
            breacher.HoldFire = breacher.ReturnFire = false;
            breacher.TacticalAction = EchelonTacticalActionType.BreachAndClear;
            breacher.BreachRole = EchelonBreachRole.Breacher;
            breacher.BreachPartner = flasher;
            breacher.TacticalDoor = door;
            breacher.TacticalActionTarget = roomCenter;
            breacher.TacticalActionUntil = now + 14.0f;
            breacher.CommandIssuedTime = now;
            appliedMask |= 1 << (breacher.Seat - 1);

            if (flasher != null)
            {
                EchelonRuntime.ClearTacticalAndCombatOrders(flasher);
                flasher.Lock = EchelonLock.None;
                flasher.GuardAnchor = null;
                flasher.HoldFire = flasher.ReturnFire = false;
                flasher.TacticalAction = EchelonTacticalActionType.BreachAndClear;
                flasher.BreachRole = EchelonBreachRole.Flasher;
                flasher.BreachPartner = breacher;
                flasher.TacticalDoor = door;
                flasher.TacticalActionTarget = roomCenter;
                flasher.TacticalActionUntil = now + 14.0f;
                flasher.CommandIssuedTime = now;
                appliedMask |= 1 << (flasher.Seat - 1);
            }

            EchelonRuntime.SetOrderBeacon(appliedMask,
                "Door",
                door.transform.position,
                flasher != null ? ExiliumLanguage.Choice("⚡ 联合破门抛闪", "Breach and flash") : ExiliumLanguage.Choice("⚡ 破门清房", "Breach and clear"),
                new Color(1.0f, 0.52f, 0.16f, 0.96f),
                6.0f);

            string msg = flasher != null
                ? (ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(breacher.Nickname)} · Breaching + {ExiliumLanguage.Display(flasher.Nickname)} · Flash" : $"【联合破门抛闪】{breacher.Nickname} 破门顶前 + {flasher.Nickname} 抛闪协同清房！")
                : (ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(breacher.Nickname)} · Breaching" : $"【破门突击】{breacher.Nickname} 正在破门突入！");
            NotificationManagerClass_Notify(msg);

            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "Cmd_DoorAction",
                    EPhraseTrigger.OpenDoor, isMajorOrder: true, wingmanCategory: "Assault",
                    targetSeatMask: appliedMask, silent: false, fallbackResponder: breacher);
            }
            return true;
        }

        // The grenadier must first move within throwing distance. Keep the original
        // execution window once in range, without extending grenade flight or reach.
        private static float ThrowOrderDuration(Vector3 start, Vector3 point) =>
            9f + Mathf.Max(0f, Mathf.Min(Vector3.Distance(start, point), EchelonTacticalSight.NormalRange) - 28f) / 3f;

        private void IssueDoorOpenOrBreachOrder(Player mainPlayer, bool fromVoicePhrase = false)
        {
            var door = EchelonTacticalSight.FindDoor(EchelonTacticalSight.AimRay(mainPlayer));
            if (door == null || door.DoorState != EDoorState.Shut) return;

            int squadMask = EchelonRuntime.SelectSeats(EchelonTarget.Squad);
            EchelonMemberState nearest = null;
            float bestSq = float.MaxValue;
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((squadMask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                if (EchelonRuntime.RoleOf(m) == EchelonRole.Medic) continue;
                float dSq = (m.Player.Position - door.transform.position).sqrMagnitude;
                if (dSq < bestSq) { bestSq = dSq; nearest = m; }
            }
            if (nearest == null) return;

            EchelonRuntime.ClearTacticalAndCombatOrders(nearest);
            nearest.TacticalAction = EchelonTacticalActionType.OpenDoor;
            nearest.TacticalDoor = door;
            nearest.TacticalActionUntil = Time.time + 10.0f;
            EchelonRuntime.SetOrderBeacon(1 << (nearest.Seat - 1), "Door", door.transform.position, ExiliumLanguage.Choice("🚪 前往开门", "Opening door"), new Color(0.98f, 0.84f, 0.36f, 0.95f), 5.5f);
            NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"{ExiliumLanguage.Display(nearest.Nickname)} · Opening door" : $"{nearest.Nickname} · 前往开门"));
            if (fromVoicePhrase) spokenOrderSeats = 1 << (nearest.Seat - 1);
            if (!fromVoicePhrase)
            {
                EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "Cmd_DoorAction",
                    EPhraseTrigger.OpenDoor, false, "Movement", 1 << (nearest.Seat - 1),
                    silent: nearest.HoldFire, singleResponder: nearest);
            }
        }

        private void IssueFlankOrder(Player mainPlayer, bool left, bool fromVoicePhrase = false)
        {
            int mask = EchelonRuntime.SelectSeats(EchelonTarget.Squad, offensive: true);
            if (mask == 0) return;

            Vector3 fwd = mainPlayer.LookDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            else fwd.Normalize();

            float angle = left ? -58f : 58f;
            Vector3 flankPoint = EchelonRuntime.FindReachableTacticalNavPoint(mainPlayer.Position, fwd, angle, 15.0f, 3.5f);
            float now = Time.time;
            int applied = 0;
            int appliedMask = 0;
            EchelonMemberState first = null;

            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                int bit = 1 << (m.Seat - 1);
                if ((mask & bit) == 0 || !m.IsAlive || m.IsDowned) continue;
                m.Order = EchelonOrder.MoveToPoint;
                m.TacticalWaypoint = EchelonRuntime.FindHoldCover(m.BotOwner,
                    EchelonRuntime.FindReachableTacticalNavPoint(flankPoint, fwd, (m.Seat % 2 == 0 ? 45f : -45f), 1.4f, 2.2f));
                m.AnchorWatchDirection = Quaternion.Euler(0f, left ? 40f : -40f, 0f) * fwd;
                m.WaypointAnchorReached = false;
                m.UrgentRegroupUntil = 0f;
                m.AssaultObjectiveUntil = 0f;
                EchelonRuntime.OnOrderIssued(m, clearDistantEnemy: true, clearAllEnemies: m.HoldFire);
                applied++;
                appliedMask |= bit;
                if (first == null) first = m;
            }
            if (applied > 0)
            {
                EchelonRuntime.SetOrderBeacon(appliedMask, "Flank", flankPoint, left ? ExiliumLanguage.Choice("↰ 左侧包抄", "Flank left") : ExiliumLanguage.Choice("↱ 右侧包抄", "Flank right"), new Color(0.38f, 0.86f, 0.98f, 0.95f), 5.0f);
                NotificationManagerClass_Notify((ExiliumLanguage.Active ? $"Flanking {(left ? "left" : "right")} · Units: {applied}" : $"【翼侧包抄】{applied} 名队员向{(left ? "左翼" : "右翼")}机动包抄！"));
                if (fromVoicePhrase) spokenOrderSeats = appliedMask;
                if (!fromVoicePhrase)
                {
                    EmitCommanderOrderFeedback(mainPlayer, EInteraction.ThereGesture, "Order_MoveToPoint",
                        left ? EPhraseTrigger.LeftFlank : EPhraseTrigger.RightFlank, false, "Movement",
                        appliedMask, silent: false, fallbackResponder: first);
                }
            }
        }
    }
}
