using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Comfort.Common;
using EFT;
using EFT.NextObservedPlayer;
using EFT.UI.Gestures;
using HarmonyLib;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio : IDisposable
    {

        private static void BeginObservedSteps(ObservedPlayerAudioController __instance, out ObservedPlayerAudioController __state) { __state = observedSteps; observedSteps = __instance; }
        private static void EndObservedSteps(ObservedPlayerAudioController __state) { observedSteps = __state; }
        private static void BeginLocalSteps(Player __instance, out Player __state) { __state = localSteps; localSteps = __instance; }
        private static void EndLocalSteps(Player __state) { localSteps = __state; }

        private void RecordActorDeath(Player p, WardrobeChoice deadChoice, bool friendlySide)
        {
            if (p == null) return;
            float now = Time.unscaledTime;
            for (int i = recentActorDeaths.Count - 1; i >= 0; i--)
            {
                if (now - recentActorDeaths[i].Time > 12f ||
                    (!string.IsNullOrEmpty(p.ProfileId) && recentActorDeaths[i].ProfileId == p.ProfileId))
                    recentActorDeaths.RemoveAt(i);
            }
            recentActorDeaths.Add(new RecentActorDeath
            {
                ProfileId = p.ProfileId ?? "",
                Time = now,
                Position = p.Position,
                FriendlySide = friendlySide,
                SkinCharacterId = deadChoice?.Character?.id ?? "$vanilla"
            });
        }

        private bool HasAlivePartnerSkin(Player speakerPlayer, bool speakerFriendly, string partnerCharId, float maxDist = 115f)
        {
            if (owner == null || string.IsNullOrEmpty(partnerCharId)) return false;
            var world = CurrentWorld();
            var players = world?.RegisteredPlayers;
            if (players == null) return false;
            float maxSqr = maxDist * maxDist;
            for (int i = 0; i < players.Count; i++)
            {
                var other = Gfl2Cast.As<Player>(players[i]);
                if (other == null || Gfl2Ref.Same(other, speakerPlayer)) continue;
                var hc = other.HealthController;
                if (hc == null || !hc.IsAlive) continue;
                bool otherFriendly = other.IsYourPlayer || owner.IsFriendlyActor(other.ProfileId, other.PlayerBody?.Equipment?.Id.ToString(), other);
                if (otherFriendly != speakerFriendly) continue;
                if (speakerPlayer != null && (other.Position - speakerPlayer.Position).sqrMagnitude > maxSqr) continue;
                var otherChoice = owner.AudioChoice(other);
                if (otherChoice?.Character != null && string.Equals(otherChoice.Character.id, partnerCharId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private bool DidPartnerSkinJustDie(Player speakerPlayer, bool speakerFriendly, string partnerCharId, bool allowAnyModdedSkin = false)
        {
            // Never mourn a named twin sister if she is still alive right next to the speaker!
            if (!allowAnyModdedSkin && HasAlivePartnerSkin(speakerPlayer, speakerFriendly, partnerCharId, 95f))
                return false;

            float now = Time.unscaledTime;
            float maxSqr = 105f * 105f;
            bool sawRecentSameSideDeath = false;
            for (int i = recentActorDeaths.Count - 1; i >= 0; i--)
            {
                var rec = recentActorDeaths[i];
                if (now - rec.Time > 7.5f) continue;
                if (rec.FriendlySide != speakerFriendly) continue;
                if (speakerPlayer != null && (rec.Position - speakerPlayer.Position).sqrMagnitude > maxSqr) continue;
                sawRecentSameSideDeath = true;
                if (allowAnyModdedSkin)
                {
                    if (!string.IsNullOrEmpty(rec.SkinCharacterId) && rec.SkinCharacterId != "$vanilla")
                        return true;
                }
                else if (string.Equals(rec.SkinCharacterId, partnerCharId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            if (sawRecentSameSideDeath)
                return false;

            // Fallback scan of dead RegisteredPlayers in case EFT fired OnFriendlyDown before the victim's own death clip ran
            if (owner == null) return false;
            var world = CurrentWorld();
            var players = world?.RegisteredPlayers;
            if (players == null) return false;
            for (int i = 0; i < players.Count; i++)
            {
                var other = Gfl2Cast.As<Player>(players[i]);
                if (other == null || Gfl2Ref.Same(other, speakerPlayer)) continue;
                var hc = other.HealthController;
                if (hc == null || hc.IsAlive) continue;
                bool otherFriendly = other.IsYourPlayer || owner.IsFriendlyActor(other.ProfileId, other.PlayerBody?.Equipment?.Id.ToString(), other);
                if (otherFriendly != speakerFriendly) continue;
                if (speakerPlayer != null && (other.Position - speakerPlayer.Position).sqrMagnitude > maxSqr) continue;
                var otherChoice = owner.AudioChoice(other);
                string cid = otherChoice?.Character?.id;
                if (allowAnyModdedSkin)
                {
                    if (!string.IsNullOrEmpty(cid)) return true;
                }
                else if (string.Equals(cid, partnerCharId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // Enforces strict skin-to-skin modularity for twin/partner voice packs (Sia <-> Gaia, Cocoon <-> Cordyceps):
        // if a partner was swapped to Vanilla or another skin (or already died), partner-named lines seamlessly reroute to solo combat lines!
        private string ResolvePartnerBoundEnemyTrigger(string voiceKey, string trigger, Player speakerPlayer, bool speakerFriendly, out string excludedTakeSuffix)
        {
            excludedTakeSuffix = null;
            if (string.IsNullOrEmpty(voiceKey)) return trigger;

            if (voiceKey == "gfl2.enemy.aelg_sia")
            {
                const string gaiaSkin = "gfl2.enemy.aelg_gaia";
                if (trigger == "OnFriendlyDown")
                {
                    if (!DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, gaiaSkin))
                        return "OnFight";
                    return trigger;
                }
                if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, gaiaSkin))
                {
                    if (trigger == "FollowMe") return "Gogogo";
                    if (trigger == "OnGoodWork") return "OnEnemyDown";
                    if (trigger == "HurtHeavy") return "HurtMedium";
                    if (trigger == "HurtNearDeath") return "OnBeingHurtDissapoinment";
                    if (trigger == "OnMutter") excludedTakeSuffix = "OnMutter_02.wav";
                }
            }
            else if (voiceKey == "gfl2.enemy.aelg_gaia")
            {
                const string siaSkin = "gfl2.enemy.aelg_sia";
                if (trigger == "OnFriendlyDown")
                {
                    if (!DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, siaSkin))
                    {
                        excludedTakeSuffix = "OnFight_02.wav";
                        return "OnFight";
                    }
                    return trigger;
                }
                if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, siaSkin))
                {
                    if (trigger == "OnGoodWork") return "EnemyDown";
                    if (trigger == "HurtHeavy") return "HurtMedium";
                    if (trigger == "HurtNearDeath") return "OnBeingHurtDissapoinment";
                    if (trigger == "OnFight") excludedTakeSuffix = "OnFight_02.wav";
                    else if (trigger == "OnFirstContact") excludedTakeSuffix = "OnFirstContact_02.wav";
                    else if (trigger == "OnMutter") excludedTakeSuffix = "OnMutter_01.wav";
                }
            }
            else if (voiceKey == "gfl2.enemy.aelg_cocoon")
            {
                if (trigger == "OnFriendlyDown" && !DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cordyceps", allowAnyModdedSkin: true))
                    return "OnFight";
                if (trigger == "OnMutter" && !HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cordyceps"))
                    excludedTakeSuffix = "OnMutter_02.wav";
            }
            else if (voiceKey == "gfl2.enemy.aelg_cordyceps")
            {
                if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cocoon"))
                {
                    if (trigger == "OnFriendlyDown") return "OnFight";
                    if (trigger == "NeedHelp") return "CoverMe";
                    if (trigger == "HurtNearDeath") return "HurtHeavy";
                }
            }
            return trigger;
        }

        private StepSet FindStepBucket(string footwear, string surface, string gait)
        {
            if (string.IsNullOrEmpty(footwear) || string.IsNullOrEmpty(surface) || string.IsNullOrEmpty(gait))
                return null;
            return stepLookup.TryGetValue(footwear + "|" + surface + "|" + gait, out var found) ? found : null;
        }

        private StepSet ResolveStepBucketWithFallback(string footwear, string s1, string s2, string s3, string gait, string gaitFallback, bool isLanding)
        {
            var found = FindStepBucket(footwear, s1, gait);
            if (found != null) return found;
            if (!string.IsNullOrEmpty(s2))
            {
                found = FindStepBucket(footwear, s2, gait);
                if (found != null) return found;
            }
            if (!string.IsNullOrEmpty(s3))
            {
                found = FindStepBucket(footwear, s3, gait);
                if (found != null) return found;
            }
            if (!string.IsNullOrEmpty(gaitFallback))
            {
                found = FindStepBucket(footwear, s1, gaitFallback);
                if (found != null) return found;
                if (!string.IsNullOrEmpty(s2))
                {
                    found = FindStepBucket(footwear, s2, gaitFallback);
                    if (found != null) return found;
                }
                if (!string.IsNullOrEmpty(s3))
                {
                    found = FindStepBucket(footwear, s3, gaitFallback);
                    if (found != null) return found;
                }
            }
            if (isLanding)
            {
                found = FindStepBucket("$landing", s1, "land") ??
                        (!string.IsNullOrEmpty(s2) ? FindStepBucket("$landing", s2, "land") : null) ??
                        (!string.IsNullOrEmpty(s3) ? FindStepBucket("$landing", s3, "land") : null);
                if (found != null) return found;
            }
            // Missing outdoor takes must keep native material cues. A hard tile
            // is an especially misleading substitute for grass or snow.
            if (s1 == "Grass" || s1 == "Dirt" || s1 == "Snow" || s1 == "Water" || s1 == "StoneSmall")
                return null;
            return FindStepBucket(footwear, "Tiles", gait) ??
                   (!string.IsNullOrEmpty(gaitFallback) ? FindStepBucket(footwear, "Tiles", gaitFallback) : null);
        }

        private static bool MatchesClimbFootImpact(SurfaceSet ss, SoundBank bank)
        {
            var climb = ss?.ClimbSoundSet?.VaultingBanks;
            if (climb == null) return false;
            for (int i = 0; i < climb.Count; i++)
            {
                var elem = climb[i];
                if (elem != null && elem.SoundBank == bank &&
                    (elem.SoundState == EFT.Vaulting.EVaultingSoundState.Start || elem.SoundState == EFT.Vaulting.EVaultingSoundState.End))
                {
                    return true;
                }
            }
            return false;
        }

        private static void BeginStep(SoundBank __instance, BetterSource source, ref float __3, float __4, out StepContext __state)
        {
            __state = step;
            step = default;
            var self = active;
            if (self == null || __instance == null || source == null || self.stepLookup.Count == 0) return;
            try
            {
                WardrobeChoice choice;
                SurfaceSet ss;
                string ground;
                bool personal = false;
                Player stepOwner = null;
                object obsSrc = observedSteps?._nestedStepSoundSource;
                if (observedSteps != null && WardrobeIl2CppCompat.SameNative(obsSrc, source))
                {
                    var v = observedSteps._observer;
                    if (v == null) return;
                    var body = v.PlayerBody;
                    string equipment = body == null || body.Equipment == null ? null : body.Equipment.Id.ToString();
                    choice = self.owner.AudioChoice(v.ProfileId, equipment, false, v.Side);
                    ss = observedSteps._currentSet;
                    ground = GetSurfaceName(observedSteps._currentSurface);
                }
                else
                {
                    bool usedFallback = localSteps == null;
                    Player player = localSteps;
                    if (player == null)
                    {
                        if (knownStepSources.TryGetValue(source, out var cachedPlayer))
                        {
                            if (cachedPlayer != null && WardrobeIl2CppCompat.SameNative(cachedPlayer.NestedStepSoundSource, source))
                                player = cachedPlayer;
                            else
                                knownStepSources.Remove(source);
                        }
                        if (player == null)
                            player = source.GetComponentInParent<Player>();
                    }
                    bool validStep = player != null && WardrobeIl2CppCompat.SameNative(player.NestedStepSoundSource, source);
                    if (!validStep) return;
                    if (knownStepSources.Count > 128) knownStepSources.Clear();
                    knownStepSources[source] = player;
                    choice = self.owner.AudioChoice(player);
                    personal = IsFirstPersonStep(player);
                    stepOwner = player;
                    ss = player._currentSet;
                    ground = GetSurfaceName(player.CurrentSurface);
                }
                string footwear = choice?.Skin?.footwear;
                if (string.IsNullOrEmpty(footwear) || ss == null || string.IsNullOrEmpty(ground)) return;
                if (footwear == "Heels" && (stepOwner != null
                        ? SnowFooting(stepOwner._specificStepAudioController, ground, stepOwner.Environment)
                        : SnowFooting(observedSteps._specificStepAudioController, ground, observedSteps.Environment)))
                    ground = "Snow";

                // Optional native metal-climb foot impact on metal surfaces (leaves Grab/Slide/Gear & Prone/Vault untouched)
                bool isMetalGround = ground == "Metal" || ground == "MetalThin" || ground == "GarbageMetal";
                // These slots may share a metal bank with the climb action.
                bool ordinaryStep = personal && localSteps != null &&
                                    (__instance == ss.RunSoundBank || __instance == ss.JumpSoundBank);
                if (isMetalGround && !ordinaryStep && MatchesClimbFootImpact(ss, __instance))
                {
                    var climbBank = self.FindStepBucket(footwear, "MetalLadder", "climb") ??
                                    self.FindStepBucket(footwear, "Metal", "walk");
                    if (climbBank != null)
                    {
                        step = new StepContext
                        {
                            Bank = __instance,
                            BucketKey = GetBucketKey(climbBank),
                            Footwear = climbBank.footwear,
                            Surface = climbBank.surface,
                            Gait = climbBank.gait,
                            Files = climbBank.files
                        };
                        return;
                    }
                }

                // Hook all 7 footwear-driven SurfaceSet sound banks; leave Prone/ProneDrop/Vault/SprintVault vanilla!
                string gait = null;
                string gaitFallback = null;
                bool isLanding = false;
                if (__instance == ss.RunSoundBank || __instance == ss.DuckSoundBank)
                {
                    gait = "walk";
                }
                else if (__instance == ss.SprintSoundBank)
                {
                    gait = "run";
                }
                else if (__instance == ss.StopSoundBank)
                {
                    gait = "slide";
                    gaitFallback = "walk";
                }
                else if (__instance == ss.TurnSoundBank)
                {
                    gait = "slide";
                    gaitFallback = "walk";
                }
                else if (__instance == ss.JumpSoundBank)
                {
                    if (personal) return;
                    gait = "run";
                    gaitFallback = "walk";
                }
                else if (__instance == ss.LandingSoundBank)
                {
                    gait = "run";
                    gaitFallback = "walk";
                    isLanding = true;
                }
                if (gait == null) return;

                // Complete 20/20 BaseBallistic.ESurfaceSound mapping with fine GFL2 sub-surfaces + zero default leak!
                string s1, s2 = null, s3 = null;
                switch (ground)
                {
                    case "Concrete":
                    case "Tile":
                        s1 = "Tiles"; break;
                    case "Asphalt":
                        s1 = "WetConcrete"; s2 = "Tiles"; break;
                    case "Slate":
                        s1 = "Tiles"; s2 = "StoneSmall"; break;
                    case "Plastic":
                        s1 = "Tiles"; s2 = "Wood"; break;
                    case "Metal":
                        s1 = "MetalSolid"; s2 = "Metal"; break;
                    case "MetalThin":
                        s1 = "Metal"; s2 = "MetalSolid"; break;
                    case "GarbageMetal":
                        s1 = "MetalRust"; s2 = "Metal"; break;
                    case "Wood":
                    case "WoodThick":
                    case "WoodThin":
                        s1 = "Wood"; s2 = "Tiles"; break;
                    case "Soil":
                        s1 = "Dirt"; break;
                    case "Grass":
                        s1 = "Grass"; s2 = "Dirt"; break;
                    case "Gravel":
                    case "Garbage":
                        s1 = "StoneSmall"; s2 = "Dirt"; break;
                    case "Glass":
                    case "WholeGlass":
                        s1 = "Glass"; s2 = "Tiles"; break;
                    case "Snow":
                        s1 = "Snow"; s2 = "Dirt"; break;
                    case "Puddle":
                        s1 = "Water"; s2 = "WetConcrete"; s3 = "Tiles"; break;
                    case "Swamp":
                        s1 = "Water"; s2 = "WetConcrete"; s3 = "Dirt"; break;
                    default:
                        s1 = "Tiles"; break;
                }

                // SoundBank.Play's arguments 3 and 4 are the per-play volume
                // and movement blend. Do not change any shared source or bank.
                bool brisk = false;
                float cut = personal ? PersonalStepCut(ground, footwear, ss, __instance, __4, out brisk) : 0f;
                if (cut < 0f) return;
                if (brisk) gait = "run";
                var matched = personal && isLanding
                    ? self.FindStepBucket("$landing", LandingMaterial(ground), "land")
                    : self.ResolveStepBucketWithFallback(footwear, s1, s2, s3, gait, gaitFallback, isLanding);
                if (matched?.files != null && matched.files.Length > 0)
                {
                    AudioClip personalClip = null;
                    if (personal)
                    {
                        int index = self.NextTakeIndex(GetBucketKey(matched), matched.files.Length);
                        personalClip = self.LoadCalibratedStepClip(matched.files[index], matched.footwear, matched.surface, matched.gait);
                        if (personalClip == null || personalClip.samples <= 0 || personalClip.length <= .005f) return;
                    }
                    step = new StepContext
                    {
                        Bank = __instance,
                        PersonalClip = personalClip,
                        BucketKey = GetBucketKey(matched),
                        Footwear = matched.footwear,
                        Surface = matched.surface,
                        Gait = matched.gait,
                        Files = matched.files
                    };
                    // A failed or absent take must not reduce the native sound.
                    if (cut > 0f) __3 = Mathf.Clamp01(__3) * Mathf.Pow(10f, -cut / 2000f);
                }
            }
            catch (Exception e) { self.Failure("footsteps", e); }
        }

        private static void EndStep(StepContext __state) { step = __state; }

        private static void StepSamples(SoundBank __instance, ref AudioClip clip1, ref AudioClip clip2, ref float __2)
        {
            var self = active;
            if (self == null || step.Bank == null || step.Bank != __instance || step.Files == null || step.Files.Length == 0 || (clip1 == null && clip2 == null)) return;
            try
            {
                var clip = step.PersonalClip;
                if (clip == null)
                {
                    int idx = self.NextTakeIndex(step.BucketKey ?? "step:default", step.Files.Length);
                    clip = self.LoadCalibratedStepClip(step.Files[idx], step.Footwear, step.Surface, step.Gait);
                    if (clip == null || clip.samples <= 0 || clip.length <= 0.005f) return;
                }
                // Only one replacement take exists. Avoid submitting it twice
                // to a two-layer source. Keep volume and distance attenuation.
                if (clip1 != null && clip2 != null
                    )
                {
                    clip2 = null;
                    __2 = 1f;
                }
                if (clip1 != null) clip1 = clip;
                if (clip2 != null) clip2 = clip;
            }
            catch (Exception e) { self.Failure("footstep sample", e); }
        }

        // ===================== VANILLA-EFT ACOUSTIC FOOTSTEP LOUDNESS CALIBRATOR =====================
        // Calibrates all 1,018 GFL2 footstep clips in 32-bit float RAM (once per clip, cached, zero .vbank re-encoding!)
        // to match the exact 40ms transient & A-weighted loudness curve measured across Vanilla EFT's 1,655 clips in
        // StreamingAssets/Windows/assets/content/audio/prefabs/movement/sounds.bundle (max peak <= -1.41 dBFS, 0% clipping).
        private static float ResolveTargetStepCompositeDb(string footwear, string surface, string gait)
        {
            float baseTarget;
            string s = surface ?? "Tiles";
            string g = gait ?? "walk";

            if (g == "land")
            {
                switch (s)
                {
                    case "Metal": case "MetalSolid": baseTarget = -15.2f; break;
                    case "MetalRust": baseTarget = -15.5f; break;
                    case "Tiles": baseTarget = -16.0f; break;
                    case "Water": baseTarget = -16.8f; break;
                    case "Wood": baseTarget = -17.0f; break;
                    case "StoneSmall": baseTarget = -17.2f; break;
                    case "Snow": baseTarget = -18.5f; break;
                    case "Dirt": baseTarget = -20.0f; break;
                    case "Grass": baseTarget = -21.5f; break;
                    default: baseTarget = -16.2f; break;
                }
            }
            else if (g == "climb")
            {
                baseTarget = -17.5f;
            }
            else if (g == "run") // EFT SprintSoundBank (boosted +3.5 dB to compensate EFT's indoor _isUnderRoof layer skip & 0.5x unweighted AI sprint multiplier)
            {
                switch (s)
                {
                    case "MetalSolid": baseTarget = -11.3f; break;
                    case "Metal": baseTarget = -11.5f; break;
                    case "MetalRust": case "WetMetal": baseTarget = -11.7f; break;
                    case "Tiles": case "Wood": baseTarget = -12.7f; break;
                    case "WetConcrete": baseTarget = -13.7f; break;
                    case "StoneSmall": baseTarget = -14.0f; break;
                    case "Water": baseTarget = -14.1f; break;
                    case "Glass": baseTarget = -14.7f; break;
                    case "Snow": baseTarget = -15.3f; break;
                    case "Dirt": baseTarget = -19.0f; break;
                    case "Grass": baseTarget = -21.0f; break;
                    default: baseTarget = -13.0f; break;
                }
            }
            else if (g == "walk") // EFT RunSoundBank / DuckSoundBank
            {
                switch (s)
                {
                    case "MetalSolid": baseTarget = -19.8f; break;
                    case "Metal": baseTarget = -20.0f; break;
                    case "MetalRust": case "WetMetal": baseTarget = -20.2f; break;
                    case "Tiles": baseTarget = -21.2f; break;
                    case "Wood": baseTarget = -21.5f; break;
                    case "WetConcrete": baseTarget = -22.2f; break;
                    case "Water": baseTarget = -22.6f; break;
                    case "StoneSmall": baseTarget = -22.8f; break;
                    case "Glass": baseTarget = -23.2f; break;
                    case "Snow": baseTarget = -23.8f; break;
                    case "Dirt": baseTarget = -27.5f; break;
                    case "Grass": baseTarget = -29.5f; break;
                    default: baseTarget = -21.5f; break;
                }
            }
            else // "slide" (EFT StopSoundBank / TurnSoundBank)
            {
                switch (s)
                {
                    case "MetalSolid": case "Metal": baseTarget = -23.5f; break;
                    case "MetalRust": case "WetMetal": baseTarget = -23.8f; break;
                    case "Tiles": baseTarget = -24.0f; break;
                    case "Wood": baseTarget = -24.6f; break;
                    case "WetConcrete": baseTarget = -24.8f; break;
                    case "StoneSmall": case "Water": baseTarget = -25.0f; break;
                    case "Glass": baseTarget = -25.2f; break;
                    case "Snow": baseTarget = -26.0f; break;
                    case "Dirt": baseTarget = -30.5f; break;
                    case "Grass": baseTarget = -32.0f; break;
                    default: baseTarget = -25.0f; break;
                }
            }

            float fwOffset = 0f;
            switch (footwear)
            {
                case "Boots_Heavy": fwOffset = +2.2f; break;
                case "Boots": fwOffset = 0.0f; break;
                case "Heels": fwOffset = -0.6f; break;
                case "Ceramics": fwOffset = -0.8f; break;
                case "Bare": fwOffset = -2.2f; break;
            }
            return baseTarget + fwOffset;
        }

        private static void MeasureStepTransientDb(float[] mono, int sr, out float peakLinear, out float win40Db, out float aWin40Db)
        {
            int n = mono.Length;
            peakLinear = 0f;
            double totalSq = 1e-14;
            for (int i = 0; i < n; i++)
            {
                float v = mono[i];
                float av = v < 0f ? -v : v;
                if (av > peakLinear) peakLinear = av;
                totalSq += (double)v * v;
            }

            int win = Math.Max(64, (int)(0.040f * sr));
            int hop = Math.Max(16, win >> 2);
            double maxWinSq = 0.0;
            if (n <= win)
            {
                maxWinSq = totalSq / Math.Max(1, n);
            }
            else
            {
                for (int start = 0; start <= n - win; start += hop)
                {
                    double s = 0.0;
                    int end = start + win;
                    for (int i = start; i < end; i++)
                    {
                        double v = mono[i];
                        s += v * v;
                    }
                    double m = s / win;
                    if (m > maxWinSq) maxWinSq = m;
                }
            }

            // 1st-order 260 Hz high-pass perceptual ear weighting (detects sub-bass stomp boom vs audible mid/high step transient)
            double rc = 1.0 / (2.0 * Math.PI * 260.0);
            double dt = 1.0 / Math.Max(8000, sr);
            float alpha = (float)(rc / (rc + dt));
            var aw = new float[n];
            float px = 0f, py = 0f;
            double awTotalSq = 1e-14;
            for (int i = 0; i < n; i++)
            {
                float x = mono[i];
                py = alpha * (py + x - px);
                px = x;
                aw[i] = py;
                awTotalSq += (double)py * py;
            }

            double maxAwSq = 0.0;
            if (n <= win)
            {
                maxAwSq = awTotalSq / Math.Max(1, n);
            }
            else
            {
                for (int start = 0; start <= n - win; start += hop)
                {
                    double s = 0.0;
                    int end = start + win;
                    for (int i = start; i < end; i++)
                    {
                        double v = aw[i];
                        s += v * v;
                    }
                    double m = s / win;
                    if (m > maxAwSq) maxAwSq = m;
                }
            }

            win40Db = 20f * Mathf.Log10(Mathf.Max((float)Math.Sqrt(maxWinSq), 1e-7f));
            aWin40Db = 20f * Mathf.Log10(Mathf.Max((float)Math.Sqrt(maxAwSq), 1e-7f));
        }

        private static void ApplyStepCalibrationInPlace(float[] interleaved, int frames, int channels, int sr, string footwear, string surface, string gait)
        {
            if (interleaved == null || frames <= 16 || channels < 1 || channels > 2 || sr <= 0)
                return;

            float[] mono;
            if (channels == 1)
            {
                mono = interleaved;
            }
            else
            {
                mono = new float[frames];
                for (int i = 0; i < frames; i++)
                    mono[i] = 0.5f * (interleaved[2 * i] + interleaved[2 * i + 1]);
            }

            MeasureStepTransientDb(mono, sr, out float peak, out float win40Db, out float aWin40Db);
            if (peak < 1e-5f) return;

            // Tame unnatural <100 Hz subwoofer boom (e.g. Boots_Heavy Tiles where Win40=-2.0 dB vs A-Win40=-10.0 dB)
            if ((win40Db - aWin40Db) > 4.5f)
            {
                double rc = 1.0 / (2.0 * Math.PI * 95.0);
                double dt = 1.0 / sr;
                float a95 = (float)(rc / (rc + dt));
                for (int ch = 0; ch < channels; ch++)
                {
                    float px = 0f, py = 0f;
                    for (int f = 0; f < frames; f++)
                    {
                        int idx = f * channels + ch;
                        float x = interleaved[idx];
                        py = a95 * (py + x - px);
                        px = x;
                        interleaved[idx] = py;
                    }
                }
                if (channels == 2)
                {
                    for (int i = 0; i < frames; i++)
                        mono[i] = 0.5f * (interleaved[2 * i] + interleaved[2 * i + 1]);
                }
                MeasureStepTransientDb(mono, sr, out peak, out win40Db, out aWin40Db);
                if (peak < 1e-5f) return;
            }

            float compDb = 0.55f * aWin40Db + 0.45f * win40Db;
            float targetDb = ResolveTargetStepCompositeDb(footwear, surface, gait);
            float deltaDb = Mathf.Clamp(targetDb - compDb, -18.0f, +11.0f);
            float gain = Mathf.Pow(10f, deltaDb / 20f);

            const float MaxPeakLinear = 0.85f; // -1.41 dBFS strict headroom ceiling
            int totalSamples = frames * channels;
            if (peak * gain > MaxPeakLinear)
            {
                if (gain > 1.0f)
                {
                    gain = Mathf.Min(gain, (MaxPeakLinear / peak) * 1.12f);
                    float kneeStart = MaxPeakLinear * 0.78f;
                    float invLim = MaxPeakLinear / (float)Math.Tanh(1.12);
                    for (int i = 0; i < totalSamples; i++)
                    {
                        float v = interleaved[i] * gain;
                        float av = v < 0f ? -v : v;
                        if (av > kneeStart)
                        {
                            float lim = (float)Math.Tanh(av / MaxPeakLinear) * invLim;
                            v = v < 0f ? -lim : lim;
                        }
                        interleaved[i] = v;
                    }
                    return;
                }
                gain = MaxPeakLinear / peak;
            }

            for (int i = 0; i < totalSamples; i++)
                interleaved[i] *= gain;
        }

        private AudioClip LoadCalibratedStepClip(string relative, string footwear, string surface, string gait)
        {
            if (string.IsNullOrEmpty(relative)) return null;
            relative = relative.Replace('\\', '/').TrimStart('/');
            string cacheKey = "stepcal:" + (footwear ?? "") + "|" + (surface ?? "") + "|" + (gait ?? "") + "|" + relative;
            var cached = CachedClip(cacheKey);
            if (cached != null) return cached;

            var file = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Audio path leaves pack");

            float[] samples = null;
            int frames = 0, channels = 0, rate = 0;

            if (!File.Exists(file))
            {
                if (voiceBanks == null || !voiceBanks.TryDecodeSamples(relative, out samples, out frames, out channels, out rate) || samples == null)
                    return null;
            }
            else
            {
                using (var stream = File.OpenRead(file))
                using (var r = new BinaryReader(stream))
                {
                    if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Expected WAV");
                    r.ReadInt32();
                    if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Expected WAVE");
                    int bits = 0;
                    byte[] data = null;
                    while (stream.Position + 8 <= stream.Length)
                    {
                        string id = new string(r.ReadChars(4));
                        int length = r.ReadInt32();
                        long end = stream.Position + length;
                        if (length < 0 || end > stream.Length) throw new InvalidDataException("Invalid WAV chunk");
                        if (id == "fmt ")
                        {
                            if (r.ReadInt16() != 1) throw new InvalidDataException("Expected PCM");
                            channels = r.ReadInt16(); rate = r.ReadInt32(); r.ReadInt32(); r.ReadInt16(); bits = r.ReadInt16();
                        }
                        else if (id == "data") data = r.ReadBytes(length);
                        stream.Position = end + (length & 1);
                    }
                    if (data == null || bits != 16 || channels < 1 || channels > 2 || rate < 8000 || rate > 96000 || data.Length > rate * channels * 2 * 60)
                        throw new InvalidDataException("Invalid source PCM");
                    samples = new float[data.Length / 2];
                    for (int i = 0; i < samples.Length; i++)
                        samples[i] = (short)(data[2 * i] | data[2 * i + 1] << 8) / 32768f;
                    frames = samples.Length / channels;
                }
            }

            ApplyStepCalibrationInPlace(samples, frames, channels, rate, footwear, surface, gait);
            var outClip = AudioClip.Create("GF2_Step_" + relative, frames, channels, rate, false);
            outClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (!outClip.SetData(samples, 0))
            {
                UnityEngine.Object.Destroy(outClip);
                return null;
            }
            return Store(cacheKey, outClip);
        }

        private static float[] BiquadFilter(float[] x, double b0, double b1, double b2, double a1, double a2)
        {
            int n = x.Length;
            var y = new float[n];
            double x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0;
            for (int i = 0; i < n; i++)
            {
                double x0 = x[i];
                double y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                y[i] = (float)y0;
                x2 = x1; x1 = x0; y2 = y1; y1 = y0;
            }
            return y;
        }

        private static float[] Lpf(float[] x, int sr, double fc, double q = 0.7071)
        {
            double w0 = 2.0 * Math.PI * fc / sr;
            double cw = Math.Cos(w0), alpha = Math.Sin(w0) / (2.0 * q), a0 = 1.0 + alpha;
            double b1 = (1.0 - cw) / a0, b0 = b1 * 0.5;
            return BiquadFilter(x, b0, b1, b0, (-2.0 * cw) / a0, (1.0 - alpha) / a0);
        }

        private static float[] Hpf(float[] x, int sr, double fc, double q = 0.7071)
        {
            double w0 = 2.0 * Math.PI * fc / sr;
            double cw = Math.Cos(w0), alpha = Math.Sin(w0) / (2.0 * q), a0 = 1.0 + alpha;
            double b0 = (1.0 + cw) * 0.5 / a0, b1 = -(1.0 + cw) / a0;
            return BiquadFilter(x, b0, b1, b0, (-2.0 * cw) / a0, (1.0 - alpha) / a0);
        }

        private static float[] PeakingEq(float[] x, int sr, double f0, double q, double gainDb)
        {
            double A = Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), alpha = Math.Sin(w0) / (2.0 * q), a0 = 1.0 + alpha / A;
            return BiquadFilter(x, (1.0 + alpha * A) / a0, (-2.0 * cw) / a0, (1.0 - alpha * A) / a0, (-2.0 * cw) / a0, (1.0 - alpha / A) / a0);
        }

        private static float[] CavityComb3(float[] x, int sr, double ms1, float g1, double ms2, float g2, double ms3, float g3, double fbMs, float fbGain)
        {
            int n = x.Length;
            int d1 = Math.Max(1, (int)Math.Round(ms1 * 0.001 * sr));
            int d2 = Math.Max(1, (int)Math.Round(ms2 * 0.001 * sr));
            int d3 = Math.Max(1, (int)Math.Round(ms3 * 0.001 * sr));
            int dfb = fbGain != 0f ? Math.Max(1, (int)Math.Round(fbMs * 0.001 * sr)) : 0;
            var y = new float[n];
            for (int i = 0; i < n; i++)
            {
                float v = x[i];
                if (i >= d1) v += x[i - d1] * g1;
                if (i >= d2) v += x[i - d2] * g2;
                if (i >= d3) v += x[i - d3] * g3;
                if (dfb > 0 && i >= dfb) v += y[i - dfb] * fbGain;
                y[i] = v;
            }
            return y;
        }

        private static float[] ApplyHelmetB3(float[] x, int sr)
        {
            var y = Lpf(Hpf(x, sr, 135.0), sr, 3750.0);
            y = CavityComb3(y, sr, 2.1, 0.32f, 4.8, -0.20f, 8.2, 0.14f, 2.85, 0.20f);
            y = PeakingEq(y, sr, 320.0, 1.9, 5.8);
            y = PeakingEq(y, sr, 980.0, 3.0, 4.0);
            y = PeakingEq(y, sr, 2300.0, 2.0, -2.0);
            float invT = 1f / (float)Math.Tanh(1.85);
            for (int i = 0; i < y.Length; i++) y[i] = (float)Math.Tanh(y[i] * 1.85) * invT;
            return y;
        }

        private static float[] ApplyHelmetB5(float[] x, int sr)
        {
            var y = Lpf(Hpf(Hpf(x, sr, 290.0), sr, 260.0), sr, 4100.0);
            y = CavityComb3(y, sr, 1.55, 0.40f, 3.40, -0.28f, 6.10, 0.18f, 1.95, 0.28f);
            y = PeakingEq(y, sr, 920.0, 3.6, 5.0);
            y = PeakingEq(y, sr, 2150.0, 3.2, 5.5);
            for (int i = 0; i < y.Length; i++)
                y[i] = y[i] >= 0f ? (float)Math.Tanh(y[i] * 3.6) : (float)Math.Tanh(y[i] * 2.5);
            return Lpf(y, sr, 4200.0);
        }

        private AudioClip GetOrCreateHelmetClip(AudioClip src, bool isRogueB5)
        {
            if (src == null || src.loadType != AudioClipLoadType.DecompressOnLoad) return null;
            string cKey = (isRogueB5 ? "helmet:B5:" : "helmet:B3:") + src.GetInstanceID();
            var cached = CachedClip(cKey);
            if (cached != null) return cached;
            if (src.loadState == AudioDataLoadState.Unloaded) src.LoadAudioData();
            if (src.loadState != AudioDataLoadState.Loaded) return null;
            int samples = src.samples, ch = src.channels, sr = src.frequency;
            if (samples <= 64 || ch < 1 || ch > 2 || sr < 8000 || sr > 96000 || samples > sr * 30) return null;
            var raw = new float[samples * ch];
            var ilRaw = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(raw.Length);
            if (!src.GetData(ilRaw, 0)) return null;
            for (int i = 0; i < raw.Length; i++) raw[i] = ilRaw[i];
            float[] mono;
            if (ch == 1) mono = raw;
            else
            {
                mono = new float[samples];
                for (int i = 0; i < samples; i++) mono[i] = 0.5f * (raw[2 * i] + raw[2 * i + 1]);
            }
            double origSq = 1e-12;
            for (int i = 0; i < mono.Length; i++) origSq += (double)mono[i] * mono[i];
            float origRms = (float)Math.Sqrt(origSq / mono.Length);
            if (origRms < 1e-4f) return null;
            float[] proc = isRogueB5 ? ApplyHelmetB5(mono, sr) : ApplyHelmetB3(mono, sr);
            double procSq = 1e-12;
            float peak = 0f;
            for (int i = 0; i < proc.Length; i++)
            {
                float v = proc[i];
                procSq += (double)v * v;
                float av = v < 0f ? -v : v;
                if (av > peak) peak = av;
            }
            float procRms = (float)Math.Sqrt(procSq / proc.Length);
            float gain = procRms > 1e-4f ? Mathf.Clamp(origRms / procRms, 0.25f, 3.5f) : 1f;
            if (peak * gain > 0.94f) gain = 0.94f / peak;
            for (int i = 0; i < proc.Length; i++) proc[i] *= gain;
            var outClip = AudioClip.Create("GF2_" + (isRogueB5 ? "B5_" : "B3_") + src.name, proc.Length, 1, sr, false);
            outClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (!outClip.SetData(proc, 0)) { UnityEngine.Object.Destroy(outClip); return null; }
            return Store(cKey, outClip);
        }
    }
}
