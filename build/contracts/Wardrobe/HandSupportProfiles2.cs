#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

using UnityEngine;

internal sealed partial class FirstPersonHandPose
{
    private static partial class SupportProfiles
    {
        internal static readonly float[] RestingRoll = System.Array.Empty<float>();
        internal static readonly short[] MountedColumn = System.Array.Empty<short>();
        internal static readonly short[] Handle = System.Array.Empty<short>();
        internal static readonly short[] Receiver = System.Array.Empty<short>();

        internal static bool ArmEntry(string model, int hand, out Vector3 rest,
            out Vector3 approach, out float roll, out float gather)
        {
            rest = approach = default;
            roll = gather = default;
            return false;
        }

        internal static void ApplyJointContact(string model, int hand, ref short[] pose, ref int offset) { }
    }
}
