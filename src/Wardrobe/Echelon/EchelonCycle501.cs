namespace Gfl2.Destroyer
{
    // Only the seat update selects a layer. The navigation and aim callbacks
    // consult its grants but never run selection or reschedule the old layer.
    internal enum EscortLayer501 : byte
    {
        None, Regroup, Down, Rescue, Inspect, Tactical, Pursuit, Response, Bridge,
        Urgent, Silent, CombatOrder, Melee, Sweep, LocalCombat, Formation, Search
    }

    internal sealed class EchelonCycle501
    {
        internal readonly EchelonFeedback501 Feedback = new EchelonFeedback501();
        internal long SquadId { get; private set; }
        internal EscortLayer501 Layer { get; private set; }
        internal int Frame { get; private set; } = -2;
        private int attentionFrame = -2;
        private int triggerFrame = -2, nativeFrame = -2;
        private bool running, initialized, triggerOpen;
        private EscortLayer501 previous;
        private float issued, lastTime;
        private EchelonOrder order;
        private EchelonLock assignment;
        private EchelonCombatOrderType command;
        private EchelonTacticalActionType tactic;
        private object marked, owner;
        private bool silent, defend, rescue, down, bag;
        private long notifiedMove;
        private bool reportedBlock;

        internal bool Running => running;
        internal bool Invalidated { get; private set; }
        internal bool OwnsAttention(int frame) => frame == attentionFrame;
        internal bool OwnsCurrentOrPriorAttention(int frame) =>
            unchecked((uint)(frame - attentionFrame)) <= 1u;

        // Frame and command stamps cover separate races: the same tick may arrive
        // twice, while an explicit order can be replaced without the clock moving.
        internal bool Open(EchelonMemberState m, int frame, float now)
        {
            if (running) return false;
            bool primary = m.HasUrgentRescueTask && m.IsPrimaryRescuer;
            bool changed = !initialized || !Gfl2Ref.Same(owner, m.BotOwner) || issued != m.CommandIssuedTime ||
                order != m.Order || assignment != m.Lock || command != m.CombatOrder ||
                !Gfl2Ref.Same(marked, m.FocusTargetPlayer) || tactic != m.TacticalAction ||
                silent != m.HoldFire || defend != m.ReturnFire || rescue != primary ||
                down != m.IsDowned || bag != m.IsBagOpenByCommander || now < lastTime;
            // A replacement order can run in the same frame. It can cancel
            // a burst, but must not spend the same physical trigger twice.
            if (initialized && (now < lastTime || !Gfl2Ref.Same(owner, m.BotOwner)))
                triggerFrame = nativeFrame = -2;
            Invalidated = changed;
            if (changed)
            {
                Cancel();
                initialized = true;
                owner = m.BotOwner;
                issued = m.CommandIssuedTime;
                order = m.Order;
                assignment = m.Lock;
                command = m.CombatOrder;
                marked = m.FocusTargetPlayer;
                tactic = m.TacticalAction;
                silent = m.HoldFire;
                defend = m.ReturnFire;
                rescue = primary;
                down = m.IsDowned;
                bag = m.IsBagOpenByCommander;
            }
            else if (frame == Frame) return false;
            Frame = frame;
            lastTime = now;
            previous = Layer;
            Layer = EscortLayer501.None;
            running = true;
            return true;
        }

        internal void Close()
        {
            triggerOpen = false;
            running = false;
        }

        internal void Cancel()
        {
            initialized = false;
            owner = marked = null;
            SquadId = notifiedMove = 0;
            reportedBlock = false;
            Frame = attentionFrame = -2;
            triggerOpen = false;
            previous = EscortLayer501.None;
            Layer = EscortLayer501.None;
            Feedback.Cancel();
        }

        // A failed proposal grants nothing. Once selected, not finding a path
        // does not authorize a second layer to drive this seat in the same tick.
        internal bool Take(EscortLayer501 layer)
        {
            if (Layer != EscortLayer501.None) return Layer == layer;
            Layer = layer;
            if ((layer != EscortLayer501.Pursuit && SquadId != 0) ||
                (previous != EscortLayer501.None && previous != layer))
            {
                SquadId = 0;
                Feedback.Cancel();
            }
            if (Feedback.ActionId == 0) Feedback.Begin(0, null);
            return true;
        }

        internal void Bind(long squadId, object target)
        {
            SquadId = squadId;
            Feedback.Begin(squadId, target);
        }

        // One final target per update, even when combat is requested from
        // command, pursuit and fallback. Aim can coexist with a route home.
        internal bool TryAttend(int frame)
        {
            if (attentionFrame == frame) return false;
            attentionFrame = frame;
            return true;
        }

        internal bool TryTrigger(int frame)
        {
            if (triggerFrame == frame || nativeFrame == frame) return false;
            triggerFrame = frame;
            triggerOpen = true;
            return true;
        }

        internal void EndTrigger() => triggerOpen = false;

        // Harmony can run synchronously in Shoot, including from a native
        // suppression update. Admit the selected request exactly once. A late
        // duplicate must not end the burst which just passed the safety gate.
        internal bool AllowTriggerEntry(int frame)
        {
            if (triggerFrame == frame)
            {
                if (!triggerOpen) return false;
                triggerOpen = false;
                return true;
            }
            if (initialized && unchecked((uint)(frame - Frame)) <= 1u)
            {
                // The previous owner is still authoritative before this seat's
                // update. An explicit bridge can issue its one native request.
                if (Layer != EscortLayer501.Bridge || nativeFrame == frame) return false;
                nativeFrame = frame;
                return true;
            }
            // No live dispatcher. Preserve game behaviour, but remember an
            // earlier native call should the escort loop start in this frame.
            if (running) return false;
            nativeFrame = frame;
            return true;
        }

        // Only one report per observed transition. Rejected probes in a batch
        // are handled by its planner, after all safe alternatives were tried.
        internal bool MovementChange(out bool blocked)
        {
            blocked = Feedback.Movement == EchelonFeedback501.MoveStage.Blocked;
            if (Feedback.MoveId == 0 || (!blocked && !Feedback.MakingProgress))
                return false;
            if (Feedback.MoveId == notifiedMove && reportedBlock == blocked) return false;
            notifiedMove = Feedback.MoveId;
            reportedBlock = blocked;
            return true;
        }
    }
}
