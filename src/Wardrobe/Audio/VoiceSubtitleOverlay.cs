using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using HarmonyLib;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Displays accurate Chinese subtitles synchronized to real voice playback:
    // - Always shows for Friendlies (Local Player, Co-op Allies, Escorts).
    // - Shows for Enemies ONLY when:
    //     1) The enemy is a unique named anime-girl Boss / Special Named Follower, OR iconic unique Boss (Kaban / Reshala)
    //        (explicitly excluding generic Scavs, PMCs, and Kaban/Reshala's generic guards/minions!).
    //     2) The enemy's voice is genuinely audible to the player (3D distance + BetterSource occlusion + wall linecast gate — zero wallhack!).
    // - Uses 3 distinct speaker name colors to clearly distinguish:
    //     * 友军 (Local / Allies / Escorts):  #7CE8FF (清澈天青蓝)
    //     * 敌军 (Enemy Bosses / Kaban / Reshala): #FF6B6B (警示绯红)
    //     * 跟班 (Special Named Enemy Followers):  #FFB36B (警示琥珀橙)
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
            public GameWorld World;
            public string SpeakerName;
            public string ColorHex;
            public string Text;
            public string VoicePath, EnglishLine, EnglishName;
            public string FormattedText;
            public AudioSource PlaybackSource;
            public AudioClip PlaybackClip;
            public bool WaitingForPlayback;
            public int PendingReads;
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
        private const string ColorFriendly = "#7CE8FF";      // 友军（本人 / 队友 / 护航）
        private const string ColorEnemyBoss = "#FF6B6B";     // 敌军（人形 Boss / Kaban / Reshala）
        private const string ColorEnemyFollower = "#FFB36B"; // 跟班（敌方特殊美少女跟班）

        private static EftFieldBinding PlayerSpeechSourceField => EftReflectionBindings.PlayerSpeechSourceField;

        // Underlying Boss roles (status = Red Boss subtitle when wearing any Mod skin; 0 subtitle when set to Vanilla)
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

        // Underlying Special Follower roles (status = Orange Follower subtitle when wearing any Mod skin; 0 subtitle when Vanilla)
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

        // Native Russian voice Bosses that only receive translated subtitles while wearing a Mod skin (NEVER when Vanilla!)
        private static readonly HashSet<WildSpawnType> IconicNativeBossRoles = new HashSet<WildSpawnType>
        {
            WildSpawnType.bossBoar,   // Kaban (wearing varjager_bosses skin)
            WildSpawnType.bossBully   // Reshala Reshala (wearing varjager_bosses skin)
        };

        // Fallback voice-pack role classification ONLY when EFT role metadata has not arrived yet
        private static readonly HashSet<string> EligibleEnemyBossVoiceKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "gfl2.enemy.voymastina",
            "gfl2.enemy.alva",
            "gfl2.enemy.mosinnagant",
            "gfl2.enemy.cf_sextans",
            "gfl2.enemy.cf_lose_sextans",
            "gfl2.enemy.cf_darture",
            "gfl2.enemy.aelg_cocoon",
            "gfl2.enemy.strange_doll",
            "gfl2.enemy.blackdivboss",
            "gfl2.enemy.annihilate999",
            "gfl2.enemy.untar_officer"
        };

        private static readonly HashSet<string> EligibleEnemyFollowerVoiceKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "gfl2.enemy.aelg_sia",
            "gfl2.enemy.aelg_gaia",
            "gfl2.enemy.aelg_cordyceps",
            "gfl2.enemy.enemy_groza",
            "gfl2.enemy.jle_oni_needle"
        };

        private static bool IsCustomModBossRole(WildSpawnType r)
        {
            int code = (int)r;
            if (code == 848424) return true; // BlackDiv bossWedge
            string rn = r.ToString();
            return string.Equals(rn, "bossWedge", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rn, "bossuntarofficer", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rn, "bossuntarlead", StringComparison.OrdinalIgnoreCase);
        }

        // Native Russian boss lines have trigger captions only, without a GFL2 WAV key.
        private static readonly Dictionary<EPhraseTrigger, (string Source, string English)[]> KabanNativeLines = new Dictionary<EPhraseTrigger, (string Source, string English)[]>
        {
            { EPhraseTrigger.OnFirstContact, new[] { ("找到目标了，全员压上去！", "Target spotted! Everyone push up!"), ("不长眼的家伙闯进车行了，干掉他！", "Some fool got into the dealership. Take him out!") } },
            { EPhraseTrigger.OnRepeatedContact, new[] { ("人还在这边，别放跑了！", "He's still here. Don't let him get away!"), ("又露头了，火力压制！", "He showed himself again! Suppress him!") } },
            { EPhraseTrigger.OnFight, new[] { ("给我按住他打！机枪压上去！", "Pin him down! Bring up the machine gun!"), ("把这帮杂碎轰成筛子！", "Riddle those bastards with bullets!") } },
            { EPhraseTrigger.OnEnemyShot, new[] { ("打中了，继续压着打！", "Got him! Keep him pinned!") } },
            { EPhraseTrigger.OnEnemyDown, new[] { ("解决一个！", "One down!"), ("躺下吧，下一个！", "Stay down! Who's next?") } },
            { EPhraseTrigger.EnemyDown, new[] { ("放倒了！谁还敢来！", "Got him! Who else wants some?") } },
            { EPhraseTrigger.OnEnemyGrenade, new[] { ("手雷！快散开找掩体！", "Grenade! Spread out and take cover!"), ("操，雷过来了，趴下！", "Shit, incoming grenade! Get down!") } },
            { EPhraseTrigger.OnGrenade, new[] { ("吃我一雷！", "Have a grenade!") } },
            { EPhraseTrigger.OnWeaponReload, new[] { ("掩护我，换弹链！", "Cover me! Changing belts!"), ("正在装弹，别停火！", "Reloading! Keep firing!") } },
            { EPhraseTrigger.OnFriendlyDown, new[] { ("兄弟倒了！给我往死里打！", "One of our guys is down! Give 'em hell!"), ("有人挂了，加紧火力！", "We lost one! Pour it on!") } },
            { EPhraseTrigger.OnLostVisual, new[] { ("人跑哪去了？搜出来！", "Where did he go? Find him!") } },
            { EPhraseTrigger.LostVisual, new[] { ("视野丢了，留意两侧！", "Lost visual. Watch the flanks!") } },
            { EPhraseTrigger.StartHeal, new[] { ("掩护我打针止血！", "Cover me while I stop the bleeding!") } },
            { EPhraseTrigger.HurtHeavy, new[] { ("嘶……挨了重弹，妈的！", "Damn, that hit hard!") } },
            { EPhraseTrigger.HurtNearDeath, new[] { ("咳……快撑不住了……掩护我！", "I can't hold on much longer... Cover me!") } },
            { EPhraseTrigger.Provocation, new[] { ("藏什么藏，滚出来单挑！", "Quit hiding! Come out and fight me!"), ("这点本事也敢来我的地盘？", "You come onto my turf with that?") } },
            { EPhraseTrigger.Toxic, new[] { ("缩头乌龟，出来受死！", "Come out and die, coward!") } },
            { EPhraseTrigger.OnMutter, new[] { ("这街区规矩我说了算。", "My block, my rules."), ("都给我打起精神看着点。", "All of you, keep your eyes open.") } }
        };

        private static readonly Dictionary<EPhraseTrigger, (string Source, string English)[]> ReshalaNativeLines = new Dictionary<EPhraseTrigger, (string Source, string English)[]>
        {
            { EPhraseTrigger.OnFirstContact, new[] { ("有外人摸过来了，拦住他！", "Someone slipped in. Stop him!"), ("发现入侵者！兄弟们顶上去！", "Intruder! Boys, hold the line!") } },
            { EPhraseTrigger.OnRepeatedContact, new[] { ("他还在这儿，别让他跑了！", "He's still here. Don't let him run!") } },
            { EPhraseTrigger.OnFight, new[] { ("开火！别让他靠近我！", "Fire! Keep him away from me!"), ("上啊！愣着干什么，给我打！", "What are you waiting for? Shoot!") } },
            { EPhraseTrigger.OnEnemyShot, new[] { ("打中他了！", "Hit him!") } },
            { EPhraseTrigger.OnEnemyDown, new[] { ("搞定一个！", "Got one!"), ("收拾干净了！", "All clear!") } },
            { EPhraseTrigger.EnemyDown, new[] { ("哼，不自量力。", "Hah. Out of his league.") } },
            { EPhraseTrigger.OnEnemyGrenade, new[] { ("手雷！快躲开！", "Grenade! Take cover!"), ("卧槽，雷！", "Oh shit, grenade!") } },
            { EPhraseTrigger.OnGrenade, new[] { ("请他吃颗雷！", "Give him a grenade!") } },
            { EPhraseTrigger.OnWeaponReload, new[] { ("帮我挡一下，我在换弹！", "Cover me! Reloading!") } },
            { EPhraseTrigger.OnFriendlyDown, new[] { ("保镖倒了！你们顶住，我先退！", "A guard's down! Hold them off while I fall back!") } },
            { EPhraseTrigger.OnLostVisual, new[] { ("人呢？跑哪躲起来了？", "Where's he hiding?") } },
            { EPhraseTrigger.LostVisual, new[] { ("看不见他了，小心摸背！", "Lost him. Watch your back!") } },
            { EPhraseTrigger.StartHeal, new[] { ("先给我拖住，我包扎一下！", "Hold them off while I patch up!") } },
            { EPhraseTrigger.HurtHeavy, new[] { ("痛死了！快掩护我撤！", "That hurts like hell! Cover my retreat!") } },
            { EPhraseTrigger.HurtNearDeath, new[] { ("不行……我中弹太重了……救我！", "I'm hit bad... Help me!") } },
            { EPhraseTrigger.Provocation, new[] { ("敢来宿舍楼闹事，真活腻了！", "Looking for trouble at the dorms? You've got a death wish!"), ("海关这片地界归我管，滚出去！", "I run Customs. Get out!") } },
            { EPhraseTrigger.Toxic, new[] { ("就这点胆子还想动我的货？", "You want my goods and that's all you've got?") } },
            { EPhraseTrigger.OnMutter, new[] { ("今晚的货可不能出半点岔子。", "Nothing goes wrong with tonight's shipment."), ("盯紧大门和走廊。", "Watch the entrance and the hallway.") } }
        };

        private static VoiceSubtitleOverlay instance;
        private static bool miyakoPatched;

        private readonly DestroyerAppearance owner;
        private readonly ConfigEntry<bool> enabledConfig;
        private readonly Dictionary<string, string> speakerNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> subtitleLines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> gruntFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ActiveEntry> activeEntries = new List<ActiveEntry>(4);
        private int captionRevision = -1;

        private GameObject canvasGo;
        private readonly RowWidgets[] rows = new RowWidgets[2];
        private TMP_FontAsset resolvedFont;
        private TMP_FontAsset indexedFace;
        private SubtitlePairs subtitlePairs;

        private void UpdateLocalPairs(TMP_FontAsset face)
        {
            try
            {
                if (!face) return;
                if (indexedFace != face)
                {
                    subtitlePairs = null;
                    indexedFace = face;
                    var path = ExiliumTypography.LocalUiSource(face);
                    if (path != null) subtitlePairs = SubtitlePairs.TryOpen(face, path);
                }
                subtitlePairs?.Apply(face);
            }
            catch
            {
                // Leave the normal TextMeshPro queue intact on unsupported runtimes.
                subtitlePairs = null;
            }
        }
        private readonly string catalogPath;
        private bool catalogLoaded;

        internal static bool IsEnabled => instance != null && instance.enabledConfig.Value;

        internal VoiceSubtitleOverlay(DestroyerAppearance plugin, ConfigFile config, string pluginDirectory, Harmony harmony)
        {
            owner = plugin;
            catalogPath = Path.Combine(pluginDirectory, "Audio", "subtitles-zh.json");
            enabledConfig = config.BindLocalized(
                "Audio",
                "ShowVoiceSubtitles",
                true,
                "战局内同步显示友军、人形Boss及特殊跟班（及Kaban/Reshala）的中文语音字幕（敌方仅在真实可听范围内显示，三色区分友军/敌军/跟班）。");

            // SquadVoiceFilter50 needs the source lines even with the subtitle HUD off.
            LoadCatalog(catalogPath);
            enabledConfig.SettingChanged += OnEnabledChanged;
            instance = this;
            InstallMiyakoBridge(harmony);
        }

        private void OnEnabledChanged(object sender, EventArgs args)
        {
            if (enabledConfig.Value && !catalogLoaded)
                LoadCatalog(catalogPath);
        }

        private void LoadCatalog(string path)
        {
            if (!File.Exists(path))
            {
                Rendering.Plugin.Log?.LogWarning("Subtitle catalog not found at " + path);
                return;
            }
            try
            {
                var cat = JsonConvert.DeserializeObject<SubtitleCatalog>(File.ReadAllText(path));
                if (cat?.speakers != null)
                {
                    foreach (var kv in cat.speakers)
                        if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                            speakerNames[kv.Key] = kv.Value;
                }
                if (cat?.lines != null)
                {
                    foreach (var kv in cat.lines)
                        if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                            subtitleLines[kv.Key.Replace('\\', '/')] = kv.Value;
                }
                if (cat?.grunts != null)
                {
                    for (int i = 0; i < cat.grunts.Length; i++)
                        if (!string.IsNullOrEmpty(cat.grunts[i]))
                            gruntFiles.Add(cat.grunts[i].Replace('\\', '/'));
                }
                JapaneseCommanderAddresses.RestoreOriginalCaptions(subtitleLines);
                catalogLoaded = true;
                Rendering.Plugin.Log?.LogInfo("Loaded " + subtitleLines.Count + " GFL2 Chinese voice subtitles.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Could not load subtitles-zh.json: " + e.Message);
            }
        }

        private static void InstallMiyakoBridge(Harmony harmony)
        {
            if (miyakoPatched || harmony == null) return;
            if (!Chainloader.PluginInfos.TryGetValue(MiyakoPluginGuid, out var info) || info?.Instance == null)
                return;

            try
            {
                Assembly asm = info.Instance.GetType().Assembly;
                Type mgrType = asm.GetType("MiyakoCarryService.Client.Mgrs.SubtitlesMgr", false);
                if (mgrType == null) return;

                MethodInfo showMsg = null;
                foreach (var m in mgrType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name == "ShowMsg" && m.GetParameters().Length == 3)
                    {
                        showMsg = m;
                        break;
                    }
                }
                if (showMsg == null) return;

                harmony.Patch(showMsg, prefix: new HarmonyMethod(typeof(VoiceSubtitleOverlay), nameof(OnMiyakoShowMsgPrefix)));
                miyakoPatched = true;
                Rendering.Plugin.Log?.LogInfo("Bound MiyakoCarryService subtitle bridge for GFL2 Chinese voice lines.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("MiyakoCarryService subtitle bridge unavailable: " + e.GetBaseException().Message);
            }
        }

        private static bool OnMiyakoShowMsgPrefix(object __1)
        {
            try
            {
                var self = instance;
                if (self == null || !self.enabledConfig.Value) return true;
                var app = self.owner;
                if (app == null || app.Audio == null) return true;
                var botPlayer = Gfl2Cast.As<Player>(__1);
                if (botPlayer == null) return true;
                return app.AudioChoice(botPlayer) == null;
            }
            catch { return true; }
        }

        private static readonly string[] BattlefieldOnlyKeywords =
        {
            "撤离", "撤收", "敌影", "敌情", "射界", "枪线", "弹匣", "弹夹", "弹药", "换弹",
            "死角", "巡逻", "掩体", "火力", "手雷", "封锁区", "外勤", "泥水", "靴底"
        };

        internal static string LookupSubtitleLine(string relativeWavPath)
        {
            if (instance == null || string.IsNullOrEmpty(relativeWavPath)) return "";
            string norm = relativeWavPath.Replace('\\', '/').TrimStart('/');
            if (instance.subtitleLines.TryGetValue(norm, out var txt))
                return txt;
            if (norm.StartsWith("voices/", StringComparison.OrdinalIgnoreCase) &&
                instance.subtitleLines.TryGetValue(norm.Substring(7), out var stripped))
                return stripped;
            return "";
        }

        internal static bool ContainsCommanderAddressText(string sub)
        {
            if (string.IsNullOrEmpty(sub)) return false;
            if (sub.IndexOf("指挥官", StringComparison.Ordinal) >= 0 ||
                sub.IndexOf("长官", StringComparison.Ordinal) >= 0 ||
                sub.IndexOf("BOSS", StringComparison.Ordinal) >= 0 ||
                sub.IndexOf("主人", StringComparison.Ordinal) >= 0 ||
                sub.IndexOf("饲养员", StringComparison.Ordinal) >= 0 ||
                sub.IndexOf("Darling", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (sub.IndexOf("阁下", StringComparison.Ordinal) >= 0)
            {
                string cleaned = sub.Replace("桑朵莱希阁下", string.Empty).Replace("代理人阁下", string.Empty);
                if (cleaned.IndexOf("阁下", StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static bool MentionsCommanderAddress(string relativeWavPath)
        {
            return JapaneseCommanderAddresses.Contains(relativeWavPath) || ContainsCommanderAddressText(LookupSubtitleLine(relativeWavPath));
        }

        internal static bool ContainsBattlefieldOnlyKeywords(string relativeWavPath)
        {
            string sub = LookupSubtitleLine(relativeWavPath);
            if (string.IsNullOrEmpty(sub)) return false;
            for (int i = 0; i < BattlefieldOnlyKeywords.Length; i++)
            {
                if (sub.IndexOf(BattlefieldOnlyKeywords[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static string LookupSpeakerName(string charOrVoiceKey, string fallback = null)
        {
            if (instance != null && !string.IsNullOrEmpty(charOrVoiceKey) &&
                instance.speakerNames.TryGetValue(charOrVoiceKey, out var name) && !string.IsNullOrEmpty(name))
            {
                return name;
            }
            return fallback ?? charOrVoiceKey ?? "";
        }

        internal static string NotifyVoicePlayed(
            BaseSpeaker speaker,
            WardrobeChoice choice,
            string voiceKey,
            EPhraseTrigger trigger,
            string relativeWavPath,
            float clipDuration,
            Player speakerPlayer,
            WildSpawnType? actorRole,
            bool isLocalPlayer,
            bool isEscort,
            bool isFriendly,
            int clipFalloff = 55)
        {
            if (instance == null) return "No:OverlayNull";
            return instance.PushSubtitle(speaker, choice, voiceKey, trigger, relativeWavPath, clipDuration,
                speakerPlayer, actorRole, isLocalPlayer, isEscort, isFriendly, clipFalloff);
        }

        internal static string NotifyNativeBossVoicePlayed(
            BaseSpeaker speaker,
            WardrobeChoice choice,
            EPhraseTrigger trigger,
            float clipDuration,
            Player speakerPlayer,
            WildSpawnType? actorRole,
            int clipFalloff = 55)
        {
            if (instance == null) return "No:OverlayNull";
            // Strict self-contained boundary: NEVER emit subtitles when the actor is set to Vanilla (choice == null)!
            if (choice?.Character == null) return "No:VanillaNoSubtitle";
            if (!actorRole.HasValue || !IconicNativeBossRoles.Contains(actorRole.Value))
                return "No:NotWhitelist";
            return instance.PushNativeBossSubtitle(speaker, choice, trigger, clipDuration, speakerPlayer, actorRole.Value, clipFalloff);
        }

        // Subtitle eligibility & color state depend ONLY on the underlying identity group (actorRole);
        // speaker display name is bound 100% to the surface skin (choice).
        private bool TryClassifyEnemyEligibility(
            WardrobeChoice choice,
            string voiceKey,
            WildSpawnType? actorRole,
            out bool isSpecialFollower)
        {
            isSpecialFollower = false;
            if (choice?.Character == null) return false;

            // 1) Underlying role identity group is authoritative for subtitle state (Boss Red vs Follower Orange vs None)
            if (actorRole.HasValue)
            {
                var r = actorRole.Value;
                if (r == WildSpawnType.followerBully || r == WildSpawnType.followerBoar ||
                    r == WildSpawnType.followerBoarClose1 || r == WildSpawnType.followerBoarClose2 ||
                    r == WildSpawnType.bossBoarSniper)
                    return false;

                if (UnderlyingSpecialFollowerRoles.Contains(r))
                {
                    isSpecialFollower = true;
                    return true;
                }
                if (UnderlyingBossRoles.Contains(r) || IsCustomModBossRole(r) || r.IsBoss())
                {
                    isSpecialFollower = false;
                    return true;
                }
                return false;
            }

            // 2) Fallback ONLY when EFT role metadata has not arrived yet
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

        // Standard Scavs use their EFT role. All other speakers follow the actual appearance.
        // Example: Reshala wearing Clukay skin -> "可露凯" (colored in Boss Red by underlying role).
        private string ResolveSurfaceSkinName(WardrobeChoice choice, WildSpawnType? actorRole = null)
        {
            if (choice?.Character == null) return "";
            string cid = choice.Character.id ?? "";

            if (actorRole.HasValue && owner?.Assignments != null)
            {
                var slot = owner.Assignments.FindTarget(owner.Assignments.NamedRole(actorRole.Value.ToString()));
                if (WardrobeAssignments.UseScavRole(slot)) return slot.Name;
            }

            // 1) Playable 69 dolls: always use the clean doll name ("可露凯", "威玛西娜", "埃芙", etc.)
            if (!WardrobeCatalog.IsEnemyChoice(choice))
            {
                if (speakerNames.TryGetValue(cid, out string dollName) && !string.IsNullOrEmpty(dollName))
                    return dollName;
                if (!string.IsNullOrEmpty(choice.Character.name))
                    return choice.Character.name.Trim();
                return cid;
            }

            // A preview without live role information still uses the Scav voice label.
            // The wardrobe is free to show the original support team on the model card.
            if (cid.StartsWith("gfl2.enemy.hoc_", StringComparison.Ordinal))
                return LookupSpeakerName(cid, "Scav");
            return WardrobeAssignments.EnemySurfaceName(choice);
        }

        // Strict anti-cheat audibility gate for enemy speakers:
        // Only returns true when the local player can genuinely hear the voice (3D distance + BetterSource occlusion + solid wall check).
        private bool CheckEnemyAudible(Player main, Player enemyPlayer, int clipFalloff, out string reason)
        {
            reason = "";
            if (Gfl2Bool.AudioListenerPause() || AudioListener.volume <= 0.05f)
            {
                reason = "No:Muted";
                return false;
            }
            if (main == null || enemyPlayer == null)
            {
                reason = "No:NoPos";
                return false;
            }

            Vector3 listenerPos = main.Position + Vector3.up * 1.55f;
            Vector3 enemyPos = enemyPlayer.Position + Vector3.up * 1.45f;
            float dist = Vector3.Distance(listenerPos, enemyPos);

            // Conservative audible cutoff from EFT's TaggedClip.Falloff (logarithmic rolloff becomes whisper-quiet past ~60% of falloff)
            float falloff = clipFalloff > 5 ? clipFalloff : 55f;
            float maxUnobstructed = Mathf.Clamp(falloff * 0.62f, 14f, 34f);

            // Inspect EFT's live BetterSource occlusion factor if available
            float occlFactor = 1f;
            try
            {
                var speechSrc = PlayerSpeechSourceField?.GetValue(enemyPlayer) as BetterSource;
                if (speechSrc != null)
                {
                    if (speechSrc.MaxDistance > 5f)
                        maxUnobstructed = Mathf.Min(maxUnobstructed, Mathf.Clamp(speechSrc.MaxDistance * 0.62f, 14f, 34f));
                    occlFactor = speechSrc.OcclusionVolumeFactor;
                    if (occlFactor > 0.0001f && occlFactor < 0.14f)
                    {
                        reason = "No:Occluded(" + occlFactor.ToString("F2") + ")";
                        return false;
                    }
                    if (occlFactor > 0.0001f && occlFactor < 0.85f)
                        maxUnobstructed *= Mathf.Lerp(0.42f, 1f, Mathf.InverseLerp(0.14f, 0.85f, occlFactor));
                }
            }
            catch { }

            if (dist > maxUnobstructed)
            {
                reason = "No:TooFar(" + dist.ToString("F1") + "m>" + maxUnobstructed.ToString("F1") + "m)";
                return false;
            }

            // Solid wall / floor check: through a solid obstacle, voices are only genuinely audible at close indoor distance (<= 15m)
            if (dist > 15f)
            {
                Vector3 dir = enemyPos - listenerPos;
                if (Physics.Raycast(listenerPos, dir / dist, out RaycastHit hit, dist - 0.55f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    Transform enemyRoot = enemyPlayer.Transform?.Original;
                    Transform mainRoot = main.Transform?.Original;
                    bool hitActor = (enemyRoot != null && hit.transform != null && hit.transform.IsChildOf(enemyRoot)) ||
                                    (mainRoot != null && hit.transform != null && hit.transform.IsChildOf(mainRoot));
                    if (!hitActor)
                    {
                        reason = "No:WallBlocked(" + dist.ToString("F1") + "m)";
                        return false;
                    }
                }
            }

            return true;
        }

        private string PushNativeBossSubtitle(
            BaseSpeaker speaker,
            WardrobeChoice choice,
            EPhraseTrigger trigger,
            float clipDuration,
            Player speakerPlayer,
            WildSpawnType bossRole,
            int clipFalloff)
        {
            if (!enabledConfig.Value) return "No:Disabled";
            if (choice?.Character == null) return "No:VanillaNoSubtitle";
            if (!Singleton<GameWorld>.Instantiated) return "No:NoWorld";
            var world = Singleton<GameWorld>.Instance;
            if (world == null) return "No:NoWorld";

            if (!CheckEnemyAudible(world.MainPlayer, speakerPlayer, clipFalloff, out string why))
                return why;

            var table = bossRole == WildSpawnType.bossBoar ? KabanNativeLines : ReshalaNativeLines;
            if (!table.TryGetValue(trigger, out var pool) || pool == null || pool.Length == 0)
                return "No:Grunt";

            string speakerName = ResolveSurfaceSkinName(choice);
            string englishName = null;
            if (string.IsNullOrEmpty(speakerName))
            {
                speakerName = bossRole == WildSpawnType.bossBoar ? "纵火者" : "袭击者";
                englishName = bossRole == WildSpawnType.bossBoar ? "Arsonist" : "Raider";
            }
            var caption = pool[Math.Abs(Environment.TickCount) % pool.Length];
            EnqueueEntry(speaker, speakerName, ColorEnemyBoss, caption.Source, clipDuration, false,
                englishLine: caption.English, englishName: englishName);
            return "Yes";
        }

        private string PushSubtitle(
            BaseSpeaker speaker,
            WardrobeChoice choice,
            string voiceKey,
            EPhraseTrigger trigger,
            string relativeWavPath,
            float clipDuration,
            Player speakerPlayer,
            WildSpawnType? actorRole,
            bool isLocalPlayer,
            bool isEscort,
            bool isFriendly,
            int clipFalloff)
        {
            if (!enabledConfig.Value) return "No:Disabled";
            if (choice?.Character == null || string.IsNullOrEmpty(relativeWavPath)) return "No:NoChoice";
            if (!Singleton<GameWorld>.Instantiated) return "No:NoWorld";
            var world = Singleton<GameWorld>.Instance;
            if (world == null) return "No:NoWorld";

            bool friendlySide = isLocalPlayer || isEscort || isFriendly;
            bool isSpecialFollower = false;

            string normKey = ExiliumLanguage.VoiceKey(relativeWavPath);
            if (!friendlySide)
            {
                bool isScriptedInteraction = normKey.StartsWith("interactions/", StringComparison.OrdinalIgnoreCase);
                if (!TryClassifyEnemyEligibility(choice, voiceKey, actorRole, out isSpecialFollower) && !isScriptedInteraction)
                    return "No:NotWhitelist";
                if (!CheckEnemyAudible(world.MainPlayer, speakerPlayer, isScriptedInteraction ? 75 : clipFalloff, out string why))
                    return why;
            }
            else if (!isLocalPlayer && world.MainPlayer != null && speakerPlayer != null)
            {
                bool isSquadRadioAlert =
                    trigger == EPhraseTrigger.NeedHelp || trigger == EPhraseTrigger.HurtNearDeath ||
                    trigger == EPhraseTrigger.HurtHeavy || trigger == EPhraseTrigger.OnFriendlyDown ||
                    trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony ||
                    normKey.StartsWith("interactions/rescue/", StringComparison.OrdinalIgnoreCase) ||
                    normKey.StartsWith("interactions/tactical/", StringComparison.OrdinalIgnoreCase);
                float maxDist = isSquadRadioAlert ? 350f : 95f;
                if ((speakerPlayer.Position - world.MainPlayer.Position).sqrMagnitude > maxDist * maxDist)
                    return "No:AllyTooFar";
            }

            if (gruntFiles.Contains(normKey) &&
                trigger != EPhraseTrigger.OnDeath &&
                trigger != EPhraseTrigger.HurtNearDeath &&
                trigger != EPhraseTrigger.HurtHeavy)
                return "No:Grunt";

            // Keep the source catalog intact for address and battlefield keyword checks.
            if (!subtitleLines.TryGetValue(normKey, out string sourceLine) || string.IsNullOrEmpty(sourceLine))
                return "No:NoText";

            // Do not relabel the local Scav or a friendly escort as a hostile unit.
            string charName = ResolveSurfaceSkinName(choice, friendlySide ? (WildSpawnType?)null : actorRole);

            string colorHex = friendlySide ? ColorFriendly : (isSpecialFollower ? ColorEnemyFollower : ColorEnemyBoss);
            bool persistDeath = isLocalPlayer && (trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony);

            EnqueueEntry(speaker, charName, colorHex, sourceLine, clipDuration, persistDeath, normKey);
            return "Yes";
        }

        private static string FormatEntryText(string colorHex, string speakerName, string text)
        {
            speakerName = ExiliumTypography.Clean(speakerName);
            text = ExiliumTypography.Clean(text);
            if (ExiliumLanguage.Active)
                return "<color=" + colorHex + ">[" + ExiliumLanguage.Display(speakerName) + "]</color>  " + text;
            return "<color=" + colorHex + ">【" + speakerName + "】</color>  「" + text + "」";
        }

        private static void FormatEntry(ActiveEntry entry)
        {
            string name = entry.EnglishName == null ? entry.SpeakerName : ExiliumLanguage.Choice(entry.SpeakerName, entry.EnglishName);
            string original = entry.Text == "（喘息）" ? ExiliumLanguage.Display(entry.Text) : entry.Text;
            string text = entry.EnglishLine == null ? ExiliumLanguage.Subtitle(entry.VoicePath, original) :
                ExiliumLanguage.Choice(entry.Text, entry.EnglishLine);
            entry.FormattedText = FormatEntryText(entry.ColorHex, name, text);
        }

        private void EnqueueEntry(BaseSpeaker speaker, string charName, string colorHex, string line, float clipDuration,
            bool persistDeath, string voicePath = null, string englishLine = null, string englishName = null)
        {
            float now = Time.unscaledTime;
            float hold = Mathf.Clamp(clipDuration + 0.38f, 1.75f, 18.0f);
            // Replace the speaker's previous line at the newest end of the two-row queue.
            for (int i = activeEntries.Count - 1; i >= 0; i--)
            {
                var old = activeEntries[i];
                if (now >= old.EndTime || (!old.IsMenuAudition && speaker != null && Gfl2Ref.Same(old.Speaker, speaker)))
                    activeEntries.RemoveAt(i);
            }

            if (activeEntries.Count >= 2)
                activeEntries.RemoveAt(0);

            var entry = new ActiveEntry
            {
                Speaker = speaker,
                World = Singleton<GameWorld>.Instance,
                SpeakerName = charName,
                ColorHex = colorHex,
                Text = line,
                VoicePath = voicePath,
                EnglishLine = englishLine,
                EnglishName = englishName,
                StartTime = now,
                EndTime = now + hold,
                PersistOnDeath = persistDeath
            };
            FormatEntry(entry);
            activeEntries.Add(entry);
        }

        internal static void ClearSpeaker(BaseSpeaker speaker)
        {
            var entries = instance?.activeEntries;
            if (speaker == null || entries == null) return;
            for (int i = entries.Count - 1; i >= 0; --i)
                if (!entries[i].IsMenuAudition && !entries[i].PersistOnDeath && Gfl2Ref.Same(entries[i].Speaker, speaker))
                    entries.RemoveAt(i);
        }

        internal static void TrackLocalPlayback(BaseSpeaker speaker, AudioClip clip, AudioSource source)
        {
            var entries = instance?.activeEntries;
            if (speaker == null || entries == null) return;
            for (int i = entries.Count - 1; i >= 0; --i)
            {
                var entry = entries[i];
                if (entry.IsMenuAudition || entry.PersistOnDeath || !Gfl2Ref.Same(entry.Speaker, speaker) ||
                    entry.StartTime != Time.unscaledTime) continue;
                if (!source || !clip || source.clip != clip)
                    entries.RemoveAt(i);
                else
                {
                    entry.WaitingForPlayback = !source.isPlaying;
                    entry.PlaybackSource = source;
                    entry.PlaybackClip = clip;
                }
                return;
            }
        }

        private void UpdateEntries(float now, GameWorld world)
        {
            int revision = ExiliumLanguage.Revision;
            bool relabel = captionRevision != revision;
            captionRevision = revision;
            if (relabel) resolvedFont = null;
            for (int i = activeEntries.Count - 1; i >= 0; --i)
            {
                var entry = activeEntries[i];
                if (!entry.IsMenuAudition && !Gfl2Ref.Same(entry.World, world) && !(entry.PersistOnDeath && world == null))
                {
                    activeEntries.RemoveAt(i);
                    continue;
                }
                if (!ReferenceEquals(entry.PlaybackClip, null))
                {
                    // A direct source can be rebound to a line with no caption.
                    // Keep the reading tail on natural completion, but never carry
                    // the old text over to a replacement clip or stop that clip.
                    var source = entry.PlaybackSource;
                    if (!source || !entry.PlaybackClip || source.clip != entry.PlaybackClip)
                    {
                        activeEntries.RemoveAt(i);
                        continue;
                    }
                    if (entry.WaitingForPlayback)
                    {
                        if (!source.isPlaying)
                        {
                            if (Time.timeScale <= .001f || Gfl2Bool.AudioListenerPause())
                                entry.PendingReads = 0;
                            else if (++entry.PendingReads >= 2 && now - entry.StartTime > .24f)
                                activeEntries.RemoveAt(i);
                            continue;
                        }
                        entry.EndTime += now - entry.StartTime;
                        entry.StartTime = now;
                        entry.WaitingForPlayback = false;
                        FormatEntry(entry);
                        continue;
                    }
                }
                if (now >= entry.EndTime) activeEntries.RemoveAt(i);
                else if (relabel) FormatEntry(entry);
            }
        }

        private TMP_FontAsset ResolveCjkFont(TMP_FontAsset original)
        {
            // Menu audition and in-raid dialogue share an overlay across scenes.
            // A random active label can be a Latin-only timer or an icon font.
            if (!resolvedFont) resolvedFont = ExiliumTypography.UiFont(original ? original : TMP_Settings.defaultFontAsset);
            return resolvedFont;
        }

        internal static void ShowMenuAuditionSubtitle(string speakerName, string text, bool isEnemy, float holdSeconds, string voicePath = null)
        {
            var inst = instance;
            if (inst == null || string.IsNullOrEmpty(text)) return;
            float now = Time.unscaledTime;
            float hold = Mathf.Clamp(holdSeconds, 1.8f, 12f);

            for (int i = inst.activeEntries.Count - 1; i >= 0; i--)
            {
                if (inst.activeEntries[i].IsMenuAudition)
                    inst.activeEntries.RemoveAt(i);
            }
            if (inst.activeEntries.Count >= 2)
                inst.activeEntries.RemoveAt(0);

            string spkName = string.IsNullOrEmpty(speakerName) ? "战术人形" : speakerName;
            string colHex = isEnemy ? ColorEnemyBoss : ColorFriendly;
            var entry = new ActiveEntry
            {
                Speaker = null,
                SpeakerName = spkName,
                ColorHex = colHex,
                Text = text,
                VoicePath = voicePath,
                StartTime = now,
                EndTime = now + hold,
                PersistOnDeath = true,
                IsMenuAudition = true
            };
            FormatEntry(entry);
            inst.activeEntries.Add(entry);
        }

        internal static void ClearMenuAuditionSubtitles()
        {
            var inst = instance;
            if (inst == null) return;
            for (int i = inst.activeEntries.Count - 1; i >= 0; i--)
            {
                if (inst.activeEntries[i].IsMenuAudition)
                    inst.activeEntries.RemoveAt(i);
            }
        }

        private void EnsureCanvas()
        {
            if (canvasGo != null)
            {
                if (resolvedFont == null)
                {
                    var f = ResolveCjkFont(rows[0]?.Label?.font);
                    if (f != null)
                    {
                        for (int i = 0; i < rows.Length; i++)
                            if (rows[i]?.Label != null) ExiliumTypography.SetCaption(rows[i].Label, f);
                    }
                }
                return;
            }

            canvasGo = new GameObject("GFL2_VoiceSubtitleOverlay");
            Object.DontDestroyOnLoad(canvasGo);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var container = new GameObject("RowsContainer", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
            container.transform.SetParent(canvasGo.transform, false);
            var cRect = container.GetComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0.5f, 0f);
            cRect.anchorMax = new Vector2(0.5f, 0f);
            cRect.pivot = new Vector2(0.5f, 0f);
            cRect.anchoredPosition = new Vector2(0f, 92f);
            cRect.sizeDelta = new Vector2(1320f, 150f);

            var vlg = container.AddComponent<VerticalLayoutGroup>();
            vlg.childAlignment = TextAnchor.LowerCenter;
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < rows.Length; i++)
            {
                var rowGo = new GameObject("SubtitleRow_" + i, Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
                rowGo.transform.SetParent(container.transform, false);

                var group = rowGo.AddComponent<CanvasGroup>();
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;

                var bg = rowGo.AddComponent<Image>();
                bg.color = new Color(0.03f, 0.04f, 0.07f, 0.90f);
                bg.raycastTarget = false;

                var rowOutline = rowGo.AddComponent<Outline>();
                rowOutline.effectColor = new Color(0.95f, 0.42f, 0.11f, 0.55f);
                rowOutline.effectDistance = new Vector2(1.2f, -1.2f);

                var hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(28, 28, 10, 10);
                hlg.childAlignment = TextAnchor.MiddleCenter;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;

                var fit = rowGo.AddComponent<ContentSizeFitter>();
                fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                var txtGo = new GameObject("Label", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
                txtGo.transform.SetParent(rowGo.transform, false);
                var label = txtGo.AddComponent<TextMeshProUGUI>();
                ExiliumTypography.SetCaption(label, ResolveCjkFont(label.font));
                label.fontSize = 24f;
                label.color = new Color(0.98f, 0.99f, 1.00f, 1f);
                label.alignment = TextAlignmentOptions.Center;
                label.enableWordWrapping = true;
                label.richText = true;
                label.raycastTarget = false;

                var txtShadow = txtGo.AddComponent<Shadow>();
                txtShadow.effectColor = new Color(0f, 0f, 0f, 0.96f);
                txtShadow.effectDistance = new Vector2(1.6f, -1.6f);

                var le = txtGo.AddComponent<LayoutElement>();
                le.preferredWidth = -1f;

                rowGo.SetActive(false);
                rows[i] = new RowWidgets
                {
                    Root = rowGo,
                    Group = group,
                    Backdrop = bg,
                    Label = label
                };
            }
        }

        // Budget only optional preparation work, never defer the visible caption itself.
        private int captionCodeStep;
        private int captionCodeFrame = -1;
        internal static void PrepareLoadingCaptionCode(DestroyerAppearance plugin)
        {
            var overlay = instance;
            if (overlay == null || !ReferenceEquals(overlay.owner, plugin) || overlay.captionCodeStep >= 6) return;
            try
            {
                if (!overlay.enabledConfig.Value) return;
                int frame = Time.frameCount;
                if (overlay.captionCodeFrame == frame) return;
                if (Singleton<AbstractGame>.Instantiated)
                {
                    var game = Singleton<AbstractGame>.Instance;
                    if (!EchelonRaidManager.IsLiveObject(game) || game.Status == GameStatus.Started) return;
                }
                overlay.captionCodeFrame = frame;
                int step = overlay.captionCodeStep++;
                PrepareCaptionCode(step);
            }
            catch (Exception)
            {
                // Failure of optional runtime preparation must not affect regular caption rendering.
                overlay.captionCodeStep = 6;
            }
        }
        // Loading phase only. Resolve existing interop metadata and our own method bodies.
        // No TMP instance, text, font engine, texture, feature queue or audio source is touched.
        private static void PrepareCaptionCode(int step)
        {
            switch (step)
            {
                case 0:
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                        typeof(Il2CppSystem.Collections.Generic.List<uint>).TypeHandle);
                    break;
                case 1:
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                        typeof(Il2CppSystem.Collections.Generic.List<UnityEngine.TextCore.GlyphRect>).TypeHandle);
                    break;
                case 2:
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(
                        ((Action<TextMeshProUGUI, string>)StageCaptionGlyphs).Method.MethodHandle);
                    break;
                case 3:
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(
                        typeof(SubtitlePairs).GetMethod(nameof(SubtitlePairs.Apply),
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).MethodHandle);
                    break;
                case 4:
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(
                        ((Func<TMP_FontAsset, string, SubtitlePairs>)SubtitlePairs.TryOpen).Method.MethodHandle);
                    break;
                case 5:
                {
                    // First wrapped list return resolves the generic argument as well.
                    // Only an empty private list. No shared objects or static lists.
                    var empty = new Il2CppSystem.Collections.Generic.List<UnityEngine.TextCore.GlyphRect>();
                    try { System.GC.KeepAlive(empty.GetRange(0, 0)); }
                    finally { System.GC.KeepAlive(empty); }
                    break;
                }
            }
        }
        // Keep unsupported labels, fallback glyphs and nearly full atlases on TMP's normal path.
        // This method runs only while measuring a changed, visible caption owned by this overlay.
        private static void StageCaptionGlyphs(TextMeshProUGUI label, string formatted)
        {
            try
            {
                if (string.IsNullOrEmpty(formatted) || formatted.Length > 192 || !label ||
                    !label.richText || label.isRightToLeftText || label.fontStyle != FontStyles.Normal ||
                    label.fontWeight != FontWeight.Regular || label.m_TextPreprocessor != null ||
                    label.text != formatted) return;
                var style = label.m_TextStyle;
                if (style != null && (!string.IsNullOrEmpty(style.styleOpeningDefinition) ||
                    !string.IsNullOrEmpty(style.styleClosingDefinition))) return;
                if (!formatted.StartsWith("<color=#7CE8FF>", StringComparison.Ordinal) &&
                    !formatted.StartsWith("<color=#FF6B6B>", StringComparison.Ordinal) &&
                    !formatted.StartsWith("<color=#FFB36B>", StringComparison.Ordinal)) return;
                const int offset = 15;
                int end = formatted.IndexOf("</color>  ", offset, StringComparison.Ordinal);
                if (end <= offset + 1 || end + 10 >= formatted.Length ||
                    !((formatted[offset] == '【' && formatted[end-1] == '】' && formatted[end+10] == '「' && formatted[formatted.Length-1] == '」') ||
                      (formatted[offset] == '[' && formatted[end-1] == ']'))) return;

                var font = label.font;
                var path = ExiliumTypography.LocalUiSource(font);
                if (path == null || Path.GetFileName(path) != "msyhbd.ttc" || !font || !font.sourceFontFile ||
                    font.atlasPopulationMode != AtlasPopulationMode.Dynamic || !font.getFontFeatures ||
                    !TMP_Settings.getFontFeaturesAtRuntime || font.atlasTextureCount != 1 ||
                    font.atlasWidth != 2048 || font.atlasHeight != 2048 || font.atlasPadding != 7 ||
                    font.atlasRenderMode != UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA) return;
                var info = font.faceInfo;
                if (info.faceIndex != 0 || info.pointSize != 72 || info.unitsPerEM != 2048) return;

                // Only the simple color wrapper emitted by FormatEntryText. No tags, escapes,
                // combining marks, directional controls, emoji or alternate font runs.
                Span<char> needed = stackalloc char[40];
                int count = 0;
                for (int i = offset; i < formatted.Length; i++)
                {
                    if (i == end) i += 8;
                    char c = formatted[i];
                    if (!((c >= ' ' && c <= '~' && c != '<' && c != '>' && c != '\\') ||
                          (c >= '\u4e00' && c <= '\u9fff') || (c >= '\u3041' && c <= '\u3096') ||
                          (c >= '\u30a1' && c <= '\u30fa') || "，「」。！？、：；【】（）…—“”·ー～《》".IndexOf(c) >= 0)) return;
                    if (font.HasCharacter((int)c) || needed.Slice(0, count).IndexOf(c) >= 0) continue;
                    if (count == needed.Length) return;
                    needed[count++] = c;
                }
                if (count < 2) return;
                var queue = TMP_FontAsset.k_FontAssets_FontFeaturesUpdateQueue;
                if (queue.Count != 0 && (queue.Count != 1 || !queue.Contains(font))) return;

                // A conservative unused rectangle on this 72 px face. Reserve non-overlapping
                // 128px padded cells with 128px gaps. The final cell needs no trailing gap. Do not expand or switch atlas pages.
                var rects = font.m_FreeGlyphRects;
                bool room = false;
                for (int i = 0; i < rects.Count; i++)
                {
                    var rect = rects[i];
                    if ((rect.width + 128) / 256 * ((rect.height + 128) / 256) >= count) { room = true; break; }
                }
                if (!room) return;
                Span<uint> seen = stackalloc uint[40];
                for (int i = 0; i < count; i++)
                {
                    uint id = font.GetGlyphIndex(needed[i]);
                    if (id == 0 || id >= 29956 || seen.Slice(0, i).IndexOf(id) >= 0) return;
                    seen[i] = id;
                }

                // Preserve first occurrence order, don't import features out of sequence,
                // and keep UpdateLocalPairs after both rows. Never clear the global queue.
                var pending = font.m_GlyphIndexListNewlyAdded;
                int before = pending.Count;
                try { font.TryAddCharacters(new string(needed.Slice(0, count)), out _, false); }
                finally
                {
                    if (pending.Count > before) TMP_FontAsset.RegisterFontAssetForFontFeatureUpdate(font);
                }
            }
            catch (Exception) { } // Always use the real preferredWidth below, including on fallback.
        }

        private bool HasReadyEntry()
        {
            for (int i = 0; i < activeEntries.Count; i++)
                if (!activeEntries[i].WaitingForPlayback) return true;
            return false;
        }

        private bool OnLeaveConfirmation()
        {
            // The native confirmation button occupies the subtitle row. The cursor
            // alone is insufficient: the inventory and command wheel use it too.
            if (!Cursor.visible || Cursor.lockState == CursorLockMode.Locked) return false;
            var ui = EFT.UI.CommonUI.Instantiated ? EFT.UI.CommonUI.Instance : null;
            var leave = ui ? ui.ReconnectionScreen : null;
            if (!leave || !leave.isActiveAndEnabled) return false;
            for (int i = 0; i < activeEntries.Count; ++i)
                if (activeEntries[i].IsMenuAudition) return false;
            return true;
        }

        internal void Tick()
        {
            if (activeEntries.Count == 0)
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            if (!enabledConfig.Value)
            {
                activeEntries.Clear();
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }
            float now = Time.unscaledTime;
            UpdateEntries(now, Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);

            // Poll playback first. A failed start needs neither a canvas nor a font.
            if (!HasReadyEntry())
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            if ((ExternalCameraBridge.IsAnyUiHidden || OnLeaveConfirmation()) && Singleton<GameWorld>.Instantiated)
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            EnsureCanvas();
            if (!canvasGo.activeSelf) canvasGo.SetActive(true);

            TMP_FontAsset measuredFace = null;
            for (int r = 0; r < rows.Length; r++)
            {
                var widget = rows[r];
                if (widget == null) continue;
                if (r >= activeEntries.Count || activeEntries[r].WaitingForPlayback)
                {
                    if (widget.Root.activeSelf) widget.Root.SetActive(false);
                    continue;
                }

                var entry = activeEntries[r];
                if (!widget.Root.activeSelf) widget.Root.SetActive(true);

                string formatted = entry.FormattedText ?? FormatEntryText(entry.ColorHex, entry.SpeakerName, entry.Text);
                // TMP returns a new managed string. Compare the current label once so external edits stay visible.
                if (widget.Label.text != formatted)
                {
                    widget.Label.text = formatted;
                    var le = widget.Label.GetComponent<LayoutElement>();
                    if (le != null)
                    {
                        StageCaptionGlyphs(widget.Label, formatted);
                        le.preferredWidth = widget.Label.preferredWidth > 1160f ? 1160f : -1f;
                        measuredFace = widget.Label.font;
                    }
                }

                float fadeIn = Mathf.Clamp01((now - entry.StartTime) / 0.08f);
                float fadeOut = Mathf.Clamp01((entry.EndTime - now) / 0.28f);
                widget.Group.alpha = Mathf.Min(fadeIn, fadeOut);
            }
            // Preserve the order of all glyphs added by this frame's rows.
            if (measuredFace) UpdateLocalPairs(measuredFace);
        }

        public void Dispose()
        {
            enabledConfig.SettingChanged -= OnEnabledChanged;
            activeEntries.Clear();
            if (canvasGo != null) Object.Destroy(canvasGo);
            canvasGo = null;
            Array.Clear(rows, 0, rows.Length);
            resolvedFont = null;
            if (Gfl2Ref.Same(instance, this)) instance = null;
        }
    }
}
