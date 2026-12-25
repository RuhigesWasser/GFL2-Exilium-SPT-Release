#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
using System;
using System.Collections.Generic;

namespace Gfl2.Destroyer;

internal static partial class VoiceArchiveSupplement
{
    internal static readonly Dictionary<string, Take> Arrival = new(StringComparer.Ordinal);
    internal static readonly Dictionary<string, Take[]> ByCharacter = new(StringComparer.Ordinal);
}
