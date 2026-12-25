#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
using System.Collections.Generic;

namespace Gfl2.Destroyer
{
    internal sealed partial class KawaiiPhysicsSolver
    {
        private static readonly Dictionary<ulong, SeamFit> SeamFits = new();
    }
}
