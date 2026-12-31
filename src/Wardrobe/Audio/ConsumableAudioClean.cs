using System;
using System.Collections.Generic;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio
    {
        // Ear-verified vanilla EFT consumable/medical AudioClips containing baked-in male vocalizations
        // (drinking "Ahh!" tails, alcohol male sniffs, balm lid strain grunts, injection pain grunts,
        // tourniquet fasten groans, splint hum). Replaced ONLY for female GFL2 characters;
        // Male Commander, vanilla actors, and native-voice male enemies remain 100% untouched.
        private static readonly HashSet<string> CleanConsumableClipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "food_bottle_use",
            "food_soda_can_use",
            "food_juice_carton_use",
            "waterglass_use",
            "food_snack_use",
            "item_vodka_03_sniff",
            "item_samogon_03_sniff",
            "item_samogon_03_sniff2",
            "item_zvezda_01_open_try1",
            "item_zvezda_03_open_try2",
            "item_medkit_ai_04_injection",
            "item_medinjector_02_injection",
            "item_cat_02_fasten",
            "item_esmarch_02_fasten",
            "item_splint_01_middle",
        };

        private void PatchConsumableAudio()
        {
            try
            {
                var guiGetItemClip = AccessTools.Method(typeof(GUISounds), "GetItemClip",
                    new[] { typeof(string), typeof(EInventorySoundType) });
                if (guiGetItemClip != null)
                {
                    hooks.Patch(guiGetItemClip,
                        postfix: new HarmonyMethod(typeof(CharacterAudio), nameof(AfterGuiGetItemClip)));
                }

                var playClip = AccessTools.Method(typeof(BaseSoundPlayer), "PlayClip",
                    new[] { typeof(AudioClip), typeof(int), typeof(float) });
                if (playClip != null)
                {
                    hooks.Patch(playClip,
                        prefix: new HarmonyMethod(typeof(CharacterAudio), nameof(BeforeBaseSoundPlayerPlayClip)));
                }
            }
            catch (Exception e)
            {
                Failure("consumable audio hooks", e);
            }
        }

        private bool ShouldUseFemaleCleanConsumable(WardrobeChoice choice, BaseSpeaker speakerHint, Player playerHint)
        {
            if (choice?.Character == null) return false;
            string cid = choice.Character.id;
            if (string.IsNullOrEmpty(cid) || cid == DollAffinityStore.CommanderCharId) return false;
            var disp = ResolveVoiceDisposition(speakerHint, playerHint, choice);
            return disp.Mode == VoiceRouteMode.CustomVoicePack || disp.Mode == VoiceRouteMode.SilentGuard;
        }

        private AudioClip TryLoadCleanConsumableClip(string clipName)
        {
            if (string.IsNullOrEmpty(clipName) || !CleanConsumableClipNames.Contains(clipName))
                return null;
            string rel = "Consumables/" + clipName.ToLowerInvariant() + ".wav";
            if (!HasAudioFile(rel)) return null;
            try { return Load(rel); }
            catch (Exception e)
            {
                Failure("clean consumable " + clipName, e);
                return null;
            }
        }

        private static void AfterGuiGetItemClip(ref AudioClip __result)
        {
            try
            {
                var self = active;
                if (self == null || __result == null) return;
                string name = __result.name;
                if (string.IsNullOrEmpty(name) || !CleanConsumableClipNames.Contains(name)) return;

                var main = self.CurrentWorld()?.MainPlayer;
                var choice = self.LocalVoiceChoice();
                if (!self.ShouldUseFemaleCleanConsumable(choice, main?.Speaker, main)) return;

                var cleaned = self.TryLoadCleanConsumableClip(name);
                if (cleaned != null) __result = cleaned;
            }
            catch { }
        }

        private static void BeforeBaseSoundPlayerPlayClip(BaseSoundPlayer __instance, ref AudioClip clip)
        {
            try
            {
                var self = active;
                if (self == null || __instance == null || clip == null) return;
                string name = clip.name;
                if (string.IsNullOrEmpty(name) || !CleanConsumableClipNames.Contains(name)) return;

                WardrobeChoice choice = null;
                BaseSpeaker speakerHint = null;
                Player playerHint = null;

                var bridge = __instance.playersBridge;
                var iPlayer = bridge?.iPlayer;
                var p = Gfl2Cast.As<Player>(iPlayer);
                if (p != null)
                {
                    playerHint = p;
                    speakerHint = p.Speaker;
                    choice = self.SpeakerChoice(p.Speaker) ?? self.owner?.AudioChoice(p);
                }
                else
                {
                    var obs = Gfl2Cast.As<ObservedPlayerView>(iPlayer);
                    if (obs != null)
                    {
                        var body = obs.PlayerBody;
                        string eq = body == null || body.Equipment == null ? null : body.Equipment.Id.ToString();
                        choice = self.owner?.AudioChoice(obs.ProfileId, eq, false, obs.Side);
                    }
                    else if (bridge != null && bridge.PointOfView == EPointOfView.FirstPerson)
                    {
                        var main = self.CurrentWorld()?.MainPlayer;
                        playerHint = main;
                        speakerHint = main?.Speaker;
                        choice = self.LocalVoiceChoice();
                    }
                }

                if (!self.ShouldUseFemaleCleanConsumable(choice, speakerHint, playerHint)) return;

                var cleaned = self.TryLoadCleanConsumableClip(name);
                if (cleaned != null) clip = cleaned;
            }
            catch { }
        }
    }
}
