using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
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
            if (member?.Player == null || !member.IsAlive || member.IsDowned || member.BotOwner?.Mover == null ||
                member.BotOwner.DoorOpener?.Interacting == true || member.BotOwner.Medecine?.Using == true ||
                member.BotOwner.ShootData?.Shooting == true || IsMemberBusyWithGrenade(member)) return false;

            var player = member.Player;
            var bot = member.BotOwner;
            var here = player.Position;
            var to = destination - here;
            to.y = 0f;
            if (!(to.sqrMagnitude > 1.8f * 1.8f) || !Gfl2Bool.HasCheckCapsule) return false;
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
                if (!Gfl2Bool.NavMeshRaycast(here, desired, out _, NavMesh.AllAreas)) return false;
            }
            else probe.NextAttempt = now + 0.55f;

            var ctx = player.MovementContext;
            if (ctx == null || !ctx.IsGrounded || player.CurrentManagedState == null ||
                bot.BotLay?.IsLay == true || player.IsInPronePose) return false;

            if (!NavMesh.SamplePosition(desired, out var hit, 0.22f, NavMesh.AllAreas) ||
                Mathf.Abs(hit.position.y - here.y) > 0.16f ||
                IsOccupiedFollowSlot(member, hit.position, destination, now)) return false;
            var landing = hit.position;
            var across = landing - here;
            across.y = 0f;
            dir = across.normalized;
            float length = across.magnitude;
            int mask = EchelonTacticalSight.SolidMask;
            const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
            if (!TraversalFloor(landing) || !TraversalFloor(here + across * 0.75f) ||
                Gfl2Bool.CheckCapsule(landing + Vector3.up * 0.36f, landing + Vector3.up * 1.55f,
                    0.28f, mask, ignore)) return false;

            // Sweeps alone miss a collider that already overlaps the start capsule.
            // Include the glass, door and low-poly layers even when sight passes.
            var bottom = here + Vector3.up * 0.4f;
            var top = here + Vector3.up * 1.55f;
            bool jump = Gfl2Bool.CheckCapsule(bottom, top, 0.28f, mask, ignore) ||
                Physics.CapsuleCast(bottom, top, 0.28f, dir, out _, length, mask, ignore);
            if (jump)
            {
                if (moving || !ctx.CanJump || Vector3.Dot(player.LookDirection, dir) < 0.7f ||
                    !Physics.Raycast(here + Vector3.up * 0.16f, dir, out var obstacle, 0.78f, mask, ignore) ||
                    obstacle.distance < 0.2f || Vector3.Dot(obstacle.normal, dir) > -0.60f ||
                    Physics.CapsuleCast(bottom, top, 0.28f, dir, out _, length, (1 << 9) | (1 << 30), ignore) ||
                    Gfl2Bool.CheckCapsule(bottom, top, 0.28f, (1 << 9) | (1 << 30), ignore)) return false;
                // Reject a full pane, a tall barrier, or any ceiling in the jump arc.
                bottom += Vector3.up * 0.42f;
                top += Vector3.up * 0.65f;
                if (Gfl2Bool.CheckCapsule(bottom, top, 0.28f, mask, ignore) ||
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
                    !Gfl2Bool.NavMeshRaycast(start.position, landing, out _, NavMesh.AllAreas) ||
                    !Gfl2Bool.NavMeshRaycast(landing, start.position, out _, NavMesh.AllAreas) ||
                    mover._moverStateMachine?.CurrentMoverState == null || mover.CurrentState != EBotMoverState.Default ||
                    mover.ActualPathController == null || !Gfl2Ref.Same(bot.GetPlayer, player) ||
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

            var previousIssuer = MovementIssuer;
            MovementIssuer = bot;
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
                    bot.Mover.ActualPathController.GoToByWay(new Il2CppStructArray<Vector3>(new[] { landing }), 0.2f);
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
                        ctx.DisablesVaultingByObstacles || !ctx.TryVaulting()) ctx.TryJump();
                }
                probe.Start = here;
                probe.Landing = landing;
                probe.Issued = now;
                probe.WalkUntil = now + 0.85f;
                return true;
            }
            catch (System.Exception) { return false; }
            finally { MovementIssuer = previousIssuer; }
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
}
