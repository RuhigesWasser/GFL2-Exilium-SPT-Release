#if !CHECK_ONLY
#error Provide the gameplay data for a runnable build.
#endif
using System;
using System.Collections.Generic;

namespace Gfl2.ExiliumProgression.Server;

public sealed partial class ExiliumSignatureWeaponDatabase
{
    private static readonly SkeletonSpec[] SkeletonSpecs = Array.Empty<SkeletonSpec>();
    private static readonly GroupSpec[] GroupSpecs = Array.Empty<GroupSpec>();
    private static readonly Dictionary<string, (string tacticalClass, string weaponClass)> roster = new(StringComparer.OrdinalIgnoreCase);
}
