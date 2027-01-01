using System.Runtime.CompilerServices;
using UnityEngine;
using EFT;
using EFT.Interactive;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private sealed class TraversalProbe
        {
            internal Vector3 Start, Direction;
            internal float Since, LastCheck, NextAttempt, NextGap, WalkUntil, Issued;
            internal Vector3 Landing;
        }

        // Independent of the long-distance unstuck timer. A short walk or jump
        // request is not evidence that a blocked Doll has actually made progress.
        private static readonly ConditionalWeakTable<EchelonMemberState, TraversalProbe> Traversals =
            new ConditionalWeakTable<EchelonMemberState, TraversalProbe>();

        internal static bool TryLocalTraversal(EchelonMemberState member, Vector3 destination, float now)
        {
            if (member?.Player == null || member.Commander == null || !member.IsAlive || member.IsDowned || member.BotOwner?.Mover == null ||
                member.BotOwner.DoorOpener?.Interacting == true || member.BotOwner.Medecine?.Using == true ||
                member.BotOwner.ShootData?.Shooting == true || IsMemberBusyWithGrenade(member)) return false;

            var player = member.Player;
            var bot = member.BotOwner;
            var here = player.Position;
            var to = destination - here;
            to.y = 0f;
            if (!(to.sqrMagnitude > 1.8f * 1.8f)) return false;
            var dir = to.normalized;
            var probe = Traversals.GetOrCreateValue(member);
            if (now < probe.LastCheck || now - probe.LastCheck > 1.1f ||
                Vector3.Dot(probe.Direction, dir) < 0.85f)
            {
                probe.Direction = dir;
                probe.Since = probe.LastCheck = now;
                probe.NextGap = now + 0.3f;
                probe.Start = here;
                probe.WalkUntil = 0f;
                return false;
            }

            probe.LastCheck = now;
            if (now < probe.WalkUntil)
            {
                // Both native movement calls are void. Do not keep ownership when
                // a path was dropped, replaced, or the player failed to start moving.
                if (TraversalPathActive(member, probe.Landing) &&
                    (now - probe.Issued < 0.35f || (here - probe.Start).sqrMagnitude >= 0.01f)) return true;
                probe.WalkUntil = 0f;
                return false;
            }
            if ((here - probe.Start).sqrMagnitude > 0.25f * 0.25f)
            {
                probe.Start = here;
                probe.Since = now;
            }
            if (now < probe.NextAttempt) return false;
            const float distance = 1.55f;
            var desired = here + dir * distance;
            // A long detour can keep making progress. Check for a seam before the
            // bot rounds the corner, but never replace a normal route or jump early.
            bool moving = now - probe.Since < 0.55f;
            if (moving)
            {
                if (now < probe.NextGap) return false;
                probe.NextGap = now + 0.35f;
                if (!NavMesh.Raycast(here, desired, out _, NavMesh.AllAreas)) return false;
            }
            else probe.NextAttempt = now + 0.55f;

            var ctx = player.MovementContext;
            if (ctx == null || !ctx.IsGrounded || player.CurrentManagedState == null ||
                bot.BotLay?.IsLay == true || player.IsInPronePose) return false;

            if (!NavMesh.SamplePosition(desired, out var hit, 0.22f, NavMesh.AllAreas) ||
                Mathf.Abs(hit.position.y - here.y) > 0.16f ||
                IsOccupiedFollowSlot(member, hit.position, member.Commander.Position, now)) return false;
            var landing = hit.position;
            var across = landing - here;
            across.y = 0f;
            dir = across.normalized;
            float length = across.magnitude;
            int mask = EchelonTacticalSight.SolidMask;
            const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
            if (!TraversalFloor(landing) || !TraversalFloor(here + across * 0.75f) ||
                Physics.CheckCapsule(landing + Vector3.up * 0.36f, landing + Vector3.up * 1.55f,
                    0.28f, mask, ignore)) return false;

            // Sweeps alone miss a collider that already overlaps the start capsule.
            // Include the glass, door and low-poly layers even when sight passes.
            var bottom = here + Vector3.up * 0.4f;
            var top = here + Vector3.up * 1.55f;
            bool jump = Physics.CheckCapsule(bottom, top, 0.28f, mask, ignore) ||
                Physics.CapsuleCast(bottom, top, 0.28f, dir, out _, length, mask, ignore);
            if (jump)
            {
                int noJump = LayerMask.GetMask("DoorLowPolyCollider") | LayersMaskController.TransparentLayerMask.value;
                if (moving || !ctx.CanJump || Vector3.Dot(player.LookDirection, dir) < 0.7f ||
                    !Physics.Raycast(here + Vector3.up * 0.16f, dir, out var obstacle, 0.78f, mask, ignore) ||
                    obstacle.distance < 0.2f || Vector3.Dot(obstacle.normal, dir) > -0.60f ||
                    Physics.CapsuleCast(bottom, top, 0.28f, dir, out _, length, noJump, ignore) ||
                    Physics.CheckCapsule(bottom, top, 0.28f, noJump, ignore)) return false;
                // Reject a full pane, a tall barrier, or any ceiling in the jump arc.
                bottom += Vector3.up * 0.42f;
                top += Vector3.up * 0.65f;
                if (Physics.CheckCapsule(bottom, top, 0.28f, mask, ignore) ||
                    Physics.CapsuleCast(bottom, top, 0.28f, dir, out _, length, mask, ignore)) return false;
            }
            else if (!TraversalFloor(here + across * 0.25f) || !TraversalFloor(here + across * 0.5f))
                return false;

            sharedNavPath.ClearCorners();
            bool connected = NavMesh.CalculatePath(here, landing, NavMesh.AllAreas, sharedNavPath) &&
                sharedNavPath.status == NavMeshPathStatus.PathComplete;
            float pathLength = connected ? MeasurePathLength(sharedNavPath) : 0f;
            bool crossing = !connected || pathLength > length + 1.25f;
            if (crossing)
            {
                // Confirm the blocked line on both nav islands. A path error alone
                // is insufficient. This branch never jumps or changes collision.
                var mover = bot.Mover;
                if (jump || !NavMesh.SamplePosition(here, out var start, 0.18f, NavMesh.AllAreas) ||
                    !NavMesh.Raycast(start.position, landing, out _, NavMesh.AllAreas) ||
                    !NavMesh.Raycast(landing, start.position, out _, NavMesh.AllAreas) ||
                    mover._moverStateMachine?.CurrentMoverState == null || mover.CurrentState != EBotMoverState.Default ||
                    mover.ActualPathController == null || !ReferenceEquals(bot.GetPlayer, player) ||
                    player.PlayerBones?.BodyTransform == null || player.PlayerBones.Pelvis == null ||
                    player.PlayerBones.Head == null) return false;
                var side = Vector3.Cross(Vector3.up, dir) * 0.17f;
                for (int i = 0; i <= 8; ++i)
                {
                    var point = here + across * (i / 8f);
                    if (!TraversalFloor(point) || !TraversalFloor(point + side) || !TraversalFloor(point - side))
                        return false;
                }
            }
            else if (moving || pathLength > length + 0.35f) return false;

            probe.NextAttempt = now + (crossing || jump ? 2.5f : 1.6f);
            try
            {
                EnsureEchelonMovementAuthority(bot);
                if (bot.Mover.Pause) bot.Mover.Pause = false;
                bot.Sprint(false, false);
                bot.SetPose(1f);
                bot.Mover.SetTargetMoveSpeed(1f);
                if (crossing)
                {
                    // EFT retains the array for this path. Never reuse it across members.
                    bot.Mover.ActualPathController.GoToByWay(new[] { landing }, 0.2f);
                    if (!TraversalPathActive(member, landing)) return false;
                }
                else if (bot.GoToPoint(landing, true, 0.2f, getUpWithCheck: true, mustHaveWay: false,
                    mustGetUp: false, onlyShortTrie: false, force: true) != NavMeshPathStatus.PathComplete)
                {
                    bot.Mover.Stop();
                    return false;
                }
                if (jump)
                {
                    // AI normally lacks the player vault component. Never create one.
                    if (player.VaultingComponent == null || player.VaultingGameplayRestrictions == null ||
                        !ctx.TryVaulting()) ctx.TryJump();
                }
                probe.Start = here;
                probe.Landing = landing;
                probe.Issued = now;
                probe.WalkUntil = now + 0.85f;
                return true;
            }
            catch (System.Exception) { return false; }
        }

        private static bool TraversalPathActive(EchelonMemberState member, Vector3 landing)
        {
            var mover = member.BotOwner.Mover;
            if (mover?._moverStateMachine?.CurrentMoverState == null ||
                mover.CurrentState != EBotMoverState.Default || mover.ActualPathController == null)
                return false;
            var current = mover.TargetPoint;
            return mover.HasPathAndNoComplete && current != null && current.HasValue &&
                (current.Value - landing).sqrMagnitude < 0.09f;
        }

        private static bool TraversalFloor(Vector3 point) =>
            Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out var floor, 0.72f,
                EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore) &&
            floor.normal.y >= 0.8f && Mathf.Abs(floor.point.y - point.y) <= 0.18f;
    }

    public static partial class EchelonRuntime
    {
        internal static bool EmergencyRegroup416(EchelonMemberState m) =>
            !EscortFixActive416 &&
            m.Order == EchelonOrder.Follow && m.Lock == EchelonLock.None && m.Commander != null &&
            !m.IsDowned && !m.HasUrgentRescueTask && !m.IsBagOpenByCommander &&
            m.TacticalAction == EchelonTacticalActionType.None &&
            (m.Player.Position - m.Commander.Position).sqrMagnitude >= 60f * 60f;

        private static bool IsOccupiedFollowSlot(EchelonMemberState m, Vector3 goal, Vector3 leader, float now)
        {
            if ((goal - m.Commander.Position).sqrMagnitude < 1.15f * 1.15f) return true;
            foreach (var peer in activeList)
            {
                if (peer == m || peer == null || !peer.IsAlive) continue;
                if ((goal - peer.Player.Position).sqrMagnitude < 1.25f * 1.25f ||
                    peer.CombatStep.Expires > now && (goal - peer.CombatStep.Goal).sqrMagnitude < 2.25f ||
                    peer.Order == EchelonOrder.Follow && peer.HasCachedFormationGoal &&
                    (peer.LastFormationCmdPos - leader).sqrMagnitude < 36f &&
                    (goal - peer.CachedFormationGoal).sqrMagnitude < 2.25f) return true;
            }
            return false;
        }

        private static Vector3 SeparateFormation416(EchelonMemberState m, Vector3 leader, Vector3 desired,
            Vector3 look, float now)
        {
            var line = desired - leader;
            if (line.sqrMagnitude < 1f) line = -look * 3f;
            for (int i = 0; i < 4; ++i)
            {
                var raw = leader + Quaternion.Euler(0f, (i % 2 == 0 ? 1f : -1f) * (24f + 15f * (i / 2)), 0f) * line;
                if (IsCandidateSafeAndReachable(leader, raw, .8f, 1.5f, out var p) &&
                    !IsOccupiedFollowSlot(m, p, leader, now) && !IsPointInsideFrontFiringCone(leader, look, p, 6.5f, 36f))
                    return p;
            }
            return desired;
        }

        private static bool TryEmergencyRegroup416(EchelonMemberState m, float now)
        {
            if (now < m.NextStealthRelocateRetryTime || now - m.LastTeleportTime < 4f ||
                m.BotOwner.DoorOpener?.Interacting == true || m.BotOwner.Medecine?.Using == true ||
                IsMemberBusyWithGrenade(m) || IsCommanderDowned) return false;
            m.NextStealthRelocateRetryTime = now + .8f;
            var cam = EFT.CameraControl.CameraManager.Exist ? EFT.CameraControl.CameraManager.Instance.Camera : Camera.main;
            var leader = m.Commander.Position;
            if (!TryRegroupSlot416(m, leader, now, out var point) &&
                !TryFindStealthUnstuckPoint(m, leader, true, cam, GetWallBlockerMask(), out point)) return false;
            CancelIntent416(m);
            return ApplySilentRelocation(m, point, leader, now);
        }

        private static bool TryRegroupSlot416(EchelonMemberState m, Vector3 leader, float now, out Vector3 slot)
        {
            var direction = m.Commander.LookDirection;
            direction.y = 0f;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            else direction.Normalize();
            float yaw = (m.Seat <= 2 ? 115f : 160f) * ((m.Seat & 1) == 0 ? 1f : -1f);
            const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
            int mask = EchelonTacticalSight.SolidMask;
            for (int i = 0; i < 12; i++)
            {
                float angle = yaw + ((i % 6) / 2 + 1) * (i % 2 == 0 ? 28f : -28f);
                var raw = leader + Quaternion.Euler(0f, angle, 0f) * direction * (i < 6 ? 2.6f : 4.5f);
                if (!NavMesh.SamplePosition(raw, out var nav, .8f, NavMesh.AllAreas)) continue;
                var candidate = nav.position;
                if (Mathf.Abs(candidate.y - leader.y) > 1.1f ||
                    IsOccupiedFollowSlot(m, candidate, leader, now) ||
                    IsPointInsideFrontFiringCone(leader, direction, candidate, 6.5f, 36f) ||
                    !TraversalFloor(candidate) ||
                    Physics.Linecast(leader + Vector3.up, candidate + Vector3.up, mask, ignore) ||
                    Physics.CheckCapsule(candidate + Vector3.up * .36f, candidate + Vector3.up * 1.55f,
                        .32f, mask, ignore) || HasNearbyHostile(m, candidate, 1.5f)) continue;
                slot = candidate;
                return true;
            }
            slot = default;
            return false;
        }

        internal static bool TryRouteVia416(Vector3 from, Vector3 to, out Vector3 via)
        {
            via = default;
            if (!NavMesh.SamplePosition(to, out var nav, 1.25f, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(from, nav.position, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete) return false;
            int n = sharedNavPath.GetCornersNonAlloc(sharedPathCorners);
            for (int i = 1; i < n - 1; i++)
            {
                var leg = sharedPathCorners[i] - from;
                if (leg.sqrMagnitude < 2f * 2f || leg.sqrMagnitude > 18f * 18f) continue;
                via = sharedPathCorners[i];
                return true;
            }
            return false;
        }


        // The path controller, the sprint request and the player's actual sprint
        // are three separate states in 4.1.6. Keep continuity per squad member.
        private sealed class FollowTravel416
        {
            internal bool Pursuing, Tracking;
            internal float Order, Sample, LastGain, BestDist, NextDirect, NextRun, NextRetry, Issued;
            internal float SplitSprintSince = -1f, SplitSprintLast, NextSprintBounce;
            internal Vector3 SampleOrigin, Destination;
            internal AbstractBotPath Path;
        }

        private static readonly ConditionalWeakTable<EchelonMemberState, FollowTravel416> FollowTrips =
            new ConditionalWeakTable<EchelonMemberState, FollowTravel416>();

        private static bool Pursuit416(bool active, float distance) => distance > (active ? 10f : 14f);

        private static bool LostFollow416(FollowTravel416 trip, Vector3 here, Vector3 target, float distance, float now)
        {
            if (distance < 28f)
            {
                trip.Tracking = false;
                return false;
            }
            // Require genuine progress toward the leader: lateral unstuck nudges,
            // jitter in place, or the leader walking back and forth must not reset
            // the 4.5 s emergency regroup timer forever.
            if (!trip.Tracking || now < trip.Sample || now - trip.Sample > 1f)
            {
                trip.Tracking = true;
                trip.SampleOrigin = here;
                trip.BestDist = distance;
                trip.LastGain = now;
                trip.Sample = now;
                return false;
            }
            var moved = here - trip.SampleOrigin;
            var toGoal = target - trip.SampleOrigin;
            float movedSq = moved.sqrMagnitude;
            moved.y = toGoal.y = 0f;
            bool closedDist = trip.BestDist - distance >= 1.2f && movedSq >= 1.05f * 1.05f;
            bool directedGain = toGoal.sqrMagnitude > 0.01f &&
                Vector3.Dot(moved, toGoal.normalized) >= 1.5f;
            if (closedDist || directedGain)
            {
                trip.SampleOrigin = here;
                trip.BestDist = distance;
                trip.LastGain = now;
            }
            trip.Sample = now;
            return now - trip.LastGain >= 4.5f;
        }

        internal static void ResetDoorAndSprintBlock416(BotOwner bot)
        {
            if (bot == null) return;
            var opener = bot.DoorOpener;
            if (opener != null)
            {
                opener.NearDoor = false;
                opener._enteringDoorSequence = false;
                opener.Interacting = false;
            }
            var mover = bot.Mover;
            if (mover != null)
            {
                try
                {
                    if (mover.CurrentState != EBotMoverState.Default)
                        mover.SetMoverState(EBotMoverState.Default);
                }
                catch { }
                mover._sprintStopEnd = 0f;
            }
        }

        internal static bool EnsureMoverReady416(BotOwner bot, Vector3 dest, float now)
        {
            var mover = bot?.Mover;
            if (mover == null) return false;
            EBotMoverState moverState;
            try { moverState = mover.CurrentState; }
            catch { return false; }
            if (moverState != EBotMoverState.NearDoor) return false;
            var opener = bot.DoorOpener;
            var link = opener?._currentDoorLink;
            var door = link?.Door;
            if (door != null && door.Operatable && opener.GetSDistToDoor(link) <= 4.5f * 4.5f)
            {
                var doorState = door.DoorState;
                bool activeInteract = opener.Interacting && now <= opener._traversingEnd + 0.5f &&
                    (doorState == EDoorState.Shut || doorState == EDoorState.Interacting ||
                     doorState == EDoorState.Breaching);
                bool approachingShut = !opener.Interacting && !opener._enteringDoorSequence &&
                    doorState == EDoorState.Shut && mover.HasPathAndNoComplete;
                if (activeInteract || approachingShut) return true;
            }
            ResetDoorAndSprintBlock416(bot);
            return false;
        }

        private static bool FollowRouteLive416(BotMover mover, Vector3 goal)
        {
            if (mover == null || mover.CurrentState != EBotMoverState.Default || !mover.HasPathAndNoComplete)
                return false;
            var end = mover.ActualPathController?.TargetPoint;
            return end.HasValue && (end.Value - goal).sqrMagnitude <= 1.5f * 1.5f;
        }

        private static bool CompatibleLeg416(Vector3 here, Vector3 oldGoal, Vector3 newGoal)
        {
            var old = oldGoal - here;
            var next = newGoal - here;
            if (Mathf.Abs(old.y - next.y) > 1.2f) return false;
            old.y = next.y = 0f;
            // Hand over before reaching the endpoint, and turn immediately if
            // the commander doubles back or changes direction.
            return old.sqrMagnitude > 7f * 7f && next.sqrMagnitude > 8f * 8f &&
                (next - old).sqrMagnitude <= 14f * 14f && Vector3.Dot(old.normalized, next.normalized) >= .94f;
        }

        private static bool TryReuseFollow416(EchelonMemberState m, FollowTravel416 trip, Vector3 goal, float now)
        {
            var mover = m.BotOwner.Mover;
            if (!trip.Pursuing || trip.Path == null || m.Feedback.NeedsRepath ||
                now - trip.Issued > 2.8f || now < trip.Issued || m.HoldFire ||
                !ReferenceEquals(mover.ActualPathController?.CurPath, trip.Path) ||
                !FollowRouteLive416(mover, trip.Destination)) return false;
            return CompatibleLeg416(m.Player.Position, trip.Destination, goal);
        }

        // GoToPoint writes the default controller, even while the active one
        // is NearDoor. Preserve genuine door interaction, reset stale NearDoor
        // back to Default, and fall back to direct NavMesh pathing when needed.
        internal static bool CommitFollow416(EchelonMemberState m, BotOwner bot, Vector3 goal, float now)
        {
            if (m == null || bot == null || m.Player == null) return false;
            var mover = bot.Mover;
            if (mover == null) return false;
            if (EnsureMoverReady416(bot, goal, now)) return true;
            if (FollowRouteLive416(mover, goal)) return true;
            var trip = FollowTrips.GetOrCreateValue(m);
            var here = m.Player.Position;
            if (mover.ActualPathController == null || bot.DoorOpener?.Interacting == true ||
                bot.Medecine?.Using == true || IsMemberBusyWithGrenade(m) ||
                (here - goal).sqrMagnitude < 1f || now < trip.NextDirect) return false;
            trip.NextDirect = now + .45f;
            sharedNavPath.ClearCorners();
            if (!NavMesh.CalculatePath(here, goal, NavMesh.AllAreas, sharedNavPath) ||
                sharedNavPath.status != NavMeshPathStatus.PathComplete) return false;
            // EFT retains the supplied array. Do not bind it to the shared scratch buffer.
            var corners = sharedNavPath.corners;
            if (corners.Length < 2 || (corners[corners.Length - 1] - goal).sqrMagnitude > 1.5f * 1.5f) return false;
            mover.ActualPathController.GoToByWay(corners, .85f);
            return FollowRouteLive416(mover, goal);
        }

        private static bool CornerAligned416(BotMover mover, Player actor, float minCos)
        {
            var controller = mover?.ActualPathController;
            if (controller == null || controller.CurPath == null || actor == null) return false;
            var toCorner = controller.CurrentCorner() - actor.Position;
            toCorner.y = 0f;
            if (toCorner.sqrMagnitude <= 0.04f) return false;
            var cornerDir = toCorner.normalized;
            var look = actor.LookDirection;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
                return Vector3.Dot(look.normalized, cornerDir) >= minCos;
            var vel = actor.Velocity;
            vel.y = 0f;
            return vel.sqrMagnitude > 0.25f && Vector3.Dot(vel.normalized, cornerDir) >= minCos;
        }

        private static void ClearDanglingSprint416(BotMover mover, Player actor)
        {
            if (mover == null || actor == null || mover.Sprinting) return;
            if (actor.IsSprintEnabled || actor.MovementContext?.IsSprintEnabled == true ||
                actor.Physical?.Sprinting == true)
                actor.EnableSprint(false);
        }

        internal static void SustainFollowRun416(EchelonMemberState m, BotOwner bot, Vector3 goal, float now,
            bool allowLookToMove = true)
        {
            if (m == null || bot == null) return;
            var mover = bot.Mover;
            var actor = m.Player;
            if (mover == null || actor == null) return;
            var trip = FollowTrips.GetOrCreateValue(m);
            var opener = bot.DoorOpener;
            // Passing an already-open doorway triggers BotDoorOpener.CheckCanRun's 4 s SprintPause.
            // Clear stale NoSprint during open pursuit once in Default and not near/interacting with a door.
            if (mover.NoSprint && trip.Pursuing && mover.CurrentState == EBotMoverState.Default &&
                (opener == null || (!opener.Interacting && !opener.NearDoor)))
                mover._sprintStopEnd = 0f;

            var ctx = actor.MovementContext;
            bool disallowed = m.HoldFire || m.Intent.AimFrame == Time.frameCount || mover.NoSprint || mover.Pause ||
                !mover.HasPathAndNoComplete || bot.BotLay?.IsLay == true || bot.Medecine?.Using == true ||
                opener?.Interacting == true || bot.ShootData?.Shooting == true ||
                bot.WeaponManager?._currentWeaponInfo?.Reload?.Reloading == true ||
                IsMemberBusyWithGrenade(m) || !bot.CanSprintPlayer ||
                ctx == null || !ctx.CanSprint || !ctx.IsGrounded || actor.IsInPronePose ||
                ctx.IsInMountedState || ctx.IsStationaryWeaponInHands || ctx.IsAnimatorInteractionOn ||
                actor.BtrState != EPlayerBtrState.Outside;
            if (disallowed)
            {
                trip.SplitSprintSince = -1f;
                ClearDanglingSprint416(mover, actor);
                return;
            }
            if (mover.Sprinting && actor.Physical?.Sprinting == true)
            {
                trip.SplitSprintSince = -1f;
                return;
            }

            var velocity = actor.Velocity;
            velocity.y = 0f;
            bool splitSprint = mover.Sprinting && actor.IsSprintEnabled &&
                actor.Physical != null && !actor.Physical.Sprinting &&
                velocity.sqrMagnitude < 4f && (goal - actor.Position).sqrMagnitude >= 14f * 14f;
            if (splitSprint)
            {
                if (trip.SplitSprintSince < 0f || now < trip.SplitSprintLast || now - trip.SplitSprintLast > 1.5f)
                    trip.SplitSprintSince = now;
                trip.SplitSprintLast = now;
                if (now - trip.SplitSprintSince >= 0.85f && now >= trip.NextSprintBounce)
                {
                    if (allowLookToMove) bot.Steering?.LookToMovingDirection();
                    mover.Sprint(false, false);
                    actor.EnableSprint(false);
                    mover.Sprint(true, false);
                    trip.NextSprintBounce = now + 2.5f;
                    trip.SplitSprintSince = -1f;
                    bool bounceShortRetry = !mover.Sprinting && CornerAligned416(mover, actor, 0.9063f);
                    trip.NextRun = now + (bounceShortRetry ? 0.08f : 0.22f);
                    return;
                }
            }
            else trip.SplitSprintSince = -1f;

            if (now < trip.NextRun) return;
            if (allowLookToMove) bot.Steering?.LookToMovingDirection();
            // BotOwner.Sprint(true) always calls LoseTarget. The mover itself
            // ignores a second 'true', even if the character never began running.
            if (!mover.Sprinting)
            {
                mover.Sprint(true, false);
                bool shortRetry = !mover.Sprinting && CornerAligned416(mover, actor, 0.9063f);
                trip.NextRun = now + (shortRetry ? 0.08f : 0.22f);
                return;
            }
            trip.NextRun = now + .22f;
            if (!actor.IsSprintEnabled && !ctx.IsSprintEnabled &&
                mover.ActualPathController?.CurPath != null)
            {
                var corner = mover.ActualPathController.CurrentCorner() - actor.Position;
                corner.y = 0f;
                if (velocity.sqrMagnitude > .64f && corner.sqrMagnitude > 2.5f * 2.5f &&
                    Vector3.Dot(velocity.normalized, corner.normalized) > .87f)
                    actor.EnableSprint(true);
            }
        }

        internal static bool RouteFollow416(EchelonMemberState m, BotOwner bot, Vector3 goal, float now,
            bool allowSprint = true, bool allowTraversal = true, bool allowLookToMove = true)
        {
            if (m == null || bot == null || m.Player == null || m.Commander == null) return false;
            var here = m.Player.Position;
            bool nearDoorActive = EnsureMoverReady416(bot, goal, now);
            bool busy = bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true ||
                bot.WeaponManager?._currentWeaponInfo?.Reload?.Reloading == true || IsMemberBusyWithGrenade(m);
            if (m.Feedback.FollowLeg) m.Feedback.ObserveMove(m.Feedback.MoveId, here, now, busy || nearDoorActive);
            if (busy) return bot.Medecine?.Using == true || bot.DoorOpener?.Interacting == true;
            if (nearDoorActive) return true;
            var trip = FollowTrips.GetOrCreateValue(m);
            var leader = m.Commander.Position;
            if (LostFollow416(trip, here, leader, Vector3.Distance(here, leader), now) &&
                TryEmergencyRegroup416(m, now)) return true;
            if (allowTraversal && TryLocalTraversal(m, goal, now)) return true;
            bool path = bot.Mover?.HasPathAndNoComplete == true;
            if (!path && trip.Pursuing && now >= trip.NextRetry)
            {
                trip.NextRetry = now + .20f;
                m.NextMoveCommandTime = now;
            }
            if (m.Feedback.FollowRepairDue(now, path, here) ||
                m.Feedback.NeedsRepath && now >= m.Intent.NextRepair)
            {
                m.Intent.NextRepair = now + 1.25f;
                if (TryRouteVia416(here, goal, out var via) && m.Feedback.FollowLeg)
                    m.Feedback.OfferFollowWaypoint(via, now);
                m.NextMoveCommandTime = now;
            }
            if (allowSprint)
            {
                if (path && now < m.NextMoveCommandTime &&
                    (trip.Pursuing || (goal - here).sqrMagnitude > 25f))
                    SustainFollowRun416(m, bot, goal, now, allowLookToMove);
            }
            else ClearDanglingSprint416(bot.Mover, m.Player);
            return false;
        }
    }

}
