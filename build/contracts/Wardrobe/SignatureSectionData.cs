#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

using System.Collections.Generic;

internal static partial class SignatureVisual
{
    private static readonly Dictionary<string, (int start, int count)> Sections = new();
}
