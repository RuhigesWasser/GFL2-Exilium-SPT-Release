using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        // The movement layer sees a snapshot, never a tracking marker. The only
        // contact reads below are identity, allegiance, lifetime and native sight.
        private static bool SearchPostReserved501(EchelonMemberState m, Vector3 goal, float now)
        {
            for (int i = 0; i < ActiveMembers.Count; ++i)
            {
                var other = ActiveMembers[i];
                if (other == null || !other.IsAlive || other.IsDowned ||
                    !Gfl2Ref.Same(other.Commander, m.Commander)) continue;
                ref var task = ref other.Mind.Search;
                if (!task.Started || !(task.Until > now && task.Since >= other.CommandIssuedTime)) continue;
                if (ReferenceEquals(m, other))
                {
                    if (task.Turn > 0 && task.LastPost.sqrMagnitude > .0001f &&
                        (task.LastPost - goal).sqrMagnitude < 1f) return true;
                    continue;
                }
                if (task.Ticket != 0 && task.Ticket == other.Feedback.MoveId &&
                    (task.Goal - goal).sqrMagnitude < 2.25f) return true;
            }
            return false;
        }

        private static bool FrontScout501(EchelonRole role) =>
            role == EchelonRole.Vanguard || role == EchelonRole.Melee;

        private static bool SectorClaimed501(EchelonMemberState m, EchelonRole role, object actor,
            Vector3 point, float now)
        {
            // One forward scout per report. Retain a guard and a distinct
            // shooting angle, even for a team made up of duplicate roles.
            for (int i = 0; i < ActiveMembers.Count; ++i)
            {
                var other = ActiveMembers[i];
                if (other == null || ReferenceEquals(other, m) || !other.IsAlive || other.IsDowned ||
                    other.HoldFire || other.HasUrgentRescueTask || other.Order != EchelonOrder.Follow ||
                    !Gfl2Ref.Same(other.Commander, m.Commander)) continue;
                ref var task = ref other.Mind.Search;
                if (!task.Started || now >= task.Until || task.Since < other.CommandIssuedTime ||
                    (!Gfl2Ref.Same(task.Actor, actor) && (task.Bearing - point).sqrMagnitude > 16f)) continue;
                var peer = RoleOf(other);
                if (peer == role || (FrontScout501(role) && FrontScout501(peer))) return true;
            }
            return false;
        }

        private static bool ListenNearby501(EchelonMemberState m, float now,
            out EchelonMind501.Investigation report)
        {
            report = default;
            // A report is only exchanged within a nearby group. It cannot be
            // relayed through a second listener or survive a new command.
            for (int i = 0; i < ActiveMembers.Count; ++i)
            {
                var other = ActiveMembers[i];
                if (other == null || !other.Mind.HasHearing || other.Mind.FromLeader || ReferenceEquals(other, m) ||
                    !Gfl2Ref.Same(other.Commander, m.Commander) || other.Player == null ||
                    !((other.Player.Position - m.Player.Position).sqrMagnitude <= 12f * 12f)) continue;
                if (!ReadNoise501(other, out var actor, out _, out var point, out float at, out float until, out var kind) ||
                    at < m.CommandIssuedTime || now - at > 1.25f || at <= report.Observed ||
                    !HeardHostile501(m, actor, out var local) || local?.IsVisible == true) continue;
                report.Actor = actor;
                report.Listener = other;
                report.Registered = local;
                report.Bearing = point;
                report.Observed = at;
                report.Until = until;
                report.Kind = kind;
            }
            return report.Actor != null;
        }

        private static bool NextClue501(EchelonMemberState m, float now, out EchelonMind501.Investigation report)
        {
            report = default;
            if (ReadNoise501(m, out var actor, out var personal, out var point, out var at, out var until, out var kind))
            {
                report.Actor = actor;
                report.Listener = m;
                report.Registered = personal;
                report.Bearing = point;
                report.Observed = at;
                report.Until = until;
                report.Kind = kind;
            }
            if (m.Mind.LastExposure(now, out var seen, out point, out at) && at >= report.Observed &&
                !seen.IsVisible && HeardHostile501(m, seen.Person, out var local) && Gfl2Ref.Same(seen, local))
            {
                report = new EchelonMind501.Investigation {
                    Actor = seen.Person, Registered = seen, Bearing = point, Observed = at, Until = at + 6f
                };
            }
            if (report.Actor == null && !ListenNearby501(m, now, out report)) return false;
            return report.Observed >= m.CommandIssuedTime && report.Observed <= now &&
                report.Until > now && ValidBearing(report.Bearing);
        }

        private static bool CanSearch501(EchelonMemberState m, float now, float radius)
        {
            var b = m.BotOwner;
            if (radius <= 0f || m.Order != EchelonOrder.Follow || m.Lock != EchelonLock.None ||
                m.HoldFire || m.ReturnFire || m.HasSniperPriorityZone || m.HasUrgentRescueTask ||
                m.LeashRecallActive || m.AssaultPerimeterRecallActive || m.UrgentRegroupUntil > now ||
                m.MedicRequestedUntil > now || m.MeleeChargeUntil > now || m.RejoiningInCombat ||
                m.CombatOrder != EchelonCombatOrderType.None || m.TacticalAction != EchelonTacticalActionType.None ||
                m.GrenadeBusyUntil > now || m.GrenadeAnimUntil > now || IsMemberThrowingGrenadeNow(m) ||
                LootSettledForCurrentRaid || !CanListen501(m, b) || b.Mover == null ||
                b.DoorOpener?.Interacting == true || b.Medecine?.Using == true || b.ShootData?.Shooting == true ||
                m.Commander == null || m.Player == null || ShouldWatchCommanderBearing(m)) return false;
            if (TravelOwnsAttention501(m, now) || now - m.LastCombatEngageTime < .4f ||
                (m.CueUntil > now && !m.Mind.Search.Started)) return false;
            // Hand a one-frame visibility flicker back to the combat solver.
            // An abandoned EnemyInfo alone must never hold off search forever.
            if (m.TrackingEnemy != null && unchecked((uint)(Time.frameCount - m.AimPostureFrame)) <= 1u)
                return false;
            return (m.Player.Position - m.Commander.Position).sqrMagnitude <= radius * radius;
        }

        private static void ReleaseSearchRoute501(EchelonMemberState m, ref EchelonMind501.Investigation task)
        {
            long ticket = task.Ticket;
            task.Ticket = 0;
            // Cycle.Open revokes the receipt before a change of fire policy
            // reaches this layer. A veto may stop the exact old route while
            // no replacement owns movement. Never stop a newer goal.
            bool revoked = m.Feedback.MoveId == 0 && m.Cycle.Invalidated &&
                m.Cycle.Layer == EscortLayer501.None && (m.HoldFire || m.ReturnFire);
            if (ticket == 0 || (ticket != m.Feedback.MoveId && !revoked)) return;
            if (HasAssaultPath(m.BotOwner?.Mover, task.Goal)) StopCommandMovement(m.BotOwner);
            if (m.Feedback.MoveId == ticket) m.Feedback.StopMove();
        }

        private static bool FinishSearch501(EchelonMemberState m, float now, string reason, string cause = null)
        {
            ref var task = ref m.Mind.Search;
            if (!task.Started) return false;
            ReleaseSearchRoute501(m, ref task);
            // Retire the snapshot even if there were no legal positions.
            float consumed = task.Observed;
            task = new EchelonMind501.Investigation { Observed = consumed, Rest = now + .28f };
            m.NextMoveCommandTime = m.NextFormationComputeTime = 0f;
            EchelonContactStats.Note(m, reason);
            if (cause != null) EchelonContactStats.Note(m, cause);
            return false;
        }

        // Higher layers are selected before searching. Do not stop or rewrite
        // their routes if a hand-off happened in this frame.
        internal static void CloseInterruptedSearch501(EchelonMemberState m)
        {
            if (!m.Mind.Search.Started || m.Cycle.Layer == EscortLayer501.Search) return;
            bool seen = m.PursuedEnemy?.IsVisible == true || m.TrackingEnemy?.IsVisible == true ||
                m.BotOwner?.Memory?.GoalEnemy?.IsVisible == true;
            FinishSearch501(m, Time.time, seen ? "searchFound" : "searchDrop", seen ? null : "searchOvertaken");
        }

        // The response layer already owns movement and attention. A failed
        // lateral step may use the same bounded posts without starting a
        // competing search or following the hidden attacker's transform.
        private static bool SearchImpact501(EchelonMemberState m, Vector3 report, int turn)
        {
            if ((uint)turn >= 3u || m.Lock != EchelonLock.None || m.HasSniperPriorityZone ||
                m.RejoiningInCombat || !ValidBearing(report) ||
                !TrySearchPost501(m, RoleOf(m), m.ResponseAnchor501, report + Vector3.up * 1.25f,
                    turn, ((m.Seat + turn) & 1) == 0 ? -1 : 1, Time.time, out var goal)) return false;
            m.ResponseCover = goal;
            IssueReliableBotMove(m.BotOwner, goal, slowAtEnd: true);
            EchelonContactStats.Note(m, "responseAngle");
            return true;
        }

        private static bool StartSearchMove501(EchelonMemberState m, Vector3 goal, float now,
            ref EchelonMind501.Investigation task)
        {
            var bot = m.BotOwner;
            long ticket = m.Feedback.RequestMove(m.Player.Position, goal, now, .48f);
            if (ticket == 0) return false;
            bool accepted = false;
            try
            {
                if (bot.Mover.Pause) bot.Mover.Pause = false;
                if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
                bot.SetPose(1f);
                bot.Mover.SetTargetMoveSpeed(1f);
                accepted = bot.GoToPoint(goal, true, .4f, getUpWithCheck: true, mustHaveWay: false,
                    mustGetUp: false, onlyShortTrie: false, force: true) == NavMeshPathStatus.PathComplete;
            }
            finally { m.Feedback.ResolveMove(ticket, accepted, now); }
            if (ticket != m.Feedback.MoveId || !accepted) return false;
            task.Ticket = ticket;
            task.Goal = goal;
            task.Advanced = false;
            task.Next = now + .24f;
            EchelonContactStats.Note(m, "searchGo");
            if (FrontScout501(RoleOf(m)) &&
                (goal - task.Bearing).magnitude + 1f < (m.Player.Position - task.Bearing).magnitude)
                EchelonContactStats.Note(m, "searchAdvance");
            return true;
        }

        private static void InspectBearing501(EchelonMemberState m, ref EchelonMind501.Investigation task, float now)
        {
            // Inspect the last witnessed sector from both shoulders as the
            // viewpoint changes. Never rotate the muzzle toward a live transform.
            var plan = new CombatDecision501(m);
            var point = task.Bearing;
            if (task.Dwell > now)
            {
                var dir = point - m.Player.Position;
                dir.y = 0f;
                if (dir.sqrMagnitude > .01f)
                    point += Vector3.Cross(Vector3.up, dir.normalized) *
                        (task.Shoulder * (task.Dwell - now > .2f ? .95f : -.95f));
            }
            bool heard = task.Kind != EchelonMind501.Noise.None && ReferenceEquals(m, task.Listener);
            plan.OfferBearing(point, heard);
            if (plan.Commit(m) == LookResult501.Applied)
            {
                if (heard) EchelonContactStats.Note(m, "heardLook");
                EchelonContactStats.Note(m, "searchTurn");
            }
        }

        // Called by the seat loop after emergency, confirmed pursuit and
        // commander response. A visible target returns to combat this very tick.
        internal static bool TickClueSearch501(EchelonMemberState m)
        {
            if (m == null || !m.Cycle.Running || m.Cycle.Layer != EscortLayer501.None) return false;
            ref var task = ref m.Mind.Search;
            float now = Time.time;
            if (!task.Started && task.Actor != null)
            {
                if (now >= task.Until) task = default;
                else
                {
                    // Bound rechecks of an inaccessible report. A fresh acoustic
                    // scan (NextContactAt cleared) still gets through immediately.
                    if (now < task.Rest && m.NextContactAt > now) return false;
                    task.Rest = now + .08f;
                }
            }
            if (!task.Started && task.Actor == null && (now < task.Rest || now < task.Next)) return false;
            if (!task.Started && !m.Mind.HasHearing && !m.Mind.HasExposure)
            {
                bool nearby = false;
                for (int i = 0; i < ActiveMembers.Count; ++i)
                    if (ActiveMembers[i]?.Mind.HasHearing == true) { nearby = true; break; }
                if (!nearby) return false;
            }

            var role = RoleOf(m);
            float radius = SearchRadius501(role);
            if (!CanSearch501(m, now, radius))
            {
                bool recall = m.LeashRecallActive || m.AssaultPerimeterRecallActive ||
                    m.UrgentRegroupUntil > now || (task.Started && m.Player != null && m.Commander != null &&
                    (m.Player.Position - m.Commander.Position).sqrMagnitude > Mathf.Min(100f, radius * radius));
                FinishSearch501(m, now, "searchDrop", recall ? "searchRecall" : "searchVeto");
                if (m.HoldFire || m.ReturnFire) m.Mind.DropHearing();
                return false;
            }
            var bot = m.BotOwner;
            if (task.Started && (task.Since < m.CommandIssuedTime || now < task.Since || m.Cycle.Invalidated))
                return FinishSearch501(m, now, "searchDrop", "searchVeto");
            if (!m.Mind.Begin(m, role, now)) return false;
            if (task.Started && now >= task.Until) return FinishSearch501(m, now, "searchDone");

            // Keep the aim solver and normal target selection in charge of
            // ALL visible enemies, not only the originator of this report.
            if (bot.Memory?.GoalEnemy?.IsVisible == true || m.TrackingEnemy?.IsVisible == true ||
                (now < m.Mind.InspectedUntil && m.Mind.Inspected?.IsVisible == true) ||
                FindBestVisibleThreat(bot, role == EchelonRole.Sniper ? 100f : FrontScout501(role) ? 65f : 45f)?.IsVisible == true)
                return FinishSearch501(m, now, "searchFound");

            Vector3 prepared = default;
            bool entering = !task.Started;
            if (entering)
            {
                if (task.Actor == null) task.Next = now + .12f;
                if (!NextClue501(m, now, out var next) ||
                    (task.Actor == null && task.Rest > 0f && next.Observed <= task.Observed) ||
                    SectorClaimed501(m, role, next.Actor, next.Bearing, now)) return false;
                next.Origin = m.Player.Position;
                next.Shoulder = (m.Seat & 1) == 0 ? -1 : 1;
                // An inactive investigation holds only a failed probe, not a
                // movement ticket. New sources or a new angle bypass its delay.
                if (task.Actor != null && task.Kind == next.Kind && Gfl2Ref.Same(task.Actor, next.Actor) &&
                    (task.Origin - next.Origin).sqrMagnitude < 2.25f &&
                    (task.Bearing - next.Bearing).sqrMagnitude < 4f)
                {
                    if (now < task.Next || (task.Turn >= 3 && next.Observed <= task.Observed)) return false;
                    if (task.Turn < 3)
                    {
                        next.Turn = task.Turn;
                        next.Shoulder = task.Shoulder;
                    }
                }
                // Do not claim Search, clear an existing goal or stop formation
                // for a report with no reachable post. Reuse this plan this tick.
                if (next.Turn > 0) EchelonContactStats.Note(m, "searchRetry");
                if (!TrySearchPost501(m, role, next.Origin, next.Bearing, next.Turn, next.Shoulder, now, out prepared))
                {
                    EchelonContactStats.Note(m, "searchNoGeometry");
                    EchelonContactStats.Note(m, "searchNoPost");
                    next.Turn++;
                    next.Shoulder = -next.Shoulder;
                    next.Rest = now + .08f;
                    next.Next = now + (next.Turn >= 3 ? 1.2f : .18f);
                    if (next.Turn >= 3) EchelonContactStats.Note(m, "searchBackoff");
                    task = next;
                    return false;
                }
                next.Started = true;
                next.Since = now;
                next.Next = now;
                task = next;
                EchelonContactStats.Note(m, task.Kind == EchelonMind501.Noise.None ? "searchSight" : "searchSound");
                if (task.Listener != null && !ReferenceEquals(task.Listener, m))
                    EchelonContactStats.Note(m, "searchShared");
                m.CombatMovementFrame = -2;
                m.Watch.Cancelled = true;
                EnsureEchelonMovementAuthority(bot);
                if (m.TrackingEnemy != null) StopEngagementBurst(m, bot);
                m.NextContactAt = 0f;
            }
            else
            {
                if (task.Actor is not IPlayer actor || !HeardHostile501(m, actor, out var entry))
                    return FinishSearch501(m, now, "searchDrop", "searchInvalid");
                if (entry?.IsVisible == true) return FinishSearch501(m, now, "searchFound");
                // EFT can retire a personal EnemyInfo during a group update.
                // The identity and hostility just passed validation again. Keep
                // the frozen bearing while the replacement contact acquires sight.
                bool replaced = task.Registered != null && !Gfl2Ref.Same(task.Registered, entry);
                task.Registered = entry;
                if (task.Listener != null)
                {
                    if (!Gfl2Ref.Same(task.Listener.Commander, m.Commander))
                        return FinishSearch501(m, now, "searchDrop", "searchInvalid");
                    bool same = ReadNoise501(task.Listener, out var emitter, out var reported, out var point, out var at, out var expiry, out var kind) &&
                        Gfl2Ref.Same(emitter, actor);
                    replaced |= !same;
                    // New events can refine this sector, never its deadline.
                    if (same && at > task.Observed)
                    {
                        task.Bearing = point;
                        task.Observed = at;
                        task.Kind = kind;
                    }
                    else if (!same && emitter != null && ReferenceEquals(task.Listener, m) &&
                        task.Kind != EchelonMind501.Noise.None && at >= task.Observed &&
                        (task.Ticket == 0 || task.Ticket == m.Feedback.MoveId) &&
                        (point - m.Player.Position).sqrMagnitude <= 16f * 16f &&
                        (point - m.Player.Position).magnitude + 6f < (task.Bearing - m.Player.Position).magnitude &&
                        !SectorClaimed501(m, role, emitter, point, now))
                    {
                        // A nearby footstep can replace a far report. Reuse this
                        // seat's remaining time and post count, never start a second job.
                        ReleaseSearchRoute501(m, ref task);
                        task.Actor = emitter;
                        task.Registered = reported;
                        task.Bearing = point;
                        task.Observed = at;
                        task.Kind = kind;
                        task.Until = Mathf.Min(task.Until, expiry);
                        task.Next = task.Dwell = now;
                        m.NextContactAt = 0f;
                    }
                }
                if (replaced && !task.SourceChanged)
                {
                    task.SourceChanged = true;
                    EchelonContactStats.Note(m, "searchSourceChanged");
                }
            }

            if (!m.Cycle.Take(EscortLayer501.Search)) return false;
            InspectBearing501(m, ref task, now);
            if (task.Ticket != 0)
            {
                if (task.Ticket != m.Feedback.MoveId)
                {
                    if (m.Feedback.MoveId == 0 && task.Turn < 3)
                    {
                        task.Ticket = 0;
                        task.Next = now;
                        task.Shoulder = -task.Shoulder;
                        EchelonContactStats.Note(m, "searchRetry");
                        return true;
                    }
                    FinishSearch501(m, now, "searchDrop", "searchRevoked");
                    return true;
                }
                bool arrived = m.Feedback.Movement == EchelonFeedback501.MoveStage.Arrived ||
                    (task.Goal - m.Player.Position).sqrMagnitude <= .55f * .55f;
                if (!task.Advanced && (arrived || m.Feedback.MakingProgress))
                {
                    task.Advanced = true;
                    EchelonContactStats.Note(m, "searchProgress");
                }
                if (!arrived && !m.Feedback.NeedsRepath &&
                    (now < task.Next || HasAssaultPath(bot.Mover, task.Goal))) return true;
                task.LastPost = task.Goal;
                ReleaseSearchRoute501(m, ref task);
                task.Dwell = task.Next = now + (arrived ? .42f : .10f);
                task.Shoulder = -task.Shoulder;
                m.NextContactAt = 0f;
                return true;
            }
            if (now < task.Next) return true;
            if (task.Turn >= 3)
            {
                FinishSearch501(m, now, "searchDone");
                return true;
            }
            int turn = task.Turn++;
            if (!entering && turn > 0) EchelonContactStats.Note(m, "searchRetry");
            bool available = entering || TrySearchPost501(m, role, task.Origin, task.Bearing, turn, task.Shoulder, now, out prepared);
            if (!available || !StartSearchMove501(m, prepared, now, ref task))
            {
                EchelonContactStats.Note(m, available ? "searchMoveDenied" : "searchNoGeometry");
                EchelonContactStats.Note(m, "searchNoPost");
                task.Shoulder = -task.Shoulder;
                task.Next = now + (task.Turn >= 3 ? 1.2f : available ? .24f : .18f);
                if (entering || task.Turn >= 3)
                {
                    // No movement was accepted. Yield on the next tick rather
                    // than keep a command layer alive with no route to follow.
                    task.Started = false;
                    task.Rest = now + .08f;
                    if (task.Turn >= 3) EchelonContactStats.Note(m, "searchBackoff");
                    m.NextMoveCommandTime = m.NextFormationComputeTime = 0f;
                }
            }
            return true;
        }
    }
}
