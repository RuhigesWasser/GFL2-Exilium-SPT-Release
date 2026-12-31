using System;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio
    {
        private static void PatchLocalBreath(Harmony hooks)
        {
            // An optional final guard must never unpatch the rest of the audio hooks.
            try
            {
                var method = AccessTools.DeclaredMethod(typeof(Player), nameof(Player.OnPhraseTold),
                    new[] { typeof(EPhraseTrigger), typeof(TaggedClip), typeof(TagBank), typeof(BaseSpeaker) });
                if (method == null) throw new MissingMethodException(nameof(Player.OnPhraseTold));
                hooks.Patch(method, prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeLocalBreath)));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Local breath guard unavailable: " + e.GetBaseException().Message);
            }
        }

        // An inlined TagBank.Match may never reach AfterTagBankMatch. Only replace
        // a native take still in the originating bank, for this playback alone.
        private static void BeforeLocalBreath(Player __instance, EPhraseTrigger __0, ref TaggedClip __1, TagBank __2, BaseSpeaker __3)
        {
            if (__0 != EPhraseTrigger.OnBreath || active == null || __instance == null || __1 == null) return;
            var self = active;
            try
            {
                if (!__instance.IsYourPlayer || __3 == null || !Gfl2Ref.Same(__instance.Speaker, __3) ||
                    __1.Clip == null || __1.Volume <= 0f || IsPlayerDowned(__instance)) return;
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || !Gfl2Ref.Same(world.MainPlayer, __instance))
                    return;
                string name = __1.Clip.name;
                if (string.IsNullOrEmpty(name) || name.StartsWith("GF2 ", StringComparison.Ordinal) ||
                    name.StartsWith("PMC female ", StringComparison.Ordinal)) return;

                var bank = __2;
                if (bank == null && (__3.PhrasesBanks == null || !__3.PhrasesBanks.TryGetValue(__0, out bank))) return;
                var clips = bank?.Clips;
                if (clips == null) return;
                bool fromBank = false;
                for (int i = 0; i < clips.Length; ++i)
                {
                    if (Gfl2Ref.Same(clips[i], __1)) { fromBank = true; break; }
                }
                if (!fromBank) return;

                string id = self.owner?.AudioChoice(__instance)?.Character?.id;
                if (!DollAffinityStore.IsPlayableDollId(id)) return;
                var replacement = self.ResolveBreathTake(id, false, __1, out _, __instance);
                if (!IsLocalBreathReady(__1, replacement)) return;
                __1 = new TaggedClip
                {
                    Clip = replacement,
                    Length = Mathf.Clamp(replacement.length, 0.30f, 4.2f),
                    Volume = Mathf.Min(__1.Volume, 0.54f) * self.eftChatVolumeScale,
                    Falloff = LocalBreathFalloff(__1),
                    Mask = __1.Mask,
                    NetId = __1.NetId,
                    Exclude = __1.Exclude
                };
            }
            catch (Exception e) { self.Failure("local breath", e); }
        }

        // The early bank hook and the inlined-match fallback must not make a
        // quiet or short-range breath louder or carry farther.
        private static int LocalBreathFalloff(TaggedClip source) =>
            Mathf.Min(source.Falloff > 0 ? source.Falloff : 20, 22);

        private static bool IsLocalBreathReady(TaggedClip source, AudioClip clip) =>
            source != null && source.Volume > 0f && !float.IsInfinity(source.Volume) &&
            clip != null && clip.loadState == AudioDataLoadState.Loaded && clip.samples > 0 &&
            clip.length > 0f && !float.IsInfinity(clip.length);
    }
}
