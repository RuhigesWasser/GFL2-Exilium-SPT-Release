using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Registration, looking, and release of the trigger are three separate operations.
        // Neither the roster nor the physics probe grants permission to fire.
        internal static void RefreshContacts(EchelonMemberState m, GameWorld world)
        {
            if (m == null) return;
            try
            {
                float now = Time.time;
                bool alarm = now < commanderAlertUntil && commanderAttacker != null;
                bool focus = m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil &&
                    m.FocusTargetPlayer != null && !m.HasUrgentRescueTask;
                bool first = alarm && m.ContactAlert != commanderResponseId;
                bool fullScan = first || now >= m.NextContactAt;
                if (!fullScan && (!alarm || now < m.NextPriorityProbeAt)) return;
                bool turning = alarm && now < commanderTurnUntil;
                // Once the turn expires a post still owns its route. Recheck only
                // the reported attacker, without steering or sampling hidden motion.
                bool priority = turning || (alarm && m.Order != EchelonOrder.Follow &&
                    m.Player != null && (commanderFireOrigin - m.Player.Position).sqrMagnitude <=
                    AssignmentReportRadius * AssignmentReportRadius && CanProbeAssignment(m));
                if (!fullScan && !priority) return;
                float period = alarm || focus ? 0.09f : 0.12f;
                if (fullScan)
                {
                    m.NextContactAt = now + period + (m.Seat & 3) * 0.004f;
                    if (first) m.ContactAlert = commanderResponseId;
                    period = ProbeDelta(m.LastProbeAt, now, period);
                    m.LastProbeAt = now;
                }
                // Probe the reported shooter between ordinary updates. Do not
                // rescan the world, double-step a focus mark or clear a turn cue.
                bool markedShooter = alarm && focus && Gfl2Ref.Same(m.FocusTargetPlayer, commanderAttacker);
                bool checkShooter = alarm && (first || !priority || now >= m.NextPriorityProbeAt);
                float shooterPeriod = period;
                if (checkShooter)
                {
                    if (m.PriorityProbeAlert == commanderResponseId)
                        shooterPeriod = ProbeDelta(m.LastPriorityProbeAt, now, period);
                    m.PriorityProbeAlert = commanderResponseId;
                    m.LastPriorityProbeAt = now;
                    // ProbeDelta uses elapsed game time. Faster checks do not grant
                    // extra native sight time or trigger additional world scans.
                    m.NextPriorityProbeAt = now + (turning ? 0.022f : 0.038f) + (m.Seat & 3) * 0.002f;
                }
                if (m.HoldFire || !m.IsAlive || m.IsDowned || m.IsBagOpenByCommander ||
                    m.Commander == null || m.Player == null || m.BotOwner == null ||
                    (m.HasUrgentRescueTask && m.IsPrimaryRescuer)) return;
                var bot = m.BotOwner;
                var group = bot.BotsGroup;
                if (group == null || bot.EnemiesController == null || bot.Memory == null) return;
                if (fullScan)
                {
                    EchelonContactStats.Note(m, "probe");
                    m.CueUntil = 0f;
                }
                var here = m.Player.Position;
                var sensor = bot.LookSensor;
                var bones = m.Player.PlayerBones;
                if (sensor != null && bones != null)
                {
                    if (ValidContactBone(bones.Head))
                    {
                        var head = bones.Head.position;
                        if ((head - here).sqrMagnitude < 6.25f && head.sqrMagnitude > 0.001f)
                            sensor.HeadPoint = head;
                    }
                    if (ValidContactBone(bones.WeaponRoot))
                    {
                        var origin = bones.WeaponRoot.position;
                        if ((origin - here).sqrMagnitude < 9f && origin.sqrMagnitude > 0.001f)
                        {
                            sensor._weaponRootPoint = origin;
                            sensor._lookSensorShootPosition?.UpdateShootPosition(origin);
                        }
                    }
                }
                var eye = sensor != null ? sensor.HeadPoint : here + Vector3.up * 1.5f;
                if (!((eye - here).sqrMagnitude < 9f)) eye = here + Vector3.up * 1.5f;
                // Repair a missing personal entry even if the hit event preceded activation.
                // A report is only a bearing. Do not steer toward a hidden attacker's live position.
                if (focus && (markedShooter ? checkShooter : fullScan))
                {
                    EchelonContactStats.Note(m, "focus");
                    var mark = m.FocusTargetPlayer;
                    var otherGroup = mark.AIData?.BotOwner?.BotsGroup;
                    var marked = otherGroup != null && !otherGroup.IsAlly(m.Commander) &&
                        EchelonRaidManager.IsWildHostileToCommander(mark, otherGroup, m.Commander)
                        ? CheckContact(m, group, mark, markedShooter ? shooterPeriod : period, now) : null;
                    EchelonContactStats.Note(m, marked == null ? "markMissing" :
                        !marked.IsVisible ? "markBlind" : !marked.CanShoot ? "markWatch" :
                        HasDirectLane(m, marked) ? "markReady" : "markBlocked");
                    if (marked?.IsVisible == true)
                    {
                        if (marked.Distance <= 10f) EchelonContactStats.Near(m, m.FocusTargetPlayer, marked.Distance * marked.Distance);
                        RepairOpponentContact(m, m.FocusTargetPlayer);
                    }
                }
                // A live order and a damage report can refer to different enemies.
                // Keep both observations fresh without advancing one sensor twice.
                bool probeAttacker = alarm && !markedShooter && CanAnswerCommanderHit(m);
                if (probeAttacker && checkShooter)
                {
                    var attacker = CheckContact(m, group, commanderAttacker, shooterPeriod, now);
                    if (attacker?.IsVisible == true)
                    {
                        if (attacker.Distance <= 10f) EchelonContactStats.Near(m, commanderAttacker, attacker.Distance * attacker.Distance);
                        RepairOpponentContact(m, commanderAttacker);
                    }
                }
                if (!fullScan) return;
                var all = world?.AllAlivePlayersList;
                if (all == null) return;
                float radius = RoleOf(m) == EchelonRole.Vanguard ? 65f : 45f;
                // A report extends visual verification for one source only. A
                // closer contact still gets both ordinary selection slots.
                object subject = !alarm && !focus && !m.ReturnFire && m.Order == EchelonOrder.Follow &&
                    m.Lock == EchelonLock.None && !m.HasUrgentRescueTask ? m.Mind.InspectSubject(now) : null;
                float best = radius * radius, secondBest = best;
                Player nearest = null, alternate = null;
                Vector3 point = default, alternatePoint = default;
                int count = all.Count;
                for (int i = 0; i < count; ++i)
                {
                    try
                    {
                        var p = all[i];
                        if (p == null || !p.IsAI || Gfl2Ref.Same(p, m.Player) ||
                            (focus && Gfl2Ref.Same(p, m.FocusTargetPlayer)) ||
                            (probeAttacker && Gfl2Ref.Same(p, commanderAttacker))) continue;
                        var pos = p.Position;
                        float sq = (pos - here).sqrMagnitude;
                        bool inspecting = subject != null && sq <= 100f * 100f && Gfl2Ref.Same(subject, p);
                        if ((!(sq < secondBest) && !inspecting) || Gfl2Ref.Same(p, nearest) || Gfl2Ref.Same(p, alternate) ||
                            p.HealthController?.IsAlive != true || IsPlayerDowned(p) || group.IsAlly(p) ||
                            !EchelonRaidManager.IsWildHostileToCommander(p, p.AIData?.BotOwner?.BotsGroup, m.Commander))
                            continue;
                        EchelonContactStats.Note(m, "hostile");
                        if (inspecting) EchelonContactStats.Note(m, "searchCheck");
                        var chest = pos + Vector3.up * 1.15f;
                        // Point-blank proximity can cue a turn. Beyond that require the native field of view.
                        bool sector = sensor != null && sensor.IsPointInVisibleSector(chest);
                        if (sq > 8f * 8f && !sector)
                        {
                            // If the commander is looking straight at a nearby hostile, cue a turn
                            // even when the escort's native view cone still faces the walking route.
                            // Both observers must have clear geometry. Native vision still gates fire.
                            if (focus || alarm || (inspecting && sq >= radius * radius) || !CommanderSpotted(m, chest))
                            {
                                EchelonContactStats.Note(m, "fieldReject");
                                continue;
                            }
                            EchelonContactStats.Note(m, "teamCue");
                        }
                        if (Physics.Linecast(eye, chest, EchelonTacticalSight.SightMask, QueryTriggerInteraction.Ignore))
                        {
                            chest = pos + Vector3.up * 0.72f;
                            if (Physics.Linecast(eye, chest, EchelonTacticalSight.SightMask, QueryTriggerInteraction.Ignore))
                            {
                                var head = p.PlayerBones?.Head;
                                if (!ValidContactBone(head) || !((head.position - pos).sqrMagnitude < 6.25f) ||
                                    Physics.Linecast(eye, head.position, EchelonTacticalSight.SightMask, QueryTriggerInteraction.Ignore))
                                {
                                    EchelonContactStats.Note(m, "eyeBlocked");
                                    if (inspecting) EchelonContactStats.Note(m, "searchBlind");
                                    continue;
                                }
                                chest = head.position;
                            }
                        }
                        if (inspecting && !(sq < secondBest))
                        {
                            var verified = CheckContact(m, group, p, period, now);
                            if (verified?.IsVisible == true)
                            {
                                m.Mind.Inspected = verified;
                                m.Mind.InspectedUntil = now + .55f;
                                RepairOpponentContact(m, p);
                                EchelonContactStats.Note(m, "searchClear");
                            }
                            continue;
                        }
                        if (sq < best)
                        {
                            secondBest = best;
                            alternate = nearest;
                            alternatePoint = point;
                            best = sq;
                            nearest = p;
                            point = chest;
                        }
                        else
                        {
                            secondBest = sq;
                            alternate = p;
                            alternatePoint = chest;
                        }
                    }
                    catch (System.Exception) { EchelonContactStats.Note(m, "error"); }
                }
                if (nearest == null) return;
                if (best <= 100f)
                {
                    EchelonContactStats.Near(m, nearest, best);
                    // An enemy in arm's reach must not wait for the general scan interval.
                    if (best <= 25f)
                    {
                        m.NextContactAt = now + 0.04f;
                        m.NextCloseThreatReview = 0f;
                        m.NextResponseScanAt = 0f;
                    }
                }
                EchelonContactStats.Note(m, "clear");
                // Preserve the registered contact during native sight acquisition. Only a
                // fresh unobstructed observation can renew it, never hostility reevaluation.
                if (sensor != null && sensor.IsPointInVisibleSector(point))
                {
                    m.InitiativeTarget = nearest;
                    m.InitiativeUntil = now + 0.65f;
                    EchelonContactStats.Note(m, "initiative");
                }
                var contact = CheckContact(m, group, nearest, period, now);
                if (subject != null && Gfl2Ref.Same(subject, nearest) && contact?.IsVisible == true)
                    EchelonContactStats.Note(m, "searchClear");
                if (contact != null) RepairOpponentContact(m, nearest);
                if (contact?.IsVisible == true && contact.CanShoot) return;
                // A clear ray is not proof of native sight. Do not let a single stale
                // or unobserved contact monopolize every periodic vision check.
                if (alternate != null)
                {
                    var other = CheckContact(m, group, alternate, period, now);
                    if (other != null)
                    {
                        if (subject != null && Gfl2Ref.Same(subject, alternate) && other.IsVisible)
                            EchelonContactStats.Note(m, "searchClear");
                        RepairOpponentContact(m, alternate);
                        if (other.IsVisible) return;
                        if (contact == null)
                        {
                            nearest = alternate;
                            best = secondBest;
                            point = alternatePoint;
                        }
                    }
                }
                if (contact?.IsVisible == true || focus || (alarm && best > 100f) ||
                    !group.IsEnemy(nearest) || group.IsAlly(nearest)) return;
                // Turn for a fresh native sight check. Never promote this probe to a visible target.
                m.ContactCue = point;
                m.CueUntil = now + 0.18f;
                if (!alarm && m.NextContactAt > now + 0.065f)
                    m.NextContactAt = now + 0.065f;
                EchelonContactStats.Note(m, "cue");
            }
            catch (System.Exception) { EchelonContactStats.Note(m, "error"); }
        }

        // Delayed frames must not lose accumulated observation time. Cap pauses
        // so resuming after a hitch cannot complete a sight check in one call.
        private static float ProbeDelta(float last, float now, float initial)
        {
            float elapsed = now - last;
            if (last <= 0f || elapsed <= 0f) return initial;
            return elapsed < 0.15f ? elapsed : 0.15f;
        }

        private static bool CommanderSpotted(EchelonMemberState m, Vector3 point)
        {
            var commander = m.Commander;
            if (commander.HealthController?.IsAlive != true || IsPlayerDowned(commander)) return false;
            var origin = commander.Position;
            var head = commander.PlayerBones?.Head;
            if (!ValidContactBone(head)) return false;
            var eye = head.position;
            var delta = point - eye;
            if (!((eye - origin).sqrMagnitude < 6.25f && delta.sqrMagnitude < 45f * 45f)) return false;
            float forward = Vector3.Dot(commander.LookDirection, delta);
            // At most 22 degrees from the commander's view direction. No world-wide alert.
            return forward > 0f && forward * forward >= .86f * delta.sqrMagnitude &&
                !Physics.Linecast(eye, point, EchelonTacticalSight.SightMask, QueryTriggerInteraction.Ignore);
        }

        private static bool ValidContactBone(BifacialTransform bone) =>
            bone != null && (bone.UseImitation ? bone._positionImitator != null : bone.Original != null);

        private static EnemyInfo CheckContact(EchelonMemberState m, BotsGroup group, IPlayer enemy, float period, float now)
        {
            try
            {
                if (enemy == null || enemy.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(enemy) ||
                    IsPlayerDowned(enemy) || group.IsAlly(enemy)) return null;
                var bot = m.BotOwner;
                var infos = bot.EnemiesController.EnemyInfos;
                if (infos == null) return null;
                bool personal = infos.TryGetValue(enemy, out var info) && info != null;
                bool registered = group.IsEnemy(enemy);
                if (!personal || !registered)
                {
                    if (!registered) EchelonContactStats.Note(m, "groupLost");
                    if (!personal) EchelonContactStats.Note(m, "personalLost");
                    if (now < m.NextRepairAt && Gfl2Ref.Same(m.LastRepair, enemy)) return null;
                    m.NextRepairAt = now + 0.24f;
                    m.LastRepair = enemy;
                    if (!group.IsEnemy(enemy)) group.AddEnemy(enemy, EBotEnemyCause.initial);
                    if (!group.IsEnemy(enemy) || group.IsAlly(enemy)) return null;
                    info = EnsurePersonalContact(bot, group, enemy);
                    if (info == null) return null;
                    EchelonContactStats.Note(m, "repair");
                }
                if (!Gfl2Ref.Same(info.Person, enemy) || !Gfl2Ref.Same(info.Owner, bot) || !group.IsEnemy(enemy)) return null;
                if ((!info.IsVisible || !info.CanShoot) && bot.LookSensor != null)
                {
                    // A confirmed sighting may still have a cached weapon obstruction. Ask EFT
                    // to recast only exposed parts before it consolidates its own vision report.
                    if (info.IsVisible && !info.CanShoot)
                    {
                        EchelonContactStats.Note(m, "nativeLaneClosed");
                        try
                        {
                            RefreshVisiblePart(bot, info, BodyPartType.body);
                            RefreshVisiblePart(bot, info, BodyPartType.head);
                        }
                        catch (System.Exception) { EchelonContactStats.Note(m, "error"); }
                    }
                    // Per-seat scratch, never borrow or reset LookSensor's in-flight report list.
                    var scratch = m.ContactLook ??= new LookAllData();
                    scratch.Reset();
                    info.CheckLookEnemy(scratch, period);
                    var reports = scratch.ReportsData;
                    if (reports != null)
                    {
                        for (int i = 0; i < reports.Count; ++i)
                        {
                            var report = reports[i];
                            if (!Gfl2Ref.Same(report.Enemy, enemy) || group.IsAlly(enemy)) continue;
                            group.ReportAboutEnemy(enemy, report.VisibleOnlyBySence, bot);
                            if (info.IsVisible) bot.Memory.SetLastTimeSeeEnemy();
                        }
                    }
                    scratch.Reset();
                }
                if (info.IsVisible) EchelonContactStats.Note(m, "native");
                return info;
            }
            catch (System.Exception) { EchelonContactStats.Note(m, "error"); return null; }
        }

        private static void RefreshVisiblePart(BotOwner bot, EnemyInfo info, BodyPartType key)
        {
            if (info._allPartsVision == null || !info._allPartsVision.TryGetValue(key, out var view) ||
                view == null || !view.Visible || info._allParts == null ||
                !info._allParts.TryGetValue(key, out var part) || part == null) return;
            var point = part.Position;
            if (point.sqrMagnitude > 0.01f && point.sqrMagnitude < float.MaxValue)
                view.CheckCanShoot(bot, part, true);
        }

        // Native group transitions do not guarantee that every observer has an EnemyInfo.
        // Repair only the existing hostility relation. Never set visibility, CanShoot or goal here.
        private static EnemyInfo EnsurePersonalContact(BotOwner bot, BotsGroup group, IPlayer enemy)
        {
            var controller = bot.EnemiesController;
            var infos = controller?.EnemyInfos;
            if (infos == null || !Gfl2Ref.Same(bot.BotsGroup, group) ||
                !group.IsEnemy(enemy) || group.IsAlly(enemy) || IsPlayerDowned(enemy)) return null;
            if (infos.TryGetValue(enemy, out var info))
                return info != null && Gfl2Ref.Same(info.Person, enemy) && Gfl2Ref.Same(info.Owner, bot) ? info : null;
            var known = group.Enemies;
            if (known == null || !known.TryGetValue(enemy, out var shared) ||
                shared == null || !Gfl2Ref.Same(shared.Player, enemy)) return null;
            // Check native capacity before both registration paths, including the memory adapter.
            if (controller.SortedInfos == null || (uint)controller._countEnemies >= (uint)controller.SortedInfos.Length)
                return null;
            bot.Memory.AddEnemyInfo(enemy, shared, false);
            if (!infos.TryGetValue(enemy, out info))
            {
                if (enemy.HealthController?.IsAlive != true || !Gfl2Ref.Same(enemy.AIData?.BotOwner?.GetPlayer, enemy) ||
                    !Gfl2Ref.Same(bot.BotsGroup, group) || !group.IsEnemy(enemy) || group.IsAlly(enemy) ||
                    controller.SortedInfos == null || (uint)controller._countEnemies >= (uint)controller.SortedInfos.Length)
                    return null;
                var added = controller.AddNew(group, enemy, shared);
                if (!infos.TryGetValue(enemy, out info))
                {
                    if (added == null || !Gfl2Ref.Same(added.Person, enemy) || !Gfl2Ref.Same(added.Owner, bot) ||
                        (uint)controller._countEnemies >= (uint)controller.SortedInfos.Length ||
                        !group.IsEnemy(enemy) || group.IsAlly(enemy)) return null;
                    controller.SetInfo(enemy, added);
                    if (!infos.TryGetValue(enemy, out info)) return null;
                }
            }
            return info != null && Gfl2Ref.Same(info.Person, enemy) && Gfl2Ref.Same(info.Owner, bot) ? info : null;
        }

        private static void RepairOpponentContact(EchelonMemberState m, IPlayer enemy)
        {
            try
            {
                var opponent = enemy.AIData?.BotOwner;
                var other = opponent?.BotsGroup;
                if (other == null || !Gfl2Ref.Same(opponent.GetPlayer, enemy) ||
                    Gfl2Ref.Same(other, m.BotOwner.BotsGroup) || IsBtrGroup(other) ||
                    other.IsAlly(m.Player) || IsPlayerDowned(m.Player) ||
                    (!other.IsEnemy(m.Commander) && !other.IsEnemy(m.Player))) return;
                if (!other.IsEnemy(m.Player)) other.AddEnemy(m.Player, EBotEnemyCause.initial);
                if (!other.IsEnemy(m.Player) || other.IsAlly(m.Player) || opponent.Memory == null ||
                    opponent.EnemiesController?.EnemyInfos?.ContainsKey(m.Player) == true) return;
                if (EnsurePersonalContact(opponent, other, m.Player) != null)
                    EchelonContactStats.Note(m, "reverse");
            }
            catch (System.Exception) { EchelonContactStats.Note(m, "error"); }
        }

        internal static void TickYieldedCombat(EchelonMemberState m)
        {
            if (m.AimPostureFrame == Time.frameCount || m.CommanderResponseFrame == Time.frameCount ||
                m.BotOwner.Medecine?.Using == true || !CanInterruptFollow(m, requireFollow: m.Order == EchelonOrder.Follow)) return;
            TickEchelonCombatEngagement(m, isMoving: true);
            var bot = m.BotOwner;
            var enemy = bot.Memory?.GoalEnemy;
            if (enemy == null || !enemy.IsVisible || HasDirectLane(m, enemy) ||
                enemy.Person?.HealthController?.IsAlive != true || IsForbiddenNeutralTarget(enemy.Person) ||
                IsPlayerDowned(enemy.Person) || bot.BotsGroup?.IsAlly(enemy.Person) == true ||
                m.CombatMovementFrame != Time.frameCount || m.CombatOrder != EchelonCombatOrderType.None ||
                bot.Mover?.HasPathAndNoComplete != false || m.HasUrgentRescueTask ||
                (m.Order != EchelonOrder.Follow && m.Order != EchelonOrder.AreaSweep && m.Order != EchelonOrder.PushAssault))
                return;
            float now = Time.time;
            if (m.LastBlockedFrame != Time.frameCount - 1) m.LaneBlockedSince = now;
            m.LastBlockedFrame = Time.frameCount;
            if (now - m.LaneBlockedSince < 0.42f || now < m.NextLocalStepAt) return;
            m.NextLocalStepAt = now + 0.50f;
            TryFiringStep(m, enemy.CurrPosition, now, ordinary: true, observed: true);
        }

        // A blocked mark can mean either a close substitute or returning to
        // the assigned post. Choose first and let the seat commit before acting.
        internal static bool TryUnavailableMark(EchelonMemberState m, out EnemyInfo alternate)
        {
            alternate = null;
            if (m.CombatOrder != EchelonCombatOrderType.FocusFire || !HasActiveCombatOrder(m) ||
                m.BotOwner?.Medecine?.Using == true || IsMemberBusyWithGrenade(m) ||
                m.MedicRequestedUntil > Time.time || (ShouldRunMeleeTacticsHook?.Invoke(m) ?? false)) return false;
            var bot = m.BotOwner;
            var marked = m.FocusTargetPlayer;
            if (bot.EnemiesController?.EnemyInfos != null &&
                bot.EnemiesController.EnemyInfos.TryGetValue(marked, out var info) &&
                info != null && Gfl2Ref.Same(info.Person, marked) && HasDirectLane(m, info))
                return false;
            var near = FindDirectAlternative(m, 24f);
            if (near != null && !Gfl2Ref.Same(near.Person, marked))
            {
                alternate = near;
                return true;
            }
            if (m.Order == EchelonOrder.Follow)
            {
                if ((m.Player.Position - m.Commander.Position).sqrMagnitude < 18f * 18f) return false;
            }
            else if (m.Order == EchelonOrder.MoveToPoint || m.Order == EchelonOrder.HoldPosition)
            {
                var anchor = m.Order == EchelonOrder.MoveToPoint ? m.TacticalWaypoint : m.HoldAnchor;
                float radius = m.WaypointAnchorReached ? 2.45f : 1.75f;
                if ((m.Player.Position - anchor).sqrMagnitude <= radius * radius) return false;
            }
            else return false;
            return true;
        }

        internal static void ExecuteMarkFallback501(EchelonMemberState m, EnemyInfo alternate)
        {
            if (alternate != null) TickSelectedTarget(m, alternate);
            else TickCompanionMovement(m, false);
        }
    }
}
