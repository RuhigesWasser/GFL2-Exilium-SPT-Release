#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal static partial class FacialExpressionEngine
{
    private enum LineTone : byte
    {
        None, Focus, Resolve, Sharp, Alert, Startle, Doubt, Concern,
        Relief, Smile, Bright, Shy, Play, Proud
    }

    private static readonly string[] LineTags = System.Array.Empty<string>();
    private static string LineSheet(string character) => null;
}
