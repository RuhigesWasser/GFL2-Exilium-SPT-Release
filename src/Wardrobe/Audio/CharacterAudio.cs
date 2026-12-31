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

namespace Gfl2.Destroyer
{
    // Modular appearance-bound audio engine:
    // - Voice & footwear are strictly bound to the active GFL2 appearance (no manual voice toggle needed).
    // - Integrates all 69 playable JP voices + 35 mastered enemy JP voices + helmet DSP (B3/B5) + silent cultist guards.
    // - Preserves 100% vanilla EFT trigger timing for ALL hostile enemies (never suppresses OnAgony/OnDeath/OnBeingHurt!).
    internal sealed partial class CharacterAudio : IDisposable
    {
        [Serializable] internal sealed class Manifest { public int version; public VoiceSet[] voices; public StepSet[] footsteps; }
        [Serializable] internal sealed class VoiceSet { public string character, language; public Phrase[] phrases; }
        [Serializable] internal sealed class Phrase { public string trigger, cue; public string[] files; }
        [Serializable] internal sealed class StepSet { public string footwear, gait, surface; public string[] files; [NonSerialized] internal string CachedBucketKey; }
        [Serializable] internal sealed class FootwearProfilesFile { public int version; public FootwearProfile[] profiles; }
        [Serializable] internal sealed class FootwearProfile { public string id, label, parent, personalStyle; public float volumeOffsetDb, enemyBiasDb; }

        private static CharacterAudio active;
        private readonly DestroyerAppearance owner;
        private BepInEx.Configuration.ConfigEntry<float> teammateVoiceVolumeConfig;
        private readonly string root;
        private readonly Manifest manifest;
        private readonly FemaleVoiceBank female;
        private readonly VoiceBankArchive voiceBanks;
        private readonly Dictionary<string, Dictionary<string, Phrase>> sourcePhrases = new Dictionary<string, Dictionary<string, Phrase>>(StringComparer.Ordinal);
        private readonly Dictionary<string, StepSet> stepLookup = new Dictionary<string, StepSet>(StringComparer.Ordinal);
        private readonly Dictionary<string, FootwearProfile> footwearProfiles = new Dictionary<string, FootwearProfile>(StringComparer.OrdinalIgnoreCase);
        private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.audio");
        internal static long MaxCacheBytes = 96L * 1024 * 1024;
        private sealed class Cached { internal AudioClip Clip; internal float SafeAfter; internal float PlayEndAt; internal int Bytes; }
        private readonly Dictionary<string, Cached> clips = new Dictionary<string, Cached>();
        private long cacheBytes;
        private readonly HashSet<string> failures = new HashSet<string>();

        private static EftFieldBinding SpeechSource => EftReflectionBindings.PlayerSpeechSourceField;
        private static EftFieldBinding StepSource => EftReflectionBindings.PlayerStepSourceField;
        private static EftFieldBinding Surface => EftReflectionBindings.PlayerCurrentSurfaceSetField;
        private static EftFieldBinding ObservedView => EftReflectionBindings.ObservedViewField;
        private static EftFieldBinding ObservedSpeaker => EftReflectionBindings.ObservedSpeakerField;
        private static EftFieldBinding ObservedStepSource => EftReflectionBindings.ObservedStepSourceField;
        private static EftFieldBinding ObservedSurface => EftReflectionBindings.ObservedSurfaceSetField;
        private static EftFieldBinding ObservedGround => EftReflectionBindings.ObservedGroundField;
        private static EftFieldBinding ObservedEnvironment => EftReflectionBindings.ObservedEnvironmentField;
        private static EftFieldBinding ObservedSpecificStep => EftReflectionBindings.ObservedSpecificStepField;
        private static EftFieldBinding StepLayerPlayer => EftReflectionBindings.StepLayerPlayerField;
        private static EftFieldBinding StepLayerSurface => EftReflectionBindings.StepLayerSurfaceField;
        private static EftFieldBinding StepLayerUnderRoof => EftReflectionBindings.StepLayerUnderRoofField;
        private static EftFieldBinding GesturesMenuAvailableField => EftReflectionBindings.GesturesMenuAvailableField;
        private static EftFieldBinding GesturesQuickAvailableField => EftReflectionBindings.GesturesQuickAvailableField;
        private static EftFieldBinding SpeakerImportanceField => EftReflectionBindings.SpeakerImportanceField;
        private static bool kmaLookupDone;
        private static MethodInfo kmaOwnsBreathMethod;
        private sealed class SavedMetaXrState
        {
            internal float OrigGainBoostDb;
            internal float OrigReverbSendDb;
            internal bool ModifiedByUs;
            internal bool ReleaseHooked;
            internal bool FriendlySpeechActive;
            internal bool HasMetaBoost;
            internal float CloseBoostDb;
            internal float UnscaledPreVol;
            internal AudioClip ActiveClip;
            internal BetterSource Source;
            internal object MetaSrc;
        }
        private static readonly List<SavedMetaXrState> activeFriendlySpeechStates = new List<SavedMetaXrState>(8);
        private static bool metaXrLookupDone;
        private static readonly EftFieldBinding betterSourceSpatializerField = EftFieldBinding.Bind(typeof(BetterSource), "Spatializer");
        private static readonly Dictionary<IntPtr, SavedMetaXrState> savedMetaXrBySourcePtr = new Dictionary<IntPtr, SavedMetaXrState>(64);
        private static SavedMetaXrState GetOrCreateSavedMetaXr(BetterSource bs)
        {
            IntPtr key = bs.Pointer;
            if (!savedMetaXrBySourcePtr.TryGetValue(key, out var st))
            {
                if (savedMetaXrBySourcePtr.Count > 256)
                {
                    var prune = new List<IntPtr>(64);
                    foreach (var kv in savedMetaXrBySourcePtr)
                        if (!kv.Value.ModifiedByUs) prune.Add(kv.Key);
                    for (int i = 0; i < prune.Count; i++) savedMetaXrBySourcePtr.Remove(prune[i]);
                }
                st = new SavedMetaXrState();
                savedMetaXrBySourcePtr[key] = st;
            }
            return st;
        }
        private static bool TryGetSavedMetaXr(BetterSource bs, out SavedMetaXrState st) => savedMetaXrBySourcePtr.TryGetValue(bs.Pointer, out st);
        private static EftFieldBinding metaSpatialSourceField;
        private static PropertyInfo metaGainBoostProp;
        private static PropertyInfo metaReverbSendProp;
        private static readonly EPhraseTrigger[] AllSpeechTriggers = BuildAllSpeechTriggers();

        private static EPhraseTrigger[] BuildAllSpeechTriggers()
        {
            var list = new List<EPhraseTrigger>(110);
            foreach (EPhraseTrigger t in Enum.GetValues(typeof(EPhraseTrigger)))
            {
                if (t != EPhraseTrigger.None && t != EPhraseTrigger.PhraseNone && t != EPhraseTrigger.OnBreath
                    && t != EPhraseTrigger.OnCough && t != EPhraseTrigger.OnTearGasCough
                    )
                    list.Add(t);
            }
            return list.ToArray();
        }

        [ThreadStatic] private static ObservedPlayerAudioController observedSteps;
        [ThreadStatic] private static Player localSteps;
        [ThreadStatic] private static EPhraseTrigger? activeTriggerOverride;
        [ThreadStatic] private static string customTriggerKeyOverride;
        [ThreadStatic] private static string exactRelativeClipOverride;
        [ThreadStatic] private static string exactTriggerLabelOverride;
        [ThreadStatic] private static string activeCallSource;
        [ThreadStatic] private static bool disallowActiveGlobalClip;
        // 0 unrestricted, 1 no Commander in party, 2 hostile using a playable voice.
        // Neither restricted mode may retry with the wrong form of address.
        [ThreadStatic] private static int commanderAddressFilterMode;
        [ThreadStatic] private static SquadVoiceFilter50 squadVoiceFilter;
        [ThreadStatic] private static bool lastMapVoicePlayed;
        [ThreadStatic] private static float lastMapVoiceDuration;
        [ThreadStatic] private static BaseSpeaker activeVoiceSpeaker;
        [ThreadStatic] private static EPhraseTrigger activeVoiceTrigger;
        [ThreadStatic] private static bool activeFrostbitePhysiological;

        private struct FrostbitePlayState
        {
            public BaseSpeaker PrevVoiceSpeaker;
            public EPhraseTrigger PrevVoiceTrigger;
            public bool PrevFrostbite;
        }

        private struct SpeakerPlayState
        {
            public EPhraseTrigger? TriggerOverride;
            public string CustomKeyOverride;
            public string ExactClipOverride;
            public string ExactLabelOverride;
            public string CallSource;
            public BaseSpeaker PrevVoiceSpeaker;
            public EPhraseTrigger PrevVoiceTrigger;
            public TagBank DirectSwapBank;
            public int DirectSwapIndex;
            public TaggedClip DirectSwapOrig;
        }

        private static readonly Dictionary<int, string> surfaceNameCache = new Dictionary<int, string>(32);
        private static readonly Dictionary<BetterSource, Player> knownStepSources = new Dictionary<BetterSource, Player>(64);
        private static readonly Dictionary<BetterSource, ObservedPlayerAudioController> knownObservedStepSources =
            new Dictionary<BetterSource, ObservedPlayerAudioController>(64);

        private static string GetSurfaceName(BaseBallistic.ESurfaceSound s)
        {
            int key = (int)s;
            if (surfaceNameCache.TryGetValue(key, out string name)) return name;
            name = s.ToString();
            surfaceNameCache[key] = name;
            return name;
        }
        private static string GetBucketKey(StepSet s)
        {
            if (s.CachedBucketKey == null)
                s.CachedBucketKey = "step:" + s.footwear + "/" + s.surface + "/" + s.gait;
            return s.CachedBucketKey;
        }

        private struct StepContext
        {
            internal SoundBank Bank;
            internal AudioClip PersonalClip;
            internal string BucketKey;
            internal string Footwear;
            internal string Surface;
            internal string Gait;
            internal string[] Files;
        }
        [ThreadStatic] private static StepContext step;

        private readonly Dictionary<string, int> phraseCursors = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> globalClipLastStart = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> globalClipEndTimes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly List<EnemySpatialVoiceEvent> enemySpatialEvents = new List<EnemySpatialVoiceEvent>(24);
        private float nextSquadFriendlyGrenadeDodgeAt;

        private struct EnemySpatialVoiceEvent
        {
            public string Category;
            public string VoiceKey;
            public Vector3 Position;
            public float Time;
            public BaseSpeaker Speaker;
        }
        private readonly Dictionary<BaseSpeaker, float> speakerStartTimes = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> speakerEndTimes = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, EPhraseTrigger> speakerActiveTrigger = new Dictionary<BaseSpeaker, EPhraseTrigger>();
        private readonly Dictionary<BaseSpeaker, float> lastSpeakerLightHurtTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastSpeakerSevereHurtTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, string> lastSpeakerSevereHurtKind = new Dictionary<BaseSpeaker, string>();
        private readonly Dictionary<BaseSpeaker, float> lastSpeakerBleedVoiceTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, bool> lastSpeakerBleedWasHeavy = new Dictionary<BaseSpeaker, bool>();
        private readonly Dictionary<BaseSpeaker, float> lastAiBleedingHurtHeavyTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastAiBleedingNearDeathTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastSpeakerEnemyShotTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> explicitlyApprovedSpeakerUntil = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<string, float> squadCalloutCategoryCooldowns = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, BaseSpeaker> squadCalloutApprovedSpeaker = new Dictionary<string, BaseSpeaker>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> squadCalloutApprovedUntil = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<BaseSpeaker, float> lastEnemyBreathTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastEscortBreathTime = new Dictionary<BaseSpeaker, float>();
        private readonly HashSet<BaseSpeaker> deadLinePlayed = new HashSet<BaseSpeaker>();
        private readonly Dictionary<BaseSpeaker, EPhraseTrigger> lastAiTrigger = new Dictionary<BaseSpeaker, EPhraseTrigger>();
        private readonly Dictionary<BaseSpeaker, float> lastAiTriggerTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastFriendlyChatterTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastTacticalMoveBarkTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastRoutineBarkTime = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> lastEnemyTauntReplyAt = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<BaseSpeaker, float> approvedTauntReplyUntil = new Dictionary<BaseSpeaker, float>();
        private readonly Dictionary<string, float> localTriggerCooldowns = new Dictionary<string, float>(StringComparer.Ordinal);
        private float lastLocalEnemyShotAttemptAt = -999f;
        private float nextLocalAutoVoiceTime;
        private float nextLocalHardVoiceTime;
        private float nextLocalUrgentVoiceTime;
        private float lastLocalVoiceActivityTime;
        private float localSpeechEndTime;
        private float nearbyNpcSpeechEndTime;
        private float lastLocalHurtTime;
        private float lastPlayerTauntAt = -99f;
        private Vector3 lastPlayerTauntPos;
        private int tauntReplyCount;
        private static int cachedTauntWallMask = -1;
        private const int SquadRadioSlotCount = 4;
        private GameObject localDeathAudioGo;
        private AudioSource localDeathAudioSource;
        private GameObject localSpeechAudioGo;
        private AudioSource localSpeechAudioSource;
        private GameObject squadRadioAudioGo;
        private AudioSource[] squadRadioAudioSources;
        private BaseSpeaker[] squadRadioSlotSpeakers;
        private float[] squadRadioSlotStartTimes;
        private AudioClip silentDeathPlaceholder;
        private Vector3 lastCmdLookFlat;
        private float lastCmdSpinSampleTime = -1f;
        private float cmdRecentSpinDeg;
        [ThreadStatic] private static bool manualLocalDemandInProgress;
        [ThreadStatic] internal static bool ExplicitEscortScriptedSay;

        internal float LastLocalVoiceActivityTime => lastLocalVoiceActivityTime;
        internal bool IsAnyFriendlySpeakingRightNow
        {
            get
            {
                float now = Time.unscaledTime;
                return now < (localSpeechEndTime - 0.08f) || now < (nearbyNpcSpeechEndTime - 0.08f);
            }
        }
        internal string Language => "JP";
        internal bool Footsteps => true;

        private static void SanitizeVoicePhrases(Dictionary<string, Phrase> dict)
        {
            if (dict == null) return;
            if (dict.TryGetValue("OnDeath", out var deathPh) && deathPh?.files != null && deathPh.files.Length > 0)
            {
                var deathSet = new HashSet<string>(deathPh.files, StringComparer.OrdinalIgnoreCase);
                string[] livingHurt = { "HurtLight", "HurtMedium", "HurtHeavy", "HurtNearDeath", "OnAgony", "OnBeingHurt" };
                for (int i = 0; i < livingHurt.Length; i++)
                {
                    if (dict.TryGetValue(livingHurt[i], out var ph) && ph?.files != null && ph.files.Length > 1)
                    {
                        var clean = ph.files.Where(f => !deathSet.Contains(f)).ToArray();
                        if (clean.Length > 0 && clean.Length != ph.files.Length)
                            ph.files = clean;
                    }
                }
            }
            if (dict.TryGetValue("OnMutter", out var mutterPh) && mutterPh?.files != null && mutterPh.files.Length > 0 &&
                dict.TryGetValue("OnEnemyConversation", out var convPh) && convPh?.files != null && convPh.files.Length > 1)
            {
                var mutterSet = new HashSet<string>(mutterPh.files, StringComparer.OrdinalIgnoreCase);
                var clean = convPh.files.Where(f => !mutterSet.Contains(f)).ToArray();
                if (clean.Length > 0 && clean.Length != convPh.files.Length)
                    convPh.files = clean;
            }
        }

        internal static bool IsPlayerDowned(Player player)
        {
            if (player == null) return false;
            if (EchelonRescueSystem.IsActorDowned(player)) return true;
            if (!kmaLookupDone)
            {
                kmaLookupDone = true;
                try
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (!string.Equals(asm.GetName().Name, "KeepMeAlive", StringComparison.OrdinalIgnoreCase)) continue;
                        var t = asm.GetType("KeepMeAlive.Presentation.Audio.DownedVoiceController", false);
                        if (t != null) kmaOwnsBreathMethod = AccessTools.Method(t, "OwnsBreath", new[] { typeof(Player) });
                        break;
                    }
                }
                catch { }
            }
            if (kmaOwnsBreathMethod == null) return false;
            try { return (bool)kmaOwnsBreathMethod.Invoke(null, new object[] { player }); }
            catch { return false; }
        }

        internal static int ComputeInjurySeverity(Player player, out bool isDowned)
        {
            isDowned = false;
            if (player == null) return 0;
            var hc = player.HealthController;
            if (hc == null || !hc.IsAlive) return 4;
            isDowned = IsPlayerDowned(player);
            if (isDowned) return 3;
            try
            {
                ETagStatus hs = player.HealthStatus;
                float commonNorm = hc.GetBodyPartHealth(EBodyPart.Common, false).Normalized;
                float chestNorm = hc.GetBodyPartHealth(EBodyPart.Chest, false).Normalized;
                float headNorm = hc.GetBodyPartHealth(EBodyPart.Head, false).Normalized;
                int destroyed = 0;
                if (hc.GetBodyPartHealth(EBodyPart.LeftArm, false).Current <= 0.01f) destroyed++;
                if (hc.GetBodyPartHealth(EBodyPart.RightArm, false).Current <= 0.01f) destroyed++;
                if (hc.GetBodyPartHealth(EBodyPart.LeftLeg, false).Current <= 0.01f) destroyed++;
                if (hc.GetBodyPartHealth(EBodyPart.RightLeg, false).Current <= 0.01f) destroyed++;
                if (hc.GetBodyPartHealth(EBodyPart.Stomach, false).Current <= 0.01f) destroyed++;
                if (hs == ETagStatus.Dying || commonNorm <= 0.35f || chestNorm <= 0.25f || headNorm <= 0.30f || destroyed >= 3)
                    return 3;
                if (hs == ETagStatus.BadlyInjured || commonNorm <= 0.62f || destroyed >= 1)
                    return 2;
                return 1;
            }
            catch { return 1; }
        }

        private enum VoiceRouteMode
        {
            CustomVoicePack,
            NativePassThrough,
            SilentGuard,
            NativeHelmetB3,
            NativeHelmetB5
        }

        private struct VoiceDisposition
        {
            public VoiceRouteMode Mode;
            public string VoiceKey;
            public bool IsEnemyPack;
        }

        internal static bool IsKillOrMilestoneKey(string key)
        {
            return key == "OnEnemyDown" || key == "EnemyDown" || key == "ScavDown" ||
                   key == "OnGoodWork" || key == "GoodWork" || key == "Killederdeaf" ||
                   key == "KnifeKill" || key == "ExitLocated" || key == "Mandown" ||
                   key == "Alone" || key == "Provocation" || key == "OnGrenade";
        }

        internal static bool IsLightFlinchOrAmbientKey(string key)
        {
            return key == "OnBeingHurt" || key == "HurtLight" || key == "OnEnemyShot" ||
                   key == "OnMutter" || key == "MumblePhrase" || key == "OnBreath";
        }

        internal bool PlayCustomTrigger(Player player, string triggerKey, bool urgent = false)
        {
            if (player == null || player.Speaker == null || string.IsNullOrEmpty(triggerKey)) return false;
            var hc = player.HealthController;
            if (hc != null && !hc.IsAlive) return false;
            var speaker = player.Speaker;
            var choice = SpeakerChoice(speaker) ?? owner?.AudioChoice(player);
            if (choice == null) return false;
            if (ShouldBlockDuplicateSevereHurt(speaker, triggerKey, Time.unscaledTime))
            {
                var dispSkip = ResolveVoiceDisposition(speaker, player, choice);
                LogTelemetry(speaker, player, choice, dispSkip, "Mod.VoiceEvent", triggerKey, triggerKey, "SKIPPED_SEVERE_HURT_CD");
                return false;
            }
            bool allowPreempt = urgent || (IsKillOrMilestoneKey(triggerKey) && CanPreemptLowPrioritySpeech(speaker, 0.45f));
            if (!allowPreempt && IsSpeakerActive(speaker, out _)) return false;
            if (!HasTriggerClip(player, triggerKey)) return false;
            if (speaker.PhrasesBanks == null || speaker.PhrasesBanks.Count == 0) return false;

            EPhraseTrigger carrier = EPhraseTrigger.OnMutter;
            if (!speaker.PhrasesBanks.TryGetValue(carrier, out var mBank) || mBank?.Clips == null || mBank.Clips.Length == 0)
            {
                bool found = false;
                foreach (var kv in speaker.PhrasesBanks)
                {
                    if (kv.Value?.Clips != null && kv.Value.Clips.Length > 0)
                    {
                        carrier = kv.Key;
                        found = true;
                        if (kv.Value.ChainEvent == null || kv.Value.ChainEvent.Probability <= 0) break;
                    }
                }
                if (!found) return false;
            }

            string prevKey = customTriggerKeyOverride;
            string prevSrc = activeCallSource;
            bool prevPlayed = lastMapVoicePlayed;
            try
            {
                if (allowPreempt)
                {
                    if (IsSpeakerActive(speaker, out _))
                        StopSpeakerSpeech(speaker, player);
                    else
                        speaker.QueuedEvent = EPhraseTrigger.None;
                }
                customTriggerKeyOverride = triggerKey;
                activeCallSource = "Mod.VoiceEvent";
                lastMapVoicePlayed = false;
                speaker.PlayDirect(carrier, 0);
                if (lastMapVoicePlayed)
                {
                    try { SpeakerImportanceField?.SetValue(speaker, urgent ? 95 : (allowPreempt ? 75 : 55)); } catch { }
                    if (player.IsYourPlayer) lastLocalVoiceActivityTime = Time.unscaledTime;
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Failure("custom voice " + triggerKey, e);
                return false;
            }
            finally
            {
                customTriggerKeyOverride = prevKey;
                activeCallSource = prevSrc;
                lastMapVoicePlayed = prevPlayed;
            }
        }

        internal bool PlayStandardTrigger(Player player, EPhraseTrigger trigger, bool urgent = false)
        {
            return PlayCustomTrigger(player, trigger.ToString(), urgent);
        }

        internal bool PlayExactRelativeClip(Player player, string relativeWavPath, bool urgent, out float clipDuration, string triggerLabel = null)
        {
            clipDuration = 0f;
            if (player == null || player.Speaker == null || string.IsNullOrEmpty(relativeWavPath)) return false;
            var hc = player.HealthController;
            if (hc != null && !hc.IsAlive) return false;
            var speaker = player.Speaker;
            var choice = SpeakerChoice(speaker) ?? owner?.AudioChoice(player);
            if (choice == null) return false;
            if (!urgent && IsSpeakerActive(speaker, out _) && !CanPreemptLowPrioritySpeech(speaker, 0.30f)) return false;
            if (speaker.PhrasesBanks == null || speaker.PhrasesBanks.Count == 0) return false;

            EPhraseTrigger carrier = EPhraseTrigger.OnMutter;
            if (!speaker.PhrasesBanks.TryGetValue(carrier, out var mBank) || mBank?.Clips == null || mBank.Clips.Length == 0)
            {
                bool found = false;
                foreach (var kv in speaker.PhrasesBanks)
                {
                    if (kv.Value?.Clips != null && kv.Value.Clips.Length > 0)
                    {
                        carrier = kv.Key;
                        found = true;
                        if (kv.Value.ChainEvent == null || kv.Value.ChainEvent.Probability <= 0) break;
                    }
                }
                if (!found) return false;
            }

            string prevKey = customTriggerKeyOverride;
            string prevExact = exactRelativeClipOverride;
            string prevLabel = exactTriggerLabelOverride;
            string prevSrc = activeCallSource;
            bool prevPlayed = lastMapVoicePlayed;
            float prevDur = lastMapVoiceDuration;
            try
            {
                Track(player);
                if (IsSpeakerActive(speaker, out _))
                    StopSpeakerSpeech(speaker, player);
                else if (urgent)
                    speaker.QueuedEvent = EPhraseTrigger.None;
                customTriggerKeyOverride = "OnMutter";
                exactRelativeClipOverride = relativeWavPath.Replace('\\', '/');
                exactTriggerLabelOverride = string.IsNullOrEmpty(triggerLabel) ? "InteractionLine" : triggerLabel;
                activeCallSource = "Mod.InteractionV2";
                lastMapVoicePlayed = false;
                lastMapVoiceDuration = 0f;
                speaker.PlayDirect(carrier, 0);
                if (lastMapVoicePlayed)
                {
                    clipDuration = lastMapVoiceDuration > 0.15f ? lastMapVoiceDuration : 2.2f;
                    try { SpeakerImportanceField?.SetValue(speaker, urgent ? 96 : 72); } catch { }
                    float now = Time.unscaledTime;
                    if (player.IsYourPlayer)
                    {
                        lastLocalVoiceActivityTime = now;
                        nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, now + clipDuration + 4.5f);
                    }
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Failure("exact voice " + relativeWavPath, e);
                return false;
            }
            finally
            {
                customTriggerKeyOverride = prevKey;
                exactRelativeClipOverride = prevExact;
                exactTriggerLabelOverride = prevLabel;
                activeCallSource = prevSrc;
                lastMapVoicePlayed = prevPlayed;
                lastMapVoiceDuration = prevDur;
            }
        }

        private bool IsSpeakerActive(BaseSpeaker speaker, out float remaining)
        {
            remaining = 0f;
            if (speaker == null) return false;
            // Breathing / panting is NEVER speech — any spoken callout may immediately preempt OnBreath!
            if (speakerActiveTrigger.TryGetValue(speaker, out var curTrig) && curTrig == EPhraseTrigger.OnBreath)
                return false;
            float now = Time.unscaledTime;
            float remEngine = speaker.Speaking ? Mathf.Max(0f, speaker.TimeLeft) : 0f;
            float remTracked = speakerEndTimes.TryGetValue(speaker, out float endT) ? Mathf.Max(0f, endT - now) : 0f;
            remaining = Mathf.Max(remEngine, remTracked);
            return remaining > 0.10f;
        }

        private bool CanPreemptLowPrioritySpeech(BaseSpeaker speaker, float minElapsedSec = 0.45f)
        {
            if (speaker == null) return true;
            if (!IsSpeakerActive(speaker, out _)) return true;
            if (!speakerActiveTrigger.TryGetValue(speaker, out var curTrig)) return false;
            float elapsed = GetSpeakerElapsed(speaker);
            if (curTrig == EPhraseTrigger.OnWeaponReload)
                return elapsed >= Mathf.Max(minElapsedSec, 0.60f);
            bool preemptible =
                curTrig == EPhraseTrigger.OnBreath ||
                curTrig == EPhraseTrigger.OnBeingHurt ||
                curTrig == EPhraseTrigger.HurtLight ||
                curTrig == EPhraseTrigger.OnEnemyShot ||
                curTrig == EPhraseTrigger.OnMutter ||
                curTrig == EPhraseTrigger.MumblePhrase;
            return preemptible && elapsed >= minElapsedSec;
        }

        private void StopSpeakerSpeech(BaseSpeaker speaker, Player playerHint = null)
        {
            if (speaker == null) return;
            try
            {
                speaker.QueuedEvent = EPhraseTrigger.None;
                speaker.Shut();
            }
            catch { }
            try
            {
                Player p = playerHint;
                if (p == null && speakers.TryGetValue(speaker, out var rec))
                    p = rec.Player;
                if (p != null) FacialExpressionEngine.NotifyVoiceStopped(p);
                if (p != null && SpeechSource?.GetValue(p) is BetterSource bs && bs.Source1 != null && bs.Source1.isPlaying)
                    bs.Source1.Stop();
            }
            catch { }
            if (IsSpeakerLocal(speaker) || (playerHint != null && playerHint.IsYourPlayer))
                StopLocalDirectVoice();
            StopSquadRadioForSpeaker(speaker);
            speakerEndTimes.Remove(speaker);
            speakerActiveTrigger.Remove(speaker);
        }

        private void StopLocalDirectVoice()
        {
            if (localSpeechAudioSource != null)
            {
                try { localSpeechAudioSource.Stop(); localSpeechAudioSource.clip = null; } catch { }
            }
        }

        private void PlayLocalDirectVoiceClip(AudioClip clip)
        {
            if (clip == null) return;
            try
            {
                if (localSpeechAudioGo == null || localSpeechAudioSource == null)
                {
                    localSpeechAudioGo = new GameObject("GFL2_LocalDirectVoice");
                    UnityEngine.Object.DontDestroyOnLoad(localSpeechAudioGo);
                    localSpeechAudioSource = localSpeechAudioGo.AddComponent<AudioSource>();
                    localSpeechAudioSource.playOnAwake = false;
                    localSpeechAudioSource.loop = false;
                    localSpeechAudioSource.spatialBlend = 0f;
                    localSpeechAudioSource.spatialize = false;
                    localSpeechAudioSource.bypassReverbZones = true;
                    localSpeechAudioSource.priority = 32;
                }
                localSpeechAudioSource.Stop();
                localSpeechAudioSource.clip = clip;
                BindVoiceOutput(localSpeechAudioSource, VoiceBus.PlayerSpeech, 0.85f);
                localSpeechAudioSource.Play();
            }
            catch (Exception e) { Failure("local direct voice", e); }
        }

        private void StopSquadRadioForSpeaker(BaseSpeaker speaker)
        {
            if (speaker == null || squadRadioAudioSources == null || squadRadioSlotSpeakers == null) return;
            for (int i = 0; i < squadRadioAudioSources.Length; i++)
            {
                if (Gfl2Ref.Same(squadRadioSlotSpeakers[i], speaker))
                {
                    squadRadioSlotSpeakers[i] = null;
                    if (squadRadioSlotStartTimes != null && i < squadRadioSlotStartTimes.Length)
                        squadRadioSlotStartTimes[i] = 0f;
                    var src = squadRadioAudioSources[i];
                    if (src != null)
                    {
                        try { src.Stop(); src.clip = null; } catch { }
                    }
                }
            }
        }

        private void StopAllSquadRadio()
        {
            if (squadRadioAudioSources != null)
            {
                for (int i = 0; i < squadRadioAudioSources.Length; i++)
                {
                    var src = squadRadioAudioSources[i];
                    if (src != null)
                    {
                        try { src.Stop(); src.clip = null; } catch { }
                    }
                }
            }
            if (squadRadioSlotSpeakers != null)
                Array.Clear(squadRadioSlotSpeakers, 0, squadRadioSlotSpeakers.Length);
            if (squadRadioSlotStartTimes != null)
                Array.Clear(squadRadioSlotStartTimes, 0, squadRadioSlotStartTimes.Length);
        }

        private void EnsureSquadRadioPool()
        {
            if (squadRadioAudioGo != null && squadRadioAudioSources != null && squadRadioAudioSources.Length == SquadRadioSlotCount)
                return;
            if (squadRadioAudioGo != null)
                UnityEngine.Object.Destroy(squadRadioAudioGo);
            squadRadioAudioGo = new GameObject("GFL2_SquadRadioEarpiece");
            UnityEngine.Object.DontDestroyOnLoad(squadRadioAudioGo);
            squadRadioAudioSources = new AudioSource[SquadRadioSlotCount];
            squadRadioSlotSpeakers = new BaseSpeaker[SquadRadioSlotCount];
            squadRadioSlotStartTimes = new float[SquadRadioSlotCount];
            for (int i = 0; i < SquadRadioSlotCount; i++)
            {
                var src = squadRadioAudioGo.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                src.spatialize = false;
                src.bypassReverbZones = true;
                src.priority = 48;
                squadRadioAudioSources[i] = src;
            }
        }

        private void PlaySquadRadioEarpieceAssist(BaseSpeaker speaker, AudioClip clip, float distMeters)
        {
            if (clip == null) return;
            if (speaker != null)
                StopSquadRadioForSpeaker(speaker);
            if (EffectiveTeammateVoiceScale <= 0.001f) return;
            if (distMeters <= 8.0f || distMeters >= 125.0f) return;
            try
            {
                // Continuous zero-start fade-in (8m -> 32m) and tail fade-out (115m -> 125m) to avoid any
                // loudness step across 9m vs 11m or 125m boundaries while keeping <8m speech purely 3D directional.
                float fadeIn = Mathf.Clamp01((distMeters - 8.0f) / 24.0f);
                float fadeOut = distMeters > 115.0f ? Mathf.Clamp01((125.0f - distMeters) / 10.0f) : 1.0f;
                float gain = 0.48f * fadeIn * fadeOut;
                if (gain <= 0.001f) return;
                EnsureSquadRadioPool();

                int slotIdx = -1;
                for (int i = 0; i < squadRadioAudioSources.Length; i++)
                {
                    if (squadRadioAudioSources[i] == null || !squadRadioAudioSources[i].isPlaying)
                    {
                        slotIdx = i;
                        break;
                    }
                }
                if (slotIdx < 0)
                {
                    slotIdx = 0;
                    float oldest = squadRadioSlotStartTimes[0];
                    for (int i = 1; i < squadRadioSlotStartTimes.Length; i++)
                    {
                        if (squadRadioSlotStartTimes[i] < oldest)
                        {
                            oldest = squadRadioSlotStartTimes[i];
                            slotIdx = i;
                        }
                    }
                }

                var src = squadRadioAudioSources[slotIdx];
                src.Stop();
                src.clip = clip;
                BindVoiceOutput(src, VoiceBus.Earpiece, gain);
                src.Play();
                squadRadioSlotSpeakers[slotIdx] = speaker;
                squadRadioSlotStartTimes[slotIdx] = Time.unscaledTime;
            }
            catch { }
        }

        internal bool TryGetLocalSpeechRemaining(out float remaining)
        {
            remaining = 0f;
            var main = CurrentWorld()?.MainPlayer;
            if (main == null || main.Speaker == null) return false;
            return IsSpeakerActive(main.Speaker, out remaining);
        }

        private int CountActiveFriendlySpeakers(BaseSpeaker excludeSpeaker, float now)
        {
            int count = 0;
            foreach (var kv in speakerEndTimes)
            {
                var spk = kv.Key;
                if (spk == null || Gfl2Ref.Same(spk, excludeSpeaker)) continue;
                if (kv.Value <= now + 0.12f) continue;
                if (speakerActiveTrigger.TryGetValue(spk, out var tr) && tr == EPhraseTrigger.OnBreath) continue;
                if (!IsSpeakerFriendly(spk)) continue;
                count++;
            }
            return count;
        }

        private static bool IsHighPriorityFriendlyCombatTrigger(EPhraseTrigger trigger)
        {
            return trigger == EPhraseTrigger.OnEnemyDown || trigger == EPhraseTrigger.EnemyDown ||
                   trigger == EPhraseTrigger.ScavDown || trigger == EPhraseTrigger.OnGoodWork ||
                   trigger == EPhraseTrigger.GoodWork || trigger == EPhraseTrigger.OnGrenade ||
                   trigger == EPhraseTrigger.OnFirstContact || trigger == EPhraseTrigger.OnWeaponReload ||
                   trigger == EPhraseTrigger.Roger || trigger == EPhraseTrigger.Ready ||
                   trigger == EPhraseTrigger.FollowMe || trigger == EPhraseTrigger.HoldFire;
        }

        internal bool HasRecentSevereHurt(Player player, float windowSec = 5.0f)
        {
            if (player == null || player.Speaker == null) return false;
            return lastSpeakerSevereHurtTime.TryGetValue(player.Speaker, out float prevT) &&
                   (Time.unscaledTime - prevT) < windowSec;
        }

        private static readonly EBodyPart[] BleedCheckParts =
        {
            EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach,
            EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg
        };

        private static bool IsSevereHurtOrDistressKey(string key)
        {
            return key == "HurtNearDeath" || key == "HurtHeavy" ||
                   key == "NeedHelp" || key == "Help" || key == "Sos";
        }

        private static bool IsBleedingVoiceKey(string key)
        {
            return key == "Bleeding" || key == "HeavyBleeding" || key == "LightBleeding";
        }

        private bool IsAiBleedingOutOfFire(BaseSpeaker speaker)
        {
            if (speaker == null || !speakers.TryGetValue(speaker, out var rec)) return false;
            var p = rec?.Player;
            if (p == null || p.AIData?.BotOwner?.Memory?.IsUnderFire == true) return false;
            var hc = p.HealthController;
            if (hc == null) return false;
            if (hc.FindActiveEffect<EFT.HealthSystem.IHeavyBleeding>(EBodyPart.Common) != null ||
                hc.FindActiveEffect<EFT.HealthSystem.ILightBleeding>(EBodyPart.Common) != null)
                return true;
            for (int i = 0; i < BleedCheckParts.Length; i++)
            {
                var part = BleedCheckParts[i];
                if (hc.FindActiveEffect<EFT.HealthSystem.IHeavyBleeding>(part) != null ||
                    hc.FindActiveEffect<EFT.HealthSystem.ILightBleeding>(part) != null)
                    return true;
            }
            return false;
        }

        private bool ShouldBlockDuplicateSevereHurt(BaseSpeaker speaker, string effectiveKey, float now)
        {
            if (speaker == null || string.IsNullOrEmpty(effectiveKey) || !IsSpeakerFriendly(speaker))
                return false;
            if (IsSpeakerLocal(speaker) && manualLocalDemandInProgress)
                return false;
            if (IsBleedingVoiceKey(effectiveKey))
            {
                if (ExplicitEscortScriptedSay) return false;
                if (!lastSpeakerBleedVoiceTime.TryGetValue(speaker, out float prevBleedT)) return false;
                // Allow first escalation from LightBleeding/Bleeding to confirmed HeavyBleeding through the 28s gate
                if (effectiveKey == "HeavyBleeding" &&
                    (!lastSpeakerBleedWasHeavy.TryGetValue(speaker, out bool wasHeavy) || !wasHeavy))
                    return false;
                return (now - prevBleedT) < 28.0f;
            }
            if (!IsSevereHurtOrDistressKey(effectiveKey))
                return false;
            if (!lastSpeakerSevereHurtTime.TryGetValue(speaker, out float prevT))
                return false;
            float window = (effectiveKey == "HurtHeavy") ? 4.5f : 5.0f;
            if ((now - prevT) < window)
                return true;
            // Suppress repeated HurtHeavy/HurtNearDeath barks triggered every 4s by AI bleed ticks out of fire,
            // tracking each key separately so alternating HurtHeavy <-> HurtNearDeath cannot bypass the 20s window.
            if (!IsSpeakerLocal(speaker) && !ExplicitEscortScriptedSay &&
                (effectiveKey == "HurtHeavy" || effectiveKey == "HurtNearDeath") &&
                IsAiBleedingOutOfFire(speaker))
            {
                var perKey = effectiveKey == "HurtHeavy" ? lastAiBleedingHurtHeavyTime : lastAiBleedingNearDeathTime;
                if (perKey.TryGetValue(speaker, out float prevKeyT) && (now - prevKeyT) < 20.0f)
                    return true;
            }
            return false;
        }

        private void StampSevereHurtPlayed(BaseSpeaker speaker, string effectiveKey, float now)
        {
            if (speaker == null || !IsSpeakerFriendly(speaker)) return;
            if (IsBleedingVoiceKey(effectiveKey) && !ExplicitEscortScriptedSay &&
                !(IsSpeakerLocal(speaker) && manualLocalDemandInProgress))
            {
                lastSpeakerBleedVoiceTime[speaker] = now;
                lastSpeakerBleedWasHeavy[speaker] = effectiveKey == "HeavyBleeding";
            }
            if (IsSevereHurtOrDistressKey(effectiveKey))
            {
                lastSpeakerSevereHurtTime[speaker] = now;
                lastSpeakerSevereHurtKind[speaker] = effectiveKey;
                if (!IsSpeakerLocal(speaker) && !ExplicitEscortScriptedSay)
                {
                    if (effectiveKey == "HurtHeavy") lastAiBleedingHurtHeavyTime[speaker] = now;
                    else if (effectiveKey == "HurtNearDeath") lastAiBleedingNearDeathTime[speaker] = now;
                }
            }
        }

        private int GetTriggerClipCount(BaseSpeaker speaker, EPhraseTrigger trigger)
        {
            if (speaker == null) return 0;
            var choice = SpeakerChoice(speaker);
            if (choice?.Character == null) return 0;
            var disp = ResolveVoiceDisposition(speaker, null, choice);
            if (disp.Mode != VoiceRouteMode.CustomVoicePack || string.IsNullOrEmpty(disp.VoiceKey))
                return 0;
            if (!sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var phrases) || phrases == null)
                return 0;
            string key = trigger.ToString();
            if (phrases.TryGetValue(key, out var ph) && ph?.files != null)
                return ph.files.Length;
            return 0;
        }

        internal bool CommanderIsPresent()
        {
            var main = CurrentWorld()?.MainPlayer;
            return main != null && owner?.AudioChoice(main)?.Character?.id == DollAffinityStore.CommanderCharId;
        }

        // Written exchanges about a third person aren't orders addressed to the listener.
        // Paired dialogue retains the original cast. Generic requests and exact bank picks
        // still go through the same address check as a random phrase.
        internal static bool AllowsExactAddress(string wav)
        {
            if (string.IsNullOrEmpty(wav)) return false;
            if (wav.StartsWith("interactions/rescue/easter_pairs/", StringComparison.OrdinalIgnoreCase) ||
                wav.StartsWith("interactions/doll_nemesis/", StringComparison.OrdinalIgnoreCase) ||
                wav.StartsWith("interactions/doll_easter/", StringComparison.OrdinalIgnoreCase)) return true;
            return !VoiceSubtitleOverlay.MentionsCommanderAddress(wav);
        }
        internal string TryPickReadyVoiceBankClip(Player player, params string[] triggerKeys)
        {
            if (player == null || triggerKeys == null || triggerKeys.Length == 0) return null;
            var choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
            if (choice?.Character == null) return null;
            var disp = ResolveVoiceDisposition(player.Speaker, player, choice);
            if (disp.Mode != VoiceRouteMode.CustomVoicePack || string.IsNullOrEmpty(disp.VoiceKey))
                return null;
            if (!sourcePhrases.TryGetValue(disp.VoiceKey + "/JP", out var phrases) || phrases == null)
                return null;

            bool neutral = !disp.IsEnemyPack && DollAffinityStore.IsPlayableDollId(disp.VoiceKey) &&
                (!CommanderIsPresent() || (!player.IsYourPlayer && !owner.IsFriendlyActor(
                    player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player)));
            float now = Time.unscaledTime;
            for (int k = 0; k < triggerKeys.Length; k++)
            {
                string tk = triggerKeys[k];
                if (string.IsNullOrEmpty(tk)) continue;
                if (!phrases.TryGetValue(tk, out var ph) || ph?.files == null || ph.files.Length == 0)
                    continue;
                int len = ph.files.Length;
                string bucket = disp.VoiceKey + "/v2fb/" + tk;
                int start = NextTakeIndex(bucket, len);
                string fallbackRel = null;
                for (int attempt = 0; attempt < len; attempt++)
                {
                    int idx = (start + attempt) % len;
                    string rel = ph.files[idx];
                    if (string.IsNullOrEmpty(rel) || !HasAudioFile(rel)) continue;
                    if (neutral && VoiceSubtitleOverlay.MentionsCommanderAddress(rel)) continue;
                    if (fallbackRel == null) fallbackRel = rel;
                    if (!IsGlobalClipCurrentlyPlaying(rel, now) && (now - GetGlobalClipLastStart(rel)) >= 11.0f)
                    {
                        phraseCursors[bucket] = idx;
                        return rel;
                    }
                }
                if (!string.IsNullOrEmpty(fallbackRel))
                    return fallbackRel;
            }
            return null;
        }

        private float GetSpeakerElapsed(BaseSpeaker speaker)
        {
            if (speaker != null && speakerStartTimes.TryGetValue(speaker, out float st))
                return Mathf.Max(0f, Time.unscaledTime - st);
            return 99f;
        }

        private WardrobeChoice LocalVoiceChoice()
        {
            var world = CurrentWorld();
            // Gestures are populated again on Show. Leave menu samples and hideout speech native.
            if (world == null || !Rendering.RaidWorldReady.IsBattleRaid) return null;
            var main = world.MainPlayer;
            if (main == null) return null;
            return SpeakerChoice(main.Speaker) ?? owner?.AudioChoice(main);
        }

        private sealed class SpeakerOwner { internal Player Player; internal string Profile, Equipment; internal bool Own; internal EPlayerSide Side; }
        private readonly Dictionary<BaseSpeaker, SpeakerOwner> speakers = new Dictionary<BaseSpeaker, SpeakerOwner>();
        private GameWorld speakerWorld;

        internal void SyncSpeechWorld() => CurrentWorld();

        private GameWorld CurrentWorld()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Gfl2Ref.Same(world, speakerWorld))
            {
                speakers.Clear();
                knownStepSources.Clear();
                knownObservedStepSources.Clear();
                savedMetaXrBySourcePtr.Clear();
                speakerStartTimes.Clear();
                speakerEndTimes.Clear();
                speakerActiveTrigger.Clear();
                lastSpeakerLightHurtTime.Clear();
                lastSpeakerSevereHurtTime.Clear();
                lastSpeakerSevereHurtKind.Clear();
                lastSpeakerBleedVoiceTime.Clear();
                lastSpeakerBleedWasHeavy.Clear();
                lastAiBleedingHurtHeavyTime.Clear();
                lastAiBleedingNearDeathTime.Clear();
                lastSpeakerEnemyShotTime.Clear();
                explicitlyApprovedSpeakerUntil.Clear();
                squadCalloutCategoryCooldowns.Clear();
                squadCalloutApprovedSpeaker.Clear();
                squadCalloutApprovedUntil.Clear();
                lastEnemyBreathTime.Clear();
                lastEscortBreathTime.Clear();
                deadLinePlayed.Clear();
                lastAiTrigger.Clear();
                lastAiTriggerTime.Clear();
                lastFriendlyChatterTime.Clear();
                lastTacticalMoveBarkTime.Clear();
                lastRoutineBarkTime.Clear();
                lastEnemyTauntReplyAt.Clear();
                approvedTauntReplyUntil.Clear();
                localTriggerCooldowns.Clear();
                lastLocalEnemyShotAttemptAt = -999f;
                globalClipLastStart.Clear();
                globalClipEndTimes.Clear();
                enemySpatialEvents.Clear();
                nextSquadFriendlyGrenadeDodgeAt = 0f;
                nextLocalAutoVoiceTime = 0f;
                nextLocalHardVoiceTime = 0f;
                nextLocalUrgentVoiceTime = 0f;
                lastLocalVoiceActivityTime = 0f;
                localSpeechEndTime = 0f;
                nearbyNpcSpeechEndTime = 0f;
                lastLocalHurtTime = 0f;
                lastPlayerTauntAt = -99f;
                tauntReplyCount = 0;
                lastCmdSpinSampleTime = -1f;
                cmdRecentSpinDeg = 0f;
                StopLocalDirectVoice();
                StopAllSquadRadio();
                speakerWorld = world;
            }
            return world;
        }

        internal void Track(Player player)
        {
            if (player == null || player.Speaker == null || player.Profile == null || CurrentWorld() == null) return;
            var body = player.PlayerBody;
            speakers[player.Speaker] = new SpeakerOwner
            {
                Player = player,
                Profile = player.ProfileId,
                Equipment = body == null || body.Equipment == null ? null : body.Equipment.Id.ToString(),
                Own = player.IsYourPlayer,
                Side = player.Side
            };
        }

        private static void TrackObserved(ObservedPlayerAudioController __instance)
        {
            try
            {
                var self = active;
                if (self == null || self.CurrentWorld() == null) return;
                var view = Gfl2Cast.As<ObservedPlayerView>(ObservedView.GetValue(__instance));
                var speaker = Gfl2Cast.As<BaseSpeaker>(ObservedSpeaker.GetValue(__instance));
                if (view == null || speaker == null) return;
                var body = view.PlayerBody;
                self.speakers[speaker] = new SpeakerOwner
                {
                    Profile = view.ProfileId,
                    Side = view.Side,
                    Equipment = body == null || body.Equipment == null ? null : body.Equipment.Id.ToString()
                };
            }
            catch { }
        }

        private WardrobeChoice SpeakerChoice(BaseSpeaker speaker)
        {
            if (speaker == null) return null;
            var world = CurrentWorld();
            // Native menu speakers (including traders) have no raid owner. The bridge and
            // refitting room already play their explicit previews on dedicated sources.
            if (world == null || !Rendering.RaidWorldReady.IsBattleRaid) return null;
            if (!speakers.TryGetValue(speaker, out var record))
            {
                foreach (var player in world.RegisteredPlayers.OfType<Player>())
                {
                    if (player == null || !Gfl2Ref.Same(player.Speaker, speaker)) continue;
                    Track(player);
                    return owner.AudioChoice(player);
                }
                return null;
            }
            return record.Player != null && record.Player.Profile != null
                ? owner.AudioChoice(record.Player)
                : owner.AudioChoice(record.Profile, record.Equipment, record.Own, record.Side);
        }

        private int NextTakeIndex(string bucketKey, int count)
        {
            if (count <= 1) return 0;
            phraseCursors.TryGetValue(bucketKey, out int cur);
            int stepOffset = 1 + UnityEngine.Random.Range(0, count - 1);
            int next = (cur + stepOffset) % count;
            phraseCursors[bucketKey] = next;
            return next;
        }

        private bool IsGlobalClipCurrentlyPlaying(string rel, float now)
        {
            if (string.IsNullOrEmpty(rel)) return false;
            string norm = rel.Replace('\\', '/').TrimStart('/');
            return globalClipEndTimes.TryGetValue(norm, out float endAt) && now < (endAt - 0.08f);
        }

        private float GetGlobalClipLastStart(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return -9999f;
            string norm = rel.Replace('\\', '/').TrimStart('/');
            return globalClipLastStart.TryGetValue(norm, out float st) ? st : -9999f;
        }

        internal void StampGlobalClipPlayed(string rel, float now, float durationSec)
        {
            if (string.IsNullOrEmpty(rel)) return;
            string norm = rel.Replace('\\', '/').TrimStart('/');
            globalClipLastStart[norm] = now;
            globalClipEndTimes[norm] = now + Mathf.Clamp(durationSec, 0.35f, 16f);
        }

        internal bool HasAudioFile(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return false;
            string norm = relative.Replace('\\', '/').TrimStart('/');
            if (clips.ContainsKey(norm)) return true;
            if (voiceBanks != null && voiceBanks.Contains(norm)) return true;
            try
            {
                string full = Path.GetFullPath(Path.Combine(root, norm.Replace('/', Path.DirectorySeparatorChar)));
                return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
            }
            catch
            {
                return false;
            }
        }

        private AudioClip TryLoadFromPool(string bucketKey, string[] files, out string selectedRel, string excludedTakeSuffix = null)
        {
            selectedRel = null;
            if (files == null || files.Length == 0) return null;
            int len = files.Length;
            float now = Time.unscaledTime;
            bool rejectCmdrAddr = commanderAddressFilterMode != 0;
            string oldestIdleRel = null;
            float oldestIdleStart = float.MaxValue;

            int startCursor = NextTakeIndex(bucketKey, len);
            for (int attempt = 0; attempt < len; attempt++)
            {
                int idx = (startCursor + attempt) % len;
                string rel = files[idx];
                if (string.IsNullOrEmpty(rel)) continue;
                if (!string.IsNullOrEmpty(excludedTakeSuffix) && len > 1 &&
                    rel.EndsWith(excludedTakeSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (rejectCmdrAddr && VoiceSubtitleOverlay.MentionsCommanderAddress(rel))
                    continue;
                if (squadVoiceFilter.Reject(rel)) continue;
                if (!HasAudioFile(rel))
                    continue;
                if (disallowActiveGlobalClip && IsGlobalClipCurrentlyPlaying(rel, now))
                    continue;

                float lastSt = GetGlobalClipLastStart(rel);
                if (now - lastSt >= 11.0f)
                {
                    try
                    {
                        var c = Load(rel);
                        if (c != null)
                        {
                            phraseCursors[bucketKey] = idx;
                            selectedRel = rel;
                            return c;
                        }
                    }
                    catch (Exception e) { Failure("voice file " + rel, e); }
                }
                else if (lastSt < oldestIdleStart)
                {
                    oldestIdleStart = lastSt;
                    oldestIdleRel = rel;
                }
            }

            if (!string.IsNullOrEmpty(oldestIdleRel))
            {
                try
                {
                    var c = Load(oldestIdleRel);
                    if (c != null)
                    {
                        selectedRel = oldestIdleRel;
                        return c;
                    }
                }
                catch (Exception e) { Failure("voice file " + oldestIdleRel, e); }
            }
            return null;
        }

        private AudioClip TryLoadFromDualPool(string bucketKey, string[] filesA, string[] filesB, out string selectedRel)
        {
            selectedRel = null;
            int nA = filesA?.Length ?? 0;
            int nB = filesB?.Length ?? 0;
            if (nA + nB <= 0) return null;
            var merged = new string[nA + nB];
            if (nA > 0) Array.Copy(filesA, 0, merged, 0, nA);
            if (nB > 0) Array.Copy(filesB, 0, merged, nA, nB);
            return TryLoadFromPool(bucketKey, merged, out selectedRel);
        }

        private AudioClip TryLoadFromTriplePool(string bucketKey, string[] filesA, string[] filesB, string[] filesC, out string selectedRel)
        {
            int nA = filesA?.Length ?? 0;
            int nB = filesB?.Length ?? 0;
            int nC = filesC?.Length ?? 0;
            if (nA + nB + nC <= 0)
            {
                selectedRel = null;
                return null;
            }
            var merged = new string[nA + nB + nC];
            if (nA > 0) Array.Copy(filesA, 0, merged, 0, nA);
            if (nB > 0) Array.Copy(filesB, 0, merged, nA, nB);
            if (nC > 0) Array.Copy(filesC, 0, merged, nA + nB, nC);
            return TryLoadFromPool(bucketKey, merged, out selectedRel);
        }

        private AudioClip TrySelectCustomBreathClip(string voiceKey, TaggedClip template, Player speakerPlayer, out string selectedRel)
        {
            selectedRel = null;
            if (string.IsNullOrEmpty(voiceKey)) return null;
            if (!sourcePhrases.TryGetValue(voiceKey + "/JP", out var phrases) || phrases == null) return null;

            // Optional 4-state breathing slots (OnBreathDeath / OnBreathHurt / OnBreathSprint / OnBreathOk),
            // cleanly falling back to generic OnBreath when a character only ships legacy breath clips.
            int mask = template != null ? template.Mask : 0;
            bool dying = (mask & (int)ETagStatus.Dying) != 0;
            bool hurt = (mask & ((int)ETagStatus.BadlyInjured | (int)ETagStatus.Injured)) != 0;
            bool sprint = (mask & (int)ETagStatus.Combat) != 0;
            if (!dying && !hurt && speakerPlayer != null)
            {
                try
                {
                    var hs = speakerPlayer.HealthStatus;
                    if (hs == ETagStatus.Dying) dying = true;
                    else if (hs == ETagStatus.BadlyInjured || hs == ETagStatus.Injured) hurt = true;
                }
                catch { }
            }

            string[] order = dying
                ? new[] { "OnBreathDeath", "OnBreathHurt", "OnBreath" }
                : hurt
                    ? new[] { "OnBreathHurt", "OnBreath" }
                    : sprint
                        ? new[] { "OnBreathSprint", "OnBreath" }
                        : new[] { "OnBreathOk", "OnBreath" };

            for (int i = 0; i < order.Length; i++)
            {
                string key = order[i];
                if (phrases.TryGetValue(key, out var breathPh) && breathPh?.files != null && breathPh.files.Length > 0)
                {
                    var clip = TryLoadFromPool(voiceKey + "/" + key, breathPh.files, out selectedRel);
                    if (clip != null) return clip;
                }
            }
            return null;
        }

        private AudioClip ResolveBreathTake(string voiceKey, bool enemyPack, TaggedClip template, out string breathRel, Player speakerPlayer = null)
        {
            AudioClip breathClip = TrySelectCustomBreathClip(voiceKey, template, speakerPlayer, out breathRel);
            if (breathClip == null && !enemyPack && voiceKey != "gfl2.commandermale.cn29186")
            {
                var breathEntry = female?.Resolve("OnBreath", template);
                if (breathEntry != null)
                {
                    string bKey = "pcm:breath4s:" + breathEntry.offset;
                    breathClip = CachedClip(bKey) ?? Store(bKey, female.Read(breathEntry, 4));
                    breathRel = "female_bank:OnBreath";
                }
            }
            return breathClip;
        }

        private struct RecentActorDeath
        {
            public string ProfileId;
            public float Time;
            public Vector3 Position;
            public bool FriendlySide;
            public string SkinCharacterId; // "$vanilla" when wearing vanilla appearance
        }

        private readonly List<RecentActorDeath> recentActorDeaths = new List<RecentActorDeath>(16);

        // Only equivalent barks can substitute for a missing or ineligible take.
        // Never infer a kill from a suffix (OnFriendlyDown, TeamKill) or an injury
        // from a broken gun. A failed lookup must not manufacture a combat event.
        private static string[] RelatedVoiceTriggers(string trigger)
        {
            switch (trigger)
            {
                case "OnAgony": case "HurtNearDeath": case "HurtHeavy": case "OnDeath":
                    return new[] { "OnAgony", "HurtNearDeath", "HurtHeavy", "OnBeingHurt" };
                case "HurtMedium": case "HurtLight": case "OnBeingHurt": case "OnBeingHurtDissapoinment":
                case "HandBroken": case "LegBroken": case "Hit":
                    return new[] { "OnBeingHurt", "HurtMedium", "HurtLight" };
                case "LightBleeding": case "HeavyBleeding": return new[] { "Bleeding", "OnBeingHurt" };
                case "Bleeding": return new[] { "OnBeingHurt" };
                case "OnMutter": return new[] { "MumblePhrase" };
                case "MumblePhrase": return new[] { "OnMutter" };
                case "OnEnemyDown": case "EnemyDown": case "ScavDown": case "KnifeKill": case "Killederdeaf":
                    return new[] { "EnemyDown", "OnEnemyDown" };
                case "OnFriendlyDown": case "Mandown": return new[] { "OnFriendlyDown", "Mandown" };
                case "OnFirstContact": case "OnRepeatedContact": case "Scav": case "Boss":
                case "Cultist": case "Zombie": case "Follower": case "InTheFront":
                case "OnSix": case "LeftFlank": case "RightFlank":
                    return new[] { "OnFirstContact", "LocateHostiles" };
                case "OnLostVisual": return new[] { "LostVisual" };
                case "LostVisual": return new[] { "OnLostVisual" };
                case "GoodWork": return new[] { "OnGoodWork" };
                case "OnGoodWork": return new[] { "GoodWork" };
                case "OnWeaponMisfired": case "WeaponBroken": return new[] { "OnWeaponJammed" };
                case "OnWeaponJammed": return new[] { "WeaponBroken" };
                case "OnEnemyGrenade": case "Mine": case "UnderFire": case "Warning":
                    return new[] { "GetInCover", "Attention" };
                case "OnGrenade": return Array.Empty<string>();
                case "GoForward": return new[] { "Gogogo" };
                case "Gogogo": return new[] { "GoForward" };
                case "GetInCover": return new[] { "Attention" };
                case "Stop": return new[] { "HoldPosition" };
                case "Silence": return new[] { "HoldFire" };
                case "OnFight": case "Fire": case "Suppress": return new[] { "OnFight", "Fire" };
                case "OnEnemyConversation": case "Mooing": case "Toxic": return new[] { "Provocation" };
                case "Provocation": return new[] { "Mooing" };
                case "LootKey": case "LootMoney": case "LootWeapon": case "LootBody": return new[] { "LootGeneric" };
                case "LootContainer": return new[] { "OnLoot" };
                case "NeedHelp": case "Help": case "Sos": return new[] { "NeedHelp", "Help", "Sos" };
                // Dedicated cough triggers (SPT 5.0): only cross-fallback between cough variants;
                // never hard-map onto OnBeingHurt grunts!
                case "OnCough": return new[] { "OnTearGasCough" };
                case "OnTearGasCough": return new[] { "OnCough" };
                default: return Array.Empty<string>();
            }
        }

        private AudioClip NeutralBankReply(string character, string trigger, out string selected)
        {
            selected = null;
            if (commanderAddressFilterMode != 1) return null;
            string rel = SquadInteractiveDirector.Instance?.TryPickNeutralBankReply(character, trigger);
            if (string.IsNullOrEmpty(rel)) return null;
            return TryLoadFromPool(character + "/neutral/" + trigger, new[] { rel }, out selected);
        }
        private AudioClip SelectClip(string character, bool isEnemyPack, string trigger, TaggedClip original, out string selectedRelative, string excludedTakeSuffix = null)
        {
            selectedRelative = null;
            if (!string.IsNullOrEmpty(exactRelativeClipOverride))
            {
                string exactRel = exactRelativeClipOverride;
                if (commanderAddressFilterMode != 0 && !AllowsExactAddress(exactRel)) return null;
                if (squadVoiceFilter.Reject(exactRel)) return null;
                if (!HasAudioFile(exactRel))
                    return null;
                try
                {
                    var exactClip = Load(exactRel);
                    if (exactClip != null)
                    {
                        selectedRelative = exactRel;
                        return exactClip;
                    }
                }
                catch (Exception e) { Failure("exact voice file " + exactRel, e); }
                return null;
            }
            if (isEnemyPack)
            {
                if (trigger != "OnBreath" && trigger != "None" && trigger != "PhraseNone" && sourcePhrases.TryGetValue(character + "/JP", out var enemyPhrases))
                {
                    if (enemyPhrases.TryGetValue(trigger, out var directPh) && directPh.files != null && directPh.files.Length > 0)
                    {
                        var directClip = TryLoadFromPool(character + "/" + trigger, directPh.files, out selectedRelative, excludedTakeSuffix);
                        if (directClip != null)
                            return directClip;
                    }
                    var eFallbacks = RelatedVoiceTriggers(trigger);
                    for (int f = 0; f < eFallbacks.Length; f++)
                    {
                        if (eFallbacks[f] == trigger) continue;
                        if (enemyPhrases.TryGetValue(eFallbacks[f], out var fb) && fb.files != null && fb.files.Length > 0)
                        {
                            var fbClip = TryLoadFromPool(character + "/" + eFallbacks[f], fb.files, out selectedRelative, excludedTakeSuffix);
                            if (fbClip != null)
                                return fbClip;
                        }
                    }
                }
                return null;
            }

            if (trigger != "OnBreath" && trigger != "None" && trigger != "PhraseNone" && sourcePhrases.TryGetValue(character + "/JP", out var phrases))
            {
                if (trigger == "Toxic" ||
                    (manualLocalDemandInProgress && character == "gfl2.commandermale.cn29186" &&
                     (trigger == "MumblePhrase" || trigger == "OnMutter" || trigger == "Provocation" || trigger == "Mooing")))
                {
                    phrases.TryGetValue("Provocation", out var provPhrase);
                    phrases.TryGetValue("Toxic", out var toxPhrase);
                    phrases.TryGetValue("Mooing", out var mooPhrase);
                    var toxClip = TryLoadFromTriplePool(character + "/F1HardTaunt", provPhrase?.files, toxPhrase?.files, mooPhrase?.files, out selectedRelative);
                    if (toxClip != null) return toxClip;
                    trigger = "OnFight";
                }
                if (trigger == "OnMutter")
                {
                    phrases.TryGetValue("OnMutter", out var mutPhrase);
                    phrases.TryGetValue("MumblePhrase", out var mumPhrase);
                    var mutClip = TryLoadFromDualPool(character + "/CalmMutter", mutPhrase?.files, mumPhrase?.files, out selectedRelative);
                    if (mutClip != null) return mutClip;
                }
                // The historical storage slot OnEnemyShot contains *incoming* fire for
                // dolls but *confirmed hits* for the male Commander. EFT's hit callback
                // and the sniper warning must never borrow one another's recordings.
                bool commander = character == DollAffinityStore.CommanderCharId;
                if (trigger == "OnEnemyShot" || trigger == "EnemyHit")
                {
                    phrases.TryGetValue("EnemyHit", out var hit);
                    phrases.TryGetValue("OnEnemyShot", out var shot);
                    return TryLoadFromDualPool(character + "/EnemyHit", hit?.files,
                        commander ? shot?.files : null, out selectedRelative);
                }
                if (trigger == "SniperPhrase")
                {
                    phrases.TryGetValue("SniperPhrase", out var sniper);
                    phrases.TryGetValue("OnEnemyShot", out var ambush);
                    var warning = TryLoadFromDualPool(character + "/SniperAmbush", sniper?.files,
                        commander ? null : ambush?.files, out selectedRelative);
                    return warning ?? NeutralBankReply(character, trigger, out selectedRelative);
                }
                if (commander && trigger == "NeedHelp")
                {
                    phrases.TryGetValue("NeedHelp", out var needHelp);
                    phrases.TryGetValue("Help", out var help);
                    phrases.TryGetValue("Sos", out var sos);
                    return TryLoadFromTriplePool(character + "/NeedHelp", needHelp?.files,
                        help?.files, sos?.files, out selectedRelative);
                }
                if (trigger == "MumblePhrase" && original != null && (original.Mask & 4) != 0)
                {
                    phrases.TryGetValue("OnFight", out var fightPhrase);
                    phrases.TryGetValue("Provocation", out var provPhrase);
                    var mumbleClip = TryLoadFromDualPool(character + "/CombatMumble", fightPhrase?.files, provPhrase?.files, out selectedRelative);
                    if (mumbleClip != null) return mumbleClip;
                }
                if (phrases.TryGetValue(trigger, out var phrase) && phrase.files.Length > 0)
                {
                    var mainClip = TryLoadFromPool(character + "/" + trigger, phrase.files, out selectedRelative);
                    if (mainClip != null) return mainClip;
                }

                var fallbacks = RelatedVoiceTriggers(trigger);
                for (int f = 0; f < fallbacks.Length; f++)
                {
                    if (fallbacks[f] == trigger) continue;
                    if (phrases.TryGetValue(fallbacks[f], out var fb) && fb.files.Length > 0)
                    {
                        var fbClip = TryLoadFromPool(character + "/" + fallbacks[f], fb.files, out selectedRelative);
                        if (fbClip != null) return fbClip;
                    }
                }
                return NeutralBankReply(character, trigger, out selectedRelative);
            }

            if (original == null || character == "gfl2.commandermale.cn29186") return null;
            var entry = female?.Resolve(trigger, original);
            if (entry == null) return null;
            string key = "pcm:" + entry.offset;
            return CachedClip(key) ?? Store(key, female.Read(entry));
        }

        private AudioClip Load(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return null;
            relative = relative.Replace('\\', '/').TrimStart('/');
            var cached = CachedClip(relative);
            if (cached != null) return cached;
            var file = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Audio path leaves pack");
            if (!File.Exists(file))
            {
                if (voiceBanks != null && voiceBanks.TryLoadClip(relative, out var bankClip) && bankClip != null)
                {
                    return Store(relative, bankClip);
                }
                return null;
            }
            using (var stream = File.OpenRead(file))
            using (var r = new BinaryReader(stream))
            {
                if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Expected WAV");
                r.ReadInt32();
                if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Expected WAVE");
                int channels = 0, rate = 0, bits = 0;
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
                var wavClip = CreatePcm("GF2 " + relative, data, channels, rate, relative);
                return Store(relative, wavClip);
            }
        }

        internal static string FormatAudioLedger()
        {
            var inst = active;
            if (inst == null) return "AudioCache=0";
            return string.Format("AudioCache={0}({1:F1}MiB)", inst.clips.Count, inst.cacheBytes / 1048576.0);
        }

        internal static AudioClip CreatePcm(string name, byte[] data, int channels, int rate, string lipSyncKey = null)
        {
            var samples = new float[data.Length / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = (short)(data[2 * i] | data[2 * i + 1] << 8) / 32768f;
            if (!string.IsNullOrEmpty(lipSyncKey) &&
                !lipSyncKey.StartsWith("shoes/", StringComparison.OrdinalIgnoreCase) &&
                !lipSyncKey.StartsWith("Consumables/", StringComparison.OrdinalIgnoreCase))
                FacialLipSyncEnvelope.ComputeAndCache(lipSyncKey, samples, samples.Length / channels, channels, rate);
            var clip = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (!clip.SetData(samples, 0)) { UnityEngine.Object.Destroy(clip); throw new InvalidDataException("Cannot initialize " + name); }
            return clip;
        }

        internal void PrewarmForSquad(WardrobeCatalog catalog, IEnumerable<string> squadChoiceIds)
        {
            if (voiceBanks == null || catalog == null || squadChoiceIds == null) return;
            if (AdaptiveMemoryGovernor.ShouldPauseOptionalPrefetch) return;
            long budget = PerformanceProfile.AudioWarmMaxBytes;
            if (budget <= 0) return;
            var footwears = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var voiceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cid in squadChoiceIds)
            {
                var ch = catalog.Find(cid);
                if (ch == null) continue;
                if (!string.IsNullOrEmpty(ch.Skin?.footwear)) footwears.Add(ch.Skin.footwear);
                if (!string.IsNullOrEmpty(ch.Character?.id)) voiceKeys.Add(ch.Character.id);
            }
            var toWarm = new List<string>(256);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Common footsteps (walk/run/slide across core surfaces from manifest.json), round-robin step index so
            // every surface/gait gets its first variants before filling deeper step03..step05 slots.
            string[] coreSurfaces = { "Wood", "Metal", "MetalSolid", "MetalRust", "Dirt", "Tiles", "Grass", "StoneSmall", "Glass", "Water", "Snow" };
            string[] coreGaits = { "walk", "run", "slide" };
            const int maxFootstepVariants = 5;
            const int maxFootstepWarm = 320;
            for (int fi = 0; fi < maxFootstepVariants && toWarm.Count < maxFootstepWarm; fi++)
            {
                foreach (var fw in footwears)
                {
                    string resolvedFw = ResolveParentBucketOwner(fw);
                    for (int si = 0; si < coreSurfaces.Length && toWarm.Count < maxFootstepWarm; si++)
                    {
                        for (int gi = 0; gi < coreGaits.Length && toWarm.Count < maxFootstepWarm; gi++)
                        {
                            StepSet st = null;
                            if (!stepLookup.TryGetValue(fw + "|" + coreSurfaces[si] + "|" + coreGaits[gi], out st) && !string.IsNullOrEmpty(resolvedFw))
                                stepLookup.TryGetValue(resolvedFw + "|" + coreSurfaces[si] + "|" + coreGaits[gi], out st);
                            if (st?.files == null || fi >= st.files.Length)
                                continue;
                            string rel = st.files[fi];
                            if (!string.IsNullOrEmpty(rel) && !clips.ContainsKey(rel) && seen.Add(rel))
                                toWarm.Add(rel);
                        }
                    }
                }
            }
            // High-frequency combat/movement voice triggers (2 clips each per squad member)
            string[] coreTriggers = { "OnFirstContact", "Roger", "OnFight", "OnBeingHurt", "HurtLight", "HurtHeavy", "EnemyDown", "NeedHelp" };
            int maxTotalWarm = toWarm.Count + 80;
            foreach (var vk in voiceKeys)
            {
                if (!sourcePhrases.TryGetValue(vk + "/JP", out var dict) || dict == null) continue;
                for (int ti = 0; ti < coreTriggers.Length && toWarm.Count < maxTotalWarm; ti++)
                {
                    if (!dict.TryGetValue(coreTriggers[ti], out var ph) || ph?.files == null) continue;
                    int take = Math.Min(2, ph.files.Length);
                    for (int fi = 0; fi < take && toWarm.Count < maxTotalWarm; fi++)
                    {
                        string rel = ph.files[fi];
                        if (!string.IsNullOrEmpty(rel) && !clips.ContainsKey(rel) && seen.Add(rel))
                            toWarm.Add(rel);
                    }
                }
            }
            if (toWarm.Count > 0)
                voiceBanks.PrewarmAsync(toWarm, budget);
        }

        internal void ReleaseIdleRaidCache()
        {
            voiceBanks?.ClearWarmCache();
            if (clips.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            var toRemove = new List<string>(clips.Count);
            foreach (var kv in clips)
            {
                var c = kv.Value;
                if (c == null || c.Clip == null || now >= c.PlayEndAt)
                    toRemove.Add(kv.Key);
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                string key = toRemove[i];
                if (clips.TryGetValue(key, out var old))
                {
                    if (old != null)
                    {
                        cacheBytes = Math.Max(0L, cacheBytes - old.Bytes);
                        if (old.Clip != null) UnityEngine.Object.Destroy(old.Clip);
                    }
                    clips.Remove(key);
                }
            }
        }

        private AudioClip CachedClip(string key)
        {
            if (!clips.TryGetValue(key, out var entry)) return null;
            if (entry == null || entry.Clip == null || entry.Clip.samples <= 0 || entry.Clip.length <= 0.005f)
            {
                if (entry != null) cacheBytes = Math.Max(0L, cacheBytes - entry.Bytes);
                clips.Remove(key);
                return null;
            }
            float now = Time.realtimeSinceStartup;
            entry.SafeAfter = now + Math.Max(60f, entry.Clip.length * 3);
            entry.PlayEndAt = now + entry.Clip.length + 1.5f;
            return entry.Clip;
        }

        private AudioClip Store(string key, AudioClip clip)
        {
            if (clip != null) clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            float now = Time.realtimeSinceStartup;
            long limit = Math.Max(16L * 1024 * 1024, MaxCacheBytes);
            if (cacheBytes > limit)
            {
                foreach (string expired in clips.Where(p => p.Value.SafeAfter < now).Select(p => p.Key).ToArray())
                {
                    var old = clips[expired];
                    cacheBytes = Math.Max(0L, cacheBytes - old.Bytes);
                    clips.Remove(expired);
                    UnityEngine.Object.Destroy(old.Clip);
                }
            }
            var value = new Cached { Clip = clip, Bytes = checked(clip.samples * clip.channels * 4), SafeAfter = now + Math.Max(60f, clip.length * 3), PlayEndAt = now + clip.length + 1.5f };
            if (clips.TryGetValue(key, out var existing))
            {
                cacheBytes -= existing.Bytes;
                if (existing.Clip != null && existing.Clip != clip) UnityEngine.Object.Destroy(existing.Clip);
            }
            clips[key] = value;
            cacheBytes += value.Bytes;
            return clip;
        }

        private void Failure(string key, Exception e)
        {
            if (failures.Add(key)) Rendering.Plugin.Log?.LogWarning("Character audio kept native " + key + ": " + e.Message);
        }

        internal IReadOnlyDictionary<string, Phrase> GetVoicePhrases(string voiceKey)
        {
            if (!string.IsNullOrEmpty(voiceKey) && sourcePhrases.TryGetValue(voiceKey + "/JP", out var dict))
                return dict;
            return null;
        }

        // Back-up Chinese takes are available to manual audition only. Do not add them to
        // sourcePhrases: live trigger selection is deliberately JP-only.
        internal IEnumerable<Phrase> GetChineseArchivePhrases(string character)
        {
            if (manifest?.voices == null || string.IsNullOrEmpty(character)) yield break;
            foreach (var set in manifest.voices)
            {
                if (set?.character != character || set.phrases == null ||
                    !string.Equals(set.language, "CN", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var phrase in set.phrases)
                    if (phrase?.files != null) yield return phrase;
            }
        }
        internal AudioClip LoadPreviewClip(string relativeWavPath)
        {
            if (string.IsNullOrEmpty(relativeWavPath)) return null;
            try { return Load(relativeWavPath.Replace('/', Path.DirectorySeparatorChar)); }
            catch { return null; }
        }

        private void OnTeammateVoiceVolumeChanged(object sender, EventArgs args)
        {
            if (teammateVoiceVolumeConfig != null)
                SetTeammateVoiceScale(teammateVoiceVolumeConfig.Value);
        }

        public void Dispose()
        {
            if (teammateVoiceVolumeConfig != null)
                teammateVoiceVolumeConfig.SettingChanged -= OnTeammateVoiceVolumeChanged;
            for (int i = 0; i < activeFriendlySpeechStates.Count; i++)
                ClearFriendlySpeechState(activeFriendlySpeechStates[i]);
            activeFriendlySpeechStates.Clear();
            DisposeVoiceOutputs();
            hooks.UnpatchSelf();
            if (active == this) active = null;
            step = default;
            knownStepSources.Clear();
            knownObservedStepSources.Clear();
            if (localDeathAudioGo != null) { UnityEngine.Object.Destroy(localDeathAudioGo); localDeathAudioGo = null; localDeathAudioSource = null; }
            if (localSpeechAudioGo != null) { UnityEngine.Object.Destroy(localSpeechAudioGo); localSpeechAudioGo = null; localSpeechAudioSource = null; }
            if (squadRadioAudioGo != null) { UnityEngine.Object.Destroy(squadRadioAudioGo); squadRadioAudioGo = null; squadRadioAudioSources = null; squadRadioSlotSpeakers = null; squadRadioSlotStartTimes = null; }
            if (silentDeathPlaceholder != null) { UnityEngine.Object.Destroy(silentDeathPlaceholder); silentDeathPlaceholder = null; }
            foreach (var c in clips.Values) if (c?.Clip != null) UnityEngine.Object.Destroy(c.Clip);
            clips.Clear();
            voiceBanks?.Dispose();
            female?.Dispose();
        }
    }
}
