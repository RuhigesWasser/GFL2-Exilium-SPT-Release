namespace Gfl2.Destroyer
{
    internal enum SquadTask501 : byte
    {
        None, Rally, Support, Engage, Screen, SeekLane, Advance, SearchLastSeen, Intercept, Hold
    }

    // Task ownership never grants a shot. The actor still checks identity, sight,
    // weapon, muzzle and friendly safety at execution. Intercept belongs to DemoMelee.
    internal readonly struct SquadPlan501
    {
        internal readonly long Id;
        internal readonly SquadTask501 Task;
        internal readonly int Side, Offset, Priority;
        internal bool ShouldReturn => Task == SquadTask501.Rally;
        internal bool ShouldMove => Task == SquadTask501.Screen || Task == SquadTask501.SeekLane ||
            Task == SquadTask501.Advance || Task == SquadTask501.SearchLastSeen;

        internal SquadPlan501(long id, SquadTask501 task, int side, int offset, int priority)
        {
            Id = id;
            Task = task;
            Side = side;
            Offset = offset;
            Priority = priority;
        }
    }

    // Main thread only. A seat owns an order, not an enemy object. Never publish
    // coordinates or visibility to another seat. A teammate can influence which
    // angle to try first but cannot grant, veto or delay the other bot's shot.
    internal static class EchelonSquadBrain501
    {
        private const float Lease = 1.5f;
        private const float LastSightLimit = 10f;
        private const float ReplanInterval = .45f;

        private struct Assignment
        {
            internal EchelonMemberState Owner;
            internal string Target;
            internal EchelonRole Role;
            internal long Id;
            internal bool Focus, Seen, AttemptFailed;
            internal float Command, Updated, LastSight, RetryAt;
            internal int Attempt, Slot;
            internal SquadTask501 Task;

            internal bool Renewed(float now) =>
                Owner != null && Updated <= now && now - Updated <= Lease &&
                Owner.CommandIssuedTime == Command && Focus == IsFocus(Owner, now);

            internal bool Valid(float now) => Renewed(now) && Eligible(Owner, now);
        }

        private static readonly Assignment[] assignments = new Assignment[4];
        private static long nextId;

        internal static void Reset()
        {
            // Keep the sequence across raids so delayed completions cannot match.
            System.Array.Clear(assignments, 0, assignments.Length);
        }

        internal static void Release(EchelonMemberState m)
        {
            if (m == null) return;
            // A departing member may already have lost or changed its seat.
            // Match the owner, never the new occupant of the same seat number.
            for (int i = 0; i < assignments.Length; ++i)
                if (ReferenceEquals(assignments[i].Owner, m)) assignments[i] = default;
        }

        private static bool IsFocus(EchelonMemberState m, float now) =>
            m.CombatOrder == EchelonCombatOrderType.FocusFire && now < m.CombatOrderUntil;

        // A bridge over a brief occlusion must never renew its own timestamp.
        // A stale seat, switched target or fresh command ends it immediately.
        internal static bool OwnsObservation(EchelonMemberState m, long id, string target, float now)
        {
            if (id == 0 || m == null || m.Seat < 1 || m.Seat > assignments.Length ||
                string.IsNullOrEmpty(target)) return false;
            ref var a = ref assignments[m.Seat - 1];
            return ReferenceEquals(a.Owner, m) && a.Id == id && a.Target == target &&
                a.Seen && !a.Focus && a.Valid(now);
        }

        private static bool Eligible(EchelonMemberState m, float now) =>
            m.IsAlive && !m.IsDowned && !m.HoldFire && !m.HasUrgentRescueTask && !m.IsBagOpenByCommander &&
            m.Order == EchelonOrder.Follow && (m.CombatOrder == EchelonCombatOrderType.None ||
            now >= m.CombatOrderUntil || IsFocus(m, now));

        private static bool Flanks(SquadTask501 task) =>
            task == SquadTask501.Advance || task == SquadTask501.SearchLastSeen ||
            task == SquadTask501.SeekLane || task == SquadTask501.Screen;

        // Two ranks on either side. Preserve a successful post even when a closer
        // one becomes free. When blocked, prefer the opposite side and then a
        // distinct rank. These are preferences, never exclusive navigation cells.
        private static int Allocate(in Assignment current, float now, bool blocked)
        {
            int occupied = 0;
            if (!string.IsNullOrEmpty(current.Target))
            {
                for (int i = 0; i < assignments.Length; ++i)
                {
                    ref var peer = ref assignments[i];
                    if (peer.Owner == null || ReferenceEquals(peer.Owner, current.Owner) ||
                        now < peer.Updated) continue;
                    // A casualty can miss its own update while another seat takes
                    // over. Retire that order before reusing its angle so neither
                    // recovery nor a delayed path result can reclaim the old slot.
                    if (peer.Owner.Seat != i + 1 || !peer.Valid(now))
                    {
                        peer = default;
                        continue;
                    }
                    if (peer.Target == current.Target && peer.Slot >= 0 && Flanks(peer.Task))
                        occupied |= 1 << peer.Slot;
                }
            }
            int old = current.Slot;
            if (old >= 0 && !blocked && (occupied & (1 << old)) == 0) return old;
            int first = (old < 0 ? current.Owner.Seat : old) & 1;
            if (blocked)
            {
                first ^= 1;
                if ((occupied & (1 << first)) == 0) return first;
                if ((occupied & (1 << (first + 2))) == 0) return first + 2;
                // Both opposite slots are occupied. Try a different depth first.
                if (old >= 0 && (occupied & (1 << (old ^ 2))) == 0) return old ^ 2;
            }
            for (int i = 0; i < 4; ++i)
            {
                int slot = first ^ i;
                if ((occupied & (1 << slot)) == 0) return slot;
            }
            return first;
        }

        // The caller has already validated the hostile contact and command lock.
        // A renewed focus on the same target, moving from support to a clear
        // shot, or a switch between visual tracking and search are one order.
        internal static SquadPlan501 Plan(EchelonMemberState m, EchelonRole role, string targetId,
            float now, bool visible, bool lane, bool returning, bool screen, bool suspend, bool answering = false,
            float personalSeenAt = float.NegativeInfinity)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length || !(now >= 0 && now < float.MaxValue) ||
                !Eligible(m, now))
            {
                Release(m);
                return default;
            }
            ref var a = ref assignments[m.Seat - 1];
            bool focus = IsFocus(m, now);
            // Eligibility was checked above. Avoid a second native health
            // lookup on every tick just to renew a managed assignment.
            if (!ReferenceEquals(a.Owner, m) || a.Target != targetId || a.Role != role || !a.Renewed(now))
            {
                // A seat reshuffle must not leave a second live assignment for
                // this actor, even if the original seat is restored immediately.
                if (!ReferenceEquals(a.Owner, m)) Release(m);
                a = new Assignment
                {
                    Owner = m, Target = targetId, Role = role, Id = ++nextId, Slot = -1,
                    Command = m.CommandIssuedTime, Focus = focus, Attempt = -1
                };
            }
            a.Updated = now;
            if (visible)
            {
                a.Seen = true;
                a.LastSight = now;
            }
            else if (role == EchelonRole.Vanguard && !string.IsNullOrEmpty(targetId) &&
                personalSeenAt >= 0f && personalSeenAt <= now && now - personalSeenAt <= LastSightLimit &&
                (!a.Seen || personalSeenAt > a.LastSight))
            {
                // A path lease can expire while a bot is busy. Only the caller's
                // verified sighting of this same contact may seed its next search.
                a.Seen = true;
                a.LastSight = personalSeenAt;
            }

            // Caller owns role-specific radii, access to the last observation,
            // sight selection, grade timing and weapon policy.
            SquadTask501 task;
            if (returning) task = SquadTask501.Rally;
            else if (suspend) task = SquadTask501.Hold;
            else if (!visible)
                task = role == EchelonRole.Vanguard && a.Seen && now - a.LastSight <= LastSightLimit &&
                    !string.IsNullOrEmpty(targetId) ? SquadTask501.SearchLastSeen : SquadTask501.Hold;
            else if (role == EchelonRole.Melee) task = SquadTask501.Intercept;
            else if (role == EchelonRole.Defender && screen) task = SquadTask501.Screen;
            else if (lane) task = SquadTask501.Engage;
            else if (role == EchelonRole.Vanguard) task = SquadTask501.Advance;
            else if (role == EchelonRole.Sniper) task = SquadTask501.SeekLane;
            else if (role == EchelonRole.Medic) task = SquadTask501.Support;
            else task = SquadTask501.Hold;

            bool moving = Flanks(task);
            if (moving && !Flanks(a.Task)) a.Slot = Allocate(in a, now, false);
            a.Task = task;
            int priority = returning ? 4 : focus ? 3 : answering ? 2 : 1;
            return new SquadPlan501(a.Id, task, moving ? Sign(a.Slot) : 0, moving ? a.Slot >> 1 : 0, priority);
        }

        private static int Sign(int slot) => (slot & 1) == 0 ? 1 : -1;

        internal static int SideFor(EchelonMemberState m, float now, int round)
        {
            if (m == null) return 1;
            if (m.Seat > 0 && m.Seat <= assignments.Length)
            {
                ref var a = ref assignments[m.Seat - 1];
                if (ReferenceEquals(m, a.Owner) && a.Valid(now) && Flanks(a.Task))
                    return Sign(a.Slot);
            }
            return Sign(m.Seat + round);
        }

        internal static int OffsetFor(EchelonMemberState m, float now)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length) return 0;
            ref var a = ref assignments[m.Seat - 1];
            return ReferenceEquals(m, a.Owner) && a.Valid(now) && Flanks(a.Task) ? a.Slot >> 1 : 0;
        }

        // An attempt number identifies one actual navigation request. Without
        // one, coalesce repeated failures in the route planner's sampling window.
        // Neither reports nor an unavailable route extend an observation.
        internal static bool Report(EchelonMemberState m, long id, float now, bool progress, bool failed, int attempt = -1)
        {
            if (m == null || m.Seat < 1 || m.Seat > assignments.Length || id == 0 || progress == failed) return false;
            ref var a = ref assignments[m.Seat - 1];
            // An obsolete callback must never invalidate a newer seat owner.
            if (!ReferenceEquals(m, a.Owner) || a.Id != id || !(now >= a.Updated && now < float.MaxValue)) return false;
            if (!a.Valid(now))
            {
                a = default;
                return false;
            }
            if (!Flanks(a.Task) ||
                (attempt >= 0 && (attempt < a.Attempt || (attempt == a.Attempt && (a.AttemptFailed || !failed)))) ||
                (attempt < 0 && failed && now < a.RetryAt)) return false;
            if (attempt >= 0)
            {
                // An accepted, moving path may later stall. It can fail once.
                a.Attempt = attempt;
                a.AttemptFailed = failed;
            }
            if (failed)
            {
                a.Slot = Allocate(in a, now, true);
                a.RetryAt = now + ReplanInterval;
            }
            else a.RetryAt = 0f;
            return true;
        }
    }
}
