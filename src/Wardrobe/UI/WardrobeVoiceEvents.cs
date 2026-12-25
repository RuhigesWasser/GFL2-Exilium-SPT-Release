using System;
using System.Collections.Generic;
using System.Reflection;
using Audio.Data;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.InventoryLogic;
using EFT.Vehicle;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.Destroyer;

internal sealed class WardrobeVoiceEvents : IDisposable
{
	private struct LiveGrenadeRecord
	{
		public Grenade Instance;

		public string ThrowerProfileId;

		public bool IsFriendly;

		public float SpawnUnscaledTime;

		public float DestroyedUnscaledTime;

		public Vector3 LastPos;
	}

	private static WardrobeVoiceEvents instance;

	[ThreadStatic]
	internal static string CurrentFriendlyShooterId;

	private readonly DestroyerAppearance owner;

	private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.voiceevents");

	private GameWorld trackedWorld;

	private float raidEnterTime;

	private float raidStableSince = -1f;

	private float mixerMuteDetectedAt = -1f;

	private bool warnedMutedMixer;

	private bool warnedEmptyPhrasesBank;

	private bool greetedThisRaid;

	private float greetedCompletedAt = -1f;

	private int greetAttempts;

	private float nextGreetAttemptAt;

	private float nextHandsCheck;

	private float nextExfilCheck;

	private float nextSpotScan;

	private float nextIdleCheck;

	private float lastCombatOrDamageTime;

	private Player.AbstractHandsController lastHandsController;

	private ETagStatus lastHealthStatus = ETagStatus.Healthy;

	private readonly Queue<float> recentKillTimes = new Queue<float>(6);

	private readonly HashSet<string> spottedProfileIds = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<ExfiltrationPoint> announcedExfilPoints = new HashSet<ExfiltrationPoint>();

	private readonly Dictionary<string, float> escortFfCooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

	private readonly Dictionary<string, float> recentFriendlyHitByLocal = new Dictionary<string, float>(StringComparer.Ordinal);

	private readonly Dictionary<string, float> enemyMeleeChargeBarkUntil = new Dictionary<string, float>(StringComparer.Ordinal);

	private static readonly FieldInfo BotDataOwnerField = AccessTools.Field(typeof(BotWeaponSelector).BaseType, "_owner");

	private float lastHostileKilledAllyBarkAt = -999f;

	private Vector3 lastAmbushAnchor;

	private float ambushStationarySince = -1f;

	private readonly List<LiveGrenadeRecord> liveGrenades = new List<LiveGrenadeRecord>(12);

	private float lastFriendlyGrenadeIntentAt = -999f;

	private Vector3 lastFriendlyGrenadeOrigin;

	private float lastLocalFriendlyHitTime = -999f;

	private float lastLocalFriendlyFireAt = -999f;

	private float lastCriticalHurtVoiceAt = -999f;

	private float lastEnemyKillAt = -999f;

	private float lastReloadHookAt = -999f;

	private string pendingStreakKey;

	private string pendingStreakFallback;

	private float pendingStreakFireAt;

	private float pendingStreakExpireAt;

	private bool spottedBtrThisRaid;

	private bool armorWarningSentForCurrentLow;

	private bool handsInitializedThisRaid;

	private int localApplyDamageDepth;

	private float dmgPreCommonHp;

	private float dmgPreChestHp;

	private float dmgPreHeadHp;

	private int dmgPreDestroyedMask;

	private float dmgRawTotal;

	private EBodyPart dmgLastBodyPart;

	private EDamageType dmgLastType;

	private string dmgPendingEffectKey;

	private int dmgPendingEffectPriority;

	internal bool Enabled => true;

	internal static bool IsLocalApplyDamageActive
	{
		get
		{
			if (instance != null)
			{
				return instance.localApplyDamageDepth > 0;
			}
			return false;
		}
	}

	internal static bool HasDeploymentGreetingCompleted
	{
		get
		{
			if (instance != null)
			{
				return instance.greetedThisRaid;
			}
			return true;
		}
	}

	internal static float DeploymentGreetingCompletedAt
	{
		get
		{
			if (instance == null || !(instance.greetedCompletedAt > 0f))
			{
				return 0f;
			}
			return instance.greetedCompletedAt;
		}
	}

	private bool AreConfiguredEscortsSpawnedOrTimedOut(float elapsedSinceStableSec, float maxWaitSec = 22f)
	{
		if (elapsedSinceStableSec >= maxWaitSec)
		{
			return true;
		}
		try
		{
			if (!EchelonSettings.Current.MasterEnabled || owner?.Assignments == null)
			{
				return true;
			}
			int num = 0;
			for (int i = 1; i <= 4; i++)
			{
				EchelonSlotConfig slot = EchelonSettings.GetSlot(i);
				if (slot != null && slot.DeployEnabled)
				{
					string[] customPool = owner.Assignments.GetCustomPool("escort." + i);
					if (customPool != null && customPool.Length != 0 && owner.Catalog?.FindNonSelfPlayable(customPool[0]) != null)
					{
						num++;
					}
				}
			}
			if (num <= 0)
			{
				return true;
			}
			float unscaledTime = Time.unscaledTime;
			IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
			int num2 = 0;
			for (int j = 0; j < activeMembers.Count; j++)
			{
				EchelonMemberState echelonMemberState = activeMembers[j];
				if (echelonMemberState != null && echelonMemberState.IsAlive && echelonMemberState.Player?.Speaker != null && (!(echelonMemberState.SpawnedAtUnscaledTime > 0f) || !(unscaledTime - echelonMemberState.SpawnedAtUnscaledTime < 1.25f)))
				{
					num2++;
				}
			}
			if (num2 >= num)
			{
				return true;
			}
			if (num2 >= 1 && elapsedSinceStableSec >= 12f)
			{
				return true;
			}
			return false;
		}
		catch
		{
			return true;
		}
	}

	internal WardrobeVoiceEvents(DestroyerAppearance plugin)
	{
		owner = plugin;
		instance = this;
		InstallPatches();
	}

	private void InstallPatches()
	{
		int bound = 0;
		int total = 0;
		TryBind("Player.SetExfiltrationPoint", () => AccessTools.DeclaredMethod(typeof(Player), "SetExfiltrationPoint"), null, "AfterSetExfiltrationPoint");
		TryBind("ExfiltrationPoint.Proceed", () => AccessTools.DeclaredMethod(typeof(ExfiltrationPoint), "Proceed", new Type[2]
		{
			typeof(Player),
			typeof(bool)
		}), null, "AfterExfilProceed");
		TryBind("SecretExfiltrationPoint.Proceed", () => AccessTools.DeclaredMethod(typeof(SecretExfiltrationPoint), "Proceed", new Type[2]
		{
			typeof(Player),
			typeof(bool)
		}), null, "AfterExfilProceed");
		TryBind("Player.OnHealthEffectAdded", () => AccessTools.DeclaredMethod(typeof(Player), "OnHealthEffectAdded"), null, "AfterHealthEffectAdded");
		TryBind("ActiveHealthController.ApplyDamage", () => AccessTools.Method(typeof(ActiveHealthController), "ApplyDamage"), "BeforeActiveHealthApplyDamage", null, "AfterActiveHealthApplyDamage");
		TryBind("Player.ApplyDamageInfo", () => AccessTools.Method(typeof(Player), "ApplyDamageInfo"), "BeforeApplyDamageInfo", "AfterApplyDamageInfo");
		TryBind("Player.OnBeenKilledByAggressor", () => AccessTools.Method(typeof(Player), "OnBeenKilledByAggressor"), null, "AfterBeenKilledByAggressor");
		TryBind("Player.InventoryControllerOnItemFound", () => AccessTools.Method(typeof(Player), "InventoryControllerOnItemFound"), null, "AfterItemFound");
		TryBind("BaseGrenadeHandsController.ThrowGrenade", () => AccessTools.Method(typeof(Player.BaseGrenadeHandsController), "ThrowGrenade"), null, "AfterGrenadeThrown");
		TryBind("Grenade.Init", () => AccessTools.DeclaredMethod(typeof(Grenade), "Init"), null, "AfterGrenadeInit");
		TryBind("FirearmController.DryShot", () => AccessTools.Method(typeof(Player.FirearmController), "DryShot"), null, "AfterDryShot");
		TryBind("FirearmController.ReloadMagNotFound", () => AccessTools.Method(typeof(Player.FirearmController), "ReloadMagNotFound"), null, "AfterReloadMagNotFound");
		TryBind("FireOperation.SwitchToMalfunction", () => AccessTools.Method(typeof(Player.FirearmController.FireOperation), "SwitchToMalfunction"), null, "AfterSwitchToMalfunction");
		TryBind("AutomaticFireOperation.SwitchToMalfunction", () => AccessTools.Method(typeof(Player.FirearmController.AutomaticFireOperation), "SwitchToMalfunction"), null, "AfterSwitchToMalfunction");
		TryBind("BaseReloadOperation.Start", () => AccessTools.DeclaredMethod(typeof(Player.FirearmController.BaseReloadOperation), "Start", new Type[1] { typeof(Callback) }), null, "AfterReloadOperationStart");
		string[] array = new string[8] { "ReloadExternalMagOperation", "ReloadInternalMagBase", "ReloadInternalMagOperation", "ReloadInternalMagWithOpenBoltOperation", "ReloadCylinderMagOperation", "ReloadMultiBarrelOperation", "ReloadSingleBarrelOperation", "LauncherReload" };
		foreach (string opName in array)
		{
			TryBind(opName + ".Start", delegate
			{
				Type nestedType = typeof(Player.FirearmController).GetNestedType(opName, BindingFlags.Public | BindingFlags.NonPublic);
				return (!(nestedType != null)) ? null : AccessTools.DeclaredMethod(nestedType, "Start");
			}, null, "AfterReloadOperationStart");
		}
		Type clientFcType = AccessTools.TypeByName("EFT.ClientFirearmController");
		if (clientFcType != null)
		{
			TryBind("ClientFirearmController.DryShot", () => AccessTools.DeclaredMethod(clientFcType, "DryShot"), null, "AfterDryShot");
			TryBind("ClientFirearmController.ReloadMag", () => AccessTools.DeclaredMethod(clientFcType, "ReloadMag"), null, "AfterReload");
			TryBind("ClientFirearmController.QuickReloadMag", () => AccessTools.DeclaredMethod(clientFcType, "QuickReloadMag"), null, "AfterReload");
			TryBind("ClientFirearmController.ReloadWithAmmo", () => AccessTools.DeclaredMethod(clientFcType, "ReloadWithAmmo"), null, "AfterReload");
			TryBind("ClientFirearmController.ReloadCylinderMagazine", () => AccessTools.DeclaredMethod(clientFcType, "ReloadCylinderMagazine"), null, "AfterReload");
			TryBind("ClientFirearmController.ReloadBarrels", () => AccessTools.DeclaredMethod(clientFcType, "ReloadBarrels"), null, "AfterReload");
			TryBind("ClientFirearmController.ReloadGrenadeLauncher", () => AccessTools.DeclaredMethod(clientFcType, "ReloadGrenadeLauncher"), null, "AfterReload");
		}
		TryBind("FirearmController.ReloadMag", () => AccessTools.Method(typeof(Player.FirearmController), "ReloadMag"), null, "AfterReload");
		TryBind("FirearmController.QuickReloadMag", () => AccessTools.Method(typeof(Player.FirearmController), "QuickReloadMag"), null, "AfterReload");
		TryBind("FirearmController.ReloadWithAmmo", () => AccessTools.Method(typeof(Player.FirearmController), "ReloadWithAmmo"), null, "AfterReload");
		TryBind("FirearmController.ReloadCylinderMagazine", () => AccessTools.Method(typeof(Player.FirearmController), "ReloadCylinderMagazine"), null, "AfterReload");
		TryBind("FirearmController.ReloadBarrels", () => AccessTools.Method(typeof(Player.FirearmController), "ReloadBarrels"), null, "AfterReload");
		TryBind("BotWeaponSelector.ChangeToMelee", () => AccessTools.DeclaredMethod(typeof(BotWeaponSelector), "ChangeToMelee"), null, "AfterBotChangeToMelee");
		TryBind("BotMeleeWeaponData.RunToEnemyUpdate", () => AccessTools.DeclaredMethod(typeof(BotMeleeWeaponData), "RunToEnemyUpdate"), null, "AfterBotMeleeRunToEnemy");
		Plugin.Log?.LogInfo("Installed enhanced GFL2 voice trigger events (" + bound + "/" + total + " hooks bound).");
		void TryBind(string label, Func<MethodBase> resolve, string prefixName = null, string postfixName = null, string finalizerName = null)
		{
			total++;
			try
			{
				MethodBase methodBase = resolve();
				if (methodBase == null)
				{
					Plugin.Log?.LogWarning("Enhanced voice hook target not found: " + label);
				}
				else
				{
					hooks.Patch(methodBase, (prefixName != null) ? new HarmonyMethod(typeof(WardrobeVoiceEvents), prefixName) : null, (postfixName != null) ? new HarmonyMethod(typeof(WardrobeVoiceEvents), postfixName) : null, null, (finalizerName != null) ? new HarmonyMethod(typeof(WardrobeVoiceEvents), finalizerName) : null, null);
					bound++;
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("Enhanced voice hook skipped (" + label + "): " + ex.GetBaseException().Message);
			}
		}
	}

	private static bool IsActiveBattleRaid(out GameWorld world, out Player main)
	{
		world = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		main = world?.MainPlayer;
		if (world == null || world is HideoutGameWorld || !RaidWorldReady.IsBattleRaid || main == null || !main.IsYourPlayer)
		{
			return false;
		}
		return main.HealthController?.IsAlive ?? false;
	}

	private static bool IsBetterAudioInGameAudible(out float inGameDb)
	{
		inGameDb = 0f;
		try
		{
			if (!Singleton<BetterAudio>.Instantiated)
			{
				return true;
			}
			BetterAudio betterAudio = Singleton<BetterAudio>.Instance;
			AudioMixer audioMixer = betterAudio?.Master;
			AudioMixerDataContainer audioMixerDataContainer = betterAudio?.AudioMixerData;
			if (audioMixer == null || audioMixerDataContainer == null || string.IsNullOrEmpty(audioMixerDataContainer.InGameVolumeMixer))
			{
				return true;
			}
			if (audioMixer.GetFloat(audioMixerDataContainer.InGameVolumeMixer, out inGameDb))
			{
				return inGameDb > -55f;
			}
		}
		catch
		{
		}
		return true;
	}

	private bool IsRaidLiveAndAudible(Player main)
	{
		if (main == null || main.HandsController == null)
		{
			return false;
		}
		if (AudioListener.pause || AudioListener.volume <= 0.05f)
		{
			return false;
		}
		if (Singleton<AbstractGame>.Instantiated && Singleton<AbstractGame>.Instance != null && Singleton<AbstractGame>.Instance.Status != GameStatus.Started)
		{
			return false;
		}
		if (!IsBetterAudioInGameAudible(out var inGameDb))
		{
			float unscaledTime = Time.unscaledTime;
			if (mixerMuteDetectedAt < 0f)
			{
				mixerMuteDetectedAt = unscaledTime;
			}
			if (unscaledTime - mixerMuteDetectedAt < 10f)
			{
				return false;
			}
			if (!warnedMutedMixer)
			{
				warnedMutedMixer = true;
				Plugin.Log?.LogWarning("BetterAudio InGameVolumeMixer remained muted (" + inGameDb.ToString("F1") + " dB) for >10s after raid start; another mod may have skipped or delayed FadeInVolumeBeforeRaid.");
			}
		}
		return true;
	}

	internal static bool IsRecentlyHitByLocal(string profileId)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || string.IsNullOrEmpty(profileId))
		{
			return false;
		}
		if (wardrobeVoiceEvents.recentFriendlyHitByLocal.TryGetValue(profileId, out var value))
		{
			return Time.unscaledTime <= value;
		}
		return false;
	}

	internal static bool WasLocalFriendlyHitRecently(float windowSec = 1.6f)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null)
		{
			return false;
		}
		return Time.unscaledTime - wardrobeVoiceEvents.lastLocalFriendlyHitTime <= windowSec;
	}

	internal static bool WasEnemyKilledRecently(float windowSec = 0.55f)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null)
		{
			return false;
		}
		return Time.unscaledTime - wardrobeVoiceEvents.lastEnemyKillAt <= windowSec;
	}

	private bool IsRaidSettled(float minSeconds = 2f)
	{
		if (raidStableSince >= 0f)
		{
			return Time.unscaledTime - raidStableSince >= minSeconds;
		}
		return false;
	}

	internal static bool TryClaimEscortFriendlyFireCooldown(string profileId)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || string.IsNullOrEmpty(profileId))
		{
			return true;
		}
		float unscaledTime = Time.unscaledTime;
		if (wardrobeVoiceEvents.escortFfCooldowns.TryGetValue(profileId, out var value) && unscaledTime < value)
		{
			return false;
		}
		wardrobeVoiceEvents.escortFfCooldowns[profileId] = unscaledTime + 6.5f;
		return true;
	}

	internal static void NotifyFriendlyGrenadeThrown(string throwerProfileId, Vector3 originPos)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null)
		{
			wardrobeVoiceEvents.lastFriendlyGrenadeIntentAt = Time.unscaledTime;
			wardrobeVoiceEvents.lastFriendlyGrenadeOrigin = originPos;
		}
	}

	private bool IsProfileFriendlyThrower(string profileId, Player playerHint = null)
	{
		if (string.IsNullOrEmpty(profileId) || owner == null)
		{
			return false;
		}
		if (owner.IsSelfProfile(profileId))
		{
			return true;
		}
		string equipment = playerHint?.PlayerBody?.Equipment?.Id.ToString();
		return owner.IsFriendlyActor(profileId, equipment, playerHint);
	}

	private void PruneAndSyncLiveGrenades(float now)
	{
		for (int num = liveGrenades.Count - 1; num >= 0; num--)
		{
			LiveGrenadeRecord value = liveGrenades[num];
			if (now - value.SpawnUnscaledTime > 8.5f)
			{
				liveGrenades.RemoveAt(num);
			}
			else if (value.Instance != null)
			{
				value.LastPos = value.Instance.transform.position;
				liveGrenades[num] = value;
			}
			else if (value.DestroyedUnscaledTime <= 0f)
			{
				value.DestroyedUnscaledTime = now;
				liveGrenades[num] = value;
			}
			else if (now - value.DestroyedUnscaledTime > 1.2f)
			{
				liveGrenades.RemoveAt(num);
			}
		}
	}

	internal static bool IsFriendlyGrenadeReaction(Player reactor, Vector3 reactorPos, out float closestFriendlyGrenadeDist)
	{
		closestFriendlyGrenadeDist = 999f;
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || wardrobeVoiceEvents.owner == null)
		{
			return false;
		}
		try
		{
			GrenadeDangerPoint grenadeDangerPoint = reactor?.AIData?.BotOwner?.BewareGrenade?.GrenadeDangerPoint;
			Grenade grenade = grenadeDangerPoint?.Grenade;
			if (grenade != null)
			{
				string profileId = grenade.ProfileId;
				Player playerHint = grenade.Player?.iPlayer as Player;
				if (!string.IsNullOrEmpty(profileId))
				{
					if (wardrobeVoiceEvents.IsProfileFriendlyThrower(profileId, playerHint))
					{
						Vector3 b = ((grenade.transform != null) ? grenade.transform.position : grenadeDangerPoint.DangerPoint);
						closestFriendlyGrenadeDist = Vector3.Distance(reactorPos, b);
						return true;
					}
					return false;
				}
			}
		}
		catch
		{
		}
		float unscaledTime = Time.unscaledTime;
		wardrobeVoiceEvents.PruneAndSyncLiveGrenades(unscaledTime);
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < wardrobeVoiceEvents.liveGrenades.Count; i++)
		{
			LiveGrenadeRecord liveGrenadeRecord = wardrobeVoiceEvents.liveGrenades[i];
			float num = Vector3.Distance(reactorPos, liveGrenadeRecord.LastPos);
			if (num > 48f)
			{
				continue;
			}
			if (liveGrenadeRecord.IsFriendly)
			{
				flag2 = true;
				if (num < closestFriendlyGrenadeDist)
				{
					closestFriendlyGrenadeDist = num;
				}
			}
			else
			{
				flag = true;
			}
		}
		if (flag)
		{
			return false;
		}
		if (flag2)
		{
			return true;
		}
		if (unscaledTime - wardrobeVoiceEvents.lastFriendlyGrenadeIntentAt <= 5.8f)
		{
			float num2 = Vector3.Distance(reactorPos, wardrobeVoiceEvents.lastFriendlyGrenadeOrigin);
			if (num2 <= 45f)
			{
				closestFriendlyGrenadeDist = num2;
				return true;
			}
		}
		return false;
	}

	private bool TryPlay(Player player, string primaryKey, float cooldownSec, float probability, bool urgent = false, string fallbackKey = null, bool bypassUrgentCooldown = false)
	{
		CharacterAudio characterAudio = owner?.Audio;
		if (!Enabled || characterAudio == null || player == null)
		{
			return false;
		}
		if (owner.AudioChoice(player) == null)
		{
			return false;
		}
		string text = primaryKey;
		if (!characterAudio.HasTriggerClip(player, text))
		{
			if (string.IsNullOrEmpty(fallbackKey) || !characterAudio.HasTriggerClip(player, fallbackKey))
			{
				return false;
			}
			text = fallbackKey;
		}
		return characterAudio.TryPlayLocalAutoCustom(player, primaryKey, text, cooldownSec, probability, urgent, bypassUrgentCooldown);
	}

	internal void Tick()
	{
		if (!Enabled)
		{
			return;
		}
		GameWorld world = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if ((object)world != trackedWorld)
		{
			trackedWorld = world;
			raidEnterTime = Time.unscaledTime;
			raidStableSince = -1f;
			mixerMuteDetectedAt = -1f;
			warnedMutedMixer = false;
			warnedEmptyPhrasesBank = false;
			greetedThisRaid = false;
			greetedCompletedAt = -1f;
			greetAttempts = 0;
			nextGreetAttemptAt = 0f;
			lastHandsController = null;
			handsInitializedThisRaid = false;
			lastHealthStatus = ETagStatus.Healthy;
			lastCriticalHurtVoiceAt = -999f;
			recentKillTimes.Clear();
			spottedProfileIds.Clear();
			announcedExfilPoints.Clear();
			escortFfCooldowns.Clear();
			recentFriendlyHitByLocal.Clear();
			enemyMeleeChargeBarkUntil.Clear();
			lastHostileKilledAllyBarkAt = -999f;
			ambushStationarySince = -1f;
			liveGrenades.Clear();
			lastFriendlyGrenadeIntentAt = -999f;
			lastLocalFriendlyHitTime = -999f;
			spottedBtrThisRaid = false;
			armorWarningSentForCurrentLow = false;
			localApplyDamageDepth = 0;
			dmgPendingEffectKey = null;
			dmgPendingEffectPriority = 0;
			pendingStreakKey = null;
			pendingStreakFallback = null;
			pendingStreakFireAt = 0f;
			pendingStreakExpireAt = 0f;
			lastCombatOrDamageTime = Time.unscaledTime;
			nextHandsCheck = 0f;
			nextExfilCheck = 0f;
			nextSpotScan = Time.unscaledTime + 6f;
			nextIdleCheck = Time.unscaledTime + 90f;
		}
		if (!IsActiveBattleRaid(out world, out var main))
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		if (ambushStationarySince < 0f || (main.Position - lastAmbushAnchor).sqrMagnitude > 2.25f)
		{
			lastAmbushAnchor = main.Position;
			ambushStationarySince = unscaledTime;
		}
		if (raidStableSince < 0f)
		{
			if (IsRaidLiveAndAudible(main))
			{
				raidStableSince = unscaledTime;
				lastCombatOrDamageTime = unscaledTime;
				nextSpotScan = unscaledTime + 4.5f;
				nextIdleCheck = unscaledTime + 90f;
			}
		}
		else if (!greetedThisRaid && unscaledTime - raidStableSince >= 3f && AreConfiguredEscortsSpawnedOrTimedOut(unscaledTime - raidStableSince) && unscaledTime >= nextGreetAttemptAt && IsRaidLiveAndAudible(main))
		{
			owner?.Audio?.Track(main);
			BaseSpeaker speaker = main.Speaker;
			if (speaker?.PhrasesBanks == null || speaker.PhrasesBanks.Count <= 0)
			{
				greetAttempts++;
				nextGreetAttemptAt = unscaledTime + 1f;
				if (greetAttempts == 4 && !warnedEmptyPhrasesBank)
				{
					warnedEmptyPhrasesBank = true;
					Plugin.Log?.LogWarning("Local player Speaker.PhrasesBanks is still empty after raid start (voice='" + (speaker?.PlayerVoice ?? "null") + "'); a custom voice mod may have failed to load its EFT Voice bundle.");
				}
				if (greetAttempts >= 15)
				{
					greetedThisRaid = true;
					greetedCompletedAt = unscaledTime;
				}
			}
			else
			{
				greetAttempts++;
				if ((Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleDeploymentGreeting(world, main)) || TryPlay(main, "Greetings", 9999f, 1f, urgent: false, "Ready") || greetAttempts >= 6)
				{
					greetedThisRaid = true;
					greetedCompletedAt = unscaledTime;
				}
				else
				{
					nextGreetAttemptAt = unscaledTime + 1f;
				}
			}
		}
		Gfl2InteractionEngine.Instance?.Tick(world, main, IsRaidSettled(3.2f));
		if (!string.IsNullOrEmpty(pendingStreakKey) && unscaledTime >= pendingStreakFireAt)
		{
			float remaining;
			if (unscaledTime > pendingStreakExpireAt)
			{
				pendingStreakKey = null;
				pendingStreakFallback = null;
			}
			else if (owner?.Audio == null || !owner.Audio.TryGetLocalSpeechRemaining(out remaining))
			{
				string primaryKey = pendingStreakKey;
				string fallbackKey = pendingStreakFallback;
				pendingStreakKey = null;
				pendingStreakFallback = null;
				TryPlay(main, primaryKey, 16f, 0.92f, urgent: false, fallbackKey);
			}
		}
		if (unscaledTime >= nextExfilCheck && IsRaidSettled())
		{
			nextExfilCheck = unscaledTime + 0.4f;
			PollActiveExfiltration(main);
		}
		if (unscaledTime >= nextHandsCheck)
		{
			nextHandsCheck = unscaledTime + 0.25f;
			Player.AbstractHandsController handsController = main.HandsController;
			if (!handsInitializedThisRaid || !IsRaidSettled(2.5f))
			{
				if (handsController != null)
				{
					lastHandsController = handsController;
					handsInitializedThisRaid = true;
				}
			}
			else if ((object)handsController != lastHandsController)
			{
				lastHandsController = handsController;
				if (handsController is Player.MedsController && handsController.Item is Meds)
				{
					if (Gfl2InteractionEngine.Instance == null || !Gfl2InteractionEngine.Instance.TryHandleStartHeal(world, main))
					{
						TryPlay(main, "StartHeal", 38f, 0.5f);
					}
				}
				else if (handsController is Player.KnifeController)
				{
					if (HasAliveHostileWithin(world, main, 13.5f) && UnityEngine.Random.value < 0.42f)
					{
						TryPlay(main, "KnifesOnly", 75f, 1f, urgent: false, "OnSwitchToMeleeWeapon");
					}
					else
					{
						TryPlay(main, "OnSwitchToMeleeWeapon", 55f, 0.35f);
					}
				}
			}
		}
		if (unscaledTime >= nextSpotScan)
		{
			nextSpotScan = unscaledTime + 1f;
			ScanForwardThreats(world, main);
		}
		if (!(unscaledTime >= nextIdleCheck))
		{
			return;
		}
		nextIdleCheck = unscaledTime + 18f;
		if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying)
		{
			return;
		}
		float num = Mathf.Max(lastCombatOrDamageTime, (owner?.Audio?.LastLocalVoiceActivityTime).GetValueOrDefault());
		bool flag = false;
		List<IPlayer> registeredPlayers = world.RegisteredPlayers;
		if (registeredPlayers != null)
		{
			for (int i = 0; i < registeredPlayers.Count; i++)
			{
				Player player = registeredPlayers[i] as Player;
				if (!(player == null) && (object)player != main && player.HealthController != null && player.HealthController.IsAlive && (player.Position - main.Position).sqrMagnitude <= 1156f && owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player))
				{
					flag = true;
					break;
				}
			}
		}
		if (flag)
		{
			if (unscaledTime - num >= 75f && unscaledTime - raidEnterTime >= 65f)
			{
				Gfl2InteractionEngine.Instance?.TryTriggerNearbySquadInteraction(world, main, main);
			}
		}
		else if (unscaledTime - num >= 95f && unscaledTime - raidEnterTime >= 85f)
		{
			string primaryKey2 = ((UnityEngine.Random.value < 0.6f) ? "Attention" : "OnMutter");
			TryPlay(main, primaryKey2, 135f, 0.38f, urgent: false, "OnMutter");
		}
	}

	private bool HasAliveHostileWithin(GameWorld world, Player main, float maxMeters)
	{
		List<IPlayer> list = world?.RegisteredPlayers;
		if (list == null || main == null)
		{
			return false;
		}
		float num = maxMeters * maxMeters;
		for (int i = 0; i < list.Count; i++)
		{
			Player player = list[i] as Player;
			if (!(player == null) && (object)player != main)
			{
				IHealthController healthController = player.HealthController;
				if (healthController != null && healthController.IsAlive && (!(owner != null) || !owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player)) && (player.Position - main.Position).sqrMagnitude <= num)
				{
					return true;
				}
			}
		}
		return false;
	}

	private void ScanForwardThreats(GameWorld world, Player main)
	{
		Camera camera = (CameraManager.Exist ? CameraManager.Instance.Camera : null);
		if (camera == null)
		{
			return;
		}
		Vector3 position = camera.transform.position;
		Vector3 forward = camera.transform.forward;
		if (!spottedBtrThisRaid && BtrController.Instance?.BtrView != null)
		{
			Vector3 vector = BtrController.Instance.BtrView.transform.position + Vector3.up * 1.5f;
			Vector3 vector2 = vector - position;
			float magnitude = vector2.magnitude;
			if (magnitude >= 4f && magnitude <= 75f && Vector3.Dot(forward, vector2 / magnitude) >= 0.8f && HasLineOfSight(position, vector, main))
			{
				spottedBtrThisRaid = true;
				lastCombatOrDamageTime = Time.unscaledTime;
				if (TryPlay(main, "Btr", 120f, 0.88f, urgent: false, "Warning"))
				{
					return;
				}
			}
		}
		List<IPlayer> registeredPlayers = world.RegisteredPlayers;
		if (registeredPlayers == null)
		{
			return;
		}
		for (int i = 0; i < registeredPlayers.Count; i++)
		{
			Player player = registeredPlayers[i] as Player;
			if (player == null || (object)player == main)
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController == null || !healthController.IsAlive || string.IsNullOrEmpty(player.ProfileId) || spottedProfileIds.Contains(player.ProfileId) || owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player))
			{
				continue;
			}
			ProfileSettings profileSettings = player.Profile?.Info?.Settings;
			if (profileSettings == null)
			{
				continue;
			}
			string text = ClassifySpecialThreat(profileSettings.Role);
			if (text == null)
			{
				continue;
			}
			Vector3 vector3 = player.Position + Vector3.up * 1.35f;
			Vector3 vector4 = vector3 - position;
			float magnitude2 = vector4.magnitude;
			if (!(magnitude2 < 2.5f) && !(magnitude2 > 58f) && ((greetedThisRaid && !(Time.unscaledTime - greetedCompletedAt < 4.5f)) || !(magnitude2 > 22f)) && !(Vector3.Dot(forward, vector4 / magnitude2) < 0.84f) && HasLineOfSight(position, vector3, main))
			{
				spottedProfileIds.Add(player.ProfileId);
				lastCombatOrDamageTime = Time.unscaledTime;
				if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleEnemySpotted(world, main, player))
				{
					break;
				}
				float cooldownSec = ((text == "Boss" || text == "Cultist") ? 90f : 75f);
				float probability = ((text == "Boss" || text == "Cultist") ? 0.88f : 0.78f);
				bool urgent = text == "Boss" || text == "Cultist";
				if (TryPlay(main, text, cooldownSec, probability, urgent, "OnFirstContact"))
				{
					break;
				}
			}
		}
	}

	private static string ClassifySpecialThreat(WildSpawnType role)
	{
		switch (role)
		{
		case WildSpawnType.bossBully:
		case WildSpawnType.bossKilla:
		case WildSpawnType.bossKojaniy:
		case WildSpawnType.bossGluhar:
		case WildSpawnType.bossSanitar:
		case WildSpawnType.bossTagilla:
		case WildSpawnType.bossKnight:
		case WildSpawnType.followerBigPipe:
		case WildSpawnType.followerBirdEye:
		case WildSpawnType.bossZryachiy:
		case WildSpawnType.bossBoar:
		case WildSpawnType.bossBoarSniper:
		case WildSpawnType.bossKolontay:
		case WildSpawnType.bossPartisan:
		case WildSpawnType.bossTagillaAgro:
		case WildSpawnType.bossKillaAgro:
			return "Boss";
		case WildSpawnType.followerBully:
		case WildSpawnType.followerKojaniy:
		case WildSpawnType.followerGluharAssault:
		case WildSpawnType.followerGluharSecurity:
		case WildSpawnType.followerGluharScout:
		case WildSpawnType.followerGluharSnipe:
		case WildSpawnType.followerSanitar:
		case WildSpawnType.followerTagilla:
		case WildSpawnType.followerZryachiy:
		case WildSpawnType.followerBoar:
		case WildSpawnType.followerBoarClose1:
		case WildSpawnType.followerBoarClose2:
		case WildSpawnType.followerKolontayAssault:
		case WildSpawnType.followerKolontaySecurity:
		case WildSpawnType.tagillaHelperAgro:
			return "Follower";
		case WildSpawnType.sectantWarrior:
		case WildSpawnType.sectantPriest:
		case WildSpawnType.sectactPriestEvent:
		case WildSpawnType.sectantPredvestnik:
		case WildSpawnType.sectantPrizrak:
		case WildSpawnType.sectantOni:
			return "Cultist";
		case WildSpawnType.infectedAssault:
		case WildSpawnType.infectedPmc:
		case WildSpawnType.infectedCivil:
		case WildSpawnType.infectedLaborant:
		case WildSpawnType.infectedTagilla:
			return "Zombie";
		case WildSpawnType.marksman:
			return "SniperPhrase";
		default:
			return null;
		}
	}

	private static bool HasLineOfSight(Vector3 from, Vector3 to, Player ignorePlayer)
	{
		Vector3 vector = to - from;
		float magnitude = vector.magnitude;
		if (magnitude < 0.5f)
		{
			return true;
		}
		if (Physics.Raycast(from, vector / magnitude, out var hitInfo, magnitude - 0.45f, -5, QueryTriggerInteraction.Ignore))
		{
			Transform transform = ((!(ignorePlayer != null)) ? null : ignorePlayer.Transform?.Original);
			if (transform != null && hitInfo.transform != null && hitInfo.transform.IsChildOf(transform))
			{
				return true;
			}
			return false;
		}
		return true;
	}

	private void PollActiveExfiltration(Player main)
	{
		if (main == null)
		{
			return;
		}
		try
		{
			ExfiltrationPoint exfiltrationPoint = main.ExfiltrationPoint;
			if (exfiltrationPoint != null)
			{
				TryAnnounceExfil(main, exfiltrationPoint);
			}
			ExfiltrationController exfiltrationController = ExfiltrationController.Instance;
			if (exfiltrationController != null)
			{
				ExfiltrationPoint[] scavExfiltrationPoints;
				if (main.Side == EPlayerSide.Savage)
				{
					scavExfiltrationPoints = exfiltrationController.ScavExfiltrationPoints;
					ScanExfilArray(main, scavExfiltrationPoints);
				}
				else
				{
					ScanExfilArray(main, exfiltrationController.ExfiltrationPoints);
				}
				scavExfiltrationPoints = exfiltrationController.SecretExfiltrationPoints;
				ScanExfilArray(main, scavExfiltrationPoints);
			}
		}
		catch
		{
		}
	}

	private void ScanExfilArray(Player main, ExfiltrationPoint[] points)
	{
		if (points == null)
		{
			return;
		}
		foreach (ExfiltrationPoint exfiltrationPoint in points)
		{
			if (!(exfiltrationPoint == null) && !announcedExfilPoints.Contains(exfiltrationPoint) && exfiltrationPoint.Entered != null && exfiltrationPoint.Entered.Contains(main))
			{
				TryAnnounceExfil(main, exfiltrationPoint);
				break;
			}
		}
	}

	private void TryAnnounceExfil(Player main, ExfiltrationPoint point)
	{
		if (main == null || point == null || !main.IsYourPlayer || announcedExfilPoints.Contains(point) || !IsActiveBattleRaid(out var _, out var _) || !IsRaidSettled(4f) || point.Status == EExfiltrationStatus.NotPresent || point.Status == EExfiltrationStatus.Hidden)
		{
			return;
		}
		if (main.Side != EPlayerSide.Savage && !(point is SecretExfiltrationPoint))
		{
			try
			{
				if (!point.InfiltrationMatch(main))
				{
					return;
				}
			}
			catch
			{
			}
		}
		if (point.Status != EExfiltrationStatus.UncompleteRequirements || (object)main.ExfiltrationPoint == point)
		{
			GameWorld world2 = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleExfilLocated(world2, main, point))
			{
				announcedExfilPoints.Add(point);
			}
			else if (TryPlay(main, "ExitLocated", 25f, 1f, urgent: true, null, bypassUrgentCooldown: true))
			{
				announcedExfilPoints.Add(point);
				FacialExpressionEngine.NotifyExfilReached(main);
			}
		}
	}

	private static void AfterSetExfiltrationPoint(Player __instance, ExfiltrationPoint point, bool entered)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && entered && !(point == null) && !(__instance == null) && __instance.IsYourPlayer)
		{
			wardrobeVoiceEvents.TryAnnounceExfil(__instance, point);
		}
	}

	private static void AfterExfilProceed(ExfiltrationPoint __instance, Player player)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && !(__instance == null) && !(player == null) && player.IsYourPlayer)
		{
			wardrobeVoiceEvents.TryAnnounceExfil(player, __instance);
		}
	}

	private static int GetDestroyedPartsMask(IHealthController hc, out int destroyedCount)
	{
		destroyedCount = 0;
		if (hc == null)
		{
			return 0;
		}
		int num = 0;
		EBodyPart[] array = new EBodyPart[7]
		{
			EBodyPart.Head,
			EBodyPart.Chest,
			EBodyPart.Stomach,
			EBodyPart.LeftArm,
			EBodyPart.RightArm,
			EBodyPart.LeftLeg,
			EBodyPart.RightLeg
		};
		for (int i = 0; i < array.Length; i++)
		{
			if (hc.GetBodyPartHealth(array[i]).Current <= 0.01f)
			{
				num |= 1 << i;
				destroyedCount++;
			}
		}
		return num;
	}

	private void RecordPendingDamageEffect(string key, int priority)
	{
		if (priority > dmgPendingEffectPriority)
		{
			dmgPendingEffectPriority = priority;
			dmgPendingEffectKey = key;
		}
	}

	private static void AfterHealthEffectAdded(Player __instance, IHealthEffect effect)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || effect == null || __instance == null || !__instance.IsYourPlayer || !IsActiveBattleRaid(out var _, out var _) || !wardrobeVoiceEvents.IsRaidSettled() || effect.WasPaused)
		{
			return;
		}
		wardrobeVoiceEvents.lastCombatOrDamageTime = Time.unscaledTime;
		if (wardrobeVoiceEvents.localApplyDamageDepth > 0)
		{
			if (effect is IHeavyBleeding)
			{
				wardrobeVoiceEvents.RecordPendingDamageEffect("HeavyBleeding", 3);
			}
			else if (effect is IFracture)
			{
				switch (effect.BodyPart)
				{
				case EBodyPart.LeftLeg:
				case EBodyPart.RightLeg:
					wardrobeVoiceEvents.RecordPendingDamageEffect("LegBroken", 4);
					break;
				case EBodyPart.LeftArm:
				case EBodyPart.RightArm:
					wardrobeVoiceEvents.RecordPendingDamageEffect("HandBroken", 4);
					break;
				}
			}
			else if (effect is ILightBleeding)
			{
				wardrobeVoiceEvents.RecordPendingDamageEffect("LightBleeding", 1);
			}
		}
		else if (effect is IHeavyBleeding)
		{
			wardrobeVoiceEvents.TryPlay(__instance, "HeavyBleeding", 20f, 0.92f, urgent: true, "Bleeding");
		}
		else if (effect is ILightBleeding)
		{
			wardrobeVoiceEvents.TryPlay(__instance, "LightBleeding", 24f, 0.78f, urgent: false, "Bleeding");
		}
		else if (effect is IFracture)
		{
			switch (effect.BodyPart)
			{
			case EBodyPart.LeftLeg:
			case EBodyPart.RightLeg:
				wardrobeVoiceEvents.TryPlay(__instance, "LegBroken", 26f, 0.92f, urgent: true, "HurtHeavy");
				break;
			case EBodyPart.LeftArm:
			case EBodyPart.RightArm:
				wardrobeVoiceEvents.TryPlay(__instance, "HandBroken", 26f, 0.92f, urgent: true, "HurtMedium");
				break;
			}
		}
		else if (effect is IDehydration)
		{
			wardrobeVoiceEvents.TryPlay(__instance, "Dehydrated", 65f, 0.78f);
		}
		else if (effect is IExhaustion)
		{
			wardrobeVoiceEvents.TryPlay(__instance, "Exhausted", 65f, 0.78f);
		}
		else if (effect is IFrostbite)
		{
			wardrobeVoiceEvents.TryPlay(__instance, "Frozen", 65f, 0.78f);
		}
	}

	private static void BeforeApplyDamageInfo(Player __instance, DamageInfo damageInfo)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || __instance == null || damageInfo.Player == null || !IsActiveBattleRaid(out var _, out var main))
		{
			return;
		}
		IPlayer iPlayer = damageInfo.Player.iPlayer;
		if (iPlayer == null || string.IsNullOrEmpty(iPlayer.ProfileId) || iPlayer.ProfileId != main.ProfileId || (object)__instance == main)
		{
			return;
		}
		IHealthController healthController = __instance.HealthController;
		if (healthController != null && healthController.IsAlive)
		{
			string equipment = __instance.PlayerBody?.Equipment?.Id.ToString();
			if (wardrobeVoiceEvents.owner.IsFriendlyActor(__instance.ProfileId, equipment, __instance))
			{
				string key = __instance.ProfileId ?? __instance.GetInstanceID().ToString();
				float unscaledTime = Time.unscaledTime;
				wardrobeVoiceEvents.recentFriendlyHitByLocal[key] = unscaledTime + 2.2f;
				wardrobeVoiceEvents.lastLocalFriendlyHitTime = unscaledTime;
				wardrobeVoiceEvents.owner.Audio?.Track(__instance);
			}
		}
	}

	private static void AfterApplyDamageInfo(Player __instance, DamageInfo damageInfo)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || __instance == null || !IsActiveBattleRaid(out var _, out var main))
		{
			return;
		}
		FacialExpressionEngine.NotifyActorDamaged(__instance, damageInfo.Damage, damageInfo.DamageType, damageInfo.Player?.iPlayer);
		if (damageInfo.Player == null)
		{
			return;
		}
		IPlayer iPlayer = damageInfo.Player.iPlayer;
		if (iPlayer == null || string.IsNullOrEmpty(iPlayer.ProfileId) || iPlayer.ProfileId == __instance.ProfileId)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		if (iPlayer.ProfileId == main.ProfileId && (object)__instance != main)
		{
			IHealthController healthController = __instance.HealthController;
			if (healthController == null || !healthController.IsAlive)
			{
				return;
			}
			string equipment = __instance.PlayerBody?.Equipment?.Id.ToString();
			if (!wardrobeVoiceEvents.owner.IsFriendlyActor(__instance.ProfileId, equipment, __instance))
			{
				GameWorld world2 = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
				Gfl2InteractionEngine.Instance?.NotifyHostileDamagedOrEngaged(world2, main, __instance);
				return;
			}
			string text = __instance.ProfileId ?? __instance.GetInstanceID().ToString();
			wardrobeVoiceEvents.recentFriendlyHitByLocal[text] = unscaledTime + 2.2f;
			if (TryClaimEscortFriendlyFireCooldown(text))
			{
				wardrobeVoiceEvents.owner.Audio?.PlayCustomTrigger(__instance, "FriendlyFire", urgent: true);
			}
		}
		else
		{
			if ((object)__instance != main)
			{
				return;
			}
			Player player = iPlayer as Player;
			string equipment2 = player?.PlayerBody?.Equipment?.Id.ToString();
			if (!wardrobeVoiceEvents.owner.IsFriendlyActor(iPlayer.ProfileId, equipment2, player))
			{
				return;
			}
			wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
			if (unscaledTime - wardrobeVoiceEvents.lastLocalFriendlyFireAt >= 8f)
			{
				wardrobeVoiceEvents.lastLocalFriendlyFireAt = unscaledTime;
				string currentFriendlyShooterId = CurrentFriendlyShooterId;
				try
				{
					CurrentFriendlyShooterId = iPlayer.ProfileId;
					wardrobeVoiceEvents.TryPlay(main, "FriendlyFire", 10f, 0.9f, urgent: true, null, bypassUrgentCooldown: true);
				}
				finally
				{
					CurrentFriendlyShooterId = currentFriendlyShooterId;
				}
			}
		}
	}

	private static void BeforeActiveHealthApplyDamage(ActiveHealthController __instance, EBodyPart bodyPart, float damage, DamageInfo damageInfo)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || __instance == null)
		{
			return;
		}
		Player player = __instance.Player;
		if (!(player == null) && player.IsYourPlayer && IsActiveBattleRaid(out var _, out var _))
		{
			if (wardrobeVoiceEvents.localApplyDamageDepth == 0)
			{
				wardrobeVoiceEvents.dmgPreCommonHp = __instance.GetBodyPartHealth(EBodyPart.Common).Current;
				wardrobeVoiceEvents.dmgPreChestHp = __instance.GetBodyPartHealth(EBodyPart.Chest).Current;
				wardrobeVoiceEvents.dmgPreHeadHp = __instance.GetBodyPartHealth(EBodyPart.Head).Current;
				wardrobeVoiceEvents.dmgPreDestroyedMask = GetDestroyedPartsMask(__instance, out var _);
				wardrobeVoiceEvents.dmgRawTotal = 0f;
				wardrobeVoiceEvents.dmgLastBodyPart = bodyPart;
				wardrobeVoiceEvents.dmgLastType = damageInfo.DamageType;
				wardrobeVoiceEvents.dmgPendingEffectKey = null;
				wardrobeVoiceEvents.dmgPendingEffectPriority = 0;
			}
			wardrobeVoiceEvents.localApplyDamageDepth++;
			wardrobeVoiceEvents.dmgRawTotal += Mathf.Max(0f, damage);
			wardrobeVoiceEvents.dmgLastBodyPart = bodyPart;
			wardrobeVoiceEvents.dmgLastType = damageInfo.DamageType;
		}
	}

	private static void AfterActiveHealthApplyDamage(ActiveHealthController __instance, EBodyPart bodyPart, float damage, DamageInfo damageInfo)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || __instance == null)
		{
			return;
		}
		Player player = __instance.Player;
		if (player == null || !player.IsYourPlayer || wardrobeVoiceEvents.localApplyDamageDepth <= 0)
		{
			return;
		}
		wardrobeVoiceEvents.localApplyDamageDepth--;
		if (wardrobeVoiceEvents.localApplyDamageDepth > 0)
		{
			return;
		}
		string text = wardrobeVoiceEvents.dmgPendingEffectKey;
		wardrobeVoiceEvents.dmgPendingEffectKey = null;
		wardrobeVoiceEvents.dmgPendingEffectPriority = 0;
		if (!wardrobeVoiceEvents.Enabled || !IsActiveBattleRaid(out var _, out var _) || !__instance.IsAlive)
		{
			return;
		}
		ValueStruct bodyPartHealth = __instance.GetBodyPartHealth(EBodyPart.Common);
		ValueStruct bodyPartHealth2 = __instance.GetBodyPartHealth(EBodyPart.Chest);
		ValueStruct bodyPartHealth3 = __instance.GetBodyPartHealth(EBodyPart.Head);
		float num = Mathf.Max(0f, wardrobeVoiceEvents.dmgPreCommonHp - bodyPartHealth.Current);
		float normalized = bodyPartHealth.Normalized;
		float normalized2 = bodyPartHealth2.Normalized;
		float normalized3 = bodyPartHealth3.Normalized;
		int destroyedCount;
		bool flag = (GetDestroyedPartsMask(__instance, out destroyedCount) & ~wardrobeVoiceEvents.dmgPreDestroyedMask) != 0;
		if (num < 1.5f && string.IsNullOrEmpty(text) && !flag)
		{
			return;
		}
		wardrobeVoiceEvents.lastCombatOrDamageTime = Time.unscaledTime;
		ETagStatus s = wardrobeVoiceEvents.lastHealthStatus;
		ETagStatus eTagStatus = (wardrobeVoiceEvents.lastHealthStatus = player.HealthStatus);
		bool flag2 = wardrobeVoiceEvents.dmgLastType.IsSelfInflicted() && wardrobeVoiceEvents.dmgLastType != EDamageType.Fall && wardrobeVoiceEvents.dmgLastType != EDamageType.Explosion && wardrobeVoiceEvents.dmgLastType != EDamageType.GrenadeFragment && wardrobeVoiceEvents.dmgLastType != EDamageType.Landmine && wardrobeVoiceEvents.dmgLastType != EDamageType.Sniper;
		wardrobeVoiceEvents.CheckArmorDepletion(player);
		GameWorld world2 = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		Gfl2InteractionEngine.Instance?.NotifyLocalPlayerDamaged(world2, player, num, normalized);
		FacialExpressionEngine.NotifyLocalPlayerDamaged(player, num, normalized, flag);
		bool flag3 = wardrobeVoiceEvents.dmgLastType == EDamageType.HeavyBleeding || wardrobeVoiceEvents.dmgLastType == EDamageType.LightBleeding;
		bool flag4 = ((bodyPartHealth.Maximum > 0f) ? (wardrobeVoiceEvents.dmgPreCommonHp / bodyPartHealth.Maximum) : normalized) > 0.35f && normalized <= 0.35f;
		bool flag5 = flag || flag4;
		if (flag3 && !flag5 && string.IsNullOrEmpty(text))
		{
			return;
		}
		if ((eTagStatus == ETagStatus.Dying || normalized <= 0.35f || (normalized2 <= 0.25f && bodyPartHealth2.Current < wardrobeVoiceEvents.dmgPreChestHp) || (normalized3 <= 0.3f && bodyPartHealth3.Current < wardrobeVoiceEvents.dmgPreHeadHp) || destroyedCount >= 3 || (num >= 110f && normalized <= 0.55f)) && (!flag3 || flag5))
		{
			if (Time.unscaledTime - wardrobeVoiceEvents.lastCriticalHurtVoiceAt > 1.2f && wardrobeVoiceEvents.TryPlay(player, "HurtNearDeath", 10f, 1f, urgent: true, "HurtHeavy"))
			{
				wardrobeVoiceEvents.lastCriticalHurtVoiceAt = Time.unscaledTime;
			}
			return;
		}
		switch (text)
		{
		case "LegBroken":
			if (wardrobeVoiceEvents.TryPlay(player, "LegBroken", 24f, 0.94f, urgent: true, "HurtHeavy"))
			{
				return;
			}
			break;
		case "HandBroken":
			if (wardrobeVoiceEvents.TryPlay(player, "HandBroken", 24f, 0.94f, urgent: true, "HurtHeavy"))
			{
				return;
			}
			break;
		case "HeavyBleeding":
			if (wardrobeVoiceEvents.TryPlay(player, "HeavyBleeding", 18f, 0.94f, urgent: true, "Bleeding"))
			{
				return;
			}
			break;
		}
		if ((eTagStatus == ETagStatus.BadlyInjured || normalized <= 0.62f || flag || num >= 50f || ((wardrobeVoiceEvents.dmgLastBodyPart == EBodyPart.Chest || wardrobeVoiceEvents.dmgLastBodyPart == EBodyPart.Head) && num >= 32f)) && (!flag3 || flag))
		{
			int num2 = HealthStatusRank(eTagStatus);
			bool urgent = (num2 >= 2 && num2 > HealthStatusRank(s)) || flag || num >= 50f;
			if (wardrobeVoiceEvents.TryPlay(player, "HurtHeavy", 10f, 0.94f, urgent, "OnBeingHurt", flag))
			{
				wardrobeVoiceEvents.lastCriticalHurtVoiceAt = Time.unscaledTime;
			}
		}
		else if ((!(text == "LightBleeding") || !wardrobeVoiceEvents.TryPlay(player, "LightBleeding", 22f, 0.78f, urgent: false, "Bleeding")) && !flag2 && num >= 2.5f)
		{
			wardrobeVoiceEvents.TryPlay(player, "OnBeingHurt", 4.8f, 0.58f, urgent: false, "HurtLight");
		}
	}

	private static int HealthStatusRank(ETagStatus s)
	{
		return s switch
		{
			ETagStatus.BadlyInjured => 2,
			ETagStatus.Dying => 3,
			_ => (s == ETagStatus.Injured) ? 1 : 0,
		};
	}

	private void CheckArmorDepletion(Player player)
	{
		try
		{
			InventoryEquipment inventoryEquipment = player.Inventory?.Equipment;
			if (inventoryEquipment == null)
			{
				return;
			}
			float lowestRatio = 2f;
			bool hasArmor = false;
			CheckArmorSlot(inventoryEquipment.GetSlot(EquipmentSlot.ArmorVest)?.ContainedItem, ref hasArmor, ref lowestRatio);
			CheckArmorSlot(inventoryEquipment.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem, ref hasArmor, ref lowestRatio);
			if (!hasArmor)
			{
				return;
			}
			if (lowestRatio <= 0.22f)
			{
				if (!armorWarningSentForCurrentLow)
				{
					armorWarningSentForCurrentLow = true;
					TryPlay(player, "NeedArmor", 55f, 0.68f, urgent: false, "NeedHelp");
				}
			}
			else if (lowestRatio > 0.35f)
			{
				armorWarningSentForCurrentLow = false;
			}
		}
		catch
		{
		}
	}

	private static void CheckArmorSlot(Item item, ref bool hasArmor, ref float lowestRatio)
	{
		if (item == null)
		{
			return;
		}
		ArmorComponent itemComponent = item.GetItemComponent<ArmorComponent>();
		if (itemComponent?.Repairable != null && itemComponent.Repairable.MaxDurability > 1f)
		{
			hasArmor = true;
			float num = itemComponent.Repairable.Durability / itemComponent.Repairable.MaxDurability;
			if (num < lowestRatio)
			{
				lowestRatio = num;
			}
		}
	}

	private static void AfterBeenKilledByAggressor(Player __instance, IPlayer aggressor, DamageInfo damageInfo, EBodyPart bodyPart, EDamageType lethalDamageType)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || __instance == null || !IsActiveBattleRaid(out var world, out var main) || (object)__instance == main)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		string equipment = __instance.PlayerBody?.Equipment?.Id.ToString();
		if (wardrobeVoiceEvents.owner.IsFriendlyActor(__instance.ProfileId, equipment, __instance))
		{
			wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
			int num = 0;
			Player player = null;
			float num2 = 1024f;
			List<IPlayer> registeredPlayers = world.RegisteredPlayers;
			if (registeredPlayers != null)
			{
				for (int i = 0; i < registeredPlayers.Count; i++)
				{
					Player player2 = registeredPlayers[i] as Player;
					if (!(player2 == null) && (object)player2 != main && (object)player2 != __instance && player2.HealthController != null && player2.HealthController.IsAlive && wardrobeVoiceEvents.owner.IsFriendlyActor(player2.ProfileId, player2.PlayerBody?.Equipment?.Id.ToString(), player2))
					{
						num++;
						float sqrMagnitude = (player2.Position - __instance.Position).sqrMagnitude;
						if (sqrMagnitude < num2)
						{
							num2 = sqrMagnitude;
							player = player2;
						}
					}
				}
			}
			Player player3 = aggressor as Player;
			bool flag = aggressor != null && !string.IsNullOrEmpty(aggressor.ProfileId) && aggressor.ProfileId != main.ProfileId && !wardrobeVoiceEvents.owner.IsFriendlyActor(aggressor.ProfileId, player3?.PlayerBody?.Equipment?.Id.ToString(), player3);
			if (aggressor != null && aggressor.ProfileId == main.ProfileId && wardrobeVoiceEvents.owner.AudioChoice(main)?.Character?.id == "gfl2.commandermale.cn29186")
			{
				wardrobeVoiceEvents.TryPlay(main, "TeamKill", 18f, 1f, urgent: true, "FriendlyFire");
				return;
			}
			if (flag && player != null && unscaledTime - wardrobeVoiceEvents.lastHostileKilledAllyBarkAt >= 28f)
			{
				wardrobeVoiceEvents.lastHostileKilledAllyBarkAt = unscaledTime;
				if (wardrobeVoiceEvents.owner.Audio != null && wardrobeVoiceEvents.owner.Audio.PlayCustomTrigger(player, "TeamKill", urgent: true))
				{
					return;
				}
			}
			if (num == 0)
			{
				wardrobeVoiceEvents.TryPlay(main, "Alone", 60f, 0.95f, urgent: true, "Mandown");
			}
			else
			{
				wardrobeVoiceEvents.TryPlay(main, "Mandown", 20f, 0.9f, urgent: true, "OnFriendlyDown");
			}
			return;
		}
		SquadInteractiveDirector.Instance?.NotifyEnemyKilledSupersede();
		if ((Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.TryHandleEnemyKilled(world, main, __instance, aggressor, bodyPart)) || aggressor == null || !(aggressor.ProfileId == main.ProfileId))
		{
			return;
		}
		wardrobeVoiceEvents.lastEnemyKillAt = unscaledTime;
		EchelonBanterEngine.NotifyCommanderKilledEnemyFallback(main, __instance);
		FacialExpressionEngine.NotifyEnemyKilled(main, isFriendlyKiller: true);
		wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
		while (wardrobeVoiceEvents.recentKillTimes.Count > 0 && unscaledTime - wardrobeVoiceEvents.recentKillTimes.Peek() > 14f)
		{
			wardrobeVoiceEvents.recentKillTimes.Dequeue();
		}
		wardrobeVoiceEvents.recentKillTimes.Enqueue(unscaledTime);
		if (lethalDamageType == EDamageType.Melee)
		{
			wardrobeVoiceEvents.TryPlay(main, "KnifeKill", 10f, 0.95f, urgent: false, "OnEnemyDown");
			return;
		}
		if (wardrobeVoiceEvents.recentKillTimes.Count >= 2)
		{
			if (wardrobeVoiceEvents.TryPlay(main, "OnGoodWork", 30f, 0.72f, urgent: false, "GoodWork"))
			{
				return;
			}
			if (wardrobeVoiceEvents.owner?.Audio != null && wardrobeVoiceEvents.owner.Audio.TryGetLocalSpeechRemaining(out var remaining) && remaining > 0.05f && remaining <= 3.8f)
			{
				wardrobeVoiceEvents.pendingStreakKey = "OnGoodWork";
				wardrobeVoiceEvents.pendingStreakFallback = "GoodWork";
				wardrobeVoiceEvents.pendingStreakFireAt = unscaledTime + remaining + 0.22f;
				wardrobeVoiceEvents.pendingStreakExpireAt = unscaledTime + remaining + 1.85f;
				return;
			}
		}
		float sqrMagnitude2 = (main.Position - __instance.Position).sqrMagnitude;
		bool flag2 = false;
		try
		{
			IHealthController healthController = main.HealthController;
			flag2 = healthController != null && (healthController.FindExistingEffect<IContusion>() != null || healthController.FindExistingEffect<IContusion>(EBodyPart.Head) != null);
		}
		catch
		{
		}
		if (((!flag2 && !(sqrMagnitude2 <= 20.25f)) || !wardrobeVoiceEvents.TryPlay(main, "Killederdeaf", 32f, flag2 ? 0.9f : 0.45f, urgent: false, "OnEnemyDown")) && (bodyPart != EBodyPart.Head || !(sqrMagnitude2 >= 1600f) || !wardrobeVoiceEvents.TryPlay(main, "OnGoodWork", 26f, 0.72f, urgent: false, "GoodWork")))
		{
			string primaryKey = ((__instance.Side == EPlayerSide.Savage) ? "ScavDown" : "OnEnemyDown");
			wardrobeVoiceEvents.TryPlay(main, primaryKey, 24f, 0.5f, urgent: false, "EnemyDown");
		}
	}

	private static void AfterItemFound(Player __instance, Item item)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && item != null && !(__instance == null) && __instance.IsYourPlayer && IsActiveBattleRaid(out var world, out var _) && wardrobeVoiceEvents.IsRaidSettled(3f) && (Gfl2InteractionEngine.Instance == null || !Gfl2InteractionEngine.Instance.TryHandleItemFound(world, __instance, item)))
		{
			if (item.GetItemComponent<KeyComponent>() != null)
			{
				wardrobeVoiceEvents.TryPlay(__instance, "LootKey", 65f, 0.45f, urgent: false, "LootGeneric");
			}
			else if (CurrencyUtil.IsCurrencyId(item.TemplateId))
			{
				wardrobeVoiceEvents.TryPlay(__instance, "LootMoney", 75f, 0.25f, urgent: false, "LootGeneric");
			}
			else if (item is Weapon)
			{
				wardrobeVoiceEvents.TryPlay(__instance, "LootWeapon", 68f, 0.3f, urgent: false, "LootGeneric");
			}
		}
	}

	private void PlayWeaponMalfunctionOrEmpty(Player main, Weapon weapon, bool fromSwitchToMalfunction)
	{
		switch ((weapon?.MalfState != null) ? weapon.MalfState.State : Weapon.EMalfunctionState.None)
		{
		case Weapon.EMalfunctionState.Misfire:
			FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: true);
			TryPlay(main, "OnWeaponMisfired", 10f, 0.95f, urgent: true, "OnWeaponJammed");
			break;
		default:
			FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: true);
			TryPlay(main, "OnWeaponJammed", 10f, 0.95f, urgent: true, "OnWeaponMisfired");
			break;
		case Weapon.EMalfunctionState.None:
			if (!fromSwitchToMalfunction)
			{
				if (weapon?.Repairable != null && weapon.Repairable.MaxDurability > 0.5f && weapon.Repairable.Durability <= 0.01f)
				{
					TryPlay(main, "WeaponBroken", 18f, 0.95f, urgent: true, "OnWeaponJammed");
				}
				else
				{
					TryPlay(main, "OnOutOfAmmo", 12f, 0.88f, urgent: false, "NeedAmmo");
				}
			}
			break;
		}
	}

	private static void AfterDryShot(Player.FirearmController __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && !(__instance == null) && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance)
		{
			wardrobeVoiceEvents.lastCombatOrDamageTime = Time.unscaledTime;
			wardrobeVoiceEvents.PlayWeaponMalfunctionOrEmpty(main, __instance.Item, fromSwitchToMalfunction: false);
		}
	}

	private static void AfterSwitchToMalfunction(Player.FirearmController.FirearmOperation __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && __instance != null && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance.Controller)
		{
			wardrobeVoiceEvents.lastCombatOrDamageTime = Time.unscaledTime;
			wardrobeVoiceEvents.PlayWeaponMalfunctionOrEmpty(main, __instance.Weapon ?? __instance.Controller?.Item, fromSwitchToMalfunction: true);
		}
	}

	private static void AfterReloadMagNotFound(Player.FirearmController __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && !(__instance == null) && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance)
		{
			wardrobeVoiceEvents.lastCombatOrDamageTime = Time.unscaledTime;
			wardrobeVoiceEvents.TryPlay(main, "NeedAmmo", 14f, 0.9f, urgent: false, "OnOutOfAmmo");
		}
	}

	private static void AfterGrenadeInit(Grenade __instance, string profileId)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents == null || !wardrobeVoiceEvents.Enabled || __instance == null || !IsActiveBattleRaid(out var world, out var _))
		{
			return;
		}
		Player player = null;
		if (!string.IsNullOrEmpty(profileId) && world?.RegisteredPlayers != null)
		{
			for (int i = 0; i < world.RegisteredPlayers.Count; i++)
			{
				Player player2 = world.RegisteredPlayers[i] as Player;
				if (player2 != null && player2.ProfileId == profileId)
				{
					player = player2;
					break;
				}
			}
		}
		bool flag = wardrobeVoiceEvents.IsProfileFriendlyThrower(profileId, player);
		float unscaledTime = Time.unscaledTime;
		wardrobeVoiceEvents.PruneAndSyncLiveGrenades(unscaledTime);
		Vector3 lastPos = ((__instance.transform != null) ? __instance.transform.position : ((player != null) ? player.Position : Vector3.zero));
		wardrobeVoiceEvents.liveGrenades.Add(new LiveGrenadeRecord
		{
			Instance = __instance,
			ThrowerProfileId = (profileId ?? ""),
			IsFriendly = flag,
			SpawnUnscaledTime = unscaledTime,
			DestroyedUnscaledTime = -1f,
			LastPos = lastPos
		});
		if (flag)
		{
			wardrobeVoiceEvents.lastFriendlyGrenadeIntentAt = unscaledTime;
			wardrobeVoiceEvents.lastFriendlyGrenadeOrigin = lastPos;
		}
	}

	private static void AfterGrenadeThrown(Player.BaseGrenadeHandsController __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && !(__instance == null) && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance)
		{
			float unscaledTime = Time.unscaledTime;
			wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
			NotifyFriendlyGrenadeThrown(main.ProfileId, main.Position);
			wardrobeVoiceEvents.TryPlay(main, "OnGrenade", 8f, 0.92f);
		}
	}

	private static void AfterReloadOperationStart(Player.FirearmController.FirearmOperation __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && __instance != null && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance.Controller)
		{
			float unscaledTime = Time.unscaledTime;
			if (!(unscaledTime - wardrobeVoiceEvents.lastReloadHookAt < 1.2f))
			{
				wardrobeVoiceEvents.lastReloadHookAt = unscaledTime;
				wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
				FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: false);
				wardrobeVoiceEvents.TryPlay(main, "OnWeaponReload", 36f, 0.36f);
			}
		}
	}

	private static void AfterReload(Player.FirearmController __instance)
	{
		WardrobeVoiceEvents wardrobeVoiceEvents = instance;
		if (wardrobeVoiceEvents != null && wardrobeVoiceEvents.Enabled && !(__instance == null) && IsActiveBattleRaid(out var _, out var main) && (object)main.HandsController == __instance && __instance.IsInReloadOperation())
		{
			float unscaledTime = Time.unscaledTime;
			if (!(unscaledTime - wardrobeVoiceEvents.lastReloadHookAt < 1.2f))
			{
				wardrobeVoiceEvents.lastReloadHookAt = unscaledTime;
				wardrobeVoiceEvents.lastCombatOrDamageTime = unscaledTime;
				FacialExpressionEngine.NotifyReloadOrMalfunction(main, isMalfunction: false);
				wardrobeVoiceEvents.TryPlay(main, "OnWeaponReload", 36f, 0.36f);
			}
		}
	}

	private void TryEmitEnemyMeleeChargeBark(object botDataObj)
	{
		if (!Enabled || botDataObj == null || owner?.Audio == null || !IsActiveBattleRaid(out var _, out var main) || !IsRaidSettled(1.5f))
		{
			return;
		}
		try
		{
			BotOwner botOwner = BotDataOwnerField?.GetValue(botDataObj) as BotOwner;
			Player player = botOwner?.GetPlayer;
			if (botOwner == null || player == null || (object)player == main || player.HealthController == null || !player.HealthController.IsAlive || botOwner.Memory?.GoalEnemy == null || owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player) || owner.AudioChoice(player) == null || (player.Position - main.Position).sqrMagnitude > 2304f)
			{
				return;
			}
			string key = player.ProfileId ?? player.GetInstanceID().ToString();
			float unscaledTime = Time.unscaledTime;
			if (!enemyMeleeChargeBarkUntil.TryGetValue(key, out var value) || !(unscaledTime < value))
			{
				enemyMeleeChargeBarkUntil[key] = unscaledTime + 14f;
				owner.Audio.Track(player);
				if (!owner.Audio.PlayCustomTrigger(player, "OnSwitchToMeleeWeapon", urgent: true))
				{
					owner.Audio.PlayStandardTrigger(player, EPhraseTrigger.OnFight, urgent: true);
				}
			}
		}
		catch
		{
		}
	}

	private static void AfterBotChangeToMelee(BotWeaponSelector __instance)
	{
		instance?.TryEmitEnemyMeleeChargeBark(__instance);
	}

	private static void AfterBotMeleeRunToEnemy(BotMeleeWeaponData __instance)
	{
		if (__instance != null && __instance.Running)
		{
			instance?.TryEmitEnemyMeleeChargeBark(__instance);
		}
	}

	public void Dispose()
	{
		hooks.UnpatchSelf();
		if (instance == this)
		{
			instance = null;
		}
		trackedWorld = null;
		lastHandsController = null;
		handsInitializedThisRaid = false;
		lastLocalFriendlyHitTime = -999f;
		lastLocalFriendlyFireAt = -999f;
		recentKillTimes.Clear();
		spottedProfileIds.Clear();
		announcedExfilPoints.Clear();
		escortFfCooldowns.Clear();
		recentFriendlyHitByLocal.Clear();
		enemyMeleeChargeBarkUntil.Clear();
		liveGrenades.Clear();
		lastFriendlyGrenadeIntentAt = -999f;
		localApplyDamageDepth = 0;
		dmgPendingEffectKey = null;
		dmgPendingEffectPriority = 0;
		pendingStreakKey = null;
		pendingStreakFallback = null;
		pendingStreakFireAt = 0f;
		pendingStreakExpireAt = 0f;
		raidStableSince = -1f;
		mixerMuteDetectedAt = -1f;
		warnedMutedMixer = false;
		warnedEmptyPhrasesBank = false;
		greetedThisRaid = false;
		greetAttempts = 0;
		nextGreetAttemptAt = 0f;
	}
}
