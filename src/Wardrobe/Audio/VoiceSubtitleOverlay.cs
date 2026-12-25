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

        private GameObject canvasGo;
        private readonly RowWidgets[] rows = new RowWidgets[2];
        private TMP_FontAsset resolvedFont;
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

            if (enabledConfig.Value)
                LoadCatalog(catalogPath);
            enabledConfig.SettingChanged += (_, __) =>
            {
                if (enabledConfig.Value && !catalogLoaded)
                    LoadCatalog(catalogPath);
            };
            instance = this;
            InstallMiyakoBridge(harmony);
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
            if (string.IsNullOrEmpty(speakerName))
                speakerName = bossRole == WildSpawnType.bossBoar ? ExiliumLanguage.Choice("纵火者", "Arsonist") : ExiliumLanguage.Choice("袭击者", "Raider");
            var caption = pool[Math.Abs(Environment.TickCount) % pool.Length];
            EnqueueEntry(speaker, speakerName, ColorEnemyBoss, ExiliumLanguage.Choice(caption.Source, caption.English), clipDuration, persistDeath: false);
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

            string normKey = relativeWavPath.Replace('\\', '/');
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
            if (!subtitleLines.TryGetValue(ExiliumLanguage.VoiceKey(normKey), out string sourceLine) || string.IsNullOrEmpty(sourceLine))
                return "No:NoText";

            // Do not relabel the local Scav or a friendly escort as a hostile unit.
            string charName = ResolveSurfaceSkinName(choice, friendlySide ? (WildSpawnType?)null : actorRole);

            string colorHex = friendlySide ? ColorFriendly : (isSpecialFollower ? ColorEnemyFollower : ColorEnemyBoss);
            bool persistDeath = isLocalPlayer && (trigger == EPhraseTrigger.OnDeath || trigger == EPhraseTrigger.OnAgony);

            EnqueueEntry(speaker, charName, colorHex, ExiliumLanguage.Subtitle(normKey, sourceLine), clipDuration, persistDeath);
            return "Yes";
        }

        private static string FormatEntryText(string colorHex, string speakerName, string text)
        {
            if (ExiliumLanguage.Active)
                return "<color=" + colorHex + ">[" + ExiliumLanguage.Display(speakerName) + "]</color>  " + text;
            return "<color=" + colorHex + ">【" + speakerName + "】</color>  「" + text + "」";
        }

        private void EnqueueEntry(BaseSpeaker speaker, string charName, string colorHex, string line, float clipDuration, bool persistDeath)
        {
            float now = Time.unscaledTime;
            float hold = Mathf.Clamp(clipDuration + 0.38f, 1.75f, 18.0f);
            string formatted = FormatEntryText(colorHex, charName, line);

            for (int i = 0; i < activeEntries.Count; i++)
            {
                if (Gfl2Ref.Same(activeEntries[i].Speaker, speaker))
                {
                    activeEntries[i].SpeakerName = charName;
                    activeEntries[i].ColorHex = colorHex;
                    activeEntries[i].Text = line;
                    activeEntries[i].FormattedText = formatted;
                    activeEntries[i].StartTime = now;
                    activeEntries[i].EndTime = now + hold;
                    activeEntries[i].PersistOnDeath = persistDeath;
                    return;
                }
            }

            if (activeEntries.Count >= 2)
                activeEntries.RemoveAt(0);

            activeEntries.Add(new ActiveEntry
            {
                Speaker = speaker,
                SpeakerName = charName,
                ColorHex = colorHex,
                Text = line,
                FormattedText = formatted,
                StartTime = now,
                EndTime = now + hold,
                PersistOnDeath = persistDeath
            });
        }

        private TMP_FontAsset ResolveCjkFont()
        {
            if (resolvedFont != null) return resolvedFont;
            var existingTmp = Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None);
            for (int i = 0; i < existingTmp.Length; i++)
            {
                var t = existingTmp[i];
                if (t != null && t.font != null && t.gameObject.activeInHierarchy)
                {
                    resolvedFont = t.font;
                    return resolvedFont;
                }
            }
            for (int i = 0; i < existingTmp.Length; i++)
            {
                var t = existingTmp[i];
                if (t != null && t.font != null)
                {
                    resolvedFont = t.font;
                    return resolvedFont;
                }
            }
            resolvedFont = TMP_Settings.defaultFontAsset;
            return resolvedFont;
        }

        internal static void ShowMenuAuditionSubtitle(string speakerName, string text, bool isEnemy, float holdSeconds)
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
            inst.activeEntries.Add(new ActiveEntry
            {
                Speaker = null,
                SpeakerName = spkName,
                ColorHex = colHex,
                Text = text,
                FormattedText = FormatEntryText(colHex, spkName, text),
                StartTime = now,
                EndTime = now + hold,
                PersistOnDeath = true,
                IsMenuAudition = true
            });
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
                    var f = ResolveCjkFont();
                    if (f != null)
                    {
                        for (int i = 0; i < rows.Length; i++)
                            if (rows[i]?.Label != null) rows[i].Label.font = f;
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

            TMP_FontAsset font = ResolveCjkFont();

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
                if (font != null) label.font = font;
                label.fontSize = 24f;
                label.fontStyle = FontStyles.Bold;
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
            if (!Singleton<GameWorld>.Instantiated)
            {
                for (int i = activeEntries.Count - 1; i >= 0; i--)
                {
                    if (!activeEntries[i].PersistOnDeath && !activeEntries[i].IsMenuAudition)
                        activeEntries.RemoveAt(i);
                }
                if (activeEntries.Count == 0)
                {
                    if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                    return;
                }
            }

            float now = Time.unscaledTime;
            for (int i = activeEntries.Count - 1; i >= 0; i--)
            {
                if (now >= activeEntries[i].EndTime)
                    activeEntries.RemoveAt(i);
            }

            if (activeEntries.Count == 0)
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            if (ExternalCameraBridge.IsAnyUiHidden && Singleton<GameWorld>.Instantiated)
            {
                if (canvasGo != null && canvasGo.activeSelf) canvasGo.SetActive(false);
                return;
            }

            EnsureCanvas();
            if (!canvasGo.activeSelf) canvasGo.SetActive(true);

            for (int r = 0; r < rows.Length; r++)
            {
                var widget = rows[r];
                if (widget == null) continue;
                if (r >= activeEntries.Count)
                {
                    if (widget.Root.activeSelf) widget.Root.SetActive(false);
                    continue;
                }

                var entry = activeEntries[r];
                if (!widget.Root.activeSelf) widget.Root.SetActive(true);

                string formatted = entry.FormattedText ?? FormatEntryText(entry.ColorHex, entry.SpeakerName, entry.Text);
                if (!Gfl2Ref.Same(widget.Label.text, formatted) && widget.Label.text != formatted)
                {
                    widget.Label.text = formatted;
                    var le = widget.Label.GetComponent<LayoutElement>();
                    if (le != null)
                        le.preferredWidth = widget.Label.preferredWidth > 1160f ? 1160f : -1f;
                }

                float fadeIn = Mathf.Clamp01((now - entry.StartTime) / 0.08f);
                float fadeOut = Mathf.Clamp01((entry.EndTime - now) / 0.28f);
                widget.Group.alpha = Mathf.Min(fadeIn, fadeOut);
            }
        }

        public void Dispose()
        {
            activeEntries.Clear();
            if (canvasGo != null)
            {
                Object.Destroy(canvasGo);
                canvasGo = null;
            }
            if (Gfl2Ref.Same(instance, this)) instance = null;
        }
    }
}
