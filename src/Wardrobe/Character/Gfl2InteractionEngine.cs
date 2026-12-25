using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.Weather;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class Gfl2InteractionEngine : IDisposable
{
	[Serializable]
	private sealed class TurnSpec
	{
		public string speaker;

		public string role;

		public string char_id;

		public string wav;

		[JsonIgnore]
		public string SpeakerId
		{
			get
			{
				if (!string.IsNullOrEmpty(char_id))
				{
					return char_id;
				}
				return speaker;
			}
		}
	}

	[Serializable]
	private sealed class BranchSpec
	{
		public string[] required_dolls;

		public TurnSpec[] turns;
	}

	[Serializable]
	private sealed class SoloDuoBuckets
	{
		public BranchSpec[] deploy_low;

		public BranchSpec[] patrol_low;

		public BranchSpec[] deploy_high;

		public BranchSpec[] coop_kill_high;

		public BranchSpec[] protect_cmdr_high;

		public BranchSpec[] patrol_high;

		public BranchSpec[] exfil_high;
	}

	[Serializable]
	private sealed class SquadGenericSpec
	{
		public Dictionary<string, string[]> cmdr_calls;

		public Dictionary<string, string[]> doll_replies_low;

		public Dictionary<string, string[]> doll_replies_high;
	}

	[Serializable]
	private sealed class ComboGroupSpec
	{
		public string id;

		public BranchSpec[] low_branches;

		public BranchSpec[] high_branches;
	}

	[Serializable]
	private sealed class CanonicalSquadSpec
	{
		public string id;

		public string[] required_dolls;

		public TurnSpec[] turns;
	}

	[Serializable]
	private sealed class BanterPairSpec
	{
		public string id;

		public string[] dolls;

		public BranchSpec[] branches;
	}

	[Serializable]
	private sealed class DuoLootGoldSpec
	{
		public string finder;

		public string partner;

		public TurnSpec[] turns;
	}

	[Serializable]
	private sealed class DollEasterSpec
	{
		public DuoLootGoldSpec[] duo_loot_gold;

		public Dictionary<string, Dictionary<string, string[]>> solo_by_category;

		public Dictionary<string, string> mutual_heal_healers;

		public Dictionary<string, string> mutual_heal_thanks;
	}

	[Serializable]
	private sealed class CmdrBossSpec
	{
		public string id;

		public string[] enemy_char_ids;

		public string enemy_skin_id;

		public string spot_wav;

		public TurnSpec[] clash_turns;

		public string kill_wav;
	}

	[Serializable]
	private sealed class DollNemesisSpec
	{
		public string id;

		public string doll_char_id;

		public string[] enemy_char_ids;

		public string enemy_skin_id;

		public TurnSpec[] engage_turns;

		public string kill_wav;
	}

	[Serializable]
	private sealed class InteractionManifest
	{
		public int version;

		public string commander_id;

		public Dictionary<string, string[]> cmdr_easter_eggs;

		public Dictionary<string, SoloDuoBuckets> solo_duo;

		public SquadGenericSpec squad_generic;

		public ComboGroupSpec[] golden_combos;

		public CanonicalSquadSpec[] canonical_cmdr_squads;

		public ComboGroupSpec[] pure_doll_squads;

		public BanterPairSpec[] doll_banter_pairs;

		public DollEasterSpec doll_easter_eggs;

		public CmdrBossSpec[] cmdr_boss_encounters;

		public DollNemesisSpec[] doll_boss_nemesis;
	}

	[Serializable]
	private sealed class RescueTierSpec
	{
		public TurnSpec[] turns;
	}

	[Serializable]
	private sealed class RescueDualTierSpec
	{
		public RescueTierSpec low;

		public RescueTierSpec high;
	}

	[Serializable]
	private sealed class RescueEasterPairSpec
	{
		public string id;

		public string rescuer;

		public string rescued;

		public TurnSpec[] turns;
	}

	[Serializable]
	private sealed class GenericAllyRescueSpec
	{
		public string rescue_ally_wav;

		public string rescued_by_ally_wav;
	}

	[Serializable]
	private sealed class RescueInteractionManifest
	{
		public int version;

		public string commander_id;

		public Dictionary<string, RescueDualTierSpec> cmdr_rescues_doll;

		public Dictionary<string, RescueDualTierSpec> doll_rescues_cmdr;

		public RescueEasterPairSpec[] doll_easter_rescues;

		public Dictionary<string, GenericAllyRescueSpec> generic_ally_rescue;
	}

	private sealed class ScheduledTurn
	{
		public Player Actor;

		public string ExpectedCharId;

		public string Wav;

		public bool Urgent;
	}

	private sealed class ShuffledDeck
	{
		public int[] Order;

		public int Cursor;
	}

	private struct SquadSnapshot
	{
		public Player Main;

		public WardrobeChoice MainChoice;

		public string MainCharId;

		public bool LocalIsCommander;

		public bool LocalIsDoll;

		public int AliveFriendlyCompanions;

		public int TotalAliveFriendlyCompanionsMapWide;

		public int MaxFriendlyCompanionsSeenThisRaid;

		public List<Player> AliveDollPlayers;

		public List<string> AliveDollIds;

		public Dictionary<string, Player> DollMap;
	}

	internal sealed class AuditionTurnInfo
	{
		public string CharId;

		public string SpeakerName;

		public string Wav;

		public string SubtitleOverride;

		public bool AudioReady;
	}

	internal sealed class AuditionSceneInfo
	{
		public string Category;

		public string Badge;

		public string Title;

		public AuditionTurnInfo[] Turns;

		public bool AudioReady;
	}

	private sealed class RefitManifest
	{
		public int version;

		public Dictionary<string, Dictionary<string, string[]>> singles;

		public RefitScene[] scenes;

		public Dictionary<string, string> subtitles;
	}

	private sealed class RefitScene
	{
		public string id;

		public bool needs_commander;

		public bool high_only;

		public TurnSpec[] turns;
	}

	private readonly DestroyerAppearance owner;

	private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.interactionsv2");

	private InteractionManifest manifest;

	private RescueInteractionManifest rescueManifest;

	private readonly Queue<ScheduledTurn> activeQueue = new Queue<ScheduledTurn>(6);

	private float nextTurnAt;

	private int activeTurnIndex;

	private bool activeAbortOnCombat;

	private string activeSceneLabel = "InteractionLine";

	private float lastRedirectedInteractionAt = -999f;

	private string lastGenericSquadResponderCid = "";

	private readonly Dictionary<string, ShuffledDeck> decks = new Dictionary<string, ShuffledDeck>(StringComparer.Ordinal);

	private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

	private GameWorld trackedWorld;

	private float raidStableAt = -1f;

	private float lastCombatAt = -999f;

	private float nextPatrolSceneAt;

	private float nextEnvPollAt;

	private bool mapBriefingPlayed;

	private bool weatherEasterPlayed;

	private bool nvgEasterPlayed;

	private bool overweightEasterPlayed;

	private bool lastNvgState;

	private bool clutchEligibleUntilHealed;

	private float clutchEligibleUntilTime;

	private int consecutiveEmptyContainers;

	private ExfiltrationPoint trackedExfilPoint;

	private float exfilFinishAt = -1f;

	private bool exfilFinal5sPlayed;

	private readonly HashSet<string> bossSpottedIds = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<string> bossClashedIds = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<string> bossKilledIds = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<int> inspectedContainerIds = new HashSet<int>();

	private readonly Queue<float> cmdrKillWindow = new Queue<float>(8);

	private int maxFriendlyCompanionsThisRaid;

	private readonly HashSet<string> ambientOpeners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, (string BroadCat, string Badge, string Title)> EasterKeyLabels = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
	{
		["Clutch_Survival"] = ("injury", "绝境生还", "濒死幸存包扎感言"),
		["EmptyBox_3x"] = ("loot", "连开空箱", "连续搜索空容器吐槽"),
		["Exfil_Final5s"] = ("loot", "撤离读秒", "撤离最后五秒倒计时"),
		["KillStreak_5"] = ("combat", "五连歼敌", "连续击毙五名敌军"),
		["LongHeadshot"] = ("combat", "超远爆头", "百米外精准爆头击杀"),
		["LowMag_Check"] = ("combat", "弹匣告急", "检视弹匣余弹不足"),
		["Loot_Gold"] = ("loot", "高价出金", "搜获高价值贵重情报物资"),
		["Loot_Tech"] = ("loot", "精密电子", "搜获显卡与军工电子元件"),
		["Loot_Med"] = ("loot", "高阶医疗", "搜获高阶急救手术器材"),
		["Loot_Booze"] = ("loot", "搜获佳酿", "搜获私酿酒水与饮品"),
		["Loot_Food"] = ("loot", "搜获零食", "搜获甜食咖啡与军粮"),
		["Night_NVG"] = ("daily", "夜战开启", "开启夜视仪与夜间潜行"),
		["Overweight"] = ("injury", "重装超重", "负重超限行军感言"),
		["Weather_RainFog"] = ("daily", "暴雨浓雾", "恶劣天气行军感言"),
		["Weather_Rain"] = ("daily", "雨天行军", "降雨天气环境感言"),
		["Map_GroundZero"] = ("daily", "地图简报", "战区简报 · 中心区"),
		["Map_Factory"] = ("daily", "地图简报", "战区简报 · 工厂"),
		["Map_Customs"] = ("daily", "地图简报", "战区简报 · 海关"),
		["Map_Woods"] = ("daily", "地图简报", "战区简报 · 森林"),
		["Map_Shoreline"] = ("daily", "地图简报", "战区简报 · 海岸线"),
		["Map_Interchange"] = ("daily", "地图简报", "战区简报 · 立交桥"),
		["Map_Reserve"] = ("daily", "地图简报", "战区简报 · 储备站"),
		["Map_Lighthouse"] = ("daily", "地图简报", "战区简报 · 灯塔"),
		["Map_Streets"] = ("daily", "地图简报", "战区简报 · 塔科夫街区"),
		["Map_Labs"] = ("daily", "地图简报", "战区简报 · 实验室")
	};

	private static readonly Dictionary<string, string> CmdrSquadCallLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["deploy_low"] = "小队出击动员 · 标准",
		["deploy_high"] = "小队出击动员 · 铭契",
		["patrol_low"] = "小队巡逻整队 · 标准",
		["patrol_high"] = "小队巡逻关怀 · 铭契",
		["combat_low"] = "小队接敌号令 · 标准",
		["combat_high"] = "小队接敌协同 · 铭契",
		["exfil_low"] = "小队撤离集结 · 标准",
		["exfil_high"] = "小队撤离归途 · 铭契"
	};

	private static readonly (string Stage, string Label)[] RefitArchiveLabels = new(string, string)[8]
	{
		("standby", "入席"),
		("neutral", "出击准备"),
		("deploy", "出击确认"),
		("deploy_high", "出击确认·铭契"),
		("gift", "收礼"),
		("gift_high", "收礼·铭契"),
		("levelup", "好感提升"),
		("vow", "誓约")
	};

	private RefitManifest refit;

	internal static Gfl2InteractionEngine Instance { get; private set; }

	internal bool IsReady => manifest != null;

	internal bool IsSequencePlaying
	{
		get
		{
			if (activeQueue.Count <= 0)
			{
				return Time.unscaledTime < nextTurnAt;
			}
			return true;
		}
	}

	internal bool HandledDeploymentThisRaid { get; private set; }

	internal float LastScenePlayedAt { get; private set; } = -999f;

	internal SquadInteractiveDirector TacticalDirector { get; private set; }

	internal Gfl2InteractionEngine(DestroyerAppearance plugin, string pluginDirectory)
	{
		owner = plugin;
		Instance = this;
		LoadManifest(Path.Combine(pluginDirectory, "Audio", "interactions-v2.json"));
		LoadRescueManifest(Path.Combine(pluginDirectory, "Audio", "interactions-rescue.json"));
		LoadRefitManifest(Path.Combine(pluginDirectory, "Audio", "interactions-refit.json"));
		TacticalDirector = new SquadInteractiveDirector(plugin, pluginDirectory);
		InstallExtraHooks();
	}

	private void LoadManifest(string path)
	{
		if (!File.Exists(path))
		{
			Plugin.Log?.LogWarning("interactions-v2.json not found at " + path);
			return;
		}
		try
		{
			manifest = JsonConvert.DeserializeObject<InteractionManifest>(File.ReadAllText(path));
			Plugin.Log?.LogInfo("Loaded GFL2 V2 Interaction Manifest (solo_duo=" + (manifest?.solo_duo?.Count).GetValueOrDefault() + ", golden_combos=" + (manifest?.golden_combos?.Length).GetValueOrDefault() + ", banter_pairs=" + (manifest?.doll_banter_pairs?.Length).GetValueOrDefault() + ").");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Failed to parse interactions-v2.json: " + ex.Message);
		}
	}

	private void LoadRescueManifest(string path)
	{
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			rescueManifest = JsonConvert.DeserializeObject<RescueInteractionManifest>(File.ReadAllText(path));
			Plugin.Log?.LogInfo("Loaded archive-only rescue voices (cmdr_to_doll=" + (rescueManifest?.cmdr_rescues_doll?.Count).GetValueOrDefault() + ", doll_to_cmdr=" + (rescueManifest?.doll_rescues_cmdr?.Count).GetValueOrDefault() + ", easter_pairs=" + (rescueManifest?.doll_easter_rescues?.Length).GetValueOrDefault() + ", generic_ally=" + (rescueManifest?.generic_ally_rescue?.Count).GetValueOrDefault() + ").");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Failed to parse interactions-rescue.json: " + ex.Message);
		}
	}

	private void InstallExtraHooks()
	{
		try
		{
			MethodInfo methodInfo = AccessTools.Method(typeof(Player.FirearmController), "CheckAmmo");
			if (methodInfo != null)
			{
				hooks.Patch(methodInfo, null, new HarmonyMethod(typeof(Gfl2InteractionEngine), "AfterCheckAmmo"));
			}
			MethodInfo methodInfo2 = AccessTools.Method(typeof(LootableContainer), "Interact", new Type[1] { typeof(InteractionResult) });
			if (methodInfo2 != null)
			{
				hooks.Patch(methodInfo2, null, new HarmonyMethod(typeof(Gfl2InteractionEngine), "AfterContainerInteract"));
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Optional interaction hook skipped: " + ex.GetBaseException().Message);
		}
	}

	private int CountConfiguredSortieEscorts(Player main)
	{
		try
		{
			if (main == null || main.Side == EPlayerSide.Savage)
			{
				return 0;
			}
			if (!EchelonSettings.Current.MasterEnabled || owner?.Assignments == null)
			{
				return 0;
			}
			if (!Singleton<IBotGame>.Instantiated || Singleton<IBotGame>.Instance?.BotsController?.BotSpawner == null)
			{
				return 0;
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
			return num;
		}
		catch
		{
			return 0;
		}
	}

	private SquadSnapshot CaptureSquad(GameWorld world, Player main)
	{
		SquadSnapshot result = new SquadSnapshot
		{
			Main = main,
			MainChoice = owner?.AudioChoice(main),
			AliveDollPlayers = new List<Player>(6),
			AliveDollIds = new List<string>(6),
			DollMap = new Dictionary<string, Player>(StringComparer.Ordinal)
		};
		result.MainCharId = result.MainChoice?.Character?.id ?? "";
		result.LocalIsCommander = string.Equals(result.MainCharId, "gfl2.commandermale.cn29186", StringComparison.Ordinal);
		result.LocalIsDoll = DollAffinityStore.IsPlayableDollId(result.MainCharId);
		if (result.LocalIsDoll)
		{
			result.AliveDollPlayers.Add(main);
			result.AliveDollIds.Add(result.MainCharId);
			result.DollMap[result.MainCharId] = main;
		}
		List<IPlayer> list = world?.RegisteredPlayers;
		if (list == null || main == null)
		{
			return result;
		}
		float num = 2304f;
		for (int i = 0; i < list.Count; i++)
		{
			Player player = list[i] as Player;
			if (player == null || (object)player == main)
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController == null || !healthController.IsAlive)
			{
				continue;
			}
			string equipment = player.PlayerBody?.Equipment?.Id.ToString();
			if (!owner.IsFriendlyActor(player.ProfileId, equipment, player))
			{
				continue;
			}
			result.TotalAliveFriendlyCompanionsMapWide++;
			if ((player.Position - main.Position).sqrMagnitude > num)
			{
				continue;
			}
			result.AliveFriendlyCompanions++;
			string text = owner.AudioChoice(player)?.Character?.id;
			if (!DollAffinityStore.IsPlayableDollId(text))
			{
				continue;
			}
			result.AliveDollPlayers.Add(player);
			if (!result.DollMap.TryGetValue(text, out var value) || (player.Position - main.Position).sqrMagnitude < (value.Position - main.Position).sqrMagnitude)
			{
				if (!result.DollMap.ContainsKey(text))
				{
					result.AliveDollIds.Add(text);
				}
				result.DollMap[text] = player;
			}
		}
		int num2 = 0;
		IReadOnlyList<EchelonMemberState> activeMembers = EchelonRuntime.ActiveMembers;
		for (int j = 0; j < activeMembers.Count; j++)
		{
			if (activeMembers[j] != null && activeMembers[j].IsAlive)
			{
				num2++;
			}
		}
		if (num2 > result.TotalAliveFriendlyCompanionsMapWide)
		{
			result.TotalAliveFriendlyCompanionsMapWide = num2;
		}
		int num3 = Math.Max(CountConfiguredSortieEscorts(main), result.TotalAliveFriendlyCompanionsMapWide);
		if (num3 > maxFriendlyCompanionsThisRaid)
		{
			maxFriendlyCompanionsThisRaid = num3;
		}
		result.MaxFriendlyCompanionsSeenThisRaid = maxFriendlyCompanionsThisRaid;
		return result;
	}

	private bool IsSoloDuoActive(in SquadSnapshot snap, out Player partnerPlayer, out string partnerCid, out SoloDuoBuckets buckets)
	{
		partnerPlayer = null;
		partnerCid = null;
		buckets = null;
		if (!snap.LocalIsCommander)
		{
			return false;
		}
		if (snap.TotalAliveFriendlyCompanionsMapWide != 1 || snap.MaxFriendlyCompanionsSeenThisRaid != 1 || snap.AliveFriendlyCompanions != 1 || snap.AliveDollPlayers.Count != 1)
		{
			return false;
		}
		partnerPlayer = snap.AliveDollPlayers[0];
		partnerCid = snap.AliveDollIds[0];
		if (manifest?.solo_duo != null && manifest.solo_duo.TryGetValue(partnerCid, out buckets))
		{
			return buckets != null;
		}
		return false;
	}

	private static bool EnemyMatchesSpec(WardrobeChoice enemyChoice, string[] allowedCharIds, string requiredSkinId)
	{
		if (enemyChoice?.Character == null || allowedCharIds == null || allowedCharIds.Length == 0)
		{
			return false;
		}
		string a = enemyChoice.Character.id ?? "";
		string a2 = enemyChoice.Skin?.id ?? "";
		bool flag = false;
		for (int i = 0; i < allowedCharIds.Length; i++)
		{
			if (string.Equals(a, allowedCharIds[i], StringComparison.Ordinal))
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			return false;
		}
		if (!string.IsNullOrEmpty(requiredSkinId) && !string.Equals(a2, requiredSkinId, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return true;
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

	private bool CheckAndSetCooldown(string key, float cooldownSec)
	{
		float unscaledTime = Time.unscaledTime;
		if (cooldowns.TryGetValue(key, out var value) && unscaledTime < value)
		{
			return false;
		}
		cooldowns[key] = unscaledTime + cooldownSec;
		return true;
	}

	private bool HasWavAudio(string wav)
	{
		if (!string.IsNullOrEmpty(wav) && owner?.Audio != null)
		{
			return owner.Audio.HasAudioFile(wav);
		}
		return false;
	}

	private bool HasAllTurnsAudio(TurnSpec[] specs)
	{
		if (specs == null || specs.Length == 0)
		{
			return false;
		}
		for (int i = 0; i < specs.Length; i++)
		{
			if (specs[i] == null || !HasWavAudio(specs[i].wav))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsAmbientScene(string label)
	{
		switch (label)
		{
		default:
			return label == "Interaction:DollBanter";
		case "Interaction:Deploy":
		case "Interaction:Patrol":
		case "Interaction:SquadCall":
			return true;
		}
	}

	private bool CanStartAmbient(string opener)
	{
		if (VoiceSceneRules.CanOpenAmbientScene(opener))
		{
			return !ambientOpeners.Contains(opener);
		}
		return false;
	}

	private bool ReadyForAmbient(TurnSpec[] turns)
	{
		if (HasAllTurnsAudio(turns))
		{
			return CanStartAmbient(turns[0]?.wav);
		}
		return false;
	}

	private bool StartTurnSequence(IList<ScheduledTurn> turns, bool abortOnCombat, string sceneLabel = "InteractionLine")
	{
		if (turns == null || turns.Count == 0 || owner?.Audio == null)
		{
			return false;
		}
		if (IsSequencePlaying)
		{
			return false;
		}
		string text = turns[0]?.Wav;
		bool flag = IsAmbientScene(sceneLabel);
		if (flag && !CanStartAmbient(text))
		{
			return false;
		}
		bool flag2 = owner.Audio.CommanderIsPresent();
		for (int i = 0; i < turns.Count; i++)
		{
			ScheduledTurn scheduledTurn = turns[i];
			if (scheduledTurn?.Actor == null || string.IsNullOrEmpty(scheduledTurn.Wav))
			{
				return false;
			}
			if (!owner.Audio.HasAudioFile(scheduledTurn.Wav))
			{
				return false;
			}
			if (scheduledTurn.Actor.HealthController != null && !scheduledTurn.Actor.HealthController.IsAlive)
			{
				return false;
			}
			if (!flag2 && DollAffinityStore.IsPlayableDollId(scheduledTurn.ExpectedCharId) && !CharacterAudio.AllowsExactAddress(scheduledTurn.Wav))
			{
				return false;
			}
			if (!string.IsNullOrEmpty(scheduledTurn.ExpectedCharId) && owner.AudioChoice(scheduledTurn.Actor)?.Character?.id != scheduledTurn.ExpectedCharId)
			{
				return false;
			}
			owner.Audio.Track(scheduledTurn.Actor);
		}
		activeQueue.Clear();
		for (int j = 0; j < turns.Count; j++)
		{
			activeQueue.Enqueue(turns[j]);
		}
		activeTurnIndex = 0;
		activeAbortOnCombat = abortOnCombat;
		activeSceneLabel = (string.IsNullOrEmpty(sceneLabel) ? "InteractionLine" : sceneLabel);
		nextTurnAt = Time.unscaledTime;
		bool num = PumpTurnQueue();
		if (num)
		{
			if (flag)
			{
				ambientOpeners.Add(text);
			}
			LastScenePlayedAt = Time.unscaledTime;
		}
		return num;
	}

	private bool PumpTurnQueue()
	{
		float unscaledTime = Time.unscaledTime;
		if (unscaledTime < nextTurnAt)
		{
			return true;
		}
		if (activeQueue.Count == 0)
		{
			return false;
		}
		if (activeAbortOnCombat && unscaledTime - lastCombatAt < 3.2f)
		{
			activeQueue.Clear();
			return false;
		}
		ScheduledTurn scheduledTurn = activeQueue.Dequeue();
		bool flag = activeTurnIndex > 0;
		activeTurnIndex++;
		if (scheduledTurn?.Actor == null || (scheduledTurn.Actor.HealthController != null && !scheduledTurn.Actor.HealthController.IsAlive))
		{
			activeQueue.Clear();
			return false;
		}
		WardrobeChoice wardrobeChoice = owner?.AudioChoice(scheduledTurn.Actor);
		if (wardrobeChoice?.Character == null)
		{
			activeQueue.Clear();
			return false;
		}
		if (!string.IsNullOrEmpty(scheduledTurn.ExpectedCharId) && !string.Equals(wardrobeChoice.Character.id, scheduledTurn.ExpectedCharId, StringComparison.Ordinal))
		{
			activeQueue.Clear();
			return false;
		}
		if (owner.Audio.PlayExactRelativeClip(scheduledTurn.Actor, scheduledTurn.Wav, scheduledTurn.Urgent || flag, out var clipDuration, activeSceneLabel))
		{
			LastScenePlayedAt = unscaledTime;
			nextTurnAt = unscaledTime + Mathf.Clamp(clipDuration, 0.55f, 18f) + 0.34f;
			return true;
		}
		activeQueue.Clear();
		return false;
	}

	internal void ResetRaidState(GameWorld world)
	{
		trackedWorld = world;
		maxFriendlyCompanionsThisRaid = 0;
		activeQueue.Clear();
		nextTurnAt = 0f;
		cooldowns.Clear();
		ambientOpeners.Clear();
		raidStableAt = -1f;
		lastCombatAt = -999f;
		lastRedirectedInteractionAt = -999f;
		lastGenericSquadResponderCid = "";
		nextPatrolSceneAt = Time.unscaledTime + 30f;
		nextEnvPollAt = Time.unscaledTime + 12f;
		HandledDeploymentThisRaid = false;
		LastScenePlayedAt = -999f;
		mapBriefingPlayed = false;
		weatherEasterPlayed = false;
		nvgEasterPlayed = false;
		overweightEasterPlayed = false;
		lastNvgState = false;
		clutchEligibleUntilHealed = false;
		clutchEligibleUntilTime = 0f;
		consecutiveEmptyContainers = 0;
		trackedExfilPoint = null;
		exfilFinishAt = -1f;
		exfilFinal5sPlayed = false;
		bossSpottedIds.Clear();
		bossClashedIds.Clear();
		bossKilledIds.Clear();
		inspectedContainerIds.Clear();
		cmdrKillWindow.Clear();
		TacticalDirector?.ResetRaidState();
	}

	internal void NotifyCombatActivity()
	{
		lastCombatAt = Time.unscaledTime;
		if (activeAbortOnCombat && activeQueue.Count > 0)
		{
			activeQueue.Clear();
		}
		TacticalDirector?.NotifyCombatActivity();
	}

	internal void Tick(GameWorld world, Player main, bool isRaidSettled)
	{
		if (manifest == null || world == null || main == null)
		{
			return;
		}
		if ((object)world != trackedWorld)
		{
			ResetRaidState(world);
		}
		if (!isRaidSettled)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		if (raidStableAt < 0f)
		{
			raidStableAt = unscaledTime;
			lastNvgState = ReadLocalNvgOn(main);
			nextPatrolSceneAt = unscaledTime + UnityEngine.Random.Range(68f, 92f);
			nextEnvPollAt = unscaledTime + 11f;
		}
		if (activeQueue.Count > 0 && unscaledTime >= nextTurnAt)
		{
			PumpTurnQueue();
		}
		TacticalDirector?.Tick(world, main, isRaidSettled);
		if (trackedExfilPoint != null && exfilFinishAt > 0f)
		{
			if (!(main.ExfiltrationPoint == trackedExfilPoint) && (trackedExfilPoint.Entered == null || !trackedExfilPoint.Entered.Contains(main)))
			{
				trackedExfilPoint = null;
				exfilFinishAt = -1f;
			}
			else
			{
				float num = exfilFinishAt - unscaledTime;
				if (!exfilFinal5sPlayed && num <= 5.3f && num >= 2f && !IsSequencePlaying && CaptureSquad(world, main).LocalIsCommander && TryPlayCmdrEaster(main, "Exfil_Final5s", 90f, VoiceFacts.None))
				{
					exfilFinal5sPlayed = true;
				}
			}
		}
		if (IsSequencePlaying)
		{
			return;
		}
		if (unscaledTime >= nextEnvPollAt)
		{
			nextEnvPollAt = unscaledTime + 2.5f;
			PollEnvironmentalEasterEggs(world, main, unscaledTime);
		}
		if (!IsSequencePlaying && unscaledTime >= nextPatrolSceneAt)
		{
			if (unscaledTime - lastCombatAt < 26f || (owner?.Audio != null && (owner.Audio.IsAnyFriendlySpeakingRightNow || unscaledTime - owner.Audio.LastLocalVoiceActivityTime < 14f)))
			{
				nextPatrolSceneAt = unscaledTime + 18f;
			}
			else if (TryPlayCalmPatrolInteraction(world, main) || EchelonBanterEngine.TryTriggerInteractivePairCheckIn(main, null))
			{
				nextPatrolSceneAt = unscaledTime + UnityEngine.Random.Range(98f, 140f);
			}
			else
			{
				nextPatrolSceneAt = unscaledTime + 45f;
			}
		}
	}

	internal bool TryTriggerNearbySquadInteraction(GameWorld world, Player main, Player initiator)
	{
		if (world == null || main == null || IsSequencePlaying)
		{
			return false;
		}
		if (raidStableAt < 0f || Time.unscaledTime - raidStableAt < 18f)
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (unscaledTime - lastCombatAt < 26f)
		{
			return false;
		}
		if (owner?.Audio != null && owner.Audio.IsAnyFriendlySpeakingRightNow)
		{
			return false;
		}
		if (unscaledTime - LastScenePlayedAt < 68f || unscaledTime - lastRedirectedInteractionAt < 68f)
		{
			return false;
		}
		if (TryPlayCalmPatrolInteraction(world, main) || EchelonBanterEngine.TryTriggerInteractivePairCheckIn(main, initiator))
		{
			lastRedirectedInteractionAt = unscaledTime;
			nextPatrolSceneAt = Mathf.Max(nextPatrolSceneAt, unscaledTime + UnityEngine.Random.Range(95f, 135f));
			return true;
		}
		return false;
	}

	internal bool TryHandleDeploymentGreeting(GameWorld world, Player main)
	{
		if (manifest == null || world == null || main == null)
		{
			return false;
		}
		SquadSnapshot snap = CaptureSquad(world, main);
		if (IsSoloDuoActive(in snap, out var partnerPlayer, out var partnerCid, out var buckets))
		{
			bool flag = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid);
			BranchSpec[] branches = (flag ? buckets.deploy_high : buckets.deploy_low);
			if (TryStartDollCmdrBranch("deploy:" + partnerCid + ":" + flag, branches, main, partnerPlayer, partnerCid, abortOnCombat: false, urgent: false, "Interaction:Deploy"))
			{
				HandledDeploymentThisRaid = true;
				return true;
			}
		}
		if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
		{
			bool flag2 = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)) == SquadAffinityState.AllHigh;
			if (snap.AliveDollIds.Count >= 2 && TryStartMatchingGoldenCombo(in snap, flag2, "deploy_combo", abortOnCombat: false, "Interaction:Deploy"))
			{
				HandledDeploymentThisRaid = true;
				return true;
			}
			if (!flag2 && snap.AliveDollIds.Count >= 2 && TryStartMatchingCanonicalSquad(in snap))
			{
				HandledDeploymentThisRaid = true;
				return true;
			}
			if (TryStartGenericCmdrSquadCall(in snap, flag2 ? "deploy_high" : "deploy_low", flag2, abortOnCombat: false, urgent: false, "Interaction:Deploy"))
			{
				HandledDeploymentThisRaid = true;
				return true;
			}
		}
		if (!snap.LocalIsCommander && snap.LocalIsDoll && snap.AliveDollIds.Count >= 3)
		{
			bool allHigh = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)) == SquadAffinityState.AllHigh;
			if (TryStartMatchingPureDollSquad(in snap, allHigh))
			{
				HandledDeploymentThisRaid = true;
				return true;
			}
		}
		return false;
	}

	private bool TryStartMatchingDollBanterPair(in SquadSnapshot snap)
	{
		if (manifest?.doll_banter_pairs == null || snap.AliveDollIds.Count < 2)
		{
			return false;
		}
		List<(string, BranchSpec[])> list = new List<(string, BranchSpec[])>(4);
		for (int i = 0; i < manifest.doll_banter_pairs.Length; i++)
		{
			BanterPairSpec banterPairSpec = manifest.doll_banter_pairs[i];
			if (banterPairSpec?.dolls != null && banterPairSpec.dolls.Length >= 2 && banterPairSpec.branches != null && banterPairSpec.branches.Length != 0 && snap.DollMap.TryGetValue(banterPairSpec.dolls[0], out var value) && snap.DollMap.TryGetValue(banterPairSpec.dolls[1], out var value2) && (value.Position - value2.Position).sqrMagnitude <= 576f && (value.Position - snap.Main.Position).sqrMagnitude <= 900f && (value2.Position - snap.Main.Position).sqrMagnitude <= 900f)
			{
				BranchSpec[] array = banterPairSpec.branches.Where((BranchSpec b) => ReadyForAmbient(b?.turns)).ToArray();
				if (array.Length != 0)
				{
					list.Add((banterPairSpec.id, array));
				}
			}
		}
		if (list.Count == 0)
		{
			return false;
		}
		int index = NextShuffledIndex("banter_pair_select:" + string.Join(",", snap.AliveDollIds), list.Count);
		(string, BranchSpec[]) tuple = list[index];
		int num = NextShuffledIndex("banter_branch:" + tuple.Item1, tuple.Item2.Length);
		return TryStartMultiDollBranch(tuple.Item2[num], in snap, abortOnCombat: true, urgent: false, "Interaction:DollBanter");
	}

	private bool TryPlayCalmPatrolInteraction(GameWorld world, Player main)
	{
		SquadSnapshot snap = CaptureSquad(world, main);
		if (snap.AliveFriendlyCompanions <= 0)
		{
			return false;
		}
		if (IsSoloDuoActive(in snap, out var partnerPlayer, out var partnerCid, out var buckets) && (partnerPlayer.Position - main.Position).sqrMagnitude <= 1024f)
		{
			bool flag = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid);
			BranchSpec[] branches = (flag ? buckets.patrol_high : buckets.patrol_low);
			return TryStartDollCmdrBranch("patrol:" + partnerCid + ":" + flag, branches, main, partnerPlayer, partnerCid, abortOnCombat: true);
		}
		if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
		{
			bool flag2 = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)) == SquadAffinityState.AllHigh;
			float value = UnityEngine.Random.value;
			if (snap.AliveDollIds.Count >= 2 && value < 0.42f && TryStartMatchingGoldenCombo(in snap, flag2, "patrol_combo", abortOnCombat: true))
			{
				return true;
			}
			if (snap.AliveDollIds.Count >= 2 && value < 0.72f && TryStartMatchingDollBanterPair(in snap))
			{
				return true;
			}
			if (TryStartGenericCmdrSquadCall(in snap, flag2 ? "patrol_high" : "patrol_low", flag2, abortOnCombat: true))
			{
				return true;
			}
			if (snap.AliveDollIds.Count >= 2)
			{
				return TryStartMatchingDollBanterPair(in snap);
			}
			return false;
		}
		if (!snap.LocalIsCommander && snap.AliveDollIds.Count >= 2)
		{
			if (snap.AliveDollIds.Count >= 3 && UnityEngine.Random.value < 0.35f)
			{
				SquadAffinityState squadAffinityState = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds));
				if (TryStartMatchingPureDollSquad(in snap, squadAffinityState == SquadAffinityState.AllHigh))
				{
					return true;
				}
			}
			if (TryStartMatchingDollBanterPair(in snap))
			{
				return true;
			}
		}
		return false;
	}

	internal bool TryHandleExfilLocated(GameWorld world, Player main, ExfiltrationPoint point)
	{
		if (manifest == null || world == null || main == null)
		{
			return false;
		}
		if (point != null && point.Settings != null && point.Settings.ExfiltrationTime >= 5.5f)
		{
			trackedExfilPoint = point;
			exfilFinishAt = Time.unscaledTime + point.Settings.ExfiltrationTime;
			exfilFinal5sPlayed = false;
		}
		SquadSnapshot snap = CaptureSquad(world, main);
		if (IsSoloDuoActive(in snap, out var partnerPlayer, out var partnerCid, out var buckets))
		{
			if (DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid) && TryStartDollCmdrBranch("exfil:" + partnerCid, buckets.exfil_high, main, partnerPlayer, partnerCid, abortOnCombat: false, urgent: true, "Interaction:Exfil"))
			{
				return true;
			}
			return false;
		}
		if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
		{
			bool flag = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)) == SquadAffinityState.AllHigh;
			if (TryStartGenericCmdrSquadCall(in snap, flag ? "exfil_high" : "exfil_low", flag, abortOnCombat: false, urgent: true, "Interaction:Exfil"))
			{
				return true;
			}
		}
		return false;
	}

	internal bool TryHandleEnemySpotted(GameWorld world, Player main, Player enemy)
	{
		if (manifest == null || world == null || main == null || enemy == null)
		{
			return false;
		}
		NotifyCombatActivity();
		string item = enemy.ProfileId ?? enemy.GetInstanceID().ToString();
		if (bossSpottedIds.Contains(item))
		{
			return false;
		}
		WardrobeChoice wardrobeChoice = owner?.AudioChoice(enemy);
		if (wardrobeChoice?.Character == null)
		{
			return false;
		}
		SquadSnapshot squadSnapshot = CaptureSquad(world, main);
		if (squadSnapshot.LocalIsCommander && manifest.cmdr_boss_encounters != null)
		{
			for (int i = 0; i < manifest.cmdr_boss_encounters.Length; i++)
			{
				CmdrBossSpec cmdrBossSpec = manifest.cmdr_boss_encounters[i];
				if (cmdrBossSpec != null && !string.IsNullOrEmpty(cmdrBossSpec.spot_wav) && EnemyMatchesSpec(wardrobeChoice, cmdrBossSpec.enemy_char_ids, cmdrBossSpec.enemy_skin_id))
				{
					if (squadSnapshot.TotalAliveFriendlyCompanionsMapWide == 0 && (cmdrBossSpec.spot_wav.EndsWith("cb01_t1.wav", StringComparison.OrdinalIgnoreCase) || cmdrBossSpec.spot_wav.EndsWith("cb03_t1.wav", StringComparison.OrdinalIgnoreCase)))
					{
						bossSpottedIds.Add(item);
						break;
					}
					bossSpottedIds.Add(item);
					List<ScheduledTurn> turns = new List<ScheduledTurn>(1)
					{
						new ScheduledTurn
						{
							Actor = main,
							ExpectedCharId = "gfl2.commandermale.cn29186",
							Wav = cmdrBossSpec.spot_wav,
							Urgent = true
						}
					};
					if (StartTurnSequence(turns, abortOnCombat: false))
					{
						return true;
					}
				}
			}
		}
		if (manifest.doll_boss_nemesis != null)
		{
			for (int j = 0; j < manifest.doll_boss_nemesis.Length; j++)
			{
				DollNemesisSpec dollNemesisSpec = manifest.doll_boss_nemesis[j];
				if (dollNemesisSpec?.engage_turns != null && dollNemesisSpec.engage_turns.Length != 0 && EnemyMatchesSpec(wardrobeChoice, dollNemesisSpec.enemy_char_ids, dollNemesisSpec.enemy_skin_id) && squadSnapshot.DollMap.TryGetValue(dollNemesisSpec.doll_char_id, out var value) && !((value.Position - enemy.Position).sqrMagnitude > 2916f))
				{
					bossSpottedIds.Add(item);
					bossClashedIds.Add(item);
					List<ScheduledTurn> list = new List<ScheduledTurn>(dollNemesisSpec.engage_turns.Length);
					for (int k = 0; k < dollNemesisSpec.engage_turns.Length; k++)
					{
						TurnSpec turnSpec = dollNemesisSpec.engage_turns[k];
						bool flag = string.Equals(turnSpec.role, "enemy", StringComparison.Ordinal);
						list.Add(new ScheduledTurn
						{
							Actor = (flag ? enemy : value),
							ExpectedCharId = (flag ? null : dollNemesisSpec.doll_char_id),
							Wav = turnSpec.wav,
							Urgent = true
						});
					}
					if (StartTurnSequence(list, abortOnCombat: false))
					{
						return true;
					}
				}
			}
		}
		return false;
	}

	internal void NotifyHostileDamagedOrEngaged(GameWorld world, Player main, Player enemy)
	{
		if (manifest == null || world == null || main == null || enemy == null)
		{
			return;
		}
		NotifyCombatActivity();
		if (IsSequencePlaying)
		{
			return;
		}
		string item = enemy.ProfileId ?? enemy.GetInstanceID().ToString();
		WardrobeChoice wardrobeChoice = owner?.AudioChoice(enemy);
		SquadSnapshot snap = CaptureSquad(world, main);
		if (wardrobeChoice?.Character != null && snap.LocalIsCommander && !bossClashedIds.Contains(item) && manifest.cmdr_boss_encounters != null)
		{
			for (int i = 0; i < manifest.cmdr_boss_encounters.Length; i++)
			{
				CmdrBossSpec cmdrBossSpec = manifest.cmdr_boss_encounters[i];
				if (cmdrBossSpec?.clash_turns != null && cmdrBossSpec.clash_turns.Length != 0 && EnemyMatchesSpec(wardrobeChoice, cmdrBossSpec.enemy_char_ids, cmdrBossSpec.enemy_skin_id) && !((main.Position - enemy.Position).sqrMagnitude > 2304f))
				{
					if (snap.TotalAliveFriendlyCompanionsMapWide == 0 && cmdrBossSpec.clash_turns.Any((TurnSpec ct) => ct != null && ct.wav != null && ct.wav.EndsWith("cb14_t2.wav", StringComparison.OrdinalIgnoreCase)))
					{
						bossClashedIds.Add(item);
						break;
					}
					bossSpottedIds.Add(item);
					bossClashedIds.Add(item);
					List<ScheduledTurn> list = new List<ScheduledTurn>(cmdrBossSpec.clash_turns.Length);
					for (int num = 0; num < cmdrBossSpec.clash_turns.Length; num++)
					{
						TurnSpec turnSpec = cmdrBossSpec.clash_turns[num];
						bool flag = string.Equals(turnSpec.speaker, "cmdr", StringComparison.Ordinal);
						list.Add(new ScheduledTurn
						{
							Actor = (flag ? main : enemy),
							ExpectedCharId = (flag ? "gfl2.commandermale.cn29186" : null),
							Wav = turnSpec.wav,
							Urgent = true
						});
					}
					if (StartTurnSequence(list, abortOnCombat: false))
					{
						return;
					}
				}
			}
		}
		if ((wardrobeChoice?.Character == null || bossClashedIds.Contains(item) || !TryHandleEnemySpotted(world, main, enemy)) && snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1 && CheckAndSetCooldown("squad_combat_call", 115f))
		{
			bool flag2 = ((DollAffinityStore.Instance == null) ? SquadAffinityState.AllLow : DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)) == SquadAffinityState.AllHigh;
			TryStartGenericCmdrSquadCall(in snap, flag2 ? "combat_high" : "combat_low", flag2, abortOnCombat: false, urgent: false, "Interaction:Combat");
		}
	}

	internal bool TryHandleEnemyKilled(GameWorld world, Player main, Player victim, IPlayer aggressor, EBodyPart bodyPart)
	{
		if (manifest == null || world == null || main == null || victim == null || aggressor == null)
		{
			return false;
		}
		NotifyCombatActivity();
		SquadSnapshot snap = CaptureSquad(world, main);
		bool flag = string.Equals(aggressor.ProfileId, main.ProfileId, StringComparison.Ordinal);
		if (!flag && !owner.IsFriendlyActor(aggressor.ProfileId, (aggressor as Player)?.PlayerBody?.Equipment?.Id.ToString(), aggressor as Player))
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		if (snap.LocalIsCommander && flag)
		{
			while (cmdrKillWindow.Count > 0 && unscaledTime - cmdrKillWindow.Peek() > 32f)
			{
				cmdrKillWindow.Dequeue();
			}
			cmdrKillWindow.Enqueue(unscaledTime);
		}
		string item = victim.ProfileId ?? victim.GetInstanceID().ToString();
		WardrobeChoice wardrobeChoice = owner?.AudioChoice(victim);
		if (wardrobeChoice?.Character != null && !bossKilledIds.Contains(item))
		{
			if (manifest.doll_boss_nemesis != null)
			{
				for (int i = 0; i < manifest.doll_boss_nemesis.Length; i++)
				{
					DollNemesisSpec dollNemesisSpec = manifest.doll_boss_nemesis[i];
					if (dollNemesisSpec != null && !string.IsNullOrEmpty(dollNemesisSpec.kill_wav) && EnemyMatchesSpec(wardrobeChoice, dollNemesisSpec.enemy_char_ids, dollNemesisSpec.enemy_skin_id) && snap.DollMap.TryGetValue(dollNemesisSpec.doll_char_id, out var value) && !(aggressor.ProfileId != value.ProfileId))
					{
						bossKilledIds.Add(item);
						List<ScheduledTurn> turns = new List<ScheduledTurn>(1)
						{
							new ScheduledTurn
							{
								Actor = value,
								ExpectedCharId = dollNemesisSpec.doll_char_id,
								Wav = dollNemesisSpec.kill_wav,
								Urgent = true
							}
						};
						if (StartTurnSequence(turns, abortOnCombat: false))
						{
							return true;
						}
					}
				}
			}
			if (snap.LocalIsCommander && flag && manifest.cmdr_boss_encounters != null)
			{
				for (int j = 0; j < manifest.cmdr_boss_encounters.Length; j++)
				{
					CmdrBossSpec cmdrBossSpec = manifest.cmdr_boss_encounters[j];
					if (cmdrBossSpec != null && !string.IsNullOrEmpty(cmdrBossSpec.kill_wav) && EnemyMatchesSpec(wardrobeChoice, cmdrBossSpec.enemy_char_ids, cmdrBossSpec.enemy_skin_id))
					{
						bossKilledIds.Add(item);
						List<ScheduledTurn> turns2 = new List<ScheduledTurn>(1)
						{
							new ScheduledTurn
							{
								Actor = main,
								ExpectedCharId = "gfl2.commandermale.cn29186",
								Wav = cmdrBossSpec.kill_wav,
								Urgent = true
							}
						};
						if (StartTurnSequence(turns2, abortOnCombat: false))
						{
							return true;
						}
					}
				}
			}
		}
		if (!IsSequencePlaying && snap.LocalIsCommander && snap.AliveDollIds.Count == 1 && DollAffinityStore.Instance != null && IsSoloDuoActive(in snap, out var partnerPlayer, out var partnerCid, out var buckets) && (flag || aggressor.ProfileId == partnerPlayer.ProfileId) && DollAffinityStore.Instance.IsHighAffinity(partnerCid) && (partnerPlayer.Position - main.Position).sqrMagnitude <= 900f && UnityEngine.Random.value <= 0.58f && CheckAndSetCooldown("coop_kill:" + partnerCid, 48f) && TryStartDollCmdrBranch("coop_kill:" + partnerCid, buckets.coop_kill_high, main, partnerPlayer, partnerCid, abortOnCombat: false, urgent: false, "Interaction:CoopKill"))
		{
			return true;
		}
		if (snap.LocalIsCommander && flag && !IsSequencePlaying)
		{
			float sqrMagnitude = (main.Position - victim.Position).sqrMagnitude;
			bool flag2 = bodyPart == EBodyPart.Head && sqrMagnitude >= 9025f;
			if (cmdrKillWindow.Count >= 5)
			{
				cmdrKillWindow.Clear();
				if (TryPlayCmdrEaster(main, "KillStreak_5", 120f, (VoiceFacts)(0x4000000L | (long)(flag2 ? 32768 : 0))))
				{
					return true;
				}
			}
			if (flag2 && TryPlayCmdrEaster(main, "LongHeadshot", 75f, VoiceFacts.Headshot))
			{
				return true;
			}
		}
		return false;
	}

	internal void NotifyLocalPlayerDamaged(GameWorld world, Player main, float actualHpLoss, float postCommonNorm)
	{
		if (manifest == null || world == null || main == null)
		{
			return;
		}
		NotifyCombatActivity();
		if (postCommonNorm <= 0.36f)
		{
			clutchEligibleUntilHealed = true;
			clutchEligibleUntilTime = Time.unscaledTime + 75f;
		}
		if (actualHpLoss >= 14f && !IsSequencePlaying)
		{
			SquadSnapshot snap = CaptureSquad(world, main);
			if ((!IsSoloDuoActive(in snap, out var partnerPlayer, out var partnerCid, out var buckets) || DollAffinityStore.Instance == null || !DollAffinityStore.Instance.IsHighAffinity(partnerCid) || !((partnerPlayer.Position - main.Position).sqrMagnitude <= 900f) || !CheckAndSetCooldown("protect_cmdr:" + partnerCid, 52f) || !TryStartDollCmdrBranch("protect_cmdr:" + partnerCid, buckets.protect_cmdr_high, main, partnerPlayer, partnerCid, abortOnCombat: false, urgent: true, "Interaction:ProtectCmdr")) && actualHpLoss >= 18f && snap.AliveDollIds.Count >= 1)
			{
				TacticalDirector?.TryTriggerProtectCommander(world, main);
			}
		}
	}

	internal bool TryHandleStartHeal(GameWorld world, Player main)
	{
		if (manifest == null || world == null || main == null || IsSequencePlaying)
		{
			return false;
		}
		float unscaledTime = Time.unscaledTime;
		SquadSnapshot snap = CaptureSquad(world, main);
		if (clutchEligibleUntilHealed && unscaledTime <= clutchEligibleUntilTime && unscaledTime - lastCombatAt >= 3.5f)
		{
			clutchEligibleUntilHealed = false;
			if (snap.LocalIsCommander)
			{
				if (TryPlayCmdrEaster(main, "Clutch_Survival", 95f, VoiceFacts.None))
				{
					return true;
				}
			}
			else if (TryPlayDollCategoryEaster(in snap, "Clutch_Survival", 95f, VoiceFacts.None))
			{
				return true;
			}
		}
		return false;
	}

	internal bool TryHandleItemFound(GameWorld world, Player main, Item item)
	{
		if (manifest == null || world == null || main == null || item == null)
		{
			return false;
		}
		consecutiveEmptyContainers = 0;
		if (IsSequencePlaying)
		{
			return false;
		}
		VoiceFacts facts;
		string text = VoiceSceneRules.LootCategory(item.TemplateId.ToString(), out facts);
		if (text == null)
		{
			return false;
		}
		SquadSnapshot snap = CaptureSquad(world, main);
		if (text == "Loot_Gold" && manifest.doll_easter_eggs?.duo_loot_gold != null && (!cooldowns.TryGetValue("loot_gold_duo", out var value) || Time.unscaledTime >= value))
		{
			for (int i = 0; i < manifest.doll_easter_eggs.duo_loot_gold.Length; i++)
			{
				DuoLootGoldSpec duoLootGoldSpec = manifest.doll_easter_eggs.duo_loot_gold[i];
				if (duoLootGoldSpec?.turns != null && duoLootGoldSpec.turns.Length >= 2 && VoiceSceneRules.Eligible(duoLootGoldSpec.turns[0]?.wav, facts) && VoiceSceneRules.Eligible(duoLootGoldSpec.turns[1]?.wav, facts) && snap.DollMap.TryGetValue(duoLootGoldSpec.finder, out var value2) && snap.DollMap.TryGetValue(duoLootGoldSpec.partner, out var value3) && (value2.Position - value3.Position).sqrMagnitude <= 400f)
				{
					List<ScheduledTurn> turns = new List<ScheduledTurn>(2)
					{
						new ScheduledTurn
						{
							Actor = value2,
							ExpectedCharId = duoLootGoldSpec.finder,
							Wav = duoLootGoldSpec.turns[0].wav
						},
						new ScheduledTurn
						{
							Actor = value3,
							ExpectedCharId = duoLootGoldSpec.partner,
							Wav = duoLootGoldSpec.turns[1].wav
						}
					};
					if (StartTurnSequence(turns, abortOnCombat: true))
					{
						cooldowns["loot_gold_duo"] = Time.unscaledTime + 55f;
						return true;
					}
				}
			}
		}
		if (snap.LocalIsCommander && (snap.AliveDollIds.Count == 0 || UnityEngine.Random.value < 0.65f) && TryPlayCmdrEaster(main, text, 38f, facts))
		{
			return true;
		}
		return TryPlayDollCategoryEaster(in snap, text, 38f, facts);
	}

	private void PollEnvironmentalEasterEggs(GameWorld world, Player main, float now)
	{
		if (now - lastCombatAt < 10f)
		{
			return;
		}
		SquadSnapshot snap = CaptureSquad(world, main);
		if (!mapBriefingPlayed && WardrobeVoiceEvents.HasDeploymentGreetingCompleted && now - WardrobeVoiceEvents.DeploymentGreetingCompletedAt >= 9f && now - raidStableAt <= 85f && snap.LocalIsCommander)
		{
			mapBriefingPlayed = true;
			string text = MapLocationIdToBriefingKey(world.LocationId);
			if (!string.IsNullOrEmpty(text) && TryPlayCmdrEaster(main, text, 999f, VoiceFacts.None))
			{
				return;
			}
		}
		bool flag = ReadLocalNvgOn(main);
		WeatherController instance = WeatherController.Instance;
		bool flag2 = (instance != null && instance.SunHeight < -0.08f) || string.Equals(world.LocationId, "factory4_night", StringComparison.OrdinalIgnoreCase);
		VoiceFacts facts = (VoiceFacts)(0x200000L | (long)(flag2 ? 4194304 : 0));
		if (flag && !lastNvgState && !nvgEasterPlayed)
		{
			nvgEasterPlayed = true;
			lastNvgState = true;
			if ((snap.LocalIsCommander && TryPlayCmdrEaster(main, "Night_NVG", 180f, facts)) || TryPlayDollCategoryEaster(in snap, "Night_NVG", 180f, facts))
			{
				return;
			}
		}
		lastNvgState = flag;
		if (!nvgEasterPlayed && now - raidStableAt >= 32f && !snap.LocalIsCommander && flag2)
		{
			nvgEasterPlayed = true;
			if (TryPlayDollCategoryEaster(in snap, "Night_NVG", 300f, VoiceFacts.Night))
			{
				return;
			}
		}
		if (!weatherEasterPlayed && now - raidStableAt >= 26f)
		{
			IWeatherCurve weatherCurve = WeatherController.Instance?.WeatherCurve;
			VoiceFacts voiceFacts = ((weatherCurve != null) ? VoiceSceneRules.Weather(weatherCurve.Rain, weatherCurve.Fog, world.LocationId) : VoiceFacts.None);
			if (voiceFacts != VoiceFacts.None && ((snap.LocalIsCommander && TryPlayCmdrEaster(main, "Weather_RainFog", 300f, voiceFacts)) || ((voiceFacts & VoiceFacts.Rain) != VoiceFacts.None && TryPlayDollCategoryEaster(in snap, "Weather_Rain", 300f, voiceFacts))))
			{
				weatherEasterPlayed = true;
				return;
			}
		}
		if (!overweightEasterPlayed && snap.LocalIsCommander && now - raidStableAt >= 35f && ((main.Physical != null) ? main.Physical.PreviousWeight : 0f) >= 53f)
		{
			overweightEasterPlayed = true;
			TryPlayCmdrEaster(main, "Overweight", 300f, VoiceFacts.None);
		}
	}

	private static string MapLocationIdToBriefingKey(string locationId)
	{
		if (string.IsNullOrEmpty(locationId))
		{
			return null;
		}
		string text = locationId.ToLowerInvariant();
		if (text.Contains("sandbox") || text.Contains("groundzero"))
		{
			return "Map_GroundZero";
		}
		if (text.Contains("factory"))
		{
			return "Map_Factory";
		}
		if (text.Contains("woods"))
		{
			return "Map_Woods";
		}
		if (text == "bigmap" || text.Contains("custom"))
		{
			return "Map_Customs";
		}
		if (text.Contains("interchange"))
		{
			return "Map_Interchange";
		}
		if (text.Contains("streets") || text.Contains("tarkovstreets"))
		{
			return "Map_Streets";
		}
		if (text.Contains("laboratory") || text == "labs")
		{
			return "Map_Labs";
		}
		if (text.Contains("rezerv") || text.Contains("reserve"))
		{
			return "Map_Reserve";
		}
		if (text.Contains("shoreline"))
		{
			return "Map_Shoreline";
		}
		if (text.Contains("lighthouse"))
		{
			return "Map_Lighthouse";
		}
		return null;
	}

	private static bool ReadLocalNvgOn(Player main)
	{
		try
		{
			Item item = main?.Inventory?.Equipment?.GetSlot(EquipmentSlot.Headwear)?.ContainedItem;
			if (item == null)
			{
				return false;
			}
			NightVisionComponent nightVisionComponent = item.GetItemComponentsInChildren<NightVisionComponent>().FirstOrDefault();
			return nightVisionComponent?.Togglable != null && nightVisionComponent.Togglable.On;
		}
		catch
		{
			return false;
		}
	}

	private bool TryPlayCmdrEaster(Player main, string key, float cooldownSec, VoiceFacts facts = VoiceFacts.None)
	{
		if (manifest?.cmdr_easter_eggs == null || !manifest.cmdr_easter_eggs.TryGetValue(key, out var value) || value == null || value.Length == 0)
		{
			return false;
		}
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		bool soloNoCompanions = false;
		if (gameWorld != null && main != null)
		{
			SquadSnapshot squadSnapshot = CaptureSquad(gameWorld, main);
			soloNoCompanions = squadSnapshot.TotalAliveFriendlyCompanionsMapWide == 0 && squadSnapshot.MaxFriendlyCompanionsSeenThisRaid == 0;
		}
		string[] array = value.Where((string w) => HasWavAudio(w) && VoiceSceneRules.Eligible(w, facts) && (!soloNoCompanions || !w.EndsWith("map_groundzero_01.wav", StringComparison.OrdinalIgnoreCase))).ToArray();
		if (array.Length == 0 || !CheckAndSetCooldown("cmdr_easter:" + key, cooldownSec))
		{
			return false;
		}
		int num = NextShuffledIndex("cmdr_easter:" + key, array.Length);
		List<ScheduledTurn> list = new List<ScheduledTurn>(2)
		{
			new ScheduledTurn
			{
				Actor = main,
				ExpectedCharId = "gfl2.commandermale.cn29186",
				Wav = array[num],
				Urgent = false
			}
		};
		if (gameWorld != null && TacticalDirector != null && TacticalDirector.TryResolveCompanionTurnForCmdrEaster(gameWorld, main, key, out var replyDoll, out var replyCid, out var replyWav, facts))
		{
			list.Add(new ScheduledTurn
			{
				Actor = replyDoll,
				ExpectedCharId = replyCid,
				Wav = replyWav,
				Urgent = false
			});
		}
		bool abortOnCombat = !key.StartsWith("Map_", StringComparison.OrdinalIgnoreCase) && key != "KillStreak_5" && key != "LongHeadshot" && key != "Exfil_Final5s";
		return StartTurnSequence(list, abortOnCombat, "Interaction:CmdrEaster:" + key);
	}

	private bool TryPlayDollCategoryEaster(in SquadSnapshot snap, string category, float cooldownSec, VoiceFacts facts = VoiceFacts.None)
	{
		if (manifest?.doll_easter_eggs?.solo_by_category == null)
		{
			return false;
		}
		if (!manifest.doll_easter_eggs.solo_by_category.TryGetValue(category, out var value) || value == null)
		{
			return false;
		}
		List<(Player, string, string[])> list = new List<(Player, string, string[])>(4);
		foreach (KeyValuePair<string, Player> item in snap.DollMap)
		{
			if (value.TryGetValue(item.Key, out var value2) && value2 != null && value2.Length != 0)
			{
				string[] array = value2.Where((string w) => HasWavAudio(w) && VoiceSceneRules.Eligible(w, facts)).ToArray();
				if (array.Length != 0)
				{
					list.Add((item.Value, item.Key, array));
				}
			}
		}
		if (list.Count == 0 || !CheckAndSetCooldown("doll_easter:" + category, cooldownSec))
		{
			return false;
		}
		int index = NextShuffledIndex("doll_easter_who:" + category, list.Count);
		(Player, string, string[]) tuple = list[index];
		int num = NextShuffledIndex("doll_easter_wav:" + category + ":" + tuple.Item2, tuple.Item3.Length);
		List<ScheduledTurn> turns = new List<ScheduledTurn>(1)
		{
			new ScheduledTurn
			{
				Actor = tuple.Item1,
				ExpectedCharId = tuple.Item2,
				Wav = tuple.Item3[num],
				Urgent = false
			}
		};
		return StartTurnSequence(turns, abortOnCombat: true);
	}

	private bool TryStartDollCmdrBranch(string deckKey, BranchSpec[] branches, Player cmdr, Player doll, string dollCid, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:Patrol")
	{
		if (branches == null || branches.Length == 0 || cmdr == null || doll == null)
		{
			return false;
		}
		bool ambient = IsAmbientScene(sceneLabel);
		BranchSpec[] array = branches.Where((BranchSpec b) => (!ambient) ? HasAllTurnsAudio(b?.turns) : ReadyForAmbient(b?.turns)).ToArray();
		if (array.Length == 0)
		{
			return false;
		}
		int num = NextShuffledIndex(deckKey, array.Length);
		BranchSpec branchSpec = array[num];
		if (branchSpec?.turns == null || branchSpec.turns.Length == 0)
		{
			return false;
		}
		List<ScheduledTurn> list = new List<ScheduledTurn>(branchSpec.turns.Length);
		for (int num2 = 0; num2 < branchSpec.turns.Length; num2++)
		{
			TurnSpec turnSpec = branchSpec.turns[num2];
			bool flag = string.Equals(turnSpec.SpeakerId, "gfl2.commandermale.cn29186", StringComparison.Ordinal);
			if (!flag && turnSpec.SpeakerId != dollCid)
			{
				return false;
			}
			list.Add(new ScheduledTurn
			{
				Actor = (flag ? cmdr : doll),
				ExpectedCharId = (flag ? "gfl2.commandermale.cn29186" : dollCid),
				Wav = turnSpec.wav,
				Urgent = (urgent && num2 == 0)
			});
		}
		return StartTurnSequence(list, abortOnCombat, sceneLabel);
	}

	private bool TryStartMultiDollBranch(BranchSpec br, in SquadSnapshot snap, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:Patrol")
	{
		if (!HasAllTurnsAudio(br?.turns))
		{
			return false;
		}
		if (br.required_dolls != null)
		{
			for (int i = 0; i < br.required_dolls.Length; i++)
			{
				if (!snap.DollMap.ContainsKey(br.required_dolls[i]))
				{
					return false;
				}
			}
		}
		List<ScheduledTurn> list = new List<ScheduledTurn>(br.turns.Length);
		for (int j = 0; j < br.turns.Length; j++)
		{
			TurnSpec turnSpec = br.turns[j];
			Player value;
			if (string.Equals(turnSpec.SpeakerId, "gfl2.commandermale.cn29186", StringComparison.Ordinal))
			{
				if (!snap.LocalIsCommander)
				{
					return false;
				}
				value = snap.Main;
			}
			else if (!snap.DollMap.TryGetValue(turnSpec.SpeakerId, out value))
			{
				return false;
			}
			list.Add(new ScheduledTurn
			{
				Actor = value,
				ExpectedCharId = turnSpec.SpeakerId,
				Wav = turnSpec.wav,
				Urgent = (urgent && j == 0)
			});
		}
		return StartTurnSequence(list, abortOnCombat, sceneLabel);
	}

	private bool TryStartMatchingGoldenCombo(in SquadSnapshot snap, bool allHigh, string stageTag, bool abortOnCombat, string sceneLabel = "Interaction:Patrol")
	{
		if (manifest?.golden_combos == null)
		{
			return false;
		}
		if (!allHigh && sceneLabel == "Interaction:Patrol")
		{
			return false;
		}
		List<(string, BranchSpec)> list = new List<(string, BranchSpec)>(4);
		for (int i = 0; i < manifest.golden_combos.Length; i++)
		{
			ComboGroupSpec comboGroupSpec = manifest.golden_combos[i];
			BranchSpec[] array = ((!allHigh) ? comboGroupSpec?.low_branches : comboGroupSpec?.high_branches);
			if (array == null || array.Length == 0)
			{
				continue;
			}
			foreach (BranchSpec branchSpec in array)
			{
				if (branchSpec?.required_dolls == null || branchSpec.required_dolls.Length == 0 || !ReadyForAmbient(branchSpec.turns))
				{
					continue;
				}
				bool flag = true;
				for (int k = 0; k < branchSpec.required_dolls.Length; k++)
				{
					if (!snap.DollMap.ContainsKey(branchSpec.required_dolls[k]))
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					list.Add((comboGroupSpec.id, branchSpec));
				}
			}
		}
		if (list.Count == 0)
		{
			return false;
		}
		int maxSize = list.Max<(string, BranchSpec)>(((string Id, BranchSpec Branch) m) => m.Branch.required_dolls.Length);
		List<(string, BranchSpec)> list2 = list.Where<(string, BranchSpec)>(((string Id, BranchSpec Branch) m) => m.Branch.required_dolls.Length == maxSize).ToList();
		int index = NextShuffledIndex(stageTag + ":" + allHigh + ":" + list2[0].Item1, list2.Count);
		return TryStartMultiDollBranch(list2[index].Item2, in snap, abortOnCombat, urgent: false, sceneLabel);
	}

	private bool TryStartMatchingCanonicalSquad(in SquadSnapshot snap)
	{
		if (manifest?.canonical_cmdr_squads == null)
		{
			return false;
		}
		for (int i = 0; i < manifest.canonical_cmdr_squads.Length; i++)
		{
			CanonicalSquadSpec canonicalSquadSpec = manifest.canonical_cmdr_squads[i];
			if (canonicalSquadSpec?.required_dolls == null || !ReadyForAmbient(canonicalSquadSpec.turns))
			{
				continue;
			}
			bool flag = true;
			for (int j = 0; j < canonicalSquadSpec.required_dolls.Length; j++)
			{
				if (!snap.DollMap.ContainsKey(canonicalSquadSpec.required_dolls[j]))
				{
					flag = false;
					break;
				}
			}
			if (flag)
			{
				BranchSpec br = new BranchSpec
				{
					required_dolls = canonicalSquadSpec.required_dolls,
					turns = canonicalSquadSpec.turns
				};
				if (TryStartMultiDollBranch(br, in snap, abortOnCombat: true, urgent: false, "Interaction:Deploy"))
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool TryStartMatchingPureDollSquad(in SquadSnapshot snap, bool allHigh)
	{
		if (manifest?.pure_doll_squads == null)
		{
			return false;
		}
		for (int i = 0; i < manifest.pure_doll_squads.Length; i++)
		{
			ComboGroupSpec comboGroupSpec = manifest.pure_doll_squads[i];
			BranchSpec[] array = ((!allHigh) ? comboGroupSpec?.low_branches : comboGroupSpec?.high_branches);
			if (array == null || array.Length == 0)
			{
				continue;
			}
			List<BranchSpec> list = new List<BranchSpec>(2);
			foreach (BranchSpec branchSpec in array)
			{
				if (branchSpec?.required_dolls == null || !ReadyForAmbient(branchSpec.turns))
				{
					continue;
				}
				bool flag = true;
				for (int k = 0; k < branchSpec.required_dolls.Length; k++)
				{
					if (!snap.DollMap.ContainsKey(branchSpec.required_dolls[k]))
					{
						flag = false;
						break;
					}
				}
				if (flag)
				{
					list.Add(branchSpec);
				}
			}
			if (list.Count > 0)
			{
				int index = NextShuffledIndex("pure_squad:" + comboGroupSpec.id + ":" + allHigh, list.Count);
				if (TryStartMultiDollBranch(list[index], in snap, abortOnCombat: true))
				{
					return true;
				}
			}
		}
		return false;
	}

	private static string SquadCallReplyKind(string call)
	{
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(call);
		if (fileNameWithoutExtension.StartsWith("cmdr_deploy_", StringComparison.Ordinal))
		{
			return "Formation";
		}
		if (fileNameWithoutExtension.StartsWith("cmdr_combat_", StringComparison.Ordinal))
		{
			return "Assault";
		}
		if (fileNameWithoutExtension.StartsWith("cmdr_exfil_", StringComparison.Ordinal))
		{
			return "ExitLocated";
		}
		switch (fileNameWithoutExtension)
		{
		case "cmdr_patrol_low_02":
		case "cmdr_patrol_low_03":
			return "Defense";
		case "cmdr_patrol_high_03":
			return "Cmd_GoodWork";
		case "cmdr_patrol_high_01":
		case "cmdr_patrol_high_04":
			return "Together";
		default:
			return "QuickAck";
		}
	}

	private static bool SquadReplyCastPresent(string wav, IList<string> members)
	{
		switch (wav)
		{
		case "interactions/squad/doll_high/alva_01.wav":
			if (members.Contains("gfl2.voymastina.cn29186"))
			{
				return members.Contains("gfl2.koleda.cn29186");
			}
			return false;
		case "interactions/squad/doll_high/asteria_01.wav":
			if (members.Contains("gfl2.robella.cn29186"))
			{
				return members.Contains("gfl2.soppo.cn29186");
			}
			return false;
		case "interactions/squad/doll_high/cheyanne_01.wav":
			return members.Contains("gfl2.zhaohui.cn29186");
		case "interactions/squad/doll_high/voymastina_01.wav":
			return members.Contains("gfl2.alva.cn29186");
		default:
			return true;
		}
	}

	private string PickSquadCallReply(Player actor, string cid, string kind, bool high, IList<string> members)
	{
		SquadInteractiveDirector tacticalDirector = TacticalDirector;
		switch (kind)
		{
		case "ExitLocated":
			return owner.Audio.TryPickReadyVoiceBankClip(actor, "ExitLocated", "Roger");
		case "Formation":
		case "Together":
		{
			SquadGenericSpec squad_generic = manifest.squad_generic;
			string text = (high ? Choose(squad_generic.doll_replies_high, "high") : null);
			if (text == null && kind == "Formation")
			{
				text = Choose(squad_generic.doll_replies_low, "low");
			}
			if (text != null || kind == "Together")
			{
				return text;
			}
			kind = "Cmd_GreetingOrReady";
			break;
		}
		}
		string text2 = null;
		if (tacticalDirector != null && kind.StartsWith("Cmd_", StringComparison.Ordinal))
		{
			List<string> list = new List<string>(4);
			tacticalDirector.AppendRefitCommandCandidates(list, cid, kind, high, high, excludeBattlefieldKeywords: false, requireNoCommanderAddress: false);
			if (list.Count > 0)
			{
				text2 = list[NextShuffledIndex("squad_tac:" + cid + ":" + kind + ":" + high, list.Count)];
			}
		}
		else if (tacticalDirector != null)
		{
			text2 = tacticalDirector.TryPickWingmanChimeWav(cid, kind);
		}
		return text2 ?? tacticalDirector?.TryPickWingmanChimeWav(cid, "QuickAck") ?? owner.Audio.TryPickReadyVoiceBankClip(actor, "Roger");
		string Choose(Dictionary<string, string[]> byDoll, string tier)
		{
			if (byDoll == null || !byDoll.TryGetValue(cid, out var value) || value == null)
			{
				return null;
			}
			string[] array = value.Where((string w) => HasWavAudio(w) && SquadReplyCastPresent(w, members)).ToArray();
			if (array.Length == 0)
			{
				return null;
			}
			return array[NextShuffledIndex("squad_reply:" + cid + ":" + tier, array.Length)];
		}
	}

	private bool TryStartGenericCmdrSquadCall(in SquadSnapshot snap, string bucketKey, bool allHigh, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:SquadCall")
	{
		if (!snap.LocalIsCommander || snap.TotalAliveFriendlyCompanionsMapWide < 2)
		{
			return false;
		}
		SquadGenericSpec squadGenericSpec = manifest?.squad_generic;
		if (squadGenericSpec?.cmdr_calls == null || !squadGenericSpec.cmdr_calls.TryGetValue(bucketKey, out var value) || value == null || value.Length == 0)
		{
			return false;
		}
		bool hadSquadCasualty = snap.TotalAliveFriendlyCompanionsMapWide < snap.MaxFriendlyCompanionsSeenThisRaid;
		string[] array = value.Where((string w) => HasWavAudio(w) && (!IsAmbientScene(sceneLabel) || CanStartAmbient(w)) && (!hadSquadCasualty || !w.EndsWith("cmdr_exfil_high_01.wav", StringComparison.OrdinalIgnoreCase))).ToArray();
		if (array.Length == 0)
		{
			return false;
		}
		int num = NextShuffledIndex("squad_cmdr:" + bucketKey, array.Length);
		List<ScheduledTurn> list = new List<ScheduledTurn>(2)
		{
			new ScheduledTurn
			{
				Actor = snap.Main,
				ExpectedCharId = "gfl2.commandermale.cn29186",
				Wav = array[num],
				Urgent = urgent
			}
		};
		List<(string, Player, float)> list2 = new List<(string, Player, float)>(snap.DollMap.Count);
		foreach (KeyValuePair<string, Player> item2 in snap.DollMap)
		{
			if (!(item2.Value == null))
			{
				float sqrMagnitude = (item2.Value.Position - snap.Main.Position).sqrMagnitude;
				if (!(sqrMagnitude > 1156f))
				{
					float item = sqrMagnitude + (string.Equals(item2.Key, lastGenericSquadResponderCid, StringComparison.Ordinal) ? 400f : 0f);
					list2.Add((item2.Key, item2.Value, item));
				}
			}
		}
		list2.Sort(((string Cid, Player Actor, float Score) a, (string Cid, Player Actor, float Score) b) => a.Score.CompareTo(b.Score));
		string kind = SquadCallReplyKind(array[num]);
		foreach (var item3 in list2)
		{
			string text = PickSquadCallReply(item3.Item2, item3.Item1, kind, allHigh, snap.AliveDollIds);
			if (!string.IsNullOrEmpty(text))
			{
				list.Add(new ScheduledTurn
				{
					Actor = item3.Item2,
					ExpectedCharId = item3.Item1,
					Wav = text
				});
				(lastGenericSquadResponderCid, _, _) = item3;
				break;
			}
		}
		if (snap.AliveDollIds.Count > 0 && list.Count < 2)
		{
			return false;
		}
		return StartTurnSequence(list, abortOnCombat, sceneLabel);
	}

	private static VoiceFacts MagazineFacts(Player player, Weapon weapon)
	{
		Magazine currentMagazine = weapon.GetCurrentMagazine();
		InventoryEquipment inventoryEquipment = player?.Inventory?.Equipment;
		if (currentMagazine == null || inventoryEquipment == null)
		{
			return VoiceFacts.None;
		}
		bool flag = false;
		foreach (Item allItem in inventoryEquipment.GetAllItems())
		{
			if (allItem is Magazine)
			{
				if (allItem != currentMagazine)
				{
					return VoiceFacts.None;
				}
				flag = true;
			}
		}
		if (!flag)
		{
			return VoiceFacts.None;
		}
		return VoiceFacts.LastMag;
	}

	private static void AfterCheckAmmo(Player.FirearmController __instance)
	{
		try
		{
			Gfl2InteractionEngine instance = Instance;
			if (instance == null || !instance.IsReady || instance.IsSequencePlaying || __instance?.Item == null)
			{
				return;
			}
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			Player player = gameWorld?.MainPlayer;
			if (!(gameWorld is HideoutGameWorld) && RaidWorldReady.IsBattleRaid && !(player == null) && (object)player.HandsController == __instance && instance.CaptureSquad(gameWorld, player).LocalIsCommander)
			{
				int currentMagazineCount = __instance.Item.GetCurrentMagazineCount();
				if (currentMagazineCount >= 1 && currentMagazineCount <= 5)
				{
					instance.TryPlayCmdrEaster(player, "LowMag_Check", 55f, MagazineFacts(player, __instance.Item));
				}
			}
		}
		catch
		{
		}
	}

	private static void AfterContainerInteract(LootableContainer __instance, InteractionResult interactionResult)
	{
		try
		{
			Gfl2InteractionEngine instance = Instance;
			if (instance == null || !instance.IsReady || instance.IsSequencePlaying || __instance == null || interactionResult == null || interactionResult.InteractionType != EInteractionType.Open)
			{
				return;
			}
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			Player player = gameWorld?.MainPlayer;
			if (gameWorld is HideoutGameWorld || !RaidWorldReady.IsBattleRaid || player == null || (player.Position - __instance.transform.position).sqrMagnitude > 20.25f)
			{
				return;
			}
			int instanceID = __instance.GetInstanceID();
			if (!instance.inspectedContainerIds.Add(instanceID))
			{
				return;
			}
			Item item = __instance.ItemOwner?.RootItem;
			if (item == null)
			{
				return;
			}
			if (item.GetAllItems().Count() - 1 <= 0)
			{
				instance.consecutiveEmptyContainers++;
				if (instance.consecutiveEmptyContainers >= 3)
				{
					instance.consecutiveEmptyContainers = 0;
					if (instance.CaptureSquad(gameWorld, player).LocalIsCommander)
					{
						instance.TryPlayCmdrEaster(player, "EmptyBox_3x", 120f, VoiceFacts.None);
					}
				}
			}
			else
			{
				instance.consecutiveEmptyContainers = 0;
			}
		}
		catch
		{
		}
	}

	private AuditionTurnInfo MakeAuditionTurn(string charId, string wav, string fallbackSpeaker = null)
	{
		string text = VoiceSubtitleOverlay.LookupSpeakerName(charId);
		if (string.IsNullOrEmpty(text))
		{
			WardrobeCharacter wardrobeCharacter = owner?.Catalog?.Manifest?.characters?.FirstOrDefault((WardrobeCharacter c) => c != null && c.id == charId);
			text = ((wardrobeCharacter != null) ? WardrobeAssignments.CleanEnemyDisplayName(wardrobeCharacter.name) : (fallbackSpeaker ?? "战术终端"));
		}
		return new AuditionTurnInfo
		{
			CharId = (charId ?? ""),
			SpeakerName = (text ?? "战术终端"),
			Wav = (wav ?? ""),
			AudioReady = HasWavAudio(wav)
		};
	}

	private AuditionTurnInfo[] ConvertTurns(TurnSpec[] specs, string doll = null, string enemy = null, string enemyName = null)
	{
		if (specs == null || specs.Length == 0)
		{
			return Array.Empty<AuditionTurnInfo>();
		}
		List<AuditionTurnInfo> list = new List<AuditionTurnInfo>(specs.Length);
		foreach (TurnSpec turnSpec in specs)
		{
			if (turnSpec != null && !string.IsNullOrEmpty(turnSpec.wav))
			{
				string text = turnSpec.SpeakerId;
				if (string.IsNullOrEmpty(text))
				{
					text = ((turnSpec.role == "doll") ? doll : ((turnSpec.role == "enemy") ? enemy : null));
				}
				AuditionTurnInfo auditionTurnInfo = MakeAuditionTurn(text, turnSpec.wav, turnSpec.speaker);
				if (turnSpec.role == "enemy" && !string.IsNullOrEmpty(enemyName))
				{
					auditionTurnInfo.SpeakerName = enemyName;
				}
				list.Add(auditionTurnInfo);
			}
		}
		return list.ToArray();
	}

	private string FormatDollGroupNames(IEnumerable<string> charIds, AuditionTurnInfo[] fallbackTurns = null)
	{
		List<string> list = new List<string>(4);
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		if (charIds != null)
		{
			foreach (string charId in charIds)
			{
				if (!string.IsNullOrEmpty(charId) && hashSet.Add(charId))
				{
					list.Add(VoiceSubtitleOverlay.LookupSpeakerName(charId, charId));
				}
			}
		}
		if (list.Count == 0 && fallbackTurns != null)
		{
			for (int i = 0; i < fallbackTurns.Length; i++)
			{
				string text = fallbackTurns[i]?.SpeakerName;
				if (!string.IsNullOrEmpty(text) && hashSet.Add(text))
				{
					list.Add(text);
				}
			}
		}
		if (list.Count <= 0)
		{
			return "战术小队";
		}
		return string.Join(" × ", list);
	}

	private string ResolveBossDisplayName(string[] enemyCharIds, string skinId)
	{
		if (enemyCharIds != null && !string.IsNullOrEmpty(skinId))
		{
			foreach (string id in enemyCharIds)
			{
				WardrobeCharacter wardrobeCharacter = owner?.Catalog?.Manifest?.characters?.FirstOrDefault((WardrobeCharacter ch) => ch?.id == id);
				WardrobeSkin wardrobeSkin = wardrobeCharacter?.skins?.FirstOrDefault((WardrobeSkin s) => s?.id == skinId);
				if (wardrobeSkin != null)
				{
					return WardrobeAssignments.CleanEnemyDisplayName(id.StartsWith("gfl2.enemy.", StringComparison.Ordinal) ? wardrobeSkin.name : wardrobeCharacter.name);
				}
			}
		}
		if (enemyCharIds != null)
		{
			foreach (string cid in enemyCharIds)
			{
				if (!string.IsNullOrEmpty(cid))
				{
					string text = VoiceSubtitleOverlay.LookupSpeakerName(cid);
					if (!string.IsNullOrEmpty(text))
					{
						return text;
					}
					WardrobeCharacter wardrobeCharacter2 = owner?.Catalog?.Manifest?.characters?.FirstOrDefault((WardrobeCharacter c) => c != null && c.id == cid);
					if (wardrobeCharacter2 != null)
					{
						return WardrobeAssignments.CleanEnemyDisplayName(wardrobeCharacter2.name);
					}
				}
			}
		}
		return "敌方首领";
	}

	private static void AppendScene(List<AuditionSceneInfo> list, string cat, string badge, string title, AuditionTurnInfo[] turns)
	{
		if (turns == null || turns.Length == 0)
		{
			return;
		}
		bool audioReady = true;
		for (int i = 0; i < turns.Length; i++)
		{
			if (turns[i] == null || !turns[i].AudioReady)
			{
				audioReady = false;
				break;
			}
		}
		list.Add(new AuditionSceneInfo
		{
			Category = cat,
			Badge = badge,
			Title = title,
			Turns = turns,
			AudioReady = audioReady
		});
	}

	internal List<AuditionSceneInfo> CollectAuditionScenes(string charId, WardrobeChoice enemyChoice = null)
	{
		List<AuditionSceneInfo> list = new List<AuditionSceneInfo>(96);
		if (string.IsNullOrEmpty(charId))
		{
			return list;
		}
		bool isCmdr = string.Equals(charId, "gfl2.commandermale.cn29186", StringComparison.Ordinal);
		bool isEnemy = enemyChoice != null || charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal);
		if (isCmdr)
		{
			SortedSet<string> sortedSet = new SortedSet<string>(StringComparer.Ordinal);
			if (manifest?.solo_duo != null)
			{
				sortedSet.UnionWith(manifest.solo_duo.Keys);
			}
			if (rescueManifest?.cmdr_rescues_doll != null)
			{
				sortedSet.UnionWith(rescueManifest.cmdr_rescues_doll.Keys);
			}
			if (rescueManifest?.doll_rescues_cmdr != null)
			{
				sortedSet.UnionWith(rescueManifest.doll_rescues_cmdr.Keys);
			}
			foreach (string item in sortedSet)
			{
				AddPartner(item);
			}
		}
		else if (!isEnemy)
		{
			AddPartner(charId);
			string fallbackSpeaker = VoiceSubtitleOverlay.LookupSpeakerName(charId, "战术人形");
			if (rescueManifest != null)
			{
				if (rescueManifest.generic_ally_rescue != null && rescueManifest.generic_ally_rescue.TryGetValue(charId, out var value) && value != null)
				{
					if (!string.IsNullOrEmpty(value.rescue_ally_wav))
					{
						AppendScene(list, "rescue", "友军施救", "战地拉起倒地队友", new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value.rescue_ally_wav, fallbackSpeaker) });
					}
					if (!string.IsNullOrEmpty(value.rescued_by_ally_wav))
					{
						AppendScene(list, "rescue", "获救致谢", "被队友拉起后致谢", new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value.rescued_by_ally_wav, fallbackSpeaker) });
					}
				}
				if (rescueManifest.doll_easter_rescues != null)
				{
					for (int i = 0; i < rescueManifest.doll_easter_rescues.Length; i++)
					{
						RescueEasterPairSpec rescueEasterPairSpec = rescueManifest.doll_easter_rescues[i];
						if (rescueEasterPairSpec?.turns != null && (!(rescueEasterPairSpec.rescuer != charId) || !(rescueEasterPairSpec.rescued != charId)))
						{
							AuditionTurnInfo[] array = ConvertTurns(rescueEasterPairSpec.turns);
							if (array.Length != 0)
							{
								bool num = rescueEasterPairSpec.rescuer == charId;
								string text = VoiceSubtitleOverlay.LookupSpeakerName(num ? rescueEasterPairSpec.rescued : rescueEasterPairSpec.rescuer, "队友");
								string badge = (num ? "互救彩蛋·施救" : "互救彩蛋·获救");
								string title = (num ? ("战地互救 · 救起" + text) : ("战地互救 · 由" + text + "救起"));
								AppendScene(list, "rescue", badge, title, array);
							}
						}
					}
				}
			}
			DollEasterSpec dollEasterSpec = manifest?.doll_easter_eggs;
			if (dollEasterSpec != null)
			{
				if (dollEasterSpec.mutual_heal_healers != null && dollEasterSpec.mutual_heal_healers.TryGetValue(charId, out var value2) && !string.IsNullOrEmpty(value2))
				{
					AppendScene(list, "rescue", "战地包扎", "为受伤队友紧急包扎", new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value2, fallbackSpeaker) });
				}
				if (dollEasterSpec.mutual_heal_thanks != null && dollEasterSpec.mutual_heal_thanks.TryGetValue(charId, out var value3) && !string.IsNullOrEmpty(value3))
				{
					AppendScene(list, "rescue", "包扎致谢", "接受队友医疗包扎致谢", new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value3, fallbackSpeaker) });
				}
			}
		}
		if (!isEnemy)
		{
			AppendRefitArchive(list, charId);
		}
		if (manifest == null)
		{
			return list;
		}
		if (manifest.canonical_cmdr_squads != null)
		{
			CanonicalSquadSpec[] canonical_cmdr_squads = manifest.canonical_cmdr_squads;
			foreach (CanonicalSquadSpec canonicalSquadSpec in canonical_cmdr_squads)
			{
				if (canonicalSquadSpec?.turns != null && (isCmdr || (canonicalSquadSpec.required_dolls != null && canonicalSquadSpec.required_dolls.Contains(charId)) || canonicalSquadSpec.turns.Any((TurnSpec t) => t?.SpeakerId == charId)))
				{
					AuditionTurnInfo[] array2 = ConvertTurns(canonicalSquadSpec.turns);
					if (array2.Length != 0)
					{
						string text2 = FormatDollGroupNames(canonicalSquadSpec.required_dolls, array2);
						AppendScene(list, "squad", "经典小队", "小队集结 · " + text2, array2);
					}
				}
			}
		}
		if (!isEnemy && manifest.golden_combos != null)
		{
			ComboGroupSpec[] golden_combos = manifest.golden_combos;
			foreach (ComboGroupSpec comboGroupSpec in golden_combos)
			{
				if (comboGroupSpec == null)
				{
					continue;
				}
				if (comboGroupSpec.low_branches != null)
				{
					for (int num2 = 0; num2 < comboGroupSpec.low_branches.Length; num2++)
					{
						BranchSpec branchSpec = comboGroupSpec.low_branches[num2];
						if (branchSpec?.turns != null && branchSpec.turns.Any((TurnSpec t) => t?.SpeakerId == charId))
						{
							AuditionTurnInfo[] array3 = ConvertTurns(branchSpec.turns);
							string text3 = FormatDollGroupNames(branchSpec.required_dolls, array3);
							AppendScene(list, "squad", "协同组合·标准", text3 + ((comboGroupSpec.low_branches.Length > 1) ? (" · 其" + (num2 + 1)) : ""), array3);
						}
					}
				}
				if (comboGroupSpec.high_branches == null)
				{
					continue;
				}
				for (int num3 = 0; num3 < comboGroupSpec.high_branches.Length; num3++)
				{
					BranchSpec branchSpec2 = comboGroupSpec.high_branches[num3];
					if (branchSpec2?.turns != null && branchSpec2.turns.Any((TurnSpec t) => t?.SpeakerId == charId))
					{
						AuditionTurnInfo[] array4 = ConvertTurns(branchSpec2.turns);
						string text4 = FormatDollGroupNames(branchSpec2.required_dolls, array4);
						AppendScene(list, "squad", "协同组合·铭契", text4 + ((comboGroupSpec.high_branches.Length > 1) ? (" · 其" + (num3 + 1)) : ""), array4);
					}
				}
			}
		}
		if (!isCmdr && !isEnemy && manifest.pure_doll_squads != null)
		{
			ComboGroupSpec[] golden_combos = manifest.pure_doll_squads;
			foreach (ComboGroupSpec comboGroupSpec2 in golden_combos)
			{
				if (comboGroupSpec2 == null)
				{
					continue;
				}
				if (comboGroupSpec2.low_branches != null)
				{
					for (int num4 = 0; num4 < comboGroupSpec2.low_branches.Length; num4++)
					{
						BranchSpec branchSpec3 = comboGroupSpec2.low_branches[num4];
						if (branchSpec3?.turns != null && branchSpec3.turns.Any((TurnSpec t) => t?.SpeakerId == charId))
						{
							AuditionTurnInfo[] array5 = ConvertTurns(branchSpec3.turns);
							string text5 = FormatDollGroupNames(branchSpec3.required_dolls, array5);
							AppendScene(list, "squad", "同阵营小队", text5 + " · 标准协同", array5);
						}
					}
				}
				if (comboGroupSpec2.high_branches == null)
				{
					continue;
				}
				for (int num5 = 0; num5 < comboGroupSpec2.high_branches.Length; num5++)
				{
					BranchSpec branchSpec4 = comboGroupSpec2.high_branches[num5];
					if (branchSpec4?.turns != null && branchSpec4.turns.Any((TurnSpec t) => t?.SpeakerId == charId))
					{
						AuditionTurnInfo[] array6 = ConvertTurns(branchSpec4.turns);
						string text6 = FormatDollGroupNames(branchSpec4.required_dolls, array6);
						AppendScene(list, "squad", "同阵营小队·铭契", text6 + " · 默契协同", array6);
					}
				}
			}
		}
		if (!isCmdr && !isEnemy && manifest.doll_banter_pairs != null)
		{
			BanterPairSpec[] doll_banter_pairs = manifest.doll_banter_pairs;
			foreach (BanterPairSpec banterPairSpec in doll_banter_pairs)
			{
				if (banterPairSpec?.branches == null || ((banterPairSpec.dolls == null || !banterPairSpec.dolls.Contains(charId)) && !banterPairSpec.branches.Any((BranchSpec b) => b?.turns != null && b.turns.Any((TurnSpec t) => t?.SpeakerId == charId))))
				{
					continue;
				}
				string text7 = FormatDollGroupNames(banterPairSpec.dolls);
				for (int num6 = 0; num6 < banterPairSpec.branches.Length; num6++)
				{
					AuditionTurnInfo[] array7 = ConvertTurns(banterPairSpec.branches[num6]?.turns);
					if (array7.Length != 0)
					{
						AppendScene(list, "squad", "同伴闲聊", text7 + ((banterPairSpec.branches.Length > 1) ? (" · 对话" + (num6 + 1)) : ""), array7);
					}
				}
			}
		}
		if (manifest.squad_generic != null)
		{
			if (isCmdr && manifest.squad_generic.cmdr_calls != null)
			{
				foreach (KeyValuePair<string, string[]> cmdr_call in manifest.squad_generic.cmdr_calls)
				{
					if (cmdr_call.Value != null)
					{
						string value4;
						string text8 = (CmdrSquadCallLabels.TryGetValue(cmdr_call.Key, out value4) ? value4 : "小队战术号令");
						for (int num7 = 0; num7 < cmdr_call.Value.Length; num7++)
						{
							string text9 = ((cmdr_call.Value.Length > 1) ? (" · 其" + (num7 + 1)) : "");
							AppendScene(list, "squad", "通用小队号令", text8 + text9, new AuditionTurnInfo[1] { MakeAuditionTurn(charId, cmdr_call.Value[num7], "指挥官") });
						}
					}
				}
			}
			else if (!isEnemy)
			{
				if (manifest.squad_generic.doll_replies_low != null && manifest.squad_generic.doll_replies_low.TryGetValue(charId, out var value5) && value5 != null)
				{
					for (int num8 = 0; num8 < value5.Length; num8++)
					{
						AppendScene(list, "squad", "小队应答·标准", "响应指挥官号令（标准好感）" + ((value5.Length > 1) ? (" · 其" + (num8 + 1)) : ""), new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value5[num8]) });
					}
				}
				if (manifest.squad_generic.doll_replies_high != null && manifest.squad_generic.doll_replies_high.TryGetValue(charId, out var value6) && value6 != null)
				{
					for (int num9 = 0; num9 < value6.Length; num9++)
					{
						AppendScene(list, "squad", "小队应答·铭契", "响应指挥官号令（铭契好感）" + ((value6.Length > 1) ? (" · 其" + (num9 + 1)) : ""), new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value6[num9]) });
					}
				}
			}
		}
		if (isCmdr && manifest.cmdr_easter_eggs != null)
		{
			foreach (KeyValuePair<string, string[]> cmdr_easter_egg in manifest.cmdr_easter_eggs)
			{
				if (cmdr_easter_egg.Value != null)
				{
					(string, string, string) value7;
					(string, string, string) tuple = (EasterKeyLabels.TryGetValue(cmdr_easter_egg.Key, out value7) ? value7 : ("daily", "战局彩蛋", "特殊战况感言"));
					for (int num10 = 0; num10 < cmdr_easter_egg.Value.Length; num10++)
					{
						string text10 = ((cmdr_easter_egg.Value.Length > 1) ? (" · 其" + (num10 + 1)) : "");
						AppendScene(list, tuple.Item1, tuple.Item2, tuple.Item3 + text10, new AuditionTurnInfo[1] { MakeAuditionTurn(charId, cmdr_easter_egg.Value[num10], "指挥官") });
					}
				}
			}
		}
		if (!isCmdr && !isEnemy && manifest.doll_easter_eggs != null)
		{
			DollEasterSpec doll_easter_eggs = manifest.doll_easter_eggs;
			if (doll_easter_eggs.solo_by_category != null)
			{
				foreach (KeyValuePair<string, Dictionary<string, string[]>> item2 in doll_easter_eggs.solo_by_category)
				{
					if (item2.Value != null && item2.Value.TryGetValue(charId, out var value8) && value8 != null)
					{
						(string, string, string) value9;
						(string, string, string) tuple2 = (EasterKeyLabels.TryGetValue(item2.Key, out value9) ? value9 : ("loot", "战局彩蛋", "特殊战况触发"));
						for (int num11 = 0; num11 < value8.Length; num11++)
						{
							string text11 = ((value8.Length > 1) ? (" · 其" + (num11 + 1)) : "");
							AppendScene(list, tuple2.Item1, tuple2.Item2, tuple2.Item3 + text11, new AuditionTurnInfo[1] { MakeAuditionTurn(charId, value8[num11]) });
						}
					}
				}
			}
			if (doll_easter_eggs.duo_loot_gold != null)
			{
				DuoLootGoldSpec[] duo_loot_gold = doll_easter_eggs.duo_loot_gold;
				foreach (DuoLootGoldSpec duoLootGoldSpec in duo_loot_gold)
				{
					if (duoLootGoldSpec != null && (!(duoLootGoldSpec.finder != charId) || !(duoLootGoldSpec.partner != charId)))
					{
						AuditionTurnInfo[] array8 = ConvertTurns(duoLootGoldSpec.turns);
						if (array8.Length != 0)
						{
							string text12 = FormatDollGroupNames(new string[2] { duoLootGoldSpec.finder, duoLootGoldSpec.partner }, array8);
							AppendScene(list, "loot", "双人出金", "搜获高价物资互动 · " + text12, array8);
						}
					}
				}
			}
		}
		if (manifest.cmdr_boss_encounters != null)
		{
			CmdrBossSpec[] cmdr_boss_encounters = manifest.cmdr_boss_encounters;
			foreach (CmdrBossSpec cmdrBossSpec in cmdr_boss_encounters)
			{
				if (cmdrBossSpec != null && (isCmdr || EncounterInArchive(cmdrBossSpec.enemy_char_ids, cmdrBossSpec.enemy_skin_id)))
				{
					string text13 = ResolveBossDisplayName(cmdrBossSpec.enemy_char_ids, cmdrBossSpec.enemy_skin_id);
					if (isCmdr && !string.IsNullOrEmpty(cmdrBossSpec.spot_wav))
					{
						AppendScene(list, "squad", "首领目击", "遭遇强敌预警 · " + text13, new AuditionTurnInfo[1] { MakeAuditionTurn("gfl2.commandermale.cn29186", cmdrBossSpec.spot_wav, "指挥官") });
					}
					AuditionTurnInfo[] array9 = ConvertTurns(cmdrBossSpec.clash_turns);
					if (array9.Length != 0)
					{
						AppendScene(list, "squad", "首领交锋", "宿命交锋对话 · 指挥官 × " + text13, array9);
					}
					if (isCmdr && !string.IsNullOrEmpty(cmdrBossSpec.kill_wav))
					{
						AppendScene(list, "squad", "首领击破", "强敌讨伐确认 · " + text13, new AuditionTurnInfo[1] { MakeAuditionTurn("gfl2.commandermale.cn29186", cmdrBossSpec.kill_wav, "指挥官") });
					}
				}
			}
		}
		if (manifest.doll_boss_nemesis != null)
		{
			DollNemesisSpec[] doll_boss_nemesis = manifest.doll_boss_nemesis;
			foreach (DollNemesisSpec dollNemesisSpec in doll_boss_nemesis)
			{
				if (dollNemesisSpec != null && ((!isEnemy && dollNemesisSpec.doll_char_id == charId) || EncounterInArchive(dollNemesisSpec.enemy_char_ids, dollNemesisSpec.enemy_skin_id)))
				{
					string text14 = VoiceSubtitleOverlay.LookupSpeakerName(dollNemesisSpec.doll_char_id, "战术人形");
					string text15 = ResolveBossDisplayName(dollNemesisSpec.enemy_char_ids, dollNemesisSpec.enemy_skin_id);
					string enemy = (isEnemy ? charId : dollNemesisSpec.enemy_char_ids?.FirstOrDefault((string s) => !string.IsNullOrEmpty(s) && s.StartsWith("gfl2.enemy.", StringComparison.Ordinal)));
					AuditionTurnInfo[] array10 = ConvertTurns(dollNemesisSpec.engage_turns, dollNemesisSpec.doll_char_id, enemy, text15);
					if (array10.Length != 0)
					{
						AppendScene(list, "squad", "宿敌对决", "交火对决 · " + text14 + " × " + text15, array10);
					}
					if (!isEnemy && dollNemesisSpec.doll_char_id == charId && !string.IsNullOrEmpty(dollNemesisSpec.kill_wav))
					{
						AppendScene(list, "squad", "宿敌击破", "终结强敌 · 击败" + text15, new AuditionTurnInfo[1] { MakeAuditionTurn(dollNemesisSpec.doll_char_id, dollNemesisSpec.kill_wav, text14) });
					}
				}
			}
		}
		return list;
		void AddBranches(string cat, string badge2, string baseTitle, BranchSpec[] branches)
		{
			if (branches != null)
			{
				for (int k = 0; k < branches.Length; k++)
				{
					AuditionTurnInfo[] array11 = ConvertTurns(branches[k]?.turns);
					if (array11.Length != 0 && (!isCmdr || array11.Any((AuditionTurnInfo t) => t.CharId == charId)))
					{
						string text16 = ((branches.Length > 1) ? (" · 其" + (k + 1)) : "");
						AppendScene(list, cat, badge2, baseTitle + text16, array11);
					}
				}
			}
		}
		void AddPartner(string partnerId)
		{
			string text16 = VoiceSubtitleOverlay.LookupSpeakerName(partnerId, "战术人形");
			if (manifest?.solo_duo != null && manifest.solo_duo.TryGetValue(partnerId, out var value10) && value10 != null)
			{
				string text17 = (isCmdr ? (text16 + " · ") : "");
				AddBranches("solo", "独处·标准", text17 + "双人出击部署（标准好感）", value10.deploy_low);
				AddBranches("solo", "独处·标准", text17 + "双人巡逻闲聊（标准好感）", value10.patrol_low);
				AddBranches("solo", "独处·铭契", text17 + "双人出击部署（铭契好感）", value10.deploy_high);
				AddBranches("solo", "独处·铭契", text17 + "双人协力歼敌（铭契好感）", value10.coop_kill_high);
				AddBranches("solo", "独处·铭契", text17 + "护主紧急反击（铭契好感）", value10.protect_cmdr_high);
				AddBranches("solo", "独处·铭契", text17 + "双人静谧私语（铭契好感）", value10.patrol_high);
				AddBranches("solo", "独处·铭契", text17 + "携手撤离归途（铭契好感）", value10.exfil_high);
			}
			if (rescueManifest != null)
			{
				if (rescueManifest.cmdr_rescues_doll != null && rescueManifest.cmdr_rescues_doll.TryGetValue(partnerId, out var value11) && value11 != null)
				{
					if (value11.low?.turns != null)
					{
						AppendScene(list, "rescue", "获救·标准", "指挥官救起" + text16 + "（标准好感）", ConvertTurns(value11.low.turns));
					}
					if (value11.high?.turns != null)
					{
						AppendScene(list, "rescue", "获救·铭契", "指挥官救起" + text16 + "（铭契好感）", ConvertTurns(value11.high.turns));
					}
				}
				if (rescueManifest.doll_rescues_cmdr != null && rescueManifest.doll_rescues_cmdr.TryGetValue(partnerId, out var value12) && value12 != null)
				{
					if (value12.low?.turns != null)
					{
						AppendScene(list, "rescue", "救主·标准", text16 + "救起指挥官（标准好感）", ConvertTurns(value12.low.turns));
					}
					if (value12.high?.turns != null)
					{
						AppendScene(list, "rescue", "救主·铭契", text16 + "救起指挥官（铭契好感）", ConvertTurns(value12.high.turns));
					}
				}
			}
		}
		bool EncounterInArchive(string[] ids, string skin)
		{
			if (!isEnemy || ids == null)
			{
				return false;
			}
			if (enemyChoice == null)
			{
				return ids.Contains(charId);
			}
			if (!string.IsNullOrEmpty(skin) && !string.Equals(enemyChoice.Skin?.id, skin, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			if (ids.Contains(charId))
			{
				return true;
			}
			if (ids.Contains(enemyChoice.Character.id))
			{
				return !ids.Any((string x) => x != enemyChoice.Character.id && x.StartsWith("gfl2.enemy.", StringComparison.Ordinal) && owner.Audio.GetVoicePhrases(x) != null);
			}
			return false;
		}
	}

	private void AppendRefitArchive(List<AuditionSceneInfo> list, string charId)
	{
		if (refit == null)
		{
			return;
		}
		if (refit.singles.TryGetValue(charId, out var value) && value != null)
		{
			Dictionary<string, List<string>> dictionary = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
			List<string> list2 = new List<string>();
			(string, string)[] refitArchiveLabels = RefitArchiveLabels;
			for (int i = 0; i < refitArchiveLabels.Length; i++)
			{
				(string, string) tuple = refitArchiveLabels[i];
				if (!value.TryGetValue(tuple.Item1, out var value2) || value2 == null)
				{
					continue;
				}
				int num = 0;
				string[] array = value2;
				foreach (string text in array)
				{
					if (!string.IsNullOrEmpty(text))
					{
						if (!dictionary.TryGetValue(text, out var value3))
						{
							dictionary.Add(text, value3 = new List<string>());
							list2.Add(text);
						}
						List<string> list3 = value3;
						string item = tuple.Item2;
						object obj;
						if (value2.Length <= 1)
						{
							obj = "";
						}
						else
						{
							int num2 = ++num;
							obj = " " + num2;
						}
						list3.Add(item + (string)obj);
					}
				}
			}
			foreach (string item2 in list2)
			{
				AuditionTurnInfo auditionTurnInfo = MakeAuditionTurn(charId, item2);
				auditionTurnInfo.SubtitleOverride = RefitSubtitle(item2);
				AppendScene(list, "refit", "整备", string.Join(" / ", dictionary[item2]), new AuditionTurnInfo[1] { auditionTurnInfo });
			}
		}
		if (refit.scenes == null)
		{
			return;
		}
		RefitScene[] scenes = refit.scenes;
		foreach (RefitScene refitScene in scenes)
		{
			if (refitScene?.turns != null && refitScene.turns.Any((TurnSpec t) => t?.SpeakerId == charId))
			{
				AuditionTurnInfo[] array2 = ConvertTurns(refitScene.turns);
				AuditionTurnInfo[] array3 = array2;
				foreach (AuditionTurnInfo auditionTurnInfo2 in array3)
				{
					auditionTurnInfo2.SubtitleOverride = RefitSubtitle(auditionTurnInfo2.Wav);
				}
				string text2 = FormatDollGroupNames(array2.Select((AuditionTurnInfo t) => t.CharId), array2);
				AppendScene(list, "refit", "出击彩蛋", text2 + (refitScene.high_only ? " · 铭契" : ""), array2);
			}
		}
	}

	private void LoadRefitManifest(string path)
	{
		try
		{
			RefitManifest refitManifest = JsonConvert.DeserializeObject<RefitManifest>(File.ReadAllText(path));
			if (refitManifest == null || refitManifest.version != 1 || refitManifest.singles == null || refitManifest.scenes == null)
			{
				throw new InvalidDataException("Expected version 1 with singles and scenes");
			}
			refit = refitManifest;
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Refit voice list unavailable: " + ex.Message);
		}
	}

	internal string RefitSubtitle(string wav)
	{
		if (wav != null && refit?.subtitles != null && refit.subtitles.TryGetValue(wav, out var value))
		{
			return value;
		}
		return VoiceSubtitleOverlay.LookupSubtitleLine(wav);
	}

	private bool CanPlayRefitLine(string wav, bool includeCommander)
	{
		if (!HasWavAudio(wav))
		{
			return false;
		}
		string text = RefitSubtitle(wav);
		if (!string.IsNullOrWhiteSpace(text))
		{
			if (!includeCommander)
			{
				if (!JapaneseCommanderAddresses.Contains(wav))
				{
					return !VoiceSubtitleOverlay.ContainsCommanderAddressText(text);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal bool TryPickRefitDollWhisper(string dollCharId, string stage, bool highAffinity, bool commanderMode, out string wav)
	{
		wav = null;
		if (refit == null || string.IsNullOrEmpty(dollCharId) || string.IsNullOrEmpty(stage) || !refit.singles.TryGetValue(dollCharId, out var pools) || pools == null)
		{
			return false;
		}
		if (stage == "deploy" && !commanderMode)
		{
			stage = "neutral";
		}
		if (stage == "vow" && !highAffinity)
		{
			return false;
		}
		if (highAffinity && commanderMode)
		{
			wav = Pick(stage + "_high");
		}
		wav = wav ?? Pick(stage);
		if (wav == null && (stage == "deploy" || stage == "neutral"))
		{
			wav = Pick("standby");
		}
		if (wav == null && stage == "levelup")
		{
			wav = Pick("gift");
		}
		return wav != null;
		string Pick(string key)
		{
			if (!pools.TryGetValue(key, out var value) || value == null)
			{
				return null;
			}
			string[] array = value.Where((string w) => CanPlayRefitLine(w, commanderMode)).ToArray();
			if (array.Length == 0)
			{
				return null;
			}
			int num = NextShuffledIndex("refit:" + dollCharId + ":" + key, array.Length);
			return array[num];
		}
	}

	internal bool TryPickRefitSquadSynergy(IReadOnlyCollection<string> activeCharIds, bool includeCommander, string newlyActivatedCharId, Func<string, bool> isSynergyOffCooldown, out string synergyKey, out string synergyTitle, out AuditionTurnInfo[] turns)
	{
		synergyKey = null;
		synergyTitle = null;
		turns = null;
		if (refit == null || activeCharIds == null || activeCharIds.Count < 2 || !DollAffinityStore.IsPlayableDollId(newlyActivatedCharId))
		{
			return false;
		}
		HashSet<string> active = new HashSet<string>(activeCharIds, StringComparer.Ordinal);
		if (active.Count < 2 || !active.Contains(newlyActivatedCharId))
		{
			return false;
		}
		bool flag = DollAffinityStore.Instance != null && DollAffinityStore.Instance.EvaluateSquadConsistency(active.ToList()) == SquadAffinityState.AllHigh;
		List<RefitScene> list = new List<RefitScene>();
		int num = 0;
		RefitScene[] scenes = refit.scenes;
		foreach (RefitScene refitScene in scenes)
		{
			if (refitScene?.turns == null || refitScene.turns.Length < 2 || string.IsNullOrEmpty(refitScene.id) || (refitScene.needs_commander && !includeCommander) || (refitScene.high_only && !flag) || !refitScene.turns.Any((TurnSpec t) => t?.SpeakerId == newlyActivatedCharId) || refitScene.turns.Any((TurnSpec t) => t == null || !DollAffinityStore.IsPlayableDollId(t.SpeakerId) || !active.Contains(t.SpeakerId) || (!string.IsNullOrEmpty(t.speaker) && t.speaker != t.SpeakerId)))
			{
				continue;
			}
			int num2 = refitScene.turns.Select((TurnSpec t) => t.SpeakerId).Distinct().Count();
			int num3 = num2 * 2 + (refitScene.high_only ? 1 : 0);
			if (num2 >= 2 && num3 >= num && (isSynergyOffCooldown == null || isSynergyOffCooldown(refitScene.id)) && refitScene.turns.All((TurnSpec t) => CanPlayRefitLine(t.wav, includeCommander)))
			{
				if (num3 > num)
				{
					list.Clear();
					num = num3;
				}
				list.Add(refitScene);
			}
		}
		if (list.Count == 0)
		{
			return false;
		}
		RefitScene refitScene2 = list[UnityEngine.Random.Range(0, list.Count)];
		synergyKey = refitScene2.id;
		turns = ConvertTurns(refitScene2.turns);
		synergyTitle = FormatDollGroupNames(turns.Select((AuditionTurnInfo t) => t.CharId), turns);
		return true;
	}

	public void Dispose()
	{
		hooks.UnpatchSelf();
		activeQueue.Clear();
		TacticalDirector?.Dispose();
		TacticalDirector = null;
		if (Instance == this)
		{
			Instance = null;
		}
	}
}
