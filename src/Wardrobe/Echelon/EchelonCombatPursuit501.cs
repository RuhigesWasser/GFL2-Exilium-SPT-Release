using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    // Per seat, no retained enemy, player or navigation handles. The caller owns
    // target identity, expiry and command priority. Clear on every handoff.
    internal sealed class CombatPursuitMoveState
    {
        internal bool Active, HasRoute, Exhausted;
        internal EchelonRole Role;
        internal Vector3 Goal, Observation, Progress, SearchForward, Origin, AdvanceFrom;
        internal float NextPlan, NextStep, ProgressAt, OrderAt, NextLook, AdvanceAt;
        internal int Side, Peek, FailedPlans;

        internal void Clear()
        {
            Active = HasRoute = Exhausted = false;
            Role = default;
            Goal = Observation = Progress = SearchForward = Origin = AdvanceFrom = default;
            NextPlan = NextStep = ProgressAt = OrderAt = NextLook = AdvanceAt = 0f;
            Side = Peek = FailedPlans = 0;
        }
    }

    public static partial class EchelonRuntime
    {
        // Keep a margin for movement between planning and the next regroup tick.
        private const float CombatPursuitLimit = EmergencyRegroupDistance < 50f ? EmergencyRegroupDistance : 50f;
        private const float CombatWalkLimit = CombatPursuitLimit - 3f;

        internal static float CombatPursuitRadius(EchelonRole role) =>
            role == EchelonRole.Vanguard ? CombatPursuitLimit :
            role == EchelonRole.Defender ? 10f : role == EchelonRole.Sniper ? 30f : 0f;

        internal static bool DefenderOnThreatSide(EchelonMemberState m, Vector3 observedPoint) =>
            m?.Player != null && m.Commander != null &&
            InDefenderPosition(m.Player.Position, m.Commander.Position, observedPoint);

        private static bool InDefenderPosition(Vector3 at, Vector3 leader, Vector3 known)
        {
            var direction = known - leader;
            direction.y = 0f;
            var offset = at - leader;
            if (!(direction.sqrMagnitude >= .25f && offset.sqrMagnitude <= 5.4f * 5.4f &&
                Mathf.Abs(offset.y) <= 1.6f)) return false;
            var forward = direction.normalized;
            // Allow for EFT's stopping radius. A guard in the commander's
            // actual firing line is still looking for an offset.
            float depth = Vector3.Dot(offset, forward);
            float lateral = Mathf.Abs(Vector3.Cross(forward, offset).y);
            return depth >= 1.65f && lateral >= .85f && lateral <= 3.6f &&
                depth < direction.magnitude && !InFiringLane(leader, known, at);
        }

        private static void ReleaseCombatRoute(EchelonMemberState m)
        {
            var s = m.PursuitMove;
            if (s.HasRoute && s.OrderAt == m.CommandIssuedTime)
            {
                if (HasAssaultPath(m.BotOwner?.Mover, s.Goal)) StopCommandMovement(m.BotOwner);
                if ((m.ResponseCover - s.Goal).sqrMagnitude < .01f) m.ResponseCover = default;
            }
            s.HasRoute = false;
        }

        internal static void StopCombatPursuitMove(EchelonMemberState m)
        {
            if (m == null) return;
            ReleaseCombatRoute(m);
            m.PursuitMove.Clear();
        }

        private static bool ExhaustCombatWalk(EchelonMemberState m)
        {
            ReleaseCombatRoute(m);
            m.PursuitMove.Exhausted = true;
            return false;
        }

        // A defender may move to screen even while the engagement tick fires.
        // Only vanguards may walk to a contact's last observed position.
        internal static bool TryPursueCombat(EchelonMemberState m, Vector3 observedPoint, bool visible, float now)
        {
            if (m?.Player == null || m.Commander == null || m.BotOwner?.Mover == null ||
                m.Order != EchelonOrder.Follow || !m.IsAlive || m.IsDowned || m.HasUrgentRescueTask ||
                m.IsBagOpenByCommander || m.LeashRecallActive || m.AssaultPerimeterRecallActive ||
                m.UrgentRegroupUntil > now || m.MedicRequestedUntil > now || m.MeleeChargeUntil > now ||
                m.TacticalAction != EchelonTacticalActionType.None || m.BotOwner.Medecine?.Using == true ||
                ShouldEnforceHoldFireLayer(m) || IsMemberBusyWithGrenade(m) || EmergencyRegroupPending(m) ||
                !(observedPoint.sqrMagnitude > .0001f && observedPoint.sqrMagnitude < float.MaxValue)) return false;

            var bot = m.BotOwner;
            var s = m.PursuitMove;
            var role = RoleOf(m);
            float radius = CombatPursuitRadius(role);
            var here = m.Player.Position;
            var leader = m.Commander.Position;
            if (s.Active && (s.Role != role || s.OrderAt != m.CommandIssuedTime)) StopCombatPursuitMove(m);
            if (s.Exhausted) return false;
            if (!(radius > 0f && (here - leader).sqrMagnitude < radius * radius) ||
                (!visible && role != EchelonRole.Vanguard))
            {
                if (s.Active) StopCombatPursuitMove(m);
                return false;
            }
            if (!s.Active || s.OrderAt != m.CommandIssuedTime)
            {
                s.Clear();
                s.Active = true;
                s.Role = role;
                s.Origin = s.AdvanceFrom = here;
                s.AdvanceAt = now;
                s.OrderAt = m.CommandIssuedTime;
                EnsureEchelonMovementAuthority(bot);
                if (bot.Mover.HasPathAndNoComplete) StopCommandMovement(bot);
                bot.Sprint(false, false);
            }
            // Progress belongs to the pursuit, not to an individual GoToPoint.
            // Reissuing an accepted but motionless path cannot reset this timer.
            if ((here - s.AdvanceFrom).sqrMagnitude >= .4f * .4f)
            {
                s.AdvanceFrom = here;
                s.AdvanceAt = now;
            }
            bool atLastSight = !visible && (observedPoint - here).sqrMagnitude <= 2.2f * 2.2f;
            if (!atLastSight && now - s.AdvanceAt >= 3.75f) return ExhaustCombatWalk(m);
            if (bot.DoorOpener?.Interacting == true) return true;
            // Never obtain a hidden person's current position. Search the last
            // observed bearing only, without writing a goal or advancing aim.
            if (now >= s.NextLook && (!visible || m.AimPostureFrame != Time.frameCount))
            {
                var direction = observedPoint - here;
                bool searching = !visible && direction.sqrMagnitude <= 2.2f * 2.2f;
                s.NextLook = now + (searching ? .35f : .12f);
                direction.y = 0f;
                if (!searching)
                {
                    s.Peek = 0;
                    if (direction.sqrMagnitude > .25f) s.SearchForward = direction.normalized;
                    bot.Steering?.LookToPoint(observedPoint + Vector3.up * 1.25f);
                }
                else
                {
                    // Scan around a fixed bearing, never down at our feet or
                    // around the actor's continually changing look direction.
                    if (s.Peek == 0)
                    {
                        if (direction.sqrMagnitude > .25f) s.SearchForward = direction.normalized;
                        else if (s.SearchForward.sqrMagnitude < .01f)
                        {
                            direction = m.Player.LookDirection;
                            direction.y = 0f;
                            s.SearchForward = direction.normalized;
                        }
                    }
                    int phase = s.Peek++ & 3;
                    var lateral = Vector3.Cross(Vector3.up, s.SearchForward);
                    if (s.SearchForward.sqrMagnitude > .01f)
                        bot.Steering?.LookToPoint(here + Vector3.up * 1.35f + s.SearchForward * 4f +
                            lateral * (phase == 1 ? 4.5f : phase == 3 ? -4.5f : 0f));
                }
            }
            if (s.HasRoute)
            {
                if ((here - s.Progress).sqrMagnitude >= .25f * .25f)
                {
                    s.Progress = here;
                    s.ProgressAt = now;
                }
                if (HasAssaultPath(bot.Mover, s.Goal) && now - s.ProgressAt < 1.25f &&
                    (s.Goal - leader).sqrMagnitude < (radius - 1f) * (radius - 1f))
                {
                    if (now < s.NextPlan) return true;
                    bool keep = role == EchelonRole.Defender ? InDefenderPosition(s.Goal, leader, observedPoint) :
                        role == EchelonRole.Sniper ? SniperFiringSlot(s.Goal, s.Origin, observedPoint) :
                        (observedPoint - s.Observation).sqrMagnitude < 2f * 2f;
                    if (keep)
                    {
                        if (role != EchelonRole.Vanguard) s.NextPlan = now + .45f;
                        return true;
                    }
                }
                ReleaseCombatRoute(m);
            }
            if (now < s.NextPlan) return true;
            s.NextPlan = now + .45f;
            var toward = observedPoint - here;
            if (atLastSight &&
                !Physics.Linecast(here + Vector3.up, observedPoint + Vector3.up,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore)) return true;

            // Take the existing safe short step first, only under its own grant.
            // Do not grant native AI a movement frame just to make it eligible.
            if (role == EchelonRole.Vanguard && visible && now >= s.NextStep && (here - leader).sqrMagnitude <= 18f * 18f)
            {
                s.NextStep = now + 1.4f;
                bool focus = m.CombatOrder == EchelonCombatOrderType.FocusFire;
                bool ordinary = !focus && m.CommanderResponseFrame != Time.frameCount;
                if (TryFiringStep(m, observedPoint, now, focus: focus, ordinary: ordinary))
                {
                    RememberCombatWalk(s, here, m.ResponseCover, observedPoint, now);
                    return true;
                }
            }
            if (role == EchelonRole.Defender) toward = observedPoint - leader;
            if (role == EchelonRole.Sniper) toward = observedPoint - s.Origin;
            toward.y = 0f;
            var forward = toward.normalized;
            var side = Vector3.Cross(Vector3.up, forward);
            int round = role == EchelonRole.Vanguard ? s.FailedPlans : s.Side++;
            if (((m.Seat + round) & 1) != 0) side = -side;
            // Three projections per plan. Never turn a failed guard or sniper
            // slot into a walk toward the enemy.
            for (int i = 0; i < 3; i++)
            {
                Vector3 raw;
                if (role == EchelonRole.Defender)
                {
                    // Flank the direct bearing rather than occupying the
                    // commander's front sight. Alternate both sides of cover.
                    int pair = (round + (i == 2 ? 1 : 0)) % 3;
                    float depth = pair == 0 ? 2.8f : pair == 1 ? 2.1f : 3.6f;
                    float lateral = pair == 0 ? 2.45f : pair == 1 ? 2.05f : 3.05f;
                    raw = leader + forward * depth + side * (i == 1 ? -lateral : lateral);
                }
                else if (role == EchelonRole.Sniper)
                {
                    // Every probe is relative to the initial observation post,
                    // even after a successful first step. No creeping forward.
                    int pair = (round + (i == 2 ? 1 : 0)) % 5;
                    float lateral = pair == 0 ? 2f : pair == 1 ? 4f : pair == 2 ? 6f : pair == 3 ? 7.5f : 4.5f;
                    raw = s.Origin + side * (i == 1 ? -lateral : lateral);
                    if (pair == 4) raw -= forward * 5f;
                }
                else
                {
                    float flank = visible ? 1.4f : 1.15f;
                    raw = i == 2 ? Vector3.MoveTowards(here, observedPoint, 6f) :
                        observedPoint - forward * (visible ? 2.4f : 1.85f) + side * (i == 0 ? flank : -flank);
                    raw = Vector3.MoveTowards(leader, raw, CombatWalkLimit);
                }
                if (!NavMesh.SamplePosition(raw, out var hit, .75f, NavMesh.AllAreas)) continue;
                var goal = hit.position;
                if ((goal - here).sqrMagnitude < .75f * .75f ||
                    (visible && (goal - observedPoint).sqrMagnitude < 1.8f * 1.8f) ||
                    (role == EchelonRole.Defender && (!InDefenderPosition(goal, leader, observedPoint) ||
                        (goal - leader).sqrMagnitude > 5f * 5f || Vector3.Dot(goal - leader, forward) < 2f)) ||
                    (role == EchelonRole.Sniper && !SniperFiringSlot(goal, s.Origin, observedPoint)) ||
                    !SafeCombatWalk(m, here, goal, leader, observedPoint, now, role, radius)) continue;

                var prior = MovementIssuer;
                MovementIssuer = bot;
                try
                {
                    if (bot.Mover.Pause) bot.Mover.Pause = false;
                    if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
                    bot.SetPose(1f);
                    bot.Mover.SetTargetMoveSpeed(1f);
                    var status = bot.GoToPoint(goal, true, .35f, getUpWithCheck: true,
                        mustHaveWay: false, mustGetUp: false, onlyShortTrie: false, force: true);
                    if (status == NavMeshPathStatus.PathComplete)
                    {
                        RememberCombatWalk(s, here, goal, observedPoint, now);
                        return true;
                    }
                    if (bot.Mover.HasPathAndNoComplete) bot.Mover.Stop();
                }
                finally { MovementIssuer = prior; }
            }
            if (++s.FailedPlans >= 4) return ExhaustCombatWalk(m);
            return true;
        }

        private static bool SniperFiringSlot(Vector3 goal, Vector3 origin, Vector3 known)
        {
            // Approximate a standing eye and barrel only for selecting a walk.
            // The live sight, muzzle and friendly checks still own every shot.
            if ((goal - origin).sqrMagnitude > 8f * 8f || (goal - known).sqrMagnitude < 10f * 10f ||
                Vector3.Dot(goal - origin, (known - origin).normalized) > .8f) return false;
            var chest = known + Vector3.up * 1.25f;
            return !Physics.Linecast(goal + Vector3.up * 1.35f, chest,
                       EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore) &&
                   !Physics.Linecast(goal + Vector3.up * 1.6f, chest,
                       EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        private static void RememberCombatWalk(CombatPursuitMoveState s, Vector3 here, Vector3 goal,
            Vector3 observed, float now)
        {
            s.HasRoute = true;
            s.FailedPlans = 0;
            s.Goal = goal;
            s.Observation = observed;
            s.Progress = here;
            s.ProgressAt = now;
        }

        private static bool SafeCombatWalk(EchelonMemberState m, Vector3 here, Vector3 goal,
            Vector3 leader, Vector3 known, float now, EchelonRole role, float limit)
        {
            float walkLimit = role == EchelonRole.Vanguard ? CombatWalkLimit : limit - 1f;
            if (!((goal - leader).sqrMagnitude <= walkLimit * walkLimit + .01f) ||
                IsPointInsideFrontFiringCone(leader, m.Commander.LookDirection, goal, 6.5f, 36f) ||
                IsOccupiedFollowSlot(m, goal, leader, now) || InFiringLane(goal, known, leader) ||
                Gfl2Bool.CheckCapsule(goal + Vector3.up * .48f, goal + Vector3.up * 1.38f, .26f,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore)) return false;
            foreach (var other in activeList)
            {
                if (other == null || other == m || !other.IsAlive || other.Player == null) continue;
                if (InFiringLane(goal, known, other.Player.Position) ||
                    (other.PursuitMove.HasRoute && (other.PursuitMove.Goal - goal).sqrMagnitude <
                        FollowSlotSpacing * FollowSlotSpacing)) return false;
            }
            // A complete NavMesh alone can cross closed doors or intact glass.
            // Check the actual corners; a direct ray would reject legitimate bends.
            sharedNavPath.ClearCorners();
            if (!NavMesh.CalculatePath(here, goal, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete) return false;
            var corners = sharedNavPath.corners;
            if (corners == null || corners.Length < 2 || corners.Length > 48 ||
                !((corners[corners.Length - 1] - goal).sqrMagnitude <= .5f * .5f)) return false;
            var prev = here;
            float length = 0f;
            float radius = Mathf.Max(walkLimit, Vector3.Distance(here, leader));
            for (int i = 0; i <= corners.Length; ++i)
            {
                var next = i == corners.Length ? goal : corners[i];
                if (!((next - leader).sqrMagnitude <= radius * radius + .01f)) return false;
                if (role == EchelonRole.Sniper && (next - m.PursuitMove.Origin).sqrMagnitude > 8f * 8f) return false;
                if ((next - prev).sqrMagnitude < .0001f) continue;
                if (Physics.Linecast(prev + Vector3.up, next + Vector3.up,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore) ||
                    (Vector3.Dot(leader - prev, next - prev) > 0f && InFiringLane(prev, next, leader))) return false;
                foreach (var other in activeList)
                {
                    if (other == null || other == m || !other.IsAlive || other.Player == null) continue;
                    var p = other.Player.Position;
                    if (Vector3.Dot(p - prev, next - prev) > 0f && InFiringLane(prev, next, p)) return false;
                }
                length += Vector3.Distance(prev, next);
                prev = next;
            }
            return length <= Vector3.Distance(here, goal) * 2f + 8f;
        }
    }
}
