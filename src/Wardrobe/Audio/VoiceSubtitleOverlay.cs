using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class VoiceSubtitleOverlay : IDisposable
{
	[Serializable]
	private sealed class SubtitleCatalog
	{
		public int version;

		public Dictionary<string, string> speakers;

		public Dictionary<string, string> lines;

		public string[] grunts;
	}

	private sealed class ActiveEntry
	{
		public BaseSpeaker Speaker;

		public string SpeakerName;

		public string ColorHex;

		public string Text;

		public string FormattedText;

		public float StartTime;

		public float EndTime;

		public bool PersistOnDeath;

		public bool IsMenuAudition;
	}

	private sealed class RowWidgets
	{
		public GameObject Root;

		public CanvasGroup Group;

		public Image Backdrop;

		public TextMeshProUGUI Label;
	}

	private const string MiyakoPluginGuid = "top.himesamanoyume.miyakocarryservice";

	private const string ColorFriendly = "#7CE8FF";

	private const string ColorEnemyBoss = "#FF6B6B";

	private const string ColorEnemyFollower = "#FFB36B";

	private static readonly HashSet<WildSpawnType> UnderlyingBossRoles = new HashSet<WildSpawnType>
	{
		WildSpawnType.bossTagilla,
		WildSpawnType.bossTagillaAgro,
		WildSpawnType.infectedTagilla,
		WildSpawnType.bossKilla,
		WildSpawnType.bossKillaAgro,
		WildSpawnType.bossGluhar,
		WildSpawnType.bossKnight,
		WildSpawnType.bossPartisan,
		WildSpawnType.bossKojaniy,
		WildSpawnType.bossSanitar,
		WildSpawnType.bossBully,
		WildSpawnType.bossBoar,
		WildSpawnType.bossKolontay,
		WildSpawnType.bossZryachiy,
		WildSpawnType.sectantPriest,
		WildSpawnType.sectactPriestEvent,
		WildSpawnType.spiritWinter,
		WildSpawnType.spiritSpring
	};

	private static readonly HashSet<WildSpawnType> UnderlyingSpecialFollowerRoles = new HashSet<WildSpawnType>
	{
		WildSpawnType.followerBigPipe,
		WildSpawnType.followerBirdEye,
		WildSpawnType.followerSanitar,
		WildSpawnType.followerZryachiy,
		WildSpawnType.sectantPrizrak,
		WildSpawnType.sectantOni,
		WildSpawnType.sectantPredvestnik
	};

	private static readonly HashSet<WildSpawnType> IconicNativeBossRoles = new HashSet<WildSpawnType>
	{
		WildSpawnType.bossBoar,
		WildSpawnType.bossBully
	};

	private static readonly HashSet<string> EligibleEnemyBossVoiceKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"gfl2.enemy.voymastina", "gfl2.enemy.alva", "gfl2.enemy.mosinnagant", "gfl2.enemy.cf_sextans", "gfl2.enemy.cf_lose_sextans", "gfl2.enemy.cf_darture", "gfl2.enemy.aelg_cocoon", "gfl2.enemy.strange_doll", "gfl2.enemy.blackdivboss", "gfl2.enemy.annihilate999",
		"gfl2.enemy.untar_officer"
	};

	private static readonly HashSet<string> EligibleEnemyFollowerVoiceKeys = new HashSet<string>(StringComparer.Ordinal) { "gfl2.enemy.aelg_sia", "gfl2.enemy.aelg_gaia", "gfl2.enemy.aelg_cordyceps", "gfl2.enemy.enemy_groza", "gfl2.enemy.jle_oni_needle" };

	private static readonly Dictionary<EPhraseTrigger, string[]> KabanNativeLines = new Dictionary<EPhraseTrigger, string[]>
	{
		{
			EPhraseTrigger.OnFirstContact,
			new string[2] { "找到目标了，全员压上去！", "不长眼的家伙闯进车行了，干掉他！" }
		},
		{
			EPhraseTrigger.OnRepeatedContact,
			new string[2] { "人还在这边，别放跑了！", "又露头了，火力压制！" }
		},
		{
			EPhraseTrigger.OnFight,
			new string[2] { "给我按住他打！机枪压上去！", "把这帮杂碎轰成筛子！" }
		},
		{
			EPhraseTrigger.OnEnemyShot,
			new string[1] { "打中了，继续压着打！" }
		},
		{
			EPhraseTrigger.OnEnemyDown,
			new string[2] { "解决一个！", "躺下吧，下一个！" }
		},
		{
			EPhraseTrigger.EnemyDown,
			new string[1] { "放倒了！谁还敢来！" }
		},
		{
			EPhraseTrigger.OnEnemyGrenade,
			new string[2] { "手雷！快散开找掩体！", "操，雷过来了，趴下！" }
		},
		{
			EPhraseTrigger.OnGrenade,
			new string[1] { "吃我一雷！" }
		},
		{
			EPhraseTrigger.OnWeaponReload,
			new string[2] { "掩护我，换弹链！", "正在装弹，别停火！" }
		},
		{
			EPhraseTrigger.OnFriendlyDown,
			new string[2] { "兄弟倒了！给我往死里打！", "有人挂了，加紧火力！" }
		},
		{
			EPhraseTrigger.OnLostVisual,
			new string[1] { "人跑哪去了？搜出来！" }
		},
		{
			EPhraseTrigger.LostVisual,
			new string[1] { "视野丢了，留意两侧！" }
		},
		{
			EPhraseTrigger.StartHeal,
			new string[1] { "掩护我打针止血！" }
		},
		{
			EPhraseTrigger.HurtHeavy,
			new string[1] { "嘶……挨了重弹，妈的！" }
		},
		{
			EPhraseTrigger.HurtNearDeath,
			new string[1] { "咳……快撑不住了……掩护我！" }
		},
		{
			EPhraseTrigger.Provocation,
			new string[2] { "藏什么藏，滚出来单挑！", "这点本事也敢来我的地盘？" }
		},
		{
			EPhraseTrigger.Toxic,
			new string[1] { "缩头乌龟，出来受死！" }
		},
		{
			EPhraseTrigger.OnMutter,
			new string[2] { "这街区规矩我说了算。", "都给我打起精神看着点。" }
		}
	};

	private static readonly Dictionary<EPhraseTrigger, string[]> ReshalaNativeLines = new Dictionary<EPhraseTrigger, string[]>
	{
		{
			EPhraseTrigger.OnFirstContact,
			new string[2] { "有外人摸过来了，拦住他！", "发现入侵者！兄弟们顶上去！" }
		},
		{
			EPhraseTrigger.OnRepeatedContact,
			new string[1] { "他还在这儿，别让他跑了！" }
		},
		{
			EPhraseTrigger.OnFight,
			new string[2] { "开火！别让他靠近我！", "上啊！愣着干什么，给我打！" }
		},
		{
			EPhraseTrigger.OnEnemyShot,
			new string[1] { "打中他了！" }
		},
		{
			EPhraseTrigger.OnEnemyDown,
			new string[2] { "搞定一个！", "收拾干净了！" }
		},
		{
			EPhraseTrigger.EnemyDown,
			new string[1] { "哼，不自量力。" }
		},
		{
			EPhraseTrigger.OnEnemyGrenade,
			new string[2] { "手雷！快躲开！", "卧槽，雷！" }
		},
		{
			EPhraseTrigger.OnGrenade,
			new string[1] { "请他吃颗雷！" }
		},
		{
			EPhraseTrigger.OnWeaponReload,
			new string[1] { "帮我挡一下，我在换弹！" }
		},
		{
			EPhraseTrigger.OnFriendlyDown,
			new string[1] { "保镖倒了！你们顶住，我先退！" }
		},
		{
			EPhraseTrigger.OnLostVisual,
			new string[1] { "人呢？跑哪躲起来了？" }
		},
		{
			EPhraseTrigger.LostVisual,
			new string[1] { "看不见他了，小心摸背！" }
		},
		{
			EPhraseTrigger.StartHeal,
			new string[1] { "先给我拖住，我包扎一下！" }
		},
		{
			EPhraseTrigger.HurtHeavy,
			new string[1] { "痛死了！快掩护我撤！" }
		},
		{
			EPhraseTrigger.HurtNearDeath,
			new string[1] { "不行……我中弹太重了……救我！" }
		},
		{
			EPhraseTrigger.Provocation,
			new string[2] { "敢来宿舍楼闹事，真活腻了！", "海关这片地界归我管，滚出去！" }
		},
		{
			EPhraseTrigger.Toxic,
			new string[1] { "就这点胆子还想动我的货？" }
		},
		{
			EPhraseTrigger.OnMutter,
			new string[2] { "今晚的货可不能出半点岔子。", "盯紧大门和走廊。" }
		}
	};

	private static VoiceSubtitleOverlay instance;

	private static bool miyakoPatched;

	private readonly DestroyerAppearance owner;

	private readonly ConfigEntry<bool> enabledConfig;

	private readonly Dictionary<string, string> speakerNames = new Dictionary<string, string>(StringComparer.Ordinal);

	private readonly Dictionary<string, string> subtitleLines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> gruntFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<ActiveEntry> activeEntries = new List<ActiveEntry>(4);

	private GameObject canvasGo;

	private readonly RowWidgets[] rows = new RowWidgets[2];

	private TMP_FontAsset resolvedFont;

	private readonly string catalogPath;

	private bool catalogLoaded;

	private static readonly string[] BattlefieldOnlyKeywords = new string[19]
	{
		"撤离", "撤收", "敌影", "敌情", "射界", "枪线", "弹匣", "弹夹", "弹药", "换弹",
		"死角", "巡逻", "掩体", "火力", "手雷", "封锁区", "外勤", "泥水", "靴底"
	};

	private static FieldInfo PlayerSpeechSourceField => EftReflectionBindings.PlayerSpeechSourceField;

	internal static bool IsEnabled
	{
		get
		{
			if (instance != null)
			{
				return instance.enabledConfig.Value;
			}
			return false;
		}
	}

	private static bool IsCustomModBossRole(WildSpawnType r)
	{
		if (r == (WildSpawnType)848424)
		{
			return true;
		}
		string a = r.ToString();
		if (!string.Equals(a, "bossWedge", StringComparison.OrdinalIgnoreCase) && !string.Equals(a, "bossuntarofficer", StringComparison.OrdinalIgnoreCase))
		{
			return string.Equals(a, "bossuntarlead", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	internal VoiceSubtitleOverlay(DestroyerAppearance plugin, ConfigFile config, string pluginDirectory, Harmony harmony)
	{
		owner = plugin;
		catalogPath = Path.Combine(pluginDirectory, "Audio", "subtitles-zh.json");
		enabledConfig = config.Bind("Audio", "ShowVoiceSubtitles", defaultValue: true, "战局内同步显示友军、人形Boss及特殊跟班（及Kaban/Reshala）的中文语音字幕（敌方仅在真实可听范围内显示，三色区分友军/敌军/跟班）。");
		if (enabledConfig.Value)
		{
			LoadCatalog(catalogPath);
		}
		enabledConfig.SettingChanged += delegate
		{
			if (enabledConfig.Value && !catalogLoaded)
			{
				LoadCatalog(catalogPath);
			}
		};
		instance = this;
		InstallMiyakoBridge(harmony);
	}

	private void LoadCatalog(string path)
	{
		if (!File.Exists(path))
		{
			Plugin.Log?.LogWarning("Subtitle catalog not found at " + path);
			return;
		}
		try
		{
			SubtitleCatalog subtitleCatalog = JsonConvert.DeserializeObject<SubtitleCatalog>(File.ReadAllText(path));
			if (subtitleCatalog?.speakers != null)
			{
				foreach (KeyValuePair<string, string> speaker in subtitleCatalog.speakers)
				{
					if (!string.IsNullOrEmpty(speaker.Key) && !string.IsNullOrEmpty(speaker.Value))
					{
						speakerNames[speaker.Key] = speaker.Value;
					}
				}
			}
			if (subtitleCatalog?.lines != null)
			{
				foreach (KeyValuePair<string, string> line in subtitleCatalog.lines)
				{
					if (!string.IsNullOrEmpty(line.Key) && !string.IsNullOrEmpty(line.Value))
					{
						subtitleLines[line.Key.Replace('\\', '/')] = line.Value;
					}
				}
			}
			if (subtitleCatalog?.grunts != null)
			{
				for (int i = 0; i < subtitleCatalog.grunts.Length; i++)
				{
					if (!string.IsNullOrEmpty(subtitleCatalog.grunts[i]))
					{
						gruntFiles.Add(subtitleCatalog.grunts[i].Replace('\\', '/'));
					}
				}
			}
			JapaneseCommanderAddresses.RestoreOriginalCaptions(subtitleLines);
			catalogLoaded = true;
			Plugin.Log?.LogInfo("Loaded " + subtitleLines.Count + " GFL2 Chinese voice subtitles.");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Could not load subtitles-zh.json: " + ex.Message);
		}
	}

	private static void InstallMiyakoBridge(Harmony harmony)
	{
		if (miyakoPatched || harmony == null || !Chainloader.PluginInfos.TryGetValue("top.himesamanoyume.miyakocarryservice", out var value) || value?.Instance == null)
		{
			return;
		}
		try
		{
			Type type = value.Instance.GetType().Assembly.GetType("MiyakoCarryService.Client.Mgrs.SubtitlesMgr", throwOnError: false);
			if (type == null)
			{
				return;
			}
			MethodInfo methodInfo = null;
			MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo2 in methods)
			{
				if (methodInfo2.Name == "ShowMsg" && methodInfo2.GetParameters().Length == 3)
				{
					methodInfo = methodInfo2;
					break;
				}
			}
			if (!(methodInfo == null))
			{
				harmony.Patch(methodInfo, new HarmonyMethod(typeof(VoiceSubtitleOverlay), "OnMiyakoShowMsgPrefix"));
				miyakoPatched = true;
				Plugin.Log?.LogInfo("Bound MiyakoCarryService subtitle bridge for GFL2 Chinese voice lines.");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("MiyakoCarryService subtitle bridge unavailable: " + ex.GetBaseException().Message);
		}
	}

	private static bool OnMiyakoShowMsgPrefix(object __1)
	{
		try
		{
			VoiceSubtitleOverlay voiceSubtitleOverlay = instance;
			if (voiceSubtitleOverlay == null || !voiceSubtitleOverlay.enabledConfig.Value)
			{
				return true;
			}
			DestroyerAppearance destroyerAppearance = voiceSubtitleOverlay.owner;
			if (destroyerAppearance == null || destroyerAppearance.Audio == null)
			{
				return true;
			}
			Player player = __1 as Player;
			if (player == null)
			{
				return true;
			}
			return destroyerAppearance.AudioChoice(player) == null;
		}
		catch
		{
			return true;
		}
	}

	internal static string LookupSubtitleLine(string relativeWavPath)
	{
		if (instance == null || string.IsNullOrEmpty(relativeWavPath))
		{
			return "";
		}
		string text = relativeWavPath.Replace('\\', '/').TrimStart('/');
		if (instance.subtitleLines.TryGetValue(text, out var value))
		{
			return value;
		}
		if (text.StartsWith("voices/", StringComparison.OrdinalIgnoreCase) && instance.subtitleLines.TryGetValue(text.Substring(7), out var value2))
		{
			return value2;
		}
		return "";
	}

	internal static bool ContainsCommanderAddressText(string sub)
	{
		if (string.IsNullOrEmpty(sub))
		{
			return false;
		}
		if (sub.IndexOf("指挥官", StringComparison.Ordinal) >= 0 || sub.IndexOf("长官", StringComparison.Ordinal) >= 0 || sub.IndexOf("BOSS", StringComparison.Ordinal) >= 0 || sub.IndexOf("主人", StringComparison.Ordinal) >= 0 || sub.IndexOf("饲养员", StringComparison.Ordinal) >= 0 || sub.IndexOf("Darling", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return true;
		}
		if (sub.IndexOf("阁下", StringComparison.Ordinal) >= 0 && sub.Replace("桑朵莱希阁下", string.Empty).Replace("代理人阁下", string.Empty).IndexOf("阁下", StringComparison.Ordinal) >= 0)
		{
			return true;
		}
		return false;
	}

	internal static bool MentionsCommanderAddress(string relativeWavPath)
	{
		if (!JapaneseCommanderAddresses.Contains(relativeWavPath))
		{
			return ContainsCommanderAddressText(LookupSubtitleLine(relativeWavPath));
		}
		return true;
	}

	internal static bool ContainsBattlefieldOnlyKeywords(string relativeWavPath)
	{
		string text = LookupSubtitleLine(relativeWavPath);
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		for (int i = 0; i < BattlefieldOnlyKeywords.Length; i++)
		{
			if (text.IndexOf(BattlefieldOnlyKeywords[i], StringComparison.Ordinal) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	internal static string LookupSpeakerName(string charOrVoiceKey, string fallback = null)
	{
		if (instance != null && !string.IsNullOrEmpty(charOrVoiceKey) && instance.speakerNames.TryGetValue(charOrVoiceKey, out var value) && !string.IsNullOrEmpty(value))
		{
			return value;
		}
		return fallback ?? charOrVoiceKey ?? "";
	}

	internal static string NotifyVoicePlayed(BaseSpeaker speaker, WardrobeChoice choice, string voiceKey, EPhraseTrigger trigger, string relativeWavPath, float clipDuration, Player speakerPlayer, WildSpawnType? actorRole, bool isLocalPlayer, bool isEscort, bool isFriendly, int clipFalloff = 55)
	{
		if (instance == null)
		{
			return "No:OverlayNull";
		}
		return instance.PushSubtitle(speaker, choice, voiceKey, trigger, relativeWavPath, clipDuration, speakerPlayer, actorRole, isLocalPlayer, isEscort, isFriendly, clipFalloff);
	}

	internal static string NotifyNativeBossVoicePlayed(BaseSpeaker speaker, WardrobeChoice choice, EPhraseTrigger trigger, float clipDuration, Player speakerPlayer, WildSpawnType? actorRole, int clipFalloff = 55)
	{
		if (instance == null)
		{
			return "No:OverlayNull";
		}
		if (choice?.Character == null)
		{
			return "No:VanillaNoSubtitle";
		}
		if (!actorRole.HasValue || !IconicNativeBossRoles.Contains(actorRole.Value))
		{
			return "No:NotWhitelist";
		}
		return instance.PushNativeBossSubtitle(speaker, choice, trigger, clipDuration, speakerPlayer, actorRole.Value, clipFalloff);
	}

	private bool TryClassifyEnemyEligibility(WardrobeChoice choice, string voiceKey, WildSpawnType? actorRole, out bool isSpecialFollower)
	{
		isSpecialFollower = false;
		if (choice?.Character == null)
		{
			return false;
		}
		if (actorRole.HasValue)
		{
			WildSpawnType value = actorRole.Value;
			if (value == WildSpawnType.followerBully || value == WildSpawnType.followerBoar || value == WildSpawnType.followerBoarClose1 || value == WildSpawnType.followerBoarClose2 || value == WildSpawnType.bossBoarSniper)
			{
				return false;
			}
			if (UnderlyingSpecialFollowerRoles.Contains(value))
			{
				isSpecialFollower = true;
				return true;
			}
			if (UnderlyingBossRoles.Contains(value) || IsCustomModBossRole(value) || value.IsBoss())
			{
				isSpecialFollower = false;
				return true;
			}
			return false;
		}
		if (!string.IsNullOrEmpty(voiceKey))
		{
			if (EligibleEnemyFollowerVoiceKeys.Contains(voiceKey))
			{
				isSpecialFollower = true;
				return true;
			}
			if (EligibleEnemyBossVoiceKeys.Contains(voiceKey))
			{
				isSpecialFollower = false;
				return true;
			}
		}
		return false;
	}

	private string ResolveSurfaceSkinName(WardrobeChoice choice, WildSpawnType? actorRole = null)
	{
		if (choice?.Character == null)
		{
			return "";
		}
		string text = choice.Character.id ?? "";
		if (actorRole.HasValue && owner?.Assignments != null)
		{
			WardrobeTarget wardrobeTarget = owner.Assignments.FindTarget(owner.Assignments.NamedRole(actorRole.Value.ToString()));
			if (WardrobeAssignments.UseScavRole(wardrobeTarget))
			{
				return wardrobeTarget.Name;
			}
		}
		if (!WardrobeCatalog.IsEnemyChoice(choice))
		{
			if (speakerNames.TryGetValue(text, out var value) && !string.IsNullOrEmpty(value))
			{
				return value;
			}
			if (!string.IsNullOrEmpty(choice.Character.name))
			{
				return choice.Character.name.Trim();
			}
			return text;
		}
		if (text.StartsWith("gfl2.enemy.hoc_", StringComparison.Ordinal))
		{
			return LookupSpeakerName(text, "Scav");
		}
		return WardrobeAssignments.EnemySurfaceName(choice);
	}

	private bool CheckEnemyAudible(Player main, Player enemyPlayer, int clipFalloff, out string reason)
	{
		reason = "";
		if (AudioListener.pause || AudioListener.volume <= 0.05f)
		{
			reason = "No:Muted";
			return false;
		}
		if (main == null || enemyPlayer == null)
		{
			reason = "No:NoPos";
			return false;
		}
		Vector3 vector = main.Position + Vector3.up * 1.55f;
		Vector3 vector2 = enemyPlayer.Position + Vector3.up * 1.45f;
		float num = Vector3.Distance(vector, vector2);
		float num2 = Mathf.Clamp(((clipFalloff > 5) ? ((float)clipFalloff) : 55f) * 0.62f, 14f, 34f);
		float num3 = 1f;
		try
		{
			BetterSource betterSource = PlayerSpeechSourceField?.GetValue(enemyPlayer) as BetterSource;
			if (betterSource != null)
			{
				if (betterSource.MaxDistance > 5f)
				{
					num2 = Mathf.Min(num2, Mathf.Clamp(betterSource.MaxDistance * 0.62f, 14f, 34f));
				}
				num3 = betterSource.OcclusionVolumeFactor;
				if (num3 > 0.0001f && num3 < 0.14f)
				{
					reason = "No:Occluded(" + num3.ToString("F2") + ")";
					return false;
				}
				if (num3 > 0.0001f && num3 < 0.85f)
				{
					num2 *= Mathf.Lerp(0.42f, 1f, Mathf.InverseLerp(0.14f, 0.85f, num3));
				}
			}
		}
		catch
		{
		}
		if (num > num2)
		{
			reason = "No:TooFar(" + num.ToString("F1") + "m>" + num2.ToString("F1") + "m)";
			return false;
		}
		if (num > 15f)
		{
			Vector3 vector3 = vector2 - vector;
			if (Physics.Raycast(vector, vector3 / num, out var hitInfo, num - 0.55f, -5, QueryTriggerInteraction.Ignore))
			{
				Transform transform = enemyPlayer.Transform?.Original;
				Transform transform2 = main.Transform?.Original;
				if ((!(transform != null) || !(hitInfo.transform != null) || !hitInfo.transform.IsChildOf(transform)) && (!(transform2 != null) || !(hitInfo.transform != null) || !hitInfo.transform.IsChildOf(transform2)))
				{
					reason = "No:WallBlocked(" + num.ToString("F1") + "m)";
					return false;
				}
			}
		}
		return true;
	}

	private string PushNativeBossSubtitle(BaseSpeaker speaker, WardrobeChoice choice, EPhraseTrigger trigger, float clipDuration, Player speakerPlayer, WildSpawnType bossRole, int clipFalloff)
	{
		if (!enabledConfig.Value)
		{
			return "No:Disabled";
		}
		if (choice?.Character == null)
		{
			return "No:VanillaNoSubtitle";
		}
		if (!Singleton<GameWorld>.Instantiated)
		{
			return "No:NoWorld";
		}
		GameWorld gameWorld = Singleton<GameWorld>.Instance;
		if (gameWorld == null)
		{
			return "No:NoWorld";
		}
		if (!CheckEnemyAudible(gameWorld.MainPlayer, speakerPlayer, clipFalloff, out var reason))
		{
			return reason;
		}
		if (!((bossRole == WildSpawnType.bossBoar) ? KabanNativeLines : ReshalaNativeLines).TryGetValue(trigger, out var value) || value == null || value.Length == 0)
		{
			return "No:Grunt";
		}
		string text = ResolveSurfaceSkinName(choice);
		if (string.IsNullOrEmpty(text))
		{
			text = ((bossRole == WildSpawnType.bossBoar) ? "纵火者" : "袭击者");
		}
		string cnLine = value[Math.Abs(Environment.TickCount) % value.Length];
		EnqueueEntry(speaker, text, "#FF6B6B", cnLine, clipDuration, persistDeath: false);
		return "Yes";
	}

	private string PushSubtitle(BaseSpeaker speaker, WardrobeChoice choice, string voiceKey, EPhraseTrigger trigger, string relativeWavPath, float clipDuration, Player speakerPlayer, WildSpawnType? actorRole, bool isLocalPlayer, bool isEscort, bool isFriendly, int clipFalloff)
	{
		if (!enabledConfig.Value)
		{
			return "No:Disabled";
		}
		if (choice?.Character == null || string.IsNullOrEmpty(relativeWavPath))
		{
			return "No:NoChoice";
		}
		if (!Singleton<GameWorld>.Instantiated)
		{
			return "No:NoWorld";
		}
		GameWorld gameWorld = Singleton<GameWorld>.Instance;
		if (gameWorld == null)
		{
			return "No:NoWorld";
		}
		bool flag = isLocalPlayer || isEscort || isFriendly;
		bool isSpecialFollower = false;
		string text = relativeWavPath.Replace('\\', '/');
		if (!flag)
		{
			bool flag2 = text.StartsWith("interactions/", StringComparison.OrdinalIgnoreCase);
			if (!TryClassifyEnemyEligibility(choice, voiceKey, actorRole, out isSpecialFollower) && !flag2)
			{
				return "No:NotWhitelist";
			}
			if (!CheckEnemyAudible(gameWorld.MainPlayer, speakerPlayer, flag2 ? 75 : clipFalloff, out var reason))
			{
				return reason;
			}
		}
		else if (!isLocalPlayer && gameWorld.MainPlayer != null && speakerPlayer != null)
		{
			float num = ((trigger == EPhraseTrigger.NeedHelp || trigger == EPhraseTrigger.HurtNearDeath || trigger == EPhraseTrigger.HurtHeavy || trigger == EPhraseTrigger.OnFriendlyDown || trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony || text.StartsWith("interactions/rescue/", StringComparison.OrdinalIgnoreCase) || text.StartsWith("interactions/tactical/", StringComparison.OrdinalIgnoreCase)) ? 350f : 95f);
			if ((speakerPlayer.Position - gameWorld.MainPlayer.Position).sqrMagnitude > num * num)
			{
				return "No:AllyTooFar";
			}
		}
		if (gruntFiles.Contains(text) && trigger != EPhraseTrigger.OnDeath && trigger != EPhraseTrigger.HurtNearDeath && trigger != EPhraseTrigger.HurtHeavy)
		{
			return "No:Grunt";
		}
		if (!subtitleLines.TryGetValue(text, out var value) || string.IsNullOrEmpty(value))
		{
			return "No:NoText";
		}
		string charName = ResolveSurfaceSkinName(choice, flag ? ((WildSpawnType?)null) : actorRole);
		string colorHex = (flag ? "#7CE8FF" : (isSpecialFollower ? "#FFB36B" : "#FF6B6B"));
		bool persistDeath = isLocalPlayer && (trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony);
		EnqueueEntry(speaker, charName, colorHex, ExiliumLanguage.Subtitle(text, value), clipDuration, persistDeath);
		return "Yes";
	}

	private static string FormatEntryText(string colorHex, string speakerName, string text)
	{
		return "<color=" + colorHex + ">【" + ExiliumLanguage.Display(speakerName) + "】</color>  「" + text + "」";
	}

	private void EnqueueEntry(BaseSpeaker speaker, string charName, string colorHex, string cnLine, float clipDuration, bool persistDeath)
	{
		float unscaledTime = Time.unscaledTime;
		float num = Mathf.Clamp(clipDuration + 0.38f, 1.75f, 18f);
		string formattedText = FormatEntryText(colorHex, charName, cnLine);
		for (int i = 0; i < activeEntries.Count; i++)
		{
			if (activeEntries[i].Speaker == speaker)
			{
				activeEntries[i].SpeakerName = charName;
				activeEntries[i].ColorHex = colorHex;
				activeEntries[i].Text = cnLine;
				activeEntries[i].FormattedText = formattedText;
				activeEntries[i].StartTime = unscaledTime;
				activeEntries[i].EndTime = unscaledTime + num;
				activeEntries[i].PersistOnDeath = persistDeath;
				return;
			}
		}
		if (activeEntries.Count >= 2)
		{
			activeEntries.RemoveAt(0);
		}
		activeEntries.Add(new ActiveEntry
		{
			Speaker = speaker,
			SpeakerName = charName,
			ColorHex = colorHex,
			Text = cnLine,
			FormattedText = formattedText,
			StartTime = unscaledTime,
			EndTime = unscaledTime + num,
			PersistOnDeath = persistDeath
		});
	}

	private TMP_FontAsset ResolveCjkFont()
	{
		if (resolvedFont != null)
		{
			return resolvedFont;
		}
		TextMeshProUGUI[] array = UnityEngine.Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None);
		foreach (TextMeshProUGUI textMeshProUGUI in array)
		{
			if (textMeshProUGUI != null && textMeshProUGUI.font != null && textMeshProUGUI.gameObject.activeInHierarchy)
			{
				resolvedFont = textMeshProUGUI.font;
				return resolvedFont;
			}
		}
		foreach (TextMeshProUGUI textMeshProUGUI2 in array)
		{
			if (textMeshProUGUI2 != null && textMeshProUGUI2.font != null)
			{
				resolvedFont = textMeshProUGUI2.font;
				return resolvedFont;
			}
		}
		resolvedFont = TMP_Settings.defaultFontAsset;
		return resolvedFont;
	}

	internal static void ShowMenuAuditionSubtitle(string speakerName, string text, bool isEnemy, float holdSeconds)
	{
		VoiceSubtitleOverlay voiceSubtitleOverlay = instance;
		if (voiceSubtitleOverlay == null || string.IsNullOrEmpty(text))
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		float num = Mathf.Clamp(holdSeconds, 1.8f, 12f);
		for (int num2 = voiceSubtitleOverlay.activeEntries.Count - 1; num2 >= 0; num2--)
		{
			if (voiceSubtitleOverlay.activeEntries[num2].IsMenuAudition)
			{
				voiceSubtitleOverlay.activeEntries.RemoveAt(num2);
			}
		}
		if (voiceSubtitleOverlay.activeEntries.Count >= 2)
		{
			voiceSubtitleOverlay.activeEntries.RemoveAt(0);
		}
		string speakerName2 = (string.IsNullOrEmpty(speakerName) ? "战术人形" : speakerName);
		string colorHex = (isEnemy ? "#FF6B6B" : "#7CE8FF");
		voiceSubtitleOverlay.activeEntries.Add(new ActiveEntry
		{
			Speaker = null,
			SpeakerName = speakerName2,
			ColorHex = colorHex,
			Text = text,
			FormattedText = FormatEntryText(colorHex, speakerName2, text),
			StartTime = unscaledTime,
			EndTime = unscaledTime + num,
			PersistOnDeath = true,
			IsMenuAudition = true
		});
	}

	internal static void ClearMenuAuditionSubtitles()
	{
		VoiceSubtitleOverlay voiceSubtitleOverlay = instance;
		if (voiceSubtitleOverlay == null)
		{
			return;
		}
		for (int num = voiceSubtitleOverlay.activeEntries.Count - 1; num >= 0; num--)
		{
			if (voiceSubtitleOverlay.activeEntries[num].IsMenuAudition)
			{
				voiceSubtitleOverlay.activeEntries.RemoveAt(num);
			}
		}
	}

	private void EnsureCanvas()
	{
		if (canvasGo != null)
		{
			if (!(resolvedFont == null))
			{
				return;
			}
			TMP_FontAsset tMP_FontAsset = ResolveCjkFont();
			if (!(tMP_FontAsset != null))
			{
				return;
			}
			for (int i = 0; i < rows.Length; i++)
			{
				if (rows[i]?.Label != null)
				{
					rows[i].Label.font = tMP_FontAsset;
				}
			}
			return;
		}
		canvasGo = new GameObject("GFL2_VoiceSubtitleOverlay");
		UnityEngine.Object.DontDestroyOnLoad(canvasGo);
		Canvas canvas = canvasGo.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = 32000;
		CanvasScaler canvasScaler = canvasGo.AddComponent<CanvasScaler>();
		canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
		canvasScaler.matchWidthOrHeight = 0.5f;
		GameObject gameObject = new GameObject("RowsContainer", typeof(RectTransform));
		gameObject.transform.SetParent(canvasGo.transform, worldPositionStays: false);
		RectTransform component = gameObject.GetComponent<RectTransform>();
		component.anchorMin = new Vector2(0.5f, 0f);
		component.anchorMax = new Vector2(0.5f, 0f);
		component.pivot = new Vector2(0.5f, 0f);
		component.anchoredPosition = new Vector2(0f, 92f);
		component.sizeDelta = new Vector2(1320f, 150f);
		VerticalLayoutGroup verticalLayoutGroup = gameObject.AddComponent<VerticalLayoutGroup>();
		verticalLayoutGroup.childAlignment = TextAnchor.LowerCenter;
		verticalLayoutGroup.spacing = 8f;
		verticalLayoutGroup.childControlWidth = true;
		verticalLayoutGroup.childControlHeight = true;
		verticalLayoutGroup.childForceExpandWidth = false;
		verticalLayoutGroup.childForceExpandHeight = false;
		TMP_FontAsset tMP_FontAsset2 = ResolveCjkFont();
		for (int j = 0; j < rows.Length; j++)
		{
			GameObject gameObject2 = new GameObject("SubtitleRow_" + j, typeof(RectTransform));
			gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
			CanvasGroup canvasGroup = gameObject2.AddComponent<CanvasGroup>();
			canvasGroup.alpha = 0f;
			canvasGroup.interactable = false;
			canvasGroup.blocksRaycasts = false;
			Image image = gameObject2.AddComponent<Image>();
			image.color = new Color(0.03f, 0.04f, 0.07f, 0.9f);
			image.raycastTarget = false;
			Outline outline = gameObject2.AddComponent<Outline>();
			outline.effectColor = new Color(0.95f, 0.42f, 0.11f, 0.55f);
			outline.effectDistance = new Vector2(1.2f, -1.2f);
			HorizontalLayoutGroup horizontalLayoutGroup = gameObject2.AddComponent<HorizontalLayoutGroup>();
			horizontalLayoutGroup.padding = new RectOffset(28, 28, 10, 10);
			horizontalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
			horizontalLayoutGroup.childControlWidth = true;
			horizontalLayoutGroup.childControlHeight = true;
			horizontalLayoutGroup.childForceExpandWidth = false;
			horizontalLayoutGroup.childForceExpandHeight = false;
			ContentSizeFitter contentSizeFitter = gameObject2.AddComponent<ContentSizeFitter>();
			contentSizeFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
			contentSizeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			GameObject gameObject3 = new GameObject("Label", typeof(RectTransform));
			gameObject3.transform.SetParent(gameObject2.transform, worldPositionStays: false);
			TextMeshProUGUI textMeshProUGUI = gameObject3.AddComponent<TextMeshProUGUI>();
			if (tMP_FontAsset2 != null)
			{
				textMeshProUGUI.font = tMP_FontAsset2;
			}
			textMeshProUGUI.fontSize = 24f;
			textMeshProUGUI.fontStyle = FontStyles.Bold;
			textMeshProUGUI.color = new Color(0.98f, 0.99f, 1f, 1f);
			textMeshProUGUI.alignment = TextAlignmentOptions.Center;
			textMeshProUGUI.enableWordWrapping = true;
			textMeshProUGUI.richText = true;
			textMeshProUGUI.raycastTarget = false;
			Shadow shadow = gameObject3.AddComponent<Shadow>();
			shadow.effectColor = new Color(0f, 0f, 0f, 0.96f);
			shadow.effectDistance = new Vector2(1.6f, -1.6f);
			gameObject3.AddComponent<LayoutElement>().preferredWidth = -1f;
			gameObject2.SetActive(value: false);
			rows[j] = new RowWidgets
			{
				Root = gameObject2,
				Group = canvasGroup,
				Backdrop = image,
				Label = textMeshProUGUI
			};
		}
	}

	internal void Tick()
	{
		if (activeEntries.Count == 0)
		{
			if (canvasGo != null && canvasGo.activeSelf)
			{
				canvasGo.SetActive(value: false);
			}
			return;
		}
		if (!enabledConfig.Value)
		{
			activeEntries.Clear();
			if (canvasGo != null && canvasGo.activeSelf)
			{
				canvasGo.SetActive(value: false);
			}
			return;
		}
		if (!Singleton<GameWorld>.Instantiated)
		{
			for (int num = activeEntries.Count - 1; num >= 0; num--)
			{
				if (!activeEntries[num].PersistOnDeath && !activeEntries[num].IsMenuAudition)
				{
					activeEntries.RemoveAt(num);
				}
			}
			if (activeEntries.Count == 0)
			{
				if (canvasGo != null && canvasGo.activeSelf)
				{
					canvasGo.SetActive(value: false);
				}
				return;
			}
		}
		float unscaledTime = Time.unscaledTime;
		for (int num2 = activeEntries.Count - 1; num2 >= 0; num2--)
		{
			if (unscaledTime >= activeEntries[num2].EndTime)
			{
				activeEntries.RemoveAt(num2);
			}
		}
		if (activeEntries.Count == 0)
		{
			if (canvasGo != null && canvasGo.activeSelf)
			{
				canvasGo.SetActive(value: false);
			}
			return;
		}
		if (ExternalCameraBridge.IsAnyUiHidden && Singleton<GameWorld>.Instantiated)
		{
			if (canvasGo != null && canvasGo.activeSelf)
			{
				canvasGo.SetActive(value: false);
			}
			return;
		}
		EnsureCanvas();
		if (!canvasGo.activeSelf)
		{
			canvasGo.SetActive(value: true);
		}
		for (int i = 0; i < rows.Length; i++)
		{
			RowWidgets rowWidgets = rows[i];
			if (rowWidgets == null)
			{
				continue;
			}
			if (i >= activeEntries.Count)
			{
				if (rowWidgets.Root.activeSelf)
				{
					rowWidgets.Root.SetActive(value: false);
				}
				continue;
			}
			ActiveEntry activeEntry = activeEntries[i];
			if (!rowWidgets.Root.activeSelf)
			{
				rowWidgets.Root.SetActive(value: true);
			}
			string text = activeEntry.FormattedText ?? FormatEntryText(activeEntry.ColorHex, activeEntry.SpeakerName, activeEntry.Text);
			if ((object)rowWidgets.Label.text != text && rowWidgets.Label.text != text)
			{
				rowWidgets.Label.text = text;
				LayoutElement component = rowWidgets.Label.GetComponent<LayoutElement>();
				if (component != null)
				{
					component.preferredWidth = ((rowWidgets.Label.preferredWidth > 1160f) ? 1160f : (-1f));
				}
			}
			float a = Mathf.Clamp01((unscaledTime - activeEntry.StartTime) / 0.08f);
			float b = Mathf.Clamp01((activeEntry.EndTime - unscaledTime) / 0.28f);
			rowWidgets.Group.alpha = Mathf.Min(a, b);
		}
	}

	public void Dispose()
	{
		activeEntries.Clear();
		if (canvasGo != null)
		{
			UnityEngine.Object.Destroy(canvasGo);
			canvasGo = null;
		}
		if (instance == this)
		{
			instance = null;
		}
	}
}
