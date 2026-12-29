using UnityEngine;

namespace Gfl2.Destroyer
{
    public static partial class EchelonRuntime
    {
        internal static EchelonSainTurn501 SainTurn;

        // Called at the point the native owner actually consumes its turn,
        // regardless of whether it runs in UpdateManual or FixedUpdate.
        internal static bool TryApplyCombatTurn(EchelonMemberState m)
        {
            if (m == null) return false;
            Vector3 targetPoint;
            bool isCue = false;
            if (m.HasAimPoint && CurrentCombatFacing(m)) targetPoint = m.FacingPoint;
            else if (CurrentCueFacing(m, out targetPoint)) isCue = true;
            else return false;
            var owner = m.BotOwner;
            var steering = owner.Steering;
            var player = owner.GetPlayer;
            if (player == null || !Gfl2Ref.Same(player, m.Player)) return false;
            if (owner.Mover?.Sprinting == true) owner.Mover.Sprint(false, false);
            var root = owner.WeaponRoot;
            Vector3 origin = root != null ? root.position : (owner.Position + Vector3.up * 1.35f);
            var desired = targetPoint - origin;
            if (!ValidBearing(desired)) return false;
            float speed = CombatTurnSpeed(m);
            steering.LookToPoint(targetPoint, speed);
            if (isCue && desired.sqrMagnitude <= 100f) steering.SetYByDir(desired.normalized);
            var adapter = SainTurn;
            if (adapter == null || owner.Mover?.Sprinting == true) return false;
            var current = owner.LookDirection;
            if (!ValidBearing(current)) return false;
            float step = speed * Mathf.Min(Time.deltaTime, .05f);
            if (!(step > 0f)) return false;
            var limited = Vector3.RotateTowards(current.normalized, desired.normalized,
                step * Mathf.Deg2Rad, 0f);
            if (!adapter.TryApply(owner, limited)) return false;
            // A consumed turn cannot be handed to the original a second time.
            try { steering._lookDirection = limited; } catch { }
            try { EchelonContactStats.Note(m, isCue ? "cueTurn" : "sainTurn"); } catch { }
            return true;
        }
    }
}
