using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    internal struct FollowCombatStep
    {
        internal string Target;
        internal Vector3 Goal, Leader;
        internal float Expires, NextPlan;
        internal bool Issued, Search;
        internal long Receipt, Plan;
        internal float IssuedAt;
        internal bool Active => Expires > 0f;
    }

    public static partial class EchelonRuntime
    {
        internal static float CombatPursuitRadius(EchelonRole role) =>
            role == EchelonRole.Vanguard ? 50f : role == EchelonRole.Sniper ? 30f :
            role == EchelonRole.Defender ? 10f : 0f;

        internal static float SearchRadius416(EchelonRole role) =>
            role == EchelonRole.Vanguard ? 30f : role == EchelonRole.Melee ? 22f :
            role == EchelonRole.Defender ? 6f : role == EchelonRole.Sniper ? 10f : 0f;

        private static float FollowLimit416(EchelonMemberState m, bool fast, bool assigned)
        {
            float normal = fast ? 14f : 20f;
            if (!assigned || m.LeashRecallActive || m.HoldFire || m.ReturnFire) return normal;
            var intent = m.Intent;
            if (intent.Search) return Mathf.Max(normal, SearchRadius416(RoleOf(m)));
            if (intent.Contact == null || intent.Plan.Id == 0 || intent.Plan.Task == SquadTask416.Hold ||
                !PersonalContact416(m, intent.Contact)) return normal;
            // A visible target alone must not leave a stationary follower 50 m
            // behind the commander. Extend only for a submitted, matching advance.
            var step = m.CombatStep;
            if (!step.Issued || step.Search || step.Plan != intent.Plan.Id ||
                step.Target != intent.Contact.Person.ProfileId || m.Feedback.NeedsRepath ||
                !step.Active && ((m.Player.Position - step.Goal).sqrMagnitude > 2.25f ||
                    (m.Commander.Position - step.Leader).sqrMagnitude > 25f)) return normal;
            return Mathf.Max(normal, CombatPursuitRadius(RoleOf(m)));
        }

        private static void UpdateSearch416(EchelonMemberState m, float now)
        {
            var s = m.Intent;
            var role = RoleOf(m);
            float radius = SearchRadius416(role);
            if (s.Source == null || now >= s.ClueUntil || s.ClueAt < m.CommandIssuedTime ||
                s.Search && (now >= s.SearchUntil || s.SearchTurns >= 3 && !m.CombatStep.Active) ||
                !Hostile416(m, s.Source))
            {
                s.ForgetClue();
                return;
            }
            var velocity = m.Commander.Velocity;
            // The start radius must fit the role's leash. Otherwise a defender
            // 6-12 m away enters search on every other tick and never takes a step.
            float limit = s.Search ? radius : Mathf.Min(12f, radius);
            if (radius <= 0f || m.ReturnFire || m.BotOwner.Memory?.IsUnderFire == true ||
                m.Commander.Physical?.Sprinting == true || velocity.x * velocity.x + velocity.z * velocity.z > .36f ||
                (m.Player.Position - m.Commander.Position).sqrMagnitude > limit * limit ||
                m.BotOwner.ShootData?.Shooting == true || now - m.LastCombatEngageTime < .4f)
            {
                s.Search = false;
                return;
            }
            if (s.Search) return;
            // Only one forward scout per clue. Reserve the second angle for a
            // different role and keep at least one duplicate with the leader.
            foreach (var other in activeList)
            {
                if (other == m || other.IsDowned || !other.IsAlive || other.HasUrgentRescueTask ||
                    !other.Intent.Search || now >= other.Intent.SearchUntil ||
                    (!ReferenceEquals(other.Intent.Source, s.Source) &&
                     (s.Clue - other.Intent.Clue).sqrMagnitude > 16f)) continue;
                var peer = RoleOf(other);
                if (peer == role || ((peer == EchelonRole.Vanguard || peer == EchelonRole.Melee) &&
                    (role == EchelonRole.Vanguard || role == EchelonRole.Melee))) return;
            }
            s.Search = true;
            s.SearchUntil = Mathf.Min(now + 5f, s.ClueUntil);
            if (s.NextSearch < now) s.NextSearch = now;
        }

        private static bool CombatStepAllowed(EchelonMemberState m, float now)
        {
            if (!FreeFollow416(m, now) || m.ReturnFire || m.LeashRecallActive || m.AssaultPerimeterRecallActive ||
                m.BotOwner.DoorOpener?.Interacting == true) return false;
            var intent = m.Intent;
            if (intent.Search) return intent.Source != null && now < intent.SearchUntil &&
                now < intent.ClueUntil && Hostile416(m, intent.Source);
            var target = intent.Contact;
            return CombatPursuitRadius(RoleOf(m)) > 0f && PersonalContact416(m, target) &&
                m.BotOwner.WeaponManager?._currentWeaponInfo?.Reload?.Reloading == false &&
                target.Distance > 5f && ReferenceEquals(m.BotOwner.Memory?.GoalEnemy, target);
        }

        private static bool ContinueCombatStep(EchelonMemberState m, float now)
        {
            var step = m.CombatStep;
            var s = m.Intent;
            if (!step.Active || now >= step.Expires || step.Plan != s.Plan.Id || s.Search != step.Search ||
                !CombatStepAllowed(m, now) || step.Target != (s.Search ? s.Source.ProfileId : s.Contact.Person.ProfileId))
                return false;
            float radius = s.Search ? SearchRadius416(RoleOf(m)) : CombatPursuitRadius(RoleOf(m));
            if ((step.Goal - m.Commander.Position).sqrMagnitude > radius * radius ||
                (step.Goal - m.Player.Position).sqrMagnitude <= 1.15f * 1.15f) return false;
            if (!step.Issued) return true;
            if (m.Feedback.MoveId != step.Receipt) return false;
            m.Feedback.ObserveMove(step.Receipt, m.Player.Position, now);
            if (m.Feedback.NeedsRepath || now - step.IssuedAt > .35f && !HasAssaultPath(m.BotOwner.Mover, step.Goal))
            {
                EchelonSquadBrain416.Report(m, step.Plan, now, false, true);
                m.CombatStep.NextPlan = now + .45f;
                return false;
            }
            return true;
        }

        private static void EndCombatStep(EchelonMemberState m)
        {
            var step = m.CombatStep;
            if (!step.Active) return;
            m.CombatStep.Expires = 0f;
            if (step.Issued && step.Receipt == m.Feedback.MoveId)
            {
                try { if (HasAssaultPath(m.BotOwner?.Mover, step.Goal)) m.BotOwner.Mover.Stop(); }
                catch { } // The player or native mover may already be disposed.
                m.Feedback.StopMove();
            }
            m.NextMoveCommandTime = 0f;
            if (step.Search) m.Intent.NextSearch = Time.time + .45f;
        }

        private static bool PlanCombatStep(EchelonMemberState m, float now)
        {
            var s = m.Intent;
            if (now < m.CombatStep.NextPlan || !CombatStepAllowed(m, now) || s.Search && now < s.NextSearch) return false;
            m.CombatStep.NextPlan = now + .55f;
            var role = RoleOf(m);
            var here = m.Player.Position;
            var leader = m.Commander.Position;
            var contact = s.Contact;
            var observed = s.Search ? s.Clue : contact.CurrPosition + Vector3.up * 1.25f;
            float radius = s.Search ? SearchRadius416(role) : CombatPursuitRadius(role);
            var forward = observed - (role == EchelonRole.Defender ? leader : here);
            forward.y = 0f;
            if (!(forward.sqrMagnitude > 1f && forward.sqrMagnitude < float.MaxValue)) return false;
            float distance = forward.magnitude;
            forward.Normalize();
            var side = Vector3.Cross(Vector3.up, forward) * EchelonSquadBrain416.SideFor(m, now, s.SearchTurns);
            float rank = EchelonSquadBrain416.OffsetFor(m, now);
            bool guard = role == EchelonRole.Defender;
            if (!s.Search)
            {
                if (guard)
                {
                    float depth = Vector3.Dot(here - leader, forward);
                    float lateral = Mathf.Abs(Vector3.Dot(here - leader, side));
                    if (depth > 1.65f && depth < 4.5f && lateral >= .85f && lateral <= 3.6f && !m.FriendlyBlocked)
                        return false;
                }
                else if (contact.CanShoot && !m.FriendlyBlocked &&
                    (role == EchelonRole.Sniper || distance < 18f || m.Feedback.RecentEffectiveHit(now))) return false;
            }

            float advance = s.Search ? Mathf.Clamp(distance - 3f, 0f, 8f) :
                role == EchelonRole.Vanguard && distance > 12f ? Mathf.Min(6f, distance - 9f) : 0f;
            Vector3 origin = guard ? leader : here;
            Vector3 center = origin + forward * (guard ? 2.8f : advance);
            float stride = (guard ? 2.6f : role == EchelonRole.Sniper ? 3.6f : 2.2f) + rank * 1.2f;
            float best = float.NegativeInfinity;
            Vector3 chosen = default;
            var flank = center + side * stride;
            bool hasCover = SainCover416(m.BotOwner, flank, out var cover);
            for (int i = 0; i < 5; i++)
            {
                if (i == 0 && !hasCover) continue;
                var raw = i == 0 ? cover : i == 1 ? flank : i == 2 ? center - side * stride :
                    here + side * (i == 3 ? 1.8f : -1.8f);
                var delta = raw - leader;
                if (delta.sqrMagnitude > (radius - .6f) * (radius - .6f))
                    raw = leader + delta.normalized * (radius - .6f);
                if (!IsCandidateSafeAndReachable(here, raw, .85f, 1.6f, out var goal) ||
                    (goal - here).sqrMagnitude < 1.3f * 1.3f || (goal - leader).sqrMagnitude > radius * radius ||
                    IsPointInsideFrontFiringCone(leader, m.Commander.LookDirection, goal, 6.5f, 36f) ||
                    IsOccupiedFollowSlot(m, goal, leader, now) || ObstructsStep(here, goal, observed, leader)) continue;
                bool blocked = false;
                foreach (var other in activeList)
                    if (other != m && other.IsAlive && ObstructsStep(here, goal, observed, other.Player.Position))
                    { blocked = true; break; }
                if (blocked) continue;
                var eye = goal + Vector3.up * 1.35f;
                bool clear = EchelonTacticalSight.Clear(eye, observed);
                bool peek = !clear && (EchelonTacticalSight.Clear(eye + side * .55f, observed) ||
                    EchelonTacticalSight.Clear(eye - side * .55f, observed));
                if (!clear && !peek && !s.Search && !guard) continue;
                bool lowCover = !EchelonTacticalSight.Clear(goal + Vector3.up * .65f, observed);
                float score = (clear ? 8f : peek ? 4f : 0f) + (lowCover ? 2f : 0f) +
                    (i == 0 ? .8f : i == 1 ? .5f : 0f) - .16f * Vector3.Distance(goal, observed);
                if (score <= best) continue;
                best = score;
                chosen = goal;
            }
            if (s.Search) s.SearchTurns++;
            if (!ValidPoint416(chosen))
            {
                EchelonSquadBrain416.Report(m, s.Plan.Id, now, false, true);
                return false;
            }
            m.CombatStep = new FollowCombatStep
            {
                Target = s.Search ? s.Source.ProfileId : contact.Person.ProfileId, Goal = chosen, Leader = leader,
                Search = s.Search, Plan = s.Plan.Id, Expires = now + 3.25f, NextPlan = now + .8f
            };
            return true;
        }

        private static bool ExecuteFollowPlan416(EchelonMemberState m, float now)
        {
            var s = m.Intent;
            if (!FreeFollow416(m, now) || m.LeashRecallActive || s.Frame != Time.frameCount ||
                !s.Search && (s.Contact == null || RoleOf(m) == EchelonRole.Melee || !PersonalContact416(m, s.Contact)))
                return false;
            var bot = m.BotOwner;
            var role = RoleOf(m);
            if (!s.Search && (role == EchelonRole.Medic || role == EchelonRole.Defender) &&
                (m.Player.Position - m.Commander.Position).sqrMagnitude > (role == EchelonRole.Medic ? 81f : 100f))
                return false; // Stay with the leader, shooting from normal formation when possible.
            if (m.CombatStep.Active && !ContinueCombatStep(m, now)) EndCombatStep(m);
            if (!m.CombatStep.Active) PlanCombatStep(m, now);
            if (m.CombatStep.Active)
            {
                if (!m.CombatStep.Issued)
                {
                    IssueReliableBotMove(bot, m.CombatStep.Goal, true);
                    m.CombatStep.Receipt = m.Feedback.MoveId;
                    m.CombatStep.IssuedAt = now;
                    m.CombatStep.Issued = true;
                    EchelonSquadBrain416.Report(m, s.Plan.Id, now, !m.Feedback.NeedsRepath, m.Feedback.NeedsRepath);
                }
            }
            else if (s.Search)
            {
                s.Search = false;
                return false;
            }
            else
            {
                bot.Sprint(false, false);
                bot.Mover?.Stop();
            }
            if (s.Search)
            {
                if (s.Source != null && bot.EnemiesController?.EnemyInfos != null &&
                    bot.EnemiesController.EnemyInfos.TryGetValue(s.Source, out var searchEnemy) &&
                    searchEnemy != null)
                {
                    SetGoalEnemyScoped416(bot.Memory, searchEnemy);
                }
                s.WatchFrame = Time.frameCount;
                bot.ShootData?.EndShoot();
                bot.Steering?.LookToPoint(s.Clue);
            }
            else TickEchelonCombatEngagement(m, m.CombatStep.Active);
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
