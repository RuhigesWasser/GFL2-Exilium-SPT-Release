using System;
using System.Collections.Generic;
using System.IO;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class SquadInteractiveDirector : IDisposable
{
	[Serializable]
	internal sealed class DualTierPool
	{
		public string[] low;

		public string[] high;
	}

	[Serializable]
	internal sealed class TacticalInteractionManifest
	{
		public int version = 1;

		public string commander_id = "gfl2.commandermale.cn29186";

		public Dictionary<string, string[]> cmdr_command_calls;

		public Dictionary<string, string[]> cmdr_reverse_replies;

		public Dictionary<string, Dictionary<string, DualTierPool>> doll_command_replies;

		public Dictionary<string, Dictionary<string, string[]>> doll_wingman_chimes;

		public Dictionary<string, Dictionary<string, DualTierPool>> doll_companion_reactions;

		public Dictionary<string, Dictionary<string, string[]>> doll_map_briefing_replies;
	}

	private sealed class ShuffledDeck
	{
		public int[] Order;

		public int Cursor;
	}

	private sealed class QueuedRelay
	{
		public int Generation;

		public bool IsCommandReply;

		public bool CancelOnCombat;

		public bool Urgent;

		public float FireAt;

		public Player Actor;

		public string ExpectedCharId;

		public string ExactWav;

		public EPhraseTrigger FallbackTrigger;

		public string SceneLabel;

		public QueuedRelay FollowUpWingman;
	}

	private readonly DestroyerAppearance owner;

	private TacticalInteractionManifest manifest;

	private readonly Dictionary<string, ShuffledDeck> decks = new Dictionary<string, ShuffledDeck>(StringComparer.Ordinal);

	private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

	private readonly List<QueuedRelay> pendingRelays = new List<QueuedRelay>(6);

	private int commandGeneration;

	private float lastCommandIssuedAt = -999f;

	private string lastCommandKey = "";

	private float lastWingmanChimeAt = -999f;

	private string lastPrimaryResponderCid = "";

	private string lastWingmanResponderCid = "";

	private QueuedRelay lastSpokenReply;

	private float lastSpokenReplyAt = -999f;

	private EPhraseTrigger awaitingCommandPhrase;

	private int awaitingCmdrClipGen = -1;

	private float awaitingCmdrClipSince = -999f;

	private Vector3 lastMovedAnchor;

	private float stationarySince = -1f;

	private int idleWatchCountThisRaid;

	private float lastCombatAt = -999f;

	private static readonly (string Key, string Cat, string Badge, string Title)[] CmdrCommandAuditionMeta = new(string, string, string, string)[6]
	{
		("Order_FollowHoldFire", "daily", "号令·隐蔽", "小队号令 · 随行隐蔽停火"),
		("Order_MoveToPoint", "daily", "号令·机动", "小队号令 · 前往指定战位"),
		("Order_HoldPosition", "daily", "号令·驻守", "小队号令 · 原地警戒驻守"),
		("Order_EmergencyRegroup", "daily", "号令·集结", "小队号令 · 紧急回撤重整"),
		("Order_FollowFire", "combat", "号令·迎敌", "小队号令 · 随行自由开火"),
		("Order_PushAssault", "combat", "号令·强攻", "小队号令 · 全员突击推进")
	};

	private static readonly (string Key, string Cat, string Badge, string Title)[] CmdrReverseAuditionMeta = new(string, string, string, string)[5]
	{
		("Ack_DollReload", "solo", "回应·掩护", "随行回应 · 掩护人形换弹"),
		("Ack_DollHealOrHurt", "solo", "回应·关切", "随行回应 · 关切人形负伤包扎"),
		("Apology_FriendlyFire", "solo", "回应·致歉", "随行回应 · 战地擦伤致歉"),
		("Ack_BagClose", "solo", "回应·行囊", "随行回应 · 整理协战背包致谢"),
		("Praise_DollRescueSave", "rescue", "救主嘉奖", "互救回应 · 嘉奖人形舍身救护")
	};

	private static readonly (string Key, string Cat, string LowBadge, string HighBadge, string Title)[] DollCommandAuditionMeta = new(string, string, string, string, string)[19]
	{
		("Order_FollowHoldFire", "daily", "应答·隐蔽", "铭契·隐蔽", "响应号令 · 随行隐蔽停火"),
		("Order_MoveToPoint", "daily", "应答·机动", "铭契·机动", "响应号令 · 前往指定战位"),
		("Order_HoldPosition", "daily", "应答·驻守", "铭契·驻守", "响应号令 · 原地驻守架枪"),
		("Order_EmergencyRegroup", "daily", "应答·集结", "铭契·集结", "响应号令 · 紧急回撤靠拢"),
		("Cmd_GreetingOrReady", "daily", "应答·待命", "铭契·待命", "响应点名 · 整装就绪待命"),
		("Cmd_CalloutClear", "daily", "应答·肃清", "铭契·肃清", "响应通报 · 确认区域安全"),
		("Cmd_DoorAction", "daily", "应答·破门", "铭契·破门", "响应指令 · 协同开门警戒"),
		("Cmd_GoodWork", "daily", "应答·嘉奖", "铭契·嘉奖", "回应称赞 · 默契致意"),
		("Cmd_ThankYou", "daily", "应答·回礼", "铭契·回礼", "回应致谢 · 同伴回礼"),
		("Cmd_NegativeOrBad", "daily", "应答·重整", "铭契·重整", "回应受挫 · 安抚重整态势"),
		("Order_FollowFire", "combat", "应答·迎敌", "铭契·迎敌", "响应号令 · 随行自由开火"),
		("Order_PushAssault", "combat", "应答·强攻", "铭契·强攻", "响应号令 · 全力突击推进"),
		("Cmd_CoverMe", "combat", "应答·掩护", "铭契·掩护", "响应呼叫 · 提供火力掩护"),
		("Cmd_Covering", "combat", "应答·推进", "铭契·推进", "响应架枪 · 借火力掩护机动"),
		("Cmd_CalloutEnemy", "combat", "应答·索敌", "铭契·索敌", "响应报点 · 锁定敌军方位"),
		("Cmd_CalloutSniper", "combat", "应答·防狙", "铭契·防狙", "响应示警 · 规避高处狙击"),
		("Cmd_NeedHelp", "combat", "应答·驰援", "铭契·驰援", "响应求援 · 火速驰援解围"),
		("Cmd_NeedSupply", "combat", "应答·补给", "铭契·补给", "响应呼叫 · 分摊弹药与医疗"),
		("Cmd_LootCover", "loot", "应答·搜护", "铭契·搜护", "响应搜刮 · 打扫战场警戒掩护")
	};

	private static readonly (string Key, string MapName)[] DollMapBriefingAuditionMeta = new(string, string)[10]
	{
		("Map_GroundZero", "中心区"),
		("Map_Factory", "工厂"),
		("Map_Customs", "海关"),
		("Map_Woods", "森林"),
		("Map_Shoreline", "海岸线"),
		("Map_Interchange", "立交桥"),
		("Map_Reserve", "储备站"),
		("Map_Lighthouse", "灯塔"),
		("Map_Streets", "塔科夫街区"),
		("Map_Labs", "实验室")
	};

	private static readonly (string Key, string LowBadge, string HighBadge, string Title)[] DollCompanionAuditionMeta = new(string, string, string, string)[27]
	{
		("Bag_Open", "背包开启", "铭契·开包", "开启随行背包交互"),
		("Bag_Close", "背包合拢", "铭契·收包", "合上随行背包致意"),
		("Idle_LookoutWatch", "驻足放哨", "铭契·守望", "整理行囊期间警戒守望"),
		("Protect_Commander", "护主迎敌", "铭契·护主", "指挥官遇袭舍身反击"),
		("FriendlyFire_Apology", "误伤体谅", "铭契·体谅", "回应指挥官擦伤致歉"),
		("Cmdr_Reload", "随行架枪", "铭契·架枪", "掩护指挥官更换弹匣"),
		("Cmdr_JamOrEmpty", "排障急援", "铭契·急援", "指挥官卡壳断弹支援"),
		("Cmdr_LowMag", "余弹提醒", "铭契·提醒", "提醒指挥官留意余弹"),
		("Cmdr_GrenadeThrow", "投雷跟进", "铭契·跟进", "配合指挥官投雷突击"),
		("Cmdr_SpotThreat", "强敌警戒", "铭契·警戒", "响应首领与装甲威胁预警"),
		("Cmdr_MeleeSwitch", "拔刀互动", "铭契·白刃", "回应指挥官切换近战武器"),
		("Cmdr_KillHighlight", "高光喝彩", "铭契·喝彩", "盛赞连杀与超远精准爆头"),
		("Cmdr_HurtOrTrauma", "重伤关切", "铭契·心疼", "指挥官负伤焦急护卫"),
		("Cmdr_StartHeal", "包扎守卫", "铭契·看护", "守卫指挥官战地急救"),
		("Cmdr_ArmorBroken", "碎甲提醒", "铭契·护甲", "提醒指挥官护甲损毁"),
		("Cmdr_StatusTired", "疲惫关怀", "铭契·体贴", "关切脱水透支与失温状态"),
		("Cmdr_Overweight", "负重分担", "铭契·分担", "主动分担超重行军物资"),
		("Cmdr_ClutchSurvival", "绝境庆幸", "铭契·余生", "濒死幸存劫后余生感言"),
		("Cmdr_MapBriefing", "简报接话", "铭契·出征", "回应指挥官战区开局简报"),
		("Cmdr_WeatherRainFog", "风雨同行", "铭契·风雨", "暴雨浓雾天气并肩行军"),
		("Cmdr_NightNvg", "夜视潜行", "铭契·夜行", "开启夜视仪暗夜同行"),
		("Cmdr_LootGold", "出金同喜", "铭契·出金", "庆祝搜获高价值大金物资"),
		("Cmdr_LootTech", "军工电子", "铭契·电子", "搜获精密电子元件接话"),
		("Cmdr_LootMed", "医疗物资", "铭契·医药", "搜获高阶急救器材接话"),
		("Cmdr_LootFoodBooze", "搜获饮食", "铭契·投喂", "搜获零食咖啡与佳酿接话"),
		("Cmdr_EmptyBox3x", "空箱安慰", "铭契·哄劝", "安慰连开空箱手气不佳"),
		("Cmdr_ExfilFinal5s", "撤离读秒", "铭契·归航", "撤离最后五秒平安归途")
	};

	private static readonly (string Key, string Badge, string Title)[] DollWingmanAuditionMeta = new(string, string, string)[6]
	{
		("Assault", "副手·突击", "双人帮腔 · 突击压制附议"),
		("Defense", "副手·驻防", "双人帮腔 · 阵地驻守附议"),
		("Movement", "副手·机动", "双人帮腔 · 队形机动附议"),
		("Stealth", "副手·潜行", "双人帮腔 · 静默潜行附议"),
		("Cover", "副手·架枪", "双人帮腔 · 交叉掩护附议"),
		("QuickAck", "副手·复诵", "双人帮腔 · 简短收到确认")
	};

	internal static SquadInteractiveDirector Instance { get; private set; }

	internal bool HasDedicatedManifest => manifest != null;

	internal bool HasPendingRelays => pendingRelays.Count > 0;

	internal SquadInteractiveDirector(DestroyerAppearance plugin, string pluginDirectory)
	{
		owner = plugin;
		Instance = this;
		LoadManifest(Path.Combine(pluginDirectory, "Audio", "interactions-tactical.json"));
	}

	private void LoadManifest(string path)
	{
		if (!File.Exists(path))
		{
			Plugin.Log?.LogInfo("[GFL2-TacticalVoice] Optional interactions-tactical.json not present yet; running with built-in voice-bank relay fallback.");
			return;
		}
		try
		{
			manifest = JsonConvert.DeserializeObject<TacticalInteractionManifest>(File.ReadAllText(path));
			int valueOrDefault = (manifest?.cmdr_command_calls?.Count).GetValueOrDefault();
			int valueOrDefault2 = (manifest?.doll_command_replies?.Count).GetValueOrDefault();
			int valueOrDefault3 = (manifest?.doll_companion_reactions?.Count).GetValueOrDefault();
			Plugin.Log?.LogInfo("[GFL2-TacticalVoice] Loaded interactions-tactical.json (v" + (manifest?.version ?? 1) + ", cmdrCalls=" + valueOrDefault + ", dollCmdReplies=" + valueOrDefault2 + ", dollCompanion=" + valueOrDefault3 + ").");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-TacticalVoice] Failed to parse interactions-tactical.json: " + ex.Message);
		}
	}

	internal void ResetRaidState()
	{
		pendingRelays.Clear();
		cooldowns.Clear();
		commandGeneration = 0;
		lastCommandIssuedAt = -999f;
		lastCommandKey = "";
		lastWingmanChimeAt = -999f;
		lastPrimaryResponderCid = "";
		lastWingmanResponderCid = "";
		lastSpokenReply = null;
		lastSpokenReplyAt = -999f;
		awaitingCommandPhrase = EPhraseTrigger.None;
		awaitingCmdrClipGen = -1;
		awaitingCmdrClipSince = -999f;
		lastMovedAnchor = Vector3.zero;
		stationarySince = -1f;
		idleWatchCountThisRaid = 0;
		lastCombatAt = -999f;
	}

	internal void NotifyCombatActivity()
	{
		lastCombatAt = Time.unscaledTime;
		for (int num = pendingRelays.Count - 1; num >= 0; num--)
		{
			if (pendingRelays[num].CancelOnCombat)
			{
				pendingRelays.RemoveAt(num);
			}
		}
	}

	internal void NotifyEnemyKilledSupersede()
	{
		for (int num = pendingRelays.Count - 1; num >= 0; num--)
		{
			QueuedRelay queuedRelay = pendingRelays[num];
			string text = queuedRelay.SceneLabel ?? "";
			if (text.IndexOf("CalloutEnemy", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("CalloutSniper", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("SpotThreat", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Cmdr_Reload", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Cmdr_LowMag", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Cmdr_GrenadeThrow", StringComparison.OrdinalIgnoreCase) >= 0 || (!queuedRelay.IsCommandReply && !queuedRelay.Urgent))
			{
				pendingRelays.RemoveAt(num);
			}
		}
	}

	public void Dispose()
	{
		pendingRelays.Clear();
		cooldowns.Clear();
		if (Instance == this)
		{
			Instance = null;
		}
	}

	internal void Tick(GameWorld world, Player main, bool isRaidSettled)
	{
		if (world == null || main == null || owner?.Audio == null || !isRaidSettled)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		if (pendingRelays.Count > 0)
		{
			bool flag = Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying;
			for (int i = 0; i < pendingRelays.Count; i++)
			{
				QueuedRelay queuedRelay = pendingRelays[i];
				if (unscaledTime < queuedRelay.FireAt)
				{
					continue;
				}
				if (queuedRelay.IsCommandReply && (queuedRelay.Generation != commandGeneration || queuedRelay.Generation == awaitingCmdrClipGen))
				{
					pendingRelays.RemoveAt(i);
					i--;
					continue;
				}
				if (flag)
				{
					if (queuedRelay.IsCommandReply && unscaledTime - queuedRelay.FireAt > 3.5f)
					{
						pendingRelays.RemoveAt(i);
						i--;
					}
					continue;
				}
				if (!CanRelay(queuedRelay.Actor) || (queuedRelay.IsCommandReply && !CanRelay(main)))
				{
					pendingRelays.RemoveAt(i);
					i--;
					continue;
				}
				if (!queuedRelay.Urgent && owner.Audio.TryGetLocalSpeechRemaining(out var remaining) && remaining > 0.08f && (object)queuedRelay.Actor != main)
				{
					queuedRelay.FireAt = unscaledTime + Mathf.Min(remaining + 0.18f, 2.2f);
					continue;
				}
				pendingRelays.RemoveAt(i);
				float num = ExecuteRelay(queuedRelay);
				if (num > 0.05f && queuedRelay.IsCommandReply && !string.IsNullOrEmpty(queuedRelay.ExactWav) && queuedRelay.SceneLabel != null && queuedRelay.SceneLabel.StartsWith("Tactical:Reply:", StringComparison.Ordinal))
				{
					lastSpokenReply = queuedRelay;
					lastSpokenReplyAt = unscaledTime;
				}
				if (num > 0.05f && queuedRelay.FollowUpWingman != null)
				{
					QueuedRelay followUpWingman = queuedRelay.FollowUpWingman;
					followUpWingman.FireAt = unscaledTime + Mathf.Clamp(num, 0.45f, 6.5f) + 0.22f;
					pendingRelays.Add(followUpWingman);
					lastWingmanChimeAt = unscaledTime;
				}
				break;
			}
		}
		TickStationaryLookoutWatch(world, main, unscaledTime);
	}

	private static bool CanRelay(Player actor)
	{
		if (actor?.HealthController == null || !actor.HealthController.IsAlive)
		{
			return false;
		}
		if (EchelonRuntime.TryGetMember(actor.ProfileId, out var state))
		{
			if (state != null && state.IsAlive)
			{
				return !state.HoldFire;
			}
			return false;
		}
		return true;
	}

	internal void CancelSpokenReplies()
	{
		commandGeneration++;
		awaitingCmdrClipGen = -1;
		lastSpokenReply = null;
		CancelPendingCommandReplies();
	}

	private float ExecuteRelay(QueuedRelay r)
	{
		if (!CanRelay(r?.Actor) || owner?.Audio == null)
		{
			return 0f;
		}
		WardrobeChoice wardrobeChoice = owner.AudioChoice(r.Actor);
		if (wardrobeChoice?.Character == null)
		{
			return 0f;
		}
		if (!string.IsNullOrEmpty(r.ExpectedCharId) && !string.Equals(wardrobeChoice.Character.id, r.ExpectedCharId, StringComparison.Ordinal))
		{
			return 0f;
		}
		FacialExpressionEngine.NotifyCompanionScene(r.Actor, r.SceneLabel, wardrobeChoice.Character.id);
		if (!string.IsNullOrEmpty(r.ExactWav) && owner.Audio.HasAudioFile(r.ExactWav) && owner.Audio.PlayExactRelativeClip(r.Actor, r.ExactWav, r.Urgent, out var clipDuration, r.SceneLabel))
		{
			return clipDuration;
		}
		if (r.FallbackTrigger != EPhraseTrigger.None && r.FallbackTrigger != EPhraseTrigger.PhraseNone)
		{
			bool explicitEscortScriptedSay = CharacterAudio.ExplicitEscortScriptedSay;
			try
			{
				if (!r.Actor.IsYourPlayer)
				{
					CharacterAudio.ExplicitEscortScriptedSay = true;
				}
				if (owner.Audio.PlayStandardTrigger(r.Actor, r.FallbackTrigger, r.Urgent))
				{
					return 1.65f;
				}
			}
			finally
			{
				CharacterAudio.ExplicitEscortScriptedSay = explicitEscortScriptedSay;
			}
		}
		return 0f;
	}

	private void TickStationaryLookoutWatch(GameWorld world, Player main, float now)
	{
		if (idleWatchCountThisRaid >= 2 || !IsLocalMaleCommander(main))
		{
			return;
		}
		if (now - lastCombatAt < 14f)
		{
			stationarySince = -1f;
		}
		else
		{
			if ((Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) || (owner?.Audio != null && owner.Audio.IsAnyFriendlySpeakingRightNow))
			{
				return;
			}
			Vector3 position = main.Position;
			if (stationarySince < 0f || (position - lastMovedAnchor).sqrMagnitude > 1.8225001f)
			{
				lastMovedAnchor = position;
				stationarySince = now;
			}
			else
			{
				if (now - stationarySince < 16.5f || !CheckCooldownReady("idle_lookout_watch", now))
				{
					return;
				}
				List<(string, Player, float)> list = CollectNearbyStandingDolls(world, main, 16f);
				if (list.Count == 0)
				{
					stationarySince = now;
					return;
				}
				for (int i = 0; i < list.Count; i++)
				{
					(string, Player, float) tuple = list[i];
					string text = TryPickDollCompanionWav(tuple.Item1, "Idle_LookoutWatch", requireNoCommanderAddress: false, VoiceFacts.None);
					if (!string.IsNullOrEmpty(text))
					{
						idleWatchCountThisRaid++;
						StampCooldown("idle_lookout_watch", now, 180f);
						stationarySince = now;
						(lastPrimaryResponderCid, _, _) = tuple;
						pendingRelays.Add(new QueuedRelay
						{
							Generation = commandGeneration,
							IsCommandReply = false,
							CancelOnCombat = true,
							Urgent = false,
							FireAt = now + 0.15f,
							Actor = tuple.Item2,
							ExpectedCharId = tuple.Item1,
							ExactWav = text,
							FallbackTrigger = EPhraseTrigger.None,
							SceneLabel = "Tactical:LookoutWatch"
						});
						return;
					}
				}
				stationarySince = now;
			}
		}
	}

	internal void HandleCommanderHotkeyOrder(Player main, string orderKey, EPhraseTrigger cmdrFallbackTrigger, bool isMajorOrder, string wingmanCategory, int targetSeatMask = 0)
	{
		if (main == null || owner?.Audio == null || string.IsNullOrEmpty(orderKey))
		{
			return;
		}
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if (!(gameWorld == null))
		{
			float unscaledTime = Time.unscaledTime;
			bool flag = string.Equals(lastCommandKey, orderKey, StringComparison.Ordinal) && unscaledTime - lastCommandIssuedAt < 3f;
			bool flag2 = unscaledTime - lastCommandIssuedAt < 0.8f;
			commandGeneration++;
			int gen = commandGeneration;
			CancelPendingCommandReplies();
			lastCommandIssuedAt = unscaledTime;
			lastCommandKey = orderKey;
			float num = 0f;
			bool flag3 = IsLocalMaleCommander(main);
			if (!flag)
			{
				num = (flag3 ? PlayCommanderOrderLine(main, orderKey, cmdrFallbackTrigger) : PlayLocalVoiceBankOrderLine(main, cmdrFallbackTrigger));
			}
			float num2 = ((num > 0.05f) ? (num + 0.22f) : (flag2 ? 0.3f : 0.18f));
			ScheduleSquadCommandReply(gameWorld, main, orderKey, gen, unscaledTime + num2, isMajorOrder, wingmanCategory, flag, null, allowWingmanChime: true, targetSeatMask);
		}
	}

	internal void HandleSingleDollOrder(Player main, EchelonMemberState targetDoll, string orderKey, EPhraseTrigger cmdrFallbackTrigger)
	{
		if (main == null || targetDoll?.Player == null || !targetDoll.IsAlive || owner?.Audio == null)
		{
			return;
		}
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if (!(gameWorld == null))
		{
			float unscaledTime = Time.unscaledTime;
			bool flag = string.Equals(lastCommandKey, orderKey, StringComparison.Ordinal) && unscaledTime - lastCommandIssuedAt < 3f;
			commandGeneration++;
			int gen = commandGeneration;
			CancelPendingCommandReplies();
			lastCommandIssuedAt = unscaledTime;
			lastCommandKey = orderKey;
			float num = 0f;
			if (!flag)
			{
				num = (IsLocalMaleCommander(main) ? PlayCommanderOrderLine(main, orderKey, cmdrFallbackTrigger) : PlayLocalVoiceBankOrderLine(main, cmdrFallbackTrigger));
			}
			float num2 = ((num > 0.05f) ? (num + 0.2f) : 0.18f);
			ScheduleSquadCommandReply(gameWorld, main, orderKey, gen, unscaledTime + num2, isMajorOrder: false, "QuickAck", flag, targetDoll.Player, allowWingmanChime: false);
		}
	}

	internal void HandleCommanderSpokenPhrase(Player main, EPhraseTrigger phrase, int targetSeatMask = 0)
	{
		if (main == null || owner?.Audio == null)
		{
			return;
		}
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if (gameWorld == null || !TryMapSpokenPhraseToCommandSlot(phrase, out var slotKey, out var isMajor, out var wingmanCat))
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		bool rapidSameOrder = string.Equals(lastCommandKey, slotKey, StringComparison.Ordinal) && unscaledTime - lastCommandIssuedAt < 3f;
		commandGeneration++;
		int num = commandGeneration;
		CancelPendingCommandReplies();
		lastCommandIssuedAt = unscaledTime;
		lastCommandKey = slotKey;
		awaitingCommandPhrase = phrase;
		awaitingCmdrClipGen = num;
		awaitingCmdrClipSince = unscaledTime;
		if (slotKey == "RepeatLast")
		{
			QueuedRelay queuedRelay = lastSpokenReply;
			if (queuedRelay != null && !(unscaledTime - lastSpokenReplyAt > 15f) && CanRelay(queuedRelay.Actor))
			{
				pendingRelays.Add(new QueuedRelay
				{
					Generation = num,
					IsCommandReply = true,
					FireAt = unscaledTime + 1.45f,
					Actor = queuedRelay.Actor,
					ExpectedCharId = queuedRelay.ExpectedCharId,
					ExactWav = queuedRelay.ExactWav,
					FallbackTrigger = EPhraseTrigger.None,
					SceneLabel = "Tactical:Repeat"
				});
			}
		}
		else
		{
			ScheduleSquadCommandReply(gameWorld, main, slotKey, num, unscaledTime + 1.45f, isMajor, wingmanCat, rapidSameOrder, null, allowWingmanChime: false, targetSeatMask);
		}
	}

	private float PlayLocalVoiceBankOrderLine(Player main, EPhraseTrigger fallbackTrigger)
	{
		if (main == null || owner?.Audio == null || fallbackTrigger == EPhraseTrigger.None || fallbackTrigger == EPhraseTrigger.PhraseNone)
		{
			return 0f;
		}
		string text = owner.Audio.TryPickReadyVoiceBankClip(main, fallbackTrigger.ToString());
		if (!string.IsNullOrEmpty(text) && owner.Audio.PlayExactRelativeClip(main, text, urgent: true, out var clipDuration, "Tactical:CmdrOrder"))
		{
			return clipDuration;
		}
		return 0f;
	}

	private float PlayCommanderOrderLine(Player main, string orderKey, EPhraseTrigger fallbackTrigger)
	{
		if (main == null || owner?.Audio == null)
		{
			return 0f;
		}
		string text = TryPickArrayTake(manifest?.cmdr_command_calls, orderKey, "cmdr_cmd:" + orderKey);
		if (!string.IsNullOrEmpty(text) && owner.Audio.PlayExactRelativeClip(main, text, urgent: true, out var clipDuration, "Tactical:CmdrOrder"))
		{
			return clipDuration;
		}
		return PlayLocalVoiceBankOrderLine(main, fallbackTrigger);
	}

	private void ScheduleSquadCommandReply(GameWorld world, Player main, string slotKey, int gen, float fireAt, bool isMajorOrder, string wingmanCategory, bool rapidSameOrder, Player forcedTargetDoll, bool allowWingmanChime = true, int targetSeatMask = 0)
	{
		List<(string, Player, float)> list;
		if (forcedTargetDoll != null)
		{
			string text = owner.AudioChoice(forcedTargetDoll)?.Character?.id ?? "";
			if (!CanRelay(forcedTargetDoll) || !DollAffinityStore.IsPlayableDollId(text))
			{
				return;
			}
			list = new List<(string, Player, float)>(1) { (text, forcedTargetDoll, 0f) };
		}
		else
		{
			list = CollectNearbyStandingDolls(world, main, 80f, null, targetSeatMask, requireVoice: true);
		}
		if (list.Count == 0)
		{
			return;
		}
		bool flag = IsLocalMaleCommander(main);
		(string, Player, float) tuple = list[0];
		string text2 = PickCommandReply(tuple.Item1, slotKey, flag, rapidSameOrder);
		EPhraseTrigger ePhraseTrigger = (flag ? ResolveFallbackReplyTrigger(slotKey) : EPhraseTrigger.None);
		if (string.IsNullOrEmpty(text2) && ePhraseTrigger == EPhraseTrigger.None)
		{
			return;
		}
		QueuedRelay queuedRelay = new QueuedRelay
		{
			Generation = gen,
			IsCommandReply = true,
			CancelOnCombat = false,
			Urgent = isMajorOrder,
			FireAt = fireAt,
			Actor = tuple.Item2,
			ExpectedCharId = tuple.Item1,
			ExactWav = text2,
			FallbackTrigger = ePhraseTrigger,
			SceneLabel = "Tactical:Reply:" + slotKey
		};
		lastPrimaryResponderCid = tuple.Item1;
		float unscaledTime = Time.unscaledTime;
		if (allowWingmanChime && slotKey != "QuickAck" && forcedTargetDoll == null && !rapidSameOrder && list.Count >= 2 && (isMajorOrder || (unscaledTime - lastWingmanChimeAt >= 20f && UnityEngine.Random.value < 0.22f)))
		{
			(string, Player, float) tuple2 = default((string, Player, float));
			bool flag2 = false;
			for (int i = 1; i < list.Count; i++)
			{
				(string, Player, float) tuple3 = list[i];
				if (!((tuple3.Item2.Position - main.Position).sqrMagnitude > 1764f))
				{
					tuple2 = tuple3;
					flag2 = true;
					if (!string.Equals(tuple3.Item1, lastWingmanResponderCid, StringComparison.Ordinal))
					{
						break;
					}
				}
			}
			if (flag2)
			{
				string exactWav = TryPickWingmanChimeWav(tuple2.Item1, wingmanCategory, !flag) ?? TryPickWingmanChimeWav(tuple2.Item1, "QuickAck", !flag);
				EPhraseTrigger fallbackTrigger = (flag ? ResolveFallbackWingmanTrigger(wingmanCategory, ePhraseTrigger) : EPhraseTrigger.None);
				queuedRelay.FollowUpWingman = new QueuedRelay
				{
					Generation = gen,
					IsCommandReply = true,
					CancelOnCombat = false,
					Urgent = false,
					FireAt = fireAt + 1.8f,
					Actor = tuple2.Item2,
					ExpectedCharId = tuple2.Item1,
					ExactWav = exactWav,
					FallbackTrigger = fallbackTrigger,
					SceneLabel = "Tactical:Wingman:" + wingmanCategory
				};
				(lastWingmanResponderCid, _, _) = tuple2;
			}
		}
		pendingRelays.Add(queuedRelay);
	}

	private string PickCommandReply(string cid, string slot, bool commander, bool rapid)
	{
		if (rapid || slot == "QuickAck")
		{
			return TryPickWingmanChimeWav(cid, "QuickAck", !commander);
		}
		if (slot == "Cover")
		{
			return TryPickWingmanChimeWav(cid, "Cover", !commander);
		}
		string text = TryPickDollCommandReplyWav(cid, slot, !commander);
		if (text == null && !commander)
		{
			text = TryPickWingmanChimeWav(cid, "QuickAck", requireNoCommanderAddress: true);
		}
		return text;
	}

	internal string TryPickNeutralBankReply(string cid, string trigger)
	{
		switch (trigger)
		{
		case "Ready":
		case "Greetings":
			return TryPickDollCommandReplyWav(cid, "Cmd_GreetingOrReady", requireNoCommanderAddress: true) ?? TryPickWingmanChimeWav(cid, "QuickAck", requireNoCommanderAddress: true);
		case "Roger":
			return TryPickWingmanChimeWav(cid, "QuickAck", requireNoCommanderAddress: true);
		case "Covering":
			return TryPickWingmanChimeWav(cid, "Cover", requireNoCommanderAddress: true);
		case "SniperPhrase":
			return TryPickDollCommandReplyWav(cid, "Cmd_CalloutSniper", requireNoCommanderAddress: true);
		default:
			return null;
		}
	}

	private void CancelPendingCommandReplies()
	{
		for (int num = pendingRelays.Count - 1; num >= 0; num--)
		{
			if (pendingRelays[num].IsCommandReply)
			{
				pendingRelays.RemoveAt(num);
			}
		}
	}

	private static bool TryMapSpokenPhraseToCommandSlot(EPhraseTrigger phrase, out string slotKey, out bool isMajor, out string wingmanCat)
	{
		isMajor = false;
		wingmanCat = "QuickAck";
		switch (phrase)
		{
		case EPhraseTrigger.Silence:
		case EPhraseTrigger.HoldFire:
			slotKey = "Order_FollowHoldFire";
			wingmanCat = "Stealth";
			return true;
		case EPhraseTrigger.Fire:
			slotKey = "Order_FollowFire";
			wingmanCat = "Assault";
			return true;
		case EPhraseTrigger.FollowMe:
		case EPhraseTrigger.GetBack:
		case EPhraseTrigger.Regroup:
			slotKey = "Order_EmergencyRegroup";
			isMajor = true;
			wingmanCat = "Movement";
			return true;
		case EPhraseTrigger.GoForward:
			slotKey = "Order_MoveToPoint";
			wingmanCat = "Movement";
			return true;
		case EPhraseTrigger.HoldPosition:
		case EPhraseTrigger.Stop:
		case EPhraseTrigger.GetInCover:
			slotKey = "Order_HoldPosition";
			wingmanCat = "Defense";
			return true;
		case EPhraseTrigger.Gogogo:
			slotKey = "Order_PushAssault";
			isMajor = true;
			wingmanCat = "Assault";
			return true;
		case EPhraseTrigger.Look:
		case EPhraseTrigger.Spreadout:
		case EPhraseTrigger.DontKnow:
		case EPhraseTrigger.Roger:
		case EPhraseTrigger.LockedDoor:
		case EPhraseTrigger.Cooperation:
			slotKey = "QuickAck";
			return true;
		case EPhraseTrigger.Repeat:
			slotKey = "RepeatLast";
			return true;
		case EPhraseTrigger.Suppress:
			slotKey = "Cover";
			wingmanCat = "Cover";
			return true;
		case EPhraseTrigger.CoverMe:
			slotKey = "Cmd_CoverMe";
			isMajor = true;
			wingmanCat = "Cover";
			return true;
		case EPhraseTrigger.Covering:
			slotKey = "Cmd_Covering";
			wingmanCat = "Movement";
			return true;
		case EPhraseTrigger.OnFirstContact:
		case EPhraseTrigger.LeftFlank:
		case EPhraseTrigger.Scav:
		case EPhraseTrigger.RightFlank:
		case EPhraseTrigger.InTheFront:
		case EPhraseTrigger.OnSix:
		case EPhraseTrigger.NoisePhrase:
		case EPhraseTrigger.Warning:
		case EPhraseTrigger.LocateHostiles:
			slotKey = "Cmd_CalloutEnemy";
			wingmanCat = "Assault";
			return true;
		case EPhraseTrigger.SniperPhrase:
			slotKey = "Cmd_CalloutSniper";
			isMajor = true;
			wingmanCat = "Defense";
			return true;
		case EPhraseTrigger.Clear:
			slotKey = "Cmd_CalloutClear";
			wingmanCat = "Movement";
			return true;
		case EPhraseTrigger.NeedHelp:
			slotKey = "Cmd_NeedHelp";
			isMajor = true;
			wingmanCat = "Cover";
			return true;
		case EPhraseTrigger.NeedMedkit:
			slotKey = "Cmd_NeedSupply";
			wingmanCat = "Cover";
			return true;
		case EPhraseTrigger.NeedFrag:
		case EPhraseTrigger.NeedSniper:
		case EPhraseTrigger.NeedAmmo:
		case EPhraseTrigger.NeedWeapon:
			slotKey = "QuickAck";
			return true;
		case EPhraseTrigger.OpenDoor:
			slotKey = "Cmd_DoorAction";
			wingmanCat = "Movement";
			return true;
		case EPhraseTrigger.GoLoot:
		case EPhraseTrigger.OnLoot:
		case EPhraseTrigger.LootBody:
		case EPhraseTrigger.LootContainer:
		case EPhraseTrigger.LootGeneric:
		case EPhraseTrigger.CheckHim:
			slotKey = "Cmd_LootCover";
			wingmanCat = "Defense";
			return true;
		case EPhraseTrigger.OnGoodWork:
		case EPhraseTrigger.GoodWork:
			slotKey = "Cmd_GoodWork";
			wingmanCat = "QuickAck";
			return true;
		case EPhraseTrigger.BadWork:
		case EPhraseTrigger.Negative:
			slotKey = "Cmd_NegativeOrBad";
			wingmanCat = "QuickAck";
			return true;
		case EPhraseTrigger.Ready:
		case EPhraseTrigger.Greetings:
			slotKey = "Cmd_GreetingOrReady";
			wingmanCat = "QuickAck";
			return true;
		default:
			slotKey = null;
			return false;
		}
	}

	private static EPhraseTrigger ResolveFallbackReplyTrigger(string slotKey)
	{
		switch (slotKey)
		{
		case "Order_FollowHoldFire":
			return EPhraseTrigger.Silence;
		case "Order_MoveToPoint":
			return EPhraseTrigger.Going;
		case "Order_PushAssault":
			return EPhraseTrigger.Ready;
		case "Order_HoldPosition":
			return EPhraseTrigger.OnPosition;
		case "Order_FreeHunt":
			return EPhraseTrigger.OnYourOwn;
		case "Cmd_NeedSupply":
		case "Cmd_NeedHelp":
		case "Cmd_CoverMe":
		case "Cmd_LootCover":
			return EPhraseTrigger.Covering;
		case "Cmd_CalloutClear":
			return EPhraseTrigger.Clear;
		case "Cmd_GoodWork":
		case "Cmd_ThankYou":
			return EPhraseTrigger.Roger;
		case "Cmd_GreetingOrReady":
			return EPhraseTrigger.Ready;
		default:
			return EPhraseTrigger.Roger;
		}
	}

	private static EPhraseTrigger ResolveFallbackWingmanTrigger(string wingmanCat, EPhraseTrigger primaryFb)
	{
		EPhraseTrigger ePhraseTrigger = wingmanCat switch
		{
			"Stealth" => EPhraseTrigger.Roger,
			"Defense" => EPhraseTrigger.OnPosition,
			"Assault" => EPhraseTrigger.Ready,
			"Cover" => EPhraseTrigger.Covering,
			_ => EPhraseTrigger.Roger,
		};
		if (ePhraseTrigger == primaryFb)
		{
			ePhraseTrigger = ((primaryFb == EPhraseTrigger.Roger) ? EPhraseTrigger.Ready : EPhraseTrigger.Roger);
		}
		return ePhraseTrigger;
	}

	internal bool TryResolveCompanionTurnForCmdrEaster(GameWorld world, Player main, string easterKey, out Player replyDoll, out string replyCid, out string replyWav, VoiceFacts facts = VoiceFacts.None)
	{
		replyDoll = null;
		replyCid = null;
		replyWav = null;
		if (world == null || main == null || string.IsNullOrEmpty(easterKey))
		{
			return false;
		}
		bool flag = easterKey.StartsWith("Map_", StringComparison.OrdinalIgnoreCase);
		List<(string, Player, float)> list = CollectNearbyStandingDolls(world, main, flag ? 68f : 48f, null, 0, requireVoice: true);
		if (list.Count == 0)
		{
			return false;
		}
		if (flag && manifest?.doll_map_briefing_replies != null && manifest.doll_map_briefing_replies.TryGetValue(easterKey, out var value) && value != null)
		{
			for (int i = 0; i < list.Count; i++)
			{
				(string, Player, float) tuple = list[i];
				string text = TryPickArrayTake(value, tuple.Item1, "map_reply:" + easterKey + ":" + tuple.Item1);
				if (!string.IsNullOrEmpty(text))
				{
					replyDoll = tuple.Item2;
					replyCid = tuple.Item1;
					replyWav = text;
					(lastPrimaryResponderCid, _, _) = tuple;
					return true;
				}
			}
		}
		string text2 = MapCmdrEasterKeyToCompanionSlot(easterKey);
		if (!string.IsNullOrEmpty(text2))
		{
			for (int j = 0; j < list.Count; j++)
			{
				(string, Player, float) tuple3 = list[j];
				string text3 = TryPickDollCompanionWav(tuple3.Item1, text2, requireNoCommanderAddress: false, facts);
				if (!string.IsNullOrEmpty(text3))
				{
					replyDoll = tuple3.Item2;
					replyCid = tuple3.Item1;
					replyWav = text3;
					(lastPrimaryResponderCid, _, _) = tuple3;
					return true;
				}
			}
		}
		if (owner?.Audio != null)
		{
			string[] array = null;
			if (flag)
			{
				array = new string[2] { "Ready", "Roger" };
			}
			else
			{
				switch (easterKey)
				{
				case "KillStreak_5":
				case "LongHeadshot":
					array = new string[2] { "GoodWork", "OnGoodWork" };
					break;
				case "LowMag_Check":
					array = new string[1] { "Covering" };
					break;
				}
			}
			if (array != null)
			{
				for (int k = 0; k < list.Count; k++)
				{
					(string, Player, float) tuple5 = list[k];
					string text4 = owner.Audio.TryPickReadyVoiceBankClip(tuple5.Item2, array);
					if (!string.IsNullOrEmpty(text4))
					{
						replyDoll = tuple5.Item2;
						replyCid = tuple5.Item1;
						replyWav = text4;
						(lastPrimaryResponderCid, _, _) = tuple5;
						return true;
					}
				}
			}
		}
		return false;
	}

	internal void NotifyLocalClipPlayed(Player main, EPhraseTrigger displayTrigger, string effectiveKey, float clipDuration, string callSource)
	{
		if (main == null || owner?.Audio == null)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		float num = Mathf.Clamp(clipDuration, 0.4f, 12f);
		if (awaitingCmdrClipGen == commandGeneration && displayTrigger == awaitingCommandPhrase && unscaledTime - awaitingCmdrClipSince <= 1.4f)
		{
			awaitingCmdrClipGen = -1;
			for (int i = 0; i < pendingRelays.Count; i++)
			{
				QueuedRelay queuedRelay = pendingRelays[i];
				if (queuedRelay.IsCommandReply && queuedRelay.Generation == commandGeneration)
				{
					queuedRelay.FireAt = unscaledTime + num + 0.22f;
				}
			}
		}
		else
		{
			if (!string.IsNullOrEmpty(callSource) && (callSource.StartsWith("Mod.InteractionV2", StringComparison.Ordinal) || effectiveKey.StartsWith("Tactical:", StringComparison.Ordinal)))
			{
				return;
			}
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			if (gameWorld == null || gameWorld is HideoutGameWorld || !RaidWorldReady.IsBattleRaid || (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) || !IsLocalMaleCommander(main) || !TryMapLocalActionToCompanionSlot(effectiveKey, displayTrigger, out var compSlot, out var cooldownSec, out var safeFallback, out var cancelOnCombat) || !CheckCooldownReady("comp:" + compSlot, unscaledTime))
			{
				return;
			}
			if (!(compSlot == "FriendlyFire_Apology") && !(compSlot == "Cmdr_HurtOrTrauma"))
			{
				for (int j = 0; j < pendingRelays.Count; j++)
				{
					if (!pendingRelays[j].IsCommandReply)
					{
						return;
					}
				}
			}
			string text = ((compSlot == "FriendlyFire_Apology") ? WardrobeVoiceEvents.CurrentFriendlyShooterId : null);
			if (compSlot == "FriendlyFire_Apology" && string.IsNullOrEmpty(text))
			{
				return;
			}
			List<(string, Player, float)> list = CollectNearbyStandingDolls(gameWorld, main, 46f, text, 0, requireVoice: true);
			if (list.Count == 0)
			{
				return;
			}
			Player player = null;
			string expectedCharId = null;
			string text2 = null;
			for (int k = 0; k < list.Count; k++)
			{
				(string, Player, float) tuple = list[k];
				string text3 = TryPickDollCompanionWav(tuple.Item1, compSlot, requireNoCommanderAddress: false, VoiceFacts.None);
				if (!string.IsNullOrEmpty(text3))
				{
					player = tuple.Item2;
					expectedCharId = tuple.Item1;
					text2 = text3;
					break;
				}
			}
			if (player == null && safeFallback != EPhraseTrigger.None)
			{
				if ((compSlot == "Cmdr_Reload" && UnityEngine.Random.value > 0.45f) || (compSlot == "Cmdr_GrenadeThrow" && UnityEngine.Random.value > 0.4f))
				{
					return;
				}
				player = list[0].Item2;
				expectedCharId = list[0].Item1;
			}
			if (!(player == null))
			{
				StampCooldown("comp:" + compSlot, unscaledTime, cooldownSec);
				lastPrimaryResponderCid = expectedCharId;
				pendingRelays.Add(new QueuedRelay
				{
					Generation = commandGeneration,
					IsCommandReply = false,
					CancelOnCombat = cancelOnCombat,
					Urgent = (compSlot == "FriendlyFire_Apology" || compSlot == "Cmdr_HurtOrTrauma"),
					FireAt = unscaledTime + num + 0.24f,
					Actor = player,
					ExpectedCharId = expectedCharId,
					ExactWav = text2,
					FallbackTrigger = (string.IsNullOrEmpty(text2) ? safeFallback : EPhraseTrigger.None),
					SceneLabel = "Companion:" + compSlot
				});
			}
		}
	}

	internal void NotifyDollClipPlayed(Player doll, EPhraseTrigger displayTrigger, string effectiveKey, float clipDuration, string callSource)
	{
		if (doll == null || owner?.Audio == null)
		{
			return;
		}
		GameWorld obj = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		Player player = obj?.MainPlayer;
		if (obj == null || player == null || (object)doll == player || !IsLocalMaleCommander(player) || player.HealthController == null || !player.HealthController.IsAlive || (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) || (doll.Position - player.Position).sqrMagnitude > 676f || (!string.IsNullOrEmpty(callSource) && callSource.StartsWith("Mod.InteractionV2", StringComparison.Ordinal)))
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		string text = null;
		float durationSec = 26f;
		EPhraseTrigger ePhraseTrigger = EPhraseTrigger.None;
		bool urgent = false;
		if (displayTrigger == EPhraseTrigger.FriendlyFire && WardrobeVoiceEvents.IsRecentlyHitByLocal(doll.ProfileId))
		{
			text = "Apology_FriendlyFire";
			durationSec = 14f;
			urgent = true;
		}
		else
		{
			switch (displayTrigger)
			{
			case EPhraseTrigger.OnWeaponReload:
				text = "Ack_DollReload";
				durationSec = 58f;
				ePhraseTrigger = EPhraseTrigger.Covering;
				break;
			case EPhraseTrigger.HurtHeavy:
			case EPhraseTrigger.StartHeal:
				text = "Ack_DollHealOrHurt";
				durationSec = 48f;
				break;
			}
		}
		if (!string.IsNullOrEmpty(text) && CheckCooldownReady("cmdr_rev:" + text, unscaledTime))
		{
			string text2 = TryPickArrayTake(manifest?.cmdr_reverse_replies, text, "cmdr_rev:" + text);
			if (!string.IsNullOrEmpty(text2) || (ePhraseTrigger != EPhraseTrigger.None && !(UnityEngine.Random.value > 0.35f)))
			{
				StampCooldown("cmdr_rev:" + text, unscaledTime, durationSec);
				float num = Mathf.Clamp(clipDuration, 0.4f, 6f);
				pendingRelays.Add(new QueuedRelay
				{
					Generation = commandGeneration,
					IsCommandReply = false,
					CancelOnCombat = false,
					Urgent = urgent,
					FireAt = unscaledTime + num + 0.24f,
					Actor = player,
					ExpectedCharId = "gfl2.commandermale.cn29186",
					ExactWav = text2,
					FallbackTrigger = (string.IsNullOrEmpty(text2) ? ePhraseTrigger : EPhraseTrigger.None),
					SceneLabel = "CommanderReply:" + text
				});
			}
		}
	}

	internal bool TryTriggerProtectCommander(GameWorld world, Player main)
	{
		if (world == null || main == null || owner?.Audio == null)
		{
			return false;
		}
		if (!IsLocalMaleCommander(main))
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (!CheckCooldownReady("protect_cmdr_squad", unscaledTime))
		{
			return false;
		}
		List<(string, Player, float)> list = CollectNearbyStandingDolls(world, main, 28f);
		if (list.Count == 0)
		{
			return false;
		}
		Player player = null;
		string expectedCharId = null;
		string text = null;
		for (int i = 0; i < list.Count; i++)
		{
			(string, Player, float) tuple = list[i];
			string text2 = TryPickDollCompanionWav(tuple.Item1, "Protect_Commander", requireNoCommanderAddress: false, VoiceFacts.None);
			if (!string.IsNullOrEmpty(text2))
			{
				player = tuple.Item2;
				expectedCharId = tuple.Item1;
				text = text2;
				break;
			}
		}
		if (player == null)
		{
			player = list[0].Item2;
			expectedCharId = list[0].Item1;
		}
		StampCooldown("protect_cmdr_squad", unscaledTime, 26f);
		lastPrimaryResponderCid = expectedCharId;
		pendingRelays.Add(new QueuedRelay
		{
			Generation = commandGeneration,
			IsCommandReply = false,
			CancelOnCombat = false,
			Urgent = true,
			FireAt = unscaledTime + 0.35f,
			Actor = player,
			ExpectedCharId = expectedCharId,
			ExactWav = text,
			FallbackTrigger = (string.IsNullOrEmpty(text) ? EPhraseTrigger.Covering : EPhraseTrigger.None),
			SceneLabel = "Companion:Protect_Commander"
		});
		return true;
	}

	internal void HandleDollBackpackEvent(Player main, EchelonMemberState doll, bool opened)
	{
		if (main == null || doll?.Player == null || !doll.IsAlive || owner?.Audio == null)
		{
			return;
		}
		string text = owner.AudioChoice(doll.Player)?.Character?.id ?? "";
		if (!DollAffinityStore.IsPlayableDollId(text))
		{
			return;
		}
		FacialExpressionEngine.NotifyCompanionScene(doll.Player, opened ? "Companion:Bag_Open" : "Companion:Bag_Close", text);
		float unscaledTime = Time.unscaledTime;
		string key = (opened ? "bag_open:" : "bag_close:") + text;
		if (!CheckCooldownReady(key, unscaledTime))
		{
			return;
		}
		bool num = IsLocalMaleCommander(main);
		string text2 = (opened ? "Bag_Open" : "Bag_Close");
		string text3 = (num ? TryPickDollCompanionWav(text, text2, requireNoCommanderAddress: false, VoiceFacts.None) : TryPickDollCompanionWav(text, text2, requireNoCommanderAddress: true, VoiceFacts.None));
		if (string.IsNullOrEmpty(text3))
		{
			if (opened)
			{
				StampCooldown(key, unscaledTime, 10f);
				owner.Audio.PlayStandardTrigger(doll.Player, EPhraseTrigger.Ready);
			}
			return;
		}
		StampCooldown(key, unscaledTime, opened ? 12f : 18f);
		QueuedRelay queuedRelay = new QueuedRelay
		{
			Generation = commandGeneration,
			IsCommandReply = false,
			CancelOnCombat = false,
			Urgent = false,
			FireAt = unscaledTime + 0.08f,
			Actor = doll.Player,
			ExpectedCharId = text,
			ExactWav = text3,
			FallbackTrigger = EPhraseTrigger.None,
			SceneLabel = "Companion:" + text2
		};
		if (!opened && IsLocalMaleCommander(main) && CheckCooldownReady("cmdr_rev:Ack_BagClose", unscaledTime))
		{
			string text4 = TryPickArrayTake(manifest?.cmdr_reverse_replies, "Ack_BagClose", "cmdr_rev:Ack_BagClose");
			if (!string.IsNullOrEmpty(text4))
			{
				StampCooldown("cmdr_rev:Ack_BagClose", unscaledTime, 45f);
				queuedRelay.FollowUpWingman = new QueuedRelay
				{
					Generation = commandGeneration,
					IsCommandReply = false,
					CancelOnCombat = true,
					Urgent = false,
					FireAt = unscaledTime + 1.8f,
					Actor = main,
					ExpectedCharId = "gfl2.commandermale.cn29186",
					ExactWav = text4,
					FallbackTrigger = EPhraseTrigger.None,
					SceneLabel = "CommanderReply:Ack_BagClose"
				};
			}
		}
		pendingRelays.Add(queuedRelay);
	}

	private static string MapCmdrEasterKeyToCompanionSlot(string easterKey)
	{
		if (string.IsNullOrEmpty(easterKey))
		{
			return null;
		}
		if (easterKey.StartsWith("Map_", StringComparison.OrdinalIgnoreCase))
		{
			return "Cmdr_MapBriefing";
		}
		switch (easterKey)
		{
		case "Loot_Gold":
			return "Cmdr_LootGold";
		case "Loot_Tech":
			return "Cmdr_LootTech";
		case "Loot_Med":
			return "Cmdr_LootMed";
		case "Loot_Food":
		case "Loot_Booze":
			return "Cmdr_LootFoodBooze";
		case "EmptyBox_3x":
			return "Cmdr_EmptyBox3x";
		case "Overweight":
			return "Cmdr_Overweight";
		case "Weather_RainFog":
			return "Cmdr_WeatherRainFog";
		case "Night_NVG":
			return "Cmdr_NightNvg";
		case "LowMag_Check":
			return "Cmdr_LowMag";
		case "Clutch_Survival":
			return "Cmdr_ClutchSurvival";
		case "KillStreak_5":
		case "LongHeadshot":
			return "Cmdr_KillHighlight";
		case "Exfil_Final5s":
			return "Cmdr_ExfilFinal5s";
		default:
			return null;
		}
	}

	private static bool TryMapLocalActionToCompanionSlot(string effKey, EPhraseTrigger trigger, out string compSlot, out float cooldownSec, out EPhraseTrigger safeFallback, out bool cancelOnCombat)
	{
		compSlot = null;
		cooldownSec = 22f;
		safeFallback = EPhraseTrigger.None;
		cancelOnCombat = false;
		if (effKey == "OnWeaponReload" || trigger == EPhraseTrigger.OnWeaponReload)
		{
			compSlot = "Cmdr_Reload";
			cooldownSec = 48f;
			safeFallback = EPhraseTrigger.Covering;
			cancelOnCombat = false;
			return true;
		}
		switch (effKey)
		{
		default:
			if (trigger != EPhraseTrigger.OnWeaponJammed && trigger != EPhraseTrigger.OnWeaponMisfired && trigger != EPhraseTrigger.OnOutOfAmmo)
			{
				switch (effKey)
				{
				default:
					if (trigger != EPhraseTrigger.HurtHeavy)
					{
						if (effKey == "StartHeal" || trigger == EPhraseTrigger.StartHeal)
						{
							compSlot = "Cmdr_StartHeal";
							cooldownSec = 48f;
							safeFallback = EPhraseTrigger.Covering;
							return true;
						}
						switch (effKey)
						{
						case "NeedArmor":
							compSlot = "Cmdr_ArmorBroken";
							cooldownSec = 45f;
							safeFallback = EPhraseTrigger.None;
							return true;
						case "Dehydrated":
						case "Exhausted":
						case "Frozen":
							compSlot = "Cmdr_StatusTired";
							cooldownSec = 75f;
							safeFallback = EPhraseTrigger.None;
							cancelOnCombat = true;
							return true;
						default:
							if (trigger != EPhraseTrigger.OnGrenade)
							{
								switch (effKey)
								{
								case "Boss":
								case "Cultist":
								case "SniperPhrase":
								case "Btr":
									compSlot = "Cmdr_SpotThreat";
									cooldownSec = 55f;
									safeFallback = EPhraseTrigger.Ready;
									return true;
								case "OnSwitchToMeleeWeapon":
									compSlot = "Cmdr_MeleeSwitch";
									cooldownSec = 45f;
									safeFallback = EPhraseTrigger.None;
									return true;
								default:
									if (trigger != EPhraseTrigger.FriendlyFire)
									{
										return false;
									}
									goto case "FriendlyFire";
								case "FriendlyFire":
									compSlot = "FriendlyFire_Apology";
									cooldownSec = 14f;
									safeFallback = EPhraseTrigger.None;
									return true;
								}
							}
							goto case "OnGrenade";
						case "OnGrenade":
							compSlot = "Cmdr_GrenadeThrow";
							cooldownSec = 42f;
							safeFallback = EPhraseTrigger.Roger;
							return true;
						}
					}
					goto case "HurtHeavy";
				case "HurtHeavy":
				case "LegBroken":
				case "HandBroken":
				case "HeavyBleeding":
					compSlot = "Cmdr_HurtOrTrauma";
					cooldownSec = 28f;
					safeFallback = EPhraseTrigger.None;
					return true;
				}
			}
			goto case "OnWeaponJammed";
		case "OnWeaponJammed":
		case "OnWeaponMisfired":
		case "WeaponBroken":
		case "OnOutOfAmmo":
			compSlot = "Cmdr_JamOrEmpty";
			cooldownSec = 24f;
			safeFallback = EPhraseTrigger.Covering;
			return true;
		}
	}

	private bool IsLocalMaleCommander(Player main)
	{
		if (main == null || owner == null)
		{
			return false;
		}
		return string.Equals(owner.AudioChoice(main)?.Character?.id ?? "", "gfl2.commandermale.cn29186", StringComparison.Ordinal);
	}

	private List<(string Cid, Player Actor, float Score)> CollectNearbyStandingDolls(GameWorld world, Player main, float maxDistMeters, string requiredProfile = null, int targetSeatMask = 0, bool requireVoice = false)
	{
		List<(string, Player, float)> list = new List<(string, Player, float)>(4);
		if (world?.RegisteredPlayers == null || main == null || owner == null)
		{
			return list;
		}
		float num = maxDistMeters * maxDistMeters;
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < world.RegisteredPlayers.Count; i++)
		{
			Player player = world.RegisteredPlayers[i] as Player;
			if (player == null || (object)player == main || (requiredProfile != null && !string.Equals(player.ProfileId, requiredProfile, StringComparison.Ordinal)) || (targetSeatMask != 0 && (!EchelonRuntime.TryGetMember(player.ProfileId, out var state) || state == null || (targetSeatMask & (1 << state.Seat - 1)) == 0)) || (requireVoice && !CanRelay(player)))
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController == null || !healthController.IsAlive || !owner.IsFriendlyActor(player.ProfileId, player.PlayerBody?.Equipment?.Id.ToString(), player))
			{
				continue;
			}
			float sqrMagnitude = (player.Position - main.Position).sqrMagnitude;
			if (!(sqrMagnitude > num))
			{
				string text = owner.AudioChoice(player)?.Character?.id ?? "";
				if (DollAffinityStore.IsPlayableDollId(text) && hashSet.Add(text))
				{
					float item = sqrMagnitude + (string.Equals(text, lastPrimaryResponderCid, StringComparison.Ordinal) ? 450f : 0f);
					list.Add((text, player, item));
				}
			}
		}
		list.Sort(((string Cid, Player Actor, float Score) a, (string Cid, Player Actor, float Score) b) => a.Score.CompareTo(b.Score));
		return list;
	}

	private string TryPickDollCommandReplyWav(string dollCid, string slotKey, bool requireNoCommanderAddress = false)
	{
		if (manifest?.doll_command_replies == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(slotKey))
		{
			return null;
		}
		if (!manifest.doll_command_replies.TryGetValue(dollCid, out var value) || value == null)
		{
			return null;
		}
		if (!value.TryGetValue(slotKey, out var value2) || value2 == null)
		{
			return null;
		}
		return TryPickDualTierWav(dollCid, "cmd:" + slotKey, value2, requireNoCommanderAddress, VoiceFacts.None);
	}

	private string TryPickDollCompanionWav(string dollCid, string slotKey, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
	{
		if (manifest?.doll_companion_reactions == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(slotKey))
		{
			return null;
		}
		if (!manifest.doll_companion_reactions.TryGetValue(dollCid, out var value) || value == null)
		{
			return null;
		}
		if (!value.TryGetValue(slotKey, out var value2) || value2 == null)
		{
			return null;
		}
		return TryPickDualTierWav(dollCid, "comp:" + slotKey, value2, requireNoCommanderAddress, facts);
	}

	internal string TryPickWingmanChimeWav(string dollCid, string category, bool requireNoCommanderAddress = false)
	{
		if (manifest?.doll_wingman_chimes == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(category))
		{
			return null;
		}
		if (!manifest.doll_wingman_chimes.TryGetValue(dollCid, out var value) || value == null)
		{
			return null;
		}
		return TryPickArrayTake(value, category, "wing:" + dollCid + ":" + category + (requireNoCommanderAddress ? ":nc" : ""), requireNoCommanderAddress);
	}

	internal void AppendRefitCommandCandidates(List<string> target, string dollCid, string slotKey, bool highAffinity, bool allowLowFallback, bool excludeBattlefieldKeywords, bool requireNoCommanderAddress)
	{
		if (target != null && manifest?.doll_command_replies != null && !string.IsNullOrEmpty(dollCid) && !string.IsNullOrEmpty(slotKey) && manifest.doll_command_replies.TryGetValue(dollCid, out var value) && value != null && value.TryGetValue(slotKey, out var value2) && value2 != null)
		{
			int count = target.Count;
			Collect(highAffinity ? value2.high : value2.low);
			if (target.Count == count && highAffinity && allowLowFallback)
			{
				Collect(value2.low);
			}
		}
		void Collect(string[] arr)
		{
			if (arr != null && owner?.Audio != null)
			{
				foreach (string text in arr)
				{
					if (!string.IsNullOrEmpty(text) && owner.Audio.HasAudioFile(text) && (!requireNoCommanderAddress || !VoiceSubtitleOverlay.MentionsCommanderAddress(text)) && (!excludeBattlefieldKeywords || !VoiceSubtitleOverlay.ContainsBattlefieldOnlyKeywords(text)) && !target.Contains(text))
					{
						target.Add(text);
					}
				}
			}
		}
	}

	private string TryPickDualTierWav(string dollCid, string deckTag, DualTierPool pool, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
	{
		if (pool == null)
		{
			return null;
		}
		bool flag = !requireNoCommanderAddress && DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(dollCid);
		string[] arr = (flag ? pool.high : pool.low);
		string[] array = (flag ? pool.low : null);
		string text = (requireNoCommanderAddress ? ":nc" : "");
		string text2 = PickReadyFromArray(arr, deckTag + ":" + dollCid + ":" + (flag ? "H" : "L") + text, requireNoCommanderAddress, facts);
		if (!string.IsNullOrEmpty(text2))
		{
			return text2;
		}
		if (array == null)
		{
			return null;
		}
		return PickReadyFromArray(array, deckTag + ":" + dollCid + ":L" + text, requireNoCommanderAddress, facts);
	}

	private string TryPickArrayTake(Dictionary<string, string[]> dict, string key, string deckKey, bool requireNoCommanderAddress = false)
	{
		if (dict == null || string.IsNullOrEmpty(key) || !dict.TryGetValue(key, out var value) || value == null || value.Length == 0)
		{
			return null;
		}
		return PickReadyFromArray(value, deckKey, requireNoCommanderAddress, VoiceFacts.None);
	}

	private string PickReadyFromArray(string[] arr, string deckKey, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
	{
		if (arr == null || arr.Length == 0 || owner?.Audio == null)
		{
			return null;
		}
		List<string> list = new List<string>(arr.Length);
		foreach (string text in arr)
		{
			if (!string.IsNullOrEmpty(text) && owner.Audio.HasAudioFile(text) && VoiceSceneRules.Eligible(text, facts) && (!requireNoCommanderAddress || !VoiceSubtitleOverlay.MentionsCommanderAddress(text)))
			{
				list.Add(text);
			}
		}
		if (list.Count == 0)
		{
			return null;
		}
		int index = NextShuffledIndex(deckKey, list.Count);
		return list[index];
	}

	private int NextShuffledIndex(string deckKey, int count)
	{
		if (count <= 1)
		{
			return 0;
		}
		if (!decks.TryGetValue(deckKey, out var value) || value.Order == null || value.Order.Length != count || value.Cursor >= count)
		{
			int num = ((value?.Order != null && value.Order.Length == count) ? value.Order[count - 1] : (-1));
			int[] array = new int[count];
			for (int i = 0; i < count; i++)
			{
				array[i] = i;
			}
			for (int num2 = count - 1; num2 > 0; num2--)
			{
				int num3 = UnityEngine.Random.Range(0, num2 + 1);
				int num4 = array[num2];
				array[num2] = array[num3];
				array[num3] = num4;
			}
			if (count > 1 && array[0] == num)
			{
				int num5 = array[0];
				array[0] = array[count - 1];
				array[count - 1] = num5;
			}
			value = new ShuffledDeck
			{
				Order = array,
				Cursor = 0
			};
			decks[deckKey] = value;
		}
		return value.Order[value.Cursor++];
	}

	private bool CheckCooldownReady(string key, float now)
	{
		if (cooldowns.TryGetValue(key, out var value))
		{
			return now >= value;
		}
		return true;
	}

	private void StampCooldown(string key, float now, float durationSec)
	{
		cooldowns[key] = now + durationSec;
	}

	internal List<Gfl2InteractionEngine.AuditionSceneInfo> CollectAuditionItems(string charId, string fallbackSpeakerName)
	{
		List<Gfl2InteractionEngine.AuditionSceneInfo> list = new List<Gfl2InteractionEngine.AuditionSceneInfo>(160);
		if (manifest == null || string.IsNullOrEmpty(charId) || owner?.Audio == null)
		{
			return list;
		}
		if (charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal))
		{
			return list;
		}
		string spk = VoiceSubtitleOverlay.LookupSpeakerName(charId, fallbackSpeakerName);
		if (string.IsNullOrEmpty(spk))
		{
			spk = fallbackSpeakerName ?? "战术终端";
		}
		if (string.Equals(charId, "gfl2.commandermale.cn29186", StringComparison.Ordinal))
		{
			if (manifest.cmdr_command_calls != null)
			{
				HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
				for (int i = 0; i < CmdrCommandAuditionMeta.Length; i++)
				{
					(string, string, string, string) tuple = CmdrCommandAuditionMeta[i];
					hashSet.Add(tuple.Item1);
					if (manifest.cmdr_command_calls.TryGetValue(tuple.Item1, out var value))
					{
						AddClipArray(tuple.Item2, tuple.Item3, tuple.Item4, value);
					}
				}
				foreach (KeyValuePair<string, string[]> cmdr_command_call in manifest.cmdr_command_calls)
				{
					if (hashSet.Add(cmdr_command_call.Key))
					{
						AddClipArray("daily", "战术号令", "小队战术指令", cmdr_command_call.Value);
					}
				}
			}
			if (manifest.cmdr_reverse_replies != null)
			{
				HashSet<string> hashSet2 = new HashSet<string>(StringComparer.Ordinal);
				for (int j = 0; j < CmdrReverseAuditionMeta.Length; j++)
				{
					(string, string, string, string) tuple2 = CmdrReverseAuditionMeta[j];
					hashSet2.Add(tuple2.Item1);
					if (manifest.cmdr_reverse_replies.TryGetValue(tuple2.Item1, out var value2))
					{
						AddClipArray(tuple2.Item2, tuple2.Item3, tuple2.Item4, value2);
					}
				}
				foreach (KeyValuePair<string, string[]> cmdr_reverse_reply in manifest.cmdr_reverse_replies)
				{
					if (hashSet2.Add(cmdr_reverse_reply.Key))
					{
						AddClipArray("solo", "随行回应", "指挥官战术回应", cmdr_reverse_reply.Value);
					}
				}
			}
			return list;
		}
		if (manifest.doll_command_replies != null && manifest.doll_command_replies.TryGetValue(charId, out var value3) && value3 != null)
		{
			HashSet<string> hashSet3 = new HashSet<string>(StringComparer.Ordinal);
			for (int k = 0; k < DollCommandAuditionMeta.Length; k++)
			{
				(string, string, string, string, string) tuple3 = DollCommandAuditionMeta[k];
				hashSet3.Add(tuple3.Item1);
				if (value3.TryGetValue(tuple3.Item1, out var value4))
				{
					AddDualTier(tuple3.Item2, tuple3.Item3, tuple3.Item4, tuple3.Item5, value4);
				}
			}
			foreach (KeyValuePair<string, DualTierPool> item in value3)
			{
				if (hashSet3.Add(item.Key))
				{
					AddDualTier("daily", "战术应答", "铭契应答", "响应指挥官指令", item.Value);
				}
			}
		}
		if (manifest.doll_map_briefing_replies != null)
		{
			HashSet<string> hashSet4 = new HashSet<string>(StringComparer.Ordinal);
			for (int l = 0; l < DollMapBriefingAuditionMeta.Length; l++)
			{
				(string, string) tuple4 = DollMapBriefingAuditionMeta[l];
				hashSet4.Add(tuple4.Item1);
				if (manifest.doll_map_briefing_replies.TryGetValue(tuple4.Item1, out var value5) && value5 != null && value5.TryGetValue(charId, out var value6))
				{
					AddClipArray("daily", "地图简报", "战区开局接话 · " + tuple4.Item2, value6);
				}
			}
			foreach (KeyValuePair<string, Dictionary<string, string[]>> doll_map_briefing_reply in manifest.doll_map_briefing_replies)
			{
				if (hashSet4.Add(doll_map_briefing_reply.Key) && doll_map_briefing_reply.Value != null && doll_map_briefing_reply.Value.TryGetValue(charId, out var value7))
				{
					AddClipArray("daily", "地图简报", "战区开局接话", value7);
				}
			}
		}
		if (manifest.doll_companion_reactions != null && manifest.doll_companion_reactions.TryGetValue(charId, out var value8) && value8 != null)
		{
			HashSet<string> hashSet5 = new HashSet<string>(StringComparer.Ordinal);
			for (int m = 0; m < DollCompanionAuditionMeta.Length; m++)
			{
				(string, string, string, string) tuple5 = DollCompanionAuditionMeta[m];
				hashSet5.Add(tuple5.Item1);
				if (value8.TryGetValue(tuple5.Item1, out var value9))
				{
					AddDualTier("solo", tuple5.Item2, tuple5.Item3, tuple5.Item4, value9);
				}
			}
			foreach (KeyValuePair<string, DualTierPool> item2 in value8)
			{
				if (hashSet5.Add(item2.Key))
				{
					AddDualTier("solo", "随行陪伴", "铭契陪伴", "战地随行陪伴互动", item2.Value);
				}
			}
		}
		if (manifest.doll_wingman_chimes != null && manifest.doll_wingman_chimes.TryGetValue(charId, out var value10) && value10 != null)
		{
			HashSet<string> hashSet6 = new HashSet<string>(StringComparer.Ordinal);
			for (int n = 0; n < DollWingmanAuditionMeta.Length; n++)
			{
				(string, string, string) tuple6 = DollWingmanAuditionMeta[n];
				hashSet6.Add(tuple6.Item1);
				if (value10.TryGetValue(tuple6.Item1, out var value11))
				{
					AddClipArray("squad", tuple6.Item2, tuple6.Item3, value11);
				}
			}
			foreach (KeyValuePair<string, string[]> item3 in value10)
			{
				if (hashSet6.Add(item3.Key))
				{
					AddClipArray("squad", "副手帮腔", "双人战术附议", item3.Value);
				}
			}
		}
		return list;
		void AddClipArray(string cat, string badge, string baseTitle, string[] wavs)
		{
			if (wavs != null && wavs.Length != 0)
			{
				for (int num = 0; num < wavs.Length; num++)
				{
					string text = wavs[num];
					if (!string.IsNullOrEmpty(text))
					{
						bool audioReady = owner.Audio.HasAudioFile(text);
						string badge2 = ((wavs.Length > 1) ? (badge + " · " + (num + 1)) : badge);
						string title = ((wavs.Length > 1) ? (baseTitle + "（其" + (num + 1) + "）") : baseTitle);
						list.Add(new Gfl2InteractionEngine.AuditionSceneInfo
						{
							Category = cat,
							Badge = badge2,
							Title = title,
							AudioReady = audioReady,
							Turns = new Gfl2InteractionEngine.AuditionTurnInfo[1]
							{
								new Gfl2InteractionEngine.AuditionTurnInfo
								{
									CharId = charId,
									SpeakerName = spk,
									Wav = text,
									AudioReady = audioReady
								}
							}
						});
					}
				}
			}
		}
		void AddDualTier(string cat, string lowBadge, string highBadge, string baseTitle, DualTierPool pool)
		{
			if (pool != null)
			{
				if (pool.low != null && pool.low.Length != 0)
				{
					AddClipArray(cat, lowBadge, baseTitle + "（标准）", pool.low);
				}
				if (pool.high != null && pool.high.Length != 0)
				{
					AddClipArray(cat, highBadge, baseTitle + "（铭契）", pool.high);
				}
			}
		}
	}
}
