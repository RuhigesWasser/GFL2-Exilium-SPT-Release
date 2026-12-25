#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal static partial class FacialExpressionEngine
{
    private enum DirectionKey : byte
    {
        None, Open, Half, Closed, Host, Kuro, Drowsy, Rim, Bright, Freeze, Food, Spoken
    }

    private static DirectionKey ReadLine(string path, out string actor, out NativeFaceTake face)
    {
        actor = null;
        face = default;
        return DirectionKey.None;
    }
}
