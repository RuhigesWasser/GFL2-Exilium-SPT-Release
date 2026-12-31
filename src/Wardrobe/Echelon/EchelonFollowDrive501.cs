using System;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // Only the raid thread publishes these four one-frame permits. The
        // movement callback ignores unrelated actors without reading their AI.
        private struct FollowPermit501
        {
            internal EchelonMemberState Member;
            internal IntPtr State, Context, Player, Path;
            internal int Frame;
            internal int AppliedFrame;
            internal bool AppliedAtContext;
            internal bool Closing;
            internal float At, Order, Gain, PathSetAt;
            internal Vector3 Heading;
        }

        [ThreadStatic] private static FollowPermit501[] followPermits501;

        internal static void ReleaseFollowDrive501(EchelonMemberState m)
        {
            if (m == null) return;
            var permits = followPermits501;
            if (permits != null)
                for (int i = 0; i < permits.Length; ++i)
                    if (ReferenceEquals(permits[i].Member, m)) permits[i] = default;
            m.Feedback.FollowBoost = 1f;
            m.Feedback.FollowDriveCause = "released";
            m.Feedback.ResetFollowRepair();
        }

        private static bool FreeTravel501(EchelonMemberState m, float now, int frame, bool repair = false)
        {
            // Leash recall is ordinary long-distance Follow and is allowed.
            // A manual Follow regroup can repair a broken path, but never adds stride.
            if (!m.Feedback.FollowLeg || !m.IsAlive || !m.PursuingCommander ||
                m.Cycle.Layer is not (EscortLayer501.Urgent or EscortLayer501.Formation) ||
                m.Cycle.OwnsCurrentOrPriorAttention(frame) || m.CommanderResponseFrame == frame ||
                m.AimPostureFrame == frame || m.EmergencyRegroupHeldFrame == frame ||
                m.HoldFire || m.ReturnFire || (!repair && m.UrgentRegroupUntil > now) || m.WaitingForFollowSlot ||
                m.AssaultPerimeterRecallActive || !IsFreeFollow(m, now) ||
                m.GrenadeBusyUntil > now || m.GrenadeAnimUntil > now || now - m.LastCombatEngageTime < .75f ||
                now - m.LastHostileHitAt < 1f || m.NextDoorCheck > now + .3f) return false;
            var bot = m.BotOwner;
            var player = m.Player;
            if (bot == null || player == null || m.Commander == null ||
                bot.DoorOpener?.Interacting == true || bot.Medecine?.Using == true ||
                bot.WeaponManager?.Reload?.Reloading == true || bot.ShootData?.Shooting == true ||
                bot.BotLay?.IsLay == true || player.ProceduralWeaponAnimation?.IsAiming == true ||
                player.BtrState != EPlayerBtrState.Outside || player.IsInPronePose ||
                IsMemberThrowingGrenadeNow(m)) return false;
            var memory = bot.Memory;
            return memory != null && !memory.IsUnderFire && memory.GoalEnemy?.IsVisible != true &&
                m.TrackingEnemy?.IsVisible != true;
        }

        // Reacquire one short walkable leg. Never move the transform, open a
        // door or change the destination of the formation or a combat plan.
        private static void RepairFollowLeg501(EchelonMemberState m, Vector3 here, float now, bool path)
        {
            m.NextMoveCommandTime = m.NextFormationComputeTime = now;
            m.FollowProgress.ForgetPursuitRoute();
            m.FollowProgress.Sprint.Active = false;
            if (path || !m.HasCachedFormationGoal || m.LastFormationOrder != EchelonOrder.Follow ||
                !NavMesh.CalculatePath(here, m.CachedFormationGoal, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete) return;
            var corners = sharedNavPath.corners;
            if (corners == null || corners.Length < 2) return;
            for (int i = 1; i < corners.Length; ++i)
            {
                var delta = corners[i] - here;
                if (delta.sqrMagnitude < 1.5f * 1.5f) continue;
                var point = delta.sqrMagnitude > 4f * 4f ? here + delta.normalized * 4f : corners[i];
                if (!NavMesh.SamplePosition(point, out var hit, .4f, NavMesh.AllAreas) ||
                    Mathf.Abs(hit.position.y - here.y) > 1f ||
                    Gfl2Bool.NavMeshRaycast(here, hit.position, out _, NavMesh.AllAreas) ||
                    IsOccupiedFollowSlot(m, hit.position, m.Commander.Position, now)) return;
                m.Feedback.OfferFollowWaypoint(hit.position, now);
                return;
            }
        }

        // Entry is the existing >14 m pursuit latch. Return to normal before
        // formation takes over at 10 m. Never raise BotMover's normalized speed.
        internal static float FollowGain501(float gap) =>
            .12f * Mathf.Clamp01((gap - 10f) / 8f) +
            .12f * Mathf.Clamp01((gap - 18f) / 12f) +
            .11f * Mathf.Clamp01((gap - 30f) / 12f);

        // At a sustained 5.23 m/s an escort with a 4.55 m/s effective stride
        // used to reach equal speed at 21 m. Retain closing speed through 12 m
        // on a straight run, then taper into the existing 10 m formation handoff.
        private static float ClosingGain501(Vector3 travel, Vector3 gap, Vector3 leg)
        {
            travel.y = gap.y = leg.y = 0f;
            float distance = gap.magnitude;
            if (!(distance > 10f && distance < EmergencyRegroupDistance &&
                travel.sqrMagnitude > 3.6f * 3.6f && travel.sqrMagnitude < 12f * 12f &&
                Vector3.Dot(travel.normalized, gap.normalized) > .90f &&
                Vector3.Dot(gap.normalized, leg.normalized) > .94f)) return 0f;
            float pace = Mathf.Clamp01((travel.magnitude - 3.6f) / 1.2f);
            return pace * (.30f * Mathf.Clamp01((distance - 10f) / 2f) +
                .10f * Mathf.Clamp01((distance - 12f) / 6f));
        }

        internal static void UpdateFollowDrive501(EchelonMemberState m)
        {
            if (m == null) return;
            try
            {
                int index = m.Seat - 1;
                var feedback = m.Feedback;
                feedback.FollowBoost = 1f;
                if ((uint)index >= 4u) { ReleaseFollowDrive501(m); return; }
                var permits = followPermits501;
                var previous = permits == null ? default : permits[index];
                if (permits != null) permits[index] = default;
                int frame = Time.frameCount;
                float now = Time.time;
                if (m.Cycle.Frame != frame || !FreeTravel501(m, now, frame, repair: true))
                {
                    feedback.FollowDriveCause = "layer";
                    feedback.ResetFollowRepair();
                    return;
                }

                var player = m.Player;
                var mover = m.BotOwner.Mover;
                var here = player.Position;
                var gap = m.Commander.Position - here;
                if (mover == null || mover.Pause || !(gap.sqrMagnitude < EmergencyRegroupDistance * EmergencyRegroupDistance))
                {
                    feedback.FollowDriveCause = "paused";
                    feedback.ResetFollowRepair();
                    return;
                }
                bool path = mover.HasPathAndNoComplete;
                if (feedback.FollowRepairDue(now, path, here))
                {
                    feedback.FollowDriveCause = "repair";
                    RepairFollowLeg501(m, here, now, path);
                    return;
                }
                if (m.UrgentRegroupUntil > now || !path || feedback.Movement is not (EchelonFeedback501.MoveStage.Advancing or
                    EchelonFeedback501.MoveStage.Accepted) || mover.NoSprint)
                {
                    feedback.FollowDriveCause = !path ? "noPath" : mover.NoSprint ? "ban" :
                        m.UrgentRegroupUntil > now ? "regroup" : "move";
                    return;
                }
                gap.y = 0f;
                feedback.FollowDriveCause = "corner";
                if (!TryFollowLeg501(mover, here, out var corner)) return;
                if (!(gap.sqrMagnitude > 10f * 10f && corner.sqrMagnitude > 2.5f * 2.5f)) return;
                feedback.FollowDriveCause = "routeChanged";
                var travelPath = mover.CurPath;
                if (travelPath == null) return;
                var pathId = travelPath.Pointer;
                float pathStamp = mover.LastPathSetTime;
                ref var pursuit = ref m.FollowProgress;
                if (pursuit.PursuitComplete && pursuit.PursuitPath != IntPtr.Zero &&
                    (pathId != pursuit.PursuitPath || pathStamp != pursuit.PursuitPathSetAt)) return;

                feedback.FollowDriveCause = "state";
                var state = player.CurrentManagedState;
                var context = player.MovementContext;
                if (state == null || context == null || !context.IsGrounded ||
                    state.Name is not (EPlayerState.Run or EPlayerState.Sprint)) return;
                bool continuing = ReferenceEquals(previous.Member, m) && previous.Order == m.CommandIssuedTime &&
                    previous.Player == player.Pointer && now >= previous.At && now - previous.At <= .12f &&
                    unchecked((uint)(frame - previous.Frame)) <= 1u;
                float closing = pursuit.PursuitComplete && pursuit.Sprint.Active && !pursuit.Sprint.Rolling &&
                    pursuit.PursuitOrder == m.CommandIssuedTime && pursuit.PursuitPath != IntPtr.Zero &&
                    mover.Sprinting && !m.HasAimPoint && m.CueUntil <= now
                    ? ClosingGain501(m.Commander.Velocity, gap, corner) : 0f;
                // A transient animation/ground transition can clear a one-frame
                // permit. Only a still-authorized long chase can resume below 14 m.
                if (!continuing && closing <= 0f && gap.sqrMagnitude <= 14f * 14f)
                { feedback.FollowDriveCause = "near"; return; }
                float envelope = continuing ? previous.Gain + (now - previous.At) * (closing > 0f ? 1.4f : .85f) : .01f;
                float normal = FollowGain501(gap.magnitude);
                float gain = Mathf.Min(envelope, Mathf.Max(normal, closing));
                permits ??= followPermits501 = new FollowPermit501[4];
                permits[index] = new FollowPermit501
                {
                    Member = m, State = state.Pointer, Player = player.Pointer, Context = context.Pointer,
                    Path = pathId, PathSetAt = pathStamp,
                    AppliedFrame = continuing ? previous.AppliedFrame : -1,
                    AppliedAtContext = continuing && previous.AppliedAtContext,
                    Frame = frame, At = now, Order = m.CommandIssuedTime, Gain = gain, Heading = corner.normalized,
                    Closing = gain > normal
                };
                feedback.FollowBoost = 1f + gain;
                feedback.FollowDriveCause = "permit";
            }
            catch { ReleaseFollowDrive501(m); }
        }

        // Change an existing, forward ground stride before native projection,
        // limits, gravity and collision. No cached speed, skill or transform is
        // written, so a cancelled grant has nothing to undo on another actor.
        internal static void BeforeFollowMotion501(MovementState __instance, ref Vector3 __0, float __1)
        {
            if (followPermits501 != null && !ReferenceEquals(__instance, null))
                ApplyFollowMotion501(__instance, null, ref __0, __1);
        }

        // The movement context can receive a new run/sprint state between the
        // permit and animation. Match the actor and context across that change.
        internal static void BeforeFollowContext501(MovementContext __instance, ref Vector3 __0, float __1)
        {
            if (followPermits501 != null && !ReferenceEquals(__instance, null))
                ApplyFollowMotion501(null, __instance, ref __0, __1);
        }

        private static void ApplyFollowMotion501(MovementState source, MovementContext context, ref Vector3 step, float dt)
        {
            var permits = followPermits501;
            bool viaContext = !ReferenceEquals(context, null);
            EchelonFeedback501 observed = null;
            try
            {
                IntPtr address = viaContext ? context.Pointer : source.Pointer;
                if (address == IntPtr.Zero) return;
                for (int i = 0; i < permits.Length; ++i)
                {
                    ref var p = ref permits[i];
                    if ((viaContext ? p.Context : p.State) != address) continue;
                    var m = p.Member;
                    int frame = Time.frameCount;
                    // A native state can call through to the context. Only the
                    // first successful input layer can scale steps in this frame.
                    if (p.AppliedFrame == frame && p.AppliedAtContext != viaContext) return;
                    observed = m.Feedback;
                    ++observed.FollowMotionCalls;
                    float now = Time.time;
                    if (m.Seat != i + 1 || unchecked((uint)(frame - p.Frame)) > 1u ||
                        now < p.At || now - p.At > .12f || m.CommandIssuedTime != p.Order ||
                        !FreeTravel501(m, now, frame))
                    { observed.FollowMotionCause = "expired"; ++observed.FollowMotionSkipped; return; }
                    var actor = m.Player;
                    var state = actor.CurrentManagedState;
                    var ctx = viaContext ? context : source.MovementContext;
                    var mover = m.BotOwner.Mover;
                    if (actor.Pointer != p.Player || ctx == null || ctx.Pointer != p.Context ||
                        state == null || (!viaContext && state.Pointer != address) ||
                        state.MovementContext?.Pointer != p.Context || actor.MovementContext?.Pointer != p.Context ||
                        state.Name is not (EPlayerState.Run or EPlayerState.Sprint) ||
                        !ctx.IsGrounded || ctx.IsInPronePose || ctx.IsInMountedState ||
                        ctx.IsStationaryWeaponInHands || ctx.IsAnimatorInteractionOn ||
                        mover == null || !mover.HasPathAndNoComplete || mover.Pause || mover.NoSprint ||
                        !mover.Sprinting ||
                        actor.Physical?.CanSprint != true)
                    { observed.FollowMotionCause = "state"; ++observed.FollowMotionSkipped; return; }
                    var horizontal = new Vector3(step.x, 0f, step.z);
                    float length = horizontal.magnitude;
                    if (!(dt > 0f && dt <= .1f && length > .6f * dt && length < 8.2f * dt))
                    { observed.FollowMotionCause = "bounds"; ++observed.FollowMotionBounds; return; }
                    if (!TryFollowLeg501(mover, actor.Position, out var next))
                    { observed.FollowMotionCause = "noCorner"; ++observed.FollowMotionSkipped; return; }
                    // A replacement can point in exactly the same direction. Never
                    // carry this frame's permission across a native path change.
                    if (mover.CurPath?.Pointer != p.Path || mover.LastPathSetTime != p.PathSetAt)
                    { observed.FollowMotionCause = "routeChanged"; ++observed.FollowMotionSkipped; return; }
                    var facing = m.BotOwner.LookDirection;
                    next.y = facing.y = 0f;
                    string blocked = !(next.sqrMagnitude > 2.5f * 2.5f) ? "corner" :
                        !(Vector3.Dot(horizontal, next.normalized) > .90f * length) ? "turn" :
                        !(Vector3.Dot(horizontal, p.Heading) > .90f * length) ? "heading" :
                        !(Vector3.Dot(horizontal, facing.normalized) > .82f * length) ? "facing" : null;
                    if (blocked != null)
                    { observed.FollowMotionCause = blocked; ++observed.FollowMotionTurns; return; }
                    float gain = p.Gain;
                    if (p.Closing)
                    {
                        var gap = m.Commander.Position - actor.Position;
                        gap.y = 0f;
                        float closing = !m.HasAimPoint && m.CueUntil <= now && m.FollowProgress.Sprint.Active
                            ? ClosingGain501(m.Commander.Velocity, gap, next) : 0f;
                        gain = Mathf.Min(gain, Mathf.Max(FollowGain501(gap.magnitude), closing));
                    }
                    float extra = Mathf.Min(gain * length, 8.2f * dt - length);
                    if (!(extra > 0f)) { observed.FollowMotionCause = "cap"; ++observed.FollowMotionBounds; return; }
                    float scale = 1f + extra / length;
                    p.AppliedFrame = frame;
                    p.AppliedAtContext = viaContext;
                    step.x *= scale;
                    step.z *= scale;
                    ++observed.FollowBoostTicks;
                    observed.FollowMotionCause = "applied";
                    observed.FollowBoostMeters += extra;
                    return;
                }
            }
            catch { if (observed != null) { observed.FollowMotionCause = "error"; ++observed.FollowMotionFailures; } }
        }
    }
}
