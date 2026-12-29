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

        // A successful, still active path can carry one extra 0.40 s movement tick.
        // Never refresh this stamp on reuse. It must expire even during a straight run.
        internal bool PursuitPending, PursuitComplete;
        internal float PursuitIssued, PursuitOrder;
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

    // Separate from the route memo. Its one-use lifetime must not suppress a
    // sprint check or keep a sprint alive after a different movement command.
    internal struct FollowSprint
    {
        internal bool Active, Split, LastRunning;
        internal Vector3 Goal, SplitOrigin;
        internal float Order, Issued, NextCheck, NextRequest, NextEdge;
        internal float SplitSince, LastCheck, LastOff, Shortfall, HealthySince;
        internal int IssuedFrame, Attempts;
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

        internal static bool Deny(ref int counter) { ++counter; return false; }
    }

    public static partial class EchelonRuntime
    {
        private const float EmergencyRegroupDistance = 60f;
        private const float EmergencyRetryDelay = 0.25f;
        private static readonly float[] RegroupRings = { 2.4f, 1.25f, 4.0f, 6.5f };
        private static readonly float[] RegroupAngles = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };

        // Only gates the path request. Pose, sprint, speed and door checks still run.
        // A leash recall is the ordinary long-distance Follow branch at running speed.
        private static bool TryReusePursuitRoute(EchelonMemberState member, Vector3 dest, bool allow, float now)
        {
            if (member == null) return false;
            ref var progress = ref member.FollowProgress;
            bool complete = progress.PursuitComplete;
            progress.ForgetPursuitRoute();
            if (!allow) return false;
            try
            {
                var bot = member.BotOwner;
                if (bot == null || member.Commander == null || !member.IsAlive || !member.PursuingCommander ||
                    !IsFreeFollow(member, now) || member.HoldFire || member.ReturnFire ||
                    member.UrgentRegroupUntil > now || member.AssaultPerimeterRecallActive ||
                    member.WaitingForFollowSlot || member.UnpathableSince >= 0f ||
                    now - member.LastUnstuckNudgeTime < 1f || now - member.LastMuzzleSidestepAt < 1.35f ||
                    member.GrenadeBusyUntil > now || member.GrenadeAnimUntil > now ||
                    member.CommanderResponseFrame == Time.frameCount || member.AimPostureFrame == Time.frameCount ||
                    now - member.LastHostileHitAt < 4.5f || now - member.LastCombatEngageTime < 4.5f ||
                    member.NextDoorCheck > now + .3f || bot.DoorOpener?.Interacting == true ||
                    bot.Medecine?.Using == true || bot.WeaponManager?.Reload?.Reloading == true ||
                    bot.ShootData?.Shooting == true || bot.Memory?.HaveEnemy == true ||
                    bot.Memory?.IsUnderFire == true || IsMemberThrowingGrenadeNow(member)) return false;

                var here = member.Player.Position;
                var leader = member.Commander.Position;
                var travel = member.Commander.Velocity;
                travel.y = 0f;
                var gap = leader - here;
                var aim = dest - here;
                gap.y = aim.y = 0f;
                if (!(gap.sqrMagnitude > 14f * 14f && gap.sqrMagnitude < EmergencyRegroupDistance * EmergencyRegroupDistance &&
                      travel.sqrMagnitude >= 2f * 2f && aim.sqrMagnitude > 8f * 8f)) return false;
                var heading = travel.normalized;
                if (!(Vector3.Dot(heading, gap.normalized) > .94f && Vector3.Dot(heading, aim.normalized) > .94f))
                    return false;

                float age = now - progress.PursuitIssued;
                var old = progress.PursuitGoal - here;
                var shift = dest - progress.PursuitGoal;
                var advance = here - progress.PursuitStart;
                var lead = leader - progress.PursuitLeader;
                old.y = advance.y = lead.y = 0f;
                if (complete && age > 0f && age < .75f && progress.PursuitOrder == member.CommandIssuedTime &&
                    old.sqrMagnitude > 8f * 8f && shift.sqrMagnitude <= 6f * 6f && Mathf.Abs(shift.y) <= 1f &&
                    Vector3.Dot(heading, progress.PursuitHeading) > .97f &&
                    Vector3.Dot(old.normalized, aim.normalized) > .99f &&
                    advance.sqrMagnitude >= .15f * .15f && Vector3.Dot(advance.normalized, old.normalized) > .8f &&
                    lead.sqrMagnitude >= .35f * .35f && Vector3.Dot(lead.normalized, heading) > .94f &&
                    (shift.sqrMagnitude < .25f || Vector3.Dot(shift.normalized, heading) > .94f) &&
                    HasAssaultPath(bot.Mover, progress.PursuitGoal))
                    return true;

                // A failed or interrupted GoToPoint must never qualify as a complete leg.
                progress.PursuitPending = true;
                progress.PursuitIssued = now;
                progress.PursuitOrder = member.CommandIssuedTime;
                progress.PursuitGoal = dest;
                progress.PursuitStart = here;
                progress.PursuitLeader = leader;
                progress.PursuitHeading = heading;
            }
            catch { progress.ForgetPursuitRoute(); }
            return false;
        }

        private static void RememberPursuitRoute(EchelonMemberState member, Vector3 dest, NavMeshPathStatus status, float now)
        {
            if (member == null) return;
            ref var progress = ref member.FollowProgress;
            progress.PursuitComplete = progress.PursuitPending && status == NavMeshPathStatus.PathComplete &&
                now == progress.PursuitIssued && (progress.PursuitGoal - dest).sqrMagnitude < .001f;
            progress.PursuitPending = false;
        }

        // Observe the two native sprint signals independently. Order and safety
        // gates are rechecked on the active route, never by computing a new path.
        private static bool SafePursuitSprint(EchelonMemberState m, Vector3 dest, float now, ref PursuitGuards g)
        {
            var bot = m.BotOwner;
            var mover = bot?.Mover;
            var player = m.Player;
            if (m.HasUrgentRescueTask || m.MedicRequestedUntil > now || m.IsDowned)
                return PursuitGuards.Deny(ref g.Rescue);
            if (m.HoldFire || m.ReturnFire) return PursuitGuards.Deny(ref g.Silent);
            if (mover == null || player == null || m.Commander == null || !m.IsAlive || !m.PursuingCommander ||
                !IsFreeFollow(m, now) || m.UrgentRegroupUntil > now || m.AssaultPerimeterRecallActive ||
                m.WaitingForFollowSlot) return PursuitGuards.Deny(ref g.Orders);
            if (m.UnpathableSince >= 0f) return PursuitGuards.Deny(ref g.OffRoute);
            if (now - m.LastUnstuckNudgeTime < 1f) return PursuitGuards.Deny(ref g.Nudge);
            if (now - m.LastMuzzleSidestepAt < 1.35f) return PursuitGuards.Deny(ref g.Muzzle);
            if (m.GrenadeBusyUntil > now || m.GrenadeAnimUntil > now || IsMemberThrowingGrenadeNow(m))
                return PursuitGuards.Deny(ref g.Grenade);
            if (m.CommanderResponseFrame == Time.frameCount || m.AimPostureFrame == Time.frameCount)
                return PursuitGuards.Deny(ref g.Posture);
            if (now - m.LastHostileHitAt < 4.5f || now - m.LastCombatEngageTime < 4.5f)
                return PursuitGuards.Deny(ref g.Recent);
            if (m.NextDoorCheck > now + .3f || bot.DoorOpener?.Interacting == true)
                return PursuitGuards.Deny(ref g.Door);
            if (bot.Medecine?.Using == true) return PursuitGuards.Deny(ref g.Med);
            if (bot.WeaponManager?.Reload?.Reloading == true) return PursuitGuards.Deny(ref g.Reload);
            if (bot.ShootData?.Shooting == true) return PursuitGuards.Deny(ref g.Shooting);
            if (player.ProceduralWeaponAnimation?.IsAiming == true) return PursuitGuards.Deny(ref g.ADS);
            if (bot.BotLay?.IsLay == true) return PursuitGuards.Deny(ref g.Prone);
            var memory = bot.Memory;
            if (memory == null) return PursuitGuards.Deny(ref g.MemoryUnknown);
            if (memory.IsUnderFire) return PursuitGuards.Deny(ref g.UnderFire);
            var enemy = memory.GoalEnemy;
            if (enemy?.IsVisible == true || m.TrackingEnemy?.IsVisible == true)
                return PursuitGuards.Deny(ref g.Visible);
            if (mover.NoSprint) return PursuitGuards.Deny(ref g.Ban);
            if (player.Physical?.CanSprint != true) return PursuitGuards.Deny(ref g.CannotSprint);
            if (mover.Pause || !HasAssaultPath(mover, dest)) return PursuitGuards.Deny(ref g.PathLost);

            var here = player.Position;
            var gap = m.Commander.Position - here;
            var leg = dest - here;
            var corner = mover.CurrentCornerPoint - here;
            var facing = bot.LookDirection;
            gap.y = leg.y = corner.y = facing.y = 0f;
            // A near corner, a turn, or a replaced path must not be overridden.
            bool aligned = gap.sqrMagnitude > 14f * 14f && gap.sqrMagnitude < EmergencyRegroupDistance * EmergencyRegroupDistance &&
                leg.sqrMagnitude > 6.5f * 6.5f && corner.sqrMagnitude > 1.5f * 1.5f &&
                Vector3.Dot(leg.normalized, gap.normalized) > .94f &&
                Vector3.Dot(corner.normalized, leg.normalized) > .9f &&
                Vector3.Dot(corner.normalized, facing.normalized) > .94f;
            if (!aligned) return PursuitGuards.Deny(ref g.Turning);
            if (!memory.HaveEnemy) return true;

            // Native memory can outlive contact. Do not clear the goal or release
            // the route gate. Only a confirmed, long-unseen contact can qualify.
            if (!m.LeashRecallActive || gap.sqrMagnitude < 20f * 20f || m.HasAimPoint || m.TrackingEnemy != null)
                return PursuitGuards.Deny(ref g.MemoryActive);
            if (enemy == null || !enemy.HaveSeen || !(enemy.TimeLastSeen > 0f))
                return PursuitGuards.Deny(ref g.MemoryUnknown);
            if (!(now - enemy.TimeLastSeen >= 8f && now - m.LastHostileHitAt >= 8f && now - m.LastCombatEngageTime >= 8f))
                return PursuitGuards.Deny(ref g.MemoryRecent);
            var known = bot.EnemiesController?.EnemyInfos;
            if (known == null || enemy.Person == null || !known.TryGetValue(enemy.Person, out var current) ||
                !Gfl2Ref.Same(current, enemy)) return PursuitGuards.Deny(ref g.MemoryUnknown);
            foreach (var pair in known)
            {
                var other = pair.Value;
                if (other?.IsVisible == true) return PursuitGuards.Deny(ref g.OtherVisible);
                if (other?.HaveSeen == true && !(now - other.TimeLastSeen >= 8f))
                    return PursuitGuards.Deny(ref g.MemoryRecent);
            }
            ++g.MemoryOld;
            return true;
        }

        private static void StartPursuitSprint(EchelonMemberState m, Vector3 goal, bool reused, float now)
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
            s.Order = m.CommandIssuedTime;
            s.Issued = now;
            s.IssuedFrame = Time.frameCount;
            s.Goal = goal;
            s.NextCheck = now;
            if (reused) ++s.Reuses;
            else ++s.Starts;
            CheckPursuitSprint(m, now, true);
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

        private static void CheckPursuitSprint(EchelonMemberState m, float now, bool issuing)
        {
            ref var s = ref m.FollowProgress.Sprint;
            if (!s.Active || (!issuing && (Time.frameCount == s.IssuedFrame || now < s.NextCheck))) return;
            if (s.Order != m.CommandIssuedTime || now < s.Issued || now - s.Issued > .5f)
            {
                s.Active = s.Split = false;
                return;
            }
            // First recheck on the next tick, then sample at most ten times a second.
            s.NextCheck = issuing ? now : now + .10f;
            try
            {
                ++s.Checks;
                var mover = m.BotOwner?.Mover;
                var physical = m.Player?.Physical;
                if (mover == null || physical == null) { s.Active = s.Split = false; return; }
                bool moving = mover.Sprinting, running = physical.Sprinting;
                PursuitGuards ignored = default;
                if (moving && running)
                {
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
                    ++s.Blocked;
                    s.Split = false;
                    return;
                }
                if (moving)
                {
                    if (!NeedsSprintEdge(m, now, false)) return;
                    mover.Sprint(false, false);
                    if (!s.Active || s.Order != m.CommandIssuedTime || !Gfl2Ref.Same(mover, m.BotOwner?.Mover) ||
                        !SafePursuitSprint(m, s.Goal, now, ref ignored)) { ++s.Cancelled; return; }
                }
                else s.Split = false;
                if (now < s.NextRequest) return;
                s.NextRequest = now + .18f;
                ++s.Requests;
                if (!issuing) ++s.Retries;
                // BotOwner.Sprint can clear aim. Keep the native mover's own
                // restrictions and let it update the player, including stamina.
                mover.Sprint(true, false);
            }
            catch { ++s.Errors; s.Active = s.Split = false; }
            finally
            {
                if (s.ReportAt == 0f) s.ReportAt = now + 5f;
                else if (now >= s.ReportAt)
                {
                    s.ReportAt = now + 5f;
                    try
                    {
                        ref var g = ref s.Stops;
                        if (System.Environment.GetEnvironmentVariable("GFL2_RESPONSE_TRACE") == "1")
                            Rendering.Plugin.Log?.LogInfo($"[Escort pursuit] seat={m.Seat} paths={s.Starts} reuse={s.Reuses} checks={s.Checks} both={s.Both} moverOff={s.Missing} physOffOnly={s.Detached} blocked={s.Blocked}" +
                                $" noSprint={g.Ban} cannotSprint={g.CannotSprint} pathLost={g.PathLost} turnOrNear={g.Turning} requests={s.Requests} retries={s.Retries} edges={s.Edges} errors={s.Errors}" +
                                $" orders={g.Orders} rescue={g.Rescue} silent={g.Silent} offRoute={g.OffRoute} nudge={g.Nudge} muzzle={g.Muzzle} grenade={g.Grenade} posture={g.Posture} recent={g.Recent}" +
                                $" door={g.Door} med={g.Med} reload={g.Reload} shooting={g.Shooting} ads={g.ADS} prone={g.Prone} underFire={g.UnderFire} visible={g.Visible}" +
                                $" memoryUnknown={g.MemoryUnknown} memoryRecent={g.MemoryRecent} memoryActive={g.MemoryActive} otherVisible={g.OtherVisible} memoryOld={g.MemoryOld}" +
                                $" tooNear={s.TooNear} tooFast={s.TooFast} pulses={s.Pulses} grace={s.Grace} cooldown={s.Cooldown} limit={s.Limit} cancelled={s.Cancelled}");
                    }
                    catch { }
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
