using UnityEngine;
using UnityEngine.AI;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        private static void RepositionForMark(EchelonMemberState m, float now)
        {
            if (m.Order != EchelonOrder.Follow || now < m.NextResponseMoveAt) return;
            m.NextResponseMoveAt = now + 0.45f;
            TryFiringStep(m, m.CombatOrderPoint, now, focus: true);
        }

        // An impact report only suggests a position to check. Neither a clear sample
        // nor arrival grants visibility, assigns a target, or authorizes a shot.
        internal static bool TryFiringStep(EchelonMemberState member, Vector3 lastKnown, float now, bool focus = false,
            bool ordinary = false, bool observed = false, CombatPursuitMoveState pursuit = null)
        {
            if (member?.Player == null || member.Commander == null || member.BotOwner?.Mover == null ||
                !member.IsAlive || member.IsDowned || member.RejoiningInCombat || member.HasUrgentRescueTask ||
                member.IsBagOpenByCommander || member.LeashRecallActive || member.AssaultPerimeterRecallActive ||
                member.UrgentRegroupUntil > now || member.MedicRequestedUntil > now || member.MeleeChargeUntil > now ||
                member.TacticalAction != EchelonTacticalActionType.None || member.BotOwner.Medecine?.Using == true ||
                ShouldEnforceHoldFireLayer(member) || IsMemberBusyWithGrenade(member) || EmergencyRegroupPending(member) ||
                ReloadingInCover(member.BotOwner))
                return false;
            // A mark or damage response must not bypass the role-specific Follow planner.
            if (member.Order == EchelonOrder.Follow && RoleOf(member) != EchelonRole.Vanguard)
                return false;
            if (focus)
            {
                if (member.Order != EchelonOrder.Follow || member.Lock != EchelonLock.None ||
                    member.CombatOrder != EchelonCombatOrderType.FocusFire || !HasActiveCombatOrder(member))
                    return false;
            }
            else if (ordinary)
            {
                if (member.CombatOrder != EchelonCombatOrderType.None ||
                    (member.Order != EchelonOrder.Follow && member.Order != EchelonOrder.AreaSweep &&
                     member.Order != EchelonOrder.PushAssault) ||
                    !EchelonRaidManager.AllowsCombatMovement(member, default, false)) return false;
            }
            else if (!PrioritizeCommanderFire(member)) return false;
            var bot = member.BotOwner;
            var here = member.Player.Position;
            var leader = member.Commander.Position;
            var bearing = lastKnown - here;
            if (!(bearing.sqrMagnitude < float.MaxValue) || (here - leader).sqrMagnitude > 18f * 18f)
                return false;
            bearing.y = 0f;
            if (bearing.sqrMagnitude < 0.25f) return false;
            if (focus)
            {
                EnsureEchelonMovementAuthority(bot);
                bot.Sprint(false, false);
            }

            // A low stance can leave the eyes over cover while the barrel stays below it.
            // Clear the stance even if no safe lateral slot can be projected.
            if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
            bot.SetPose(1f);
            EchelonContactStats.Note(member, "stand");
            var forward = bearing.normalized;
            var right = Vector3.Cross(Vector3.up, forward);
            var facing = member.Commander.LookDirection;
            facing.y = 0f;
            if (facing.sqrMagnitude < 0.001f) facing = forward;
            // Only the current personal pursuit gets a squad preference.
            // Other orders and unseen bearings keep the normal probe sequence.
            long assignment = observed ? member.Cycle.SquadId : 0;
            int flank = assignment != 0 ? EchelonSquadBrain501.SideFor(member, now, 0) :
                (member.Seat & 1) == 0 ? 1 : -1;
            int rank = assignment != 0 ? EchelonSquadBrain501.OffsetFor(member, now) : 0;
            var search = FiringStepSearches.GetValue(member, _ => new StepSearch());
            bool matching = assignment == search.Assignment;
            bool tracked = search.Receipt != 0 && search.Receipt == member.Feedback.MoveId;
            var previous = member.ResponseCover;
            bool stalled = false;
            if (matching && previous.sqrMagnitude > 0.01f && HasAssaultPath(bot.Mover, previous) &&
                (!ordinary || EchelonRaidManager.AllowsCombatMovement(member, previous, true)) &&
                FiringStepHasLane(member, here, previous, leader, facing, lastKnown, now, out _))
            {
                // A valid native path may stall on a moving obstacle. Give the walk
                // time to start, then try the other side instead of renewing it.
                // The regular walker's 74 cm progress threshold can exceed a short step.
                if ((member.ActiveMoveProgressPos - here).sqrMagnitude > 0.25f * 0.25f)
                {
                    member.ActiveMoveProgressPos = here;
                    member.ActiveMoveStuckSince = now;
                }
                if (tracked ? !member.Feedback.NeedsRepath : now - member.ActiveMoveStuckSince < 0.85f)
                {
                    if (pursuit != null) pursuit.RouteReceipt = tracked ? search.Receipt : 0;
                    EchelonContactStats.Note(member, "stepWalking");
                    return true;
                }
                stalled = true;
            }

            // A gun behind a long sill cannot clear it by repeating the same
            // lateral probes. Rotate a bounded subset, retaining the original
            // side and diagonal choices as well as two short forward pairs.
            if (flank < 0) right = -right;
            bool same = matching && search.Valid && now >= search.At && now - search.At <= 4f &&
                search.Order == member.Order && search.Alert == member.CommanderResponseId &&
                search.Focus == focus && search.Ordinary == ordinary &&
                (search.Known - lastKnown).sqrMagnitude < 25f && (search.Anchor - here).sqrMagnitude < 25f;
            if (!same)
            {
                search.Valid = true;
                search.Assignment = assignment;
                search.Order = member.Order;
                search.Alert = member.CommanderResponseId;
                search.Focus = focus;
                search.Ordinary = ordinary;
                search.Anchor = here;
                search.AvoidUntil = now;
            }
            // The rear rank tries a forward diagonal before joining the side
            // probes. Reconsider a new flank without forgetting a failed walk.
            if (!same || search.Flank != flank || search.Rank != rank)
            {
                search.Flank = flank;
                search.Rank = rank;
                search.Cursor = rank == 0 ? 0 : 12;
            }
            search.Known = lastKnown;
            search.At = now;
            bool avoid = now < search.AvoidUntil;
            NavCandidateCounters stats = default;
            NavMeshHit fallback = default;
            bool haveFallback = false;
            // Height, wall and capsule rejects cost no path calculation. Count only
            // paths that actually reached NavMesh, including complete moves EFT refused.
            var plan = new EchelonPositionPlan501(observed);
            int completePaths = 0;
            const int samples = 12, options = 16;
            int first = search.Cursor;
            Vector3 lastProjection = default;
            bool haveProjection = false;
            for (int i = 0; i <= samples && completePaths + stats.PathFail + stats.LenFail < 3; i++)
            {
                NavMeshHit hit;
                if (i == samples)
                {
                    if (!haveFallback) break;
                    // A sight-only fallback must not outrank an open barrel.
                    if (IssuePreferred()) return true;
                    hit = fallback;
                }
                else
                {
                    int slot = (first + i) % options;
                    search.Cursor = (slot + 1) % options;
                    float side = slot < 2 ? 0.95f : slot < 4 ? 1.7f : slot < 8 ? 1.2f :
                        slot < 10 ? 0.4f : slot < 12 ? 4f : slot < 14 ? 1.4f : 2.8f;
                    float along = slot < 4 ? 0f : slot < 6 ? -1.1f : slot < 8 ? 1.1f :
                        slot < 10 ? 2.2f : slot < 12 ? 0f : slot < 14 ? 2.8f : 0f;
                    if (along > 0f && bearing.sqrMagnitude < (along + 1.9f) * (along + 1.9f)) continue;
                    var raw = here + right * ((slot & 1) == 0 ? side : -side) + forward * along;
                    if (!NavMesh.SamplePosition(raw, out hit, 0.55f, NavMesh.AllAreas)) continue;
                    // A thin aisle can project both sides onto the exact same point.
                    if (haveProjection && (hit.position - lastProjection).sqrMagnitude < 0.05f * 0.05f) continue;
                    lastProjection = hit.position;
                    haveProjection = true;
                    var delta = hit.position - here;
                    if (delta.x * delta.x + delta.z * delta.z < 0.65f * 0.65f ||
                        (along > 1.1f && ((hit.position - search.Anchor).sqrMagnitude > 4f * 4f ||
                         (hit.position - lastKnown).sqrMagnitude < 1.9f * 1.9f)) ||
                        (avoid && ((hit.position - search.WalkTo).sqrMagnitude < 0.45f * 0.45f ||
                                   (hit.position - search.WalkFrom).sqrMagnitude < 0.45f * 0.45f)) ||
                        (stalled && Vector3.Dot(delta, previous - here) > 0f) ||
                        (ordinary && !EchelonRaidManager.AllowsCombatMovement(member, hit.position, true)) ||
                        !FiringStepHasLane(member, here, hit.position, leader, facing, lastKnown, now, out bool upperOnly))
                        continue;
                    if (upperOnly)
                    {
                        if (!haveFallback) { fallback = hit; haveFallback = true; }
                        continue;
                    }
                }
                if (!ValidateProjectedSlot(here, hit, 1.5f, out var step, ref stats)) continue;
                ++completePaths;

                if (!plan.WantMore(step, lastKnown, plan.Crosses(lastKnown, here, step)) && IssuePreferred()) return true;
            }
            if (IssuePreferred()) return true;
            EchelonContactStats.Note(member, "stepFailed");
            return false;

            bool IssuePreferred()
            {
                while (plan.Take(out var step, out bool changed))
                {
                    // The normal follow stop radius (0.85 m) can leave the weapon behind
                    // the same corner. Require EFT to accept a short, complete walk.
                    var issuer = MovementIssuer;
                    MovementIssuer = bot;
                    try
                    {
                        if (bot.Mover.Pause) bot.Mover.Pause = false;
                        if (bot.BotLay?.IsLay == true) bot.BotLay.IsLay = false;
                        bot.SetPose(1f);
                        bot.Mover.SetTargetMoveSpeed(1f);
                        long ticket = member.Feedback.RequestMove(here, step, now, .20f);
                        bool accepted = false;
                        try
                        {
                            accepted = bot.GoToPoint(step, false, 0.20f, getUpWithCheck: true, mustHaveWay: false,
                                mustGetUp: false, onlyShortTrie: false, force: true) == NavMeshPathStatus.PathComplete;
                        }
                        finally { member.Feedback.ResolveMove(ticket, accepted, now); }
                        if (ticket != 0 && ticket != member.Feedback.MoveId) return true;
                        if (!accepted)
                        {
                            bot.Mover.Stop();
                            continue;
                        }
                        member.ResponseCover = step;
                        search.Receipt = ticket;
                        if (pursuit != null) pursuit.RouteReceipt = ticket;
                        member.ActiveMoveProgressPos = here;
                        member.ActiveMoveStuckSince = now;
                        // A disappearing path must not repeat its endpoint or send
                        // a newly arrived escort straight back to its last position.
                        search.WalkFrom = here;
                        search.WalkTo = step;
                        search.AvoidUntil = now + 2.5f;
                        EchelonContactStats.Note(member, "step");
                        if (plan.Enabled)
                        {
                            EchelonContactStats.Note(member, "sainStepPlan");
                            if (changed) EchelonContactStats.Note(member, "sainStepChanged");
                        }
                        return true;
                    }
                    finally { MovementIssuer = issuer; }
                }
                return false;
            }
        }

        // Weak keys keep this short search local to the actual member. No
        // EnemyInfo, player, or navigation handles outlive the movement call.
        private sealed class StepSearch
        {
            internal bool Valid, Focus, Ordinary;
            internal EchelonOrder Order;
            internal int Alert, Cursor, Flank, Rank;
            internal long Assignment, Receipt;
            internal float At, AvoidUntil;
            internal Vector3 Anchor, Known, WalkFrom, WalkTo;
        }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EchelonMemberState, StepSearch>
            FiringStepSearches = new();

        private static bool FiringStepHasLane(EchelonMemberState member, Vector3 here, Vector3 step,
            Vector3 leader, Vector3 facing, Vector3 known, float now, out bool upperOnly)
        {
            upperOnly = false;
            var offset = step - leader;
            if (step.sqrMagnitude < 0.01f || offset.sqrMagnitude > 18f * 18f ||
                IsPointInsideFrontFiringCone(leader, facing, step, 6.5f, 36f) ||
                IsOccupiedFollowSlot(member, step, leader, now) || BlocksFiringStep(here, step, known, leader))
                return false;
            var from = here - leader;
            if (from.sqrMagnitude < 9.5f * 9.5f &&
                Vector3.Cross(facing, from).y * Vector3.Cross(facing, offset).y < -0.10f &&
                (Vector3.Dot(facing, from) > -0.5f || Vector3.Dot(facing, offset) > 0.2f))
                return false;

            foreach (var other in activeList)
            {
                if (other == null || other == member || !other.IsAlive || other.Player == null) continue;
                if (BlocksFiringStep(here, step, known, other.Player.Position)) return false;
                if (other.PursuitMove.HasRoute && (other.PursuitMove.Goal - step).sqrMagnitude <
                    FollowSlotSpacing * FollowSlotSpacing) return false;
                if (other.CommanderResponseId == member.CommanderResponseId && other.ResponseCover.sqrMagnitude > 0.01f &&
                    ((other.ResponseCover - step).sqrMagnitude < FollowSlotSpacing * FollowSlotSpacing ||
                     BlocksFiringStep(here, step, known, other.ResponseCover))) return false;
            }
            // These rays rank a walking destination only. Prefer a clear barrel-height
            // ray; an eye-height opening can help reacquire sight behind low cover.
            // The engagement tick must still validate native vision and the real muzzle.
            var chest = known + Vector3.up * 1.25f;
            upperOnly = Physics.Linecast(step + Vector3.up * 1.35f, chest,
                EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
            return !upperOnly || !Physics.Linecast(step + Vector3.up * 1.6f, chest,
                EchelonTacticalSight.SolidMask, QueryTriggerInteraction.Ignore);
        }

        // A clear shot from beyond a teammate is no reason to walk through
        // them. Let an escort already close to a teammate step away freely.
        private static bool BlocksFiringStep(Vector3 here, Vector3 step, Vector3 known, Vector3 ally) =>
            InFiringLane(step, known, ally) ||
            (Vector3.Dot(ally - here, step - here) > 0f && InFiringLane(here, step, ally));

        private static bool InFiringLane(Vector3 start, Vector3 end, Vector3 ally)
        {
            var delta = end - start;
            float t = Mathf.Clamp01(Vector3.Dot(ally - start, delta) / Mathf.Max(0.01f, delta.sqrMagnitude));
            var gap = ally - (start + delta * t);
            return Mathf.Abs(gap.y) < 1.4f && gap.x * gap.x + gap.z * gap.z < 0.7f * 0.7f;
        }
    }
}
