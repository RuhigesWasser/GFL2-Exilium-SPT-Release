using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private sealed class ReceiverGrip
        {
            internal readonly Vector3 Anchor, Support;
            internal readonly float Width, Depth;
            internal readonly short[] Coordinates;
            internal static ReceiverGrip Find(string model) => throw new System.NotSupportedException();
        }
    }
}
