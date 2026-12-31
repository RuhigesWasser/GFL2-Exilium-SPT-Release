using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    // Per seat, no retained enemy, player or navigation handles. The caller owns
    // target identity, expiry and command priority. Clear on every handoff.
    internal sealed class CombatPursuitMoveState
    {
        internal bool Active, HasRoute, Exhausted;
        internal long AssignmentId, RouteReceipt;
        internal EchelonRole Role;
        internal Vector3 Goal, Observation, Progress, SearchForward, Origin, AdvanceFrom;
        internal float NextPlan, NextStep, ProgressAt, OrderAt, NextLook, AdvanceAt, RouteIssuedAt;
        internal int Side, Peek, FailedPlans, MissingRoutes;
        // No accepted path this round is distinct from losing a signed path.
        internal int UnacceptedPlans;
        internal long UnacceptedAction, UnacceptedMove;
        internal bool WaitingForDoor;
        internal float DoorStartedAt, DoorSpent;

        internal void ClearUnaccepted()
        {
            UnacceptedPlans = 0;
            UnacceptedAction = UnacceptedMove = 0;
        }

        internal void Clear()
        {
            Active = HasRoute = Exhausted = false;
            AssignmentId = RouteReceipt = 0;
            Role = default;
            Goal = Observation = Progress = SearchForward = Origin = AdvanceFrom = default;
            NextPlan = NextStep = ProgressAt = OrderAt = NextLook = AdvanceAt = RouteIssuedAt = 0f;
            Side = Peek = FailedPlans = MissingRoutes = 0;
            ClearUnaccepted();
            WaitingForDoor = false;
            DoorStartedAt = DoorSpent = 0f;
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
            bool superseded = s.RouteReceipt != 0 && m.Feedback.MoveId != 0 && m.Feedback.MoveId != s.RouteReceipt;
            if (!superseded && s.HasRoute && s.OrderAt == m.CommandIssuedTime)
            {
                if (HasAssaultPath(m.BotOwner?.Mover, s.Goal)) StopCommandMovement(m.BotOwner);
                if ((m.ResponseCover - s.Goal).sqrMagnitude < .01f) m.ResponseCover = default;
            }
            if (s.RouteReceipt != 0 && m.Feedback.MoveId == s.RouteReceipt &&
                !m.Feedback.NeedsRepath && m.Feedback.Movement != EchelonFeedback501.MoveStage.Arrived)
                m.Feedback.StopMove();
            s.RouteReceipt = 0;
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
                !(observedPoint.sqrMagnitude > .0001f && observedPoint.sqrMagnitude < float.MaxValue))
            {
                // Revoke only this pursuit's own path. ReleaseCombatRoute also
                // checks the current order stamp and the mover destination.
                if (m?.PursuitMove.Active == true) StopCombatPursuitMove(m);
                return false;
            }

            var bot = m.BotOwner;
            var s = m.PursuitMove;
            var role = RoleOf(m);
            float radius = CombatPursuitRadius(role);
            var here = m.Player.Position;
            var leader = m.Commander.Position;
            if (s.Active && (s.Role != role || s.OrderAt != m.CommandIssuedTime ||
                s.AssignmentId != m.Cycle.SquadId)) StopCombatPursuitMove(m);
            if (s.Exhausted) return false;
            if (!(radius > 0f && (here - leader).sqrMagnitude < radius * radius) ||
                (!visible && role != EchelonRole.Vanguard))
            {
                if (s.Active) StopCombatPursuitMove(m);
                return false;
            }
            bool interacting = bot.DoorOpener?.Interacting == true;
            if (!s.Active || s.OrderAt != m.CommandIssuedTime)
            {
                s.Clear();
                s.Active = true;
                s.Role = role;
                s.AssignmentId = m.Cycle.SquadId;
                s.Origin = s.AdvanceFrom = here;
                s.AdvanceAt = now;
                s.OrderAt = m.CommandIssuedTime;
                if (!interacting)
                {
                    EnsureEchelonMovementAuthority(bot);
                    if (bot.Mover.HasPathAndNoComplete) StopCommandMovement(bot);
                    bot.Sprint(false, false);
                }
            }
            // Check even between planning intervals. A new owner may have
            // installed a live path while the failed planner held no receipt.
            if (s.UnacceptedPlans > 0)
            {
                bool replaced = m.Feedback.MoveId != s.UnacceptedMove;
                if (replaced || m.Feedback.ActionId != s.UnacceptedAction || !visible || interacting ||
                    (here - leader).sqrMagnitude <= 18f * 18f || (here - s.AdvanceFrom).sqrMagnitude >= .25f * .25f)
                    s.ClearUnaccepted();
                if (replaced && m.Feedback.MoveId != 0) return true;
            }
            // Progress belongs to the pursuit, not to an individual GoToPoint.
            // Reissuing an accepted but motionless path cannot reset this timer.
            if ((here - s.AdvanceFrom).sqrMagnitude >= .4f * .4f)
            {
                s.AdvanceFrom = here;
                s.AdvanceAt = now;
                s.FailedPlans = s.MissingRoutes = 0;
                if (!s.WaitingForDoor) s.DoorSpent = 0f;
            }
            // Door use is native action feedback, not a stationary walk. Share
            // a finite wait budget until real progress, even if Interacting
            // flickers. Never refresh the target, order or observation timers.
            if (interacting)
            {
                if (!s.WaitingForDoor)
                {
                    s.WaitingForDoor = true;
                    s.DoorStartedAt = now;
                    EchelonContactStats.Note(m, "doorWait");
                }
                if (s.DoorSpent + (now - s.DoorStartedAt) >= 4f)
                {
                    EchelonContactStats.Note(m, "doorTimeout");
                    return ExhaustCombatWalk(m);
                }
                return true;
            }
            if (s.WaitingForDoor)
            {
                s.WaitingForDoor = false;
                // Only the first completion restarts both clocks. Subsequent
                // Interacting flicker merely discounts time actually at the door.
                float elapsed = Mathf.Max(0f, now - s.DoorStartedAt);
                if (s.DoorSpent == 0f)
                {
                    s.AdvanceAt = s.ProgressAt = now;
                    s.Progress = here;
                }
                else
                {
                    s.AdvanceAt += elapsed;
                    s.ProgressAt += elapsed;
                }
                s.DoorSpent += elapsed;
                EnsureEchelonMovementAuthority(bot);
                if (!s.HasRoute && bot.Mover.HasPathAndNoComplete) StopCommandMovement(bot);
                bot.Sprint(false, false);
            }
            bool atLastSight = !visible && (observedPoint - here).sqrMagnitude <= 2.2f * 2.2f;
            if (!atLastSight && now - s.AdvanceAt >= 3.75f) return ExhaustCombatWalk(m);
            // Never obtain a hidden person's current position. Search the last
            // observed bearing only, without writing a goal or advancing aim.
            if (now >= s.NextLook && (!visible || m.AimPostureFrame != Time.frameCount) &&
                bot.Steering is { } steering)
            {
                var direction = observedPoint - here;
                direction.y = 0f;
                var scanForward = s.SearchForward;
                if (!atLastSight || s.Peek == 0)
                {
                    if (direction.sqrMagnitude > .25f) scanForward = direction.normalized;
                    else if (atLastSight && scanForward.sqrMagnitude < .01f)
                    {
                        direction = m.Player.LookDirection;
                        direction.y = 0f;
                        scanForward = direction.normalized;
                    }
                }
                // An unusable bearing or a prior aim must not spend a search
                // step, reserve attention, or postpone the next observation.
                if ((!atLastSight || scanForward.sqrMagnitude > .01f) &&
                    (!m.Cycle.Running || m.Cycle.TryAttend(Time.frameCount)))
                {
                    s.NextLook = now + (atLastSight ? .35f : .12f);
                    s.SearchForward = scanForward;
                    if (atLastSight)
                    {
                        int phase = s.Peek++ & 3;
                        var lateral = Vector3.Cross(Vector3.up, scanForward);
                        steering.LookToPoint(here + Vector3.up * 1.35f + scanForward * 4f +
                            lateral * (phase == 1 ? 4.5f : phase == 3 ? -4.5f : 0f));
                    }
                    else
                    {
                        s.Peek = 0;
                        steering.LookToPoint(observedPoint + Vector3.up * 1.25f);
                    }
                }
            }
            if (s.HasRoute)
            {
                // Progress and failure belong to the specific request. A new
                // controller can take a path to the same point in this frame.
                bool tracked = s.RouteReceipt != 0 && s.RouteReceipt == m.Feedback.MoveId;
                if (!tracked && s.RouteReceipt != 0 && m.Feedback.MoveId != 0)
                {
                    // A new issuer breaks the sequence of missing paths even
                    // when it asked for the same point. Keep the overall budget.
                    s.MissingRoutes = 0;
                    ReleaseCombatRoute(m);
                    return true;
                }
                if ((tracked && m.Feedback.Movement == EchelonFeedback501.MoveStage.Arrived) ||
                    (here - s.Goal).sqrMagnitude <= .35f * .35f)
                {
                    s.FailedPlans = s.MissingRoutes = 0;
                    // Let the actor re-evaluate the lane from the post before
                    // trying a different angle. Arriving is not a failed walk.
                    ReleaseCombatRoute(m);
                    s.NextPlan = Mathf.Max(s.NextPlan, now + .15f);
                    return true;
                }
                if ((here - s.Progress).sqrMagnitude >= .25f * .25f)
                {
                    s.Progress = here;
                    s.ProgressAt = now;
                }
                // The untracked fallback times out sooner than the feedback
                // observer. Never restart a tracked path before it can report
                // its own stall. The overall travel watchdog still applies.
                bool makingWay = tracked ? !m.Feedback.NeedsRepath : now - s.ProgressAt < 1.25f;
                bool hasPath = HasAssaultPath(bot.Mover, s.Goal);
                // A successful GoToPoint often precedes the native path by a
                // frame. Do not drop its receipt before the mover can start.
                if (tracked && makingWay && !hasPath && now - s.RouteIssuedAt < .18f &&
                    (s.Goal - leader).sqrMagnitude < (radius - 1f) * (radius - 1f)) return true;
                if (makingWay && hasPath &&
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
                if (tracked && makingWay && !hasPath)
                {
                    // A completed request is not proof the actor moved. A
                    // mismatched live route is not a missing path either.
                    bool missing = !bot.Mover.HasPathAndNoComplete;
                    s.MissingRoutes = missing ? s.MissingRoutes + 1 : 0;
                    EchelonContactStats.Note(m, missing ? "routeMissing" : "routeMismatch");
                    EchelonSquadBrain501.Report(m, s.AssignmentId, now, progress: false, failed: true);
                    EchelonContactStats.Note(m, "routeRecheck");
                    if (++s.FailedPlans >= 4) return ExhaustCombatWalk(m);
                    s.NextPlan = now;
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
                if (TryFiringStep(m, observedPoint, now, focus: focus, ordinary: ordinary, observed: true, pursuit: s))
                {
                    // A nested native callback can replace this step mid-call.
                    // Adopt only the receipt that the step itself accepted.
                    if (s.RouteReceipt == m.Feedback.MoveId && m.ResponseCover.sqrMagnitude > .01f)
                        RememberCombatWalk(s, here, m.ResponseCover, observedPoint, now, s.RouteReceipt);
                    else s.MissingRoutes = 0;
                    return true;
                }
            }
            if (role == EchelonRole.Defender) toward = observedPoint - leader;
            if (role == EchelonRole.Sniper) toward = observedPoint - s.Origin;
            toward.y = 0f;
            var forward = toward.normalized;
            var side = Vector3.Cross(Vector3.up, forward);
            int rank = EchelonSquadBrain501.OffsetFor(m, now);
            // Seed the rotation once. A failed plan can change rank, but
            // must not make the next round skip or repeat a pair of posts.
            if ((role == EchelonRole.Defender || role == EchelonRole.Sniper) && s.Side == 0)
                s.Side = rank;
            int round = role == EchelonRole.Vanguard ? s.FailedPlans : s.Side++;
            if (EchelonSquadBrain501.SideFor(m, now, round) < 0) side = -side;
            var plan = new EchelonPositionPlan501(visible);
            // A distant vanguard may lose consecutive accepted paths OR get no
            // usable offer at all. Never combine the two streaks. Reallocate
            // two of the existing three probes, keeping the forward fallback.
            bool stationary = visible && role == EchelonRole.Vanguard && s.AssignmentId != 0 &&
                (here - leader).sqrMagnitude > 18f * 18f &&
                (here - s.AdvanceFrom).sqrMagnitude < .25f * .25f;
            int streak = s.MissingRoutes > 0 ? s.MissingRoutes : s.UnacceptedPlans;
            bool tryLocal = stationary && streak >= 2;
            bool submitted = false;
            Vector3? leftStep = null, rightStep = null;
            int offMeshProbe = -1;
            // Three projections per plan. Never turn a failed guard or sniper
            // slot into a walk toward the enemy.
            for (int i = 0; i < 3; i++)
            {
                // SAIN can rank the two side angles against each other. A
                // forward fallback should not outrank both after two losses.
                if (tryLocal && i == 2 && IssuePreferred()) return true;
                Vector3 raw;
                bool local = tryLocal && i < 2;
                if (local)
                {
                    float reach = streak == 2 ? 1.6f : 2.4f;
                    raw = here + side * (i == 0 ? reach : -reach);
                }
                else if (role == EchelonRole.Defender)
                {
                    // Four distinct posts per shoulder inside the five-metre
                    // screen. With both sides on mesh, widen the shallow post
                    // before crossing a teammate's route to the deep one.
                    int pair = round % 4;
                    if (i == 2)
                        pair = pair == 1 && offMeshProbe < 0 ? 3 : (pair + 1) % 4;
                    float depth = pair == 0 ? 2.8f : pair == 2 ? 3.55f : 2.05f;
                    float lateral = pair == 0 ? 2.45f : pair == 1 ? 1.55f : pair == 2 ? 3.45f : 3.35f;
                    bool opposite = i == 1 || (i == 2 && offMeshProbe == 0);
                    raw = leader + forward * depth + side * (opposite ? -lateral : lateral);
                }
                else if (role == EchelonRole.Sniper)
                {
                    // Four plans, three probes each. Keep both wide shoulders
                    // and spend the third probe on a short diagonal instead
                    // of previewing a point in the following pair. A failed
                    // plan can flip the squad side, so derive the diagonals
                    // from the original bearing independently of that flip.
                    int pair = round & 3;
                    if (i < 2)
                    {
                        float lateral = pair == 0 ? 2f : pair == 1 ? 4f : pair == 2 ? 6f : 7.5f;
                        raw = s.Origin + side * (i == 1 ? -lateral : lateral);
                    }
                    else
                    {
                        float lateral = pair < 2 ? 1.35f : 1.5f;
                        if ((pair & 1) != 0) lateral = -lateral;
                        raw = s.Origin + Vector3.Cross(Vector3.up, forward) * lateral +
                            forward * (pair < 2 ? .6f : -.8f);
                    }
                }
                else
                {
                    // Preserve the 2.2 m last-sighting search radius at both ranks.
                    float flank = visible ? 1.4f + 1.25f * rank : 1.15f + .8f * rank;
                    float standoff = visible ? 2.4f : 1.85f - 1.05f * rank;
                    raw = i == 2 ? Vector3.MoveTowards(here, observedPoint, 6f) :
                        observedPoint - forward * standoff + side * (i == 0 ? flank : -flank);
                    raw = Vector3.MoveTowards(leader, raw, CombatWalkLimit);
                }
                if (!NavMesh.SamplePosition(raw, out var hit, .75f, NavMesh.AllAreas))
                {
                    offMeshProbe = i;
                    continue;
                }
                var goal = hit.position;
                // This ray ranks a destination only. Actual fire still requires
                // the per-frame personal visibility, muzzle and team checks.
                if (local && (Mathf.Abs(goal.y - here.y) > .5f ||
                    Physics.Linecast(goal + Vector3.up * 1.35f, observedPoint + Vector3.up * 1.25f,
                        EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore))) continue;
                if ((goal - here).sqrMagnitude < .75f * .75f ||
                    (visible && (goal - observedPoint).sqrMagnitude < 1.8f * 1.8f) ||
                    (role == EchelonRole.Defender && (!InDefenderPosition(goal, leader, observedPoint) ||
                        (goal - leader).sqrMagnitude > 5f * 5f || Vector3.Dot(goal - leader, forward) < 2f)) ||
                    (role == EchelonRole.Sniper && !SniperFiringSlot(goal, s.Origin, observedPoint)) ||
                    !SafeCombatWalk(m, here, goal, leader, observedPoint, now, role, radius, in plan, out bool crosses)) continue;

                if (local)
                {
                    if (i == 0) leftStep = goal; else rightStep = goal;
                }
                if (!plan.WantMore(goal, observedPoint, crosses) && IssuePreferred()) return true;
            }
            if (IssuePreferred()) return true;
            // One failed plan, even if EFT declined several individual candidates.
            bool reported = EchelonSquadBrain501.Report(m, s.AssignmentId, now, progress: false, failed: true);
            EchelonContactStats.Note(m, submitted ? "routeDeclined" : "routeNoOffer");
            s.MissingRoutes = 0;
            if (reported && stationary && m.Feedback.ActionId != 0)
            {
                ++s.UnacceptedPlans;
                s.UnacceptedAction = m.Feedback.ActionId;
                s.UnacceptedMove = m.Feedback.MoveId;
            }
            else s.ClearUnaccepted();
            if (++s.FailedPlans >= 4) return ExhaustCombatWalk(m);
            return true;

            bool IssuePreferred()
            {
                while (plan.Take(out var goal, out bool changed))
                {
                    var prior = MovementIssuer;
                    MovementIssuer = bot;
                    try
                    {
                        if (bot.Mover.Pause) bot.Mover.Pause = false;
                        if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
                        bot.SetPose(1f);
                        bot.Mover.SetTargetMoveSpeed(1f);
                        long token = m.Feedback.RequestMove(here, goal, now, .35f);
                        bool accepted = false;
                        try
                        {
                            submitted = true;
                            accepted = bot.GoToPoint(goal, true, .35f, getUpWithCheck: true,
                                mustHaveWay: false, mustGetUp: false, onlyShortTrie: false,
                                force: true) == NavMeshPathStatus.PathComplete;
                        }
                        finally { m.Feedback.ResolveMove(token, accepted, now); }
                        if (token != 0 && token != m.Feedback.MoveId)
                        {
                            s.MissingRoutes = 0;
                            s.ClearUnaccepted();
                            return true;
                        }
                        if (accepted)
                        {
                            RememberCombatWalk(s, here, goal, observedPoint, now, token);
                            if ((leftStep.HasValue && (goal - leftStep.Value).sqrMagnitude < .0001f) ||
                                (rightStep.HasValue && (goal - rightStep.Value).sqrMagnitude < .0001f))
                                EchelonContactStats.Note(m, "routeSideStep");
                            if (plan.Enabled)
                            {
                                EchelonContactStats.Note(m, "sainRoutePlan");
                                if (changed) EchelonContactStats.Note(m, "sainRouteChanged");
                            }
                            return true;
                        }
                        if (bot.Mover.HasPathAndNoComplete) bot.Mover.Stop();
                    }
                    finally { MovementIssuer = prior; }
                }
                return false;
            }
        }

        // A hit gives us one static report. No EnemyInfo, no new chase or
        // shot. Guard posts are relative to the commander, rifle posts to
        // the original firing position. A failed projection costs one round.
        internal static bool TryResponseAngle501(EchelonMemberState m, Vector3 here, Vector3 origin,
            Vector3 reported, EchelonRole role, int round, float now, out Vector3 goal)
        {
            goal = default;
            bool guard = role == EchelonRole.Defender;
            if ((!guard && role != EchelonRole.Sniper) || m?.Commander == null || m.Player == null ||
                m.BotOwner?.Mover == null || m.HasUrgentRescueTask || m.IsBagOpenByCommander ||
                m.HoldFire || m.IsDowned || !m.IsAlive || m.BotOwner.DoorOpener?.Interacting == true ||
                m.BotOwner.Medecine?.Using == true || m.UrgentRegroupUntil > now ||
                !(reported.sqrMagnitude > .0001f && reported.sqrMagnitude < float.MaxValue)) return false;
            var leader = m.Commander.Position;
            float radius = CombatPursuitRadius(role);
            if (!((here - leader).sqrMagnitude < radius * radius) ||
                (guard ? InDefenderPosition(here, leader, reported) : SniperFiringSlot(here, origin, reported)))
                return false;
            Vector3 forward = reported - (guard ? leader : origin);
            forward.y = 0f;
            if (!(forward.sqrMagnitude >= .25f && forward.sqrMagnitude < float.MaxValue)) return false;
            forward = forward.normalized;
            var side = Vector3.Cross(Vector3.up, forward);
            if ((m.Seat & 1) != 0) side = -side;
            // Use the same capsule, angle, squad separation, nav and corner
            // validation as personal pursuit. No SAIN queries on an unseen target.
            var plan = new EchelonPositionPlan501(false);
            for (int i = 0; i < 2; i++)
            {
                int rank = (round + (m.Seat > 2 ? 1 : 0)) & 3;
                float offset = guard ? 1.65f + rank * .48f : 2f + rank * 1.75f;
                var raw = guard ? leader + forward * (rank % 2 == 0 ? 2.3f : 3.3f) : origin;
                raw += side * (i == 0 ? offset : -offset);
                if (!NavMesh.SamplePosition(raw, out var hit, .65f, NavMesh.AllAreas)) continue;
                var p = hit.position;
                if ((p - here).sqrMagnitude < .75f * .75f ||
                    (guard ? !InDefenderPosition(p, leader, reported) || (p - leader).sqrMagnitude > 25f :
                             !SniperFiringSlot(p, origin, reported)) ||
                    !SafeCombatWalk(m, here, p, leader, reported, now, role, radius, in plan, out _, origin)) continue;
                goal = p;
                return true;
            }
            return false;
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
            Vector3 observed, float now, long receipt)
        {
            s.ClearUnaccepted();
            s.HasRoute = true;
            s.RouteReceipt = receipt;
            s.RouteIssuedAt = now;
            s.Goal = goal;
            s.Observation = observed;
            s.Progress = here;
            s.ProgressAt = now;
        }

        private static bool SafeCombatWalk(EchelonMemberState m, Vector3 here, Vector3 goal,
            Vector3 leader, Vector3 known, float now, EchelonRole role, float limit,
            in EchelonPositionPlan501 plan, out bool crosses, Vector3? fixedPost = null)
        {
            crosses = false;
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
                if (role == EchelonRole.Sniper && (next - (fixedPost ?? m.PursuitMove.Origin)).sqrMagnitude > 8f * 8f) return false;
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
                if (!crosses && plan.Crosses(known, prev, next)) crosses = true;
                length += Vector3.Distance(prev, next);
                prev = next;
            }
            return length <= Vector3.Distance(here, goal) * 2f + 8f;
        }
    }
}
