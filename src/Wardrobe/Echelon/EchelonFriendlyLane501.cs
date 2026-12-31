using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // EFT's native group check can miss attached squad members. Test only
        // the commander and occupied seats, not all bots or an allocating raycast.
        private readonly struct FriendlyRay501
        {
            private readonly Vector3 origin, delta;
            private readonly float lengthSq;
            internal FriendlyRay501(Vector3 from, Vector3 to)
            {
                origin = from;
                delta = to - from;
                lengthSq = delta.sqrMagnitude;
            }

            // No end caps: the rear rank, or an actor behind a close target,
            // must not pin the front rank just because their radii overlap.
            internal bool Contains(Vector3 center, float radius)
            {
                if (!(lengthSq > .0001f && lengthSq < float.MaxValue)) return false;
                var diff = center - origin;
                float dot = diff.x * delta.x + diff.y * delta.y + diff.z * delta.z;
                if (!(dot > 0f && dot <= lengthSq)) return false;
                return (diff - delta * (dot / lengthSq)).sqrMagnitude < radius * radius;
            }

            internal bool Near(Vector3 feet)
            {
                if (!(lengthSq > .0001f && lengthSq < float.MaxValue)) return false;
                var diff = feet + Vector3.up * .9f - origin;
                float t = (diff.x * delta.x + diff.y * delta.y + diff.z * delta.z) / lengthSq;
                t = t < 0f ? 0f : t > 1f ? 1f : t;
                return (diff - delta * t).sqrMagnitude < 2.1f * 2.1f;
            }
        }

        private readonly struct FriendlyBody501
        {
            internal readonly Vector3 Head, Rib, Hip, Foot;
            internal readonly bool ActualTorso;

            private static bool Bone(BifacialTransform part, Vector3 foot, out Vector3 point)
            {
                point = default;
                if (part == null || !(part.AccumulatePositionAndRotation ||
                    (part.UseImitation ? part._positionImitator != null : part.Original != null))) return false;
                point = part.position;
                return point.sqrMagnitude > .0001f && (point - foot).sqrMagnitude < 2.25f * 2.25f &&
                    (point - foot).sqrMagnitude > .01f;
            }

            internal FriendlyBody501(Player player, Vector3 foot)
            {
                Foot = foot;
                var up = Vector3.up;
                float pose = player.PoseLevel;
                bool prone = player.IsInPronePose;
                float height = prone ? .40f : 1.06f + .58f * (pose >= 0f && pose <= 1f ? pose : 1f);
                Head = foot + up * height;
                Rib = foot + up * (height * .8f);
                Hip = foot + up * (height * .56f);
                if (prone)
                {
                    var forward = player.LookDirection;
                    forward.y = 0f;
                    if (forward.sqrMagnitude > .01f && forward.sqrMagnitude < 2f)
                    {
                        forward = forward.normalized;
                        Head += forward * .86f;
                        Rib += forward * .53f;
                        Hip += forward * .10f;
                    }
                }
                ActualTorso = false;
                try
                {
                    var bones = player.PlayerBones;
                    if (bones == null) return;
                    if (Bone(bones.Head, foot, out var head)) Head = head;
                    if (Bone(bones.Ribcage, foot, out var rib)) { Rib = rib; ActualTorso = true; }
                    if (Bone(bones.Pelvis, foot, out var hip)) Hip = hip;
                }
                catch { } // A renderer may be rebuilt during a pose/appearance change.
            }

            internal bool Blocks(in FriendlyRay501 ray) =>
                ray.Contains(Rib, .345f) || ray.Contains(Head, .215f) ||
                ray.Contains(Hip, .285f) || ray.Contains((Rib + Hip) * .5f, .31f) ||
                ray.Contains((Rib + Head) * .5f, .235f) ||
                ray.Contains(Foot + (Hip - Foot) * .60f, .255f) ||
                ray.Contains(Foot + (Hip - Foot) * .25f, .205f);
        }

        // During planning only the first segment is known. At trigger time
        // verify the live barrel, the solver and the shoulder-to-muzzle gap,
        // including sustained bursts and a teammate crossing during NodeUpdate.
        private static bool TeamLaneBlocked501(EchelonMemberState m, Vector3 muzzle, Vector3 aim,
            Vector3 root = default, Vector3 real = default, Vector3 end = default, bool final = false)
        {
            if (m.Player == null) return false;
            var port = muzzle;
            Vector3 heading = default;
            if (final)
            {
                try
                {
                    var hands = Gfl2Cast.As<Player.FirearmController>(m.Player.HandsController);
                    var barrel = hands?.CurrentFireport;
                    if (barrel?.Original != null)
                    {
                        var actual = barrel.position;
                        if ((actual - muzzle).sqrMagnitude <= .25f)
                        {
                            port = actual;
                            var live = hands.WeaponDirection;
                            if (live.sqrMagnitude > .8f && live.sqrMagnitude < 1.2f) heading = live.normalized;
                        }
                    }
                }
                catch { } // Keep the verified bot muzzle during a weapon transition.
            }
            var intended = new FriendlyRay501(muzzle, aim);
            bool shortPort = final && (aim - port).sqrMagnitude <= 2.25f;
            var shoulder = final ? new FriendlyRay501(root, shortPort ? aim : port) : default;
            var actualPoint = final ? new FriendlyRay501(port, real) : default;
            var solution = final ? new FriendlyRay501(port, end) : default;
            var liveRay = final && heading.sqrMagnitude > .5f ?
                new FriendlyRay501(port, port + heading * (float)System.Math.Sqrt((aim - port).sqrMagnitude)) : default;
            var seats = ActiveMembers;
            for (int i = -1; i < seats.Count; ++i)
            {
                var other = i < 0 ? null : seats[i];
                if (i >= 0 && (other == null || other == m || (!other.IsAlive && !other.IsDowned))) continue;
                var person = i < 0 ? m.Commander : other.Player;
                if (person == null || Gfl2Ref.Same(m.Player, person)) continue;
                var feet = person.Position;
                if (!intended.Near(feet) && (!final || (!shoulder.Near(feet) && !actualPoint.Near(feet) &&
                    !solution.Near(feet) && !liveRay.Near(feet)))) continue;
                var body = new FriendlyBody501(person, feet);
                if (body.Blocks(intended) || (final && (body.Blocks(shoulder) || body.Blocks(actualPoint) ||
                    body.Blocks(solution) || body.Blocks(liveRay)))) return true;
            }
            // Never approximate the shooter's own torso by the stance fallback.
            // A shoulder/root substitute is inside a character by design.
            // A detached cosmetic socket, or the fallback weapon root, is not
            // independent evidence of a round originating inside the shooter.
            if (final && heading.sqrMagnitude > .5f && (port - muzzle).sqrMagnitude <= .01f &&
                (port - root).sqrMagnitude > .0225f && m.BotOwner?.Fireport != null)
            {
                var body = new FriendlyBody501(m.Player, m.Player.Position);
                if (body.ActualTorso && ((port - body.Rib).sqrMagnitude < .14f * .14f ||
                    liveRay.Contains(body.Rib, .19f))) return true;
            }
            return false;
        }

        // The planner sees a late veto only as a request for another live
        // check. TryDirectPoint itself stays free to advance the aim solver.
        // No negative result persists across frames once the line opens.
        private static bool RecheckTeamLane501(EchelonMemberState m, EnemyInfo target, Vector3 point)
        {
            if (m.LastTeamLaneVeto501 == null || !Gfl2Ref.Same(m.LastTeamLaneVeto501, target)) return false;
            if (CurrentTeamLaneBlocked501(m, point)) return true;
            m.LastTeamLaneVeto501 = null;
            return false;
        }

        private static bool CurrentTeamLaneBlocked501(EchelonMemberState m, Vector3 point)
        {
            var bot = m.BotOwner;
            var port = FireOrigin(bot);
            var root = bot.GetPlayer?.PlayerBones?.WeaponRoot;
            var aim = bot.AimingManager?.CurrentAiming;
            bool ready = aim?.IsReady == true && AtContact(aim.RealTargetPoint, point);
            var real = ready ? aim.RealTargetPoint : point;
            var end = ready ? aim.EndTargetPoint : default;
            return TeamLaneBlocked501(m, port, point, root != null ? root.position : port, real,
                ValidBearing(end) ? ClampEndpointToTargetPlane(port, real, end) : real, true);
        }

        private static bool NativeTeamLaneBlocked501(EchelonMemberState m, EnemyInfo target)
        {
            // Never select or replace a native target. Suppression uses its
            // own point, not an unrelated or stale Memory.GoalEnemy.
            var bot = m.BotOwner;
            var aim = bot?.AimingManager?.CurrentAiming;
            if (aim == null || m.Player == null) return false;
            bool suppression = m.CombatOrder == EchelonCombatOrderType.SuppressPoint && Time.time < m.CombatOrderUntil;
            if (!suppression && target == null) return false;
            var point = aim.RealTargetPoint;
            if (!ValidBearing(point))
            {
                if (suppression || !target.IsVisible || !ValidBearing(target.CurrPosition)) return false;
                point = target.CurrPosition + Vector3.up * 1.25f;
            }
            if (!CurrentTeamLaneBlocked501(m, point)) return false;
            if (!suppression) CloseTeamLane501(m, target);
            ReleaseTeamTrigger501(m);
            return true;
        }

        // Accepted and physically pressed are different native states. Cancel
        // a pending semi-auto press as well as an active automatic burst.
        private static void ReleaseTeamTrigger501(EchelonMemberState member)
        {
            try
            {
                var hands = Gfl2Cast.As<Player.FirearmController>(member.Player?.HandsController);
                if (hands != null && hands.IsTriggerPressed) hands.SetTriggerPressed(false);
            }
            catch { } // Native EndShoot already ran, hands can switch during it.
        }

        private static void CloseTeamLane501(EchelonMemberState member, EnemyInfo target)
        {
            // Feed the ordinary role-specific blocked-lane planner this frame.
            // Never set native visibility or wait out a timer when the ally leaves.
            if (Gfl2Ref.Same(member.PrimaryLane.Target, target)) member.PrimaryLane.Clear = false;
            if (Gfl2Ref.Same(member.AlternateLane.Target, target)) member.AlternateLane.Clear = false;
            member.LastTeamLaneVeto501 = target;
            member.CqbSightStartTime = -1f;
            EchelonContactStats.Note(member, "ally");
        }
    }
}
