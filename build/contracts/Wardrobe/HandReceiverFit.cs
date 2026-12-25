#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

using UnityEngine;

internal sealed partial class FirstPersonHandPose
{
    private sealed class ReceiverGrip
    {
        internal readonly Vector3 Anchor, Support;
        internal readonly float Width, Depth;
        internal readonly short[] Coordinates;

        private ReceiverGrip(Vector3 anchor, float width, float depth, Vector3 support, short[] coordinates)
        {
            Anchor = anchor;
            Width = width;
            Depth = depth;
            Support = support;
            Coordinates = coordinates;
        }

        internal static ReceiverGrip Find(string model) => null;
    }
}
