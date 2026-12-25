#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal sealed partial class FirstPersonHandPose
{
    private sealed class Glove
    {
        internal readonly int Body, Count;
        internal readonly ushort[] Radii;
        internal readonly Grasp Pose;
        internal static readonly Glove[] Fitted = System.Array.Empty<Glove>();

        internal Glove(int body, int count, ushort[] radii, Grasp pose)
        {
            Body = body;
            Count = count;
            Radii = radii;
            Pose = pose;
        }
    }
}
