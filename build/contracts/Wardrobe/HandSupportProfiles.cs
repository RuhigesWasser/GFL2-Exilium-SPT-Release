#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal sealed partial class FirstPersonHandPose
{
    private static partial class SupportProfiles
    {
        internal sealed class PrimaryContact
        {
            internal readonly byte[] Index;
            internal readonly short[] Coordinates;

            internal PrimaryContact(byte[] index, short[] poses)
            {
                Index = index;
                Coordinates = poses;
            }
        }

        internal static short[] ForAttachment(string model, string mesh) => null;
        internal static short[] UnderBarrel(string model, HandSurface f) => null;
        internal static PrimaryContact ForPrimary(string model) => null;
    }
}
