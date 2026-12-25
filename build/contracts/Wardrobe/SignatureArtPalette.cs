#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal static class SignatureArtPalette
{
    internal static bool TryGet(int id, out uint body, out uint edge, out uint accent, out int style)
    {
        body = edge = accent = default;
        style = default;
        return false;
    }
}
