using static Gfl2.Destroyer.LockerDraw;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Comfort.Common;
using EFT.UI;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed partial class WardrobePage : IDisposable
{
	private sealed class EscortBayV5Runtime
	{
		public int SeatIndex;

		public string SlotKey;

		public WardrobeChoice Choice;

		public bool IsAssigned;

		public bool Deployed;

		public float StandbyBlend;

		public float HoverBlend;

		public bool Hovered;

		public float SweepTimer = 99f;

		public float SweepDuration = 0.62f;

		public bool SweepUpward = true;

		public float EntranceDelay;

		public RectTransform BayRoot;

		public CanvasGroup BayEntranceGroup;

		public RawImage CrownActiveRaw;

		public RawImage CrownStandbyRaw;

		public Text CrownTitleText;

		public RectTransform PortraitZoomRoot;

		public RawImage PortraitRaw;

		public CanvasGroup UplightGroup;

		public CanvasGroup StandbyVeilGroup;

		public CanvasGroup AffinityGroup;

		public CanvasGroup LaunchStampGroup;

		public RawImage MfdActiveRaw;

		public RawImage MfdStandbyRaw;

		public Image CradleBottomLip;

		public Image MfdFlashOverlay;

		public Text MfdCaptionText;

		public Gfl2SweepBeamGraphic SweepBeam;

		public CanvasGroup SweepOverlayGroup;
	}

	private sealed class PickerSpineRowRuntime
	{
		public string SquadKey;

		public string SquadName;

		public string LogoKey;

		public Image CeramicPointerBg;

		public Image PersimmonBar;

		public RawImage EmblemRaw;

		public Text NameText;

		public Text EnText;

		public Text CountText;
	}

	private sealed class PickerCardV5Runtime
	{
		public WardrobeCharacter Character;

		public RectTransform Root;

		public RawImage IdleFrame;

		public RawImage SelectedFrame;

		public RawImage HudReticleOverlay;

		public Text NameText;

		public float TargetScale = 1f;
	}

	private sealed class HostileFactionBladeRuntime
	{
		public int CategoryIndex;

		public RectTransform Root;

		public RawImage IdleRaw;

		public RawImage ActiveRaw;

		public Image UnderGlow;

		public RawImage IconRaw;

		public Text NameText;

		public Text CountText;

		public Text SubActiveText;

		public float BaseStaggerY;

		public float CurX;

		public float CurY;

		public float TargetX;

		public float TargetY;

		public bool Hovered;
	}

	private sealed class HostileL1CardRuntime
	{
		public WardrobeTarget Target;

		public bool IsPrime;

		public RectTransform Root;

		public RawImage IdleBg;

		public RawImage LockedBg;

		public Image ExceptionFiberBar;

		public RawImage PortraitRaw;

		public Text GhostIndexText;

		public Text UnitNameText;

		public Text CodenameOrPoolText;

		public TextInspectCuePair CuePair;

		public Image ProtoBadgeBg;

		public Text ProtoBadgeText;
	}

	private sealed class TextInspectCuePair
	{
		public Text PoolMetaText;

		public Text InspectCueText;
	}

	private sealed class Hl2CassetteRuntime
	{
		public string ItemId;

		public Image ActiveWash;

		public Image LeftBar;

		public Text NumText;

		public Text BadgeText;

		public Text DescText;

		public Text CueText;
	}

	private sealed class LoungeNavTabRuntime
	{
		public int SlotIndex;

		public DollHubTab Tab;

		public RectTransform Root;

		public RawImage IdleRaw;

		public RawImage ActiveRaw;

		public Image BottomGlow;

		public Text NumText;

		public Text LabelText;

		public bool Hovered;
	}

	private sealed class OutfitDrawerRuntime
	{
		public int Index;

		public WardrobeSkin Skin;

		public RectTransform Root;

		public CanvasGroup Group;

		public Image BackFrame9s;

		public Image FrontBezel9s;

		public Image ClosedStile9s;

		public RectTransform StileBox;

		public Text StileCodeText;

		public Image RunnerPip;

		public RawImage CrestRaw;

		public RectTransform StandeeViewport;

		public Texture2D StandeeTex;

		public RawImage StandeeRaw;

		public StandeeAnchorSpec Anchor;

		public CanvasGroup CollapsedFootGroup;

		public RectTransform CollapsedFootBox;

		public Text CollapsedSavedDot;

		public Text CollapsedNameText;

		public RectTransform TailorPlaqueBox;

		public CanvasGroup TailorPlaqueGroup;

		public Image PlaqueStateBg;

		public Text PlaqueStateText;

		public Text PlaqueMetaText;

		public Image PlaqueGlintImg;

		public Image SoffitFlareImg;

		public Gfl2SweepBeamGraphic DressingCurtain;

		public RectTransform DressingCurtainBox;

		public float CurX;

		public float CurY;

		public float CurW;

		public float CurH;

		public float CurAlpha = 1f;

		public float ActiveBlend;

		public bool Hovered;

		public float HoverBlend;

		public float AwakeningTimer = 99f;
	}

	private sealed class DossierSlipRuntime
	{
		public AuditionPlayItem Item;

		public RectTransform Row;

		public string ItemId;

		public Image ActiveWash;

		public Image LeftBar;

		public Text NumText;

		public Text NameText;

		public Text CueText;
	}

	internal enum RefitScreen
	{
		L1_Friendly,
		L1_Hostile,
		L2_CharPicker,
		L2_DollHub,
		L2_EnemyVoice,
		L3_EnemyMimicry, L2_Signature
	}

	internal enum DollHubTab
	{
		Outfit = 1,
		Archive,
		Gift,
		Pack
	}

	private sealed class SystemToastItem
	{
		public RectTransform Root;

		public CanvasGroup Group;

		public RectTransform TimerFill;

		public float MaxTimerWidth;

		public float SpawnTime;

		public float Duration;

		public float CurrentY;

		public float TargetY;
	}

	internal struct StandeeAnchorSpec
	{
		public float FocalX;

		public float TcFracH;

		public float TcTopY;

		public static StandeeAnchorSpec Identity => new StandeeAnchorSpec
		{
			FocalX = 0.5f,
			TcFracH = 1f,
			TcTopY = 0f
		};
	}

	private sealed class AuditionPlayItem
	{
		public string Id;

		public string Category;

		public string Badge;

		public string Title;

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

	private static readonly Color ConsoleTeal = LockerDraw.C(125, 232, 217);

	private static readonly Color ConsolePale = LockerDraw.C(237, 238, 235);

	private static readonly Color ConsoleAmber = LockerDraw.C(byte.MaxValue, 173, 90);

	private static readonly Color ConsoleSoft = LockerDraw.C(171, 191, 200);

	private static readonly Color ConsoleBlack = LockerDraw.C(22, 30, 36);

	private RawImage realmPlate;

	private Text realmLocation;

	private Text realmFunction;

	private Text realmCaption;

	private bool? plateIsHostile;

	private Action frontAction;

	private string frontTitle;

	private string frontDetail;

	private string frontCommit;

	private readonly List<EscortBayV5Runtime> escortBaysV5 = new List<EscortBayV5Runtime>(4);

	private readonly List<PickerSpineRowRuntime> pickerSpineRows = new List<PickerSpineRowRuntime>(24);

	private readonly List<PickerCardV5Runtime> pickerCardsV5 = new List<PickerCardV5Runtime>(80);

	private RectTransform pmcHeroRoot;

	private RectTransform pmcHeroStandeeWrap;

	private RawImage pmcHeroStandeeRaw;

	private bool pmcHeroHovered;

	private float pmcHeroHoverBlend;

	private Text l1SortieCountLabel;

	private float l1StaggerElapsed = 99f;

	private RawImage pickerGiantCrestRaw;

	private Text pickerScopeValueLabel;

	private float pickerStaggerElapsed = 99f;

	private static readonly HashSet<string> HostilePrimeRoleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"role.assault", "role.assaultGroup", "role.marksman", "role.bossKnight", "role.followerBigPipe", "role.followerBirdEye", "role.blackdivboss", "role.bossuntarlead", "role.bossGluhar", "role.bossKolontay",
		"role.bossTagilla", "role.bossKilla", "role.bossKojaniy", "role.bossPartisan", "role.bossBully", "role.bossBoar", "role.sectantPriest", "role.bossZryachiy", "role.sectantPredvestnik", "role.sectantPrizrak",
		"role.sectantOni", "role.sectantPriestEvent", "role.bossSanitar", "role.infectedTagilla"
	};

	private static readonly (string Code, string PrimeHdr, string PrimeEn, string SubHdr, string SubEn)[] HostileSectorHeaders = new(string, string, string, string, string)[6]
	{
		("SEC-01", "Scav", "SCAV", "活动与中立单位", "EVENTS & NEUTRALS"),
		("SEC-02", "Boss 与指挥官", "BOSSES & OFFICERS", "常规作战单位", "UNITS"),
		("SEC-03", "Boss", "BOSSES", "作战单位与护卫", "UNITS & GUARDS"),
		("SEC-04", "Boss", "BOSSES", "活动与护卫", "EVENTS & GUARDS"),
		("SEC-05", "Boss", "BOSSES", "护卫与活动单位", "GUARDS & EVENTS"),
		("SEC-06", "Boss", "BOSSES", "护卫与感染者", "GUARDS & INFECTED")
	};

	private static readonly (string Key, string Name)[] Hl2VoiceCategories = new(string, string)[8]
	{
		("all", "全部"),
		("daily", "指令"),
		("combat", "接战"),
		("loot", "搜撤"),
		("injury", "受创"),
		("rescue", "互救"),
		("solo", "陪伴"),
		("squad", "交锋")
	};

	private readonly List<HostileFactionBladeRuntime> hostileBlades = new List<HostileFactionBladeRuntime>(6);

	private readonly List<HostileL1CardRuntime> hostileL1Cards = new List<HostileL1CardRuntime>(32);

	private readonly List<Hl2CassetteRuntime> hl2CassetteNodes = new List<Hl2CassetteRuntime>(120);

	private string hl2TargetKey = "";

	private int hl2SliceIdx;

	private int hl2SlicePageOffset;

	private string hl2VoiceCat = "all";

	private EnemyAssignmentMode hl2CommittedMode;

	private List<string> hl2CommittedPool = new List<string>(8);

	private EnemyAssignmentMode hl2DraftMode;

	private List<string> hl2DraftPool = new List<string>(8);

	private bool hl2JustSaved;

	private bool hl2MimicOverlayOpen;

	private bool hl2MimicMultiMode;

	private string hl2MimicFocusCharId = "";

	private RawImage hostileL1HoloCrest;

	private Text hostileL1WatermarkSecText;

	private RectTransform hl2SpecimenHost;

	private RectTransform hl2MainframeHost;

	private RectTransform hl2VoiceRailHost;

	private LockerList hl2CassetteScroll;

	private Text hl2OscTrackText;

	private Gfl2AnimatedEqGraphic hl2OscEq;

	private RectTransform hl2MimicOverlayRoot;

	private RectTransform hl2ActiveCartridgeRig;

	private Image hl2ActiveReaderFlash;

	private Color hl2ActiveReaderFlashColor;

	private float hl2CartInsertElapsed = 99f;

	private readonly List<LoungeNavTabRuntime> loungeNavTabs = new List<LoungeNavTabRuntime>(4);

	private readonly List<OutfitDrawerRuntime> outfitDrawers = new List<OutfitDrawerRuntime>(8);

	private readonly List<DossierSlipRuntime> dossierSlips = new List<DossierSlipRuntime>(180);

	private RectTransform loungeSubpageHost;

	private RectTransform activeLoungeSubpage;

	private RectTransform outgoingLoungeSubpage;

	private CanvasGroup activeLoungeGroup;

	private CanvasGroup outgoingLoungeGroup;

	private Text loungeCornicePlaqueText;

	private float loungeSubpageAnimElapsed = 99f;

	private float loungeSubpageDirX;

	private RectTransform outfitAccessoryDock;

	private CanvasGroup outfitAccessoryContentGroup;

	private float accTraySwapElapsed = 99f;

	private int lastCoverFlowActiveIdx = -999;

	private string dossierVoiceCategory = "all";

	private LockerList dossierSlipsScroll;

	private Text dossierNowTrackTitle;

	private Text dossierNowTrackLyric;

	private Gfl2AnimatedEqGraphic dossierNowEq;

	internal const float LogicW = 1208f;

	internal const float LogicH = 882f;

	internal const float GantryH = 82f;

	internal const float StageH = 800f;

	private readonly DestroyerAppearance plugin;

	private readonly RectTransform host;

	private readonly RectTransform page;

	private readonly Font font;

	private readonly bool ownsFont;

	private readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

	private readonly HashSet<string> pinnedThemeKeys = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);

	private readonly Dictionary<string, int> age = new Dictionary<string, int>(StringComparer.Ordinal);

	private RectTransform stage;

	private RectTransform bridgeHost;

	private RectTransform bodyHost;

	private RectTransform screenPaneHost;

	private RectTransform activeScreenPane;

	private RectTransform outgoingScreenPane;

	private RectTransform modalHost;

	private RectTransform toastHost;

	private CanvasGroup activePaneGroup;

	private CanvasGroup outgoingPaneGroup;

	private float paneAnimElapsed = 99f;

	private float paneIncomingDirX;

	private float paneIncomingDirY;

	private RawImage gantryFriendlyRaw;

	private RawImage gantryHostileRaw;

	private float gantryHostileAlpha;

	private Gfl2HexSwitchGraphic gantryHexGraphic;

	private bool gantryHexHovered;

	private RectTransform gantryTooltipBox;

	private CanvasGroup gantryTooltipGroup;

	private Image gantryTooltipAccent;

	private Text gantryTooltipLabel;

	private RectTransform gantrySock1Box;

	private RectTransform gantrySock2Box;

	private Image gantrySock1Highlight;

	private Image gantrySock2Highlight;

	private CanvasGroup gantrySock1ContentGroup;

	private CanvasGroup gantrySock2ContentGroup;

	private Image gantrySock1Dot;

	private Image gantrySock2Dot;

	private Text gantrySock1Text;

	private Text gantrySock2Text;

	private string lastSock1Signature = "";

	private string lastSock2Signature = "";

	private float sock1SwapTimer = 1f;

	private float sock2SwapTimer = 1f;

	private RawImage backdropElmoRaw;

	private RawImage backdropLoungeRaw;

	private RawImage backdropHostileRaw;

	private float backdropElmoAlpha = 0.44f;

	private float backdropLoungeAlpha;

	private float backdropHostileAlpha;

	private static readonly ConcurrentDictionary<string, byte[]> asyncPngBytes = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);

	private static readonly object asyncPngGate = new object();

	private static int asyncPngEpoch;

	private static readonly ConcurrentDictionary<string, byte> asyncPngInFlight = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

	private LockerList boardScroll;

	private LockerList pickerSquadScroll;

	private LockerList pickerGridScroll;

	private LockerList mimicryAvatarScroll;

	private float width = 1208f;

	private float height = 882f;

	private float uiScale = 1f;

	private Vector2 lastBounds;

	private int clock;

	private RefitScreen screenState;

	private RefitScreen hubReturnScreen;

	private DollHubTab hubTab = DollHubTab.Outfit;

	private int selectedEnemyCategory;

	private string activeSlotKey = "self";

	private WardrobeChoice loungeChoice;

	private WardrobeChoice committedHubChoice;

	private string selectedSquadFilter = "all";

	private Action pendingUnsavedDiscardAction;

	private CanvasGroup activeModalCanvasGroup;

	private RectTransform activeModalDialogRect;

	private float modalAnimElapsed = 99f;

	private readonly List<SystemToastItem> systemToasts = new List<SystemToastItem>(6);



	private readonly Dictionary<string, Sprite> slicedThemeSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

	private const string SelfKey = "self";

	private static readonly string[] EnemyCategoryIcons = new string[6] { "Img_CampLogo_Varjager", "Img_CampLogo_BRIEF", "Img_CampLogo_DEFY", "Img_CampLogo_POL03", "Img_CampLogo_Paradeus", "Img_CampLogo_ELID" };

	private static readonly string[] HostileSectorCodes = new string[6] { "CLOUD SECTOR 01 // SCAV & NEUTRAL", "CLOUD SECTOR 02 // WESTERN TASK FORCE", "CLOUD SECTOR 03 // BEAR & RUAF", "CLOUD SECTOR 04 // BOSSES & GUARDS", "CLOUD SECTOR 05 // CULTISTS & LIGHTHOUSE", "CLOUD SECTOR 06 // SANITAR & INFECTED" };

	private Font techFont;

	private bool ownsTechFont;

	private readonly Dictionary<string, Sprite> v5SlicedSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

	private float frameOpenElapsed;

	private float realmScanElapsed = 99f;

	private bool realmScanHostile;

	private RectTransform realmScanBeamRect;

	private Gfl2SweepBeamGraphic realmScanBeamGraphic;

	private CanvasGroup realmScanGroup;

	private RectTransform activeConduitPulseBead;

	private float activeConduitTrackHeight;

	private static Dictionary<string, StandeeAnchorSpec> standeeFocalAnchors;

	private static string standeeAnchorsRoot;

	private static readonly Dictionary<string, TriggerMeta> TriggerCatalog = new Dictionary<string, TriggerMeta>(StringComparer.OrdinalIgnoreCase)
	{
		["Greetings"] = new TriggerMeta(1, "daily", "问候致意", "战前问候与联络"),
		["OnGameStarted"] = new TriggerMeta(2, "daily", "开局部署", "投入战区部署"),
		["Ready"] = new TriggerMeta(3, "daily", "整装待命", "战术整备就绪"),
		["Roger"] = new TriggerMeta(4, "daily", "收到确认", "复诵确认指令"),
		["Negative"] = new TriggerMeta(5, "daily", "否定回绝", "无法执行或否决"),
		["DontKnow"] = new TriggerMeta(6, "daily", "情况不明", "回报态势未知"),
		["Repeat"] = new TriggerMeta(7, "daily", "请求复述", "请求重复指令"),
		["ThankYou"] = new TriggerMeta(8, "daily", "致谢同伴", "向指挥官或队友致谢"),
		["Cooperation"] = new TriggerMeta(9, "daily", "请求协同", "提议战术配合"),
		["FollowMe"] = new TriggerMeta(10, "daily", "指令·随行", "招呼小队跟随推进"),
		["Follower"] = new TriggerMeta(49, "combat", "发现亲卫", "发现首领的随从"),
		["HoldPosition"] = new TriggerMeta(12, "daily", "指令·驻守", "命令原地警戒驻守"),
		["Stop"] = new TriggerMeta(13, "daily", "指令·止步", "示意全员立即停步"),
		["Gogogo"] = new TriggerMeta(14, "daily", "指令·突击", "下令快速推进突击"),
		["GoForward"] = new TriggerMeta(15, "daily", "前出推进", "向正前方机动推进"),
		["Going"] = new TriggerMeta(16, "daily", "机动就位", "动身前往目标位置"),
		["OnPosition"] = new TriggerMeta(17, "daily", "到达战位", "抵达指定战术掩体"),
		["Regroup"] = new TriggerMeta(18, "daily", "指令·集结", "收拢小队重整队形"),
		["Spreadout"] = new TriggerMeta(19, "daily", "指令·散开", "拉开间距分散站位"),
		["GetBack"] = new TriggerMeta(20, "daily", "指令·后撤", "脱离接触向后撤退"),
		["GetInCover"] = new TriggerMeta(21, "daily", "寻找掩体", "提醒进入掩体规避"),
		["HoldFire"] = new TriggerMeta(22, "daily", "指令·停火", "示意隐蔽切勿开火"),
		["Silence"] = new TriggerMeta(23, "daily", "保持静默", "压低声响潜行警戒"),
		["Attention"] = new TriggerMeta(24, "daily", "提高警戒", "提醒周遭风吹草动"),
		["Look"] = new TriggerMeta(25, "daily", "观察指示", "指向目标方位观察"),
		["Warning"] = new TriggerMeta(26, "daily", "危险示警", "察觉异常发出警告"),
		["NoisePhrase"] = new TriggerMeta(27, "daily", "异响察觉", "捕捉到可疑声响"),
		["Clear"] = new TriggerMeta(28, "daily", "区域安全", "确认周边肃清无敌情"),
		["OnYourOwn"] = new TriggerMeta(29, "daily", "自由行动", "解除编组各自机动"),
		["Alone"] = new TriggerMeta(30, "daily", "孤身一人", "独自行动低语"),
		["OnMutter"] = new TriggerMeta(31, "daily", "巡逻低语", "日常巡逻轻声自语"),
		["MumblePhrase"] = new TriggerMeta(32, "daily", "战术自语", "待命与行军随口念白"),
		["OnEnemyConversation"] = new TriggerMeta(49, "combat", "敌方交谈", "听见敌人说话"),
		["LocateHostiles"] = new TriggerMeta(40, "combat", "索敌通报", "搜索并标定敌军方位"),
		["OnFirstContact"] = new TriggerMeta(41, "combat", "首次接敌", "遭遇敌军打响首轮交火"),
		["OnRepeatedContact"] = new TriggerMeta(42, "combat", "再次接敌", "与敌军再度正面交锋"),
		["InTheFront"] = new TriggerMeta(43, "combat", "正面敌情", "正前方发现敌对目标"),
		["LeftFlank"] = new TriggerMeta(44, "combat", "左翼敌情", "左侧翼出现包抄敌军"),
		["RightFlank"] = new TriggerMeta(45, "combat", "右翼敌情", "右侧翼出现包抄敌军"),
		["OnSix"] = new TriggerMeta(46, "combat", "后方遇袭", "六点钟方向敌情预警"),
		["Scav"] = new TriggerMeta(47, "combat", "发现散兵", "目击拾荒武装散兵"),
		["Boss"] = new TriggerMeta(48, "combat", "发现首领", "目击高威胁敌方首领"),
		["Cultist"] = new TriggerMeta(49, "combat", "夜行狂信", "遭遇潜行邪教武装"),
		["Zombie"] = new TriggerMeta(50, "combat", "感染目标", "遭遇坍塌感染体"),
		["Btr"] = new TriggerMeta(51, "combat", "装甲载具", "发现装甲战车逼近"),
		["SniperPhrase"] = new TriggerMeta(52, "combat", "狙击预警", "锁定高处敌方狙击手"),
		["Mine"] = new TriggerMeta(53, "combat", "地雷预警", "发现诡雷与爆炸物陷阱"),
		["Rat"] = new TriggerMeta(54, "combat", "伏兵预警", "识破暗处蹲守伏兵"),
		["OnFight"] = new TriggerMeta(55, "combat", "交火压制", "激烈枪战正面压制"),
		["Fire"] = new TriggerMeta(56, "combat", "开火射击", "下令集火射击目标"),
		["Suppress"] = new TriggerMeta(57, "combat", "火力倾泻", "持续压制敌方掩体"),
		["Covering"] = new TriggerMeta(58, "combat", "火力掩护", "为队友提供掩护射击"),
		["CoverMe"] = new TriggerMeta(59, "combat", "请求掩护", "呼叫队友提供火力支援"),
		["UnderFire"] = new TriggerMeta(60, "combat", "遭到压制", "承受猛烈火力压制"),
		["OnGrenade"] = new TriggerMeta(61, "combat", "投掷手雷", "投出破片或战术手雷"),
		["OnEnemyGrenade"] = new TriggerMeta(62, "combat", "敌雷预警", "敌方手雷落点紧急规避"),
		["OnWeaponReload"] = new TriggerMeta(63, "combat", "更换弹匣", "战术换弹请求掩护"),
		["OnOutOfAmmo"] = new TriggerMeta(64, "combat", "弹药告罄", "主武器弹药耗尽告警"),
		["OnWeaponJammed"] = new TriggerMeta(65, "combat", "枪械卡壳", "武器供弹卡壳排障"),
		["OnWeaponMisfired"] = new TriggerMeta(66, "combat", "底火哑火", "击发失败紧急处置"),
		["WeaponBroken"] = new TriggerMeta(67, "combat", "武器损毁", "枪械结构故障无法射击"),
		["OnSwitchToMeleeWeapon"] = new TriggerMeta(68, "combat", "切换近战", "拔出近战白刃迎敌"),
		["KnifesOnly"] = new TriggerMeta(69, "combat", "白刃格斗", "近身冷兵器肉搏"),
		["NeedAmmo"] = new TriggerMeta(70, "combat", "请求弹药", "呼叫补充弹匣弹药"),
		["NeedFrag"] = new TriggerMeta(71, "combat", "请求手雷", "呼叫支援投掷物"),
		["NeedWeapon"] = new TriggerMeta(72, "combat", "请求武器", "急需可用枪械支援"),
		["NeedArmor"] = new TriggerMeta(73, "combat", "请求护甲", "护甲损毁请求防护支援"),
		["NeedSniper"] = new TriggerMeta(74, "combat", "请求狙击", "呼叫远距精确火力"),
		["OnLostVisual"] = new TriggerMeta(75, "combat", "目标丢失", "敌军脱离视野范围"),
		["LostVisual"] = new TriggerMeta(76, "combat", "视线受阻", "烟雾掩体阻断目视"),
		["HandsUp"] = new TriggerMeta(77, "combat", "逼降喝令", "喝令目标放下武器"),
		["DontShoot"] = new TriggerMeta(78, "combat", "停火识别", "表明友军身份制止误击"),
		["FriendlyFire"] = new TriggerMeta(79, "combat", "误伤警告", "遭到友军火力擦伤警告"),
		["LowKarmaAttack"] = new TriggerMeta(80, "combat", "背叛反击", "痛斥违约袭击并反击"),
		["TeamKill"] = new TriggerMeta(81, "combat", "友军误击", "谴责误击同阵营人员"),
		["Provocation"] = new TriggerMeta(82, "combat", "战地挑衅", "向敌方阵地喊话挑衅"),
		["Toxic"] = new TriggerMeta(83, "combat", "强硬威慑", "高压威慑敌方心理"),
		["Mooing"] = new TriggerMeta(84, "combat", "嘲讽激将", "嘲弄引诱敌军露头"),
		["OpenDoor"] = new TriggerMeta(85, "combat", "破门突入", "开启房门突入清剿"),
		["EnemyHit"] = new TriggerMeta(90, "loot", "命中目标", "确认弹着有效命中敌军"),
		["OnEnemyShot"] = new TriggerMeta(91, "loot", "重创目标", "精准射击重创敌方单位"),
		["OnEnemyDown"] = new TriggerMeta(92, "loot", "击毙目标", "确认击倒敌方战斗人员"),
		["EnemyDown"] = new TriggerMeta(93, "loot", "确认歼灭", "肃清目标通报战果"),
		["ScavDown"] = new TriggerMeta(94, "loot", "肃清散兵", "击毙敌对拾荒武装"),
		["Down"] = new TriggerMeta(143, "injury", "倒地求援", "自己倒地后求助"),
		["CheckHim"] = new TriggerMeta(96, "loot", "补枪验尸", "上前确认敌军生死状态"),
		["KnifeKill"] = new TriggerMeta(97, "loot", "近战处决", "白刃一击终结敌军"),
		["Killederdeaf"] = new TriggerMeta(98, "loot", "震慑歼敌", "震撼弹掩护下歼灭目标"),
		["GoodWork"] = new TriggerMeta(99, "loot", "战果称赞", "嘉奖队友出色战果"),
		["OnGoodWork"] = new TriggerMeta(100, "loot", "默契喝彩", "庆祝协同作战胜利"),
		["BadWork"] = new TriggerMeta(101, "loot", "失误叹息", "对作战失误表示惋惜"),
		["GoLoot"] = new TriggerMeta(102, "loot", "指令·搜刮", "示意队友打扫战场物资"),
		["OnLoot"] = new TriggerMeta(103, "loot", "物资搜刮", "搜索战术物资箱包"),
		["LootGeneric"] = new TriggerMeta(104, "loot", "取得物资", "收入常规战利品"),
		["LootWeapon"] = new TriggerMeta(105, "loot", "缴获武器", "缴获精良枪械装备"),
		["LootMoney"] = new TriggerMeta(106, "loot", "取得资金", "搜获现金与交易货币"),
		["LootKey"] = new TriggerMeta(107, "loot", "取得钥匙", "发现关键房门钥匙卡"),
		["LootContainer"] = new TriggerMeta(108, "loot", "开启容器", "打开储物箱检视战利品"),
		["LootBody"] = new TriggerMeta(109, "loot", "搜检遗物", "搜索倒地目标随身装备"),
		["LootNothing"] = new TriggerMeta(110, "loot", "空手而归", "容器搜空一无所获"),
		["LockedDoor"] = new TriggerMeta(111, "loot", "门锁封闭", "房门上锁需要钥匙开启"),
		["ExitLocated"] = new TriggerMeta(112, "loot", "撤离确认", "抵达撤离点准备归航"),
		["Hit"] = new TriggerMeta(120, "injury", "受击反应", "护甲或躯体承受冲击"),
		["OnBeingHurt"] = new TriggerMeta(121, "injury", "中弹受击", "交火中弹受创闷哼"),
		["OnBeingHurtDissapoinment"] = new TriggerMeta(122, "injury", "受创不甘", "负伤受挫咬牙坚持"),
		["HurtLight"] = new TriggerMeta(123, "injury", "受创·轻伤", "轻微擦伤不影响作战"),
		["HurtMedium"] = new TriggerMeta(124, "injury", "受创·中伤", "中度负伤请求留意掩护"),
		["HurtHeavy"] = new TriggerMeta(125, "injury", "受创·重伤", "严重受创机能受损"),
		["HurtNearDeath"] = new TriggerMeta(126, "injury", "受创·濒危", "生命体征濒临极限"),
		["OnAgony"] = new TriggerMeta(127, "injury", "重创痛楚", "剧烈创伤痛苦喘息"),
		["LightBleeding"] = new TriggerMeta(128, "injury", "轻微失血", "伤口渗血需要止血带"),
		["Bleeding"] = new TriggerMeta(129, "injury", "失血告警", "持续流血请求止血处理"),
		["HeavyBleeding"] = new TriggerMeta(130, "injury", "动脉大出血", "严重失血急需紧急止血"),
		["LegBroken"] = new TriggerMeta(131, "injury", "下肢骨折", "腿部受损机动能力受限"),
		["HandBroken"] = new TriggerMeta(132, "injury", "上肢受损", "手臂负伤影响持枪稳定"),
		["Dehydrated"] = new TriggerMeta(133, "injury", "严重脱水", "水分耗尽急需饮水补给"),
		["Exhausted"] = new TriggerMeta(134, "injury", "体力透支", "能量枯竭急需口粮补给"),
		["Frozen"] = new TriggerMeta(135, "injury", "低温失温", "严寒环境机体失温告警"),
		["OnBreath"] = new TriggerMeta(136, "injury", "急促喘息", "高负荷冲刺或负伤呼吸"),
		["StartHeal"] = new TriggerMeta(137, "injury", "战地自救", "使用医疗包处理创口"),
		["NeedMedkit"] = new TriggerMeta(138, "injury", "请求医疗", "呼叫医疗兵或急救物资"),
		["Help"] = new TriggerMeta(139, "injury", "紧急呼救", "陷入险境呼叫同伴救援"),
		["NeedHelp"] = new TriggerMeta(140, "injury", "请求支援", "战况吃紧请求队友驰援"),
		["Sos"] = new TriggerMeta(141, "injury", "濒危求救", "绝境发出最高优先求救"),
		["OnFriendlyDown"] = new TriggerMeta(142, "injury", "友军倒地", "目击同伴重伤倒地告警"),
		["Mandown"] = new TriggerMeta(143, "injury", "痛失同伴", "确认友军战损倒下"),
		["OnDeath"] = new TriggerMeta(144, "injury", "战损退场", "力战倒下退出战斗")
	};

	private static readonly (string Key, string Title)[] AuditionCategories = new(string, string)[]
	{
		("all", "全部"),
		("daily", "日常与指令"),
		("combat", "接敌与交战"),
		("loot", "战果与搜撤"),
		("injury", "受创与状态"),
		("rescue", "战地互救"),
		("solo", "随行与陪伴"),
		("squad", "小队与协同"),
		("refit", "整备室"),
		("voice", "补充原声"),
		("radio", "车载广播")
	};

	private GameObject auditionAudioGo;

	private AudioSource auditionSource;

	private readonly Queue<Gfl2InteractionEngine.AuditionTurnInfo> auditionQueue = new Queue<Gfl2InteractionEngine.AuditionTurnInfo>(6);

	private float auditionNextTurnAt;

	private int auditionTotalTurns;

	private int auditionPlayedTurns;

	private int auditionCurrentPriority;

	private float auditionStartedAt = -999f;

	private static readonly Dictionary<string, float> refitEventCooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

	private string auditionPlayingItemId = "";

	private string auditionCurrentTitle = "";

	private string auditionCurrentSpeaker = "";

	private string auditionCurrentSubtitle = "";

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

	private string cachedCatalogChoiceId;

	private bool cachedCatalogHostileMode;

	private string cachedCatalogModeNote = "";

	private readonly List<AuditionPlayItem> cachedAuditionItems = new List<AuditionPlayItem>(384);

	private Action onAuditionPlaybackStateChanged;

	private Gfl2InteractionEngine.AuditionTurnInfo[] activeRefitSynergy;

	internal bool IsCommanderPreview
	{
		get
		{
			if (activeSlotKey == "self")
			{
				return !IsHostileScreen(screenState);
			}
			return false;
		}
	}

	internal bool IsEscortPreview
	{
		get
		{
			switch (activeSlotKey)
			{
			case "escort.1":
			case "escort.2":
			case "escort.3":
			case "escort.4":
				return true;
			default:
				return false;
			}
		}
	}

	internal bool HasUnsavedHubOutfit
	{
		get
		{
			if (screenState == RefitScreen.L2_DollHub && loungeChoice != null)
			{
				if (activeSlotKey == WardrobeAssignments.RemotePlayer)
					return !string.Equals(loungeChoice.Id, plugin.Assignments.GetRawRule(activeSlotKey), StringComparison.Ordinal);
				return committedHubChoice != null && !string.Equals(loungeChoice.Id, committedHubChoice.Id, StringComparison.Ordinal);
			}
			return false;
		}
	}

	private Texture2D PanelArt(string key)
	{
		return EmbeddedArt("RefitRoomR1." + key + ".png", finish: false);
	}

	private Texture2D EmbeddedArt(string id, bool finish)
	{
		if (images.TryGetValue(id, out var value) && (bool)value)
		{
			if (finish)
			{
				age[id] = ++clock;
			}
			return value;
		}
		if (missing.Contains(id))
		{
			return null;
		}
		Texture2D texture2D = null;
		try
		{
			using (Stream stream = typeof(WardrobePage).Assembly.GetManifestResourceStream(id))
			{
				if (stream == null)
				{
					throw new FileNotFoundException(id);
				}
				byte[] array = new byte[checked((int)stream.Length)];
				int num;
				for (int i = 0; i < array.Length; i += num)
				{
					num = stream.Read(array, i, array.Length - i);
					if (num <= 0)
					{
						throw new EndOfStreamException();
					}
				}
				texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, finish);
				if (!texture2D.LoadImage(array, markNonReadable: true))
				{
					throw new InvalidDataException(id);
				}
			}
			texture2D.name = id;
			texture2D.filterMode = ((!finish) ? FilterMode.Bilinear : FilterMode.Trilinear);
			texture2D.wrapMode = TextureWrapMode.Clamp;
			images[id] = texture2D;
			if (finish)
			{
				residentFinishes.Add(id);
				age[id] = ++clock;
			}
			else
			{
				pinnedThemeKeys.Add(id);
			}
			return texture2D;
		}
		catch (Exception ex)
		{
			if ((bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
			missing.Add(id);
			Plugin.Log?.LogWarning("Refit art " + id + ": " + ex.Message);
			return null;
		}
	}

	private RawImage Surface(Transform root, string key, float x, float y, float w, float h, float opacity = 1f)
	{
		return RawIcon(root, key, PanelArt(key), x, y, w, h, new Color(1f, 1f, 1f, opacity), preserveAspect: false);
	}

	private RawImage Mark(Transform root, string key, float x, float y, float size, Color color)
	{
		return RawIcon(root, "Glyph_" + key, PanelArt("i_" + key), x, y, size, size, color);
	}

	private Text ConsoleText(Transform root, string name, string value, float x, float y, float w, float h, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft, bool bold = true, int floor = 11)
	{
		Text text = V5Label(root, name, value ?? "", x, y, w, h, size, color, align, bold, tech: false, 0);
		FitLine(text, w, size, floor);
		return text;
	}

	private static void FitLine(Text l, float w, int size, int floor)
	{
		if (!l || w <= 0f || string.IsNullOrEmpty(l.text))
		{
			return;
		}
		l.resizeTextForBestFit = false;
		l.horizontalOverflow = HorizontalWrapMode.Overflow;
		float preferredWidth = l.preferredWidth;
		if (preferredWidth <= w - 2f)
		{
			return;
		}
		l.fontSize = Mathf.Clamp(Mathf.FloorToInt((float)size * (w - 2f) / preferredWidth), Math.Min(size, floor), size);
		if (l.preferredWidth <= w - 1f)
		{
			return;
		}
		string text = l.text;
		int num = 0;
		int num2 = text.Length;
		while (num < num2)
		{
			int num3 = (num + num2 + 1) / 2;
			l.text = text.Substring(0, num3) + "…";
			if (l.preferredWidth <= w - 1f)
			{
				num = num3;
			}
			else
			{
				num2 = num3 - 1;
			}
		}
		l.text = text.Substring(0, num) + "…";
	}

	private Button ConsoleTap(RectTransform rect, Action action, bool enabled = true)
	{
		Button button = HitButton(rect);
		button.interactable = enabled && action != null;
		if (!button.interactable)
		{
			rect.gameObject.AddComponent<CanvasGroup>().alpha = 0.74f;
			return button;
		}
		Image highlight = LockerDraw.Image(rect, "HoverTint", 3f, 3f, Mathf.Max(1f, rect.rect.width - 6f), Mathf.Max(1f, rect.rect.height - 6f), Color.clear);
		Image underline = LockerDraw.Image(rect, "Contact", 6f, rect.rect.height - 3f, Mathf.Max(1f, rect.rect.width - 12f), 1.5f, Color.clear);
		Gfl2HoverCallbacks gfl2HoverCallbacks = rect.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			if ((bool)highlight)
			{
				highlight.color = LockerDraw.C(byte.MaxValue, 235, 184, 28);
			}
			if ((bool)underline)
			{
				underline.color = ConsoleAmber;
			}
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			if ((bool)highlight)
			{
				highlight.color = Color.clear;
			}
			if ((bool)underline)
			{
				underline.color = Color.clear;
			}
		};
		button.onClick.AddListener(delegate
		{
			if ((bool)button && button.isActiveAndEnabled && button.interactable)
			{
				action();
			}
		});
		return button;
	}

	private RectTransform ConsoleButton(Transform host, string id, string skin, float x, float y, float w, float h, string glyph, string label, Action action, int fontSize = 14, bool enabled = true, Color? tint = null)
	{
		RectTransform rectTransform = LockerDraw.Box(host, id, x, y, w, h);
		Surface(rectTransform, skin, 0f, 0f, w, h);
		int num;
		switch (skin)
		{
		default:
			num = ((skin == "recharge") ? 1 : 0);
			break;
		case "hero_lounge":
		case "bay_lounge":
		case "bay_pick":
		case "class_on":
		case "grow_on":
		case "sub_active":
		case "dispatch":
			num = 1;
			break;
		}
		bool flag = (byte)num != 0;
		Color? color = tint;
		Color color2;
		if (!color.HasValue)
		{
			if (!flag)
			{
				switch (skin)
				{
				default:
					color2 = ConsolePale;
					break;
				case "hero_bag":
				case "bay_pack":
					color2 = LockerDraw.C(208, 249, 249);
					break;
				case "bay_train":
					color2 = LockerDraw.C(byte.MaxValue, 227, 177);
					break;
				}
			}
			else
			{
				color2 = ConsoleBlack;
			}
		}
		else
		{
			color2 = color.GetValueOrDefault();
		}
		Color color3 = color2;
		float num2 = (string.IsNullOrEmpty(glyph) ? 0f : Mathf.Min(fontSize + 6, h - 12f));
		float num3 = ((num2 > 0f) ? ((w < 100f) ? 3 : 7) : 0);
		float num4 = w - (float)((w < 105f) ? 12 : 20) - num2 - num3;
		Text text = ConsoleText(rectTransform, "Caption", label, 0f, 0f, num4, h, fontSize, color3, TextAnchor.MiddleCenter, bold: true, (w < 100f) ? 10 : 11);
		float num5 = Mathf.Min(num4, Mathf.Ceil(text.preferredWidth) + 3f);
		float num6 = (w - num5 - num2 - num3) * 0.5f;
		if (num2 > 0f)
		{
			Mark(rectTransform, glyph, num6, (h - num2) * 0.5f, num2, color3);
		}
		text.rectTransform.anchoredPosition = new Vector2(num6 + num2 + num3, 0f);
		text.rectTransform.sizeDelta = new Vector2(num5, h);
		ConsoleTap(rectTransform, action, enabled);
		return rectTransform;
	}

	private void BuildRoomIdentification()
	{
		RectTransform rectTransform = LockerDraw.Box(bridgeHost, "RoomIdentification", 32f, 17f, 368f, 42f);
		realmPlate = Surface(rectTransform, "plate_friend", 0f, 0f, 368f, 42f);
		realmLocation = ConsoleText(rectTransform, "Location", "", 49f, 3f, 118f, 24f, 18, Color.white);
		realmFunction = ConsoleText(rectTransform, "Destination", "", 187f, 3f, 115f, 24f, 18, Color.white);
		realmCaption = V5Label(rectTransform, "Legend", "", 50f, 25f, 145f, 12f, 8, ConsoleAmber, TextAnchor.MiddleLeft, bold: false, tech: true, 0);
		realmCaption.fontSize = 16;
		realmCaption.rectTransform.sizeDelta = new Vector2(290f, 32f);
		realmCaption.rectTransform.localScale = Vector3.one * 0.5f;
		plateIsHostile = null;
		SetRoomIdentification();
	}

	private void SetRoomIdentification()
	{
		if ((bool)realmPlate && (bool)realmLocation)
		{
			bool flag = IsHostileScreen(screenState);
			if (plateIsHostile != flag)
			{
				plateIsHostile = flag;
				realmPlate.texture = PanelArt(flag ? "plate_cloud" : "plate_friend");
				realmLocation.text = (flag ? ExiliumLanguage.Choice("艾莫号云机房","Server Room") : ExiliumLanguage.Choice("艾莫号整备室","Refit Room"));
				realmFunction.text = (flag ? ExiliumLanguage.Choice("敌人档案","Enemy Files") : ExiliumLanguage.Choice("外勤小队","Field Squad"));
				realmCaption.text = (flag ? "ELMO CLOUD  /  HOSTILE ARCHIVE" : "ELMO MBV  /  SQUAD & DOLL HUB");
				if (ExiliumLanguage.Active)
                {
                    realmLocation.fontSize = realmFunction.fontSize = 18;
                    FitLine(realmLocation, 118f, 18, 12);
                    FitLine(realmFunction, 115f, 18, 12);
                }
                realmCaption.color = (flag ? LockerDraw.C(250, 120, 128) : ConsoleAmber);
			}
		}
	}

	private void BuildCommanderDeck(RectTransform hero, WardrobeChoice choice, float w, float y)
	{
		RectTransform rectTransform = LockerDraw.Box(hero, "HeroConsole", 0f, y, w, 206f);
		Surface(rectTransform, "hero_base", 0f, 0f, w, 206f);
		bool flag = plugin.AppearanceEnabled && choice?.Character != null && !choice.Character.selfOnly;
		string value = ((!plugin.AppearanceEnabled) ? "塔科夫原版" : (choice?.Character?.name ?? "指挥官"));
		string value2 = ((!plugin.AppearanceEnabled) ? "原生 PMC 装备" : (choice?.Skin?.name ?? "标准作战素体"));
		ConsoleText(rectTransform, "HeroName", value, 10f, 5f, 235f, 29f, 23, Color.white);
		ConsoleText(rectTransform, "HeroSkin", value2, 11f, 31f, 151f, 19f, 12, ConsoleSoft, TextAnchor.MiddleLeft, bold: false);
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "RulesLink", 166f, 28f, 88f, 24f);
		Mark(rectTransform2, "info", 0f, 5f, 14f, ConsoleSoft);
		ConsoleText(rectTransform2, "Title", "铭契规则", 18f, 0f, 62f, 24f, 11, ConsoleSoft);
		ConsoleTap(rectTransform2, DemoUnavailable);
		ConsoleButton(rectTransform, "SwapDollBtn", "switch", 265f, 13f, 92f, 31f, "swap", "更换人形", delegate
		{
			OpenCharacterPicker("self");
		}, 12);
		RectTransform rectTransform3 = LockerDraw.Box(rectTransform, "ScavOledBar", 0f, 54f, 364f, 42f);
		Surface(rectTransform3, "scav", 0f, 0f, 364f, 42f);
		OwnScavMode ownScavMode = plugin.Assignments.GetOwnScavMode();
		string[] customPool = plugin.Assignments.GetCustomPool("self.scav");
		WardrobeChoice own = ((customPool.Length != 0) ? plugin.Catalog.FindPlayable(customPool[0]) : null);
		bool flag2 = ownScavMode == OwnScavMode.Custom;
		Color color = (flag2 ? ConsoleAmber : ((ownScavMode == OwnScavMode.SyncWithPmc) ? ConsoleTeal : ConsoleSoft));
		string value3 = ((!flag2) ? ((ownScavMode == OwnScavMode.SyncWithPmc) ? "与 PMC 同步" : "塔科夫原版") : (own?.Character?.name ?? "独立选择"));
		ConsoleText(rectTransform3, "Lbl", "Scav 伪装策略", 23f, 0f, 121f, 41f, 13, LockerDraw.C(215, 222, 225));
		LockerDraw.Image(rectTransform3, "Indicator", 164f, 18f, 5f, 5f, color);
		ConsoleText(rectTransform3, "Val", value3, 177f, 0f, flag2 ? 87 : 138, 41f, 13, color, TextAnchor.MiddleLeft, bold: true, 10);
		RectTransform rect = LockerDraw.Box(rectTransform3, "CycleMode", 0f, 0f, flag2 ? 265 : 364, 42f);
		ConsoleTap(rect, delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick);
			CycleOwnScavModeV5(choice, own);
		});
		if (flag2)
		{
			RectTransform rect2 = LockerDraw.Box(rectTransform3, "CycleArrow", 327f, 0f, 37f, 42f);
			ConsoleTap(rect2, delegate
			{
				CycleOwnScavModeV5(choice, own);
			});
			RectTransform rectTransform4 = LockerDraw.Box(rectTransform3, "ScavPickBtn", 266f, 6f, 57f, 29f);
			LockerDraw.Image(rectTransform4, "Divider", 0f, 4f, 1f, 21f, LockerDraw.BorderBright);
			ConsoleText(rectTransform4, "Choose", "换人", 3f, 0f, 51f, 29f, 12, ConsoleAmber, TextAnchor.MiddleCenter);
			ConsoleTap(rectTransform4, delegate
			{
				OpenCharacterPicker("self.scav");
			});
		}
		Surface(rectTransform, "hero_finish", 0f, 103f, 364f, 42f);
        ConsoleText(rectTransform, "NativeWeapon", ExiliumLanguage.Choice("武器外观 · 使用实际装备","Weapon appearance · Equipped gear"), 8f, 103f, 348f, 42f, 14, ConsoleSoft, TextAnchor.MiddleCenter);
        if (flag)
        {
            ConsoleButton(rectTransform, "HeroLoungeHatch", "hero_lounge", 0f, 152f, 215f, 54f, "hanger", "进入休息室", delegate
			{
				OpenDollHub("self", choice, DollHubTab.Outfit, RefitScreen.L1_Friendly);
			}, 17);
			ConsoleButton(rectTransform, "HeroPackHatch", "hero_bag", 221f, 152f, 143f, 54f, "pack", "携行包", delegate
			{
				OpenDollHub("self", choice, DollHubTab.Pack, RefitScreen.L1_Friendly);
			}, 16);
			return;
		}
		RectTransform rectTransform5 = LockerDraw.Box(rectTransform, "HeroLoungeHatch", 0f, 152f, w, 54f);
		V5Sliced(rectTransform5, "HatchPlate", 0f, 0f, w, 54f, "cnc_lounge_swipe_hatch", new Vector4(56f, 48f, 168f, 48f), Color.white, raycast: true, 280f);
		Mark(rectTransform5, "hanger", 22f, 14f, 26f, ConsoleBlack);
		ConsoleText(rectTransform5, "Title", "进入休息室", 58f, 0f, 132f, 54f, 17, ConsoleBlack);
		WardrobeChoice wardrobeChoice = choice;
		ConsoleText(rectTransform5, "Sub", (wardrobeChoice != null && wardrobeChoice.Character?.selfOnly == true) ? "衣装   /   档案" : "衣装   /   档案   /   赠礼", 176f, 0f, 116f, 54f, 12, LockerDraw.C(82, 72, 60), TextAnchor.MiddleRight);
		ConsoleTap(rectTransform5, delegate
		{
			if (choice != null)
			{
				OpenDollHub("self", choice, DollHubTab.Outfit, RefitScreen.L1_Friendly);
			}
		}, choice != null);
	}

        private void BuildAppearanceShelf(RectTransform deck,WardrobeChoice choice,string slot)
        {
            var book=plugin.Signatures;
            var doll=book?.Find(choice.Character.id);
            var applied=doll==null ? null : book.Skin(book.Read(doll).skin);
            var inset=Box(deck,"SignatureAppearance",5,78,168,53);
            Surface(inset,"bay_finish",0,0,168,53);
            // Reflect only the saved appearance, never the transient preview.
            if(DrawFinishArt(inset,"CurrentFinish",applied,4,4,51,40))
            {
                var grade=applied.rank==5 ? C(255,193,89) : applied.rank==4 ? C(198,164,249) : C(117,219,228);
                Image(inset,"Grade",3,47,42,2,grade);
            }
            else Mark(inset,"weapon",13,10,35,ConsoleBlack);
            Mark(inset,"finish",145,6,18,ConsoleTeal);
            ConsoleText(inset,"Action",ExiliumLanguage.Choice("专武幻化","Skins"),68,4,72,23,14,Color.white,TextAnchor.MiddleLeft);
            ConsoleText(inset,"FinishName",applied==null?"查看外观":CommanderTitle(applied),63,26,88,21,12,C(175,205,209),TextAnchor.MiddleLeft,false,10);
            var button=HitButton(inset);
            var light=Image(inset,"Hover",54,50,110,1.6f,Color.clear);
            var hover=inset.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hover.OnEnter=()=>{ if(light)light.color=ConsoleTeal; };
            hover.OnExit=()=>{ if(light)light.color=Color.clear; };
            button.onClick.AddListener(()=>OpenSignature(slot,choice));
        }

	private void BuildEscortDeck(RectTransform cradle, EscortBayV5Runtime rt, float bayW, float cradleH)
	{
		WardrobeChoice choice = rt.Choice;
		string slot = rt.SlotKey;
		RectTransform rectTransform = LockerDraw.Box(cradle, "BayFootDock", 0f, cradleH - 180f, bayW, 180f);
		Surface(rectTransform, "bay_base", 0f, 0f, bayW, 180f);
		AddCrispShadow(ConsoleText(rectTransform, "DollName", (!rt.IsAssigned) ? "未派遣" : (choice?.Character?.name ?? "人形"), 6f, 0f, bayW - 12f, 30f, 17, Color.white, TextAnchor.MiddleCenter), Color.black);
		if (!rt.IsAssigned || choice?.Character == null)
		{
			ConsoleText(rectTransform, "Hint", "选择人形后整备", 6f, 64f, bayW - 12f, 28f, 14, ConsoleSoft, TextAnchor.MiddleCenter);
			ConsoleButton(rectTransform, "ChooseDoll", "bay_pick", 7f, 102f, 164f, 44f, "plus", "选择人形", delegate
			{
				OpenCharacterPicker(slot);
			}, 15);
			return;
		}
		ConsoleButton(rectTransform, "LoungeEntry", "bay_lounge", 7f, 39f, 80f, 35f, "hanger", ExiliumLanguage.Choice("休息室","Dorm"), delegate
		{
			OpenDollHub(slot, choice, DollHubTab.Outfit, RefitScreen.L1_Friendly);
		}, 13);
		ConsoleButton(rectTransform, "PackEntry", "bay_pack", 91f, 39f, 80f, 35f, "pack", "携行包", delegate
		{
			OpenDollHub(slot, choice, DollHubTab.Pack, RefitScreen.L1_Friendly);
		}, 13);
		BuildAppearanceShelf(rectTransform, choice, slot);
		ConsoleButton(rectTransform, "GrowthEntry", "bay_train", 7f, 136f, 164f, 39f, "grow", "人形养成", DemoUnavailable, 16);
	}

	private void AskOnDesk(string title, string body, string apply, Action confirm)
	{
		if (frontAction == null && confirm != null)
		{
			frontTitle = title;
			frontDetail = body;
			frontCommit = apply;
			frontAction = confirm;
			RenderActiveModals();
		}
	}

	private void CancelFrontPopup()
	{
		if (frontAction != null)
		{
			frontAction = null;
			RenderActiveModals();
		}
	}

	private void BuildFrontPopup()
	{
		RectTransform rectTransform = LockerDraw.Box(modalHost, "DeskScrim", 0f, 0f, 1208f, 882f);
		LockerDraw.Image(rectTransform, "Dusk", 0f, 0f, 1208f, 882f, LockerDraw.C(3, 8, 15, 197));
		HitButton(rectTransform).onClick.AddListener(CancelFrontPopup);
		RectTransform rectTransform2 = LockerDraw.Box(modalHost, "DeskPrompt", 317f, 293f, 574f, 296f);
		rectTransform2.pivot = Vector2.one * 0.5f;
		rectTransform2.anchoredPosition = new Vector2(604f, -441f);
		activeModalDialogRect = rectTransform2;
		Surface(rectTransform2, "modal", 0f, 0f, 574f, 296f);
		LockerDraw.Image(rectTransform2, "Shield", 2f, 2f, 570f, 292f, Color.clear, raycast: true);
		Mark(rectTransform2, "info", 28f, 27f, 27f, ConsoleAmber);
		ConsoleText(rectTransform2, "Title", frontTitle, 67f, 22f, 474f, 38f, 21, ConsolePale);
		LockerDraw.Image(rectTransform2, "Divide", 32f, 74f, 510f, 1f, LockerDraw.BorderBright);
		V5Paragraph(rectTransform2, "Detail", frontDetail, 34f, 93f, 502f, 115f, 16, ConsolePale, 1.13f);
		ConsoleButton(rectTransform2, "Cancel", "secondary", 188f, 225f, 148f, 40f, null, "取消", CancelFrontPopup, 15);
		ConsoleButton(rectTransform2, "Confirm", "recharge", 350f, 221f, 188f, 48f, "check", frontCommit, delegate
		{
			Action action = frontAction;
			CancelFrontPopup();
			action?.Invoke();
		}, 16);
	}

	private void RenderActiveModals()
	{
		if (!(modalHost == null))
		{
			LockerDraw.Clear(modalHost);
			activeModalCanvasGroup = null;
			activeModalDialogRect = null;
			if (frontAction != null)
			{
				modalHost.gameObject.SetActive(value: true);
				activeModalCanvasGroup = modalHost.GetComponent<CanvasGroup>() ?? modalHost.gameObject.AddComponent<CanvasGroup>();
				activeModalCanvasGroup.alpha = 0f;
				modalAnimElapsed = 0f;
				BuildFrontPopup();
			}
			else if (pendingUnsavedDiscardAction != null)
			{
				modalHost.gameObject.SetActive(value: true);
				activeModalCanvasGroup = modalHost.GetComponent<CanvasGroup>() ?? modalHost.gameObject.AddComponent<CanvasGroup>();
				activeModalCanvasGroup.alpha = 0f;
				modalAnimElapsed = 0f;
				RenderUnsavedDraftModal();
			}
			else
			{
				modalHost.gameObject.SetActive(value: false);
			}
		}
	}

        private void RenderUnsavedDraftModal()
        {
            bool hostile = IsHostileScreen(screenState);
            var scrim = Box(modalHost, "UnsavedScrim", 0, 0, width, height);
            var scrimBtn = Button(scrim, new Color(0.02f, 0.03f, 0.05f, 0.80f), false);
            scrimBtn.onClick.AddListener(() =>
            {
                pendingUnsavedDiscardAction = null;
                RenderActiveModals();
            });

            const float mw = 456f;
            const float mh = 160f;
            float mx = Mathf.Floor((width - mw) * 0.5f);
            float my = Mathf.Floor((height - mh) * 0.5f);

            Color accent = hostile ? Red : Accent;
            var dialog = Chamfer(modalHost, "UnsavedDraftDialog", mx, my, mw, mh,
                hostile ? C(34, 16, 22) : C(31, 36, 48),
                hostile ? C(16, 9, 13) : C(18, 22, 30),
                accent, 11f, 7f, 1.5f, accent, true).rectTransform;
            activeModalDialogRect = dialog;

            var bangTile = Chamfer(dialog, "BangTile", 18f, 18f, 34f, 34f,
                hostile ? C(220, 38, 56) : C(236, 234, 228),
                hostile ? C(168, 24, 38) : C(214, 210, 200),
                accent, 5f, 4f, 1f).rectTransform;
            Label(bangTile, "Bang", "!", 0, 0, 34f, 34f, 18, hostile ? Ink : C(24, 26, 34), TextAnchor.MiddleCenter, true);

            string hdrText = hostile ? "云机房覆写协议尚未归档，是否确认离开？" : "衣装配件修改尚未保存，是否确认离开？";
            if (SignatureDirty) hdrText = "当前为试用外观，是否应用？";
            string subInfo = hostile
                ? (ExiliumLanguage.Choice("当前编组：","Unit: ") + ExiliumLanguage.Display(DescribeSlotDisplayName(activeSlotKey)))
                : (loungeChoice != null ? (ExiliumLanguage.Display(loungeChoice.Character.name) + " · " + ExiliumLanguage.Display(loungeChoice.Skin.name)) : "");
            if (SignatureDirty) subInfo = IsCommanderSignature ? CommanderChanges() :
                ExiliumLanguage.Display(signatureDoll.name) + " · " + (ExiliumLanguage.Active ? CommanderTitle(plugin.Signatures.Skin(signatureLook.skin)) : plugin.Signatures.Skin(signatureLook.skin).name);
            Label(dialog, "Hdr", hdrText, 62f, 16f, mw - 80f, 22f, 14, Ink, TextAnchor.MiddleLeft, true);
            Label(dialog, "Sub", subInfo, 62f, 38f, mw - 80f, 18f, 12, Muted, TextAnchor.MiddleLeft);

            Image(dialog, "Divider", 18f, 66f, mw - 36f, 1f, C(255, 255, 255, 28));

            float by = mh - 48f;
            ActionButton(dialog, "继续调整", mw - 324f, by, 92f, 32f, () =>
            {
                PlayEftSound(EUISoundType.ButtonClick);
                pendingUnsavedDiscardAction = null;
                RenderActiveModals();
            }, false);

            ActionButton(dialog, "舍弃修改", mw - 224f, by, 92f, 32f, () =>
            {
                PlayEftSound(EUISoundType.MenuEscape);
                var cont = pendingUnsavedDiscardAction;
                pendingUnsavedDiscardAction = null;
                if (hostile)
                {
                    RevertHostileL2Draft();
                }
                else if (SignatureDirty)
                {
                    plugin.PreviewSignature(null, null);
                }
                else if (committedHubChoice != null)
                {
                    loungeChoice = committedHubChoice;
                    try { plugin.PreviewWardrobeChoice(committedHubChoice.Id); } catch { }
                }
                cont?.Invoke();
            }, false, null, true);

            string saveCaption = hostile ? "覆写并离开" : SignatureDirty ? "应用并继续" : "保存并离开";
            var saveBtn = Chamfer(dialog, "SaveAndLeaveBtn", mw - 124f, by, 106f, 32f,
                hostile ? C(220, 38, 56) : AccentBright,
                hostile ? C(180, 28, 44) : Accent,
                hostile ? RedInk : C(255, 200, 150), 6f, 4f, 1.2f, null, true).rectTransform;
            var sBtn = Button(saveBtn, hostile ? Red : Accent, true);
            var sLbl = Label(saveBtn, "Txt", saveCaption, 4f, 0, 98f, 32f, 12, Ink, TextAnchor.MiddleCenter, true);
            AddCrispShadow(sLbl, Color.black);
            sBtn.onClick.AddListener(() =>
            {
                var cont = pendingUnsavedDiscardAction;
                pendingUnsavedDiscardAction = null;
                if (hostile)
                    CommitHostileL2Draft(silentToast: false);
                else if (SignatureDirty)
                {
                    if (!SaveSignature()) { RenderActiveModals(); return; }
                }
                else
                    CommitCurrentHubOutfit(silentReturn: true);
                cont?.Invoke();
            });
        }

	private void ResetFriendlyL1CachedRefs()
	{
		escortBaysV5.Clear();
		pickerSpineRows.Clear();
		pickerCardsV5.Clear();
		pmcHeroRoot = null;
		pmcHeroStandeeWrap = null;
		pmcHeroStandeeRaw = null;
		pmcHeroHovered = false;
		l1SortieCountLabel = null;
		pickerGiantCrestRaw = null;
		pickerScopeValueLabel = null;
	}

	private void BuildFriendlyL1Screen(RectTransform area, float topOffset)
	{
		escortBaysV5.Clear();
		l1StaggerElapsed = 0f;
		float num = 20f + topOffset;
		float num2 = 800f - num - 22f;
		BuildPmcHeroPlatformV5(area, 30f, num, 364f, num2);
		LockerDraw.Box(LockerDraw.Box(area, "HangarCorridor", 394f, num + 36f, 34f, num2 - 44f), "LaserRule", 16.5f, 0f, 1f, num2 - 44f).gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(Color.clear, new Color(0.66f, 0.72f, 0.82f, 0.16f), Color.clear, 0.5f);
		float x = 428f;
		float y = num + 16f;
		float num3 = num2 - 16f;
		RectTransform parent = LockerDraw.Box(area, "EscortGantryZone", x, y, 748f, num3);
		RectTransform parent2 = LockerDraw.Box(parent, "GantryHeader", 0f, 0f, 748f, 26f);
		V5Label(parent2, "H2", "外勤随行整备工位", 2f, 0f, 144f, 24f, 15, LockerDraw.C(222, 230, 244), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent2, "SubEn", "ESCORT BAYS // 01-04", 150f, 2f, 162f, 22f, 10, LockerDraw.C(112, 126, 148), TextAnchor.MiddleLeft, bold: true, tech: true);
		BuildDemoTierSelector(parent2);
		RectTransform parent3 = LockerDraw.Box(parent2, "SortieStatus", 552f, 1f, 194f, 24f);
		LockerDraw.Image(parent3, "Pip", 26f, 8.5f, 6f, 6f, LockerDraw.Green);
		l1SortieCountLabel = V5Label(parent3, "CntLbl", "", 38f, 0f, 154f, 24f, 12, LockerDraw.C(214, 226, 240), TextAnchor.MiddleRight, bold: true);
		RefreshL1SortieCounterLabel();
		float num4 = 56f;
		float bayH = num3 - num4;
		for (int i = 1; i <= 4; i++)
		{
			float x2 = (float)(i - 1) * 190f;
			BuildSingleEscortBayV5(parent, i, x2, num4, 178f, bayH);
		}
		RawImage rawImage = V5Raw(parent, "OverheadGantryRail", -7f, 28f, 762f, 36f, "cnc_gantry_rail", Color.white);
		if (rawImage != null)
		{
			rawImage.rectTransform.SetAsLastSibling();
		}
	}

	private void RefreshL1SortieCounterLabel()
	{
		if (!(l1SortieCountLabel == null))
		{
			int num = CountDeployedEscorts();
			l1SortieCountLabel.text = ExiliumLanguage.Choice("已锁定 ","Ready: ") + num + ExiliumLanguage.Choice(" / 4 协同出击"," / 4");
		}
	}

	private void BuildPmcHeroPlatformV5(RectTransform parent, float x, float y, float w, float h)
	{
		RectTransform rectTransform = (pmcHeroRoot = LockerDraw.Box(parent, "PmcHeroPlatform", x, y, w, h));
		WardrobeChoice wardrobeChoice = (plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null) ?? plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
		if (wardrobeChoice != null)
		{
			plugin.Catalog.Prefetch(wardrobeChoice.Id);
			if (wardrobeChoice.Character?.skins != null)
			{
				for (int i = 0; i < wardrobeChoice.Character.skins.Length; i++)
				{
					PrefetchPortraitBytesAsync(Path.Combine("FullStandees", wardrobeChoice.Character.id + "." + wardrobeChoice.Character.skins[i].id));
				}
			}
		}
		RefitV3SquadSpec refitV3SquadSpec = ((wardrobeChoice?.Character != null) ? RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, wardrobeChoice.Character.id) : new RefitV3SquadSpec
		{
			name = "艾莫号·指挥部",
			shortName = "艾莫号",
			logo = "Img_CampLogo_ElmoG"
		});
		float num = 18f;
		float num2 = Mathf.Max(280f, h - num - 206f);
		float num3 = w + 16f;
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "HeroStandeeStage", -8f, num, num3, num2);
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		Button button = HitButton(rectTransform2);
		float num4 = 84f;
		float num5 = Mathf.Max(140f, num2 - num4 - 22f);
		LockerDraw.Image(rectTransform2, "CalRailL", 8f, num4, 1f, num5, new Color(0.74f, 0.8f, 0.88f, 0.16f));
		LockerDraw.Image(rectTransform2, "CalRailLT", 8f, num4, 14f, 1f, new Color(0.94f, 0.43f, 0.12f, 0.42f));
		LockerDraw.Image(rectTransform2, "CalRailLB", 8f, num4 + num5, 14f, 1f, new Color(0.74f, 0.8f, 0.88f, 0.16f));
		LockerDraw.Image(rectTransform2, "CalRailR", num3 - 9f, num4, 1f, num5, new Color(0.74f, 0.8f, 0.88f, 0.16f));
		LockerDraw.Image(rectTransform2, "CalRailRT", num3 - 22f, num4, 14f, 1f, new Color(0.74f, 0.8f, 0.88f, 0.16f));
		LockerDraw.Image(rectTransform2, "CalRailRB", num3 - 22f, num4 + num5, 14f, 1f, new Color(0.74f, 0.8f, 0.88f, 0.16f));
		string[] array = new string[4] { "180", "160", "140", "120" };
		for (int j = 0; j < array.Length; j++)
		{
			float num6 = num4 + 44f + (float)j * 52f;
			if (num6 > num2 - 54f)
			{
				break;
			}
			V5Label(rectTransform2, "TickLbl_" + j, array[j], 14f, num6, 28f, 14f, 9, new Color(0.66f, 0.72f, 0.8f, 0.34f), TextAnchor.MiddleLeft, bold: false, tech: true, 0);
		}
		Texture2D texture2D = ThemeTexture(refitV3SquadSpec.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
		if (texture2D != null)
		{
			ContainRaw(rectTransform2, "HeroCampWatermark", texture2D, num3 - 170f, 34f, 158f, 158f, new Color(1f, 1f, 1f, 0.08f));
		}
		if (wardrobeChoice != null)
		{
			float num7 = num2 - 22f;
			RectTransform rectTransform3 = LockerDraw.Box(rectTransform2, "HeroStandeeWrap", 0f, 0f, num3, num7);
			rectTransform3.pivot = new Vector2(0.5f, 0.5f);
			rectTransform3.anchoredPosition = new Vector2(num3 * 0.5f, (0f - num7) * 0.5f);
			rectTransform3.gameObject.AddComponent<RectMask2D>();
			pmcHeroStandeeWrap = rectTransform3;
			pmcHeroStandeeRaw = UniformStandeeRaw(rectTransform3, "HeroStandee", wardrobeChoice, num3, num7, plugin.AppearanceEnabled ? Color.white : new Color(0.48f, 0.52f, 0.58f, 0.8f), 566f, 10f);
			LockerDraw.Box(rectTransform3, "PlinthSeamFade", 0f, num7 - 68f, num3, 68f).gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(Color.clear, new Color(0.035f, 0.048f, 0.072f, 0.56f), new Color(0.032f, 0.044f, 0.066f, 0.96f), 0.45f);
		}
		V5Raw(rectTransform2, "TurntablePlinth", (num3 - 376f) * 0.5f, num2 - 76f, 376f, 82f, "cnc_turntable_plinth", new Color(1f, 1f, 1f, 0.96f));
		Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform2.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			pmcHeroHovered = true;
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			pmcHeroHovered = false;
		};
		button.onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick);
			OpenCharacterPicker("self");
		});
		RectTransform parent2 = LockerDraw.Box(rectTransform, "HeroTopClamp", 0f, 0f, w, 40f);
		RectTransform rectTransform4 = LockerDraw.Box(parent2, "PmcCrown", 0f, 0f, 244f, 40f);
		V4Raw(rectTransform4, "CrownImg", 0f, 0f, 244f, 40f, "crown_pmc", Color.white, raycast: true);
		string value = ((!plugin.AppearanceEnabled) ? "本人 · 原版外观" : "本人 · 主战席");
		AddCrispShadow(V5Label(rectTransform4, "CrownLbl", value, 86f, 0f, 148f, 38f, 13, LockerDraw.C(25, 29, 38), TextAnchor.MiddleCenter, bold: true), new Color(1f, 1f, 1f, 0.55f), 0f, -0.8f);
		Button button2 = HitButton(rectTransform4);
		WardrobeChoice capChoice = wardrobeChoice;
		button2.onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick, 0.68f);
			activeSlotKey = "self";
			if (!plugin.AppearanceEnabled)
			{
				try
				{
					plugin.PreviewWardrobeChoice("$original");
				}
				catch
				{
				}
				EnqueueSystemToast("3D 视窗", "本人 · 塔科夫原版外观", "左侧角色建模已同步切换", "muted");
			}
			else if (capChoice != null)
			{
				try
				{
					plugin.PreviewWardrobeChoice(capChoice.Id);
				}
				catch
				{
				}
				EnqueueSystemToast("3D 视窗", ExiliumLanguage.Display(capChoice.Character.name) + " · " + ExiliumLanguage.Display(capChoice.Skin.name), "左侧角色建模预览已同步切换");
			}
		});
		V5Label(parent2, "BayZero", "BAY-00 // LEAD", w - 122f, 0f, 120f, 40f, 10, new Color(0.69f, 0.75f, 0.83f, 0.48f), TextAnchor.MiddleRight, bold: true, tech: true, 0);
		BuildCommanderDeck(rectTransform, capChoice, w, h - 206f);
	}

	private void CycleOwnScavModeV5(WardrobeChoice pmcChoice, WardrobeChoice customScavChoice)
	{
		switch (plugin.Assignments.GetOwnScavMode())
		{
		case OwnScavMode.SyncWithPmc:
		{
			WardrobeChoice wardrobeChoice = customScavChoice ?? (from c in plugin.Catalog.PlayableCharacters
				where c != null && !c.selfOnly
				select FirstVariantChoice(c, c.skins[0])).FirstOrDefault() ?? pmcChoice;
			if (wardrobeChoice != null)
			{
				plugin.Assignments.Assign("self.scav", wardrobeChoice.Id);
			}
			EnqueueSystemToast("潜伏策略", "Scav 已设为：独立指定人形", "可点右侧【换人】单独指定潜伏人形");
			break;
		}
		case OwnScavMode.Custom:
			plugin.Assignments.Assign("self.scav", "$original");
			EnqueueSystemToast("潜伏策略", "Scav 已设为：塔科夫原版外观", "", "muted");
			break;
		default:
			plugin.Assignments.Assign("self.scav", "$sync_pmc");
			EnqueueSystemToast("潜伏策略", "Scav 已设为：与 PMC 同步", "", "ok");
			break;
		}
		RenderCurrentScreen(keepScroll: true, animatePane: false);
	}

	private void BuildSingleEscortBayV5(RectTransform parent, int seatIdx, float x, float y, float bayW, float bayH)
	{
		string slotKey = "escort." + seatIdx;
		bool isAssigned;
		WardrobeChoice wardrobeChoice = ResolveEscortSeatDisplayChoice(seatIdx, out isAssigned);
		EchelonSlotConfig slot = EchelonSettings.GetSlot(seatIdx);
		bool flag = isAssigned && slot.DeployEnabled && EchelonSettings.Current.MasterEnabled;
		RefitV3SquadSpec refitV3SquadSpec = ((wardrobeChoice?.Character != null) ? RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, wardrobeChoice.Character.id) : new RefitV3SquadSpec
		{
			name = "艾莫号",
			shortName = "艾莫号",
			logo = "Img_CampLogo_ElmoG"
		});
		RectTransform rectTransform = LockerDraw.Box(parent, "EscortBay_0" + seatIdx, x, y, bayW, bayH);
		CanvasGroup bayEntranceGroup = rectTransform.gameObject.AddComponent<CanvasGroup>();
		EscortBayV5Runtime rt = new EscortBayV5Runtime
		{
			SeatIndex = seatIdx,
			SlotKey = slotKey,
			Choice = wardrobeChoice,
			IsAssigned = isAssigned,
			Deployed = flag,
			StandbyBlend = (flag ? 0f : 1f),
			EntranceDelay = (float)(seatIdx - 1) * 0.045f,
			BayRoot = rectTransform,
			BayEntranceGroup = bayEntranceGroup
		};
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "AnodizedCrown", 0f, 0f, bayW, 34f);
		rt.CrownActiveRaw = V5Raw(rectTransform2, "CrownAct", 0f, 0f, bayW, 34f, "crown_0" + seatIdx + "_anodized_active", Color.white, raycast: true);
		rt.CrownStandbyRaw = V5Raw(rectTransform2, "CrownStb", 0f, 0f, bayW, 34f, "crown_0" + seatIdx + "_anodized_standby", Color.clear);
		Button button = HitButton(rectTransform2);
		string value = ((!isAssigned) ? "空缺待命" : (refitV3SquadSpec.shortName ?? refitV3SquadSpec.name));
		rt.CrownTitleText = V5Label(rectTransform2, "SqLbl", value, 48f, 1f, bayW - 54f, 32f, 11, LockerDraw.C(226, 234, 246), TextAnchor.MiddleCenter, bold: true);
		AddCrispShadow(rt.CrownTitleText, Color.black);
		WardrobeChoice capChoice = wardrobeChoice;
		button.onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick, 0.68f);
			if (capChoice != null)
			{
				activeSlotKey = slotKey;
				try
				{
					plugin.PreviewWardrobeChoice(capChoice.Id);
				}
				catch
				{
				}
				EnqueueSystemToast("3D 视窗", ExiliumLanguage.Display(capChoice.Character.name) + " · " + ExiliumLanguage.Display(capChoice.Skin.name), ExiliumLanguage.Choice("左侧建模已切换至 0" + seatIdx + " 号随行人形","Previewing escort 0" + seatIdx));
			}
		});
		float num = 40f;
		float num2 = Mathf.Max(260f, bayH - num - 50f - 7f);
		RectTransform rectTransform3 = LockerDraw.Chamfer(rectTransform, "BayCradle", 0f, num, bayW, num2, LockerDraw.C(16, 21, 30, 198), LockerDraw.C(10, 14, 21, 242), LockerDraw.C(168, 184, 208, 36), 0f).rectTransform;
		rectTransform3.gameObject.AddComponent<RectMask2D>();
		if (wardrobeChoice != null)
		{
			plugin.Catalog.Prefetch(wardrobeChoice.Id);
			if (wardrobeChoice.Character?.skins != null)
			{
				for (int num3 = 0; num3 < wardrobeChoice.Character.skins.Length; num3++)
				{
					PrefetchPortraitBytesAsync(Path.Combine("FullStandees", wardrobeChoice.Character.id + "." + wardrobeChoice.Character.skins[num3].id));
				}
			}
		}
		RectTransform rectTransform4 = LockerDraw.Box(rectTransform3, "CatapultUplight", 0f, num2 - 180f, bayW, 180f);
		rt.UplightGroup = rectTransform4.gameObject.AddComponent<CanvasGroup>();
		rt.UplightGroup.blocksRaycasts = false;
		rectTransform4.gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(Color.clear, new Color(0.94f, 0.49f, 0.15f, 0.08f), new Color(0.94f, 0.46f, 0.14f, 0.24f));
		float num4 = num2 - 4f;
		float num5 = bayW - 2f;
		RectTransform rectTransform5 = LockerDraw.Box(rectTransform3, "BayPortrait", 1f, 2f, num5, num4);
		Button button2 = HitButton(rectTransform5);
		if (wardrobeChoice != null)
		{
			RectTransform rectTransform6 = LockerDraw.Box(rectTransform5, "PortZoomWrap", 0f, 0f, num5, num4);
			rectTransform6.pivot = new Vector2(0.5f, 0.5f);
			rectTransform6.anchoredPosition = new Vector2(num5 * 0.5f, (0f - num4) * 0.5f);
			rt.PortraitZoomRoot = rectTransform6;
			rt.PortraitRaw = UniformStandeeRaw(rectTransform6, "Standee", wardrobeChoice, num5, num4, Color.white, 556f, 16f);
		}
		Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform5.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			rt.Hovered = true;
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			rt.Hovered = false;
		};
		button2.onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick);
			OpenCharacterPicker(slotKey);
		});
		RectTransform rectTransform7 = LockerDraw.Box(rectTransform3, "StandbyVeil", 0f, 0f, bayW, num4);
		rt.StandbyVeilGroup = rectTransform7.gameObject.AddComponent<CanvasGroup>();
		rt.StandbyVeilGroup.blocksRaycasts = false;
		LockerDraw.Image(rectTransform7, "Dim", 0f, 0f, bayW, num4, new Color(0.03f, 0.05f, 0.08f, 0.52f));
		Gfl2StripeGraphic gfl2StripeGraphic = LockerDraw.Box(rectTransform7, "Hatch", 0f, 0f, bayW, num4).gameObject.AddComponent<Gfl2StripeGraphic>();
		gfl2StripeGraphic.Pitch = 12f;
		gfl2StripeGraphic.BarWidth = 2f;
		gfl2StripeGraphic.color = new Color(0.58f, 0.64f, 0.72f, 0.05f);
		gfl2StripeGraphic.raycastTarget = false;
		RectTransform rectTransform8 = LockerDraw.Chamfer(rectTransform3, "LaunchStamp", 14f, num4 * 0.44f, bayW - 28f, 24f, LockerDraw.C(12, 46, 36, 238), LockerDraw.C(8, 28, 22, 244), LockerDraw.Green, 4f, 4f, 1.2f).rectTransform;
		rt.LaunchStampGroup = rectTransform8.gameObject.AddComponent<CanvasGroup>();
		rt.LaunchStampGroup.alpha = 0f;
		rt.LaunchStampGroup.blocksRaycasts = false;
		V5Label(rectTransform8, "Txt", "LAUNCH CLEAR // 出击放行", 4f, 0f, bayW - 36f, 24f, 9, LockerDraw.C(167, 243, 208), TextAnchor.MiddleCenter, bold: true, tech: true);
		if (wardrobeChoice?.Character != null && !wardrobeChoice.Character.selfOnly)
		{
			RectTransform rectTransform9 = DrawFriendlyL1AffinityWidget(rectTransform3, wardrobeChoice.Character.id, bayW - 42f, 8f, 34f, 34f);
			if (rectTransform9 != null)
			{
				rt.AffinityGroup = rectTransform9.gameObject.AddComponent<CanvasGroup>();
			}
		}
		BuildEscortDeck(rectTransform3, rt, bayW, num2);
		rt.CradleBottomLip = LockerDraw.Image(rectTransform3, "CradleBottomLip", 0f, num2 - 2f, bayW, 2f, new Color(0.94f, 0.43f, 0.12f, 0.72f));
		RectTransform rectTransform10 = LockerDraw.Box(rectTransform3, "CatapultBeamOverlay", 0f, 0f, bayW, num2);
		rt.SweepOverlayGroup = rectTransform10.gameObject.AddComponent<CanvasGroup>();
		rt.SweepOverlayGroup.alpha = 0f;
		rt.SweepOverlayGroup.blocksRaycasts = false;
		RectTransform rectTransform11 = LockerDraw.Box(rectTransform10, "Beam", -6f, 0f, bayW + 12f, 130f);
		rt.SweepBeam = rectTransform11.gameObject.AddComponent<Gfl2SweepBeamGraphic>();
		float y2 = bayH - 50f;
		RectTransform rectTransform12 = LockerDraw.Box(rectTransform, "MfdDispatchPanel", 0f, y2, bayW, 50f);
		rt.MfdActiveRaw = V5Raw(rectTransform12, "MfdAct", 0f, 0f, bayW, 50f, "mfd_gundam_sortie_active", Color.white, raycast: true);
		rt.MfdStandbyRaw = V5Raw(rectTransform12, "MfdStb", 0f, 0f, bayW, 50f, "mfd_gundam_sortie_standby", Color.clear);
		rt.MfdFlashOverlay = LockerDraw.Image(rectTransform12, "IgniteFlash", 4f, 4f, bayW - 8f, 42f, Color.clear);
		Button button3 = HitButton(rectTransform12);
		rt.MfdCaptionText = V5Label(rectTransform12, "ReticleTxt", flag ? "协同出击" : "驻车待命", 24f, 0f, bayW - 48f, 50f, 13, LockerDraw.C(byte.MaxValue, 243, 223), TextAnchor.MiddleCenter, bold: true, tech: false, 0);
		AddCrispShadow(rt.MfdCaptionText, Color.black);
		button3.onClick.AddListener(delegate
		{
			ToggleEscortBaySortieV5(rt);
		});
		ApplyEscortBayV5VisualState(rt);
		escortBaysV5.Add(rt);
	}

	private void ToggleEscortBaySortieV5(EscortBayV5Runtime rt)
	{
		if (rt == null)
		{
			return;
		}
		bool isAssigned = rt.IsAssigned;
		if (!rt.IsAssigned && rt.Choice != null)
		{
			plugin.Assignments.Assign(rt.SlotKey, rt.Choice.Id);
			rt.IsAssigned = true;
		}
		if (!rt.IsAssigned)
		{
			PlayUiSfx(ElmoSfx.PickerTick);
			OpenCharacterPicker(rt.SlotKey);
			return;
		}
		EchelonSlotConfig slot = EchelonSettings.GetSlot(rt.SeatIndex);
		bool flag = (slot.DeployEnabled = !slot.DeployEnabled || !EchelonSettings.Current.MasterEnabled);
		if (flag && !EchelonSettings.Current.MasterEnabled)
		{
			EchelonSettings.Current.MasterEnabled = true;
		}
		EchelonSettings.Save();
		PlayUiSfx(flag ? ElmoSfx.SortieEngage : ElmoSfx.SortieStandby, 0.78f);
		rt.Deployed = flag;
		rt.SweepUpward = flag;
		rt.SweepDuration = (flag ? 0.62f : 0.5f);
		rt.SweepTimer = 0f;
		if (rt.SweepBeam != null)
		{
			if (flag)
			{
				rt.SweepBeam.SetBeamColors(new Color(0.98f, 0.88f, 0.45f, 0.68f), new Color(0.2f, 0.85f, 0.62f, 0f));
			}
			else
			{
				rt.SweepBeam.SetBeamColors(new Color(0.58f, 0.65f, 0.74f, 0.48f), Color.clear);
			}
		}
		for (int i = 0; i < escortBaysV5.Count; i++)
		{
			EscortBayV5Runtime escortBayV5Runtime = escortBaysV5[i];
			if (escortBayV5Runtime != rt && escortBayV5Runtime.IsAssigned)
			{
				escortBayV5Runtime.Deployed = EchelonSettings.GetSlot(escortBayV5Runtime.SeatIndex).DeployEnabled && EchelonSettings.Current.MasterEnabled;
			}
		}
		RefreshL1SortieCounterLabel();
		string text = rt.Choice?.Character?.name ?? ("0" + rt.SeatIndex);
		EnqueueSystemToast("BAY-0" + rt.SeatIndex + (flag ? ExiliumLanguage.Choice(" 弹射放行"," · Ready") : ExiliumLanguage.Choice(" 机库挂起"," · Standby")), ExiliumLanguage.Display(text) + (flag ? ExiliumLanguage.Choice(" 已锁定协同出击序列"," will deploy.") : ExiliumLanguage.Choice(" 已转入驻车休整待命"," will stay aboard.")), "", flag ? "ok" : "muted");
		if (flag && rt.Choice != null)
		{
			TriggerRefitSlotOrSortieVoice(rt.SlotKey, rt.Choice);
		}
		else if (!flag)
		{
			OnRefitStandby(rt.Choice);
		}
		if (!isAssigned && rt.IsAssigned)
		{
			RenderCurrentScreen(keepScroll: true);
		}
	}

	private void ApplyEscortBayV5VisualState(EscortBayV5Runtime rt)
	{
		float standbyBlend = rt.StandbyBlend;
		float hoverBlend = rt.HoverBlend;
		if (rt.CrownActiveRaw != null)
		{
			rt.CrownActiveRaw.color = new Color(1f, 1f, 1f, 1f - standbyBlend);
		}
		if (rt.CrownStandbyRaw != null)
		{
			rt.CrownStandbyRaw.color = new Color(1f, 1f, 1f, standbyBlend);
		}
		if (rt.CrownTitleText != null)
		{
			rt.CrownTitleText.color = Color.Lerp(LockerDraw.C(236, 242, 252), LockerDraw.C(148, 160, 178), standbyBlend);
		}
		if (rt.PortraitRaw != null)
		{
			float num = Mathf.Lerp(1f, 0.56f, standbyBlend) + hoverBlend * 0.07f;
			rt.PortraitRaw.color = new Color(num, num, Mathf.Lerp(num, num * 1.05f, standbyBlend), 1f);
		}
		if (rt.PortraitZoomRoot != null)
		{
			float num2 = Mathf.Lerp(1f, 0.978f, standbyBlend) + hoverBlend * 0.022f;
			rt.PortraitZoomRoot.localScale = new Vector3(num2, num2, 1f);
		}
		if (rt.UplightGroup != null)
		{
			rt.UplightGroup.alpha = 1f - standbyBlend;
		}
		if (rt.StandbyVeilGroup != null)
		{
			rt.StandbyVeilGroup.alpha = standbyBlend;
		}
		if (rt.AffinityGroup != null)
		{
			rt.AffinityGroup.alpha = Mathf.Lerp(1f, 0.42f, standbyBlend);
		}
		if (rt.CradleBottomLip != null)
		{
			rt.CradleBottomLip.color = Color.Lerp(new Color(0.94f, 0.43f, 0.12f, 0.74f), new Color(0.58f, 0.64f, 0.72f, 0.12f), standbyBlend);
		}
		if (rt.MfdActiveRaw != null)
		{
			rt.MfdActiveRaw.color = new Color(1f, 1f, 1f, 1f - standbyBlend);
		}
		if (rt.MfdStandbyRaw != null)
		{
			rt.MfdStandbyRaw.color = new Color(1f, 1f, 1f, standbyBlend);
		}
		if (rt.MfdCaptionText != null)
		{
			rt.MfdCaptionText.text = ((!rt.IsAssigned) ? ExiliumLanguage.Choice("待调遣","Available") : (rt.Deployed ? ExiliumLanguage.Choice("协同出击","Deployed") : ExiliumLanguage.Choice("驻车待命","Standby")));
			rt.MfdCaptionText.color = Color.Lerp(LockerDraw.C(byte.MaxValue, 243, 223), LockerDraw.C(124, 134, 150), standbyBlend);
		}
	}

	private void TickFriendlyL1Animations(float dt)
	{
		if (screenState == RefitScreen.L2_CharPicker)
		{
			if (!(pickerStaggerElapsed < 0.45f))
			{
				return;
			}
			pickerStaggerElapsed += dt;
			for (int i = 0; i < pickerCardsV5.Count; i++)
			{
				PickerCardV5Runtime pickerCardV5Runtime = pickerCardsV5[i];
				if (!(pickerCardV5Runtime.Root == null))
				{
					float num = Mathf.Min(0.18f, (float)(i / 5) * 0.035f + (float)(i % 5) * 0.012f);
					float t = ElmoMotion.EaseSnapOut(Mathf.Clamp01((pickerStaggerElapsed - num) / 0.24f));
					float num2 = Mathf.Lerp(0.94f, pickerCardV5Runtime.TargetScale, t);
					pickerCardV5Runtime.Root.localScale = new Vector3(num2, num2, 1f);
				}
			}
		}
		else
		{
			if (screenState != RefitScreen.L1_Friendly)
			{
				return;
			}
			if (l1StaggerElapsed < 0.46f)
			{
				l1StaggerElapsed += dt;
				for (int j = 0; j < escortBaysV5.Count; j++)
				{
					EscortBayV5Runtime escortBayV5Runtime = escortBaysV5[j];
					if (!(escortBayV5Runtime.BayRoot == null) && !(escortBayV5Runtime.BayEntranceGroup == null))
					{
						float alpha = ElmoMotion.EaseSuppleOut(Mathf.Clamp01((l1StaggerElapsed - escortBayV5Runtime.EntranceDelay) / 0.28f));
						escortBayV5Runtime.BayEntranceGroup.alpha = alpha;
					}
				}
			}
			float num3 = (pmcHeroHovered ? 1f : 0f);
			if (Mathf.Abs(pmcHeroHoverBlend - num3) > 0.002f)
			{
				pmcHeroHoverBlend = Mathf.MoveTowards(pmcHeroHoverBlend, num3, dt / 0.18f);
				if (pmcHeroStandeeWrap != null)
				{
					float num4 = 1f + pmcHeroHoverBlend * 0.022f;
					pmcHeroStandeeWrap.localScale = new Vector3(num4, num4, 1f);
				}
			}
			for (int k = 0; k < escortBaysV5.Count; k++)
			{
				EscortBayV5Runtime escortBayV5Runtime2 = escortBaysV5[k];
				if (escortBayV5Runtime2.BayRoot == null)
				{
					continue;
				}
				float num5 = (escortBayV5Runtime2.Deployed ? 0f : 1f);
				float num6 = (escortBayV5Runtime2.Hovered ? 1f : 0f);
				bool flag = false;
				if (Mathf.Abs(escortBayV5Runtime2.StandbyBlend - num5) > 0.002f)
				{
					escortBayV5Runtime2.StandbyBlend = Mathf.MoveTowards(escortBayV5Runtime2.StandbyBlend, num5, dt / 0.34f);
					flag = true;
				}
				if (Mathf.Abs(escortBayV5Runtime2.HoverBlend - num6) > 0.002f)
				{
					escortBayV5Runtime2.HoverBlend = Mathf.MoveTowards(escortBayV5Runtime2.HoverBlend, num6, dt / 0.18f);
					flag = true;
				}
				if (flag)
				{
					ApplyEscortBayV5VisualState(escortBayV5Runtime2);
				}
				if (!(escortBayV5Runtime2.SweepOverlayGroup != null) || !(escortBayV5Runtime2.SweepBeam != null) || !(escortBayV5Runtime2.SweepTimer < escortBayV5Runtime2.SweepDuration))
				{
					continue;
				}
				escortBayV5Runtime2.SweepTimer += dt;
				float num7 = Mathf.Clamp01(escortBayV5Runtime2.SweepTimer / escortBayV5Runtime2.SweepDuration);
				float t2 = (escortBayV5Runtime2.SweepUpward ? ElmoMotion.EaseSuppleOut(num7) : ElmoMotion.EaseSnapOut(num7));
				float num8 = escortBayV5Runtime2.SweepOverlayGroup.transform.GetComponent<RectTransform>().rect.height;
				float num9 = (escortBayV5Runtime2.SweepUpward ? Mathf.Lerp(num8 + 10f, -130f, t2) : Mathf.Lerp(-130f, num8 + 10f, t2));
				escortBayV5Runtime2.SweepBeam.rectTransform.anchoredPosition = new Vector2(-6f, 0f - num9);
				float num10 = Mathf.Sin(num7 * MathF.PI);
				escortBayV5Runtime2.SweepOverlayGroup.alpha = num10 * 0.92f;
				if (escortBayV5Runtime2.LaunchStampGroup != null)
				{
					escortBayV5Runtime2.LaunchStampGroup.alpha = (escortBayV5Runtime2.SweepUpward ? Mathf.Sin(Mathf.Clamp01(num7 * 1.2f) * MathF.PI) : 0f);
				}
				if (escortBayV5Runtime2.MfdFlashOverlay != null)
				{
					float a = (escortBayV5Runtime2.SweepUpward ? (Mathf.Max(0f, 1f - num7 * 2.8f) * 0.32f) : 0f);
					escortBayV5Runtime2.MfdFlashOverlay.color = new Color(0.45f, 0.98f, 0.78f, a);
				}
				if (num7 >= 1f)
				{
					escortBayV5Runtime2.SweepOverlayGroup.alpha = 0f;
					if (escortBayV5Runtime2.LaunchStampGroup != null)
					{
						escortBayV5Runtime2.LaunchStampGroup.alpha = 0f;
					}
					if (escortBayV5Runtime2.MfdFlashOverlay != null)
					{
						escortBayV5Runtime2.MfdFlashOverlay.color = Color.clear;
					}
				}
			}
		}
	}

	private RectTransform DrawFriendlyL1AffinityWidget(Transform parent, string charId, float x, float y, float w, float h)
	{
		if (plugin.Affinity == null || !DollAffinityStore.IsPlayableDollId(charId))
		{
			return null;
		}
		int num = Mathf.Clamp(plugin.Affinity.GetLevel(charId), 1, 5);
		RectTransform rectTransform = LockerDraw.Box(parent, "Affinity_" + num, x, y, w, h);
		Texture2D texture2D = ThemeTexture("badge_covenant_ring") ?? V4Texture("badge_covenant_ring_lossless");
		if (texture2D != null)
		{
			ContainRaw(rectTransform, "Ring", texture2D, 0f, 0f, w, h, Color.white);
		}
		int size = ((w >= 36f) ? 13 : 11);
		AddCrispShadow(V5Label(rectTransform, "Num", num.ToString("00"), 0f, 0f, w, h, size, LockerDraw.C(43, 29, 20), TextAnchor.MiddleCenter, bold: true, tech: true, 2), new Color(1f, 0.96f, 0.9f, 0.58f), 0f, -0.7f);
		return rectTransform;
	}

	private List<RefitV3SquadSpec> GetOrderedSquadsForActivePickerSeat()
	{
		bool allowSelfOnly = activeSlotKey == "self" || activeSlotKey == "self.scav";
		List<RefitV3SquadSpec> list = (RefitV3MetaStore.EnsureLoaded(plugin.Catalog.Root).squads ?? Array.Empty<RefitV3SquadSpec>()).Where((RefitV3SquadSpec sq) => sq != null && (allowSelfOnly || !sq.selfOnlySquad)).ToList();
		if (!allowSelfOnly)
		{
			return list;
		}
		List<RefitV3SquadSpec> list2 = list.Where((RefitV3SquadSpec sq) => sq.selfOnlySquad).ToList();
		List<RefitV3SquadSpec> collection = list.Where((RefitV3SquadSpec sq) => !sq.selfOnlySquad).ToList();
		list2.AddRange(collection);
		return list2;
	}

	private void BuildFriendlyCharPickerScreen(RectTransform area, bool keepScroll)
	{
		pickerSpineRows.Clear();
		pickerCardsV5.Clear();
		pickerStaggerElapsed = 0f;
		float num = 1156f;
		RectTransform rectTransform = LockerDraw.Chamfer(area, "PickerDispatchBar", 26f, 16f, num, 42f, LockerDraw.C(18, 23, 33, 228), LockerDraw.C(11, 14, 21, 240), LockerDraw.C(90, 106, 134, 96), 6f, 5f).rectTransform;
		bool remote = activeSlotKey == WardrobeAssignments.RemotePlayer;
		string value = remote ? "CO-OP // TEAMMATES" : ((activeSlotKey == "self") ? "BAY-00 // COMMAND LEAD" : ((activeSlotKey == "self.scav") ? "SCAV // COVERT OPS" : ("BAY-0" + activeSlotKey.Replace("escort.", "") + " // ESCORT SLOT")));
		RectTransform rectTransform2 = LockerDraw.Chamfer(rectTransform, "BayChip", 10f, 8f, 168f, 26f, LockerDraw.C(48, 28, 16), LockerDraw.C(28, 16, 10), LockerDraw.Accent, 4f, 4f).rectTransform;
		V5Label(rectTransform2, "Code", value, 6f, 0f, 156f, 26f, 10, LockerDraw.AccentBright, TextAnchor.MiddleCenter, bold: true, tech: true);
		WardrobeChoice wardrobeChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
		string text = ((wardrobeChoice?.Character != null) ? wardrobeChoice.Character.name : "未指派");
		string value2 = ExiliumLanguage.Choice("正在调配：","Assign: ") + ExiliumLanguage.Display(DescribeSlotDisplayName(activeSlotKey)) + ExiliumLanguage.Choice("（当前在岗："," (Current: ") + ExiliumLanguage.Display(text) + ExiliumLanguage.Choice("）",")");
		if (remote)
		{
			value2 = wardrobeChoice != null ? ExiliumLanguage.Choice("指定：", "Co-op: ") + ExiliumLanguage.Display(text)
				: plugin.Assignments.GetRawRule(activeSlotKey) == WardrobeAssignments.Original
					? ExiliumLanguage.Choice("当前：原版外观", "Current: Original")
					: ExiliumLanguage.Choice("当前：同步队友", "Current: Synced");
			ConsoleButton(rectTransform, "CoopSync", "secondary", 368f, 5f, 78f, 32f, null,
				ExiliumLanguage.Choice("同步少前", "Sync"), () => SetRemoteMode(WardrobeAssignments.SyncPmc), 13);
			ConsoleButton(rectTransform, "CoopOriginal", "secondary", 452f, 5f, 78f, 32f, null,
				ExiliumLanguage.Choice("原版外观", "Original"), () => SetRemoteMode(WardrobeAssignments.Original), 13);
			ConsoleButton(rectTransform, "CoopOutfit", "secondary", 536f, 5f, 78f, 32f, null,
				ExiliumLanguage.Choice("更换衣装", "Outfit"), () =>
				{
					if (RemotePickerReady && CanDispatchSearchChoice && loungeChoice != null && !loungeChoice.Character.selfOnly)
						OpenDollHub(activeSlotKey, loungeChoice, DollHubTab.Outfit, RefitScreen.L2_CharPicker);
				}, 13);
		}
		V5Label(rectTransform, "TargetDesc", value2, 190f, 0f, remote ? 170f : 428f, 42f, 13, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
		BuildDollSearch(rectTransform, 626f, 5f, 240f, RefreshFriendlyDollSearch, PreviewSinglePickerResult);
		float num2 = 70f;
		float num3 = 800f - num2 - 18f;
		RectTransform rectTransform3 = LockerDraw.Chamfer(area, "PickerFramelessSpine", 26f, num2, 264f, num3, LockerDraw.C(12, 16, 23, 242), LockerDraw.C(8, 11, 16, 248), LockerDraw.C(168, 184, 208, 30), 6f, 6f, 1f, LockerDraw.Accent).rectTransform;
		rectTransform3.gameObject.AddComponent<RectMask2D>();
		LockerDraw.Box(rectTransform3, "SpineCalibrationAxis", 28f, 10f, 1f, num3 - 42f).gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(new Color(0.94f, 0.43f, 0.12f, 0.42f), new Color(0.66f, 0.72f, 0.82f, 0.13f), Color.clear, 0.25f);
		Texture2D texture2D = ThemeTexture("Img_CampLogo_ElmoG");
		if (texture2D != null)
		{
			pickerGiantCrestRaw = ContainRaw(rectTransform3, "GiantCrestAnchor", texture2D, -24f, num3 - 224f, 224f, 224f, new Color(1f, 1f, 1f, 0.065f));
		}
		pickerSquadScroll = new LockerList(rectTransform3, "SpineScroll", 0f, 4f, 262f, num3 - 30f);
		BuildPickerMotionControls(rectTransform, rectTransform3, num3);
		BuildFramelessPickerSpineRows();
		float num4 = 314f;
		float w = 1182f - num4;
		RectTransform parent = LockerDraw.Box(area, "PickerMatrixWrap", num4, num2, w, num3);
		pickerGridScroll = new LockerList(parent, "MatrixScroll", 0f, 0f, w, num3);
		RebuildPickerRosterGridV5(keepScroll);
	}

	private void BuildFramelessPickerSpineRows()
	{
		if (pickerSquadScroll?.Content == null)
		{
			return;
		}
		LockerDraw.Clear(pickerSquadScroll.Content);
		pickerSpineRows.Clear();
		bool allowSelfOnly = activeSlotKey == "self" || activeSlotKey == "self.scav";
		List<WardrobeCharacter> list = plugin.Catalog.PlayableCharacters.Where((WardrobeCharacter c) => c != null && (allowSelfOnly || !c.selfOnly)).ToList();
		List<RefitV3SquadSpec> orderedSquadsForActivePickerSeat = GetOrderedSquadsForActivePickerSeat();
		List<(string, string, string, string, int)> list2 = new List<(string, string, string, string, int)> { ("all", "全部所属小队", "ALL ELMO & ALLIED", "Img_CampLogo_ElmoG", list.Count) };
		for (int num = 0; num < orderedSquadsForActivePickerSeat.Count; num++)
		{
			RefitV3SquadSpec sq = orderedSquadsForActivePickerSeat[num];
			int num2 = list.Count((WardrobeCharacter c) => string.Equals(RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key, sq.key, StringComparison.OrdinalIgnoreCase));
			if (num2 > 0)
			{
				string item = ((!string.IsNullOrEmpty(sq.en)) ? sq.en : sq.key.ToUpperInvariant());
				list2.Add((sq.key, sq.name, item, sq.logo, num2));
			}
		}
		float num3 = 2f;
		for (int num4 = 0; num4 < list2.Count; num4++)
		{
			(string, string, string, string, int) tuple = list2[num4];
			RectTransform rectTransform = LockerDraw.Box(pickerSquadScroll.Content, "SpineItem_" + tuple.Item1, 0f, num3, 252f, 54f);
			LockerDraw.Image(rectTransform, "EmblemHalo", 10f, 9f, 36f, 36f, LockerDraw.C(10, 14, 20, 235));
			Image ceramicPointerBg = LockerDraw.Image(rectTransform, "CeramicPointer", 48f, 5f, 200f, 44f, Color.clear, raycast: true);
			Image persimmonBar = LockerDraw.Image(rectTransform, "PersimmonEdge", 243f, 5f, 5f, 44f, Color.clear);
			Texture2D texture2D = ThemeTexture(tuple.Item4) ?? ThemeTexture("Img_CampLogo_ElmoG");
			RawImage emblemRaw = null;
			if (texture2D != null)
			{
				emblemRaw = ContainRaw(rectTransform, "Emblem", texture2D, 11f, 10f, 34f, 34f, Color.white);
			}
			Text nameText = V5Label(rectTransform, "SqName", tuple.Item2, 58f, 8f, 146f, 22f, 13, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
			Text enText = V5Label(rectTransform, "SqEn", tuple.Item3, 58f, 28f, 146f, 16f, 9, LockerDraw.C(120, 104, 88), TextAnchor.MiddleLeft, bold: true, tech: true);
			Text countText = V5Label(rectTransform, "SqCnt", tuple.Item5.ToString("00"), 208f, 0f, 28f, 54f, 12, LockerDraw.Muted, TextAnchor.MiddleRight, bold: true, tech: true, 0);
			pickerSpineRows.Add(new PickerSpineRowRuntime
			{
				SquadKey = tuple.Item1,
				SquadName = tuple.Item2,
				LogoKey = tuple.Item4,
				CeramicPointerBg = ceramicPointerBg,
				PersimmonBar = persimmonBar,
				EmblemRaw = emblemRaw,
				NameText = nameText,
				EnText = enText,
				CountText = countText
			});
			Button button = HitButton(rectTransform);
			var (capKey, _, _, _, _) = tuple;
			button.onClick.AddListener(delegate
			{
				if (!string.Equals(selectedSquadFilter, capKey, StringComparison.OrdinalIgnoreCase))
				{
					PlayUiSfx(ElmoSfx.PickerTick);
					selectedSquadFilter = capKey;
					pickerStaggerElapsed = 0f;
					SyncPickerSpineActiveVisuals();
					RebuildPickerRosterGridV5(keepScroll: false);
				}
			});
			num3 += 54f;
		}
		pickerSquadScroll.SetHeight(num3 + 8f);
		SyncPickerSpineActiveVisuals();
	}

	private void SyncPickerSpineActiveVisuals()
	{
		for (int i = 0; i < pickerSpineRows.Count; i++)
		{
			PickerSpineRowRuntime pickerSpineRowRuntime = pickerSpineRows[i];
			bool flag = string.Equals(pickerSpineRowRuntime.SquadKey, selectedSquadFilter, StringComparison.OrdinalIgnoreCase);
			if (pickerSpineRowRuntime.CeramicPointerBg != null)
			{
				pickerSpineRowRuntime.CeramicPointerBg.color = (flag ? LockerDraw.C(238, 233, 223, 248) : Color.clear);
			}
			if (pickerSpineRowRuntime.PersimmonBar != null)
			{
				pickerSpineRowRuntime.PersimmonBar.color = (flag ? LockerDraw.Accent : Color.clear);
			}
			if (pickerSpineRowRuntime.EmblemRaw != null)
			{
				pickerSpineRowRuntime.EmblemRaw.color = (flag ? Color.white : new Color(0.76f, 0.82f, 0.9f, 0.56f));
			}
			if (pickerSpineRowRuntime.NameText != null)
			{
				pickerSpineRowRuntime.NameText.rectTransform.anchoredPosition = new Vector2(58f, flag ? (-8f) : (-16f));
				pickerSpineRowRuntime.NameText.color = (flag ? LockerDraw.C(20, 25, 34) : LockerDraw.C(154, 168, 188));
			}
			if (pickerSpineRowRuntime.EnText != null)
			{
				pickerSpineRowRuntime.EnText.gameObject.SetActive(flag);
				if (flag)
				{
					pickerSpineRowRuntime.EnText.color = LockerDraw.C(122, 102, 82);
				}
			}
			if (pickerSpineRowRuntime.CountText != null)
			{
				pickerSpineRowRuntime.CountText.color = (flag ? LockerDraw.C(214, 90, 24) : LockerDraw.C(96, 110, 132));
			}
			if (!flag)
			{
				continue;
			}
			if (pickerScopeValueLabel != null)
			{
				pickerScopeValueLabel.text = ExiliumLanguage.Choice("检索范围：","Search: ") + ExiliumLanguage.Display(pickerSpineRowRuntime.SquadName);
			}
			if (pickerGiantCrestRaw != null)
			{
				Texture2D texture2D = ThemeTexture(pickerSpineRowRuntime.LogoKey) ?? ThemeTexture("Img_CampLogo_ElmoG");
				if (texture2D != null)
				{
					pickerGiantCrestRaw.texture = texture2D;
				}
			}
		}
	}

	private string FindAssignedSeatBadgeForCharacter(WardrobeCharacter ch)
	{
		if (ch == null)
		{
			return null;
		}
		WardrobeChoice wardrobeChoice = (plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null);
		if (wardrobeChoice != null && wardrobeChoice.Character == ch)
		{
			return "主战在编";
		}
		for (int i = 1; i <= 4; i++)
		{
			string[] customPool = plugin.Assignments.GetCustomPool("escort." + i);
			if (customPool.Length != 0 && plugin.Catalog.FindNonSelfPlayable(customPool[0])?.Character == ch)
			{
				return ExiliumLanguage.Choice("0" + i + " 在编","Slot 0" + i);
			}
		}
		return null;
	}

	private void RebuildPickerRosterGridV5(bool keepScroll)
	{
		if (pickerGridScroll?.Content == null)
		{
			return;
		}
		float value = (keepScroll ? pickerGridScroll.Content.anchoredPosition.y : 0f);
		LockerDraw.Clear(pickerGridScroll.Content);
		pickerCardsV5.Clear();
		bool allowSelfOnly = activeSlotKey == "self" || activeSlotKey == "self.scav";
		List<WardrobeCharacter> list = plugin.Catalog.PlayableCharacters.Where((WardrobeCharacter c) => c != null && (allowSelfOnly || !c.selfOnly) && c.skins != null && c.skins.Length != 0 && DollMatchesSearch(c)).ToList();
		List<RefitV3SquadSpec> orderedSquadsForActivePickerSeat = GetOrderedSquadsForActivePickerSeat();
		List<WardrobeCharacter> source = ((selectedSquadFilter == "all") ? list : list.Where((WardrobeCharacter c) => string.Equals(RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key, selectedSquadFilter, StringComparison.OrdinalIgnoreCase)).ToList());
		Dictionary<string, int> squadOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		for (int num = 0; num < orderedSquadsForActivePickerSeat.Count; num++)
		{
			squadOrder[orderedSquadsForActivePickerSeat[num].key] = num;
		}
		int value3;
		List<IGrouping<string, WardrobeCharacter>> list2 = (from c in source
			group c by RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key into g
			orderby (!squadOrder.TryGetValue(g.Key, out value3)) ? 999 : value3
			select g).ToList();
		WardrobeChoice wardrobeChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
		float num2 = 0f;
		foreach (IGrouping<string, WardrobeCharacter> item in list2)
		{
			List<WardrobeCharacter> list3 = item.ToList();
			RefitV3SquadSpec characterSquad = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, list3[0].id);
			RectTransform parent = LockerDraw.Box(pickerGridScroll.Content, "GroupHairline_" + characterSquad.key, 0f, num2, 838f, 28f);
			LockerDraw.Image(parent, "Pip", 0f, 8f, 3.5f, 12f, LockerDraw.Accent);
			float num3 = Mathf.Clamp(EstimateTextWidth(ExiliumLanguage.Display(characterSquad.name), 14) + 14f, 84f, 220f);
			V5Label(parent, "Title", characterSquad.name, 10f, 0f, num3, 28f, 14, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
			string text = ((!string.IsNullOrEmpty(characterSquad.en)) ? characterSquad.en : characterSquad.key.ToUpperInvariant());
			float num4 = 12f + num3;
			float num5 = Mathf.Clamp(EstimateTextWidth(text, 10) + 16f, 60f, 220f);
			V5Label(parent, "En", text, num4, 1f, num5, 26f, 10, LockerDraw.C(124, 138, 162), TextAnchor.MiddleLeft, bold: true, tech: true);
			float num6 = num4 + num5 + 8f;
			if (num6 < 780f)
			{
				LockerDraw.Image(parent, "Hairline", num6, 14f, 784f - num6, 1f, new Color(1f, 1f, 1f, 0.1f));
			}
			V5Label(parent, "Cnt", list3.Count + ExiliumLanguage.Choice(" 人",""), 790f, 0f, 48f, 28f, 11, LockerDraw.AccentBright, TextAnchor.MiddleRight, bold: true);
			num2 += 34f;
			for (int num7 = 0; num7 < list3.Count; num7++)
			{
				WardrobeCharacter wardrobeCharacter = list3[num7];
				int num8 = num7 / 5;
				float num9 = (float)(num7 % 5) * 170f;
				float num10 = num2 + (float)num8 * 204f;
				WardrobeSkin wardrobeSkin = ((wardrobeChoice != null && wardrobeChoice.Character == wardrobeCharacter && wardrobeChoice.Skin != null) ? wardrobeChoice.Skin : wardrobeCharacter.skins[0]);
				RectTransform rectTransform = LockerDraw.Box(pickerGridScroll.Content, "CandCard_" + wardrobeCharacter.id, num9, num10, 158f, 192f);
				rectTransform.pivot = new Vector2(0.5f, 0.5f);
				rectTransform.anchoredPosition = new Vector2(num9 + 79f, 0f - (num10 + 96f));
				RawImage idleFrame = V5Raw(rectTransform, "FrameIdle", 0f, 0f, 158f, 192f, "l2_card_idle", Color.white, raycast: true);
				RawImage selectedFrame = V5Raw(rectTransform, "FrameSel", 0f, 0f, 158f, 192f, "l2_card_selected", Color.clear);
				float x = Mathf.Round(12.956f);
				float y = Mathf.Round(11.903999f);
				float w = Mathf.Round(132.088f);
				float h = Mathf.Round(136.31999f);
				RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "PortraitWin", x, y, w, h);
				rectTransform2.gameObject.AddComponent<RectMask2D>();
				Texture2D texture2D = HeadTexture(wardrobeCharacter, wardrobeSkin);
				if (texture2D != null)
				{
					RawImage rawImage = LockerDraw.Box(rectTransform2, "Bust", 0f, 0f, w, h).gameObject.AddComponent<RawImage>();
					rawImage.raycastTarget = false;
					FitPortrait(rawImage, texture2D, 0.74f);
				}
				RawImage hudReticleOverlay = V5Raw(rectTransform, "HudReticle", 0f, 0f, 158f, 192f, "l2_card_selected_hud_overlay", Color.clear);
				if (!wardrobeCharacter.selfOnly)
				{
					DrawFriendlyL1AffinityWidget(rectTransform, wardrobeCharacter.id, 10f, 10f, 30f, 30f);
				}
				string value2 = FindAssignedSeatBadgeForCharacter(wardrobeCharacter);
				if (!string.IsNullOrEmpty(value2))
				{
					RectTransform rectTransform3 = LockerDraw.Chamfer(rectTransform, "SeatTag", 94f, 11f, 54f, 19f, LockerDraw.C(14, 34, 28, 232), LockerDraw.C(9, 22, 18, 240), LockerDraw.Green, 4f, 3f).rectTransform;
					V5Label(rectTransform3, "T", value2, 3f, 0f, 48f, 19f, 9, LockerDraw.C(167, 243, 208), TextAnchor.MiddleCenter, bold: true);
				}
				Text nameText = V5Label(rectTransform, "NameDock", wardrobeCharacter.name, 12.639999f, 151.68001f, 132.72f, 33.6f, 13, LockerDraw.C(235, 241, 250), TextAnchor.MiddleCenter, bold: true);
				pickerCardsV5.Add(new PickerCardV5Runtime
				{
					Character = wardrobeCharacter,
					Root = rectTransform,
					IdleFrame = idleFrame,
					SelectedFrame = selectedFrame,
					HudReticleOverlay = hudReticleOverlay,
					NameText = nameText
				});
				Button button = HitButton(rectTransform);
				WardrobeCharacter capChar = wardrobeCharacter;
				WardrobeSkin capSkin = wardrobeSkin;
				rectTransform.gameObject.AddComponent<Gfl2HoverCallbacks>().OnEnter = delegate
				{
					WardrobeChoice wardrobeChoice2 = FirstVariantChoice(capChar, capSkin);
					if (wardrobeChoice2 != null)
					{
						plugin.Catalog.Prefetch(wardrobeChoice2.Id);
					}
				};
				button.onClick.AddListener(delegate
				{
					OnPickerCardClickedV5(capChar, capSkin);
				});
			}
			int num11 = Mathf.CeilToInt((float)list3.Count / 5f);
			num2 += (float)num11 * 204f + 12f;
		}
		if (pickerCardsV5.Count == 0 && dollSearchQuery.Length != 0) DrawDollSearchEmpty(pickerGridScroll, 838f);
		pickerGridScroll.SetHeight(num2 + 10f);
		if (keepScroll)
		{
			pickerGridScroll.Content.anchoredPosition = new Vector2(0f, Mathf.Clamp(value, 0f, Mathf.Max(0f, num2 + 10f - pickerGridScroll.Height)));
		}
		else
		{
			pickerGridScroll.Top();
		}
		SyncPickerCardSelectionVisualsV5();
		RefreshTopGantryState();
	}

	private void OnPickerCardClickedV5(WardrobeCharacter ch, WardrobeSkin preferredSkin)
	{
		if (!PickerPageReady || pickerPreviewPending || ch == null)
		{
			return;
		}
		if (loungeChoice != null && loungeChoice.Character == ch)
		{
			ConfirmCharacterPickerDispatch();
			return;
		}
		if (preferredSkin == null && (ch.skins == null || ch.skins.Length == 0)) return;
		if (!TryPickerPreview(FirstVariantChoice(ch, preferredSkin ?? ch.skins[0]))) return;
		PlayUiSfx(ElmoSfx.PickerTick, 0.74f);
		SyncPickerCardSelectionVisualsV5();
		RefreshTopGantryState();
	}

	private void SyncPickerCardSelectionVisualsV5()
	{
		for (int i = 0; i < pickerCardsV5.Count; i++)
		{
			PickerCardV5Runtime pickerCardV5Runtime = pickerCardsV5[i];
			bool flag = loungeChoice != null && loungeChoice.Character == pickerCardV5Runtime.Character;
			pickerCardV5Runtime.TargetScale = (flag ? 1.028f : 1f);
			if (pickerStaggerElapsed >= 0.45f && pickerCardV5Runtime.Root != null)
			{
				pickerCardV5Runtime.Root.localScale = new Vector3(pickerCardV5Runtime.TargetScale, pickerCardV5Runtime.TargetScale, 1f);
			}
			if (pickerCardV5Runtime.SelectedFrame != null)
			{
				pickerCardV5Runtime.SelectedFrame.color = (flag ? Color.white : Color.clear);
			}
			if (pickerCardV5Runtime.HudReticleOverlay != null)
			{
				pickerCardV5Runtime.HudReticleOverlay.color = (flag ? Color.white : Color.clear);
			}
			if (pickerCardV5Runtime.IdleFrame != null)
			{
				pickerCardV5Runtime.IdleFrame.color = (flag ? Color.clear : Color.white);
			}
			if (pickerCardV5Runtime.NameText != null)
			{
				pickerCardV5Runtime.NameText.color = (flag ? LockerDraw.C(24, 28, 36) : LockerDraw.C(235, 241, 250));
			}
		}
	}

	private void ConfirmCharacterPickerDispatch()
	{
		if (PickerPageReady && loungeChoice != null && CanDispatchSearchChoice)
		{
			WardrobeChoice choice = loungeChoice;
			string slotKey = activeSlotKey;
			PlayUiSfx(ElmoSfx.DispatchConfirm, 0.8f);
			bool allowSelfOnly = activeSlotKey == "self" || activeSlotKey == "self.scav";
			ApplyChoiceToSlot(activeSlotKey, loungeChoice, allowSelfOnly);
			ReturnToFriendlyL1();
			if (slotKey != WardrobeAssignments.RemotePlayer) TriggerRefitSlotOrSortieVoice(slotKey, choice);
		}
	}

	private static void FitEnemyTitle(Text label, int size)
	{
		label.resizeTextForBestFit = true;
		label.resizeTextMinSize = 9;
		label.resizeTextMaxSize = size;
	}

	private void ResetHostileCloudCachedRefs()
	{
		hostileBlades.Clear();
		hostileL1Cards.Clear();
		hl2CassetteNodes.Clear();
		hostileL1HoloCrest = null;
		hostileL1WatermarkSecText = null;
		hl2SpecimenHost = null;
		hl2MainframeHost = null;
		hl2VoiceRailHost = null;
		hl2CassetteScroll = null;
		hl2OscTrackText = null;
		hl2OscEq = null;
		hl2MimicOverlayRoot = null;
		hl2ActiveCartridgeRig = null;
		hl2ActiveReaderFlash = null;
		hl2CartInsertElapsed = 99f;
	}

	private bool IsSelectedHostileCategoryAllOriginal()
	{
		string catName = WardrobeAssignments.EnemyCategories[Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1)];
		List<WardrobeTarget> list = plugin.Assignments.EnemyTargets.Where((WardrobeTarget t) => t.Category == catName).ToList();
		if (list.Count > 0)
		{
			return list.All((WardrobeTarget t) => plugin.Assignments.GetEnemyMode(t.Key) == EnemyAssignmentMode.Original);
		}
		return false;
	}

	private void ToggleSelectedHostileCategoryMode()
	{
		string catName = WardrobeAssignments.EnemyCategories[Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1)];
		EnemyAssignmentMode enemyAssignmentMode = ((!IsSelectedHostileCategoryAllOriginal()) ? EnemyAssignmentMode.Original : EnemyAssignmentMode.Default);
		PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.74f);
		plugin.Assignments.SetCategoryEnemiesMode(catName, enemyAssignmentMode);
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(activeSlotKey);
		if (wardrobeTarget == null || !wardrobeTarget.IsEnemy || wardrobeTarget.Category != catName)
		{
			wardrobeTarget = plugin.Assignments.EnemyTargets.FirstOrDefault((WardrobeTarget t) => t.Category == catName);
		}
		if (wardrobeTarget != null)
		{
			activeSlotKey = wardrobeTarget.Key;
			PreviewEnemyTargetOnStage(wardrobeTarget);
		}
		RefreshTopGantryState();
		RebuildHostileL1GridContent(keepScroll: true);
		EnqueueSystemToast((enemyAssignmentMode == EnemyAssignmentMode.Original) ? ExiliumLanguage.Choice("阵营原版","Faction: EFT") : ExiliumLanguage.Choice("阵营少前覆写","Faction: GFL2"), ExiliumLanguage.Choice("【","[") + ExiliumLanguage.Display(catName) + ExiliumLanguage.Choice("】已切换为","] switched to ") + ((enemyAssignmentMode == EnemyAssignmentMode.Original) ? ExiliumLanguage.Choice("塔科夫原版","EFT default") : ExiliumLanguage.Choice("少前2默认武装","GFL2 defaults")), "", (enemyAssignmentMode == EnemyAssignmentMode.Original) ? "muted" : "hostile");
	}

	private void BuildHostileL1Screen(RectTransform area, bool keepScroll)
	{
		hostileBlades.Clear();
		hostileL1Cards.Clear();
		BuildCloudAmbientUnderlay(area, out hostileL1HoloCrest, out hostileL1WatermarkSecText);
		RectTransform rectTransform = LockerDraw.Box(area, "CloudPatchManifold", 21f, 12f, 1166f, 64f);
		RectTransform parent = LockerDraw.Box(rectTransform, "BackplaneRail", 42f, 52f, 1122f, 10f);
		LockerDraw.Image(parent, "Bg", 0f, 0f, 1122f, 10f, LockerDraw.C(11, 15, 24, 230));
		LockerDraw.Image(parent, "TopRim", 0f, 0f, 1122f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.24f));
		LockerDraw.Image(parent, "BotRim", 0f, 9f, 1122f, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));
		float[] array = new float[6] { 13f, 11f, 15f, 12f, 14f, 11f };
		for (int i = 0; i < WardrobeAssignments.EnemyCategories.Length; i++)
		{
			BuildHostileSectorCartridge(rectTransform, i, array[i % array.Length]);
		}
		SyncHostileFactionBladeVisuals(instant: true);
		float h = 698f;
		BuildCloudFiberConduit(area, 21f, 88f, h, new string[6] { "01U", "04U", "08U", "11U", "14U", "16U" }, 0, 3);
		boardScroll = new LockerList(area, "CloudRackStageScroll", 69f, 88f, 1118f, h);
		RebuildHostileL1GridContent(keepScroll);
	}

	private void BuildCloudAmbientUnderlay(RectTransform area, out RawImage crestOut, out Text secTextOut)
	{
		RectTransform parent = LockerDraw.Box(area, "CloudHoloUnderlay", 0f, 0f, 1208f, 800f);
		LockerDraw.Box(parent, "HoloRings", 0f, 0f, 1208f, 800f).gameObject.AddComponent<Gfl2CloudHoloRingsGraphic>().raycastTarget = false;
		RectTransform rectTransform = LockerDraw.Box(parent, "HoloCrestBox", 888f, 542f, 276f, 276f);
		rectTransform.localEulerAngles = new Vector3(0f, 0f, 6f);
		crestOut = rectTransform.gameObject.AddComponent<RawImage>();
		crestOut.color = new Color(0.75f, 0.9f, 1f, 0.055f);
		crestOut.raycastTarget = false;
		RectTransform parent2 = LockerDraw.Box(parent, "VaultWatermark", 688f, 772f, 492f, 18f);
		V5Label(parent2, "L", "ELMO NEURAL CLOUD // SUB-VAULT 04", 0f, 0f, 224f, 18f, 9, new Color(0.58f, 0.64f, 0.72f, 0.32f), TextAnchor.MiddleRight, bold: true, tech: true);
		V5Label(parent2, "M", "SYNC 99.8% · AES-512", 232f, 0f, 122f, 18f, 9, new Color(0.96f, 0.25f, 0.37f, 0.48f), TextAnchor.MiddleCenter, bold: true, tech: true);
		secTextOut = V5Label(parent2, "R", "", 358f, 0f, 134f, 18f, 9, new Color(0.58f, 0.64f, 0.72f, 0.34f), TextAnchor.MiddleRight, bold: true, tech: true);
	}

	private void BuildHostileSectorCartridge(RectTransform manifold, int idx, float staggerY)
	{
		string cName = WardrobeAssignments.EnemyCategories[idx];
		string themeName = ((idx < EnemyCategoryIcons.Length) ? EnemyCategoryIcons[idx] : "Img_CampLogo_Paradeus");
		string text = ((idx < HostileSectorHeaders.Length) ? HostileSectorHeaders[idx].Code : ("SEC-0" + (idx + 1)));
		int num = plugin.Assignments.EnemyTargets.Count((WardrobeTarget t) => t.Category == cName);
		RectTransform rectTransform = LockerDraw.Box(manifold, "SectorCart_" + idx, 42f + (float)idx * 182f, staggerY, 214f, 54f);
		RawImage idleRaw = V4Raw(rectTransform, "IdleBg", 0f, 5f, 174f, 44f, "hostile_faction_blade_idle", new Color(0.66f, 0.68f, 0.74f, 1f));
		RawImage activeRaw = V4Raw(rectTransform, "ActBg", 0f, 0f, 214f, 54f, "hostile_faction_blade_active", Color.clear);
		Image underGlow = LockerDraw.Image(rectTransform, "CrimsonGlow", 18f, 53f, 178f, 2.5f, Color.clear);
		Texture2D texture2D = ThemeTexture(themeName) ?? ThemeTexture("Img_CampLogo_Paradeus");
		RawImage iconRaw = null;
		if (texture2D != null)
		{
			iconRaw = ContainRaw(rectTransform, "Logo", texture2D, 18f, 15f, 22f, 22f, Color.white);
		}
		Text nameText = V5Label(rectTransform, "Name", cName, 56f, 10f, 108f, 24f, 13, LockerDraw.C(203, 213, 225), TextAnchor.MiddleLeft, bold: true);
		Text countText = V5Label(rectTransform, "Count", num.ToString("00"), 142f, 15f, 24f, 24f, 10, LockerDraw.C(124, 141, 166), TextAnchor.MiddleRight, bold: true, tech: true);
		Text subActiveText = V5Label(rectTransform, "SubAct", text + ExiliumLanguage.Choice(" // 收录 "," // ") + num + ExiliumLanguage.Choice(" 编组"," groups"), 68f, 28f, 134f, 18f, 10, LockerDraw.C(190, 18, 60), TextAnchor.MiddleLeft, bold: true, tech: true);
		HostileFactionBladeRuntime rt = new HostileFactionBladeRuntime
		{
			CategoryIndex = idx,
			Root = rectTransform,
			IdleRaw = idleRaw,
			ActiveRaw = activeRaw,
			UnderGlow = underGlow,
			IconRaw = iconRaw,
			NameText = nameText,
			CountText = countText,
			SubActiveText = subActiveText,
			BaseStaggerY = staggerY
		};
		hostileBlades.Add(rt);
		Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			rt.Hovered = true;
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			rt.Hovered = false;
		};
		Button button = HitButton(rectTransform);
		int capIdx = idx;
		button.onClick.AddListener(delegate
		{
			if (selectedEnemyCategory != capIdx)
			{
				PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.76f);
				selectedEnemyCategory = capIdx;
				string nextCat = WardrobeAssignments.EnemyCategories[capIdx];
				List<WardrobeTarget> source = plugin.Assignments.EnemyTargets.Where((WardrobeTarget t) => t.Category == nextCat).ToList();
				WardrobeTarget wardrobeTarget = source.FirstOrDefault((WardrobeTarget t) => HostilePrimeRoleKeys.Contains(t.Key)) ?? source.FirstOrDefault();
				if (wardrobeTarget != null)
				{
					activeSlotKey = wardrobeTarget.Key;
					PreviewEnemyTargetOnStage(wardrobeTarget);
				}
				SyncHostileFactionBladeVisuals(instant: false);
				RefreshTopGantryState();
				RebuildHostileL1GridContent(keepScroll: false);
			}
		});
	}

	private void SyncHostileFactionBladeVisuals(bool instant)
	{
		int num = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
		float num2 = 42f;
		for (int i = 0; i < hostileBlades.Count; i++)
		{
			HostileFactionBladeRuntime hostileFactionBladeRuntime = hostileBlades[i];
			bool flag = hostileFactionBladeRuntime.CategoryIndex == num;
			float num3 = (flag ? 214f : 174f);
			hostileFactionBladeRuntime.TargetX = num2;
			hostileFactionBladeRuntime.TargetY = (flag ? 4f : hostileFactionBladeRuntime.BaseStaggerY);
			if (instant)
			{
				hostileFactionBladeRuntime.CurX = hostileFactionBladeRuntime.TargetX;
				hostileFactionBladeRuntime.CurY = hostileFactionBladeRuntime.TargetY;
				hostileFactionBladeRuntime.Root.anchoredPosition = new Vector2(hostileFactionBladeRuntime.CurX, 0f - hostileFactionBladeRuntime.CurY);
			}
			hostileFactionBladeRuntime.Root.sizeDelta = new Vector2(num3, 54f);
			if (hostileFactionBladeRuntime.ActiveRaw != null)
			{
				hostileFactionBladeRuntime.ActiveRaw.color = (flag ? Color.white : Color.clear);
			}
			if (hostileFactionBladeRuntime.IdleRaw != null)
			{
				hostileFactionBladeRuntime.IdleRaw.color = (flag ? Color.clear : new Color(0.68f, 0.71f, 0.77f, 1f));
			}
			if (hostileFactionBladeRuntime.UnderGlow != null)
			{
				hostileFactionBladeRuntime.UnderGlow.color = (flag ? new Color(0.96f, 0.25f, 0.37f, 0.88f) : Color.clear);
			}
			if (hostileFactionBladeRuntime.IconRaw != null)
			{
				hostileFactionBladeRuntime.IconRaw.rectTransform.anchoredPosition = new Vector2(flag ? 22f : 17f, flag ? (-14f) : (-16f));
				hostileFactionBladeRuntime.IconRaw.rectTransform.sizeDelta = (flag ? new Vector2(24f, 24f) : new Vector2(19f, 19f));
				hostileFactionBladeRuntime.IconRaw.color = (flag ? Color.white : new Color(0.78f, 0.82f, 0.88f, 0.75f));
			}
			if (hostileFactionBladeRuntime.NameText != null)
			{
				hostileFactionBladeRuntime.NameText.rectTransform.anchoredPosition = new Vector2(flag ? 68f : 54f, flag ? (-7f) : (-15f));
				hostileFactionBladeRuntime.NameText.rectTransform.sizeDelta = new Vector2(flag ? 134f : 90f, 24f);
				hostileFactionBladeRuntime.NameText.fontSize = (flag ? 14 : 12);
				hostileFactionBladeRuntime.NameText.color = (flag ? LockerDraw.C(17, 21, 32) : LockerDraw.C(203, 213, 225));
			}
			if (hostileFactionBladeRuntime.CountText != null)
			{
				hostileFactionBladeRuntime.CountText.gameObject.SetActive(!flag);
			}
			if (hostileFactionBladeRuntime.SubActiveText != null)
			{
				hostileFactionBladeRuntime.SubActiveText.gameObject.SetActive(flag);
			}
			if (flag)
			{
				hostileFactionBladeRuntime.Root.SetAsLastSibling();
			}
			num2 += num3 + 8f;
		}
		string themeName = ((num < EnemyCategoryIcons.Length) ? EnemyCategoryIcons[num] : "Img_CampLogo_Paradeus");
		if (hostileL1HoloCrest != null)
		{
			hostileL1HoloCrest.texture = ThemeTexture(themeName) ?? ThemeTexture("Img_CampLogo_Paradeus");
		}
		if (hostileL1WatermarkSecText != null)
		{
			string cName = WardrobeAssignments.EnemyCategories[num];
			int num4 = plugin.Assignments.EnemyTargets.Count((WardrobeTarget t) => t.Category == cName);
			string text = ((num < HostileSectorHeaders.Length) ? HostileSectorHeaders[num].Code : "SEC-01");
			hostileL1WatermarkSecText.text = text + " // NODES: " + num4 + " / 68";
		}
	}

	internal void RebuildHostileL1GridInPlace()
	{
		if (boardScroll?.Content != null)
		{
			SyncHostileL1CardsInPlace();
		}
	}

	private void RebuildHostileL1GridContent(bool keepScroll)
	{
		if (boardScroll?.Content == null)
		{
			return;
		}
		float value = (keepScroll ? boardScroll.Content.anchoredPosition.y : 0f);
		LockerDraw.Clear(boardScroll.Content);
		hostileL1Cards.Clear();
		int num = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
		string activeCat = WardrobeAssignments.EnemyCategories[num];
		(string, string, string, string, string) tuple = ((num < HostileSectorHeaders.Length) ? HostileSectorHeaders[num] : HostileSectorHeaders[0]);
		List<WardrobeTarget> list = plugin.Assignments.EnemyTargets.Where((WardrobeTarget t) => t.Category == activeCat).ToList();
		List<WardrobeTarget> list2 = list.Where((WardrobeTarget t) => HostilePrimeRoleKeys.Contains(t.Key)).ToList();
		List<WardrobeTarget> list3 = list.Where((WardrobeTarget t) => !HostilePrimeRoleKeys.Contains(t.Key)).ToList();
		if (list2.Count == 0 && list3.Count > 0)
		{
			list2 = list3.Take(Mathf.Min(3, list3.Count)).ToList();
			list3 = list3.Skip(list2.Count).ToList();
		}
		float num2 = 2f;
		BuildRackLaserSectionHeader(boardScroll.Content, 0f, num2, 1102f, tuple.Item2, tuple.Item3, list2.Count.ToString("00") + " CORE", subordinate: false, showSyncTelemetry: true);
		num2 += 34f;
		bool flag = list2.Count == 2;
		int num3 = (flag ? 2 : 3);
		float num4 = (flag ? 544f : 358f);
		for (int num5 = 0; num5 < list2.Count; num5++)
		{
			WardrobeTarget target = list2[num5];
			int num6 = num5 / num3;
			float x = (float)(num5 % num3) * (num4 + 14f);
			float y = num2 + (float)num6 * 162f;
			BuildPrimeCloudBlade(boardScroll.Content, x, y, num4, 150f, flag, num5 + 1, target);
		}
		if (!flag && list2.Count % 3 != 0)
		{
			int num7 = 3 - list2.Count % 3;
			int overrideCnt = list.Count((WardrobeTarget t) => plugin.Assignments.GetEnemyMode(t.Key) != EnemyAssignmentMode.Default);
			for (int num8 = 0; num8 < num7; num8++)
			{
				int num9 = list2.Count + num8;
				int num10 = num9 / 3;
				float x2 = (float)(num9 % 3) * (num4 + 14f);
				float y2 = num2 + (float)num10 * 162f;
				BuildUnpopulatedPcieStandbySocket(boardScroll.Content, x2, y2, num4, 150f, num9 + 1, overrideCnt, list.Count);
			}
		}
		int num11 = Mathf.CeilToInt((float)list2.Count / (float)num3);
		num2 += (float)num11 * 150f + (float)Mathf.Max(0, num11 - 1) * 12f + 20f;
		if (list3.Count > 0)
		{
			BuildRackLaserSectionHeader(boardScroll.Content, 0f, num2, 1102f, tuple.Item4, tuple.Item5, list3.Count.ToString("00") + " · 1U ARRAY", subordinate: true, showSyncTelemetry: false);
			num2 += 32f;
			int num12 = Mathf.CeilToInt((float)list3.Count / 3f);
			float num13 = 22f + (float)num12 * 64f + (float)Mathf.Max(0, num12 - 1) * 9f;
			RectTransform rectTransform = LockerDraw.Chamfer(boardScroll.Content, "SubRackChassis", 0f, num2, 1102f, num13, LockerDraw.C(10, 14, 22, 165), LockerDraw.C(7, 10, 16, 200), LockerDraw.C(148, 163, 184, 34), 4f, 4f).rectTransform;
			LockerDraw.Image(rectTransform, "CyanLeftEdge", 0f, 4f, 2f, num13 - 8f, new Color(0.22f, 0.74f, 0.97f, 0.34f));
			for (int num14 = 0; num14 < list3.Count; num14++)
			{
				int num15 = num14 / 3;
				int num16 = num14 % 3;
				float x3 = 10f + (float)num16 * 364f;
				float y3 = 11f + (float)num15 * 73f;
				BuildSubordinate1USlot(rectTransform, x3, y3, 354f, 64f, num14 + 1, list3[num14]);
			}
			num2 += num13 + 10f;
		}
		boardScroll.SetHeight(num2 + 8f);
		if (keepScroll)
		{
			boardScroll.Content.anchoredPosition = new Vector2(0f, Mathf.Clamp(value, 0f, Mathf.Max(0f, num2 + 8f - boardScroll.Height)));
		}
		else
		{
			boardScroll.Top();
		}
		SyncHostileL1CardsInPlace();
	}

	private void BuildRackLaserSectionHeader(RectTransform parent, float x, float y, float w, string title, string enCode, string rightBadge, bool subordinate, bool showSyncTelemetry)
	{
		RectTransform parent2 = LockerDraw.Box(parent, "RackLaserHdr_" + title, x, y, w, 24f);
		Color color = (subordinate ? LockerDraw.C(56, 189, 248) : LockerDraw.C(251, 113, 133));
		RectTransform rectTransform = LockerDraw.Box(parent2, "Pip", 2f, 9f, 6f, 6f);
		rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
		LockerDraw.Image(rectTransform, "Fill", 0f, 0f, 6f, 6f, color);
		float num = 16f;
		float num2 = EstimateTextWidth(title, subordinate ? 12 : 13) + 12f;
		V5Label(parent2, "Title", title, num, 0f, num2, 24f, subordinate ? 12 : 13, subordinate ? LockerDraw.C(203, 213, 225) : LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		float num3 = num + num2 + 6f;
		float num4 = EstimateTextWidth(enCode, 10) + 20f;
		V5Label(parent2, "En", enCode, num3, 1f, num4, 22f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, bold: true, tech: true);
		float num5 = Mathf.Max(78f, EstimateTextWidth(rightBadge, 10) + 18f);
		RectTransform rectTransform2 = LockerDraw.Chamfer(parent2, "CntBadge", w - num5, 2f, num5, 20f, LockerDraw.C(15, 23, 42, 195), LockerDraw.C(11, 17, 30, 215), LockerDraw.C(148, 163, 184, 58), 2f, 2f).rectTransform;
		V5Label(rectTransform2, "Cnt", rightBadge, 4f, 0f, num5 - 8f, 20f, 10, LockerDraw.C(226, 232, 240), TextAnchor.MiddleCenter, bold: true, tech: true);
		float num6 = w - num5 - 12f;
		if (showSyncTelemetry)
		{
			V5Label(parent2, "SyncTel", "▮▮▮▮▯ MIND-CLOUD READY", num6 - 156f, 1f, 150f, 22f, 10, new Color(0.49f, 0.83f, 0.99f, 0.75f), TextAnchor.MiddleRight, bold: true, tech: true);
			num6 -= 168f;
		}
		float num7 = num3 + num4 + 8f;
		if (num6 > num7 + 16f)
		{
			LockerDraw.Image(parent2, "LaserRule", num7, 11.5f, num6 - num7, 1f, subordinate ? new Color(0.22f, 0.74f, 0.97f, 0.22f) : new Color(0.96f, 0.25f, 0.37f, 0.32f));
		}
	}

	private void BuildPrimeCloudBlade(RectTransform parent, float x, float y, float w, float h, bool twoCol, int indexOneBased, WardrobeTarget target)
	{
		RectTransform rectTransform = LockerDraw.Box(parent, "PrimeBlade_" + target.Key, x, y, w, h);
		string v5Stem = (twoCol ? "cloud_blade_prime_2col_idle" : "cloud_blade_prime_idle");
		string v5Stem2 = (twoCol ? "cloud_blade_prime_2col_locked" : "cloud_blade_prime_locked");
		RawImage idleBg = V5Raw(rectTransform, "IdleBg", 0f, 0f, w, h, v5Stem, Color.white, raycast: true);
		RawImage lockedBg = V5Raw(rectTransform, "LockedBg", 0f, 0f, w, h, v5Stem2, Color.clear);
		Text ghostIndexText = V5Label(rectTransform, "GhostIdx", indexOneBased.ToString("00"), w - 68f, 26f, 52f, 42f, 34, new Color(0.88f, 0.91f, 0.95f, 0.05f), TextAnchor.MiddleRight, bold: true, tech: true);
		float x2 = Mathf.Round(w * 0.055f);
		float w2 = Mathf.Round(w * (twoCol ? 0.242f : 0.3f));
		float y2 = Mathf.Round(h * 0.065f);
		float num = Mathf.Round(h * 0.845f);
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "PortraitPod", x2, y2, w2, num);
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		WardrobeChoice fallbackChoice = ResolveEnemyPortraitChoiceAlways(target);
		Texture2D texture2D = HostileRoleRepresentativeHead(target.Key, fallbackChoice);
		RawImage portraitRaw = null;
		if (texture2D != null)
		{
			portraitRaw = ContainRaw(rectTransform2, "RoleHead", texture2D, 0f, 2f, w2, num - 2f, Color.white, 1f);
		}
		FormatHostileCardCopy(target, out var cnTitle, out var enCallsign, out var gflCodename);
		float num2 = Mathf.Round(w * (twoCol ? 0.332f : 0.386f));
		float num3 = Mathf.Round(w * 0.958f) - num2;
		string value = (string.IsNullOrEmpty(enCallsign) ? cnTitle : (cnTitle + "  " + enCallsign.ToUpperInvariant()));
		Text text = V5Label(rectTransform, "UnitName", value, num2, 22f, num3 - 82f, 24f, 15, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		FitEnemyTitle(text, 15);
		AddCrispShadow(text, Color.black);
		Text text2 = V5Label(rectTransform, "Codename", gflCodename, num2, 52f, num3 - 6f, 22f, 12, LockerDraw.C(203, 213, 225), TextAnchor.MiddleLeft, bold: true);
		AddCrispShadow(text2, Color.black);
		Text poolMetaText = V5Label(rectTransform, "PoolMeta", "", num2, 108f, num3 - 74f, 20f, 10, LockerDraw.C(124, 141, 166), TextAnchor.MiddleLeft, bold: true);
		Button button = HitButton(rectTransform);
		WardrobeTarget capTarget = target;
		button.onClick.AddListener(delegate
		{
			OnHostileL1CardBodyClicked(capTarget);
		});
		RectTransform rectTransform3 = LockerDraw.Box(rectTransform, "InspectCueBtn", num2 + num3 - 74f, 104f, 74f, 26f);
		Image image = rectTransform3.gameObject.AddComponent<Image>();
		image.color = new Color(1f, 1f, 1f, 0.002f);
		image.raycastTarget = true;
		Text inspectCueText = V5Label(rectTransform3, "CueTxt", "云档 ▸", 0f, 0f, 72f, 26f, 11, LockerDraw.C(148, 163, 184), TextAnchor.MiddleRight, bold: true);
		LockerButton lockerButton = rectTransform3.gameObject.AddComponent<LockerButton>();
		lockerButton.targetGraphic = image;
		LockerDraw.Style(lockerButton, Color.white);
		lockerButton.onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.76f);
			OpenHostileL2Screen(capTarget);
		});
		RectTransform rectTransform4 = LockerDraw.Box(rectTransform, "ProtoQuickChip", num2 + num3 - 78f, 21f, 78f, 22f);
		Image image2 = LockerDraw.Image(rectTransform4, "Bg", 0f, 0f, 78f, 22f, Color.clear);
		image2.raycastTarget = true;
		Text protoBadgeText = V5Label(rectTransform4, "Txt", ExiliumLanguage.Choice("· 默认","· Default"), 2f, 0f, 74f, 22f, 10, LockerDraw.C(111, 128, 153), TextAnchor.MiddleRight, bold: true);
		HostileL1CardRuntime node = new HostileL1CardRuntime
		{
			Target = target,
			IsPrime = true,
			Root = rectTransform,
			IdleBg = idleBg,
			LockedBg = lockedBg,
			PortraitRaw = portraitRaw,
			GhostIndexText = ghostIndexText,
			UnitNameText = text,
			CodenameOrPoolText = text2,
			CuePair = new TextInspectCuePair
			{
				PoolMetaText = poolMetaText,
				InspectCueText = inspectCueText
			},
			ProtoBadgeBg = image2,
			ProtoBadgeText = protoBadgeText
		};
		hostileL1Cards.Add(node);
		LockerButton lockerButton2 = rectTransform4.gameObject.AddComponent<LockerButton>();
		lockerButton2.targetGraphic = image2;
		LockerDraw.Style(lockerButton2, Color.white);
		lockerButton2.onClick.AddListener(delegate
		{
			CycleSingleHostileRoleQuickMode(node);
		});
	}

	private void BuildUnpopulatedPcieStandbySocket(RectTransform parent, float x, float y, float w, float h, int bayNum, int overrideCnt, int totalCnt)
	{
		RectTransform rectTransform = LockerDraw.Chamfer(parent, "UnpopulatedRackSocket_" + bayNum, x, y, w, h, LockerDraw.C(8, 11, 18, 168), LockerDraw.C(5, 7, 12, 204), LockerDraw.C(148, 163, 184, 38), 10f, 10f).rectTransform;
		RectTransform rectTransform2 = LockerDraw.Chamfer(rectTransform, "PcieBus", 14f, 24f, 8f, h - 48f, LockerDraw.C(36, 30, 18, 180), LockerDraw.C(14, 16, 24, 210), LockerDraw.C(212, 174, 104, 72), 2f, 2f).rectTransform;
		for (int i = 0; i < 8; i++)
		{
			LockerDraw.Image(rectTransform2, "Pin_" + i, 1f, 6f + (float)i * 11f, 6f, 2f, new Color(0.83f, 0.68f, 0.41f, 0.36f));
		}
		V5Label(rectTransform, "HdrL", "BAY-0" + bayNum + " // UNPOPULATED RACK SOCKET", 32f, 14f, w - 110f, 18f, 10, new Color(0.58f, 0.64f, 0.72f, 0.45f), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(rectTransform, "HdrR", "IDLE · 28°C", w - 82f, 14f, 66f, 18f, 10, new Color(0.22f, 0.74f, 0.97f, 0.58f), TextAnchor.MiddleRight, bold: true, tech: true);
		float[] array = new float[10] { 10f, 22f, 14f, 26f, 18f, 9f, 20f, 12f, 24f, 15f };
		for (int j = 0; j < array.Length; j++)
		{
			LockerDraw.Image(rectTransform, "Wave_" + j, 34f + (float)j * 6f, 84f - array[j], 3f, array[j], new Color(0.22f, 0.74f, 0.97f, 0.42f));
		}
		V5Label(rectTransform, "MidCn", ExiliumLanguage.Choice("云机房热插拔预留母座","Spare slot"), 106f, 52f, w - 122f, 20f, 11, new Color(0.58f, 0.64f, 0.72f, 0.5f), TextAnchor.MiddleLeft, bold: true);
		V5Label(rectTransform, "MidEn", "PCIe GEN5 OPTICAL BACKPLANE // READY", 106f, 72f, w - 122f, 16f, 9, new Color(0.39f, 0.45f, 0.55f, 0.55f), TextAnchor.MiddleLeft, bold: true, tech: true);
		LockerDraw.Image(rectTransform, "FootRule", 32f, h - 34f, w - 48f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.1f));
		V5Label(rectTransform, "FootL", ExiliumLanguage.Choice("战区链路延迟 0.4ms","Link latency 0.4 ms"), 32f, h - 28f, 130f, 18f, 10, new Color(0.39f, 0.45f, 0.55f, 0.58f), TextAnchor.MiddleLeft, bold: true);
		V5Label(rectTransform, "FootR", ExiliumLanguage.Choice("异常覆写：","Overrides: ") + overrideCnt + " / " + totalCnt + ExiliumLanguage.Choice(" 编组"," groups"), w - 168f, h - 28f, 152f, 18f, 10, new Color(0.98f, 0.75f, 0.14f, 0.72f), TextAnchor.MiddleRight, bold: true);
	}

	private void BuildSubordinate1USlot(RectTransform parent, float x, float y, float w, float h, int uIdx, WardrobeTarget target)
	{
		RectTransform rectTransform = LockerDraw.Box(parent, "Sub1USlot_" + target.Key, x, y, w, h);
		RawImage idleBg = V5Raw(rectTransform, "Slot1UBg", 0f, 0f, w, h, "cloud_1u_slot_idle", Color.white, raycast: true);
		Image exceptionFiberBar = LockerDraw.Image(rectTransform, "ExceptionFiber", 4f, 12f, 2.5f, h - 24f, Color.clear);
		RectTransform rectTransform2 = LockerDraw.Box(LockerDraw.Chamfer(rectTransform, "AvWell", 20f, 10f, 44f, 44f, LockerDraw.C(7, 10, 16), LockerDraw.C(7, 10, 16), LockerDraw.C(148, 163, 184, 52), 4f, 4f).rectTransform, "Mask", 1f, 1f, 42f, 42f);
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		WardrobeChoice fallbackChoice = ResolveEnemyPortraitChoiceAlways(target);
		Texture2D texture2D = HostileRoleRepresentativeHead(target.Key, fallbackChoice);
		RawImage portraitRaw = null;
		if (texture2D != null)
		{
			portraitRaw = ContainRaw(rectTransform2, "Head", texture2D, 0f, 1f, 42f, 41f, Color.white, 1f);
		}
		FormatHostileCardCopy(target, out var cnTitle, out var _, out var gflCodename);
		V5Label(rectTransform, "UCode", "U" + uIdx.ToString("00"), 72f, 11f, 28f, 20f, 10, new Color(0.39f, 0.45f, 0.55f, 0.72f), TextAnchor.MiddleLeft, bold: true, tech: true);
		Text text = V5Label(rectTransform, "Name", cnTitle, 100f, 10f, w - 172f, 22f, 13, LockerDraw.C(220, 228, 240), TextAnchor.MiddleLeft, bold: true);
		FitEnemyTitle(text, 13);
		Text codenameOrPoolText = V5Label(rectTransform, "PoolSub", gflCodename, 72f, 33f, w - 144f, 20f, 10, LockerDraw.C(108, 124, 148));
		Button button = HitButton(rectTransform);
		WardrobeTarget capTarget = target;
		button.onClick.AddListener(delegate
		{
			OnHostileL1CardBodyClicked(capTarget);
		});
		RectTransform rectTransform3 = LockerDraw.Box(rectTransform, "ProtoChip", w - 66f, 21f, 56f, 22f);
		Image image = LockerDraw.Image(rectTransform3, "Bg", 0f, 0f, 56f, 22f, Color.clear);
		image.raycastTarget = true;
		Text protoBadgeText = V5Label(rectTransform3, "Txt", ExiliumLanguage.Choice("· 默认","· Default"), 2f, 0f, 52f, 22f, 10, LockerDraw.C(111, 128, 153), TextAnchor.MiddleRight, bold: true);
		HostileL1CardRuntime node = new HostileL1CardRuntime
		{
			Target = target,
			IsPrime = false,
			Root = rectTransform,
			IdleBg = idleBg,
			ExceptionFiberBar = exceptionFiberBar,
			PortraitRaw = portraitRaw,
			UnitNameText = text,
			CodenameOrPoolText = codenameOrPoolText,
			ProtoBadgeBg = image,
			ProtoBadgeText = protoBadgeText
		};
		hostileL1Cards.Add(node);
		LockerButton lockerButton = rectTransform3.gameObject.AddComponent<LockerButton>();
		lockerButton.targetGraphic = image;
		LockerDraw.Style(lockerButton, Color.white);
		lockerButton.onClick.AddListener(delegate
		{
			CycleSingleHostileRoleQuickMode(node);
		});
	}

	private void OnHostileL1CardBodyClicked(WardrobeTarget target)
	{
		if (target != null)
		{
			if (string.Equals(activeSlotKey, target.Key, StringComparison.Ordinal))
			{
				PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.78f);
				OpenHostileL2Screen(target);
				return;
			}
			PlayUiSfx(ElmoSfx.PickerTick, 0.7f);
			activeSlotKey = target.Key;
			PreviewEnemyTargetOnStage(target);
			SyncHostileL1CardsInPlace();
			RefreshTopGantryState();
			EnqueueSystemToast(ExiliumLanguage.Choice("3D 视窗锁定","Preview locked"), ExiliumLanguage.Choice("左侧视窗已同步预览【","Previewing [") + target.Name + ExiliumLanguage.Choice("】","]"), ExiliumLanguage.Choice("再次点击卡片或点【云档 ▸】打开插卡主机","Click again or select Files to edit."), "hostile");
		}
	}

	private void CycleSingleHostileRoleQuickMode(HostileL1CardRuntime node)
	{
		if (node?.Target == null)
		{
			return;
		}
		PlayUiSfx(ElmoSfx.MainframeCartInsert, 0.68f, 1.06f);
		EnemyAssignmentMode enemyAssignmentMode;
		switch (plugin.Assignments.GetEnemyMode(node.Target.Key))
		{
		case EnemyAssignmentMode.Default:
			plugin.Assignments.Assign(node.Target.Key, "$original");
			enemyAssignmentMode = EnemyAssignmentMode.Original;
			break;
		case EnemyAssignmentMode.Original:
		{
			string[] customPool = plugin.Assignments.GetCustomPool(node.Target.Key);
			if (customPool.Length != 0)
			{
				plugin.Assignments.AssignPool(node.Target.Key, customPool);
			}
			else
			{
				WardrobeCharacter wardrobeCharacter = plugin.Catalog.PlayableCharacters.FirstOrDefault((WardrobeCharacter c) => c != null && !c.selfOnly && c.skins != null && c.skins.Length != 0);
				WardrobeChoice wardrobeChoice = ((wardrobeCharacter != null) ? FirstVariantChoice(wardrobeCharacter, wardrobeCharacter.skins[0]) : null);
				if (wardrobeChoice != null)
				{
					plugin.Assignments.Assign(node.Target.Key, plugin.Assignments.CoerceEnemyMaskedVariant(wardrobeChoice.Id));
				}
			}
			enemyAssignmentMode = plugin.Assignments.GetEnemyMode(node.Target.Key);
			break;
		}
		default:
			plugin.Assignments.Assign(node.Target.Key, "$default");
			enemyAssignmentMode = EnemyAssignmentMode.Default;
			break;
		}
		activeSlotKey = node.Target.Key;
		PreviewEnemyTargetOnStage(node.Target);
		SyncHostileL1CardsInPlace();
		RefreshTopGantryState();
		EnqueueSystemToast(ExiliumLanguage.Choice("协议快切","Quick swap"), "【" + node.Target.Name + "】→ " + enemyAssignmentMode switch
		{
			EnemyAssignmentMode.Custom => ExiliumLanguage.Choice("心智投影幻化","Doll override"),
			EnemyAssignmentMode.Original => ExiliumLanguage.Choice("塔科夫原版外观","Original EFT look"),
			_ => ExiliumLanguage.Choice("少前默认覆写","GFL2 default"),
		}, "", (enemyAssignmentMode == EnemyAssignmentMode.Original) ? "muted" : "hostile");
	}

	private void SyncHostileL1CardsInPlace()
	{
		for (int i = 0; i < hostileL1Cards.Count; i++)
		{
			SyncSingleHostileL1Card(hostileL1Cards[i]);
		}
	}

	private void SyncSingleHostileL1Card(HostileL1CardRuntime n)
	{
		if (n?.Target == null)
		{
			return;
		}
		EnemyAssignmentMode enemyMode = plugin.Assignments.GetEnemyMode(n.Target.Key);
		bool flag = enemyMode == EnemyAssignmentMode.Original;
		bool flag2 = enemyMode == EnemyAssignmentMode.Custom;
		bool flag3 = string.Equals(activeSlotKey, n.Target.Key, StringComparison.Ordinal);
		int num = plugin.Assignments.GetDefaultPool(n.Target.Key).Length;
		if (n.PortraitRaw != null)
		{
			n.PortraitRaw.color = (flag ? new Color(0.58f, 0.62f, 0.68f, 0.85f) : Color.white);
		}
		if (n.ProtoBadgeBg != null && n.ProtoBadgeText != null)
		{
			if (flag2)
			{
				n.ProtoBadgeBg.color = new Color(0.57f, 0.25f, 0.05f, 0.55f);
				n.ProtoBadgeText.text = (n.IsPrime ? ExiliumLanguage.Choice("✦ 心智幻化","✦ Custom") : ExiliumLanguage.Choice("✦ 幻化","✦ Mod"));
				n.ProtoBadgeText.color = LockerDraw.C(254, 243, 199);
				n.ProtoBadgeText.alignment = TextAnchor.MiddleCenter;
			}
			else if (flag)
			{
				n.ProtoBadgeBg.color = new Color(0.05f, 0.29f, 0.43f, 0.55f);
				n.ProtoBadgeText.text = (n.IsPrime ? ExiliumLanguage.Choice("○ 原版外观","○ Original") : ExiliumLanguage.Choice("○ 原版","○ EFT"));
				n.ProtoBadgeText.color = LockerDraw.C(224, 242, 254);
				n.ProtoBadgeText.alignment = TextAnchor.MiddleCenter;
			}
			else
			{
				n.ProtoBadgeBg.color = new Color(1f, 1f, 1f, 0.002f);
				n.ProtoBadgeText.text = ExiliumLanguage.Choice("· 默认","· Default");
				n.ProtoBadgeText.color = LockerDraw.C(111, 128, 153);
				n.ProtoBadgeText.alignment = TextAnchor.MiddleRight;
			}
		}
		if (n.IsPrime)
		{
			if (n.LockedBg != null)
			{
				n.LockedBg.color = (flag3 ? Color.white : Color.clear);
			}
			if (n.IdleBg != null)
			{
				n.IdleBg.color = (flag3 ? Color.clear : Color.white);
			}
			if (n.GhostIndexText != null)
			{
				n.GhostIndexText.color = (flag3 ? new Color(0.98f, 0.44f, 0.52f, 0.09f) : new Color(0.88f, 0.91f, 0.95f, 0.045f));
			}
			if (n.CodenameOrPoolText != null)
			{
				n.CodenameOrPoolText.color = (flag ? LockerDraw.C(124, 140, 163) : (flag3 ? LockerDraw.C(254, 205, 211) : LockerDraw.C(203, 213, 225)));
			}
			if (n.CuePair?.PoolMetaText != null)
			{
				n.CuePair.PoolMetaText.text = (flag2 ? ExiliumLanguage.Choice("✦ 已覆写：战术人形心智幻化投影","✦ Doll override active") : (flag ? ExiliumLanguage.Choice("○ 已旁路：还原封锁区塔科夫原版","○ EFT defaults") : ((num > 1) ? (num + ExiliumLanguage.Choice(" 款少前差分素体"," GFL2 variants")) : ((n.Target.Name == "Cultist Priest") ? n.Target.Key.Substring(5) : ExiliumLanguage.Choice("独立首领 · 专属声纹信道","Boss voice")))));
				n.CuePair.PoolMetaText.color = (flag2 ? LockerDraw.C(252, 211, 77) : (flag ? LockerDraw.C(125, 211, 252) : LockerDraw.C(124, 141, 166)));
			}
			if (n.CuePair?.InspectCueText != null)
			{
				n.CuePair.InspectCueText.text = (flag3 ? ExiliumLanguage.Choice("● 预览 · 云档 ▸","● Preview ▸") : "云档 ▸");
				n.CuePair.InspectCueText.color = (flag3 ? LockerDraw.C(253, 164, 175) : LockerDraw.C(148, 163, 184));
			}
		}
		else
		{
			if (n.ExceptionFiberBar != null)
			{
				n.ExceptionFiberBar.color = (flag3 ? LockerDraw.C(244, 63, 94) : (flag2 ? LockerDraw.C(251, 191, 36) : (flag ? LockerDraw.C(56, 189, 248) : Color.clear)));
			}
			if (n.UnitNameText != null)
			{
				n.UnitNameText.color = (flag ? LockerDraw.C(148, 163, 184) : LockerDraw.C(220, 228, 240));
			}
			if (n.CodenameOrPoolText != null)
			{
				FormatHostileCardCopy(n.Target, out var _, out var _, out var gflCodename);
				n.CodenameOrPoolText.text = (flag2 ? ExiliumLanguage.Choice("✦ 已启用心智投影幻化","✦ Custom Doll") : (flag ? ExiliumLanguage.Choice("○ 还原封锁区塔科夫原版","○ EFT default") : ((n.Target.Name == "Infected") ? (n.Target.Key.Substring(5) + "  ·  " + gflCodename) : gflCodename)));
				n.CodenameOrPoolText.color = (flag2 ? LockerDraw.C(251, 191, 36) : (flag ? LockerDraw.C(125, 211, 252) : LockerDraw.C(108, 124, 148)));
			}
		}
	}

	internal void OpenHostileL2Screen(WardrobeTarget target)
	{
		if (target == null)
		{
			return;
		}
		StopVoiceAudition();
		activeSlotKey = target.Key;
		hl2TargetKey = target.Key;
		hl2SliceIdx = 0;
		hl2SlicePageOffset = 0;
		hl2VoiceCat = "all";
		hl2JustSaved = false;
		hl2MimicOverlayOpen = false;
		hl2CommittedMode = plugin.Assignments.GetEnemyMode(target.Key);
		hl2CommittedPool = plugin.Assignments.GetCustomPool(target.Key).ToList();
		if (hl2CommittedPool.Count == 0)
		{
			WardrobeCharacter wardrobeCharacter = plugin.Catalog.PlayableCharacters.FirstOrDefault((WardrobeCharacter c) => c != null && !c.selfOnly && c.skins != null && c.skins.Length != 0);
			WardrobeChoice wardrobeChoice = ((wardrobeCharacter != null) ? FirstVariantChoice(wardrobeCharacter, wardrobeCharacter.skins[0]) : null);
			hl2DraftPool = ((wardrobeChoice != null) ? new List<string> { plugin.Assignments.CoerceEnemyMaskedVariant(wardrobeChoice.Id) } : new List<string>());
		}
		else
		{
			hl2DraftPool = new List<string>(hl2CommittedPool);
		}
		hl2DraftMode = hl2CommittedMode;
		hl2MimicMultiMode = target.AllowCustomPool && hl2DraftPool.Count > 1;
		hl2MimicFocusCharId = ((hl2DraftPool.Count <= 0) ? "" : (plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0])?.Character?.id ?? ""));
		screenState = RefitScreen.L2_EnemyVoice;
		PlayUiSfx(ElmoSfx.MainframeCartInsert);
		SyncHostileL2StagePreview(target);
		RenderCurrentScreen(keepScroll: false, animatePane: true, 18f, 0f);
	}

	internal bool IsHostileL2Dirty()
	{
		if (screenState != RefitScreen.L2_EnemyVoice && screenState != RefitScreen.L3_EnemyMimicry)
		{
			return false;
		}
		if (hl2DraftMode != hl2CommittedMode)
		{
			return true;
		}
		if (hl2DraftMode == EnemyAssignmentMode.Custom)
		{
			if (hl2DraftPool.Count != hl2CommittedPool.Count)
			{
				return true;
			}
			for (int i = 0; i < hl2DraftPool.Count; i++)
			{
				if (!string.Equals(hl2DraftPool[i], hl2CommittedPool[i], StringComparison.Ordinal))
				{
					return true;
				}
			}
		}
		return false;
	}

	internal void RevertHostileL2Draft()
	{
		hl2DraftMode = hl2CommittedMode;
		hl2DraftPool = new List<string>(hl2CommittedPool);
		hl2MimicOverlayOpen = false;
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(hl2TargetKey);
		if (wardrobeTarget != null)
		{
			SyncHostileL2StagePreview(wardrobeTarget);
		}
	}

	internal void CommitHostileL2Draft(bool silentToast)
	{
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(hl2TargetKey);
		if (wardrobeTarget == null)
		{
			return;
		}
		PlayUiSfx(ElmoSfx.DispatchConfirm, 0.8f);
		if (hl2DraftMode == EnemyAssignmentMode.Original)
		{
			plugin.Assignments.Assign(wardrobeTarget.Key, "$original");
			hl2CommittedPool.Clear();
		}
		else if (hl2DraftMode == EnemyAssignmentMode.Default)
		{
			plugin.Assignments.Assign(wardrobeTarget.Key, "$default");
			hl2CommittedPool.Clear();
		}
		else
		{
			List<string> list = (from id in hl2DraftPool
				where !string.IsNullOrEmpty(id)
				select plugin.Assignments.CoerceEnemyMaskedVariant(id)).Distinct(StringComparer.Ordinal).ToList();
			if (list.Count == 0)
			{
				plugin.Assignments.Assign(wardrobeTarget.Key, "$default");
				hl2DraftMode = EnemyAssignmentMode.Default;
				hl2CommittedPool.Clear();
			}
			else if (wardrobeTarget.AllowCustomPool && list.Count > 1)
			{
				plugin.Assignments.AssignPool(wardrobeTarget.Key, list);
				hl2DraftPool = list;
				hl2CommittedPool = new List<string>(list);
			}
			else
			{
				plugin.Assignments.Assign(wardrobeTarget.Key, list[0]);
				hl2DraftPool = new List<string> { list[0] };
				hl2CommittedPool = new List<string>(hl2DraftPool);
			}
		}
		hl2CommittedMode = hl2DraftMode;
		hl2JustSaved = true;
		SyncHostileL2StagePreview(wardrobeTarget);
		RebuildHostileL2MainframeSection(wardrobeTarget, animateInsert: false);
		RefreshTopGantryState();
		if (!silentToast)
		{
			string text = ((hl2DraftMode == EnemyAssignmentMode.Original) ? ExiliumLanguage.Choice("BYP-02 · 封锁区原版旁路卡","BYP-02 · EFT") : ((hl2DraftMode == EnemyAssignmentMode.Custom) ? ExiliumLanguage.Choice("MIM-03 · 心智投影幻化卡","MIM-03 · Custom") : ExiliumLanguage.Choice("ROM-01 · 少前默认档案卡","ROM-01 · GFL2")));
			EnqueueSystemToast(ExiliumLanguage.Choice("卡带已锁入主机","Cartridge locked"), wardrobeTarget.Name + " → " + text, ExiliumLanguage.Choice("右上按钮已转为【✦ 归档生效】，再按返回云机房一级","Select Apply at the top right to return."), "ok");
		}
	}

	internal void HandleHostileL2Socket2Click()
	{
		if (IsHostileL2Dirty())
		{
			CommitHostileL2Draft(silentToast: false);
		}
		else
		{
			ReturnToHostileL1();
		}
	}

	internal void CloseHostileMimicryOverlay()
	{
		ResetDollSearch();
		PlayUiSfx(ElmoSfx.MainframeCartInsert);
		hl2MimicOverlayOpen = false;
		if (hl2MimicOverlayRoot != null)
		{
			hl2MimicOverlayRoot.gameObject.SetActive(value: false);
		}
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(hl2TargetKey);
		if (wardrobeTarget != null)
		{
			RebuildHostileL2MainframeSection(wardrobeTarget, animateInsert: true);
			RebuildHostileL2VoiceRail(wardrobeTarget);
		}
		RefreshTopGantryState();
	}

	private void SyncHostileL2StagePreview(WardrobeTarget target)
	{
		if (target == null)
		{
			return;
		}
		if (hl2DraftMode == EnemyAssignmentMode.Original)
		{
			try
			{
				plugin.PreviewVanillaEnemyRole(target.Key);
				return;
			}
			catch
			{
				return;
			}
		}
		if (hl2DraftMode == EnemyAssignmentMode.Custom && hl2DraftPool.Count > 0)
		{
			string id = hl2DraftPool[0];
			if (!string.IsNullOrEmpty(hl2MimicFocusCharId))
			{
				string text = hl2DraftPool.FirstOrDefault((string id2) => plugin.Catalog.FindNonSelfPlayable(id2)?.Character?.id == hl2MimicFocusCharId);
				if (!string.IsNullOrEmpty(text))
				{
					id = text;
				}
			}
			try
			{
				plugin.PreviewWardrobeChoice(plugin.Assignments.CoerceEnemyMaskedVariant(id));
				return;
			}
			catch
			{
				return;
			}
		}
		string[] defaultPool = plugin.Assignments.GetDefaultPool(target.Key);
		if (defaultPool.Length == 0)
		{
			return;
		}
		int num = Mathf.Clamp(hl2SliceIdx, 0, defaultPool.Length - 1);
		try
		{
			plugin.PreviewWardrobeChoice(defaultPool[num]);
		}
		catch
		{
		}
	}

	private List<WardrobeChoice> GetHostileDefaultSlices(WardrobeTarget target)
	{
		List<WardrobeChoice> list = (from id in plugin.Assignments.GetDefaultPool(target.Key)
			select plugin.Catalog.Find(id) into c
			where c != null
			select c).ToList();
		if (list.Count == 0)
		{
			WardrobeChoice wardrobeChoice = ResolveEnemyPortraitChoiceAlways(target);
			if (wardrobeChoice != null)
			{
				list.Add(wardrobeChoice);
			}
		}
		return list;
	}

	private void BuildHostileL2Screen(RectTransform area, bool keepScroll)
	{
		hl2CassetteNodes.Clear();
		onAuditionPlaybackStateChanged = SyncHl2CassettesPlayingVisuals;
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(hl2TargetKey) ?? plugin.Assignments.EnemyTargets.FirstOrDefault();
		if (wardrobeTarget != null)
		{
			hl2TargetKey = wardrobeTarget.Key;
			int num = Mathf.Max(0, Array.IndexOf(WardrobeAssignments.EnemyCategories, wardrobeTarget.Category));
			string themeName = ((num < EnemyCategoryIcons.Length) ? EnemyCategoryIcons[num] : "Img_CampLogo_Paradeus");
			BuildCloudAmbientUnderlay(area, out var crestOut, out var secTextOut);
			if (crestOut != null)
			{
				crestOut.texture = ThemeTexture(themeName) ?? ThemeTexture("Img_CampLogo_Paradeus");
			}
			if (secTextOut != null)
			{
				secTextOut.text = "SEC-0" + (num + 1) + " // MAINFRAME WORKBENCH";
			}
			BuildCloudFiberConduit(area, 24f, 16f, 766f, new string[6] { "01U", "04U", "07U", "10U", "13U", "16U" }, 0, 2);
			RectTransform parent = LockerDraw.Box(area, "Hl2PrimaryWorkbench", 68f, 16f, 746f, 766f);
			hl2SpecimenHost = LockerDraw.Box(parent, "Hl2SpecimenSec", 0f, 0f, 746f, 234f);
			hl2MainframeHost = LockerDraw.Box(parent, "Hl2MainframeSec", 0f, 296f, 746f, 428f);
			LockerDraw.Image(area, "CryoLaserDivider", 828f, 36f, 1f, 708f, new Color(0.58f, 0.64f, 0.72f, 0.14f));
			hl2VoiceRailHost = LockerDraw.Box(area, "Hl2FramelessVoiceRail", 842f, 44f, 340f, 696f);
			hl2MimicOverlayRoot = LockerDraw.Box(area, "Hl2MimicryOverlayHost", 14f, 10f, 1180f, 780f);
			hl2MimicOverlayRoot.gameObject.SetActive(hl2MimicOverlayOpen);
			RebuildHostileL2SpecimenSection(wardrobeTarget);
			RebuildHostileL2MainframeSection(wardrobeTarget, animateInsert: true);
			RebuildHostileL2VoiceRail(wardrobeTarget);
			if (hl2MimicOverlayOpen)
			{
				RebuildHl2MimicryOverlayContent(wardrobeTarget, keepScroll: false);
			}
		}
	}

	private void RebuildHostileL2SpecimenSection(WardrobeTarget target)
	{
		if (!(hl2SpecimenHost == null) && target != null)
		{
			LockerDraw.Clear(hl2SpecimenHost);
			int num = Mathf.Max(0, Array.IndexOf(WardrobeAssignments.EnemyCategories, target.Category));
			string themeName = ((num < EnemyCategoryIcons.Length) ? EnemyCategoryIcons[num] : "Img_CampLogo_Paradeus");
			Texture2D texture2D = ThemeTexture(themeName) ?? ThemeTexture("Img_CampLogo_Paradeus");
			FormatHostileCardCopy(target, out var cnTitle, out var enCallsign, out var gflCodename);
			List<WardrobeChoice> hostileDefaultSlices = GetHostileDefaultSlices(target);
			hl2SliceIdx = Mathf.Clamp(hl2SliceIdx, 0, Mathf.Max(0, hostileDefaultSlices.Count - 1));
			bool num2 = hostileDefaultSlices.Count > 1;
			RectTransform parent = LockerDraw.Box(hl2SpecimenHost, "SpecimenHdr", 0f, 0f, 746f, 24f);
			RectTransform rectTransform = LockerDraw.Box(parent, "Pip", 2f, 9f, 6f, 6f);
			rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
			LockerDraw.Image(rectTransform, "Fill", 0f, 0f, 6f, 6f, LockerDraw.C(251, 113, 133));
			float num3 = 16f;
			if (texture2D != null)
			{
				ContainRaw(parent, "CrumbLogo", texture2D, num3, 3f, 18f, 18f, Color.white);
				num3 += 24f;
			}
			float num4 = EstimateTextWidth(cnTitle, 14) + 12f;
			V5Label(parent, "UnitTitle", cnTitle, num3, 0f, num4, 24f, 14, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
			string text = "CLOUD DOSSIER // SEC-0" + (num + 1) + " · " + ExiliumLanguage.Display(target.SubGroup ?? target.Category);
			float num5 = num3 + num4 + 8f;
			float num6 = EstimateTextWidth(text, 10) + 16f;
			V5Label(parent, "CrumbEn", text, num5, 1f, num6, 22f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, bold: true, tech: true);
			string text2 = (num2 ? (ExiliumLanguage.Choice("个体切片 ","Variant ") + (hl2SliceIdx + 1).ToString("00") + " / " + hostileDefaultSlices.Count.ToString("00")) : ExiliumLanguage.Choice("SOVEREIGN // 独立首领","BOSS // UNIQUE"));
			float num7 = Mathf.Max(118f, EstimateTextWidth(text2, 10) + 18f);
			RectTransform rectTransform2 = LockerDraw.Chamfer(parent, "SliceBadge", 746f - num7, 2f, num7, 20f, LockerDraw.C(15, 23, 42, 195), LockerDraw.C(11, 17, 30, 215), LockerDraw.C(148, 163, 184, 58), 2f, 2f).rectTransform;
			V5Label(rectTransform2, "Txt", text2, 4f, 0f, num7 - 8f, 20f, 10, LockerDraw.C(226, 232, 240), TextAnchor.MiddleCenter, bold: true, tech: true);
			float num8 = num5 + num6 + 6f;
			float num9 = 746f - num7 - 10f;
			if (num9 > num8 + 12f)
			{
				LockerDraw.Image(parent, "LaserRule", num8, 11.5f, num9 - num8, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));
			}
			RectTransform bay = LockerDraw.Box(hl2SpecimenHost, "SpecimenBayBody", 0f, 34f, 746f, 200f);
			if (num2)
			{
				BuildGroupMultiSliceRack(bay, target, hostileDefaultSlices, gflCodename);
			}
			else
			{
				BuildSoloSovereignBlade(bay, target, hostileDefaultSlices.FirstOrDefault(), enCallsign, gflCodename);
			}
		}
	}

	private void BuildGroupMultiSliceRack(RectTransform bay, WardrobeTarget target, List<WardrobeChoice> slices, string gflCodename)
	{
		WardrobeChoice wardrobeChoice = slices[hl2SliceIdx];
		string value = ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(wardrobeChoice));
		string text = (WardrobeAssignments.UseScavRole(target) ? (ExiliumLanguage.Choice("外观 ","Look ") + (hl2SliceIdx + 1).ToString("00")) : target.Name);
		RectTransform parent = LockerDraw.Box(bay, "ActiveSlicePod", 0f, 0f, 366f, 200f);
		V5Raw(parent, "Bg", 0f, 0f, 366f, 200f, "cloud_slice_pod_active", Color.white, raycast: true);
		RectTransform rectTransform = LockerDraw.Box(parent, "ActivePort", 20f, 12f, 127f, 170f);
		rectTransform.gameObject.AddComponent<RectMask2D>();
		Texture2D texture2D = HostileVariantHeadTexture(wardrobeChoice) ?? HostileRoleRepresentativeHead(target.Key, wardrobeChoice);
		if (texture2D != null)
		{
			ContainRaw(rectTransform, "Img", texture2D, 0f, 4f, 127f, 166f, Color.white, 1f);
		}
		float num = 158f;
		float num2 = 192f;
		string text2 = "#" + (hl2SliceIdx + 1).ToString("00");
		V5Label(parent, "Kicker", "SPECIMEN " + text2 + " / " + slices.Count.ToString("00") + ExiliumLanguage.Choice(" · 激活切片"," · Active"), num, 28f, num2, 18f, 10, LockerDraw.C(251, 113, 133), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(parent, "Title", value, num, 50f, num2, 24f, 15, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "Voice", "◆ " + text, num, 78f, num2, 20f, 11, LockerDraw.C(253, 164, 175), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "Sub", target.Key.Substring(5), num, 100f, num2, 18f, 10, LockerDraw.C(148, 163, 184));
		V5Label(parent, "FootL", ExiliumLanguage.Choice("● 3D 视窗与声纹实时联动","● Live model and voice"), num, 156f, 136f, 18f, 10, LockerDraw.C(125, 211, 252), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "FootR", "SLICE " + text2, num + num2 - 58f, 156f, 58f, 18f, 10, LockerDraw.C(125, 211, 252), TextAnchor.MiddleRight, bold: true, tech: true);
		List<int> idleIndices = (from i in Enumerable.Range(0, slices.Count)
			where i != hl2SliceIdx
			select i).ToList();
		if (idleIndices.Count > 5)
		{
			hl2SlicePageOffset = Mathf.Clamp(hl2SlicePageOffset, 0, idleIndices.Count - 5);
			Image image = bay.gameObject.AddComponent<Image>();
			image.color = new Color(1f, 1f, 1f, 0.001f);
			image.raycastTarget = true;
			Gfl2WheelCatcher gfl2WheelCatcher = bay.gameObject.AddComponent<Gfl2WheelCatcher>();
			gfl2WheelCatcher.Cooldown = 0.14f;
			gfl2WheelCatcher.OnStep = delegate(int d)
			{
				hl2SlicePageOffset = Mathf.Clamp(hl2SlicePageOffset + d, 0, idleIndices.Count - 5);
				RebuildHostileL2SpecimenSection(target);
			};
			BuildMiniStepButton(bay, "SlicePrev", 696f, 6f, "‹", hl2SlicePageOffset > 0, delegate
			{
				PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
				hl2SlicePageOffset = Mathf.Max(0, hl2SlicePageOffset - 1);
				RebuildHostileL2SpecimenSection(target);
			});
			BuildMiniStepButton(bay, "SliceNext", 722f, 6f, "›", hl2SlicePageOffset < idleIndices.Count - 5, delegate
			{
				PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
				hl2SlicePageOffset = Mathf.Min(idleIndices.Count - 5, hl2SlicePageOffset + 1);
				RebuildHostileL2SpecimenSection(target);
			});
		}
		else
		{
			hl2SlicePageOffset = 0;
		}
		List<int> list = idleIndices.Skip(hl2SlicePageOffset).Take(5).ToList();
		float num3 = ((list.Count > 1) ? Mathf.Min(9f, (371f - (float)list.Count * 67f) / (float)(list.Count - 1)) : 0f);
		for (int num4 = 0; num4 < list.Count; num4++)
		{
			int num5 = list[num4];
			WardrobeChoice wardrobeChoice2 = slices[num5];
			float x = 375f + (float)num4 * (67f + num3);
			RectTransform rectTransform2 = LockerDraw.Box(bay, "IdleSlice_" + num5, x, 36f, 67f, 164f);
			V5Raw(rectTransform2, "Bg", 0f, 0f, 67f, 164f, "cloud_slice_pod_idle", new Color(0.88f, 0.9f, 0.94f, 1f), raycast: true);
			RectTransform rectTransform3 = LockerDraw.Box(rectTransform2, "Port", 7f, 12f, 53f, 62f);
			rectTransform3.gameObject.AddComponent<RectMask2D>();
			Texture2D texture2D2 = HostileVariantHeadTexture(wardrobeChoice2) ?? HostileRoleRepresentativeHead(target.Key, wardrobeChoice2);
			if (texture2D2 != null)
			{
				ContainRaw(rectTransform3, "Img", texture2D2, 0f, 2f, 53f, 60f, new Color(0.9f, 0.92f, 0.95f, 1f), 1f);
			}
			V5Label(rectTransform2, "Num", "#" + (num5 + 1).ToString("00"), 4f, 84f, 59f, 18f, 11, LockerDraw.C(148, 163, 184), TextAnchor.MiddleCenter, bold: true, tech: true);
			string value2 = ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(wardrobeChoice2));
			Text text3 = V5Label(rectTransform2, "Lbl", value2, 2f, 100f, 63f, 24f, 10, LockerDraw.C(226, 232, 240), TextAnchor.MiddleCenter, bold: true);
			text3.horizontalOverflow = HorizontalWrapMode.Wrap;
			text3.resizeTextForBestFit = true;
			text3.resizeTextMinSize = 8;
			text3.resizeTextMaxSize = 10;
			V5Label(rectTransform2, "Role", ExiliumLanguage.Choice("点击调阅","Inspect"), 3f, 126f, 61f, 16f, 9, LockerDraw.C(100, 116, 139), TextAnchor.MiddleCenter);
			Button button = HitButton(rectTransform2);
			int capIdx = num5;
			button.onClick.AddListener(delegate
			{
				PlayUiSfx(ElmoSfx.CloudSectorSwap);
				StopVoiceAudition();
				hl2SliceIdx = capIdx;
				if (hl2DraftMode == EnemyAssignmentMode.Default)
				{
					SyncHostileL2StagePreview(target);
				}
				RebuildHostileL2SpecimenSection(target);
				RebuildHostileL2VoiceRail(target);
			});
		}
	}

	private void BuildSoloSovereignBlade(RectTransform bay, WardrobeTarget target, WardrobeChoice soloChoice, string enCallsign, string gflCodename)
	{
		RectTransform parent = LockerDraw.Box(bay, "SoloSovereignPod", 0f, 0f, 746f, 200f);
		V5Raw(parent, "SovBg", 0f, 0f, 746f, 200f, "cloud_sovereign_master_blade", Color.white);
		string value = ((!string.IsNullOrEmpty(enCallsign)) ? ("OMEGA // " + enCallsign.ToUpperInvariant()) : "SOVEREIGN // ENTITY");
		V5Label(parent, "GhostCall", value, 420f, 18f, 304f, 44f, 32, new Color(0.98f, 0.44f, 0.52f, 0.068f), TextAnchor.MiddleRight, bold: true, tech: true);
		RectTransform rectTransform = LockerDraw.Box(parent, "SovPort", 19f, 12f, 157f, 171f);
		rectTransform.gameObject.AddComponent<RectMask2D>();
		Texture2D texture2D = HostileRoleRepresentativeHead(target.Key, soloChoice) ?? HostileVariantHeadTexture(soloChoice);
		if (texture2D != null)
		{
			ContainRaw(rectTransform, "Img", texture2D, 0f, 3f, 157f, 168f, Color.white, 1f);
		}
		float num = 196f;
		float w = 524f;
		V5Label(parent, "Kicker", ExiliumLanguage.Choice("SINGLE SOVEREIGN ENTITY // 独立高阶首领独占云档","UNIQUE BOSS FILE"), num, 26f, w, 18f, 10, LockerDraw.C(251, 113, 133), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(parent, "MainTitle", gflCodename, num, 48f, w, 28f, 18, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		string value2 = ExiliumLanguage.Choice("艾莫号心智云机房独立首领锁相卷宗 · 专属战地武装网格与战术指挥声纹信道直连，支持原版旁路与我方人形幻化覆写。","This boss has a dedicated model and voice. Use the EFT original or assign a Doll.");
		V5Paragraph(parent, "IntelDesc", value2, num, 82f, w, 46f, 11, LockerDraw.C(203, 213, 225), 1.32f);
		string text = ((soloChoice?.Character != null) ? ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(soloChoice)) : target.Name);
		V5Label(parent, "M1", ExiliumLanguage.Choice("编组结构：独立首领 / 唯一素体","Unique boss model"), num, 156f, 178f, 20f, 11, LockerDraw.C(226, 232, 240), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "M2", "声纹信道：" + text, num + 184f, 156f, 176f, 20f, 11, LockerDraw.C(253, 164, 175), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "M3", ExiliumLanguage.Choice("投影权限：","Override: ") + (target.AllowCustomPool ? ExiliumLanguage.Choice("支持单人/随机池幻化","Fixed or random") : ExiliumLanguage.Choice("单人形定装幻化","One Doll")), num + 364f, 156f, 160f, 20f, 11, LockerDraw.C(148, 163, 184), TextAnchor.MiddleRight, bold: true);
	}

	private void RebuildHostileL2MainframeSection(WardrobeTarget target, bool animateInsert)
	{
		if (hl2MainframeHost == null || target == null)
		{
			return;
		}
		LockerDraw.Clear(hl2MainframeHost);
		hl2ActiveCartridgeRig = null;
		hl2ActiveReaderFlash = null;
		RectTransform parent = LockerDraw.Box(hl2MainframeHost, "MainframeHdr", 0f, 0f, 746f, 24f);
		RectTransform rectTransform = LockerDraw.Box(parent, "Pip", 2f, 9f, 6f, 6f);
		rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
		LockerDraw.Image(rectTransform, "Fill", 0f, 0f, 6f, 6f, LockerDraw.C(251, 113, 133));
		V5Label(parent, "Title", ExiliumLanguage.Choice("心智档案覆写主机","Override console"), 16f, 0f, 128f, 24f, 13, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "Code", "ARCHIVE MAINFRAME // PLUG-IN CARTRIDGE", 148f, 1f, 254f, 22f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, bold: true, tech: true);
		if (IsHostileL2Dirty())
		{
			LockerDraw.Image(parent, "Rule", 408f, 11.5f, 112f, 1f, new Color(0.98f, 0.75f, 0.14f, 0.35f));
			V5Label(parent, "DirtyHint", ExiliumLanguage.Choice("● 卡带待写入 · 点击右上【覆写云档】","● Pending · Apply above"), 524f, 0f, 222f, 24f, 11, LockerDraw.C(251, 191, 36), TextAnchor.MiddleRight, bold: true);
		}
		else
		{
			LockerDraw.Image(parent, "Rule", 408f, 11.5f, 198f, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));
			RectTransform rectTransform2 = LockerDraw.Chamfer(parent, "LockedBadge", 614f, 2f, 132f, 20f, LockerDraw.C(15, 23, 42, 195), LockerDraw.C(11, 17, 30, 215), LockerDraw.C(148, 163, 184, 58), 2f, 2f).rectTransform;
			V5Label(rectTransform2, "Txt", ExiliumLanguage.Choice("已锁卡生效 · 03 主机舱","Locked · Bay 03"), 4f, 0f, 124f, 20f, 10, LockerDraw.C(226, 232, 240), TextAnchor.MiddleCenter, bold: true);
		}
		RectTransform parent2 = LockerDraw.Box(hl2MainframeHost, "MainframeBaysStage", 0f, 30f, 746f, 398f);
		List<WardrobeChoice> hostileDefaultSlices = GetHostileDefaultSlices(target);
		EnemyAssignmentMode[] array = new EnemyAssignmentMode[3]
		{
			EnemyAssignmentMode.Default,
			EnemyAssignmentMode.Original,
			EnemyAssignmentMode.Custom
		};
		float num = 0f;
		for (int i = 0; i < 3; i++)
		{
			EnemyAssignmentMode enemyAssignmentMode = array[i];
			if (hl2DraftMode == enemyAssignmentMode)
			{
				BuildOpenMainframeCartridgeBay(parent2, num, 0f, enemyAssignmentMode, target, hostileDefaultSlices, animateInsert);
				num += 388f;
			}
			else
			{
				BuildClosedStandbyMainframeBay(parent2, num, 64f, enemyAssignmentMode, target, hostileDefaultSlices);
				num += 185f;
			}
		}
	}

	private void BuildOpenMainframeCartridgeBay(RectTransform parent, float x, float y, EnemyAssignmentMode mode, WardrobeTarget target, List<WardrobeChoice> defChoices, bool animateInsert)
	{
		bool flag = mode == EnemyAssignmentMode.Original;
		bool flag2 = mode == EnemyAssignmentMode.Custom;
		string v5Stem = (flag ? "mainframe_cart_vanilla_open" : (flag2 ? "mainframe_cart_mimic_open" : "mainframe_cart_native_open"));
		string text = (flag ? "HOST-02" : (flag2 ? "HOST-03" : "HOST-01"));
		Color color = (flag ? LockerDraw.C(125, 211, 252) : (flag2 ? LockerDraw.C(252, 211, 77) : LockerDraw.C(253, 164, 175)));
		Color color2 = (flag ? LockerDraw.C(56, 189, 248) : (flag2 ? LockerDraw.C(251, 191, 36) : LockerDraw.C(244, 63, 94)));
		RectTransform rectTransform = LockerDraw.Box(parent, "MainframeOpen_" + text, x, y, 376f, 398f);
		V5Raw(rectTransform, "OpenPlate2x", 0f, 0f, 376f, 398f, v5Stem, Color.white, raycast: true);
		V5Label(rectTransform, "WingL", text, 15f, 35f, 64f, 16f, 9, new Color(0.8f, 0.84f, 0.9f, 0.56f), TextAnchor.MiddleLeft, bold: true, tech: true);
		LockerDraw.Image(rectTransform, "WingPip", 324f, 40.5f, 5f, 5f, color2);
		V5Label(rectTransform, "WingR", "LOCK", 332f, 35f, 32f, 16f, 9, color, TextAnchor.MiddleRight, bold: true, tech: true);
		hl2ActiveReaderFlashColor = color2;
		hl2ActiveReaderFlash = LockerDraw.Image(rectTransform, "ReaderLockFlash", 94f, 316f, 188f, 6f, Color.clear);
		RectTransform parent2 = (hl2ActiveCartridgeRig = LockerDraw.Box(rectTransform, "PlugInCartridgeRig", 0f, 0f, 376f, 398f));
		hl2CartInsertElapsed = (animateInsert ? 0f : 99f);
		HitButton(rectTransform).onClick.AddListener(delegate
		{
			SelectHl2ProtocolMode(mode, target);
		});
		RectTransform parent3 = LockerDraw.Box(parent2, "CartZone1", 96f, 66f, 184f, 60f);
		string value = (flag ? "BYP-02 · RAW" : (flag2 ? "MIM-03 · OVERRIDE" : "ROM-01 · NATIVE"));
		string value2 = (flag ? ExiliumLanguage.Choice("▮▏▮▏ 硬旁路","▮▏ BYPASS") : (flag2 ? ExiliumLanguage.Choice("▮▏▮▏ 覆写卡","▮▏ CUSTOM") : ExiliumLanguage.Choice("▮▏▮▏ 已锁卡","▮▏ LOCKED")));
		string value3 = (flag ? "封锁区原版旁路卡" : (flag2 ? "心智投影幻化卡" : "少前默认档案卡"));
		string value4 = (flag ? ExiliumLanguage.Choice("硬件跳线旁路 · 原版武装电台透传","Original EFT gear and radio") : (flag2 ? ExiliumLanguage.Choice("我方战术人形 · 定装或随机池覆写","Dolls · Fixed or random") : ExiliumLanguage.Choice("原生敌对素体 · 专属滤波声纹芯片","GFL2 model and voice")));
		RectTransform rectTransform2 = LockerDraw.Chamfer(parent3, "RomChip", 6f, 4f, 94f, 16f, new Color(color2.r, color2.g, color2.b, 0.2f), new Color(color2.r, color2.g, color2.b, 0.14f), new Color(color.r, color.g, color.b, 0.48f), 2f, 2f).rectTransform;
		V5Label(rectTransform2, "Txt", value, 2f, 0f, 90f, 16f, 9, color, TextAnchor.MiddleCenter, bold: true, tech: true, 2);
		V5Label(parent3, "Barcode", value2, 112f, 4f, 66f, 16f, 9, LockerDraw.C(226, 232, 240, 200), TextAnchor.MiddleRight, bold: true);
		V5Label(parent3, "MainTitle", value3, 6f, 23f, 172f, 20f, 14, Color.white, TextAnchor.MiddleLeft, bold: true);
		V5Label(parent3, "SubLine", value4, 6f, 42f, 172f, 15f, 9, LockerDraw.C(203, 213, 225), TextAnchor.MiddleLeft, bold: false, tech: false, 2);
		RectTransform parent4 = LockerDraw.Box(parent2, "CartZone2Quartz", 96f, 151f, 184f, 86f);
		string value5 = (flag ? ExiliumLanguage.Choice("JUMPER-BUS // 硬件直通","BUS // DIRECT") : (flag2 ? ExiliumLanguage.Choice("IMPRINT-CORE // 投影晶圆","CORE // DOLL") : ExiliumLanguage.Choice("IC-WAFER // 素体晶圆簇","CHIP // MODELS")));
		string value6 = (flag ? "RAW 100%" : (flag2 ? "OVERRIDE" : "CRC 99.8%"));
		V5Label(parent4, "WaferL", value5, 7f, 5f, 118f, 14f, 8, new Color(0.58f, 0.64f, 0.72f, 0.82f), TextAnchor.MiddleLeft, bold: true, tech: true, 1);
		V5Label(parent4, "WaferR", value6, 126f, 5f, 51f, 14f, 8, color, TextAnchor.MiddleRight, bold: true, tech: true, 1);
		LockerDraw.Image(parent4, "WaferDash", 7f, 22f, 170f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.16f));
		if (flag)
		{
			RectTransform rectTransform3 = LockerDraw.Chamfer(parent4, "VanillaJumper", 7f, 28f, 170f, 50f, LockerDraw.C(8, 24, 38, 220), LockerDraw.C(6, 18, 30, 235), LockerDraw.C(56, 189, 248, 128), 3f, 3f).rectTransform;
			V5Label(rectTransform3, "JL", "J1 ═══●═══ J2", 8f, 6f, 92f, 18f, 9, LockerDraw.C(125, 211, 252), TextAnchor.MiddleLeft, bold: true, tech: true);
			V5Label(rectTransform3, "JR", "BYPASS ON", 102f, 6f, 60f, 18f, 9, LockerDraw.C(125, 211, 252), TextAnchor.MiddleRight, bold: true, tech: true);
			V5Label(rectTransform3, "Sub", ExiliumLanguage.Choice("旁路云覆写 · 还原原生装备电台","Original gear and radio"), 8f, 26f, 154f, 18f, 9, LockerDraw.C(224, 242, 254), TextAnchor.MiddleLeft, bold: true, tech: false, 2);
		}
		else if (flag2)
		{
			WardrobeChoice wardrobeChoice = ((hl2DraftPool.Count > 0) ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null);
			Texture2D tex = ((wardrobeChoice != null) ? HeadTexture(wardrobeChoice.Character, wardrobeChoice.Skin) : null);
			BuildWaferThumb(parent4, 7f, 30f, 40f, 46f, tex, LockerDraw.C(251, 191, 36, 210));
			string value7 = ((target.AllowCustomPool && hl2DraftPool.Count > 1) ? (ExiliumLanguage.Choice("随机池 (","Pool (") + hl2DraftPool.Count + ExiliumLanguage.Choice("人)"," Dolls)")) : (wardrobeChoice?.Character?.name ?? "未指派"));
			string value8 = ((target.AllowCustomPool && hl2DraftPool.Count > 1) ? ExiliumLanguage.Choice("按刷怪个体随机","Random per spawn") : (wardrobeChoice?.Skin?.name ?? ExiliumLanguage.Choice("点击换卡","Change")));
			V5Label(parent4, "MimicMain", value7, 52f, 32f, 74f, 20f, 11, LockerDraw.C(254, 243, 199), TextAnchor.MiddleLeft, bold: true);
			V5Label(parent4, "MimicSub", value8, 52f, 52f, 74f, 18f, 9, LockerDraw.C(203, 213, 225));
			RectTransform rectTransform4 = LockerDraw.Chamfer(parent4, "SwapCartBtn", 129f, 38f, 48f, 28f, LockerDraw.C(217, 119, 6), LockerDraw.C(146, 64, 14), LockerDraw.C(252, 211, 77), 3f, 3f, 1f, null, raycast: true).rectTransform;
			V5Label(rectTransform4, "Txt", ExiliumLanguage.Choice("✦ 换卡","✦ Swap"), 0f, 0f, 48f, 28f, 10, LockerDraw.C(byte.MaxValue, 251, 235), TextAnchor.MiddleCenter, bold: true);
			LockerButton lockerButton = rectTransform4.gameObject.AddComponent<LockerButton>();
			lockerButton.targetGraphic = rectTransform4.GetComponent<Graphic>();
			LockerDraw.Style(lockerButton, LockerDraw.C(245, 158, 11), selected: true);
			lockerButton.onClick.AddListener(delegate
			{
				OpenHl2MimicryDrawerOverlay(target);
			});
		}
		else if (defChoices.Count > 1)
		{
			int num = Mathf.Min(3, defChoices.Count);
			for (int num2 = 0; num2 < num; num2++)
			{
				Texture2D tex2 = HostileVariantHeadTexture(defChoices[num2]) ?? HostileRoleRepresentativeHead(target.Key, defChoices[num2]);
				BuildWaferThumb(parent4, 8f + (float)num2 * 44f, 30f, 40f, 46f, tex2, LockerDraw.C(251, 113, 133, 135));
			}
			if (defChoices.Count > 3)
			{
				RectTransform rectTransform5 = LockerDraw.Chamfer(parent4, "MoreChip", 8f + (float)num * 44f, 30f, 38f, 46f, LockerDraw.C(30, 16, 24, 225), LockerDraw.C(20, 11, 17, 235), LockerDraw.C(251, 113, 133, 120), 3f, 3f).rectTransform;
				V5Label(rectTransform5, "Txt", "+" + (defChoices.Count - 3) + ExiliumLanguage.Choice("组"," more"), 0f, 0f, 38f, 46f, 9, LockerDraw.C(253, 164, 175), TextAnchor.MiddleCenter, bold: true);
			}
		}
		else
		{
			WardrobeChoice wardrobeChoice2 = defChoices.FirstOrDefault();
			Texture2D tex3 = HostileRoleRepresentativeHead(target.Key, wardrobeChoice2) ?? HostileVariantHeadTexture(wardrobeChoice2);
			BuildWaferThumb(parent4, 8f, 30f, 40f, 46f, tex3, LockerDraw.C(251, 113, 133, 165));
			V5Label(parent4, "SovMain", ExiliumLanguage.Choice("首领独占晶圆","Boss chip"), 56f, 32f, 118f, 20f, 11, LockerDraw.C(254, 205, 211), TextAnchor.MiddleLeft, bold: true);
			V5Label(parent4, "SovSub", ExiliumLanguage.Choice("原生网格与命中直连","Original mesh and hitbox"), 56f, 52f, 118f, 18f, 9, LockerDraw.C(203, 213, 225));
		}
		RectTransform parent5 = LockerDraw.Box(parent2, "CartZone3Specs", 96f, 255f, 184f, 52f);
		if (flag)
		{
			BuildCartridgeSpecRow(parent5, 0f, 184f, "档案模组", ExiliumLanguage.Choice("100% 塔科夫原版武装","EFT original"), color, line: true);
			BuildCartridgeSpecRow(parent5, 17f, 184f, "声学信道", ExiliumLanguage.Choice("EFT 原生俄/英电台","EFT RU / EN"), LockerDraw.C(226, 232, 240), line: true);
			BuildCartridgeSpecRow(parent5, 34f, 184f, "主机校验", ExiliumLanguage.Choice("● BYPASS · 硬直通","● BYPASS"), color, line: false);
		}
		else if (flag2)
		{
			WardrobeChoice wardrobeChoice3 = ((hl2DraftPool.Count > 0) ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null);
			string val = ((target.AllowCustomPool && hl2DraftPool.Count > 1) ? (hl2DraftPool.Count + ExiliumLanguage.Choice(" 人随机轮换池"," random Dolls")) : ((wardrobeChoice3 != null) ? (ExiliumLanguage.Display(wardrobeChoice3.Character.name) + " · " + ExiliumLanguage.Display(wardrobeChoice3.Skin.name)) : ExiliumLanguage.Choice("待指派人形","Unassigned")));
			BuildCartridgeSpecRow(parent5, 0f, 184f, ExiliumLanguage.Choice("投影素体","Doll"), val, color, line: true);
			BuildCartridgeSpecRow(parent5, 17f, 184f, ExiliumLanguage.Choice("分派策略","Mode"), (target.AllowCustomPool && hl2DraftPool.Count > 1) ? ExiliumLanguage.Choice("入局按个体随机","Per spawn") : ExiliumLanguage.Choice("单人固定定装","Fixed"), LockerDraw.C(226, 232, 240), line: true);
			BuildCartridgeSpecRow(parent5, 34f, 184f, "主机校验", ExiliumLanguage.Choice("✦ WRITE · 覆写就绪","✦ Ready"), color, line: false);
		}
		else
		{
			BuildCartridgeSpecRow(parent5, 0f, 184f, "档案模组", (defChoices.Count > 1) ? (defChoices.Count + ExiliumLanguage.Choice(" 款少前原生素体"," GFL2 models")) : ExiliumLanguage.Choice("独立高阶首领素体","Boss model"), color, line: true);
			BuildCartridgeSpecRow(parent5, 17f, 184f, "声学信道", (defChoices.Count > 1) ? ExiliumLanguage.Choice("班组特调滤波声纹","Squad radio") : ExiliumLanguage.Choice("首领专属主频电台","Boss radio"), LockerDraw.C(226, 232, 240), line: true);
			BuildCartridgeSpecRow(parent5, 34f, 184f, "主机校验", ExiliumLanguage.Choice("● READ · 锁卡生效","● Locked"), color, line: false);
		}
	}

	private void BuildWaferThumb(RectTransform parent, float x, float y, float w, float h, Texture2D tex, Color borderCol)
	{
		RectTransform rectTransform = LockerDraw.Chamfer(parent, "WaferThumb", x, y, w, h, LockerDraw.C(16, 21, 32, 242), LockerDraw.C(8, 11, 18, 250), borderCol, 3f, 3f).rectTransform;
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "M", 1f, 1f, w - 2f, h - 4f);
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		if (tex != null)
		{
			ContainRaw(rectTransform2, "Img", tex, 0f, 1f, w - 2f, h - 5f, Color.white, 1f);
		}
		for (int i = 0; i < 5; i++)
		{
			LockerDraw.Image(rectTransform, "Pin_" + i, 4f + (float)i * ((w - 8f) / 5f), h - 2.5f, 3f, 2f, new Color(0.9f, 0.76f, 0.48f, 0.85f));
		}
	}

	private void BuildCartridgeSpecRow(RectTransform parent, float y, float w, string key, string val, Color valCol, bool line)
	{
		V5Label(parent, "K_" + key, key, 6f, y, 52f, 16f, 9, LockerDraw.C(124, 141, 166), TextAnchor.MiddleLeft, bold: true, tech: false, 1);
		V5Label(parent, "V_" + key, val, 58f, y, w - 64f, 16f, 9, valCol, TextAnchor.MiddleRight, bold: true, tech: false, 2);
		if (line)
		{
			LockerDraw.Image(parent, "L_" + key, 6f, y + 16f, w - 12f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.1f));
		}
	}

	private void BuildClosedStandbyMainframeBay(RectTransform parent, float x, float y, EnemyAssignmentMode mode, WardrobeTarget target, List<WardrobeChoice> defChoices)
	{
		bool num = mode == EnemyAssignmentMode.Original;
		bool flag = mode == EnemyAssignmentMode.Custom;
		RectTransform rectTransform = LockerDraw.Box(parent, "MainframeClosed_" + mode, x, y, 173f, 334f);
		V5Raw(rectTransform, "ClosedPlate2x", 0f, 0f, 173f, 334f, "mainframe_bay_closed", new Color(0.86f, 0.89f, 0.94f, 1f), raycast: true);
		string value = (num ? "HOST-02" : (flag ? "HOST-03" : "HOST-01"));
		string value2 = (num ? "封锁区原版旁路卡" : (flag ? "心智投影幻化卡" : "少前默认档案卡"));
		string value3 = (num ? ExiliumLanguage.Choice("防尘舱门闭合\n原版旁路卡带待命","Closed\nEFT ready") : (flag ? ExiliumLanguage.Choice("防尘舱门闭合\n可烧录我方人形投影","Closed\nAssign a Doll") : ExiliumLanguage.Choice("防尘舱门闭合\n少前敌对卡带在槽待命","Closed\nGFL2 ready")));
		string text = ((hl2DraftPool.Count > 0) ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null)?.Character?.name ?? "战术人形";
		string value4 = (num ? ExiliumLanguage.Choice("BYP-02 // 旁路跳线","BYP-02 // DIRECT") : (flag ? ("MIM-03 // " + text) : ExiliumLanguage.Choice("ROM-01 // 在槽待命","ROM-01 // READY")));
		string value5 = (flag ? ExiliumLanguage.Choice("开舱烧录 ▸","Write ▸") : ExiliumLanguage.Choice("开舱读卡 ▸","Read ▸"));
		string value6 = (num ? ExiliumLanguage.Choice("原版外观电台","EFT radio") : (flag ? (ExiliumLanguage.Choice("映射·","As: ") + text) : ((defChoices.Count > 1) ? (defChoices.Count + ExiliumLanguage.Choice(" 款原生素体"," models")) : ExiliumLanguage.Choice("首领原生素体","Boss model"))));
		string value7 = (num ? "VANILLA" : (flag ? "MIMICRY" : "NATIVE"));
		float num2 = 19f;
		float num3 = 135f;
		V5Label(rectTransform, "HostCode", value, num2, 60f, 68f, 16f, 9, LockerDraw.C(124, 141, 166), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(rectTransform, "Stb", "STANDBY", num2 + num3 - 58f, 60f, 58f, 16f, 9, LockerDraw.C(100, 116, 139), TextAnchor.MiddleRight, bold: true, tech: true);
		V5Label(rectTransform, "Title", value2, num2, 80f, num3, 20f, 13, LockerDraw.C(219, 228, 240), TextAnchor.MiddleLeft, bold: true);
		V5Paragraph(rectTransform, "Desc", value3, num2, 104f, num3, 34f, 9, LockerDraw.C(120, 136, 160));
		RectTransform rectTransform2 = LockerDraw.Chamfer(rectTransform, "ParkedTag", 22f, 162f, 129f, 22f, LockerDraw.C(15, 23, 36, 190), LockerDraw.C(11, 17, 28, 210), LockerDraw.C(148, 163, 184, 48), 2f, 2f).rectTransform;
		V5Label(rectTransform2, "Txt", value4, 4f, 0f, 121f, 22f, 9, LockerDraw.C(164, 180, 204), TextAnchor.MiddleCenter, bold: true, tech: false, 2);
		Color tint = (num ? LockerDraw.C(125, 211, 252) : (flag ? LockerDraw.C(252, 211, 77) : LockerDraw.C(253, 164, 175)));
		RectTransform rectTransform3 = LockerDraw.Chamfer(rectTransform, "OpenCue", 32f, 216f, 109f, 26f, LockerDraw.C(18, 26, 40, 215), LockerDraw.C(12, 18, 30, 235), new Color(tint.r, tint.g, tint.b, 0.42f), 3f, 3f).rectTransform;
		V5Label(rectTransform3, "Txt", value5, 4f, 0f, 101f, 26f, 10, tint, TextAnchor.MiddleCenter, bold: true);
		V5Label(rectTransform, "FootL", value6, 20f, 286f, 84f, 18f, 9, LockerDraw.C(124, 141, 166), TextAnchor.MiddleLeft, bold: true);
		V5Label(rectTransform, "FootR", value7, 105f, 286f, 48f, 18f, 9, LockerDraw.C(100, 116, 139), TextAnchor.MiddleRight, bold: true, tech: true);
		HitButton(rectTransform).onClick.AddListener(delegate
		{
			SelectHl2ProtocolMode(mode, target);
		});
	}

	private void SelectHl2ProtocolMode(EnemyAssignmentMode nextMode, WardrobeTarget target)
	{
		if (hl2DraftMode == nextMode)
		{
			if (nextMode == EnemyAssignmentMode.Custom)
			{
				OpenHl2MimicryDrawerOverlay(target);
			}
			return;
		}
		PlayUiSfx(ElmoSfx.MainframeCartInsert, 0.78f);
		StopVoiceAudition();
		hl2DraftMode = nextMode;
		hl2JustSaved = false;
		SyncHostileL2StagePreview(target);
		RebuildHostileL2MainframeSection(target, animateInsert: true);
		RebuildHostileL2VoiceRail(target);
		RefreshTopGantryState();
	}

	private void RebuildHostileL2VoiceRail(WardrobeTarget target)
	{
		if (hl2VoiceRailHost == null || target == null)
		{
			return;
		}
		LockerDraw.Clear(hl2VoiceRailHost);
		hl2CassetteNodes.Clear();
		hl2CassetteScroll = null;
		hl2OscTrackText = null;
		hl2OscEq = null;
		if (hl2DraftMode == EnemyAssignmentMode.Original)
		{
			V5Label(hl2VoiceRailHost, "HdrL", "云端声纹鉴赏", 2f, 0f, 140f, 22f, 14, LockerDraw.C(226, 232, 240), TextAnchor.MiddleLeft, bold: true);
			V5Label(hl2VoiceRailHost, "HdrR", "RAW RADIO BYPASS", 190f, 0f, 148f, 22f, 10, LockerDraw.C(125, 211, 252), TextAnchor.MiddleRight, bold: true, tech: true);
			RectTransform parent = LockerDraw.Box(hl2VoiceRailHost, "OscilloscopeBypass", 0f, 30f, 340f, 82f);
			V5Raw(parent, "OscBg", 0f, 0f, 340f, 82f, "cloud_voice_oscilloscope", Color.white);
			V5Label(parent, "Track", ExiliumLanguage.Choice("封锁区原生电台透传中","EFT radio active"), 20f, 16f, 300f, 22f, 13, LockerDraw.C(186, 230, 253), TextAnchor.MiddleLeft, bold: true);
			V5Label(parent, "Chan", ExiliumLanguage.Choice("当前信道：EFT 原版俄/英战术语音","Original EFT voices in Russian and English"), 20f, 44f, 300f, 20f, 11, LockerDraw.C(125, 211, 252), TextAnchor.MiddleLeft, bold: true);
			RectTransform rectTransform = LockerDraw.Chamfer(hl2VoiceRailHost, "BypassDiagnostic", 0f, 128f, 340f, 176f, LockerDraw.C(8, 22, 36, 175), LockerDraw.C(6, 16, 28, 205), LockerDraw.C(56, 189, 248, 72), 6f).rectTransform;
			V5Label(rectTransform, "Title", ExiliumLanguage.Choice("○ 已挂起少前2敌方特调声纹库","○ GFL2 enemy voices off"), 16f, 16f, 308f, 22f, 13, LockerDraw.C(224, 242, 254), TextAnchor.MiddleLeft, bold: true);
			V5Paragraph(rectTransform, "P1", ExiliumLanguage.Choice("当前主机舱处于【BYP-02 · 封锁区原版旁路卡】模式，战局内将 100% 还原塔科夫原生 AI 语音与无线电滤波，不介入少前心智音频覆写。","BYP-02 keeps the original EFT voices and radio effects in raids."), 16f, 46f, 308f, 72f, 11, LockerDraw.C(148, 163, 184), 1.35f);
			V5Label(rectTransform, "P2", ExiliumLanguage.Choice("切入 HOST-01 默认卡或 HOST-03 幻化卡即可试听云端声纹。","Switch to HOST-01 or HOST-03 to preview GFL2 voices."), 16f, 132f, 308f, 24f, 10, LockerDraw.C(125, 211, 252), TextAnchor.MiddleLeft, bold: true);
			return;
		}
		WardrobeChoice wardrobeChoice;
		bool flag;
		string text;
		if (hl2DraftMode == EnemyAssignmentMode.Custom && hl2DraftPool.Count > 0)
		{
			wardrobeChoice = plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]);
			flag = false;
			text = ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(wardrobeChoice, target)) + ExiliumLanguage.Choice(" · 幻化接管信道"," · Custom");
		}
		else
		{
			List<WardrobeChoice> hostileDefaultSlices = GetHostileDefaultSlices(target);
			wardrobeChoice = ((hostileDefaultSlices.Count > 0) ? hostileDefaultSlices[Mathf.Clamp(hl2SliceIdx, 0, hostileDefaultSlices.Count - 1)] : null);
			flag = true;
			text = ((wardrobeChoice?.Character != null) ? (ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(wardrobeChoice, target)) + ExiliumLanguage.Choice(" · 战术滤波主频"," · Radio")) : (target.Name + ExiliumLanguage.Choice(" · 战术滤波主频"," · Radio")));
		}
		IReadOnlyList<AuditionPlayItem> readOnlyList2;
		if (wardrobeChoice == null)
		{
			IReadOnlyList<AuditionPlayItem> readOnlyList = Array.Empty<AuditionPlayItem>();
			readOnlyList2 = readOnlyList;
		}
		else
		{
			readOnlyList2 = GetAuditionItemsForChoice(wardrobeChoice, flag, out var _);
		}
		IReadOnlyList<AuditionPlayItem> allItems = readOnlyList2;
		V5Label(hl2VoiceRailHost, "HdrL", "云端声纹鉴赏", 2f, 0f, 140f, 22f, 14, LockerDraw.C(226, 232, 240), TextAnchor.MiddleLeft, bold: true);
		V5Label(hl2VoiceRailHost, "HdrR", ExiliumLanguage.Choice("收录 ","Total: ") + allItems.Count + ExiliumLanguage.Choice(" 组声纹"," clips"), 210f, 0f, 128f, 22f, 11, new Color(0.58f, 0.64f, 0.72f, 0.78f), TextAnchor.MiddleRight, bold: true, tech: true);
		RectTransform parent2 = LockerDraw.Box(hl2VoiceRailHost, "OscilloscopePod", 0f, 30f, 340f, 82f);
		V5Raw(parent2, "OscBg", 0f, 0f, 340f, 82f, "cloud_voice_oscilloscope", Color.white);
		hl2OscTrackText = V5Label(parent2, "TrackName", ExiliumLanguage.Display("点击下方声纹条目解码试听"), 18f, 14f, 232f, 24f, 13, LockerDraw.C(248, 250, 252), TextAnchor.MiddleLeft, bold: true);
		hl2OscEq = LockerDraw.Box(parent2, "OscEq", 256f, 18f, 18f, 16f).gameObject.AddComponent<Gfl2AnimatedEqGraphic>();
		hl2OscEq.color = LockerDraw.C(251, 113, 133);
		hl2OscEq.raycastTarget = false;
		hl2OscEq.Playing = false;
		List<(string, string)> list = new List<(string, string)>(8);
		for (int i = 0; i < Hl2VoiceCategories.Length; i++)
		{
			(string Key, string Name) hc = Hl2VoiceCategories[i];
			if (hc.Key == "all" || allItems.Any((AuditionPlayItem it) => it.Category == hc.Key))
			{
				string item = ((hc.Key == "squad" && !flag) ? "协同" : hc.Name);
				list.Add((hc.Key, item));
			}
		}
		if (list.All<(string, string)>(((string Key, string Name) c) => c.Key != hl2VoiceCat))
		{
			hl2VoiceCat = "all";
		}
		RectTransform rectTransform2 = LockerDraw.Chamfer(parent2, "RndBtn", 282f, 15f, 42f, 22f, LockerDraw.C(30, 41, 59, 180), LockerDraw.C(15, 23, 42, 210), LockerDraw.C(251, 113, 133, 110), 3f, 3f, 1f, null, raycast: true).rectTransform;
		V5Label(rectTransform2, "Txt", "随机", 0f, 0f, 42f, 22f, 10, LockerDraw.C(253, 164, 175), TextAnchor.MiddleCenter, bold: true);
		LockerDraw.Button(rectTransform2, LockerDraw.C(244, 63, 94, 80)).onClick.AddListener(delegate
		{
			IReadOnlyList<AuditionPlayItem> readOnlyList4;
			if (!(hl2VoiceCat == "all"))
			{
				IReadOnlyList<AuditionPlayItem> readOnlyList3 = allItems.Where((AuditionPlayItem it) => it.Category == hl2VoiceCat).ToList();
				readOnlyList4 = readOnlyList3;
			}
			else
			{
				readOnlyList4 = allItems;
			}
			IReadOnlyList<AuditionPlayItem> source = readOnlyList4;
			List<AuditionPlayItem> list2 = source.Where((AuditionPlayItem it) => it.AudioReady).ToList();
			List<AuditionPlayItem> list3 = ((list2.Count > 0) ? list2 : source.ToList());
			if (list3.Count > 0)
			{
				ToggleAuditionItemPlayback(list3[UnityEngine.Random.Range(0, list3.Count)]);
			}
		});
		V5Label(parent2, "ChanLine", "声纹信道：" + text, 18f, 45f, 304f, 20f, 11, LockerDraw.C(253, 164, 175), TextAnchor.MiddleLeft, bold: true);
		RectTransform parent3 = LockerDraw.Box(hl2VoiceRailHost, "Hl2VCatBar", 0f, 124f, 340f, 28f);
		LockerDraw.Image(parent3, "Rule", 0f, 27f, 340f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.16f));
		float num = 340f / (float)Mathf.Max(1, list.Count);
		for (int num2 = 0; num2 < list.Count; num2++)
		{
			(string, string) tuple = list[num2];
			bool flag2 = hl2VoiceCat == tuple.Item1;
			RectTransform rectTransform3 = LockerDraw.Box(parent3, "Cat_" + tuple.Item1, (float)num2 * num, 0f, num, 28f);
			V5Label(rectTransform3, "Lbl", tuple.Item2, 0f, 0f, num, 25f, 12, flag2 ? LockerDraw.C(254, 226, 226) : LockerDraw.C(124, 141, 166), TextAnchor.MiddleCenter, flag2);
			if (flag2)
			{
				LockerDraw.Image(rectTransform3, "Line", 6f, 26f, num - 12f, 2f, LockerDraw.C(244, 63, 94));
			}
			Button button = HitButton(rectTransform3);
			var (capKey, _) = tuple;
			button.onClick.AddListener(delegate
			{
				if (!(hl2VoiceCat == capKey))
				{
					PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
					hl2VoiceCat = capKey;
					RebuildHostileL2VoiceRail(target);
				}
			});
		}
		LockerDraw.Chamfer(hl2VoiceRailHost, "Hl2VoiceWell", 0f, 156f, 340f, 512f, LockerDraw.C(8, 12, 20, 178), LockerDraw.C(6, 9, 15, 198), LockerDraw.C(148, 163, 184, 30), 4f, 4f);
		hl2CassetteScroll = new LockerList(hl2VoiceRailHost, "Hl2FramelessVoiceScroll", 4f, 158f, 336f, 508f);
		RebuildHostileL2VoiceListOnly(allItems);
		V5Label(hl2VoiceRailHost, "FootL", ExiliumLanguage.Choice("OPUS 48kHz // 战地无线电滤波","OPUS 48 kHz // Radio"), 2f, 674f, 196f, 20f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, bold: true, tech: true);
		RectTransform rectTransform4 = LockerDraw.Box(hl2VoiceRailHost, "StopBtn", 266f, 674f, 72f, 20f);
		V5Label(rectTransform4, "Txt", "■ 停止试听", 0f, 0f, 72f, 20f, 10, LockerDraw.C(253, 164, 175, 200), TextAnchor.MiddleRight, bold: true);
		HitButton(rectTransform4).onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
			StopVoiceAudition();
			SyncHl2CassettesPlayingVisuals();
		});
	}

	private void RebuildHostileL2VoiceListOnly(IReadOnlyList<AuditionPlayItem> allItems)
	{
		if (hl2CassetteScroll?.Content == null)
		{
			return;
		}
		LockerDraw.Clear(hl2CassetteScroll.Content);
		hl2CassetteNodes.Clear();
		List<AuditionPlayItem> list = ((hl2VoiceCat == "all") ? allItems.ToList() : allItems.Where((AuditionPlayItem it) => it.Category == hl2VoiceCat).ToList());
		for (int num = 0; num < list.Count; num++)
		{
			AuditionPlayItem auditionPlayItem = list[num];
			float y = (float)num * 38f;
			string value = ((num < 99) ? ("#" + (num + 1).ToString("00")) : (num + 1).ToString("000"));
			RectTransform rectTransform = LockerDraw.Box(hl2CassetteScroll.Content, "Hl2VRow_" + num, 0f, y, 328f, 38f);
			Image image = rectTransform.gameObject.AddComponent<Image>();
			image.color = new Color(1f, 1f, 1f, 0.002f);
			image.raycastTarget = true;
			Image activeWash = LockerDraw.Image(rectTransform, "Wash", 0f, 1f, 328f, 36f, Color.clear);
			Image leftBar = LockerDraw.Image(rectTransform, "Bar", 0f, 8f, 3f, 22f, Color.clear);
			LockerDraw.Image(rectTransform, "Hairline", 0f, 37f, 328f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.1f));
			Text numText = V5Label(rectTransform, "Num", value, 8f, 0f, 28f, 38f, 11, new Color(0.58f, 0.64f, 0.72f, 0.5f), TextAnchor.MiddleLeft, bold: true, tech: true);
			Text badgeText = V5Label(rectTransform, "Badge", auditionPlayItem.Badge, 40f, 0f, 88f, 38f, 12, LockerDraw.C(214, 224, 238), TextAnchor.MiddleLeft, bold: true);
			Text descText = V5Label(rectTransform, "Desc", auditionPlayItem.AudioReady ? auditionPlayItem.Title : (auditionPlayItem.Title + ExiliumLanguage.Choice("·待配音"," · Text only")), 130f, 0f, 166f, 38f, 10, LockerDraw.C(116, 132, 156), TextAnchor.MiddleRight);
			Text cueText = V5Label(rectTransform, "Cue", "▷", 300f, 0f, 24f, 38f, 11, new Color(0.58f, 0.64f, 0.72f, 0.48f), TextAnchor.MiddleRight, bold: true);
			hl2CassetteNodes.Add(new Hl2CassetteRuntime
			{
				ItemId = auditionPlayItem.Id,
				ActiveWash = activeWash,
				LeftBar = leftBar,
				NumText = numText,
				BadgeText = badgeText,
				DescText = descText,
				CueText = cueText
			});
			Button button = LockerDraw.Button(rectTransform, new Color(0.96f, 0.25f, 0.37f, 0.08f));
			AuditionPlayItem capItem = auditionPlayItem;
			button.onClick.AddListener(delegate
			{
				ToggleAuditionItemPlayback(capItem);
			});
		}
		hl2CassetteScroll.SetHeight((float)list.Count * 38f + 6f);
		SyncHl2CassettesPlayingVisuals();
	}

	private void SyncHl2CassettesPlayingVisuals()
	{
		bool flag = false;
		for (int i = 0; i < hl2CassetteNodes.Count; i++)
		{
			Hl2CassetteRuntime hl2CassetteRuntime = hl2CassetteNodes[i];
			bool flag2 = IsAuditionItemCurrentlyPlaying(hl2CassetteRuntime.ItemId);
			if (flag2)
			{
				flag = true;
			}
			if (hl2CassetteRuntime.ActiveWash != null)
			{
				hl2CassetteRuntime.ActiveWash.color = (flag2 ? new Color(0.96f, 0.25f, 0.37f, 0.14f) : Color.clear);
			}
			if (hl2CassetteRuntime.LeftBar != null)
			{
				hl2CassetteRuntime.LeftBar.color = (flag2 ? LockerDraw.C(244, 63, 94) : Color.clear);
			}
			if (hl2CassetteRuntime.NumText != null)
			{
				hl2CassetteRuntime.NumText.color = (flag2 ? LockerDraw.C(253, 164, 175) : new Color(0.58f, 0.64f, 0.72f, 0.5f));
			}
			if (hl2CassetteRuntime.BadgeText != null)
			{
				hl2CassetteRuntime.BadgeText.color = (flag2 ? LockerDraw.C(byte.MaxValue, 241, 242) : LockerDraw.C(214, 224, 238));
			}
			if (hl2CassetteRuntime.DescText != null)
			{
				hl2CassetteRuntime.DescText.color = (flag2 ? LockerDraw.C(253, 164, 175) : LockerDraw.C(116, 132, 156));
			}
			if (hl2CassetteRuntime.CueText != null)
			{
				hl2CassetteRuntime.CueText.text = (flag2 ? "▮▮" : "▷");
				hl2CassetteRuntime.CueText.color = (flag2 ? LockerDraw.C(251, 113, 133) : new Color(0.58f, 0.64f, 0.72f, 0.48f));
			}
		}
		if (hl2OscEq != null)
		{
			hl2OscEq.Playing = flag;
		}
		if (hl2OscTrackText != null)
		{
			hl2OscTrackText.text = ((flag && !string.IsNullOrEmpty(auditionCurrentTitle)) ? auditionCurrentTitle : ExiliumLanguage.Display("点击下方声纹条目解码试听"));
		}
	}

	private void OpenHl2MimicryDrawerOverlay(WardrobeTarget target)
	{
		ResetDollSearch();
		PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.74f);
		StopVoiceAudition();
		hl2DraftMode = EnemyAssignmentMode.Custom;
		hl2JustSaved = false;
		hl2MimicOverlayOpen = true;
		SyncHostileL2StagePreview(target);
		if (hl2MimicOverlayRoot != null)
		{
			RebuildHl2MimicryOverlayContent(target, keepScroll: false);
			hl2MimicOverlayRoot.gameObject.SetActive(value: true);
		}
		RefreshTopGantryState();
	}

	private void RebuildHl2MimicryOverlayContent(WardrobeTarget target, bool keepScroll)
	{
		if (hl2MimicOverlayRoot == null || target == null)
		{
			return;
		}
		float value = ((keepScroll && mimicryAvatarScroll?.Content != null) ? mimicryAvatarScroll.Content.anchoredPosition.y : 0f);
		LockerDraw.Clear(hl2MimicOverlayRoot);
		float num = hl2MimicOverlayRoot.rect.width;
		float num2 = hl2MimicOverlayRoot.rect.height;
		RectTransform rectTransform = LockerDraw.Chamfer(hl2MimicOverlayRoot, "MimicryQuartzGlass", 0f, 0f, num, num2, LockerDraw.C(14, 16, 24, 250), LockerDraw.C(9, 11, 17, 253), LockerDraw.C(251, 191, 36, 175), 10f, 8f, 1.5f, LockerDraw.Gold, raycast: true).rectTransform;
		V5Label(rectTransform, "Title", ExiliumLanguage.Choice("✦ 心智投影幻化烧录矩阵 // 指派【","✦ Assign Doll to [") + target.Name + ExiliumLanguage.Choice("】映射素体","]"), 18f, 12f, 456f, 30f, 14, LockerDraw.C(254, 243, 199), TextAnchor.MiddleLeft, bold: true);
		if (target.AllowCustomPool)
		{
			string caption = (hl2MimicMultiMode ? (ExiliumLanguage.Choice("多人随机池 (","Random pool (") + hl2DraftPool.Count + ExiliumLanguage.Choice(" 人) · 点击切单人",") · Use one")) : ExiliumLanguage.Choice("单人固定定装 · 点击切多人随机池","Fixed · Switch to random"));
			ActionButton(rectTransform, caption, 480f, 11f, 248f, 32f, delegate
			{
				PlayUiSfx(ElmoSfx.PickerTick, 0.66f);
				hl2MimicMultiMode = !hl2MimicMultiMode;
				if (!hl2MimicMultiMode && hl2DraftPool.Count > 1)
				{
					hl2DraftPool = new List<string> { hl2DraftPool[0] };
				}
				hl2JustSaved = false;
				RefreshTopGantryState();
				RebuildHl2MimicryOverlayContent(target, keepScroll: true);
			}, hl2MimicMultiMode, LockerGlyph.Sync);
		}
		else
		{
			V5Label(rectTransform, "SoloTag", ExiliumLanguage.Choice("独立首领个体 · 单人形定装映射","Boss · One Doll"), 480f, 12f, 240f, 30f, 11, LockerDraw.C(252, 211, 77), TextAnchor.MiddleLeft, bold: true);
		}
		RectTransform rectTransform2 = LockerDraw.Chamfer(rectTransform, "DoneBtn", num - 208f, 11f, 190f, 32f, LockerDraw.C(217, 119, 6), LockerDraw.C(146, 64, 14), LockerDraw.C(253, 224, 71), 6f, 4f, 1.2f, null, raycast: true).rectTransform;
		Button button = LockerDraw.Button(rectTransform2, LockerDraw.Gold, selected: true);
		AddCrispShadow(V5Label(rectTransform2, "Txt", ExiliumLanguage.Choice("✓ 锁定卡带返回覆写主机","✓ Lock and return"), 6f, 0f, 178f, 32f, 11, LockerDraw.C(byte.MaxValue, 251, 235), TextAnchor.MiddleCenter, bold: true), Color.black);
		button.onClick.AddListener(CloseHostileMimicryOverlay);
		LockerDraw.Image(rectTransform, "HdrRule", 14f, 54f, num - 28f, 1f, new Color(0.98f, 0.75f, 0.14f, 0.24f));
		List<WardrobeCharacter> list = plugin.Catalog.PlayableCharacters.Where((WardrobeCharacter c) => c != null && !c.selfOnly && c.skins != null && c.skins.Length != 0).ToList();
		if (list.Count == 0)
		{
			return;
		}
		WardrobeCharacter focusChar = list.FirstOrDefault((WardrobeCharacter c) => c.id == hl2MimicFocusCharId) ?? ((hl2DraftPool.Count <= 0) ? null : plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0])?.Character) ?? list[0];
		hl2MimicFocusCharId = focusChar.id;
		string text = hl2DraftPool.FirstOrDefault((string id2) => plugin.Catalog.FindNonSelfPlayable(id2)?.Character == focusChar);
		WardrobeChoice wardrobeChoice = ((!string.IsNullOrEmpty(text)) ? plugin.Catalog.FindNonSelfPlayable(text) : null) ?? FirstVariantChoice(focusChar, focusChar.skins[0]);
		if (wardrobeChoice != null)
		{
			string id = plugin.Assignments.CoerceEnemyMaskedVariant(wardrobeChoice.Id);
			wardrobeChoice = plugin.Catalog.FindNonSelfPlayable(id) ?? wardrobeChoice;
		}
		float num3 = 64f;
		float h = num2 - num3 - 14f;
		RectTransform rectTransform3 = LockerDraw.Chamfer(rectTransform, "MimicLeftFocus", 14f, num3, 276f, h, LockerDraw.C(16, 20, 30), LockerDraw.C(10, 13, 20), LockerDraw.C(251, 191, 36, 76), 7f, 5f).rectTransform;
		BuildHl2MimicLeftInspector(rectTransform3, 276f, h, target, focusChar, wardrobeChoice);
		float num4 = 302f;
		float num5 = num - num4 - 14f;
		mimicryAvatarScroll = new LockerList(rectTransform, "MimicDollMatrixScroll", num4, num3, num5, h);
		BuildDollSearch(rectTransform, 740f, 11f, num - 960f,
			() => RefreshMimicDollSearch(target, list, focusChar, num5), null);
		DrawMimicCards(target, list.Where(DollMatchesSearch).ToList(), focusChar, num5, value);
	}

	private void DrawMimicCards(WardrobeTarget target, List<WardrobeCharacter> list, WardrobeCharacter focusChar, float num5, float value)
	{
		if (list.Count == 0) DrawDollSearchEmpty(mimicryAvatarScroll, num5);
		float num6 = Mathf.Floor((num5 - 12f - 40f) / 6f);
		float num7 = num6 + 26f;
		for (int num8 = 0; num8 < list.Count; num8++)
		{
			WardrobeCharacter role = list[num8];
			int num9 = num8 / 6;
			float x = (float)(num8 % 6) * (num6 + 8f);
			float y = 2f + (float)num9 * (num7 + 8f);
			int num10 = hl2DraftPool.FindIndex((string id2) => plugin.Catalog.FindNonSelfPlayable(id2)?.Character == role);
			bool flag = num10 >= 0;
			bool flag2 = role == focusChar;
			WardrobeSkin skin = (flag ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[num10]) : null)?.Skin ?? role.skins[0];
			Color border = (flag2 ? LockerDraw.C(252, 211, 77) : (flag ? LockerDraw.C(245, 158, 11) : LockerDraw.C(148, 163, 184, 38)));
			RectTransform rectTransform4 = LockerDraw.Chamfer(mimicryAvatarScroll.Content, "MimicDoll_" + role.id, x, y, num6, num7, LockerDraw.C(18, 22, 32), LockerDraw.C(11, 14, 22), border, 6f, 4f, (flag || flag2) ? 1.6f : 1f, (flag || flag2) ? new Color?(LockerDraw.Gold) : ((Color?)null), raycast: true).rectTransform;
			Button button2 = LockerDraw.Button(rectTransform4, LockerDraw.Row, flag);
			float num11 = num6 - 4f;
			RectTransform rectTransform5 = LockerDraw.Box(rectTransform4, "Mask", 2f, 2f, num11, num11);
			rectTransform5.gameObject.AddComponent<RectMask2D>();
			Texture2D texture2D = HeadTexture(role, skin);
			if (texture2D != null)
			{
				RawImage rawImage = LockerDraw.Box(rectTransform5, "Img", 0f, 0f, num11, num11).gameObject.AddComponent<RawImage>();
				rawImage.raycastTarget = false;
				FitPortrait(rawImage, texture2D, 0.72f);
			}
			if (flag)
			{
				string text2 = (hl2MimicMultiMode ? ("#" + (num10 + 1).ToString("00")) : ExiliumLanguage.Choice("已烧录","Written"));
				Pill(rectTransform4, text2, 5f, 5f, hl2MimicMultiMode ? 34f : 44f, 17f, LockerDraw.C(180, 83, 9), LockerDraw.C(byte.MaxValue, 251, 235), LockerDraw.C(253, 224, 71));
			}
			RectTransform parent = LockerDraw.Box(rectTransform4, "Foot", 2f, num11 + 2f, num11, 22f);
			LockerDraw.Image(parent, "Bg", 0f, 0f, num11, 22f, flag ? LockerDraw.C(146, 64, 14) : LockerDraw.C(14, 18, 26));
			V5Label(parent, "Nm", role.name, 2f, 0f, num11 - 4f, 22f, 11, LockerDraw.Ink, TextAnchor.MiddleCenter, bold: true);
			WardrobeCharacter capRole = role;
			button2.onClick.AddListener(delegate
			{
				PickHl2MimicDoll(capRole, target);
			});
		}
		float num12 = (float)Mathf.CeilToInt((float)list.Count / 6f) * (num7 + 8f) + 10f;
		mimicryAvatarScroll.SetHeight(num12);
		if (value > 0f)
		{
			mimicryAvatarScroll.Content.anchoredPosition = new Vector2(0f, Mathf.Clamp(value, 0f, Mathf.Max(0f, num12 - mimicryAvatarScroll.Height)));
		}
	}

	private void BuildHl2MimicLeftInspector(RectTransform leftCol, float w, float h, WardrobeTarget target, WardrobeCharacter focusChar, WardrobeChoice focusChoice)
	{
		V5Label(leftCol, "FocusHdr", "当前聚焦：" + focusChar.name, 12f, 10f, w - 24f, 22f, 13, LockerDraw.C(254, 243, 199), TextAnchor.MiddleLeft, bold: true);
		RectTransform rectTransform = LockerDraw.Box(leftCol, "TallPreview", 12f, 36f, w - 24f, 224f);
		rectTransform.gameObject.AddComponent<RectMask2D>();
		LockerDraw.Image(rectTransform, "Well", 0f, 0f, w - 24f, 224f, LockerDraw.C(8, 11, 16));
		if (focusChoice != null && UniformStandeeRaw(rectTransform, "Img", focusChoice, w - 24f, 224f, Color.white, 262f, 6f) == null)
		{
			Texture2D texture2D = HeadTexture(focusChar, focusChoice.Skin);
			if (texture2D != null)
			{
				ContainRaw(rectTransform, "Img", texture2D, 0f, 4f, w - 24f, 220f, Color.white, 1f);
			}
		}
		LockerList lockerList = new LockerList(leftCol, "MimicSkinPartScroll", 10f, 268f, w - 16f, h - 278f);
		float num = w - 28f;
		float num2 = 2f;
		V5Label(lockerList.Content, "SkHdr", "作战衣装选择", 2f, num2, num, 20f, 11, LockerDraw.C(252, 211, 77), TextAnchor.MiddleLeft, bold: true);
		num2 += 22f;
		for (int i = 0; i < focusChar.skins.Length; i++)
		{
			WardrobeSkin wardrobeSkin = focusChar.skins[i];
			bool flag = focusChoice != null && focusChoice.Skin == wardrobeSkin;
			RectTransform rectTransform2 = LockerDraw.Chamfer(lockerList.Content, "Sk_" + wardrobeSkin.id, 0f, num2, num, 32f, flag ? LockerDraw.C(146, 64, 14) : LockerDraw.C(18, 23, 34), flag ? LockerDraw.C(110, 48, 10) : LockerDraw.C(12, 16, 24), flag ? LockerDraw.Gold : LockerDraw.Border, 5f, 4f, flag ? 1.3f : 1f, null, raycast: true).rectTransform;
			Button button = LockerDraw.Button(rectTransform2, flag ? LockerDraw.Gold : LockerDraw.Row, flag);
			V5Label(rectTransform2, "Nm", wardrobeSkin.name, 10f, 0f, num - 74f, 32f, 12, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
			V5Label(rectTransform2, "St", flag ? "● 当前" : "选用", num - 64f, 0f, 54f, 32f, 10, flag ? LockerDraw.C(254, 243, 199) : LockerDraw.Muted, TextAnchor.MiddleRight, bold: true);
			WardrobeSkin capSkin = wardrobeSkin;
			button.onClick.AddListener(delegate
			{
				WardrobeChoice wardrobeChoice = FirstVariantChoice(focusChar, capSkin);
				if (wardrobeChoice != null)
				{
					ApplyHl2MimicFocusChoice(wardrobeChoice, target);
				}
			});
			num2 += 36f;
		}
		if (focusChoice?.Skin != null && focusChoice.Skin.id == "base" && (focusChar.id == "gfl2.alva.cn29186" || focusChar.id == "gfl2.voymastina.cn29186"))
		{
			num2 += 6f;
			V5Label(lockerList.Content, "MaskLock", "敌方编成固定佩戴战术面罩", 2f, num2, num, 22f, 10, LockerDraw.C(252, 211, 77), TextAnchor.MiddleLeft, bold: true);
			num2 += 26f;
		}
		else if (focusChoice?.Skin?.groups != null && focusChoice.Skin.groups.Length != 0)
		{
			num2 += 6f;
			V5Label(lockerList.Content, "PtHdr", "战术配饰精细拆装", 2f, num2, num, 20f, 11, LockerDraw.C(252, 211, 77), TextAnchor.MiddleLeft, bold: true);
			num2 += 22f;
			WardrobeSkin activeSkin = focusChoice.Skin;
			for (int num3 = 0; num3 < activeSkin.groups.Length; num3++)
			{
				int num4 = num3;
				WardrobeGroup wardrobeGroup = activeSkin.groups[num4];
				if (wardrobeGroup?.options == null || wardrobeGroup.options.Length == 0)
				{
					continue;
				}
				int num5 = ((focusChoice.Variant?.parts != null && num4 < focusChoice.Variant.parts.Length) ? focusChoice.Variant.parts[num4] : 0);
				V5Label(lockerList.Content, "G_" + num4, wardrobeGroup.name, 2f, num2, num, 18f, 10, LockerDraw.Muted, TextAnchor.MiddleLeft, bold: true);
				num2 += 20f;
				float num6 = 0f;
				for (int num7 = 0; num7 < wardrobeGroup.options.Length; num7++)
				{
					int num8 = num7;
					WardrobeOption wardrobeOption = wardrobeGroup.options[num8];
					bool flag2 = num5 == num8;
					float num9 = Mathf.Floor((num - 6f) * 0.5f);
					if (num6 + num9 > num + 1f)
					{
						num6 = 0f;
						num2 += 30f;
					}
					RectTransform rectTransform3 = LockerDraw.Chamfer(lockerList.Content, "O_" + num4 + "_" + num8, num6, num2, num9, 26f, flag2 ? LockerDraw.C(180, 83, 9) : LockerDraw.C(18, 23, 34), flag2 ? LockerDraw.C(120, 53, 15) : LockerDraw.C(12, 16, 24), flag2 ? LockerDraw.Gold : LockerDraw.Border, 4f, 3f, 1f, null, raycast: true).rectTransform;
					Button button2 = LockerDraw.Button(rectTransform3, flag2 ? LockerDraw.Gold : LockerDraw.Row, flag2);
					V5Label(rectTransform3, "T", wardrobeOption.name, 4f, 0f, num9 - 8f, 26f, 10, LockerDraw.Ink, TextAnchor.MiddleCenter, bold: true);
					WardrobeVariant nextVar = FindMatchingVariant(activeSkin, focusChoice.Variant, num4, num8);
					button2.onClick.AddListener(delegate
					{
						if (nextVar != null)
						{
							WardrobeChoice wardrobeChoice = plugin.Catalog.Find(focusChar.id + "." + activeSkin.id + "." + nextVar.id);
							if (wardrobeChoice != null)
							{
								ApplyHl2MimicFocusChoice(wardrobeChoice, target);
							}
						}
					});
					num6 += num9 + 6f;
				}
				num2 += 32f;
			}
		}
		lockerList.SetHeight(num2 + 8f);
	}

	private void PickHl2MimicDoll(WardrobeCharacter ch, WardrobeTarget target)
	{
		if (ch == null || target == null)
		{
			return;
		}
		PlayUiSfx(ElmoSfx.PickerTick, 0.7f);
		hl2MimicFocusCharId = ch.id;
		WardrobeChoice wardrobeChoice = FirstVariantChoice(ch, ch.skins[0]);
		if (wardrobeChoice == null)
		{
			return;
		}
		string item = plugin.Assignments.CoerceEnemyMaskedVariant(wardrobeChoice.Id);
		if (target.AllowCustomPool && hl2MimicMultiMode)
		{
			int num = hl2DraftPool.FindIndex((string id) => plugin.Catalog.FindNonSelfPlayable(id)?.Character == ch);
			if (num >= 0 && hl2DraftPool.Count > 1)
			{
				hl2DraftPool.RemoveAt(num);
			}
			else if (num < 0)
			{
				hl2DraftPool.Add(item);
			}
		}
		else
		{
			hl2DraftPool = new List<string> { item };
		}
		hl2JustSaved = false;
		SyncHostileL2StagePreview(target);
		RefreshTopGantryState();
		RebuildHl2MimicryOverlayContent(target, keepScroll: true);
	}

	private void ApplyHl2MimicFocusChoice(WardrobeChoice nextChoice, WardrobeTarget target)
	{
		if (nextChoice != null && target != null)
		{
			PlayUiSfx(ElmoSfx.AccSilkSnap);
			string text = plugin.Assignments.CoerceEnemyMaskedVariant(nextChoice.Id);
			int num = hl2DraftPool.FindIndex((string id) => plugin.Catalog.FindNonSelfPlayable(id)?.Character == nextChoice.Character);
			if (num >= 0)
			{
				hl2DraftPool[num] = text;
			}
			else if (target.AllowCustomPool && hl2MimicMultiMode)
			{
				hl2DraftPool.Add(text);
			}
			else
			{
				hl2DraftPool = new List<string> { text };
			}
			hl2JustSaved = false;
			SyncHostileL2StagePreview(target);
			RefreshTopGantryState();
			RebuildHl2MimicryOverlayContent(target, keepScroll: true);
		}
	}

	private void TickHostileCloudAnimations(float dt)
	{
		if (screenState == RefitScreen.L1_Hostile && hostileBlades.Count > 0)
		{
			int num = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
			for (int i = 0; i < hostileBlades.Count; i++)
			{
				HostileFactionBladeRuntime hostileFactionBladeRuntime = hostileBlades[i];
				if (!(hostileFactionBladeRuntime.Root == null))
				{
					float num2 = ((hostileFactionBladeRuntime.CategoryIndex == num) ? 4f : (hostileFactionBladeRuntime.Hovered ? (hostileFactionBladeRuntime.BaseStaggerY - 4f) : hostileFactionBladeRuntime.BaseStaggerY));
					if (Mathf.Abs(hostileFactionBladeRuntime.CurX - hostileFactionBladeRuntime.TargetX) > 0.04f || Mathf.Abs(hostileFactionBladeRuntime.CurY - num2) > 0.04f)
					{
						hostileFactionBladeRuntime.CurX = Mathf.MoveTowards(Mathf.Lerp(hostileFactionBladeRuntime.CurX, hostileFactionBladeRuntime.TargetX, Mathf.Clamp01(dt * 14f)), hostileFactionBladeRuntime.TargetX, 0.03f);
						hostileFactionBladeRuntime.CurY = Mathf.MoveTowards(Mathf.Lerp(hostileFactionBladeRuntime.CurY, num2, Mathf.Clamp01(dt * 14f)), num2, 0.03f);
						hostileFactionBladeRuntime.Root.anchoredPosition = new Vector2(hostileFactionBladeRuntime.CurX, 0f - hostileFactionBladeRuntime.CurY);
					}
				}
			}
		}
		if (screenState == RefitScreen.L2_EnemyVoice && hl2CartInsertElapsed < 0.36f)
		{
			hl2CartInsertElapsed += dt;
			float t = ElmoMotion.EaseSnapOut(Mathf.Clamp01(hl2CartInsertElapsed / 0.28f));
			if (hl2ActiveCartridgeRig != null)
			{
				float num3 = Mathf.Lerp(-18f, 0f, t);
				hl2ActiveCartridgeRig.anchoredPosition = new Vector2(0f, 0f - num3);
			}
			if (hl2ActiveReaderFlash != null)
			{
				float a = Mathf.Sin(Mathf.Clamp01((hl2CartInsertElapsed - 0.08f) / 0.26f) * MathF.PI) * 0.85f;
				hl2ActiveReaderFlash.color = new Color(hl2ActiveReaderFlashColor.r, hl2ActiveReaderFlashColor.g, hl2ActiveReaderFlashColor.b, a);
			}
		}
	}

	private void ResetLoungeHubCachedRefs()
	{
		loungeNavTabs.Clear();
		outfitDrawers.Clear();
		dossierSlips.Clear();
		loungeSubpageHost = null;
		activeLoungeSubpage = null;
		outgoingLoungeSubpage = null;
		activeLoungeGroup = null;
		outgoingLoungeGroup = null;
		loungeCornicePlaqueText = null;
		outfitAccessoryDock = null;
		outfitAccessoryContentGroup = null;
		lastCoverFlowActiveIdx = -999;
		dossierSlipsScroll = null;
		dossierNowTrackTitle = null;
		dossierNowTrackLyric = null;
		dossierNowEq = null;
	}

	private void BuildLoungeHubScreen(RectTransform area, bool keepScroll)
	{
		loungeNavTabs.Clear();
		if (loungeChoice == null)
		{
			loungeChoice = plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
		}
		RectTransform rectTransform = LockerDraw.Box(area, "AtelierCorniceHeader", 0f, 0f, 1208f, 66f);
		LockerDraw.Image(rectTransform, "CorniceRule", 32f, 64f, 1144f, 1f, new Color(0.84f, 0.68f, 0.45f, 0.18f));
		BuildAtelierFolderTab(rectTransform, 0, DollHubTab.Outfit, "01", "衣装");
		BuildAtelierFolderTab(rectTransform, 1, DollHubTab.Archive, "02", "档案");
		BuildAtelierFolderTab(rectTransform, 2, DollHubTab.Gift, "03", "赠礼");
		BuildAtelierFolderTab(rectTransform, 3, DollHubTab.Pack, "04", "携行包");
		RectTransform parent = LockerDraw.Box(rectTransform, "CornicePlaque", 886f, 18f, 290f, 28f);
		LockerDraw.Image(parent, "AmberDot", 282f, 11f, 6f, 6f, LockerDraw.C(232, 168, 88));
		loungeCornicePlaqueText = V5Label(parent, "Txt", "", 0f, 0f, 274f, 28f, 11, new Color(0.84f, 0.73f, 0.56f, 0.54f), TextAnchor.MiddleRight, bold: true, tech: true);
		SyncLoungeFolderTabs(instant: true);
		loungeSubpageHost = LockerDraw.Box(area, "HubSubpagesViewport", 0f, 66f, 1208f, 734f);
		loungeSubpageHost.gameObject.AddComponent<RectMask2D>();
		RenderActiveLoungeSubpage(keepScroll, animateSlide: false, 0f);
	}

	private void BuildAtelierFolderTab(RectTransform header, int index, DollHubTab kind, string number, string title)
	{
		RectTransform rectTransform = LockerDraw.Box(header, "AtelierTab_" + number, 0f, 0f, 158f, 40f);
		LoungeNavTabRuntime t = new LoungeNavTabRuntime
		{
			SlotIndex = index,
			Tab = kind,
			Root = rectTransform,
			IdleRaw = V5Raw(rectTransform, "IdleBg", 0f, 0f, 158f, 40f, "atelier_idle_folder_tab", Color.white),
			ActiveRaw = V5Raw(rectTransform, "ActiveBg", 0f, 0f, 184f, 48f, "atelier_active_folder_tab", Color.clear),
			BottomGlow = LockerDraw.Image(rectTransform, "Gold", 18f, 46f, 148f, 2f, Color.clear),
			NumText = V5Label(rectTransform, "Num", number, 14f, 0f, 24f, 40f, 11, LockerDraw.C(205, 176, 144), TextAnchor.MiddleLeft, bold: true, tech: true, 0),
			LabelText = V5Label(rectTransform, "Lbl", title, 0f, 0f, 158f, 40f, 15, LockerDraw.Ink, TextAnchor.MiddleCenter, bold: true, tech: false, 0)
		};
		loungeNavTabs.Add(t);
		Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			t.Hovered = true;
			SyncLoungeFolderTabs(instant: false);
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			t.Hovered = false;
			if ((bool)t.Root && t.Root.gameObject.activeInHierarchy)
			{
				SyncLoungeFolderTabs(instant: false);
			}
		};
		HitButton(rectTransform).onClick.AddListener(delegate
		{
			SwitchDollHubSubTab(kind);
		});
	}

	private void SyncLoungeFolderTabs(bool instant)
	{
		bool flag = loungeChoice?.Character != null && !DollAffinityStore.IsPlayableDollId(loungeChoice.Character.id);
		foreach (LoungeNavTabRuntime loungeNavTab in loungeNavTabs)
		{
			if ((bool)loungeNavTab.Root)
			{
				bool flag2 = hubTab == loungeNavTab.Tab;
				bool flag3 = flag && (loungeNavTab.Tab == DollHubTab.Gift || loungeNavTab.Tab == DollHubTab.Pack);
				float num = (flag2 ? 184 : 158);
				float num2 = (flag2 ? 48 : 40);
				loungeNavTab.Root.sizeDelta = new Vector2(num, num2);
				loungeNavTab.Root.anchoredPosition = new Vector2((float)(124 + 188 * loungeNavTab.SlotIndex) - num * 0.5f, num2 - 58f);
				loungeNavTab.ActiveRaw.gameObject.SetActive(flag2);
				loungeNavTab.IdleRaw.gameObject.SetActive(!flag2);
				loungeNavTab.BottomGlow.gameObject.SetActive(flag2);
				loungeNavTab.BottomGlow.color = LockerDraw.C(byte.MaxValue, 202, 121, 218);
				loungeNavTab.IdleRaw.color = new Color(1f, 1f, 1f, flag3 ? 0.52f : 1f);
				loungeNavTab.ActiveRaw.color = Color.white;
				loungeNavTab.NumText.rectTransform.sizeDelta = new Vector2(24f, num2);
				loungeNavTab.NumText.color = (flag2 ? LockerDraw.C(141, 106, 64) : LockerDraw.C(207, 171, 122, (byte)(flag3 ? 92u : 204u)));
				loungeNavTab.LabelText.rectTransform.sizeDelta = new Vector2(num, num2);
				loungeNavTab.LabelText.fontSize = (flag2 ? 17 : 15);
				loungeNavTab.LabelText.color = (flag2 ? LockerDraw.C(41, 32, 23) : (flag3 ? LockerDraw.C(164, 146, 119) : (loungeNavTab.Hovered ? Color.white : LockerDraw.C(232, 213, 186))));
			}
		}
		if (loungeCornicePlaqueText != null)
		{
			string text = ((hubTab == DollHubTab.Archive) ? "ELMO CABIN // 心智卷宗与声纹" : ((hubTab == DollHubTab.Gift) ? "ELMO CABIN // 心智契合与赠礼" : ((hubTab == DollHubTab.Pack) ? "ELMO CABIN // 专属战术携行包" : "ELMO CABIN // 步入式衣帽间")));
			loungeCornicePlaqueText.text = ExiliumLanguage.Display(text);
		}
	}

	internal void SwitchDollHubSubTab(DollHubTab nextTab)
	{
		if (nextTab == DollHubTab.Gift || nextTab == DollHubTab.Pack)
		{
			DemoUnavailable();
		}
		else if (hubTab != nextTab)
		{
			PlayUiSfx(ElmoSfx.FolderTabFlip, 0.74f);
			if (nextTab == DollHubTab.Archive)
			{
				PlayUiSfx(ElmoSfx.DossierPaper, 0.64f);
			}
			StopVoiceAudition();
			float slideDir = ((nextTab > hubTab) ? 26f : (-26f));
			hubTab = nextTab;
			if (hubTab == DollHubTab.Archive)
			{
				dossierVoiceCategory = "all";
			}
			SyncLoungeFolderTabs(instant: false);
			RefreshTopGantryState();
			RenderActiveLoungeSubpage(keepScroll: false, animateSlide: true, slideDir);
		}
	}

	private void RenderActiveLoungeSubpage(bool keepScroll, bool animateSlide, float slideDir)
	{
		if (loungeSubpageHost == null)
		{
			return;
		}
		outfitDrawers.Clear();
		dossierSlips.Clear();
		outfitAccessoryDock = null;
		outfitAccessoryContentGroup = null;
		lastCoverFlowActiveIdx = -999;
		dossierSlipsScroll = null;
		dossierNowTrackTitle = null;
		dossierNowTrackLyric = null;
		dossierNowEq = null;
		if (animateSlide && activeLoungeSubpage != null)
		{
			if (outgoingLoungeSubpage != null)
			{
				outgoingLoungeSubpage.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(outgoingLoungeSubpage.gameObject);
			}
			outgoingLoungeSubpage = activeLoungeSubpage;
			outgoingLoungeGroup = activeLoungeGroup;
			if (outgoingLoungeGroup != null)
			{
				outgoingLoungeGroup.interactable = false;
				outgoingLoungeGroup.blocksRaycasts = false;
			}
			activeLoungeSubpage = LockerDraw.Box(loungeSubpageHost, "LoungeSub_" + hubTab, 0f, 0f, 1208f, 734f);
			activeLoungeGroup = activeLoungeSubpage.gameObject.AddComponent<CanvasGroup>();
			activeLoungeGroup.alpha = 0f;
			loungeSubpageAnimElapsed = 0f;
			loungeSubpageDirX = slideDir;
		}
		else
		{
			if (outgoingLoungeSubpage != null)
			{
				outgoingLoungeSubpage.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(outgoingLoungeSubpage.gameObject);
				outgoingLoungeSubpage = null;
				outgoingLoungeGroup = null;
			}
			if (activeLoungeSubpage == null)
			{
				activeLoungeSubpage = LockerDraw.Box(loungeSubpageHost, "LoungeSub_" + hubTab, 0f, 0f, 1208f, 734f);
				activeLoungeGroup = activeLoungeSubpage.gameObject.AddComponent<CanvasGroup>();
			}
			else
			{
				LockerDraw.Clear(activeLoungeSubpage);
				activeLoungeSubpage.name = "LoungeSub_" + hubTab;
			}
			activeLoungeSubpage.anchoredPosition = Vector2.zero;
			activeLoungeGroup.alpha = 1f;
			activeLoungeGroup.interactable = true;
			activeLoungeGroup.blocksRaycasts = true;
			loungeSubpageAnimElapsed = 99f;
		}
		if (hubTab == DollHubTab.Archive)
		{
			BuildLoungeDossierSubpage(activeLoungeSubpage, 1208f, 734f);
		}
		else
		{
			BuildLoungeWardrobeSubpage(activeLoungeSubpage, 1208f, 734f);
		}
	}

	private void BuildLoungeWardrobeSubpage(RectTransform subpage, float viewW, float viewH)
	{
		outfitDrawers.Clear();
		if (loungeChoice?.Character == null)
		{
			return;
		}
		WardrobeCharacter character = loungeChoice.Character;
		WardrobeSkin[] array = character.skins ?? Array.Empty<WardrobeSkin>();
		if (array.Length == 0)
		{
			return;
		}
		RectTransform rectTransform = LockerDraw.Box(subpage, "AtelierWardrobeCabinet", 32f, 8f, 1144f, 562f);
		Image image = rectTransform.gameObject.AddComponent<Image>();
		image.color = new Color(1f, 1f, 1f, 0.002f);
		image.raycastTarget = true;
		Gfl2WheelCatcher gfl2WheelCatcher = rectTransform.gameObject.AddComponent<Gfl2WheelCatcher>();
		gfl2WheelCatcher.Cooldown = 0.2f;
		gfl2WheelCatcher.OnStep = StepLoungeCoverFlow;
		RectTransform parent = LockerDraw.Box(rectTransform, "CoverFlowOrbitStage", 0f, 0f, 1144f, 562f);
		RefitV3SquadSpec characterSquad = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, character.id);
		Texture2D texture2D = ThemeTexture(characterSquad.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
		for (int i = 0; i < array.Length; i++)
		{
			WardrobeSkin wardrobeSkin = array[i];
			string text = (i + 1).ToString("00");
			RectTransform rectTransform2 = LockerDraw.Box(parent, "WardrobeDoor_" + wardrobeSkin.id, 302f, 0f, 540f, 562f);
			rectTransform2.gameObject.AddComponent<RectMask2D>();
			CanvasGroup canvasGroup = rectTransform2.gameObject.AddComponent<CanvasGroup>();
			LockerDraw.Image(rectTransform2, "ClosedBacking", 0f, 0f, 540f, 562f, LockerDraw.C(20, 16, 14));
			LockerDraw.Stretch(rectTransform2.Find("ClosedBacking") as RectTransform);
			Image image2 = V5Sliced(rectTransform2, "ClosetHeroBack", 0f, 0f, 540f, 562f, "atelier_wardrobe_back", new Vector4(88f, 88f, 88f, 88f), Color.white);
			LockerDraw.Stretch(image2.rectTransform);
			RawImage crestRaw = null;
			if (texture2D != null)
			{
				crestRaw = ContainRaw(rectTransform2, "CoutureCrest", texture2D, 338f, 52f, 152f, 152f, new Color(0.95f, 0.82f, 0.62f, 0.065f));
			}
			WardrobeChoice wardrobeChoice = FirstVariantChoice(character, wardrobeSkin);
			if (wardrobeChoice != null)
			{
				plugin.Catalog.Prefetch(wardrobeChoice.Id);
			}
			StandeeAnchorSpec anchor = StandeeAnchorSpec.Identity;
			Texture2D texture2D2 = ((wardrobeChoice != null) ? FullStandeeTexture(wardrobeChoice, out anchor) : null) ?? HeadTexture(character, wardrobeSkin);
			RectTransform rectTransform3 = LockerDraw.Box(rectTransform2, "StandeeViewport", 20f, 24f, 500f, 520f);
			rectTransform3.gameObject.AddComponent<RectMask2D>();
			RawImage rawImage = null;
			if (texture2D2 != null)
			{
				rawImage = LockerDraw.Box(rectTransform3, "StandeeRaw", 0f, 0f, 260f, 520f).gameObject.AddComponent<RawImage>();
				rawImage.texture = texture2D2;
				rawImage.raycastTarget = false;
			}
			Image soffitFlareImg = LockerDraw.Image(rectTransform2, "SoffitFlare", 48f, 36f, 444f, 12f, Color.clear);
			RectTransform rectTransform4 = LockerDraw.Box(rectTransform2, "DressingCurtain", 48f, 44f, 444f, 140f);
			Gfl2SweepBeamGraphic gfl2SweepBeamGraphic = rectTransform4.gameObject.AddComponent<Gfl2SweepBeamGraphic>();
			gfl2SweepBeamGraphic.SetBeamColors(new Color(1f, 0.88f, 0.64f, 0.36f), Color.clear);
			rectTransform4.gameObject.SetActive(value: false);
			RectTransform rectTransform5 = LockerDraw.Box(rectTransform2, "DoorPullStile", 0f, 0f, 36f, 562f);
			Image image3 = V5Sliced(rectTransform5, "StileWood", 0f, 0f, 36f, 562f, "atelier_closed_door_stile", new Vector4(0f, 64f, 0f, 64f), new Color(0.86f, 0.84f, 0.82f, 1f));
			image3.rectTransform.pivot = new Vector2(0.5f, 0.5f);
			LockerDraw.Stretch(image3.rectTransform);
			RectTransform rectTransform6 = LockerDraw.Chamfer(rectTransform5, "StileCodeBadge", 4f, 14f, 28f, 20f, LockerDraw.C(23, 18, 14, 240), LockerDraw.C(16, 12, 10, 245), LockerDraw.C(218, 182, 128, 110), 2f, 2f).rectTransform;
			Text stileCodeText = V5Label(rectTransform6, "Code", text, 0f, 0f, 28f, 20f, 10, LockerDraw.C(226, 196, 150), TextAnchor.MiddleCenter, bold: true, tech: true, 0);
			Image runnerPip = LockerDraw.Image(rectTransform2, "RunnerPip", 0f, 0f, 540f, 2.5f, new Color(0.86f, 0.72f, 0.5f, 0.45f));
			RectTransform rectTransform7 = LockerDraw.Box(rectTransform2, "CollapsedFoot", 0f, 466f, 180f, 96f);
			CanvasGroup canvasGroup2 = rectTransform7.gameObject.AddComponent<CanvasGroup>();
			canvasGroup2.blocksRaycasts = false;
			Gfl2VignetteGraphic gfl2VignetteGraphic = LockerDraw.Box(rectTransform7, "Vig", 0f, 0f, 180f, 96f).gameObject.AddComponent<Gfl2VignetteGraphic>();
			LockerDraw.Stretch(gfl2VignetteGraphic.rectTransform);
			gfl2VignetteGraphic.SetStops(Color.clear, new Color(0.05f, 0.04f, 0.03f, 0.78f), new Color(0.05f, 0.04f, 0.03f, 0.96f), 0.42f);
			Text collapsedSavedDot = V5Label(rectTransform7, "SavedDot", "● 在穿", 14f, 44f, 140f, 18f, 10, LockerDraw.C(234, 179, 102), TextAnchor.MiddleLeft, bold: true);
			Text collapsedNameText = V5Label(rectTransform7, "ColName", wardrobeSkin.name, 14f, 64f, 148f, 24f, 13, LockerDraw.C(208, 192, 172), TextAnchor.MiddleLeft, bold: true);
			Image image4 = V5Sliced(rectTransform2, "ClosetHeroFrontBezel", 0f, 0f, 540f, 562f, "atelier_wardrobe_front_bezel", new Vector4(88f, 88f, 88f, 88f), Color.white);
			LockerDraw.Stretch(image4.rectTransform);
			RectTransform rectTransform8 = LockerDraw.Box(rectTransform2, "AtelierGarmentPlaque", 34f, 446f, 292f, 84f);
			rectTransform8.gameObject.AddComponent<RectMask2D>();
			CanvasGroup canvasGroup3 = rectTransform8.gameObject.AddComponent<CanvasGroup>();
			canvasGroup3.blocksRaycasts = false;
			V5Raw(rectTransform8, "TailorTagBg", 0f, 0f, 292f, 84f, "atelier_tailor_tag", Color.white);
			V5Label(rectTransform8, "Serial", "NO." + text + " // ATELIER", 34f, 9f, 152f, 18f, 10, LockerDraw.C(125, 100, 72), TextAnchor.MiddleLeft, bold: true, tech: true);
			RectTransform parent2 = LockerDraw.Box(rectTransform8, "StateChip", 204f, 9f, 74f, 18f);
			Image plaqueStateBg = LockerDraw.Image(parent2, "Bg", 0f, 0f, 74f, 18f, LockerDraw.C(52, 39, 28, 34));
			Text plaqueStateText = V5Label(parent2, "Txt", "当前穿戴", 2f, 0f, 70f, 18f, 10, LockerDraw.C(92, 68, 43), TextAnchor.MiddleCenter, bold: true);
			V5Label(rectTransform8, "Title", wardrobeSkin.name, 34f, 29f, 244f, 28f, 18, LockerDraw.C(29, 22, 18), TextAnchor.MiddleLeft, bold: true);
			Text plaqueMetaText = V5Label(rectTransform8, "Meta", "", 34f, 57f, 244f, 18f, 11, LockerDraw.C(107, 86, 64), TextAnchor.MiddleLeft, bold: true);
			Image plaqueGlintImg = LockerDraw.Image(rectTransform8, "Glint", -70f, 0f, 56f, 84f, new Color(1f, 0.96f, 0.86f, 0f));
			OutfitDrawerRuntime drt = new OutfitDrawerRuntime
			{
				Index = i,
				Skin = wardrobeSkin,
				Root = rectTransform2,
				Group = canvasGroup,
				BackFrame9s = image2,
				FrontBezel9s = image4,
				ClosedStile9s = image3,
				StileBox = rectTransform5,
				StileCodeText = stileCodeText,
				RunnerPip = runnerPip,
				CrestRaw = crestRaw,
				StandeeViewport = rectTransform3,
				StandeeTex = texture2D2,
				StandeeRaw = rawImage,
				Anchor = anchor,
				CollapsedFootGroup = canvasGroup2,
				CollapsedFootBox = rectTransform7,
				CollapsedSavedDot = collapsedSavedDot,
				CollapsedNameText = collapsedNameText,
				TailorPlaqueBox = rectTransform8,
				TailorPlaqueGroup = canvasGroup3,
				PlaqueStateBg = plaqueStateBg,
				PlaqueStateText = plaqueStateText,
				PlaqueMetaText = plaqueMetaText,
				PlaqueGlintImg = plaqueGlintImg,
				SoffitFlareImg = soffitFlareImg,
				DressingCurtain = gfl2SweepBeamGraphic,
				DressingCurtainBox = rectTransform4
			};
			outfitDrawers.Add(drt);
			Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform2.gameObject.AddComponent<Gfl2HoverCallbacks>();
			gfl2HoverCallbacks.OnEnter = delegate
			{
				drt.Hovered = true;
			};
			gfl2HoverCallbacks.OnExit = delegate
			{
				drt.Hovered = false;
			};
			Button button = HitButton(rectTransform2);
			WardrobeSkin capSkin = wardrobeSkin;
			button.onClick.AddListener(delegate
			{
				SelectLoungeOutfitDrawer(capSkin);
			});
		}
		if (array.Length > 1)
		{
			BuildCoverFlowStepButton(rectTransform, "StepPrev", 4f, 243f, "‹", -1);
			BuildCoverFlowStepButton(rectTransform, "StepNext", 1106f, 243f, "›", 1);
		}
		ComputeCoverFlowOrbitTargets(instant: true);
		SyncWardrobeAccordionVisualsOnly();
		float y = 584f;
		outfitAccessoryDock = LockerDraw.Box(subpage, "CoutureAccessoryConsole", 32f, y, 1144f, 102f);
		RebuildWardrobeAccessoryTray(animateSwap: false);
	}

	private void BuildCoverFlowStepButton(RectTransform parent, string name, float x, float y, string glyph, int delta)
	{
		RectTransform rectTransform = LockerDraw.Chamfer(parent, name, x, y, 34f, 76f, LockerDraw.C(24, 18, 15, 168), LockerDraw.C(16, 12, 10, 198), LockerDraw.C(212, 174, 118, 68), 5f, 5f, 1f, null, raycast: true).rectTransform;
		V5Label(rectTransform, "Glyph", glyph, 0f, -2f, 34f, 76f, 24, LockerDraw.C(232, 196, 144, 196), TextAnchor.MiddleCenter);
		Button button = LockerDraw.Button(rectTransform, LockerDraw.C(46, 34, 26, 220));
		int capDelta = delta;
		button.onClick.AddListener(delegate
		{
			StepLoungeCoverFlow(capDelta);
		});
	}

	private void StepLoungeCoverFlow(int delta)
	{
		int count = outfitDrawers.Count;
		if (count <= 1 || loungeChoice == null)
		{
			return;
		}
		int num = 0;
		for (int i = 0; i < count; i++)
		{
			if (outfitDrawers[i].Skin == loungeChoice.Skin)
			{
				num = i;
				break;
			}
		}
		int index = (num + delta + count) % count;
		SelectLoungeOutfitDrawer(outfitDrawers[index].Skin);
	}

	private void SelectLoungeOutfitDrawer(WardrobeSkin sk)
	{
		if (sk == null || loungeChoice?.Character == null || loungeChoice.Skin == sk)
		{
			return;
		}
		WardrobeChoice wardrobeChoice = FirstVariantChoice(loungeChoice.Character, sk);
		if (wardrobeChoice == null)
		{
			return;
		}
		PlayUiSfx(ElmoSfx.ClosetGlide, 0.76f);
		loungeChoice = wardrobeChoice;
		auditionSelectedChoiceId = wardrobeChoice.Id;
		try
		{
			plugin.PreviewWardrobeChoice(wardrobeChoice.Id);
		}
		catch
		{
		}
		for (int i = 0; i < outfitDrawers.Count; i++)
		{
			if (outfitDrawers[i].Skin == sk)
			{
				outfitDrawers[i].AwakeningTimer = 0f;
			}
		}
		RefreshTopGantryState();
		SyncWardrobeAccordionVisualsOnly();
		RebuildWardrobeAccessoryTray(animateSwap: true);
		EnqueueSystemToast("试穿切换", ExiliumLanguage.Display(loungeChoice.Character.name) + " → 「" + ExiliumLanguage.Display(sk.name) + "」", ExiliumLanguage.Choice("脚步声学：","Footsteps: ") + ExiliumLanguage.Display(WardrobeCatalog.DescribeFootwear(sk.footwear)));
	}

	private void ComputeCoverFlowOrbitTargets(bool instant, float dt = 0.016f)
	{
		int n = outfitDrawers.Count;
		if (n == 0)
		{
			return;
		}
		int activeIdx = 0;
		for (int i = 0; i < n; i++)
		{
			if (outfitDrawers[i].Skin == loungeChoice?.Skin)
			{
				activeIdx = i;
				break;
			}
		}
		for (int j = 0; j < n; j++)
		{
			OutfitDrawerRuntime outfitDrawerRuntime = outfitDrawers[j];
			int num;
			if (n <= 3)
			{
				num = j - activeIdx;
			}
			else
			{
				num = (j - activeIdx + n) % n;
				if (num > n / 2)
				{
					num -= n;
				}
			}
			bool num2 = num == 0;
			int num3 = Mathf.Abs(num);
			float num4;
			float num5;
			float num6;
			float num7;
			float num8;
			float num9;
			if (num2)
			{
				num4 = 0f;
				num5 = 0f;
				num6 = 540f;
				num7 = 562f;
				num8 = 1f;
				num9 = 1f;
			}
			else
			{
				switch (num3)
				{
				case 1:
					num4 = ((num < 0) ? (-316f) : 316f);
					num5 = 32f;
					num6 = 180f;
					num7 = 498f;
					num8 = 1f;
					num9 = 0.86f;
					break;
				case 2:
					num4 = ((num < 0) ? (-432f) : 432f);
					num5 = 64f;
					num6 = 166f;
					num7 = 438f;
					num8 = 1f;
					num9 = 0.7f;
					break;
				default:
					num4 = ((num < 0) ? (-180f) : 180f);
					num5 = 92f;
					num6 = 148f;
					num7 = 380f;
					num8 = 0f;
					num9 = 0.45f;
					break;
				}
			}
			float num10 = 572f + num4 - num6 * 0.5f;
			float num11 = (num2 ? 1f : 0f);
			float num12 = ((!num2 && num8 > 0.5f && outfitDrawerRuntime.Hovered) ? 1f : 0f);
			float num13 = num5 - num12 * 8f;
			if (!instant)
			{
				if (Mathf.Abs(outfitDrawerRuntime.CurX - num10) < 0.05f && Mathf.Abs(outfitDrawerRuntime.CurY - num13) < 0.05f && Mathf.Abs(outfitDrawerRuntime.CurW - num6) < 0.05f && Mathf.Abs(outfitDrawerRuntime.CurH - num7) < 0.05f && Mathf.Abs(outfitDrawerRuntime.CurAlpha - num8) < 0.002f && Mathf.Abs(outfitDrawerRuntime.ActiveBlend - num11) < 0.002f && Mathf.Abs(outfitDrawerRuntime.HoverBlend - num12) < 0.002f && outfitDrawerRuntime.AwakeningTimer >= 0.74f)
				{
					continue;
				}
				float t = Mathf.Clamp01(dt * 11.2f);
				outfitDrawerRuntime.CurX = Mathf.MoveTowards(Mathf.Lerp(outfitDrawerRuntime.CurX, num10, t), num10, 0.04f);
				outfitDrawerRuntime.CurY = Mathf.MoveTowards(Mathf.Lerp(outfitDrawerRuntime.CurY, num13, t), num13, 0.04f);
				outfitDrawerRuntime.CurW = Mathf.MoveTowards(Mathf.Lerp(outfitDrawerRuntime.CurW, num6, t), num6, 0.04f);
				outfitDrawerRuntime.CurH = Mathf.MoveTowards(Mathf.Lerp(outfitDrawerRuntime.CurH, num7, t), num7, 0.04f);
				outfitDrawerRuntime.CurAlpha = Mathf.MoveTowards(outfitDrawerRuntime.CurAlpha, num8, dt / 0.28f);
				outfitDrawerRuntime.ActiveBlend = Mathf.MoveTowards(outfitDrawerRuntime.ActiveBlend, num11, dt / 0.32f);
				outfitDrawerRuntime.HoverBlend = Mathf.MoveTowards(outfitDrawerRuntime.HoverBlend, num12, dt / 0.18f);
			}
			else
			{
				outfitDrawerRuntime.CurX = num10;
				outfitDrawerRuntime.CurY = num13;
				outfitDrawerRuntime.CurW = num6;
				outfitDrawerRuntime.CurH = num7;
				outfitDrawerRuntime.CurAlpha = num8;
				outfitDrawerRuntime.ActiveBlend = num11;
				outfitDrawerRuntime.HoverBlend = num12;
			}
			outfitDrawerRuntime.Root.anchoredPosition = new Vector2(outfitDrawerRuntime.CurX, 0f - outfitDrawerRuntime.CurY);
			outfitDrawerRuntime.Root.sizeDelta = new Vector2(outfitDrawerRuntime.CurW, outfitDrawerRuntime.CurH);
			if (outfitDrawerRuntime.Group != null)
			{
				outfitDrawerRuntime.Group.alpha = outfitDrawerRuntime.CurAlpha;
				outfitDrawerRuntime.Group.blocksRaycasts = outfitDrawerRuntime.CurAlpha > 0.25f;
				outfitDrawerRuntime.Group.interactable = outfitDrawerRuntime.CurAlpha > 0.25f;
			}
			float activeBlend = outfitDrawerRuntime.ActiveBlend;
			float num14 = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((activeBlend - 0.15f) / 0.85f));
			float num15 = 1f - num14;
			bool flag = num > 0;
			if (outfitDrawerRuntime.BackFrame9s != null)
			{
				outfitDrawerRuntime.BackFrame9s.color = new Color(1f, 1f, 1f, num14);
			}
			if (outfitDrawerRuntime.FrontBezel9s != null)
			{
				outfitDrawerRuntime.FrontBezel9s.color = new Color(1f, 1f, 1f, num14);
			}
			if (outfitDrawerRuntime.CrestRaw != null)
			{
				outfitDrawerRuntime.CrestRaw.color = new Color(0.95f, 0.82f, 0.62f, 0.065f * num14);
			}
			if (outfitDrawerRuntime.RunnerPip != null)
			{
				outfitDrawerRuntime.RunnerPip.rectTransform.sizeDelta = new Vector2(outfitDrawerRuntime.CurW, 2.5f);
				outfitDrawerRuntime.RunnerPip.color = new Color(0.86f, 0.72f, 0.5f, 0.48f * num15);
			}
			if (outfitDrawerRuntime.StileBox != null && outfitDrawerRuntime.ClosedStile9s != null)
			{
				outfitDrawerRuntime.StileBox.anchoredPosition = new Vector2(flag ? (outfitDrawerRuntime.CurW - 36f) : 0f, 0f);
				outfitDrawerRuntime.StileBox.sizeDelta = new Vector2(36f, outfitDrawerRuntime.CurH);
				outfitDrawerRuntime.ClosedStile9s.rectTransform.localScale = new Vector3(flag ? (-1f) : 1f, 1f, 1f);
				outfitDrawerRuntime.ClosedStile9s.color = new Color(0.86f, 0.84f, 0.82f, num15);
				if (outfitDrawerRuntime.StileCodeText != null)
				{
					outfitDrawerRuntime.StileCodeText.color = new Color(0.89f, 0.77f, 0.59f, num15);
				}
			}
			float num16 = Mathf.Lerp(flag ? 2f : 32f, 20f, num14);
			float num17 = Mathf.Lerp(flag ? (outfitDrawerRuntime.CurW - 32f) : (outfitDrawerRuntime.CurW - 2f), outfitDrawerRuntime.CurW - 20f, num14);
			float num18 = Mathf.Lerp(3f, 24f, num14);
			float num19 = Mathf.Lerp(outfitDrawerRuntime.CurH - 2f, outfitDrawerRuntime.CurH - 18f, num14);
			float num20 = Mathf.Max(24f, num17 - num16);
			float y = Mathf.Max(48f, num19 - num18);
			if (outfitDrawerRuntime.StandeeViewport != null)
			{
				outfitDrawerRuntime.StandeeViewport.anchoredPosition = new Vector2(num16, 0f - num18);
				outfitDrawerRuntime.StandeeViewport.sizeDelta = new Vector2(num20, y);
			}
			if (outfitDrawerRuntime.StandeeRaw != null && outfitDrawerRuntime.StandeeTex != null && outfitDrawerRuntime.StandeeTex.height > 0)
			{
				float num21 = (float)outfitDrawerRuntime.StandeeTex.width / (float)outfitDrawerRuntime.StandeeTex.height;
				float num22 = Mathf.Lerp(520f, 554f, num14) * (1f + outfitDrawerRuntime.HoverBlend * 0.022f);
				float num23 = Mathf.Lerp(14f, 8f, num14);
				float num24 = num22 / Mathf.Max(0.18f, outfitDrawerRuntime.Anchor.TcFracH);
				float num25 = num24 * num21;
				float x = num20 * 0.5f - num25 * outfitDrawerRuntime.Anchor.FocalX;
				float num26 = num23 - num24 * outfitDrawerRuntime.Anchor.TcTopY;
				outfitDrawerRuntime.StandeeRaw.rectTransform.anchoredPosition = new Vector2(x, 0f - num26);
				outfitDrawerRuntime.StandeeRaw.rectTransform.sizeDelta = new Vector2(num25, num24);
				float num27 = Mathf.Lerp(num9 * 0.52f + outfitDrawerRuntime.HoverBlend * 0.18f, 1f, num14);
				outfitDrawerRuntime.StandeeRaw.color = new Color(num27, num27 * Mathf.Lerp(0.96f, 1f, num14), num27 * Mathf.Lerp(0.92f, 1f, num14), 1f);
			}
			if (outfitDrawerRuntime.CollapsedFootGroup != null && outfitDrawerRuntime.CollapsedFootBox != null)
			{
				outfitDrawerRuntime.CollapsedFootGroup.alpha = Mathf.Clamp01(1f - activeBlend * 2.2f);
				float x2 = (flag ? Mathf.Max(48f, outfitDrawerRuntime.CurW - 36f) : outfitDrawerRuntime.CurW);
				outfitDrawerRuntime.CollapsedFootBox.anchoredPosition = new Vector2(0f, 0f - (outfitDrawerRuntime.CurH - 96f));
				outfitDrawerRuntime.CollapsedFootBox.sizeDelta = new Vector2(x2, 96f);
				float x3 = ((num < 0) ? 42f : 12f);
				float num28 = Mathf.Max(48f, outfitDrawerRuntime.CurW - 52f);
				if (outfitDrawerRuntime.CollapsedSavedDot != null)
				{
					outfitDrawerRuntime.CollapsedSavedDot.rectTransform.anchoredPosition = new Vector2(x3, -42f);
					if (Mathf.Abs(outfitDrawerRuntime.CollapsedSavedDot.rectTransform.sizeDelta.x - num28) > 0.5f)
					{
						outfitDrawerRuntime.CollapsedSavedDot.rectTransform.sizeDelta = new Vector2(num28, 20f);
					}
				}
				if (outfitDrawerRuntime.CollapsedNameText != null)
				{
					outfitDrawerRuntime.CollapsedNameText.rectTransform.anchoredPosition = new Vector2(x3, -62f);
					if (Mathf.Abs(outfitDrawerRuntime.CollapsedNameText.rectTransform.sizeDelta.x - num28) > 0.5f)
					{
						outfitDrawerRuntime.CollapsedNameText.rectTransform.sizeDelta = new Vector2(num28, 26f);
					}
				}
			}
			if (outfitDrawerRuntime.TailorPlaqueGroup != null && outfitDrawerRuntime.TailorPlaqueBox != null)
			{
				float num29 = Mathf.Clamp01((activeBlend - 0.55f) / 0.45f);
				outfitDrawerRuntime.TailorPlaqueGroup.alpha = num29;
				float num30 = Mathf.Lerp(12f, 0f, ElmoMotion.EaseSuppleOut(num29));
				outfitDrawerRuntime.TailorPlaqueBox.anchoredPosition = new Vector2(34f, 0f - (outfitDrawerRuntime.CurH - 116f + num30));
			}
			if (!(outfitDrawerRuntime.AwakeningTimer < 0.72f))
			{
				continue;
			}
			outfitDrawerRuntime.AwakeningTimer += dt;
			float num31 = Mathf.Clamp01(outfitDrawerRuntime.AwakeningTimer / 0.68f);
			if (outfitDrawerRuntime.SoffitFlareImg != null)
			{
				float a = Mathf.Sin(num31 * MathF.PI) * 0.85f;
				outfitDrawerRuntime.SoffitFlareImg.color = new Color(1f, 0.88f, 0.62f, a);
			}
			if (outfitDrawerRuntime.DressingCurtainBox != null)
			{
				outfitDrawerRuntime.DressingCurtainBox.gameObject.SetActive(num31 < 0.98f);
				outfitDrawerRuntime.DressingCurtainBox.anchoredPosition = new Vector2(48f, 0f - Mathf.Lerp(24f, 360f, ElmoMotion.EaseOutCubic(num31)));
				if (outfitDrawerRuntime.DressingCurtain != null)
				{
					outfitDrawerRuntime.DressingCurtain.SetBeamColors(new Color(1f, 0.9f, 0.68f, (1f - num31) * 0.42f), Color.clear);
				}
			}
			if (outfitDrawerRuntime.PlaqueGlintImg != null)
			{
				float num32 = Mathf.Clamp01((outfitDrawerRuntime.AwakeningTimer - 0.1f) / 0.52f);
				outfitDrawerRuntime.PlaqueGlintImg.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(-64f, 310f, num32), 0f);
				outfitDrawerRuntime.PlaqueGlintImg.color = new Color(1f, 0.97f, 0.88f, Mathf.Sin(num32 * MathF.PI) * 0.55f);
			}
			if (outfitDrawerRuntime.AwakeningTimer >= 0.72f)
			{
				if (outfitDrawerRuntime.SoffitFlareImg != null)
				{
					outfitDrawerRuntime.SoffitFlareImg.color = Color.clear;
				}
				if (outfitDrawerRuntime.DressingCurtainBox != null && outfitDrawerRuntime.DressingCurtainBox.gameObject.activeSelf)
				{
					outfitDrawerRuntime.DressingCurtainBox.gameObject.SetActive(value: false);
				}
				if (outfitDrawerRuntime.PlaqueGlintImg != null)
				{
					outfitDrawerRuntime.PlaqueGlintImg.color = Color.clear;
				}
				outfitDrawerRuntime.AwakeningTimer = 99f;
			}
		}
		if (instant || lastCoverFlowActiveIdx != activeIdx)
		{
			lastCoverFlowActiveIdx = activeIdx;
			List<OutfitDrawerRuntime> list = outfitDrawers.OrderByDescending((OutfitDrawerRuntime d) => (n > 3) ? Mathf.Min((d.Index - activeIdx + n) % n, (activeIdx - d.Index + n) % n) : Mathf.Abs(d.Index - activeIdx)).ToList();
			for (int num33 = 0; num33 < list.Count; num33++)
			{
				list[num33].Root.SetSiblingIndex(num33);
			}
		}
	}

	internal void SyncWardrobeAccordionVisualsOnly()
	{
		if (outfitDrawers.Count == 0 || loungeChoice == null)
		{
			return;
		}
		bool hasUnsavedHubOutfit = HasUnsavedHubOutfit;
		for (int i = 0; i < outfitDrawers.Count; i++)
		{
			OutfitDrawerRuntime outfitDrawerRuntime = outfitDrawers[i];
			bool flag = committedHubChoice != null && committedHubChoice.Character == loungeChoice.Character && committedHubChoice.Skin == outfitDrawerRuntime.Skin;
			if (outfitDrawerRuntime.CollapsedSavedDot != null)
			{
				outfitDrawerRuntime.CollapsedSavedDot.gameObject.SetActive(flag);
			}
			bool flag2 = flag && !hasUnsavedHubOutfit;
			if (outfitDrawerRuntime.PlaqueStateBg != null)
			{
				outfitDrawerRuntime.PlaqueStateBg.color = (flag2 ? LockerDraw.C(52, 39, 28, 36) : LockerDraw.C(184, 93, 30, 240));
			}
			if (outfitDrawerRuntime.PlaqueStateText != null)
			{
				outfitDrawerRuntime.PlaqueStateText.text = ExiliumLanguage.Display(flag2 ? "当前穿戴" : "试穿预览");
				outfitDrawerRuntime.PlaqueStateText.color = (flag2 ? LockerDraw.C(92, 68, 43) : LockerDraw.C(byte.MaxValue, 250, 242));
			}
			WardrobeGroup[] array = outfitDrawerRuntime.Skin.groups ?? Array.Empty<WardrobeGroup>();
			string text = ExiliumLanguage.Display(WardrobeCatalog.DescribeFootwear(outfitDrawerRuntime.Skin.footwear));
			if (outfitDrawerRuntime.PlaqueMetaText != null)
			{
				outfitDrawerRuntime.PlaqueMetaText.text = ((array.Length != 0) ? (array.Length + ExiliumLanguage.Choice(" 组可调配饰 · "," accessory groups · ") + text) : (ExiliumLanguage.Choice("一体成衣剪裁 · ","One-piece outfit · ") + text));
			}
		}
	}

	private void RebuildWardrobeAccessoryTray(bool animateSwap)
	{
		if (outfitAccessoryDock == null || loungeChoice?.Skin == null)
		{
			return;
		}
		LockerDraw.Clear(outfitAccessoryDock);
		WardrobeSkin skin = loungeChoice.Skin;
		WardrobeGroup[] array = skin.groups ?? Array.Empty<WardrobeGroup>();
		bool flag = array.Length == 0;
		RectTransform rectTransform = LockerDraw.Chamfer(outfitAccessoryDock, "ValetShell", 0f, 0f, 1144f, 102f, flag ? LockerDraw.C(20, 15, 13, 165) : LockerDraw.C(24, 18, 15, 228), flag ? LockerDraw.C(14, 11, 10, 195) : LockerDraw.C(15, 11, 10, 244), flag ? LockerDraw.C(206, 168, 114, 42) : LockerDraw.C(218, 180, 124, 88), 5f, 5f).rectTransform;
		LockerDraw.Image(rectTransform, "TopBrassLip", 12f, 0f, 1120f, 1.5f, flag ? new Color(0.85f, 0.71f, 0.49f, 0.22f) : new Color(0.85f, 0.71f, 0.49f, 0.44f));
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "ValetContent", 0f, 0f, 1144f, 102f);
		outfitAccessoryContentGroup = rectTransform2.gameObject.AddComponent<CanvasGroup>();
		if (flag)
		{
			string text = ExiliumLanguage.Display(WardrobeCatalog.DescribeFootwear(skin.footwear));
			LockerDraw.Image(rectTransform2, "LeftHairline", 210f, 50.5f, 110f, 1f, new Color(0.83f, 0.68f, 0.46f, 0.28f));
			LockerDraw.Image(rectTransform2, "RightHairline", 824f, 50.5f, 110f, 1f, new Color(0.83f, 0.68f, 0.46f, 0.28f));
			V5Label(rectTransform2, "OnePieceNote", ExiliumLanguage.Choice("一体成衣剪裁 · 当前衣装无额外可拆装战术配饰 · 脚步声学：","No removable accessories · Footsteps: ") + text, 330f, 34f, 484f, 34f, 12, LockerDraw.C(184, 162, 136), TextAnchor.MiddleCenter, bold: true);
		}
		else
		{
			for (int i = 0; i < 3; i++)
			{
				float num = 60f + (float)i * 360f;
				if (i > 0)
				{
					LockerDraw.Image(rectTransform2, "ZoneDiv_" + i, num - 28f, 20f, 1f, 62f, new Color(0.83f, 0.68f, 0.46f, 0.24f));
				}
				WardrobeGroup wardrobeGroup = ((i < array.Length) ? array[i] : null);
				RectTransform parent = LockerDraw.Box(rectTransform2, "AccZone_" + i, num, 14f, 304f, 74f);
				string value = ((wardrobeGroup != null) ? (ExiliumLanguage.Choice(wardrobeGroup.name + "配饰", ExiliumLanguage.Display(wardrobeGroup.name))) : "固定剪裁槽位");
				V5Label(parent, "Idx", "0" + (i + 1), 2f, 2f, 22f, 20f, 11, LockerDraw.C(214, 169, 108), TextAnchor.MiddleLeft, bold: true, tech: true);
				V5Label(parent, "Lbl", value, 24f, 2f, 278f, 20f, 12, (wardrobeGroup != null) ? LockerDraw.C(196, 174, 146) : LockerDraw.C(128, 114, 98), TextAnchor.MiddleLeft, bold: true);
				int num2 = ((wardrobeGroup != null && loungeChoice.Variant?.parts != null && i < loungeChoice.Variant.parts.Length) ? loungeChoice.Variant.parts[i] : 0);
				for (int j = 0; j < 3; j++)
				{
					float x = (float)j * 104f;
					WardrobeOption wardrobeOption = ((wardrobeGroup?.options != null && j < wardrobeGroup.options.Length) ? wardrobeGroup.options[j] : null);
					RectTransform rectTransform3 = LockerDraw.Box(parent, "Opt_" + j, x, 34f, 96f, 30f);
					if (wardrobeOption == null)
					{
						LockerDraw.Chamfer(rectTransform3, "UnusedGroove", 0f, 0f, 96f, 30f, LockerDraw.C(12, 9, 8, 110), LockerDraw.C(10, 8, 7, 120), LockerDraw.C(206, 168, 114, 20), 4f, 4f);
						V5Label(rectTransform3, "Dash", "—", 0f, 0f, 96f, 30f, 11, LockerDraw.C(120, 106, 92, 96), TextAnchor.MiddleCenter);
						continue;
					}
					bool flag2 = num2 == j;
					if (flag2)
					{
						V5Raw(rectTransform3, "SilkSliderTag", 0f, 0f, 96f, 30f, "atelier_acc_slider_tag", Color.white, raycast: true);
					}
					else
					{
						LockerDraw.Chamfer(rectTransform3, "SuedeGroove", 0f, 0f, 96f, 30f, LockerDraw.C(14, 10, 9, 175), LockerDraw.C(10, 8, 7, 195), LockerDraw.C(206, 168, 114, 38), 4f, 4f, 1f, null, raycast: true);
					}
					Text g = V5Label(rectTransform3, "OptName", wardrobeOption.name, flag2 ? 10f : 6f, 0f, flag2 ? 80f : 84f, 30f, 12, flag2 ? LockerDraw.C(31, 23, 18) : LockerDraw.C(196, 180, 162), TextAnchor.MiddleCenter, flag2);
					if (!flag2)
					{
						AddCrispShadow(g, Color.black);
					}
					Button button = HitButton(rectTransform3);
					int capGrp = i;
					int capOpt = j;
					string capGrpName = wardrobeGroup.name;
					string capOptName = wardrobeOption.name;
					button.onClick.AddListener(delegate
					{
						SelectLoungePartOption(capGrp, capOpt, capGrpName, capOptName);
					});
				}
			}
		}
		if (animateSwap)
		{
			accTraySwapElapsed = 0f;
			outfitAccessoryContentGroup.alpha = 0.35f;
		}
		else
		{
			accTraySwapElapsed = 99f;
			outfitAccessoryContentGroup.alpha = 1f;
		}
	}

	private void SelectLoungePartOption(int groupIdx, int optIdx, string grpName, string optName)
	{
		if (loungeChoice?.Character == null || loungeChoice.Skin == null)
		{
			return;
		}
		WardrobeVariant wardrobeVariant = FindMatchingVariant(loungeChoice.Skin, loungeChoice.Variant, groupIdx, optIdx);
		if (wardrobeVariant == null)
		{
			return;
		}
		WardrobeChoice wardrobeChoice = plugin.Catalog.Find(loungeChoice.Character.id + "." + loungeChoice.Skin.id + "." + wardrobeVariant.id);
		if (wardrobeChoice == null || wardrobeChoice.Id == loungeChoice.Id)
		{
			return;
		}
		PlayUiSfx(ElmoSfx.AccSilkSnap, 0.76f);
		loungeChoice = wardrobeChoice;
		try
		{
			plugin.PreviewWardrobeChoice(wardrobeChoice.Id);
		}
		catch
		{
		}
		OutfitDrawerRuntime outfitDrawerRuntime = outfitDrawers.FirstOrDefault((OutfitDrawerRuntime d) => d.Skin == loungeChoice.Skin);
		if (outfitDrawerRuntime != null)
		{
			StandeeAnchorSpec anchor;
			Texture2D texture2D = FullStandeeTexture(wardrobeChoice, out anchor) ?? HeadTexture(wardrobeChoice.Character, wardrobeChoice.Skin);
			if (texture2D != null && outfitDrawerRuntime.StandeeRaw != null)
			{
				outfitDrawerRuntime.StandeeTex = texture2D;
				outfitDrawerRuntime.StandeeRaw.texture = texture2D;
				outfitDrawerRuntime.Anchor = anchor;
			}
		}
		RefreshTopGantryState();
		SyncWardrobeAccordionVisualsOnly();
		RebuildWardrobeAccessoryTray(animateSwap: false);
		EnqueueSystemToast(ExiliumLanguage.Choice(grpName + "配饰",ExiliumLanguage.Display(grpName)), ExiliumLanguage.Display(loungeChoice.Character.name) + ExiliumLanguage.Choice(" · 已换装「"," · Equipped: ") + ExiliumLanguage.Display(optName) + ExiliumLanguage.Choice("」",""), "左侧 3D 素体已实时同步拆装");
	}

	private void BuildLoungeDossierSubpage(RectTransform subpage, float viewW, float viewH)
	{
		dossierSlips.Clear();
		onAuditionPlaybackStateChanged = SyncDossierSlipsPlayingVisuals;
		if (loungeChoice?.Character != null)
		{
			RectTransform spread = LockerDraw.Box(subpage, "DossierDeskSpread", 32f, 12f, 704f, 688f);
			BuildDossierPhysicalSpread(spread, loungeChoice);
			RectTransform rectTransform = LockerDraw.Chamfer(subpage, "VoiceAcousticCabinet", 764f, 40f, 412f, 652f, LockerDraw.C(28, 21, 18, 248), LockerDraw.C(15, 11, 10, 253), LockerDraw.C(212, 174, 118, 92), 8f, 8f, 1.2f, LockerDraw.C(226, 188, 134, 145)).rectTransform;
			LockerDraw.Image(rectTransform, "TopBrassInlay", 16f, 0f, 380f, 1.5f, new Color(0.88f, 0.73f, 0.5f, 0.52f));
			RectTransform rail = LockerDraw.Box(rectTransform, "VoiceCabinetInner", 16f, 14f, 380f, 624f);
			PopulateDossierFramelessVoiceRail(rail, 380f, 624f, loungeChoice);
		}
	}

	private void BuildDossierPhysicalSpread(RectTransform spread, WardrobeChoice choice)
	{
		WardrobeCharacter character = choice.Character;
		CharacterArchiveEntry characterArchiveEntry = WardrobeArchiveStore.Get(plugin.Catalog.Root, character);
		RefitV3SquadSpec characterSquad = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, character.id);
		Texture2D texture2D = ThemeTexture(characterSquad.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
		string text = character.id.Replace("gfl2.", "").Replace(".cn29186", "").ToUpperInvariant();
		RectTransform rectTransform = LockerDraw.Chamfer(spread, "PersonnelEnvelopeJacket", 8f, 32f, 262f, 624f, LockerDraw.C(39, 31, 26), LockerDraw.C(20, 15, 12), LockerDraw.C(208, 170, 116, 76), 10f, 8f).rectTransform;
		rectTransform.pivot = new Vector2(1f, 0f);
		rectTransform.anchoredPosition = new Vector2(270f, -656f);
		rectTransform.localEulerAngles = new Vector3(0f, 0f, 1.8f);
		LockerDraw.Chamfer(rectTransform, "InnerStitch", 9f, 9f, 244f, 606f, Color.clear, Color.clear, LockerDraw.C(206, 168, 114, 48), 6f);
		V5Label(rectTransform, "JacketSerial", "ELMO // PERSONNEL JACKET", 24f, 28f, 190f, 16f, 10, LockerDraw.C(216, 180, 128, 148), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(rectTransform, "JacketSquad", characterSquad.name, 24f, 48f, 186f, 24f, 15, LockerDraw.C(236, 220, 198, 205), TextAnchor.MiddleLeft, bold: true);
		LockerDraw.Image(rectTransform, "JacketRule", 24f, 78f, 54f, 2f, LockerDraw.C(212, 170, 110, 115));
		if (texture2D != null)
		{
			ContainRaw(rectTransform, "EmbossedCrest", texture2D, 18f, 210f, 154f, 154f, new Color(0.92f, 0.78f, 0.56f, 0.16f));
		}
		LockerDraw.Chamfer(LockerDraw.Chamfer(rectTransform, "CordRivet", 24f, 434f, 22f, 22f, LockerDraw.C(230, 198, 148), LockerDraw.C(124, 92, 52), LockerDraw.C(byte.MaxValue, 238, 206, 160), 9f, 9f).rectTransform, "Hole", 7f, 7f, 8f, 8f, LockerDraw.C(32, 22, 14), LockerDraw.C(32, 22, 14), LockerDraw.C(90, 66, 38), 3f, 3f);
		LockerDraw.Image(rectTransform, "CordString", 48f, 444f, 112f, 1.5f, new Color(0.78f, 0.62f, 0.39f, 0.55f));
		V5Label(rectTransform, "FootCode1", "ARCHIVE // " + text, 24f, 556f, 190f, 16f, 10, LockerDraw.C(196, 166, 126, 110), TextAnchor.MiddleLeft, bold: true, tech: true);
		V5Label(rectTransform, "FootCode2", "B.R.I.E.F. VERIFIED", 24f, 574f, 190f, 16f, 10, LockerDraw.C(196, 166, 126, 90), TextAnchor.MiddleLeft, bold: true, tech: true);
		RectTransform parent = LockerDraw.Box(spread, "DossierMainClipboard", 204f, 0f, 492f, 688f);
		LockerDraw.Box(parent, "LeftDropShadow", -24f, 18f, 32f, 656f).gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(Color.clear, new Color(0f, 0f, 0f, 0.42f), new Color(0f, 0f, 0f, 0.72f), 0.65f);
		float x = Mathf.Round(86.1f);
		float y = Mathf.Round(97.008f);
		float w = Mathf.Round(118.079994f);
		float h = Mathf.Round(165.12f);
		RectTransform rectTransform2 = LockerDraw.Box(parent, "PhotoUnderlay", x, y, w, h);
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		LockerDraw.Image(rectTransform2, "PaperWarmBase", 0f, 0f, w, h, LockerDraw.C(222, 210, 194));
		Texture2D texture2D2 = HeadTexture(character, choice.Skin);
		if (texture2D2 != null)
		{
			RawImage rawImage = LockerDraw.Box(rectTransform2, "PhotoAv", 0f, 0f, w, h).gameObject.AddComponent<RawImage>();
			rawImage.raycastTarget = false;
			FitPortrait(rawImage, texture2D2, 0.76f);
		}
		V5Raw(parent, "FolioCleanPlate", 0f, 0f, 492f, 688f, "dossier_folio_clean", Color.white);
		float x2 = Mathf.Round(218.94f);
		float y2 = Mathf.Round(104.576f);
		float num = Mathf.Round(206.64f);
		RectTransform parent2 = LockerDraw.Box(parent, "IdRegistry", x2, y2, num, 158f);
		if (texture2D != null)
		{
			ContainRaw(parent2, "CampStamp", texture2D, num - 36f, 2f, 34f, 34f, LockerDraw.C(68, 50, 34, 88));
		}
		V5Label(parent2, "DollName", character.name, 0f, 0f, num - 40f, 30f, 22, LockerDraw.C(31, 24, 20), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent2, "DollCode", "ELMO // " + text, 0f, 30f, num - 40f, 16f, 10, LockerDraw.C(140, 112, 81), TextAnchor.MiddleLeft, bold: true, tech: true);
		LockerDraw.Image(parent2, "TopRule", 0f, 52f, num, 1f, LockerDraw.C(116, 92, 66, 64));
		BuildDossierCottonMetaRow(parent2, 0f, 60f, num, "所属编制", character.id.StartsWith("gfl2.enemy.", StringComparison.Ordinal) ? ExiliumLanguage.Term("faction/"+character.id, characterSquad.name) : characterSquad.name, LockerDraw.C(35, 27, 22), dash: true);
		BuildDossierCottonMetaRow(parent2, 0f, 86f, num, "标准武装", ExiliumLanguage.Term("profile_weapon/"+character.id, characterArchiveEntry.weapon), LockerDraw.C(35, 27, 22), dash: true);
		BuildDossierCottonMetaRow(parent2, 0f, 112f, num, "声优档案", ExiliumLanguage.Term("cv/"+character.id, characterArchiveEntry.cv), LockerDraw.C(158, 71, 24), dash: false);
		float x3 = Mathf.Round(87.576004f);
		float y3 = Mathf.Round(277.952f);
		float num2 = Mathf.Round(334.56f);
		float num3 = Mathf.Round(310.97598f);
		LockerList lockerList = new LockerList(parent, "CottonEditorialScroll", x3, y3, num2, num3);
		float num4 = num2 - 10f;
		float num5 = 2f;
		num5 += BuildCottonSectionHeader(lockerList.Content, 0f, num5, num4, "心智侧写", "NEURAL PERSONA");
		string value = HighlightDossierQuotesRichText(ExiliumLanguage.Term("persona/"+character.id, characterArchiveEntry.persona) ?? "");
		float num6 = EstimateMultilineHeight(ExiliumLanguage.Term("persona/"+character.id, characterArchiveEntry.persona) ?? "", num4, 12, 19.5f);
		Text text2 = Label(lockerList.Content, "Persona", value, 0f, num5, num4, num6, 12, LockerDraw.C(42, 33, 27), TextAnchor.UpperLeft);
		text2.supportRichText = true;
		text2.lineSpacing = 1.24f;
		num5 += num6 + 12f;
		num5 += BuildCottonSectionHeader(lockerList.Content, 0f, num5, num4, "履历纪要", "SERVICE RECORD");
		string text3 = ExiliumLanguage.Term("bio/"+character.id, characterArchiveEntry.bio) ?? "";
		float num7 = EstimateMultilineHeight(text3, num4 - 12f, 11, 18.5f);
		LockerDraw.Image(lockerList.Content, "BioBar", 1f, num5 + 2f, 2f, Mathf.Max(14f, num7 - 4f), LockerDraw.C(156, 122, 84, 130));
		Label(lockerList.Content, "Bio", text3, 11f, num5, num4 - 12f, num7, 11, LockerDraw.C(66, 53, 43), TextAnchor.UpperLeft).lineSpacing = 1.24f;
		num5 += num7 + 12f;
		if (!string.IsNullOrEmpty(characterArchiveEntry.greeting))
		{
			bool flag = character.id == "gfl2.commandermale.cn29186";
			VoiceArchiveSupplement.Take value2;
			string id = (flag ? ("tac:" + character.id + ":Ready:0") : (VoiceArchiveSupplement.Arrival.TryGetValue(character.id, out value2) ? ("archive:" + value2.File) : null));
			string modeNote;
			AuditionPlayItem greetItem = GetAuditionItemsForChoice(choice, hostileMode: false, out modeNote).FirstOrDefault((AuditionPlayItem it) => it.AudioReady && it.Id == id && it.Turns.Length == 1 && it.Turns[0].CharId == character.id);
			string value3 = ((greetItem == null) ? "✦ 入列报到铭言" : (flag ? "✦ 整备确认 · 点击试听" : "✦ 入列报到铭言 · 点击试听报到原声"));
			string text4 = ExiliumLanguage.Term("arrival/"+character.id, greetItem?.PreviewSubtitle ?? characterArchiveEntry.greeting).Trim();
			if (!text4.StartsWith("「") && !text4.StartsWith("“"))
			{
				text4 = "「" + text4 + "」";
			}
			float num8 = EstimateMultilineHeight(text4, num4 - 24f, 11, 18f);
			float num9 = 26f + num8 + 8f;
			RectTransform rectTransform3 = LockerDraw.Chamfer(lockerList.Content, "ArrivalCard", 0f, num5, num4, num9, LockerDraw.C(168, 134, 88, 28), LockerDraw.C(168, 134, 88, 20), LockerDraw.C(164, 128, 82, 76), 4f, 4f, 1f, null, raycast: true).rectTransform;
			V5Label(rectTransform3, "Hdr", value3, 10f, 5f, num4 - 20f, 16f, 10, LockerDraw.C(140, 75, 32), TextAnchor.MiddleLeft, bold: true);
			Label(rectTransform3, "Quote", text4, 10f, 23f, num4 - 20f, num8 + 4f, 11, LockerDraw.C(44, 34, 27), TextAnchor.UpperLeft, bold: true).lineSpacing = 1.2f;
			if (greetItem != null)
			{
				LockerDraw.Button(rectTransform3, LockerDraw.C(168, 134, 88, 48)).onClick.AddListener(delegate
				{
					ToggleAuditionItemPlayback(greetItem);
				});
			}
			num5 += num9 + 6f;
		}
		lockerList.SetHeight(num5 + 4f);
	}

	private void BuildDossierCottonMetaRow(RectTransform parent, float x, float y, float w, string key, string val, Color valCol, bool dash)
	{
		V5Label(parent, "K_" + key, key, x, y, 60f, 20f, 11, LockerDraw.C(124, 104, 83), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent, "V_" + key, string.IsNullOrEmpty(val) ? "—" : val, x + 62f, y, w - 62f, 20f, 12, valCol, TextAnchor.MiddleRight, bold: true);
		if (dash)
		{
			LockerDraw.Image(parent, "D_" + key, x, y + 22f, w, 1f, LockerDraw.C(116, 92, 66, 42));
		}
	}

	private float BuildCottonSectionHeader(RectTransform parent, float x, float y, float w, string title, string enSub)
	{
		RectTransform parent2 = LockerDraw.Box(parent, "CottonSec_" + title, x, y, w, 18f);
		LockerDraw.Image(parent2, "Pip", 0f, 3f, 3f, 12f, LockerDraw.C(164, 74, 28));
		V5Label(parent2, "Cn", title, 9f, 0f, 84f, 18f, 12, LockerDraw.C(140, 63, 25), TextAnchor.MiddleLeft, bold: true);
		V5Label(parent2, "En", enSub, 78f, 1f, 140f, 16f, 9, LockerDraw.C(156, 134, 110), TextAnchor.MiddleLeft, bold: true, tech: true);
		return 22f;
	}

	private static string HighlightDossierQuotesRichText(string raw)
	{
		if (string.IsNullOrEmpty(raw))
		{
			return "";
		}
		return raw.Replace("<", "＜").Replace(">", "＞").Replace("『", "<color=#963b19><b>『")
			.Replace("』", "』</b></color>");
	}

	private static readonly string[] VoiceTabs = { "All", "Daily", "Combat", "Loot", "Injury", "Rescue", "Partner", "Squad", "Refit", "Original", "Radio" };

	private static string DossierVoiceHint =>
		ExiliumLanguage.Choice("支持日常指令、接敌交战、搜撤受创、互救陪伴与小队协同全收录回放","Browse orders, combat, extraction, injury, rescue and squad dialogue.");

    private void PopulateDossierFramelessVoiceRail(RectTransform rail, float w, float h, WardrobeChoice choice)
	{
		LockerDraw.Clear(rail);
		dossierSlips.Clear();
		dossierSlipsScroll = null;
		string modeNote;
		IReadOnlyList<AuditionPlayItem> allItems = GetAuditionItemsForChoice(choice, hostileMode: false, out modeNote);
		List<(string, string)> list = new List<(string, string)>(8);
		bool english = ExiliumLanguage.Active;
        string[] array = english ? VoiceTabs : new[] { "全部", "日常", "交战", "搜撤", "受创", "互救", "陪伴", "协同", "整备", "原声", "电台", "中文" };
        for (int i = 0; i < AuditionCategories.Length; i++)
		{
			string ck = AuditionCategories[i].Key;
			if (ck == "all" || allItems.Any((AuditionPlayItem it) => it.Category == ck))
			{
				list.Add((ck, (i < array.Length) ? array[i] : AuditionCategories[i].Title));
			}
		}
		if (list.All<(string, string)>(((string Key, string Title) c) => c.Key != dossierVoiceCategory))
		{
			dossierVoiceCategory = "all";
		}
		int num = ((dossierVoiceCategory == "all") ? allItems.Count : allItems.Count((AuditionPlayItem it) => it.Category == dossierVoiceCategory));
		string value = english ? (dossierVoiceCategory == "all" ? allItems.Count + " clips" : num + " / " + allItems.Count + " clips") : ((dossierVoiceCategory == "all") ? ("收录 " + allItems.Count + " 条 · 原声监听") : ("当前 " + num + " / 共 " + allItems.Count + " 条"));
		float num2 = 0f;
		V5Label(rail, "RailHdr", english ? "Voice Archive" : "声纹归档试听", 2f, num2, w * 0.48f, 20f, 14, LockerDraw.C(214, 197, 176), TextAnchor.MiddleLeft, bold: true);
		V5Label(rail, "RailCnt", value, w * 0.44f, num2, w * 0.56f - 2f, 20f, 11, new Color(0.83f, 0.7f, 0.52f, 0.62f), TextAnchor.MiddleRight, bold: true, tech: true);
		num2 += 28f;
		RectTransform parent = LockerDraw.Box(rail, "NowPlayingTapeStrip", 0f, num2, w, 80f);
		V5Sliced(parent, "TapeBg9s", 0f, 0f, w, 80f, "atelier_tailor_tag", new Vector4(76f, 24f, 36f, 24f), Color.white, raycast: true);
		RectTransform rectTransform = LockerDraw.Chamfer(parent, "PlayBadge", 34f, 14f, 18f, 18f, LockerDraw.C(158, 75, 25), LockerDraw.C(128, 56, 18), LockerDraw.C(224, 168, 118), 9f, 9f).rectTransform;
		V5Label(rectTransform, "Tri", "▸", 1f, 0f, 17f, 18f, 9, LockerDraw.C(byte.MaxValue, 250, 242), TextAnchor.MiddleCenter, bold: true);
		dossierNowTrackTitle = V5Label(parent, "TrackTitle", english ? "Select a clip to listen" : "点击下方声纹条目试听原声", 58f, 11f, w - 146f, 24f, 13, LockerDraw.C(31, 23, 18), TextAnchor.MiddleLeft, bold: true, tech: false, 2);
		dossierNowEq = LockerDraw.Box(parent, "EqBars", w - 82f, 15f, 18f, 16f).gameObject.AddComponent<Gfl2AnimatedEqGraphic>();
		dossierNowEq.color = LockerDraw.C(166, 82, 30);
		dossierNowEq.raycastTarget = false;
		dossierNowEq.Playing = false;
		RectTransform rectTransform2 = LockerDraw.Chamfer(parent, "RandomBtn", w - 58f, 12f, 44f, 22f, LockerDraw.C(56, 40, 28, 38), LockerDraw.C(42, 30, 20, 48), LockerDraw.C(132, 98, 62, 96), 3f, 3f, 1f, null, raycast: true).rectTransform;
		V5Label(rectTransform2, "Txt", "随机", 0f, 0f, 44f, 22f, 10, LockerDraw.C(92, 62, 36), TextAnchor.MiddleCenter, bold: true);
		LockerDraw.Button(rectTransform2, LockerDraw.C(140, 96, 54, 64)).onClick.AddListener(delegate
		{
			IReadOnlyList<AuditionPlayItem> readOnlyList2;
			if (!(dossierVoiceCategory == "all"))
			{
				IReadOnlyList<AuditionPlayItem> readOnlyList = allItems.Where((AuditionPlayItem it) => it.Category == dossierVoiceCategory).ToList();
				readOnlyList2 = readOnlyList;
			}
			else
			{
				readOnlyList2 = allItems;
			}
			IReadOnlyList<AuditionPlayItem> source = readOnlyList2;
			List<AuditionPlayItem> list2 = source.Where((AuditionPlayItem it) => it.AudioReady && (dossierVoiceCategory != "all" || !IsArchiveExtra(it))).ToList();
			List<AuditionPlayItem> list3 = list2.Count > 0 ? list2 : source.ToList();
			if (list3.Count > 0)
			{
				ToggleAuditionItemPlayback(list3[UnityEngine.Random.Range(0, list3.Count)]);
			}
		});
		dossierNowTrackLyric = V5Label(parent, "TrackLyric", DossierVoiceHint, 34f, 44f, w - 48f, 22f, 11, LockerDraw.C(94, 75, 56), TextAnchor.MiddleLeft, bold: false, tech: false, 2);
		if (english)
        {
            dossierNowTrackLyric.horizontalOverflow = HorizontalWrapMode.Wrap;
            dossierNowTrackLyric.verticalOverflow = VerticalWrapMode.Truncate;
            dossierNowTrackLyric.resizeTextForBestFit = true;
            dossierNowTrackLyric.resizeTextMinSize = 9;
            dossierNowTrackLyric.resizeTextMaxSize = 11;
            dossierNowTrackLyric.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 30f);
        }
        num2 += 92f;
        int rows = english ? Math.Max(1, (list.Count + 5) / 6) : 1;
        int columns = Math.Max(1, (list.Count + rows - 1) / rows);
        RectTransform parent2 = LockerDraw.Box(rail, "FramelessCatStrip", 0f, num2, w, 28f * rows);
		LockerDraw.Image(parent2, "BaseRule", 0f, 28f * rows - 1f, w, 1f, new Color(0.83f, 0.68f, 0.46f, 0.16f));
		float num3 = w / columns;
		for (int num4 = 0; num4 < list.Count; num4++)
		{
			(string, string) tuple = list[num4];
			bool flag = dossierVoiceCategory == tuple.Item1;
			RectTransform rectTransform3 = LockerDraw.Box(parent2, "VCat_" + tuple.Item1, (num4 % columns) * num3, (num4 / columns) * 28f, num3, 28f);
			Text tab = V5Label(rectTransform3, "Lbl", tuple.Item2, 0f, 0f, num3, 25f, 12, flag ? LockerDraw.C(248, 232, 206) : LockerDraw.C(176, 156, 136), TextAnchor.MiddleCenter, flag);
			if (english) FitLine(tab, num3 - 3f, 12, 9);
			if (flag)
			{
				LockerDraw.Image(rectTransform3, "ActUnderline", 6f, 26f, num3 - 12f, 2f, LockerDraw.C(228, 182, 114));
			}
			Button button = HitButton(rectTransform3);
			var (capKey, _) = tuple;
			button.onClick.AddListener(delegate
			{
				if (!(dossierVoiceCategory == capKey))
				{
					PlayUiSfx(ElmoSfx.PickerTick, 0.6f);
					dossierVoiceCategory = capKey;
					PopulateDossierFramelessVoiceRail(rail, w, h, choice);
				}
			});
		}
		num2 += 28f * rows + 6f;
		float num5 = h - num2 - 28f;
		LockerDraw.Chamfer(rail, "SuedeTrackWell", 0f, num2 - 2f, w, num5 + 4f, LockerDraw.C(12, 9, 8, 228), LockerDraw.C(9, 7, 6, 242), LockerDraw.C(198, 160, 110, 36), 5f, 5f);
		dossierSlipsScroll = new LockerList(rail, "FramelessVoiceList", 4f, num2, w - 4f, num5);
		RebuildDossierFramelessList(allItems);
		V5Label(rail, "FootL", "VOICEPRINT ARCHIVE // 48KHZ", 2f, h - 20f, w * 0.6f, 18f, 10, new Color(0.82f, 0.71f, 0.56f, 0.58f), TextAnchor.MiddleLeft, bold: true, tech: true);
		RectTransform rectTransform4 = LockerDraw.Box(rail, "StopBtn", w - 72f, h - 22f, 70f, 20f);
		V5Label(rectTransform4, "StopTxt", "■ 停止试听", 0f, 0f, 70f, 20f, 10, LockerDraw.C(218, 186, 144, 210), TextAnchor.MiddleRight, bold: true);
		HitButton(rectTransform4).onClick.AddListener(delegate
		{
			PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
			StopVoiceAudition();
			SyncDossierSlipsPlayingVisuals();
		});
	}

	private void RebuildDossierFramelessList(IReadOnlyList<AuditionPlayItem> allItems)
	{
		if (dossierSlipsScroll?.Content == null)
		{
			return;
		}
		LockerDraw.Clear(dossierSlipsScroll.Content);
		dossierSlips.Clear();
		List<AuditionPlayItem> filtered = ((dossierVoiceCategory == "all") ? allItems.ToList() : allItems.Where((AuditionPlayItem it) => it.Category == dossierVoiceCategory).ToList());
		LockerList view = dossierSlipsScroll;
		int capacity = Mathf.Min(filtered.Count, Mathf.CeilToInt(view.Height / 40f) + 5);
		for (int num = 0; num < capacity; num++)
		{
			float y = (float)num * 40f;
			RectTransform rectTransform = LockerDraw.Box(dossierSlipsScroll.Content, "VTrack_" + num, 0f, y, 364f, 40f);
			Image image = rectTransform.gameObject.AddComponent<Image>();
			image.color = new Color(1f, 1f, 1f, 0.002f);
			image.raycastTarget = true;
			Image activeWash = LockerDraw.Image(rectTransform, "ActiveWash", 0f, 1f, 364f, 38f, Color.clear);
			Image leftBar = LockerDraw.Image(rectTransform, "LeftAmberBar", 0f, 8f, 3f, 24f, Color.clear);
			LockerDraw.Image(rectTransform, "Hairline", 0f, 39f, 364f, 1f, new Color(0.85f, 0.7f, 0.48f, 0.12f));
			Text numText = V5Label(rectTransform, "Num", "", 10f, 0f, 30f, 40f, 11, new Color(0.84f, 0.71f, 0.54f, 0.62f), TextAnchor.MiddleLeft, bold: true, tech: true);
			Text nameText = V5Label(rectTransform, "Name", "", 44f, 0f, 260f, 40f, 12, LockerDraw.C(222, 208, 190), TextAnchor.MiddleLeft, bold: false, tech: false, 2);
			Text cueText = V5Label(rectTransform, "Cue", "▷", 306f, 0f, 50f, 40f, 11, new Color(0.86f, 0.73f, 0.54f, 0.6f), TextAnchor.MiddleRight, bold: true);
			DossierSlipRuntime slip = new DossierSlipRuntime
			{
				Row = rectTransform,
				ActiveWash = activeWash,
				LeftBar = leftBar,
				NumText = numText,
				NameText = nameText,
				CueText = cueText
			};
			dossierSlips.Add(slip);
			LockerDraw.Button(rectTransform, new Color(0.84f, 0.69f, 0.47f, 0.08f)).onClick.AddListener(delegate
			{
				ToggleAuditionItemPlayback(slip.Item);
			});
		}
		int previous = -1;
		view.SetHeight((float)filtered.Count * 40f + 6f);
		view.Scroll.onValueChanged.AddListener(delegate
		{
			BindRows();
		});
		BindRows();
		void BindRows()
		{
			if (view == dossierSlipsScroll && !(view.Content == null) && capacity != 0 && dossierSlips.Count == capacity)
			{
				int num2 = Mathf.Clamp(Mathf.FloorToInt(view.Content.anchoredPosition.y / 40f) - 2, 0, filtered.Count - capacity);
				if (num2 != previous)
				{
					previous = num2;
					for (int i = 0; i < capacity; i++)
					{
						int num3 = num2 + i;
						DossierSlipRuntime dossierSlipRuntime = dossierSlips[i];
						dossierSlipRuntime.Item = filtered[num3];
						dossierSlipRuntime.ItemId = dossierSlipRuntime.Item.Id;
						dossierSlipRuntime.Row.anchoredPosition = new Vector2(0f, (float)(-num3) * 40f);
						dossierSlipRuntime.NumText.text = (num3 + 1).ToString("000");
						string text = dossierSlipRuntime.Item.Title.Replace("（标准好感）", "").Replace("（铭契好感）", "");
						dossierSlipRuntime.NameText.text = ExiliumLanguage.Display(dossierSlipRuntime.Item.Badge) + " · " + text + (dossierSlipRuntime.Item.AudioReady ? "" : ExiliumLanguage.Choice(" (待配音)"," (text only)"));
                        if (ExiliumLanguage.Active) {
                            dossierSlipRuntime.NameText.fontSize = 12;
                            FitLine(dossierSlipRuntime.NameText, 260f, 12, 9);
                        }
                    }
					SyncDossierSlipsPlayingVisuals();
				}
			}
		}
	}

	private void SyncDossierSlipsPlayingVisuals()
	{
		bool flag = IsAuditionItemCurrentlyPlaying(auditionPlayingItemId);
		for (int i = 0; i < dossierSlips.Count; i++)
		{
			DossierSlipRuntime dossierSlipRuntime = dossierSlips[i];
			bool flag2 = IsAuditionItemCurrentlyPlaying(dossierSlipRuntime.ItemId);
			if (dossierSlipRuntime.ActiveWash != null)
			{
				dossierSlipRuntime.ActiveWash.color = (flag2 ? new Color(0.88f, 0.65f, 0.36f, 0.16f) : Color.clear);
			}
			if (dossierSlipRuntime.LeftBar != null)
			{
				dossierSlipRuntime.LeftBar.color = (flag2 ? LockerDraw.C(230, 172, 96) : Color.clear);
			}
			if (dossierSlipRuntime.NumText != null)
			{
				dossierSlipRuntime.NumText.color = (flag2 ? LockerDraw.C(234, 182, 112) : new Color(0.84f, 0.71f, 0.54f, 0.62f));
			}
			if (dossierSlipRuntime.NameText != null)
			{
				dossierSlipRuntime.NameText.color = (flag2 ? LockerDraw.C(250, 240, 224) : LockerDraw.C(222, 208, 190));
				dossierSlipRuntime.NameText.fontStyle = (flag2 ? FontStyle.Bold : FontStyle.Normal);
			}
			if (dossierSlipRuntime.CueText != null)
			{
				dossierSlipRuntime.CueText.text = (flag2 ? ExiliumLanguage.Choice("播放中 ▮▮","Playing ▮▮") : "▷");
				dossierSlipRuntime.CueText.color = (flag2 ? LockerDraw.C(234, 182, 108) : new Color(0.86f, 0.73f, 0.54f, 0.6f));
			}
		}
		if (dossierNowEq != null)
		{
			dossierNowEq.Playing = flag;
		}
		if (dossierNowTrackTitle != null)
		{
			if (flag && !string.IsNullOrEmpty(auditionCurrentTitle))
			{
				dossierNowTrackTitle.text = auditionCurrentTitle;
			}
			else if (!string.IsNullOrEmpty(auditionCurrentTitle))
			{
				dossierNowTrackTitle.text = ExiliumLanguage.Choice("最近试听 · ","Last played · ") + auditionCurrentTitle;
			}
			else
			{
				dossierNowTrackTitle.text = ExiliumLanguage.Choice("点击下方声纹条目试听原声","Select a clip to listen");
			}
		}
		if (dossierNowTrackTitle != null && ExiliumLanguage.Active) {
            dossierNowTrackTitle.fontSize = 13;
            FitLine(dossierNowTrackTitle, dossierNowTrackTitle.rectTransform.rect.width, 13, 10);
        }
        if (dossierNowTrackLyric != null)
        {
            dossierNowTrackLyric.text = !string.IsNullOrEmpty(auditionCurrentSubtitle) ? auditionCurrentSubtitle : DossierVoiceHint;
		}
	}

	private void BuildMiniStepButton(RectTransform parent, string name, float x, float y, string glyph, bool enabled, Action onClick)
	{
		RectTransform rectTransform = LockerDraw.Chamfer(parent, name, x, y, 22f, 20f, LockerDraw.C(22, 16, 14, 195), LockerDraw.C(14, 10, 9, 215), LockerDraw.C(212, 174, 122, (byte)(enabled ? 76 : 28)), 3f, 3f, 1f, null, enabled).rectTransform;
		V5Label(rectTransform, "Txt", glyph, 0f, -1f, 22f, 20f, 13, LockerDraw.C(222, 192, 152, (byte)(enabled ? 230 : 80)), TextAnchor.MiddleCenter, bold: true);
		if (enabled)
		{
			LockerDraw.Button(rectTransform, LockerDraw.C(52, 38, 28, 220)).onClick.AddListener(delegate
			{
				onClick();
			});
		}
	}

	private void TickLoungeHubAnimations(float dt)
	{
		if (screenState != RefitScreen.L2_DollHub)
		{
			return;
		}
		if (loungeSubpageAnimElapsed < 0.34f)
		{
			loungeSubpageAnimElapsed += dt;
			if (outgoingLoungeSubpage != null)
			{
				float num = Mathf.Clamp01(loungeSubpageAnimElapsed / 0.16f);
				if (outgoingLoungeGroup != null)
				{
					outgoingLoungeGroup.alpha = 1f - num;
				}
				outgoingLoungeSubpage.anchoredPosition = new Vector2(Mathf.Lerp(0f, (0f - loungeSubpageDirX) * 0.6f, num), 0f);
				if (num >= 1f)
				{
					outgoingLoungeSubpage.gameObject.SetActive(value: false);
					UnityEngine.Object.Destroy(outgoingLoungeSubpage.gameObject);
					outgoingLoungeSubpage = null;
					outgoingLoungeGroup = null;
				}
			}
			if (activeLoungeSubpage != null && activeLoungeGroup != null)
			{
				float num2 = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(loungeSubpageAnimElapsed / 0.32f));
				activeLoungeGroup.alpha = num2;
				activeLoungeSubpage.anchoredPosition = new Vector2(Mathf.Lerp(loungeSubpageDirX, 0f, num2), 0f);
			}
		}
		if (hubTab != DollHubTab.Outfit)
		{
			return;
		}
		if (outfitDrawers.Count > 0)
		{
			ComputeCoverFlowOrbitTargets(instant: false, dt);
		}
		if (accTraySwapElapsed < 0.3f && outfitAccessoryContentGroup != null)
		{
			accTraySwapElapsed += dt;
			float t = ElmoMotion.EaseOutCubic(Mathf.Clamp01(accTraySwapElapsed / 0.28f));
			outfitAccessoryContentGroup.alpha = Mathf.Lerp(0.35f, 1f, t);
			RectTransform rectTransform = outfitAccessoryContentGroup.transform as RectTransform;
			if (rectTransform != null)
			{
				rectTransform.anchoredPosition = new Vector2(0f, 0f - Mathf.Lerp(6f, 0f, t));
			}
		}
	}

	internal WardrobePage(DestroyerAppearance owner, RectTransform parent)
	{
		plugin = owner;
		host = parent;
		try
		{
			font = Font.CreateDynamicFontFromOSFont(new string[4] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "SimHei" }, 18);
			ownsFont = font != null;
		}
		catch
		{
		}
		if (font == null)
		{
			font = Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault((Font f) => f != null && f.dynamic && f.HasCharacter('整') && f.HasCharacter('备') && f.HasCharacter('芙'));
		}
		EchelonSettings.EnsureLoaded();
		RefitV3MetaStore.EnsureLoaded(plugin.Catalog.Root);
		InitV5FontsAndAudio();
		loungeChoice = plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
		committedHubChoice = loungeChoice;
		page = LockerDraw.Box(host, "GFL2 Elmo Refitting Room v5.3", 0f, 0f, 0f, 0f);
		LockerDraw.Stretch(page);
		Tick();
	}

	private void DemoUnavailable()
	{
		foreach (SystemToastItem systemToast in systemToasts)
		{
			if ((bool)systemToast.Root)
			{
				systemToast.Root.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(systemToast.Root.gameObject);
			}
		}
		systemToasts.Clear();
		EnqueueSystemToast("", "暂未实装", "", "muted");
	}

	internal void Tick()
	{
		if (page == null || host == null)
		{
			return;
		}
		Vector2 size = host.rect.size;
		if (size.x < 4f || size.y < 4f)
		{
			return;
		}
		if (stage == null)
		{
			lastBounds = size;
			Build(size);
			return;
		}
		if ((lastBounds - size).sqrMagnitude > 0.5f)
		{
			lastBounds = size;
			UpdateStageViewportTransform(size);
		}
		float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0005f, 0.05f);
		TickDollSearch();
		TickVoiceAudition();
		TickCoreAnimations(dt);
		TickV5GlobalChoreography(dt);
		TickFriendlyL1Animations(dt);
		TickSignatureViews();
		TickLoungeHubAnimations(dt);
		TickHostileCloudAnimations(dt);
		TickSystemToasts(dt);
	}

	private void UpdateStageViewportTransform(Vector2 bounds)
	{
		if (!(stage == null))
		{
			uiScale = Mathf.Clamp(Mathf.Min(bounds.x / 1208f, bounds.y / 882f), 0.35f, 2.5f);
			width = 1208f;
			height = 882f;
			float num = 1208f * uiScale;
			float num2 = 882f * uiScale;
			float f = Mathf.Max(0f, bounds.x - num - Mathf.Min(12f, Mathf.Max(0f, bounds.x - num)));
			float f2 = Mathf.Max(0f, (bounds.y - num2) * 0.5f);
			stage.anchoredPosition = new Vector2(Mathf.Round(f), 0f - Mathf.Round(f2));
			stage.sizeDelta = new Vector2(1208f, 882f);
			stage.localScale = new Vector3(uiScale, uiScale, 1f);
		}
	}

	private void Build(Vector2 bounds)
	{
		LockerDraw.Clear(page);
		systemToasts.Clear();
		ResetScreenCachedRefs();
		width = 1208f;
		height = 882f;
		stage = LockerDraw.Box(page, "ElmoUIFrame_1208x882", 0f, 0f, 1208f, 882f);
		UpdateStageViewportTransform(bounds);
		Canvas canvas = stage.gameObject.AddComponent<Canvas>();
		canvas.overrideSorting = false;
		canvas.pixelPerfect = false;
		stage.gameObject.AddComponent<GraphicRaycaster>();
		stage.gameObject.AddComponent<RectMask2D>();
		Image image = stage.gameObject.AddComponent<Image>();
		image.color = LockerDraw.C(8, 10, 15);
		image.raycastTarget = true;
		bodyHost = LockerDraw.Box(stage, "StageBody_1208x800", 0f, 82f, 1208f, 800f);
		bodyHost.gameObject.AddComponent<RectMask2D>();
		BuildPersistentStageBackdrops(bodyHost);
		screenPaneHost = LockerDraw.Box(bodyHost, "ScreenPaneHost", 0f, 0f, 1208f, 800f);
		BuildRealmScanOverlay(bodyHost);
		bridgeHost = LockerDraw.Box(stage, "PersistentTopGantry_1208x82", 0f, 0f, 1208f, 82f);
		BuildPersistentTopGantry();
		modalHost = LockerDraw.Box(stage, "ModalOverlayHost", 0f, 0f, 1208f, 882f);
		modalHost.gameObject.SetActive(value: false);
		toastHost = LockerDraw.Box(stage, "SystemToastHost", 427f, 10f, 356f, 54f);
		bool flag = IsHostileScreen(screenState);
		gantryHostileAlpha = (flag ? 1f : 0f);
		backdropElmoAlpha = ((screenState == RefitScreen.L2_CharPicker) ? 0.24f : 0.44f);
		backdropLoungeAlpha = ((screenState == RefitScreen.L2_DollHub) ? 1f : 0f);
		backdropHostileAlpha = (flag ? 1f : 0f);
		SyncPersistentBackdropAlphas();
		RenderCurrentScreen(keepScroll: false, animatePane: false);
	}

	internal void OnSuspended()
	{
		if (screenState == RefitScreen.L1_Friendly)
		{
			activeSlotKey = "self";
		}
		ReleaseSignatureViews(); plugin.PreviewSignature(null,null); plugin.EndSignaturePreview();
		CancelFrontPopup();
		StopVoiceAudition();
		try
		{
			plugin.PreviewWardrobeChoice(null);
		}
		catch
		{
		}
	}

	internal void OnRemounted()
	{
		frameOpenElapsed = 0f;
		ElmoV5SfxEngine.Play(ElmoSfx.HangarOpen);
		if (!(stage != null))
		{
			return;
		}
		RefreshTopGantryState();
		                if (screenState == RefitScreen.L2_Signature)
                {
                    if (IsCommanderSignature) PreviewCommanderOwner();
                    else
                    {
                        try { plugin.PreviewWardrobeChoice(loungeChoice.Id); }
                        catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Refit preview: " + e.Message); }
                        plugin.PreviewSignature(signatureDoll.id, signatureLook);
                    }
                    RenderCurrentScreen(keepScroll: true, animatePane: false);
                }
else if (IsEscortPreview && loungeChoice != null && (screenState == RefitScreen.L2_CharPicker || screenState == RefitScreen.L2_DollHub))
		{
			try
			{
				plugin.PreviewWardrobeChoice(loungeChoice.Id);
				return;
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("Refit preview: " + ex.Message);
				return;
			}
		}
		if (screenState == RefitScreen.L1_Friendly)
		{
			RenderCurrentScreen(keepScroll: true, animatePane: false);
		}
	}

	private void ResetScreenCachedRefs()
	{
		boardScroll = null;
		pickerSquadScroll = null;
		pickerGridScroll = null;
		mimicryAvatarScroll = null;
		auditionLineScroll = null;
		activeScreenPane = null;
		outgoingScreenPane = null;
		activePaneGroup = null;
		outgoingPaneGroup = null;
		activeConduitPulseBead = null;
		ResetFriendlyL1CachedRefs();
		ResetLoungeHubCachedRefs();
		ResetHostileCloudCachedRefs();
	}

	private static bool IsHostileScreen(RefitScreen s)
	{
		if (s != RefitScreen.L1_Hostile && s != RefitScreen.L2_EnemyVoice)
		{
			return s == RefitScreen.L3_EnemyMimicry;
		}
		return true;
	}

	private void BuildPersistentStageBackdrops(RectTransform parent)
	{
		RectTransform parent2 = LockerDraw.Box(parent, "StageBackdrops", 0f, 0f, 1208f, 800f);
		backdropElmoRaw = V4Raw(parent2, "BackdropElmo", 0f, 0f, 1208f, 800f, "stage_backdrop_elmo", new Color(1f, 1f, 1f, 0.44f));
		backdropLoungeRaw = V4Raw(parent2, "BackdropLounge", 0f, 0f, 1208f, 800f, "stage_backdrop_lounge", new Color(1f, 1f, 1f, 0f));
		backdropHostileRaw = V4Raw(parent2, "BackdropHostile", 0f, 0f, 1208f, 800f, "stage_backdrop_hostile", new Color(1f, 1f, 1f, 0f));
		LockerDraw.Box(parent2, "HangarAtmosphereVeil", 0f, 0f, 1208f, 800f).gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(new Color(0.027f, 0.039f, 0.059f, 0.5f), new Color(0.027f, 0.039f, 0.059f, 0.28f), new Color(0.024f, 0.035f, 0.055f, 0.84f), 0.42f);
	}

	private void SyncPersistentBackdropAlphas()
	{
		if (gantryHostileRaw != null)
		{
			gantryHostileRaw.color = new Color(1f, 1f, 1f, gantryHostileAlpha);
		}
		if (backdropElmoRaw != null)
		{
			backdropElmoRaw.color = new Color(1f, 1f, 1f, backdropElmoAlpha);
		}
		if (backdropLoungeRaw != null)
		{
			backdropLoungeRaw.color = new Color(1f, 1f, 1f, backdropLoungeAlpha * 0.78f);
		}
		if (backdropHostileRaw != null)
		{
			backdropHostileRaw.color = new Color(1f, 1f, 1f, backdropHostileAlpha * 0.88f);
		}
	}

	private void BuildPersistentTopGantry()
	{
		LockerDraw.Clear(bridgeHost);
		lastSock1Signature = "";
		lastSock2Signature = "";
		LockerDraw.Image(bridgeHost, "GantryBacking", 0f, 0f, 1208f, 82f, LockerDraw.C(11, 13, 18));
		gantryFriendlyRaw = V4Raw(bridgeHost, "GantryFriendly2x", 0f, 0f, 1208f, 82f, "gantry_friendly_2416x164", Color.white);
		gantryHostileRaw = V4Raw(bridgeHost, "GantryHostile2x", 0f, 0f, 1208f, 82f, "gantry_hostile_2416x164", new Color(1f, 1f, 1f, 0f));
		BuildRoomIdentification();
		RectTransform rectTransform = LockerDraw.Box(bridgeHost, "GantryHexSwitch", 35f, 18.5f, 364.5f, 37.5f);
		gantryHexGraphic = rectTransform.gameObject.AddComponent<Gfl2HexSwitchGraphic>();
		gantryHexGraphic.raycastTarget = true;
		gantryHexGraphic.SetVisual(Color.clear, new Color(1f, 1f, 1f, 0.06f), 1.3f);
		LockerButton lockerButton = rectTransform.gameObject.AddComponent<LockerButton>();
		lockerButton.targetGraphic = gantryHexGraphic;
		LockerDraw.Style(lockerButton, Color.white);
		lockerButton.onClick.AddListener(OnGantryHexSwitchClicked);
		Gfl2HoverCallbacks gfl2HoverCallbacks = rectTransform.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			gantryHexHovered = true;
			RefreshGantryHexHoverVisual();
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			gantryHexHovered = false;
			RefreshGantryHexHoverVisual();
		};
		gantryTooltipBox = LockerDraw.Chamfer(bridgeHost, "GantrySwitchTooltip", 35f, 61f, 308f, 24f, LockerDraw.C(18, 22, 31, 244), LockerDraw.C(11, 14, 20, 248), LockerDraw.BorderBright, 5f, 4f).rectTransform;
		gantryTooltipGroup = gantryTooltipBox.gameObject.AddComponent<CanvasGroup>();
		gantryTooltipGroup.alpha = 0f;
		gantryTooltipGroup.blocksRaycasts = false;
		gantryTooltipGroup.interactable = false;
		gantryTooltipAccent = LockerDraw.Image(gantryTooltipBox, "AccentPip", 0f, 3f, 3f, 18f, LockerDraw.Red);
		gantryTooltipLabel = Label(gantryTooltipBox, "TipTxt", "", 10f, 0f, 292f, 24f, 11, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
		BuildGantrySocket(bridgeHost, "GantrySock1", 862f, 16f, 119f, 43f, out gantrySock1Box, out gantrySock1Highlight, out gantrySock1ContentGroup, out gantrySock1Dot, out gantrySock1Text, OnGantrySocket1Clicked);
		BuildGantrySocket(bridgeHost, "GantrySock2", 1006f, 16f, 161.5f, 43f, out gantrySock2Box, out gantrySock2Highlight, out gantrySock2ContentGroup, out gantrySock2Dot, out gantrySock2Text, OnGantrySocket2Clicked);
	}

	private void BuildGantrySocket(RectTransform parent, string name, float x, float y, float w, float h, out RectTransform sockBox, out Image sockHighlight, out CanvasGroup contentGroup, out Image dotImg, out Text labelTxt, Action onClick)
	{
		sockBox = LockerDraw.Box(parent, name, x, y, w, h);
		Image image = sockBox.gameObject.AddComponent<Image>();
		image.color = new Color(1f, 1f, 1f, 0.002f);
		image.raycastTarget = true;
		Image image2 = LockerDraw.Box(sockBox, "WellGlow", 2f, 7f, w - 4f, 28f).gameObject.AddComponent<Image>();
		image2.color = Color.clear;
		image2.raycastTarget = false;
		sockHighlight = image2;
		RectTransform rectTransform = LockerDraw.Box(sockBox, "Content", 0f, 6f, w, 30f);
		contentGroup = rectTransform.gameObject.AddComponent<CanvasGroup>();
		contentGroup.blocksRaycasts = false;
		dotImg = LockerDraw.Image(rectTransform, "StatusDot", 12f, 11.5f, 7f, 7f, LockerDraw.Green);
		dotImg.gameObject.SetActive(value: false);
		labelTxt = Label(rectTransform, "SockLabel", "", 4f, 0f, w - 8f, 30f, 12, LockerDraw.Ink, TextAnchor.MiddleCenter, bold: true);
		labelTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
		AddCrispShadow(labelTxt, new Color(0f, 0f, 0f, 0.92f));
		LockerButton lockerButton = sockBox.gameObject.AddComponent<LockerButton>();
		lockerButton.targetGraphic = image;
		LockerDraw.Style(lockerButton, Color.white);
		lockerButton.onClick.AddListener(delegate
		{
			onClick();
		});
		Image capHl = image2;
		Gfl2HoverCallbacks gfl2HoverCallbacks = sockBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
		gfl2HoverCallbacks.OnEnter = delegate
		{
			Color color = (IsHostileScreen(screenState) ? new Color(0.95f, 0.28f, 0.38f, 0.16f) : new Color(0.96f, 0.52f, 0.18f, 0.16f));
			if (capHl != null && capHl.color.a < 0.15f)
			{
				capHl.color = color;
			}
		};
		gfl2HoverCallbacks.OnExit = delegate
		{
			RefreshTopGantryState();
		};
	}

	private void RefreshGantryHexHoverVisual()
	{
		if (gantryHexGraphic == null)
		{
			return;
		}
		bool flag = IsHostileScreen(screenState);
		if (gantryHexHovered)
		{
			Color stroke = (flag ? LockerDraw.C(251, 146, 60, 235) : LockerDraw.C(251, 113, 133, 235));
			Color fill = (flag ? new Color(0.98f, 0.56f, 0.2f, 0.11f) : new Color(0.96f, 0.26f, 0.36f, 0.12f));
			gantryHexGraphic.SetVisual(fill, stroke, 1.6f);
			if (gantryTooltipAccent != null)
			{
				gantryTooltipAccent.color = (flag ? LockerDraw.AccentBright : LockerDraw.Red);
			}
			if (gantryTooltipLabel != null)
			{
				gantryTooltipLabel.text = (flag ? ExiliumLanguage.Choice("✦ 点击切换回【艾莫号整备室 - 外勤小队】","✦ Return to Field Squad") : ExiliumLanguage.Choice("✦ 点击切换至【艾莫号云机房 - 敌人档案】","✦ Open Enemy Files"));
				gantryTooltipLabel.color = (flag ? LockerDraw.C(byte.MaxValue, 232, 210) : LockerDraw.C(byte.MaxValue, 220, 226));
			}
		}
		else
		{
			gantryHexGraphic.SetVisual(Color.clear, new Color(1f, 1f, 1f, 0.05f), 1.2f);
		}
	}

	private void OnGantryHexSwitchClicked()
	{
		bool currentlyHostile = IsHostileScreen(screenState);
		GuardLeaveCurrentScreen(delegate
		{
			TriggerRealmSwitchScanVfx(!currentlyHostile);
			if (currentlyHostile)
			{
				ReturnToFriendlyL1();
				EnqueueSystemToast("阵营切换", "已切回【艾莫号整备室 · 外勤小队】");
			}
			else
			{
				OpenHostileL1Screen();
				EnqueueSystemToast("云机房接入", "已切入【艾莫号云机房 · 敌人档案】", "可按阵营检阅 68 类敌方作战编组", "hostile");
			}
		});
	}

	internal void RefreshTopGantryState()
	{
		if (bridgeHost == null || gantrySock1Text == null || gantrySock2Text == null)
		{
			return;
		}
		SetRoomIdentification();
		RefreshGantryHexHoverVisual();
		string label = "";
		Color textCol = LockerDraw.C(228, 234, 244);
		Color? dotCol = null;
		Color glowCol = Color.clear;
		string label2 = "";
		Color textCol2 = LockerDraw.Ink;
		Color? dotCol2 = null;
		Color glowCol2 = Color.clear;
		switch (screenState)
		{
case RefitScreen.L2_Signature: label="◁ 返回"; textCol=Ink; label2=SignatureDirty?"应用并返回":"完成整备"; dotCol2=SignatureDirty?Gold:Green; textCol2=Ink; glowCol2=SignatureDirty?C(240,110,30,70):C(42,200,136,45); break;

		case RefitScreen.L1_Friendly:
		{
			string rawRule = plugin.Assignments.GetRawRule("player.remote");
			if (rawRule == "$original")
			{
				label = "联机：原版外观";
				textCol = LockerDraw.C(176, 198, 224);
			}
			else if (!string.IsNullOrEmpty(rawRule) && rawRule != "$sync_pmc")
			{
				WardrobeChoice wardrobeChoice = plugin.Catalog.FindPlayable(rawRule);
				label = ((wardrobeChoice != null) ? (ExiliumLanguage.Choice("指定：","Co-op: ") + ExiliumLanguage.Display(wardrobeChoice.Character.name)) : "联机：指定人形");
				textCol = LockerDraw.AccentBright;
			}
			else
			{
				label = "联机：同步少前";
				textCol = LockerDraw.C(236, 240, 248);
			}
			label2 = "整备完成";
			dotCol2 = LockerDraw.Green;
			textCol2 = LockerDraw.C(236, 253, 245);
			glowCol2 = new Color(0.16f, 0.78f, 0.56f, 0.16f);
			break;
		}
		case RefitScreen.L2_CharPicker:
		{
			label = "◁ 返回";
			textCol = LockerDraw.C(232, 236, 244);
			string text = ((loungeChoice?.Character != null) ? loungeChoice.Character.name : "人形");
			label2 = CanDispatchSearchChoice ? (activeSlotKey == WardrobeAssignments.RemotePlayer ? ExiliumLanguage.Choice("指定外观 · ", "Use ") : ExiliumLanguage.Choice("确认派遣 · ","Assign ")) + ExiliumLanguage.Display(text)
				: ExiliumLanguage.Choice("请选择人形", "Select a Doll");
			textCol2 = LockerDraw.C(byte.MaxValue, 244, 230);
			glowCol2 = new Color(0.95f, 0.44f, 0.12f, 0.28f);
			break;
		}
		case RefitScreen.L2_DollHub:
			label = "◁ 返回";
			textCol = LockerDraw.C(232, 236, 244);
			if (hubTab == DollHubTab.Archive)
			{
				label2 = "查阅完毕";
				dotCol2 = LockerDraw.Green;
				textCol2 = LockerDraw.C(236, 253, 245);
				glowCol2 = new Color(0.16f, 0.78f, 0.56f, 0.15f);
			}
			else if (HasUnsavedHubOutfit || SignatureDirty)
			{
				label2 = "保存方案";
				dotCol2 = LockerDraw.Gold;
				textCol2 = LockerDraw.C(254, 243, 199);
				glowCol2 = new Color(0.96f, 0.64f, 0.14f, 0.24f);
			}
			else
			{
				label2 = "更衣完成";
				dotCol2 = LockerDraw.Green;
				textCol2 = LockerDraw.C(236, 253, 245);
				glowCol2 = new Color(0.16f, 0.78f, 0.56f, 0.16f);
			}
			break;
		case RefitScreen.L1_Hostile:
			if (IsSelectedHostileCategoryAllOriginal())
			{
				label = "本阵营：塔科夫原版";
				textCol = LockerDraw.Cyan;
				glowCol = new Color(0.22f, 0.72f, 0.9f, 0.14f);
			}
			else
			{
				label = "本阵营少前默认";
				textCol = LockerDraw.RedInk;
			}
			label2 = "全敌军少前默认";
			dotCol2 = LockerDraw.Red;
			textCol2 = LockerDraw.C(byte.MaxValue, 228, 232);
			glowCol2 = new Color(0.9f, 0.22f, 0.32f, 0.18f);
			break;
		case RefitScreen.L2_EnemyVoice:
		case RefitScreen.L3_EnemyMimicry:
			label = (hl2MimicOverlayOpen ? "◁ 收起矩阵" : "◁ 返回");
			textCol = LockerDraw.C(244, 226, 230);
			if (IsHostileL2Dirty())
			{
				label2 = "覆写云档";
				dotCol2 = LockerDraw.Gold;
				textCol2 = LockerDraw.C(254, 243, 199);
				glowCol2 = new Color(0.96f, 0.62f, 0.14f, 0.25f);
			}
			else if (hl2JustSaved)
			{
				label2 = "✦ 归档生效";
				textCol2 = LockerDraw.C(209, 250, 229);
				glowCol2 = new Color(0.16f, 0.78f, 0.56f, 0.22f);
			}
			else
			{
				label2 = "调阅完毕";
				dotCol2 = LockerDraw.Red;
				textCol2 = LockerDraw.C(byte.MaxValue, 228, 232);
				glowCol2 = new Color(0.9f, 0.22f, 0.32f, 0.16f);
			}
			break;
		}
		ApplyGantrySocketVisual(1, gantrySock1Box.rect.width, gantrySock1Highlight, gantrySock1Dot, gantrySock1Text, label, textCol, dotCol, glowCol, ref lastSock1Signature, ref sock1SwapTimer);
		ApplyGantrySocketVisual(2, gantrySock2Box.rect.width, gantrySock2Highlight, gantrySock2Dot, gantrySock2Text, label2, textCol2, dotCol2, glowCol2, ref lastSock2Signature, ref sock2SwapTimer);
	}

	private void ApplyGantrySocketVisual(int idx, float sockW, Image hlImg, Image dotImg, Text txt, string label, Color textCol, Color? dotCol, Color glowCol, ref string lastSig, ref float swapTimer)
	{
		label = ExiliumLanguage.Display(label);
		string text = label + "|" + (dotCol.HasValue ? ColorUtility.ToHtmlStringRGBA(dotCol.Value) : "none");
		if (text != lastSig)
		{
			if (!string.IsNullOrEmpty(lastSig))
			{
				swapTimer = 0f;
			}
			lastSig = text;
		}
		if (hlImg != null)
		{
			hlImg.color = glowCol;
		}
		int fontSize = (txt.fontSize = ((label.Length >= 9) ? 11 : 12));
		txt.text = label;
		txt.color = textCol;
		if (dotCol.HasValue)
		{
			dotImg.gameObject.SetActive(value: true);
			dotImg.color = dotCol.Value;
			float num2 = ExiliumLanguage.Active ? Mathf.Min(sockW - 26f, txt.preferredWidth) : EstimateTextWidth(label, fontSize);
			float num3 = 12f + num2;
			float num4 = Mathf.Max(6f, (sockW - num3) * 0.5f);
			dotImg.rectTransform.anchoredPosition = new Vector2(num4, -11.5f);
			txt.alignment = TextAnchor.MiddleLeft;
			txt.rectTransform.anchoredPosition = new Vector2(num4 + 12f, 0f);
			txt.rectTransform.sizeDelta = new Vector2(Mathf.Max(20f, sockW - num4 - 14f), 30f);
		}
		else
		{
			dotImg.gameObject.SetActive(value: false);
			txt.alignment = TextAnchor.MiddleCenter;
			txt.rectTransform.anchoredPosition = new Vector2(4f, 0f);
			txt.rectTransform.sizeDelta = new Vector2(sockW - 8f, 30f);
        }
        if (ExiliumLanguage.Active) FitLine(txt, txt.rectTransform.sizeDelta.x, fontSize, 9);
	}

	private void OnGantrySocket1Clicked()
	{
		PlayEftSound(EUISoundType.ButtonClick);
		switch (screenState)
		{
case RefitScreen.L2_Signature: GuardLeaveCurrentScreen(ReturnToFriendlyL1); break;

		case RefitScreen.L1_Friendly:
			OpenCharacterPicker(WardrobeAssignments.RemotePlayer);
			break;
		case RefitScreen.L2_CharPicker:
			ReturnToFriendlyL1();
			EnqueueSystemToast("返回总览", "已回到【外勤小队】五席编成总览", "", "muted");
			break;
		case RefitScreen.L2_DollHub:
			if (hubTab == DollHubTab.Archive)
			{
				StopVoiceAudition();
				SwitchDollHubSubTab(DollHubTab.Outfit);
				EnqueueSystemToast("返回衣装", ExiliumLanguage.Choice("已回到 ","Back to ") + ExiliumLanguage.Display(loungeChoice?.Character?.name) + ExiliumLanguage.Choice("【02 · 衣装】界面"," · Outfit"), "", "muted");
			}
			else
			{
				GuardLeaveCurrentScreen(delegate
				{
					ReturnToFriendlyL1();
					EnqueueSystemToast("返回总览", "已离开休息室回到【外勤小队】", "", "muted");
				});
			}
			break;
		case RefitScreen.L1_Hostile:
			ToggleSelectedHostileCategoryMode();
			break;
		case RefitScreen.L2_EnemyVoice:
		case RefitScreen.L3_EnemyMimicry:
			if (hl2MimicOverlayOpen)
			{
				CloseHostileMimicryOverlay();
				break;
			}
			GuardLeaveCurrentScreen(delegate
			{
				ReturnToHostileL1();
				EnqueueSystemToast("返回云机房", "已返回【艾莫号云机房 · 敌人档案】", "", "muted");
			});
			break;
		}
	}

	private void OnGantrySocket2Clicked()
	{
		switch (screenState)
		{
case RefitScreen.L2_Signature: if (!SignatureDirty || SaveSignature()) ReturnToFriendlyL1(); break;

		case RefitScreen.L1_Friendly:
			PlayEftSound(EUISoundType.TacticalClothingApply);
			EchelonSettings.Save();
			WardrobeUI.Current?.Close();
			break;
		case RefitScreen.L2_CharPicker:
			ConfirmCharacterPickerDispatch();
			break;
		case RefitScreen.L2_DollHub:
		{
			string chName = loungeChoice?.Character?.name ?? "人形";
			if (hubTab == DollHubTab.Archive)
			{
				PlayEftSound(EUISoundType.ButtonClick);
				GuardLeaveCurrentScreen(delegate
				{
					ReturnToFriendlyL1();
					EnqueueSystemToast("查阅完毕", ExiliumLanguage.Display(chName) + ExiliumLanguage.Choice(" 档案查阅完毕，已返回【外勤小队】"," · Profile closed"), "", "ok");
				});
			}
			else if (HasUnsavedHubOutfit || SignatureDirty)
			{
				CommitCurrentHubOutfit(silentReturn: false);
				EnqueueSystemToast("方案已保存", ExiliumLanguage.Display(chName) + ExiliumLanguage.Choice(" 当前穿搭设为「"," · ") + ExiliumLanguage.Display(loungeChoice?.Skin?.name) + ExiliumLanguage.Choice("」",""), "右上按钮已转为【更衣完成】，再按即退回一级", "ok");
			}
			else
			{
				PlayEftSound(EUISoundType.ButtonClick);
				ReturnToFriendlyL1();
				EnqueueSystemToast("更衣完成", ExiliumLanguage.Display(chName) + ExiliumLanguage.Choice(" 衣装整备就绪，已返回【外勤小队】"," · Outfit ready"), "", "ok");
			}
			break;
		}
		case RefitScreen.L1_Hostile:
		{
			PlayEftSound(EUISoundType.TacticalClothingApply);
			plugin.Assignments.SetAllEnemiesMode(EnemyAssignmentMode.Default);
			WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(activeSlotKey);
			if (wardrobeTarget != null && wardrobeTarget.IsEnemy)
			{
				PreviewEnemyTargetOnStage(wardrobeTarget);
			}
			RefreshTopGantryState();
			RebuildHostileL1GridInPlace();
			EnqueueSystemToast("全局少前覆写", "全部 68 类敌军编组已恢复少前2默认武装", "", "hostile");
			break;
		}
		case RefitScreen.L2_EnemyVoice:
		case RefitScreen.L3_EnemyMimicry:
			HandleHostileL2Socket2Click();
			break;
		}
	}

	private bool RemotePickerReady => PickerPageReady &&
		activeSlotKey == WardrobeAssignments.RemotePlayer && !pickerPreviewPending;

	private void SetRemoteMode(string mode)
	{
		if (!RemotePickerReady) return;
		plugin.Assignments.Assign(WardrobeAssignments.RemotePlayer, mode);
		ReturnToFriendlyL1();
	}

	private void GuardLeaveCurrentScreen(Action nextAction)
	{
		if (IsHostileScreen(screenState) && IsHostileL2Dirty())
		{
			PlayEftSound(EUISoundType.ButtonClick);
			pendingUnsavedDiscardAction = nextAction;
			RenderActiveModals();
		}
		else if (HasUnsavedHubOutfit || SignatureDirty)
		{
			PlayEftSound(EUISoundType.ButtonClick);
			pendingUnsavedDiscardAction = nextAction;
			RenderActiveModals();
		}
		else
		{
			nextAction?.Invoke();
		}
	}

	internal void RenderCurrentScreen(bool keepScroll)
	{
		RenderCurrentScreen(keepScroll, animatePane: false);
	}

	internal void RenderCurrentScreen(bool keepScroll, bool animatePane, float dirX = 0f, float dirY = 10f)
	{
		if (stage == null || screenPaneHost == null)
		{
			return;
		}
		ReleaseSignatureViews();
		if (screenState != RefitScreen.L2_CharPicker && !hl2MimicOverlayOpen) ResetDollSearch();
        if(screenState!=RefitScreen.L2_Signature && (signatureDoll!=null || IsCommanderSignature)) {
            plugin.PreviewSignature(null,null); signatureDoll=null; ClearCommanderSession();
        }
        RefreshTopGantryState();
		if (animatePane && activeScreenPane != null)
		{
			if (outgoingScreenPane != null)
			{
				outgoingScreenPane.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(outgoingScreenPane.gameObject);
			}
			outgoingScreenPane = activeScreenPane;
			outgoingPaneGroup = activePaneGroup;
			if (outgoingPaneGroup != null)
			{
				outgoingPaneGroup.interactable = false;
				outgoingPaneGroup.blocksRaycasts = false;
			}
			activeScreenPane = LockerDraw.Box(screenPaneHost, "ScreenPane_" + screenState, 0f, 0f, 1208f, 800f);
			activePaneGroup = activeScreenPane.gameObject.AddComponent<CanvasGroup>();
			activePaneGroup.alpha = 0f;
			paneAnimElapsed = 0f;
			paneIncomingDirX = dirX;
			paneIncomingDirY = dirY;
		}
		else
		{
			if (outgoingScreenPane != null)
			{
				outgoingScreenPane.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(outgoingScreenPane.gameObject);
				outgoingScreenPane = null;
				outgoingPaneGroup = null;
			}
			if (activeScreenPane == null)
			{
				activeScreenPane = LockerDraw.Box(screenPaneHost, "ScreenPane_" + screenState, 0f, 0f, 1208f, 800f);
				activePaneGroup = activeScreenPane.gameObject.AddComponent<CanvasGroup>();
			}
			else
			{
				LockerDraw.Clear(activeScreenPane);
				activeScreenPane.name = "ScreenPane_" + screenState;
			}
			activeScreenPane.anchoredPosition = Vector2.zero;
			activeScreenPane.localScale = Vector3.one;
			activePaneGroup.alpha = 1f;
			activePaneGroup.interactable = true;
			activePaneGroup.blocksRaycasts = true;
			paneAnimElapsed = 99f;
		}
		boardScroll = null;
		pickerSquadScroll = null;
		pickerGridScroll = null;
		mimicryAvatarScroll = null;
		auditionLineScroll = null;
		ResetFriendlyL1CachedRefs();
		ResetLoungeHubCachedRefs();
		ResetHostileCloudCachedRefs();
		float topOffset = 0f;
		switch (screenState)
		{
case RefitScreen.L2_Signature: BuildSignatureScreen(activeScreenPane); break;

		case RefitScreen.L1_Friendly:
			BuildFriendlyL1Screen(activeScreenPane, topOffset);
			break;
		case RefitScreen.L2_CharPicker:
			BuildFriendlyCharPickerScreen(activeScreenPane, keepScroll);
			break;
		case RefitScreen.L2_DollHub:
			BuildLoungeHubScreen(activeScreenPane, keepScroll);
			break;
		case RefitScreen.L1_Hostile:
			BuildHostileL1Screen(activeScreenPane, keepScroll);
			break;
		case RefitScreen.L2_EnemyVoice:
		case RefitScreen.L3_EnemyMimicry:
			BuildHostileL2Screen(activeScreenPane, keepScroll);
			break;
		}
		RenderActiveModals();
		PruneImages();
	}

	private void TickCoreAnimations(float dt)
	{
		float num = (IsHostileScreen(screenState) ? 1f : 0f);
		float num2 = ((screenState == RefitScreen.L2_DollHub) ? 1f : 0f);
		float num3 = ((num > 0.5f || num2 > 0.5f) ? 0f : ((screenState == RefitScreen.L2_CharPicker) ? 0.24f : 0.44f));
		bool flag = false;
		if (Mathf.Abs(gantryHostileAlpha - num) > 0.002f)
		{
			gantryHostileAlpha = Mathf.MoveTowards(gantryHostileAlpha, num, dt / 0.28f);
			flag = true;
		}
		if (Mathf.Abs(backdropElmoAlpha - num3) > 0.002f)
		{
			backdropElmoAlpha = Mathf.MoveTowards(backdropElmoAlpha, num3, dt / 0.3f);
			flag = true;
		}
		if (Mathf.Abs(backdropHostileAlpha - num) > 0.002f)
		{
			backdropHostileAlpha = Mathf.MoveTowards(backdropHostileAlpha, num, dt / 0.32f);
			flag = true;
		}
		if (Mathf.Abs(backdropLoungeAlpha - num2) > 0.002f)
		{
			backdropLoungeAlpha = Mathf.MoveTowards(backdropLoungeAlpha, num2, dt / 0.32f);
			flag = true;
		}
		if (flag)
		{
			SyncPersistentBackdropAlphas();
		}
		if (gantryTooltipGroup != null)
		{
			float num4 = (gantryHexHovered ? 1f : 0f);
			if (Mathf.Abs(gantryTooltipGroup.alpha - num4) > 0.005f)
			{
				gantryTooltipGroup.alpha = Mathf.MoveTowards(gantryTooltipGroup.alpha, num4, dt / 0.16f);
				gantryTooltipBox.anchoredPosition = new Vector2(35f, 0f - (58f + 3f * gantryTooltipGroup.alpha));
			}
		}
		if (sock1SwapTimer < 1f && gantrySock1ContentGroup != null)
		{
			sock1SwapTimer = Mathf.Min(1f, sock1SwapTimer + dt / 0.15f);
			gantrySock1ContentGroup.alpha = ElmoMotion.EaseOutCubic(sock1SwapTimer);
		}
		if (sock2SwapTimer < 1f && gantrySock2ContentGroup != null)
		{
			sock2SwapTimer = Mathf.Min(1f, sock2SwapTimer + dt / 0.15f);
			gantrySock2ContentGroup.alpha = ElmoMotion.EaseOutCubic(sock2SwapTimer);
		}
		if (paneAnimElapsed < 0.34f)
		{
			paneAnimElapsed += dt;
			if (outgoingScreenPane != null)
			{
				float num5 = Mathf.Clamp01(paneAnimElapsed / 0.17f);
				if (outgoingPaneGroup != null)
				{
					outgoingPaneGroup.alpha = 1f - num5;
				}
				float num6 = Mathf.Lerp(1f, 0.992f, num5);
				outgoingScreenPane.localScale = new Vector3(num6, num6, 1f);
				if (num5 >= 1f)
				{
					outgoingScreenPane.gameObject.SetActive(value: false);
					UnityEngine.Object.Destroy(outgoingScreenPane.gameObject);
					outgoingScreenPane = null;
					outgoingPaneGroup = null;
				}
			}
			if (activeScreenPane != null && activePaneGroup != null)
			{
				float num7 = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(paneAnimElapsed / 0.32f));
				activePaneGroup.alpha = num7;
				activeScreenPane.anchoredPosition = new Vector2(Mathf.Lerp(paneIncomingDirX, 0f, num7), 0f - Mathf.Lerp(paneIncomingDirY, 0f, num7));
			}
		}
		if (modalAnimElapsed < 0.22f && activeModalCanvasGroup != null)
		{
			modalAnimElapsed += dt;
			float num8 = ElmoMotion.EaseSnapOut(Mathf.Clamp01(modalAnimElapsed / 0.2f));
			activeModalCanvasGroup.alpha = num8;
			if (activeModalDialogRect != null)
			{
				float num9 = Mathf.Lerp(0.965f, 1f, num8);
				activeModalDialogRect.localScale = new Vector3(num9, num9, 1f);
			}
		}
	}

	internal void EnqueueSystemToast(string tag, string title, string subtitle = "", string tone = "accent")
	{
		tag = ExiliumLanguage.Display(tag);
		title = ExiliumLanguage.Display(title);
		subtitle = ExiliumLanguage.Display(subtitle);
		if (toastHost == null)
		{
			return;
		}
		while (systemToasts.Count >= 4)
		{
			SystemToastItem systemToastItem = systemToasts[0];
			systemToasts.RemoveAt(0);
			if (systemToastItem.Root != null)
			{
				systemToastItem.Root.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(systemToastItem.Root.gameObject);
			}
		}
		bool flag = !string.IsNullOrWhiteSpace(subtitle);
		float num = (flag ? 50f : 38f);
		Color color = (tone ?? "").ToLowerInvariant() switch
		{
			"ok" => LockerDraw.Green,
			"hostile" => LockerDraw.Red,
			"muted" => LockerDraw.C(148, 163, 184),
			_ => LockerDraw.AccentBright,
		};
		float num2 = (54f - num) * 0.5f;
		if (systemToasts.Count != 0)
		{
			SystemToastItem systemToastItem2 = systemToasts[0];
			systemToastItem2.Duration = Mathf.Min(systemToastItem2.Duration, Mathf.Max(1.05f, Time.unscaledTime - systemToastItem2.SpawnTime + 0.12f));
		}
		RectTransform rectTransform = LockerDraw.Chamfer(toastHost, "SysToast", 18f, num2, 356f, num, LockerDraw.C(20, 24, 34, 242), LockerDraw.C(12, 15, 22, 246), Color.Lerp(color, LockerDraw.Border, 0.45f), 6f, 5f).rectTransform;
		CanvasGroup canvasGroup = rectTransform.gameObject.AddComponent<CanvasGroup>();
		canvasGroup.alpha = 0f;
		canvasGroup.blocksRaycasts = false;
		canvasGroup.interactable = false;
		LockerDraw.Image(rectTransform, "LeftStatus", 0f, 2f, 3.2f, num - 4f, color);
		string value = (string.IsNullOrEmpty(tag) ? (title ?? "") : ("[" + tag + "]  " + title));
		AddCrispShadow(Label(rectTransform, "Hdr", value, 12f, flag ? 2f : 6f, 334f, 22f, 12, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true), Color.black);
		if (flag)
		{
			AddCrispShadow(Label(rectTransform, "Sub", subtitle, 12f, 22f, 334f, 20f, 11, LockerDraw.Muted), Color.black);
		}
		LockerDraw.Image(rectTransform, "TimerTrack", 4f, num - 3.5f, 346f, 2.5f, LockerDraw.C(byte.MaxValue, byte.MaxValue, byte.MaxValue, 22));
		RectTransform rectTransform2 = LockerDraw.Image(rectTransform, "TimerFill", 4f, num - 3.5f, 346f, 2.5f, Color.Lerp(color, LockerDraw.Gold, 0.45f)).rectTransform;
		systemToasts.Add(new SystemToastItem
		{
			Root = rectTransform,
			Group = canvasGroup,
			TimerFill = rectTransform2,
			MaxTimerWidth = 346f,
			SpawnTime = ((systemToasts.Count == 0) ? Time.unscaledTime : (-1f)),
			Duration = 2.6f,
			CurrentY = num2,
			TargetY = num2
		});
	}

	private void TickSystemToasts(float dt)
	{
		if (systemToasts.Count == 0)
		{
			return;
		}
		float unscaledTime = Time.unscaledTime;
		for (int i = 0; i < systemToasts.Count; i++)
		{
			SystemToastItem systemToastItem = systemToasts[i];
			if (systemToastItem.Root == null)
			{
				systemToasts.RemoveAt(i--);
				continue;
			}
			if (i > 0)
			{
				systemToastItem.Group.alpha = 0f;
				continue;
			}
			if (systemToastItem.SpawnTime < 0f)
			{
				systemToastItem.SpawnTime = unscaledTime;
			}
			if (systemToasts.Count > 1)
			{
				systemToastItem.Duration = Mathf.Min(systemToastItem.Duration, 1.3f);
			}
			float num = unscaledTime - systemToastItem.SpawnTime;
			if (num >= systemToastItem.Duration + 0.22f)
			{
				systemToastItem.Root.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(systemToastItem.Root.gameObject);
				systemToasts.RemoveAt(i--);
				continue;
			}
			float num2 = ElmoMotion.EaseSnapOut(Mathf.Clamp01(num / 0.22f));
			float num3 = ((num > systemToastItem.Duration) ? Mathf.Clamp01((num - systemToastItem.Duration) / 0.22f) : 0f);
			float alpha = num2 * (1f - num3);
			float x = (1f - num2) * 18f + num3 * 14f;
			systemToastItem.Group.alpha = alpha;
			systemToastItem.Root.anchoredPosition = new Vector2(x, 0f - systemToastItem.CurrentY);
			float num4 = Mathf.Clamp01(1f - num / systemToastItem.Duration);
			systemToastItem.TimerFill.sizeDelta = new Vector2(systemToastItem.MaxTimerWidth * num4, 2.5f);
		}
	}

	private void Notify(string message)
	{
		if (!string.IsNullOrWhiteSpace(message))
		{
			string text = message.Trim();
			string tag = "系统提示";
			string tone = (IsHostileScreen(screenState) ? "hostile" : "accent");
			if (text.StartsWith("[") && text.IndexOf(']') > 1)
			{
				int num = text.IndexOf(']');
				tag = text.Substring(1, num - 1).Trim();
				text = text.Substring(num + 1).Trim();
			}
			else if (text.Contains("恢复") || text.Contains("原版") || text.Contains("待命"))
			{
				tone = "muted";
			}
			else if (text.Contains("保存") || text.Contains("已切换") || text.Contains("已设") || text.Contains("协同出击"))
			{
				tone = "ok";
			}
			EnqueueSystemToast(tag, text, "", tone);
		}
	}

	private RectTransform TexturedPlate(Transform parent, string name, float x, float y, float w, float h, string plateTheme, Color bgCol, Color borderCol, bool raycast = false)
	{
		RectTransform rectTransform = LockerDraw.Chamfer(parent, name, x, y, w, h, Color.Lerp(bgCol, LockerDraw.Ink, 0.05f), bgCol, borderCol, 7f, 5f, 1f, null, raycast).rectTransform;
		Texture2D texture2D = ThemeTexture(plateTheme);
		if (texture2D != null)
		{
			RawImage rawImage = LockerDraw.Box(rectTransform, "Tex", 2f, 2f, Mathf.Max(0f, w - 4f), Mathf.Max(0f, h - 4f)).gameObject.AddComponent<RawImage>();
			rawImage.texture = texture2D;
			rawImage.color = new Color(1f, 1f, 1f, 0.24f);
			rawImage.raycastTarget = false;
		}
		return rectTransform;
	}

	private Text Label(Transform parent, string name, string value, float x, float y, float w, float h, int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
	{
		value = ExiliumLanguage.Display(value);
		string text = value ?? "";
		bool flag = h <= (float)size * 2.25f && text.IndexOf('\n') < 0;
		float num = (flag ? Mathf.Max(h, (float)size + 8f) : h);
		float y2 = (flag ? (y - (num - h) * 0.5f) : y);
		Text text2 = LockerDraw.Box(parent, name, x, y2, Mathf.Max(1f, w), num).gameObject.AddComponent<Text>();
		text2.font = font;
		text2.fontSize = size;
		text2.fontStyle = (bold ? FontStyle.Bold : FontStyle.Normal);
		text2.text = text;
		text2.color = tint;
		text2.alignment = align;
		text2.raycastTarget = false;
		text2.verticalOverflow = (flag ? VerticalWrapMode.Overflow : VerticalWrapMode.Truncate);
		text2.supportRichText = false;
		if (flag && w >= 20f && EstimateTextWidth(text, size) > w - 3f)
		{
			text2.horizontalOverflow = HorizontalWrapMode.Wrap;
			text2.resizeTextForBestFit = true;
			text2.resizeTextMaxSize = size;
			text2.resizeTextMinSize = Mathf.Max(8, size - 2);
		}
		else
		{
			text2.horizontalOverflow = (flag ? HorizontalWrapMode.Overflow : HorizontalWrapMode.Wrap);
			text2.resizeTextForBestFit = false;
		}
		return text2;
	}

	private RawImage RawIcon(Transform parent, string name, Texture2D tex, float x, float y, float w, float h, Color tint, bool preserveAspect = true)
	{
		if (tex == null)
		{
			return null;
		}
		float x2 = x;
		float y2 = y;
		float num = w;
		float num2 = h;
		if (preserveAspect && tex.width > 0 && tex.height > 0)
		{
			float num3 = (float)tex.width / (float)tex.height;
			float num4 = w / Mathf.Max(1f, h);
			if (num3 > num4)
			{
				num2 = w / num3;
				y2 = y + (h - num2) * 0.5f;
			}
			else
			{
				num = h * num3;
				x2 = x + (w - num) * 0.5f;
			}
		}
		RawImage rawImage = LockerDraw.Box(parent, name, x2, y2, num, num2).gameObject.AddComponent<RawImage>();
		rawImage.texture = tex;
		rawImage.color = tint;
		rawImage.raycastTarget = false;
		return rawImage;
	}

	private Button ActionButton(RectTransform parent, string caption, float x, float y, float w, float h, Action action, bool chosen = false, LockerGlyph? icon = null, bool dangerAccent = false, string themeIcon = null)
	{
		Color top = ((!chosen) ? LockerDraw.C(38, 44, 58) : (dangerAccent ? LockerDraw.C(88, 32, 36) : LockerDraw.C(96, 50, 24)));
		Color color = ((!chosen) ? LockerDraw.C(22, 26, 36) : (dangerAccent ? LockerDraw.RedOn : LockerDraw.On));
		Color border = ((!chosen) ? LockerDraw.Border : (dangerAccent ? LockerDraw.Red : LockerDraw.Accent));
		Color color2 = (dangerAccent ? LockerDraw.Red : LockerDraw.Accent);
		Gfl2ChamferGraphic gfl2ChamferGraphic = LockerDraw.Chamfer(parent, caption, x, y, w, h, top, color, border, 7f, 5f, chosen ? 1.4f : 1f, chosen ? new Color?(color2) : ((Color?)null), raycast: true);
		Button button = LockerDraw.Button(gfl2ChamferGraphic.rectTransform, color, chosen);
		float num = 8f;
		Texture2D texture2D = ((!string.IsNullOrEmpty(themeIcon)) ? ThemeTexture(themeIcon) : null);
		if (texture2D != null)
		{
			RawIcon(gfl2ChamferGraphic.rectTransform, "ThemeIcon", texture2D, 9f, (h - 17f) * 0.5f, 17f, 17f, (!chosen) ? LockerDraw.C(206, 214, 228) : (dangerAccent ? LockerDraw.RedInk : LockerDraw.AccentBright));
			num = 30f;
		}
		else if (icon.HasValue)
		{
			LockerDraw.Icon(gfl2ChamferGraphic.rectTransform, icon.Value, 9f, (h - 15f) * 0.5f, 15f, (!chosen) ? LockerDraw.C(206, 214, 228) : (dangerAccent ? LockerDraw.RedInk : LockerDraw.AccentBright));
			num = 28f;
		}
		bool flag = texture2D != null || icon.HasValue;
		AddCrispShadow(Label(gfl2ChamferGraphic.rectTransform, "Label", caption, num, 0f, w - num - (flag ? 7f : 8f), h, 12, (!chosen) ? LockerDraw.C(232, 237, 246) : (dangerAccent ? LockerDraw.RedInk : LockerDraw.Ink), flag ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, bold: true), new Color(0f, 0f, 0f, 0.85f));
		if (chosen)
		{
			LockerDraw.Image(gfl2ChamferGraphic.rectTransform, "ActiveBar", 0f, h - 2.5f, w - 6f, 2.5f, color2);
		}
		button.onClick.AddListener(delegate
		{
			action();
		});
		return button;
	}

	private void Pill(Transform parent, string text, float x, float y, float w, float h, Color bg, Color fg, Color border)
	{
		Gfl2ChamferGraphic gfl2ChamferGraphic = LockerDraw.Chamfer(parent, "Pill", x, y, w, h, Color.Lerp(bg, LockerDraw.Ink, 0.06f), bg, border, 5f, 4f);
		Text text2 = Label(gfl2ChamferGraphic.rectTransform, "Text", text, 3f, 0f, w - 6f, h, 10, fg, TextAnchor.MiddleCenter, bold: true);
		text2.horizontalOverflow = HorizontalWrapMode.Overflow;
		AddCrispShadow(text2, new Color(0f, 0f, 0f, 0.78f));
	}

	private InputField Input(RectTransform parent, string hint, float x, float y, float w, float h, string value, bool magnify, Action<string> change)
	{
		Gfl2ChamferGraphic gfl2ChamferGraphic = LockerDraw.Chamfer(parent, hint, x, y, w, h, LockerDraw.C(16, 20, 28), LockerDraw.C(10, 13, 19), LockerDraw.Border, 6f, 5f, 1f, null, raycast: true);
		RectTransform rectTransform = gfl2ChamferGraphic.rectTransform;
		LockerDraw.Image(rectTransform, "AccentLeft", 0f, 5f, 2.5f, h - 10f, LockerDraw.Accent);
		float num = (magnify ? 32f : 10f);
		if (magnify)
		{
			LockerDraw.Icon(rectTransform, LockerGlyph.Search, 9f, (h - 15f) * 0.5f, 15f, LockerDraw.Muted);
		}
		InputField inputField = rectTransform.gameObject.AddComponent<InputField>();
		inputField.targetGraphic = gfl2ChamferGraphic;
		inputField.characterLimit = 64;
		inputField.textComponent = Label(rectTransform, "Input", "", num, 0f, w - num - (magnify ? 30f : 10f), h, 12, LockerDraw.Ink);
		inputField.placeholder = Label(rectTransform, "Placeholder", hint, num, 0f, w - num - (magnify ? 30f : 10f), h, 12, LockerDraw.Dim);
		inputField.caretColor = LockerDraw.Accent;
		inputField.customCaretColor = true;
		inputField.selectionColor = new Color(0.95f, 0.42f, 0.11f, 0.35f);
		inputField.text = value ?? "";
		inputField.onValueChanged.AddListener(delegate(string s)
		{
			change(s);
		});
		return inputField;
	}

	internal static float EstimateTextWidth(string s, int fontSize)
	{
		if (string.IsNullOrEmpty(s))
		{
			return 0f;
		}
		float num = 0f;
		for (int i = 0; i < s.Length; i++)
		{
			num += ((s[i] > '\u007f') ? ((float)fontSize * 1.02f) : ((float)fontSize * 0.56f));
		}
		return num;
	}

	internal static float EstimateMultilineHeight(string text, float boxW, int fontSize, float lineH)
	{
		if (string.IsNullOrEmpty(text))
		{
			return lineH;
		}
		string[] array = text.Split('\n');
		int num = 0;
		float num2 = Mathf.Max(72f, boxW - 10f);
		foreach (string text2 in array)
		{
			num = ((!string.IsNullOrEmpty(text2)) ? (num + Mathf.Max(1, Mathf.CeilToInt(EstimateTextWidth(text2, fontSize) / num2))) : (num + 1));
		}
		return (float)num * lineH + 4f;
	}

	private int CountDeployedEscorts()
	{
		int num = 0;
		for (int i = 1; i <= 4; i++)
		{
			if (EchelonSettings.GetSlot(i).DeployEnabled)
			{
				string[] customPool = plugin.Assignments.GetCustomPool("escort." + i);
				if (customPool != null && customPool.Length != 0)
				{
					num++;
				}
			}
		}
		return num;
	}

	private void CountEnemyStates(out int defCount, out int custCount, out int origCount)
	{
		defCount = 0;
		custCount = 0;
		origCount = 0;
		foreach (WardrobeTarget enemyTarget in plugin.Assignments.EnemyTargets)
		{
			switch (plugin.Assignments.GetEnemyMode(enemyTarget.Key))
			{
			case EnemyAssignmentMode.Custom:
				custCount++;
				break;
			case EnemyAssignmentMode.Original:
				origCount++;
				break;
			default:
				defCount++;
				break;
			}
		}
	}

	private static bool Contains(string value, string term)
	{
		return (value ?? "").IndexOf(term ?? "", StringComparison.OrdinalIgnoreCase) >= 0 || (ExiliumLanguage.Display(value) ?? "").IndexOf(term ?? "", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	private Texture2D V4Texture(string v4Stem)
	{
		if (string.IsNullOrEmpty(v4Stem))
		{
			return null;
		}
		string text = Path.Combine("Theme", "V4", v4Stem);
		Texture2D texture2D = PortraitTexture(text);
		if (texture2D != null)
		{
			pinnedThemeKeys.Add(text);
		}
		return texture2D;
	}

	private Texture2D ThemeTexture(string themeName)
	{
		if (string.IsNullOrEmpty(themeName))
		{
			return null;
		}
		string text = Path.Combine("Theme", themeName);
		Texture2D texture2D = PortraitTexture(text);
		if (texture2D != null)
		{
			pinnedThemeKeys.Add(text);
		}
		return texture2D;
	}

	internal void PrefetchPortraitBytesAsync(string key)
	{
		if (string.IsNullOrEmpty(key) || images.ContainsKey(key) || missing.Contains(key) || asyncPngBytes.ContainsKey(key) || !asyncPngInFlight.TryAdd(key, 1))
		{
			return;
		}
		string root = plugin?.Catalog?.Root;
		if (string.IsNullOrEmpty(root))
		{
			asyncPngInFlight.TryRemove(key, out var _);
			return;
		}
		int epoch;
		lock (asyncPngGate)
		{
			epoch = asyncPngEpoch;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				lock (asyncPngGate)
				{
					if (asyncPngEpoch != epoch)
					{
						return;
					}
				}
				string path = Path.Combine(root, "WardrobeUI", key + ".png");
				if (File.Exists(path) && asyncPngBytes.Count < 96)
				{
					byte[] value2 = File.ReadAllBytes(path);
					lock (asyncPngGate)
					{
						if (asyncPngEpoch == epoch && asyncPngBytes.Count < 96)
						{
							asyncPngBytes[key] = value2;
						}
						return;
					}
				}
			}
			catch
			{
			}
			finally
			{
				asyncPngInFlight.TryRemove(key, out var _);
			}
		});
	}

	private Texture2D PortraitTexture(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}
		if (images.TryGetValue(key, out var value) && value != null)
		{
			age[key] = ++clock;
			return value;
		}
		if (missing.Contains(key))
		{
			return null;
		}
		byte[] array = null;
		if (asyncPngBytes.TryRemove(key, out var value2) && value2 != null && value2.Length != 0)
		{
			array = value2;
		}
		else
		{
			string path = Path.Combine(plugin.Catalog.Root, "WardrobeUI", key + ".png");
			if (!File.Exists(path))
			{
				missing.Add(key);
				return null;
			}
			try
			{
				array = File.ReadAllBytes(path);
			}
			catch
			{
				return null;
			}
		}
		Texture2D texture2D = null;
		try
		{
			texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
			if (!texture2D.LoadImage(array, markNonReadable: true))
			{
				throw new InvalidDataException("Unreadable UI texture.");
			}
			texture2D.name = key + " lossless_ui";
			texture2D.wrapMode = TextureWrapMode.Clamp;
			texture2D.filterMode = FilterMode.Bilinear;
			texture2D.anisoLevel = 2;
			images[key] = texture2D;
			age[key] = ++clock;
			return texture2D;
		}
		catch (Exception ex)
		{
			if (texture2D != null)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
			missing.Add(key);
			Plugin.Log?.LogWarning("Refitting Room texture " + key + ": " + ex.Message);
			return null;
		}
	}

	private Texture2D TallCardTexture(WardrobeChoice choice)
	{
		if (choice?.Character == null || choice.Skin == null)
		{
			return null;
		}
		string path = choice.Character.id + "." + choice.Skin.id;
		return PortraitTexture(Path.Combine("FullStandees", path)) ?? PortraitTexture(Path.Combine("TallCards", path)) ?? PortraitTexture(Path.Combine("Cards", path)) ?? PortraitTexture(Path.Combine("Enemies", path)) ?? PortraitTexture(Path.Combine("Enemies", choice.Character.id));
	}

	private Texture2D HeadTexture(WardrobeCharacter character, WardrobeSkin skin = null)
	{
		if (character == null)
		{
			return null;
		}
		WardrobeSkin wardrobeSkin = skin ?? ((character.skins != null && character.skins.Length != 0) ? character.skins[0] : null);
		string path = ((wardrobeSkin != null) ? (character.id + "." + wardrobeSkin.id) : character.id);
		if (character.id.StartsWith("gfl2.enemy.", StringComparison.OrdinalIgnoreCase))
		{
			return PortraitTexture(Path.Combine("Enemies", path)) ?? PortraitTexture(Path.Combine("Enemies", character.id));
		}
		return PortraitTexture(Path.Combine("Cards", path)) ?? ((character.skins != null && character.skins.Length != 0) ? PortraitTexture(Path.Combine("Cards", character.id + "." + character.skins[0].id)) : null) ?? PortraitTexture(Path.Combine("Enemies", path)) ?? PortraitTexture(Path.Combine("Enemies", character.id));
	}

	private Texture2D HostileVariantHeadTexture(WardrobeChoice choice)
	{
		if (choice == null || choice.Character == null)
		{
			return null;
		}
		string id = choice.Id;
		string path = ((choice.Skin != null) ? (choice.Character.id + "." + choice.Skin.id) : choice.Character.id);
		return PortraitTexture(Path.Combine("Enemies", id)) ?? PortraitTexture(Path.Combine("Enemies", path)) ?? PortraitTexture(Path.Combine("Enemies", choice.Character.id)) ?? HeadTexture(choice.Character, choice.Skin);
	}

	private Texture2D HostileRoleRepresentativeHead(string roleKey, WardrobeChoice fallbackChoice = null)
	{
		if (!string.IsNullOrEmpty(roleKey))
		{
			Texture2D texture2D = PortraitTexture(Path.Combine("Enemies", "Roles_68", roleKey));
			if (texture2D != null)
			{
				return texture2D;
			}
		}
		if (fallbackChoice == null)
		{
			return null;
		}
		return HostileVariantHeadTexture(fallbackChoice);
	}

	private static void FitPortrait(RawImage target, Texture2D art, float verticalAnchor = 0.65f)
	{
		target.texture = art;
		target.enabled = art != null;
		if (!(art == null))
		{
			float x = target.rectTransform.rect.width;
			float y = target.rectTransform.rect.height;
			if (x <= 0.5f)
			{
				x = target.rectTransform.sizeDelta.x;
			}
			if (y <= 0.5f)
			{
				y = target.rectTransform.sizeDelta.y;
			}
			float num = Mathf.Max(1f, x) / Mathf.Max(1f, y);
			float num2 = (float)art.width / (float)Mathf.Max(1, art.height);
			float num3 = Mathf.Min(1f, num / num2);
			float num4 = Mathf.Min(1f, num2 / num);
			target.uvRect = new Rect((1f - num3) * 0.5f, (1f - num4) * verticalAnchor, num3, num4);
		}
	}

	private void PruneImages()
	{
		bool flag = images.Count > 280;
		if ((!flag && residentFinishes.Count <= 20) || page == null)
		{
			return;
		}
		HashSet<Texture> hashSet = new HashSet<Texture>();
		RawImage[] componentsInChildren = page.GetComponentsInChildren<RawImage>(includeInactive: true);
		foreach (RawImage rawImage in componentsInChildren)
		{
			if (rawImage != null && rawImage.texture != null)
			{
				hashSet.Add(rawImage.texture);
			}
		}
		Image[] componentsInChildren2 = page.GetComponentsInChildren<Image>(includeInactive: true);
		foreach (Image image in componentsInChildren2)
		{
			if (image != null && image.sprite != null && image.sprite.texture != null)
			{
				hashSet.Add(image.sprite.texture);
			}
		}
		string[] array = (from p in age
			orderby p.Value
			select p.Key).ToArray();
		foreach (string text in array)
		{
			if (images.Count <= 230)
			{
				flag = false;
			}
			if (!flag && residentFinishes.Count <= 20)
			{
				break;
			}
			if ((flag || residentFinishes.Contains(text)) && !pinnedThemeKeys.Contains(text) && images.TryGetValue(text, out var value) && !hashSet.Contains(value))
			{
				if (value != null)
				{
					UnityEngine.Object.Destroy(value);
				}
				images.Remove(text);
				residentFinishes.Remove(text);
				age.Remove(text);
			}
		}
	}

	public void Dispose()
	{
		ReleaseSignatureViews(); plugin.PreviewSignature(null,null); plugin.EndSignaturePreview();
		CancelFrontPopup();
		DisposeVoiceAudition();
		DisposeSlicedThemeSprites();
		DisposeV5Resources();
		try
		{
			plugin.PreviewWardrobeChoice(null);
		}
		catch
		{
		}
		if (page != null)
		{
			page.gameObject.SetActive(value: false);
			UnityEngine.Object.Destroy(page.gameObject);
		}
		foreach (Texture2D value in images.Values)
		{
			if (value != null)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		images.Clear();
		age.Clear();
		missing.Clear();
		pinnedThemeKeys.Clear();
		residentFinishes.Clear();
		lock (asyncPngGate)
		{
			asyncPngEpoch++;
			asyncPngBytes.Clear();
		}
		if (ownsFont && font != null)
		{
			UnityEngine.Object.Destroy(font);
		}
	}

	private void DisposeSlicedThemeSprites()
	{
		foreach (Sprite value in slicedThemeSprites.Values)
		{
			if (value != null)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		slicedThemeSprites.Clear();
	}

	private Sprite GetOrCreateSlicedThemeSprite(string themeName, Vector4 border, float ppu)
	{
		string key = themeName + ":" + border.x + "," + border.y + "," + border.z + "," + border.w + ":" + ppu;
		if (slicedThemeSprites.TryGetValue(key, out var value) && value != null)
		{
			return value;
		}
		Texture2D texture2D = ThemeTexture(themeName);
		if (texture2D == null)
		{
			return null;
		}
		float num = Mathf.Clamp(border.x, 0f, (float)texture2D.width - 2f);
		float z = Mathf.Clamp(border.z, 0f, Mathf.Max(0f, (float)texture2D.width - num - 2f));
		float num2 = Mathf.Clamp(border.y, 0f, (float)texture2D.height - 2f);
		float w = Mathf.Clamp(border.w, 0f, Mathf.Max(0f, (float)texture2D.height - num2 - 2f));
		Sprite sprite = Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0.5f, 0.5f), ppu, 0u, SpriteMeshType.FullRect, new Vector4(num, num2, z, w));
		slicedThemeSprites[key] = sprite;
		return sprite;
	}

	private Sprite GetOrCreateV4SlicedSprite(string v4Stem, Vector4 borderLBRT, float ppu = 100f)
	{
		return GetOrCreateSlicedThemeSprite(Path.Combine("V4", v4Stem), borderLBRT, ppu);
	}

	private Image V4SlicedImage(Transform parent, string name, float x, float y, float w, float h, string v4Stem, Vector4 borderLBRT, float ppuMultiplier = 1f, bool raycast = false)
	{
		Image image = LockerDraw.Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
		Sprite orCreateV4SlicedSprite = GetOrCreateV4SlicedSprite(v4Stem, borderLBRT);
		if (orCreateV4SlicedSprite != null)
		{
			image.sprite = orCreateV4SlicedSprite;
			image.type = UnityEngine.UI.Image.Type.Sliced;
			image.pixelsPerUnitMultiplier = ppuMultiplier;
			image.color = Color.white;
		}
		else
		{
			image.color = LockerDraw.Panel;
		}
		image.raycastTarget = raycast;
		return image;
	}

	private RawImage V4Raw(Transform parent, string name, float x, float y, float w, float h, string v4Stem, Color tint, bool raycast = false)
	{
		RawImage rawImage = LockerDraw.Box(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
		rawImage.texture = V4Texture(v4Stem);
		rawImage.color = ((rawImage.texture != null) ? tint : Color.clear);
		rawImage.raycastTarget = raycast;
		return rawImage;
	}

	internal static void AddCrispShadow(Graphic g, Color shadowCol, float dx = 1f, float dy = -1f)
	{
		if (!(g == null))
		{
			Shadow obj = g.gameObject.GetComponent<Shadow>() ?? g.gameObject.AddComponent<Shadow>();
			obj.effectColor = shadowCol;
			obj.effectDistance = new Vector2(dx, dy);
			obj.useGraphicAlpha = true;
		}
	}

	internal static void AddCrispOutline(Graphic g, Color outlineCol, float dist = 1f)
	{
		if (!(g == null))
		{
			Outline obj = g.gameObject.GetComponent<Outline>() ?? g.gameObject.AddComponent<Outline>();
			obj.effectColor = outlineCol;
			obj.effectDistance = new Vector2(dist, 0f - dist);
			obj.useGraphicAlpha = true;
		}
	}

	internal RectTransform SculptedTabPlate(Transform parent, string name, float x, float y, float w, float h, bool active, bool hostileRed = false)
	{
		RectTransform rectTransform = LockerDraw.Box(parent, name, x, y, w, h);
		string themeName = (active ? "v3_sculpted_tab_active" : "v3_sculpted_tab_idle");
		Sprite orCreateSlicedThemeSprite = GetOrCreateSlicedThemeSprite(themeName, new Vector4(176f, 22f, 30f, 22f), 340f);
		if (orCreateSlicedThemeSprite != null)
		{
			Image image = LockerDraw.Box(rectTransform, "SculptedPlate", 0f, 0f, w, h).gameObject.AddComponent<Image>();
			image.sprite = orCreateSlicedThemeSprite;
			image.type = UnityEngine.UI.Image.Type.Sliced;
			float pixelsPerUnitMultiplier = ((w < 108f) ? Mathf.Clamp(108f / Mathf.Max(48f, w), 1f, 2.2f) : 1f);
			image.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier;
			image.raycastTarget = false;
			image.color = ((active && hostileRed) ? new Color(1f, 0.9f, 0.9f, 1f) : Color.white);
		}
		else
		{
			LockerDraw.Chamfer(rectTransform, "Fallback", 0f, 0f, w, h, active ? LockerDraw.C(236, 232, 224) : LockerDraw.C(34, 40, 52), active ? LockerDraw.C(214, 208, 198) : LockerDraw.C(20, 24, 34), (!active) ? LockerDraw.Border : (hostileRed ? LockerDraw.Red : LockerDraw.Accent), 7f, 5f, 1.2f);
		}
		if (active)
		{
			LockerDraw.Image(rectTransform, "ActiveNotch", 8f, h - 2.5f, Mathf.Max(14f, w - 16f), 2.5f, hostileRed ? LockerDraw.Red : LockerDraw.Accent);
		}
		return rectTransform;
	}

	internal float BuildSquadIndexSectionHeader(RectTransform parent, float x, float y, float w, string squadName, string logoKey, int count)
	{
		RectTransform parent2 = LockerDraw.Box(parent, "SquadHdr_" + squadName, x, y, w, 30f);
		float num = Mathf.Clamp(EstimateTextWidth(squadName, 12) + 84f, 148f, Mathf.Min(310f, w - 24f));
		RectTransform rectTransform = LockerDraw.Chamfer(parent2, "CeramicIndexTab", 0f, 1f, num, 28f, LockerDraw.C(238, 236, 230), LockerDraw.C(216, 212, 203), LockerDraw.C(190, 184, 174), 9f, 0f).rectTransform;
		LockerDraw.Image(rectTransform, "LeftOrangeEdge", 0f, 0f, 4f, 28f, LockerDraw.Accent);
		float num2 = 10f;
		Texture2D texture2D = ((!string.IsNullOrEmpty(logoKey)) ? ThemeTexture(logoKey) : null);
		if (texture2D != null)
		{
			RawIcon(rectTransform, "SqCrest", texture2D, num2, 4f, 20f, 20f, LockerDraw.C(28, 25, 23, 235));
			num2 += 24f;
		}
		Label(rectTransform, "SqName", squadName, num2, 0f, num - num2 - 34f, 28f, 12, LockerDraw.C(23, 25, 33), TextAnchor.MiddleLeft, bold: true);
		Label(rectTransform, "SqCnt", count.ToString(), num - 34f, 0f, 24f, 28f, 11, LockerDraw.C(194, 65, 12), TextAnchor.MiddleRight, bold: true);
		if (num + 10f < w)
		{
			LockerDraw.Image(parent2, "Rule", num + 8f, 15f, w - num - 8f, 1f, LockerDraw.C(byte.MaxValue, byte.MaxValue, byte.MaxValue, 32));
		}
		return 36f;
	}

	internal RectTransform DrawNumberedAffinityBadge(Transform parent, string charId, float x, float y, float size = 34f, bool twoDigits = true)
	{
		if (plugin.Affinity == null || !DollAffinityStore.IsPlayableDollId(charId))
		{
			return null;
		}
		int num = Mathf.Clamp(plugin.Affinity.GetLevel(charId), 1, 5);
		bool flag = plugin.Affinity.IsVowed(charId);
		RectTransform rectTransform = LockerDraw.Box(parent, "CovenantRing_" + num, x, y, size, size);
		Texture2D texture2D = ThemeTexture("badge_covenant_ring") ?? V4Texture("badge_covenant_ring_lossless");
		if (texture2D != null)
		{
			RawIcon(rectTransform, "Ring", texture2D, 0f, 0f, size, size, flag ? new Color(1f, 0.96f, 0.9f, 1f) : Color.white);
		}
		else
		{
			float num2 = Mathf.Round(size * 0.16f);
			float num3 = Mathf.Max(8f, size - num2 * 2f);
			LockerDraw.Chamfer(rectTransform, "FallbackDisc", num2, num2, num3, num3, LockerDraw.C(62, 53, 42, 244), LockerDraw.C(28, 24, 20, 246), LockerDraw.Gold, num3 * 0.22f, num3 * 0.22f, 0.8f);
		}
		string value = (twoDigits ? num.ToString("00") : num.ToString());
		int size2 = Mathf.Max(9, Mathf.RoundToInt(size * (twoDigits ? 0.34f : 0.42f)));
		Text text = Label(rectTransform, "LvNum", value, 0f, 0.5f, size, size, size2, LockerDraw.C(byte.MaxValue, 250, 240), TextAnchor.MiddleCenter, bold: true);
		text.horizontalOverflow = HorizontalWrapMode.Overflow;
		AddCrispOutline(text, new Color(0.14f, 0.08f, 0.04f, 0.92f));
		return rectTransform;
	}

	internal void ReturnToFriendlyL1()
	{
		StopVoiceAudition();
		hl2MimicOverlayOpen = false;
		bool num = IsHostileScreen(screenState);
		screenState = RefitScreen.L1_Friendly;
		activeSlotKey = "self";
		if (!num)
		{
			PlayUiSfx(ElmoSfx.HangarOpen, 0.64f);
		}
		string id = (plugin.AppearanceEnabled ? plugin.ChoiceId : "$original");
		try
		{
			plugin.PreviewWardrobeChoice(id);
		}
		catch
		{
		}
		RenderCurrentScreen(keepScroll: true, animatePane: true, 0f, -8f);
	}

	internal void OpenHostileL1Screen(int? explicitCategory = null)
	{
		StopVoiceAudition();
		hl2MimicOverlayOpen = false;
		if (explicitCategory.HasValue)
		{
			selectedEnemyCategory = Math.Max(0, Math.Min(WardrobeAssignments.EnemyCategories.Length - 1, explicitCategory.Value));
		}
		screenState = RefitScreen.L1_Hostile;
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(activeSlotKey);
		string activeCatName = WardrobeAssignments.EnemyCategories[selectedEnemyCategory];
		WardrobeTarget wardrobeTarget2 = ((wardrobeTarget != null && wardrobeTarget.IsEnemy && wardrobeTarget.Category == activeCatName) ? wardrobeTarget : (plugin.Assignments.EnemyTargets.FirstOrDefault((WardrobeTarget t) => t.Category == activeCatName) ?? plugin.Assignments.EnemyTargets.FirstOrDefault()));
		if (wardrobeTarget2 != null)
		{
			activeSlotKey = wardrobeTarget2.Key;
			PreviewEnemyTargetOnStage(wardrobeTarget2);
		}
		RenderCurrentScreen(keepScroll: false, animatePane: true, 20f, 0f);
	}

	internal void ReturnToHostileL1()
	{
		StopVoiceAudition();
		hl2MimicOverlayOpen = false;
		PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.66f);
		screenState = RefitScreen.L1_Hostile;
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(activeSlotKey);
		if (wardrobeTarget != null && wardrobeTarget.IsEnemy)
		{
			PreviewEnemyTargetOnStage(wardrobeTarget);
		}
		RenderCurrentScreen(keepScroll: true, animatePane: true, -16f, 0f);
	}

	internal void OpenCharacterPicker(string slotKey)
	{
		StopVoiceAudition();
		PlayUiSfx(ElmoSfx.PickerTick);
		activeSlotKey = slotKey ?? "self";
		screenState = RefitScreen.L2_CharPicker;
		ResetDollSearch();
		selectedSquadFilter = "all";
		WardrobeChoice wardrobeChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
		bool flag = activeSlotKey == "self" || activeSlotKey == "self.scav";
		loungeChoice = wardrobeChoice ?? (flag ? (plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable) : (from c in plugin.Catalog.PlayableCharacters
			where c != null && !c.selfOnly && c.skins != null && c.skins.Length != 0
			select FirstVariantChoice(c, c.skins[0])).FirstOrDefault());
		committedHubChoice = wardrobeChoice ?? loungeChoice;
		if (loungeChoice != null)
		{
			try
			{
				plugin.PreviewWardrobeChoice(loungeChoice.Id);
			}
			catch
			{
			}
		}
		RenderCurrentScreen(keepScroll: false, animatePane: true);
	}

	internal void OpenDollHub(string slotKey, WardrobeChoice focusChoice, DollHubTab initialTab, RefitScreen returnTo)
	{
		if (initialTab == DollHubTab.Gift || initialTab == DollHubTab.Pack)
		{
			DemoUnavailable();
		}
		else if (focusChoice != null)
		{
			StopVoiceAudition();
			activeSlotKey = slotKey ?? "self";
			loungeChoice = focusChoice;
			committedHubChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey) ?? focusChoice;
			auditionSelectedChoiceId = focusChoice.Id;
			hubTab = initialTab;
			hubReturnScreen = returnTo;
			screenState = RefitScreen.L2_DollHub;
			PlayUiSfx((hubTab == DollHubTab.Archive) ? ElmoSfx.DossierPaper : ElmoSfx.LoungeEnter, 0.74f);
			try
			{
				plugin.PreviewWardrobeChoice(focusChoice.Id);
			}
			catch
			{
			}
			RenderCurrentScreen(keepScroll: false, animatePane: true);
		}
	}

	internal void CommitCurrentHubOutfit(bool silentReturn)
	{
		if (loungeChoice != null)
		{
			PlayUiSfx(ElmoSfx.DispatchConfirm, 0.78f);
			PlayEftSound(EUISoundType.TacticalClothingApply);
			bool allowSelfOnly = activeSlotKey == "self" || activeSlotKey == "self.scav";
			ApplyChoiceToSlot(activeSlotKey, loungeChoice, allowSelfOnly, suppressToast: true);
			committedHubChoice = loungeChoice;
			RefreshTopGantryState();
			if (!silentReturn)
			{
				SyncWardrobeAccordionVisualsOnly();
			}
		}
	}

	internal void PreviewEnemyTargetOnStage(WardrobeTarget target)
	{
		if (target == null)
		{
			return;
		}
		EnemyAssignmentMode enemyMode = plugin.Assignments.GetEnemyMode(target.Key);
		if (enemyMode == EnemyAssignmentMode.Original)
		{
			try
			{
				plugin.PreviewVanillaEnemyRole(target.Key);
				return;
			}
			catch
			{
				return;
			}
		}
		WardrobeChoice wardrobeChoice = ResolveEnemyRepresentativeChoice(target, enemyMode);
		try
		{
			plugin.PreviewWardrobeChoice((wardrobeChoice != null) ? wardrobeChoice.Id : "$original");
		}
		catch
		{
		}
	}

	internal string DescribeSlotDisplayName(string slotKey)
	{
		if (!string.IsNullOrEmpty(slotKey))
		{
			switch (slotKey)
			{
			case "self":
				break;
			case "self.scav":
				return "潜伏 · Scav";
			case "player.remote":
				return "联机协战队友";
			default:
			{
				WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(slotKey);
				if (wardrobeTarget == null)
				{
					return slotKey;
				}
				return wardrobeTarget.Name;
			}
			}
		}
		return "本人 · PMC";
	}

	internal WardrobeChoice ResolveCurrentEquippedChoiceForSlot(string slotKey)
	{
		if (string.IsNullOrEmpty(slotKey) || slotKey == "self")
		{
			if (!plugin.AppearanceEnabled)
			{
				return null;
			}
			return plugin.Catalog.FindPlayable(plugin.ChoiceId);
		}
		if (slotKey == "self.scav")
		{
			switch (plugin.Assignments.GetOwnScavMode())
			{
			case OwnScavMode.Original:
				return null;
			case OwnScavMode.SyncWithPmc:
				if (!plugin.AppearanceEnabled)
				{
					return null;
				}
				return plugin.Catalog.FindPlayable(plugin.ChoiceId);
			default:
			{
				string[] customPool = plugin.Assignments.GetCustomPool("self.scav");
				if (customPool.Length == 0)
				{
					return null;
				}
				return plugin.Catalog.FindPlayable(customPool[0]);
			}
			}
		}
		WardrobeTarget wardrobeTarget = plugin.Assignments.FindTarget(slotKey);
		if (wardrobeTarget != null && wardrobeTarget.IsEnemy)
		{
			EnemyAssignmentMode enemyMode = plugin.Assignments.GetEnemyMode(slotKey);
			return ResolveEnemyRepresentativeChoice(wardrobeTarget, enemyMode);
		}
		string[] customPool2 = plugin.Assignments.GetCustomPool(slotKey);
		if (customPool2.Length == 0)
		{
			return null;
		}
		return plugin.Catalog.FindNonSelfPlayable(customPool2[0]);
	}

	internal WardrobeChoice ResolveEscortSeatDisplayChoice(int seat, out bool isAssigned)
	{
		string key = "escort." + seat;
		string[] customPool = plugin.Assignments.GetCustomPool(key);
		if (customPool != null && customPool.Length != 0)
		{
			WardrobeChoice wardrobeChoice = plugin.Catalog.FindNonSelfPlayable(customPool[0]);
			if (wardrobeChoice != null)
			{
				isAssigned = true;
				return wardrobeChoice;
			}
		}
		isAssigned = false;
		List<WardrobeCharacter> list = plugin.Catalog.PlayableCharacters.Where((WardrobeCharacter c) => c != null && !c.selfOnly && c.skins != null && c.skins.Length != 0).ToList();
		if (list.Count == 0)
		{
			return null;
		}
		WardrobeCharacter wardrobeCharacter = list[(seat - 1) % list.Count];
		return FirstVariantChoice(wardrobeCharacter, wardrobeCharacter.skins[0]);
	}

	internal void ApplyChoiceToSlot(string slotKey, WardrobeChoice choice, bool allowSelfOnly, bool suppressToast = false)
	{
		if (choice == null || (choice.Character.selfOnly && !allowSelfOnly))
		{
			return;
		}
		WardrobeTarget wardrobeTarget = ((string.IsNullOrEmpty(slotKey) || !(slotKey != "self") || !(slotKey != "self.scav")) ? null : plugin.Assignments?.FindTarget(slotKey));
		if (wardrobeTarget != null && wardrobeTarget.IsEnemy && plugin.Assignments != null)
		{
			string text = plugin.Assignments.CoerceEnemyMaskedVariant(choice.Id);
			if (text != choice.Id)
			{
				choice = plugin.Catalog.FindNonSelfPlayable(text) ?? choice;
			}
		}
		try
		{
			plugin.PreviewWardrobeChoice(choice.Id);
		}
		catch
		{
		}
		if (string.IsNullOrEmpty(slotKey) || slotKey == "self")
		{
			plugin.SelectAppearance(choice.Id);
			if (!suppressToast)
			{
				EnqueueSystemToast("主战席更新", ExiliumLanguage.Choice("本人 PMC · ","PMC · ") + ExiliumLanguage.Display(choice.Character.name), choice.Skin.name, "ok");
			}
			return;
		}
		if (slotKey == "self.scav")
		{
			plugin.Assignments.Assign("self.scav", choice.Id);
			if (!suppressToast)
			{
				EnqueueSystemToast("潜伏预设", "Scav 独立指定 · " + choice.Character.name, choice.Skin.name, "ok");
			}
			return;
		}
		WardrobeTarget wardrobeTarget2 = plugin.Assignments.FindTarget(slotKey);
		if (wardrobeTarget2 == null)
		{
			return;
		}
		if (wardrobeTarget2.IsEnemy && wardrobeTarget2.AllowCustomPool)
		{
			List<string> list = plugin.Assignments.GetCustomPool(wardrobeTarget2.Key).ToList();
			int num = list.FindIndex((string id) => plugin.Catalog.FindNonSelfPlayable(id)?.Character == choice.Character);
			if (num >= 0)
			{
				list[num] = choice.Id;
				plugin.Assignments.AssignPool(wardrobeTarget2.Key, list);
			}
			else
			{
				plugin.Assignments.Assign(wardrobeTarget2.Key, choice.Id);
			}
		}
		else
		{
			bool num2 = wardrobeTarget2.Key.StartsWith("escort.", StringComparison.Ordinal) && plugin.Assignments.GetCustomPool(wardrobeTarget2.Key).Length == 0;
			plugin.Assignments.Assign(wardrobeTarget2.Key, choice.Id);
			if (num2 && int.TryParse(wardrobeTarget2.Key.Substring(7), out var result) && result >= 1 && result <= 4)
			{
				EchelonSettings.GetSlot(result).DeployEnabled = true;
				EchelonSettings.Current.MasterEnabled = true;
				EchelonSettings.Save();
			}
		}
		if (!suppressToast)
		{
			EnqueueSystemToast("席位调遣", ExiliumLanguage.Display(wardrobeTarget2.Name) + " · " + ExiliumLanguage.Display(choice.Character.name), choice.Skin.name, "ok");
		}
	}

	internal WardrobeChoice ResolveEnemyRepresentativeChoice(WardrobeTarget target, EnemyAssignmentMode mode)
	{
		if (target == null || mode == EnemyAssignmentMode.Original)
		{
			return null;
		}
		if (mode == EnemyAssignmentMode.Custom)
		{
			string[] customPool = plugin.Assignments.GetCustomPool(target.Key);
			if (customPool.Length != 0)
			{
				return plugin.Catalog.FindNonSelfPlayable(customPool[0]);
			}
		}
		string[] defaultPool = plugin.Assignments.GetDefaultPool(target.Key);
		if (defaultPool.Length == 0)
		{
			return null;
		}
		return plugin.Catalog.Find(defaultPool[0]);
	}

	internal WardrobeChoice ResolveEnemyPortraitChoiceAlways(WardrobeTarget target)
	{
		if (target == null)
		{
			return null;
		}
		string[] defaultPool = plugin.Assignments.GetDefaultPool(target.Key);
		if (defaultPool.Length == 0)
		{
			return null;
		}
		return plugin.Catalog.Find(defaultPool[0]);
	}

	internal void FormatHostileCardCopy(WardrobeTarget target, out string cnTitle, out string enCallsign, out string gflCodename)
	{
		cnTitle = target?.Name ?? "";
		enCallsign = "";
		gflCodename = "";
		if (target == null)
		{
			return;
		}
		List<string> list = new List<string>();
		string[] defaultPool = plugin.Assignments.GetDefaultPool(target.Key);
		foreach (string id in defaultPool)
		{
			string text = ExiliumLanguage.Display(WardrobeAssignments.EnemySurfaceName(plugin.Catalog.Find(id)));
			if (!string.IsNullOrEmpty(text) && !list.Contains(text))
			{
				list.Add(text);
			}
		}
		if (list.Count != 0)
		{
			gflCodename = ((list.Count == 1) ? list[0] : ((list.Count == 2) ? string.Join(" / ", list) : (list[0] + ExiliumLanguage.Choice("等 "," · ") + list.Count + ExiliumLanguage.Choice(" 种"," types"))));
		}
	}

	internal WardrobeChoice FirstVariantChoice(WardrobeCharacter character, WardrobeSkin skin)
	{
		if (character == null || skin?.variants == null || skin.variants.Length == 0)
		{
			return null;
		}
		return plugin.Catalog.Find(character.id + "." + skin.id + "." + skin.variants[0].id);
	}

	internal static WardrobeVariant FindMatchingVariant(WardrobeSkin skin, WardrobeVariant current, int groupIdx, int optionIdx)
	{
		if (skin?.variants == null)
		{
			return null;
		}
		WardrobeVariant result = null;
		int num = -1;
		WardrobeVariant[] variants = skin.variants;
		foreach (WardrobeVariant wardrobeVariant in variants)
		{
			if (wardrobeVariant?.parts == null || groupIdx >= wardrobeVariant.parts.Length || wardrobeVariant.parts[groupIdx] != optionIdx)
			{
				continue;
			}
			int num2 = 0;
			if (current?.parts != null)
			{
				for (int j = 0; j < wardrobeVariant.parts.Length && j < current.parts.Length; j++)
				{
					if (j != groupIdx && wardrobeVariant.parts[j] == current.parts[j])
					{
						num2++;
					}
				}
			}
			if (num2 > num)
			{
				num = num2;
				result = wardrobeVariant;
			}
		}
		return result;
	}

	private void InitV5FontsAndAudio()
	{
		try
		{
			techFont = Font.CreateDynamicFontFromOSFont(new string[4] { "Bahnschrift", "Segoe UI Semibold", "Microsoft YaHei UI", "Arial" }, 18);
			ownsTechFont = techFont != null;
		}
		catch
		{
		}
		if (techFont == null)
		{
			techFont = font;
		}
		ElmoV5SfxEngine.EnsureInitialized(plugin.Catalog.Root);
		frameOpenElapsed = 0f;
		ElmoV5SfxEngine.Play(ElmoSfx.HangarOpen, 0.74f);
	}

	private void DisposeV5Resources()
	{
		foreach (Sprite value in v5SlicedSprites.Values)
		{
			if (value != null)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		v5SlicedSprites.Clear();
		if (ownsTechFont && techFont != null && techFont != font)
		{
			UnityEngine.Object.Destroy(techFont);
		}
	}

	private void PlayUiSfx(ElmoSfx sfx, float volume = 0.72f, float pitch = 1f)
	{
		ElmoV5SfxEngine.Play(sfx, volume, pitch);
	}

	private void TriggerRealmSwitchScanVfx(bool toHostile)
	{
		realmScanHostile = toHostile;
		realmScanElapsed = 0f;
		PlayUiSfx(toHostile ? ElmoSfx.RealmToHostile : ElmoSfx.HangarOpen, 0.75f);
		if (realmScanBeamGraphic != null)
		{
			Color center = (toHostile ? new Color(0.96f, 0.25f, 0.37f, 0.45f) : new Color(0.96f, 0.48f, 0.16f, 0.42f));
			realmScanBeamGraphic.SetBeamColors(center, Color.clear);
		}
	}

	private void BuildRealmScanOverlay(RectTransform stageBody)
	{
		RectTransform rectTransform = LockerDraw.Box(stageBody, "RealmScanFlashOverlay", 0f, 0f, 1208f, 800f);
		realmScanGroup = rectTransform.gameObject.AddComponent<CanvasGroup>();
		realmScanGroup.alpha = 0f;
		realmScanGroup.blocksRaycasts = false;
		realmScanGroup.interactable = false;
		realmScanBeamRect = LockerDraw.Box(rectTransform, "ScanBeam", 0f, 0f, 1208f, 110f);
		realmScanBeamGraphic = realmScanBeamRect.gameObject.AddComponent<Gfl2SweepBeamGraphic>();
		realmScanBeamGraphic.SetBeamColors(new Color(0.96f, 0.25f, 0.37f, 0.42f), Color.clear);
	}

	private void TickV5GlobalChoreography(float dt)
	{
		if (frameOpenElapsed < 0.38f && bridgeHost != null && bodyHost != null)
		{
			frameOpenElapsed += dt;
			float t = ElmoMotion.EaseSnapOut(Mathf.Clamp01(frameOpenElapsed / 0.28f));
			float t2 = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(frameOpenElapsed / 0.36f));
			bridgeHost.anchoredPosition = new Vector2(0f, Mathf.Lerp(22f, 0f, t));
			bodyHost.anchoredPosition = new Vector2(0f, 0f - (82f + Mathf.Lerp(14f, 0f, t2)));
			if (frameOpenElapsed >= 0.38f)
			{
				bridgeHost.anchoredPosition = Vector2.zero;
				bodyHost.anchoredPosition = new Vector2(0f, -82f);
			}
		}
		if (realmScanElapsed < 0.44f && realmScanGroup != null && realmScanBeamRect != null)
		{
			realmScanElapsed += dt;
			float num = Mathf.Clamp01(realmScanElapsed / 0.42f);
			float t3 = ElmoMotion.EaseOutCubic(num);
			realmScanGroup.alpha = Mathf.Sin(num * MathF.PI);
			float num2 = (realmScanHostile ? Mathf.Lerp(-90f, 780f, t3) : Mathf.Lerp(780f, -90f, t3));
			realmScanBeamRect.anchoredPosition = new Vector2(0f, 0f - num2);
			if (num >= 1f)
			{
				realmScanGroup.alpha = 0f;
			}
		}
		if (activeConduitPulseBead != null && activeConduitTrackHeight > 20f && paneAnimElapsed < 1.25f)
		{
			float t4 = Mathf.Clamp01(paneAnimElapsed / 1.2f);
			float num3 = Mathf.Lerp(8f, activeConduitTrackHeight * 0.42f, ElmoMotion.EaseOutCubic(t4));
			activeConduitPulseBead.anchoredPosition = new Vector2(18.5f, 0f - num3);
		}
	}

	private Texture2D V5Texture(string v5Stem)
	{
		if (string.IsNullOrEmpty(v5Stem))
		{
			return null;
		}
		string text = Path.Combine("Theme", "V5", v5Stem);
		Texture2D texture2D = PortraitTexture(text);
		if (texture2D != null)
		{
			pinnedThemeKeys.Add(text);
		}
		return texture2D;
	}

	private RawImage V5Raw(Transform parent, string name, float x, float y, float w, float h, string v5Stem, Color tint, bool raycast = false)
	{
		RawImage rawImage = LockerDraw.Box(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
		rawImage.texture = V5Texture(v5Stem);
		rawImage.color = ((rawImage.texture != null) ? tint : Color.clear);
		rawImage.raycastTarget = raycast;
		return rawImage;
	}

	private Image V5Sliced(Transform parent, string name, float x, float y, float w, float h, string v5Stem, Vector4 border2x, Color tint, bool raycast = false, float ppu = 200f)
	{
		Image image = LockerDraw.Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
		image.raycastTarget = raycast;
		string[] obj = new string[5] { v5Stem, "|", null, null, null };
		Vector4 vector = border2x;
		obj[2] = vector.ToString();
		obj[3] = "|";
		obj[4] = ppu.ToString();
		string key = string.Concat(obj);
		if (!v5SlicedSprites.TryGetValue(key, out var value) || value == null)
		{
			Texture2D texture2D = V5Texture(v5Stem);
			if (texture2D != null)
			{
				value = Sprite.Create(texture2D, new Rect(0f, 0f, texture2D.width, texture2D.height), new Vector2(0.5f, 0.5f), ppu, 0u, SpriteMeshType.FullRect, border2x);
				v5SlicedSprites[key] = value;
			}
		}
		if (value != null)
		{
			image.sprite = value;
			image.type = UnityEngine.UI.Image.Type.Sliced;
			image.pixelsPerUnitMultiplier = 1f;
			image.color = tint;
		}
		else
		{
			image.color = Color.clear;
		}
		return image;
	}

	private RawImage ContainRaw(Transform parent, string name, Texture2D tex, float x, float y, float w, float h, Color tint, float verticalAlign = 0.5f)
	{
		if (tex == null || tex.width <= 0 || tex.height <= 0)
		{
			return null;
		}
		float num = (float)tex.width / (float)tex.height;
		float num2 = w / Mathf.Max(1f, h);
		float num3 = w;
		float num4 = h;
		if (num > num2)
		{
			num4 = w / num;
		}
		else
		{
			num3 = h * num;
		}
		float x2 = x + (w - num3) * 0.5f;
		float y2 = y + (h - num4) * Mathf.Clamp01(verticalAlign);
		RawImage rawImage = LockerDraw.Box(parent, name, x2, y2, num3, num4).gameObject.AddComponent<RawImage>();
		rawImage.texture = tex;
		rawImage.color = tint;
		rawImage.raycastTarget = false;
		return rawImage;
	}

	internal static Button HitButton(RectTransform r)
	{
		Graphic graphic = r.GetComponent<Graphic>();
		if (graphic == null)
		{
			Image image = r.gameObject.AddComponent<Image>();
			image.color = Color.clear;
			image.canvasRenderer.cullTransparentMesh = false;
			graphic = image;
		}
		else if (graphic is Image image2 && image2.sprite == null && image2.color.a < 0.02f)
		{
			image2.color = Color.clear;
			image2.canvasRenderer.cullTransparentMesh = false;
		}
		graphic.raycastTarget = true;
		Button button = r.gameObject.AddComponent<Button>();
		button.targetGraphic = graphic;
		button.transition = Selectable.Transition.None;
		Navigation navigation = button.navigation;
		navigation.mode = Navigation.Mode.None;
		button.navigation = navigation;
		return button;
	}

	private void EnsureStandeeFocalAnchorsLoaded()
	{
		string text = plugin?.Catalog?.Root;
		if (string.IsNullOrEmpty(text) || (standeeFocalAnchors != null && string.Equals(standeeAnchorsRoot, text, StringComparison.OrdinalIgnoreCase)))
		{
			return;
		}
		standeeAnchorsRoot = text;
		standeeFocalAnchors = new Dictionary<string, StandeeAnchorSpec>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string path = Path.Combine(text, "WardrobeUI", "FullStandees", "_anchors.json");
			if (!File.Exists(path))
			{
				return;
			}
			foreach (JProperty item in JObject.Parse(File.ReadAllText(path)).Properties())
			{
				JToken value = item.Value;
				if (value != null)
				{
					float focalX = ((value["focalX"] != null) ? Mathf.Clamp((float)value["focalX"], 0.05f, 0.95f) : 0.5f);
					float tcFracH = ((value["tcFracH"] != null) ? Mathf.Clamp((float)value["tcFracH"], 0.18f, 1.35f) : 0.6f);
					float tcTopY = ((value["tcTopY"] != null) ? Mathf.Clamp((float)value["tcTopY"], -0.25f, 0.75f) : 0.03f);
					standeeFocalAnchors[item.Name] = new StandeeAnchorSpec
					{
						FocalX = focalX,
						TcFracH = tcFracH,
						TcTopY = tcTopY
					};
				}
			}
		}
		catch
		{
		}
	}

	private Texture2D FullStandeeTexture(WardrobeChoice choice, out StandeeAnchorSpec anchor)
	{
		anchor = StandeeAnchorSpec.Identity;
		if (choice?.Character == null || choice.Skin == null)
		{
			return null;
		}
		EnsureStandeeFocalAnchorsLoaded();
		string text = choice.Character.id + "." + choice.Skin.id;
		Texture2D texture2D = PortraitTexture(Path.Combine("FullStandees", text));
		if (texture2D != null)
		{
			if (standeeFocalAnchors != null && standeeFocalAnchors.TryGetValue(text, out var value))
			{
				anchor = value;
			}
			else
			{
				anchor = new StandeeAnchorSpec
				{
					FocalX = 0.5f,
					TcFracH = 0.6f,
					TcTopY = 0.03f
				};
			}
			return texture2D;
		}
		return PortraitTexture(Path.Combine("TallCards", text)) ?? TallCardTexture(choice);
	}

	private Texture2D FullStandeeTexture(WardrobeChoice choice, out float focalX)
	{
		StandeeAnchorSpec anchor;
		Texture2D result = FullStandeeTexture(choice, out anchor);
		focalX = anchor.FocalX;
		return result;
	}

	private RawImage UniformStandeeRaw(Transform parent, string name, WardrobeChoice choice, float viewportW, float viewportH, Color tint, float desiredTallH, float desiredTopY, float shiftX = 0f)
	{
		StandeeAnchorSpec anchor;
		Texture2D texture2D = FullStandeeTexture(choice, out anchor);
		if (texture2D == null || texture2D.width <= 0 || texture2D.height <= 0)
		{
			return null;
		}
		float num = (float)texture2D.width / (float)texture2D.height;
		float num2 = desiredTallH / Mathf.Max(0.18f, anchor.TcFracH);
		float num3 = num2 * num;
		float x = viewportW * 0.5f + shiftX - num3 * anchor.FocalX;
		float y = desiredTopY - num2 * anchor.TcTopY;
		RawImage rawImage = LockerDraw.Box(parent, name, x, y, num3, num2).gameObject.AddComponent<RawImage>();
		rawImage.texture = texture2D;
		rawImage.color = tint;
		rawImage.raycastTarget = false;
		return rawImage;
	}

	private Text V5Label(Transform parent, string name, string value, float x, float y, float w, float h, int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, bool tech = false, int minFitDelta = 3)
	{
		value = ExiliumLanguage.Display(value);
		string text = value ?? "";
		float num = Mathf.Max(h, (float)size + 8f);
		float y2 = y - (num - h) * 0.5f;
		Text text2 = LockerDraw.Box(parent, name, x, y2, Mathf.Max(4f, w), num).gameObject.AddComponent<Text>();
		text2.font = ((tech && techFont != null) ? techFont : font);
		text2.fontSize = size;
		text2.fontStyle = (bold ? FontStyle.Bold : FontStyle.Normal);
		text2.text = text;
		text2.color = tint;
		text2.alignment = align;
		text2.raycastTarget = false;
		text2.supportRichText = false;
		text2.verticalOverflow = VerticalWrapMode.Overflow;
		if (ExiliumLanguage.Active && (name == "SqName" || name == "SqEn" || name == "CrownLbl" || name == "NameDock" || name == "OptName" || name == "ColName" || name == "H2" || name == "Hint" || name == "OnePieceNote"))
        {
            FitLine(text2, w, size, Math.Max(8, size - 4));
        }
        else if (minFitDelta > 0 && w >= 18f && EstimateTextWidth(text, size) > w - 3f)
		{
			text2.horizontalOverflow = HorizontalWrapMode.Wrap;
			text2.resizeTextForBestFit = true;
			text2.resizeTextMaxSize = size;
			text2.resizeTextMinSize = Mathf.Max(8, size - minFitDelta);
		}
		else
		{
			text2.horizontalOverflow = HorizontalWrapMode.Overflow;
			text2.resizeTextForBestFit = false;
		}
		return text2;
	}

	private Text V5Paragraph(Transform parent, string name, string value, float x, float y, float w, float h, int size, Color tint, float lineSpacing = 1.25f, bool bold = false)
	{
		Text text = LockerDraw.Box(parent, name, x, y, Mathf.Max(8f, w), Mathf.Max(14f, h)).gameObject.AddComponent<Text>();
		text.font = font;
		text.fontSize = size;
		text.fontStyle = (bold ? FontStyle.Bold : FontStyle.Normal);
		text.text = value ?? "";
		text.color = tint;
		text.alignment = TextAnchor.UpperLeft;
		text.lineSpacing = lineSpacing;
		text.raycastTarget = false;
		text.supportRichText = false;
		text.horizontalOverflow = HorizontalWrapMode.Wrap;
		text.verticalOverflow = VerticalWrapMode.Truncate;
		return text;
	}

	private RectTransform BuildCloudFiberConduit(RectTransform parent, float x, float y, float h, string[] uTicks, int litIdxA, int litIdxB)
	{
		RectTransform rectTransform = LockerDraw.Box(parent, "CloudRackConduit", x, y, 42f, h);
		LockerDraw.Image(rectTransform, "FiberCrimson", 19f, 4f, 1.5f, h - 8f, new Color(0.96f, 0.25f, 0.37f, 0.42f));
		LockerDraw.Image(rectTransform, "FiberCyan", 22.5f, 4f, 1.2f, h - 8f, new Color(0.22f, 0.74f, 0.97f, 0.3f));
		RectTransform rectTransform2 = LockerDraw.Box(rectTransform, "PulseBead", 18.5f, 12f, 5f, 22f);
		rectTransform2.gameObject.AddComponent<Gfl2VignetteGraphic>().SetStops(Color.clear, new Color(0.22f, 0.78f, 0.98f, 0.85f), Color.clear, 0.5f);
		activeConduitPulseBead = rectTransform2;
		activeConduitTrackHeight = h;
		if (uTicks != null && uTicks.Length > 1)
		{
			for (int i = 0; i < uTicks.Length; i++)
			{
				float num = Mathf.Lerp(6f, h - 22f, (float)i / (float)(uTicks.Length - 1));
				bool flag = i == litIdxA || i == litIdxB;
				AddCrispShadow(V5Label(rectTransform, "UTick_" + i, uTicks[i], 0f, num, 17f, 16f, 9, flag ? LockerDraw.C(253, 164, 175) : LockerDraw.C(100, 116, 139), TextAnchor.MiddleRight, bold: true, tech: true, 2), Color.black);
				if (flag)
				{
					LockerDraw.Image(rectTransform, "TJunc_" + i, 20f, num + 7.5f, 20f, 1.5f, new Color(0.98f, 0.44f, 0.52f, 0.65f));
					LockerDraw.Image(rectTransform, "TDot_" + i, 17.5f, num + 5.5f, 5f, 5f, LockerDraw.C(251, 113, 133));
				}
			}
		}
		return rectTransform;
	}

	private static TriggerMeta ResolveTriggerMeta(string trigger)
	{
		if (!string.IsNullOrEmpty(trigger) && TriggerCatalog.TryGetValue(trigger, out var value))
		{
			return value;
		}
		string text = trigger ?? "";
		if (text.IndexOf("Loot", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Down", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Kill", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new TriggerMeta(850, "loot", "战果与搜刮", "战场搜刮与战果通报");
		}
		if (text.IndexOf("Hurt", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Bleed", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Broken", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Heal", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Help", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Death", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new TriggerMeta(860, "injury", "受创与医疗", "负伤告警与战地救护");
		}
		if (text.IndexOf("Fight", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Enemy", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Weapon", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return new TriggerMeta(870, "combat", "交火作战", "战术交火与武器状态");
		}
		return new TriggerMeta(880, "daily", "战术通讯", "日常指令与小队联络");
	}

	internal static void PlayEftSound(EUISoundType soundType)
	{
		try
		{
			if (Singleton<GUISounds>.Instantiated)
			{
				Singleton<GUISounds>.Instance.PlayUISound(soundType);
			}
		}
		catch
		{
		}
	}

	private static bool IsArchiveExtra(AuditionPlayItem item)
	{
		return item.Category == "voice" || item.Category == "radio";
	}

	private bool IsAuditionItemCurrentlyPlaying(string itemId)
	{
		if (string.IsNullOrEmpty(itemId) || auditionPlayingItemId != itemId)
		{
			return false;
		}
		if (auditionCurrentTextOnly)
		{
			return Time.unscaledTime < auditionNextTurnAt;
		}
		if (auditionQueue.Count <= 0 && (!(auditionSource != null) || !auditionSource.isPlaying))
		{
			return Time.unscaledTime < auditionNextTurnAt;
		}
		return true;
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
		if (item == null)
		{
			return;
		}
		if (IsAuditionItemCurrentlyPlaying(item.Id))
		{
			PlayEftSound(EUISoundType.ButtonClick);
			StopVoiceAudition();
			onAuditionPlaybackStateChanged?.Invoke();
			return;
		}
		PlayAuditionItem(item);
		if (auditionCurrentTextOnly)
		{
			auditionNextTurnAt = Time.unscaledTime + 3.6f;
		}
		onAuditionPlaybackStateChanged?.Invoke();
	}

	private AudioSource EnsureAuditionAudioSource()
	{
		if (auditionSource != null && auditionAudioGo != null)
		{
			return auditionSource;
		}
		auditionAudioGo = new GameObject("GFL2_RefitVoiceAudition");
		UnityEngine.Object.DontDestroyOnLoad(auditionAudioGo);
		auditionSource = auditionAudioGo.AddComponent<AudioSource>();
		auditionSource.playOnAwake = false;
		auditionSource.loop = false;
		auditionSource.spatialBlend = 0f;
		auditionSource.bypassEffects = true;
		auditionSource.bypassListenerEffects = true;
		auditionSource.bypassReverbZones = true;
		auditionSource.ignoreListenerPause = true;
		auditionSource.volume = 0.92f;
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
		auditionCurrentSpeaker = "";
		auditionCurrentSubtitle = "";
		auditionCurrentTextOnly = false;
		VoiceSubtitleOverlay.ClearMenuAuditionSubtitles();
		LoungeFacialExperiment.NotifyAuditionStopped();
		if (auditionSource != null)
		{
			try
			{
				auditionSource.Stop();
				auditionSource.clip = null;
			}
			catch
			{
			}
		}
		RefreshAuditionBannerLabels();
	}

	private void DisposeVoiceAudition()
	{
		StopVoiceAudition();
		if (auditionAudioGo != null)
		{
			UnityEngine.Object.Destroy(auditionAudioGo);
			auditionAudioGo = null;
			auditionSource = null;
		}
	}

	private void TickVoiceAudition()
	{
		if (auditionQueue.Count == 0)
		{
			if (!string.IsNullOrEmpty(auditionPlayingItemId) && (auditionCurrentTextOnly || (auditionSource != null && !auditionSource.isPlaying)) && Time.unscaledTime >= auditionNextTurnAt)
			{
				auditionPlayingItemId = "";
				activeRefitSynergy = null;
				RefreshAuditionBannerLabels();
				onAuditionPlaybackStateChanged?.Invoke();
			}
		}
		else
		{
			if (Time.unscaledTime < auditionNextTurnAt || (auditionSource != null && auditionSource.isPlaying))
			{
				return;
			}
			if (!RefitSynergyStillValid())
			{
				StopVoiceAudition();
				return;
			}
			Gfl2InteractionEngine.AuditionTurnInfo turn = auditionQueue.Dequeue();
			if (!PlaySingleTurnNow(turn))
			{
				StopVoiceAudition();
			}
		}
	}

	private void PlayAuditionItem(AuditionPlayItem item)
	{
		if (item == null || item.Turns == null || item.Turns.Length == 0)
		{
			return;
		}
		if (!item.AudioReady || plugin.Audio == null)
		{
			StopVoiceAudition();
			PlayEftSound(EUISoundType.ButtonClick);
			auditionPlayingItemId = item.Id ?? "";
			auditionCurrentTitle = ExiliumLanguage.Display(item.Title) + ExiliumLanguage.Choice("（待配音文本预览）"," (text only)");
			auditionCurrentSpeaker = item.Turns[0]?.SpeakerName ?? ExiliumLanguage.Choice("战术人形","Doll");
			auditionCurrentSubtitle = item.PreviewSubtitle ?? "";
			auditionCurrentTextOnly = true;
			auditionTotalTurns = item.Turns.Length;
			auditionPlayedTurns = item.Turns.Length;
			VoiceSubtitleOverlay.ShowMenuAuditionSubtitle(auditionCurrentSpeaker, auditionCurrentSubtitle, auditionShowEnemies, 4.5f);
			RefreshAuditionBannerLabels();
			return;
		}
		StopVoiceAudition();
		auditionCurrentPriority = 99;
		auditionStartedAt = Time.unscaledTime;
		auditionPlayingItemId = item.Id ?? "";
		auditionCurrentTitle = ExiliumLanguage.Display(item.Title) ?? "";
		auditionTotalTurns = item.Turns.Length;
		auditionPlayedTurns = 0;
		for (int i = 0; i < item.Turns.Length; i++)
		{
			auditionQueue.Enqueue(item.Turns[i]);
		}
		Gfl2InteractionEngine.AuditionTurnInfo turn = auditionQueue.Dequeue();
		if (!PlaySingleTurnNow(turn))
		{
			StopVoiceAudition();
		}
	}

	private bool PlaySingleTurnNow(Gfl2InteractionEngine.AuditionTurnInfo turn)
	{
		if (turn == null || string.IsNullOrEmpty(turn.Wav) || plugin.Audio == null)
		{
			return false;
		}
		AudioClip audioClip = plugin.Audio.LoadPreviewClip(turn.Wav);
		if (audioClip == null)
		{
			return false;
		}
		AudioSource audioSource = EnsureAuditionAudioSource();
		audioSource.Stop();
		audioSource.clip = audioClip;
		audioSource.volume = 0.92f;
		audioSource.Play();
		auditionPlayedTurns++;
		auditionCurrentTextOnly = false;
		auditionCurrentSpeaker = ((!string.IsNullOrEmpty(turn.SpeakerName)) ? turn.SpeakerName : VoiceSubtitleOverlay.LookupSpeakerName(turn.CharId, turn.CharId));
		Gfl2InteractionEngine gfl2InteractionEngine = ((auditionCurrentPriority >= 1 && auditionCurrentPriority <= 5) ? Gfl2InteractionEngine.Instance : null);
		string text = ((gfl2InteractionEngine != null) ? gfl2InteractionEngine.RefitSubtitle(turn.Wav) : (turn.SubtitleOverride ?? VoiceSubtitleOverlay.LookupSubtitleLine(turn.Wav)));
		auditionCurrentSpeaker = ExiliumLanguage.Display(auditionCurrentSpeaker);
		text = ExiliumLanguage.Subtitle(turn.Wav, text);
		auditionCurrentSubtitle = ((!string.IsNullOrEmpty(text)) ? text : ((!string.IsNullOrEmpty(auditionCurrentTitle)) ? ("（" + auditionCurrentTitle + "）") : ExiliumLanguage.Choice("（战术语音通讯）","(Tactical comms)")));
		float num = Mathf.Max(0.35f, audioClip.length) + 0.28f;
		auditionNextTurnAt = Time.unscaledTime + num;
		VoiceSubtitleOverlay.ShowMenuAuditionSubtitle(auditionCurrentSpeaker, auditionCurrentSubtitle, auditionShowEnemies, Mathf.Max(2.4f, audioClip.length + 0.55f));
		LoungeFacialExperiment.NotifyAuditionStarted(turn.CharId, turn.Wav, audioClip.length, auditionCurrentTitle, auditionPlayingItemId);
		RefreshAuditionBannerLabels();
		return true;
	}

	private void RefreshAuditionBannerLabels()
	{
		bool flag = !auditionCurrentTextOnly && (!string.IsNullOrEmpty(auditionPlayingItemId) || (auditionSource != null && auditionSource.isPlaying));
		if (auditionNowEdge != null)
		{
			auditionNowEdge.color = (auditionCurrentTextOnly ? LockerDraw.Gold : (flag ? LockerDraw.Green : LockerDraw.Accent));
		}
		if (auditionNowTitleText != null)
		{
			if (!string.IsNullOrEmpty(auditionCurrentSpeaker))
			{
				string text = ((auditionTotalTurns > 1 && !auditionCurrentTextOnly) ? (" (" + auditionPlayedTurns + "/" + auditionTotalTurns + ")") : "");
				string text2 = (auditionCurrentTextOnly ? "文本预览 · " : (flag ? "正在播报 · " : "最近播报 · "));
				auditionNowTitleText.text = text2 + "【" + auditionCurrentSpeaker + "】" + text + ((!string.IsNullOrEmpty(auditionCurrentTitle)) ? ("  —  " + auditionCurrentTitle) : "");
				auditionNowTitleText.color = (auditionCurrentTextOnly ? LockerDraw.Gold : (flag ? LockerDraw.Green : LockerDraw.AccentBright));
			}
			else
			{
				auditionNowTitleText.text = ExiliumLanguage.Choice("语音鉴赏终端 · 点击任意台词即时试听（待配音条目支持完整文本预览）","Select a line to listen or preview its text.");
				auditionNowTitleText.color = LockerDraw.Ink;
			}
		}
		if (auditionNowSubText != null)
		{
			auditionNowSubText.text = !string.IsNullOrEmpty(auditionCurrentSubtitle) ? "「" + auditionCurrentSubtitle + "」" :
				ExiliumLanguage.Choice("已按作战情境、战地互救、独处铭契与小队协同分类归档，战局内自动触发","Combat, rescue, companion and squad lines play automatically in raids.");
			auditionNowSubText.color = ((!string.IsNullOrEmpty(auditionCurrentSubtitle)) ? LockerDraw.Ink : LockerDraw.Muted);
		}
	}

	private void SelectBestAvailableCategory()
	{
		if (!(auditionCategory == "all") && !cachedAuditionItems.Any((AuditionPlayItem x) => x.Category == auditionCategory))
		{
			auditionCategory = "all";
		}
	}

	private WardrobeChoice ResolveAuditionChoice()
	{
		if (!string.IsNullOrEmpty(auditionSelectedChoiceId))
		{
			WardrobeChoice wardrobeChoice = plugin.Catalog.Find(auditionSelectedChoiceId);
			if (wardrobeChoice != null)
			{
				return wardrobeChoice;
			}
		}
		WardrobeChoice wardrobeChoice2 = loungeChoice ?? plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
		if (wardrobeChoice2 != null)
		{
			auditionSelectedChoiceId = wardrobeChoice2.Id;
		}
		return wardrobeChoice2;
	}

	private void EnsureAuditionCatalogBuilt()
	{
		WardrobeChoice wardrobeChoice = ResolveAuditionChoice();
		string text = wardrobeChoice?.Id ?? "";
		bool flag = wardrobeChoice != null && (auditionShowEnemies || WardrobeCatalog.IsEnemyChoice(wardrobeChoice));
		WardrobeTarget wardrobeTarget = plugin.Assignments?.FindTarget(activeSlotKey);
		bool flag2 = WardrobeAssignments.UseScavRole(wardrobeTarget);
		if (flag2)
		{
			text = text + "|" + wardrobeTarget.Key;
		}
		Gfl2InteractionEngine instance = Gfl2InteractionEngine.Instance;
		SquadInteractiveDirector instance2 = SquadInteractiveDirector.Instance;
		bool flag3 = plugin.Audio != null && instance != null && instance.IsReady && instance2 != null && instance2.HasDedicatedManifest;
		if (ExiliumLanguage.Active) text += "|en";
		if (flag3 && cachedCatalogReady && text == cachedCatalogChoiceId && flag == cachedCatalogHostileMode)
		{
			return;
		}
		cachedCatalogReady = flag3;
		cachedCatalogChoiceId = text;
		cachedCatalogHostileMode = flag;
		cachedAuditionItems.Clear();
		cachedCatalogModeNote = "";
		if (wardrobeChoice?.Character == null || plugin.Audio == null)
		{
			cachedCatalogModeNote = "音频引擎尚未就绪";
			return;
		}
		string text2 = plugin.Audio.ResolvePreviewVoiceKey(wardrobeChoice, flag, out cachedCatalogModeNote);
		string text3 = ((flag || flag2) ? WardrobeAssignments.EnemySurfaceName(wardrobeChoice, wardrobeTarget) : VoiceSubtitleOverlay.LookupSpeakerName(wardrobeChoice.Character.id, wardrobeChoice.Character.name));
		text3 = ExiliumLanguage.Display(text3);
		if (!string.IsNullOrEmpty(text2))
		{
			IReadOnlyDictionary<string, CharacterAudio.Phrase> voicePhrases = plugin.Audio.GetVoicePhrases(text2);
			if (voicePhrases != null)
			{
				foreach (CharacterAudio.Phrase item in (from p in voicePhrases.Values
					where p != null && !string.IsNullOrEmpty(p.trigger) && p.files != null && p.files.Length != 0
					orderby ResolveTriggerMeta(p.trigger).Order
					select p).ThenBy((CharacterAudio.Phrase p) => p.trigger, StringComparer.OrdinalIgnoreCase))
				{
					TriggerMeta triggerMeta = ResolveTriggerMeta(item.trigger);
					if (!flag && DollAffinityStore.IsPlayableDollId(text2))
					{
						switch (item.trigger)
						{
						case "OnEnemyShot":
							triggerMeta = new TriggerMeta(49, "combat", "冷枪预警", "遭到暗处射击");
							break;
						case "Down":
							triggerMeta = new TriggerMeta(20, "daily", "紧急避险", "提醒同伴趴下隐蔽");
							break;
						case "TeamKill":
							triggerMeta = new TriggerMeta(142, "injury", "同伴遇袭", "目击队友倒下");
							break;
						case "OnYourOwn":
							triggerMeta = new TriggerMeta(30, "daily", "独自行动", "落单时的自语");
							break;
						}
					}
					else if (flag && item.trigger == "Down")
					{
						triggerMeta = new TriggerMeta(49, "combat", "战术呼喊", "战斗中的紧急指令");
					}
					for (int num = 0; num < item.files.Length; num++)
					{
						string text4 = item.files[num];
						if (string.IsNullOrEmpty(text4))
						{
							continue;
						}
						bool flag4 = plugin.Audio.HasAudioFile(text4);
						string text5 = ExiliumLanguage.Subtitle(text4, VoiceSubtitleOverlay.LookupSubtitleLine(text4));
						if (flag4)
						{
							if (string.IsNullOrEmpty(text5) && item.trigger == "OnBreath")
							{
								text5 = ExiliumLanguage.Choice("（喘息）","(Breathing)");
							}
							string badge = ((item.files.Length > 1) ? (ExiliumLanguage.Display(triggerMeta.Badge) + " · " + (num + 1)) : triggerMeta.Badge);
							string title = ((item.files.Length > 1) ? (ExiliumLanguage.Display(triggerMeta.Title) + ExiliumLanguage.Choice("（变体 ", " (Variant ") + (num + 1) + ExiliumLanguage.Choice("）", ")")) : triggerMeta.Title);
							cachedAuditionItems.Add(new AuditionPlayItem
							{
								Id = "tac:" + text2 + ":" + item.trigger + ":" + num,
								Category = triggerMeta.BroadCat,
								Badge = badge,
								Title = title,
								PreviewSubtitle = ((!string.IsNullOrEmpty(text5)) ? text5 : ("（" + text3 + ExiliumLanguage.Choice(" 战术语音）"," · Tactical voice)"))),
								AudioReady = flag4,
								Turns = new Gfl2InteractionEngine.AuditionTurnInfo[1]
								{
									new Gfl2InteractionEngine.AuditionTurnInfo
									{
										CharId = text2,
										SpeakerName = text3,
										Wav = text4,
										AudioReady = flag4,
										SubtitleOverride = text5
									}
								}
							});
						}
					}
				}
			}
		}
		if (instance != null && instance.IsReady)
		{
			string text6 = ((flag && !string.IsNullOrEmpty(text2)) ? text2 : wardrobeChoice.Character.id);
			List<Gfl2InteractionEngine.AuditionSceneInfo> list = instance.CollectAuditionScenes(text6, flag ? wardrobeChoice : null);
			for (int num2 = 0; num2 < list.Count; num2++)
			{
				Gfl2InteractionEngine.AuditionSceneInfo auditionSceneInfo = list[num2];
				if (auditionSceneInfo?.Turns == null || auditionSceneInfo.Turns.Length == 0)
				{
					continue;
				}
				List<string> list2 = new List<string>(auditionSceneInfo.Turns.Length);
				bool flag5 = auditionSceneInfo.AudioReady;
				for (int num3 = 0; num3 < auditionSceneInfo.Turns.Length; num3++)
				{
					Gfl2InteractionEngine.AuditionTurnInfo auditionTurnInfo = auditionSceneInfo.Turns[num3];
					if (flag && (auditionTurnInfo.CharId == wardrobeChoice.Character.id || (!string.IsNullOrEmpty(text2) && auditionTurnInfo.CharId == text2)))
					{
						auditionTurnInfo.SpeakerName = text3;
					}
					string text7 = ExiliumLanguage.Subtitle(auditionTurnInfo.Wav, auditionTurnInfo.SubtitleOverride ?? VoiceSubtitleOverlay.LookupSubtitleLine(auditionTurnInfo.Wav));
					if (!string.IsNullOrEmpty(text7))
					{
						flag5 = true;
					}
					else
					{
						text7 = ExiliumLanguage.Choice("（语音通讯）","(Voice comms)");
					}
					list2.Add((auditionSceneInfo.Turns.Length > 1) ? (ExiliumLanguage.Display(auditionTurnInfo.SpeakerName) + "：「" + text7 + "」") : text7);
				}
				if (flag5)
				{
					cachedAuditionItems.Add(new AuditionPlayItem
					{
						Id = "v2:" + text6 + ":" + auditionSceneInfo.Category + ":" + num2,
						Category = auditionSceneInfo.Category,
						Badge = ((auditionSceneInfo.Turns.Length > 1) ? (auditionSceneInfo.Badge + " · " + auditionSceneInfo.Turns.Length + ExiliumLanguage.Choice("句", " lines")) : auditionSceneInfo.Badge),
						Title = auditionSceneInfo.Title,
						PreviewSubtitle = string.Join("  →  ", list2),
						AudioReady = auditionSceneInfo.AudioReady,
						Turns = auditionSceneInfo.Turns
					});
				}
			}
		}
		if (!flag && instance2 != null && instance2.HasDedicatedManifest)
		{
			List<Gfl2InteractionEngine.AuditionSceneInfo> list3 = instance2.CollectAuditionItems(wardrobeChoice.Character.id, text3);
			for (int num4 = 0; num4 < list3.Count; num4++)
			{
				Gfl2InteractionEngine.AuditionSceneInfo auditionSceneInfo2 = list3[num4];
				if (auditionSceneInfo2?.Turns != null && auditionSceneInfo2.Turns.Length != 0)
				{
					string text8 = ExiliumLanguage.Subtitle(auditionSceneInfo2.Turns[0].Wav, VoiceSubtitleOverlay.LookupSubtitleLine(auditionSceneInfo2.Turns[0].Wav));
					if (!string.IsNullOrEmpty(text8) || auditionSceneInfo2.AudioReady)
					{
						cachedAuditionItems.Add(new AuditionPlayItem
						{
							Id = "tact:" + wardrobeChoice.Character.id + ":" + auditionSceneInfo2.Category + ":" + num4,
							Category = auditionSceneInfo2.Category,
							Badge = auditionSceneInfo2.Badge,
							Title = auditionSceneInfo2.Title,
							PreviewSubtitle = ((!string.IsNullOrEmpty(text8)) ? text8 : ("（" + text3 + ExiliumLanguage.Choice(" 战术语音）"," · Tactical voice)"))),
							AudioReady = auditionSceneInfo2.AudioReady,
							Turns = auditionSceneInfo2.Turns
						});
					}
				}
			}
		}
		if (!flag && !string.IsNullOrEmpty(text2))
		{
			AppendArchiveExtras(text2, text3);
        }
        if (ExiliumLanguage.Active)
        {
            // Resolve once for the virtual list, search, and both playback banners.
            int track = 0;
            foreach (var clip in cachedAuditionItems)
            {
                track++;
                int category = Array.FindIndex(AuditionCategories, c => c.Key == clip.Category);
                string tag = category < 0 ? "Voice" : VoiceTabs[category];
                clip.Badge = ExiliumLanguage.VoiceLabel(clip.Badge, tag);
                clip.Title = ExiliumLanguage.VoiceLabel(clip.Title, null);
                if (string.IsNullOrEmpty(clip.Title))
                {
                    var names = clip.Turns.Select(turn => ExiliumLanguage.VoiceLabel(turn.SpeakerName, null))
                        .Where(s => !string.IsNullOrEmpty(s)).Distinct();
                    var speakers = string.Join(" & ", names);
                    clip.Title = (speakers.Length > 0 ? speakers : "Clip") + " · " + track;
                }
            }
        }
	}

	private void AppendArchiveExtras(string voiceKey, string speakerName)
	{
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (AuditionPlayItem cachedAuditionItem in cachedAuditionItems)
		{
			Gfl2InteractionEngine.AuditionTurnInfo[] turns = cachedAuditionItem.Turns;
			foreach (Gfl2InteractionEngine.AuditionTurnInfo auditionTurnInfo in turns)
			{
				seen.Add(auditionTurnInfo.Wav);
			}
		}
		if (VoiceArchiveSupplement.Arrival.TryGetValue(voiceKey, out var value))
		{
			Add(value.File, "voice", "日语原声", value.Title, value.Caption, speakerName);
		}
		if (VoiceArchiveSupplement.ByCharacter.TryGetValue(voiceKey, out var value2))
		{
			VoiceArchiveSupplement.Take[] array = value2;
			for (int i = 0; i < array.Length; i++)
			{
				VoiceArchiveSupplement.Take take = array[i];
				bool flag = take.RadioSpeaker != null;
				Add(take.File, flag ? "radio" : "voice", take.RadioSpeaker ?? "日语原声", take.Title, take.Caption, take.RadioSpeaker ?? speakerName);
			}
		}
		void Add(string text, string category, string badge2, string title, string caption, string speaker)
		{
			if (!string.IsNullOrEmpty(text) && seen.Add(text) && plugin.Audio.HasAudioFile(text))
			{
				Gfl2InteractionEngine.AuditionTurnInfo auditionTurnInfo2 = new Gfl2InteractionEngine.AuditionTurnInfo
				{
					CharId = ((speaker == "货车前辈") ? "truck_senpai" : voiceKey),
					SpeakerName = speaker,
					Wav = text,
					SubtitleOverride = caption,
					AudioReady = true
				};
				cachedAuditionItems.Add(new AuditionPlayItem
				{
					Id = "archive:" + text,
					Category = category,
					Badge = badge2,
					Title = title,
					PreviewSubtitle = ExiliumLanguage.Subtitle(text, caption ?? VoiceSubtitleOverlay.LookupSubtitleLine(text)),
					AudioReady = true,
					Turns = new Gfl2InteractionEngine.AuditionTurnInfo[1] { auditionTurnInfo2 }
				});
			}
		}
	}

	internal void BuildVoiceAppreciationPanel(RectTransform area, float x, float y, float w, float h, IList<WardrobeChoice> boundPoolChoices, bool asEnemy, Action onReRender)
	{
		auditionNowTitleText = null;
		auditionNowSubText = null;
		auditionNowEdge = null;
		auditionLineScroll = null;
		RectTransform parent = LockerDraw.Box(area, "LoungeVoiceColumn", x, y, w, h);
		if (boundPoolChoices == null || boundPoolChoices.Count == 0 || boundPoolChoices[0] == null)
		{
			RectTransform parent2 = TexturedPlate(parent, "EmptyVoiceDeck", 0f, 0f, w, 108f, "plate_dark", LockerDraw.Panel, LockerDraw.Border);
			Label(parent2, "T", "该单位未配备独立语音档案", 16f, 16f, w - 32f, 24f, 15, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
			Label(parent2, "S", "战局内将自动采用所属阵营原版战术电台语音。", 16f, 46f, w - 32f, 36f, 12, LockerDraw.Muted);
			return;
		}
		WardrobeChoice wardrobeChoice = boundPoolChoices[0];
		if (!string.IsNullOrEmpty(auditionSelectedChoiceId))
		{
			WardrobeChoice wardrobeChoice2 = boundPoolChoices.FirstOrDefault((WardrobeChoice c) => c != null && c.Id == auditionSelectedChoiceId);
			if (wardrobeChoice2 != null)
			{
				wardrobeChoice = wardrobeChoice2;
			}
		}
		auditionSelectedChoiceId = wardrobeChoice.Id;
		auditionShowEnemies = asEnemy || WardrobeCatalog.IsEnemyChoice(wardrobeChoice);
		EnsureAuditionCatalogBuilt();
		SelectBestAvailableCategory();
		float num = 0f;
		if (boundPoolChoices.Count > 1)
		{
			List<WardrobeChoice> list = new List<WardrobeChoice>();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			for (int num2 = 0; num2 < boundPoolChoices.Count; num2++)
			{
				WardrobeChoice wardrobeChoice3 = boundPoolChoices[num2];
				if (wardrobeChoice3 != null)
				{
					string modeNote;
					string text = ((plugin.Audio != null) ? plugin.Audio.ResolvePreviewVoiceKey(wardrobeChoice3, auditionShowEnemies, out modeNote) : wardrobeChoice3.Character.id);
					string item = ((!string.IsNullOrEmpty(text)) ? text : wardrobeChoice3.Character.id);
					if (hashSet.Add(item))
					{
						list.Add(wardrobeChoice3);
					}
				}
			}
			if (list.Count > 1)
			{
				RectTransform parent3 = TexturedPlate(parent, "VoicePoolStrip", 0f, num, w, 38f, "plate_dark", LockerDraw.Panel, LockerDraw.Border);
				Label(parent3, "PoolLbl", "声纹切换：", 10f, 0f, 74f, 38f, 12, LockerDraw.Muted, TextAnchor.MiddleLeft, bold: true);
				float num3 = 82f;
				float num4 = Mathf.Min(144f, Mathf.Floor((w - num3 - 10f - (float)(list.Count - 1) * 5f) / (float)list.Count));
				for (int num5 = 0; num5 < list.Count; num5++)
				{
					WardrobeChoice vc = list[num5];
					bool chosen = vc.Id == wardrobeChoice.Id;
					string caption = (auditionShowEnemies ? WardrobeAssignments.EnemySurfaceName(vc, plugin.Assignments?.FindTarget(activeSlotKey)) : VoiceSubtitleOverlay.LookupSpeakerName(vc.Character.id, vc.Character.name));
					ActionButton(parent3, caption, num3 + (float)num5 * (num4 + 5f), 5f, num4, 28f, delegate
					{
						PlayEftSound(EUISoundType.ButtonClick);
						auditionSelectedChoiceId = vc.Id;
						loungeChoice = vc;
						try
						{
							plugin.PreviewWardrobeChoice(vc.Id);
						}
						catch
						{
						}
						onReRender?.Invoke();
					}, chosen);
				}
				num += 44f;
			}
		}
		RectTransform parent4 = TexturedPlate(parent, "VoiceMonitorBanner", 0f, num, w, 68f, "plate_dark", LockerDraw.C(18, 22, 30), LockerDraw.Border);
		auditionNowEdge = LockerDraw.Image(parent4, "LeftEdge", 0f, 7f, 3.5f, 54f, LockerDraw.Accent);
		Texture2D texture2D = ThemeTexture("icon_archive_audio") ?? ThemeTexture("icon_audio");
		float num6 = 14f;
		if (texture2D != null)
		{
			RawIcon(parent4, "AudioIco", texture2D, 12f, 19f, 30f, 30f, LockerDraw.AccentBright);
			num6 = 50f;
		}
		float num7 = 198f;
		auditionNowTitleText = Label(parent4, "NowTitle", "", num6, 7f, w - num6 - num7 - 12f, 22f, 13, LockerDraw.AccentBright, TextAnchor.MiddleLeft, bold: true);
		auditionNowSubText = Label(parent4, "NowSub", "", num6, 30f, w - num6 - num7 - 12f, 30f, 12, LockerDraw.Ink);
		RefreshAuditionBannerLabels();
		ActionButton(parent4, "随机试听", w - num7, 17f, 104f, 34f, delegate
		{
			PlayRandomFilteredAuditionItem();
		}, chosen: false, LockerGlyph.Sound);
		ActionButton(parent4, "停止", w - 88f, 17f, 78f, 34f, delegate
		{
			PlayEftSound(EUISoundType.ButtonClick);
			StopVoiceAudition();
			RebuildAuditionLineListOnly(keepScroll: true);
		}, chosen: false, LockerGlyph.Stop, dangerAccent: true);
		num += 74f;
		List<(string, string, int)> list2 = new List<(string, string, int)>(8);
		for (int num8 = 0; num8 < AuditionCategories.Length; num8++)
		{
			string ck = AuditionCategories[num8].Key;
			int num9 = ((ck == "all") ? cachedAuditionItems.Count : cachedAuditionItems.Count((AuditionPlayItem it) => it.Category == ck));
			if (ck == "all" || num9 > 0)
			{
				list2.Add((ck, ExiliumLanguage.Active ? VoiceTabs[num8] : AuditionCategories[num8].Title, num9));
			}
		}
		int num10 = Mathf.Clamp(list2.Count, 1, 4);
		float num11 = Mathf.Floor((w - 5f * (float)(num10 - 1)) / (float)num10);
		int num12 = Mathf.CeilToInt((float)list2.Count / (float)num10);
		for (int num13 = 0; num13 < list2.Count; num13++)
		{
			(string, string, int) tuple = list2[num13];
			int num14 = num13 / num10;
			int num15 = num13 % num10;
			bool flag = auditionCategory == tuple.Item1;
			float x2 = (float)num15 * (num11 + 5f);
			float y2 = num + (float)num14 * 35f;
			RectTransform rectTransform = SculptedTabPlate(parent, "AudCat_" + tuple.Item1, x2, y2, num11, 31f, flag);
			Button button = LockerDraw.Button(rectTransform, Color.clear, flag);
			Text g = Label(tint: flag ? LockerDraw.C(20, 25, 34) : LockerDraw.C(230, 235, 244), parent: rectTransform, name: "Lbl", value: tuple.Item2 + " (" + tuple.Item3 + ")", x: 6f, y: 0f, w: num11 - 12f, h: 31f, size: 11, align: TextAnchor.MiddleCenter, bold: true);
			if (!flag)
			{
				AddCrispShadow(g, new Color(0f, 0f, 0f, 0.85f));
			}
			var (capturedCat, _, _) = tuple;
			button.onClick.AddListener(delegate
			{
				if (!(auditionCategory == capturedCat))
				{
					PlayEftSound(EUISoundType.ButtonClick);
					auditionCategory = capturedCat;
					onReRender?.Invoke();
				}
			});
		}
		num += (float)num12 * 35f + 3f;
		InputField lineSearch = Input(parent, ExiliumLanguage.Choice("搜索中文分类、台词字幕或互动同伴名…","Search categories, subtitles or partners…"), 0f, num, w, 30f, auditionLineSearch, magnify: true, delegate(string s)
		{
			if (!(auditionLineSearch == s))
			{
				auditionLineSearch = s;
				RebuildAuditionLineListOnly(keepScroll: false);
			}
		});
		if (auditionLineSearch.Length > 0)
		{
			RectTransform rectTransform2 = LockerDraw.Box(lineSearch.transform, "ClrLine", w - 32f, 0f, 30f, 30f);
			Button button2 = LockerDraw.Button(rectTransform2, LockerDraw.Deep);
			LockerDraw.Icon(rectTransform2, LockerGlyph.Clear, 7f, 7f, 14f, LockerDraw.Muted);
			button2.onClick.AddListener(delegate
			{
				lineSearch.text = "";
			});
		}
		num += 36f;
		float num16 = Mathf.Max(80f, h - num);
		auditionLineScroll = new LockerList(parent, "AuditionLineScroll", 0f, num, w, num16);
		RebuildAuditionLineListOnly(keepScroll: false);
	}

	private void BuildLoungeVoiceColumn(RectTransform area, float x, float y, float w, float h, IList<WardrobeChoice> boundPoolChoices, bool asEnemy)
	{
		BuildVoiceAppreciationPanel(area, x, y, w, h, boundPoolChoices, asEnemy, delegate
		{
			RenderCurrentScreen(keepScroll: false);
		});
	}

	private List<AuditionPlayItem> GetFilteredAuditionItems()
	{
		string q = auditionLineSearch.Trim();
		IEnumerable<AuditionPlayItem> enumerable;
		if (!(auditionCategory == "all"))
		{
			enumerable = cachedAuditionItems.Where((AuditionPlayItem x) => x.Category == auditionCategory);
		}
		else
		{
			IEnumerable<AuditionPlayItem> enumerable2 = cachedAuditionItems;
			enumerable = enumerable2;
		}
		IEnumerable<AuditionPlayItem> source = enumerable;
		if (q.Length > 0)
		{
			source = source.Where((AuditionPlayItem x) => Contains(x.Badge, q) || Contains(x.Title, q) || Contains(x.PreviewSubtitle, q) || (!x.AudioReady && Contains(ExiliumLanguage.Choice("待配音 文本预览","Text only"), q)));
		}
		return source.ToList();
	}

	private void PlayRandomFilteredAuditionItem()
	{
		List<AuditionPlayItem> filteredAuditionItems = GetFilteredAuditionItems();
		if (filteredAuditionItems.Count == 0)
		{
			filteredAuditionItems = cachedAuditionItems;
		}
		List<AuditionPlayItem> list = filteredAuditionItems.Where((AuditionPlayItem x) => x.AudioReady && (auditionCategory != "all" || !IsArchiveExtra(x))).ToList();
		List<AuditionPlayItem> list2 = list.Count > 0 ? list : filteredAuditionItems.ToList();
		if (list2.Count == 0)
		{
			Notify("当前角色暂无可鉴赏的语音条目");
			return;
		}
		AuditionPlayItem item = list2[UnityEngine.Random.Range(0, list2.Count)];
		PlayAuditionItem(item);
		RebuildAuditionLineListOnly(keepScroll: true);
	}

	private void RebuildAuditionLineListOnly(bool keepScroll)
	{
		if (auditionLineScroll?.Content == null)
		{
			return;
		}
		float value = (keepScroll ? auditionLineScroll.Content.anchoredPosition.y : 0f);
		LockerDraw.Clear(auditionLineScroll.Content);
		float num = ((auditionLineScroll.Content.rect.width > 20f) ? (auditionLineScroll.Content.rect.width - 6f) : 500f);
		List<AuditionPlayItem> filteredAuditionItems = GetFilteredAuditionItems();
		if (filteredAuditionItems.Count == 0)
		{
			string value2 = ((!string.IsNullOrEmpty(cachedCatalogModeNote)) ? cachedCatalogModeNote : "当前分类下暂无匹配的语音条目（可切换上方分类或清空搜索词）");
			RectTransform parent = TexturedPlate(auditionLineScroll.Content, "EmptyVoiceBox", 0f, 4f, num, 76f, "plate_dark", LockerDraw.Panel, LockerDraw.Border);
			Label(parent, "T", "暂无匹配语音条目", 14f, 10f, num - 28f, 22f, 13, LockerDraw.Ink, TextAnchor.MiddleLeft, bold: true);
			Label(parent, "S", value2, 14f, 34f, num - 28f, 32f, 11, LockerDraw.Muted);
			auditionLineScroll.SetHeight(90f);
			return;
		}
		float num2 = 2f;
		for (int i = 0; i < filteredAuditionItems.Count; i++)
		{
			AuditionPlayItem auditionPlayItem = filteredAuditionItems[i];
			bool flag = !string.IsNullOrEmpty(auditionPlayingItemId) && auditionPlayingItemId == auditionPlayItem.Id;
			bool flag2 = auditionPlayItem.Turns != null && auditionPlayItem.Turns.Length > 1;
			bool audioReady = auditionPlayItem.AudioReady;
			float num3 = (flag2 ? 68f : 58f);
			Color color = ((!flag) ? LockerDraw.C(19, 23, 31, 245) : (audioReady ? LockerDraw.GreenBg : LockerDraw.C(42, 34, 20)));
			Color borderCol = ((!flag) ? (audioReady ? LockerDraw.Border : LockerDraw.C(96, 76, 42)) : (audioReady ? LockerDraw.Green : LockerDraw.Gold));
			RectTransform rectTransform = TexturedPlate(auditionLineScroll.Content, "VoiceRow_" + i, 0f, num2, num, num3, flag ? "plate_bronze" : "plate_dark", color, borderCol, raycast: true);
			Button button = LockerDraw.Button(rectTransform, color, flag);
			Color color2 = ((!audioReady) ? LockerDraw.C(168, 132, 68) : (flag ? LockerDraw.Green : (flag2 ? LockerDraw.Gold : LockerDraw.Accent)));
			LockerDraw.Image(rectTransform, "LeftBar", 0f, 6f, 3.5f, num3 - 12f, color2);
			float num4 = Mathf.Clamp(16f + (float)auditionPlayItem.Badge.Length * 11.5f, 92f, 146f);
			Pill(rectTransform, auditionPlayItem.Badge, 10f, 6f, num4, 19f, flag ? LockerDraw.C(16, 38, 32) : LockerDraw.C(12, 15, 22), (!audioReady) ? LockerDraw.C(222, 184, 110) : (flag ? LockerDraw.Green : (flag2 ? LockerDraw.Gold : LockerDraw.AccentBright)), (!audioReady) ? LockerDraw.C(120, 96, 52) : (flag ? LockerDraw.Green : (flag2 ? LockerDraw.Gold : LockerDraw.Border)));
			float num5 = 16f + num4;
			Label(rectTransform, "Title", auditionPlayItem.Title, num5, 5f, num - num5 - 92f, 20f, 11, flag ? LockerDraw.Ink : LockerDraw.C(172, 180, 196));
			if (audioReady)
			{
				LockerDraw.Icon(rectTransform, flag ? LockerGlyph.Sound : LockerGlyph.Play, num - 76f, 7f, 14f, flag ? LockerDraw.Green : LockerDraw.AccentBright);
				Label(rectTransform, "PlayTag", flag ? "播报中" : "试听", num - 58f, 5f, 50f, 20f, 11, flag ? LockerDraw.Green : LockerDraw.AccentBright, TextAnchor.MiddleLeft, bold: true);
			}
			else
			{
				Pill(rectTransform, "待配音", num - 74f, 6f, 64f, 19f, LockerDraw.C(38, 30, 18), LockerDraw.C(228, 186, 106), LockerDraw.C(126, 96, 48));
			}
			Text text = Label(rectTransform, "Sub", auditionPlayItem.PreviewSubtitle, 10f, 28f, num - 20f, num3 - 32f, 12, audioReady ? LockerDraw.C(236, 240, 247) : LockerDraw.C(214, 208, 194));
			text.horizontalOverflow = HorizontalWrapMode.Wrap;
			text.verticalOverflow = VerticalWrapMode.Truncate;
			AuditionPlayItem captured = auditionPlayItem;
			button.onClick.AddListener(delegate
			{
				PlayAuditionItem(captured);
				RebuildAuditionLineListOnly(keepScroll: true);
			});
			num2 += num3 + 5f;
		}
		auditionLineScroll.SetHeight(num2 + 8f);
		if (keepScroll)
		{
			auditionLineScroll.Content.anchoredPosition = new Vector2(0f, Mathf.Clamp(value, 0f, Mathf.Max(0f, num2 + 8f - auditionLineScroll.Height)));
		}
	}

	private bool IsAnyRefitVoicePlaying()
	{
		if (auditionQueue.Count > 0)
		{
			return true;
		}
		if (auditionSource != null && auditionSource.isPlaying)
		{
			return true;
		}
		if (!string.IsNullOrEmpty(auditionPlayingItemId))
		{
			return Time.unscaledTime < auditionNextTurnAt;
		}
		return false;
	}

	private bool CanRefitEventPreempt(int incomingPriority)
	{
		if (!IsAnyRefitVoicePlaying())
		{
			return true;
		}
		if (incomingPriority < auditionCurrentPriority)
		{
			return false;
		}
		if (incomingPriority == auditionCurrentPriority && Time.unscaledTime - auditionStartedAt < 2.4f)
		{
			return false;
		}
		return true;
	}

	private static bool CheckRefitCooldown(string key)
	{
		if (refitEventCooldowns.TryGetValue(key, out var value))
		{
			return Time.realtimeSinceStartup >= value;
		}
		return true;
	}

	private static void StampRefitCooldown(string key, float cooldownSec)
	{
		refitEventCooldowns[key] = Time.realtimeSinceStartup + cooldownSec;
	}

	private bool PlayRefitEventTurns(string eventId, string eventTitle, int priority, Gfl2InteractionEngine.AuditionTurnInfo[] turns)
	{
		if (turns == null || turns.Length == 0 || plugin.Audio == null)
		{
			return false;
		}
		if (!CanRefitEventPreempt(priority))
		{
			return false;
		}
		for (int i = 0; i < turns.Length; i++)
		{
			if (turns[i] == null || string.IsNullOrEmpty(turns[i].Wav) || !plugin.Audio.HasAudioFile(turns[i].Wav))
			{
				return false;
			}
		}
		StopVoiceAudition();
		auditionShowEnemies = false;
		auditionCurrentPriority = priority;
		auditionStartedAt = Time.unscaledTime;
		auditionPlayingItemId = eventId ?? "refit_event";
		auditionCurrentTitle = eventTitle ?? "";
		auditionTotalTurns = turns.Length;
		auditionPlayedTurns = 0;
		for (int j = 0; j < turns.Length; j++)
		{
			auditionQueue.Enqueue(turns[j]);
		}
		Gfl2InteractionEngine.AuditionTurnInfo turn = auditionQueue.Dequeue();
		if (!PlaySingleTurnNow(turn))
		{
			StopVoiceAudition();
			return false;
		}
		return true;
	}

	private string RefitEscortId(int seat)
	{
		if (EchelonSettings.Current.MasterEnabled)
		{
			EchelonSlotConfig slot = EchelonSettings.GetSlot(seat);
			if (slot != null && slot.DeployEnabled)
			{
				string[] array = plugin.Assignments?.GetCustomPool("escort." + seat);
				if (array == null || array.Length != 1)
				{
					return null;
				}
				return plugin.Catalog?.FindNonSelfPlayable(array[0])?.Character?.id;
			}
		}
		return null;
	}

	private string RefitSelfId()
	{
		if (!plugin.AppearanceEnabled)
		{
			return null;
		}
		return plugin.Catalog?.FindPlayable(plugin.ChoiceId)?.Character?.id;
	}

	private List<string> RefitSortieMembers()
	{
		List<string> list = new List<string>(5);
		if (!EchelonSettings.Current.MasterEnabled)
		{
			return list;
		}
		string text = RefitSelfId();
		if (DollAffinityStore.IsPlayableDollId(text))
		{
			list.Add(text);
		}
		for (int i = 1; i <= 4; i++)
		{
			string text2 = RefitEscortId(i);
			if (DollAffinityStore.IsPlayableDollId(text2) && !list.Contains(text2))
			{
				list.Add(text2);
			}
		}
		return list;
	}

	private bool RefitSynergyStillValid()
	{
		if (activeRefitSynergy == null)
		{
			return true;
		}
		List<string> members = RefitSortieMembers();
		return activeRefitSynergy.All((Gfl2InteractionEngine.AuditionTurnInfo t) => members.Contains(t.CharId));
	}

	private void OnRefitStandby(WardrobeChoice choice)
	{
		string text = choice?.Character?.id;
		if (!string.IsNullOrEmpty(text) && (auditionPlayingItemId == "refit:deploy:" + text || !RefitSynergyStillValid()))
		{
			StopVoiceAudition();
		}
	}

	internal void TriggerRefitSlotOrSortieVoice(string slotKey, WardrobeChoice choice)
	{
		string text = choice?.Character?.id;
		Gfl2InteractionEngine instance = Gfl2InteractionEngine.Instance;
		if (string.IsNullOrEmpty(text) || plugin.Audio == null || instance == null)
		{
			return;
		}
		bool num = string.IsNullOrEmpty(slotKey) || slotKey == "self";
		string text2 = RefitSelfId();
		bool flag = text2 == "gfl2.commandermale.cn29186";
		bool flag2;
		if (num)
		{
			if (text2 != text)
			{
				return;
			}
			flag2 = true;
		}
		else
		{
			if (!slotKey.StartsWith("escort.", StringComparison.Ordinal) || !int.TryParse(slotKey.Substring("escort.".Length), out var result) || result < 1 || result > 4 || !DollAffinityStore.IsPlayableDollId(text))
			{
				return;
			}
			flag2 = RefitEscortId(result) == text;
		}
		if (flag2 && DollAffinityStore.IsPlayableDollId(text) && CanRefitEventPreempt(4) && CheckRefitCooldown("refit:synergy:global") && instance.TryPickRefitSquadSynergy(RefitSortieMembers(), flag, text, (string k) => CheckRefitCooldown("refit:synergy:" + k), out var synergyKey, out var synergyTitle, out var turns) && PlayRefitEventTurns("refit:synergy:" + synergyKey, "编队出击共鸣 · " + synergyTitle, 4, turns))
		{
			activeRefitSynergy = turns;
			StampRefitCooldown("refit:synergy:global", 120f);
			StampRefitCooldown("refit:synergy:" + synergyKey, 900f);
			StampRefitCooldown("refit:deploy:global", 6.5f);
			Gfl2InteractionEngine.AuditionTurnInfo[] array = turns;
			foreach (Gfl2InteractionEngine.AuditionTurnInfo auditionTurnInfo in array)
			{
				StampRefitCooldown("refit:deploy:" + auditionTurnInfo.CharId, 14f);
			}
		}
		else
		{
			if (!CanRefitEventPreempt(1) || !CheckRefitCooldown("refit:deploy:global") || !CheckRefitCooldown("refit:deploy:" + text))
			{
				return;
			}
			bool highAffinity = flag && plugin.Affinity != null && plugin.Affinity.IsHighAffinity(text);
			string text3 = (flag2 ? "deploy" : "standby");
			if (instance.TryPickRefitDollWhisper(text, text3, highAffinity, flag, out var wav))
			{
				Gfl2InteractionEngine.AuditionTurnInfo[] turns2 = new Gfl2InteractionEngine.AuditionTurnInfo[1]
				{
					new Gfl2InteractionEngine.AuditionTurnInfo
					{
						CharId = text,
						SpeakerName = VoiceSubtitleOverlay.LookupSpeakerName(text, choice.Character.name),
						Wav = wav,
						AudioReady = true
					}
				};
				if (PlayRefitEventTurns("refit:" + text3 + ":" + text, flag2 ? "出击整备确认" : "入席确认", 1, turns2))
				{
					StampRefitCooldown("refit:deploy:global", 5.5f);
					StampRefitCooldown("refit:deploy:" + text, 14f);
				}
			}
		}
	}
}
