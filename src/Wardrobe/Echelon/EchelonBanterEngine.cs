using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class EchelonBanterEngine : IDisposable
{
	private struct ScheduledSpeech
	{
		public float FireTime;

		public EchelonMemberState Member;

		public Player DirectPlayer;

		public EPhraseTrigger Trigger;

		public string CustomTriggerKey;

		public string ExactClip;

		public bool CancelIfCombat;
	}

	private static EchelonBanterEngine active;

	private readonly DestroyerAppearance plugin;

	private readonly List<EchelonBanterScene> customScenes = new List<EchelonBanterScene>();

	private readonly List<ScheduledSpeech> queue = new List<ScheduledSpeech>(8);

	private readonly HashSet<string> playedDeployScenesThisRaid = new HashSet<string>(StringComparer.Ordinal);

	private float nextPeaceBanterTime;

	private float lastKillPraiseTime = -99f;

	private bool deployBanterTriggered;

	private bool raidStartedClockSynced;

	private float raidStartTime;

	private static readonly (string TeamName, string[] Slugs)[] IconicTeams = new(string, string[])[8]
	{
		("【战术编队·404小队】可露凯、米什缇、维克托、安朵丝、比悠卡同场集结，隐秘机动协同已激活！", new string[5] { "clukay", "mishty", "vector", "andoris", "biyoca" }),
		("【战术编队·艾莫号核心组】闪电、纳美西丝、克罗丽科、寇尔芙同场出击！", new string[7] { "groza", "ots14", "nemesis", "nemesisgnosis", "charolic", "colphne", "colphnedoppelgaenger" }),
		("【战术编队·前格里芬AR】莱娅、莱娜、利瓦、罗贝拉同场重聚，心智协同率突破上限！", new string[5] { "leva", "lenna", "lene", "robella", "soppo" }),
		("【战术编队·忤逆小队】威玛西娜、阿尔芭、妮基塔同场出击，重装火力压制全开！", new string[3] { "voymastina", "alva", "nikketa" }),
		("【战术编队·霜降小队】琼玖、托洛洛、塞布丽娜、夏克里同场集结！", new string[4] { "qiongjiu", "tololo", "sabrina", "sharkry" }),
		("【战术编队·糖猫咖啡馆】春田、玛绮朵、桑朵莱希、夏克里同场集结，优雅清场开始！", new string[4] { "springfield", "macqiato", "centaureissi", "sharkry" }),
		("【战术编队·季风乐队】绛雨、黛烟、朝晖、秋桦同场协奏，战术机动拉满！", new string[4] { "jiangyu", "daiyan", "zhaohui", "qiuhua" }),
		("【战术编队·北极狐治安组】索米、乌尔丽德、杜莎妮、波波沙、莫辛纳甘、纳甘同场出勤！", new string[6] { "suomi", "ullrid", "dusevnyj", "papasha", "mosinnagant", "nagant" })
	};

	internal EchelonBanterEngine(DestroyerAppearance owner)
	{
		plugin = owner;
		active = this;
		LoadOptionalManifest();
	}

	private static bool HasInteractionV2Active()
	{
		return Gfl2InteractionEngine.Instance?.IsReady ?? false;
	}

	private void LoadOptionalManifest()
	{
		try
		{
			string path = Path.Combine(Path.GetDirectoryName(plugin.Info.Location) ?? "", "Audio", "echelon-banter.json");
			if (!File.Exists(path))
			{
				return;
			}
			EchelonBanterManifest echelonBanterManifest = JsonConvert.DeserializeObject<EchelonBanterManifest>(File.ReadAllText(path));
			if (echelonBanterManifest?.scenes != null)
			{
				customScenes.AddRange(echelonBanterManifest.scenes.Where((EchelonBanterScene s) => s != null && s.lines != null && s.lines.Length != 0));
				Plugin.Log?.LogInfo("[GFL2-Echelon] Loaded " + customScenes.Count + " custom multi-character banter scenes.");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Echelon] Optional echelon-banter.json parse warning: " + ex.Message);
		}
	}

	internal void ResetRaid()
	{
		queue.Clear();
		playedDeployScenesThisRaid.Clear();
		deployBanterTriggered = false;
		raidStartedClockSynced = false;
		raidStartTime = Time.time;
		nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(42f, 70f);
	}

	internal void NotifyDollDeployed(EchelonMemberState member)
	{
		if (member != null && !deployBanterTriggered)
		{
			deployBanterTriggered = true;
			raidStartTime = Time.time;
			nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(48f, 78f);
		}
	}

	internal void Tick(Player mainPlayer)
	{
		if (EchelonRuntime.ActiveMembers.Count == 0 || mainPlayer == null)
		{
			queue.Clear();
			return;
		}
		float time = Time.time;
		if (Singleton<AbstractGame>.Instantiated && !(Singleton<AbstractGame>.Instance == null) && Singleton<AbstractGame>.Instance.Status != GameStatus.Started)
		{
			return;
		}
		if (deployBanterTriggered && !raidStartedClockSynced)
		{
			raidStartedClockSynced = true;
			raidStartTime = time;
			nextPeaceBanterTime = Mathf.Max(nextPeaceBanterTime, time + UnityEngine.Random.Range(42f, 68f));
		}
		bool flag = HasInteractionV2Active();
		bool flag2 = flag && Gfl2InteractionEngine.Instance.IsSequencePlaying;
		if (deployBanterTriggered && raidStartedClockSynced && playedDeployScenesThisRaid.Count == 0 && time - raidStartTime >= 3.8f && WardrobeVoiceEvents.HasDeploymentGreetingCompleted)
		{
			playedDeployScenesThisRaid.Add("__deploy_done__");
			CheckIconicTeamSynergy();
			bool flag3 = flag && (Gfl2InteractionEngine.Instance?.HandledDeploymentThisRaid ?? false);
			if (!flag2 && !flag3 && !IsAnySquadMemberInCloseCombat() && (plugin?.Audio == null || !plugin.Audio.IsAnyFriendlySpeakingRightNow) && !TryScheduleCustomScene("deploy"))
			{
				ScheduleDefaultDeployRollCall();
			}
		}
		bool flag4 = IsAnySquadMemberInCombat();
		for (int num = queue.Count - 1; num >= 0; num--)
		{
			ScheduledSpeech scheduledSpeech = queue[num];
			if (scheduledSpeech.CancelIfCombat && (flag4 || flag2))
			{
				queue.RemoveAt(num);
			}
			else if (time >= scheduledSpeech.FireTime)
			{
				queue.RemoveAt(num);
				if (scheduledSpeech.DirectPlayer != null)
				{
					SpeakDirectPlayer(scheduledSpeech.DirectPlayer, scheduledSpeech.Trigger);
				}
				else
				{
					SpeakImmediate(scheduledSpeech.Member, scheduledSpeech.Trigger, scheduledSpeech.CustomTriggerKey, scheduledSpeech.ExactClip);
				}
			}
		}
		if (time >= nextPeaceBanterTime)
		{
			nextPeaceBanterTime = time + UnityEngine.Random.Range(85f, 125f);
			float num2 = Time.unscaledTime - (Gfl2InteractionEngine.Instance?.LastScenePlayedAt ?? (-999f));
			if (!flag4 && queue.Count == 0 && !flag2 && num2 >= 75f && !TryScheduleCustomScene("peace"))
			{
				ScheduleDefaultPeaceCheckIn(mainPlayer);
			}
		}
	}

	internal void PlayDollAcknowledge(EchelonMemberState member, EPhraseTrigger trigger)
	{
		if (member != null && member.IsAlive)
		{
			queue.RemoveAll((ScheduledSpeech q) => q.CancelIfCombat);
			SpeakImmediate(member, trigger, null, null);
		}
	}

	private void CheckIconicTeamSynergy()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (EchelonMemberState activeMember in EchelonRuntime.ActiveMembers)
		{
			if (activeMember != null && !string.IsNullOrEmpty(activeMember.CharacterSlug))
			{
				hashSet.Add(activeMember.CharacterSlug);
			}
		}
		WardrobeChoice wardrobeChoice = ((!plugin.AppearanceEnabled) ? null : plugin.Catalog?.FindPlayable(plugin.ChoiceId));
		if (wardrobeChoice != null && wardrobeChoice.Character?.id != null)
		{
			string[] array = wardrobeChoice.Character.id.Split('.');
			if (array.Length >= 2)
			{
				hashSet.Add(array[1]);
			}
		}
		(string, string[])[] iconicTeams = IconicTeams;
		for (int i = 0; i < iconicTeams.Length; i++)
		{
			(string, string[]) tuple = iconicTeams[i];
			int num = 0;
			for (int j = 0; j < tuple.Item2.Length; j++)
			{
				if (hashSet.Contains(tuple.Item2[j]))
				{
					num++;
				}
			}
			if (num >= 2)
			{
				EchelonRaidManager.NotificationManagerClass_Notify(tuple.Item1);
				break;
			}
		}
	}

	private void ScheduleDefaultDeployRollCall()
	{
		List<EchelonMemberState> list = EchelonRuntime.ActiveMembers.Where((EchelonMemberState m) => m?.IsAlive ?? false).ToList();
		if (list.Count != 0)
		{
			float num = 0.6f;
			queue.Add(new ScheduledSpeech
			{
				FireTime = Time.time + num,
				Member = list[0],
				Trigger = EPhraseTrigger.Ready,
				CancelIfCombat = false
			});
			if (list.Count >= 2)
			{
				queue.Add(new ScheduledSpeech
				{
					FireTime = Time.time + num + 2.4f,
					Member = list[1],
					Trigger = EPhraseTrigger.Roger,
					CancelIfCombat = false
				});
			}
		}
	}

	private void ScheduleDefaultPeaceCheckIn(Player mainPlayer)
	{
		List<EchelonMemberState> list = EchelonRuntime.ActiveMembers.Where((EchelonMemberState m) => m != null && m.IsAlive && m.Player != null && (mainPlayer == null || (m.Player.Position - mainPlayer.Position).sqrMagnitude <= 1024f)).ToList();
		if (list.Count == 0)
		{
			return;
		}
		if (list.Count == 1)
		{
			if (!(mainPlayer == null) && mainPlayer.HealthController != null && mainPlayer.HealthController.IsAlive)
			{
				if (UnityEngine.Random.value < 0.55f)
				{
					queue.Add(new ScheduledSpeech
					{
						FireTime = Time.time + 0.15f,
						DirectPlayer = mainPlayer,
						Trigger = ((UnityEngine.Random.value < 0.5f) ? EPhraseTrigger.Clear : EPhraseTrigger.Ready),
						CancelIfCombat = true
					});
					queue.Add(new ScheduledSpeech
					{
						FireTime = Time.time + 2.25f,
						Member = list[0],
						Trigger = ((UnityEngine.Random.value < 0.5f) ? EPhraseTrigger.Roger : EPhraseTrigger.Covering),
						CancelIfCombat = true
					});
				}
				else
				{
					queue.Add(new ScheduledSpeech
					{
						FireTime = Time.time + 0.15f,
						Member = list[0],
						Trigger = EPhraseTrigger.Clear,
						CancelIfCombat = true
					});
					queue.Add(new ScheduledSpeech
					{
						FireTime = Time.time + 2.25f,
						DirectPlayer = mainPlayer,
						Trigger = ((UnityEngine.Random.value < 0.5f) ? EPhraseTrigger.Roger : EPhraseTrigger.GoodWork),
						CancelIfCombat = true
					});
				}
			}
		}
		else
		{
			int num = UnityEngine.Random.Range(0, list.Count);
			int index = (num + 1 + UnityEngine.Random.Range(0, list.Count - 1)) % list.Count;
			queue.Add(new ScheduledSpeech
			{
				FireTime = Time.time + 0.15f,
				Member = list[num],
				Trigger = ((UnityEngine.Random.value < 0.6f) ? EPhraseTrigger.Clear : EPhraseTrigger.Ready),
				CancelIfCombat = true
			});
			queue.Add(new ScheduledSpeech
			{
				FireTime = Time.time + 2.35f,
				Member = list[index],
				Trigger = ((UnityEngine.Random.value < 0.5f) ? EPhraseTrigger.Roger : EPhraseTrigger.Covering),
				CancelIfCombat = true
			});
		}
	}

	internal static bool TryTriggerInteractivePairCheckIn(Player mainPlayer, Player initiator)
	{
		EchelonBanterEngine echelonBanterEngine = active;
		if (echelonBanterEngine == null || mainPlayer == null || echelonBanterEngine.queue.Count > 0 || IsAnySquadMemberInCombat())
		{
			return false;
		}
		if (echelonBanterEngine.plugin?.Audio != null && echelonBanterEngine.plugin.Audio.IsAnyFriendlySpeakingRightNow)
		{
			return false;
		}
		echelonBanterEngine.ScheduleDefaultPeaceCheckIn(mainPlayer);
		if (echelonBanterEngine.queue.Count > 0)
		{
			echelonBanterEngine.nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(42f, 65f);
			return true;
		}
		return false;
	}

	private void SpeakDirectPlayer(Player player, EPhraseTrigger trigger)
	{
		try
		{
			if (!(player == null) && player.HealthController != null && player.HealthController.IsAlive)
			{
				plugin?.Audio?.PlayStandardTrigger(player, trigger);
			}
		}
		catch
		{
		}
	}

	private bool TryScheduleCustomScene(string occasion)
	{
		if (customScenes.Count == 0)
		{
			return false;
		}
		Dictionary<string, EchelonMemberState> dictionary = new Dictionary<string, EchelonMemberState>(StringComparer.OrdinalIgnoreCase);
		foreach (EchelonMemberState activeMember in EchelonRuntime.ActiveMembers)
		{
			if (activeMember != null && activeMember.IsAlive && !string.IsNullOrEmpty(activeMember.CharacterSlug) && !dictionary.ContainsKey(activeMember.CharacterSlug))
			{
				dictionary[activeMember.CharacterSlug] = activeMember;
			}
		}
		List<EchelonBanterScene> list = new List<EchelonBanterScene>();
		for (int i = 0; i < customScenes.Count; i++)
		{
			EchelonBanterScene echelonBanterScene = customScenes[i];
			if (!string.Equals(echelonBanterScene.occasion, occasion, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			bool flag = true;
			if (echelonBanterScene.requiredDolls != null)
			{
				for (int j = 0; j < echelonBanterScene.requiredDolls.Length; j++)
				{
					if (!dictionary.ContainsKey(echelonBanterScene.requiredDolls[j]))
					{
						flag = false;
						break;
					}
				}
			}
			if (flag)
			{
				list.Add(echelonBanterScene);
			}
		}
		if (list.Count == 0)
		{
			return false;
		}
		EchelonBanterScene echelonBanterScene2 = list[UnityEngine.Random.Range(0, list.Count)];
		float num = Time.time + 0.35f;
		for (int k = 0; k < echelonBanterScene2.lines.Length; k++)
		{
			EchelonBanterLine echelonBanterLine = echelonBanterScene2.lines[k];
			if (dictionary.TryGetValue(echelonBanterLine.speakerSlug ?? "", out var value))
			{
				if (!Enum.TryParse<EPhraseTrigger>(echelonBanterLine.trigger ?? "OnMutter", ignoreCase: true, out var result))
				{
					result = EPhraseTrigger.OnMutter;
				}
				if (k > 0)
				{
					num += Mathf.Clamp(echelonBanterLine.delayAfterPrev, 0.8f, 6f);
				}
				queue.Add(new ScheduledSpeech
				{
					FireTime = num,
					Member = value,
					Trigger = result,
					CustomTriggerKey = echelonBanterLine.customTriggerKey,
					ExactClip = echelonBanterLine.exactClip,
					CancelIfCombat = (occasion != "kill")
				});
			}
		}
		return queue.Count > 0;
	}

	private static bool IsAnySquadMemberInCloseCombat(float maxDist = 22f)
	{
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		for (int i = 0; i < activeMembers.Count; i++)
		{
			BotOwner botOwner = activeMembers[i]?.BotOwner;
			if (botOwner?.Memory != null)
			{
				if (botOwner.Memory.IsUnderFire)
				{
					return true;
				}
				if (botOwner.Memory.HaveEnemy && botOwner.Memory.GoalEnemy != null && botOwner.Memory.GoalEnemy.Distance <= maxDist)
				{
					return true;
				}
			}
		}
		return false;
	}

	private static bool IsAnySquadMemberInCombat()
	{
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		for (int i = 0; i < activeMembers.Count; i++)
		{
			BotOwner botOwner = activeMembers[i]?.BotOwner;
			if (botOwner?.Memory != null && (botOwner.Memory.HaveEnemy || botOwner.Memory.IsUnderFire))
			{
				return true;
			}
		}
		return false;
	}

	private void SpeakImmediate(EchelonMemberState member, EPhraseTrigger trigger, string customKey, string exactClip)
	{
		try
		{
			if (member == null || !member.IsAlive || member.Player?.Speaker == null)
			{
				return;
			}
			if (!string.IsNullOrEmpty(exactClip) && plugin?.Audio != null)
			{
				plugin.Audio.PlayExactRelativeClip(member.Player, exactClip, urgent: false, out var _);
				return;
			}
			if (!string.IsNullOrEmpty(customKey) && plugin?.Audio != null)
			{
				plugin.Audio.PlayCustomTrigger(member.Player, customKey);
				return;
			}
			bool explicitEscortScriptedSay = CharacterAudio.ExplicitEscortScriptedSay;
			try
			{
				CharacterAudio.ExplicitEscortScriptedSay = true;
				member.Player.Say(trigger, demand: true, 0f, (ETagStatus)0, 100, aggressive: true);
			}
			finally
			{
				CharacterAudio.ExplicitEscortScriptedSay = explicitEscortScriptedSay;
			}
		}
		catch
		{
		}
	}

	internal static void NotifyCommanderKilledEnemyFallback(Player main, Player victim)
	{
		try
		{
			EchelonBanterEngine echelonBanterEngine = active;
			if (echelonBanterEngine == null || victim == null || main == null || EchelonRuntime.ActiveMembers.Count == 0 || (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) || (SquadInteractiveDirector.Instance != null && SquadInteractiveDirector.Instance.HasPendingRelays) || (echelonBanterEngine.plugin?.Audio != null && echelonBanterEngine.plugin.Audio.IsAnyFriendlySpeakingRightNow) || EchelonRuntime.IsProtectedFriendly(victim))
			{
				return;
			}
			float time = Time.time;
			if (time - echelonBanterEngine.lastKillPraiseTime < 34f)
			{
				return;
			}
			EchelonMemberState echelonMemberState = null;
			float num = 36f;
			foreach (EchelonMemberState activeMember in EchelonRuntime.ActiveMembers)
			{
				if (activeMember != null && activeMember.IsAlive && !(activeMember.Player == null))
				{
					float num2 = Vector3.Distance(activeMember.Player.Position, main.Position);
					if (num2 < num)
					{
						num = num2;
						echelonMemberState = activeMember;
					}
				}
			}
			if (echelonMemberState != null && UnityEngine.Random.value < 0.38f)
			{
				echelonBanterEngine.lastKillPraiseTime = time;
				echelonBanterEngine.queue.Add(new ScheduledSpeech
				{
					FireTime = time + UnityEngine.Random.Range(0.45f, 0.95f),
					Member = echelonMemberState,
					Trigger = ((UnityEngine.Random.value < 0.55f) ? EPhraseTrigger.GoodWork : EPhraseTrigger.EnemyDown),
					CancelIfCombat = false
				});
			}
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		queue.Clear();
		if (active == this)
		{
			active = null;
		}
	}
}
