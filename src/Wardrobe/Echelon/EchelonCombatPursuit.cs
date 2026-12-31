using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    internal struct FollowCombatStep
    {
        internal string Target;
        internal Vector3 Goal;
        internal float Expires, NextPlan;
        internal bool Issued;
        internal bool Active => Expires > 0f;
    }

    public static partial class EchelonRuntime
    {
        // Both the 4.1.6 BigBrain layer and the fallback recall at 20 m (14 m
        // when moving fast). Never expand that leash to match the 5.0 patrol radius.
        private static bool CombatStepAllowed(EchelonMemberState m, float now)
        {
            var bot = m.BotOwner;
            if (m.Order != EchelonOrder.Follow || m.Lock != EchelonLock.None || m.HoldFire || m.ReturnFire ||
                m.LeashRecallActive || m.AssaultPerimeterRecallActive || m.UrgentRegroupUntil > now ||
                m.IsDowned || !m.IsAlive || m.HasUrgentRescueTask || IsCommanderDowned || m.Commander == null ||
                m.IsBagOpenByCommander || m.MedicRequestedUntil > now || m.MeleeChargeUntil > now ||
                m.TacticalAction != EchelonTacticalActionType.None || m.CombatOrder != EchelonCombatOrderType.None ||
                m.HasSniperPriorityZone || bot?.Mover == null || bot.Medecine?.Using == true ||
                // 4.1.6 sets IsReady before the weapon slot exists. The manager's Reload getter dereferences it.
                bot.WeaponManager?._currentWeaponInfo?.Reload?.Reloading != false || bot.DoorOpener?.Interacting == true ||
                bot.Memory?.IsUnderFire != false || m.Commander.Physical?.Sprinting == true) return false;
            var velocity = m.Commander.Velocity;
            if (velocity.x * velocity.x + velocity.z * velocity.z > 5f) return false;
            var enemy = bot.Memory.GoalEnemy;
            if (enemy == null || !enemy.IsVisible || enemy.Person?.HealthController?.IsAlive != true ||
                string.IsNullOrEmpty(enemy.Person.ProfileId) || IsForbiddenNeutralTarget(enemy.Person)) return false;

            var role = RoleOf(m);
            if (role != EchelonRole.Vanguard && role != EchelonRole.Sniper && role != EchelonRole.Defender)
                return false;
            float radius = role == EchelonRole.Defender ? 10f : 19f;
            return (m.Player.Position - m.Commander.Position).sqrMagnitude < radius * radius &&
                enemy.Distance > 8f && enemy.Distance <= (role == EchelonRole.Vanguard ? 32f : 26f) &&
                !IsMemberBusyWithGrenade(m);
        }

        private static bool ContinueCombatStep(EchelonMemberState m, float now)
        {
            var step = m.CombatStep;
            if (now >= step.Expires || !CombatStepAllowed(m, now) ||
                m.BotOwner.Memory.GoalEnemy.Person.ProfileId != step.Target) return false;
            return (step.Goal - m.Commander.Position).sqrMagnitude < 19f * 19f &&
                (step.Goal - m.Player.Position).sqrMagnitude > 1.1f * 1.1f &&
                (!step.Issued || HasAssaultPath(m.BotOwner.Mover, step.Goal));
        }

        private static void EndCombatStep(EchelonMemberState m)
        {
            if (!m.CombatStep.Active) return;
            m.CombatStep.Expires = 0f;
            // An intervening rescue or order can already own the mover.
            if (m.CombatStep.Issued && HasAssaultPath(m.BotOwner?.Mover, m.CombatStep.Goal))
                m.BotOwner.Mover.Stop();
        }

        private static bool PlanCombatStep(EchelonMemberState m, float now)
        {
            if (now < m.CombatStep.NextPlan || !CombatStepAllowed(m, now)) return false;
            m.CombatStep.NextPlan = now + 1f;
            if (EchelonSainBridge.HasComponent(m.BotOwner)) return false;

            var enemy = m.BotOwner.Memory.GoalEnemy;
            var role = RoleOf(m);
            var here = m.Player.Position;
            var leader = m.Commander.Position;
            var observed = enemy.CurrPosition;
            var forward = observed - (role == EchelonRole.Defender ? leader : here);
            forward.y = 0f;
            if (!(forward.sqrMagnitude > 6f * 6f && forward.sqrMagnitude < float.MaxValue)) return false;
            forward.Normalize();
            var side = Vector3.Cross(Vector3.up, forward);
            float offset = Vector3.Dot(here - leader, side);
            if (offset < -.1f || (Mathf.Abs(offset) <= .1f && m.Seat % 2 != 0)) side = -side;

            Vector3 raw;
            if (role == EchelonRole.Defender)
            {
                if (Vector3.Dot(here - leader, forward) >= 1.6f && Mathf.Abs(offset) >= 1.3f &&
                    (here - leader).sqrMagnitude <= 5.4f * 5.4f) return false;
                raw = leader + forward * 2.8f + side * 2.6f;
            }
            else if (role == EchelonRole.Sniper)
            {
                // One lateral step per target, never drift forward or displace a clear shot.
                if ((enemy.CanShoot && !(m.FriendlyBlocked && m.CqbSightEnemyId == enemy.Person.ProfileId)) ||
                    m.CombatStep.Target == enemy.Person.ProfileId || enemy.Distance <= 12f) return false;
                raw = here + side * 2.8f;
            }
            else
            {
                if (enemy.Distance <= 12f) return false;
                raw = here + forward * 4f + side * .8f;
            }

            // Validate from the actual walker rather than from the commander.
            // No formation fallback to the player's feet when a step is blocked.
            if (!IsCandidateSafeAndReachable(here, raw, .65f, 1.1f, out var goal) ||
                NavMesh.Raycast(here, goal, out _, NavMesh.AllAreas) ||
                (goal - here).sqrMagnitude <= 1.3f * 1.3f ||
                (goal - leader).sqrMagnitude > 17f * 17f ||
                IsPointInsideFrontFiringCone(leader, m.Commander.LookDirection, goal, 6.5f, 36f) ||
                ObstructsStep(here, goal, observed, leader) ||
                Physics.Linecast(goal + Vector3.up * 1.35f, observed + Vector3.up * 1.25f,
                    EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore)) return false;

            foreach (var other in activeList)
            {
                if (other == null || other == m || !other.IsAlive) continue;
                if (ObstructsStep(here, goal, observed, other.Player.Position) ||
                    (other.CombatStep.Active && (other.CombatStep.Goal - goal).sqrMagnitude < 1.5f * 1.5f))
                    return false;
            }
            m.CombatStep = new FollowCombatStep
            {
                Target = enemy.Person.ProfileId, Goal = goal, Expires = now + 2.75f, NextPlan = now + 4f
            };
            return true;
        }

        private static bool ObstructsStep(Vector3 here, Vector3 goal, Vector3 enemy, Vector3 ally)
        {
            var walk = goal - here;
            var shot = enemy - goal;
            var nearest = here + walk * Mathf.Clamp01(Vector3.Dot(ally - here, walk) / walk.sqrMagnitude);
            if ((nearest - ally).sqrMagnitude < 1.2f * 1.2f || shot.sqrMagnitude < 2f * 2f) return true;
            var onLane = goal + shot * Mathf.Clamp01(Vector3.Dot(ally - goal, shot) / shot.sqrMagnitude);
            return (onLane - ally).sqrMagnitude < .8f * .8f;
        }
    }
}
