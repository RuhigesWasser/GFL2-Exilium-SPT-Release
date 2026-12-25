#if !CHECK_ONLY
#error Provide the gameplay data for a runnable build.
#endif
using System;
using System.Collections.Generic;

namespace Gfl2.CharacterAppearance.Server;

public sealed partial class EchelonServerService
{
    private static readonly string[] PreferredBackpacks = Array.Empty<string>();
    private static readonly string[] PreferredStandardRigs = Array.Empty<string>();
    private static readonly string[] PreferredHeavyDrumRigs = Array.Empty<string>();
    private static readonly HashSet<string> MeleeRoleDollSlugs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string[]> DollSignatureWeapons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string[]> EnemyPreviewRoleFallbacks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> CivilianStripSlotIds = new(StringComparer.OrdinalIgnoreCase);
}
