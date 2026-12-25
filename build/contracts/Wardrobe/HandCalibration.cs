#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal readonly partial struct HandBodyPose
    {
        private static HandBodyPose BodyPose(int group, int arm) => default;
    }

    internal sealed partial class FirstPersonHandShape
    {
        private static readonly ReferenceBody[] profiles = System.Array.Empty<ReferenceBody>();
        private static HandProportions? FittedHand(int group, int arm) => null;
    }

    internal sealed partial class FirstPersonHandPose
    {
        private void ApplyFingerFit(float open, float meet, Vector3 lateral) { }
        private float PairedSleeveAngle(int side) => default;

        private static bool TrySlideFit(string model, out Vector3 slot, out float pull,
            out float slope, out float rise)
        {
            slot = default;
            pull = slope = rise = default;
            return false;
        }

        private bool UsesOuterSleeveFit => false;
        private Vector3 PairedOuterShift() => default;
        private static bool OuterApproach(string model, out Vector3 move, out float degrees)
        {
            move = default;
            degrees = default;
            return false;
        }
    }
}
