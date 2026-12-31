using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    // Movement along a path and closing the gap to a moving Commander are different
    // measurements. Keep the latter per seat, independent of repaths and sidesteps.
    internal struct FollowProgress
    {
        internal const float RecoveryDistance = 28f;
        private float lastSample, bestDistance, lastGain, recentDistance, recentTime;
        private bool tracking, closing;
        private float bestRouteLength, lastRouteProbe;
        private Vector3 routeGoal, routeOrigin;
        private float chaseSample;
        private Vector3 chaseBot, chaseCommander;

        // Age and drift are measured from the original accepted destination.
        // Progress is measured over the latest interval, so a stall expires immediately.
        internal bool PursuitPending, PursuitComplete, PursuitRolling;
        internal float PursuitIssued, PursuitOrder, PursuitChecked;
        internal System.IntPtr PursuitPath;
        internal float PursuitPathSetAt;
        internal Vector3 PursuitGoal, PursuitStart, PursuitLeader, PursuitHeading;
        internal FollowSprint Sprint;

        internal void ForgetPursuitRoute()
        {
            PursuitPending = PursuitComplete = false;
        }

        // The Commander can outpace a follower who is running normally.
        // Measure travel in the chase direction from the last forward gain,
        // never from the low point of a back-and-forth loop.
        internal void ObservePursuit(Vector3 bot, Vector3 commander, float now)
        {
            if (!IsContinuous(now)) chaseBot = bot;
            else
            {
                if (now - chaseSample < 1f) return;
                Vector3 direction = (chaseCommander - chaseBot).normalized;
                float advance = Vector3.Dot(bot - chaseBot, direction);
                float lead = Vector3.Dot(commander - chaseCommander, direction);
                if (advance >= 0.8f)
                {
                    chaseBot = bot;
                    if (lead >= 0.8f) lastGain = now;
                }
            }
            chaseSample = now;
            chaseCommander = commander;
        }

        internal void StopChaseTimer() => tracking = false;

        // A follower may have to run away from the Commander to get around a wall.
        // Only a new best on the same complete route counts. Pacing back and forth
        // or a door opening in front of a stationary follower cannot extend the timer.
        internal bool ObserveRoute(Vector3 origin, Vector3 goal, float remaining, float now)
        {
            if (!(remaining > 0f && remaining < float.MaxValue))
            {
                bestRouteLength = 0f;
                return false;
            }

            bool timely = bestRouteLength > 0f && now >= lastRouteProbe && now - lastRouteProbe <= 2.25f;
            float shiftSq = (goal - routeGoal).sqrMagnitude;
            bool comparable = timely && shiftSq <= 0.5f * 0.5f;
            // A moving Commander can shift the end of a detour. Discount the
            // entire shift, so a new endpoint alone never counts as travel.
            if (timely && !comparable && shiftSq <= 4f * 4f &&
                remaining + Mathf.Sqrt(shiftSq) <= bestRouteLength - 1.2f &&
                (origin - routeOrigin).sqrMagnitude >= 1.2f * 1.2f)
            {
                comparable = true;
                routeGoal = goal;
            }
            lastRouteProbe = now;
            if (comparable && (remaining > bestRouteLength - 1.2f ||
                               (origin - routeOrigin).sqrMagnitude < 1.2f * 1.2f))
                return false;

            bestRouteLength = remaining;
            routeOrigin = origin;
            if (!comparable) routeGoal = goal;
            else lastGain = now;
            return comparable;
        }

        internal bool IsContinuous(float now) =>
            tracking && now >= lastSample && now - lastSample <= 1f;

        internal bool NeedsRecovery(float distance, float now)
        {
            if (distance < RecoveryDistance)
            {
                this = default;
                return false;
            }

            // A different order, rescue or other AI layer may have owned several ticks.
            if (!IsContinuous(now))
            {
                tracking = true;
                bestRouteLength = 0f;
                closing = false;
                bestDistance = recentDistance = distance;
                lastGain = recentTime = now;
            }
            lastSample = now;
            if (distance <= bestDistance - 1.2f)
            {
                bestDistance = distance;
                lastGain = now;
            }
            // The Commander can sprint away and then stop. Let a Doll that is
            // running the gap down finish on foot, without treating every lap
            // around an obstacle as a new best distance.
            if (now - recentTime >= 0.5f)
            {
                closing = recentDistance - distance >= 0.3f;
                recentDistance = distance;
                recentTime = now;
            }

            float stallTime = distance >= 100f ? 1.5f : distance >= 65f ? 3.5f : 4.5f;
            return now - lastGain >= stallTime && !closing && recentDistance - distance < 0.3f;
        }
    }

    // Sprint intent is checked even when the current route needs no replacement.
    internal struct FollowSprint
    {
        internal bool Active, Split, LastRunning, Rolling, Regroup;
        internal Vector3 Goal, SplitOrigin;
        internal float Order, Issued, NextCheck, NextRequest, NextEdge, NextResume;
        internal float SplitSince, LastCheck, LastOff, Shortfall, HealthySince;
        internal int IssuedFrame, Attempts;
        internal long MoveTicket;
        internal int Starts, Reuses, Checks, Both, Missing, Detached, Blocked, Retries, Edges, Errors;
        internal int Requests, Pulses, Grace, Cooldown, Limit, TooNear, TooFast, Cancelled;
        internal float ReportAt;
        internal PursuitGuards Stops;
    }

    // Per reporting interval. Count the first veto on a missing signal, not
    // every condition that also happens to be true on the same check.
    internal struct PursuitGuards
    {
        internal int Orders, Rescue, Silent, OffRoute, Nudge, Muzzle, Grenade, Posture, Recent;
        internal int Door, Med, Reload, Shooting, ADS, Prone, UnderFire, Visible;
        internal int MemoryUnknown, MemoryRecent, MemoryActive, OtherVisible, MemoryOld;
        internal int Ban, CannotSprint, PathLost, Turning;
        internal bool Relay;

        internal string Last;
        internal bool Deny(ref int counter, string reason) { ++counter; Last = reason; return false; }
    }

    public static partial class EchelonRuntime
    {
        private const float EmergencyRegroupDistance = 60f;
        private const float EmergencyRetryDelay = 0.25f;
        private static readonly float[] RegroupRings = { 2.4f, 1.25f, 4.0f, 6.5f };
        private static readonly float[] RegroupAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };

        // The 48982 controller caches the point it just crossed *before* advancing
        // the index. BotMover.CurrentCornerPoint exposes that cache, not the aim
        // of MovePlayer. Read the active leg from the controller on every check,
        // including the check after a path change and the pre-collision callback.
        private static bool TryFollowLeg501(BotMover mover, Vector3 here, out Vector3 leg)
        {
            leg = default;
            if (mover == null || !mover.HasPathAndNoComplete || mover.Pause) return false;
            var route = mover.ActualPathController;
            if (route == null || !route.HavePath) return false;
            var corner = route.CurrentCorner();
            leg = corner - here;
            leg.y = 0f;
            float lengthSq = leg.sqrMagnitude;
            return lengthSq > .0001f && lengthSq < float.MaxValue && float.IsFinite(corner.y);
        }

        // A full route's final corner can differ from the requested point. Bind
        // once at acceptance within the native arrival tolerance. Future checks
        // match that particular path, not just any order with a nearby endpoint.
        private static Vector3 BindFollowPath501(EchelonMemberState m, BotMover mover, Vector3 goal, float tolerance)
        {
            ref var progress = ref m.FollowProgress;
            progress.PursuitPath = System.IntPtr.Zero;
            if (mover == null || !mover.HasPathAndNoComplete) return goal;
            var path = mover.CurPath;
            if (path == null) return goal;
            var end = path.LastCorner();
            if (!((end - goal).sqrMagnitude <= tolerance * tolerance))
            {
                progress.PursuitComplete = false;
                m.Feedback.FollowRouteCause = "endpoint";
                return goal;
            }
            progress.PursuitPath = path.Pointer;
            progress.PursuitPathSetAt = mover.LastPathSetTime;
            progress.PursuitGoal = end;
            return end;
        }

        private static bool SameFollowPath501(EchelonMemberState m, BotMover mover, Vector3 goal)
        {
            ref var p = ref m.FollowProgress;
            if (p.PursuitPath == System.IntPtr.Zero) return HasAssaultPath(mover, goal);
            if (mover == null || !mover.HasPathAndNoComplete) return false;
            var path = mover.CurPath;
            if (path == null || path.Pointer != p.PursuitPath || mover.LastPathSetTime != p.PursuitPathSetAt)
                return false;
            var live = mover.TargetPoint;
            return live != null && live.HasValue && (live.Value - goal).sqrMagnitude <= .05f * .05f;
        }

        // Keep the ordinary post-combat posture near the team. Out of formation,
        // a finished burst needs only the same recovery as FreeTravel501. Active
        // fire, visible threats, ADS, recent incoming fire and orders veto separately.
        private static bool FollowShotHold501(EchelonMemberState m, float now, bool closing)
        {
            float elapsed = now - m.LastCombatEngageTime;
            return elapsed < .75f || (elapsed < 4.5f &&
                (!closing || m.TrackingEnemy != null || m.HasAimPoint || m.CueUntil > now));
        }

        // Only gates the path request. Pose, sprint, speed and door checks still run.
        // A leash recall is the ordinary long-distance Follow branch at running speed.
        private static bool TryReusePursuitRoute(EchelonMemberState member, Vector3 dest, bool allow, float now,
            bool rolling = false)
        {
            if (member == null) return false;
            ref var progress = ref member.FollowProgress;
            bool complete = progress.PursuitComplete;
            progress.ForgetPursuitRoute();
            var feedback = member.Feedback;
            feedback.FollowRouteCause = allow ? "guard" : "ineligible";
            if (!allow) return false;
            try
            {
                var bot = member.BotOwner;
                if (bot == null || member.Commander == null || !member.IsAlive ||
                    !(rolling ? member.FollowingDeparture && !member.PursuingCommander : member.PursuingCommander) ||
                    !IsFreeFollow(member, now) || member.HoldFire || member.ReturnFire ||
                    member.UrgentRegroupUntil > now || member.AssaultPerimeterRecallActive ||
                    member.WaitingForFollowSlot || member.UnpathableSince >= 0f ||
                    now - member.LastUnstuckNudgeTime < 1f || now - member.LastMuzzleSidestepAt < 1.35f ||
                    member.GrenadeBusyUntil > now || member.GrenadeAnimUntil > now ||
                    member.CommanderResponseFrame == Time.frameCount || member.AimPostureFrame == Time.frameCount ||
                    now - member.LastHostileHitAt < 4.5f || FollowShotHold501(member, now, !rolling && member.PursuingCommander) ||
                    member.NextDoorCheck > now + .3f || bot.DoorOpener?.Interacting == true ||
                    bot.Medecine?.Using == true || bot.WeaponManager?.Reload?.Reloading == true ||
                    bot.ShootData?.Shooting == true || bot.Memory == null ||
                    bot.Memory.IsUnderFire || bot.Memory.GoalEnemy?.IsVisible == true ||
                    member.TrackingEnemy?.IsVisible == true || IsMemberThrowingGrenadeNow(member)) return false;

                feedback.FollowRouteCause = "near";
                var here = member.Player.Position;
                var leader = member.Commander.Position;
                var travel = member.Commander.Velocity;
                travel.y = 0f;
                var gap = leader - here;
                var aim = dest - here;
                gap.y = aim.y = 0f;
                if (bot.Memory.HaveEnemy)
                {
                    PursuitGuards guards = default;
                    if (!OldRecallContact501(member, gap, now, ref guards))
                    {
                        feedback.FollowRouteCause = guards.Last;
                        return false;
                    }
                }
                // Once a straight chase is active, keep its valid path until
                // formation takes over. Reissuing every 0.4 s below the entry
                // threshold can cancel the very sprint needed to finish closing.
                bool closing = !rolling && gap.sqrMagnitude <= 14f * 14f && ClosingGain501(travel, gap, aim) > 0f;
                float entry = rolling ? 6f : closing ? 10f : 14f;
                float minimum = rolling ? 4.6f : closing ? 6.5f : 8f;
                if (!(gap.sqrMagnitude > entry * entry &&
                      gap.sqrMagnitude < EmergencyRegroupDistance * EmergencyRegroupDistance &&
                      aim.sqrMagnitude > minimum * minimum)) return false;
                // Keep a moving formation responsive to a change of direction. In
                // pursuit the issued point itself is the intermediate waypoint.
                // Only its *lateral* displacement matters until we approach it.
                var heading = rolling ? travel.normalized : aim.normalized;
                feedback.FollowRouteCause = "rollTurn";
                if (rolling && !(travel.sqrMagnitude >= 2f * 2f &&
                    Vector3.Dot(heading, gap.normalized) > .78f &&
                    Vector3.Dot(heading, aim.normalized) > .78f)) return false;

                float age = now - progress.PursuitIssued;
                var old = progress.PursuitGoal - here;
                var shift = dest - progress.PursuitGoal;
                float heightDelta = Mathf.Abs(shift.y);
                var advance = here - progress.PursuitStart;
                var lead = leader - progress.PursuitLeader;
                old.y = advance.y = lead.y = shift.y = 0f;
                float interval = now - progress.PursuitChecked;
                Vector3 corner = default;
                bool liveCorner = complete && TryFollowLeg501(bot.Mover, here, out corner);
                bool relay = liveCorner && !rolling && gap.sqrMagnitude > 196f &&
                    ClearFollowRelay501(member, bot.Mover, corner, now, complete);
                float maxShift = Mathf.Min(rolling ? 6f : 15f, 2.5f + 8f * age);
                // Use the movement actually observed between calls. Velocity
                // can briefly be zero, especially as a controller changes state.
                float axial = Vector3.Dot(shift, progress.PursuitHeading);
                float drift = rolling ? .75f : Mathf.Clamp(old.magnitude * .14f, 1.6f, 3.5f);
                bool stableCourse = rolling
                    ? Vector3.Dot(heading, progress.PursuitHeading) > .97f &&
                      lead.sqrMagnitude >= .35f * .35f && Vector3.Dot(lead.normalized, heading) > .94f &&
                      (shift.sqrMagnitude < .25f || Vector3.Dot(shift.normalized, heading) > .94f)
                    : axial >= -.75f && (travel.sqrMagnitude < 2f * 2f ||
                      Vector3.Dot(travel.normalized, progress.PursuitHeading) > .52f) &&
                      (lead.sqrMagnitude < .35f * .35f ||
                      Vector3.Dot(lead.normalized, progress.PursuitHeading) > .52f);
                if (complete && progress.PursuitRolling == rolling && age > 0f && age < (rolling ? 1.25f : 3.1f) &&
                    interval > 0f && interval < .65f && progress.PursuitOrder == member.CommandIssuedTime &&
                    old.sqrMagnitude > minimum * minimum && shift.sqrMagnitude <= maxShift * maxShift && stableCourse &&
                    heightDelta <= (rolling ? 1f : 1.5f) && shift.sqrMagnitude - axial * axial <= drift * drift &&
                    liveCorner && (corner.sqrMagnitude > 2.5f * 2.5f || relay) &&
                    Vector3.Dot(old.normalized, aim.normalized) > (rolling ? .99f : .965f) &&
                    advance.sqrMagnitude >= .15f * .15f && advance.magnitude <= 10f * interval + .35f &&
                    Vector3.Dot(advance.normalized, corner.normalized) > .70f &&
                    (rolling ? Vector3.Dot(corner.normalized, old.normalized) > .94f :
                     Vector3.Dot(advance.normalized, old.normalized) > .25f) &&
                    SameFollowPath501(member, bot.Mover, progress.PursuitGoal))
                {
                    progress.PursuitComplete = true;
                    progress.PursuitChecked = now;
                    progress.PursuitStart = here;
                    progress.PursuitLeader = leader;
                    feedback.FollowRouteCause = relay ? "relayReused" : "reused";
                    return true;
                }

                // A failed or interrupted GoToPoint must never qualify as a complete leg.
                feedback.FollowRouteCause = !complete ? "first" :
                    progress.PursuitRolling != rolling || progress.PursuitOrder != member.CommandIssuedTime ? "order" :
                    !(age > 0f && age < (rolling ? 1.25f : 3.1f) && interval > 0f && interval < .65f) ? "age" :
                    !(old.sqrMagnitude > minimum * minimum) ? "approach" :
                    !liveCorner ? "noCorner" : corner.sqrMagnitude <= 6.25f ? "corner" :
                    !stableCourse || shift.sqrMagnitude > maxShift * maxShift || heightDelta > (rolling ? 1f : 1.5f) ||
                    shift.sqrMagnitude - axial * axial > drift * drift ||
                    Vector3.Dot(old.normalized, aim.normalized) <= (rolling ? .99f : .965f) ? "course" :
                    !SameFollowPath501(member, bot.Mover, progress.PursuitGoal) ? "path" : "progress";
                progress.PursuitPending = true;
                progress.PursuitChecked = progress.PursuitIssued = now;
                progress.PursuitRolling = rolling;
                progress.PursuitOrder = member.CommandIssuedTime;
                progress.PursuitGoal = dest;
                progress.PursuitStart = here;
                progress.PursuitLeader = leader;
                progress.PursuitHeading = heading;
            }
            catch { feedback.FollowRouteCause = "error"; progress.ForgetPursuitRoute(); }
            return false;
        }

        private static void RememberPursuitRoute(EchelonMemberState member, Vector3 dest, NavMeshPathStatus status, float now)
        {
            if (member == null) return;
            ref var progress = ref member.FollowProgress;
            progress.PursuitComplete = progress.PursuitPending && status == NavMeshPathStatus.PathComplete &&
                now == progress.PursuitIssued && (progress.PursuitGoal - dest).sqrMagnitude < .001f;
            if (progress.PursuitPending && !progress.PursuitComplete) member.Feedback.FollowRouteCause = "rejected";
            progress.PursuitPending = false;
        }

        // Observe the two native sprint signals independently. Order and safety
        // gates are rechecked on the active route, never by computing a new path.
        private static bool SafePursuitSprint(EchelonMemberState m, Vector3 dest, float now, ref PursuitGuards g)
        {
            g.Relay = false;
            var bot = m.BotOwner;
            var mover = bot?.Mover;
            var player = m.Player;
            if (m.HasUrgentRescueTask || m.MedicRequestedUntil > now || m.IsDowned)
                return g.Deny(ref g.Rescue, nameof(g.Rescue));
            if (m.HoldFire || m.ReturnFire) return g.Deny(ref g.Silent, nameof(g.Silent));
            ref var sprint = ref m.FollowProgress.Sprint;
            if (mover == null || player == null || m.Commander == null || !m.IsAlive ||
                !(sprint.Rolling ? m.FollowingDeparture && !m.PursuingCommander : m.PursuingCommander) ||
                !IsFreeFollow(m, now) || (m.UrgentRegroupUntil > now) != sprint.Regroup || m.AssaultPerimeterRecallActive ||
                m.WaitingForFollowSlot) return g.Deny(ref g.Orders, nameof(g.Orders));
            if (m.UnpathableSince >= 0f) return g.Deny(ref g.OffRoute, nameof(g.OffRoute));
            if (now - m.LastUnstuckNudgeTime < 1f) return g.Deny(ref g.Nudge, nameof(g.Nudge));
            if (now - m.LastMuzzleSidestepAt < 1.35f) return g.Deny(ref g.Muzzle, nameof(g.Muzzle));
            if (m.GrenadeBusyUntil > now || m.GrenadeAnimUntil > now || IsMemberThrowingGrenadeNow(m))
                return g.Deny(ref g.Grenade, nameof(g.Grenade));
            if (m.CommanderResponseFrame == Time.frameCount || m.AimPostureFrame == Time.frameCount)
                return g.Deny(ref g.Posture, nameof(g.Posture));
            if (now - m.LastHostileHitAt < 4.5f || FollowShotHold501(m, now, !sprint.Rolling && m.PursuingCommander))
                return g.Deny(ref g.Recent, nameof(g.Recent));
            if (m.NextDoorCheck > now + .3f || bot.DoorOpener?.Interacting == true)
                return g.Deny(ref g.Door, nameof(g.Door));
            if (bot.Medecine?.Using == true) return g.Deny(ref g.Med, nameof(g.Med));
            if (bot.WeaponManager?.Reload?.Reloading == true) return g.Deny(ref g.Reload, nameof(g.Reload));
            if (bot.ShootData?.Shooting == true) return g.Deny(ref g.Shooting, nameof(g.Shooting));
            if (player.ProceduralWeaponAnimation?.IsAiming == true) return g.Deny(ref g.ADS, nameof(g.ADS));
            if (bot.BotLay?.IsLay == true) return g.Deny(ref g.Prone, nameof(g.Prone));
            var memory = bot.Memory;
            if (memory == null) return g.Deny(ref g.MemoryUnknown, nameof(g.MemoryUnknown));
            if (memory.IsUnderFire) return g.Deny(ref g.UnderFire, nameof(g.UnderFire));
            var enemy = memory.GoalEnemy;
            if (enemy?.IsVisible == true || m.TrackingEnemy?.IsVisible == true)
                return g.Deny(ref g.Visible, nameof(g.Visible));
            if (mover.NoSprint) return g.Deny(ref g.Ban, nameof(g.Ban));
            if (player.Physical?.CanSprint != true) return g.Deny(ref g.CannotSprint, nameof(g.CannotSprint));
            if (mover.Pause || !SameFollowPath501(m, mover, dest)) return g.Deny(ref g.PathLost, nameof(g.PathLost));

            var here = player.Position;
            var gap = m.Commander.Position - here;
            var leg = dest - here;
            if (!TryFollowLeg501(mover, here, out var corner)) return g.Deny(ref g.PathLost, nameof(g.PathLost));
            var facing = bot.LookDirection;
            gap.y = leg.y = corner.y = facing.y = 0f;
            // A near corner, a turn, or a replaced path must not be overridden.
            float minGap = sprint.Rolling ? 6f : 10f;
            float minLeg = sprint.Rolling ? 3.5f : 6.5f;
            if (!(gap.sqrMagnitude > minGap * minGap && gap.sqrMagnitude < EmergencyRegroupDistance * EmergencyRegroupDistance))
                return g.Deny(ref g.Turning, "TurningGap");
            if (!(leg.sqrMagnitude > minLeg * minLeg)) return g.Deny(ref g.Turning, "TurningLeg");
            g.Relay = !sprint.Rolling && gap.sqrMagnitude > 196f &&
                ClearFollowRelay501(m, mover, corner, now, m.FollowProgress.PursuitComplete);
            if (!(corner.sqrMagnitude > 1.5f * 1.5f || g.Relay)) return g.Deny(ref g.Turning, "TurningCorner");
            var forward = corner.normalized;
            if (!(Vector3.Dot(forward, facing.normalized) > .94f)) return g.Deny(ref g.Turning, "TurningFacing");
            var end = leg.normalized;
            var leader = gap.normalized;
            float aim = Vector3.Dot(end, leader);
            float course = Vector3.Dot(forward, end);
            bool goalAligned = aim > (sprint.Rolling ? .8f : .94f);
            if (!(goalAligned && course > .9f) &&
                !(gap.sqrMagnitude > 14f * 14f && corner.sqrMagnitude > 4.5f * 4.5f &&
                  aim > .70f && course > .25f && Vector3.Dot(forward, leader) > .25f &&
                  StraightFollowSegment501(m, mover, forward, now)))
                return g.Deny(ref g.Turning, goalAligned ? "TurningPath" : "TurningGoal");
            return !memory.HaveEnemy || OldRecallContact501(m, gap, now, ref g);
        }

        // A detour can start with a long straight leg even when its endpoint
        // is off-axis. Trust only the current corner of our complete, live route
        // and an actor already travelling straight along it. No new path or gain.
        private static bool StraightFollowSegment501(EchelonMemberState m, BotMover mover, Vector3 forward, float now, bool? accepted = null)
        {
            ref var path = ref m.FollowProgress;
            ref var s = ref path.Sprint;
            if (!s.Active || s.Rolling || s.Regroup || s.Order != m.CommandIssuedTime ||
                s.MoveTicket == 0 || s.MoveTicket != m.Feedback.MoveId ||
                !(accepted ?? path.PursuitComplete) || path.PursuitPending || path.PursuitRolling ||
                path.PursuitPath == System.IntPtr.Zero || path.PursuitOrder != s.Order ||
                !(now >= path.PursuitIssued && now - path.PursuitIssued < 3.1f) ||
                m.Feedback.Movement is not (EchelonFeedback501.MoveStage.Accepted or EchelonFeedback501.MoveStage.Advancing) ||
                (m.Cycle.Layer == EscortLayer501.Urgent && !m.LeashRecallActive) ||
                m.HasAimPoint || m.CueUntil > now || now - LastSquadHitTime < 4.5f ||
                now - CommanderLastHitTime < 4.5f || !mover.IsMoving || !FreeTravel501(m, now, Time.frameCount))
                return false;
            var actor = m.Player;
            var ctx = actor.MovementContext;
            if (ctx == null || !ctx.IsGrounded || !ctx.CanSprint || actor.IsCoughSprintLocked || !m.BotOwner.CanSprintPlayer ||
                ctx.IsInPronePose || ctx.IsInMountedState || ctx.IsStationaryWeaponInHands || ctx.IsAnimatorInteractionOn ||
                actor.CurrentManagedState?.Name is not (EPlayerState.Run or EPlayerState.Sprint) ||
                !(actor.InputDirection.y > .85f)) return false;
            var velocity = actor.Velocity;
            if (!(Mathf.Abs(velocity.y) < .8f && Mathf.Abs(mover.ActualPathController.CurrentCorner().y - actor.Position.y) < .6f))
                return false;
            velocity.y = 0f;
            return velocity.sqrMagnitude > .8f * .8f && Vector3.Dot(velocity.normalized, forward) > .90f;
        }

        // Read at most six more vertices of the bound native route. Only the
        // native mover advances the index. Never extend stride across a corner.
        private static bool ClearFollowRelay501(EchelonMemberState m, BotMover mover, Vector3 leg, float now, bool complete)
        {
            if (!(complete && leg.sqrMagnitude > .04f && leg.sqrMagnitude <= 6.25f)) return false;
            var axis = leg.normalized;
            if (!StraightFollowSegment501(m, mover, axis, now, complete)) return false;
            var facing = m.BotOwner.LookDirection;
            facing.y = 0f;
            if (!(Vector3.Dot(axis, facing.normalized) > .94f)) return false;
            var path = mover.CurPath;
            if (path == null || path.Pointer != m.FollowProgress.PursuitPath ||
                mover.LastPathSetTime != m.FollowProgress.PursuitPathSetAt) return false;
            int index = path.CurIndex;
            var pts = path.Corners;
            if (pts == null || index < 0 || index >= pts.Length - 1) return false;
            var here = m.Player.Position;
            var prev = pts[index];
            var first = prev - here;
            first.y = 0f;
            if (!((first - leg).sqrMagnitude < .0025f && Mathf.Abs(prev.y - here.y) < .25f)) return false;
            for (int n = 0; n < 6 && ++index < pts.Length; ++n)
            {
                var point = pts[index];
                var segment = point - prev;
                float rise = Mathf.Abs(segment.y);
                segment.y = 0f;
                if (!(segment.sqrMagnitude > .01f && rise <= .12f * segment.magnitude &&
                    Mathf.Abs(point.y - here.y) < .5f && Vector3.Dot(axis, segment.normalized) > .99f)) return false;
                if (Vector3.Dot(point - here, axis) > 4.5f) return true;
                prev = point;
            }
            return false;
        }

        // Route continuity and sprint must agree about a *known*, long-unseen
        // contact. No memory is cleared and a fresh or visible target vetoes both.
        private static bool OldRecallContact501(EchelonMemberState m, Vector3 gap, float now, ref PursuitGuards g)
        {
            var bot = m.BotOwner;
            var enemy = bot.Memory.GoalEnemy;
            if (!m.LeashRecallActive || gap.sqrMagnitude < 20f * 20f || m.HasAimPoint || m.TrackingEnemy != null)
                return g.Deny(ref g.MemoryActive, nameof(g.MemoryActive));
            if (enemy == null || !enemy.HaveSeen || !(enemy.TimeLastSeen > 0f))
                return g.Deny(ref g.MemoryUnknown, nameof(g.MemoryUnknown));
            if (!(now - enemy.TimeLastSeen >= 8f && now - m.LastHostileHitAt >= 8f && now - m.LastCombatEngageTime >= 8f))
                return g.Deny(ref g.MemoryRecent, nameof(g.MemoryRecent));
            var known = bot.EnemiesController?.EnemyInfos;
            if (known == null || enemy.Person == null || !known.TryGetValue(enemy.Person, out var current) ||
                !Gfl2Ref.Same(current, enemy)) return g.Deny(ref g.MemoryUnknown, nameof(g.MemoryUnknown));
            foreach (var pair in known)
            {
                var other = pair.Value;
                if (other?.IsVisible == true) return g.Deny(ref g.OtherVisible, nameof(g.OtherVisible));
                if (other?.HaveSeen == true && !(now - other.TimeLastSeen >= 8f))
                    return g.Deny(ref g.MemoryRecent, nameof(g.MemoryRecent));
            }
            ++g.MemoryOld;
            return true;
        }

        // Native patrol/follower actions can clear the mover request directly.
        // Only protect an existing straight chase between our own seat updates.
        // Never start a sprint here or interfere with physical speed / path stops.
        internal static bool BeforeFollowSprint501(BotMover __instance, bool __0)
        {
            if (__0 || followPermits501 == null || !EchelonRaidManager.OnRaidThread) return true;
            try
            {
                var bot = __instance?._owner;
                if (bot == null || Gfl2Ref.Same(bot, MovementIssuer) ||
                    !TryGetMemberByBot(bot, out var m) || m == null || m.Cycle.Running ||
                    !Gfl2Ref.Same(bot.Mover, __instance)) return true;
                int index = m.Seat - 1;
                if ((uint)index >= (uint)followPermits501.Length) return true;
                ref var permit = ref followPermits501[index];
                int frame = Time.frameCount;
                if (!ReferenceEquals(permit.Member, m) || unchecked((uint)(frame - permit.Frame)) > 1u) return true;
                if (!KeepFollowSprint501(m, __instance, in permit, frame, Time.time))
                {
                    ++m.Feedback.FollowSprintReleases;
                    return true;
                }
                ++m.Feedback.FollowSprintVetoes;
                return false;
            }
            catch { return true; }
        }

        private static bool KeepFollowSprint501(EchelonMemberState m, BotMover mover,
            in FollowPermit501 permit, int frame, float now)
        {
            ref var path = ref m.FollowProgress;
            ref var s = ref path.Sprint;
            if (!(now >= permit.At && now - permit.At <= .12f && permit.Gain > 0f) ||
                m.Cycle.Frame != permit.Frame || m.CommandIssuedTime != permit.Order ||
                (m.Cycle.Layer == EscortLayer501.Urgent && !m.LeashRecallActive) ||
                !s.Active || s.Rolling || s.Regroup || s.Order != permit.Order ||
                s.MoveTicket == 0 || s.MoveTicket != m.Feedback.MoveId ||
                !(now >= s.Issued && now - s.Issued <= .5f) ||
                !path.PursuitComplete || path.PursuitPending || path.PursuitRolling ||
                path.PursuitOrder != permit.Order || path.PursuitPath == System.IntPtr.Zero ||
                path.PursuitPath != permit.Path || path.PursuitPathSetAt != permit.PathSetAt ||
                !(now >= path.PursuitIssued && now - path.PursuitIssued < 3.1f) ||
                m.Feedback.Movement is not (EchelonFeedback501.MoveStage.Advancing or EchelonFeedback501.MoveStage.Accepted) ||
                m.HasAimPoint || m.CueUntil > now || now - LastSquadHitTime < 4.5f ||
                now - CommanderLastHitTime < 4.5f || !mover.Sprinting || !mover.IsMoving ||
                !FreeTravel501(m, now, frame)) return false;

            PursuitGuards ignored = default;
            if (!SafePursuitSprint(m, s.Goal, now, ref ignored)) return false;
            var actor = m.Player;
            var ctx = actor.MovementContext;
            if (actor.Pointer != permit.Player || !Gfl2Ref.Same(m.BotOwner.GetPlayer, actor) ||
                ctx == null || ctx.Pointer != permit.Context ||
                !ctx.IsGrounded || !ctx.CanSprint || actor.IsCoughSprintLocked || !m.BotOwner.CanSprintPlayer ||
                ctx.IsInPronePose || ctx.IsInMountedState || ctx.IsStationaryWeaponInHands ||
                ctx.IsAnimatorInteractionOn || actor.CurrentManagedState?.Name is not (EPlayerState.Run or EPlayerState.Sprint) ||
                !(actor.InputDirection.y > .85f)) return false;

            var velocity = actor.Velocity;
            var leg = mover.ActualPathController.CurrentCorner() - actor.Position;
            if (!(Mathf.Abs(velocity.y) < .8f && Mathf.Abs(leg.y) < .6f)) return false;
            velocity.y = leg.y = 0f;
            return velocity.sqrMagnitude > .8f * .8f && leg.sqrMagnitude > 2.5f * 2.5f &&
                Vector3.Dot(velocity.normalized, leg.normalized) > .9f &&
                Vector3.Dot(permit.Heading, leg.normalized) > .94f;
        }

        private static void StartPursuitSprint(EchelonMemberState m, Vector3 goal, bool reused, float now, bool rolling = false)
        {
            ref var s = ref m.FollowProgress.Sprint;
            if (s.Order != m.CommandIssuedTime || now < s.Issued || now - s.Issued > 3f)
                s.Attempts = 0;
            if (!s.Active || s.Order != m.CommandIssuedTime || now < s.Issued || now - s.Issued > .55f)
            {
                s.Split = false;
                s.HealthySince = 0f;
            }
            s.Active = true;
            s.Rolling = rolling;
            s.Regroup = m.UrgentRegroupUntil > now;
            s.Order = m.CommandIssuedTime;
            s.MoveTicket = m.Feedback.MoveId;
            s.Issued = now;
            s.IssuedFrame = Time.frameCount;
            s.Goal = goal;
            s.NextCheck = now;
            if (reused) ++s.Reuses;
            else ++s.Starts;
            CheckPursuitSprint(m, now, true, reused);
        }

        // Sample only while the same route, command and all safety checks are
        // valid. Credit time between consecutive missing readings. A short true
        // pulse costs time but does not erase a sustained low-speed shortfall.
        private static bool NeedsSprintEdge(EchelonMemberState m, float now, bool running)
        {
            ref var s = ref m.FollowProgress.Sprint;
            var here = m.Player.Position;
            var gap = m.Commander.Position - here;
            var velocity = m.Player.Velocity;
            gap.y = velocity.y = 0f;
            float dt = now - s.LastCheck;
            s.LastCheck = now;
            if (!(gap.sqrMagnitude >= 20f * 20f)) { ++s.TooNear; s.Split = false; return false; }
            if (!(velocity.sqrMagnitude < 2f * 2f)) { ++s.TooFast; s.Split = false; return false; }
            // Two true samples may span three check intervals from off to off.
            // Allow for frame rounding at 30–120 Hz without bridging a pause.
            if (dt < 0f || dt > .25f || now - s.LastOff > .4f) s.Split = false;
            if (!s.Split)
            {
                if (running) return false;
                s.Split = true;
                s.LastRunning = false;
                s.SplitOrigin = here;
                s.SplitSince = s.LastOff = now;
                s.Shortfall = 0f;
                ++s.Grace;
                return false;
            }
            var displacement = here - s.SplitOrigin;
            displacement.y = 0f;
            float age = now - s.SplitSince;
            if (age >= .4f && !(displacement.sqrMagnitude < 4f * age * age))
            { ++s.TooFast; s.Split = false; return false; }
            if (running)
            {
                ++s.Pulses;
                s.LastRunning = true;
                s.Shortfall = Mathf.Max(0f, s.Shortfall - dt);
                return false;
            }
            s.LastOff = now;
            bool consecutive = !s.LastRunning;
            s.LastRunning = false;
            if (consecutive) s.Shortfall += dt;
            if (!consecutive || s.Shortfall < .85f) { ++s.Grace; return false; }
            if (now < s.NextEdge || now < s.NextRequest) { ++s.Cooldown; return false; }
            if (s.Attempts >= 2) { ++s.Limit; return false; }
            s.Split = false;
            s.NextEdge = now + 2.5f;
            ++s.Attempts;
            ++s.Edges;
            return true;
        }

        // A mover that is already "sprinting" ignores another identical request.
        // If the running character has actually dropped the request, resume it at
        // the native player input boundary. Never pulse the mover off to do this.
        private static bool ResumeFollowRun501(EchelonMemberState m, float now, ref FollowSprint s)
        {
            if (now < s.NextResume || m.Cycle.OwnsCurrentOrPriorAttention(Time.frameCount)) return false;
            var actor = m.Player;
            var ctx = actor.MovementContext;
            if (ctx == null || actor.IsSprintEnabled || ctx.IsSprintEnabled || !ctx.CanSprint ||
                actor.IsCoughSprintLocked || !ctx.IsGrounded || actor.IsInPronePose || ctx.IsInPronePose ||
                ctx.IsInMountedState || ctx.IsStationaryWeaponInHands || ctx.IsAnimatorInteractionOn ||
                actor.BtrState != EPlayerBtrState.Outside || !m.BotOwner.CanSprintPlayer ||
                actor.CurrentManagedState?.Name is not (EPlayerState.Run or EPlayerState.Sprint)) return false;
            var velocity = actor.Velocity;
            if (!TryFollowLeg501(m.BotOwner.Mover, actor.Position, out var forward)) return false;
            forward.y = velocity.y = 0f;
            if (!(velocity.sqrMagnitude > .8f * .8f && (forward.sqrMagnitude > 2.5f * 2.5f || s.Stops.Relay) &&
                Vector3.Dot(velocity.normalized, forward.normalized) > .87f)) return false;
            s.NextResume = now + .25f;
            ++m.Feedback.FollowSprintResumes;
            actor.EnableSprint(true);
            return true;
        }

        private static void CheckPursuitSprint(EchelonMemberState m, float now, bool issuing, bool reused = false)
        {
            ref var s = ref m.FollowProgress.Sprint;
            if (!s.Active || (!issuing && (Time.frameCount == s.IssuedFrame || now < s.NextCheck))) return;
            if (s.Order != m.CommandIssuedTime || now < s.Issued || now - s.Issued > .5f)
            {
                m.Feedback.FollowSprintCause = "expired";
                s.Active = s.Split = false;
                return;
            }
            // First recheck on the next tick, then sample at most ten times a second.
            s.NextCheck = issuing ? now : now + .10f;
            try
            {
                ++s.Checks;
                m.Feedback.FollowSprintCause = "missing";
                var mover = m.BotOwner?.Mover;
                var physical = m.Player?.Physical;
                if (mover == null || physical == null) { s.Active = s.Split = false; return; }
                bool moving = mover.Sprinting, running = physical.Sprinting;
                PursuitGuards ignored = default;
                if (moving && running)
                {
                    m.Feedback.FollowSprintCause = "running";
                    ++s.Both;
                    if (s.Attempts > 0)
                    {
                        // Brief pulses may not refresh the two-edge budget.
                        if (s.HealthySince == 0f) s.HealthySince = now;
                        if (now - s.HealthySince >= 1.25f) s.Attempts = 0;
                    }
                    if (s.Split)
                    {
                        if (SafePursuitSprint(m, s.Goal, now, ref ignored)) NeedsSprintEdge(m, now, true);
                        else s.Split = false;
                    }
                    return;
                }
                s.HealthySince = 0f;
                if (moving) ++s.Detached; else ++s.Missing;
                if (!SafePursuitSprint(m, s.Goal, now, ref s.Stops))
                {
                    m.Feedback.FollowSprintCause = s.Stops.Last;
                    ++s.Blocked;
                    s.Split = false;
                    return;
                }
                if (moving)
                {
                    m.Feedback.FollowSprintCause = "physicalOff";
                    if (ResumeFollowRun501(m, now, ref s)) { m.Feedback.FollowSprintCause = s.Stops.Relay ? "relayResume" : "resume"; return; }
                    if (!NeedsSprintEdge(m, now, false)) return;
                    var previous = MovementIssuer;
                    MovementIssuer = m.BotOwner;
                    try { mover.Sprint(false, false); }
                    finally { MovementIssuer = previous; }
                    if (!s.Active || s.Order != m.CommandIssuedTime || !Gfl2Ref.Same(mover, m.BotOwner?.Mover) ||
                        !SafePursuitSprint(m, s.Goal, now, ref ignored)) { ++s.Cancelled; return; }
                }
                else s.Split = false;
                // A successful route replacement can explicitly clear sprint.
                // A short anti-spam window for refusals must not lose that edge.
                if (now < s.NextRequest && (!issuing || reused))
                {
                    m.Feedback.FollowSprintCause = "cooldown";
                    return;
                }
                s.NextRequest = now + .18f;
                ++s.Requests;
                m.Feedback.FollowSprintCause = s.Stops.Relay ? "relayRequest" : "request";
                if (!issuing) ++s.Retries;
                // BotOwner.Sprint can clear aim. Keep the native mover's own
                // restrictions and let it update the player, including stamina.
                mover.Sprint(true, false);
            }
            catch { m.Feedback.FollowSprintCause = "error"; ++s.Errors; s.Active = s.Split = false; }
            finally
            {
                if (s.ReportAt == 0f) s.ReportAt = now + 5f;
                else if (now >= s.ReportAt)
                {
                    s.ReportAt = now + 5f;
                    s.Starts = s.Reuses = s.Checks = s.Both = s.Missing = s.Detached = s.Blocked = s.Retries = s.Edges = s.Errors = 0;
                    s.Stops = default;
                    s.Requests = s.TooNear = s.TooFast = s.Pulses = s.Grace = s.Cooldown = s.Limit = s.Cancelled = 0;
                }
            }
        }

        private static bool BeyondRegroupLimit(Vector3 bot, Vector3 commander)
        {
            float gapSq = (bot - commander).sqrMagnitude;
            return gapSq >= EmergencyRegroupDistance * EmergencyRegroupDistance && gapSq < float.MaxValue;
        }

        internal static bool EmergencyRegroupPending(EchelonMemberState member)
        {
            if (member == null) return false;
            int frame = Time.frameCount;
            if (member.EmergencyRegroupCheckedFrame == frame)
                return member.EmergencyRegroupHeldFrame == frame;
            // A live BigBrain can poll before the raid manager. Let the outer
            // tick own the actual warp, even when the prior tick was nearby.
            return member.Player != null && member.Commander != null &&
                   BeyondRegroupLimit(member.Player.Position, member.Commander.Position);
        }

        private static void StopRegroupRoute(EchelonMemberState member)
        {
            StopCommandMovement(member.BotOwner);
            member.BotOwner?.Sprint(false, false);
        }

        // Runs once per member before the ordinary AI layers. No action, camera,
        // current route or successful stealth relocation can defer the hard limit.
        internal static bool TryEmergencyRegroup(EchelonMemberState member)
        {
            if (member == null) return false;
            int frame = Time.frameCount;
            if (member.EmergencyRegroupHeldFrame == frame) return false;
            member.EmergencyRegroupCheckedFrame = frame;
            if (!member.IsAlive || member.Commander == null || member.Commander.HealthController?.IsAlive != true)
                return false;

            Vector3 commander = member.Commander.Position;
            if (!BeyondRegroupLimit(member.Player.Position, commander))
            {
                member.NextEmergencyRegroupAt = 0f;
                member.EmergencyRegroupProbe = 0;
                return false;
            }

            // Hold the entire frame, including a successful landing, so later
            // brain callbacks cannot immediately reissue a stale destination.
            member.EmergencyRegroupHeldFrame = frame;
            float now = Time.unscaledTime;
            float retryIn = member.NextEmergencyRegroupAt - now;
            if (retryIn > 0f && retryIn <= EmergencyRetryDelay)
            {
                if (member.BotOwner?.Mover?.HasPathAndNoComplete == true) StopRegroupRoute(member);
                return false;
            }
            member.NextEmergencyRegroupAt = now + EmergencyRetryDelay;
            int probe = member.EmergencyRegroupProbe;
            member.EmergencyRegroupProbe = (probe + 1) % (RegroupAngles.Length * RegroupRings.Length);
            if (!TryRegroupSpot(member, commander, probe, out var point, out bool groundedOnly) ||
                !ApplySilentRelocation(member, point, commander, Time.time, verifyArrival: true, groundedOnly: groundedOnly))
            {
                StopRegroupRoute(member);
                return false;
            }

            // Retire distant destinations without issuing another bot command:
            // preserve downed, revive, fire discipline and commander-defense state.
            member.NextEmergencyRegroupAt = 0f;
            member.EmergencyRegroupProbe = 0;
            member.Order = EchelonOrder.Follow;
            member.Lock = EchelonLock.None;
            member.GuardAnchor = null;
            member.MeleeChargeUntil = 0f;
            member.UrgentRegroupUntil = 0f;
            member.RescueLastProgressPos = member.Player.Position;
            member.RescueStuckSince = Time.time;
            member.CommanderResponseId = 0;
            ResetMovementOrderState(member);
            return true;
        }

        private static bool TryRegroupSpot(EchelonMemberState member, Vector3 commander, int probe,
            out Vector3 point, out bool groundedOnly)
        {
            point = default;
            groundedOnly = false;
            Vector3 forward = member.Commander.LookDirection;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            else forward.Normalize();
            float angle = (member.Seat <= 2 ? 115f : 160f) * ((member.Seat & 1) == 0 ? 1f : -1f);
            int mask = EchelonTacticalSight.SolidMask;
            // Prefer a nearby baked surface. A missing mesh, an isolated island
            // or a partial path must not strand a member across the map.
            // If the native mover rejects a point, vary both radius and angle.
            // One angle may be the only open direction in a corridor. Advance
            // one extra ring per rotation to cover all pairs without more rays.
            int firstRing = (probe + probe / RegroupAngles.Length) % RegroupRings.Length;
            for (int r = 0; r < RegroupRings.Length; r++)
            {
                float radius = RegroupRings[(firstRing + r) % RegroupRings.Length];
                for (int i = 0; i < RegroupAngles.Length; i++)
                {
                    float yaw = angle + RegroupAngles[(i + probe) % RegroupAngles.Length];
                    Vector3 target = commander + Quaternion.Euler(0f, yaw, 0f) * forward * radius;
                    if (!Physics.Raycast(target + Vector3.up * 1.5f, Vector3.down, out var floor,
                            3f, mask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.65f)
                        continue;
                    Vector3 candidate = floor.point;
                    bool onMesh = NavMesh.SamplePosition(candidate, out var nav, 0.35f, NavMesh.AllAreas);
                    if (onMesh) candidate = nav.position;
                    if (Mathf.Abs(candidate.y - commander.y) > 1.25f ||
                        IsTooCloseToOtherEscort(candidate, commander, member, member.Seat, 1.1f * 1.1f, 0.9f * 0.9f) ||
                        Physics.Linecast(commander + Vector3.up, candidate + Vector3.up, mask, QueryTriggerInteraction.Ignore) ||
                        Gfl2Bool.CheckCapsule(candidate + Vector3.up * 0.36f, candidate + Vector3.up * 1.55f,
                            0.32f, mask, QueryTriggerInteraction.Ignore))
                        continue;

                    if (onMesh)
                    {
                        point = candidate;
                        groundedOnly = false;
                        return true;
                    }
                    if (!groundedOnly)
                    {
                        point = candidate;
                        groundedOnly = true;
                    }
                }
            }
            return groundedOnly;
        }

        private static bool IsFreeFollow(EchelonMemberState m, float now) =>
            ShouldMirrorCommander(m) && !m.IsDowned && !m.HasUrgentRescueTask &&
            !m.IsBagOpenByCommander && m.MedicRequestedUntil <= now &&
            m.MeleeChargeUntil <= now &&
            (m.TacticalAction == EchelonTacticalActionType.None || m.TacticalActionUntil <= now) &&
            (m.CombatOrder == EchelonCombatOrderType.None || m.CombatOrderUntil <= now);

        // Avoid chasing a moving flank, cover point or the wrong side of a barrier on
        // a long run. The formation takes over again before reaching the Commander.
        private static bool TryFollowAnchor(Vector3 position, out Vector3 point)
        {
            if ((NavMesh.SamplePosition(position, out var hit, 2.5f, NavMesh.AllAreas) &&
                 Mathf.Abs(hit.position.y - position.y) <= 1.5f) ||
                (NavMesh.SamplePosition(position, out hit, 12f, NavMesh.AllAreas) &&
                 Mathf.Abs(hit.position.y - position.y) <= 3.8f))
            {
                point = hit.position;
                return true;
            }
            point = default;
            return false;
        }

        private static Vector3 FollowRunTarget(Vector3 cmdPos, Vector3 botPos)
        {
            if (TryFollowAnchor(cmdPos, out Vector3 point))
                return point;

            // Do not send an EFT mover onto unbaked terrain near Interchange's
            // outer spawns. Keep separated seats on the edge until it advances.
            if (NavMesh.SamplePosition(cmdPos, out var edge, 65f, NavMesh.AllAreas) &&
                Mathf.Abs(edge.position.y - cmdPos.y) <= 6f &&
                Vector3.Distance(edge.position, cmdPos) + 2f < Vector3.Distance(botPos, cmdPos))
                return edge.position;
            return botPos;
        }

        // A stationary flank can be only 4 m away. Its radial speed stays low
        // while the Commander starts moving, even during a full sprint.
        private static bool StartingFollowMove(EchelonMemberState m, Vector3 toBot)
        {
            if (!m.HasCachedFormationGoal || m.BotOwner.Mover?.HasPathAndNoComplete != false)
                return false;
            // Keep the quiet formation's slower polling cadence and do not turn a short
            // adjustment into a departure. Once travelling, slow walks need a route too.
            if (m.HoldFire && Time.time < m.NextFormationComputeTime) return false;
            const float minimumTravel = 0.4f;
            var delta = m.Commander.Position - m.LastFormationCmdPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 1.25f * 1.25f) return false;
            var velocity = m.Commander.Velocity;
            velocity.y = 0f;
            return velocity.sqrMagnitude >= minimumTravel * minimumTravel &&
                   Vector3.Dot(delta, velocity) > 0f && Vector3.Dot(toBot, velocity) <= 0f;
        }

        // Follow a moving slot, not the last place at which the slot was sampled.
        // The cached point stays on the mesh and remains the reservation for this seat.
        private static Vector3 RollingDestination(EchelonMemberState m, Vector3 slot, Vector3 travel,
            Vector3 look, float now, out float pace)
        {
            var direction = travel.normalized;
            var leader = m.Commander.Position;
            var shift = leader - m.LastFormationCmdPos;
            shift.y = 0f;
            float advance = Mathf.Clamp(Vector3.Dot(shift, direction), 0f, 1.25f);
            var error = slot + direction * advance - m.Player.Position;
            error.y = 0f;
            float behind = Vector3.Dot(error, direction);
            // A short sprint closes a real deficit. Do not sprint back and forth
            // when a slot moves a few centimetres across the entry threshold.
            m.ClosingFormationGap = !m.HoldFire && behind > (m.ClosingFormationGap ? 1.1f : 2.6f);
            float walk = Mathf.Clamp(m.Commander.Speed, 0.16f, 1f);
            pace = m.ClosingFormationGap ? 1f : Mathf.Clamp(walk + (behind - 0.45f) * 0.32f, 0.16f, 1f);

            // Continue beyond the arrival radius until the next command. Reject
            // shortcuts into the commander, another seat, walls and different floors.
            float lead = Mathf.Min(2.8f, advance + 1.1f + travel.magnitude * 0.40f);
            if (IsCandidateSafeAndReachable(slot, slot + direction * lead, 0.4f, 1.3f, out var projected) &&
                (projected - leader).sqrMagnitude >= 1.5f * 1.5f &&
                !IsPointInsideFrontFiringCone(leader, look, projected, 6.5f, 36f) &&
                !IsOccupiedFollowSlot(m, projected, leader, now))
                return projected;
            return slot;
        }

        private static bool CommanderPullingAway(EchelonMemberState m, Vector3 toBot, float distance)
        {
            if (distance < 5.5f || m.HoldFire) return false;
            Vector3 velocity = m.Commander.Velocity;
            velocity.y = 0f;
            return Vector3.Dot(velocity, toBot) < -1.25f * distance;
        }
    }
}
