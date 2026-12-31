using System.Threading;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // One instance per member. Only the raid thread writes it. The caller chooses
    // an order and target. Receipts can advise a new plan, never issue an action.
    internal sealed class EchelonFeedback501
    {
        internal enum MoveStage : byte { Idle, Requested, Accepted, Advancing, Paused, Rejected, Blocked, Arrived }
        internal enum FireStage : byte { Idle, Requested, Accepted, Rejected, Projectile, EffectiveHit, Unknown }

        // Independent receipt ids prevent a late result on the same order (or
        // on a replacement occupant of the same seat) from completing new work.
        private static long sequence;
        private static long Next() => Interlocked.Increment(ref sequence);
        private long order;
        private object target;
        internal long ActionId { get; private set; }
        internal long MoveId { get; private set; }
        internal long FireId { get; private set; }

        internal long Begin(long orderId, object target)
        {
            if (ActionId != 0 && order == orderId && Gfl2Ref.Same(this.target, target)) return ActionId;
            Cancel();
            order = orderId;
            this.target = target;
            return ActionId = Next();
        }

        internal void Cancel()
        {
            ActionId = FireId = pendingCallback = 0;
            target = null;
            StopMove();
            fire = FireStage.Idle;
            refusals = 0;
            lastHit = lastProjectile = lastRefused = float.NegativeInfinity;
            lastParent = holdingSince = nextReview = lastRecovery = float.NegativeInfinity;
            missingReported = 0;
            // Keep flight keys across task changes solely as collision guards.
            // They hold no players and cannot credit an action with a different id.
        }

        internal MoveStage Movement { get; private set; }
        internal bool NeedsRepath => Movement is MoveStage.Rejected or MoveStage.Blocked;
        internal bool MakingProgress => Movement == MoveStage.Advancing;
        private Vector3 goal, anchor;
        private float stopSq, traveledAt, sampledAt;
        private MoveStage resume;
        internal bool FollowLeg { get; private set; }
        // Per-occupant counters. Meters are the extra requested displacement
        // before native projection and collision, never an estimate of travel.
        internal float FollowBoost = 1f, FollowBoostMeters;
        internal int FollowBoostTicks, FollowRepairRequests, FollowWaypointUses;
        internal int FollowPathIssues, FollowPathReuses, FollowSprintResumes;
        internal int FollowSprintDrops, FollowPhysicalDrops;
        internal int FollowSprintVetoes, FollowSprintReleases;
        // Most recent decision per stage. No positions, string formatting or
        // per-frame log traffic. Observer reads these only while following.
        internal string FollowRouteCause, FollowSprintCause, FollowDriveCause, FollowMotionCause;
        internal int FollowMotionCalls, FollowMotionSkipped, FollowMotionTurns, FollowMotionBounds, FollowMotionFailures;
        private float pathLostAt = -1f, repairAfter, viaUntil = -1f;
        private Vector3 via;

        internal void StopMove()
        {
            MoveId = 0;
            resume = Movement = MoveStage.Idle;
            FollowLeg = false;
            FollowRouteCause = FollowSprintCause = FollowDriveCause = FollowMotionCause = null;
            FollowBoost = 1f;
            ResetFollowRepair();
        }

        internal long RequestMove(Vector3 here, Vector3 goal, float now, float tolerance = .85f,
            bool followLeg = false)
        {
            if (ActionId == 0 || !float.IsFinite(now) || (MoveId != 0 && now < sampledAt) ||
                !float.IsFinite((goal - here).sqrMagnitude) ||
                !(tolerance > 0f) || !float.IsFinite(tolerance * tolerance)) return 0;

            // Reissuing a nearby destination is not progress. A repeated NavMesh
            // acceptance must not keep postponing a legitimate stuck signal.
            // In open follow the same commander moves the endpoint every 0.4s.
            // Only an actual displacement, new task or pause can restart this clock.
            bool sameLeg = MoveId != 0 && now - sampledAt <= 3f && FollowLeg == followLeg;
            bool renewal = sameLeg &&
                (Movement is MoveStage.Accepted or MoveStage.Advancing or MoveStage.Paused) &&
                (followLeg || (this.goal - goal).sqrMagnitude <= .25f * .25f);
            if (!sameLeg || !followLeg) ResetFollowRepair();
            FollowLeg = followLeg;
            resume = renewal ? Movement : MoveStage.Accepted;
            if (!renewal) { anchor = here; traveledAt = now; }
            sampledAt = now;
            this.goal = goal;
            stopSq = tolerance * tolerance;
            Movement = MoveStage.Requested;
            return MoveId = Next();
        }

        internal bool ResolveMove(long moveId, bool accepted, float now)
        {
            if (moveId == 0 || moveId != MoveId || Movement != MoveStage.Requested ||
                !float.IsFinite(now) || now < sampledAt) return false;
            sampledAt = now;
            Movement = accepted ? resume : MoveStage.Rejected;
            return true;
        }

        internal void ObserveMove(long moveId, Vector3 here, float now, bool paused = false)
        {
            if (moveId == 0 || moveId != MoveId || !float.IsFinite(now) || now < sampledAt ||
                Movement is MoveStage.Idle or MoveStage.Requested or MoveStage.Arrived or MoveStage.Rejected) return;
            var toGoal = (goal - here).sqrMagnitude;
            if (!float.IsFinite(toGoal)) return;
            bool resumeAfterPause = Movement == MoveStage.Paused || now - sampledAt > 3f;
            sampledAt = now;
            if (toGoal <= stopSq) { Movement = MoveStage.Arrived; return; }
            if (paused || resumeAfterPause)
            {
                anchor = here;
                traveledAt = now;
                ResetFollowRepair();
                Movement = paused ? MoveStage.Paused : MoveStage.Accepted;
                return;
            }
            // Actual displacement is required. Detours need not shrink the
            // straight-line distance; the pursuit leash still bounds the trip.
            if ((here - anchor).sqrMagnitude >= .22f * .22f)
            {
                anchor = here;
                traveledAt = now;
                Movement = MoveStage.Advancing;
            }
            else if (now - traveledAt >= 1.25f)
                Movement = MoveStage.Blocked;
        }

        internal void ResetFollowRepair()
        {
            pathLostAt = viaUntil = -1f;
            repairAfter = 0f;
        }

        // A complete route returned by GoToPoint does not prove that the mover
        // retained it. Ignore brief path swaps and intentional stops at an edge.
        internal bool FollowRepairDue(float now, bool path, Vector3 here)
        {
            if (!FollowLeg || !float.IsFinite(now) || now < sampledAt || now - sampledAt > .5f ||
                !(Movement is MoveStage.Accepted or MoveStage.Advancing or MoveStage.Blocked) ||
                !((goal - here).sqrMagnitude > 2.6f * 2.6f))
            {
                pathLostAt = viaUntil = -1f;
                return false;
            }
            if (path) pathLostAt = -1f;
            else if (pathLostAt < 0f || now < pathLostAt) pathLostAt = now;
            if (now < repairAfter || (Movement != MoveStage.Blocked &&
                (pathLostAt < 0f || now - pathLostAt < .4f || now - traveledAt < .6f))) return false;
            // Only the normal dispatch may issue a replacement. Never submit a
            // second move while the previous route's callback is on the stack.
            Movement = MoveStage.Blocked;
            pathLostAt = -1f;
            repairAfter = now + 1.25f;
            ++FollowRepairRequests;
            return true;
        }

        internal void OfferFollowWaypoint(Vector3 point, float now)
        {
            via = point;
            viaUntil = now + .20f;
        }

        internal bool TakeFollowWaypoint(float now, out Vector3 point)
        {
            point = via;
            bool valid = viaUntil >= 0f && FollowLeg && Movement == MoveStage.Blocked &&
                now >= sampledAt && now <= viaUntil;
            viaUntil = -1f;
            if (valid) ++FollowWaypointUses;
            return valid;
        }

        // Only an explicitly rejected trigger contributes to the refusal streak.
        // A slow or unobservable native bullet is not a miss.
        private const float ReceiptWindow = .35f;
        private const float FlightWindow = 3f;
        private const float RetryWindow = .75f;
        private FireStage fire;
        private float fireAt, lastProjectile, lastRefused, lastHit;
        private int refusals;
        // Shoot() can accept a finger press while the firearm is still cycling.
        // Keep this distinct from both a rejection and a hit. This watchdog has
        // no trigger authority. It can only recommend a release / recheck.
        internal enum TriggerReview501 : byte { Normal, Wait, Empty, Stuck, Refused }
        private float lastParent = float.NegativeInfinity, holdingSince = float.NegativeInfinity;
        private float nextReview = float.NegativeInfinity, lastRecovery = float.NegativeInfinity;
        private long missingReported;
        internal void ParentLaunched501(float now)
        {
            if (!float.IsFinite(now) || now < lastParent || (FireId != 0 && now < fireAt)) return;
            lastParent = now;
            holdingSince = nextReview = float.NegativeInfinity;
            refusals = 0;
        }
        internal bool RecentLaunch501(float now) =>
            now >= lastParent && now - lastParent <= ReceiptWindow && (FireId == 0 || lastParent >= fireAt);

        internal TriggerReview501 ReviewTrigger501(float now, bool held)
        {
            if (!held) holdingSince = float.NegativeInfinity;
            // A missing receipt scope must never suppress ordinary native fire.
            // Its caller still enforces the full current-frame safety checks.
            if (ActionId == 0) return TriggerReview501.Normal;
            if (!float.IsFinite(now) || now < nextReview) return TriggerReview501.Wait;
            if (fire == FireStage.Accepted && lastParent < fireAt)
            {
                // Avoid submitting another press before the first can produce a
                // projectile. A repeated press must not roll this deadline forward.
                return now - fireAt < .20f ? TriggerReview501.Wait : TriggerReview501.Empty;
            }
            if (RepeatedRefusal(now) && now - lastRecovery >= RetryWindow) return TriggerReview501.Refused;
            if (held && !RecentLaunch501(now))
            {
                if (float.IsNegativeInfinity(holdingSince)) holdingSince = now;
                if (now - holdingSince >= .25f) return TriggerReview501.Stuck;
            }
            return TriggerReview501.Normal;
        }

        internal bool MarkMissing501()
        {
            if (FireId == 0 || missingReported == FireId) return false;
            missingReported = FireId;
            return true;
        }

        // No new request, clock override, or aim change. A live mechanism may
        // finish its cycle. Poll it sparsely, and bound speculation when the
        // optional readiness query never returns true.
        internal bool WaitForCycle501(float now, bool bolt, int rpm)
        {
            float period = rpm > 0 ? System.Math.Min(3f, 60f / rpm) : 0f;
            float grace = System.Math.Max(bolt ? 1.4f : .35f, period + .10f);
            float start = lastParent;
            if (fire == FireStage.Accepted && lastParent < fireAt)
                start = System.Math.Max(start, fireAt - (bolt ? .75f : .10f));
            if (now < start || now - start >= grace) return false;
            nextReview = now + .04f;
            return true;
        }

        internal void ReviewedTrigger501(float now, bool released)
        {
            if (fire == FireStage.Accepted && lastParent < fireAt) fire = FireStage.Unknown;
            holdingSince = float.NegativeInfinity;
            lastRecovery = now;
            nextReview = released ? now + .04f : now;
        }
        internal bool RepeatedRefusal(float now) =>
            refusals >= 3 && now >= lastRefused && now - lastRefused <= RetryWindow;
        internal bool RecentEffectiveHit(float now) =>
            ActionId != 0 && now >= lastHit && now - lastHit <= .9f;
        internal bool BelongsTo(object person) =>
            person != null && ActionId != 0 && Gfl2Ref.Same(target, person);
        internal FireStage FireState(float now)
        {
            if ((fire is FireStage.Requested or FireStage.Accepted) && now - fireAt > ReceiptWindow)
                return FireStage.Unknown;
            if (fire == FireStage.Projectile && now - lastProjectile > FlightWindow)
                return FireStage.Unknown;
            return fire;
        }

        internal long RequestFire(object intended, float now)
        {
            if (ActionId == 0 || target == null || !Gfl2Ref.Same(target, intended) || !float.IsFinite(now) ||
                (FireId != 0 && now < fireAt))
                return 0;
            fire = FireStage.Requested;
            fireAt = now;
            return FireId = Next();
        }

        internal bool ResolveFire(long fireId, bool accepted, float now)
        {
            if (fireId == 0 || fireId != FireId || fire != FireStage.Requested ||
                !float.IsFinite(now) || now < fireAt) return false;
            if (now - fireAt > ReceiptWindow) { fire = FireStage.Unknown; return false; }
            if (!accepted)
            {
                fire = FireStage.Rejected;
                refusals = now >= lastRefused && now - lastRefused <= RetryWindow ? refusals + 1 : 1;
                lastRefused = now;
                return true;
            }
            refusals = 0;
            fire = FireStage.Accepted;
            // A projectile or even an impact can be synchronous inside Shoot().
            // It must wait until this very request has actually been accepted.
            if (pendingCallback == fireId)
                for (int i = 0; i < flights.Length; i++)
                {
                    ref var f = ref flights[i];
                    if (f.Request == fireId && f.Launched && !f.Ambiguous) Confirm(ref f);
                }
            return true;
        }

        private struct Flight
        {
            internal string Ammo;
            internal long Action, Request;
            internal int Number, Fragment;
            internal float Started, HitAt;
            internal bool Launched, Accepted, Hit, Ambiguous;
        }
        // A bounded recent-key table, including disabled or unassigned launches.
        // Saturation discards uncertain evidence instead of evicting a live key.
        private readonly Flight[] flights = new Flight[96];
        private long pendingCallback;
        private int Find(string ammo, int number, int fragment, float now, out int free)
        {
            free = -1;
            for (int i = 0; i < flights.Length; i++)
            {
                ref var f = ref flights[i];
                if (f.Ammo == null || now - f.Started > FlightWindow)
                {
                    if (free < 0) free = i;
                    continue;
                }
                if (f.Number == number && f.Fragment == fragment && f.Ammo == ammo) return i;
            }
            return -1;
        }

        private void Confirm(ref Flight f)
        {
            f.Accepted = true;
            lastProjectile = f.Started;
            ParentLaunched501(f.Started);
            if (fire != FireStage.EffectiveHit) fire = FireStage.Projectile;
            if (f.Hit) RecordHit(in f);
        }

        private void RecordHit(in Flight f)
        {
            if (f.HitAt > lastHit) lastHit = f.HitAt;
            if (f.Request == FireId) fire = FireStage.EffectiveHit;
        }

        // Only the owning member's real, parent projectiles reach this method.
        // Continuous native fire can extend a confirmed burst, never start one.
        internal void Projectile(object intended, string ammo, int number, int fragment, float now, bool burst = false)
        {
            if (string.IsNullOrEmpty(ammo) || fragment < 0 || number < 0 || !float.IsFinite(now) ||
                (FireId != 0 && now < fireAt)) return;
            bool continuing = burst && (fire is FireStage.Projectile or FireStage.EffectiveHit) &&
                now >= lastProjectile && now - lastProjectile <= ReceiptWindow;
            bool eligible = FireId != 0 && target != null && Gfl2Ref.Same(target, intended) &&
                (fire is FireStage.Requested or FireStage.Accepted or FireStage.Projectile or FireStage.EffectiveHit) &&
                (now - fireAt <= ReceiptWindow || continuing);
            int at = Find(ammo, number, fragment, now, out int free);
            if (at >= 0)
            {
                ref var existing = ref flights[at];
                // A synchronous ApplyShot can precede BallisticsCalculator.Shoot's
                // postfix. Only pair it at the same timestamp and in the same task.
                if (existing.Launched || !eligible || existing.Action != ActionId ||
                    existing.Request != FireId || existing.Started != now)
                {
                    existing.Ambiguous = true;
                    return;
                }
            }
            else
            {
                if (free < 0) return;
                at = free;
                flights[at] = new Flight { Ammo = ammo, Number = number, Fragment = fragment, Started = now,
                    Action = ActionId, Request = eligible ? FireId : 0 };
            }
            ref var f = ref flights[at];
            f.Launched = true;
            if (!eligible || f.Ambiguous) return;
            if (fire == FireStage.Requested) pendingCallback = FireId;
            else Confirm(ref f);
        }

        // Call only for positive body damage from an original, completed hit.
        internal void Impact(object victim, string ammo, int number, int fragment, float now)
        {
            if (FireId == 0 || target == null || !Gfl2Ref.Same(target, victim) || string.IsNullOrEmpty(ammo) ||
                fragment < 0 || number < 0 || !float.IsFinite(now) || now < fireAt) return;
            int at = Find(ammo, number, fragment, now, out int free);
            if (at < 0)
            {
                if (free >= 0 && now - fireAt <= ReceiptWindow &&
                    (fire is FireStage.Requested or FireStage.Accepted or FireStage.Projectile or FireStage.EffectiveHit))
                    flights[free] = new Flight { Ammo = ammo, Number = number, Fragment = fragment,
                        Started = now, HitAt = now, Action = ActionId, Request = FireId, Hit = true };
                return;
            }
            ref var f = ref flights[at];
            if (f.Action != ActionId || f.Request == 0 || f.Ambiguous || f.Hit || now < f.Started) return;
            f.HitAt = now;
            f.Hit = true;
            if (f.Accepted) RecordHit(in f);
        }
    }
}
