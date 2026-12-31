using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private static bool EndPursuit(EchelonMemberState m)
        {
            EchelonSquadBrain501.Release(m);
            m.PursuitTakeoverPending = false;
            m.PursuedEnemy = null;
            m.PursuedAt = default;
            m.PursuedSeenAt = float.NegativeInfinity;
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
            if (m.Cycle.Running && m.Cycle.Layer != EscortLayer501.None) return true;
            var b = m.BotOwner;
            float now = Time.time;
            if (b == null || m.Player == null || m.Commander == null || !m.IsAlive || m.IsDowned ||
                m.Order != EchelonOrder.Follow || m.Lock != EchelonLock.None || m.HasUrgentRescueTask ||
                m.UrgentRegroupUntil > now || m.HoldFire || m.IsBagOpenByCommander ||
                m.TacticalAction != EchelonTacticalActionType.None || b.Medecine?.Using == true)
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
            if (role == EchelonRole.Melee)
            {
                if (!DemoMelee.TryFollowPursuit(m)) return false;
                if (m.Cycle.Running) m.Cycle.Take(EscortLayer501.Melee);
                return true;
            }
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
                    else if (target != null && !focus && now >= commanderAlertUntil &&
                        m.CombatOrder == EchelonCombatOrderType.None && !m.ReturnFire && !m.HasSniperPriorityZone &&
                        (m.TrackingEnemy != null || now >= m.NextAlternateScan ||
                            (now < m.Mind.InspectedUntil && m.Mind.Inspected?.IsVisible == true)))
                    {
                        // The native goal may still point at the old, hidden actor.
                        // Check personal sight before committing to its last position.
                        // A fresh inspection extends range for that exact record only.
                        m.NextAlternateScan = now + .12f;
                        var contacts = b.EnemiesController?.EnemyInfos;
                        var group = b.BotsGroup;
                        if (contacts != null && group != null)
                        {
                            float sightRange = role == EchelonRole.Vanguard ? 65f : 45f;
                            EnemyInfo nearest = null, clear = null;
                            foreach (var pair in contacts)
                            {
                                var candidate = pair.Value;
                                if (candidate?.IsVisible != true) continue;
                                float distance = candidate.Distance;
                                bool inspected = now < m.Mind.InspectedUntil && Gfl2Ref.Same(m.Mind.Inspected, candidate);
                                if (!(distance >= 0f && distance <= (inspected ? 100f : sightRange)) ||
                                    (clear != null && distance >= clear.Distance) ||
                                    !Gfl2Ref.Same(candidate.Person, pair.Key) || !Valid(candidate) ||
                                    !group.IsEnemy(candidate.Person)) continue;
                                if (nearest == null || distance < nearest.Distance) nearest = candidate;
                                if (HasDirectLane(m, candidate)) clear = candidate;
                            }
                            // A visible contact without a safe lane may take a
                            // position. It still needs the normal firing checks.
                            target = clear ?? nearest ?? target;
                        }
                    }
                }
            }
            if (target == null) return EndPursuit(m);

            bool lane = target.IsVisible && HasDirectLane(m, target);
            // A refusal can reopen selection. Unknown flight time and the
            // normal interval between aimed shots are not signs of failure.
            // A blocked priority target is reconsidered every frame. Keep
            // the safe alternative through the scan interval, not just on the
            // scan tick. Never retain it past lost sight or a reopened lane.
            if (!lane && now < m.NextAlternateScan && !Gfl2Ref.Same(m.PursuedEnemy, target) &&
                m.PursuedEnemy?.IsVisible == true && m.PursuedEnemy.Distance <= 10f &&
                Valid(m.PursuedEnemy) && HasDirectLane(m, m.PursuedEnemy))
            {
                target = m.PursuedEnemy;
                lane = true;
            }
            bool ordinary = !focus && attacker == null;
            bool refused = ordinary && m.Feedback.RepeatedRefusal(now) && m.Feedback.BelongsTo(target.Person);
            if (now >= m.NextAlternateScan && (!lane || (ordinary && (refused || target.Distance > 10f))))
            {
                m.NextAlternateScan = now + (lane && !refused ? .24f : .12f);
                var nearby = FindDirectAlternative(m, refused && lane ? 24f : 10f);
                if (!Gfl2Ref.Same(nearby, target) && Valid(nearby) && HasDirectLane(m, nearby))
                {
                    EchelonContactStats.Note(m, refused ? "recheckRefused" : "nearOverride");
                    target = nearby;
                    lane = true;
                }
            }
            bool fresh = !Gfl2Ref.Same(target, m.PursuedEnemy);
            // A personal observation can flicker at a doorway. Drop fire
            // immediately, but don't cancel a vetted screen, lateral step or
            // rally and then restart it on the next frame. No new movement
            // toward a hidden player, sight refresh or held trigger here.
            if (!target.IsVisible && !fresh && !focus && now >= commanderAlertUntil &&
                role is EchelonRole.Defender or EchelonRole.Sniper or EchelonRole.Medic &&
                !m.PursuitMove.Exhausted && !m.Feedback.NeedsRepath &&
                m.Cycle.SquadId != 0 && !m.Cycle.Invalidated &&
                now >= m.PursuedSeenAt && now - m.PursuedSeenAt <= (m.PursuitMove.HasRoute ? .75f : .65f) &&
                EchelonSquadBrain501.OwnsObservation(m, m.Cycle.SquadId, target.Person.ProfileId, now))
            {
                if (m.Cycle.Running && !m.Cycle.Take(EscortLayer501.Pursuit)) return true;
                if (m.TrackingEnemy != null)
                {
                    StopEngagementBurst(m, b);
                    EchelonContactStats.Note(m, "briefSightLoss");
                }
                float bound = role == EchelonRole.Medic ? 6f : CombatPursuitRadius(role);
                if (dist >= bound * bound || m.ReturningFromPursuit)
                    return ReturnDuringContact(m, dist, now);
                return true;
            }
            // The vanguard's normal last-sighting search must not take
            // movement away from a fresh commander report.
            if (!target.IsVisible && !focus && now < commanderAlertUntil &&
                PrioritizeCommanderFire(m)) return EndPursuit(m);
            if (!target.IsVisible && (fresh || role != EchelonRole.Vanguard))
            {
                if (m.PursuedEnemy != null && Gfl2Ref.Same(m.TrackingEnemy, m.PursuedEnemy))
                    StopEngagementBurst(m, b);
                return EndPursuit(m);
            }
            if (now < m.PursuitRest && !lane && !m.ReturningFromPursuit) return EndPursuit(m);
            // Reject stale memory before taking movement from the current owner.
            if (!target.IsVisible && !(m.PursuedSeenAt <= now && now - m.PursuedSeenAt <= 10f))
            {
                if (m.TrackingEnemy != null) StopEngagementBurst(m, b);
                m.PursuitRest = now + 2f;
                return EndPursuit(m);
            }
            float radius = CombatPursuitRadius(role);
            bool support = radius <= 0f;
            float limit = support ? 6f : radius;
            float back = support || role == EchelonRole.Defender ? 5f : 10f;
            bool returning = dist >= limit * limit || (m.ReturningFromPursuit && dist > back * back);
            Vector3 observed = target.IsVisible ? target.CurrPosition : m.PursuedAt;
            bool answering = attacker != null && Gfl2Ref.Same(target, attacker);
            bool screen = role == EchelonRole.Defender && !DefenderOnThreatSide(m, observed);
            var plan = EchelonSquadBrain501.Plan(m, role, target.Person.ProfileId, now, target.IsVisible,
                lane, returning, screen, now < m.PursuitRest || ReloadingInCover(b), answering, m.PursuedSeenAt);
            if (plan.Id == 0) return EndPursuit(m);
            if (m.Cycle.Running && !m.Cycle.Take(EscortLayer501.Pursuit)) return true;
            // Only a committed plan may replace a live movement order.
            if (fresh)
            {
                StopCombatPursuitMove(m);
                m.PursuedEnemy = target;
                m.PursuitTakeoverPending = true;
            }
            // Finish this handoff even when the open door reveals a clear lane
            // or the current role never chases. A changed order clears the flag.
            if (m.PursuitTakeoverPending && b.DoorOpener?.Interacting != true)
            {
                EnsureEchelonMovementAuthority(b);
                if (!m.ReturningFromPursuit) StopCommandMovement(b);
                b.Sprint(false, false);
                m.PursuitTakeoverPending = false;
            }

            m.CombatMovementFrame = -2;
            if (m.ReturningFromPursuit && !returning)
            {
                StopCommandMovement(b);
                m.ReturningFromPursuit = false;
                m.NextPursuitReturnAt = 0f;
            }
            if (target.IsVisible)
            {
                m.PursuedAt = observed;
                m.PursuedSeenAt = now;
            }
            else if (m.TrackingEnemy != null) StopEngagementBurst(m, b);
            m.Cycle.Bind(plan.Id, target.Person);
            // A rally or a held post can still take a verified shot. A shared
            // assignment by itself never provides personal visibility.
            if (target.IsVisible)
            {
                if (answering)
                {
                    // A visible shooter may be owned by Pursuit throughout the
                    // turn interval. Transfer evidence, never its active route.
                    m.CommanderResponseFrame = Time.frameCount;
                    m.ObservedReport501 = commanderResponseId;
                    m.ReportOrder501 = m.CommandIssuedTime;
                }
                if (m.AimPostureFrame != Time.frameCount)
                    TickSelectedTarget(m, target, now < commanderAlertUntil, answering);
            }

            if (plan.ShouldReturn) return ReturnDuringContact(m, dist, now);
            m.LeashRecallActive = false;
            if (!plan.ShouldMove)
            {
                if (m.PursuitMove.Active)
                {
                    if (lane && m.PursuitMove.HasRoute) EchelonContactStats.Note(m, "laneOpened");
                    StopCombatPursuitMove(m);
                }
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
            // Rejected navigation is a result of this action, not permission
            // for a second combat layer to drive the seat in the same update.
            return walking || lane || m.Cycle.Running || m.AimPostureFrame == Time.frameCount;
        }
    }
}
