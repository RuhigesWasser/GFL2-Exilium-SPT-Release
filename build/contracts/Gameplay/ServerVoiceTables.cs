#if !CHECK_ONLY
#error Provide the gameplay data for a runnable build.
#endif
using System;
using System.Collections.Generic;

namespace Gfl2.CharacterAppearance.Server;

public sealed partial class EnemyBotVoiceSanitizer
{
    private static readonly HashSet<string> NativeUsecVoices = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> NativeBearVoices = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> NativeRaiderVoices = new(StringComparer.OrdinalIgnoreCase);
}
