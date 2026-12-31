using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.NextObservedPlayer;
using EFT.Settings;
using EFT.Settings.Sound;
using EFT.UI.Gestures;
using EFT.Vaulting;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed partial class CharacterAudio : IDisposable
{
	[Serializable]
	internal sealed class Manifest
	{
		public int version;

		public VoiceSet[] voices;

		public StepSet[] footsteps;
	}

	[Serializable]
	internal sealed class VoiceSet
	{
		public string character;

		public string language;

		public Phrase[] phrases;
	}

	[Serializable]
	internal sealed class Phrase
	{
		public string trigger;

		public string cue;

		public string[] files;
	}

	[Serializable]
	internal sealed class StepSet
	{
		public string footwear;

		public string gait;

		public string surface;

		public string[] files;

		[NonSerialized]
		internal string CachedBucketKey;
	}

	private sealed class Cached
	{
		internal AudioClip Clip;

		internal float SafeAfter;

		internal float PlayEndAt;

		internal int Bytes;
	}

	private sealed class SavedMetaXrState
	{
		internal float OrigGainBoostDb;

		internal float OrigReverbSendDb;

		internal bool ModifiedByUs;

		internal bool ReleaseHooked;
	}

	private struct SpeakerPlayState
	{
		public EPhraseTrigger? TriggerOverride;

		public string CustomKeyOverride;

		public string ExactClipOverride;

		public string ExactLabelOverride;

		public string CallSource;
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

	private struct EnemySpatialVoiceEvent
	{
		public string Category;

		public string VoiceKey;

		public Vector3 Position;

		public float Time;

		public BaseSpeaker Speaker;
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

	private sealed class SpeakerOwner
	{
		internal Player Player;

		internal string Profile;

		internal string Equipment;

		internal bool Own;

		internal EPlayerSide Side;
	}

	private struct RecentActorDeath
	{
		public string ProfileId;

		public float Time;

		public Vector3 Position;

		public bool FriendlySide;

		public string SkinCharacterId;
	}

	private static CharacterAudio active;

	private readonly DestroyerAppearance owner;

	private readonly string root;

	private readonly Manifest manifest;

	private readonly FemaleVoiceBank female;

	private readonly VoiceBankArchive voiceBanks;

	private readonly Dictionary<string, Dictionary<string, Phrase>> sourcePhrases = new Dictionary<string, Dictionary<string, Phrase>>(StringComparer.Ordinal);

	private readonly Dictionary<string, StepSet> stepLookup = new Dictionary<string, StepSet>(StringComparer.Ordinal);

	private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.audio");

	internal static long MaxCacheBytes = 100663296L;

	private readonly Dictionary<string, Cached> clips = new Dictionary<string, Cached>();

	private long cacheBytes;

	private readonly HashSet<string> failures = new HashSet<string>();

	private static bool metaXrLookupDone;

	private static readonly FieldInfo betterSourceSpatializerField = AccessTools.Field(typeof(BetterSource), "Spatializer");

	private static readonly ConditionalWeakTable<BetterSource, SavedMetaXrState> savedMetaXrBySource = new ConditionalWeakTable<BetterSource, SavedMetaXrState>();

	private static FieldInfo metaSpatialSourceField;

	private static PropertyInfo metaGainBoostProp;

	private static PropertyInfo metaReverbSendProp;

	private static readonly EPhraseTrigger[] AllSpeechTriggers = BuildAllSpeechTriggers();

	[ThreadStatic]
	private static ObservedPlayerAudioController observedSteps;

	[ThreadStatic]
	private static Player localSteps;

	[ThreadStatic]
	private static EPhraseTrigger? activeTriggerOverride;

	[ThreadStatic]
	private static string customTriggerKeyOverride;

	[ThreadStatic]
	private static string exactRelativeClipOverride;

	[ThreadStatic]
	private static string exactTriggerLabelOverride;

	[ThreadStatic]
	private static string activeCallSource;

	[ThreadStatic]
	private static bool disallowActiveGlobalClip;

	[ThreadStatic]
	private static int commanderAddressFilterMode;

	[ThreadStatic]
	private static SquadVoiceFilter squadVoiceFilter;

	[ThreadStatic]
	private static bool lastMapVoicePlayed;

	[ThreadStatic]
	private static float lastMapVoiceDuration;

	private static bool stepFieldRefsInit;

	private static AccessTools.FieldRef<object, object> refStepSource;

	private static AccessTools.FieldRef<object, object> refSurface;

	private static AccessTools.FieldRef<object, object> refObsStepSource;

	private static AccessTools.FieldRef<object, object> refObsView;

	private static AccessTools.FieldRef<object, object> refObsSurface;

	private static AccessTools.FieldRef<ObservedPlayerAudioController, BaseBallistic.ESurfaceSound> refObsGround;

	private static readonly Dictionary<int, string> surfaceNameCache = new Dictionary<int, string>(32);

	private static readonly Dictionary<BetterSource, Player> knownStepSources = new Dictionary<BetterSource, Player>(64);

	[ThreadStatic]
	private static StepContext step;

	private readonly Dictionary<string, int> phraseCursors = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly Dictionary<string, float> globalClipLastStart = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, float> globalClipEndTimes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

	private readonly List<EnemySpatialVoiceEvent> enemySpatialEvents = new List<EnemySpatialVoiceEvent>(24);

	private float nextSquadFriendlyGrenadeDodgeAt;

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

	[ThreadStatic]
	private static bool manualLocalDemandInProgress;

	[ThreadStatic]
	internal static bool ExplicitEscortScriptedSay;

	private static readonly EBodyPart[] BleedCheckParts = new EBodyPart[7]
	{
		EBodyPart.Head,
		EBodyPart.Chest,
		EBodyPart.Stomach,
		EBodyPart.LeftArm,
		EBodyPart.RightArm,
		EBodyPart.LeftLeg,
		EBodyPart.RightLeg
	};

	private readonly Dictionary<BaseSpeaker, SpeakerOwner> speakers = new Dictionary<BaseSpeaker, SpeakerOwner>();

	private GameWorld speakerWorld;

	private readonly List<RecentActorDeath> recentActorDeaths = new List<RecentActorDeath>(16);

	private static FieldInfo SpeechSource => EftReflectionBindings.PlayerSpeechSourceField;

	private static FieldInfo StepSource => EftReflectionBindings.PlayerStepSourceField;

	private static FieldInfo Surface => EftReflectionBindings.PlayerCurrentSurfaceSetField;

	private static FieldInfo ObservedView => EftReflectionBindings.ObservedViewField;

	private static FieldInfo ObservedSpeaker => EftReflectionBindings.ObservedSpeakerField;

	private static FieldInfo ObservedStepSource => EftReflectionBindings.ObservedStepSourceField;

	private static FieldInfo ObservedSurface => EftReflectionBindings.ObservedSurfaceSetField;

	private static FieldInfo ObservedGround => EftReflectionBindings.ObservedGroundField;

	private static FieldInfo GesturesMenuAvailableField => EftReflectionBindings.GesturesMenuAvailableField;

	private static FieldInfo GesturesQuickAvailableField => EftReflectionBindings.GesturesQuickAvailableField;

	private static FieldInfo SpeakerImportanceField => EftReflectionBindings.SpeakerImportanceField;

	internal float LastLocalVoiceActivityTime => lastLocalVoiceActivityTime;

	internal bool IsAnyFriendlySpeakingRightNow
	{
		get
		{
			float unscaledTime = Time.unscaledTime;
			if (!(unscaledTime < localSpeechEndTime - 0.08f))
			{
				return unscaledTime < nearbyNpcSpeechEndTime - 0.08f;
			}
			return true;
		}
	}

	internal string Language => "JP";

	internal bool Footsteps => true;

	private static EPhraseTrigger[] BuildAllSpeechTriggers()
	{
		List<EPhraseTrigger> list = new List<EPhraseTrigger>(110);
		foreach (EPhraseTrigger value in Enum.GetValues(typeof(EPhraseTrigger)))
		{
			if (value != EPhraseTrigger.None && value != EPhraseTrigger.PhraseNone && value != EPhraseTrigger.OnBreath)
			{
				list.Add(value);
			}
		}
		return list.ToArray();
	}

	private static AccessTools.FieldRef<object, object> TryRefObj(FieldInfo fi)
	{
		if (fi == null || fi.DeclaringType == null || fi.FieldType.IsValueType)
		{
			return null;
		}
		try
		{
			return AccessTools.FieldRefAccess<object>(fi.DeclaringType, fi.Name);
		}
		catch
		{
			return null;
		}
	}

	private static AccessTools.FieldRef<object, object> localSeasonLayer, observedSeasonLayer;

	// Winter scenery can cover an asphalt or dirt collider. Respect EFT's roof test
	// and leave its separate seasonal audio source and movement volume alone.
	internal static bool SnowFooting(string surface, ESeasonStatus season, EnvironmentType environment, bool underRoof)
	{
		if (season != ESeasonStatus.Winter || environment != EnvironmentType.Outdoor || underRoof) return false;
		switch (surface)
		{
			case "Asphalt": case "Concrete": case "Gravel": case "Soil": case "Grass":
				return true;
			default: return false;
		}
	}

	private static void EnsureStepFieldRefs()
	{
		if (stepFieldRefsInit)
		{
			return;
		}
		stepFieldRefsInit = true;
		localSeasonLayer = TryRefObj(AccessTools.Field(typeof(Player), "_specificStepAudioController"));
		observedSeasonLayer = TryRefObj(AccessTools.Field(typeof(ObservedPlayerAudioController), "_specificStepAudioController"));
		refStepSource = TryRefObj(StepSource);
		refSurface = TryRefObj(Surface);
		refObsStepSource = TryRefObj(ObservedStepSource);
		refObsView = TryRefObj(ObservedView);
		refObsSurface = TryRefObj(ObservedSurface);
		FieldInfo observedGround = ObservedGround;
		if (!(observedGround != null) || !(observedGround.FieldType == typeof(BaseBallistic.ESurfaceSound)))
		{
			return;
		}
		try
		{
			refObsGround = AccessTools.FieldRefAccess<ObservedPlayerAudioController, BaseBallistic.ESurfaceSound>(observedGround.Name);
		}
		catch
		{
		}
	}

	private static string GetSurfaceName(BaseBallistic.ESurfaceSound s)
	{
		int key = (int)s;
		if (surfaceNameCache.TryGetValue(key, out var value))
		{
			return value;
		}
		value = s.ToString();
		surfaceNameCache[key] = value;
		return value;
	}

	private static string GetBucketKey(StepSet s)
	{
		if (s.CachedBucketKey == null)
		{
			s.CachedBucketKey = "step:" + s.footwear + "/" + s.surface + "/" + s.gait;
		}
		return s.CachedBucketKey;
	}

	private static void SanitizeVoicePhrases(Dictionary<string, Phrase> dict)
	{
		if (dict == null)
		{
			return;
		}
		if (dict.TryGetValue("OnDeath", out var value) && value?.files != null && value.files.Length != 0)
		{
			HashSet<string> deathSet = new HashSet<string>(value.files, StringComparer.OrdinalIgnoreCase);
			string[] array = new string[6] { "HurtLight", "HurtMedium", "HurtHeavy", "HurtNearDeath", "OnAgony", "OnBeingHurt" };
			for (int i = 0; i < array.Length; i++)
			{
				if (dict.TryGetValue(array[i], out var value2) && value2?.files != null && value2.files.Length > 1)
				{
					string[] array2 = value2.files.Where((string f) => !deathSet.Contains(f)).ToArray();
					if (array2.Length != 0 && array2.Length != value2.files.Length)
					{
						value2.files = array2;
					}
				}
			}
		}
		if (dict.TryGetValue("OnMutter", out var value3) && value3?.files != null && value3.files.Length != 0 && dict.TryGetValue("OnEnemyConversation", out var value4) && value4?.files != null && value4.files.Length > 1)
		{
			HashSet<string> mutterSet = new HashSet<string>(value3.files, StringComparer.OrdinalIgnoreCase);
			string[] array3 = value4.files.Where((string f) => !mutterSet.Contains(f)).ToArray();
			if (array3.Length != 0 && array3.Length != value4.files.Length)
			{
				value4.files = array3;
			}
		}
	}

	internal static int ComputeInjurySeverity(Player player)
	{
		if (player == null)
		{
			return 0;
		}
		IHealthController healthController = player.HealthController;
		if (healthController == null || !healthController.IsAlive)
		{
			return 4;
		}
		try
		{
			ETagStatus healthStatus = player.HealthStatus;
			float normalized = healthController.GetBodyPartHealth(EBodyPart.Common).Normalized;
			float normalized2 = healthController.GetBodyPartHealth(EBodyPart.Chest).Normalized;
			float normalized3 = healthController.GetBodyPartHealth(EBodyPart.Head).Normalized;
			int num = 0;
			if (healthController.GetBodyPartHealth(EBodyPart.LeftArm).Current <= 0.01f)
			{
				num++;
			}
			if (healthController.GetBodyPartHealth(EBodyPart.RightArm).Current <= 0.01f)
			{
				num++;
			}
			if (healthController.GetBodyPartHealth(EBodyPart.LeftLeg).Current <= 0.01f)
			{
				num++;
			}
			if (healthController.GetBodyPartHealth(EBodyPart.RightLeg).Current <= 0.01f)
			{
				num++;
			}
			if (healthController.GetBodyPartHealth(EBodyPart.Stomach).Current <= 0.01f)
			{
				num++;
			}
			if (healthStatus == ETagStatus.Dying || normalized <= 0.35f || normalized2 <= 0.25f || normalized3 <= 0.3f || num >= 3)
			{
				return 3;
			}
			if (healthStatus == ETagStatus.BadlyInjured || normalized <= 0.62f || num >= 1)
			{
				return 2;
			}
			return 1;
		}
		catch
		{
			return 1;
		}
	}

	internal static bool IsKillOrMilestoneKey(string key)
	{
		switch (key)
		{
		default:
			return key == "OnGrenade";
		case "OnEnemyDown":
		case "EnemyDown":
		case "ScavDown":
		case "OnGoodWork":
		case "GoodWork":
		case "Killederdeaf":
		case "KnifeKill":
		case "ExitLocated":
		case "Mandown":
		case "Alone":
		case "Provocation":
			return true;
		}
	}

	internal static bool IsLightFlinchOrAmbientKey(string key)
	{
		switch (key)
		{
		default:
			return key == "OnBreath";
		case "OnBeingHurt":
		case "HurtLight":
		case "OnEnemyShot":
		case "OnMutter":
		case "MumblePhrase":
			return true;
		}
	}

	internal bool PlayCustomTrigger(Player player, string triggerKey, bool urgent = false)
		=> PlayTriggerCore(player, triggerKey, urgent, automatic: false);

	private bool PlayTriggerCore(Player player, string triggerKey, bool urgent, bool automatic)
	{
		if (player == null || player.Speaker == null || string.IsNullOrEmpty(triggerKey))
		{
			return false;
		}
		IHealthController healthController = player.HealthController;
		if (healthController != null && !healthController.IsAlive)
		{
			return false;
		}
		BaseSpeaker speaker = player.Speaker;
		WardrobeChoice wardrobeChoice = SpeakerChoice(speaker) ?? owner?.AudioChoice(player);
		if (wardrobeChoice == null)
		{
			return false;
		}
		if (ShouldBlockDuplicateSevereHurt(speaker, triggerKey, Time.unscaledTime))
		{
			VoiceDisposition disp = ResolveVoiceDisposition(speaker, player, wardrobeChoice);
			LogTelemetry(speaker, player, wardrobeChoice, disp, "Mod.VoiceEvent", triggerKey, triggerKey, "SKIPPED_SEVERE_HURT_CD");
			return false;
		}
		bool flag = urgent || (IsKillOrMilestoneKey(triggerKey) && CanPreemptLowPrioritySpeech(speaker));
		if (!flag && IsSpeakerActive(speaker, out var remaining))
		{
			return false;
		}
		if (!HasTriggerClip(player, triggerKey))
		{
			return false;
		}
		if (speaker.PhrasesBanks == null || speaker.PhrasesBanks.Count == 0)
		{
			return false;
		}
		EPhraseTrigger ePhraseTrigger = EPhraseTrigger.OnMutter;
		if (!speaker.PhrasesBanks.TryGetValue(ePhraseTrigger, out var value) || value?.Clips == null || value.Clips.Length == 0)
		{
			bool flag2 = false;
			foreach (KeyValuePair<EPhraseTrigger, TagBank> phrasesBank in speaker.PhrasesBanks)
			{
				if (phrasesBank.Value?.Clips != null && phrasesBank.Value.Clips.Length != 0)
				{
					ePhraseTrigger = phrasesBank.Key;
					flag2 = true;
					if (phrasesBank.Value.ChainEvent == null || phrasesBank.Value.ChainEvent.Probability <= 0)
					{
						break;
					}
				}
			}
			if (!flag2)
			{
				return false;
			}
		}
		string text = customTriggerKeyOverride;
		string text2 = activeCallSource;
		bool flag3 = lastMapVoicePlayed;
		try
		{
			if (flag)
			{
				if (IsSpeakerActive(speaker, out remaining))
				{
					StopSpeakerSpeech(speaker, player);
				}
				else
				{
					speaker.QueuedEvent = EPhraseTrigger.None;
				}
			}
			customTriggerKeyOverride = triggerKey;
			activeCallSource = automatic ? "Mod.VoiceEvent.Auto" : "Mod.VoiceEvent";
			lastMapVoicePlayed = false;
			speaker.PlayDirect(ePhraseTrigger, 0);
			if (lastMapVoicePlayed)
			{
				try
				{
					SpeakerImportanceField?.SetValue(speaker, urgent ? 95 : (flag ? 75 : 55));
				}
				catch
				{
				}
				if (player.IsYourPlayer)
				{
					lastLocalVoiceActivityTime = Time.unscaledTime;
				}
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
			customTriggerKeyOverride = text;
			activeCallSource = text2;
			lastMapVoicePlayed = flag3;
		}
	}

	internal bool PlayStandardTrigger(Player player, EPhraseTrigger trigger, bool urgent = false)
	{
		return PlayCustomTrigger(player, trigger.ToString(), urgent);
	}

	internal bool PlayExactRelativeClip(Player player, string relativeWavPath, bool urgent, out float clipDuration, string triggerLabel = null)
	{
		clipDuration = 0f;
		if (player == null || player.Speaker == null || string.IsNullOrEmpty(relativeWavPath))
		{
			return false;
		}
		IHealthController healthController = player.HealthController;
		if (healthController != null && !healthController.IsAlive)
		{
			return false;
		}
		BaseSpeaker speaker = player.Speaker;
		if ((SpeakerChoice(speaker) ?? owner?.AudioChoice(player)) == null)
		{
			return false;
		}
		if (!urgent && IsSpeakerActive(speaker, out var remaining) && !CanPreemptLowPrioritySpeech(speaker, 0.3f))
		{
			return false;
		}
		if (speaker.PhrasesBanks == null || speaker.PhrasesBanks.Count == 0)
		{
			return false;
		}
		EPhraseTrigger ePhraseTrigger = EPhraseTrigger.OnMutter;
		if (!speaker.PhrasesBanks.TryGetValue(ePhraseTrigger, out var value) || value?.Clips == null || value.Clips.Length == 0)
		{
			bool flag = false;
			foreach (KeyValuePair<EPhraseTrigger, TagBank> phrasesBank in speaker.PhrasesBanks)
			{
				if (phrasesBank.Value?.Clips != null && phrasesBank.Value.Clips.Length != 0)
				{
					ePhraseTrigger = phrasesBank.Key;
					flag = true;
					if (phrasesBank.Value.ChainEvent == null || phrasesBank.Value.ChainEvent.Probability <= 0)
					{
						break;
					}
				}
			}
			if (!flag)
			{
				return false;
			}
		}
		string text = customTriggerKeyOverride;
		string text2 = exactRelativeClipOverride;
		string text3 = exactTriggerLabelOverride;
		string text4 = activeCallSource;
		bool flag2 = lastMapVoicePlayed;
		float num = lastMapVoiceDuration;
		try
		{
			Track(player);
			if (IsSpeakerActive(speaker, out remaining))
			{
				StopSpeakerSpeech(speaker, player);
			}
			else if (urgent)
			{
				speaker.QueuedEvent = EPhraseTrigger.None;
			}
			customTriggerKeyOverride = "OnMutter";
			exactRelativeClipOverride = relativeWavPath.Replace('\\', '/');
			exactTriggerLabelOverride = (string.IsNullOrEmpty(triggerLabel) ? "InteractionLine" : triggerLabel);
			activeCallSource = "Mod.InteractionV2";
			lastMapVoicePlayed = false;
			lastMapVoiceDuration = 0f;
			speaker.PlayDirect(ePhraseTrigger, 0);
			if (lastMapVoicePlayed)
			{
				clipDuration = ((lastMapVoiceDuration > 0.15f) ? lastMapVoiceDuration : 2.2f);
				try
				{
					SpeakerImportanceField?.SetValue(speaker, urgent ? 96 : 72);
				}
				catch
				{
				}
				float unscaledTime = Time.unscaledTime;
				if (player.IsYourPlayer)
				{
					lastLocalVoiceActivityTime = unscaledTime;
					nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, unscaledTime + clipDuration + 4.5f);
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
			customTriggerKeyOverride = text;
			exactRelativeClipOverride = text2;
			exactTriggerLabelOverride = text3;
			activeCallSource = text4;
			lastMapVoicePlayed = flag2;
			lastMapVoiceDuration = num;
		}
	}

	private bool IsSpeakerActive(BaseSpeaker speaker, out float remaining)
	{
		remaining = 0f;
		if (speaker == null)
		{
			return false;
		}
		if (speakerActiveTrigger.TryGetValue(speaker, out var value) && value == EPhraseTrigger.OnBreath)
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		float a = (speaker.Speaking ? Mathf.Max(0f, speaker.TimeLeft) : 0f);
		float value2;
		float b = (speakerEndTimes.TryGetValue(speaker, out value2) ? Mathf.Max(0f, value2 - unscaledTime) : 0f);
		remaining = Mathf.Max(a, b);
		return remaining > 0.1f;
	}

	private bool CanPreemptLowPrioritySpeech(BaseSpeaker speaker, float minElapsedSec = 0.45f)
	{
		if (speaker == null)
		{
			return true;
		}
		if (!IsSpeakerActive(speaker, out var _))
		{
			return true;
		}
		if (!speakerActiveTrigger.TryGetValue(speaker, out var value))
		{
			return false;
		}
		float speakerElapsed = GetSpeakerElapsed(speaker);
		switch (value)
		{
		case EPhraseTrigger.OnWeaponReload:
			return speakerElapsed >= Mathf.Max(minElapsedSec, 0.6f);
		default:
			if (value != EPhraseTrigger.MumblePhrase)
			{
				return false;
			}
			goto case EPhraseTrigger.OnBeingHurt;
		case EPhraseTrigger.OnBeingHurt:
		case EPhraseTrigger.OnEnemyShot:
		case EPhraseTrigger.OnMutter:
		case EPhraseTrigger.OnBreath:
		case EPhraseTrigger.HurtLight:
			return speakerElapsed >= minElapsedSec;
		}
	}

	private void StopSpeakerSpeech(BaseSpeaker speaker, Player playerHint = null)
	{
		if (speaker == null)
		{
			return;
		}
		try
		{
			speaker.QueuedEvent = EPhraseTrigger.None;
			speaker.Shut();
		}
		catch
		{
		}
		try
		{
			Player player = playerHint;
			if (player == null && speakers.TryGetValue(speaker, out var value))
			{
				player = value.Player;
			}
			if (player != null)
			{
				FacialExpressionEngine.NotifyVoiceStopped(player);
			}
			if (player != null && SpeechSource?.GetValue(player) is BetterSource betterSource && betterSource.source1 != null && betterSource.source1.isPlaying)
			{
				betterSource.source1.Stop();
			}
		}
		catch
		{
		}
		if (IsSpeakerLocal(speaker) || (playerHint != null && playerHint.IsYourPlayer))
		{
			StopLocalDirectVoice();
		}
		StopSquadRadioForSpeaker(speaker);
		speakerEndTimes.Remove(speaker);
		speakerActiveTrigger.Remove(speaker);
	}

	private float GetOverallVolumeScale()
	{
		float result = 1f;
		try
		{
			if (Singleton<SettingsManager>.Instantiated)
			{
				SoundSettingsGroup soundSettingsGroup = Singleton<SettingsManager>.Instance?.Sound?.Settings;
				if (soundSettingsGroup?.OverallVolume != null)
				{
					int num = Mathf.Clamp(soundSettingsGroup.OverallVolume, 0, 10);
					result = ((num == 0) ? 0f : Mathf.Clamp01((float)num / 10f));
				}
			}
		}
		catch
		{
		}
		return result;
	}

	private void StopLocalDirectVoice()
	{
		if (localSpeechAudioSource != null)
		{
			try
			{
				localSpeechAudioSource.Stop();
				localSpeechAudioSource.clip = null;
			}
			catch
			{
			}
		}
	}

	private void PlayLocalDirectVoiceClip(AudioClip clip)
	{
		if (clip == null)
		{
			return;
		}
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
				localSpeechAudioSource.bypassEffects = true;
				localSpeechAudioSource.bypassListenerEffects = true;
				localSpeechAudioSource.bypassReverbZones = true;
				localSpeechAudioSource.outputAudioMixerGroup = null;
				localSpeechAudioSource.priority = 32;
			}
			float num = GetOverallVolumeScale() * 0.85f;
			localSpeechAudioSource.Stop();
			if (num <= 0.001f)
			{
				localSpeechAudioSource.clip = null;
				return;
			}
			localSpeechAudioSource.clip = clip;
			localSpeechAudioSource.volume = num;
			localSpeechAudioSource.Play();
		}
		catch (Exception e)
		{
			Failure("local direct voice", e);
		}
	}

	private void StopSquadRadioForSpeaker(BaseSpeaker speaker)
	{
		if (speaker == null || squadRadioAudioSources == null || squadRadioSlotSpeakers == null)
		{
			return;
		}
		for (int i = 0; i < squadRadioAudioSources.Length; i++)
		{
			if (squadRadioSlotSpeakers[i] != speaker)
			{
				continue;
			}
			squadRadioSlotSpeakers[i] = null;
			if (squadRadioSlotStartTimes != null && i < squadRadioSlotStartTimes.Length)
			{
				squadRadioSlotStartTimes[i] = 0f;
			}
			AudioSource audioSource = squadRadioAudioSources[i];
			if (audioSource != null)
			{
				try
				{
					audioSource.Stop();
					audioSource.clip = null;
				}
				catch
				{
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
				AudioSource audioSource = squadRadioAudioSources[i];
				if (audioSource != null)
				{
					try
					{
						audioSource.Stop();
						audioSource.clip = null;
					}
					catch
					{
					}
				}
			}
		}
		if (squadRadioSlotSpeakers != null)
		{
			Array.Clear(squadRadioSlotSpeakers, 0, squadRadioSlotSpeakers.Length);
		}
		if (squadRadioSlotStartTimes != null)
		{
			Array.Clear(squadRadioSlotStartTimes, 0, squadRadioSlotStartTimes.Length);
		}
	}

	private void EnsureSquadRadioPool()
	{
		if (!(squadRadioAudioGo != null) || squadRadioAudioSources == null || squadRadioAudioSources.Length != 4)
		{
			if (squadRadioAudioGo != null)
			{
				UnityEngine.Object.Destroy(squadRadioAudioGo);
			}
			squadRadioAudioGo = new GameObject("GFL2_SquadRadioEarpiece");
			UnityEngine.Object.DontDestroyOnLoad(squadRadioAudioGo);
			squadRadioAudioSources = new AudioSource[4];
			squadRadioSlotSpeakers = new BaseSpeaker[4];
			squadRadioSlotStartTimes = new float[4];
			for (int i = 0; i < 4; i++)
			{
				AudioSource audioSource = squadRadioAudioGo.AddComponent<AudioSource>();
				audioSource.playOnAwake = false;
				audioSource.loop = false;
				audioSource.spatialBlend = 0f;
				audioSource.spatialize = false;
				audioSource.bypassEffects = true;
				audioSource.bypassListenerEffects = true;
				audioSource.bypassReverbZones = true;
				audioSource.outputAudioMixerGroup = null;
				audioSource.priority = 48;
				squadRadioAudioSources[i] = audioSource;
			}
		}
	}

	private void PlaySquadRadioEarpieceAssist(BaseSpeaker speaker, AudioClip clip, float distMeters)
	{
		if (clip == null)
		{
			return;
		}
		if (speaker != null)
		{
			StopSquadRadioForSpeaker(speaker);
		}
		if (distMeters <= 8f || distMeters >= 125f)
		{
			return;
		}
		try
		{
			float overallVolumeScale = GetOverallVolumeScale();
			if (overallVolumeScale <= 0.001f)
			{
				return;
			}
			float num = Mathf.Clamp01((distMeters - 8f) / 24f);
			float num2 = ((distMeters > 115f) ? Mathf.Clamp01((125f - distMeters) / 10f) : 1f);
			float num3 = 0.48f * num * num2 * overallVolumeScale;
			if (num3 <= 0.001f)
			{
				return;
			}
			EnsureSquadRadioPool();
			int num4 = -1;
			for (int i = 0; i < squadRadioAudioSources.Length; i++)
			{
				if (squadRadioAudioSources[i] == null || !squadRadioAudioSources[i].isPlaying)
				{
					num4 = i;
					break;
				}
			}
			if (num4 < 0)
			{
				num4 = 0;
				float num5 = squadRadioSlotStartTimes[0];
				for (int j = 1; j < squadRadioSlotStartTimes.Length; j++)
				{
					if (squadRadioSlotStartTimes[j] < num5)
					{
						num5 = squadRadioSlotStartTimes[j];
						num4 = j;
					}
				}
			}
			AudioSource obj = squadRadioAudioSources[num4];
			obj.Stop();
			obj.clip = clip;
			obj.volume = num3;
			obj.Play();
			squadRadioSlotSpeakers[num4] = speaker;
			squadRadioSlotStartTimes[num4] = Time.unscaledTime;
		}
		catch
		{
		}
	}

	internal bool TryGetLocalSpeechRemaining(out float remaining)
	{
		remaining = 0f;
		Player player = CurrentWorld()?.MainPlayer;
		if (player == null || player.Speaker == null)
		{
			return false;
		}
		return IsSpeakerActive(player.Speaker, out remaining);
	}

	private int CountActiveFriendlySpeakers(BaseSpeaker excludeSpeaker, float now)
	{
		int num = 0;
		foreach (KeyValuePair<BaseSpeaker, float> speakerEndTime in speakerEndTimes)
		{
			BaseSpeaker key = speakerEndTime.Key;
			if (key != null && key != excludeSpeaker && !(speakerEndTime.Value <= now + 0.12f) && (!speakerActiveTrigger.TryGetValue(key, out var value) || value != EPhraseTrigger.OnBreath) && IsSpeakerFriendly(key))
			{
				num++;
			}
		}
		return num;
	}

	private static bool IsHighPriorityFriendlyCombatTrigger(EPhraseTrigger trigger)
	{
		if (trigger != EPhraseTrigger.OnEnemyDown && trigger != EPhraseTrigger.EnemyDown && trigger != EPhraseTrigger.ScavDown && trigger != EPhraseTrigger.OnGoodWork && trigger != EPhraseTrigger.GoodWork && trigger != EPhraseTrigger.OnGrenade && trigger != EPhraseTrigger.OnFirstContact && trigger != EPhraseTrigger.OnWeaponReload && trigger != EPhraseTrigger.Roger && trigger != EPhraseTrigger.Ready && trigger != EPhraseTrigger.FollowMe)
		{
			return trigger == EPhraseTrigger.HoldFire;
		}
		return true;
	}

	internal bool HasRecentSevereHurt(Player player, float windowSec = 5f)
	{
		if (player == null || player.Speaker == null)
		{
			return false;
		}
		if (lastSpeakerSevereHurtTime.TryGetValue(player.Speaker, out var value))
		{
			return Time.unscaledTime - value < windowSec;
		}
		return false;
	}

	private static bool IsSevereHurtOrDistressKey(string key)
	{
		switch (key)
		{
		default:
			return key == "Sos";
		case "HurtNearDeath":
		case "HurtHeavy":
		case "NeedHelp":
		case "Help":
			return true;
		}
	}

	private static bool IsBleedingVoiceKey(string key)
	{
		if (!(key == "Bleeding") && !(key == "HeavyBleeding"))
		{
			return key == "LightBleeding";
		}
		return true;
	}

	private bool IsAiBleedingOutOfFire(BaseSpeaker speaker)
	{
		if (speaker == null || !speakers.TryGetValue(speaker, out var value))
		{
			return false;
		}
		Player player = value?.Player;
		if (!(player == null))
		{
			IAIData aIData = player.AIData;
			if (aIData == null || aIData.BotOwner?.Memory?.IsUnderFire != true)
			{
				IHealthController healthController = player.HealthController;
				if (healthController == null)
				{
					return false;
				}
				if (healthController.FindActiveEffect<IHeavyBleeding>() != null || healthController.FindActiveEffect<ILightBleeding>() != null)
				{
					return true;
				}
				for (int i = 0; i < BleedCheckParts.Length; i++)
				{
					EBodyPart bodyPart = BleedCheckParts[i];
					if (healthController.FindActiveEffect<IHeavyBleeding>(bodyPart) != null || healthController.FindActiveEffect<ILightBleeding>(bodyPart) != null)
					{
						return true;
					}
				}
				return false;
			}
		}
		return false;
	}

	private bool ShouldBlockDuplicateSevereHurt(BaseSpeaker speaker, string effectiveKey, float now)
	{
		if (speaker == null || string.IsNullOrEmpty(effectiveKey) || !IsSpeakerFriendly(speaker))
		{
			return false;
		}
		if (IsSpeakerLocal(speaker) && manualLocalDemandInProgress)
		{
			return false;
		}
		if (IsBleedingVoiceKey(effectiveKey))
		{
			if (ExplicitEscortScriptedSay)
			{
				return false;
			}
			if (!lastSpeakerBleedVoiceTime.TryGetValue(speaker, out var value))
			{
				return false;
			}
			if (effectiveKey == "HeavyBleeding" && (!lastSpeakerBleedWasHeavy.TryGetValue(speaker, out var value2) || !value2))
			{
				return false;
			}
			return now - value < 28f;
		}
		if (!IsSevereHurtOrDistressKey(effectiveKey))
		{
			return false;
		}
		if (!lastSpeakerSevereHurtTime.TryGetValue(speaker, out var value3))
		{
			return false;
		}
		float num = ((effectiveKey == "HurtHeavy") ? 4.5f : 5f);
		if (now - value3 < num)
		{
			return true;
		}
		if (!IsSpeakerLocal(speaker) && !ExplicitEscortScriptedSay && (effectiveKey == "HurtHeavy" || effectiveKey == "HurtNearDeath") && IsAiBleedingOutOfFire(speaker) && ((effectiveKey == "HurtHeavy") ? lastAiBleedingHurtHeavyTime : lastAiBleedingNearDeathTime).TryGetValue(speaker, out var value4) && now - value4 < 20f)
		{
			return true;
		}
		return false;
	}

	private void StampSevereHurtPlayed(BaseSpeaker speaker, string effectiveKey, float now)
	{
		if (speaker == null || !IsSpeakerFriendly(speaker))
		{
			return;
		}
		if (IsBleedingVoiceKey(effectiveKey) && !ExplicitEscortScriptedSay && (!IsSpeakerLocal(speaker) || !manualLocalDemandInProgress))
		{
			lastSpeakerBleedVoiceTime[speaker] = now;
			lastSpeakerBleedWasHeavy[speaker] = effectiveKey == "HeavyBleeding";
		}
		if (!IsSevereHurtOrDistressKey(effectiveKey))
		{
			return;
		}
		lastSpeakerSevereHurtTime[speaker] = now;
		lastSpeakerSevereHurtKind[speaker] = effectiveKey;
		if (!IsSpeakerLocal(speaker) && !ExplicitEscortScriptedSay)
		{
			if (effectiveKey == "HurtHeavy")
			{
				lastAiBleedingHurtHeavyTime[speaker] = now;
			}
			else if (effectiveKey == "HurtNearDeath")
			{
				lastAiBleedingNearDeathTime[speaker] = now;
			}
		}
	}

	private int GetTriggerClipCount(BaseSpeaker speaker, EPhraseTrigger trigger)
	{
		if (speaker == null)
		{
			return 0;
		}
		WardrobeChoice wardrobeChoice = SpeakerChoice(speaker);
		if (wardrobeChoice?.Character == null)
		{
			return 0;
		}
		VoiceDisposition voiceDisposition = ResolveVoiceDisposition(speaker, null, wardrobeChoice);
		if (voiceDisposition.Mode != VoiceRouteMode.CustomVoicePack || string.IsNullOrEmpty(voiceDisposition.VoiceKey))
		{
			return 0;
		}
		if (!sourcePhrases.TryGetValue(voiceDisposition.VoiceKey + "/JP", out var value) || value == null)
		{
			return 0;
		}
		string key = trigger.ToString();
		if (value.TryGetValue(key, out var value2) && value2?.files != null)
		{
			return value2.files.Length;
		}
		return 0;
	}

	internal bool CommanderIsPresent()
	{
		Player player = CurrentWorld()?.MainPlayer;
		if (player != null)
		{
			return owner?.AudioChoice(player)?.Character?.id == "gfl2.commandermale.cn29186";
		}
		return false;
	}

	internal static bool AllowsExactAddress(string wav)
	{
		if (string.IsNullOrEmpty(wav))
		{
			return false;
		}
		if (wav.StartsWith("interactions/rescue/easter_pairs/", StringComparison.OrdinalIgnoreCase) || wav.StartsWith("interactions/doll_nemesis/", StringComparison.OrdinalIgnoreCase) || wav.StartsWith("interactions/doll_easter/", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		return !VoiceSubtitleOverlay.MentionsCommanderAddress(wav);
	}

	internal string TryPickReadyVoiceBankClip(Player player, params string[] triggerKeys)
	{
		if (player == null || triggerKeys == null || triggerKeys.Length == 0)
		{
			return null;
		}
		WardrobeChoice wardrobeChoice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
		if (wardrobeChoice?.Character == null)
		{
			return null;
		}
		VoiceDisposition voiceDisposition = ResolveVoiceDisposition(player.Speaker, player, wardrobeChoice);
		if (voiceDisposition.Mode != VoiceRouteMode.CustomVoicePack || string.IsNullOrEmpty(voiceDisposition.VoiceKey))
		{
			return null;
		}
		if (!sourcePhrases.TryGetValue(voiceDisposition.VoiceKey + "/JP", out var value) || value == null)
		{
			return null;
		}
		bool flag = !voiceDisposition.IsEnemyPack && DollAffinityStore.IsPlayableDollId(voiceDisposition.VoiceKey) && (!CommanderIsPresent() || (!player.IsYourPlayer && !owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player)));
		float unscaledTime = Time.unscaledTime;
		foreach (string text in triggerKeys)
		{
			if (string.IsNullOrEmpty(text) || !value.TryGetValue(text, out var value2) || value2?.files == null || value2.files.Length == 0)
			{
				continue;
			}
			int num = value2.files.Length;
			string text2 = voiceDisposition.VoiceKey + "/v2fb/" + text;
			int num2 = NextTakeIndex(text2, num);
			string text3 = null;
			for (int j = 0; j < num; j++)
			{
				int num3 = (num2 + j) % num;
				string text4 = value2.files[num3];
				if (!string.IsNullOrEmpty(text4) && HasAudioFile(text4) && (!flag || !VoiceSubtitleOverlay.MentionsCommanderAddress(text4)))
				{
					if (text3 == null)
					{
						text3 = text4;
					}
					if (!IsGlobalClipCurrentlyPlaying(text4, unscaledTime) && unscaledTime - GetGlobalClipLastStart(text4) >= 11f)
					{
						phraseCursors[text2] = num3;
						return text4;
					}
				}
			}
			if (!string.IsNullOrEmpty(text3))
			{
				return text3;
			}
		}
		return null;
	}

	private float GetSpeakerElapsed(BaseSpeaker speaker)
	{
		if (speaker != null && speakerStartTimes.TryGetValue(speaker, out var value))
		{
			return Mathf.Max(0f, Time.unscaledTime - value);
		}
		return 99f;
	}

	private WardrobeChoice LocalVoiceChoice()
	{
		GameWorld gameWorld = CurrentWorld();
		if (gameWorld == null)
		{
			if (!(owner != null) || !owner.AppearanceEnabled)
			{
				return null;
			}
			return owner.Catalog?.Find(owner.PreviewOrSelectedId);
		}
		Player mainPlayer = gameWorld.MainPlayer;
		if (mainPlayer == null)
		{
			return null;
		}
		WardrobeChoice wardrobeChoice = SpeakerChoice(mainPlayer.Speaker);
		if (wardrobeChoice == null)
		{
			DestroyerAppearance destroyerAppearance = owner;
			if ((object)destroyerAppearance == null)
			{
				return null;
			}
			wardrobeChoice = destroyerAppearance.AudioChoice(mainPlayer);
		}
		return wardrobeChoice;
	}

	private GameWorld CurrentWorld()
	{
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if ((object)gameWorld != speakerWorld)
		{
			speakers.Clear();
			knownStepSources.Clear();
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
			speakerWorld = gameWorld;
		}
		return gameWorld;
	}

	internal void Track(Player player)
	{
		if (!(player == null) && player.Speaker != null && player.Profile != null && !(CurrentWorld() == null))
		{
			PlayerBody playerBody = player.PlayerBody;
			speakers[player.Speaker] = new SpeakerOwner
			{
				Player = player,
				Profile = player.ProfileId,
				Equipment = ((playerBody == null || playerBody.Equipment == null) ? null : playerBody.Equipment.Id.ToString()),
				Own = player.IsYourPlayer,
				Side = player.Side
			};
		}
	}

	private static void TrackObserved(ObservedPlayerAudioController __instance)
	{
		try
		{
			CharacterAudio characterAudio = active;
			if (characterAudio != null && !(characterAudio.CurrentWorld() == null))
			{
				ObservedPlayerView observedPlayerView = ObservedView.GetValue(__instance) as ObservedPlayerView;
				BaseSpeaker baseSpeaker = ObservedSpeaker.GetValue(__instance) as BaseSpeaker;
				if (!(observedPlayerView == null) && baseSpeaker != null)
				{
					PlayerBody playerBody = observedPlayerView.PlayerBody;
					characterAudio.speakers[baseSpeaker] = new SpeakerOwner
					{
						Profile = observedPlayerView.ProfileId,
						Side = observedPlayerView.Side,
						Equipment = ((playerBody == null || playerBody.Equipment == null) ? null : playerBody.Equipment.Id.ToString())
					};
				}
			}
		}
		catch
		{
		}
	}

	private WardrobeChoice SpeakerChoice(BaseSpeaker speaker)
	{
		if (speaker == null)
		{
			return null;
		}
		GameWorld gameWorld = CurrentWorld();
		if (gameWorld == null)
		{
			if (!owner.AppearanceEnabled)
			{
				return null;
			}
			return owner.Catalog?.Find(owner.PreviewOrSelectedId);
		}
		if (!speakers.TryGetValue(speaker, out var value))
		{
			foreach (Player item in gameWorld.RegisteredPlayers.OfType<Player>())
			{
				if (!(item == null) && item.Speaker == speaker)
				{
					Track(item);
					return owner.AudioChoice(item);
				}
			}
			return null;
		}
		if (!(value.Player != null) || value.Player.Profile == null)
		{
			return owner.AudioChoice(value.Profile, value.Equipment, value.Own, value.Side);
		}
		return owner.AudioChoice(value.Player);
	}

	private int NextTakeIndex(string bucketKey, int count)
	{
		if (count <= 1)
		{
			return 0;
		}
		phraseCursors.TryGetValue(bucketKey, out var value);
		int num = 1 + UnityEngine.Random.Range(0, count - 1);
		int num2 = (value + num) % count;
		phraseCursors[bucketKey] = num2;
		return num2;
	}

	private bool IsGlobalClipCurrentlyPlaying(string rel, float now)
	{
		if (string.IsNullOrEmpty(rel))
		{
			return false;
		}
		string key = rel.Replace('\\', '/').TrimStart('/');
		if (globalClipEndTimes.TryGetValue(key, out var value))
		{
			return now < value - 0.08f;
		}
		return false;
	}

	private float GetGlobalClipLastStart(string rel)
	{
		if (string.IsNullOrEmpty(rel))
		{
			return -9999f;
		}
		string key = rel.Replace('\\', '/').TrimStart('/');
		if (!globalClipLastStart.TryGetValue(key, out var value))
		{
			return -9999f;
		}
		return value;
	}

	internal void StampGlobalClipPlayed(string rel, float now, float durationSec)
	{
		if (!string.IsNullOrEmpty(rel))
		{
			string key = rel.Replace('\\', '/').TrimStart('/');
			globalClipLastStart[key] = now;
			globalClipEndTimes[key] = now + Mathf.Clamp(durationSec, 0.35f, 16f);
		}
	}

	internal bool HasAudioFile(string relative)
	{
		if (string.IsNullOrEmpty(relative))
		{
			return false;
		}
		string text = relative.Replace('\\', '/').TrimStart('/');
		if (clips.ContainsKey(text))
		{
			return true;
		}
		if (voiceBanks != null && voiceBanks.Contains(text))
		{
			return true;
		}
		try
		{
			string fullPath = Path.GetFullPath(Path.Combine(root, text.Replace('/', Path.DirectorySeparatorChar)));
			return fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath);
		}
		catch
		{
			return false;
		}
	}

	private AudioClip TryLoadFromPool(string bucketKey, string[] files, out string selectedRel, string excludedTakeSuffix = null)
	{
		selectedRel = null;
		if (files == null || files.Length == 0)
		{
			return null;
		}
		int num = files.Length;
		float unscaledTime = Time.unscaledTime;
		bool flag = commanderAddressFilterMode != 0;
		string text = null;
		float num2 = float.MaxValue;
		int num3 = NextTakeIndex(bucketKey, num);
		for (int i = 0; i < num; i++)
		{
			int num4 = (num3 + i) % num;
			string text2 = files[num4];
			if (string.IsNullOrEmpty(text2) || (!string.IsNullOrEmpty(excludedTakeSuffix) && num > 1 && text2.EndsWith(excludedTakeSuffix, StringComparison.OrdinalIgnoreCase)) || (flag && VoiceSubtitleOverlay.MentionsCommanderAddress(text2)) || !HasAudioFile(text2) || (disallowActiveGlobalClip && IsGlobalClipCurrentlyPlaying(text2, unscaledTime)))
			{
				continue;
			}
			if (squadVoiceFilter.Reject(text2)) continue;
			float num5 = GetGlobalClipLastStart(text2);
			if (unscaledTime - num5 >= 11f)
			{
				try
				{
					AudioClip audioClip = Load(text2);
					if (audioClip != null)
					{
						phraseCursors[bucketKey] = num4;
						selectedRel = text2;
						return audioClip;
					}
				}
				catch (Exception e)
				{
					Failure("voice file " + text2, e);
				}
			}
			else if (num5 < num2)
			{
				num2 = num5;
				text = text2;
			}
		}
		if (!string.IsNullOrEmpty(text))
		{
			try
			{
				AudioClip audioClip2 = Load(text);
				if (audioClip2 != null)
				{
					selectedRel = text;
					return audioClip2;
				}
			}
			catch (Exception e2)
			{
				Failure("voice file " + text, e2);
			}
		}
		return null;
	}

	private AudioClip TryLoadFromDualPool(string bucketKey, string[] filesA, string[] filesB, out string selectedRel)
	{
		selectedRel = null;
		int num = ((filesA != null) ? filesA.Length : 0);
		int num2 = ((filesB != null) ? filesB.Length : 0);
		if (num + num2 <= 0)
		{
			return null;
		}
		string[] array = new string[num + num2];
		if (num > 0)
		{
			Array.Copy(filesA, 0, array, 0, num);
		}
		if (num2 > 0)
		{
			Array.Copy(filesB, 0, array, num, num2);
		}
		return TryLoadFromPool(bucketKey, array, out selectedRel);
	}

	private AudioClip TryLoadFromTriplePool(string bucketKey, string[] filesA, string[] filesB, string[] filesC, out string selectedRel)
	{
		int num = ((filesA != null) ? filesA.Length : 0);
		int num2 = ((filesB != null) ? filesB.Length : 0);
		int num3 = ((filesC != null) ? filesC.Length : 0);
		if (num + num2 + num3 <= 0)
		{
			selectedRel = null;
			return null;
		}
		string[] array = new string[num + num2 + num3];
		if (num > 0)
		{
			Array.Copy(filesA, 0, array, 0, num);
		}
		if (num2 > 0)
		{
			Array.Copy(filesB, 0, array, num, num2);
		}
		if (num3 > 0)
		{
			Array.Copy(filesC, 0, array, num + num2, num3);
		}
		return TryLoadFromPool(bucketKey, array, out selectedRel);
	}

	private AudioClip TrySelectCustomBreathClip(string voiceKey, out string selectedRel)
	{
		selectedRel = null;
		if (string.IsNullOrEmpty(voiceKey))
		{
			return null;
		}
		if (sourcePhrases.TryGetValue(voiceKey + "/JP", out var value) && value.TryGetValue("OnBreath", out var value2) && value2?.files != null && value2.files.Length != 0)
		{
			return TryLoadFromPool(voiceKey + "/OnBreath", value2.files, out selectedRel);
		}
		return null;
	}

	private static string[] RelatedVoiceTriggers(string trigger)
	{
		switch (trigger)
		{
		case "OnAgony":
		case "OnDeath":
		case "HurtNearDeath":
		case "HurtHeavy":
			return new string[4] { "OnAgony", "HurtNearDeath", "HurtHeavy", "OnBeingHurt" };
		case "HurtLight":
		case "LegBroken":
		case "HurtMedium":
		case "HandBroken":
		case "OnBeingHurt":
		case "Hit":
		case "OnBeingHurtDissapoinment":
			return new string[3] { "OnBeingHurt", "HurtMedium", "HurtLight" };
		case "HeavyBleeding":
		case "LightBleeding":
			return new string[2] { "Bleeding", "OnBeingHurt" };
		case "Bleeding":
			return new string[1] { "OnBeingHurt" };
		case "OnMutter":
			return new string[1] { "MumblePhrase" };
		case "MumblePhrase":
			return new string[1] { "OnMutter" };
		case "EnemyDown":
		case "KnifeKill":
		case "OnEnemyDown":
		case "ScavDown":
		case "Killederdeaf":
			return new string[2] { "EnemyDown", "OnEnemyDown" };
		case "Mandown":
		case "OnFriendlyDown":
			return new string[2] { "OnFriendlyDown", "Mandown" };
		case "Cultist":
		case "LeftFlank":
		case "InTheFront":
		case "RightFlank":
		case "Follower":
		case "OnFirstContact":
		case "Scav":
		case "Boss":
		case "Zombie":
		case "OnSix":
		case "OnRepeatedContact":
			return new string[2] { "OnFirstContact", "LocateHostiles" };
		case "OnLostVisual":
			return new string[1] { "LostVisual" };
		case "LostVisual":
			return new string[1] { "OnLostVisual" };
		case "GoodWork":
			return new string[1] { "OnGoodWork" };
		case "OnGoodWork":
			return new string[1] { "GoodWork" };
		case "WeaponBroken":
		case "OnWeaponMisfired":
			return new string[1] { "OnWeaponJammed" };
		case "OnWeaponJammed":
			return new string[1] { "WeaponBroken" };
		case "Warning":
		case "UnderFire":
		case "OnEnemyGrenade":
		case "Mine":
			return new string[2] { "GetInCover", "Attention" };
		case "OnGrenade":
			return Array.Empty<string>();
		case "GoForward":
			return new string[1] { "Gogogo" };
		case "Gogogo":
			return new string[1] { "GoForward" };
		case "GetInCover":
			return new string[1] { "Attention" };
		case "Stop":
			return new string[1] { "HoldPosition" };
		case "Silence":
			return new string[1] { "HoldFire" };
		case "OnFight":
		case "Suppress":
		case "Fire":
			return new string[2] { "OnFight", "Fire" };
		case "Mooing":
		case "Toxic":
		case "OnEnemyConversation":
			return new string[1] { "Provocation" };
		case "Provocation":
			return new string[1] { "Mooing" };
		case "LootKey":
		case "LootMoney":
		case "LootWeapon":
		case "LootBody":
			return new string[1] { "LootGeneric" };
		case "LootContainer":
			return new string[1] { "OnLoot" };
		case "Sos":
		case "NeedHelp":
		case "Help":
			return new string[3] { "NeedHelp", "Help", "Sos" };
		default:
			return Array.Empty<string>();
		}
	}

	private AudioClip NeutralBankReply(string character, string trigger, out string selected)
	{
		selected = null;
		if (commanderAddressFilterMode != 1)
		{
			return null;
		}
		string text = SquadInteractiveDirector.Instance?.TryPickNeutralBankReply(character, trigger);
		if (string.IsNullOrEmpty(text))
		{
			return null;
		}
		return TryLoadFromPool(character + "/neutral/" + trigger, new string[1] { text }, out selected);
	}

	private AudioClip SelectClip(string character, bool isEnemyPack, string trigger, TaggedClip original, out string selectedRelative, string excludedTakeSuffix = null)
	{
		selectedRelative = null;
		if (!string.IsNullOrEmpty(exactRelativeClipOverride))
		{
			string text = exactRelativeClipOverride;
			if (commanderAddressFilterMode != 0 && !AllowsExactAddress(text))
			{
				return null;
			}
			if (!HasAudioFile(text))
			{
				return null;
			}
			try
			{
				AudioClip audioClip = Load(text);
				if (audioClip != null)
				{
					selectedRelative = text;
					return audioClip;
				}
			}
			catch (Exception e)
			{
				Failure("exact voice file " + text, e);
			}
			return null;
		}
		if (isEnemyPack)
		{
			if (trigger != "OnBreath" && trigger != "None" && trigger != "PhraseNone" && sourcePhrases.TryGetValue(character + "/JP", out var value))
			{
				if (value.TryGetValue(trigger, out var value2) && value2.files != null && value2.files.Length != 0)
				{
					AudioClip audioClip2 = TryLoadFromPool(character + "/" + trigger, value2.files, out selectedRelative, excludedTakeSuffix);
					if (audioClip2 != null)
					{
						return audioClip2;
					}
				}
				string[] array = RelatedVoiceTriggers(trigger);
				for (int i = 0; i < array.Length; i++)
				{
					if (!(array[i] == trigger) && value.TryGetValue(array[i], out var value3) && value3.files != null && value3.files.Length != 0)
					{
						AudioClip audioClip3 = TryLoadFromPool(character + "/" + array[i], value3.files, out selectedRelative, excludedTakeSuffix);
						if (audioClip3 != null)
						{
							return audioClip3;
						}
					}
				}
			}
			return null;
		}
		if (trigger != "OnBreath" && trigger != "None" && trigger != "PhraseNone" && sourcePhrases.TryGetValue(character + "/JP", out var value4))
		{
			if (!(trigger == "Toxic"))
			{
				if (!manualLocalDemandInProgress || !(character == "gfl2.commandermale.cn29186"))
				{
					goto IL_02ae;
				}
				switch (trigger)
				{
				case "MumblePhrase":
				case "OnMutter":
				case "Provocation":
				case "Mooing":
					break;
				default:
					goto IL_02ae;
				}
			}
			value4.TryGetValue("Provocation", out var value5);
			value4.TryGetValue("Toxic", out var value6);
			value4.TryGetValue("Mooing", out var value7);
			AudioClip audioClip4 = TryLoadFromTriplePool(character + "/F1HardTaunt", value5?.files, value6?.files, value7?.files, out selectedRelative);
			if (audioClip4 != null)
			{
				return audioClip4;
			}
			trigger = "OnFight";
			goto IL_02ae;
		}
		if (original == null || character == "gfl2.commandermale.cn29186")
		{
			return null;
		}
		FemaleVoiceBank.Entry entry = female?.Resolve(trigger, original);
		if (entry == null)
		{
			return null;
		}
		string key = "pcm:" + entry.offset;
		return CachedClip(key) ?? Store(key, female.Read(entry));
		IL_02ae:
		if (trigger == "OnMutter")
		{
			value4.TryGetValue("OnMutter", out var value8);
			value4.TryGetValue("MumblePhrase", out var value9);
			AudioClip audioClip5 = TryLoadFromDualPool(character + "/CalmMutter", value8?.files, value9?.files, out selectedRelative);
			if (audioClip5 != null)
			{
				return audioClip5;
			}
		}
		bool flag = character == "gfl2.commandermale.cn29186";
		switch (trigger)
		{
		case "OnEnemyShot":
		case "EnemyHit":
		{
			value4.TryGetValue("EnemyHit", out var value17);
			value4.TryGetValue("OnEnemyShot", out var value18);
			return TryLoadFromDualPool(character + "/EnemyHit", value17?.files, (!flag) ? null : value18?.files, out selectedRelative);
		}
		case "SniperPhrase":
		{
			value4.TryGetValue("SniperPhrase", out var value19);
			value4.TryGetValue("OnEnemyShot", out var value20);
			return TryLoadFromDualPool(character + "/SniperAmbush", value19?.files, flag ? null : value20?.files, out selectedRelative) ?? NeutralBankReply(character, trigger, out selectedRelative);
		}
		default:
		{
			if (flag && trigger == "NeedHelp")
			{
				value4.TryGetValue("NeedHelp", out var value10);
				value4.TryGetValue("Help", out var value11);
				value4.TryGetValue("Sos", out var value12);
				return TryLoadFromTriplePool(character + "/NeedHelp", value10?.files, value11?.files, value12?.files, out selectedRelative);
			}
			if (trigger == "MumblePhrase" && original != null && (original.Mask & 4) != 0)
			{
				value4.TryGetValue("OnFight", out var value13);
				value4.TryGetValue("Provocation", out var value14);
				AudioClip audioClip6 = TryLoadFromDualPool(character + "/CombatMumble", value13?.files, value14?.files, out selectedRelative);
				if (audioClip6 != null)
				{
					return audioClip6;
				}
			}
			if (value4.TryGetValue(trigger, out var value15) && value15.files.Length != 0)
			{
				AudioClip audioClip7 = TryLoadFromPool(character + "/" + trigger, value15.files, out selectedRelative);
				if (audioClip7 != null)
				{
					return audioClip7;
				}
			}
			string[] array2 = RelatedVoiceTriggers(trigger);
			for (int j = 0; j < array2.Length; j++)
			{
				if (!(array2[j] == trigger) && value4.TryGetValue(array2[j], out var value16) && value16.files.Length != 0)
				{
					AudioClip audioClip8 = TryLoadFromPool(character + "/" + array2[j], value16.files, out selectedRelative);
					if (audioClip8 != null)
					{
						return audioClip8;
					}
				}
			}
			return NeutralBankReply(character, trigger, out selectedRelative);
		}
		}
	}

	private AudioClip Load(string relative)
	{
		if (string.IsNullOrEmpty(relative))
		{
			return null;
		}
		relative = relative.Replace('\\', '/').TrimStart('/');
		AudioClip audioClip = CachedClip(relative);
		if (audioClip != null)
		{
			return audioClip;
		}
		string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
		if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Audio path leaves pack");
		}
		if (!File.Exists(fullPath))
		{
			long startTicks = RaidPerfProfiler.Begin();
			if (voiceBanks != null && voiceBanks.TryLoadClip(relative, out var clip) && clip != null)
			{
				RaidPerfProfiler.RecordAudioDecode(startTicks, relative);
				return Store(relative, clip);
			}
			return null;
		}
		long startTicks2 = RaidPerfProfiler.Begin();
		using FileStream fileStream = File.OpenRead(fullPath);
		using BinaryReader binaryReader = new BinaryReader(fileStream);
		if (new string(binaryReader.ReadChars(4)) != "RIFF")
		{
			throw new InvalidDataException("Expected WAV");
		}
		binaryReader.ReadInt32();
		if (new string(binaryReader.ReadChars(4)) != "WAVE")
		{
			throw new InvalidDataException("Expected WAVE");
		}
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		byte[] array = null;
		while (fileStream.Position + 8 <= fileStream.Length)
		{
			string text = new string(binaryReader.ReadChars(4));
			int num4 = binaryReader.ReadInt32();
			long num5 = fileStream.Position + num4;
			if (num4 < 0 || num5 > fileStream.Length)
			{
				throw new InvalidDataException("Invalid WAV chunk");
			}
			if (text == "fmt ")
			{
				if (binaryReader.ReadInt16() != 1)
				{
					throw new InvalidDataException("Expected PCM");
				}
				num = binaryReader.ReadInt16();
				num2 = binaryReader.ReadInt32();
				binaryReader.ReadInt32();
				binaryReader.ReadInt16();
				num3 = binaryReader.ReadInt16();
			}
			else if (text == "data")
			{
				array = binaryReader.ReadBytes(num4);
			}
			fileStream.Position = num5 + (num4 & 1);
		}
		if (array == null || num3 != 16 || num < 1 || num > 2 || num2 < 8000 || num2 > 96000 || array.Length > num2 * num * 2 * 60)
		{
			throw new InvalidDataException("Invalid source PCM");
		}
		AudioClip clip2 = CreatePcm("GF2 " + relative, array, num, num2, relative);
		RaidPerfProfiler.RecordAudioDecode(startTicks2, relative);
		return Store(relative, clip2);
	}

	internal static string FormatAudioLedger()
	{
		CharacterAudio characterAudio = active;
		if (characterAudio == null)
		{
			return "AudioCache=0";
		}
		return $"AudioCache={characterAudio.clips.Count}({(double)characterAudio.cacheBytes / 1048576.0:F1}MiB)";
	}

	internal static AudioClip CreatePcm(string name, byte[] data, int channels, int rate, string lipSyncKey = null)
	{
		float[] array = new float[data.Length / 2];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = (float)(short)(data[2 * i] | (data[2 * i + 1] << 8)) / 32768f;
		}
		if (!string.IsNullOrEmpty(lipSyncKey) && !lipSyncKey.StartsWith("shoes/", StringComparison.OrdinalIgnoreCase))
		{
			FacialLipSyncEnvelope.ComputeAndCache(lipSyncKey, array, array.Length / channels, channels, rate);
		}
		AudioClip audioClip = AudioClip.Create(name, array.Length / channels, channels, rate, stream: false);
		audioClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
		if (!audioClip.SetData(array, 0))
		{
			UnityEngine.Object.Destroy(audioClip);
			throw new InvalidDataException("Cannot initialize " + name);
		}
		return audioClip;
	}

	internal void PrewarmForSquad(WardrobeCatalog catalog, IEnumerable<string> squadChoiceIds)
	{
		if (voiceBanks == null || catalog == null || squadChoiceIds == null || AdaptiveMemoryGovernor.ShouldPauseOptionalPrefetch)
		{
			return;
		}
		long audioWarmMaxBytes = PerformanceProfile.AudioWarmMaxBytes;
		if (audioWarmMaxBytes <= 0)
		{
			return;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string squadChoiceId in squadChoiceIds)
		{
			WardrobeChoice wardrobeChoice = catalog.Find(squadChoiceId);
			if (wardrobeChoice != null)
			{
				if (!string.IsNullOrEmpty(wardrobeChoice.Skin?.footwear))
				{
					hashSet.Add(wardrobeChoice.Skin.footwear);
				}
				if (!string.IsNullOrEmpty(wardrobeChoice.Character?.id))
				{
					hashSet2.Add(wardrobeChoice.Character.id);
				}
			}
		}
		List<string> list = new List<string>(256);
		HashSet<string> hashSet3 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] array = new string[10] { "Wood", "Metal", "MetalSolid", "MetalRust", "Dirt", "Tiles", "Grass", "StoneSmall", "Glass", "Water" };
		string[] array2 = new string[3] { "walk", "run", "slide" };
		for (int i = 0; i < 5; i++)
		{
			if (list.Count >= 320)
			{
				break;
			}
			foreach (string item in hashSet)
			{
				for (int j = 0; j < array.Length; j++)
				{
					if (list.Count >= 320)
					{
						break;
					}
					for (int k = 0; k < array2.Length; k++)
					{
						if (list.Count >= 320)
						{
							break;
						}
						if (stepLookup.TryGetValue(item + "|" + array[j] + "|" + array2[k], out var value) && value?.files != null && i < value.files.Length)
						{
							string text = value.files[i];
							if (!string.IsNullOrEmpty(text) && !clips.ContainsKey(text) && hashSet3.Add(text))
							{
								list.Add(text);
							}
						}
					}
				}
			}
		}
		string[] array3 = new string[8] { "OnFirstContact", "Roger", "OnFight", "OnBeingHurt", "HurtLight", "HurtHeavy", "EnemyDown", "NeedHelp" };
		int num = list.Count + 80;
		foreach (string item2 in hashSet2)
		{
			if (!sourcePhrases.TryGetValue(item2 + "/JP", out var value2) || value2 == null)
			{
				continue;
			}
			for (int l = 0; l < array3.Length; l++)
			{
				if (list.Count >= num)
				{
					break;
				}
				if (!value2.TryGetValue(array3[l], out var value3) || value3?.files == null)
				{
					continue;
				}
				int num2 = Math.Min(2, value3.files.Length);
				for (int m = 0; m < num2; m++)
				{
					if (list.Count >= num)
					{
						break;
					}
					string text2 = value3.files[m];
					if (!string.IsNullOrEmpty(text2) && !clips.ContainsKey(text2) && hashSet3.Add(text2))
					{
						list.Add(text2);
					}
				}
			}
		}
		if (list.Count > 0)
		{
			voiceBanks.PrewarmAsync(list, audioWarmMaxBytes);
		}
	}

	internal void ReleaseIdleRaidCache()
	{
		voiceBanks?.ClearWarmCache();
		if (clips.Count == 0)
		{
			return;
		}
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		List<string> list = new List<string>(clips.Count);
		foreach (KeyValuePair<string, Cached> clip in clips)
		{
			Cached value = clip.Value;
			if (value == null || value.Clip == null || realtimeSinceStartup >= value.PlayEndAt)
			{
				list.Add(clip.Key);
			}
		}
		for (int i = 0; i < list.Count; i++)
		{
			string key = list[i];
			if (!clips.TryGetValue(key, out var value2))
			{
				continue;
			}
			if (value2 != null)
			{
				cacheBytes = Math.Max(0L, cacheBytes - value2.Bytes);
				if (value2.Clip != null)
				{
					UnityEngine.Object.Destroy(value2.Clip);
				}
			}
			clips.Remove(key);
		}
	}

	private AudioClip CachedClip(string key)
	{
		if (!clips.TryGetValue(key, out var value))
		{
			return null;
		}
		if (value == null || value.Clip == null || value.Clip.samples <= 0 || value.Clip.length <= 0.005f)
		{
			if (value != null)
			{
				cacheBytes = Math.Max(0L, cacheBytes - value.Bytes);
			}
			clips.Remove(key);
			return null;
		}
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		value.SafeAfter = realtimeSinceStartup + Math.Max(60f, value.Clip.length * 3f);
		value.PlayEndAt = realtimeSinceStartup + value.Clip.length + 1.5f;
		return value.Clip;
	}

	private AudioClip Store(string key, AudioClip clip)
	{
		if (clip != null)
		{
			clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
		}
		float now = Time.realtimeSinceStartup;
		long num = Math.Max(16777216L, MaxCacheBytes);
		if (cacheBytes > num)
		{
			string[] array = (from p in clips
				where p.Value.SafeAfter < now
				select p.Key).ToArray();
			foreach (string key2 in array)
			{
				Cached cached = clips[key2];
				cacheBytes = Math.Max(0L, cacheBytes - cached.Bytes);
				clips.Remove(key2);
				UnityEngine.Object.Destroy(cached.Clip);
			}
		}
		Cached cached2 = new Cached
		{
			Clip = clip,
			Bytes = checked(clip.samples * clip.channels * 4),
			SafeAfter = now + Math.Max(60f, clip.length * 3f),
			PlayEndAt = now + clip.length + 1.5f
		};
		if (clips.TryGetValue(key, out var value))
		{
			cacheBytes -= value.Bytes;
			if (value.Clip != null && value.Clip != clip)
			{
				UnityEngine.Object.Destroy(value.Clip);
			}
		}
		clips[key] = cached2;
		cacheBytes += cached2.Bytes;
		return clip;
	}

	private void Failure(string key, Exception e)
	{
		if (failures.Add(key))
		{
			Plugin.Log?.LogWarning("Character audio kept native " + key + ": " + e.Message);
		}
	}

	internal IReadOnlyDictionary<string, Phrase> GetVoicePhrases(string voiceKey)
	{
		if (!string.IsNullOrEmpty(voiceKey) && sourcePhrases.TryGetValue(voiceKey + "/JP", out var value))
		{
			return value;
		}
		return null;
	}

	internal IEnumerable<Phrase> GetChineseArchivePhrases(string character)
	{
		if (manifest?.voices == null || string.IsNullOrEmpty(character))
		{
			yield break;
		}
		VoiceSet[] voices = manifest.voices;
		foreach (VoiceSet voiceSet in voices)
		{
			if (voiceSet?.character != character || voiceSet.phrases == null || !string.Equals(voiceSet.language, "CN", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			Phrase[] phrases = voiceSet.phrases;
			foreach (Phrase phrase in phrases)
			{
				if (phrase?.files != null)
				{
					yield return phrase;
				}
			}
		}
	}

	internal AudioClip LoadPreviewClip(string relativeWavPath)
	{
		if (string.IsNullOrEmpty(relativeWavPath))
		{
			return null;
		}
		try
		{
			return Load(relativeWavPath.Replace('/', Path.DirectorySeparatorChar));
		}
		catch
		{
			return null;
		}
	}

	public void Dispose()
	{
		hooks.UnpatchSelf();
		if (active == this)
		{
			active = null;
		}
		step = default(StepContext);
		knownStepSources.Clear();
		if (localDeathAudioGo != null)
		{
			UnityEngine.Object.Destroy(localDeathAudioGo);
			localDeathAudioGo = null;
			localDeathAudioSource = null;
		}
		if (localSpeechAudioGo != null)
		{
			UnityEngine.Object.Destroy(localSpeechAudioGo);
			localSpeechAudioGo = null;
			localSpeechAudioSource = null;
		}
		if (squadRadioAudioGo != null)
		{
			UnityEngine.Object.Destroy(squadRadioAudioGo);
			squadRadioAudioGo = null;
			squadRadioAudioSources = null;
			squadRadioSlotSpeakers = null;
			squadRadioSlotStartTimes = null;
		}
		if (silentDeathPlaceholder != null)
		{
			UnityEngine.Object.Destroy(silentDeathPlaceholder);
			silentDeathPlaceholder = null;
		}
		foreach (Cached value in clips.Values)
		{
			if (value?.Clip != null)
			{
				UnityEngine.Object.Destroy(value.Clip);
			}
		}
		clips.Clear();
		voiceBanks?.Dispose();
		female?.Dispose();
	}

	private static void BeginObservedSteps(ObservedPlayerAudioController __instance, out ObservedPlayerAudioController __state)
	{
		__state = observedSteps;
		observedSteps = __instance;
	}

	private static void EndObservedSteps(ObservedPlayerAudioController __state)
	{
		observedSteps = __state;
	}

	private static void BeginLocalSteps(Player __instance, out Player __state)
	{
		__state = localSteps;
		localSteps = __instance;
	}

	private static void EndLocalSteps(Player __state)
	{
		localSteps = __state;
	}

	private void RecordActorDeath(Player p, WardrobeChoice deadChoice, bool friendlySide)
	{
		if (p == null)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		for (int num = recentActorDeaths.Count - 1; num >= 0; num--)
		{
			if (unscaledTime - recentActorDeaths[num].Time > 12f || (!string.IsNullOrEmpty(p.ProfileId) && recentActorDeaths[num].ProfileId == p.ProfileId))
			{
				recentActorDeaths.RemoveAt(num);
			}
		}
		recentActorDeaths.Add(new RecentActorDeath
		{
			ProfileId = (p.ProfileId ?? ""),
			Time = unscaledTime,
			Position = p.Position,
			FriendlySide = friendlySide,
			SkinCharacterId = (deadChoice?.Character?.id ?? "$vanilla")
		});
	}

	private bool HasAlivePartnerSkin(Player speakerPlayer, bool speakerFriendly, string partnerCharId, float maxDist = 115f)
	{
		if (owner == null || string.IsNullOrEmpty(partnerCharId))
		{
			return false;
		}
		List<IPlayer> list = CurrentWorld()?.RegisteredPlayers;
		if (list == null)
		{
			return false;
		}
		float num = maxDist * maxDist;
		for (int i = 0; i < list.Count; i++)
		{
			Player player = list[i] as Player;
			if (player == null || (object)player == speakerPlayer)
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController != null && healthController.IsAlive && (player.IsYourPlayer || owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player)) == speakerFriendly && (!(speakerPlayer != null) || !((player.Position - speakerPlayer.Position).sqrMagnitude > num)))
			{
				WardrobeChoice wardrobeChoice = owner.AudioChoice(player);
				if (wardrobeChoice?.Character != null && string.Equals(wardrobeChoice.Character.id, partnerCharId, StringComparison.Ordinal))
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool DidPartnerSkinJustDie(Player speakerPlayer, bool speakerFriendly, string partnerCharId, bool allowAnyModdedSkin = false)
	{
		if (!allowAnyModdedSkin && HasAlivePartnerSkin(speakerPlayer, speakerFriendly, partnerCharId, 95f))
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		float num = 11025f;
		bool flag = false;
		for (int num2 = recentActorDeaths.Count - 1; num2 >= 0; num2--)
		{
			RecentActorDeath recentActorDeath = recentActorDeaths[num2];
			if (!(unscaledTime - recentActorDeath.Time > 7.5f) && recentActorDeath.FriendlySide == speakerFriendly && (!(speakerPlayer != null) || !((recentActorDeath.Position - speakerPlayer.Position).sqrMagnitude > num)))
			{
				flag = true;
				if (allowAnyModdedSkin)
				{
					if (!string.IsNullOrEmpty(recentActorDeath.SkinCharacterId) && recentActorDeath.SkinCharacterId != "$vanilla")
					{
						return true;
					}
				}
				else if (string.Equals(recentActorDeath.SkinCharacterId, partnerCharId, StringComparison.Ordinal))
				{
					return true;
				}
			}
		}
		if (flag)
		{
			return false;
		}
		if (owner == null)
		{
			return false;
		}
		List<IPlayer> list = CurrentWorld()?.RegisteredPlayers;
		if (list == null)
		{
			return false;
		}
		for (int i = 0; i < list.Count; i++)
		{
			Player player = list[i] as Player;
			if (player == null || (object)player == speakerPlayer)
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController == null || healthController.IsAlive || (player.IsYourPlayer || owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player)) != speakerFriendly || (speakerPlayer != null && (player.Position - speakerPlayer.Position).sqrMagnitude > num))
			{
				continue;
			}
			string text = owner.AudioChoice(player)?.Character?.id;
			if (allowAnyModdedSkin)
			{
				if (!string.IsNullOrEmpty(text))
				{
					return true;
				}
			}
			else if (string.Equals(text, partnerCharId, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private string ResolvePartnerBoundEnemyTrigger(string voiceKey, string trigger, Player speakerPlayer, bool speakerFriendly, out string excludedTakeSuffix)
	{
		excludedTakeSuffix = null;
		if (string.IsNullOrEmpty(voiceKey))
		{
			return trigger;
		}
		switch (voiceKey)
		{
		case "gfl2.enemy.aelg_sia":
			if (trigger == "OnFriendlyDown")
			{
				if (!DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_gaia"))
				{
					return "OnFight";
				}
				return trigger;
			}
			if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_gaia"))
			{
				switch (trigger)
				{
				case "FollowMe":
					return "Gogogo";
				case "OnGoodWork":
					return "OnEnemyDown";
				case "HurtHeavy":
					return "HurtMedium";
				case "HurtNearDeath":
					return "OnBeingHurtDissapoinment";
				case "OnMutter":
					excludedTakeSuffix = "OnMutter_02.wav";
					break;
				}
			}
			break;
		case "gfl2.enemy.aelg_gaia":
			if (trigger == "OnFriendlyDown")
			{
				if (!DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_sia"))
				{
					excludedTakeSuffix = "OnFight_02.wav";
					return "OnFight";
				}
				return trigger;
			}
			if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_sia"))
			{
				switch (trigger)
				{
				case "OnGoodWork":
					return "EnemyDown";
				case "HurtHeavy":
					return "HurtMedium";
				case "HurtNearDeath":
					return "OnBeingHurtDissapoinment";
				case "OnFight":
					excludedTakeSuffix = "OnFight_02.wav";
					break;
				case "OnFirstContact":
					excludedTakeSuffix = "OnFirstContact_02.wav";
					break;
				case "OnMutter":
					excludedTakeSuffix = "OnMutter_01.wav";
					break;
				}
			}
			break;
		case "gfl2.enemy.aelg_cocoon":
			if (trigger == "OnFriendlyDown" && !DidPartnerSkinJustDie(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cordyceps", allowAnyModdedSkin: true))
			{
				return "OnFight";
			}
			if (trigger == "OnMutter" && !HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cordyceps"))
			{
				excludedTakeSuffix = "OnMutter_02.wav";
			}
			break;
		case "gfl2.enemy.aelg_cordyceps":
			if (!HasAlivePartnerSkin(speakerPlayer, speakerFriendly, "gfl2.enemy.aelg_cocoon"))
			{
				switch (trigger)
				{
				case "OnFriendlyDown":
					return "OnFight";
				case "NeedHelp":
					return "CoverMe";
				case "HurtNearDeath":
					return "HurtHeavy";
				}
			}
			break;
		}
		return trigger;
	}

	private StepSet FindStepBucket(string footwear, string surface, string gait)
	{
		if (string.IsNullOrEmpty(footwear) || string.IsNullOrEmpty(surface) || string.IsNullOrEmpty(gait))
		{
			return null;
		}
		if (!stepLookup.TryGetValue(footwear + "|" + surface + "|" + gait, out var value))
		{
			return null;
		}
		return value;
	}

	private StepSet ResolveStepBucketWithFallback(string footwear, string s1, string s2, string s3, string gait, string gaitFallback, bool isLanding)
	{
		StepSet stepSet = FindStepBucket(footwear, s1, gait);
		if (stepSet != null)
		{
			return stepSet;
		}
		if (!string.IsNullOrEmpty(s2))
		{
			stepSet = FindStepBucket(footwear, s2, gait);
			if (stepSet != null)
			{
				return stepSet;
			}
		}
		if (!string.IsNullOrEmpty(s3))
		{
			stepSet = FindStepBucket(footwear, s3, gait);
			if (stepSet != null)
			{
				return stepSet;
			}
		}
		if (!string.IsNullOrEmpty(gaitFallback))
		{
			stepSet = FindStepBucket(footwear, s1, gaitFallback);
			if (stepSet != null)
			{
				return stepSet;
			}
			if (!string.IsNullOrEmpty(s2))
			{
				stepSet = FindStepBucket(footwear, s2, gaitFallback);
				if (stepSet != null)
				{
					return stepSet;
				}
			}
			if (!string.IsNullOrEmpty(s3))
			{
				stepSet = FindStepBucket(footwear, s3, gaitFallback);
				if (stepSet != null)
				{
					return stepSet;
				}
			}
		}
		if (isLanding)
		{
			stepSet = FindStepBucket("$landing", s1, "land") ?? ((!string.IsNullOrEmpty(s2)) ? FindStepBucket("$landing", s2, "land") : null) ?? ((!string.IsNullOrEmpty(s3)) ? FindStepBucket("$landing", s3, "land") : null);
			if (stepSet != null)
			{
				return stepSet;
			}
		}
		StepSet stepSet2 = FindStepBucket(footwear, "Tiles", gait);
		if (stepSet2 == null)
		{
			if (string.IsNullOrEmpty(gaitFallback))
			{
				return null;
			}
			stepSet2 = FindStepBucket(footwear, "Tiles", gaitFallback);
		}
		return stepSet2;
	}

	private static bool MatchesClimbFootImpact(SurfaceSet ss, SoundBank bank)
	{
		List<VaultingSoundSet.VaultingSoundElement> list = ss?.ClimbSoundSet?.VaultingBanks;
		if (list == null)
		{
			return false;
		}
		for (int i = 0; i < list.Count; i++)
		{
			VaultingSoundSet.VaultingSoundElement vaultingSoundElement = list[i];
			if (vaultingSoundElement != null && vaultingSoundElement.SoundBank == bank && (vaultingSoundElement.SoundState == EVaultingSoundState.Start || vaultingSoundElement.SoundState == EVaultingSoundState.End))
			{
				return true;
			}
		}
		return false;
	}

	private static void BeginStep(SoundBank __instance, BetterSource source, ref float __3, float __4, out StepContext __state)
	{
		__state = step;
		step = default(StepContext);
		CharacterAudio characterAudio = active;
		if (characterAudio == null || __instance == null || source == null || characterAudio.stepLookup.Count == 0)
		{
			return;
		}
		RaidPerfProfiler.AddSoundBankCall();
		EnsureStepFieldRefs();
		try
		{
			bool personal = false;
			object obj = ((!(observedSteps != null)) ? null : ((refObsStepSource != null) ? refObsStepSource(observedSteps) : ObservedStepSource?.GetValue(observedSteps)));
			WardrobeChoice wardrobeChoice;
			SurfaceSet surfaceSet;
			string text;
			object layer;
			EnvironmentType environment;
			if (observedSteps != null && ReferenceEquals(obj, source))
			{
				RaidPerfProfiler.AddAudioObservedHit();
				layer = observedSeasonLayer?.Invoke(observedSteps);
				environment = observedSteps.Environment;
				ObservedPlayerView observedPlayerView = ((refObsView != null) ? refObsView(observedSteps) : ObservedView?.GetValue(observedSteps)) as ObservedPlayerView;
				if (observedPlayerView == null)
				{
					return;
				}
				PlayerBody playerBody = observedPlayerView.PlayerBody;
				string equipment = ((playerBody == null || playerBody.Equipment == null) ? null : playerBody.Equipment.Id.ToString());
				wardrobeChoice = characterAudio.owner.AudioChoice(observedPlayerView.ProfileId, equipment, own: false, observedPlayerView.Side);
				surfaceSet = ((refObsSurface != null) ? refObsSurface(observedSteps) : ObservedSurface?.GetValue(observedSteps)) as SurfaceSet;
				text = ((refObsGround != null) ? GetSurfaceName(refObsGround(observedSteps)) : ObservedGround?.GetValue(observedSteps)?.ToString());
			}
			else
			{
				bool num = localSteps == null;
				Player player = localSteps;
				if (player == null)
				{
					if (knownStepSources.TryGetValue(source, out var value))
					{
						if (value != null && ReferenceEquals((refStepSource != null) ? refStepSource(value) : StepSource?.GetValue(value), source))
						{
							player = value;
						}
						else
						{
							knownStepSources.Remove(source);
						}
					}
					if (player == null)
					{
						player = source.GetComponentInParent<Player>();
					}
				}
				bool flag = player != null && ReferenceEquals((refStepSource != null) ? refStepSource(player) : StepSource?.GetValue(player), source);
				if (num)
				{
					RaidPerfProfiler.AddAudioFallback(flag);
				}
				else if (flag)
				{
					RaidPerfProfiler.AddAudioLocalHit();
				}
				if (!flag)
				{
					return;
				}
				if (knownStepSources.Count > 128)
				{
					knownStepSources.Clear();
				}
				personal = IsFirstPersonStep(player);
				knownStepSources[source] = player;
				wardrobeChoice = characterAudio.owner.AudioChoice(player);
				surfaceSet = ((refSurface != null) ? refSurface(player) : Surface?.GetValue(player)) as SurfaceSet;
				text = GetSurfaceName(player.CurrentSurface);
				layer = localSeasonLayer?.Invoke(player);
				environment = player.Environment;
			}
			string text2 = wardrobeChoice?.Skin?.footwear;
			if (string.IsNullOrEmpty(text2) || surfaceSet == null || string.IsNullOrEmpty(text))
			{
				return;
			}
			if (text2 == "Heels" && layer is Audio.AmbientSubsystem.PlayerStepLayerAudioController seasonal &&
				seasonal._isSourceInit && Singleton<GameWorld>.Instantiated &&
				Singleton<GameWorld>.Instance?.SeasonsController is ISeasonsController seasons &&
				SnowFooting(text, seasons.Status, environment, seasonal._isUnderRoof))
			{
				text = "Snow";
			}
			// Metal shares banks across running, jumping and climbing.
			bool normalAction = personal && localSteps != null &&
				(__instance == surfaceSet.RunSoundBank || __instance == surfaceSet.JumpSoundBank);
			if (!normalAction && (text == "Metal" || text == "MetalThin" || text == "GarbageMetal") && MatchesClimbFootImpact(surfaceSet, __instance))
			{
				StepSet stepSet = characterAudio.FindStepBucket(text2, "MetalLadder", "climb") ?? characterAudio.FindStepBucket(text2, "Metal", "walk");
				if (stepSet != null)
				{
					step = new StepContext
					{
						Bank = __instance,
						BucketKey = GetBucketKey(stepSet),
						Footwear = stepSet.footwear,
						Surface = stepSet.surface,
						Gait = stepSet.gait,
						Files = stepSet.files
					};
					RaidPerfProfiler.AddAudioFootwearApplied();
					return;
				}
			}
			string text3 = null;
			string gaitFallback = null;
			bool isLanding = false;
			if (__instance == surfaceSet.RunSoundBank || __instance == surfaceSet.DuckSoundBank)
			{
				text3 = "walk";
			}
			else if (__instance == surfaceSet.SprintSoundBank)
			{
				text3 = "run";
			}
			else if (__instance == surfaceSet.StopSoundBank)
			{
				text3 = "slide";
				gaitFallback = "walk";
			}
			else if (__instance == surfaceSet.TurnSoundBank)
			{
				text3 = "slide";
				gaitFallback = "walk";
			}
			else if (__instance == surfaceSet.JumpSoundBank)
			{
				if (personal) return;
				text3 = "run";
				gaitFallback = "walk";
			}
			else if (__instance == surfaceSet.LandingSoundBank)
			{
				text3 = "run";
				gaitFallback = "walk";
				isLanding = true;
			}
			if (text3 != null)
			{
				string s = null;
				string s2 = null;
				string s3;
				switch (text)
				{
				case "Concrete":
				case "Tile":
					s3 = "Tiles";
					break;
				case "Asphalt":
					s3 = "WetConcrete";
					s = "Tiles";
					break;
				case "Slate":
					s3 = "Tiles";
					s = "StoneSmall";
					break;
				case "Plastic":
					s3 = "Tiles";
					s = "Wood";
					break;
				case "Metal":
					s3 = "MetalSolid";
					s = "Metal";
					break;
				case "MetalThin":
					s3 = "Metal";
					s = "MetalSolid";
					break;
				case "GarbageMetal":
					s3 = "MetalRust";
					s = "Metal";
					break;
				case "WoodThin":
				case "Wood":
				case "WoodThick":
					s3 = "Wood";
					s = "Tiles";
					break;
				case "Soil":
					s3 = "Dirt";
					break;
				case "Grass":
					s3 = "Grass";
					s = "Dirt";
					break;
				case "Garbage":
				case "Gravel":
					s3 = "StoneSmall";
					s = "Dirt";
					break;
				case "Glass":
				case "WholeGlass":
					s3 = "Glass";
					s = "Tiles";
					break;
				case "Snow":
					s3 = "Snow";
					s = "Dirt";
					break;
				case "Puddle":
					s3 = "Water";
					s = "WetConcrete";
					s2 = "Tiles";
					break;
				case "Swamp":
					s3 = "Water";
					s = "WetConcrete";
					s2 = "Dirt";
					break;
				default:
					s3 = "Tiles";
					break;
				}
				bool brisk = false;
				float cut = personal ? PersonalStepCut(text, text2, surfaceSet, __instance, __4, out brisk) : 0f;
				if (cut < 0f) return;
				if (brisk) text3 = "run";
				StepSet stepSet2 = personal && isLanding
					? characterAudio.FindStepBucket("$landing", LandingMaterial(text), "land")
					: characterAudio.ResolveStepBucketWithFallback(text2, s3, s, s2, text3, gaitFallback, isLanding);
				if (stepSet2?.files != null && stepSet2.files.Length != 0)
				{
					// Load before adjusting gain so an unavailable take leaves EFT's native cue intact.
					AudioClip personalClip = null;
					if (personal)
					{
						int idx = characterAudio.NextTakeIndex(GetBucketKey(stepSet2), stepSet2.files.Length);
						personalClip = characterAudio.LoadCalibratedStepClip(stepSet2.files[idx], stepSet2.footwear, stepSet2.surface, stepSet2.gait);
						if (personalClip == null || personalClip.samples <= 0 || personalClip.length <= .005f) return;
					}
					step = new StepContext
					{
						Bank = __instance,
						PersonalClip = personalClip,
						BucketKey = GetBucketKey(stepSet2),
						Footwear = stepSet2.footwear,
						Surface = stepSet2.surface,
						Gait = stepSet2.gait,
						Files = stepSet2.files
					};
					if (cut > 0f) __3 = Mathf.Clamp01(__3) * Mathf.Pow(10f, -cut / 2000f);
					RaidPerfProfiler.AddAudioFootwearApplied();
				}
			}
		}
		catch (Exception e)
		{
			characterAudio.Failure("footsteps", e);
		}
	}

	private static void EndStep(StepContext __state)
	{
		step = __state;
	}

	private static void StepSamples(SoundBank __instance, ref AudioClip clip1, ref AudioClip clip2, ref float __2)
	{
		CharacterAudio characterAudio = active;
		if (characterAudio == null || step.Bank == null || step.Bank != __instance || step.Files == null || step.Files.Length == 0 || (clip1 == null && clip2 == null))
		{
			return;
		}
		try
		{
			if (step.PersonalClip != null)
			{
				if (clip1 != null && clip2 != null)
				{
					clip2 = null;
					__2 = 1f;
				}
				if (clip1 != null) clip1 = step.PersonalClip;
				else clip2 = step.PersonalClip;
				return;
			}
			int num = characterAudio.NextTakeIndex(step.BucketKey ?? "step:default", step.Files.Length);
			AudioClip audioClip = characterAudio.LoadCalibratedStepClip(step.Files[num], step.Footwear, step.Surface, step.Gait);
			if (!(audioClip == null) && audioClip.samples > 0 && !(audioClip.length <= 0.005f))
			{
				if (clip1 != null)
				{
					clip1 = audioClip;
				}
				if (clip2 != null)
				{
					clip2 = audioClip;
				}
			}
		}
		catch (Exception e)
		{
			characterAudio.Failure("footstep sample", e);
		}
	}

	private static float ResolveTargetStepCompositeDb(string footwear, string surface, string gait)
	{
		string text = surface ?? "Tiles";
		float num;
		switch (gait ?? "walk")
		{
		case "land":
			switch (text)
			{
			case "Metal":
			case "MetalSolid":
				num = -15.2f;
				break;
			case "MetalRust":
				num = -15.5f;
				break;
			case "Tiles":
				num = -16f;
				break;
			case "Water":
				num = -16.8f;
				break;
			case "Wood":
				num = -17f;
				break;
			case "StoneSmall":
				num = -17.2f;
				break;
			case "Snow":
				num = -18.5f;
				break;
			case "Dirt":
				num = -20f;
				break;
			case "Grass":
				num = -21.5f;
				break;
			default:
				num = -16.2f;
				break;
			}
			break;
		case "climb":
			num = -17.5f;
			break;
		case "run":
			switch (text)
			{
			case "MetalSolid":
				num = -11.3f;
				break;
			case "Metal":
				num = -11.5f;
				break;
			case "MetalRust":
			case "WetMetal":
				num = -11.7f;
				break;
			case "Tiles":
			case "Wood":
				num = -12.7f;
				break;
			case "WetConcrete":
				num = -13.7f;
				break;
			case "StoneSmall":
				num = -14f;
				break;
			case "Water":
				num = -14.1f;
				break;
			case "Glass":
				num = -14.7f;
				break;
			case "Snow":
				num = -15.3f;
				break;
			case "Dirt":
				num = -19f;
				break;
			case "Grass":
				num = -21f;
				break;
			default:
				num = -13f;
				break;
			}
			break;
		case "walk":
			switch (text)
			{
			case "MetalSolid":
				num = -19.8f;
				break;
			case "Metal":
				num = -20f;
				break;
			case "MetalRust":
			case "WetMetal":
				num = -20.2f;
				break;
			case "Tiles":
				num = -21.2f;
				break;
			case "Wood":
				num = -21.5f;
				break;
			case "WetConcrete":
				num = -22.2f;
				break;
			case "Water":
				num = -22.6f;
				break;
			case "StoneSmall":
				num = -22.8f;
				break;
			case "Glass":
				num = -23.2f;
				break;
			case "Snow":
				num = -23.8f;
				break;
			case "Dirt":
				num = -27.5f;
				break;
			case "Grass":
				num = -29.5f;
				break;
			default:
				num = -21.5f;
				break;
			}
			break;
		default:
			switch (text)
			{
			case "MetalSolid":
			case "Metal":
				num = -23.5f;
				break;
			case "MetalRust":
			case "WetMetal":
				num = -23.8f;
				break;
			case "Tiles":
				num = -24f;
				break;
			case "Wood":
				num = -24.6f;
				break;
			case "WetConcrete":
				num = -24.8f;
				break;
			case "StoneSmall":
			case "Water":
				num = -25f;
				break;
			case "Glass":
				num = -25.2f;
				break;
			case "Snow":
				num = -26f;
				break;
			case "Dirt":
				num = -30.5f;
				break;
			case "Grass":
				num = -32f;
				break;
			default:
				num = -25f;
				break;
			}
			break;
		}
		float num2 = 0f;
		switch (footwear)
		{
		case "Boots_Heavy":
			num2 = 2.2f;
			break;
		case "Boots":
			num2 = 0f;
			break;
		case "Heels":
			num2 = -0.6f;
			break;
		case "Ceramics":
			num2 = -0.8f;
			break;
		case "Bare":
			num2 = -2.2f;
			break;
		}
		return num + num2;
	}

	private static void MeasureStepTransientDb(float[] mono, int sr, out float peakLinear, out float win40Db, out float aWin40Db)
	{
		int num = mono.Length;
		peakLinear = 0f;
		double num2 = 1E-14;
		for (int i = 0; i < num; i++)
		{
			float num3 = mono[i];
			float num4 = ((num3 < 0f) ? (0f - num3) : num3);
			if (num4 > peakLinear)
			{
				peakLinear = num4;
			}
			num2 += (double)num3 * (double)num3;
		}
		int num5 = Math.Max(64, (int)(0.04f * (float)sr));
		int num6 = Math.Max(16, num5 >> 2);
		double num7 = 0.0;
		if (num <= num5)
		{
			num7 = num2 / (double)Math.Max(1, num);
		}
		else
		{
			for (int j = 0; j <= num - num5; j += num6)
			{
				double num8 = 0.0;
				int num9 = j + num5;
				for (int k = j; k < num9; k++)
				{
					double num10 = mono[k];
					num8 += num10 * num10;
				}
				double num11 = num8 / (double)num5;
				if (num11 > num7)
				{
					num7 = num11;
				}
			}
		}
		double num12 = 1.0 / (double)Math.Max(8000, sr);
		float num13 = (float)(1.0 / (520.0 * Math.PI) / (1.0 / (520.0 * Math.PI) + num12));
		float[] array = new float[num];
		float num14 = 0f;
		float num15 = 0f;
		double num16 = 1E-14;
		for (int l = 0; l < num; l++)
		{
			float num17 = mono[l];
			num15 = num13 * (num15 + num17 - num14);
			num14 = num17;
			array[l] = num15;
			num16 += (double)num15 * (double)num15;
		}
		double num18 = 0.0;
		if (num <= num5)
		{
			num18 = num16 / (double)Math.Max(1, num);
		}
		else
		{
			for (int m = 0; m <= num - num5; m += num6)
			{
				double num19 = 0.0;
				int num20 = m + num5;
				for (int n = m; n < num20; n++)
				{
					double num21 = array[n];
					num19 += num21 * num21;
				}
				double num22 = num19 / (double)num5;
				if (num22 > num18)
				{
					num18 = num22;
				}
			}
		}
		win40Db = 20f * Mathf.Log10(Mathf.Max((float)Math.Sqrt(num7), 1E-07f));
		aWin40Db = 20f * Mathf.Log10(Mathf.Max((float)Math.Sqrt(num18), 1E-07f));
	}

	private static void ApplyStepCalibrationInPlace(float[] interleaved, int frames, int channels, int sr, string footwear, string surface, string gait)
	{
		if (interleaved == null || frames <= 16 || channels < 1 || channels > 2 || sr <= 0)
		{
			return;
		}
		float[] array;
		if (channels == 1)
		{
			array = interleaved;
		}
		else
		{
			array = new float[frames];
			for (int i = 0; i < frames; i++)
			{
				array[i] = 0.5f * (interleaved[2 * i] + interleaved[2 * i + 1]);
			}
		}
		MeasureStepTransientDb(array, sr, out var peakLinear, out var win40Db, out var aWin40Db);
		if (peakLinear < 1E-05f)
		{
			return;
		}
		if (win40Db - aWin40Db > 4.5f)
		{
			double num = 1.0 / (double)sr;
			float num2 = (float)(1.0 / (190.0 * Math.PI) / (1.0 / (190.0 * Math.PI) + num));
			for (int j = 0; j < channels; j++)
			{
				float num3 = 0f;
				float num4 = 0f;
				for (int k = 0; k < frames; k++)
				{
					int num5 = k * channels + j;
					float num6 = interleaved[num5];
					num4 = num2 * (num4 + num6 - num3);
					num3 = num6;
					interleaved[num5] = num4;
				}
			}
			if (channels == 2)
			{
				for (int l = 0; l < frames; l++)
				{
					array[l] = 0.5f * (interleaved[2 * l] + interleaved[2 * l + 1]);
				}
			}
			MeasureStepTransientDb(array, sr, out peakLinear, out win40Db, out aWin40Db);
			if (peakLinear < 1E-05f)
			{
				return;
			}
		}
		float num7 = 0.55f * aWin40Db + 0.45f * win40Db;
		float num8 = Mathf.Clamp(ResolveTargetStepCompositeDb(footwear, surface, gait) - num7, -18f, 11f);
		float num9 = Mathf.Pow(10f, num8 / 20f);
		int num10 = frames * channels;
		if (peakLinear * num9 > 0.85f)
		{
			if (num9 > 1f)
			{
				num9 = Mathf.Min(num9, 0.85f / peakLinear * 1.12f);
				float num11 = 0.663f;
				float num12 = 0.85f / (float)Math.Tanh(1.12);
				for (int m = 0; m < num10; m++)
				{
					float num13 = interleaved[m] * num9;
					float num14 = ((num13 < 0f) ? (0f - num13) : num13);
					if (num14 > num11)
					{
						float num15 = (float)Math.Tanh(num14 / 0.85f) * num12;
						num13 = ((num13 < 0f) ? (0f - num15) : num15);
					}
					interleaved[m] = num13;
				}
				return;
			}
			num9 = 0.85f / peakLinear;
		}
		for (int n = 0; n < num10; n++)
		{
			interleaved[n] *= num9;
		}
	}

	private AudioClip LoadCalibratedStepClip(string relative, string footwear, string surface, string gait)
	{
		if (string.IsNullOrEmpty(relative))
		{
			return null;
		}
		relative = relative.Replace('\\', '/').TrimStart('/');
		string key = "stepcal:" + footwear + "|" + surface + "|" + gait + "|" + relative;
		AudioClip audioClip = CachedClip(key);
		if (audioClip != null)
		{
			return audioClip;
		}
		string fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
		if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Audio path leaves pack");
		}
		float[] samples = null;
		int sampleFrames = 0;
		int channels = 0;
		int sampleRate = 0;
		if (!File.Exists(fullPath))
		{
			long startTicks = RaidPerfProfiler.Begin();
			if (voiceBanks == null || !voiceBanks.TryDecodeSamples(relative, out samples, out sampleFrames, out channels, out sampleRate) || samples == null)
			{
				return null;
			}
			RaidPerfProfiler.RecordAudioDecode(startTicks, relative);
		}
		else
		{
			using FileStream fileStream = File.OpenRead(fullPath);
			using BinaryReader binaryReader = new BinaryReader(fileStream);
			if (new string(binaryReader.ReadChars(4)) != "RIFF")
			{
				throw new InvalidDataException("Expected WAV");
			}
			binaryReader.ReadInt32();
			if (new string(binaryReader.ReadChars(4)) != "WAVE")
			{
				throw new InvalidDataException("Expected WAVE");
			}
			int num = 0;
			byte[] array = null;
			while (fileStream.Position + 8 <= fileStream.Length)
			{
				string text = new string(binaryReader.ReadChars(4));
				int num2 = binaryReader.ReadInt32();
				long num3 = fileStream.Position + num2;
				if (num2 < 0 || num3 > fileStream.Length)
				{
					throw new InvalidDataException("Invalid WAV chunk");
				}
				if (text == "fmt ")
				{
					if (binaryReader.ReadInt16() != 1)
					{
						throw new InvalidDataException("Expected PCM");
					}
					channels = binaryReader.ReadInt16();
					sampleRate = binaryReader.ReadInt32();
					binaryReader.ReadInt32();
					binaryReader.ReadInt16();
					num = binaryReader.ReadInt16();
				}
				else if (text == "data")
				{
					array = binaryReader.ReadBytes(num2);
				}
				fileStream.Position = num3 + (num2 & 1);
			}
			if (array == null || num != 16 || channels < 1 || channels > 2 || sampleRate < 8000 || sampleRate > 96000 || array.Length > sampleRate * channels * 2 * 60)
			{
				throw new InvalidDataException("Invalid source PCM");
			}
			samples = new float[array.Length / 2];
			for (int i = 0; i < samples.Length; i++)
			{
				samples[i] = (float)(short)(array[2 * i] | (array[2 * i + 1] << 8)) / 32768f;
			}
			sampleFrames = samples.Length / channels;
		}
		ApplyStepCalibrationInPlace(samples, sampleFrames, channels, sampleRate, footwear, surface, gait);
		AudioClip audioClip2 = AudioClip.Create("GF2_Step_" + relative, sampleFrames, channels, sampleRate, stream: false);
		audioClip2.hideFlags = HideFlags.DontUnloadUnusedAsset;
		if (!audioClip2.SetData(samples, 0))
		{
			UnityEngine.Object.Destroy(audioClip2);
			return null;
		}
		return Store(key, audioClip2);
	}

	private static float[] BiquadFilter(float[] x, double b0, double b1, double b2, double a1, double a2)
	{
		int num = x.Length;
		float[] array = new float[num];
		double num2 = 0.0;
		double num3 = 0.0;
		double num4 = 0.0;
		double num5 = 0.0;
		for (int i = 0; i < num; i++)
		{
			double num6 = x[i];
			double num7 = b0 * num6 + b1 * num2 + b2 * num3 - a1 * num4 - a2 * num5;
			array[i] = (float)num7;
			num3 = num2;
			num2 = num6;
			num5 = num4;
			num4 = num7;
		}
		return array;
	}

	private static float[] Lpf(float[] x, int sr, double fc, double q = 0.7071)
	{
		double num = Math.PI * 2.0 * fc / (double)sr;
		double num2 = Math.Cos(num);
		double num3 = Math.Sin(num) / (2.0 * q);
		double num4 = 1.0 + num3;
		double num5 = (1.0 - num2) / num4;
		double num6 = num5 * 0.5;
		return BiquadFilter(x, num6, num5, num6, -2.0 * num2 / num4, (1.0 - num3) / num4);
	}

	private static float[] Hpf(float[] x, int sr, double fc, double q = 0.7071)
	{
		double num = Math.PI * 2.0 * fc / (double)sr;
		double num2 = Math.Cos(num);
		double num3 = Math.Sin(num) / (2.0 * q);
		double num4 = 1.0 + num3;
		double num5 = (1.0 + num2) * 0.5 / num4;
		double b = (0.0 - (1.0 + num2)) / num4;
		return BiquadFilter(x, num5, b, num5, -2.0 * num2 / num4, (1.0 - num3) / num4);
	}

	private static float[] PeakingEq(float[] x, int sr, double f0, double q, double gainDb)
	{
		double num = Math.Pow(10.0, gainDb / 40.0);
		double num2 = Math.PI * 2.0 * f0 / (double)sr;
		double num3 = Math.Cos(num2);
		double num4 = Math.Sin(num2) / (2.0 * q);
		double num5 = 1.0 + num4 / num;
		return BiquadFilter(x, (1.0 + num4 * num) / num5, -2.0 * num3 / num5, (1.0 - num4 * num) / num5, -2.0 * num3 / num5, (1.0 - num4 / num) / num5);
	}

	private static float[] CavityComb3(float[] x, int sr, double ms1, float g1, double ms2, float g2, double ms3, float g3, double fbMs, float fbGain)
	{
		int num = x.Length;
		int num2 = Math.Max(1, (int)Math.Round(ms1 * 0.001 * (double)sr));
		int num3 = Math.Max(1, (int)Math.Round(ms2 * 0.001 * (double)sr));
		int num4 = Math.Max(1, (int)Math.Round(ms3 * 0.001 * (double)sr));
		int num5 = ((fbGain != 0f) ? Math.Max(1, (int)Math.Round(fbMs * 0.001 * (double)sr)) : 0);
		float[] array = new float[num];
		for (int i = 0; i < num; i++)
		{
			float num6 = x[i];
			if (i >= num2)
			{
				num6 += x[i - num2] * g1;
			}
			if (i >= num3)
			{
				num6 += x[i - num3] * g2;
			}
			if (i >= num4)
			{
				num6 += x[i - num4] * g3;
			}
			if (num5 > 0 && i >= num5)
			{
				num6 += array[i - num5] * fbGain;
			}
			array[i] = num6;
		}
		return array;
	}

	private static float[] ApplyHelmetB3(float[] x, int sr)
	{
		float[] x2 = Lpf(Hpf(x, sr, 135.0), sr, 3750.0);
		x2 = CavityComb3(x2, sr, 2.1, 0.32f, 4.8, -0.2f, 8.2, 0.14f, 2.85, 0.2f);
		x2 = PeakingEq(x2, sr, 320.0, 1.9, 5.8);
		x2 = PeakingEq(x2, sr, 980.0, 3.0, 4.0);
		x2 = PeakingEq(x2, sr, 2300.0, 2.0, -2.0);
		float num = 1f / (float)Math.Tanh(1.85);
		for (int i = 0; i < x2.Length; i++)
		{
			x2[i] = (float)Math.Tanh((double)x2[i] * 1.85) * num;
		}
		return x2;
	}

	private static float[] ApplyHelmetB5(float[] x, int sr)
	{
		float[] x2 = Lpf(Hpf(Hpf(x, sr, 290.0), sr, 260.0), sr, 4100.0);
		x2 = CavityComb3(x2, sr, 1.55, 0.4f, 3.4, -0.28f, 6.1, 0.18f, 1.95, 0.28f);
		x2 = PeakingEq(x2, sr, 920.0, 3.6, 5.0);
		x2 = PeakingEq(x2, sr, 2150.0, 3.2, 5.5);
		for (int i = 0; i < x2.Length; i++)
		{
			x2[i] = ((x2[i] >= 0f) ? ((float)Math.Tanh((double)x2[i] * 3.6)) : ((float)Math.Tanh((double)x2[i] * 2.5)));
		}
		return Lpf(x2, sr, 4200.0);
	}

	private AudioClip GetOrCreateHelmetClip(AudioClip src, bool isRogueB5)
	{
		if (src == null || src.loadType != AudioClipLoadType.DecompressOnLoad)
		{
			return null;
		}
		string key = (isRogueB5 ? "helmet:B5:" : "helmet:B3:") + src.GetInstanceID();
		AudioClip audioClip = CachedClip(key);
		if (audioClip != null)
		{
			return audioClip;
		}
		if (src.loadState == AudioDataLoadState.Unloaded)
		{
			src.LoadAudioData();
		}
		if (src.loadState != AudioDataLoadState.Loaded)
		{
			return null;
		}
		int samples = src.samples;
		int channels = src.channels;
		int frequency = src.frequency;
		if (samples <= 64 || channels < 1 || channels > 2 || frequency < 8000 || frequency > 96000 || samples > frequency * 30)
		{
			return null;
		}
		float[] array = new float[samples * channels];
		if (!src.GetData(array, 0))
		{
			return null;
		}
		float[] array2;
		if (channels == 1)
		{
			array2 = array;
		}
		else
		{
			array2 = new float[samples];
			for (int i = 0; i < samples; i++)
			{
				array2[i] = 0.5f * (array[2 * i] + array[2 * i + 1]);
			}
		}
		double num = 1E-12;
		for (int j = 0; j < array2.Length; j++)
		{
			num += (double)array2[j] * (double)array2[j];
		}
		float num2 = (float)Math.Sqrt(num / (double)array2.Length);
		if (num2 < 0.0001f)
		{
			return null;
		}
		float[] array3 = (isRogueB5 ? ApplyHelmetB5(array2, frequency) : ApplyHelmetB3(array2, frequency));
		double num3 = 1E-12;
		float num4 = 0f;
		foreach (float num5 in array3)
		{
			num3 += (double)num5 * (double)num5;
			float num6 = ((num5 < 0f) ? (0f - num5) : num5);
			if (num6 > num4)
			{
				num4 = num6;
			}
		}
		float num7 = (float)Math.Sqrt(num3 / (double)array3.Length);
		float num8 = ((num7 > 0.0001f) ? Mathf.Clamp(num2 / num7, 0.25f, 3.5f) : 1f);
		if (num4 * num8 > 0.94f)
		{
			num8 = 0.94f / num4;
		}
		for (int l = 0; l < array3.Length; l++)
		{
			array3[l] *= num8;
		}
		AudioClip audioClip2 = AudioClip.Create("GF2_" + (isRogueB5 ? "B5_" : "B3_") + src.name, array3.Length, 1, frequency, stream: false);
		audioClip2.hideFlags = HideFlags.DontUnloadUnusedAsset;
		if (!audioClip2.SetData(array3, 0))
		{
			UnityEngine.Object.Destroy(audioClip2);
			return null;
		}
		return Store(key, audioClip2);
	}

	internal CharacterAudio(DestroyerAppearance plugin, string directory)
	{
		owner = plugin;
		root = Path.GetFullPath(Path.Combine(directory, "Audio"));
		string text = Path.Combine(root, "manifest.json");
		if (!File.Exists(text))
		{
			throw new FileNotFoundException("Audio manifest not found", text);
		}
		manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(text));
		if (manifest == null || (manifest.version != 1 && manifest.version != 2))
		{
			throw new InvalidDataException("Unsupported character audio manifest");
		}
		if (manifest.voices != null)
		{
			VoiceSet[] voices = manifest.voices;
			foreach (VoiceSet voiceSet in voices)
			{
				if (voiceSet == null || string.IsNullOrEmpty(voiceSet.character) || voiceSet.phrases == null || string.Equals(voiceSet.language, "CN", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				Dictionary<string, Phrase> dictionary = new Dictionary<string, Phrase>(StringComparer.Ordinal);
				for (int j = 0; j < voiceSet.phrases.Length; j++)
				{
					Phrase phrase = voiceSet.phrases[j];
					if (phrase != null && !string.IsNullOrEmpty(phrase.trigger) && phrase.files != null && phrase.files.Length != 0)
					{
						dictionary[phrase.trigger] = phrase;
					}
				}
				SanitizeVoicePhrases(dictionary);
				sourcePhrases[voiceSet.character + "/" + voiceSet.language] = dictionary;
			}
		}
		if (manifest.footsteps != null)
		{
			for (int k = 0; k < manifest.footsteps.Length; k++)
			{
				StepSet stepSet = manifest.footsteps[k];
				if (stepSet != null && !string.IsNullOrEmpty(stepSet.footwear) && !string.IsNullOrEmpty(stepSet.surface) && !string.IsNullOrEmpty(stepSet.gait) && stepSet.files != null && stepSet.files.Length != 0)
				{
					stepLookup[stepSet.footwear + "|" + stepSet.surface + "|" + stepSet.gait] = stepSet;
				}
			}
		}
		if (manifest.version == 2)
		{
			try
			{
				female = new FemaleVoiceBank(root);
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("Optional FemaleVoiceBank unavailable: " + ex.Message);
			}
		}
		voiceBanks = VoiceBankArchive.TryOpen(root);
		active = this;
		try
		{
			hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "Play"), new HarmonyMethod(typeof(CharacterAudio), "BeginSpeakerPlay"), null, finalizer: new HarmonyMethod(typeof(CharacterAudio), "EndSpeakerPlay"), transpiler: new HarmonyMethod(typeof(CharacterAudio), "VoiceSample"), ilmanipulator: null);
			hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "PlayExternal"), null, null, new HarmonyMethod(typeof(CharacterAudio), "VoiceSample"));
			hooks.Patch(AccessTools.Method(typeof(BaseSpeaker), "PlayDirect"), new HarmonyMethod(typeof(CharacterAudio), "BeginSpeakerPlayDirect"), null, finalizer: new HarmonyMethod(typeof(CharacterAudio), "EndSpeakerPlay"), transpiler: new HarmonyMethod(typeof(CharacterAudio), "VoiceSample"), ilmanipulator: null);
			hooks.Patch(AccessTools.Method(typeof(Player), "Say"), new HarmonyMethod(typeof(CharacterAudio), "BeforePlayerSay"));
			MethodInfo methodInfo = AccessTools.Method(typeof(Player), "PlaySpeechFromTime", new Type[2]
			{
				typeof(TaggedClip),
				typeof(float)
			});
			if (methodInfo != null)
			{
				hooks.Patch(methodInfo, null, new HarmonyMethod(typeof(CharacterAudio), "AfterPlayerPlaySpeechFromTime"));
			}
			MethodInfo methodInfo2 = AccessTools.Method(typeof(VirtualGroup), "OnPhraseToldInGroup");
			if (methodInfo2 != null)
			{
				hooks.Patch(methodInfo2, new HarmonyMethod(typeof(CharacterAudio), "BeforeVirtualGroupPhrase"));
			}
			MethodInfo methodInfo3 = AccessTools.Method(typeof(GesturesMenu), "Init", new Type[3]
			{
				typeof(GesturesCommandsStorage),
				typeof(HashSet<EPhraseTrigger>),
				typeof(EPlayerSide)
			});
			if (methodInfo3 != null)
			{
				hooks.Patch(methodInfo3, new HarmonyMethod(typeof(CharacterAudio), "BeforeGesturesMenuInit"));
			}
			MethodInfo methodInfo4 = AccessTools.Method(typeof(GesturesMenu), "Show", Type.EmptyTypes);
			if (methodInfo4 != null)
			{
				hooks.Patch(methodInfo4, new HarmonyMethod(typeof(CharacterAudio), "BeforeGesturesMenuShow"));
			}
			MethodInfo methodInfo5 = AccessTools.Method(typeof(GesturesQuickPanel), "Show", new Type[1] { typeof(GamePlayerOwner) });
			if (methodInfo5 != null)
			{
				hooks.Patch(methodInfo5, null, new HarmonyMethod(typeof(CharacterAudio), "AfterGesturesQuickPanelShow"));
			}
			hooks.Patch(AccessTools.Method(typeof(SoundBank), "Play"), new HarmonyMethod(typeof(CharacterAudio), "BeginStep"), null, null, new HarmonyMethod(typeof(CharacterAudio), "EndStep"), null);
			hooks.Patch(AccessTools.Method(typeof(SoundBank), "PickClipsByDistance"), null, new HarmonyMethod(typeof(CharacterAudio), "StepSamples"));
			hooks.Patch(AccessTools.Method(typeof(ObservedPlayerAudioController), "PlayPhraseFromCommand"), new HarmonyMethod(typeof(CharacterAudio), "TrackObserved"));
			string[] array = new string[2] { "DefaultPlay", "PlaySoundBank" };
			foreach (string name in array)
			{
				hooks.Patch(AccessTools.Method(typeof(ObservedPlayerAudioController), name), new HarmonyMethod(typeof(CharacterAudio), "BeginObservedSteps"), null, null, new HarmonyMethod(typeof(CharacterAudio), "EndObservedSteps"), null);
			}
			array = new string[2] { "DefaultPlay", "PlayStepSound" };
			foreach (string name2 in array)
			{
				hooks.Patch(AccessTools.Method(typeof(Player), name2), new HarmonyMethod(typeof(CharacterAudio), "BeginLocalSteps"), null, null, new HarmonyMethod(typeof(CharacterAudio), "EndLocalSteps"), null);
			}
			int num = sourcePhrases.Keys.Count((string text2) => text2.StartsWith("gfl2.enemy.", StringComparison.Ordinal));
			int num2 = sourcePhrases.Count - num;
			Plugin.Log?.LogInfo("Modular CharacterAudio ready: " + num2 + " playable packs + " + num + " enemy packs.");
		}
		catch
		{
			hooks.UnpatchSelf();
			female?.Dispose();
			active = null;
			throw;
		}
	}

	private static bool BeforeVirtualGroupPhrase(BaseSpeaker speaker)
	{
		try
		{
			if (EchelonRuntime.ActiveMembers.Count == 0)
			{
				return true;
			}
			CharacterAudio characterAudio = active;
			if (characterAudio == null || speaker == null)
			{
				return true;
			}
			return !characterAudio.IsSpeakerLocal(speaker);
		}
		catch
		{
			return true;
		}
	}

	private void TryRemapInjurySeverity(BaseSpeaker speaker, Player player, ref EPhraseTrigger trigger, ref string customKey)
	{
		if (trigger != EPhraseTrigger.OnBeingHurt && trigger != EPhraseTrigger.HurtLight && trigger != EPhraseTrigger.HurtMedium && trigger != EPhraseTrigger.HurtHeavy && trigger != EPhraseTrigger.Bleeding)
		{
			return;
		}
		Player player2 = player;
		if (player2 == null && speaker != null && speakers.TryGetValue(speaker, out var value))
		{
			player2 = value.Player;
		}
		if (player2 == null)
		{
			return;
		}
		int num = ComputeInjurySeverity(player2);
		if (num < 4 && (trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.HurtMedium))
		{
			if (num >= 3)
			{
				trigger = EPhraseTrigger.HurtNearDeath;
			}
			else if (num == 2)
			{
				trigger = EPhraseTrigger.HurtHeavy;
			}
		}
	}

	private static bool IsUrgentInterrupt(EPhraseTrigger trigger)
	{
		if (trigger != EPhraseTrigger.OnDeath && trigger != EPhraseTrigger.OnAgony && trigger != EPhraseTrigger.HurtNearDeath && trigger != EPhraseTrigger.HurtHeavy && trigger != EPhraseTrigger.OnEnemyGrenade)
		{
			return trigger == EPhraseTrigger.FriendlyFire;
		}
		return true;
	}

	private bool TryRemapFriendlyReaction(BaseSpeaker speaker, Player player, ref EPhraseTrigger trigger, out string skipReason)
	{
		skipReason = "SKIPPED_FF_REMAP";
		if (speaker == null && player == null)
		{
			return true;
		}
		Player player2 = player;
		if (player2 == null && speaker != null && speakers.TryGetValue(speaker, out var value))
		{
			player2 = value.Player;
		}
		bool flag = (player2 != null && player2.IsYourPlayer) || (speaker != null && IsSpeakerLocal(speaker));
		if (!flag && (speaker == null || !IsSpeakerFriendly(speaker)) && (!(player2 != null) || !(owner != null) || !owner.IsFriendlyActor(player2.ProfileId, player2.PlayerBody?.Equipment?.Id.ToString(), player2)))
		{
			return true;
		}
		string text = player2?.ProfileId;
		if (string.IsNullOrEmpty(text) && speaker != null && speakers.TryGetValue(speaker, out var value2))
		{
			text = value2.Profile;
		}
		if (trigger == EPhraseTrigger.OnGrenade)
		{
			Vector3 originPos = ((player2 != null) ? player2.Position : (CurrentWorld()?.MainPlayer?.Position ?? Vector3.zero));
			WardrobeVoiceEvents.NotifyFriendlyGrenadeThrown(text, originPos);
			return true;
		}
		if (trigger == EPhraseTrigger.OnEnemyGrenade)
		{
			Vector3 reactorPos = ((player2 != null) ? player2.Position : (CurrentWorld()?.MainPlayer?.Position ?? Vector3.zero));
			if (WardrobeVoiceEvents.IsFriendlyGrenadeReaction(player2, reactorPos, out var closestFriendlyGrenadeDist))
			{
				if (!flag && closestFriendlyGrenadeDist <= 10.5f && Time.unscaledTime >= nextSquadFriendlyGrenadeDodgeAt)
				{
					nextSquadFriendlyGrenadeDodgeAt = Time.unscaledTime + 7.5f;
					trigger = EPhraseTrigger.GetBack;
					return true;
				}
				skipReason = "SKIPPED_FRIENDLY_GRENADE";
				return false;
			}
		}
		if (flag)
		{
			if (!manualLocalDemandInProgress && (trigger == EPhraseTrigger.OnSix || trigger == EPhraseTrigger.LeftFlank || trigger == EPhraseTrigger.RightFlank || trigger == EPhraseTrigger.InTheFront) && !ValidateAndRemapDirectionalCallout(player2, player2, ref trigger, out skipReason))
			{
				return false;
			}
			return true;
		}
		if (trigger == EPhraseTrigger.OnSix || trigger == EPhraseTrigger.LeftFlank || trigger == EPhraseTrigger.RightFlank || trigger == EPhraseTrigger.InTheFront)
		{
			Player mainCmdr = CurrentWorld()?.MainPlayer;
			if (!ValidateAndRemapDirectionalCallout(mainCmdr, player2, ref trigger, out skipReason))
			{
				return false;
			}
		}
		if (trigger == EPhraseTrigger.LowKarmaAttack)
		{
			trigger = EPhraseTrigger.FriendlyFire;
			return WardrobeVoiceEvents.TryClaimEscortFriendlyFireCooldown(text);
		}
		if (!string.IsNullOrEmpty(text) && WardrobeVoiceEvents.IsRecentlyHitByLocal(text))
		{
			if (trigger == EPhraseTrigger.FriendlyFire)
			{
				return true;
			}
			if (trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.HurtMedium || trigger == EPhraseTrigger.OnBeingHurtDissapoinment || trigger == EPhraseTrigger.OnEnemyShot || trigger == EPhraseTrigger.UnderFire || trigger == EPhraseTrigger.OnFirstContact || trigger == EPhraseTrigger.OnFight || trigger == EPhraseTrigger.Toxic || trigger == EPhraseTrigger.Provocation)
			{
				if (WardrobeVoiceEvents.TryClaimEscortFriendlyFireCooldown(text))
				{
					trigger = EPhraseTrigger.FriendlyFire;
					return true;
				}
				return false;
			}
		}
		return true;
	}

	private float UpdateAndReadCommanderSpinDeg(Player main)
	{
		if (main == null)
		{
			return 0f;
		}
		float unscaledTime = Time.unscaledTime;
		Vector3 lookDirection = main.LookDirection;
		lookDirection.y = 0f;
		if (lookDirection.sqrMagnitude < 0.001f)
		{
			return cmdRecentSpinDeg;
		}
		lookDirection.Normalize();
		if (lastCmdSpinSampleTime < 0f || unscaledTime - lastCmdSpinSampleTime > 1.6f || lastCmdLookFlat.sqrMagnitude < 0.001f)
		{
			lastCmdSpinSampleTime = unscaledTime;
			lastCmdLookFlat = lookDirection;
			cmdRecentSpinDeg = 0f;
			return 0f;
		}
		float num = Mathf.Exp((0f - Mathf.Max(0f, unscaledTime - lastCmdSpinSampleTime)) / 0.85f);
		float num2 = Vector3.Angle(lastCmdLookFlat, lookDirection);
		cmdRecentSpinDeg = cmdRecentSpinDeg * num + num2;
		lastCmdLookFlat = lookDirection;
		lastCmdSpinSampleTime = unscaledTime;
		return cmdRecentSpinDeg;
	}

	private bool ValidateAndRemapDirectionalCallout(Player mainCmdr, Player speakerActor, ref EPhraseTrigger trigger, out string skipReason)
	{
		skipReason = "SKIPPED_STALE_DIRECTIONAL";
		if (mainCmdr == null)
		{
			return true;
		}
		float num = UpdateAndReadCommanderSpinDeg(mainCmdr);
		Vector3 vector = Vector3.zero;
		bool flag = false;
		try
		{
			BotOwner botOwner = speakerActor?.AIData?.BotOwner;
			EnemyInfo enemyInfo = botOwner?.Memory?.GoalEnemy;
			if (enemyInfo != null && enemyInfo.Person != null && enemyInfo.Person.HealthController != null && enemyInfo.Person.HealthController.IsAlive && (enemyInfo.IsVisible || (enemyInfo.HaveSeen && Time.time - enemyInfo.TimeLastSeen <= 4.2f)) && enemyInfo.Distance <= 56f)
			{
				vector = enemyInfo.CurrPosition;
				flag = true;
			}
			else if (botOwner?.EnemiesController?.EnemyInfos != null)
			{
				float num2 = 56f;
				foreach (KeyValuePair<IPlayer, EnemyInfo> enemyInfo2 in botOwner.EnemiesController.EnemyInfos)
				{
					EnemyInfo value = enemyInfo2.Value;
					if (value != null && value.IsVisible && !(value.Distance > num2) && value.Person != null && value.Person.HealthController != null && value.Person.HealthController.IsAlive)
					{
						num2 = value.Distance;
						vector = value.CurrPosition;
						flag = true;
					}
				}
			}
			else if ((object)speakerActor == mainCmdr)
			{
				GameWorld gameWorld = CurrentWorld();
				if (gameWorld?.RegisteredPlayers != null && owner != null)
				{
					float num3 = 2304f;
					for (int i = 0; i < gameWorld.RegisteredPlayers.Count; i++)
					{
						Player player = gameWorld.RegisteredPlayers[i] as Player;
						if (!(player == null) && (object)player != mainCmdr && player.HealthController != null && player.HealthController.IsAlive && !owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player))
						{
							float sqrMagnitude = (player.Position - mainCmdr.Position).sqrMagnitude;
							if (sqrMagnitude < num3)
							{
								num3 = sqrMagnitude;
								vector = player.Position;
								flag = true;
							}
						}
					}
				}
			}
		}
		catch
		{
		}
		if (!flag)
		{
			return false;
		}
		if (num >= 68f)
		{
			trigger = EPhraseTrigger.LocateHostiles;
			return true;
		}
		Vector3 lookDirection = mainCmdr.LookDirection;
		lookDirection.y = 0f;
		Vector3 vector2 = vector - mainCmdr.Position;
		vector2.y = 0f;
		float magnitude = vector2.magnitude;
		if (magnitude < 1f || magnitude > 56f || lookDirection.sqrMagnitude < 0.001f)
		{
			trigger = EPhraseTrigger.LocateHostiles;
			return true;
		}
		lookDirection.Normalize();
		Vector3 rhs = vector2 / magnitude;
		float num4 = Vector3.Dot(lookDirection, rhs);
		float num5 = lookDirection.x * rhs.z - lookDirection.z * rhs.x;
		if (num4 <= -0.58f && magnitude <= 40f)
		{
			trigger = EPhraseTrigger.OnSix;
		}
		else if (num4 >= 0.55f)
		{
			trigger = EPhraseTrigger.InTheFront;
		}
		else if (num5 > 0.35f)
		{
			trigger = EPhraseTrigger.RightFlank;
		}
		else if (num5 < -0.35f)
		{
			trigger = EPhraseTrigger.LeftFlank;
		}
		else
		{
			trigger = EPhraseTrigger.LocateHostiles;
		}
		return true;
	}

	private bool HasNearbyAliveFriendlyCompanion(Player selfPlayer, float maxRadiusMeters = 34f)
	{
		GameWorld gameWorld = CurrentWorld();
		Player player = gameWorld?.MainPlayer;
		if (gameWorld == null || player == null)
		{
			return false;
		}
		Vector3 vector = ((selfPlayer != null) ? selfPlayer.Position : player.Position);
		float num = maxRadiusMeters * maxRadiusMeters;
		if (selfPlayer != null && (object)selfPlayer != player)
		{
			IHealthController healthController = player.HealthController;
			if (healthController != null && healthController.IsAlive && (player.Position - vector).sqrMagnitude <= num)
			{
				return true;
			}
		}
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		for (int i = 0; i < activeMembers.Count; i++)
		{
			EchelonMemberState echelonMemberState = activeMembers[i];
			if (echelonMemberState != null && echelonMemberState.IsAlive && !(echelonMemberState.Player == null) && (object)echelonMemberState.Player != selfPlayer && (echelonMemberState.Player.Position - vector).sqrMagnitude <= num)
			{
				return true;
			}
		}
		List<IPlayer> registeredPlayers = gameWorld.RegisteredPlayers;
		if (registeredPlayers != null && owner != null)
		{
			for (int j = 0; j < registeredPlayers.Count; j++)
			{
				Player player2 = registeredPlayers[j] as Player;
				if (!(player2 == null) && (object)player2 != selfPlayer && (object)player2 != player && player2.HealthController != null && player2.HealthController.IsAlive && !((player2.Position - vector).sqrMagnitude > num) && owner.IsFriendlyActor(player2.ProfileId, player2.PlayerBody?.Equipment?.Id.ToString(), player2))
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool TryInterceptFriendlySoloMutter(BaseSpeaker speaker, Player playerHint, EPhraseTrigger trigger, out string skipOutcome)
	{
		skipOutcome = null;
		if (trigger != EPhraseTrigger.OnMutter && trigger != EPhraseTrigger.MumblePhrase)
		{
			return false;
		}
		if (ExplicitEscortScriptedSay || manualLocalDemandInProgress)
		{
			return false;
		}
		Player player = playerHint;
		if (player == null && speaker != null && speakers.TryGetValue(speaker, out var value))
		{
			player = value.Player;
		}
		GameWorld gameWorld = CurrentWorld();
		Player player2 = gameWorld?.MainPlayer;
		if (gameWorld == null || gameWorld is HideoutGameWorld || !RaidWorldReady.IsBattleRaid || player2 == null)
		{
			return false;
		}
		if (player == null && speaker != null && IsSpeakerLocal(speaker))
		{
			player = player2;
		}
		if (!HasNearbyAliveFriendlyCompanion(player ?? player2))
		{
			return false;
		}
		bool flag = Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryTriggerNearbySquadInteraction(gameWorld, player2, player);
		skipOutcome = (flag ? "REDIRECTED_SQUAD_INTERACTION" : "SKIPPED_MUTTER_NEAR_SQUAD");
		return true;
	}

	private static bool IsDeathTrigger(EPhraseTrigger trigger)
	{
		if (trigger != EPhraseTrigger.OnDeath)
		{
			return trigger == EPhraseTrigger.OnAgony;
		}
		return true;
	}

	private static bool IsNonSpeechTrigger(EPhraseTrigger trigger)
	{
		if (trigger != EPhraseTrigger.None && trigger != EPhraseTrigger.PhraseNone)
		{
			return trigger == EPhraseTrigger.OnBreath;
		}
		return true;
	}

	private bool IsSpeakerDead(BaseSpeaker speaker)
	{
		if (speaker == null || !speakers.TryGetValue(speaker, out var value))
		{
			return false;
		}
		IHealthController healthController = value.Player?.HealthController;
		if (healthController != null)
		{
			return !healthController.IsAlive;
		}
		return false;
	}

	private bool IsSpeakerLocal(BaseSpeaker speaker)
	{
		if (speaker == null)
		{
			return false;
		}
		Player player = CurrentWorld()?.MainPlayer;
		if (player != null && player.Speaker == speaker)
		{
			return true;
		}
		if (!speakers.TryGetValue(speaker, out var value))
		{
			return false;
		}
		if (!value.Own)
		{
			if (value.Player != null)
			{
				return value.Player.IsYourPlayer;
			}
			return false;
		}
		return true;
	}

	private bool IsSpeakerFriendly(BaseSpeaker speaker)
	{
		if (speaker == null)
		{
			return false;
		}
		if (IsSpeakerLocal(speaker))
		{
			return true;
		}
		if (!speakers.TryGetValue(speaker, out var value))
		{
			return false;
		}
		if (owner == null)
		{
			return false;
		}
		if (!owner.IsEscortActor(value.Profile, value.Equipment))
		{
			return owner.IsFriendlyActor(value.Profile, value.Equipment, value.Player);
		}
		return true;
	}

	private bool IsSayApprovedSpeaker(BaseSpeaker speaker, float now)
	{
		if (speaker != null && explicitlyApprovedSpeakerUntil.TryGetValue(speaker, out var value))
		{
			return now <= value;
		}
		return false;
	}

	private static bool TryResolveSquadCalloutCategory(EPhraseTrigger trigger, out string category, out float cooldownSec)
	{
		switch (trigger)
		{
		case EPhraseTrigger.OnFirstContact:
		case EPhraseTrigger.OnRepeatedContact:
		case EPhraseTrigger.OnFight:
		case EPhraseTrigger.LeftFlank:
		case EPhraseTrigger.Scav:
		case EPhraseTrigger.SniperPhrase:
		case EPhraseTrigger.RightFlank:
		case EPhraseTrigger.InTheFront:
			category = "Contact";
			cooldownSec = 4.8f;
			return true;
		case EPhraseTrigger.OnEnemyGrenade:
			category = "GrenadeWarn";
			cooldownSec = 3.2f;
			return true;
		case EPhraseTrigger.OnEnemyConversation:
		case EPhraseTrigger.Silence:
		case EPhraseTrigger.NoisePhrase:
			category = "StealthNoise";
			cooldownSec = 9f;
			return true;
		case EPhraseTrigger.CoverMe:
		case EPhraseTrigger.GetBack:
		case EPhraseTrigger.HoldPosition:
		case EPhraseTrigger.Suppress:
		case EPhraseTrigger.Spreadout:
		case EPhraseTrigger.GetInCover:
		case EPhraseTrigger.Regroup:
		case EPhraseTrigger.Going:
		case EPhraseTrigger.Covering:
		case EPhraseTrigger.OnPosition:
			category = "TacticalMove";
			cooldownSec = 6f;
			return true;
		case EPhraseTrigger.OnLostVisual:
		case EPhraseTrigger.Clear:
		case EPhraseTrigger.LostVisual:
			category = "LostVisual";
			cooldownSec = 7.5f;
			return true;
		case EPhraseTrigger.OnGoodWork:
		case EPhraseTrigger.OnEnemyDown:
		case EPhraseTrigger.BadWork:
		case EPhraseTrigger.GoodWork:
		case EPhraseTrigger.EnemyDown:
		case EPhraseTrigger.ScavDown:
			category = "Praise";
			cooldownSec = 3.5f;
			return true;
		case EPhraseTrigger.OnEnemyShot:
		case EPhraseTrigger.UnderFire:
			category = "EnemyHit";
			cooldownSec = 2.6f;
			return true;
		case EPhraseTrigger.OnWeaponReload:
			category = "SquadReload";
			cooldownSec = 3.8f;
			return true;
		case EPhraseTrigger.OnGrenade:
			category = "SquadGrenadeThrow";
			cooldownSec = 2.2f;
			return true;
		default:
			category = null;
			cooldownSec = 0f;
			return false;
		}
	}

	private static bool IsEphemeralTacticalTrigger(EPhraseTrigger trigger)
	{
		if (trigger != EPhraseTrigger.GetInCover && trigger != EPhraseTrigger.GetBack && trigger != EPhraseTrigger.Covering && trigger != EPhraseTrigger.Going && trigger != EPhraseTrigger.OnPosition && trigger != EPhraseTrigger.Clear && trigger != EPhraseTrigger.OnMutter && trigger != EPhraseTrigger.MumblePhrase && trigger != EPhraseTrigger.Silence && trigger != EPhraseTrigger.NoisePhrase && trigger != EPhraseTrigger.OnEnemyConversation && trigger != EPhraseTrigger.LostVisual && trigger != EPhraseTrigger.OnLostVisual && trigger != EPhraseTrigger.CoverMe)
		{
			return trigger == EPhraseTrigger.Suppress;
		}
		return true;
	}

	private bool HasQuieterNearbyEscort(BaseSpeaker speaker, float now, float recentWindowSec = 10f)
	{
		if (speaker == null || !lastRoutineBarkTime.TryGetValue(speaker, out var value) || now - value >= recentWindowSec)
		{
			return false;
		}
		Player player = null;
		if (speakers.TryGetValue(speaker, out var value2))
		{
			player = value2.Player;
		}
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		if (activeMembers == null || activeMembers.Count < 2)
		{
			return false;
		}
		for (int i = 0; i < activeMembers.Count; i++)
		{
			EchelonMemberState echelonMemberState = activeMembers[i];
			if (echelonMemberState != null && echelonMemberState.IsAlive && !(echelonMemberState.Player == null) && echelonMemberState.Player.Speaker != null)
			{
				BaseSpeaker speaker2 = echelonMemberState.Player.Speaker;
				if (speaker2 != speaker && (!(player != null) || !((echelonMemberState.Player.Position - player.Position).sqrMagnitude > 784f)) && !IsSpeakerActive(speaker2, out var _) && (!lastRoutineBarkTime.TryGetValue(speaker2, out var value3) || now - value3 >= recentWindowSec))
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool TryGateFriendlySquadCallout(BaseSpeaker speaker, EPhraseTrigger trigger, float now, out string skipOutcome)
	{
		skipOutcome = null;
		if (speaker == null || IsSpeakerLocal(speaker) || !IsSpeakerFriendly(speaker))
		{
			return true;
		}
		if (ExplicitEscortScriptedSay || IsSayApprovedSpeaker(speaker, now))
		{
			return true;
		}
		if (!IsUrgentInterrupt(trigger) && !IsHighPriorityFriendlyCombatTrigger(trigger) && CountActiveFriendlySpeakers(speaker, now) >= 2)
		{
			skipOutcome = "SKIPPED_SQUAD_BUSY";
			return false;
		}
		if (IsEphemeralTacticalTrigger(trigger) && HasQuieterNearbyEscort(speaker, now))
		{
			skipOutcome = "SKIPPED_FAIR_TURN";
			return false;
		}
		if ((trigger == EPhraseTrigger.OnEnemyShot || trigger == EPhraseTrigger.UnderFire) && lastSpeakerEnemyShotTime.TryGetValue(speaker, out var value) && now - value < 5.5f)
		{
			skipOutcome = "SKIPPED_KEY_CD";
			return false;
		}
		if (TryResolveSquadCalloutCategory(trigger, out var category, out var cooldownSec))
		{
			if (squadCalloutApprovedSpeaker.TryGetValue(category, out var value2) && value2 == speaker && squadCalloutApprovedUntil.TryGetValue(category, out var value3) && now <= value3)
			{
				return true;
			}
			if (squadCalloutCategoryCooldowns.TryGetValue(category, out var value4) && now < value4)
			{
				skipOutcome = "SKIPPED_SQUAD_CD";
				return false;
			}
			squadCalloutCategoryCooldowns[category] = now + cooldownSec;
			squadCalloutApprovedSpeaker[category] = speaker;
			squadCalloutApprovedUntil[category] = now + 5.5f;
		}
		return true;
	}

	private bool ShouldThrottleAiRepeat(BaseSpeaker speaker, EPhraseTrigger trigger)
	{
		if (speaker == null || IsSpeakerLocal(speaker) || IsUrgentInterrupt(trigger))
		{
			return false;
		}
		if (!IsSpeakerFriendly(speaker))
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (ExplicitEscortScriptedSay || IsSayApprovedSpeaker(speaker, unscaledTime))
		{
			return false;
		}
		bool flag = IsEphemeralTacticalTrigger(trigger);
		if (!flag && trigger != EPhraseTrigger.Roger && trigger != EPhraseTrigger.Ready && trigger != EPhraseTrigger.Repeat && trigger != EPhraseTrigger.OnFight)
		{
			return false;
		}
		float num = GetTriggerClipCount(speaker, trigger) switch
		{
			2 => 22f,
			1 => 36f,
			_ => 14f,
		};
		if (lastAiTrigger.TryGetValue(speaker, out var value) && value == trigger && lastAiTriggerTime.TryGetValue(speaker, out var value2) && unscaledTime - value2 < num)
		{
			return true;
		}
		if ((trigger == EPhraseTrigger.GetInCover || trigger == EPhraseTrigger.GetBack || trigger == EPhraseTrigger.CoverMe) && lastTacticalMoveBarkTime.TryGetValue(speaker, out var value3) && unscaledTime - value3 < 18f)
		{
			return true;
		}
		if (lastFriendlyChatterTime.TryGetValue(speaker, out var value4) && unscaledTime - value4 < 6f)
		{
			return true;
		}
		if (flag && (unscaledTime < nearbyNpcSpeechEndTime - 0.12f || unscaledTime < localSpeechEndTime - 0.12f))
		{
			return true;
		}
		if ((trigger == EPhraseTrigger.OnMutter || trigger == EPhraseTrigger.MumblePhrase || trigger == EPhraseTrigger.Covering || trigger == EPhraseTrigger.OnPosition || trigger == EPhraseTrigger.Clear || trigger == EPhraseTrigger.GetInCover || trigger == EPhraseTrigger.GetBack) && UnityEngine.Random.value > 0.58f)
		{
			return true;
		}
		return false;
	}

	private static int GetTauntWallMask()
	{
		if (cachedTauntWallMask < 0)
		{
			int mask = LayerMask.GetMask("HighPolyWithTerrainCollider", "LowPolyCollider", "Terrain");
			cachedTauntWallMask = ((mask != 0) ? mask : 268288);
		}
		return cachedTauntWallMask;
	}

	private void RecordLocalPlayerTaunt(Player localPlayer)
	{
		if (!(localPlayer == null))
		{
			float unscaledTime = Time.unscaledTime;
			if (unscaledTime - lastPlayerTauntAt > 3f)
			{
				tauntReplyCount = 0;
			}
			lastPlayerTauntAt = unscaledTime;
			lastPlayerTauntPos = localPlayer.Position + Vector3.up * 1.45f;
		}
	}

	private bool TryGateEnemyTauntReply(Player botPlayer, BaseSpeaker speaker, EPhraseTrigger trigger, out float extraDelay)
	{
		extraDelay = 0f;
		float unscaledTime = Time.unscaledTime;
		float num = unscaledTime - lastPlayerTauntAt;
		if (num < 0f || num > 2.35f)
		{
			return true;
		}
		if (speaker != null && approvedTauntReplyUntil.TryGetValue(speaker, out var value) && unscaledTime <= value)
		{
			return true;
		}
		bool num2 = trigger == EPhraseTrigger.Provocation || trigger == EPhraseTrigger.MumblePhrase || trigger == EPhraseTrigger.Mooing || trigger == EPhraseTrigger.Scav || trigger == EPhraseTrigger.OnMutter || trigger == EPhraseTrigger.OnFight || trigger == EPhraseTrigger.Gogogo || trigger == EPhraseTrigger.Toxic;
		bool flag = trigger == EPhraseTrigger.OnFirstContact;
		if (!num2 && !flag)
		{
			return true;
		}
		Player player = botPlayer;
		if (player == null && speaker != null && speakers.TryGetValue(speaker, out var value2))
		{
			player = value2.Player;
		}
		if (player == null)
		{
			return true;
		}
		Vector3 vector = player.Position + Vector3.up * 1.45f;
		Vector3 vector2 = vector - lastPlayerTauntPos;
		float sqrMagnitude = vector2.sqrMagnitude;
		if (sqrMagnitude > 784f)
		{
			if (!flag)
			{
				return false;
			}
			return false;
		}
		bool flag2 = Physics.Linecast(lastPlayerTauntPos, vector, GetTauntWallMask(), QueryTriggerInteraction.Ignore);
		if (flag)
		{
			if (!flag2)
			{
				return true;
			}
			return false;
		}
		if (flag2 && (sqrMagnitude > 196f || Mathf.Abs(vector2.y) > 3.6f))
		{
			return false;
		}
		if (speaker != null && lastEnemyTauntReplyAt.TryGetValue(speaker, out var value3) && unscaledTime - value3 < 6f)
		{
			return false;
		}
		if (tauntReplyCount >= 2)
		{
			return false;
		}
		tauntReplyCount++;
		if (tauntReplyCount == 2)
		{
			extraDelay = UnityEngine.Random.Range(0.55f, 1.1f);
		}
		if (speaker != null)
		{
			lastEnemyTauntReplyAt[speaker] = unscaledTime;
			approvedTauntReplyUntil[speaker] = unscaledTime + extraDelay + 2.6f;
		}
		return true;
	}

	private static string ClassifyEnemyChorusCategory(EPhraseTrigger trigger)
	{
		switch (trigger)
		{
		case EPhraseTrigger.Mooing:
		case EPhraseTrigger.OnMutter:
		case EPhraseTrigger.Scav:
		case EPhraseTrigger.MumblePhrase:
			return "EnemyMutter";
		case EPhraseTrigger.OnEnemyGrenade:
			return "EnemyGrenade";
		case EPhraseTrigger.OnFriendlyDown:
			return "EnemyAllyDown";
		case EPhraseTrigger.OnFirstContact:
		case EPhraseTrigger.OnEnemyConversation:
		case EPhraseTrigger.OnRepeatedContact:
		case EPhraseTrigger.OnWeaponReload:
		case EPhraseTrigger.OnFight:
		case EPhraseTrigger.Gogogo:
		case EPhraseTrigger.Suppress:
		case EPhraseTrigger.LeftFlank:
		case EPhraseTrigger.SniperPhrase:
		case EPhraseTrigger.RightFlank:
		case EPhraseTrigger.InTheFront:
		case EPhraseTrigger.Toxic:
		case EPhraseTrigger.Provocation:
			return "EnemyContact";
		default:
			return null;
		}
	}

	private bool TryGateEnemyVoice(Player botPlayer, BaseSpeaker speaker, VoiceDisposition disp, EPhraseTrigger trigger, bool canDelay, ref float delay, out string skipOutcome)
	{
		skipOutcome = null;
		Player player = botPlayer;
		if (player == null && speaker != null && speakers.TryGetValue(speaker, out var value))
		{
			player = value.Player;
		}
		Player player2 = CurrentWorld()?.MainPlayer;
		if (player2 != null && player != null && (player.Position - player2.Position).sqrMagnitude > 11025f)
		{
			skipOutcome = "SKIPPED_INAUDIBLE_DIST";
			return false;
		}
		if (!TryGateEnemyTauntReply(player, speaker, trigger, out var extraDelay))
		{
			skipOutcome = "SKIPPED_TAUNT_CHORUS";
			return false;
		}
		if (extraDelay > 0.01f && canDelay)
		{
			delay += extraDelay;
			if (speaker != null)
			{
				approvedTauntReplyUntil[speaker] = Time.unscaledTime + delay + 2.6f;
			}
		}
		string text = ClassifyEnemyChorusCategory(trigger);
		if (text == null || player == null)
		{
			return true;
		}
		float unscaledTime = Time.unscaledTime;
		for (int num = enemySpatialEvents.Count - 1; num >= 0; num--)
		{
			if (unscaledTime - enemySpatialEvents[num].Time > 9f)
			{
				enemySpatialEvents.RemoveAt(num);
			}
		}
		if (!canDelay && speaker != null)
		{
			for (int num2 = enemySpatialEvents.Count - 1; num2 >= 0; num2--)
			{
				EnemySpatialVoiceEvent enemySpatialVoiceEvent = enemySpatialEvents[num2];
				if (enemySpatialVoiceEvent.Speaker == speaker && enemySpatialVoiceEvent.Category == text && Mathf.Abs(unscaledTime - enemySpatialVoiceEvent.Time) <= 2.5f)
				{
					return true;
				}
			}
		}
		Vector3 position = player.Position;
		string text2 = disp.VoiceKey ?? "";
		switch (text)
		{
		case "EnemyMutter":
		{
			for (int j = 0; j < enemySpatialEvents.Count; j++)
			{
				EnemySpatialVoiceEvent enemySpatialVoiceEvent3 = enemySpatialEvents[j];
				if (!(enemySpatialVoiceEvent3.Category != "EnemyMutter") && unscaledTime - enemySpatialVoiceEvent3.Time < 8f && (enemySpatialVoiceEvent3.Position - position).sqrMagnitude <= 1296f)
				{
					skipOutcome = "SKIPPED_ENEMY_CHORUS";
					return false;
				}
			}
			break;
		}
		case "EnemyGrenade":
		{
			int num5 = 0;
			for (int l = 0; l < enemySpatialEvents.Count; l++)
			{
				EnemySpatialVoiceEvent enemySpatialVoiceEvent5 = enemySpatialEvents[l];
				if (!(enemySpatialVoiceEvent5.Category != "EnemyGrenade") && unscaledTime - enemySpatialVoiceEvent5.Time < 3.4f && (enemySpatialVoiceEvent5.Position - position).sqrMagnitude <= 1024f)
				{
					if (!string.IsNullOrEmpty(text2) && string.Equals(enemySpatialVoiceEvent5.VoiceKey, text2, StringComparison.Ordinal))
					{
						skipOutcome = "SKIPPED_ENEMY_CHORUS";
						return false;
					}
					num5++;
				}
			}
			if (num5 >= 2 || (num5 == 1 && !canDelay))
			{
				skipOutcome = "SKIPPED_ENEMY_CHORUS";
				return false;
			}
			if (num5 == 1 && canDelay)
			{
				delay += UnityEngine.Random.Range(0.58f, 1.05f);
			}
			break;
		}
		case "EnemyAllyDown":
		{
			for (int k = 0; k < enemySpatialEvents.Count; k++)
			{
				EnemySpatialVoiceEvent enemySpatialVoiceEvent4 = enemySpatialEvents[k];
				if (!(enemySpatialVoiceEvent4.Category != "EnemyAllyDown") && unscaledTime - enemySpatialVoiceEvent4.Time < 3.8f && (enemySpatialVoiceEvent4.Position - position).sqrMagnitude <= 1024f)
				{
					skipOutcome = "SKIPPED_ENEMY_CHORUS";
					return false;
				}
			}
			break;
		}
		case "EnemyContact":
		{
			int num3 = 0;
			bool flag = false;
			for (int i = 0; i < enemySpatialEvents.Count; i++)
			{
				EnemySpatialVoiceEvent enemySpatialVoiceEvent2 = enemySpatialEvents[i];
				if (enemySpatialVoiceEvent2.Category != "EnemyContact" || enemySpatialVoiceEvent2.Speaker == speaker)
				{
					continue;
				}
				float num4 = unscaledTime - enemySpatialVoiceEvent2.Time;
				if (!(num4 < 3f) || !((enemySpatialVoiceEvent2.Position - position).sqrMagnitude <= 900f))
				{
					continue;
				}
				if (!string.IsNullOrEmpty(text2) && string.Equals(enemySpatialVoiceEvent2.VoiceKey, text2, StringComparison.Ordinal))
				{
					skipOutcome = "SKIPPED_ENEMY_CHORUS";
					return false;
				}
				if ((enemySpatialVoiceEvent2.Position - position).sqrMagnitude <= 676f && num4 < 2.5f)
				{
					num3++;
					if (num4 < 1.2f)
					{
						flag = true;
					}
				}
			}
			if (num3 >= 2 || (flag && !canDelay))
			{
				skipOutcome = "SKIPPED_ENEMY_CHORUS";
				return false;
			}
			if (flag && canDelay)
			{
				delay += UnityEngine.Random.Range(0.62f, 1.18f);
			}
			break;
		}
		}
		enemySpatialEvents.Add(new EnemySpatialVoiceEvent
		{
			Category = text,
			VoiceKey = text2,
			Position = position,
			Time = unscaledTime + (canDelay ? delay : 0f),
			Speaker = speaker
		});
		return true;
	}

	private VoiceDisposition ResolveVoiceDisposition(BaseSpeaker speaker, Player playerHint, WardrobeChoice choice)
	{
		if (choice?.Character == null)
		{
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.NativePassThrough
			};
		}
		string text = choice.Character.id ?? "";
		string text2 = choice.Skin?.id ?? "";
		bool flag = CurrentWorld() != null;
		bool flag2 = (playerHint != null && playerHint.IsYourPlayer) || (speaker != null && IsSpeakerLocal(speaker));
		bool flag3 = flag2;
		if (!flag3 && flag)
		{
			flag3 = (speaker != null && IsSpeakerFriendly(speaker)) || (playerHint != null && owner != null && owner.IsFriendlyActor(playerHint.ProfileId, playerHint.PlayerBody?.Equipment?.Id.ToString(), playerHint));
		}
		if (flag && !flag2 && !flag3)
		{
			switch (text)
			{
			case "gfl2.voymastina.cn29186":
				return new VoiceDisposition
				{
					Mode = VoiceRouteMode.CustomVoicePack,
					VoiceKey = "gfl2.enemy.voymastina",
					IsEnemyPack = true
				};
			case "gfl2.alva.cn29186":
				return new VoiceDisposition
				{
					Mode = VoiceRouteMode.CustomVoicePack,
					VoiceKey = "gfl2.enemy.alva",
					IsEnemyPack = true
				};
			case "gfl2.mosinnagant.cn29186":
				return new VoiceDisposition
				{
					Mode = VoiceRouteMode.CustomVoicePack,
					VoiceKey = "gfl2.enemy.mosinnagant",
					IsEnemyPack = true
				};
			case "gfl2.ots14.cn29186":
				if (text2 == "skin1107402")
				{
					return new VoiceDisposition
					{
						Mode = VoiceRouteMode.CustomVoicePack,
						VoiceKey = "gfl2.enemy.enemy_groza",
						IsEnemyPack = true
					};
				}
				break;
			}
		}
		if (!text.StartsWith("gfl2.enemy.", StringComparison.Ordinal))
		{
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = text,
				IsEnemyPack = false
			};
		}
		switch (text)
		{
		case "gfl2.enemy.varjager_bosses":
		case "gfl2.enemy.varjager_guards":
		case "gfl2.enemy.mascot_greenmew":
		case "gfl2.enemy.mascot_lumi":
		case "gfl2.enemy.hammer_thorn":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.NativePassThrough
			};
		case "gfl2.enemy.plds_niter":
		case "gfl2.enemy.plds_ateraxis":
		case "gfl2.enemy.plds_iris":
		case "gfl2.enemy.plds_nyto":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.SilentGuard
			};
		case "gfl2.enemy.manni_squad":
			return new VoiceDisposition
			{
				Mode = (text2.StartsWith("rogue_", StringComparison.OrdinalIgnoreCase) ? VoiceRouteMode.NativeHelmetB5 : VoiceRouteMode.NativeHelmetB3)
			};
		case "gfl2.enemy.raider_survey":
		case "gfl2.enemy.bear_mks":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.NativeHelmetB3
			};
		case "gfl2.enemy.blackdiv_squad":
		{
			VoiceDisposition result = new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack
			};
			object voiceKey;
			switch (text2)
			{
			default:
				voiceKey = "gfl2.enemy.blackdiv_agile";
				break;
			case "n1":
			case "n3":
				voiceKey = "gfl2.enemy.blackdiv_heavy";
				break;
			case "lightning":
				voiceKey = "gfl2.enemy.blackdivboss";
				break;
			}
			result.VoiceKey = (string)voiceKey;
			result.IsEnemyPack = true;
			return result;
		}
		case "gfl2.enemy.untar_jle":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = ((text2 == "pulse") ? "gfl2.enemy.untar_officer" : "gfl2.enemy.untar_puppet"),
				IsEnemyPack = true
			};
		case "gfl2.enemy.pmd_police":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = ((text2 == "annihilate999") ? "gfl2.enemy.annihilate999" : "gfl2.enemy.security307"),
				IsEnemyPack = true
			};
		case "gfl2.enemy.jf_giants":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = ((text2 == "steropes") ? "gfl2.enemy.giants_sniper" : "gfl2.enemy.giants_assault"),
				IsEnemyPack = true
			};
		case "gfl2.enemy.aegis_smugglers":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.aegis_standard",
				IsEnemyPack = true
			};
		case "gfl2.enemy.aegis_bloodhounds":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.aegis_swap",
				IsEnemyPack = true
			};
		case "gfl2.enemy.infected_prisoners":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = (text2.StartsWith("u015", StringComparison.OrdinalIgnoreCase) ? "gfl2.enemy.prisoners_fast" : "gfl2.enemy.prisoners_medium"),
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_agl01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_1",
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_atg01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_2",
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_fac01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_3",
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_mtr01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_4",
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_ecm01":
		case "gfl2.enemy.hoc_uav01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_5",
				IsEnemyPack = true
			};
		case "gfl2.enemy.hoc_rpg01":
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = "gfl2.enemy.scav_6",
				IsEnemyPack = true
			};
		default:
			return new VoiceDisposition
			{
				Mode = VoiceRouteMode.CustomVoicePack,
				VoiceKey = text,
				IsEnemyPack = true
			};
		}
	}

	private void LogTelemetry(BaseSpeaker speaker, Player playerHint, WardrobeChoice choice, VoiceDisposition disp, string source, string rawTrigger, string effectiveTrigger, string outcome, string clipFile = "", float durationSec = 0f, string subtitleStatus = "", string context = "", bool forceFlush = false)
	{
	}

	internal bool HasTriggerClip(Player player, string triggerKey)
	{
		if (player == null || string.IsNullOrEmpty(triggerKey))
		{
			return false;
		}
		WardrobeChoice wardrobeChoice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
		if (wardrobeChoice?.Character == null)
		{
			return false;
		}
		VoiceDisposition voiceDisposition = ResolveVoiceDisposition(player.Speaker, player, wardrobeChoice);
		if (voiceDisposition.Mode != VoiceRouteMode.CustomVoicePack)
		{
			EPhraseTrigger result;
			if (voiceDisposition.Mode != VoiceRouteMode.SilentGuard)
			{
				return Enum.TryParse<EPhraseTrigger>(triggerKey, out result);
			}
			return false;
		}
		if (sourcePhrases.TryGetValue(voiceDisposition.VoiceKey + "/JP", out var value) && value.TryGetValue(triggerKey, out var value2) && value2?.files != null)
		{
			return value2.files.Any(HasAudioFile);
		}
		return false;
	}

	internal bool TryPlayLocalAutoCustom(Player player, string gateKey, string clipKey, float cooldownSec, float probability, bool urgent = false, bool bypassUrgentCooldown = false)
	{
		if (player == null || !player.IsYourPlayer || player.Speaker == null || string.IsNullOrEmpty(clipKey))
		{
			return false;
		}
		WardrobeChoice choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
		VoiceDisposition disp = ResolveVoiceDisposition(player.Speaker, player, choice);
		IHealthController healthController = player.HealthController;
		if (healthController != null && !healthController.IsAlive)
		{
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_DEAD");
			return false;
		}
		bool flag = IsKillOrMilestoneKey(clipKey);
		if (!urgent && (!flag || !CanPreemptLowPrioritySpeech(player.Speaker)) && IsSpeakerActive(player.Speaker, out var remaining))
		{
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_BUSY", "", 0f, "", "rem=" + remaining.ToString("F1") + "s");
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (urgent)
		{
			if (!bypassUrgentCooldown && unscaledTime < nextLocalUrgentVoiceTime)
			{
				LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_URGENT_CD");
				return false;
			}
		}
		else if (flag)
		{
			if (unscaledTime < nextLocalHardVoiceTime)
			{
				LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_GLOBAL_CD");
				return false;
			}
		}
		else if (unscaledTime < nextLocalAutoVoiceTime)
		{
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_GLOBAL_CD");
			return false;
		}
		if (!bypassUrgentCooldown && localTriggerCooldowns.TryGetValue(gateKey, out var value) && unscaledTime < value)
		{
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_KEY_CD", "", 0f, "", "left=" + (value - unscaledTime).ToString("F1") + "s");
			return false;
		}
		if (probability < 0.999f && UnityEngine.Random.value > probability)
		{
			float num = (IsLightFlinchOrAmbientKey(clipKey) ? 0.85f : 0.6f);
			localTriggerCooldowns[gateKey] = unscaledTime + num;
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_PROB", "", 0f, "", "p=" + probability.ToString("F2"));
			return false;
		}
		if (!PlayTriggerCore(player, clipKey, urgent, automatic: true))
		{
			LogTelemetry(player.Speaker, player, choice, disp, "Mod.VoiceEvent", gateKey, clipKey, "SKIPPED_PLAY_FAILED");
			return false;
		}
		localTriggerCooldowns[gateKey] = unscaledTime + cooldownSec;
		nextLocalUrgentVoiceTime = unscaledTime + 0.9f;
		if (IsLightFlinchOrAmbientKey(clipKey))
		{
			nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, unscaledTime + 1.8f);
			if (player.Speaker != null && (clipKey == "OnBeingHurt" || clipKey == "HurtLight"))
			{
				lastSpeakerLightHurtTime[player.Speaker] = unscaledTime;
			}
		}
		else
		{
			nextLocalHardVoiceTime = Mathf.Max(nextLocalHardVoiceTime, unscaledTime + 3.2f);
			nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, unscaledTime + (urgent ? 2.8f : 5.2f));
		}
		lastLocalVoiceActivityTime = unscaledTime;
		return true;
	}

	internal bool TryGateLocalAutoVoice(Player player, string key, float cooldownSec, float probability, bool urgent = false)
	{
		if (player == null || !player.IsYourPlayer || player.Speaker == null)
		{
			return false;
		}
		WardrobeChoice choice = SpeakerChoice(player.Speaker) ?? owner?.AudioChoice(player);
		VoiceDisposition disp = ResolveVoiceDisposition(player.Speaker, player, choice);
		IHealthController healthController = player.HealthController;
		if (healthController != null && !healthController.IsAlive)
		{
			return false;
		}
		bool flag = IsKillOrMilestoneKey(key);
		if (!urgent && (!flag || !CanPreemptLowPrioritySpeech(player.Speaker)) && IsSpeakerActive(player.Speaker, out var _))
		{
			LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_BUSY");
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (urgent)
		{
			if (unscaledTime < nextLocalUrgentVoiceTime)
			{
				LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_URGENT_CD");
				return false;
			}
		}
		else if (flag)
		{
			if (unscaledTime < nextLocalHardVoiceTime)
			{
				LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_GLOBAL_CD");
				return false;
			}
		}
		else if (unscaledTime < nextLocalAutoVoiceTime)
		{
			LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_GLOBAL_CD");
			return false;
		}
		if (localTriggerCooldowns.TryGetValue(key, out var value) && unscaledTime < value)
		{
			LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_KEY_CD");
			return false;
		}
		if (probability < 0.999f && UnityEngine.Random.value > probability)
		{
			float num = (IsLightFlinchOrAmbientKey(key) ? 0.85f : 0.6f);
			localTriggerCooldowns[key] = unscaledTime + num;
			LogTelemetry(player.Speaker, player, choice, disp, "EFT.SayAuto", key, key, "SKIPPED_PROB");
			return false;
		}
		localTriggerCooldowns[key] = unscaledTime + cooldownSec;
		nextLocalUrgentVoiceTime = unscaledTime + 0.9f;
		if (IsLightFlinchOrAmbientKey(key))
		{
			nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, unscaledTime + 1.8f);
		}
		else
		{
			nextLocalHardVoiceTime = Mathf.Max(nextLocalHardVoiceTime, unscaledTime + 3.2f);
			nextLocalAutoVoiceTime = Mathf.Max(nextLocalAutoVoiceTime, unscaledTime + (urgent ? 2.8f : 5.2f));
		}
		lastLocalVoiceActivityTime = unscaledTime;
		return true;
	}

	private static bool BeginSpeakerPlay(BaseSpeaker __instance, ref EPhraseTrigger trigger, ref TagBank __result, out SpeakerPlayState __state)
	{
		__state = new SpeakerPlayState
		{
			TriggerOverride = activeTriggerOverride,
			CustomKeyOverride = customTriggerKeyOverride,
			ExactClipOverride = exactRelativeClipOverride,
			ExactLabelOverride = exactTriggerLabelOverride,
			CallSource = activeCallSource
		};
		activeTriggerOverride = null;
		if (string.IsNullOrEmpty(activeCallSource))
		{
			activeCallSource = "EFT.Play";
		}
		try
		{
			bool flag = !string.IsNullOrEmpty(customTriggerKeyOverride);
			CharacterAudio characterAudio = active;
			if (characterAudio == null || __instance?.PhrasesBanks == null)
			{
				return true;
			}
			WardrobeChoice wardrobeChoice = characterAudio.SpeakerChoice(__instance);
			if (wardrobeChoice == null)
			{
				return true;
			}
			VoiceDisposition disp = characterAudio.ResolveVoiceDisposition(__instance, null, wardrobeChoice);
			if (disp.Mode == VoiceRouteMode.SilentGuard)
			{
				characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "BLOCKED_SILENT");
				__result = null;
				return false;
			}
			if (disp.Mode != VoiceRouteMode.CustomVoicePack)
			{
				return true;
			}
			if (characterAudio.IsSpeakerFriendly(__instance))
			{
				if (characterAudio.IsSpeakerDead(__instance) && (!IsDeathTrigger(trigger) || characterAudio.deadLinePlayed.Contains(__instance)))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_DEAD");
					__result = null;
					return false;
				}
				if (!flag && IsNonSpeechTrigger(trigger))
				{
					return true;
				}
				if (!flag && characterAudio.IsSpeakerLocal(__instance) && trigger == EPhraseTrigger.OnBeingHurt && WardrobeVoiceEvents.IsLocalApplyDamageActive)
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "DEFERRED_APPLY_DAMAGE");
					__result = null;
					return false;
				}
				if (!flag && string.IsNullOrEmpty(exactRelativeClipOverride) && characterAudio.TryInterceptFriendlySoloMutter(__instance, null, trigger, out var skipOutcome))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), skipOutcome);
					__result = null;
					return false;
				}
				if (!flag && !characterAudio.TryRemapFriendlyReaction(__instance, null, ref trigger, out var skipReason))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), skipReason);
					__result = null;
					return false;
				}
				if (!flag)
				{
					string customKey = null;
					characterAudio.TryRemapInjurySeverity(__instance, null, ref trigger, ref customKey);
					if (!string.IsNullOrEmpty(customKey))
					{
						customTriggerKeyOverride = customKey;
						flag = true;
					}
				}
				string text = (flag ? customTriggerKeyOverride : trigger.ToString());
				float unscaledTime = Time.unscaledTime;
				if (characterAudio.ShouldBlockDuplicateSevereHurt(__instance, text, unscaledTime))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, activeCallSource, trigger.ToString(), text, "SKIPPED_SEVERE_HURT_CD");
					__result = null;
					return false;
				}
				if (!flag && (trigger == EPhraseTrigger.OnBeingHurt || trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.HurtMedium))
				{
					if (characterAudio.lastSpeakerLightHurtTime.TryGetValue(__instance, out var value) && unscaledTime - value < 3.8f)
					{
						characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_HURT_CD");
						__result = null;
						return false;
					}
					characterAudio.lastSpeakerLightHurtTime[__instance] = unscaledTime;
				}
				if (!flag && characterAudio.ShouldThrottleAiRepeat(__instance, trigger))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_THROTTLE");
					__result = null;
					return false;
				}
				if (!flag && characterAudio.IsSpeakerActive(__instance, out var _))
				{
					if (!IsUrgentInterrupt(trigger))
					{
						bool num = (manualLocalDemandInProgress || ExplicitEscortScriptedSay || characterAudio.IsSayApprovedSpeaker(__instance, unscaledTime)) && characterAudio.GetSpeakerElapsed(__instance) >= 0.65f;
						bool flag2 = (trigger == EPhraseTrigger.OnEnemyDown || trigger == EPhraseTrigger.EnemyDown || trigger == EPhraseTrigger.ScavDown || trigger == EPhraseTrigger.FollowMe || trigger == EPhraseTrigger.Ready || trigger == EPhraseTrigger.HoldFire || trigger == EPhraseTrigger.Clear || trigger == EPhraseTrigger.OnGrenade || trigger == EPhraseTrigger.OnWeaponReload) && characterAudio.CanPreemptLowPrioritySpeech(__instance, 0.35f);
						if (!num && !flag2)
						{
							characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), "SKIPPED_BUSY");
							__result = null;
							return false;
						}
					}
					characterAudio.StopSpeakerSpeech(__instance);
				}
				if (!flag && !characterAudio.IsSpeakerLocal(__instance) && !characterAudio.TryGateFriendlySquadCallout(__instance, trigger, unscaledTime, out var skipOutcome2))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), skipOutcome2);
					__result = null;
					return false;
				}
			}
			else
			{
				if (!flag && IsNonSpeechTrigger(trigger))
				{
					return true;
				}
				float delay = 0f;
				if (!flag && !characterAudio.TryGateEnemyVoice(null, __instance, disp, trigger, canDelay: false, ref delay, out var skipOutcome3))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.Play", trigger.ToString(), trigger.ToString(), skipOutcome3);
					__result = null;
					return false;
				}
			}
			if (__instance.PhrasesBanks.TryGetValue(trigger, out var value2) && value2?.Clips != null && value2.Clips.Length != 0)
			{
				return true;
			}
			EPhraseTrigger? ePhraseTrigger = null;
			foreach (KeyValuePair<EPhraseTrigger, TagBank> phrasesBank in __instance.PhrasesBanks)
			{
				if (phrasesBank.Value?.Clips != null && phrasesBank.Value.Clips.Length != 0)
				{
					if (!ePhraseTrigger.HasValue)
					{
						ePhraseTrigger = phrasesBank.Key;
					}
					if (phrasesBank.Value.ChainEvent == null || phrasesBank.Value.ChainEvent.Probability <= 0)
					{
						ePhraseTrigger = phrasesBank.Key;
						break;
					}
				}
			}
			if (ePhraseTrigger.HasValue)
			{
				activeTriggerOverride = trigger;
				trigger = ePhraseTrigger.Value;
			}
		}
		catch (Exception e)
		{
			active?.Failure("BeginSpeakerPlay", e);
		}
		return true;
	}

	private static bool BeginSpeakerPlayDirect(BaseSpeaker __instance, ref EPhraseTrigger trigger, ref int index, out SpeakerPlayState __state)
	{
		__state = new SpeakerPlayState
		{
			TriggerOverride = activeTriggerOverride,
			CustomKeyOverride = customTriggerKeyOverride,
			ExactClipOverride = exactRelativeClipOverride,
			ExactLabelOverride = exactTriggerLabelOverride,
			CallSource = activeCallSource
		};
		activeTriggerOverride = null;
		if (string.IsNullOrEmpty(activeCallSource))
		{
			activeCallSource = "EFT.PlayDirect";
		}
		try
		{
			bool flag = !string.IsNullOrEmpty(customTriggerKeyOverride);
			CharacterAudio characterAudio = active;
			if (characterAudio == null || __instance?.PhrasesBanks == null)
			{
				return true;
			}
			WardrobeChoice wardrobeChoice = characterAudio.SpeakerChoice(__instance);
			if (wardrobeChoice == null)
			{
				return true;
			}
			VoiceDisposition disp = characterAudio.ResolveVoiceDisposition(__instance, null, wardrobeChoice);
			if (!string.IsNullOrEmpty(exactRelativeClipOverride) && disp.Mode == VoiceRouteMode.SilentGuard)
			{
				disp = new VoiceDisposition
				{
					Mode = VoiceRouteMode.CustomVoicePack,
					VoiceKey = wardrobeChoice.Character.id,
					IsEnemyPack = true
				};
			}
			if (disp.Mode == VoiceRouteMode.SilentGuard)
			{
				return false;
			}
			if (disp.Mode != VoiceRouteMode.CustomVoicePack)
			{
				return true;
			}
			if (characterAudio.IsSpeakerFriendly(__instance))
			{
				if (characterAudio.IsSpeakerDead(__instance) && (!IsDeathTrigger(trigger) || characterAudio.deadLinePlayed.Contains(__instance)))
				{
					return false;
				}
				if (!flag && IsNonSpeechTrigger(trigger))
				{
					return true;
				}
				if (!flag && string.IsNullOrEmpty(exactRelativeClipOverride) && characterAudio.TryInterceptFriendlySoloMutter(__instance, null, trigger, out var skipOutcome))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, activeCallSource, trigger.ToString(), trigger.ToString(), skipOutcome);
					return false;
				}
				if (!flag && !characterAudio.TryRemapFriendlyReaction(__instance, null, ref trigger, out var skipReason))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, activeCallSource, trigger.ToString(), trigger.ToString(), skipReason);
					return false;
				}
				if (!flag)
				{
					string customKey = null;
					characterAudio.TryRemapInjurySeverity(__instance, null, ref trigger, ref customKey);
					if (!string.IsNullOrEmpty(customKey))
					{
						customTriggerKeyOverride = customKey;
						flag = true;
					}
				}
				string text = (flag ? customTriggerKeyOverride : trigger.ToString());
				if (string.IsNullOrEmpty(exactRelativeClipOverride) && characterAudio.ShouldBlockDuplicateSevereHurt(__instance, text, Time.unscaledTime))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, activeCallSource, trigger.ToString(), text, "SKIPPED_SEVERE_HURT_CD");
					return false;
				}
			}
			else
			{
				if (!flag && IsNonSpeechTrigger(trigger))
				{
					return true;
				}
				float delay = 0f;
				if (!flag && string.IsNullOrEmpty(exactRelativeClipOverride) && !characterAudio.TryGateEnemyVoice(null, __instance, disp, trigger, canDelay: false, ref delay, out var skipOutcome2))
				{
					characterAudio.LogTelemetry(__instance, null, wardrobeChoice, disp, "EFT.PlayDirect", trigger.ToString(), trigger.ToString(), skipOutcome2);
					return false;
				}
			}
			if (__instance.PhrasesBanks.TryGetValue(trigger, out var value) && value?.Clips != null && value.Clips.Length > index && index >= 0)
			{
				return true;
			}
			foreach (KeyValuePair<EPhraseTrigger, TagBank> phrasesBank in __instance.PhrasesBanks)
			{
				if (phrasesBank.Value?.Clips != null && phrasesBank.Value.Clips.Length != 0)
				{
					if (!flag)
					{
						activeTriggerOverride = trigger;
					}
					trigger = phrasesBank.Key;
					index = 0;
					break;
				}
			}
		}
		catch (Exception e)
		{
			active?.Failure("BeginSpeakerPlayDirect", e);
		}
		return true;
	}

	private static void EndSpeakerPlay(SpeakerPlayState __state)
	{
		activeTriggerOverride = __state.TriggerOverride;
		customTriggerKeyOverride = __state.CustomKeyOverride;
		exactRelativeClipOverride = __state.ExactClipOverride;
		exactTriggerLabelOverride = __state.ExactLabelOverride;
		activeCallSource = __state.CallSource;
	}

	private void PopulateGfl2AvailablePhrases(HashSet<EPhraseTrigger> available)
	{
		if (available == null)
		{
			return;
		}
		WardrobeChoice wardrobeChoice = LocalVoiceChoice();
		if (wardrobeChoice?.Character == null)
		{
			return;
		}
		VoiceDisposition voiceDisposition = ResolveVoiceDisposition(null, CurrentWorld()?.MainPlayer, wardrobeChoice);
		if (voiceDisposition.Mode != VoiceRouteMode.CustomVoicePack)
		{
			return;
		}
		bool num = sourcePhrases.ContainsKey(voiceDisposition.VoiceKey + "/JP");
		bool flag = !voiceDisposition.IsEnemyPack && female != null;
		if (num || flag)
		{
			for (int i = 0; i < AllSpeechTriggers.Length; i++)
			{
				available.Add(AllSpeechTriggers[i]);
			}
		}
	}

	private static void BeforeGesturesMenuInit(HashSet<EPhraseTrigger> availablePhrases)
	{
		try
		{
			active?.PopulateGfl2AvailablePhrases(availablePhrases);
		}
		catch
		{
		}
	}

	private static void BeforeGesturesMenuShow(GesturesMenu __instance)
	{
		try
		{
			if (active != null && !((UnityEngine.Object)(object)__instance == null) && GesturesMenuAvailableField?.GetValue(__instance) is HashSet<EPhraseTrigger> available)
			{
				active.PopulateGfl2AvailablePhrases(available);
			}
		}
		catch
		{
		}
	}

	private static void AfterGesturesQuickPanelShow(GesturesQuickPanel __instance)
	{
		try
		{
			if (active != null && !((UnityEngine.Object)(object)__instance == null) && GesturesQuickAvailableField?.GetValue(__instance) is HashSet<EPhraseTrigger> available)
			{
				active.PopulateGfl2AvailablePhrases(available);
			}
		}
		catch
		{
		}
	}

	private static bool BeforePlayerSay(Player __instance, ref EPhraseTrigger phrase, ref bool demand, ref float delay)
	{
		manualLocalDemandInProgress = false;
		try
		{
			if (__instance == null)
			{
				return true;
			}
			CharacterAudio characterAudio = active;
			if (characterAudio == null)
			{
				return true;
			}
			if ((__instance.IsYourPlayer & demand) && phrase != EPhraseTrigger.OnBeingHurt && !IsDeathTrigger(phrase) && !IsNonSpeechTrigger(phrase))
			{
				characterAudio.RecordLocalPlayerTaunt(__instance);
				EchelonRaidManager.NotifyCommanderTacticalPhrase(__instance, phrase);
			}
			BaseSpeaker speaker = __instance.Speaker;
			WardrobeChoice wardrobeChoice = characterAudio.SpeakerChoice(speaker) ?? characterAudio.owner?.AudioChoice(__instance);
			if (wardrobeChoice == null)
			{
				return true;
			}
			VoiceDisposition disp = characterAudio.ResolveVoiceDisposition(speaker, __instance, wardrobeChoice);
			bool isYourPlayer = __instance.IsYourPlayer;
			bool flag = isYourPlayer || (speaker != null && characterAudio.IsSpeakerFriendly(speaker)) || (characterAudio.owner != null && characterAudio.owner.IsFriendlyActor(__instance.ProfileId, __instance.PlayerBody?.Equipment?.Id.ToString(), __instance));
			if (!flag)
			{
				return true;
			}
			if (disp.Mode == VoiceRouteMode.SilentGuard)
			{
				characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "BLOCKED_SILENT");
				return false;
			}
			if (disp.Mode != VoiceRouteMode.CustomVoicePack)
			{
				return true;
			}
			IHealthController healthController = __instance.HealthController;
			if (healthController != null && !healthController.IsAlive && (!IsDeathTrigger(phrase) || (speaker != null && characterAudio.deadLinePlayed.Contains(speaker))))
			{
				characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_DEAD");
				return false;
			}
			if (IsNonSpeechTrigger(phrase))
			{
				return true;
			}
			float unscaledTime = Time.unscaledTime;
			bool flag2 = (isYourPlayer & demand) && phrase != EPhraseTrigger.OnBeingHurt && !IsDeathTrigger(phrase);
			if (!flag2 && characterAudio.TryInterceptFriendlySoloMutter(speaker, __instance, phrase, out var skipOutcome))
			{
				characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), skipOutcome);
				return false;
			}
			if (!characterAudio.TryRemapFriendlyReaction(speaker, __instance, ref phrase, out var skipReason))
			{
				characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), skipReason);
				return false;
			}
			if (!isYourPlayer && speaker != null)
			{
				string customKey = null;
				if (phrase == EPhraseTrigger.OnBeingHurt || phrase == EPhraseTrigger.HurtLight || phrase == EPhraseTrigger.HurtMedium || phrase == EPhraseTrigger.Bleeding)
				{
					characterAudio.TryRemapInjurySeverity(speaker, __instance, ref phrase, ref customKey);
					if (string.IsNullOrEmpty(customKey) && (phrase == EPhraseTrigger.OnBeingHurt || phrase == EPhraseTrigger.HurtLight || phrase == EPhraseTrigger.HurtMedium))
					{
						if (characterAudio.lastSpeakerLightHurtTime.TryGetValue(speaker, out var value) && unscaledTime - value < 4.2f)
						{
							characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_HURT_CD");
							return false;
						}
						characterAudio.lastSpeakerLightHurtTime[speaker] = unscaledTime;
					}
				}
				string text = ((!string.IsNullOrEmpty(customKey)) ? customKey : phrase.ToString());
				if (characterAudio.ShouldBlockDuplicateSevereHurt(speaker, text, unscaledTime))
				{
					characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), text, "SKIPPED_SEVERE_HURT_CD");
					return false;
				}
				if (!ExplicitEscortScriptedSay && characterAudio.ShouldThrottleAiRepeat(speaker, phrase))
				{
					characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_THROTTLE");
					return false;
				}
			}
			if (isYourPlayer && (phrase == EPhraseTrigger.OnEnemyDown || phrase == EPhraseTrigger.EnemyDown || phrase == EPhraseTrigger.ScavDown || phrase == EPhraseTrigger.KnifeKill))
			{
				GameWorld gameWorld = characterAudio.CurrentWorld();
				if (gameWorld != null && !(gameWorld is HideoutGameWorld) && RaidWorldReady.IsBattleRaid && (!demand || WardrobeVoiceEvents.WasEnemyKilledRecently()))
				{
					characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "DEFERRED_TO_KILL_EVENT");
					return false;
				}
			}
			if (speaker != null && !IsUrgentInterrupt(phrase) && characterAudio.IsSpeakerActive(speaker, out var _))
			{
				bool num = (flag2 || ExplicitEscortScriptedSay) && characterAudio.GetSpeakerElapsed(speaker) >= 0.65f;
				bool flag3 = (phrase == EPhraseTrigger.OnEnemyDown || phrase == EPhraseTrigger.EnemyDown || phrase == EPhraseTrigger.ScavDown || phrase == EPhraseTrigger.FollowMe || phrase == EPhraseTrigger.Ready || phrase == EPhraseTrigger.HoldFire || phrase == EPhraseTrigger.Clear || phrase == EPhraseTrigger.OnGrenade || phrase == EPhraseTrigger.OnWeaponReload) && characterAudio.CanPreemptLowPrioritySpeech(speaker, 0.35f);
				if (!num && !flag3)
				{
					characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "SKIPPED_BUSY");
					return false;
				}
			}
			if (!isYourPlayer && speaker != null && !ExplicitEscortScriptedSay && !characterAudio.TryGateFriendlySquadCallout(speaker, phrase, unscaledTime, out var skipOutcome2))
			{
				characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), skipOutcome2);
				return false;
			}
			if (isYourPlayer)
			{
				if ((phrase == EPhraseTrigger.OnBeingHurt) & demand)
				{
					if (WardrobeVoiceEvents.IsLocalApplyDamageActive)
					{
						characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", phrase.ToString(), phrase.ToString(), "DEFERRED_APPLY_DAMAGE");
						return false;
					}
					string customKey2 = null;
					EPhraseTrigger ePhraseTrigger = phrase;
					characterAudio.TryRemapInjurySeverity(speaker, __instance, ref phrase, ref customKey2);
					string text2 = ((!string.IsNullOrEmpty(customKey2)) ? customKey2 : phrase.ToString());
					if (characterAudio.ShouldBlockDuplicateSevereHurt(speaker, text2, unscaledTime))
					{
						characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", ePhraseTrigger.ToString(), text2, "SKIPPED_SEVERE_HURT_CD");
						return false;
					}
					if (phrase != EPhraseTrigger.HurtNearDeath && phrase != EPhraseTrigger.HurtHeavy && (unscaledTime - characterAudio.lastLocalHurtTime < 3.8f || (speaker != null && characterAudio.lastSpeakerLightHurtTime.TryGetValue(speaker, out var value2) && unscaledTime - value2 < 3.8f)))
					{
						characterAudio.LogTelemetry(speaker, __instance, wardrobeChoice, disp, "EFT.Say", ePhraseTrigger.ToString(), phrase.ToString(), "SKIPPED_HURT_CD");
						return false;
					}
					characterAudio.lastLocalHurtTime = unscaledTime;
					if (speaker != null)
					{
						characterAudio.lastSpeakerLightHurtTime[speaker] = unscaledTime;
					}
					characterAudio.localSpeechEndTime = Mathf.Max(characterAudio.localSpeechEndTime, unscaledTime + 1.2f);
					return true;
				}
				if (!demand)
				{
					GameWorld gameWorld2 = characterAudio.CurrentWorld();
					if (gameWorld2 == null || gameWorld2 is HideoutGameWorld || !RaidWorldReady.IsBattleRaid)
					{
						return true;
					}
					if (phrase == EPhraseTrigger.OnEnemyShot)
					{
						if (WardrobeVoiceEvents.WasLocalFriendlyHitRecently())
						{
							return false;
						}
						if (unscaledTime - characterAudio.lastLocalEnemyShotAttemptAt < 0.15f)
						{
							return false;
						}
						characterAudio.lastLocalEnemyShotAttemptAt = unscaledTime;
					}
					bool flag4 = false;
					float cooldownSec = 14f;
					float probability = 0.7f;
					bool urgent = false;
					switch (phrase)
					{
					case EPhraseTrigger.OnEnemyGrenade:
						flag4 = true;
						cooldownSec = 8f;
						probability = 0.95f;
						urgent = true;
						break;
					case EPhraseTrigger.OnGrenade:
						flag4 = true;
						cooldownSec = 8f;
						probability = 0.92f;
						break;
					case EPhraseTrigger.FriendlyFire:
						flag4 = true;
						cooldownSec = 10f;
						probability = 0.9f;
						urgent = true;
						break;
					case EPhraseTrigger.HurtNearDeath:
						flag4 = true;
						cooldownSec = 14f;
						probability = 0.95f;
						urgent = true;
						break;
					case EPhraseTrigger.HurtHeavy:
						flag4 = true;
						cooldownSec = 18f;
						probability = 0.85f;
						break;
					case EPhraseTrigger.HurtMedium:
						flag4 = true;
						cooldownSec = 20f;
						probability = 0.55f;
						break;
					case EPhraseTrigger.OnBeingHurt:
					case EPhraseTrigger.OnBeingHurtDissapoinment:
					case EPhraseTrigger.HurtLight:
						flag4 = true;
						cooldownSec = 18f;
						probability = 0.42f;
						break;
					case EPhraseTrigger.OnWeaponJammed:
					case EPhraseTrigger.OnWeaponMisfired:
						flag4 = true;
						cooldownSec = 10f;
						probability = 0.95f;
						urgent = true;
						break;
					case EPhraseTrigger.OnOutOfAmmo:
						flag4 = true;
						cooldownSec = 14f;
						probability = 0.85f;
						break;
					case EPhraseTrigger.ExitLocated:
						flag4 = true;
						cooldownSec = 45f;
						probability = 0.95f;
						break;
					case EPhraseTrigger.OnEnemyShot:
						flag4 = true;
						cooldownSec = 48f;
						probability = 0.16f;
						break;
					}
					if (!flag4)
					{
						return true;
					}
					if (!characterAudio.TryGateLocalAutoVoice(__instance, phrase.ToString(), cooldownSec, probability, urgent))
					{
						return false;
					}
					demand = true;
				}
				else
				{
					manualLocalDemandInProgress = true;
					characterAudio.lastLocalVoiceActivityTime = unscaledTime;
				}
				characterAudio.localSpeechEndTime = Mathf.Max(characterAudio.localSpeechEndTime, unscaledTime + delay + 2.4f);
				return true;
			}
			if (speaker != null && flag)
			{
				if (!IsUrgentInterrupt(phrase))
				{
					Player player = characterAudio.CurrentWorld()?.MainPlayer;
					if (player != null && (player.Position - __instance.Position).sqrMagnitude <= 900f)
					{
						float a = Mathf.Max(0f, characterAudio.localSpeechEndTime - unscaledTime);
						if (player.Speaker != null && characterAudio.IsSpeakerActive(player.Speaker, out var remaining2))
						{
							a = Mathf.Max(a, remaining2);
						}
						float b = Mathf.Max(0f, characterAudio.nearbyNpcSpeechEndTime - unscaledTime);
						float num2 = Mathf.Max(a, b);
						if (num2 > 0.1f && num2 <= 4.8f)
						{
							delay = Mathf.Max(delay, num2 + 0.22f);
							characterAudio.nearbyNpcSpeechEndTime = unscaledTime + delay + 2.2f;
						}
						else if (num2 <= 0.1f)
						{
							characterAudio.nearbyNpcSpeechEndTime = Mathf.Max(characterAudio.nearbyNpcSpeechEndTime, unscaledTime + delay + 2f);
						}
					}
				}
				characterAudio.explicitlyApprovedSpeakerUntil[speaker] = unscaledTime + delay + (ExplicitEscortScriptedSay ? 1.8f : 0.65f);
			}
		}
		catch (Exception e)
		{
			active?.Failure("BeforePlayerSay", e);
		}
		return true;
	}

	private static IEnumerable<CodeInstruction> VoiceSample(IEnumerable<CodeInstruction> source, MethodBase __originalMethod)
	{
		List<CodeInstruction> list = new List<CodeInstruction>();
		int num = 0;
		MethodInfo method = AccessTools.Method(typeof(TagBank), "Match", new Type[1] { typeof(int) });
		foreach (CodeInstruction item in source)
		{
			list.Add(item);
			if (item.Calls(method) || (__originalMethod.Name == "PlayDirect" && item.opcode == OpCodes.Ldelem_Ref))
			{
				list.Add(new CodeInstruction(OpCodes.Ldarg_0));
				list.Add(new CodeInstruction((__originalMethod.Name == "PlayExternal") ? OpCodes.Ldarg_2 : OpCodes.Ldarg_1));
				list.Add(new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CharacterAudio), "MapVoice")));
				num++;
			}
		}
		if (num != 1)
		{
			throw new InvalidOperationException("Unknown EFT voice selection path: " + __originalMethod.Name);
		}
		return list;
	}

	private static TaggedClip FindAnyTemplateClip(BaseSpeaker speaker)
	{
		if (speaker?.PhrasesBanks == null)
		{
			return null;
		}
		foreach (TagBank value in speaker.PhrasesBanks.Values)
		{
			if (value?.Clips == null)
			{
				continue;
			}
			for (int i = 0; i < value.Clips.Length; i++)
			{
				if (value.Clips[i]?.Clip != null)
				{
					return value.Clips[i];
				}
			}
		}
		return null;
	}

	private void PlayPersistentLocalDeathClip(AudioClip clip)
	{
		if (clip == null)
		{
			return;
		}
		try
		{
			StopLocalDirectVoice();
			if (localDeathAudioGo == null)
			{
				localDeathAudioGo = new GameObject("GFL2_LocalDeathVoice");
				UnityEngine.Object.DontDestroyOnLoad(localDeathAudioGo);
				localDeathAudioSource = localDeathAudioGo.AddComponent<AudioSource>();
				localDeathAudioSource.playOnAwake = false;
				localDeathAudioSource.loop = false;
				localDeathAudioSource.spatialBlend = 0f;
				localDeathAudioSource.spatialize = false;
				localDeathAudioSource.bypassEffects = true;
				localDeathAudioSource.bypassListenerEffects = true;
				localDeathAudioSource.bypassReverbZones = true;
				localDeathAudioSource.outputAudioMixerGroup = null;
			}
			float num = GetOverallVolumeScale() * 0.85f;
			if (!(num <= 0.001f))
			{
				localDeathAudioSource.Stop();
				localDeathAudioSource.clip = clip;
				localDeathAudioSource.volume = num;
				localDeathAudioSource.Play();
			}
		}
		catch (Exception e)
		{
			Failure("local death voice", e);
		}
	}

	private AudioClip GetSilentDeathPlaceholder()
	{
		if (silentDeathPlaceholder == null || silentDeathPlaceholder.samples <= 0)
		{
			silentDeathPlaceholder = AudioClip.Create("GF2_SilentDeathProxy", 2400, 1, 48000, stream: false);
			silentDeathPlaceholder.hideFlags = HideFlags.DontUnloadUnusedAsset;
		}
		return silentDeathPlaceholder;
	}

	private void ResolveSpeakerIdentity(BaseSpeaker speaker, out Player speakerPlayer, out WildSpawnType? actorRole, out bool isLocal, out bool isEscort, out bool isFriendly)
	{
		speakerPlayer = null;
		actorRole = null;
		isLocal = IsSpeakerLocal(speaker);
		isEscort = false;
		isFriendly = isLocal;
		if (speaker != null && speakers.TryGetValue(speaker, out var value))
		{
			speakerPlayer = value.Player;
			isLocal = isLocal || value.Own || (speakerPlayer != null && speakerPlayer.IsYourPlayer);
			isEscort = !isLocal && owner != null && owner.IsEscortActor(value.Profile, value.Equipment);
			isFriendly = (isLocal | isEscort) || (owner != null && owner.IsFriendlyActor(value.Profile, value.Equipment, speakerPlayer));
			actorRole = speakerPlayer?.Profile?.Info?.Settings?.Role ?? owner?.KnownActorRole(value.Profile, value.Equipment);
		}
	}

	internal static TaggedClip MapVoice(TaggedClip original, BaseSpeaker speaker, EPhraseTrigger trigger)
	{
		CharacterAudio characterAudio = active;
		if (characterAudio == null)
		{
			return original;
		}
		EPhraseTrigger ePhraseTrigger = activeTriggerOverride ?? trigger;
		if (ePhraseTrigger == EPhraseTrigger.None || ePhraseTrigger == EPhraseTrigger.PhraseNone)
		{
			return original;
		}
		string text = (string.IsNullOrEmpty(activeCallSource) ? "EFT.Play" : activeCallSource);
		try
		{
			WardrobeChoice wardrobeChoice = characterAudio.SpeakerChoice(speaker);
			characterAudio.ResolveSpeakerIdentity(speaker, out var speakerPlayer, out var actorRole, out var isLocal, out var isEscort, out var isFriendly);
			if ((IsDeathTrigger(ePhraseTrigger) || (speakerPlayer?.HealthController != null && !speakerPlayer.HealthController.IsAlive)) && speakerPlayer != null)
			{
				characterAudio.RecordActorDeath(speakerPlayer, wardrobeChoice, isLocal || isEscort || isFriendly);
			}
			if (wardrobeChoice == null)
			{
				characterAudio.LogTelemetry(speaker, speakerPlayer, null, new VoiceDisposition
				{
					Mode = VoiceRouteMode.NativePassThrough
				}, text, ePhraseTrigger.ToString(), ePhraseTrigger.ToString(), "PLAYED_VANILLA", original?.Clip?.name ?? "", (original?.Clip != null) ? original.Clip.length : 0f, "No:VanillaNoSubtitle");
				return original;
			}
			VoiceDisposition disp = characterAudio.ResolveVoiceDisposition(speaker, speakerPlayer, wardrobeChoice);
			if (!string.IsNullOrEmpty(exactRelativeClipOverride) && disp.Mode == VoiceRouteMode.SilentGuard)
			{
				disp = new VoiceDisposition
				{
					Mode = VoiceRouteMode.CustomVoicePack,
					VoiceKey = wardrobeChoice.Character.id,
					IsEnemyPack = true
				};
			}
			if (disp.Mode == VoiceRouteMode.NativePassThrough)
			{
				string subtitleStatus = "";
				if (!isFriendly && ePhraseTrigger != EPhraseTrigger.OnBreath && original?.Clip != null)
				{
					subtitleStatus = VoiceSubtitleOverlay.NotifyNativeBossVoicePlayed(speaker, wardrobeChoice, ePhraseTrigger, original.Clip.length, speakerPlayer, actorRole, original.Falloff);
				}
				characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, ePhraseTrigger.ToString(), ePhraseTrigger.ToString(), "PLAYED_NATIVE", original?.Clip?.name ?? "", (original?.Clip != null) ? original.Clip.length : 0f, subtitleStatus);
				return original;
			}
			TaggedClip taggedClip = original;
			if (taggedClip == null || taggedClip.Clip == null)
			{
				taggedClip = FindAnyTemplateClip(speaker);
				if (taggedClip == null)
				{
					return original;
				}
			}
			if (disp.Mode == VoiceRouteMode.SilentGuard)
			{
				characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, ePhraseTrigger.ToString(), ePhraseTrigger.ToString(), "BLOCKED_SILENT");
				return new TaggedClip
				{
					Clip = characterAudio.GetSilentDeathPlaceholder(),
					Length = 0.25f,
					NetId = taggedClip.NetId,
					Mask = taggedClip.Mask,
					Volume = 0f,
					Falloff = 5,
					Exclude = taggedClip.Exclude
				};
			}
			if (disp.Mode == VoiceRouteMode.NativeHelmetB3 || disp.Mode == VoiceRouteMode.NativeHelmetB5)
			{
				if (original == null || original.Clip == null || ePhraseTrigger == EPhraseTrigger.OnBreath)
				{
					return original;
				}
				AudioClip orCreateHelmetClip = characterAudio.GetOrCreateHelmetClip(original.Clip, disp.Mode == VoiceRouteMode.NativeHelmetB5);
				if (orCreateHelmetClip == null)
				{
					return original;
				}
				characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, ePhraseTrigger.ToString(), ePhraseTrigger.ToString(), (disp.Mode == VoiceRouteMode.NativeHelmetB5) ? "PLAYED_HELMET_B5" : "PLAYED_HELMET_B3", original.Clip.name, orCreateHelmetClip.length);
				return new TaggedClip
				{
					Clip = orCreateHelmetClip,
					Length = ((original.Length > 0.05f) ? original.Length : orCreateHelmetClip.length),
					NetId = original.NetId,
					Mask = original.Mask,
					Volume = original.Volume,
					Falloff = original.Falloff,
					Exclude = original.Exclude
				};
			}
			bool flag = !string.IsNullOrEmpty(customTriggerKeyOverride);
			if (!flag && ePhraseTrigger == EPhraseTrigger.OnBreath)
			{
				float unscaledTime = Time.unscaledTime;
				bool flag2 = !isFriendly && ((actorRole.HasValue && (actorRole.Value.IsBoss() || actorRole.Value == WildSpawnType.bossTagilla || actorRole.Value == WildSpawnType.bossTagillaAgro || actorRole.Value == WildSpawnType.infectedTagilla)) || disp.VoiceKey == "gfl2.enemy.voymastina" || disp.VoiceKey == "gfl2.enemy.hammer_thorn");
				if (!isFriendly && speaker != null)
				{
					float num = (flag2 ? 5.5f : 14f);
					if (characterAudio.lastEnemyBreathTime.TryGetValue(speaker, out var value) && unscaledTime - value < num)
					{
						return original;
					}
					characterAudio.lastEnemyBreathTime[speaker] = unscaledTime;
				}
				else if (!isLocal && isFriendly && speaker != null)
				{
					if (characterAudio.lastEscortBreathTime.TryGetValue(speaker, out var value2) && unscaledTime - value2 < 26f)
					{
						return new TaggedClip
						{
							Clip = characterAudio.GetSilentDeathPlaceholder(),
							Length = 0.25f,
							NetId = taggedClip.NetId,
							Mask = taggedClip.Mask,
							Volume = 0f,
							Falloff = 4,
							Exclude = taggedClip.Exclude
						};
					}
					bool flag3 = false;
					try
					{
						IHealthController healthController = speakerPlayer?.HealthController;
						if (healthController != null && healthController.IsAlive && healthController.GetBodyPartHealth(EBodyPart.Common).Normalized < 0.72f)
						{
							flag3 = true;
						}
					}
					catch
					{
					}
					if (!flag3)
					{
						return new TaggedClip
						{
							Clip = characterAudio.GetSilentDeathPlaceholder(),
							Length = 0.25f,
							NetId = taggedClip.NetId,
							Mask = taggedClip.Mask,
							Volume = 0f,
							Falloff = 4,
							Exclude = taggedClip.Exclude
						};
					}
					characterAudio.lastEscortBreathTime[speaker] = unscaledTime;
				}
				string selectedRel;
				AudioClip audioClip = characterAudio.TrySelectCustomBreathClip(disp.VoiceKey, out selectedRel);
				if (audioClip == null && !disp.IsEnemyPack && disp.VoiceKey != "gfl2.commandermale.cn29186")
				{
					FemaleVoiceBank.Entry entry = characterAudio.female?.Resolve("OnBreath", taggedClip);
					if (entry != null)
					{
						string key = "pcm:breath4s:" + entry.offset;
						audioClip = characterAudio.CachedClip(key) ?? characterAudio.Store(key, characterAudio.female.Read(entry, 4));
						selectedRel = "female_bank:OnBreath";
					}
				}
				if (audioClip == null)
				{
					return original;
				}
				if (speaker != null)
				{
					characterAudio.speakerActiveTrigger[speaker] = EPhraseTrigger.OnBreath;
				}
				characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, "OnBreath", "OnBreath", "PLAYED_BREATH", selectedRel ?? "", audioClip.length, "No:Breath");
				float volume;
				int falloff;
				if (!isFriendly)
				{
					volume = Mathf.Clamp((taggedClip.Volume > 0.05f) ? taggedClip.Volume : (flag2 ? 0.9f : 0.78f), flag2 ? 0.8f : 0.68f, 0.96f);
					falloff = Mathf.Max((taggedClip.Falloff > 5) ? taggedClip.Falloff : 42, flag2 ? 52 : 36);
				}
				else if (!isLocal)
				{
					volume = Mathf.Min((taggedClip.Volume > 0.05f) ? taggedClip.Volume : 0.24f, 0.26f);
					falloff = Mathf.Min((taggedClip.Falloff > 5) ? taggedClip.Falloff : 11, 12);
				}
				else
				{
					volume = Mathf.Min((taggedClip.Volume > 0.05f) ? taggedClip.Volume : 0.5f, 0.54f);
					falloff = Mathf.Min((taggedClip.Falloff > 5) ? taggedClip.Falloff : 20, 22);
				}
				return new TaggedClip
				{
					Clip = audioClip,
					Length = Mathf.Clamp(audioClip.length, 0.3f, 4.2f),
					NetId = taggedClip.NetId,
					Mask = taggedClip.Mask,
					Volume = volume,
					Falloff = falloff,
					Exclude = taggedClip.Exclude
				};
			}
			string text2 = (flag ? customTriggerKeyOverride : ePhraseTrigger.ToString());
			string text3 = (string.IsNullOrEmpty(exactRelativeClipOverride) ? ((flag && text.StartsWith("Mod.", StringComparison.Ordinal)) ? customTriggerKeyOverride : ePhraseTrigger.ToString()) : ((!string.IsNullOrEmpty(exactTriggerLabelOverride)) ? exactTriggerLabelOverride : "InteractionLine"));
			string text4 = ((!string.IsNullOrEmpty(exactRelativeClipOverride)) ? text3 : text2);
			string excludedTakeSuffix = null;
			if (disp.IsEnemyPack)
			{
				text2 = characterAudio.ResolvePartnerBoundEnemyTrigger(disp.VoiceKey, text2, speakerPlayer, isLocal || isEscort || isFriendly, out excludedTakeSuffix);
			}
			bool flag4 = disallowActiveGlobalClip;
			int num2 = commanderAddressFilterMode;
			disallowActiveGlobalClip = !isLocal && string.IsNullOrEmpty(exactRelativeClipOverride);
			int num3 = 0;
			if (!disp.IsEnemyPack && DollAffinityStore.IsPlayableDollId(disp.VoiceKey))
			{
				if (!isFriendly)
				{
					num3 = 2;
				}
				else if (isLocal || !characterAudio.CommanderIsPresent())
				{
					num3 = 1;
				}
			}
			commanderAddressFilterMode = num3;
			var previousFilter = squadVoiceFilter;
			squadVoiceFilter = !disp.IsEnemyPack && string.IsNullOrEmpty(exactRelativeClipOverride) &&
				SquadVoiceFilter.Applies(isLocal, manualLocalDemandInProgress, ExplicitEscortScriptedSay, flag, text, text2)
				? new SquadVoiceFilter(characterAudio.owner) : default;
			AudioClip audioClip2;
			string selectedRelative;
			try
			{
				audioClip2 = characterAudio.SelectClip(disp.VoiceKey, disp.IsEnemyPack, text2, taggedClip, out selectedRelative, excludedTakeSuffix);
			}
			finally
			{
				disallowActiveGlobalClip = flag4;
				commanderAddressFilterMode = num2;
				squadVoiceFilter = previousFilter;
			}
			if (audioClip2 == null)
			{
				characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, text3, text4, "SKIPPED_NO_OR_ACTIVE_CLIP");
				return new TaggedClip
				{
					Clip = characterAudio.GetSilentDeathPlaceholder(),
					Length = 0.2f,
					NetId = taggedClip.NetId,
					Mask = taggedClip.Mask,
					Volume = 0f,
					Falloff = 5,
					Exclude = taggedClip.Exclude
				};
			}
			lastMapVoicePlayed = true;
			lastMapVoiceDuration = audioClip2.length;
			EPhraseTrigger ePhraseTrigger2 = ePhraseTrigger;
			if (flag && Enum.TryParse<EPhraseTrigger>(customTriggerKeyOverride, out var result))
			{
				ePhraseTrigger2 = result;
			}
			float max = (isFriendly ? 18.5f : 12.5f);
			float num4 = Mathf.Clamp(audioClip2.length + (isFriendly ? 0.14f : 0.08f), 0.45f, max);
			float unscaledTime2 = Time.unscaledTime;
			characterAudio.StampGlobalClipPlayed(selectedRelative ?? audioClip2.name, unscaledTime2, audioClip2.length);
			characterAudio.StampSevereHurtPlayed(speaker, text2, unscaledTime2);
			if (speaker != null)
			{
				characterAudio.speakerStartTimes[speaker] = unscaledTime2;
				characterAudio.speakerEndTimes[speaker] = unscaledTime2 + num4;
				characterAudio.speakerActiveTrigger[speaker] = ePhraseTrigger2;
				if (isFriendly && characterAudio.IsSpeakerDead(speaker) && IsDeathTrigger(ePhraseTrigger2))
				{
					characterAudio.deadLinePlayed.Add(speaker);
				}
			}
			if (!isLocal && speaker != null)
			{
				characterAudio.lastAiTrigger[speaker] = ePhraseTrigger2;
				characterAudio.lastAiTriggerTime[speaker] = unscaledTime2;
				if (isFriendly)
				{
					characterAudio.lastFriendlyChatterTime[speaker] = unscaledTime2;
					if (ePhraseTrigger2 == EPhraseTrigger.OnEnemyShot || ePhraseTrigger2 == EPhraseTrigger.UnderFire)
					{
						characterAudio.lastSpeakerEnemyShotTime[speaker] = unscaledTime2;
					}
					if (ePhraseTrigger2 == EPhraseTrigger.GetInCover || ePhraseTrigger2 == EPhraseTrigger.GetBack || ePhraseTrigger2 == EPhraseTrigger.CoverMe)
					{
						characterAudio.lastTacticalMoveBarkTime[speaker] = unscaledTime2;
					}
					if (IsEphemeralTacticalTrigger(ePhraseTrigger2))
					{
						characterAudio.lastRoutineBarkTime[speaker] = unscaledTime2;
					}
				}
			}
			if (isLocal)
			{
				characterAudio.localSpeechEndTime = unscaledTime2 + num4;
				characterAudio.lastLocalVoiceActivityTime = unscaledTime2;
			}
			else if (isFriendly && speakerPlayer != null)
			{
				Player player = characterAudio.CurrentWorld()?.MainPlayer;
				if (player != null && (player.Position - speakerPlayer.Position).sqrMagnitude <= 900f)
				{
					characterAudio.nearbyNpcSpeechEndTime = Mathf.Max(characterAudio.nearbyNpcSpeechEndTime, unscaledTime2 + num4);
				}
			}
			int num5 = ((taggedClip.Falloff > 5) ? taggedClip.Falloff : 65);
			if (!isLocal && isFriendly)
			{
				num5 = Mathf.Max(num5, 125);
				Player player2 = characterAudio.CurrentWorld()?.MainPlayer;
				if (player2 != null && speakerPlayer != null && !IsNonSpeechTrigger(ePhraseTrigger2))
				{
					float distMeters = Vector3.Distance(player2.Position, speakerPlayer.Position);
					characterAudio.PlaySquadRadioEarpieceAssist(speaker, audioClip2, distMeters);
				}
			}
			string subtitleStatus2 = "No:NoPath";
			if (!string.IsNullOrEmpty(selectedRelative))
			{
				subtitleStatus2 = VoiceSubtitleOverlay.NotifyVoicePlayed(speaker, wardrobeChoice, disp.VoiceKey, ePhraseTrigger2, selectedRelative, audioClip2.length, speakerPlayer, actorRole, isLocal, isEscort, isFriendly, num5);
			}
			string context = "";
			if (isLocal && speakerPlayer?.HealthController != null)
			{
				try
				{
					float f = speakerPlayer.HealthController.GetBodyPartHealth(EBodyPart.Common).Normalized * 100f;
					context = "hp=" + Mathf.RoundToInt(f) + "%";
				}
				catch
				{
				}
			}
			bool forceFlush = IsDeathTrigger(ePhraseTrigger2) || text2 == "ExitLocated";
			characterAudio.LogTelemetry(speaker, speakerPlayer, wardrobeChoice, disp, text, text3, text4, "PLAYED", selectedRelative ?? audioClip2.name, audioClip2.length, subtitleStatus2, context, forceFlush);
			if (isLocal && speakerPlayer != null)
			{
				SquadInteractiveDirector.Instance?.NotifyLocalClipPlayed(speakerPlayer, ePhraseTrigger2, text4, audioClip2.length, text);
			}
			else if (!isLocal && isFriendly && speakerPlayer != null)
			{
				SquadInteractiveDirector.Instance?.NotifyDollClipPlayed(speakerPlayer, ePhraseTrigger2, text4, audioClip2.length, text);
			}
			FacialExpressionEngine.NotifyVoicePlayed(speakerPlayer, wardrobeChoice, ePhraseTrigger2, text4, selectedRelative ?? audioClip2.name, audioClip2.length, isLocal, isFriendly);
			if (isLocal && (ePhraseTrigger2 == EPhraseTrigger.OnDeath || (IsDeathTrigger(ePhraseTrigger2) && characterAudio.IsSpeakerDead(speaker))))
			{
				characterAudio.PlayPersistentLocalDeathClip(audioClip2);
				return new TaggedClip
				{
					Clip = characterAudio.GetSilentDeathPlaceholder(),
					Length = num4,
					NetId = taggedClip.NetId,
					Mask = taggedClip.Mask,
					Volume = 0f,
					Falloff = num5,
					Exclude = taggedClip.Exclude
				};
			}
			if (isLocal && !IsNonSpeechTrigger(ePhraseTrigger2))
			{
				characterAudio.PlayLocalDirectVoiceClip(audioClip2);
				FacialExpressionEngine.TrackRaidSpeech(speakerPlayer, audioClip2, characterAudio.localSpeechAudioSource, local: true);
				return new TaggedClip
				{
					Clip = characterAudio.GetSilentDeathPlaceholder(),
					Length = num4,
					NetId = taggedClip.NetId,
					Mask = taggedClip.Mask,
					Volume = 0f,
					Falloff = num5,
					Exclude = taggedClip.Exclude
				};
			}
			if (!isLocal && isFriendly && ePhraseTrigger2 != EPhraseTrigger.OnDeath && ePhraseTrigger2 != EPhraseTrigger.OnBreath)
			{
				FacialExpressionEngine.TrackRaidSpeech(speakerPlayer, audioClip2, null, local: false);
			}
			float num6 = ((taggedClip.Volume > 0.05f) ? taggedClip.Volume : 1f);
			if (!isLocal && isFriendly && !IsNonSpeechTrigger(ePhraseTrigger2))
			{
				num6 = Mathf.Max(num6, 1f);
			}
			return new TaggedClip
			{
				Clip = audioClip2,
				Length = num4,
				NetId = taggedClip.NetId,
				Mask = taggedClip.Mask,
				Volume = num6,
				Falloff = num5,
				Exclude = taggedClip.Exclude
			};
		}
		catch (Exception e)
		{
			characterAudio.Failure("voice", e);
			return original;
		}
	}

	private static void EnsureMetaXrBindings(object spatializer)
	{
		if (metaXrLookupDone || spatializer == null)
		{
			return;
		}
		try
		{
			FieldInfo fieldInfo = AccessTools.Field(spatializer.GetType(), "_metaXRAudioSource");
			if (!(fieldInfo == null))
			{
				metaSpatialSourceField = fieldInfo;
				Type fieldType = fieldInfo.FieldType;
				metaGainBoostProp = AccessTools.Property(fieldType, "GainBoostDb");
				metaReverbSendProp = AccessTools.Property(fieldType, "ReverbSendDb");
				metaXrLookupDone = true;
			}
		}
		catch
		{
		}
	}

	private static void RestoreMetaXrIfModified(BetterSource bs, object metaSrc)
	{
		if (bs == null || metaSrc == null || !savedMetaXrBySource.TryGetValue(bs, out var value) || !value.ModifiedByUs)
		{
			return;
		}
		try
		{
			if (metaGainBoostProp != null)
			{
				metaGainBoostProp.SetValue(metaSrc, value.OrigGainBoostDb, null);
			}
			if (metaReverbSendProp != null)
			{
				metaReverbSendProp.SetValue(metaSrc, value.OrigReverbSendDb, null);
			}
			value.ModifiedByUs = false;
			bs.UpdateParameters();
		}
		catch
		{
		}
	}

	private static void OnSpeechSourceReleased(BetterSource bs)
	{
		if (bs == null)
		{
			return;
		}
		try
		{
			object obj = betterSourceSpatializerField?.GetValue(bs);
			if (obj != null && !(metaSpatialSourceField == null))
			{
				object value = metaSpatialSourceField.GetValue(obj);
				RestoreMetaXrIfModified(bs, value);
			}
		}
		catch
		{
		}
	}

	private static void AfterPlayerPlaySpeechFromTime(Player __instance, TaggedClip __0)
	{
		CharacterAudio characterAudio = active;
		if (characterAudio == null || __instance == null || __0 == null || __0.Clip == null)
		{
			return;
		}
		try
		{
			if (!(SpeechSource?.GetValue(__instance) is BetterSource betterSource) || betterSource == null || betterSource.source1 == null || !betterSource.source1.isPlaying || (object)betterSource.source1.clip != __0.Clip)
			{
				return;
			}
			object obj = betterSourceSpatializerField?.GetValue(betterSource);
			if (obj != null)
			{
				EnsureMetaXrBindings(obj);
			}
			object obj2 = ((obj != null && metaSpatialSourceField != null) ? metaSpatialSourceField.GetValue(obj) : null);
			RestoreMetaXrIfModified(betterSource, obj2);
			if (__instance.IsYourPlayer || __0.Volume <= 0.01f || (!EchelonRuntime.TryGetMember(__instance.ProfileId, out var _) && (!(characterAudio.owner != null) || !characterAudio.owner.IsFriendlyActor(__instance.ProfileId, __instance.PlayerBody?.Equipment?.Id.ToString(), __instance))) || (__instance.Speaker != null && characterAudio.speakerActiveTrigger.TryGetValue(__instance.Speaker, out var value) && IsNonSpeechTrigger(value)))
			{
				return;
			}
			Player player = characterAudio.CurrentWorld()?.MainPlayer;
			if (player == null || player.Transform == null || __instance.Transform == null)
			{
				return;
			}
			Transform transform = __instance.PlayerBones?.Head?.Original;
			Vector3 b = (betterSource.Position = ((transform != null) ? transform.position : __instance.Position));
			betterSource.DirectivityIntensity = 0f;
			if (obj2 == null || !(metaGainBoostProp != null) || !(metaReverbSendProp != null))
			{
				return;
			}
			float num = Vector3.Distance(player.Position, b);
			if (float.IsNaN(num) || float.IsInfinity(num))
			{
				return;
			}
			SavedMetaXrState orCreateValue = savedMetaXrBySource.GetOrCreateValue(betterSource);
			if (!orCreateValue.ModifiedByUs)
			{
				orCreateValue.OrigGainBoostDb = (float)metaGainBoostProp.GetValue(obj2, null);
				orCreateValue.OrigReverbSendDb = (float)metaReverbSendProp.GetValue(obj2, null);
			}
			if (!orCreateValue.ReleaseHooked)
			{
				betterSource.OnReleased += OnSpeechSourceReleased;
				orCreateValue.ReleaseHooked = true;
			}
			float t = Mathf.Clamp01((num - 6f) / 18f);
			float num2 = Mathf.Lerp(4.5f, 1.5f, t);
			float b2 = Mathf.Lerp(-12f, -6f, t);
			float num3 = Mathf.Min(orCreateValue.OrigReverbSendDb, b2);
			try
			{
				metaGainBoostProp.SetValue(obj2, orCreateValue.OrigGainBoostDb + num2, null);
				metaReverbSendProp.SetValue(obj2, num3, null);
				orCreateValue.ModifiedByUs = true;
				betterSource.UpdateParameters();
			}
			catch
			{
				orCreateValue.ModifiedByUs = true;
				RestoreMetaXrIfModified(betterSource, obj2);
			}
		}
		catch
		{
		}
	}

	internal string ResolvePreviewVoiceKey(WardrobeChoice choice, bool treatAsHostileEnemy, out string modeNote)
	{
		modeNote = "";
		if (choice?.Character == null)
		{
			modeNote = "当前槽位处于塔科夫原版状态（未穿戴少前2外观）";
			return null;
		}
		string text = choice.Character.id ?? "";
		string text2 = choice.Skin?.id ?? "";
		if (treatAsHostileEnemy)
		{
			switch (text)
			{
			case "gfl2.voymastina.cn29186":
				return "gfl2.enemy.voymastina";
			case "gfl2.alva.cn29186":
				return "gfl2.enemy.alva";
			case "gfl2.mosinnagant.cn29186":
				return "gfl2.enemy.mosinnagant";
			case "gfl2.ots14.cn29186":
				if (text2 == "skin1107402")
				{
					return "gfl2.enemy.enemy_groza";
				}
				break;
			}
		}
		VoiceDisposition voiceDisposition = ResolveVoiceDisposition(null, null, choice);
		switch (voiceDisposition.Mode)
		{
		case VoiceRouteMode.CustomVoicePack:
			return voiceDisposition.VoiceKey;
		case VoiceRouteMode.SilentGuard:
			modeNote = "该敌方单位按设定为潜行静默单位（战局内无语音）";
			return null;
		case VoiceRouteMode.NativeHelmetB3:
		case VoiceRouteMode.NativeHelmetB5:
			modeNote = "该单位使用塔科夫原版男声 + 实时面罩头盔物理滤波（无独立少前2语音包）";
			return null;
		default:
			modeNote = "该单位保留塔科夫原版俄语/英语语音透传（无独立少前2语音包）";
			return null;
		}
	}

	internal static AudioSource CurrentVoiceSource(Player p, AudioClip expected)
	{
		if (p == null || expected == null)
		{
			return null;
		}
		try
		{
			if (SpeechSource?.GetValue(p) is BetterSource betterSource && betterSource.source1 != null && betterSource.source1.clip == expected)
			{
				return betterSource.source1;
			}
		}
		catch (Exception)
		{
		}
		return null;
	}
}
