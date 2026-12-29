using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private static bool EndPursuit(EchelonMemberState m)
        {
            m.PursuedEnemy = null;
            m.ReturningFromPursuit = false;
            m.NextPursuitReturnAt = 0f;
            if (m.PursuitMove.Active || m.PursuitMove.Exhausted) StopCombatPursuitMove(m);
            return false;
        }

        // Keep shooting while returning to the formation. Never derive this route
        // from the enemy position, even when the order is focus fire.
        private static bool ReturnDuringContact(EchelonMemberState m, float distanceSq, float now)
        {
            if (m.PursuitMove.Active || m.PursuitMove.Exhausted) StopCombatPursuitMove(m);
            if (!m.ReturningFromPursuit)
            {
                m.ReturningFromPursuit = true;
                m.NextPursuitReturnAt = 0f;
                EchelonContactStats.Note(m, "pursuitReturn");
            }
            if (now >= m.NextPursuitReturnAt)
            {
                m.NextPursuitReturnAt = now + .45f;
                var here = m.Player.Position;
                var leader = m.Commander.Position;
                var goal = distanceSq > 14f * 14f ? FollowRunTarget(leader, here) : ComputeFormationPoint(m);
                if ((goal - here).sqrMagnitude > .5f * .5f && (goal - leader).sqrMagnitude < distanceSq)
                    IssueReliableBotMove(m.BotOwner, goal, slowAtEnd: true);
            }
            return true;
        }

        internal static bool TickCommittedPursuit(EchelonMemberState m)
        {
            if (m == null) return false;
            var b = m.BotOwner;
            float now = Time.time;
            if (b == null || m.Player == null || m.Commander == null || !m.IsAlive || m.IsDowned ||
                m.Order != EchelonOrder.Follow || m.Lock != EchelonLock.None || m.HasUrgentRescueTask ||
                m.UrgentRegroupUntil > now || m.HoldFire || b.Medecine?.Using == true)
                return EndPursuit(m);

            var role = RoleOf(m);
            if (m.PursuedCommand != m.CommandIssuedTime || m.PursuitRole != role)
            {
                EndPursuit(m);
                m.PursuedCommand = m.CommandIssuedTime;
                m.PursuitRole = role;
                m.PursuitRest = 0f;
            }
            // Blade movement has its own contact, strike and cancellation rules.
            // Calling CanInterruptFollow first would reject a blade mid-charge.
            if (role == EchelonRole.Melee) return DemoMelee.TryFollowPursuit(m);
            bool focus = m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil;
            if (!CanInterruptFollow(m, true, focus)) return EndPursuit(m);

            float dist = (m.Player.Position - m.Commander.Position).sqrMagnitude;
            if (!(dist < float.MaxValue)) return EndPursuit(m);
            bool Valid(EnemyInfo t) => t?.Person?.HealthController?.IsAlive == true &&
                !IsPlayerDowned(t.Person) && !IsForbiddenNeutralTarget(t.Person) &&
                b.BotsGroup?.IsAlly(t.Person) != true && RegisteredContact(m, t) && !LostMarkedHostility(m, t) &&
                (role != EchelonRole.Sniper || t.Distance <= 100f ||
                    (now < commanderAlertUntil && Gfl2Ref.Same(t.Person, commanderAttacker)));

            var target = m.PursuedEnemy;
            if (!Valid(target)) target = null;
            var attacker = now < commanderAlertUntil ? CommanderTrackTarget(m) : null;
            if (!Valid(attacker)) attacker = null;
            if (focus && m.FocusTargetPlayer != null)
            {
                if (b.EnemiesController?.EnemyInfos?.TryGetValue(m.FocusTargetPlayer, out var mark) != true ||
                    !Valid(mark)) return EndPursuit(m);
                target = attacker != null && !HasDirectLane(m, mark) && HasDirectLane(m, attacker) ? attacker : mark;
            }
            else
            {
                if (attacker != null) target = attacker;
                if (target?.IsVisible != true)
                {
                    var goal = b.Memory?.GoalEnemy;
                    if (goal?.IsVisible == true && Valid(goal)) target = goal;
                    else if (m.TrackingEnemy?.IsVisible == true && Valid(m.TrackingEnemy)) target = m.TrackingEnemy;
                }
            }
            if (target == null) return EndPursuit(m);

            bool lane = target.IsVisible && HasDirectLane(m, target);
            if (!lane && now >= m.NextAlternateScan)
            {
                // A nearby clear threat can interrupt an obstructed contact.
                // Keep the explicit mark intact so the shot can resume.
                m.NextAlternateScan = now + .12f;
                var nearby = FindDirectAlternative(m, 10f);
                if (Valid(nearby) && HasDirectLane(m, nearby))
                {
                    target = nearby;
                    lane = true;
                }
            }
            bool fresh = !Gfl2Ref.Same(target, m.PursuedEnemy);
            if (!target.IsVisible && (fresh || role != EchelonRole.Vanguard))
            {
                if (m.PursuedEnemy != null && Gfl2Ref.Same(m.TrackingEnemy, m.PursuedEnemy))
                    StopEngagementBurst(m, b);
                return EndPursuit(m);
            }
            if (now < m.PursuitRest && !lane && !m.ReturningFromPursuit) return EndPursuit(m);
            if (fresh)
            {
                StopCombatPursuitMove(m);
                m.PursuedEnemy = target;
                EnsureEchelonMovementAuthority(b);
                if (!m.ReturningFromPursuit) StopCommandMovement(b);
                b.Sprint(false, false);
            }

            m.CombatMovementFrame = -2;
            float radius = CombatPursuitRadius(role);
            bool support = radius <= 0f;
            float limit = support ? 6f : radius;
            float back = support || role == EchelonRole.Defender ? 5f : 10f;
            bool returning = dist >= limit * limit || (m.ReturningFromPursuit && dist > back * back);
            if (m.ReturningFromPursuit && !returning)
            {
                StopCommandMovement(b);
                m.ReturningFromPursuit = false;
                m.NextPursuitReturnAt = 0f;
            }
            if (target.IsVisible)
            {
                m.PursuedAt = target.CurrPosition;
                m.PursuedSeenAt = now;
                // Observe and fire independently of the authority to walk.
                bool answering = attacker != null && Gfl2Ref.Same(target, attacker);
                if (answering) m.CommanderResponseFrame = Time.frameCount;
                if (m.AimPostureFrame != Time.frameCount)
                    TickSelectedTarget(m, target, now < commanderAlertUntil, answering);
            }
            else
            {
                if (m.TrackingEnemy != null) StopEngagementBurst(m, b);
                if (now - m.PursuedSeenAt > 10f)
                {
                    m.PursuitRest = now + 2f;
                    return EndPursuit(m);
                }
            }

            if (returning) return ReturnDuringContact(m, dist, now);
            m.LeashRecallActive = false;
            bool screen = role == EchelonRole.Defender && !DefenderOnThreatSide(m, m.PursuedAt);
            if (support || (lane && !screen) || now < m.PursuitRest)
            {
                if (m.PursuitMove.Active) StopCombatPursuitMove(m);
                if (support && fresh) EchelonContactStats.Note(m, "support");
                return true;
            }
            bool hadRoute = m.PursuitMove.HasRoute;
            bool walking = TryPursueCombat(m, m.PursuedAt, target.IsVisible, now);
            if (!hadRoute && m.PursuitMove.HasRoute)
                EchelonContactStats.Note(m, role == EchelonRole.Defender ? "screen" :
                    role == EchelonRole.Sniper ? "seekLane" : "advance");
            if (m.PursuitMove.Exhausted)
            {
                EchelonContactStats.Note(m, "pursuitStalled");
                m.PursuitRest = now + 2f;
                if (dist > back * back) return ReturnDuringContact(m, dist, now);
                StopCombatPursuitMove(m);
                return true;
            }
            return walking || lane;
        }
    }
}
