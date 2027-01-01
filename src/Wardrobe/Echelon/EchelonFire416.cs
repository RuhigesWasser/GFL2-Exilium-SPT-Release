using System.Threading;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // One instance per member. Only the raid thread writes it. The caller chooses
    // an order and target. Receipts can advise a new plan, never issue an action.
    internal sealed class EchelonFeedback416
    {
        internal enum MoveStage : byte { Idle, Requested, Accepted, Advancing, Paused, Rejected, Blocked, Arrived }
        internal enum FireStage : byte { Idle, Requested, Accepted, Rejected, Projectile, EffectiveHit, Unknown }

        // Independent receipt ids prevent a late result on the same order (or
        // on a replacement occupant of the same seat) from completing new work.
        private static bool Finite(float value) => !float.IsInfinity(value) && !float.IsNaN(value);
        private static long sequence;
        private static long Next() => Interlocked.Increment(ref sequence);
        private long order;
        private object target;
        internal long ActionId { get; private set; }
        internal long MoveId { get; private set; }
        internal long FireId { get; private set; }

        internal long Begin(long orderId, object target)
        {
            if (ActionId != 0 && order == orderId && ReferenceEquals(this.target, target)) return ActionId;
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
        private float pathLostAt = -1f, repairAfter, viaUntil = -1f;
        private Vector3 via;

        internal void StopMove()
        {
            MoveId = 0;
            resume = Movement = MoveStage.Idle;
            FollowLeg = false;
            ResetFollowRepair();
        }

        internal long RequestMove(Vector3 here, Vector3 goal, float now, float tolerance = .85f,
            bool followLeg = false)
        {
            if (ActionId == 0 || !Finite(now) || (MoveId != 0 && now < sampledAt) ||
                !Finite((goal - here).sqrMagnitude) ||
                !(tolerance > 0f) || !Finite(tolerance * tolerance)) return 0;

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
                !Finite(now) || now < sampledAt) return false;
            sampledAt = now;
            Movement = accepted ? resume : MoveStage.Rejected;
            return true;
        }

        internal void ObserveMove(long moveId, Vector3 here, float now, bool paused = false)
        {
            if (moveId == 0 || moveId != MoveId || !Finite(now) || now < sampledAt ||
                Movement is MoveStage.Idle or MoveStage.Requested or MoveStage.Arrived or MoveStage.Rejected) return;
            var toGoal = (goal - here).sqrMagnitude;
            if (!Finite(toGoal)) return;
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
            if (!FollowLeg || !Finite(now) || now < sampledAt || now - sampledAt > .5f ||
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
            bool valid = viaUntil >= 0f && FollowLeg && NeedsRepath &&
                now >= sampledAt && now <= viaUntil;
            viaUntil = -1f;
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
        internal enum TriggerReview416 : byte { Normal, Wait, Empty, Stuck, Refused }
        private float lastParent = float.NegativeInfinity, holdingSince = float.NegativeInfinity;
        private float nextReview = float.NegativeInfinity, lastRecovery = float.NegativeInfinity;
        private long missingReported;
        internal void ParentLaunched416(float now)
        {
            if (!Finite(now) || now < lastParent || (FireId != 0 && now < fireAt)) return;
            lastParent = now;
            holdingSince = nextReview = float.NegativeInfinity;
            refusals = 0;
        }
        internal bool RecentLaunch416(float now) =>
            now >= lastParent && now - lastParent <= ReceiptWindow && (FireId == 0 || lastParent >= fireAt);

        internal TriggerReview416 ReviewTrigger416(float now, bool held)
        {
            if (!held) holdingSince = float.NegativeInfinity;
            // A missing receipt scope must never suppress ordinary native fire.
            // Its caller still enforces the full current-frame safety checks.
            if (ActionId == 0) return TriggerReview416.Normal;
            if (!Finite(now) || now < nextReview) return TriggerReview416.Wait;
            if (fire == FireStage.Accepted && lastParent < fireAt)
            {
                // Avoid submitting another press before the first can produce a
                // projectile. A repeated press must not roll this deadline forward.
                return now - fireAt < .20f ? TriggerReview416.Wait : TriggerReview416.Empty;
            }
            if (RepeatedRefusal(now) && now - lastRecovery >= RetryWindow) return TriggerReview416.Refused;
            if (held && !RecentLaunch416(now))
            {
                if (float.IsNegativeInfinity(holdingSince)) holdingSince = now;
                if (now - holdingSince >= .25f) return TriggerReview416.Stuck;
            }
            return TriggerReview416.Normal;
        }

        internal bool MarkMissing416()
        {
            if (FireId == 0 || missingReported == FireId) return false;
            missingReported = FireId;
            return true;
        }

        // No new request, clock override, or aim change. A live mechanism may
        // finish its cycle. Poll it sparsely, and bound speculation when the
        // optional readiness query never returns true.
        internal bool WaitForCycle416(float now, bool bolt, int rpm)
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

        internal void ReviewedTrigger416(float now, bool released)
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
            person != null && ActionId != 0 && ReferenceEquals(target, person);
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
            if (ActionId == 0 || target == null || !ReferenceEquals(target, intended) || !Finite(now) ||
                (FireId != 0 && now < fireAt))
                return 0;
            fire = FireStage.Requested;
            fireAt = now;
            return FireId = Next();
        }

        internal bool ResolveFire(long fireId, bool accepted, float now)
        {
            if (fireId == 0 || fireId != FireId || fire != FireStage.Requested ||
                !Finite(now) || now < fireAt) return false;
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
            internal int Fragment;
            internal float Started, HitAt;
            internal bool Launched, Accepted, Hit, Ambiguous;
        }
        // A bounded recent-key table, including disabled or unassigned launches.
        // Saturation discards uncertain evidence instead of evicting a live key.
        private readonly Flight[] flights = new Flight[96];
        private long pendingCallback;
        private int Find(string ammo, int fragment, float now, out int free)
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
                if (f.Fragment == fragment && f.Ammo == ammo) return i;
            }
            return -1;
        }

        private void Confirm(ref Flight f)
        {
            f.Accepted = true;
            lastProjectile = f.Started;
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
        internal void Projectile(object intended, string ammo, int fragment, float now, bool burst = false)
        {
            if (!Finite(now) || (FireId != 0 && now < fireAt)) return;
            // A native burst or a SAIN goal change still proves that this gun
            // cycled. Only the matching request below may receive hit credit.
            ParentLaunched416(now);
            if (string.IsNullOrEmpty(ammo) || fragment < 0) return;
            bool continuing = burst && (fire is FireStage.Projectile or FireStage.EffectiveHit) &&
                now >= lastProjectile && now - lastProjectile <= ReceiptWindow;
            bool eligible = FireId != 0 && target != null && ReferenceEquals(target, intended) &&
                (fire is FireStage.Requested or FireStage.Accepted or FireStage.Projectile or FireStage.EffectiveHit) &&
                (now - fireAt <= ReceiptWindow || continuing);
            int at = Find(ammo, fragment, now, out int free);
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
                flights[at] = new Flight { Ammo = ammo, Fragment = fragment, Started = now,
                    Action = ActionId, Request = eligible ? FireId : 0 };
            }
            ref var f = ref flights[at];
            f.Launched = true;
            if (!eligible || f.Ambiguous) return;
            if (fire == FireStage.Requested) pendingCallback = FireId;
            else Confirm(ref f);
        }

        // Call only for positive body damage from an original, completed hit.
        internal void Impact(object victim, string ammo, int fragment, float now)
        {
            if (FireId == 0 || target == null || !ReferenceEquals(target, victim) || string.IsNullOrEmpty(ammo) ||
                fragment < 0 || !Finite(now) || now < fireAt) return;
            int at = Find(ammo, fragment, now, out int free);
            if (at < 0)
            {
                if (free >= 0 && now - fireAt <= ReceiptWindow &&
                    (fire is FireStage.Requested or FireStage.Accepted or FireStage.Projectile or FireStage.EffectiveHit))
                    flights[free] = new Flight { Ammo = ammo, Fragment = fragment,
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

    public static partial class EchelonRuntime
    {
        private static void Shot416(Shot __0, bool __runOriginal)
        {
            if (!__runOriginal || !shotObserver416 || activeList.Count == 0 || LootSettledForCurrentRaid ||
                hearingThread416 != System.Environment.CurrentManagedThreadId) return;
            try
            {
                if (__0 == null || __0.Parent != null || !(__0.Ammo is Ammo round) ||
                    !TryGetMember(__0.PlayerProfileID, out var m) || !ReferenceEquals(m.Player, __0.Player?.iPlayer) ||
                    !ReferenceEquals(m.Player.HandsController?.Item, __0.Weapon) || m.IsDowned || !m.IsAlive) return;
                float now = Time.time;
                m.LastCombatEngageTime = now;
                if (m.Intent.LastSight != null && ReferenceEquals(m.BotOwner?.Memory?.GoalEnemy, m.Intent.LastSight))
                    m.Intent.OpeningSpent = true;
                m.Feedback.Projectile(m.BotOwner?.Memory?.GoalEnemy?.Person, round.Id, __0.FragmentIndex,
                    now, m.BotOwner?.ShootData?.Shooting == true);
            }
            catch { }
        }

        // 40743 passes DamageInfo by value. DidBodyDamage is populated in the
        // nested ApplyDamageInfo call, never in ApplyShot's original argument.
        // Capture a per-call health snapshot and require an actual body loss.
        private static void BeforeImpact416(Player __instance, DamageInfo __0, out float __state)
        {
            __state = -1f;
            if (!shotObserver416 || activeList.Count == 0 || LootSettledForCurrentRaid ||
                hearingThread416 != System.Environment.CurrentManagedThreadId) return;
            try
            {
                var shooter = __0.Player?.iPlayer;
                if (shooter == null || !TryGetMember(shooter.ProfileId, out var m) ||
                    !ReferenceEquals(shooter, m.Player) || !m.Feedback.BelongsTo(__instance)) return;
                __state = __instance.HealthController.GetBodyPartHealth(EBodyPart.Common, false).Current;
            }
            catch { }
        }

        private static void Impact416(Player __instance, DamageInfo __0, ShotId __4, PlayerHitInfo __result,
            float __state, bool __runOriginal)
        {
            if (!__runOriginal || !(__state > 0f) || __result == null || !shotObserver416 ||
                activeList.Count == 0 || LootSettledForCurrentRaid ||
                hearingThread416 != System.Environment.CurrentManagedThreadId) return;
            try
            {
                var shooter = __0.Player?.iPlayer;
                if (shooter == null || !TryGetMember(shooter.ProfileId, out var m) ||
                    !ReferenceEquals(shooter, m.Player) || !m.Feedback.BelongsTo(__instance) ||
                    !(__instance.HealthController.GetBodyPartHealth(EBodyPart.Common, false).Current < __state)) return;
                m.Feedback.Impact(__instance, __4._ammoId, __4._fragmentIndex, Time.time);
            }
            catch { }
        }

        private static bool IsOperationIdle416(Player.FirearmController gun) =>
            gun != null && (gun.IsInLauncherMode()
                ? gun.CurrentOperation is Player.FirearmController.LauncherIdling
                : gun.CurrentOperation is Player.FirearmController.Idling);

        private static bool AllyOnLine416(EchelonMemberState m, Vector3 root, Vector3 point)
        {
            var delta = point - root;
            float length = delta.sqrMagnitude;
            if (!(length > .0001f && length < float.MaxValue)) return true;
            bool Blocked(Player p)
            {
                if (p == null || ReferenceEquals(p, m.Player)) return false;
                var bones = p.PlayerBones;
                Vector3 center = bones?.Ribcage?.Original != null ? bones.Ribcage.position : p.Position + Vector3.up;
                float t = Vector3.Dot(center - root, delta) / length;
                return t >= 0f && t <= 1.03f && (center - (root + t * delta)).sqrMagnitude < .42f * .42f;
            }
            if (Blocked(m.Commander)) return true;
            foreach (var ally in activeList)
                if (ally != m && ally.IsAlive && Blocked(ally.Player)) return true;
            return false;
        }

        private static bool ClearMuzzle416(EchelonMemberState m, Vector3 aim, Vector3 point,
            EnemyInfo target, out string reason)
        {
            reason = "not-equipped";
            var bot = m.BotOwner;
            var rootTransform = m.Player?.PlayerBones?.WeaponRoot;
            if (rootTransform == null || !(m.Player.HandsController is Player.FirearmController gun) ||
                gun.CurrentFireport?.Original == null || bot.ShootData == null) return false;
            var root = rootTransform.position;
            var muzzle = gun.CurrentFireport.position;
            var barrel = gun.WeaponDirection;
            reason = "off-axis";
            if (!ValidPoint416(muzzle) || !ValidPoint416(root) || !ValidPoint416(point) || !ValidPoint416(aim) ||
                !ValidPoint416(barrel) || !ValidPoint416(bot.LookDirection) || !ValidPoint416(aim - root) ||
                target != null && (!((aim - target.CurrPosition).sqrMagnitude <= 3.25f * 3.25f) ||
                    !((point - target.CurrPosition).sqrMagnitude <= 3.25f * 3.25f))) return false;
            bool near = (aim - muzzle).sqrMagnitude < 2.25f;
            var intended = aim - (near ? root : muzzle);
            float limit = (aim - root).sqrMagnitude <= 100f ? 30f : 18f;
            if (!(Vector3.Angle(bot.LookDirection, aim - root) < limit) ||
                !(Vector3.Angle(point - (near ? root : muzzle), intended) < limit) ||
                !near && (!(Vector3.Angle(barrel, intended) < limit) ||
                !(Vector3.Angle(SainDirection416(bot, muzzle, barrel), intended) < limit))) return false;
            reason = "obstructed";
            if (!EchelonTacticalSight.Clear(root, muzzle) || !EchelonTacticalSight.Clear(muzzle, point)) return false;
            reason = "friendly-fire";
            return !bot.ShootData.CheckFriendlyFire(root, point) && !bot.ShootData.CheckFriendlyFire(muzzle, point) &&
                !AllyOnLine416(m, root, point) && !AllyOnLine416(m, muzzle, point);
        }

        private static bool ClearEndTarget416(EchelonMemberState m, BotOwner bot, Vector3 muzzle, Vector3 point,
            Vector3 endPoint, bool activeBurst, out string reason)
        {
            reason = "friendly-fire";
            if (endPoint.sqrMagnitude <= .0001f) return true;
            if (!ValidPoint416(endPoint))
            {
                reason = "obstructed";
                return activeBurst;
            }
            var toPoint = point - muzzle;
            var toEnd = endPoint - muzzle;
            float pointSq = toPoint.sqrMagnitude;
            float endSq = toEnd.sqrMagnitude;
            if (!(pointSq > .0001f && endSq > .0001f)) return true;
            float endLen = (float)System.Math.Sqrt(endSq);
            float clampedLen = endSq > pointSq ? (float)System.Math.Sqrt(pointSq) : endLen;
            Vector3 clamped = endSq > pointSq
                ? muzzle + toEnd * (clampedLen / endLen)
                : endPoint;
            if (bot.ShootData.CheckFriendlyFire(muzzle, clamped) || AllyOnLine416(m, muzzle, clamped))
                return false;
            if (activeBurst) return true;
            reason = "obstructed";
            if (!(Vector3.Angle(toEnd, toPoint) < 30f)) return false;
            // Only reject scatter pointing into cover right in front of the muzzle;
            // far scatter grazing cover beside an open target must not cancel a clear lane.
            float nearLimit = clampedLen * .45f;
            if (nearLimit > 3.5f) nearLimit = 3.5f;
            if (nearLimit > .15f)
            {
                Vector3 nearProbe = muzzle + toEnd * (nearLimit / endLen);
                if (!EchelonTacticalSight.Clear(muzzle, nearProbe)) return false;
            }
            return true;
        }

        internal static float CombatTurnSpeed416(EchelonMemberState m) =>
            (RoleTier?.Invoke(m) ?? 3) >= 5 ? 500f : 400f;

        internal static bool KeepCombatAim416(EchelonMemberState m, BotAimingData solver)
        {
            if (m == null || solver == null || InternalGoalWrite416) return false;
            if (!m.IsAlive || m.IsDowned || m.HoldFire || m.IsBagOpenByCommander ||
                (m.HasUrgentRescueTask && m.IsPrimaryRescuer) || ShouldSuppressBotFire(m)) return false;
            var bot = m.BotOwner;
            if (bot == null || bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                bot.WeaponManager?._currentWeaponInfo?.Reload?.Reloading != false ||
                IsMemberBusyWithGrenade(m)) return false;
            var intent = m.Intent;
            if (intent.AimFrame < 0 || unchecked((uint)(Time.frameCount - intent.AimFrame)) > 1u) return false;
            if (!ReferenceEquals(solver, intent.LastSolver) || solver._nextShootRecalc ||
                solver.Status == AimStatus.NoTarget) return false;
            var target = intent.Target;
            return target != null && ReferenceEquals(bot.Memory?.GoalEnemy, target) &&
                (EscortFixActive416 ? EscortFixContact416(m, target) : PersonalContact416(m, target));
        }

        // Applies to native and optional-layer triggers too. Suppression is the
        // only command allowed to aim at an empty, deliberately designated point.
        internal static bool ShouldSuppressTrigger416(EchelonMemberState m)
        {
            try
            {
                if (ShouldSuppressBotFire(m)) return true;
                if (m.Intent.TriggerValidated) return false;
                var bot = m.BotOwner;
                if (bot?.WeaponManager?._currentWeaponInfo?.Reload?.Reloading != false ||
                    bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                    IsMemberBusyWithGrenade(m)) return true;
                if (m.CombatOrder == EchelonCombatOrderType.SuppressPoint && Time.time < m.CombatOrderUntil)
                    return true; // Only our checked burst window can pull this trigger.
                var e = bot?.Memory?.GoalEnemy;
                if (!PersonalContact416(m, e) || !e.CanShoot ||
                    m.CombatOrder == EchelonCombatOrderType.FocusFire && Time.time < m.CombatOrderUntil &&
                        !ReferenceEquals(m.FocusTargetPlayer, e.Person)
                        && e.Distance > 10f) return true;
                var aiming = bot.AimingManager?.CurrentAiming;
                if (aiming == null || !aiming.IsReady) return true;
                return !ClearMuzzle416(m, aiming.RealTargetPoint, aiming.RealTargetPoint, e, out _);
            }
            catch { return true; }
        }

        [System.ThreadStatic] private static BotAimingData openingSolver416;
        [System.ThreadStatic] private static EchelonMemberState openingMember416;

        // Only the synchronous first sight calculation for the current escort gets
        // the Demo opening bonus. Preserve SAIN's calculated time and native cadence.
        internal static float OpeningAimDuration416(BotAimingData solver, float duration)
        {
            var m = openingMember416;
            if (m == null || solver == null || !ReferenceEquals(solver, openingSolver416) ||
                !(duration > .12f && duration <= 5f) || m.Intent.OpeningSpent ||
                !ReferenceEquals(m.Intent.LastSight, m.BotOwner?.Memory?.GoalEnemy)) return duration;
            bool high = (RoleTier?.Invoke(m) ?? 3) >= 5;
            return System.Math.Min(duration, System.Math.Max(high ? .12f : .18f, duration * (high ? .60f : .75f)));
        }

        private static EchelonEngageState FireChecked416(EchelonMemberState m, BotOwner bot, Vector3 aimPos,
            EnemyInfo target, bool allowPointFire, bool burstOn, bool forcePointFire = false)
        {
            var state = m.Intent;
            var shoot = bot.ShootData;
            float now = Time.time;
            EchelonEngageState Pause(string reason)
            {
                shoot?.EndShoot();
                return WaitingForFire(m, target, reason);
            }
            bool escortFix = EscortFixActive416;
            bool suppress = target == null && (escortFix ||
                m.CombatOrder == EchelonCombatOrderType.SuppressPoint && now < m.CombatOrderUntil);
            bool contactOk = suppress || (escortFix ? EscortFixContact416(m, target) : PersonalContact416(m, target));
            if (ShouldSuppressBotFire(m) || !contactOk ||
                !ValidPoint416(aimPos) || bot.Medecine?.Using == true || IsMemberBusyWithGrenade(m) ||
                bot.DoorOpener?.Interacting == true) return Pause("unavailable");
            if (state.AimFrame == Time.frameCount) return EchelonEngageState.Aiming;
            state.AimFrame = Time.frameCount;
            var wm = bot.WeaponManager;
            if (wm?.Malfunctions != null) wm.Malfunctions._ignoreMalfunction = true;
            var slot = wm?._currentWeaponInfo;
            if (slot?.Reload?.Reloading == true)
            {
                bot.Steering?.LookToPoint(aimPos, CombatTurnSpeed416(m));
                return Pause("reload");
            }
            var aiming = bot.AimingManager?.CurrentAiming;
            if (slot?.Reload == null || aiming == null || shoot == null ||
                !(m.Player.HandsController is Player.FirearmController gun) || !(gun.Item is Weapon weapon))
                return Pause("not-equipped");
            if (!wm.HaveBullets)
            {
                bot.Steering?.LookToPoint(aimPos, CombatTurnSpeed416(m));
                ReloadEmptyWeapon(m, bot);
                return Pause("reload");
            }

            bool changed = !suppress && !m.Feedback.BelongsTo(target.Person);
            if (changed || m.Feedback.ActionId == 0)
                m.Feedback.Begin(++state.Order, target?.Person);
            if (!suppress && (changed || m.CqbSightEnemyId != target.Person.ProfileId || m.CqbSightStartTime < 0f))
            {
                m.CqbSightEnemyId = target.Person.ProfileId;
                m.CqbSightStartTime = now;
                state.HadAim = false;
            }
            // EFT 40743 resets aim when its goal changes. Carry only time already
            // earned on the immediately preceding frame, on the same live target.
            if (!suppress && !ReferenceEquals(bot.Memory?.GoalEnemy, target)) return Pause("target-changed");
            state.Target = suppress ? null : target;
            var native = aiming as BotAimingData;
            bool lost = native != null && native.Status == AimStatus.NoTarget;
            bool sameSight = !suppress && ReferenceEquals(target, state.LastSight);
            if (!sameSight || now - state.LastAimAt > 2.5f) state.OpeningSpent = false;
            bool recalc = native != null && native._nextShootRecalc;
            bool laneVerified = !suppress && (target.CanShoot ||
                (state.VerifiedAimFrame == Time.frameCount && ReferenceEquals(state.VerifiedAimTarget, target) && state.VerifiedAimOk));
            bool resume = lost && sameSight && !changed && !recalc && state.HadAim &&
                ReferenceEquals(native, state.LastSolver) && !shoot.Shooting && laneVerified &&
                state.ProgressFrame == Time.frameCount - 1 && now >= state.LastAimAt &&
                now - state.LastAimAt <= .12f && (state.Aim - aimPos).sqrMagnitude <= .1225f;
            state.ProgressFrame = -1;
            state.LastSight = target;
            state.LastSolver = native;
            state.LastAimAt = now;
            bool activeBurst = shoot.Shooting && burstOn && (suppress || ReferenceEquals(bot.Memory?.GoalEnemy, target));
            bool deferredRecalc = activeBurst && native != null && native.Status != AimStatus.NoTarget && native._nextShootRecalc;
            var priorSolver = openingSolver416;
            var priorMember = openingMember416;
            bool opening = !suppress && !state.OpeningSpent && !recalc && !shoot.Shooting && native != null;
            openingMember416 = opening ? m : null;
            openingSolver416 = opening ? native : null;
            if (deferredRecalc) native._nextShootRecalc = false;
            try
            {
                aiming.SetTarget(aimPos);
                if (native != null && (lost || recalc && !deferredRecalc) && native.Status != AimStatus.NoTarget &&
                    (native.RealTargetPoint - aimPos).sqrMagnitude <= .0025f &&
                    (suppress || ReferenceEquals(bot.Memory?.GoalEnemy, target)))
                {
                    if (resume)
                    {
                        float earned = System.Math.Min(state.AimProgress, now - m.CqbSightStartTime);
                        if (native._endAimTime > 0f && native._endAimTime < float.MaxValue && earned > native._endAimTime)
                            earned = native._endAimTime;
                        if (earned > native._curBetterAimTime && earned < float.MaxValue)
                            native._curBetterAimTime = earned;
                    }
                    // First SetTarget after LoseTarget only initializes RealTargetPoint.
                    native.UpdateEndTargetPoint();
                }
                state.Aim = aimPos;
                state.HadAim = true;
                bot.AimingManager.NodeUpdate();
            }
            finally
            {
                if (deferredRecalc) native._nextShootRecalc = true;
                openingMember416 = priorMember;
                openingSolver416 = priorSolver;
            }
            if (!suppress && !ReferenceEquals(bot.Memory?.GoalEnemy, target)) return Pause("target-changed");
            bool ready = aiming.IsReady;
            Vector3 facingPoint = ready && ValidPoint416(aiming.RealTargetPoint) &&
                (aiming.RealTargetPoint - aimPos).sqrMagnitude <= 1f ? aiming.RealTargetPoint : aimPos;
            bot.Steering?.LookToPoint(facingPoint, CombatTurnSpeed416(m));
            if (!suppress && !shoot.Shooting && native != null && !native._nextShootRecalc &&
                laneVerified && native._curBetterAimTime > 0f && native._curBetterAimTime < float.MaxValue)
            {
                float progress = native._curBetterAimTime;
                if (native._endAimTime > 0f && native._endAimTime < float.MaxValue && progress > native._endAimTime)
                    progress = native._endAimTime;
                state.AimProgress = progress;
                state.ProgressFrame = Time.frameCount;
            }
            bool near = target != null && target.Distance <= 5f;
            float delay = near ? ((RoleTier?.Invoke(m) ?? 3) >= 5 ? .12f : .20f) : .35f;
            bool extPointFire = escortFix && forcePointFire;
            bool pointFire = !ready && (extPointFire ||
                allowPointFire && target != null && target.Distance <= 10f && now - m.CqbSightStartTime >= delay);
            if (!burstOn || !activeBurst && (!ready && !pointFire || near && !extPointFire && now - m.CqbSightStartTime < delay))
                return Pause("aiming");
            Vector3 point = ready ? aiming.RealTargetPoint : aimPos;
            if (!ClearMuzzle416(m, aimPos, point, target, out var reason))
            {
                m.FriendlyBlocked = reason == "friendly-fire" || reason == "obstructed";
                return Pause(reason);
            }
            if ((ready || activeBurst) && native != null && gun.CurrentFireport?.Original != null)
            {
                var muzzle = gun.CurrentFireport.position;
                if (!ClearEndTarget416(m, bot, muzzle, point, aiming.EndTargetPoint, activeBurst, out var endReason))
                {
                    if (activeBurst)
                    {
                        if (endReason == "friendly-fire") m.FriendlyBlocked = true;
                        return Pause(endReason);
                    }
                    native.RecalcOffset(false);
                    native.UpdateEndTargetPoint();
                    if (!ClearEndTarget416(m, bot, muzzle, point, aiming.EndTargetPoint, false, out endReason))
                    {
                        if (endReason == "friendly-fire") m.FriendlyBlocked = true;
                        return Pause(endReason);
                    }
                }
            }
            m.FriendlyBlocked = false;
            if (gun.IsOverlap)
            {
                m.FriendlyBlocked = true;
                return Pause("obstructed");
            }
            // FirearmController.Malfunction (_malfunction) is EFT's fire-audio loop break flag
            // and is also set on the last round of an empty magazine (not cleared by reload).
            // Check Weapon.MalfState.State like BotMalfunctionData.HaveMalfunction instead.
            if (!gun.IsInLauncherMode() && weapon.MalfState != null &&
                weapon.MalfState.State != Weapon.EMalfunctionState.None)
            {
                shoot.EndShoot();
                if (IsOperationIdle416(gun))
                {
                    if (!weapon.MalfState.IsKnownMalfType(m.Player.ProfileId))
                    {
                        gun.SetAim(false);
                        gun.ExamineWeapon();
                    }
                    else
                    {
                        gun.CheckChamber();
                    }
                }
                return Pause("malfunction");
            }
            if (!gun.IsInLauncherMode() && weapon.ChamberAmmoCount == 0 && weapon.GetCurrentMagazineCount() == 0)
            {
                ReloadEmptyWeapon(m, bot);
                return Pause("reload");
            }
            if (!shoot.Shooting)
            {
                if (!wm.IsWeaponReady || !shoot.CanShootByState) return EchelonEngageState.Aiming;
                if (!IsOperationIdle416(gun)) return EchelonEngageState.Aiming;
            }
            if (!suppress && shotObserver416)
            {
                var review = m.Feedback.ReviewTrigger416(now, shoot.Shooting);
                if (review == EchelonFeedback416.TriggerReview416.Wait) return EchelonEngageState.Aiming;
                if (review != EchelonFeedback416.TriggerReview416.Normal)
                {
                    int rpm = (wm._currentWeaponInfo != null && wm._currentWeaponInfo.IsNowAutomatic)
                        ? weapon.FireRate : weapon.SingleFireRate;
                    if (m.Feedback.WaitForCycle416(now, weapon.BoltAction, rpm)) return EchelonEngageState.Aiming;
                    m.Feedback.ReviewedTrigger416(now, true);
                    return Pause("cycle-recheck");
                }
            }
            if (shoot.Shooting) return EchelonEngageState.Shooting;
            // Shoot() returns false during EFT's normal post-burst cooldown.
            // Preserve the last accepted request while its projectile is in flight.
            if (!(now > shoot.nextFingerDownCan)) return EchelonEngageState.Aiming;
            long request = suppress ? 0 : m.Feedback.RequestFire(target.Person, now);
            bool accepted;
            state.TriggerValidated = true;
            try { accepted = shoot.Shoot(); }
            finally { state.TriggerValidated = false; }
            if (request != 0) m.Feedback.ResolveFire(request, accepted, now);
            if (!accepted && !shoot.Shooting) return WaitingForFire(m, target, "trigger-declined");
            if (!shotObserver416) m.LastCombatEngageTime = now;
            return EchelonEngageState.Shooting;
        }
    }

}
