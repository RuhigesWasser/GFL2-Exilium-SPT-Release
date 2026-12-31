using EFT;
using EFT.Ballistics;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class EchelonResponseMetrics
    {
        // Delayed until an active observer has found the seat. No combat decision
        // or grenade timer is evaluated on behalf of a disabled observer.
        static partial void ReadCommanderWait(EchelonMemberState member, ref string stage)
        {
            if (stage != "busy") return;
            try
            {
                bool grenade = Time.time < member.GrenadeBusyUntil ||
                    EchelonRuntime.IsMemberThrowingGrenadeNow(member);
                stage = EchelonRuntime.CommanderWait(member, grenade);
            }
            catch { stage = "busy"; }
        }
    }

    public static partial class EchelonRuntime
    {
        // This interrupt overlays the current order. It owns neither the player's orders nor EFT visibility.
        private static IPlayer commanderAttacker;
        private static Vector3 commanderFireOrigin;
        private static float commanderAlertSince, commanderAlertUntil, commanderTurnUntil;
        private static float nextCommanderReport;
        private static int commanderResponseId, lastCommanderHitFrame = -1;

        private static void ResetCommanderFire()
        {
            commanderAttacker = null;
            commanderFireOrigin = default;
            commanderAlertSince = commanderAlertUntil = commanderTurnUntil = 0f;
            nextCommanderReport = 0f;
            commanderResponseId = 0;
            lastCommanderHitFrame = -1;
            EchelonResponseMetrics.Reset();
        }

        internal static void NoteCommanderFire(Player commander, DamageInfo hit)
        {
            try
            {
                if (commander == null || hit == null || ActiveMembers.Count == 0 || LootSettledForCurrentRaid ||
                    !DemoFrameArmor.IsCombatDamageType(hit.DamageType))
                    return;
                var attacker = hit.Player?.iPlayer;
                if (attacker == null || Gfl2Ref.Same(attacker, commander) || attacker.HealthController?.IsAlive != true ||
                    IsForbiddenNeutralTarget(attacker) || IsPlayerDowned(attacker) || AlliedBotsGroup?.IsAlly(attacker) == true)
                    return;

                float now = Time.time;
                bool alerted = now < commanderAlertUntil;
                bool continuing = alerted && Gfl2Ref.Same(attacker, commanderAttacker);
                // ApplyDamageInfo and ManageAggressor can both describe the same shot.
                if (continuing && lastCommanderHitFrame == Time.frameCount) return;
                Vector3 origin = attacker.Position;
                if (!(origin.sqrMagnitude < float.MaxValue)) return;

                // Commit before any optional group or rescue callbacks. An absent group cannot eat the alert.
                // React once per alert. Alternating attackers must not keep the entire squad in wind-up.
                if (!alerted) commanderAlertSince = now;
                if (!continuing) unchecked { ++commanderResponseId; }
                lastCommanderHitFrame = Time.frameCount;
                commanderAttacker = attacker;
                commanderFireOrigin = origin;
                commanderAlertUntil = now + 8f;
                commanderTurnUntil = now + 2.5f;
                LastSquadHitTime = CommanderLastHitTime = now;
                EchelonResponseMetrics.Alert(commanderResponseId, attacker);
                if (!continuing)
                {
                    foreach (var m in ActiveMembers)
                    {
                        try
                        {
                            // Snapshot this before group notifications can redirect an unrelated burst.
                            var bot = m?.BotOwner;
                            if (bot != null) EchelonResponseMetrics.Mark(m, "report");
                            if (bot?.ShootData?.Shooting == true && Gfl2Ref.Same(bot.Memory?.GoalEnemy?.Person, attacker))
                                m.ContinuingFireId = commanderResponseId;
                        }
                        catch { }
                    }
                }
                try { EchelonRescueSystem.NoteIncomingFire(attacker); } catch { }

                // Share a sound/impact report, never assert that every member has line of sight.
                var group = AlliedBotsGroup;
                if (group == null || (continuing && now < nextCommanderReport)) return;
                nextCommanderReport = now + 0.25f;
                try { if (!group.IsEnemy(attacker)) group.AddEnemy(attacker, EBotEnemyCause.addCauseGroup); }
                catch { }
                foreach (var m in ActiveMembers)
                {
                    try
                    {
                        if (m?.BotOwner == null || !m.IsAlive || m.IsDowned || !Gfl2Ref.Same(m.Commander, commander))
                            continue;
                        group.ReportAboutEnemy(attacker, EEnemyPartVisibleType.Sence, m.BotOwner);
                        break; // One squad report. Each brain resolves its own EnemyInfo independently.
                    }
                    catch { }
                }
                try { group.SetEnemyPos(attacker, origin, EEnemyPartVisibleType.Sence); } catch { }

                // A group may already know an enemy while one member is missing that entry.
                // Reuse only the group's real contact. AddEnemyInfo still runs EFT's normal checks.
                var known = group.Enemies;
                if (known == null || !group.IsEnemy(attacker) || !known.TryGetValue(attacker, out var shared) ||
                    shared == null || !Gfl2Ref.Same(shared.Player, attacker)) return;
                foreach (var m in ActiveMembers)
                {
                    try
                    {
                        var bot = m?.BotOwner;
                        if (bot == null || !m.IsAlive || m.IsDowned || !Gfl2Ref.Same(m.Commander, commander) ||
                            !Gfl2Ref.Same(bot.BotsGroup, group)) continue;
                        var contacts = bot.EnemiesController?.EnemyInfos;
                        if (contacts != null && !contacts.ContainsKey(attacker))
                            bot.Memory?.AddEnemyInfo(attacker, shared, false);
                        if (contacts?.ContainsKey(attacker) == true) EchelonResponseMetrics.Mark(m, "contact");
                    }
                    catch { } // A despawning or not-yet-ready bot must not block the following seats.
                }
            }
            catch { } // Never propagate an expired IL2CPP reference into the damage routine.
        }

        // Preserve an existing group entry while its damage alert, assigned mark or
        // recent personal observation is live. This never renews the observation.
        internal static bool RetainAttacker(BotsGroup group, IPlayer person, BotHostilityStatus next)
        {
            if ((next != BotHostilityStatus.Neutral && next != BotHostilityStatus.Warn) ||
                group == null || person == null || !Gfl2Ref.Same(group, AlliedBotsGroup)) return false;
            try
            {
                float now = Time.time;
                bool hit = now < commanderAlertUntil && Gfl2Ref.Same(person, commanderAttacker);
                var seats = ActiveMembers;
                for (int i = 0; i < seats.Count; ++i)
                {
                    var seat = seats[i];
                    if (seat == null) continue;
                    bool marked = false;
                    if (!hit)
                    {
                        marked = seat.CombatOrder == EchelonCombatOrderType.FocusFire &&
                            now < seat.CombatOrderUntil && Gfl2Ref.Same(seat.FocusTargetPlayer, person);
                        if (!marked && !(now < seat.InitiativeUntil && Gfl2Ref.Same(seat.InitiativeTarget, person))) continue;
                        // Do not call the fire-policy helper here. Its close-contact
                        // branch can assign GoalEnemy in the middle of EFT's sweep.
                        if (seat.HoldFire || (seat.ReturnFire && now - LastSquadHitTime > 8f) ||
                            seat.HasUrgentRescueTask || seat.IsBagOpenByCommander || seat.Player == null ||
                            !Gfl2Ref.Same(seat.BotOwner?.GetPlayer, seat.Player)) continue;
                    }
                    if (seat.Commander == null || !seat.IsAlive || seat.IsDowned ||
                        !Gfl2Ref.Same(seat.BotOwner?.BotsGroup, group)) continue;
                    if (!group.IsEnemy(person) || group.IsAlly(person) || !person.IsAI ||
                        person.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(person) ||
                        IsPlayerDowned(person)) return false;
                    var known = group.Enemies;
                    if (known == null || !known.TryGetValue(person, out var shared) ||
                        shared == null || !Gfl2Ref.Same(shared.Player, person)) return false;
                    var opponent = person.AIData?.BotOwner;
                    var other = opponent?.BotsGroup;
                    if (other == null || !Gfl2Ref.Same(opponent.GetPlayer, person) ||
                        Gfl2Ref.Same(group, other) || IsBtrGroup(other)) return false;
                    if (other.IsAlly(seat.Commander) || (!hit && other.IsAlly(seat.Player))) continue;
                    if (!hit) EchelonContactStats.Note(seat, marked ? "retainFocus" : "retainInitiative");
                    EchelonContactStats.Note(seat, next == BotHostilityStatus.Warn ? "retainWarn" : "retainNeutral");
                    return true;
                }
            }
            catch { }
            return false;
        }

        // BEGIN RESPONSE SELECTION
        private static bool CanAnswerCommanderHit(EchelonMemberState member)
        {
            if (Time.time >= commanderAlertUntil || commanderAttacker == null || member == null ||
                member.HoldFire || member.IsDowned || member.BotOwner == null || !member.IsAlive)
                return false;
            try
            {
                return commanderAttacker.HealthController?.IsAlive == true && !IsForbiddenNeutralTarget(commanderAttacker) &&
                    !IsPlayerDowned(commanderAttacker) && AlliedBotsGroup?.IsAlly(commanderAttacker) != true;
            }
            catch { return false; }
        }

        private static bool CanInterruptFollow(EchelonMemberState member, bool requireFollow = true,
            bool answeringDuringFocus = false) =>
            member.Commander != null && !member.IsBagOpenByCommander &&
            (!requireFollow || (member.Order == EchelonOrder.Follow && member.Lock == EchelonLock.None)) &&
            member.MedicRequestedUntil <= Time.time && member.MeleeChargeUntil <= Time.time &&
            member.TacticalAction == EchelonTacticalActionType.None &&
            !(member.HasUrgentRescueTask && member.IsPrimaryRescuer) &&
            (member.CombatOrder == EchelonCombatOrderType.None || Time.time >= member.CombatOrderUntil ||
             answeringDuringFocus) &&
            !ShouldEnforceHoldFireLayer(member) && !IsMemberBusyWithGrenade(member) &&
            !(ShouldRunMeleeTacticsHook?.Invoke(member) ?? false);

        // A reload alone must not strand anyone in the open. The weapon
        // controller and native memory must agree before giving up a flank.
        private static bool ReloadingInCover(BotOwner bot) =>
            bot?.WeaponManager?.Reload?.Reloading == true && bot.Memory?.IsInCover == true;

        private static bool PrioritizeCommanderFire(EchelonMemberState member) =>
            CanAnswerCommanderHit(member) && CanInterruptFollow(member, answeringDuringFocus: CanAnswerDuringFocus(member));

        // A crosshair order reserves a usable shot, not the entire alert window. Leave the
        // mark and its deadline intact so the next clear frame can resume that order.
        private static bool CanAnswerDuringFocus(EchelonMemberState member)
        {
            if (member.CombatOrder != EchelonCombatOrderType.FocusFire || Time.time >= member.CombatOrderUntil ||
                member.FocusTargetPlayer == null || member.HasUrgentRescueTask || commanderAttacker == null ||
                Gfl2Ref.Same(member.FocusTargetPlayer, commanderAttacker)) return false;
            var bot = member.BotOwner;
            var contacts = bot?.EnemiesController?.EnemyInfos;
            if (contacts == null || bot.Medecine?.Using == true || bot.BotsGroup?.IsAlly(commanderAttacker) == true)
                return false;
            if (contacts.TryGetValue(member.FocusTargetPlayer, out var mark) && mark != null &&
                Gfl2Ref.Same(mark.Person, member.FocusTargetPlayer) && HasDirectLane(member, mark)) return false;
            return contacts.TryGetValue(commanderAttacker, out var shooter) && shooter != null &&
                   Gfl2Ref.Same(shooter.Person, commanderAttacker) && HasDirectLane(member, shooter);
        }

        // A post keeps ownership of movement. Before native sight, the only
        // position it may use to turn or measure range is the impact report.
        private static bool CanWatchFromAssignment(EchelonMemberState member) =>
            member != null && member.Lock == EchelonLock.None && !member.HasSniperPriorityZone &&
            !member.HasUrgentRescueTask &&
            (member.Order == EchelonOrder.HoldPosition || member.Order == EchelonOrder.MoveToPoint ||
             member.Order == EchelonOrder.AreaSweep || member.Order == EchelonOrder.PushAssault) &&
            CanAnswerCommanderHit(member) && CanInterruptFollow(member, requireFollow: false) &&
            member.BotOwner.Medecine?.Using != true && member.BotOwner.BotsGroup?.IsAlly(commanderAttacker) != true;

        // Only the sensor needs this filter. In particular, avoid action gates
        // that acquire grenade protection, query melee AI or change GoalEnemy.
        private static bool CanProbeAssignment(EchelonMemberState m) =>
            m != null && m.Commander != null && m.BotOwner != null && !m.IsBagOpenByCommander &&
            m.Lock == EchelonLock.None && !m.HasSniperPriorityZone && !m.HasUrgentRescueTask &&
            (m.Order == EchelonOrder.HoldPosition || m.Order == EchelonOrder.MoveToPoint ||
             m.Order == EchelonOrder.AreaSweep || m.Order == EchelonOrder.PushAssault) &&
            m.MedicRequestedUntil <= Time.time && m.MeleeChargeUntil <= Time.time &&
            m.TacticalAction == EchelonTacticalActionType.None &&
            (m.CombatOrder == EchelonCombatOrderType.None || Time.time >= m.CombatOrderUntil) &&
            m.BotOwner.Medecine?.Using != true && CanAnswerCommanderHit(m) &&
            m.BotOwner.BotsGroup?.IsAlly(commanderAttacker) != true;

        private const float AssignmentReportRadius = 78f;
        private static float AssignmentRange(EchelonMemberState member, bool bearingOnly = false)
        {
            // The squad report can turn a moving escort before it reaches a post.
            // Actual engagement still uses the original moving / posted limits.
            if (bearingOnly) return AssignmentReportRadius;
            bool posted = member.Order == EchelonOrder.PushAssault ? member.AssaultPointReached :
                member.Order != EchelonOrder.AreaSweep && member.WaypointAnchorReached;
            return posted ? 78f : 34f;
        }

        private static bool ShouldWatchCommanderBearing(EchelonMemberState member)
        {
            if (Time.time >= commanderTurnUntil || member == null) return false;
            if (member.Order == EchelonOrder.Follow) return PrioritizeCommanderFire(member);
            if (member.Player == null || !CanWatchFromAssignment(member)) return false;
            float range = AssignmentRange(member, bearingOnly: true);
            return (commanderFireOrigin - member.Player.Position).sqrMagnitude <= range * range;
        }

        private static bool CanAnswerFromAssignment(EchelonMemberState member, EnemyInfo target) =>
            target != null && target.IsVisible && Gfl2Ref.Same(target.Person, commanderAttacker) &&
            CanWatchFromAssignment(member) && target.Distance <= AssignmentRange(member);

        private static bool CommanderReadyToShoot(EchelonMemberState member) =>
            member.ContinuingFireId == commanderResponseId ||
            Time.time - commanderAlertSince >= ((RoleTier?.Invoke(member) ?? 3) >= 5 ? 0.18f : 0.32f);

        // Visibility authorizes tracking. A line from the weapon is required only to release the trigger.
        private static bool IsCommanderTrackTarget(EchelonMemberState member, EnemyInfo target, bool justValidated = false) =>
            target != null && target.IsVisible &&
            Gfl2Ref.Same(target.Person, commanderAttacker) &&
            (justValidated || PrioritizeCommanderFire(member) || CanAnswerFromAssignment(member, target));

        private static bool IsCommanderFireTarget(EchelonMemberState member, EnemyInfo target) =>
            IsCommanderTrackTarget(member, target) && HasDirectLane(member, target);

        private static EnemyInfo CommanderTrackTarget(EchelonMemberState member)
        {
            bool following = PrioritizeCommanderFire(member);
            if (!following && (member == null || member.Order == EchelonOrder.Follow || !CanAnswerCommanderHit(member))) return null;
            var bot = member.BotOwner;
            var goal = bot.Memory?.GoalEnemy;
            if (IsCommanderTrackTarget(member, goal, justValidated: following)) return goal;
            var known = bot.EnemiesController?.EnemyInfos;
            return known != null && known.TryGetValue(commanderAttacker, out var enemy) &&
                   IsCommanderTrackTarget(member, enemy, justValidated: following) ? enemy : null;
        }
        // END RESPONSE SELECTION

        // The immediate flinch and the lifetime of an identified contact are
        // separate. Only a registered, still hostile attacker may keep a search
        // alive. This does not upgrade its visibility or read its live position.
        private static bool CanSearchReport501(EchelonMemberState m)
        {
            if (m?.BotOwner == null || commanderAttacker == null || commanderResponseId == 0 ||
                (m.CommanderResponseId != commanderResponseId && m.ObservedReport501 != commanderResponseId) ||
                m.CommandIssuedTime != m.ReportOrder501 ||
                m.HasUrgentRescueTask || m.CombatOrder != EchelonCombatOrderType.None ||
                m.BotOwner?.Medecine?.Using == true || !PrioritizeCommanderFire(m)) return false;
            var role = RoleOf(m);
            if (role != EchelonRole.Vanguard && role != EchelonRole.Sniper && role != EchelonRole.Defender)
                return false;
            var current = m.BotOwner.Memory?.GoalEnemy;
            if (current?.IsVisible == true && current.Distance <= 10f &&
                !Gfl2Ref.Same(current.Person, commanderAttacker) && HasDirectLane(m, current)) return false;
            var contacts = m.BotOwner.EnemiesController?.EnemyInfos;
            return contacts != null && contacts.TryGetValue(commanderAttacker, out var known) &&
                known != null && Gfl2Ref.Same(known.Person, commanderAttacker) &&
                AlliedBotsGroup?.IsEnemy(commanderAttacker) == true &&
                m.BotOwner.BotsGroup?.IsAlly(commanderAttacker) != true;
        }

        internal static bool IsRespondingToCommander(EchelonMemberState m)
        {
            if (m?.Commander == null || m.Order != EchelonOrder.Follow || Time.time >= commanderAlertUntil ||
                m.UrgentRegroupUntil > Time.time || m.IsBagOpenByCommander || m.BotOwner?.Medecine?.Using == true)
                return false;
            if (Time.time < commanderTurnUntil) return PrioritizeCommanderFire(m);
            return CommanderTrackTarget(m) != null || CanSearchReport501(m);
        }

        internal static bool HasResponseCover(EchelonMemberState m) =>
            m.CommanderResponseId == commanderResponseId && m.ResponseCover.sqrMagnitude > 0.01f &&
            (Time.time < commanderTurnUntil || (Time.time < commanderAlertUntil && m.SearchedReport501));

        // Ending an alert must not interrupt a different nearby engagement. Only pass a
        // confirmed, safe burst back to normal follow within its moving acquisition range.
        private static bool CanContinueOnFollow(EchelonMemberState m, EnemyInfo current)
        {
            try
            {
                var bot = m.BotOwner;
                bool rifle = IsEquippedSingleRifle(m);
                if (!m.IsAlive || m.IsDowned || m.HoldFire || bot?.ShootData?.Shooting != true ||
                    !CanInterruptFollow(m) || !current.IsVisible || !current.CanShoot ||
                    !(current.Distance <= (rifle ? 45f : RoleOf(m) == EchelonRole.Vanguard ? 34f : 26f)) ||
                    current.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(current.Person) ||
                    IsPlayerDowned(current.Person) || AlliedBotsGroup?.IsAlly(current.Person) == true ||
                    bot.WeaponManager?.HaveBullets != true || bot.WeaponManager.Reload?.Reloading == true)
                    return false;
                var aim = bot.AimingManager?.CurrentAiming;
                var muzzle = bot.GetPlayer?.PlayerBones?.WeaponRoot;
                if (aim?.IsReady != true || muzzle == null ||
                    NativeTeamLaneBlocked501(m, current) ||
                    bot.ShootData.CheckFriendlyFire(muzzle.position, aim.RealTargetPoint)) return false;
                if (!rifle) return true;
                if (bot.WeaponManager.ShootController == null || bot.WeaponManager.Selector?.IsWeaponReady != true ||
                    !bot.ShootData.CanShootByState || !TryDirectPoint(m, current, out var point)) return false;
                var from = FireOrigin(bot);
                var end = aim.EndTargetPoint;
                bool checkEnd = end.sqrMagnitude > .01f && end.sqrMagnitude < float.MaxValue;
                return ClearFiringRay(from, point) && ClearFiringRay(from, aim.RealTargetPoint) &&
                    !bot.ShootData.CheckFriendlyFire(from, aim.RealTargetPoint) &&
                    (!checkEnd || (ClearFiringRay(from, end) && !bot.ShootData.CheckFriendlyFire(from, end)));
            }
            catch { return false; }
        }

        // Read only contact snapshots. Never run an action gate from diagnostics.
        internal static string CommanderWait(EchelonMemberState m, bool grenade)
        {
            if (m.HoldFire) return "hold";
            if (m.HasUrgentRescueTask && m.IsPrimaryRescuer) return "rescue";
            if (m.IsDowned || !m.IsAlive) return "down";
            if (m.IsBagOpenByCommander) return "bag";
            if (m.MedicRequestedUntil > Time.time) return "medic";
            if (m.MeleeChargeUntil > Time.time) return "melee";
            if (m.TacticalAction != EchelonTacticalActionType.None) return "tactic";
            if (m.CombatOrder != EchelonCombatOrderType.None && Time.time < m.CombatOrderUntil) return "order";
            if (m.Commander == null || !CanAnswerCommanderHit(m)) return "inactive";
            if (grenade) return "grenade";
            bool following = m.Order == EchelonOrder.Follow && m.Lock == EchelonLock.None;
            if (following && Time.time < commanderTurnUntil) return "busy";
            if (!following && !CanProbeAssignment(m)) return "assigned";

            var contacts = m.BotOwner.EnemiesController?.EnemyInfos;
            if (contacts == null || !contacts.TryGetValue(commanderAttacker, out var enemy) ||
                enemy == null || !Gfl2Ref.Same(enemy.Person, commanderAttacker)) return "no_contact";
            if (!enemy.IsVisible) return "no_sight";
            if (following) return "busy";
            // Do not overwrite an in-range post's existing aim / lane stages.
            return enemy.Distance <= AssignmentRange(m) ? null : "assigned";
        }

        // Called both by the always-running seat loop and the optional brain. Claim each frame only once.
        internal static bool TryRespondToCommanderFire(EchelonMemberState m)
        {
            if (m == null) return false;
            if (Time.time >= commanderAlertUntil || !IsRespondingToCommander(m))
            {
                m.ObservedReport501 = 0;
                if (Time.time < commanderAlertUntil) EchelonResponseMetrics.Mark(m, "busy");
                if (m.CommanderResponseId != 0)
                {
                    // Release only our burst. A different goal may already belong to a new order.
                    if (m.TrackingEnemy != null)
                    {
                        var current = m.BotOwner?.Memory?.GoalEnemy;
                        if (current == null || (Gfl2Ref.Same(m.TrackingEnemy, current) && !CanContinueOnFollow(m, current)))
                            StopEngagementBurst(m, m.BotOwner);
                        else if (!Gfl2Ref.Same(m.TrackingEnemy, current))
                        {
                            m.TrackingEnemy = null;
                            m.HasAimPoint = false;
                            m.CqbSightStartTime = -1f;
                        }
                    }
                    m.CommanderResponseId = 0;
                    m.ResponseCover = default;
                    m.SearchedReport501 = false;
                    m.RejoiningInCombat = false;
                    m.NextFormationComputeTime = m.NextMoveCommandTime = 0f;
                }
                return false;
            }
            Vector3 here = m.Player.Position;
            float distanceSq = (m.Commander.Position - here).sqrMagnitude;
            if (!(distanceSq < float.MaxValue)) return false;
            if (m.Cycle.Running && !m.Cycle.Take(EscortLayer501.Response)) return true;
            if (m.CommanderResponseFrame == Time.frameCount) return true;
            var role = RoleOf(m);
            bool support = role == EchelonRole.Medic;
            bool guard = role == EchelonRole.Defender;
            float followLimit = support ? 6f : guard ? 10f : role == EchelonRole.Sniper ? 30f : 18f;
            float returnLimit = support || guard ? 5f : 12f;
            bool rejoining = m.RejoiningInCombat ? distanceSq > returnLimit * returnLimit :
                distanceSq >= followLimit * followLimit;
            var bot = m.BotOwner;
            // Alternating shooters change the bearing, not movement ownership.
            bool first = m.CommanderResponseId == 0 || (m.RejoiningInCombat && !rejoining);
            if (first || m.CommanderResponseId != commanderResponseId)
            {
                m.ResponseCover = default;
                m.NextResponseMoveAt = 0f;
                m.ResponseAnchor501 = here;
                m.ResponseAngle501 = 0;
                m.SearchedReport501 = false;
            }
            m.RejoiningInCombat = rejoining;
            m.CommanderResponseId = commanderResponseId;
            m.ReportOrder501 = m.CommandIssuedTime;
            m.CommanderResponseFrame = Time.frameCount;
            m.CombatMovementFrame = -2;
            EnsureEchelonMovementAuthority(bot);
            if (first)
            {
                ResetUnstuckTracker(m);
                m.NextFormationComputeTime = m.NextMoveCommandTime = m.NextResponseMoveAt = 0f;
                m.ResponseCover = default;
                StopCommandMovement(bot);
            }
            bot.Sprint(false, false);
            // One response cycle. Engagement produces observations or reserves
            // the weapon. Response timing may propose a route, never a second turn.
            var plan = new CombatDecision501(m, commanderResponseId);
            var action = EvaluateEngagement(m, rejoining, ref plan);
            var seen = rejoining ? null : CommanderTrackTarget(m);
            bool stay = ReloadingInCover(bot) || OwnsAimPosture(action) ||
                (seen?.CanShoot == true && action != EchelonEngageState.WatchingThreat);
            // The follow recall flag is updated in the fallback layer. Clear a
            // completed recall here too, so it cannot block the next safe step.
            if (!rejoining && !m.HasUrgentRescueTask && distanceSq <= returnLimit * returnLimit)
                m.LeashRecallActive = false;
            bool mayStep = !support && (role != EchelonRole.Melee || seen == null) && !m.HasUrgentRescueTask;
            float age = Time.time - commanderAlertSince;
            bool search = Time.time >= commanderTurnUntil && seen == null;
            if (search && !m.SearchedReport501)
            {
                m.SearchedReport501 = true;
                EchelonContactStats.Note(m, "responseSearch");
            }
            // Offer the frozen impact report during a valid search, including
            // while returning. A real contact, weapon or close sound outranks it.
            if (search && !stay)
                plan.Offer(LookSource501.Impact, commanderFireOrigin + Vector3.up * 1.25f);
            bool advance = !stay && !rejoining && Time.time >= m.NextResponseMoveAt && age >= .25f;
            if (advance && !plan.PersonallySeen && seen == null && age < .55f &&
                !Physics.Linecast(here + Vector3.up * 1.5f, commanderFireOrigin + Vector3.up * 1.25f,
                    EchelonTacticalSight.SightMask, QueryTriggerInteraction.Ignore))
            {
                m.NextResponseMoveAt = commanderAlertSince + .55f;
                advance = false;
            }
            plan.ResolveResponse(rejoining, stay, mayStep, advance, commanderFireOrigin, seen);
            if (plan.Commit(m) != LookResult501.Cancelled)
                ExecuteResponseMove(m, bot, here, plan);
            // This signals ownership of the response tick, not movement or a shot.
            return true;
        }

        private static void ExecuteResponseMove(EchelonMemberState m, BotOwner bot, Vector3 here,
            in CombatDecision501 plan)
        {
            switch (plan.Move)
            {
                case ResponseMove501.Rally:
                    m.ResponseCover = default;
                    if (Time.time >= m.NextResponseMoveAt)
                    {
                        m.NextResponseMoveAt = Time.time + .45f;
                        var rally = FollowRunTarget(m.Commander.Position, here);
                        if ((rally - here).sqrMagnitude > 1f)
                            IssueReliableBotMove(bot, rally, slowAtEnd: false);
                    }
                    break;
                case ResponseMove501.StopFlank:
                    if (m.ResponseCover.sqrMagnitude > .01f)
                    {
                        StopCommandMovement(bot);
                        m.ResponseCover = default;
                    }
                    break;
                case ResponseMove501.SeekLane:
                case ResponseMove501.SeekCover:
                    m.NextResponseMoveAt = Time.time + .45f;
                    var role = RoleOf(m);
                    if (plan.Move == ResponseMove501.SeekCover && m.ResponseCover.sqrMagnitude > .01f &&
                        !m.Feedback.NeedsRepath && HasAssaultPath(bot.Mover, m.ResponseCover)) break;
                    if (role == EchelonRole.Sniper || role == EchelonRole.Defender)
                    {
                        // Do not replace a valid route every planning interval.
                        // Re-evaluate on arrival, blockage, or a genuinely new report.
                        if (m.ResponseCover.sqrMagnitude > .01f && !m.Feedback.NeedsRepath &&
                            HasAssaultPath(bot.Mover, m.ResponseCover)) break;
                        if (TryResponseAngle501(m, here, m.ResponseAnchor501, plan.DestinationBearing,
                            role, m.ResponseAngle501++, Time.time, out var angle))
                        {
                            m.ResponseCover = angle;
                            IssueReliableBotMove(bot, angle, slowAtEnd: true);
                            EchelonContactStats.Note(m, "responseAngle");
                        }
                        else if (plan.Move == ResponseMove501.SeekCover)
                            SearchImpact501(m, plan.DestinationBearing, m.ResponseAngle501 - 1);
                        break;
                    }
                    if (role == EchelonRole.Melee)
                    {
                        if (plan.Move == ResponseMove501.SeekCover)
                            SearchImpact501(m, plan.DestinationBearing, m.ResponseAngle501++);
                        break;
                    }
                    if (TryFiringStep(m, plan.DestinationBearing, Time.time, observed: plan.PersonallySeen) ||
                        plan.Move != ResponseMove501.SeekCover)
                        break;
                    if (SearchImpact501(m, plan.DestinationBearing, m.ResponseAngle501++)) break;
                    if (m.ResponseCover.sqrMagnitude < .01f || !BlocksCommanderFire(m.ResponseCover))
                        m.ResponseCover = FindResponseCover(m, here);
                    if ((m.ResponseCover - here).sqrMagnitude > 1f && m.ResponseCover.sqrMagnitude > .01f)
                        IssueReliableBotMove(bot, m.ResponseCover, slowAtEnd: true, targetPose: .75f);
                    break;
            }
        }

        private static bool BlocksCommanderFire(Vector3 pos) =>
            Physics.Linecast(pos + Vector3.up * 0.95f, commanderFireOrigin + Vector3.up * 1.25f,
                GetWallBlockerMask(), QueryTriggerInteraction.Ignore);

        private static Vector3 FindResponseCover(EchelonMemberState member, Vector3 here)
        {
            try
            {
                var points = GetReadyCoverPoints(member.BotOwner, here, 5f);
                if (points == null) return default;
                float best = 25f;
                Vector3 cover = default;
                int tested = 0;
                foreach (var point in points)
                {
                    if (point == null) continue;
                    Vector3 raw = point.Position;
                    float d = (raw - here).sqrMagnitude;
                    if (d <= 1f || d > best) continue;
                    if (++tested > 8) break;
                    if (!IsCandidateSafeAndReachable(here, raw, 0.8f, 2.6f, out var pos) ||
                        IsOccupiedFollowSlot(member, pos, member.Commander.Position, Time.time) ||
                        !BlocksCommanderFire(pos))
                        continue;
                    cover = pos;
                    best = d;
                }
                return cover;
            }
            catch { return default; }
        }
    }
}
