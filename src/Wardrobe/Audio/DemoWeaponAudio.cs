using System;
using Gfl2.ExiliumProgression.Client;
using HarmonyLib;

namespace Gfl2.Destroyer
{
    internal static class DemoWeaponAudio
    {
        private static bool installed;

        internal static void Bind()
        {
            try
            {
                if (!installed)
                {
                    ExiliumWeaponAudioOverride.Install(new Harmony("local.gfl2.demo.signature.audio"));
                    installed = true;
                }

                // A new raid manager replaces its own reset delegate. Keep its callbacks intact.
                EchelonRuntime.OnRaidStateCleared -= ResetRaidCache;
                EchelonRuntime.OnRaidStateCleared += ResetRaidCache;
                EchelonRuntime.CollectExtraPreloadResourceKeys -= ExiliumWeaponAudioOverride.CollectCaliberAudioKeys;
                EchelonRuntime.CollectExtraPreloadResourceKeys += ExiliumWeaponAudioOverride.CollectCaliberAudioKeys;
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Using native weapon audio: " + ex.Message);
            }
        }

        internal static void ResetRaidCache() => ExiliumWeaponAudioOverride.ResetRaidCache();
    }
}
