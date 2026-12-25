namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private sealed class Glove
        {
            internal readonly int Body, Count;
            internal readonly ushort[] Radii;
            internal readonly Grasp Pose;
            internal static readonly Glove[] Fitted;
        }
    }
}
