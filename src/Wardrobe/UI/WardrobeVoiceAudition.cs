using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    // Unified Voice Appreciation Deck & Elmo Refitting Room Voice / Easter-Egg Engine:
    //   1. Maps all 125 manifest.json triggers + interactions-v2 + interactions-rescue into clean broad Chinese categories
    //      (zero raw English trigger names or uncategorized entries).
    //   2. Displays ungenerated V4 TTS entries as text-only previews (`文本预览 · 待配音`) without audio playback errors,
    //      automatically becoming playable the moment future TTS .wav/.vbank files are dropped in.
    //   3. Powers Refitting Room interactive voices & easter eggs in the Main Menu (where GameWorld/BaseSpeaker do not exist):
    //      slot acknowledgements, sortie confirmations, squad introductions, gifts and vows.
    //      Only explicit manual playback may select arbitrary raid dialogue here.
    internal sealed partial class WardrobePage
    {
        private sealed class AuditionPlayItem
        {
            public string Id;
            public string Category;
            public string Badge;
            public string Title;
            public string SourceTitle; // Original wording is used by the facial mood classifier.
            public string PreviewSubtitle;
            public bool AudioReady;
            public Gfl2InteractionEngine.AuditionTurnInfo[] Turns;
        }

        private struct TriggerMeta
        {
            public int Order;
            public string BroadCat;
            public string Badge;
            public string Title;

            public TriggerMeta(int order, string cat, string badge, string title)
            {
                Order = order;
                BroadCat = cat;
                Badge = badge;
                Title = title;
            }
        }

        // Complete Chinese mapping for all 125 triggers in Audio/manifest.json
        private static readonly Dictionary<string, TriggerMeta> TriggerCatalog =
            new Dictionary<string, TriggerMeta>(StringComparer.OrdinalIgnoreCase)
            {
                // --- 日常与指令 (daily) ---
                ["Greetings"]               = new TriggerMeta(1,   "daily",  "问候致意", "战前问候与联络"),
                ["OnGameStarted"]           = new TriggerMeta(2,   "daily",  "开局部署", "投入战区部署"),
                ["Ready"]                   = new TriggerMeta(3,   "daily",  "整装待命", "战术整备就绪"),
                ["Roger"]                   = new TriggerMeta(4,   "daily",  "收到确认", "复诵确认指令"),
                ["Negative"]                = new TriggerMeta(5,   "daily",  "否定回绝", "无法执行或否决"),
                ["DontKnow"]                = new TriggerMeta(6,   "daily",  "情况不明", "回报态势未知"),
                ["Repeat"]                  = new TriggerMeta(7,   "daily",  "请求复述", "请求重复指令"),
                ["ThankYou"]                = new TriggerMeta(8,   "daily",  "致谢同伴", "向指挥官或队友致谢"),
                ["Cooperation"]             = new TriggerMeta(9,   "daily",  "请求协同", "提议战术配合"),
                ["FollowMe"]                = new TriggerMeta(10,  "daily",  "指令·随行", "招呼小队跟随推进"),
                ["Follower"]                = new TriggerMeta(49,  "combat", "发现亲卫", "发现首领的随从"),
                ["HoldPosition"]            = new TriggerMeta(12,  "daily",  "指令·驻守", "命令原地警戒驻守"),
                ["Stop"]                    = new TriggerMeta(13,  "daily",  "指令·止步", "示意全员立即停步"),
                ["Gogogo"]                  = new TriggerMeta(14,  "daily",  "指令·突击", "下令快速推进突击"),
                ["GoForward"]               = new TriggerMeta(15,  "daily",  "前出推进", "向正前方机动推进"),
                ["Going"]                   = new TriggerMeta(16,  "daily",  "机动就位", "动身前往目标位置"),
                ["OnPosition"]              = new TriggerMeta(17,  "daily",  "到达战位", "抵达指定战术掩体"),
                ["Regroup"]                 = new TriggerMeta(18,  "daily",  "指令·集结", "收拢小队重整队形"),
                ["Spreadout"]               = new TriggerMeta(19,  "daily",  "指令·散开", "拉开间距分散站位"),
                ["GetBack"]                 = new TriggerMeta(20,  "daily",  "指令·后撤", "脱离接触向后撤退"),
                ["GetInCover"]              = new TriggerMeta(21,  "daily",  "寻找掩体", "提醒进入掩体规避"),
                ["HoldFire"]                = new TriggerMeta(22,  "daily",  "指令·停火", "示意隐蔽切勿开火"),
                ["Silence"]                 = new TriggerMeta(23,  "daily",  "保持静默", "压低声响潜行警戒"),
                ["Attention"]               = new TriggerMeta(24,  "daily",  "提高警戒", "提醒周遭风吹草动"),
                ["Look"]                    = new TriggerMeta(25,  "daily",  "观察指示", "指向目标方位观察"),
                ["Warning"]                 = new TriggerMeta(26,  "daily",  "危险示警", "察觉异常发出警告"),
                ["NoisePhrase"]             = new TriggerMeta(27,  "daily",  "异响察觉", "捕捉到可疑声响"),
                ["Clear"]                   = new TriggerMeta(28,  "daily",  "区域安全", "确认周边肃清无敌情"),
                ["OnYourOwn"]               = new TriggerMeta(29,  "daily",  "自由行动", "解除编组各自机动"),
                ["Alone"]                   = new TriggerMeta(30,  "daily",  "孤身一人", "独自行动低语"),
                ["OnMutter"]                = new TriggerMeta(31,  "daily",  "巡逻低语", "日常巡逻轻声自语"),
                ["MumblePhrase"]            = new TriggerMeta(32,  "daily",  "战术自语", "待命与行军随口念白"),
                ["OnEnemyConversation"]     = new TriggerMeta(49,  "combat", "敌方交谈", "听见敌人说话"),

                // --- 接敌与交战 (combat) ---
                ["LocateHostiles"]          = new TriggerMeta(40,  "combat", "索敌通报", "搜索并标定敌军方位"),
                ["OnFirstContact"]          = new TriggerMeta(41,  "combat", "首次接敌", "遭遇敌军打响首轮交火"),
                ["OnRepeatedContact"]       = new TriggerMeta(42,  "combat", "再次接敌", "与敌军再度正面交锋"),
                ["InTheFront"]              = new TriggerMeta(43,  "combat", "正面敌情", "正前方发现敌对目标"),
                ["LeftFlank"]               = new TriggerMeta(44,  "combat", "左翼敌情", "左侧翼出现包抄敌军"),
                ["RightFlank"]              = new TriggerMeta(45,  "combat", "右翼敌情", "右侧翼出现包抄敌军"),
                ["OnSix"]                   = new TriggerMeta(46,  "combat", "后方遇袭", "六点钟方向敌情预警"),
                ["Scav"]                    = new TriggerMeta(47,  "combat", "发现散兵", "目击拾荒武装散兵"),
                ["Boss"]                    = new TriggerMeta(48,  "combat", "发现首领", "目击高威胁敌方首领"),
                ["Cultist"]                 = new TriggerMeta(49,  "combat", "夜行狂信", "遭遇潜行邪教武装"),
                ["Zombie"]                  = new TriggerMeta(50,  "combat", "感染目标", "遭遇坍塌感染体"),
                ["Btr"]                     = new TriggerMeta(51,  "combat", "装甲载具", "发现装甲战车逼近"),
                ["SniperPhrase"]            = new TriggerMeta(52,  "combat", "狙击预警", "锁定高处敌方狙击手"),
                ["Mine"]                    = new TriggerMeta(53,  "combat", "地雷预警", "发现诡雷与爆炸物陷阱"),
                ["Rat"]                     = new TriggerMeta(54,  "combat", "伏兵预警", "识破暗处蹲守伏兵"),
                ["OnFight"]                 = new TriggerMeta(55,  "combat", "交火压制", "激烈枪战正面压制"),
                ["Fire"]                    = new TriggerMeta(56,  "combat", "开火射击", "下令集火射击目标"),
                ["Suppress"]                = new TriggerMeta(57,  "combat", "火力倾泻", "持续压制敌方掩体"),
                ["Covering"]                = new TriggerMeta(58,  "combat", "火力掩护", "为队友提供掩护射击"),
                ["CoverMe"]                 = new TriggerMeta(59,  "combat", "请求掩护", "呼叫队友提供火力支援"),
                ["UnderFire"]               = new TriggerMeta(60,  "combat", "遭到压制", "承受猛烈火力压制"),
                ["OnGrenade"]               = new TriggerMeta(61,  "combat", "投掷手雷", "投出破片或战术手雷"),
                ["OnEnemyGrenade"]          = new TriggerMeta(62,  "combat", "敌雷预警", "敌方手雷落点紧急规避"),
                ["OnWeaponReload"]          = new TriggerMeta(63,  "combat", "更换弹匣", "战术换弹请求掩护"),
                ["OnOutOfAmmo"]             = new TriggerMeta(64,  "combat", "弹药告罄", "主武器弹药耗尽告警"),
                ["OnWeaponJammed"]          = new TriggerMeta(65,  "combat", "枪械卡壳", "武器供弹卡壳排障"),
                ["OnWeaponMisfired"]        = new TriggerMeta(66,  "combat", "底火哑火", "击发失败紧急处置"),
                ["WeaponBroken"]            = new TriggerMeta(67,  "combat", "武器损毁", "枪械结构故障无法射击"),
                ["OnSwitchToMeleeWeapon"]   = new TriggerMeta(68,  "combat", "切换近战", "拔出近战白刃迎敌"),
                ["KnifesOnly"]              = new TriggerMeta(69,  "combat", "白刃格斗", "近身冷兵器肉搏"),
                ["NeedAmmo"]                = new TriggerMeta(70,  "combat", "请求弹药", "呼叫补充弹匣弹药"),
                ["NeedFrag"]                = new TriggerMeta(71,  "combat", "请求手雷", "呼叫支援投掷物"),
                ["NeedWeapon"]              = new TriggerMeta(72,  "combat", "请求武器", "急需可用枪械支援"),
                ["NeedArmor"]               = new TriggerMeta(73,  "combat", "请求护甲", "护甲损毁请求防护支援"),
                ["NeedSniper"]              = new TriggerMeta(74,  "combat", "请求狙击", "呼叫远距精确火力"),
                ["OnLostVisual"]            = new TriggerMeta(75,  "combat", "目标丢失", "敌军脱离视野范围"),
                ["LostVisual"]              = new TriggerMeta(76,  "combat", "视线受阻", "烟雾掩体阻断目视"),
                ["HandsUp"]                 = new TriggerMeta(77,  "combat", "逼降喝令", "喝令目标放下武器"),
                ["DontShoot"]               = new TriggerMeta(78,  "combat", "停火识别", "表明友军身份制止误击"),
                ["FriendlyFire"]            = new TriggerMeta(79,  "combat", "误伤警告", "遭到友军火力擦伤警告"),
                ["LowKarmaAttack"]          = new TriggerMeta(80,  "combat", "背叛反击", "痛斥违约袭击并反击"),
                ["TeamKill"]                = new TriggerMeta(81,  "combat", "友军误击", "谴责误击同阵营人员"),
                ["Provocation"]             = new TriggerMeta(82,  "combat", "战地挑衅", "向敌方阵地喊话挑衅"),
                ["Toxic"]                   = new TriggerMeta(83,  "combat", "强硬威慑", "高压威慑敌方心理"),
                ["Mooing"]                  = new TriggerMeta(84,  "combat", "嘲讽激将", "嘲弄引诱敌军露头"),
                ["OpenDoor"]                = new TriggerMeta(85,  "combat", "破门突入", "开启房门突入清剿"),

                // --- 战果与搜撤 (loot) ---
                ["EnemyHit"]                = new TriggerMeta(90,  "loot",   "命中目标", "确认弹着有效命中敌军"),
                ["OnEnemyShot"]             = new TriggerMeta(91,  "loot",   "重创目标", "精准射击重创敌方单位"),
                ["OnEnemyDown"]             = new TriggerMeta(92,  "loot",   "击毙目标", "确认击倒敌方战斗人员"),
                ["EnemyDown"]               = new TriggerMeta(93,  "loot",   "确认歼灭", "肃清目标通报战果"),
                ["ScavDown"]                = new TriggerMeta(94,  "loot",   "肃清散兵", "击毙敌对拾荒武装"),
                ["Down"]                    = new TriggerMeta(143, "injury", "倒地求援", "自己倒地后求助"),
                ["CheckHim"]                = new TriggerMeta(96,  "loot",   "补枪验尸", "上前确认敌军生死状态"),
                ["KnifeKill"]               = new TriggerMeta(97,  "loot",   "近战处决", "白刃一击终结敌军"),
                ["Killederdeaf"]            = new TriggerMeta(98,  "loot",   "震慑歼敌", "震撼弹掩护下歼灭目标"),
                ["GoodWork"]                = new TriggerMeta(99,  "loot",   "战果称赞", "嘉奖队友出色战果"),
                ["OnGoodWork"]              = new TriggerMeta(100, "loot",   "默契喝彩", "庆祝协同作战胜利"),
                ["BadWork"]                 = new TriggerMeta(101, "loot",   "失误叹息", "对作战失误表示惋惜"),
                ["GoLoot"]                  = new TriggerMeta(102, "loot",   "指令·搜刮", "示意队友打扫战场物资"),
                ["OnLoot"]                  = new TriggerMeta(103, "loot",   "物资搜刮", "搜索战术物资箱包"),
                ["LootGeneric"]             = new TriggerMeta(104, "loot",   "取得物资", "收入常规战利品"),
                ["LootWeapon"]              = new TriggerMeta(105, "loot",   "缴获武器", "缴获精良枪械装备"),
                ["LootMoney"]               = new TriggerMeta(106, "loot",   "取得资金", "搜获现金与交易货币"),
                ["LootKey"]                 = new TriggerMeta(107, "loot",   "取得钥匙", "发现关键房门钥匙卡"),
                ["LootContainer"]           = new TriggerMeta(108, "loot",   "开启容器", "打开储物箱检视战利品"),
                ["LootBody"]                = new TriggerMeta(109, "loot",   "搜检遗物", "搜索倒地目标随身装备"),
                ["LootNothing"]             = new TriggerMeta(110, "loot",   "空手而归", "容器搜空一无所获"),
                ["LockedDoor"]              = new TriggerMeta(111, "loot",   "门锁封闭", "房门上锁需要钥匙开启"),
                ["ExitLocated"]             = new TriggerMeta(112, "loot",   "撤离确认", "抵达撤离点准备归航"),

                // --- 受创与状态 (injury) ---
                ["Hit"]                     = new TriggerMeta(120, "injury", "受击反应", "护甲或躯体承受冲击"),
                ["OnBeingHurt"]             = new TriggerMeta(121, "injury", "中弹受击", "交火中弹受创闷哼"),
                ["OnBeingHurtDissapoinment"]= new TriggerMeta(122, "injury", "受创不甘", "负伤受挫咬牙坚持"),
                ["HurtLight"]               = new TriggerMeta(123, "injury", "受创·轻伤", "轻微擦伤不影响作战"),
                ["HurtMedium"]              = new TriggerMeta(124, "injury", "受创·中伤", "中度负伤请求留意掩护"),
                ["HurtHeavy"]               = new TriggerMeta(125, "injury", "受创·重伤", "严重受创机能受损"),
                ["HurtNearDeath"]           = new TriggerMeta(126, "injury", "受创·濒危", "生命体征濒临极限"),
                ["OnAgony"]                 = new TriggerMeta(127, "injury", "重创痛楚", "剧烈创伤痛苦喘息"),
                ["LightBleeding"]           = new TriggerMeta(128, "injury", "轻微失血", "伤口渗血需要止血带"),
                ["Bleeding"]                = new TriggerMeta(129, "injury", "失血告警", "持续流血请求止血处理"),
                ["HeavyBleeding"]           = new TriggerMeta(130, "injury", "动脉大出血", "严重失血急需紧急止血"),
                ["LegBroken"]               = new TriggerMeta(131, "injury", "下肢骨折", "腿部受损机动能力受限"),
                ["HandBroken"]              = new TriggerMeta(132, "injury", "上肢受损", "手臂负伤影响持枪稳定"),
                ["Dehydrated"]              = new TriggerMeta(133, "injury", "严重脱水", "水分耗尽急需饮水补给"),
                ["Exhausted"]               = new TriggerMeta(134, "injury", "体力透支", "能量枯竭急需口粮补给"),
                ["Frozen"]                  = new TriggerMeta(135, "injury", "低温失温", "严寒环境机体失温告警"),
                ["OnBreath"]                = new TriggerMeta(136, "injury", "急促喘息", "高负荷冲刺或负伤呼吸"),
                ["StartHeal"]               = new TriggerMeta(137, "injury", "战地自救", "使用医疗包处理创口"),
                ["NeedMedkit"]              = new TriggerMeta(138, "injury", "请求医疗", "呼叫医疗兵或急救物资"),
                ["Help"]                    = new TriggerMeta(139, "injury", "紧急呼救", "陷入险境呼叫同伴救援"),
                ["NeedHelp"]                = new TriggerMeta(140, "injury", "请求支援", "战况吃紧请求队友驰援"),
                ["Sos"]                     = new TriggerMeta(141, "injury", "濒危求救", "绝境发出最高优先求救"),
                ["OnFriendlyDown"]          = new TriggerMeta(142, "injury", "友军倒地", "目击同伴重伤倒地告警"),
                ["Mandown"]                 = new TriggerMeta(143, "injury", "痛失同伴", "确认友军战损倒下"),
                ["OnDeath"]                 = new TriggerMeta(144, "injury", "战损退场", "力战倒下退出战斗")
            };

        private static readonly (string Key, string Title)[] AuditionCategories =
        {
            ("all",    "全部"),
            ("daily",  "日常与指令"),
            ("combat", "接敌与交战"),
            ("loot",   "战果与搜撤"),
            ("injury", "受创与状态"),
            ("rescue", "战地互救"),
            ("solo",   "随行与陪伴"),
            ("squad",  "小队与协同"),
            ("refit",  "整备室"),
            ("voice",  "补充原声"),
            ("cn",     "中文语音"),
            ("radio",  "车载广播")
        };

        private static TriggerMeta ResolveTriggerMeta(string trigger)
        {
            if (!string.IsNullOrEmpty(trigger) && TriggerCatalog.TryGetValue(trigger, out var found))
                return found;

            string t = trigger ?? "";
            if (t.IndexOf("Loot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Down", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Kill", StringComparison.OrdinalIgnoreCase) >= 0)
                return new TriggerMeta(850, "loot", "战果与搜刮", "战场搜刮与战果通报");

            if (t.IndexOf("Hurt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Bleed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Broken", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Heal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Help", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Death", StringComparison.OrdinalIgnoreCase) >= 0)
                return new TriggerMeta(860, "injury", "受创与医疗", "负伤告警与战地救护");

            if (t.IndexOf("Fight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Enemy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Weapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                t.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0)
                return new TriggerMeta(870, "combat", "交火作战", "战术交火与武器状态");

            return new TriggerMeta(880, "daily", "战术通讯", "日常指令与小队联络");
        }

        // Safe EFT native UI sound helper
        internal static void PlayEftSound(EUISoundType soundType)
        {
            try
            {
                if (Singleton<GUISounds>.Instantiated)
                    Singleton<GUISounds>.Instance.PlayUISound(soundType);
            }
            catch { }
        }

        private GameObject auditionAudioGo;
        private AudioSource auditionSource;
        private readonly Queue<Gfl2InteractionEngine.AuditionTurnInfo> auditionQueue = new Queue<Gfl2InteractionEngine.AuditionTurnInfo>(6);
        private float auditionNextTurnAt;
        private int auditionTotalTurns;
        private int auditionPlayedTurns;
        private int auditionCurrentPriority;
        private float auditionStartedAt = -999f;
        private static readonly Dictionary<string, float> refitEventCooldowns =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private string auditionPlayingItemId = "";
        private string auditionCurrentTitle = "";
        private string auditionSourceTitle = "";
        private string auditionCurrentSpeaker = "";
        private string auditionCurrentSubtitle = "";
        private Gfl2InteractionEngine.AuditionTurnInfo pendingAuditionTurn;
        private AudioClip auditionOwnedClip;
        private int pendingAuditionReads;
        private string auditionVoicePath, auditionSourceSpeaker, auditionSourceSubtitle;
        private int auditionCaptionRevision;
        private bool auditionCurrentTextOnly;

        private bool auditionShowEnemies;
        private string auditionLineSearch = "";
        private string auditionSelectedChoiceId;
        private string auditionCategory = "all";
        private LockerList auditionLineScroll;
        private Text auditionNowTitleText;
        private Text auditionNowSubText;
        private Image auditionNowEdge;

        private bool cachedCatalogReady;
        private int cachedCatalogLanguage;
        private static bool IsArchiveExtra(AuditionPlayItem item) =>
            item.Category == "cn" || item.Category == "voice" || item.Category == "radio";
        private string cachedCatalogChoiceId;
        private bool cachedCatalogHostileMode;
        private string cachedCatalogModeNote = "";
        private readonly List<AuditionPlayItem> cachedAuditionItems = new List<AuditionPlayItem>(384);
        private Action onAuditionPlaybackStateChanged;

        private bool IsAuditionItemCurrentlyPlaying(string itemId)
        {
            if (string.IsNullOrEmpty(itemId) || auditionPlayingItemId != itemId)
                return false;
            if (auditionCurrentTextOnly)
                return Time.unscaledTime < auditionNextTurnAt;
            return pendingAuditionTurn != null || auditionQueue.Count > 0 ||
                (auditionSource != null && auditionSource.isPlaying) || Time.unscaledTime < auditionNextTurnAt;
        }

        private IReadOnlyList<AuditionPlayItem> GetAuditionItemsForChoice(WardrobeChoice choice, bool hostileMode, out string modeNote)
        {
            auditionSelectedChoiceId = choice?.Id ?? "";
            auditionShowEnemies = hostileMode;
            EnsureAuditionCatalogBuilt();
            modeNote = cachedCatalogModeNote ?? "";
            return cachedAuditionItems;
        }

        private void ToggleAuditionItemPlayback(AuditionPlayItem item)
        {
            if (item == null) return;
            if (IsAuditionItemCurrentlyPlaying(item.Id))
            {
                PlayEftSound(EUISoundType.ButtonClick);
                StopVoiceAudition();
                onAuditionPlaybackStateChanged?.Invoke();
                return;
            }
            PlayAuditionItem(item);
            if (auditionCurrentTextOnly)
                auditionNextTurnAt = Time.unscaledTime + 3.6f;
            onAuditionPlaybackStateChanged?.Invoke();
        }

        private AudioSource EnsureAuditionAudioSource()
        {
            if (auditionSource != null && auditionAudioGo != null)
                return auditionSource;
            auditionAudioGo = new GameObject("GFL2_RefitVoiceAudition");
            Object.DontDestroyOnLoad(auditionAudioGo);
            auditionSource = auditionAudioGo.AddComponent<AudioSource>();
            auditionSource.playOnAwake = false;
            auditionSource.loop = false;
            auditionSource.spatialBlend = 0f;
            auditionSource.bypassReverbZones = true;
            auditionSource.ignoreListenerPause = true;
            auditionSource.volume = 0f;
            return auditionSource;
        }

        internal void StopVoiceAudition()
        {
            auditionQueue.Clear();
            activeRefitSynergy = null;
            auditionNextTurnAt = 0f;
            auditionPlayingItemId = "";
            auditionTotalTurns = 0;
            auditionPlayedTurns = 0;
            auditionCurrentPriority = 0;
            auditionCurrentTitle = "";
            auditionSourceTitle = "";
            auditionCurrentSpeaker = "";
            auditionCurrentSubtitle = "";
            pendingAuditionTurn = null;
            var owned = auditionOwnedClip;
            auditionOwnedClip = null;
            auditionVoicePath = auditionSourceSpeaker = auditionSourceSubtitle = null;
            auditionCurrentTextOnly = false;
            VoiceSubtitleOverlay.ClearMenuAuditionSubtitles();
            LoungeFacialExperiment.NotifyAuditionStopped();
            if (auditionSource && owned && auditionSource.clip == owned)
            {
                auditionSource.Stop();
                auditionSource.clip = null;
            }
            RefreshAuditionBannerLabels();
        }

        private void DisposeVoiceAudition()
        {
            StopVoiceAudition();
            if (auditionAudioGo != null)
            {
                Object.Destroy(auditionAudioGo);
                auditionAudioGo = null;
                auditionSource = null;
            }
        }

        private void TickVoiceAudition()
        {
            if (!ReferenceEquals(auditionOwnedClip, null) &&
                (!auditionSource || !auditionOwnedClip || auditionSource.clip != auditionOwnedClip))
            {
                StopVoiceAudition();
                return;
            }
            if (pendingAuditionTurn != null)
            {
                if (!RefitSynergyStillValid())
                    StopVoiceAudition();
                else if (auditionSource.isPlaying)
                    BeginAuditionCaption(pendingAuditionTurn, auditionOwnedClip);
                else if (Gfl2Bool.AudioListenerPause())
                {
                    pendingAuditionReads = 0;
                    auditionNextTurnAt = Time.unscaledTime + .24f;
                }
                else if (++pendingAuditionReads >= 2 && Time.unscaledTime >= auditionNextTurnAt)
                    StopVoiceAudition();
                return;
            }
            if (auditionVoicePath != null && auditionCaptionRevision != ExiliumLanguage.Revision)
            {
                TranslateAuditionCaption();
                RefreshAuditionBannerLabels();
                onAuditionPlaybackStateChanged?.Invoke();
            }
            if (auditionQueue.Count == 0)
            {
                if (!string.IsNullOrEmpty(auditionPlayingItemId) &&
                    (auditionCurrentTextOnly || (auditionSource != null && !auditionSource.isPlaying)) &&
                    Time.unscaledTime >= auditionNextTurnAt)
                {
                    auditionPlayingItemId = "";
                    activeRefitSynergy = null;
                    RefreshAuditionBannerLabels();
                    onAuditionPlaybackStateChanged?.Invoke();
                }
                return;
            }

            if (Time.unscaledTime < auditionNextTurnAt)
                return;
            if (auditionSource != null && auditionSource.isPlaying)
                return;

            if (!RefitSynergyStillValid())
            {
                StopVoiceAudition();
                return;
            }
            var next = auditionQueue.Dequeue();
            if (!PlaySingleTurnNow(next))
                StopVoiceAudition();
        }

        private void PlayAuditionItem(AuditionPlayItem item)
        {
            if (item == null || item.Turns == null || item.Turns.Length == 0)
                return;

            // Pending TTS text-only preview: display full script cleanly + centered subtitle without playing missing audio!
            if (!item.AudioReady || plugin.Audio == null)
            {
                StopVoiceAudition();
                PlayEftSound(EUISoundType.ButtonClick);
                auditionPlayingItemId = item.Id ?? "";
                auditionCurrentTitle = (item.Title ?? "") + ExiliumLanguage.Choice("（待配音文本预览）", " (text only)");
                auditionCurrentSpeaker = ExiliumLanguage.Display(item.Turns[0]?.SpeakerName ?? "战术人形");
                auditionCurrentSubtitle = item.PreviewSubtitle ?? "";
                auditionCurrentTextOnly = true;
                auditionTotalTurns = item.Turns.Length;
                auditionPlayedTurns = item.Turns.Length;
                VoiceSubtitleOverlay.ShowMenuAuditionSubtitle(
                    auditionCurrentSpeaker,
                    auditionCurrentSubtitle,
                    auditionShowEnemies,
                    4.5f);
                RefreshAuditionBannerLabels();
                return;
            }

            StopVoiceAudition();
            auditionCurrentPriority = 99;
            auditionStartedAt = Time.unscaledTime;
            auditionPlayingItemId = item.Id ?? "";
            auditionCurrentTitle = item.Title ?? "";
            auditionSourceTitle = item.SourceTitle ?? auditionCurrentTitle;
            auditionTotalTurns = item.Turns.Length;
            auditionPlayedTurns = 0;

            for (int i = 0; i < item.Turns.Length; i++)
                auditionQueue.Enqueue(item.Turns[i]);

            var first = auditionQueue.Dequeue();
            if (!PlaySingleTurnNow(first))
            {
                StopVoiceAudition();
            }
        }

        private bool PlaySingleTurnNow(Gfl2InteractionEngine.AuditionTurnInfo turn)
        {
            if (turn == null || string.IsNullOrEmpty(turn.Wav) || plugin.Audio == null)
                return false;

            var clip = plugin.Audio.LoadPreviewClip(turn.Wav);
            if (clip == null)
                return false;

            var src = EnsureAuditionAudioSource();
            if (!src || (src.clip && src.clip != auditionOwnedClip)) return false;
            try
            {
                src.Stop();
                auditionOwnedClip = clip;
                src.clip = clip;
                plugin.Audio.BindAuditionOutput(src);
                src.Play();
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("Refit voice playback failed: " + ex.GetBaseException().Message);
                return false;
            }
            if (!src || src.clip != clip) return false;
            if (src.isPlaying) BeginAuditionCaption(turn, clip);
            else
            {
                // Allow the mixer a startup frame before advancing a multi-speaker queue.
                pendingAuditionTurn = turn;
                pendingAuditionReads = 0;
                auditionNextTurnAt = Time.unscaledTime + .24f;
            }
            return true;
        }

        private void BeginAuditionCaption(Gfl2InteractionEngine.AuditionTurnInfo turn, AudioClip clip)
        {
            pendingAuditionTurn = null;
            auditionPlayedTurns++;
            auditionCurrentTextOnly = false;
            auditionVoicePath = turn.Wav;
            auditionSourceSpeaker = !string.IsNullOrEmpty(turn.SpeakerName)
                ? turn.SpeakerName
                : VoiceSubtitleOverlay.LookupSpeakerName(turn.CharId, turn.CharId);
            var autoEngine = auditionCurrentPriority >= 1 && auditionCurrentPriority <= 5
                ? Gfl2InteractionEngine.Instance : null;
            auditionSourceSubtitle = autoEngine != null ? autoEngine.RefitSubtitle(turn.Wav)
                : turn.SubtitleOverride ?? VoiceSubtitleOverlay.LookupSubtitleLine(turn.Wav);
            TranslateAuditionCaption();
            float holdDur = Mathf.Max(0.35f, clip.length) + 0.28f;
            auditionNextTurnAt = Time.unscaledTime + holdDur;

            // Show prominent centered subtitle at bottom-center of screen during manual audition!
            VoiceSubtitleOverlay.ShowMenuAuditionSubtitle(
                auditionSourceSpeaker,
                string.IsNullOrEmpty(auditionSourceSubtitle) ? auditionCurrentSubtitle : auditionSourceSubtitle,
                auditionShowEnemies,
                Mathf.Max(2.4f, clip.length + 0.55f), auditionVoicePath);

            // Isolated Lounge Facial Experiment hook (zero effect when ExperimentalLoungeExpressions is off)
            LoungeFacialExperiment.NotifyAuditionStarted(
                turn.CharId, turn.Wav, clip.length, auditionSourceTitle, auditionPlayingItemId);

            RefreshAuditionBannerLabels();
        }

        private void TranslateAuditionCaption()
        {
            auditionCaptionRevision = ExiliumLanguage.Revision;
            auditionCurrentSpeaker = ExiliumLanguage.Display(auditionSourceSpeaker);
            string source = auditionSourceSubtitle;
            string sub = ExiliumLanguage.Subtitle(auditionVoicePath, source == "（喘息）" ? ExiliumLanguage.Display(source) : source);
            auditionCurrentSubtitle = !string.IsNullOrEmpty(sub)
                ? sub
                : (!string.IsNullOrEmpty(auditionCurrentTitle)
                    ? ExiliumLanguage.Choice("（" + auditionCurrentTitle + "）", "(" + auditionCurrentTitle + ")")
                    : ExiliumLanguage.Display("（战术语音通讯）"));
        }

        private void RefreshAuditionBannerLabels()
        {
            bool active = !auditionCurrentTextOnly &&
                          (!string.IsNullOrEmpty(auditionPlayingItemId) || (auditionSource != null && auditionSource.isPlaying));
            if (auditionNowEdge != null)
                auditionNowEdge.color = auditionCurrentTextOnly ? Gold : (active ? Green : Accent);

            if (auditionNowTitleText != null)
            {
                if (!string.IsNullOrEmpty(auditionCurrentSpeaker))
                {
                    string step = auditionTotalTurns > 1 && !auditionCurrentTextOnly
                        ? (" (" + auditionPlayedTurns + "/" + auditionTotalTurns + ")")
                        : "";
                    string statePrefix = auditionCurrentTextOnly ? "文本预览 · " : (active ? "正在播报 · " : "最近播报 · ");
                    if (ExiliumLanguage.Active)
                        statePrefix = auditionCurrentTextOnly ? "Text preview · " : (active ? "Playing · " : "Last played · ");
                    auditionNowTitleText.text = statePrefix + ExiliumLanguage.Choice("【" + auditionCurrentSpeaker + "】", "[" + auditionCurrentSpeaker + "]") + step +
                        (!string.IsNullOrEmpty(auditionCurrentTitle) ? ("  —  " + auditionCurrentTitle) : "");
                    auditionNowTitleText.color = auditionCurrentTextOnly ? Gold : (active ? Green : AccentBright);
                }
                else
                {
                    auditionNowTitleText.text = ExiliumLanguage.Display("语音鉴赏终端 · 点击任意台词即时试听（待配音条目支持完整文本预览）");
                    auditionNowTitleText.color = Ink;
                }
            }

            if (auditionNowSubText != null)
            {
                auditionNowSubText.text = !string.IsNullOrEmpty(auditionCurrentSubtitle)
                    ? ExiliumLanguage.Choice("「" + auditionCurrentSubtitle + "」", "“" + auditionCurrentSubtitle + "”")
                    : ExiliumLanguage.Display("已按作战情境、战地互救、独处铭契与小队协同分类归档，战局内自动触发");
                auditionNowSubText.color = !string.IsNullOrEmpty(auditionCurrentSubtitle) ? Ink : Muted;
            }
        }

        private void SelectBestAvailableCategory()
        {
            if (auditionCategory == "all" || cachedAuditionItems.Any(x => x.Category == auditionCategory))
                return;
            auditionCategory = "all";
        }

        private WardrobeChoice ResolveAuditionChoice()
        {
            if (!string.IsNullOrEmpty(auditionSelectedChoiceId))
            {
                var found = plugin.Catalog.Find(auditionSelectedChoiceId);
                if (found != null) return found;
            }
            var initial = loungeChoice ?? plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
            if (initial != null) auditionSelectedChoiceId = initial.Id;
            return initial;
        }

        // Only localize the presentation copy. Keep the scene definitions, cue IDs and
        // original title used by the expression system independent of the UI language.
        private static string AuditionLabel(string label)
        {
            if (!ExiliumLanguage.Active || string.IsNullOrEmpty(label)) return label;
            string translated = ExiliumLanguage.VoiceLabel(label, null);
            if (translated != null) return translated;

            // CollectAuditionScenes attaches the participant directly to the verb in
            // these titles. Extract only the known template so rescue roles stay intact.
            string title = label.Replace("（标准好感）", "").Replace("（铭契好感）", "");
            string Participant(string before, string after = "")
            {
                int length = title.Length - before.Length - after.Length;
                if (length <= 0 || !title.StartsWith(before, StringComparison.Ordinal) ||
                    !title.EndsWith(after, StringComparison.Ordinal)) return null;
                string name = title.Substring(before.Length, length);
                if (name == "队友") return "a teammate";
                if (name == "敌方首领") return "the boss";
                return ExiliumLanguage.VoiceLabel(name, null);
            }

            string who = Participant("指挥官救起");
            if (who != null) return "Commander rescues " + who;
            who = Participant("", "救起指挥官");
            if (who != null) return who + " rescues the Commander";
            who = Participant("战地互救 · 救起");
            if (who != null) return "Rescue " + who;
            who = Participant("战地互救 · 由", "救起");
            if (who != null) return "Rescued by " + who;
            who = Participant("终结强敌 · 击败");
            if (who != null) return "Defeat " + who;
            who = Participant("宿命交锋对话 · 指挥官 × ");
            if (who != null) return "Commander vs. " + who;

            // Duo entries can carry both a speaker prefix and a numbered take.
            string duo = title.Replace("双人出击部署", "Deploy together")
                .Replace("双人巡逻闲聊", "Patrol chat")
                .Replace("双人协力歼敌", "Joint takedown")
                .Replace("护主紧急反击", "Protect the Commander")
                .Replace("双人静谧私语", "Quiet conversation")
                .Replace("携手撤离归途", "Extract together");
            return duo == title ? label : ExiliumLanguage.VoiceLabel(duo, label);
        }

        private static string TacticalVoiceFallback(string speaker) =>
            ExiliumLanguage.Choice("（" + speaker + " 战术语音）", "(" + speaker + " · Tactical voice)");

        private void EnsureAuditionCatalogBuilt()
        {
            var choice = ResolveAuditionChoice();
            string cid = choice?.Id ?? "";
            bool hostile = choice != null && (auditionShowEnemies || WardrobeCatalog.IsEnemyChoice(choice));
            var speakerSlot = plugin.Assignments?.FindTarget(activeSlotKey);
            bool scavSlot = WardrobeAssignments.UseScavRole(speakerSlot);
            // One model can be shared by different Scav roles, for example skier and cursedAssault.
            if (scavSlot) cid += "|" + speakerSlot.Key;
            var v2 = Gfl2InteractionEngine.Instance;
            var tact = SquadInteractiveDirector.Instance;
            bool readyNow = plugin.Audio != null && v2 != null && v2.IsReady && tact != null && tact.HasDedicatedManifest;
            if (readyNow && cachedCatalogReady && cid == cachedCatalogChoiceId &&
                hostile == cachedCatalogHostileMode && cachedCatalogLanguage == ExiliumLanguage.Revision)
                return;

            cachedCatalogLanguage = ExiliumLanguage.Revision;
            cachedCatalogReady = readyNow;
            cachedCatalogChoiceId = cid;
            cachedCatalogHostileMode = hostile;
            cachedAuditionItems.Clear();
            cachedCatalogModeNote = "";

            if (choice?.Character == null || plugin.Audio == null)
            {
                cachedCatalogModeNote = "音频引擎尚未就绪";
                return;
            }

            string voiceKey = plugin.Audio.ResolvePreviewVoiceKey(choice, hostile, out cachedCatalogModeNote);
            string speakerName = hostile || scavSlot
                ? HostileDisplayName(choice, speakerSlot)
                : ExiliumLanguage.Display(VoiceSubtitleOverlay.LookupSpeakerName(choice.Character.id, choice.Character.name));

            if (!string.IsNullOrEmpty(voiceKey))
            {
                var phrases = plugin.Audio.GetVoicePhrases(voiceKey);
                if (phrases != null)
                {
                    var orderedTriggers = phrases.Values
                        .Where(p => p != null && !string.IsNullOrEmpty(p.trigger) &&
                                    p.files != null && p.files.Length > 0)
                        .OrderBy(p => ResolveTriggerMeta(p.trigger).Order)
                        .ThenBy(p => p.trigger, StringComparer.OrdinalIgnoreCase);

                    foreach (var ph in orderedTriggers)
                    {
                        var meta = ResolveTriggerMeta(ph.trigger);
                        if (!hostile && DollAffinityStore.IsPlayableDollId(voiceKey))
                        {
                            switch (ph.trigger)
                            {
                                case "OnEnemyShot": meta = new TriggerMeta(49, "combat", "冷枪预警", "遭到暗处射击"); break;
                                case "Down": meta = new TriggerMeta(20, "daily", "紧急避险", "提醒同伴趴下隐蔽"); break;
                                case "TeamKill": meta = new TriggerMeta(142, "injury", "同伴遇袭", "目击队友倒下"); break;
                                case "OnYourOwn": meta = new TriggerMeta(30, "daily", "独自行动", "落单时的自语"); break;
                            }
                        }
                        else if (hostile && ph.trigger == "Down")
                            meta = new TriggerMeta(49, "combat", "战术呼喊", "战斗中的紧急指令");
                        for (int i = 0; i < ph.files.Length; i++)
                        {
                            string wav = ph.files[i];
                            if (string.IsNullOrEmpty(wav)) continue;
                            bool ready = plugin.Audio.HasAudioFile(wav);
                            if (!ready) continue;
                            string sourceLine = VoiceSubtitleOverlay.LookupSubtitleLine(wav);
                            if (string.IsNullOrEmpty(sourceLine) && ph.trigger == "OnBreath") sourceLine = "（喘息）";
                            string sub = ExiliumLanguage.Subtitle(wav, ExiliumLanguage.Display(sourceLine));
                            string badge = AuditionLabel(meta.Badge);
                            if (ph.files.Length > 1) badge += " · " + (i + 1);
                            string title = ph.files.Length > 1 ? (meta.Title + "（变体 " + (i + 1) + "）") : meta.Title;
                            cachedAuditionItems.Add(new AuditionPlayItem
                            {
                                Id = "tac:" + voiceKey + ":" + ph.trigger + ":" + i,
                                Category = meta.BroadCat,
                                Badge = badge,
                                SourceTitle = title,
                                Title = ExiliumLanguage.Active
                                    ? AuditionLabel(meta.Title) + (ph.files.Length > 1 ? " (Variant " + (i + 1) + ")" : "")
                                    : title,
                                PreviewSubtitle = !string.IsNullOrEmpty(sub) ? sub : TacticalVoiceFallback(speakerName),
                                AudioReady = ready,
                                Turns = new[]
                                {
                                    new Gfl2InteractionEngine.AuditionTurnInfo
                                    {
                                        CharId = voiceKey,
                                        SpeakerName = speakerName,
                                        Wav = wav,
                                        AudioReady = ready,
                                        SubtitleOverride = sourceLine
                                    }
                                }
                            });
                        }
                    }
                }
            }

            if (v2 != null && v2.IsReady)
            {
                string queryCharId = hostile && !string.IsNullOrEmpty(voiceKey) ? voiceKey : choice.Character.id;
                var scenes = v2.CollectAuditionScenes(queryCharId, hostile ? choice : null);

                for (int i = 0; i < scenes.Count; i++)
                {
                    var sc = scenes[i];
                    if (sc?.Turns == null || sc.Turns.Length == 0) continue;
                    var previewParts = new List<string>(sc.Turns.Length);
                    bool anySubOrAudio = sc.AudioReady;
                    for (int t = 0; t < sc.Turns.Length; t++)
                    {
                        var tr = sc.Turns[t];
                        // In a multi-speaker scene rename just the selected unit, never the partner.
                        if (hostile && (tr.CharId == choice.Character.id ||
                            (!string.IsNullOrEmpty(voiceKey) && tr.CharId == voiceKey)))
                            tr.SpeakerName = speakerName;
                        string line = tr.SubtitleOverride ?? VoiceSubtitleOverlay.LookupSubtitleLine(tr.Wav);
                        if (!string.IsNullOrEmpty(line)) anySubOrAudio = true;
                        line = ExiliumLanguage.Subtitle(tr.Wav, line);
                        if (string.IsNullOrEmpty(line)) line = ExiliumLanguage.Display("（语音通讯）");
                        previewParts.Add(sc.Turns.Length == 1 ? line : ExiliumLanguage.Active
                            ? ExiliumLanguage.Display(tr.SpeakerName) + ": “" + line + "”"
                            : tr.SpeakerName + "：「" + line + "」");
                    }
                    if (!anySubOrAudio) continue;

                    cachedAuditionItems.Add(new AuditionPlayItem
                    {
                        Id = "v2:" + queryCharId + ":" + sc.Category + ":" + i,
                        Category = sc.Category,
                        Badge = AuditionLabel(sc.Badge) + (sc.Turns.Length > 1
                            ? " · " + sc.Turns.Length + ExiliumLanguage.Choice("句", " lines") : ""),
                        SourceTitle = sc.Title,
                        Title = AuditionLabel(sc.Title),
                        PreviewSubtitle = string.Join("  →  ", previewParts),
                        AudioReady = sc.AudioReady,
                        Turns = sc.Turns
                    });
                }
            }

            if (!hostile && tact != null && tact.HasDedicatedManifest)
            {
                var tactItems = tact.CollectAuditionItems(choice.Character.id, speakerName);
                for (int i = 0; i < tactItems.Count; i++)
                {
                    var sc = tactItems[i];
                    if (sc?.Turns == null || sc.Turns.Length == 0) continue;
                    var tr = sc.Turns[0];
                    string line = VoiceSubtitleOverlay.LookupSubtitleLine(tr.Wav);
                    if (string.IsNullOrEmpty(line) && !sc.AudioReady)
                        continue;
                    line = ExiliumLanguage.Subtitle(tr.Wav, line);

                    cachedAuditionItems.Add(new AuditionPlayItem
                    {
                        Id = "tact:" + choice.Character.id + ":" + sc.Category + ":" + i,
                        Category = sc.Category,
                        Badge = AuditionLabel(sc.Badge),
                        SourceTitle = sc.Title,
                        Title = AuditionLabel(sc.Title),
                        PreviewSubtitle = !string.IsNullOrEmpty(line) ? line : TacticalVoiceFallback(speakerName),
                        AudioReady = sc.AudioReady,
                        Turns = sc.Turns
                    });
                }
            }
            if (!hostile && !string.IsNullOrEmpty(voiceKey))
                AppendArchiveExtras(voiceKey, speakerName);
        }

        private void AppendArchiveExtras(string voiceKey, string speakerName)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in cachedAuditionItems)
                foreach (var turn in item.Turns)
                    seen.Add(turn.Wav);

            void Add(string wav, string category, string badge, string title, string caption, string speaker)
            {
                if (string.IsNullOrEmpty(wav) || !seen.Add(wav) || !plugin.Audio.HasAudioFile(wav)) return;
                var turn = new Gfl2InteractionEngine.AuditionTurnInfo
                {
                    CharId = speaker == "货车前辈" ? "truck_senpai" : voiceKey,
                    SpeakerName = speaker,
                    Wav = wav,
                    SubtitleOverride = caption,
                    AudioReady = true
                };
                cachedAuditionItems.Add(new AuditionPlayItem
                {
                    Id = "archive:" + wav, Category = category, Badge = AuditionLabel(badge),
                    SourceTitle = title, Title = AuditionLabel(title),
                    PreviewSubtitle = ExiliumLanguage.Subtitle(wav, caption ?? VoiceSubtitleOverlay.LookupSubtitleLine(wav)),
                    AudioReady = true, Turns = new[] { turn }
                });
            }

            if (VoiceArchiveSupplement.Arrival.TryGetValue(voiceKey, out var arrival))
                Add(arrival.File, "voice", "日语原声", arrival.Title, arrival.Caption, speakerName);
            if (VoiceArchiveSupplement.ByCharacter.TryGetValue(voiceKey, out var extra))
            {
                foreach (var take in extra)
                {
                    bool radio = take.RadioSpeaker != null;
                    Add(take.File, radio ? "radio" : "voice", take.RadioSpeaker ?? "日语原声",
                        take.Title, take.Caption, take.RadioSpeaker ?? speakerName);
                }
            }
            foreach (var phrase in plugin.Audio.GetChineseArchivePhrases(voiceKey))
            {
                var meta = ResolveTriggerMeta(phrase.trigger);
                int n = 0;
                foreach (var wav in phrase.files)
                    Add(wav, "cn", "中文", meta.Badge + (phrase.files.Length > 1 ? " " + (++n) : ""), null, speakerName);
            }
        }
        // ===================== VOICE APPRECIATION DECK (SHARED BY DOLL HUB ARCHIVE & ENEMY VOICE SCREEN) =====================
        internal void BuildVoiceAppreciationPanel(
            RectTransform area, float x, float y, float w, float h,
            IList<WardrobeChoice> boundPoolChoices, bool asEnemy, Action onReRender)
        {
            auditionNowTitleText = null;
            auditionNowSubText = null;
            auditionNowEdge = null;
            auditionLineScroll = null;

            var hostBox = Box(area, "LoungeVoiceColumn", x, y, w, h);

            if (boundPoolChoices == null || boundPoolChoices.Count == 0 || boundPoolChoices[0] == null)
            {
                var emptyPlate = TexturedPlate(hostBox, "EmptyVoiceDeck", 0, 0, w, 108f, "plate_dark", Panel, Border);
                Label(emptyPlate, "T", "该单位未配备独立语音档案", 16f, 16f, w - 32f, 24f, 15, Ink, TextAnchor.MiddleLeft, true);
                Label(emptyPlate, "S", "战局内将自动采用所属阵营原版战术电台语音。", 16f, 46f, w - 32f, 36f, 12, Muted, TextAnchor.MiddleLeft);
                return;
            }

            WardrobeChoice activeChoice = boundPoolChoices[0];
            if (!string.IsNullOrEmpty(auditionSelectedChoiceId))
            {
                var matched = boundPoolChoices.FirstOrDefault(c => c != null && c.Id == auditionSelectedChoiceId);
                if (matched != null) activeChoice = matched;
            }
            auditionSelectedChoiceId = activeChoice.Id;
            auditionShowEnemies = asEnemy || WardrobeCatalog.IsEnemyChoice(activeChoice);
            EnsureAuditionCatalogBuilt();
            SelectBestAvailableCategory();

            float cy = 0f;

            // Optional Squad/Pool Voice Switcher (for enemy groups with multiple distinct voice packs)
            if (boundPoolChoices.Count > 1)
            {
                var distinctByVoice = new List<WardrobeChoice>();
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < boundPoolChoices.Count; i++)
                {
                    var cand = boundPoolChoices[i];
                    if (cand == null) continue;
                    string vk = plugin.Audio != null ? plugin.Audio.ResolvePreviewVoiceKey(cand, auditionShowEnemies, out _) : cand.Character.id;
                    string dedup = !string.IsNullOrEmpty(vk) ? vk : cand.Character.id;
                    if (seenKeys.Add(dedup)) distinctByVoice.Add(cand);
                }

                if (distinctByVoice.Count > 1)
                {
                    var poolBar = TexturedPlate(hostBox, "VoicePoolStrip", 0, cy, w, 38f, "plate_dark", Panel, Border);
                    Label(poolBar, "PoolLbl", "声纹切换：", 10f, 0, 74f, 38f, 12, Muted, TextAnchor.MiddleLeft, true);
                    float px = 82f;
                    float chipW = Mathf.Min(144f, Mathf.Floor((w - px - 10f - (distinctByVoice.Count - 1) * 5f) / distinctByVoice.Count));
                    for (int i = 0; i < distinctByVoice.Count; i++)
                    {
                        var vc = distinctByVoice[i];
                        bool isCur = vc.Id == activeChoice.Id;
                        string spk = auditionShowEnemies
                            ? HostileDisplayName(vc, plugin.Assignments?.FindTarget(activeSlotKey))
                            : VoiceSubtitleOverlay.LookupSpeakerName(vc.Character.id, vc.Character.name);
                        ActionButton(poolBar, spk, px + i * (chipW + 5f), 5f, chipW, 28f, () =>
                        {
                            PlayEftSound(EUISoundType.ButtonClick);
                            auditionSelectedChoiceId = vc.Id;
                            loungeChoice = vc;
                            try { plugin.PreviewWardrobeChoice(vc.Id); } catch { }
                            onReRender?.Invoke();
                        }, isCur);
                    }
                    cy += 44f;
                }
            }

            // 1. Audio Monitor Banner
            const float bannerH = 68f;
            var banner = TexturedPlate(hostBox, "VoiceMonitorBanner", 0, cy, w, bannerH, "plate_dark", C(18, 22, 30), Border);
            auditionNowEdge = Image(banner, "LeftEdge", 0, 7f, 3.5f, bannerH - 14f, Accent);

            var audIco = ThemeTexture("icon_archive_audio") ?? ThemeTexture("icon_audio");
            float monitorX = 14f;
            if (audIco != null)
            {
                RawIcon(banner, "AudioIco", audIco, 12f, 19f, 30f, 30f, AccentBright);
                monitorX = 50f;
            }

            float ctrlW = 198f;
            auditionNowTitleText = Label(banner, "NowTitle", "", monitorX, 7f, w - monitorX - ctrlW - 12f, 22f, 13, AccentBright, TextAnchor.MiddleLeft, true);
            auditionNowSubText = Label(banner, "NowSub", "", monitorX, 30f, w - monitorX - ctrlW - 12f, 30f, 12, Ink, TextAnchor.MiddleLeft);
            RefreshAuditionBannerLabels();

            ActionButton(banner, "随机试听", w - ctrlW, 17f, 104f, 34f, () => PlayRandomFilteredAuditionItem(), false, LockerGlyph.Sound);
            ActionButton(banner, "停止", w - 88f, 17f, 78f, 34f, () =>
            {
                PlayEftSound(EUISoundType.ButtonClick);
                StopVoiceAudition();
                RebuildAuditionLineListOnly(keepScroll: true);
            }, false, LockerGlyph.Stop, dangerAccent: true);

            cy += bannerH + 6f;

            // 2. Broad Category Grid (only show "all" + categories that exist for this character, 4 per row!)
            var visibleCats = new List<(string Key, string Title, int Count)>(8);
            for (int i = 0; i < AuditionCategories.Length; i++)
            {
                string ck = AuditionCategories[i].Key;
                int cnt = ck == "all" ? cachedAuditionItems.Count : cachedAuditionItems.Count(it => it.Category == ck);
                if (ck == "all" || cnt > 0)
                    visibleCats.Add((ck, AuditionCategories[i].Title, cnt));
            }

            int cols = Mathf.Clamp(visibleCats.Count, 1, 4);
            const float tabGap = 5f;
            const float tabH = 31f;
            float tabW = Mathf.Floor((w - tabGap * (cols - 1)) / cols);
            int rows = Mathf.CeilToInt(visibleCats.Count / (float)cols);

            for (int idx = 0; idx < visibleCats.Count; idx++)
            {
                var cat = visibleCats[idx];
                int r = idx / cols;
                int c = idx % cols;
                bool active = auditionCategory == cat.Key;

                float tx = c * (tabW + tabGap);
                float ty = cy + r * (tabH + 4f);
                var tPlate = SculptedTabPlate(hostBox, "AudCat_" + cat.Key, tx, ty, tabW, tabH, active);
                var tbtn = Button(tPlate, Color.clear, active);

                Color txtCol = active ? C(20, 25, 34) : C(230, 235, 244);
                string catTitle = cat.Key == "refit" ? ExiliumLanguage.Choice(cat.Title, "Refit") : ExiliumLanguage.Display(cat.Title);
                var lbl = Label(tPlate, "Lbl", catTitle + " (" + cat.Count + ")", 6f, 0, tabW - 12f, tabH, 11,
                    txtCol, TextAnchor.MiddleCenter, true);
                if (!active)
                    AddCrispShadow(lbl, new Color(0f, 0f, 0f, 0.85f));

                string capturedCat = cat.Key;
                tbtn.onClick.AddListener(() =>
                {
                    if (auditionCategory == capturedCat) return;
                    PlayEftSound(EUISoundType.ButtonClick);
                    auditionCategory = capturedCat;
                    onReRender?.Invoke();
                });
            }
            cy += rows * (tabH + 4f) + 3f;

            // 3. Subtitle / Category Search Input
            var lineSearch = Input(hostBox, "搜索中文分类、台词字幕或互动同伴名…", 0, cy, w, 30f, auditionLineSearch, true, s =>
            {
                if (auditionLineSearch == s) return;
                auditionLineSearch = s;
                RebuildAuditionLineListOnly(keepScroll: false);
            });
            if (auditionLineSearch.Length > 0)
            {
                var clr = Box(lineSearch.transform, "ClrLine", w - 32f, 0, 30f, 30f);
                var cbtn = Button(clr, Deep);
                Icon(clr, LockerGlyph.Clear, 7f, 7f, 14f, Muted);
                cbtn.onClick.AddListener(() => { lineSearch.text = ""; });
            }
            cy += 36f;

            // 4. Scrollable Voice Line Cards
            float listH = Mathf.Max(80f, h - cy);
            auditionLineScroll = new LockerList(hostBox, "AuditionLineScroll", 0, cy, w, listH);
            RebuildAuditionLineListOnly(keepScroll: false);
        }

        private void BuildLoungeVoiceColumn(
            RectTransform area, float x, float y, float w, float h,
            IList<WardrobeChoice> boundPoolChoices, bool asEnemy)
        {
            BuildVoiceAppreciationPanel(area, x, y, w, h, boundPoolChoices, asEnemy, () => RenderCurrentScreen(keepScroll: false));
        }

        private List<AuditionPlayItem> GetFilteredAuditionItems()
        {
            string q = auditionLineSearch.Trim();
            IEnumerable<AuditionPlayItem> seq = auditionCategory == "all"
                ? cachedAuditionItems
                : cachedAuditionItems.Where(x => x.Category == auditionCategory);
            if (q.Length > 0)
            {
                seq = seq.Where(x =>
                    Contains(x.Badge, q) ||
                    Contains(x.Title, q) || (ExiliumLanguage.Active && Contains(x.SourceTitle, q)) ||
                    Contains(x.PreviewSubtitle, q) ||
                    (!x.AudioReady && Contains(ExiliumLanguage.Choice("待配音 文本预览", "Text only"), q)));
            }
            return seq.ToList();
        }

        private void PlayRandomFilteredAuditionItem()
        {
            var list = GetFilteredAuditionItems();
            if (list.Count == 0) list = cachedAuditionItems;
            var readyList = list.Where(x => x.AudioReady && (auditionCategory != "all" || !IsArchiveExtra(x))).ToList();
            var pool = readyList.Count > 0 ? readyList : list;
            if (pool.Count == 0)
            {
                Notify("当前角色暂无可鉴赏的语音条目");
                return;
            }
            var pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            PlayAuditionItem(pick);
            RebuildAuditionLineListOnly(keepScroll: true);
        }

        private void RebuildAuditionLineListOnly(bool keepScroll)
        {
            if (auditionLineScroll?.Content == null) return;
            float prevY = keepScroll ? auditionLineScroll.Content.anchoredPosition.y : 0f;
            Clear(auditionLineScroll.Content);

            float lw = auditionLineScroll.Content.rect.width > 20f ? auditionLineScroll.Content.rect.width - 6f : 500f;
            var items = GetFilteredAuditionItems();
            if (items.Count == 0)
            {
                string msg = !string.IsNullOrEmpty(cachedCatalogModeNote)
                    ? cachedCatalogModeNote
                    : "当前分类下暂无匹配的语音条目（可切换上方分类或清空搜索词）";
                var empty = TexturedPlate(auditionLineScroll.Content, "EmptyVoiceBox", 0, 4f, lw, 76f, "plate_dark", Panel, Border);
                Label(empty, "T", "暂无匹配语音条目", 14f, 10f, lw - 28f, 22f, 13, Ink, TextAnchor.MiddleLeft, true);
                Label(empty, "S", msg, 14f, 34f, lw - 28f, 32f, 11, Muted, TextAnchor.MiddleLeft);
                auditionLineScroll.SetHeight(90f);
                return;
            }

            float cy = 2f;
            const float gap = 5f;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                bool selected = !string.IsNullOrEmpty(auditionPlayingItemId) && auditionPlayingItemId == item.Id;
                bool multi = item.Turns != null && item.Turns.Length > 1;
                bool ready = item.AudioReady;
                float cardH = multi ? 68f : 58f;

                Color bgCol = selected ? (ready ? GreenBg : C(42, 34, 20)) : C(19, 23, 31, 245);
                Color bdCol = selected ? (ready ? Green : Gold) : (ready ? Border : C(96, 76, 42));
                var card = TexturedPlate(auditionLineScroll.Content, "VoiceRow_" + i, 0, cy, lw, cardH,
                    selected ? "plate_bronze" : "plate_dark", bgCol, bdCol, true);
                var btn = Button(card, bgCol, selected);

                Color leftCol = !ready ? C(168, 132, 68) : (selected ? Green : (multi ? Gold : Accent));
                Image(card, "LeftBar", 0, 6f, 3.5f, cardH - 12f, leftCol);

                float badgeW = Mathf.Clamp(16f + item.Badge.Length * 11.5f, 92f, 146f);
                Pill(card, item.Badge, 10f, 6f, badgeW, 19f,
                    selected ? C(16, 38, 32) : C(12, 15, 22),
                    !ready ? C(222, 184, 110) : (selected ? Green : (multi ? Gold : AccentBright)),
                    !ready ? C(120, 96, 52) : (selected ? Green : (multi ? Gold : Border)));

                float titleX = 16f + badgeW;
                Label(card, "Title", item.Title, titleX, 5f, lw - titleX - 92f, 20f, 11,
                    selected ? Ink : C(172, 180, 196), TextAnchor.MiddleLeft);

                if (ready)
                {
                    Icon(card, selected ? LockerGlyph.Sound : LockerGlyph.Play, lw - 76f, 7f, 14f, selected ? Green : AccentBright);
                    Label(card, "PlayTag", selected ? "播报中" : "试听", lw - 58f, 5f, 50f, 20f, 11,
                        selected ? Green : AccentBright, TextAnchor.MiddleLeft, true);
                }
                else
                {
                    Pill(card, "待配音", lw - 74f, 6f, 64f, 19f,
                        C(38, 30, 18), C(228, 186, 106), C(126, 96, 48));
                }

                var subLbl = Label(card, "Sub", item.PreviewSubtitle, 10f, 28f, lw - 20f, cardH - 32f, 12,
                    ready ? C(236, 240, 247) : C(214, 208, 194), TextAnchor.MiddleLeft);
                subLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                subLbl.verticalOverflow = VerticalWrapMode.Truncate;

                var captured = item;
                btn.onClick.AddListener(() =>
                {
                    PlayAuditionItem(captured);
                    RebuildAuditionLineListOnly(keepScroll: true);
                });

                cy += cardH + gap;
            }

            auditionLineScroll.SetHeight(cy + 8f);
            if (keepScroll)
                auditionLineScroll.Content.anchoredPosition = new Vector2(0, Mathf.Clamp(prevY, 0, Mathf.Max(0, cy + 8f - auditionLineScroll.Height)));
        }

        // ===================== SELECTIVE REFITTING ROOM EVENT VOICES (PRIORITY + ANTI-SPAM COOLDOWN GUARDED) =====================
        // Strictly scoped per user design:
        //   - NO voice on opening Refitting Room, entering Lounge, switching tabs, or clicking 3D preview/standees.
        //   - Priority 1: Slot Assignment (`入槽`) & Toggle Deploy ON (`协同出击`, NEVER on toggle OFF) -> 5.5s global / 14s per-doll CD.
        //   - Priority 2: Lounge Send Gift (`馈赠心意`) -> 8.5s global / 11s per-doll CD.
        //   - Priority 3: Affinity Level-Up (`契合晋升`) -> 4.5s global CD.
        //   - Priority 4: Squad Synergy Formation Banter (`凑齐队友且全员均已勾选协同出击`) -> 900s (15 min) per-combo CD + 120s global CD.
        //   - Priority 5: Lv.5 Eternal Covenant Vow (`缔结唯一铭契`) -> highest event priority.
        //   - Priority 99: Manual Voice Appreciation terminal clicks.
        private bool IsAnyRefitVoicePlaying()
        {
            if (pendingAuditionTurn != null || auditionQueue.Count > 0) return true;
            if (auditionSource != null && auditionSource.isPlaying) return true;
            return !string.IsNullOrEmpty(auditionPlayingItemId) && Time.unscaledTime < auditionNextTurnAt;
        }

        private bool CanRefitEventPreempt(int incomingPriority)
        {
            if (!IsAnyRefitVoicePlaying())
                return true;
            if (incomingPriority < auditionCurrentPriority)
                return false;
            if (incomingPriority == auditionCurrentPriority && (Time.unscaledTime - auditionStartedAt) < 2.4f)
                return false;
            return true;
        }

        private static bool CheckRefitCooldown(string key)
        {
            return !refitEventCooldowns.TryGetValue(key, out float allowAt) || Time.realtimeSinceStartup >= allowAt;
        }

        private static void StampRefitCooldown(string key, float cooldownSec)
        {
            refitEventCooldowns[key] = Time.realtimeSinceStartup + cooldownSec;
        }

        private bool PlayRefitEventTurns(string eventId, string eventTitle, int priority, Gfl2InteractionEngine.AuditionTurnInfo[] turns)
        {
            if (turns == null || turns.Length == 0 || plugin.Audio == null)
                return false;
            if (!CanRefitEventPreempt(priority))
                return false;

            for (int i = 0; i < turns.Length; i++)
            {
                if (turns[i] == null || string.IsNullOrEmpty(turns[i].Wav) || !plugin.Audio.HasAudioFile(turns[i].Wav))
                    return false;
            }

            StopVoiceAudition();
            auditionShowEnemies = false;
            auditionCurrentPriority = priority;
            auditionStartedAt = Time.unscaledTime;
            auditionPlayingItemId = eventId ?? "refit_event";
            auditionSourceTitle = eventTitle ?? "";
            auditionCurrentTitle = AuditionLabel(auditionSourceTitle);
            auditionTotalTurns = turns.Length;
            auditionPlayedTurns = 0;

            for (int i = 0; i < turns.Length; i++)
                auditionQueue.Enqueue(turns[i]);

            var first = auditionQueue.Dequeue();
            if (!PlaySingleTurnNow(first))
            {
                StopVoiceAudition();
                return false;
            }
            return true;
        }

        // Keep the state that actually launched this exchange. The manual audition queue
        // uses the same AudioSource but is not subject to sortie or party changes.
        private Gfl2InteractionEngine.AuditionTurnInfo[] activeRefitSynergy;

        private string RefitEscortId(int seat)
        {
            if (!EchelonSettings.Current.MasterEnabled || EchelonSettings.GetSlot(seat)?.DeployEnabled != true)
                return null;
            var pool = plugin.Assignments?.GetCustomPool("escort." + seat);
            if (pool == null || pool.Length != 1) return null; // no guessing for an unresolved random pool
            return plugin.Catalog?.FindNonSelfPlayable(pool[0])?.Character?.id;
        }

        private string RefitSelfId()
        {
            return plugin.AppearanceEnabled ? plugin.Catalog?.FindPlayable(plugin.ChoiceId)?.Character?.id : null;
        }

        private List<string> RefitSortieMembers()
        {
            var members = new List<string>(WardrobeAssignments.EscortSeats + 1);
            if (!EchelonSettings.Current.MasterEnabled) return members;
            string self = RefitSelfId();
            if (DollAffinityStore.IsPlayableDollId(self)) members.Add(self);
            for (int seat = 1; seat <= WardrobeAssignments.EscortSeats; seat++)
            {
                string id = RefitEscortId(seat);
                if (DollAffinityStore.IsPlayableDollId(id) && !members.Contains(id)) members.Add(id);
            }
            return members;
        }

        private bool RefitSynergyStillValid()
        {
            if (activeRefitSynergy == null) return true;
            var members = RefitSortieMembers();
            return activeRefitSynergy.All(t => members.Contains(t.CharId));
        }

        private void OnRefitStandby(WardrobeChoice choice)
        {
            var id = choice?.Character?.id;
            if (string.IsNullOrEmpty(id)) return;
            if (auditionPlayingItemId == "refit:deploy:" + id || !RefitSynergyStillValid())
                StopVoiceAudition();
        }

        internal void TriggerRefitSlotOrSortieVoice(string slotKey, WardrobeChoice choice)
        {
            string charId = choice?.Character?.id;
            var engine = Gfl2InteractionEngine.Instance;
            if (string.IsNullOrEmpty(charId) || plugin.Audio == null || engine == null) return;

            bool isSelf = string.IsNullOrEmpty(slotKey) || slotKey == SelfKey;
            string selfId = RefitSelfId();
            bool commanderMode = selfId == DollAffinityStore.CommanderCharId;
            bool deploying;
            if (isSelf)
            {
                if (selfId != charId) return;
                deploying = true;
            }
            else
            {
                if (!slotKey.StartsWith("escort.", StringComparison.Ordinal) ||
                    !int.TryParse(slotKey.Substring("escort.".Length), out int seat) ||
                    seat < 1 || seat > WardrobeAssignments.EscortSeats ||
                    !DollAffinityStore.IsPlayableDollId(charId)) return;
                deploying = RefitEscortId(seat) == charId;
            }

            // Only a member who just joined the active group can trigger an exchange.
            if (deploying && DollAffinityStore.IsPlayableDollId(charId) &&
                CanRefitEventPreempt(4) && CheckRefitCooldown("refit:synergy:global") &&
                engine.TryPickRefitSquadSynergy(RefitSortieMembers(), commanderMode, charId,
                    k => CheckRefitCooldown("refit:synergy:" + k), out string key, out string title, out var turns) &&
                PlayRefitEventTurns("refit:synergy:" + key, "编队出击共鸣 · " + title, 4, turns))
            {
                activeRefitSynergy = turns;
                StampRefitCooldown("refit:synergy:global", 120f);
                StampRefitCooldown("refit:synergy:" + key, 900f);
                StampRefitCooldown("refit:deploy:global", 6.5f);
                foreach (var participant in turns)
                    StampRefitCooldown("refit:deploy:" + participant.CharId, 14f);
                return;
            }

            if (!CanRefitEventPreempt(1) || !CheckRefitCooldown("refit:deploy:global") ||
                !CheckRefitCooldown("refit:deploy:" + charId)) return;

            bool high = commanderMode && plugin.Affinity != null && plugin.Affinity.IsHighAffinity(charId);
            string stage = deploying ? "deploy" : "standby";
            if (!engine.TryPickRefitDollWhisper(charId, stage, high, commanderMode, out string wav)) return;
            var singleTurn = new[]
            {
                new Gfl2InteractionEngine.AuditionTurnInfo
                {
                    CharId = charId,
                    SpeakerName = VoiceSubtitleOverlay.LookupSpeakerName(charId, choice.Character.name),
                    Wav = wav,
                    AudioReady = true
                }
            };
            if (PlayRefitEventTurns("refit:" + stage + ":" + charId, deploying ? "出击整备确认" : "入席确认", 1, singleTurn))
            {
                StampRefitCooldown("refit:deploy:global", 5.5f);
                StampRefitCooldown("refit:deploy:" + charId, 14f);
            }
        }

        internal void TriggerRefitCovenantOrGiftVoice(WardrobeChoice choice, bool isCovenantVow, bool leveledUp, int newLevel)
        {
            if (choice?.Character == null || plugin.Audio == null)
                return;
            string charId = choice.Character.id ?? "";
            if (!DollAffinityStore.IsPlayableDollId(charId))
                return;

            int priority = isCovenantVow ? 5 : (leveledUp ? 3 : 2);
            if (!CanRefitEventPreempt(priority))
                return;

            if (isCovenantVow)
            {
                if (!CheckRefitCooldown("refit:vow:" + charId))
                    return;
            }
            else if (leveledUp)
            {
                if (!CheckRefitCooldown("refit:lvup:global"))
                    return;
            }
            else
            {
                if (!CheckRefitCooldown("refit:gift:global") || !CheckRefitCooldown("refit:gift:" + charId))
                    return;
            }

            string stage = isCovenantVow ? "vow" : (leveledUp ? "levelup" : "gift");
            bool highAff = isCovenantVow || newLevel >= 4;
            var engine = Gfl2InteractionEngine.Instance;
            if (engine == null || !engine.TryPickRefitDollWhisper(charId, stage, highAff, true, out string wav))
                return;

            string spkName = VoiceSubtitleOverlay.LookupSpeakerName(charId, choice.Character.name);
            string title = isCovenantVow ? "缔结唯一铭契誓约" : (leveledUp ? "心智契合晋升" : "馈赠心意致谢");
            var turn = new[]
            {
                new Gfl2InteractionEngine.AuditionTurnInfo
                {
                    CharId = charId,
                    SpeakerName = spkName,
                    Wav = wav,
                    AudioReady = true
                }
            };
            if (PlayRefitEventTurns("refit:" + stage + ":" + charId, title, priority, turn))
            {
                if (isCovenantVow)
                {
                    StampRefitCooldown("refit:vow:" + charId, 8.0f);
                    StampRefitCooldown("refit:gift:global", 8.0f);
                }
                else if (leveledUp)
                {
                    StampRefitCooldown("refit:lvup:global", 4.5f);
                    StampRefitCooldown("refit:gift:global", 6.5f);
                }
                else
                {
                    StampRefitCooldown("refit:gift:global", 8.5f);
                    StampRefitCooldown("refit:gift:" + charId, 11.0f);
                }
            }
        }
    }
}
