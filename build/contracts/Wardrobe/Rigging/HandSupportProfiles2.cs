using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private static partial class SupportProfiles
        {
            internal static readonly float[] RestingRoll;
            internal static readonly short[] MountedColumn, DisplayColumn, Handle, Receiver;

            internal static bool ArmEntry(string model, int hand,
                out Vector3 rest, out Vector3 approach, out float roll, out float gather)
                => throw new System.NotSupportedException();

            internal static void ApplyJointContact(string model, int hand, ref short[] pose, ref int offset)
                => throw new System.NotSupportedException();
        }
    }
}
