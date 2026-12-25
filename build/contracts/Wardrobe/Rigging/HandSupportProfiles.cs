namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private static partial class SupportProfiles
        {
            internal sealed class PrimaryContact
            {
                internal readonly byte[] Index;
                internal readonly short[] Coordinates;
            }

            internal static short[] ForAttachment(string model, string mesh)
                => throw new System.NotSupportedException();
            internal static short[] UnderBarrel(string model, HandSurface f)
                => throw new System.NotSupportedException();
            internal static PrimaryContact ForPrimary(string model)
                => throw new System.NotSupportedException();
        }
    }
}
