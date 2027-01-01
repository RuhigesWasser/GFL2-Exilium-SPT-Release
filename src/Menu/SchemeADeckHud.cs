using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Chat;
using JsonType;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed partial class SchemeADeckHud : MonoBehaviour
{
	private sealed class Pin
	{
		public HoloSectorNode Node;

		public int Number;

		public TextMeshProUGUI Name;

		public TextMeshProUGUI Title;

		public Image Landmark;

		public BridgeChartGraphic Row;

		public BridgeChartGraphic Tag;

		public BridgeChartGraphic Marker;

		public BridgeChartGraphic Stem;

		public BridgeChartGraphic Leader;

		public BridgeChartGraphic Lock;

		public Vector2 Origin;

		public Rect Rect;

		public float Width;
	}

	private sealed class DutyTeam
	{
		public string key = "";

		public string name = "";

		public string shortName = "";

		public string logo = "";

		public string en = "";

		public bool selfOnlySquad;

		[JsonIgnore]
		internal Button Tab;

		[JsonIgnore]
		internal Image Surface;

		[JsonIgnore]
		internal TextMeshProUGUI Title;

		[JsonIgnore]
		internal TextMeshProUGUI Count;

		[JsonIgnore]
		internal readonly List<BridgeSceneStage.CharacterOptionItem> Members = new List<BridgeSceneStage.CharacterOptionItem>();
	}

	private sealed class Membership
	{
		public string squad = "";
	}

	private sealed class DutyMeta
	{
		public DutyTeam[] squads = Array.Empty<DutyTeam>();

		public Dictionary<string, Membership> characters = new Dictionary<string, Membership>();
	}

	private sealed class DutyTile
	{
		internal BridgeSceneStage.CharacterOptionItem Choice;

		internal RectTransform Root;

		internal RawImage Portrait;

		internal CanvasGroup Visibility;

		internal bool Resolved;

		internal float Elapsed;

		internal Image Rim;

		internal Image Back;

		internal TextMeshProUGUI Text;
	}

	private sealed class EmissionPlate
	{
		internal OpticalButton Sensor;

		internal readonly List<BridgeInk> Surfaces = new List<BridgeInk>(12);

		internal void RefreshAtlases()
		{
			for (int num = Surfaces.Count - 1; num >= 0; num--)
			{
				BridgeInk bridgeInk = Surfaces[num];
				if (!bridgeInk)
				{
					Surfaces.RemoveAt(num);
				}
				else if (bridgeInk.RecheckAtlas())
				{
					Transform transform = bridgeInk.transform;
					for (int i = 0; i < transform.childCount; i++)
					{
						TMP_SubMeshUI component = transform.GetChild(i).GetComponent<TMP_SubMeshUI>();
						if ((bool)component && !component.GetComponent<BridgeInk>())
						{
							Add(component, bridgeInk.Layer);
						}
					}
				}
			}
		}

		internal void Add(Graphic graphic, int kind)
		{
			if ((bool)graphic)
			{
				BridgeInk bridgeInk = graphic.gameObject.AddComponent<BridgeInk>();
				bridgeInk.Bind(graphic, kind);
				Surfaces.Add(bridgeInk);
			}
		}
	}

	private sealed class HoverSlideState
	{
		public RectTransform Target;

		public Vector2 BasePos;

		public Vector2 HoverOffset;

		public Image BgImage;

		public Sprite IdleSprite;

		public Sprite HoverSprite;

		public Image SpineImage;

		public RawImage FrostedBlurRaw;

		public Rect BaseUvRect;

		public bool Hovered;
	}

	private const float RailW = 310f;

	private const float InfoW = 376f;

	private const float RowStep = 52f;

	private static readonly Color Ice = new Color(0.43f, 0.923f, 0.965f);

	private static readonly Color Snow = new Color(0.92f, 0.975f, 1f);

	private static readonly Color Copper = new Color(1f, 0.635f, 0.254f);

	private static readonly Color Dusk = new Color(0.016f, 0.043f, 0.063f, 0.95f);

	private static readonly Color Muted = new Color(0.58f, 0.707f, 0.746f);

	private static readonly Color Thin = new Color(0.48f, 0.79f, 0.885f, 0.24f);

	private static readonly Color Deep = new Color(0.032f, 0.08f, 0.107f, 0.95f);

	private static readonly Color Faint = new Color(0.32f, 0.718f, 0.81f, 0.145f);

	private static readonly Color Edged = new Color(0.156f, 0.77f, 0.885f, 0.78f);

	private RectTransform _chart;

	private RectTransform _rails;

	private RectTransform _list;

	private RectTransform _tips;

	private RectTransform _details;

	private RectTransform _action;

	private RectTransform _steps;

	private RectTransform _leaderRoot;

	private RectTransform _locatorRoot;

	private ScrollRect _siteScroll;

	private TextMeshProUGUI _siteCount;

	private TextMeshProUGUI _siteName;

	private TextMeshProUGUI _status;

	private TextMeshProUGUI _description;

	private TextMeshProUGUI _metaTime;

	private TextMeshProUGUI _people;

	private TextMeshProUGUI _actors;

	private TextMeshProUGUI _locationTime;

	private TextMeshProUGUI _clockHeading;

	private TextMeshProUGUI _clock0;

	private TextMeshProUGUI _clock1;

	private TextMeshProUGUI _cta;

	private TextMeshProUGUI _ctaSummary;

	private TextMeshProUGUI _available;

	private TextMeshProUGUI _locked;

	private BridgeChartGraphic _time0;

	private BridgeChartGraphic _time1;

	private BridgeChartGraphic _go;

	private BridgeChartGraphic _badge;

	private BridgeChartGraphic _regionZone;

	private Func<DateTime> _getTime;

	private LocationSettings.Location _nightFactory;

	private readonly List<Pin> _pins = new List<Pin>();

	private Pin _activePin;

	private Pin _hoverPin;

	private Vector2 _lastViewport;

	private float _lastProgress = -1f;

	private bool _layoutChanged = true;

	private BridgeReliefScope _overviewScope;

	private BridgeReliefScope _siteScope;

	private readonly RawImage[] _teamFaces = new RawImage[4];

	private TextMeshProUGUI _intelNote;

	private TextMeshProUGUI _overviewTitle;

	private TextMeshProUGUI _overviewHint;

	private Image _overviewSymbol;

	private BridgeChartGraphic _overviewLocator;

	private ScrollRect _intelScroll;

	private RectTransform _intelPosition;

	private Image _lockedBoard;

	private Image _siteSymbol;

	private Image _firstHour;

	private Image _secondHour;

	private static readonly Color OnCopper = new Color(0.128f, 0.092f, 0.059f);

	private static readonly int[] Lanes = new int[11]
	{
		-27, 26, -55, 54, -84, 83, -115, 115, 0, -158,
		158
	};

	private TextMeshProUGUI _slotReadout;

	private readonly OpticalButton[] _sensors = new OpticalButton[4];

	private static readonly Color CloudInk = new Color(0.925f, 0.974f, 1f);

	private static readonly Color EtchedInk = new Color(0.699f, 0.814f, 0.859f);

	private static readonly Color AmberInk = new Color(1f, 0.694f, 0.36f);

	private static readonly Color LightInk = new Color(0.48f, 0.938f, 1f);

	private TextMeshProUGUI _operatorLevel;

	private RawImage _operatorBust;

	private Image _operatorFallback;

	private string _operatorChoice;

	private RectTransform _nameRail;

	private RectTransform _commandRail;

	private Vector2 _identitySize;

	private Vector2 _instrumentSize;

	private int _instrumentPixels;

	private const float _railWidth = 842f;

	private TextMeshProUGUI _mailText;

	private Image _envelope;

	private int _mailShown = -1;

	private readonly List<DutyTeam> _teams = new List<DutyTeam>();

	private readonly List<DutyTile> _tiles = new List<DutyTile>();

	private readonly List<BridgeSceneStage.CharacterOptionItem> _dutyOptions = new List<BridgeSceneStage.CharacterOptionItem>();

	private readonly Dictionary<string, Texture2D> _dutyArt = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

	private RectTransform _dutyPanel;

	private RectTransform _dutyTeams;

	private RectTransform _dutyThumb;

	private TextMeshProUGUI _dutyName;

	private TextMeshProUGUI _dutyGroup;

	private TextMeshProUGUI _dutyScope;

	private TextMeshProUGUI _dutyCount;

	private TextMeshProUGUI _dutyFollowText;

	private RawImage _dutyCrest;

	private RawImage _scopeInsignia;

	private GameObject _teamSeal;

	private TextMeshProUGUI _unitCallsign;

	private float _gridRowStep;

	private Image _dutyFollow;

	private Button _dutyApply;

	private ScrollRect _dutyScroll;

	private Vector2 _dutySize;

	private string _dutyKey;

	private int _preloadCursor;

	private bool _revealing;

	private const float CrewW = 1128f;

	private const float CrewH = 954f;

	private const float GridH = 676f;

	private const float StepY = 169f;

	private const float StepX = 160.5f;

	private const int DutyColumns = 5;

	private readonly List<EmissionPlate> _emission = new List<EmissionPlate>(7);

	private bool _reportInk;

	private bool _faceLease;

	private float _focusReveal = 1f;

	private BridgeMailSegments _mailDigits;

	private RectTransform _readout;

	private RectTransform _musicSlot;

	private RectTransform _musicPlate;

	private Button _musicKey;

	private Button _musicNative;

	private Image _record;

	private Image _nativeRecord;

	private Text _trackName;

	private TMP_Text _sourceTitle;

	private TextMeshProUGUI _trackInk;

	private string _lastTrack;

	private Func<RectTransform, Action> _musicEntry;

	private Action _musicDetach;

	private GameObject _portScreen;

	private RectTransform _portMount;

	private RectTransform _portBack;

	private GameObject _demoNotice;

	private float _demoHide;

	private CanvasGroup _portView;

	private float _openSeconds;

	private readonly EmissionPlate[] _portFilms = new EmissionPlate[3];

	private float _portClock;

	private static bool _portFallbackLogged;

	private readonly HoverSlideState[] _projectedPlates = new HoverSlideState[4];

	private readonly BridgeReceiver[] _receivers = new BridgeReceiver[7];

	private RectTransform _glass;

	private Canvas _projectionCanvas;

	private bool _projecting;

	private RectTransform _receiverFrame;

	private readonly BridgeSteering _steering = new BridgeSteering();

	private bool _menuProjection = true;

	private float _glassTime;

	private int _anchorRow = -1;

	private Vector2 _anchorPointer;

	private Vector2 _selectionOffset;

	private Vector3 _bearing;

	private float _linger;

	private float _dwell;

	private float _driftRoom = 1f;

	private bool _selectionStarted;

	private bool _selectionRequested;

	private const BindingFlags AllFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	private static readonly HashSet<string> VanillaLocationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"bigmap", "factory4_day", "factory4_night", "Woods", "RezervBase", "Interchange", "Shoreline", "laboratory", "Lighthouse", "TarkovStreets",
		"Sandbox", "Sandbox_high", "Labyrinth", "Terminal"
	};

	private const string TplRoubles = "5449016a4bdc2d6f028b456f";

	private const string TplDollars = "5696686a4bdc2da3298b456a";

	private const string TplEuros = "569668774bdc2da2298b4568";

	private MenuScreen _menuScreen;

	private BridgeSceneStage _stage;

	private CommunityModCompatManager _compat;

	private TMP_FontAsset _eftFont;

	private TMP_FontAsset _modernFont;

	private RectTransform _hudRoot;

	private RawImage _stageViewportRawImage;

	private readonly List<RawImage> _frostedBlurViews = new List<RawImage>();

	private CanvasGroup _l1Group;

	private CanvasGroup _holoGroup;

	private GameObject _pureViewHint;

	private bool _pureViewActive;

	private TextMeshProUGUI _commanderRankTmp;

	private TextMeshProUGUI _rubTmp;

	private TextMeshProUGUI _usdTmp;

	private TextMeshProUGUI _eurTmp;

	private TextMeshProUGUI _adjutantBtnTmp;

	private int _lastWardrobeEscortCount = -1;

	private HoverSlideState _deployHoverState;

	private GameObject _deployReconnectOverlay;

	private TextMeshProUGUI _directHint;

	private bool _lastReconnectState;

	private readonly List<HoverSlideState> _hoverItems = new List<HoverSlideState>();

	private readonly Dictionary<Button, EMenuType> _hostButtons = new Dictionary<Button, EMenuType>();

	private volatile bool _registryDirty;

	private int _dockRevision = -1;

	private GameObject _modDockModal;

	private RectTransform _modDockListContainer;

	private GameObject _adjutantModal;

	private RectTransform _adjutantListContainer;

	private readonly List<HoloSectorNode> _sectorNodes = new List<HoloSectorNode>();

	private string _selectedLocationId;

	private EDateTime _selectedDateTime;

	private Button _confirmHolo;

	private TextMeshProUGUI _holoEscortTmp;

	private float _nextTelemetryRefresh;

	private static readonly Color ColPanelDark = new Color(0.035f, 0.055f, 0.082f, 0.9f);

	private static readonly Color ColCardIdle = new Color(0.065f, 0.095f, 0.135f, 0.93f);

	private static readonly Color ColBorder = new Color(0.24f, 0.33f, 0.44f, 0.65f);

	private static readonly Color ColOrange = new Color(0.97f, 0.46f, 0.1f, 1f);

	private static readonly Color ColCyan = new Color(0.24f, 0.82f, 0.98f, 1f);

	private static readonly Color ColEmerald = new Color(0.2f, 0.84f, 0.58f, 1f);

	private static readonly Color ColAmber = new Color(0.98f, 0.75f, 0.18f, 1f);

	private static MethodInfo _iceUnlock;

	private static bool _iceChecked;

	private TarkovApplication _telemetryApp;

	private RectTransform _services;

	private RectTransform _serviceViewport;

	private Image _serviceTop;

	private Image _serviceUnder;

	private GridLayoutGroup _serviceLayout;

	private TextMeshProUGUI _noServices;

	private bool DutyOpen
	{
		get
		{
			if ((bool)_adjutantModal)
			{
				return _adjutantModal.activeSelf;
			}
			return false;
		}
	}

	private float FocusVisibility => _focusReveal * _focusReveal * (3f - 2f * _focusReveal);

	internal bool BlocksInventoryShortcut
	{
		get
		{
			if (!base.isActiveAndEnabled || !BridgeNavigation.OwnsMenu(_menuScreen))
			{
				return false;
			}
			if (DutyOpen || _pureViewActive || ((bool)_modDockModal && _modDockModal.activeInHierarchy) || ((bool)_stage && (_stage.IsHoloModeTarget || _stage.HoloFlightProgress > 0.01f)))
			{
				return true;
			}
			ChatScreen chatScreen = (MonoBehaviourSingleton<CommonUI>.Instantiated ? MonoBehaviourSingleton<CommonUI>.Instance.ChatScreen : null);
			if ((bool)(UnityEngine.Object)(object)chatScreen)
			{
				return ((Behaviour)(object)chatScreen).isActiveAndEnabled;
			}
			return false;
		}
	}

	internal bool HasScreenLease
	{
		get
		{
			if (!PortShown && !_faceLease)
			{
				if ((bool)_stage)
				{
					return _stage.FaceBusy;
				}
				return false;
			}
			return true;
		}
	}

	private bool PortShown
	{
		get
		{
			if ((bool)_portScreen)
			{
				return _portScreen.activeSelf;
			}
			return false;
		}
	}

	public bool MenuProjectionEnabled
	{
		get
		{
			return _menuProjection;
		}
		set
		{
			_menuProjection = value;
			SyncMenuLight(0f);
		}
	}

	private static RectTransform Box(RectTransform t, float x, float y, float width, float height)
	{
		Vector2 vector = (t.pivot = new Vector2(0f, 1f));
		Vector2 anchorMin = (t.anchorMax = vector);
		t.anchorMin = anchorMin;
		t.anchoredPosition = new Vector2(x, 0f - y);
		t.sizeDelta = new Vector2(width, height);
		return t;
	}

	private static RectTransform ChartRoot(string name, Transform parent)
	{
		RectTransform obj = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
		obj.SetParent(parent, worldPositionStays: false);
		return obj;
	}

	private static BridgeChartGraphic Surface(string name, Transform parent, BridgeChartGraphic.Form form, float x, float y, float w, float h, Color color, Color edge = default(Color), Color accent = default(Color), float cut = 0f)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(BridgeChartGraphic));
		obj.transform.SetParent(parent, worldPositionStays: false);
		BridgeChartGraphic component = obj.GetComponent<BridgeChartGraphic>();
		component.raycastTarget = false;
		component.Style = form;
		component.Cut = cut;
		component.Tint(color, edge, accent);
		Box(component.rectTransform, x, y, w, h);
		return component;
	}

	private static Button BindChart(BridgeChartGraphic g, UnityAction action)
	{
		Button button = g.gameObject.AddComponent<Button>();
		button.targetGraphic = g;
		g.raycastTarget = true;
		ColorBlock colors = button.colors;
		colors.normalColor = Color.white;
		colors.highlightedColor = new Color(1.25f, 1.38f, 1.42f, 1f);
		colors.pressedColor = new Color(0.76f, 0.82f, 0.885f);
		colors.disabledColor = Color.white;
		colors.selectedColor = Color.white;
		colors.fadeDuration = 0.085f;
		button.colors = colors;
		button.onClick.AddListener(action);
		button.navigation = new Navigation
		{
			mode = Navigation.Mode.None
		};
		return button;
	}

	private TextMeshProUGUI TypeAt(Transform parent, string value, float x, float y, float w, float h, float size, Color col, bool bold = false, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
	{
		TextMeshProUGUI obj = (bold ? CreateModernTmp("Label", parent, value, size, align) : CreateTmp("Label", parent, value, size, align));
		Box(obj.rectTransform, x, y, w, h);
		obj.color = col;
		obj.enableWordWrapping = false;
		obj.enableAutoSizing = true;
		obj.fontSizeMin = Mathf.Max(11f, size * 0.72f);
		obj.fontSizeMax = size;
		obj.overflowMode = TextOverflowModes.Ellipsis;
		return obj;
	}

	private static void Rule(Transform t, float x, float y, float w, Color color)
	{
		Surface("Rule", t, BridgeChartGraphic.Form.Rule, x, y, w, 1f, color);
	}

	private static string Landmark(string id)
	{
		switch ((id ?? "").ToLowerInvariant())
		{
		case "factory4_day":
		case "factory4_night":
			return "tool_site_factory";
		case "terminal":
			return "tool_site_tarkovterminal";
		case "sandbox_high":
			return "tool_site_sandbox";
		case "lighthouse":
		case "laboratory":
		case "icebreaker":
		case "rezervbase":
		case "labyrinth":
		case "shoreline":
		case "bigmap":
		case "woods":
		case "interchange":
		case "tarkovstreets":
		case "sandbox":
			return "tool_site_" + id.ToLowerInvariant();
		default:
			return "tool_site_other";
		}
	}

	private static BridgeReliefScope Scope(RectTransform p)
	{
		BridgeReliefScope bridgeReliefScope = Box(ChartRoot("LocalRelief", p), 24f, 99f, 328f, 98f).gameObject.AddComponent<BridgeReliefScope>();
		bridgeReliefScope.raycastTarget = false;
		return bridgeReliefScope;
	}

	private void ChartCrew()
	{
		if ((bool)_stage && (bool)_teamFaces[0])
		{
			string[] array = _stage.RosterImages();
			for (int i = 0; i < 4; i++)
			{
				Texture2D texture2D = (string.IsNullOrEmpty(array[i]) ? null : DutyTexture("Cards/" + array[i]));
				RawImage obj = _teamFaces[i];
				obj.texture = texture2D;
				obj.enabled = texture2D;
			}
		}
	}

	private void BuildHoloSandtableOverlay(Transform parent)
	{
		_chart = ChartRoot("Bridge.RegionUI", parent);
		RectTransform chart = _chart;
		RectTransform chart2 = _chart;
		Vector2 vector = (_chart.pivot = Vector2.one * 0.5f);
		Vector2 anchorMin = (chart2.anchorMax = vector);
		chart.anchorMin = anchorMin;
		_chart.sizeDelta = new Vector2(1920f, 1080f);
		_leaderRoot = ChartRoot("Leaders", _chart);
		StretchFull(_leaderRoot);
		_locatorRoot = ChartRoot("Locations", _chart);
		StretchFull(_locatorRoot);
		BridgeChartGraphic bridgeChartGraphic = Surface("BackBridgeBtn", _chart, BridgeChartGraphic.Form.Tag, 36f, 38f, 210f, 60f, Dusk);
		bridgeChartGraphic.Artwork(Master("back"));
		BindChart(bridgeChartGraphic, BackFromTable);
		Ink(bridgeChartGraphic.transform, "Return", ExiliumLanguage.Display("返回舰桥"), 57f, 0f, 122f, 59f, 21f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_steps = Box(ChartRoot("Route", _chart), 0f, 32f, 648f, 70f);
		Art(_steps, "steps", 0f, 0f, 648f, 70f);
		string[] array = new string[3]
		{
			ExiliumLanguage.Display("选择地点"),
			ExiliumLanguage.Display("选择身份"),
			ExiliumLanguage.Display("出击准备")
		};
		for (int i = 0; i < 3; i++)
		{
			int num = 38 + i * 211;
			Ink(_steps, "Index", "0" + (i + 1), num, 1f, 34f, 66f, 19f, (i == 0) ? OnCopper : Muted, TextAlignmentOptions.Center, bold: true);
			Ink(_steps, "Step", array[i], num + 46, 1f, 128f, 66f, 22f, (i == 0) ? OnCopper : Muted, TextAlignmentOptions.MidlineLeft, i == 0);
		}
		_regionZone = Surface("Local", _chart, BridgeChartGraphic.Form.Tag, 0f, 32f, 256f, 70f, Dusk);
		_regionZone.Artwork(Master("local"));
		Ink(_regionZone.transform, "Label", ExiliumLanguage.Display("当地时间"), 81f, 17f, 72f, 35f, 15.4f, EtchedInk);
		_locationTime = Ink(_regionZone.transform, "Time", "--:--", 151f, 5f, 87f, 58f, 24.5f, Snow, TextAlignmentOptions.Center, bold: true);
		_rails = Surface("HoloSectorRailCard", _chart, BridgeChartGraphic.Form.Panel, 36f, 138f, 310f, 856f, Dusk).rectTransform;
		BridgeChartGraphic component = _rails.GetComponent<BridgeChartGraphic>();
		component.Artwork(Master("sectors"));
		component.raycastTarget = true;
		Ink(_rails, "Title", ExiliumLanguage.Display("行动区域"), 29f, 22f, 170f, 59f, 29f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_siteCount = Ink(_rails, "Count", "", 188f, 28f, 86f, 46f, 19f, CloudInk, TextAlignmentOptions.MidlineRight, bold: true);
		RectTransform rectTransform = Box(ChartRoot("RailViewport", _rails), 20f, 105f, 278f, 678f);
		rectTransform.gameObject.AddComponent<RectMask2D>();
		_list = Box(ChartRoot("HoloPinsArea", rectTransform), 0f, 0f, 278f, 678f);
		_siteScroll = rectTransform.gameObject.AddComponent<ScrollRect>();
		_siteScroll.viewport = rectTransform;
		_siteScroll.content = _list;
		_siteScroll.horizontal = false;
		_siteScroll.vertical = true;
		_siteScroll.scrollSensitivity = 70.200005f;
		_siteScroll.movementType = ScrollRect.MovementType.Clamped;
		Surface("Signal", _rails, BridgeChartGraphic.Form.Signal, 31f, 810f, 22f, 23f, Ice);
		Ink(_rails, "RailNote", ExiliumLanguage.Display("全息战术沙盘"), 64f, 800f, 171f, 40f, 16f, EtchedInk);
		_tips = Surface("Brief", _chart, BridgeChartGraphic.Form.Panel, 0f, 0f, 376f, 336f, Dusk).rectTransform;
		_tips.GetComponent<BridgeChartGraphic>().Artwork(Master("survey"));
		_overviewLocator = Surface("Locator", _tips, BridgeChartGraphic.Form.Target, 22f, 29f, 42f, 42f, Ice);
		_overviewSymbol = Art(_tips, "tool_site_other", 22f, 27f, 43f, 43f, LightInk);
		_overviewSymbol.enabled = false;
		_overviewTitle = Ink(_tips, "Name", ExiliumLanguage.Display("地点情报"), 76f, 25f, 267f, 47f, 27f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_overviewScope = Scope(_tips);
		_overviewHint = Ink(_tips, "Hint", "", 26f, 204f, 323f, 42f, 17.7f, Snow);
		_available = Ink(_tips, "Available", "", 39f, 267f, 157f, 39f, 19f, Ice, TextAlignmentOptions.MidlineLeft, bold: true);
		Surface("Lock", _tips, BridgeChartGraphic.Form.Lock, 200f, 276f, 20f, 20f, Muted);
		_locked = Ink(_tips, "Locked", "", 231f, 267f, 115f, 39f, 17f, EtchedInk);
		_details = Surface("HoloBriefingCard", _chart, BridgeChartGraphic.Form.Panel, 0f, 0f, 376f, 718f, Dusk).rectTransform;
		BridgeChartGraphic component2 = _details.GetComponent<BridgeChartGraphic>();
		component2.Artwork(Master("brief"));
		component2.raycastTarget = true;
		_siteSymbol = Art(_details, "tool_site_other", 20f, 25f, 47f, 47f, AmberInk);
		Surface("NameRule", _details, BridgeChartGraphic.Form.Rule, 75f, 33f, 1.2f, 31f, new Color(0.66f, 0.83f, 0.89f, 0.61f)).rectTransform.localRotation = Quaternion.Euler(0f, 0f, -19f);
		_siteName = Ink(_details, "RegionName", "", 94f, 19f, 254f, 59f, 29f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_siteScope = Scope(_details);
		_badge = Surface("Availability", _details, BridgeChartGraphic.Form.Tag, 198f, 161f, 149f, 30f, Dusk, Thin, Ice, 9f);
		_status = Ink(_badge.transform, "State", "", 5f, 0f, 137f, 29f, 15f, Ice, TextAlignmentOptions.Center, bold: true);
		Art(_details, "tool_timelimit", 25f, 211f, 21f, 21f, LightInk);
		Art(_details, "tool_people", 141f, 211f, 21f, 21f, LightInk);
		Art(_details, "tool_roles", 238f, 211f, 21f, 21f, LightInk);
		Ink(_details, "TimeCap", ExiliumLanguage.Display("时限"), 49f, 209f, 72f, 25f, 15f, EtchedInk);
		Ink(_details, "PeopleCap", ExiliumLanguage.Display("人数"), 166f, 209f, 52f, 25f, 15f, EtchedInk);
		Ink(_details, "ActorsCap", ExiliumLanguage.Display("可选身份"), 263f, 209f, 86f, 25f, 15f, EtchedInk);
		_metaTime = Ink(_details, "RaidDuration", "", 26f, 234f, 91f, 35f, 19.5f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_people = Ink(_details, "TeamSize", "", 140f, 234f, 69f, 35f, 20f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_actors = Ink(_details, "Roles", "", 239f, 234f, 112f, 35f, 18f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_intelNote = Ink(_details, "Intro", ExiliumLanguage.Display("区域简报"), 36f, 282f, 313f, 31f, 17f, Ice, TextAlignmentOptions.MidlineLeft, bold: true);
		RectTransform rectTransform2 = Box(ChartRoot("IntelViewport", _details), 27f, 324f, 321f, 149f);
		rectTransform2.gameObject.AddComponent<Image>().color = Color.clear;
		rectTransform2.gameObject.AddComponent<RectMask2D>();
		_intelScroll = rectTransform2.gameObject.AddComponent<ScrollRect>();
		_intelScroll.horizontal = false;
		_intelScroll.vertical = true;
		_intelScroll.viewport = rectTransform2;
		_intelScroll.scrollSensitivity = 47f;
		_intelScroll.movementType = ScrollRect.MovementType.Clamped;
		_description = Ink(rectTransform2, "Details", "", 0f, 0f, 309f, 149f, 17f, new Color(0.801f, 0.859f, 0.89f), TextAlignmentOptions.TopLeft);
		_description.enableAutoSizing = false;
		_description.overflowMode = TextOverflowModes.Overflow;
		_intelScroll.content = _description.rectTransform;
		_intelPosition = Surface("IntelPosition", _details, BridgeChartGraphic.Form.Rule, 348f, 324f, 2f, 50f, Ice).rectTransform;
		_intelScroll.onValueChanged.AddListener(delegate
		{
			UpdateIntelScroll();
		});
		_description.enableWordWrapping = true;
		_description.lineSpacing = 10f;
		_description.fontSizeMin = 14.5f;
		_lockedBoard = Art(_details, "restricted", 25f, 530f, 325f, 65f);
		Ink(_lockedBoard.transform, "LockCaption", ExiliumLanguage.Display("等待解锁"), 61f, 0f, 187f, 65f, 19f, Muted, TextAlignmentOptions.MidlineLeft, bold: true);
		_clockHeading = Ink(_details, "Windows", "", 35f, 488f, 305f, 37f, 17f, EtchedInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_time0 = Surface("Time0", _details, BridgeChartGraphic.Form.Tag, 25f, 530f, 156f, 59f, Deep);
		_time1 = Surface("Time1", _details, BridgeChartGraphic.Form.Tag, 194f, 530f, 156f, 59f, Deep);
		BindChart(_time0, delegate
		{
			SelectHoloDateTime(EDateTime.CURR);
		});
		BindChart(_time1, delegate
		{
			SelectHoloDateTime(EDateTime.PAST);
		});
		_firstHour = Art(_time0.transform, "tool_sun", 11f, 16f, 27f, 27f);
		_secondHour = Art(_time1.transform, "tool_moon", 11f, 16f, 27f, 27f);
		_clock0 = Ink(_time0.transform, "First", "", 38f, 1f, 108f, 55f, 20f, Snow, TextAlignmentOptions.Center, bold: true);
		_clock1 = Ink(_time1.transform, "Second", "", 38f, 1f, 108f, 55f, 20f, Snow, TextAlignmentOptions.Center, bold: true);
		_holoEscortTmp = Ink(_details, "Team", "", 27f, 637f, 103f, 41f, 17f, EtchedInk, TextAlignmentOptions.MidlineLeft, bold: true);
		for (int num2 = 0; num2 < 4; num2++)
		{
			BridgeChartGraphic bridgeChartGraphic2 = Surface("Escort" + num2, _details, BridgeChartGraphic.Form.Tag, 139 + num2 * 54, 630f, 49f, 52f, Deep, Thin, Color.clear, 6f);
			Ink(bridgeChartGraphic2.transform, "Slot", "0" + (num2 + 1), 0f, 0f, 49f, 52f, 14f, Muted, TextAlignmentOptions.Center);
			_teamFaces[num2] = DutyArt(bridgeChartGraphic2.transform, "Face", null, 2f, 3f, 45f, 45f);
		}
		_action = ChartRoot("Next", _chart);
		_action.sizeDelta = new Vector2(376f, 114f);
		_go = Surface("ConfirmSectorBtn", _action, BridgeChartGraphic.Form.Panel, 0f, 0f, 376f, 114f, Dusk);
		_go.Artwork(Master("next_off"));
		_confirmHolo = BindChart(_go, ConfirmHoloSectorAndEnterNativeSideSelection);
		_cta = Ink(_action, "Action", "", 32f, 23f, 230f, 46f, 27f, Snow, TextAlignmentOptions.MidlineLeft, bold: true);
		_ctaSummary = Ink(_action, "Foot", "", 33f, 68f, 225f, 28f, 16f, EtchedInk);
		_details.gameObject.SetActive(value: false);
	}

	private void RebuildHoloPinButtons()
	{
		_activePin = (_hoverPin = null);
		bool flag = _pins.Count > 0 && _pins.Count == _sectorNodes.Count;
		int num = 0;
		while (flag && num < _pins.Count)
		{
			HoloSectorNode node = _pins[num].Node;
			HoloSectorNode holoSectorNode = _sectorNodes[num];
			flag = node.Id == holoSectorNode.Id && node.LocalizedName == holoSectorNode.LocalizedName && node.Locked == holoSectorNode.Locked;
			num++;
		}
		if (flag)
		{
			for (int i = 0; i < _pins.Count; i++)
			{
				_pins[i].Node = _sectorNodes[i];
			}
			_layoutChanged = true;
			_siteScroll.StopMovement();
			_list.anchoredPosition = Vector2.zero;
			return;
		}
		foreach (Pin pin2 in _pins)
		{
			BridgeChartGraphic[] array = new BridgeChartGraphic[5] { pin2.Row, pin2.Marker, pin2.Tag, pin2.Stem, pin2.Leader };
			foreach (BridgeChartGraphic obj in array)
			{
				obj.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(obj.gameObject);
			}
		}
		_pins.Clear();
		_layoutChanged = true;
		float num2 = Mathf.Clamp(681f / (float)Mathf.Max(1, _sectorNodes.Count), 52f, 62f);
		float num3 = num2 - 4f;
		_list.sizeDelta = new Vector2(278f, Mathf.Max(678f, (float)_sectorNodes.Count * num2 - 4f));
		_siteScroll.StopMovement();
		_list.anchoredPosition = Vector2.zero;
		int num4 = 0;
		int num5 = 0;
		foreach (HoloSectorNode sectorNode in _sectorNodes)
		{
			string site = sectorNode.Id;
			Pin pin = new Pin();
			num4 = (pin.Number = num4 + 1);
			pin.Node = sectorNode;
			Pin p = pin;
			_pins.Add(p);
			p.Row = Surface("HoloPin_" + site, _list, BridgeChartGraphic.Form.Row, 0f, (float)(num4 - 1) * num2, 278f, num3, Deep);
			BindChart(p.Row, delegate
			{
				SelectHoloLocation(site);
			});
			p.Landmark = Art(p.Row.transform, Landmark(site), 11f, (num3 - 34f) * 0.5f, 34f, 34f, EtchedInk);
			p.Name = TypeAt(p.Row.transform, sectorNode.LocalizedName, 57f, 0f, 181f, num3, 20.6f, Snow, bold: true);
			if (sectorNode.Locked)
			{
				num5++;
				Surface("Lock", p.Row.transform, BridgeChartGraphic.Form.Lock, 242f, (num3 - 23f) * 0.5f, 22f, 23f, Muted);
			}
			p.Marker = Surface("Site_" + site, _locatorRoot, BridgeChartGraphic.Form.Marker, 0f, 0f, 35f, 35f, Ice, Edged);
			BindChart(p.Marker, delegate
			{
				SelectHoloLocation(site);
			});
			p.Width = Mathf.Clamp(p.Name.GetPreferredValues(sectorNode.LocalizedName).x + 37f + (float)(sectorNode.Locked ? 17 : 0), 83f, 194f);
			p.Stem = Surface("Stem", _leaderRoot, BridgeChartGraphic.Form.Rule, 0f, 0f, 1f, 1f, Ice);
			p.Leader = Surface("Leader", _leaderRoot, BridgeChartGraphic.Form.Rule, 0f, 0f, 1f, 1f, Ice);
			p.Tag = Surface("Locator_" + site, _locatorRoot, BridgeChartGraphic.Form.Tag, 0f, 0f, p.Width, 37f, Deep, Thin, Ice, 7f);
			BindChart(p.Tag, delegate
			{
				SelectHoloLocation(site);
			});
			p.Row.Pointed = (p.Marker.Pointed = (p.Tag.Pointed = delegate(bool over)
			{
				Highlight(p, over);
			}));
			if (sectorNode.Locked)
			{
				p.Lock = Surface("Lock", p.Tag.transform, BridgeChartGraphic.Form.Lock, 8f, 7f, 22f, 23f, Muted);
			}
			p.Title = TypeAt(p.Tag.transform, sectorNode.LocalizedName, sectorNode.Locked ? 29 : 7, 0f, p.Width - (float)(sectorNode.Locked ? 35 : 14), 36f, 19f, Snow, bold: true, TextAlignmentOptions.Center);
		}
		_siteCount.text = ExiliumLanguage.Display(num4 + ExiliumLanguage.Display(" 处"));
		_available.text = ExiliumLanguage.Display(num4 - num5 + ExiliumLanguage.Display("  处可选"));
		_locked.text = ExiliumLanguage.Display(num5 + ExiliumLanguage.Display("  处未解锁"));
	}

	private void Highlight(Pin p, bool over)
	{
		if (!_stage || !_stage.IsHoloModeTarget || !_pins.Contains(p))
		{
			return;
		}
		Pin hoverPin = _hoverPin;
		if (over)
		{
			_hoverPin = p;
		}
		else if (hoverPin == p)
		{
			_hoverPin = null;
		}
		if (hoverPin != _hoverPin)
		{
			if (hoverPin != null)
			{
				PaintSite(hoverPin);
			}
			if (_hoverPin != null)
			{
				PaintSite(_hoverPin);
			}
			if (_activePin == null)
			{
				SurveySite(_hoverPin);
			}
		}
	}

	private void SurveySite(Pin preview)
	{
		HoloSectorNode holoSectorNode = preview?.Node;
		_overviewScope.Set(_stage, _sectorNodes, holoSectorNode);
		_overviewLocator.enabled = holoSectorNode == null;
		_overviewSymbol.enabled = holoSectorNode != null;
		_overviewTitle.text = ExiliumLanguage.Display(holoSectorNode?.LocalizedName ?? ExiliumLanguage.Display("地点情报"));
		if (holoSectorNode == null)
		{
			_overviewHint.text = ExiliumLanguage.Display(ExiliumLanguage.Display("点选地标或左侧列表，查看区域情报"));
			return;
		}
		_overviewSymbol.sprite = preview.Landmark.sprite;
		_overviewSymbol.color = (holoSectorNode.Locked ? Muted : LightInk);
		if (holoSectorNode.Locked)
		{
			_overviewHint.text = ExiliumLanguage.Display(ExiliumLanguage.Display("该区域尚未开放，可点选查看解锁条件"));
			return;
		}
		string text = (holoSectorNode.DisabledForScav ? "PMC" : ((!holoSectorNode.PmcAllowed) ? "SCAV" : "PMC / SCAV"));
		string text2 = ((holoSectorNode.EscapeTimeLimit > 0) ? (holoSectorNode.EscapeTimeLimit + ExiliumLanguage.Display(" 分钟\u3000")) : "");
		string text3 = ((holoSectorNode.MaxPlayers > 0) ? (((holoSectorNode.MinPlayers > 0 && holoSectorNode.MinPlayers < holoSectorNode.MaxPlayers) ? (holoSectorNode.MinPlayers + "–") : "") + holoSectorNode.MaxPlayers + ExiliumLanguage.Display(" 人\u3000")) : "");
		_overviewHint.text = ExiliumLanguage.Display(text2 + text3 + text);
	}

	private void PaintSite(Pin p)
	{
		bool flag = p == _activePin;
		bool locked = p.Node.Locked;
		bool flag2 = p == _hoverPin;
		Color color = (locked ? Muted : (flag ? Copper : (flag2 ? Color.white : Ice)));
		Color border = (flag ? Copper : (flag2 ? Ice : (locked ? Muted : Edged)));
		Color color2 = (flag ? new Color(0.28f, 0.159f, 0.062f, 0.945f) : (flag2 ? new Color(0.047f, 0.237f, 0.29f, 0.98f) : ((p.Number % 2 == 0) ? Deep : new Color(0.045f, 0.101f, 0.134f, 0.9f))));
		p.Row.Artwork(Master((!locked) ? (flag ? "row_active" : (flag2 ? "row_hot" : "row_base")) : ((flag || flag2) ? "row_closed" : "row_held")));
		p.Name.color = ((!locked) ? (flag ? OnCopper : Snow) : (flag ? CloudInk : Muted));
		p.Landmark.color = (locked ? Muted : (flag ? OnCopper : (flag2 ? Ice : new Color(0.61f, 0.795f, 0.83f))));
		p.Tag.Tint(flag ? new Color(0.22f, 0.103f, 0.031f, 0.964f) : (flag2 ? color2 : new Color(0.009f, 0.033f, 0.05f, 0.92f)), border, color, flag);
		p.Marker.Tint(color, border, Color.clear, flag || flag2);
		p.Title.color = (flag ? Copper : (locked ? new Color(0.745f, 0.798f, 0.819f) : Snow));
		BridgeChartGraphic leader = p.Leader;
		Color color3 = (p.Stem.color = color);
		leader.color = color3;
	}

	private void SelectHoloLocation(string locationId)
	{
		Pin pin = _pins.Find((Pin p) => p.Node.Id == locationId);
		_selectedLocationId = pin?.Node.Id;
		_activePin = pin;
		_stage?.SyncHoloBeacons(_sectorNodes, _selectedLocationId);
		foreach (Pin pin2 in _pins)
		{
			PaintSite(pin2);
		}
		HoloSectorNode holoSectorNode = pin?.Node;
		_tips.gameObject.SetActive(holoSectorNode == null);
		_details.gameObject.SetActive(holoSectorNode != null);
		bool flag = holoSectorNode != null && !holoSectorNode.Locked;
		_confirmHolo.interactable = flag;
		_go.Artwork(Master(flag ? "next_go" : ((holoSectorNode != null) ? "next_lock" : "next_off")));
		_cta.color = (flag ? Snow : Muted);
		_ctaSummary.color = (flag ? AmberInk : Muted);
		if (holoSectorNode == null)
		{
			SurveySite(_hoverPin);
		}
		else
		{
			_siteScope.Set(_stage, _sectorNodes, holoSectorNode);
			ChartCrew();
		}
		_cta.text = ExiliumLanguage.Display(flag ? ExiliumLanguage.Display("选择身份") : ((holoSectorNode == null) ? ExiliumLanguage.Display("选择地点") : ExiliumLanguage.Display("地点未解锁")));
		_ctaSummary.text = ExiliumLanguage.Display(flag ? holoSectorNode.LocalizedName : ((holoSectorNode == null) ? ExiliumLanguage.Display("下一步\u3000选择身份") : (holoSectorNode.IsIcebreaker ? ExiliumLanguage.Display("继续推进破冰船任务") : ExiliumLanguage.Display("当前进度尚未开放"))));
		_selectedDateTime = EDateTime.CURR;
		if (holoSectorNode == null)
		{
			UpdateClock();
			return;
		}
		_siteSymbol.sprite = pin.Landmark.sprite;
		_siteName.text = ExiliumLanguage.Display(holoSectorNode.LocalizedName);
		string text = ElmoMainMenuApi.TryGetSectorBadge(holoSectorNode.Id);
		_status.text = ExiliumLanguage.Display(holoSectorNode.Locked ? ExiliumLanguage.Display("未解锁") : ((!string.IsNullOrEmpty(text)) ? text : (holoSectorNode.HasAccessKeyRequirement ? ExiliumLanguage.Display("需要通行凭证") : ((!holoSectorNode.PmcAllowed) ? ExiliumLanguage.Display("PMC 等级受限") : (holoSectorNode.IsModMap ? ExiliumLanguage.Display("扩展区域") : ExiliumLanguage.Display("已开放"))))));
		_status.color = (holoSectorNode.Locked ? Muted : ((holoSectorNode.HasAccessKeyRequirement || !holoSectorNode.PmcAllowed) ? Copper : Ice));
		_actors.text = ExiliumLanguage.Display(holoSectorNode.Locked ? "--" : (holoSectorNode.DisabledForScav ? "PMC" : ((!holoSectorNode.PmcAllowed) ? "SCAV" : "PMC / SCAV")));
		_description.text = ExiliumLanguage.Display((!holoSectorNode.Locked) ? (((!holoSectorNode.PmcAllowed) ? (ExiliumLanguage.Display("PMC 需要 ") + holoSectorNode.MinLevel + ExiliumLanguage.Display(" 至 ") + holoSectorNode.MaxLevel + ExiliumLanguage.Display(" 级。\n")) : "") + holoSectorNode.Description) : (holoSectorNode.IsIcebreaker ? ExiliumLanguage.Display("完成破冰船的前置任务后可选择此地。") : ExiliumLanguage.Display("尚未满足该地点的进入条件。")));
		_intelNote.text = ExiliumLanguage.Display(holoSectorNode.Locked ? ExiliumLanguage.Display("解锁条件") : ExiliumLanguage.Display("区域简报"));
		_lockedBoard.gameObject.SetActive(holoSectorNode.Locked);
		float y = _description.GetPreferredValues(_description.text, 309f, 8192f).y;
		_description.rectTransform.sizeDelta = new Vector2(309f, Mathf.Max(149f, y + 5f));
		_intelScroll.StopMovement();
		_description.rectTransform.anchoredPosition = Vector2.zero;
		UpdateIntelScroll();
		_time1.gameObject.SetActive(holoSectorNode.TimeChoice && flag);
		_time0.rectTransform.anchoredPosition = new Vector2(holoSectorNode.TimeChoice ? 25 : 106, -530f);
		_badge.Tint(Dusk, Thin, holoSectorNode.Locked ? Muted : ((holoSectorNode.HasAccessKeyRequirement || !holoSectorNode.PmcAllowed) ? Copper : Ice));
		_time0.gameObject.SetActive(flag);
		_time0.GetComponent<Button>().interactable = holoSectorNode.TimeChoice && flag;
		_clockHeading.text = ExiliumLanguage.Display(holoSectorNode.Locked ? ExiliumLanguage.Display("出击限制") : (holoSectorNode.TimeChoice ? ExiliumLanguage.Display("选择当地时段") : ExiliumLanguage.Display("出击时段")));
		SelectHoloDateTime(EDateTime.CURR);
	}

	private void UpdateIntelScroll()
	{
		if ((bool)_intelPosition && (bool)_description)
		{
			float y = _description.rectTransform.sizeDelta.y;
			float num = Mathf.Clamp(22201f / y, 25f, 149f);
			_intelPosition.gameObject.SetActive(y > 150f);
			_intelPosition.sizeDelta = new Vector2(2f, num);
			_intelPosition.anchoredPosition = new Vector2(348f, -324f - (149f - num) * Mathf.Clamp01(_description.rectTransform.anchoredPosition.y / Mathf.Max(1f, y - 149f)));
		}
	}

	private void SelectHoloDateTime(EDateTime value)
	{
		HoloSectorNode holoSectorNode = _activePin?.Node;
		_selectedDateTime = ((holoSectorNode != null && holoSectorNode.TimeChoice && !holoSectorNode.Locked) ? value : EDateTime.CURR);
		if (holoSectorNode != null)
		{
			bool flag = _selectedDateTime == EDateTime.CURR;
			LocationSettings.Location obj = ((holoSectorNode.Id == "factory4_day" && !flag) ? _nightFactory : null);
			int num = obj?.MinPlayers ?? holoSectorNode.MinPlayers;
			int num2 = obj?.MaxPlayers ?? holoSectorNode.MaxPlayers;
			int num3 = obj?.EscapeTimeLimit ?? holoSectorNode.EscapeTimeLimit;
			_metaTime.text = ExiliumLanguage.Display((num3 <= 0) ? "--" : (num3 + ExiliumLanguage.Display(" 分钟")));
			_people.text = ExiliumLanguage.Display((num2 <= 0) ? "--" : ((num > 0 && num < num2) ? (num + "–" + num2) : num2.ToString()));
			Style(_time0, _clock0, flag);
			Style(_time1, _clock1, !flag);
			UpdateClock();
		}
		void Style(BridgeChartGraphic g, TextMeshProUGUI t, bool chosen)
		{
			g.Artwork(Master(chosen ? "time_on" : "time_off"));
			t.color = (chosen ? OnCopper : EtchedInk);
			((g == _time0) ? _firstHour : _secondHour).color = t.color;
		}
	}

	private void UpdateClock()
	{
		if (_getTime == null || !_locationTime)
		{
			return;
		}
		try
		{
			DateTime dateTime = _getTime();
			_locationTime.text = ExiliumLanguage.Display(dateTime.ToString("HH:mm"));
			HoloSectorNode holoSectorNode = _activePin?.Node;
			if (holoSectorNode == null)
			{
				return;
			}
			if (!holoSectorNode.TimeChoice)
			{
				_clock0.text = ExiliumLanguage.Display(ExiliumLanguage.Display("固定时段"));
				_firstHour.sprite = Master("tool_timelimit");
				return;
			}
			Icon(_firstHour, (holoSectorNode.Id == "factory4_day") ? 15 : dateTime.Hour);
			Icon(_secondHour, (holoSectorNode.Id == "factory4_day") ? 3 : dateTime.AddHours(-12.0).Hour);
			if (holoSectorNode.Id == "factory4_day")
			{
				_clock0.text = ExiliumLanguage.Display(ExiliumLanguage.Display("日间  15:28"));
				_clock1.text = ExiliumLanguage.Display(ExiliumLanguage.Display("夜间  03:28"));
			}
			else
			{
				_clock0.text = ExiliumLanguage.Display(dateTime.ToString("HH:mm:ss"));
				_clock1.text = ExiliumLanguage.Display(dateTime.AddHours(-12.0).ToString("HH:mm:ss"));
			}
		}
		catch (Exception)
		{
			_locationTime.text = ExiliumLanguage.Display("--:--");
			_clock0.text = ExiliumLanguage.Display(ExiliumLanguage.Display("时段 Ⅰ"));
			_clock1.text = ExiliumLanguage.Display(ExiliumLanguage.Display("时段 Ⅱ"));
		}
		static void Icon(Image target, int hour)
		{
			Sprite sprite = Master((hour >= 6 && hour < 18) ? "tool_sun" : "tool_moon");
			if (target.sprite != sprite)
			{
				target.sprite = sprite;
			}
		}
	}

	private void LayoutProjection(float progress)
	{
		Vector2 size = _hudRoot.rect.size;
		if (size.x < 1f || size.y < 1f || (!_layoutChanged && _lastViewport == size && Mathf.Approximately(_lastProgress, progress)))
		{
			return;
		}
		_lastProgress = progress;
		_lastViewport = size;
		_layoutChanged = false;
		float num = Mathf.Min(size.x / 1690f, size.y / 1080f);
		Vector2 vector = size / num;
		_chart.sizeDelta = vector;
		_chart.localScale = new Vector3(num, num, 1f);
		float num2 = vector.x - 36f - 376f;
		float num3 = (vector.y - 1080f) * 0.5f;
		Box(_steps, (vector.x - 648f) * 0.5f, 32f, 648f, 70f);
		Box(_regionZone.rectTransform, vector.x - 292f, 32f, 256f, 70f);
		Box(_rails, 36f, num3 + 138f, 310f, 856f);
		Box(_tips, num2, num3 + 513f, 376f, 336f);
		Box(_details, num2, num3 + 138f, 376f, 718f);
		Box(_action, num2, num3 + 876f, 376f, 114f);
		foreach (Pin pin in _pins)
		{
			Vector2 vector2 = _stage.ProjectBeaconToViewport01(pin.Node.Id, new Vector2(0.5f, 0.5f));
			pin.Origin = new Vector2(vector2.x * vector.x, (1f - vector2.y) * vector.y);
			Box(pin.Marker.rectTransform, pin.Origin.x - 17.5f, pin.Origin.y - 17.5f, 35f, 35f);
			pin.Rect = default(Rect);
		}
		foreach (Pin pin2 in _pins)
		{
			Locate(pin2, vector, num2);
		}
	}

	private void Locate(Pin p, Vector2 size, float right)
	{
		Rect rect = default(Rect);
		float num = float.MaxValue;
		int num2 = ((!(p.Origin.x < size.x * 0.496f)) ? 1 : (-1));
		int num3 = num2;
		int num4 = 0;
		while (num4 < 2)
		{
			int[] lanes = Lanes;
			foreach (float num5 in lanes)
			{
				for (int j = 0; j < 3; j++)
				{
					float num6 = (float)(36 + j * 54) + Mathf.Min(40f, Mathf.Abs(num5) * 0.45f);
					float num7 = ((num2 > 0) ? (p.Origin.x + num6) : (p.Origin.x - num6 - p.Width));
					float num8 = p.Origin.y + num5 - 18.5f;
					float num9 = Mathf.Clamp(num7, 368f, right - p.Width - 15f);
					float num10 = Mathf.Clamp(num8, 102f, size.y - 83f);
					Rect rect2 = new Rect(num9, num10, p.Width, 37f);
					float num11 = (float)(num4 * 44 + j * 39) + Mathf.Abs(num5 + 18f) * 0.35f + (Mathf.Abs(num9 - num7) + Mathf.Abs(num10 - num8)) * 1.6f;
					if (num11 >= num)
					{
						continue;
					}
					Rect rect3 = new Rect(rect2.x - 6f, rect2.y - 5f, rect2.width + 12f, rect2.height + 10f);
					foreach (Pin pin in _pins)
					{
						if (rect3.Overlaps(new Rect(pin.Origin.x - 17f, pin.Origin.y - 17f, 34f, 34f)))
						{
							num11 += 1100f;
						}
						if (pin.Rect.width > 0f && rect3.Overlaps(pin.Rect))
						{
							num11 += 1850f;
						}
					}
					if (!(num11 >= num))
					{
						num = num11;
						rect = rect2;
						num3 = num2;
					}
				}
			}
			num4++;
			num2 = -num2;
		}
		p.Rect = rect;
		Box(p.Tag.rectTransform, rect.x, rect.y, rect.width, rect.height);
		Vector2 vector = new Vector2((num3 < 0) ? rect.xMax : rect.xMin, rect.center.y);
		Vector2 vector2 = vector - new Vector2((float)num3 * Mathf.Max(11f, Mathf.Abs(vector.x - p.Origin.x) - Mathf.Abs(vector.y - p.Origin.y)), 0f);
		Vector2 a = p.Origin + (vector2 - p.Origin).normalized * 11f;
		Segment(p.Stem.rectTransform, a, vector2);
		Segment(p.Leader.rectTransform, vector2, vector);
	}

	private static void Segment(RectTransform g, Vector2 a, Vector2 b)
	{
		Vector2 vector = b - a;
		Vector2 anchorMin = (g.anchorMax = Vector2.up);
		g.anchorMin = anchorMin;
		g.pivot = new Vector2(0f, 0.5f);
		g.anchoredPosition = new Vector2(a.x, 0f - a.y);
		g.sizeDelta = new Vector2(vector.magnitude + 0.7f, 1.4f);
		g.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(0f - vector.y, vector.x) * 57.29578f);
	}

	private static Sprite Master(string key)
	{
		return V4SpriteBank.Get("x22_" + key + ".png");
	}

	private static RectTransform Plate(string name, Transform parent, float w, float h)
	{
		RectTransform rectTransform = ChartRoot(name, parent);
		rectTransform.gameObject.AddComponent<PlateSpace>().Size(w, h);
		return rectTransform;
	}

	private static Image Art(Transform parent, string key, float x, float y, float w, float h, Color col = default(Color))
	{
		Sprite sprite = (key.StartsWith("v4_", StringComparison.Ordinal) ? V4SpriteBank.Get(key + ".png") : Master(key));
		Image component = CreateSpriteImage(key, parent, sprite, sliced: false).GetComponent<Image>();
		component.raycastTarget = false;
		component.color = ((col == default(Color)) ? Color.white : col);
		Box(component.rectTransform, x, y, w, h);
		return component;
	}

	private TextMeshProUGUI Ink(Transform p, string name, string text, float x, float y, float w, float h, float size, Color color, TextAlignmentOptions anchor = TextAlignmentOptions.MidlineLeft, bool bold = false)
	{
		TextMeshProUGUI textMeshProUGUI = CreateModernTmp(name, p, text, size, anchor);
		Box(textMeshProUGUI.rectTransform, x, y, w, h);
		textMeshProUGUI.color = color;
		textMeshProUGUI.fontStyle = (bold ? FontStyles.Bold : FontStyles.Normal);
		textMeshProUGUI.enableWordWrapping = false;
		textMeshProUGUI.enableAutoSizing = true;
		textMeshProUGUI.fontSizeMax = size;
		textMeshProUGUI.fontSizeMin = Mathf.Max(9.5f, size * 0.73f);
		textMeshProUGUI.overflowMode = TextOverflowModes.Ellipsis;
		return textMeshProUGUI;
	}

	private static Button ActionButton(GameObject owner, Graphic target, Action click)
	{
		Button button = owner.AddComponent<Button>();
		target.raycastTarget = true;
		button.targetGraphic = target;
		button.transition = Selectable.Transition.None;
		button.navigation = new Navigation
		{
			mode = Navigation.Mode.None
		};
		button.onClick.AddListener(delegate
		{
			click?.Invoke();
		});
		return button;
	}

	private void FitInstruments()
	{
		Vector2 size = _hudRoot.rect.size;
		if (!_nameRail || !_commandRail || size.x < 1f || size.y < 1f || (_instrumentSize == size && _instrumentPixels == Screen.height))
		{
			return;
		}
		_instrumentSize = size;
		_instrumentPixels = Screen.height;
		float num = Mathf.Clamp(856f / (float)Mathf.Max(1, Screen.height), 1f, 1.16f);
		float num2 = Mathf.Min(size.y / 1440f * num, size.x / 2010f);
		float num3 = Mathf.Min(size.x / 2560f, size.y / 1440f);
		float num4 = Mathf.InverseLerp(1.7777778f, 2.5f, size.x / size.y);
		float num5 = Mathf.Clamp01((1080f - (float)Screen.height) / 360f);
		float num6 = 1.08f - 0.15f * num4 * num5;
		float num7 = Mathf.Min(num2, size.y / 1440f * num6);
		Place(_nameRail, 47f * num3, 41f * num3, _identitySize.x * num7, _identitySize.y * num7);
		Place(_commandRail, size.x - 48f * num3 - 842f * num2, 40f * num3, 842f * num2, 96f * num2);
		if (_deployHoverState != null && (bool)_deployHoverState.Target)
		{
			float num8 = Mathf.Min(size.y / 1440f, size.x / 1920f);
			float num9 = 684f * num8;
			float num10 = 224f * num8;
			float num11 = size.x - 46f * num3 - num9;
			float num12 = size.y - 62f * num3 - num10;
			HoverSlideState deployHoverState = _deployHoverState;
			Place(deployHoverState.Target, num11, num12, num9, num10);
			deployHoverState.BasePos = deployHoverState.Target.anchoredPosition;
			deployHoverState.BaseUvRect = new Rect(num11 / size.x, (size.y - num12 - num10) / size.y, num9 / size.x, num10 / size.y);
			if ((bool)deployHoverState.FrostedBlurRaw)
			{
				deployHoverState.FrostedBlurRaw.uvRect = deployHoverState.BaseUvRect;
			}
		}
		void Place(RectTransform frame, float x, float top, float w, float h)
		{
			frame.anchorMin = new Vector2(x / size.x, 1f - (top + h) / size.y);
			frame.anchorMax = new Vector2((x + w) / size.x, 1f - top / size.y);
			Vector2 offsetMin = (frame.offsetMax = Vector2.zero);
			frame.offsetMin = offsetMin;
		}
	}

	private void BuildIdentity(Transform parent)
	{
		if (!Master("nbe_plate") || !Master("nbe_mark"))
		{
			BuildClassicIdentity(parent);
			return;
		}
		_identitySize = new Vector2(724f, 168f);
		RectTransform rectTransform = (_nameRail = ChartRoot("Bridge.Identity", parent));
		SetPxBox2560(rectTransform, 47f, 41f, _identitySize.x, _identitySize.y);
		RectTransform p = Plate("Identity", rectTransform, _identitySize.x, _identitySize.y);
		Art(p, "nbe_plate", 0f, 0f, _identitySize.x, _identitySize.y);
		Art(p, "nbe_mark", 13.292f, 2.9060001f, 306.768f, 122.43f).preserveAspect = true;
		_operatorLevel = Ink(p, "Level", "", 412f, 18f, 82f, 34f, 21f, AmberInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_commanderRankTmp = Ink(p, "Player", "", 363f, 53f, 322f, 43f, 28f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_commanderRankTmp.fontSizeMin = 15f;
		_rubTmp = Balance("Val_RUB", 62f, 168f);
		_usdTmp = Balance("Val_USD", 292f, 150f);
		_eurTmp = Balance("Val_EUR", 504f, 147f);
		TextMeshProUGUI Balance(string key, float x, float width)
		{
			TextMeshProUGUI textMeshProUGUI = Ink(p, key, "", x, 117f, width, 37f, 22f, CloudInk);
			textMeshProUGUI.enableAutoSizing = false;
			textMeshProUGUI.richText = false;
			return textMeshProUGUI;
		}
	}

	private static void ShowBalance(TextMeshProUGUI field, long amount)
	{
		if (!field)
		{
			return;
		}
		string text = amount.ToString("N0");
		if (field.text == text)
		{
			return;
		}
		if (!field.enableAutoSizing)
		{
			float num = (field.fontSize = field.fontSizeMax);
			float num2 = field.rectTransform.rect.width - 2f;
			float x = field.GetPreferredValues(text, 4096f, 128f).x;
			if (num2 > 0f && x > num2)
			{
				field.fontSize = Mathf.Floor(num * num2 / x * 10f) * 0.1f;
			}
		}
		field.text = ExiliumLanguage.Display(text);
	}

	private void BuildClassicIdentity(Transform parent)
	{
		_identitySize = new Vector2(690f, 140f);
		RectTransform rectTransform = (_nameRail = ChartRoot("Bridge.Identity", parent));
		SetPxBox2560(rectTransform, 47f, 41f, 690f, 140f);
		RectTransform rectTransform2 = Plate("Identity", rectTransform, 690f, 140f);
		Art(rectTransform2, "identity", 0f, 0f, 690f, 140f);
		Ink(rectTransform2, "Title", ExiliumLanguage.Display("逃离塔科夫：追放"), 105f, 20f, 232f, 53f, 28f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_operatorLevel = Ink(rectTransform2, "Level", "", 485f, 19f, 164f, 22f, 15.8f, AmberInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_commanderRankTmp = Ink(rectTransform2, "Player", "", 479f, 40f, 183f, 32f, 22.5f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_rubTmp = Ink(rectTransform2, "Val_RUB", "", 60f, 87f, 152f, 36f, 21.5f, CloudInk);
		_usdTmp = Ink(rectTransform2, "Val_USD", "", 269f, 87f, 126f, 36f, 21.5f, CloudInk);
		_eurTmp = Ink(rectTransform2, "Val_EUR", "", 453f, 87f, 126f, 36f, 21.5f, CloudInk);
	}

	private void RefreshWatch()
	{
		if (!_adjutantBtnTmp || !_stage)
		{
			return;
		}
		string currentPortraitId = _stage.CurrentPortraitId;
		string activeAdjutantDisplayName = _stage.ActiveAdjutantDisplayName;
		_adjutantBtnTmp.text = ExiliumLanguage.Display(string.IsNullOrWhiteSpace(activeAdjutantDisplayName) ? ExiliumLanguage.Display("更换看板") : activeAdjutantDisplayName);
		if ((bool)_operatorBust && (!(_operatorChoice == currentPortraitId) || !_operatorBust.texture))
		{
			_operatorChoice = currentPortraitId;
			int num = (string.IsNullOrEmpty(currentPortraitId) ? (-1) : currentPortraitId.LastIndexOf('.'));
			string text = ((num <= 0) ? null : currentPortraitId.Substring(0, num));
			Texture2D texture2D = ((text == null) ? null : (DutyTexture("Cards/" + text) ?? DutyTexture(text)));
			_operatorBust.texture = texture2D;
			_operatorBust.enabled = texture2D;
			if ((bool)_operatorFallback)
			{
				_operatorFallback.enabled = !texture2D;
			}
		}
	}

	private void BuildBridgeTools(Transform parent)
	{
		RectTransform rectTransform = (_commandRail = ChartRoot("Bridge.Commands", parent));
		SetPxBox2560(rectTransform, 1670f, 40f, 842f, 96f);
		RectTransform bar = Plate("CommandSurface", rectTransform, 842f, 96f);
		Art(bar, "helm_tray", 0f, 0f, 842f, 96f);
		BuildWatch(bar);
		Key("Pill_ModDock", 292f, 170f, "utility", ExiliumLanguage.Display("模组 / Fika"), 14f, "mods", ToggleModDockModal);
		Key("Pill_PureView", 462f, 86f, "view", null, 0f, "view", delegate
		{
			SetPureView(pure: true);
		});
		Key("Pill_Settings", 548f, 137f, "system", ExiliumLanguage.Display("设置"), 24f, "settings", delegate
		{
			TriggerMenuType(EMenuType.Settings);
		});
		Key("Pill_Exit", 685f, 141f, "exit", ExiliumLanguage.Display("退出"), 25f, null, delegate
		{
			TriggerMenuType(EMenuType.Exit);
		});
		void Key(string name, float left, float width, string glyph, string copy, float inset, string focus, Action cmd)
		{
			GameObject gameObject = CreatePanel(name, bar, Color.clear);
			Image component = gameObject.GetComponent<Image>();
			Box(component.rectTransform, left, 16f, width, 65f);
			Button button = ActionButton(gameObject, component, cmd);
			bool flag = glyph == "exit";
			bool flag2 = string.IsNullOrEmpty(copy);
			Image light = (flag ? Art(gameObject.transform, "tabhot", 1f, 4f, width - 4f, 55f) : Art(gameObject.transform, "key_" + focus, -5f, 0f, width + 10f, 65f));
			float num = (flag2 ? 36 : 32);
			Image image = Art(gameObject.transform, "tool_" + glyph, flag2 ? ((width - num) * 0.5f) : inset, 32f - num * 0.5f, num, num, flag ? new Color(1f, 0.59f, 0.51f) : new Color(0.77f, 0.888f, 0.93f));
			image.preserveAspect = true;
			if (!flag2)
			{
				ExiliumLanguage.StyleBridgeTool(Ink(gameObject.transform, "Lbl", copy, inset + 40f, 0f, width - inset - 48f, 64f, 21.5f, flag ? new Color(1f, 0.8f, 0.76f) : CloudInk), image, glyph);
			}
			gameObject.AddComponent<OpticalButton>().Init(button, light, image, null);
		}
	}

	private void BuildProjectionControls(Transform parent)
	{
		string[] array = new string[4] { "Stash", "Wardrobe", "Hideout", "Traders" };
		string[] array2 = new string[4]
		{
			ExiliumLanguage.Display("角色仓库"),
			ExiliumLanguage.Display("整备室"),
			ExiliumLanguage.Display("艾莫号基地"),
			ExiliumLanguage.Display("联络商网")
		};
		string[] array3 = new string[4]
		{
			null,
			ExiliumLanguage.Display("护航编队"),
			ExiliumLanguage.Display("藏身处\u3000干坞\u3000活动室"),
			ExiliumLanguage.Display("跳蚤市场")
		};
		Action[] array4 = new Action[4]
		{
			delegate
			{
				TriggerMenuType(EMenuType.Player);
			},
			OpenElmoWardrobeDirectly,
			ShowPort,
			delegate
			{
				TriggerMenuType(EMenuType.Trade);
			}
		};
		float[] array5 = new float[4] { 115f, 140f, 164f, 189f };
		float[] array6 = new float[4] { 270f, 390f, 510f, 629f };
		for (int num = 0; num < 4; num++)
		{
			Image plateImgOut;
			RawImage blurRawOut;
			Rect baseUvOut;
			GameObject gameObject = CreateFrostedPlate2560("Blade_0" + (num + 1) + "_" + array[num], parent, array5[num] - 8f, array6[num] - 8f, 462f, 107f, "x22_blade.png", null, raycastTarget: true, out plateImgOut, out blurRawOut, out baseUvOut);
			Button button = ActionButton(gameObject, plateImgOut, array4[num]);
			RectTransform rectTransform = Plate("OpticalSurface", gameObject.transform, 462f, 107f);
			Image image = Art(rectTransform, "blade_hot", 0f, 0f, 462f, 107f);
			Image image2 = Art(rectTransform, "catch", 1.75f, 0f, 34f, 107f);
			Image image3 = Art(rectTransform, "v4_ico_" + array[num].ToLowerInvariant(), 47f, 27f, 52f, 52f);
			image3.preserveAspect = true;
			TextMeshProUGUI textMeshProUGUI = ExiliumLanguage.MenuFace(Ink(rectTransform, "Name", array2[num], 139f, 14f, 248f, 45f, 32.5f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true), title: true);
			textMeshProUGUI.characterSpacing = ExiliumLanguage.MenuSpacing(2.1f);
			Color color = new Color(0.768f, 0.916f, 0.939f);
			TextMeshProUGUI textMeshProUGUI2 = num == 0 ? null :
				ExiliumLanguage.MenuFace(Ink(rectTransform, "Description", array3[num], 144f, 58f, (num == 3) ? 80 : 247, 29f, 17.4f, color), title: false);
			if (num == 1)
			{
				_slotReadout = textMeshProUGUI2;
			}
			TextMeshProUGUI index = null;
			if (num == 3)
			{
				index = ExiliumLanguage.MenuFace(Ink(rectTransform, "Visit", ExiliumLanguage.Display("商人拜访"), 232f, 58f, 118f, 29f, 17.4f, color), title: false);
			}
			OpticalButton opticalButton = gameObject.AddComponent<OpticalButton>();
			opticalButton.Init(button, image, image3, image2);
			_sensors[num] = opticalButton;
			LayFilm(opticalButton, plateImgOut, image, image3, image2, textMeshProUGUI, textMeshProUGUI2, index);
			if (num == 0)
			{
				StashShortcuts(rectTransform, opticalButton, color);
			}
			else if (num == 3)
			{
				CaptionShortcut(rectTransform, opticalButton, textMeshProUGUI2, "Merchant_Flea", 136f, 86f,
					() => TriggerMenuType(EMenuType.RagFair));
			}
			_projectedPlates[num] = RegisterHoverSlide((RectTransform)gameObject.transform, Vector2.zero, plateImgOut, plateImgOut.sprite, plateImgOut.sprite, image2, blurRawOut, baseUvOut);
		}
		ProjectionKey(parent, "SubChip_Mail", ExiliumLanguage.Choice("邮件", "Mail"), 214f, delegate
		{
			TriggerMenuType(EMenuType.Chat);
		});
		ProjectionKey(parent, "SubChip_Tasks", ExiliumLanguage.Display("任务"), 358f, delegate
		{
			PortCue("SubChip_Tasks", back: true);
			BridgeNavigation.Open(_menuScreen, EMenuType.Player, stashTab: EInventoryTab.Notes);
		});
		ProjectionKey(parent, "SubChip_Music", ExiliumLanguage.Display("音乐"), 502f, OpenMusic);
		BuildProjectionSurface(parent.parent);
	}

	private void StashShortcuts(Transform space, OpticalButton receiver, Color color)
	{
		var film = _emission[_emission.Count - 1];
		void Add(int index, string id, string text, EInventoryTab tab)
		{
			const float width = 54f;
			float x = 134f + index * width;
			var caption = Ink(space, id + "_Label", text, x, 58f, width, 29f, 17.4f, color, TextAlignmentOptions.Midline);
			ExiliumLanguage.MenuFace(caption, title: false);
			film.Add(caption, 4);
			CaptionShortcut(space, receiver, caption, id, x, width,
				() => BridgeNavigation.Open(_menuScreen, EMenuType.Player, stashTab: tab));
		}
		Add(0, "Stash_Gear", ExiliumLanguage.Choice("装备", "Gear"), EInventoryTab.Gear);
		// The 4.1.6 Mono client hosts Tasks under Notes.
		Add(1, "Stash_Tasks", ExiliumLanguage.Choice("任务", "Tasks"), EInventoryTab.Notes);
		Add(2, "Stash_Skills", ExiliumLanguage.Choice("技能", "Skills"), EInventoryTab.Skills);
	}

	private void CaptionShortcut(Transform space, OpticalButton receiver, TextMeshProUGUI caption,
		string id, float x, float width, Action action)
	{
		GameObject obj = CreatePanel(id, space, Color.clear);
		Image component = obj.GetComponent<Image>();
		Box(component.rectTransform, x, 56f, width, 35f);
		component.raycastPadding = Vector4.one * -180f;
		Button owner = ActionButton(obj, component, action);
		MarketLegend marketLegend = obj.AddComponent<MarketLegend>();
		marketLegend.Surface = receiver;
		marketLegend.Owner = owner;
		marketLegend.Text = caption;
		marketLegend.Cold = caption.color;
	}

	private void ProjectionKey(Transform parent, string id, string title, float x, Action action)
	{
		Image plateImgOut;
		RawImage blurRawOut;
		Rect baseUvOut;
		GameObject gameObject = CreateFrostedPlate2560(id, parent, x, 732f, 149f, 58f, "x22_chip.png", null, raycastTarget: true, out plateImgOut, out blurRawOut, out baseUvOut);
		Button button = ActionButton(gameObject, plateImgOut, action);
		RectTransform rectTransform = Plate("Key", gameObject.transform, 149f, 58f);
		Image image = Art(rectTransform, "chip_hot", 0f, 0f, 149f, 58f);
		TextMeshProUGUI textMeshProUGUI = ExiliumLanguage.MenuFace(Ink(rectTransform, "Lbl", title, 66f, 5f, 43f, 48f, 19.5f, CloudInk, TextAlignmentOptions.Center, bold: true), title: false);
		OpticalButton opticalButton = gameObject.AddComponent<OpticalButton>();
		opticalButton.Init(button, image, null, null);
		LayFilm(opticalButton, plateImgOut, image, null, null, textMeshProUGUI);
		if (id == "SubChip_Mail")
		{
			_mailText = textMeshProUGUI;
			BuildReadout(rectTransform);
		}
		else if (id == "SubChip_Tasks")
		{
			Image graphic = Art(rectTransform, "helm_tasks", 33f, 15f, 28f, 27f);
			_emission[_emission.Count - 1].Add(graphic, 1);
		}
		else
		{
			BuildMusicKey(rectTransform, button, textMeshProUGUI);
		}
		RegisterHoverSlide((RectTransform)gameObject.transform, Vector2.zero, plateImgOut, plateImgOut.sprite, plateImgOut.sprite, null, blurRawOut, baseUvOut);
	}

	private Texture2D DutyTexture(string relative)
	{
		string artFolder = BridgeOutfits.ArtFolder;
		if (string.IsNullOrEmpty(relative) || string.IsNullOrEmpty(artFolder))
		{
			return null;
		}
		if (_dutyArt.TryGetValue(relative, out var value))
		{
			return value;
		}
		Texture2D texture2D = null;
		try
		{
			string fullPath = Path.GetFullPath(Path.Combine(artFolder, relative + ".png"));
			if (!fullPath.StartsWith(Path.GetFullPath(artFolder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
			{
				_dutyArt[relative] = null;
				return null;
			}
			texture2D = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true);
			if (!texture2D.LoadImage(File.ReadAllBytes(fullPath), markNonReadable: true))
			{
				throw new InvalidDataException("Invalid portrait");
			}
			texture2D.name = "Bridge.Duty." + relative;
			texture2D.wrapMode = TextureWrapMode.Clamp;
			texture2D.filterMode = FilterMode.Trilinear;
		}
		catch (Exception ex)
		{
			if ((bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
			texture2D = null;
			Plugin.Log?.LogWarning("[Bridge] Roster image " + relative + " " + ex.Message);
		}
		_dutyArt[relative] = texture2D;
		return texture2D;
	}

	private void ReleaseDutyBusts()
	{
		if (_dutyArt.Count < 28)
		{
			return;
		}
		HashSet<Texture2D> hashSet = new HashSet<Texture2D>();
		if ((bool)_operatorBust && _operatorBust.texture is Texture2D item)
		{
			hashSet.Add(item);
		}
		RawImage[] teamFaces = _teamFaces;
		foreach (RawImage rawImage in teamFaces)
		{
			if ((bool)rawImage && rawImage.texture is Texture2D item2)
			{
				hashSet.Add(item2);
			}
		}
		foreach (DutyTile tile in _tiles)
		{
			if ((bool)tile.Portrait && tile.Portrait.texture is Texture2D item3 && !hashSet.Contains(item3))
			{
				tile.Portrait.texture = null;
				tile.Portrait.enabled = false;
				tile.Resolved = false;
			}
		}
		List<string> list = new List<string>();
		foreach (KeyValuePair<string, Texture2D> item4 in _dutyArt)
		{
			if (item4.Key.StartsWith("Cards/", StringComparison.Ordinal) && !hashSet.Contains(item4.Value))
			{
				if ((bool)item4.Value)
				{
					UnityEngine.Object.Destroy(item4.Value);
				}
				list.Add(item4.Key);
			}
		}
		foreach (string item5 in list)
		{
			_dutyArt.Remove(item5);
		}
	}

	private void ReleaseDutyTextures()
	{
		foreach (Texture2D value in _dutyArt.Values)
		{
			if ((bool)value)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		_dutyArt.Clear();
	}

	private RawImage DutyArt(Transform parent, string name, string file, float x, float y, float w, float h)
	{
		RawImage rawImage = Box(ChartRoot(name, parent), x, y, w, h).gameObject.AddComponent<RawImage>();
		rawImage.texture = DutyTexture(file);
		rawImage.enabled = rawImage.texture;
		rawImage.raycastTarget = false;
		return rawImage;
	}

	private Button PlateButton(Transform parent, string key, string plate, string label, float x, float y, float w, float h, Action click)
	{
		GameObject gameObject = CreateSpriteImage(key, parent, Master(plate), sliced: false);
		Image component = gameObject.GetComponent<Image>();
		Box(component.rectTransform, x, y, w, h);
		Button button = ActionButton(gameObject, component, click);
		if (!string.IsNullOrEmpty(label))
		{
			float num = ((plate == "follow") ? 40 : 0);
			float num2 = ((plate == "confirm") ? 48 : 0);
			TextMeshProUGUI dutyFollowText = Ink(gameObject.transform, "Text", label, num, 0f, w - num - num2, h, 18f, CloudInk, TextAlignmentOptions.Center, bold: true);
			if (plate == "follow")
			{
				_dutyFollowText = dutyFollowText;
			}
		}
		OpticalButton opticalButton = gameObject.AddComponent<OpticalButton>();
		Image image = ((plate == "confirm") ? Art(gameObject.transform, "confirm_hot", 0f, 0f, w, h) : Art(gameObject.transform, "tabhot", 4f, 3f, w - 8f, h - 6f));
		image.rectTransform.SetSiblingIndex(0);
		if (plate == "exit")
		{
			image.enabled = false;
		}
		opticalButton.Init(button, image, null, null);
		return button;
	}

	private void BuildAdjutantModal(Transform parent)
	{
		_adjutantModal = CreatePanel("AdjutantPickerModal", parent, new Color(0.006f, 0.016f, 0.023f, 0.015f));
		RectTransform rectTransform = (RectTransform)_adjutantModal.transform;
		StretchFull(rectTransform);
		Image component = CreateSpriteImage("PreviewShade", rectTransform, Master("veil"), sliced: false).GetComponent<Image>();
		StretchFull(component.rectTransform);
		component.rectTransform.anchorMax = new Vector2(0.765f, 1f);
		component.raycastTarget = false;
		RectTransform rectTransform2 = (_dutyPanel = Box(ChartRoot("Bridge.Duty", rectTransform), 0f, 0f, 1128f, 954f));
		Art(rectTransform2, "crew", 0f, 0f, 1128f, 954f);
		Ink(rectTransform2, "Title", ExiliumLanguage.Display("舰桥"), 34f, 35f, 207f, 56f, 34f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		Button button = PlateButton(rectTransform2, "Duty_Follow", "follow", ExiliumLanguage.Display("跟随主战"), 824f, 37f, 192f, 51f, delegate
		{
			PreviewDuty("$follow_pmc");
		});
		_dutyFollow = button.GetComponent<Image>();
		PlateButton(rectTransform2, "Pill_CloseAdjModal", "exit", "", 1030f, 35f, 60f, 56f, delegate
		{
			CloseDuty(confirm: false);
		});
		_dutyTeams = Box(ChartRoot("Duty.Squads", rectTransform2), 26f, 119f, 241f, 733f);
		_dutyScope = Ink(rectTransform2, "Group", "", 299f, 125f, 560f, 39f, 22f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_dutyCount = Ink(rectTransform2, "Count", "", 877f, 125f, 206f, 39f, 16.4f, LightInk, TextAlignmentOptions.MidlineRight);
		RectTransform rectTransform3 = Box(ChartRoot("SquadSeal", rectTransform2), 606f, 582f, 480f, 228f);
		_teamSeal = rectTransform3.gameObject;
		Art(rectTransform3, "crest_dial", 0f, 0f, 480f, 228f, new Color(1f, 1f, 1f, 0.5f));
		_scopeInsignia = DutyArt(rectTransform3, "UnitMark", null, 260f, 53f, 163f, 163f);
		_scopeInsignia.color = new Color(0.73f, 0.933f, 0.99f, 0.115f);
		_unitCallsign = Ink(rectTransform3, "Callsign", "", 0f, 158f, 224f, 28f, 16f, new Color(0.68f, 0.871f, 0.95f, 0.38f), TextAlignmentOptions.MidlineRight);
		_unitCallsign.characterSpacing = 3.4f;
		RectTransform rectTransform4 = Box(ChartRoot("PortraitViewport", rectTransform2), 294f, 167f, 800f, 676f);
		rectTransform4.gameObject.AddComponent<Image>().color = Color.clear;
		rectTransform4.gameObject.AddComponent<RectMask2D>();
		_adjutantListContainer = Box(ChartRoot("DollPortraits", rectTransform4), 0f, 0f, 800f, 676f);
		_dutyScroll = rectTransform4.gameObject.AddComponent<ScrollRect>();
		_dutyScroll.horizontal = false;
		_dutyScroll.vertical = true;
		_dutyScroll.inertia = true;
		_dutyScroll.decelerationRate = 0.105f;
		_dutyScroll.scrollSensitivity = 86f;
		_dutyScroll.movementType = ScrollRect.MovementType.Clamped;
		_dutyScroll.viewport = rectTransform4;
		_dutyScroll.content = _adjutantListContainer;
		_dutyScroll.onValueChanged.AddListener(delegate
		{
			UpdateDutyScroll();
		});
		Surface("Track", rectTransform2, BridgeChartGraphic.Form.Rule, 1100f, 168f, 2f, 676f, new Color(0.36f, 0.57f, 0.63f, 0.28f));
		_dutyThumb = Surface("Visible", rectTransform2, BridgeChartGraphic.Form.Rule, 1099f, 168f, 4f, 148f, LightInk).rectTransform;
		GameObject obj = CreatePanel("RosterScroller", rectTransform2, Color.clear);
		Box((RectTransform)obj.transform, 1092f, 168f, 18f, 676f);
		obj.AddComponent<DutyScrollHandle>().Initialize(_dutyScroll);
		_dutyCrest = DutyArt(rectTransform2, "DutyCrest", null, 42f, 872f, 57f, 57f);
		BuildDutySearch(rectTransform2);
		_dutyName = Ink(rectTransform2, "DollName", "", 116f, 867f, 403f, 37f, 24.5f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		_dutyGroup = Ink(rectTransform2, "DollSquad", "", 117f, 904f, 394f, 23f, 15.5f, EtchedInk);
		PlateButton(rectTransform2, "Duty_Cancel", "cancel", ExiliumLanguage.Display("取消"), 706f, 873f, 143f, 55f, delegate
		{
			CloseDuty(confirm: false);
		});
		_dutyApply = PlateButton(rectTransform2, "Duty_Confirm", "confirm", ExiliumLanguage.Display("确认"), 861f, 873f, 230f, 55f, delegate
		{
			CloseDuty(confirm: true);
		});
		_adjutantModal.SetActive(value: false);
	}

	private void SizeDuty()
	{
		Vector2 size = _hudRoot.rect.size;
		if (!(size.x < 1f) && !(size.y < 1f) && !(size == _dutySize))
		{
			_dutySize = size;
			float num = Mathf.Min(size.y / 1060f, size.x * 0.604f / 1128f);
			_dutyPanel.localScale = Vector3.one * num;
			_dutyPanel.anchoredPosition = new Vector2(size.x * 0.02f, (0f - (size.y - 954f * num)) * 0.5f);
		}
	}

	private void BuildDutyRoster()
	{
		List<BridgeSceneStage.CharacterOptionItem> availableAdjutantOptions = _stage.GetAvailableAdjutantOptions();
		if (_teams.Count > 0 && _tiles.Count == availableAdjutantOptions.Count && availableAdjutantOptions.All((BridgeSceneStage.CharacterOptionItem x) => _dutyOptions.Exists((BridgeSceneStage.CharacterOptionItem old) => old.RoleId == x.RoleId && old.ChoiceId == x.ChoiceId)))
		{
			SelectTeam(_teams[0]);
			return;
		}
		foreach (DutyTeam team2 in _teams)
		{
			if ((bool)team2.Tab)
			{
				team2.Tab.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(team2.Tab.gameObject);
			}
		}
		_teams.Clear();
		_dutyOptions.Clear();
		string path = Path.Combine(BridgeOutfits.ArtFolder ?? "", "refit-v3-meta.json");
		DutyMeta dutyMeta = null;
		try
		{
			if (File.Exists(path))
			{
				dutyMeta = JsonConvert.DeserializeObject<DutyMeta>(File.ReadAllText(path));
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Squad data unavailable: " + ex.Message);
		}
		DutyTeam dutyTeam = new DutyTeam
		{
			key = "all",
			name = ExiliumLanguage.Display("全部人形"),
			shortName = ExiliumLanguage.Display("全部人形"),
			logo = "Img_CampLogo_ElmoG"
		};
		_teams.Add(dutyTeam);
		DutyTeam[] array = dutyMeta?.squads ?? Array.Empty<DutyTeam>();
		foreach (DutyTeam dutyTeam2 in array)
		{
			if (dutyTeam2 == null || dutyTeam2.selfOnlySquad || string.IsNullOrEmpty(dutyTeam2.key))
			{
				continue;
			}
			foreach (BridgeSceneStage.CharacterOptionItem item in availableAdjutantOptions)
			{
				if (dutyMeta.characters != null && dutyMeta.characters.TryGetValue(item.RoleId, out var value) && value?.squad == dutyTeam2.key && !_dutyOptions.Contains(item))
				{
					dutyTeam2.Members.Add(item);
				}
			}
			if (dutyTeam2.Members.Count > 0)
			{
				_teams.Add(dutyTeam2);
				_dutyOptions.AddRange(dutyTeam2.Members);
			}
		}
		List<BridgeSceneStage.CharacterOptionItem> list = availableAdjutantOptions.Except(_dutyOptions).ToList();
		if (list.Count > 0)
		{
			DutyTeam dutyTeam3 = new DutyTeam
			{
				key = "other",
				name = ExiliumLanguage.Display("其他人形"),
				shortName = ExiliumLanguage.Display("其他人形"),
				logo = "Img_CampLogo_ElmoG"
			};
			dutyTeam3.Members.AddRange(list);
			_teams.Add(dutyTeam3);
			_dutyOptions.AddRange(list);
		}
		dutyTeam.Members.AddRange(_dutyOptions);
		float num2 = Mathf.Min(40.3f, 725f / (float)_teams.Count);
		for (int num3 = 0; num3 < _teams.Count; num3++)
		{
			DutyTeam team = _teams[num3];
			GameObject gameObject = CreateSpriteImage("Squad_" + team.key, _dutyTeams, Master("team"), sliced: false);
			Image component = gameObject.GetComponent<Image>();
			team.Surface = component;
			Box(component.rectTransform, 0f, (float)num3 * num2, 238f, num2 - 0.7f);
			Button button = (team.Tab = gameObject.AddComponent<Button>());
			button.targetGraphic = component;
			button.navigation = new Navigation
			{
				mode = Navigation.Mode.None
			};
			ColorBlock colors = button.colors;
			colors.highlightedColor = new Color(0.65f, 1f, 1f, 1f);
			colors.pressedColor = AmberInk;
			colors.fadeDuration = 0.065f;
			button.colors = colors;
			button.onClick.AddListener(delegate
			{
				SelectTeam(team);
			});
			DutyArt(gameObject.transform, "Crest", "Theme/" + team.logo, 12f, (num2 - 31f) / 2f, 30f, 30f);
			string text = (string.IsNullOrEmpty(ExiliumLanguage.Display(team.shortName)) ? ExiliumLanguage.Display(team.name) : ExiliumLanguage.Display(team.shortName));
			team.Title = Ink(gameObject.transform, "Unit", text, 51f, 0f, 142f, num2, 16.3f, EtchedInk);
			team.Count = Ink(gameObject.transform, "Size", team.Members.Count.ToString(), 192f, 0f, 25f, num2, 15f, EtchedInk, TextAlignmentOptions.Center);
		}
		foreach (DutyTile tile in _tiles)
		{
			if ((bool)tile.Root)
			{
				tile.Root.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(tile.Root.gameObject);
			}
		}
		_tiles.Clear();
		foreach (BridgeSceneStage.CharacterOptionItem option in _dutyOptions)
		{
			DutyTeam dutyTeam4 = GroupOf(option);
			GameObject gameObject2 = CreateSpriteImage("Adj_" + option.RoleId, _adjutantListContainer, Master("card"), sliced: false);
			DutyTile dutyTile = new DutyTile
			{
				Choice = option,
				Root = (RectTransform)gameObject2.transform,
				Back = gameObject2.GetComponent<Image>()
			};
			dutyTile.Visibility = gameObject2.AddComponent<CanvasGroup>();
			Button button2 = ActionButton(gameObject2, dutyTile.Back, delegate
			{
				PreviewDuty(option.RoleId);
			});
			RectTransform rectTransform = Box(ChartRoot("Portrait", gameObject2.transform), 7f, 7f, 140f, 116f);
			rectTransform.gameObject.AddComponent<RectMask2D>();
			dutyTile.Portrait = DutyArt(rectTransform, "Bust", null, -5f, -1f, 150f, 150f);
			OpticalButton opticalButton = gameObject2.AddComponent<OpticalButton>();
			dutyTile.Rim = Art(gameObject2.transform, "cardface", 0f, 0f, 154f, 166f);
			Image light = Art(gameObject2.transform, "portrait_hot", 0f, 0f, 154f, 166f);
			dutyTile.Text = Ink(gameObject2.transform, "Name", ExiliumLanguage.Display(option.CharacterName), 6f, 123f, 142f, 37f, 16.6f, CloudInk, TextAlignmentOptions.Center, bold: true);
			DutyArt(gameObject2.transform, "Squad", "Theme/" + dutyTeam4.logo, 11f, 12f, 26f, 26f).color = new Color(0.86f, 0.97f, 1f, 0.92f);
			opticalButton.Init(button2, light, null, null);
			_tiles.Add(dutyTile);
		}
		SelectTeam(dutyTeam);
	}

	private DutyTeam GroupOf(BridgeSceneStage.CharacterOptionItem person)
	{
		return _teams.FirstOrDefault((DutyTeam t) => t.key != "all" && t.Members.Contains(person)) ?? _teams[0];
	}

	private void SelectTeam(DutyTeam team)
	{
		foreach (DutyTeam team2 in _teams)
		{
			bool flag = team2 == team;
			team2.Surface.sprite = Master(flag ? "team_sel" : "team");
			team2.Title.color = (flag ? CloudInk : EtchedInk);
			team2.Title.fontStyle = (flag ? FontStyles.Bold : FontStyles.Normal);
		}
		int count = FilterDutyTeam(team);
		int num = ((count <= 2 || count == 4) ? 2 : ((count <= 6) ? 3 : ((count <= 8) ? 4 : 5)));
		float num2 = Mathf.Min(2f, 5f / (float)num);
		_gridRowStep = 169f * num2;
		int num3 = (count + num - 1) / num;
		float num4 = Mathf.Max(0f, (800f - ((float)Math.Min(count, num) * 160.5f - 6.5f) * num2) * 0.5f);
		float num5 = ((num3 == 1) ? 82 : ((num3 == 2 && num > 2) ? 32 : 0));
		_teamSeal.SetActive(count > 0 && count <= 15 && num5 + (float)num3 * _gridRowStep < 652f);
		if (_teamSeal.activeSelf)
		{
			((RectTransform)_teamSeal.transform).anchoredPosition = new Vector2(606f, (num3 == 2 && num == 3) ? (-615) : (-582));
			_scopeInsignia.texture = DutyTexture("Theme/" + team.logo);
			_scopeInsignia.enabled = _scopeInsignia.texture;
			_unitCallsign.text = ExiliumLanguage.Display(team.en);
		}
		_dutyScope.text = ExiliumLanguage.Display(team.name);
		_dutyCount.text = count + ExiliumLanguage.Display(" 名人形");
		int num6 = 0;
		foreach (DutyTile tile in _tiles)
		{
			bool flag2 = MatchesDutyQuery(tile.Choice) && (team == _teams[0] || team.Members.Contains(tile.Choice));
			tile.Root.gameObject.SetActive(flag2);
			if (flag2)
			{
				Box(tile.Root, num4 + (float)(num6 % num) * 160.5f * num2, num5 + (float)(num6 / num) * _gridRowStep, 154f, 166f);
				tile.Root.localScale = Vector3.one * num2;
				tile.Elapsed = (float)(-(num6 % num)) * 0.008f;
				tile.Visibility.alpha = 0f;
				tile.Visibility.blocksRaycasts = false;
				tile.Resolved = tile.Portrait.texture;
				num6++;
			}
		}
		_revealing = true;
		_adjutantListContainer.sizeDelta = new Vector2(800f, Mathf.Max(676f, num5 + (float)num3 * _gridRowStep - 3f));
		_dutyScroll.StopMovement();
		_adjutantListContainer.anchoredPosition = Vector2.zero;
		UpdateDutyScroll();
		PaintDutySelection();
	}

	private void UpdateDutyScroll()
	{
		if ((bool)_dutyThumb && (bool)_adjutantListContainer)
		{
			float height = _adjutantListContainer.rect.height;
			float num = height - 676f;
			float num2 = Mathf.Clamp(456976f / Mathf.Max(height, 676f), 54f, 676f);
			_dutyThumb.gameObject.SetActive(num > 0.1f);
			_dutyThumb.sizeDelta = new Vector2(4f, num2);
			_dutyThumb.anchoredPosition = new Vector2(1099f, -168f - (676f - num2) * Mathf.Clamp01(_adjutantListContainer.anchoredPosition.y / Mathf.Max(1f, num)));
			_preloadCursor = 0;
		}
	}

	private void TickDuty(float dt = 0f)
	{
		if (!DutyOpen)
		{
			return;
		}
		if (EditingDutySearch && !string.IsNullOrEmpty(Input.compositionString))
			_dutyCompositionFrame = Time.frameCount;
		SizeDuty();
		int num = 5;
		float y = _adjutantListContainer.anchoredPosition.y;
		while (_preloadCursor < _tiles.Count)
		{
			DutyTile dutyTile = _tiles[_preloadCursor++];
			if (!dutyTile.Root.gameObject.activeSelf || dutyTile.Resolved)
			{
				continue;
			}
			float num2 = 0f - dutyTile.Root.anchoredPosition.y;
			if (!(num2 > y + 676f + _gridRowStep) && !(num2 + _gridRowStep < y))
			{
				Texture2D texture2D = DutyTexture("Cards/" + dutyTile.Choice.CardId) ?? DutyTexture(dutyTile.Choice.CardId) ?? DutyTexture("Cards/" + dutyTile.Choice.RoleId + ".base");
				dutyTile.Portrait.texture = texture2D;
				dutyTile.Portrait.enabled = texture2D;
				dutyTile.Resolved = true;
				_revealing = true;
				if (--num == 0)
				{
					break;
				}
			}
		}
		if (!_revealing || dt <= 0f)
		{
			return;
		}
		_revealing = false;
		foreach (DutyTile tile in _tiles)
		{
			if (tile.Resolved && tile.Root.gameObject.activeSelf && !(tile.Elapsed >= 0.105f))
			{
				float num3 = Mathf.SmoothStep(0f, 1f, (tile.Elapsed += dt) / 0.105f);
				tile.Visibility.alpha = num3;
				tile.Visibility.blocksRaycasts = num3 > 0.08f;
				if (num3 < 1f)
				{
					_revealing = true;
				}
			}
		}
	}

	private void PaintDutySelection()
	{
		if (_teams.Count == 0)
		{
			return;
		}
		bool sync = _dutyKey == "$follow_pmc";
		BridgeSceneStage.CharacterOptionItem characterOptionItem = _dutyOptions.FirstOrDefault((BridgeSceneStage.CharacterOptionItem o) => o.RoleId == _dutyKey || (sync && o.ChoiceId == _stage.CurrentPortraitId));
		if (sync && characterOptionItem == null)
		{
			characterOptionItem = _dutyOptions.FirstOrDefault((BridgeSceneStage.CharacterOptionItem o) => _stage.CurrentPortraitId?.StartsWith(o.RoleId + ".", StringComparison.Ordinal) ?? false);
		}
		foreach (DutyTile tile in _tiles)
		{
			bool flag = !sync && tile.Choice == characterOptionItem;
			tile.Back.sprite = Master(flag ? "card_sel" : "card");
			tile.Rim.sprite = Master(flag ? "cardface_sel" : "cardface");
			tile.Text.color = (flag ? AmberInk : CloudInk);
		}
		_dutyFollowText.color = (sync ? AmberInk : CloudInk);
		_dutyFollow.color = (sync ? new Color(1f, 0.88f, 0.64f, 1f) : Color.white);
		_dutyName.text = ExiliumLanguage.Display(((characterOptionItem != null) ? ExiliumLanguage.Display(characterOptionItem.CharacterName) : null) ?? ExiliumLanguage.Display("暂无可用人形"));
		_dutyGroup.text = ExiliumLanguage.Display((characterOptionItem == null) ? "" : ExiliumLanguage.Display(GroupOf(characterOptionItem).name));
		_dutyCrest.texture = ((characterOptionItem == null) ? null : DutyTexture("Theme/" + GroupOf(characterOptionItem).logo));
		_dutyCrest.enabled = _dutyCrest.texture;
		_dutyApply.interactable = characterOptionItem != null && (sync || _dutyQuery.Length == 0 ||
			(MatchesDutyQuery(characterOptionItem) && _dutyTeam.Members.Contains(characterOptionItem)));
	}

	private void PreviewDuty(string key)
	{
		if (DutyOpen && !(key == _dutyKey))
		{
			_dutyKey = key;
			_stage.PreviewRole(key);
			PaintDutySelection();
		}
	}

	private void CloseDuty(bool confirm)
	{
		if (DutyOpen)
		{
			if (confirm && _dutyKey != null && _dutyApply.interactable && Plugin.CfgAdjutantChoiceId != null)
			{
				Plugin.CfgAdjutantChoiceId.Value = _dutyKey;
			}
			BlurDutySearch();
			_adjutantModal.SetActive(value: false);
			_dutyScroll.StopMovement();
			ReleaseDutyBusts();
			if ((bool)_stage)
			{
				_stage.PreviewRole(null);
			}
			if (base.isActiveAndEnabled)
			{
				RefreshTelemetryNow();
			}
		}
	}

	private void ToggleAdjutantModal()
	{
		if (DutyOpen)
		{
			CloseDuty(confirm: false);
			return;
		}
		if ((bool)_modDockModal)
		{
			_modDockModal.SetActive(value: false);
		}
		string text = (_dutyKey = Plugin.CfgAdjutantChoiceId?.Value);
		_dutySize = Vector2.zero;
		_adjutantModal.SetActive(value: true);
		_l1Group.alpha = 0f;
		_l1Group.interactable = false;
		_l1Group.blocksRaycasts = false;
		SizeDuty();
		ResetDutySearch();
		BuildDutyRoster();
		if (text != "$follow_pmc")
		{
			BridgeSceneStage.CharacterOptionItem characterOptionItem = _dutyOptions.FirstOrDefault((BridgeSceneStage.CharacterOptionItem o) => _stage.CurrentPortraitId?.StartsWith(o.RoleId + ".", StringComparison.Ordinal) ?? false);
			_dutyKey = characterOptionItem?.RoleId;
			PaintDutySelection();
			if (characterOptionItem != null)
			{
				int num = _dutyOptions.IndexOf(characterOptionItem);
				if (num >= 20)
				{
					float y = Mathf.Clamp((float)(num / 5 - 2) * 169f, 0f, _adjutantListContainer.sizeDelta.y - 676f);
					_adjutantListContainer.anchoredPosition = new Vector2(0f, y);
					UpdateDutyScroll();
				}
			}
		}
		TickDuty();
	}

	private void LayFilm(OpticalButton sensor, Image glass, Image focus, Image icon, Image trim, TextMeshProUGUI label, TextMeshProUGUI secondary = null, TextMeshProUGUI index = null)
	{
		sensor.Film = new BridgeDiffraction(!icon);
		sensor.Sheet = new BridgeSheet();
		glass.raycastPadding = Vector4.one * -180f;
		EmissionPlate emissionPlate = new EmissionPlate
		{
			Sensor = sensor
		};
		emissionPlate.Add(glass, (!icon) ? 5 : 0);
		emissionPlate.Add(focus, 6);
		emissionPlate.Add(icon, 1);
		emissionPlate.Add(trim, 2);
		emissionPlate.Add(label, 3);
		emissionPlate.Add(secondary, 4);
		emissionPlate.Add(index, 4);
		_emission.Add(emissionPlate);
	}

	private static int PumpPlate(EmissionPlate layer, Shader program, Camera camera, float clock, int i, bool stationary)
	{
		OpticalButton sensor = layer.Sensor;
		if (!sensor || !sensor.Rect)
		{
			return 0;
		}
		RectTransform rect = sensor.Rect;
		Rect rect2 = rect.rect;
		Vector2 vector = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(new Vector3(rect2.xMin, rect2.yMax)));
		if (sensor.Film == null)
		{
			return 0;
		}
		Vector2 vector2 = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect2.max)) - vector;
		Vector2 vector3 = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect2.min)) - vector;
		vector2.y = 0f - vector2.y;
		vector3.y = 0f - vector3.y;
		float num = vector2.x * vector3.y - vector2.y * vector3.x;
		if (Mathf.Abs(num) < 1f)
		{
			return 0;
		}
		Vector2 size = sensor.Film.Size;
		Vector4 grid = new Vector4(vector.x, (float)Screen.height - vector.y, size.x / vector2.magnitude, size.y / vector3.magnitude);
		Vector4 basis = new Vector4(vector3.y * size.x, (0f - vector3.x) * size.x, (0f - vector2.y) * size.y, vector2.x * size.y) / num;
		Vector4 clock2 = new Vector4(clock, 0f, i, Mathf.Max(sensor.Force, sensor.Pressed));
		if (stationary)
		{
			float num2 = 2f / (float)Screen.width;
			float num3 = 2f / (float)Screen.height;
			BridgeSheet sheet = sensor.Sheet;
			sheet.ClipX = new Vector3(vector2.x * num2, (0f - vector2.y) * num3, 0f) / size.x;
			sheet.ClipY = new Vector3(vector3.x * num2, (0f - vector3.y) * num3, 0f) / size.y;
			sheet.ClipOrigin = new Vector3(vector.x * num2 - 1f, vector.y * num3 - 1f, 1f) + (sheet.ClipX * size.x + sheet.ClipY * size.y) * 0.5f;
		}
		layer.RefreshAtlases();
		foreach (BridgeInk surface in layer.Surfaces)
		{
			surface.Pump(program, grid, basis, sensor.Film.State, clock2, sensor.Sheet);
		}
		return layer.Surfaces.Count;
	}

	private void EmitGlass(float clock)
	{
		Shader emissionShader = _stage.EmissionShader;
		if (!emissionShader || !emissionShader.isSupported)
		{
			if (!_reportInk)
			{
				Plugin.Log?.LogWarning("[Bridge] No optical surface program. Using standard interface materials.");
				_reportInk = true;
			}
			return;
		}
		Canvas projectionCanvas = _projectionCanvas;
		Camera camera = (((bool)projectionCanvas && projectionCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? projectionCanvas.worldCamera : null);
		int num = 0;
		for (int i = 0; i < _emission.Count; i++)
		{
			num += PumpPlate(_emission[i], emissionShader, camera, clock, i, stationary: false);
		}
		if (!_reportInk && num > 0)
		{
			_reportInk = true;
			Plugin.Log?.LogInfo("[Bridge] Optical surfaces active: " + num + " elements / " + _emission.Count + " receivers.");
		}
	}

	private void FadeFocus(float dt)
	{
		if (_faceLease)
		{
			bool faceBusy = _stage.FaceBusy;
			_focusReveal = Mathf.MoveTowards(_focusReveal, (!faceBusy) ? 1 : 0, dt / (faceBusy ? 0.15f : 0.2f));
			_compat?.SetVersionOpacity(FocusVisibility);
			if (!faceBusy && _focusReveal >= 1f)
			{
				RestoreLease();
			}
		}
	}

	private void ScrollOnPortrait(PointerEventData e)
	{
		if (base.isActiveAndEnabled && (bool)_stage && !_stage.Performing && !_pureViewActive && !PortShown && !DutyOpen && !_stage.IsHoloModeTarget && (!_modDockModal || !_modDockModal.activeSelf))
		{
			RectTransform rectTransform = _stageViewportRawImage.rectTransform;
			if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out var localPoint) && _stage.ZoomFace(Rect.PointToNormalized(rectTransform.rect, localPoint), e.scrollDelta.y))
			{
				e.Use();
				SyncFocusLease();
			}
		}
	}

	private void RestoreLease()
	{
		BridgeFocus.Release(this);
		if (_faceLease)
		{
			_focusReveal = 1f;
			_compat?.SetVersionOpacity(1f);
			_faceLease = false;
			BridgeInput.Release(this);
			if (Plugin.IsBridgeActive && base.isActiveAndEnabled && BridgeNavigation.OwnsMenu(_menuScreen))
			{
				_compat.ApplyBridgeActiveState(_menuScreen, active: true);
			}
		}
	}

	private void SyncFocusLease()
	{
		if (_stage.FaceBusy)
		{
			if (!_faceLease)
			{
				_faceLease = true;
				_l1Group.interactable = false;
				_l1Group.blocksRaycasts = false;
				_holoGroup.interactable = false;
				_holoGroup.blocksRaycasts = false;
				_holoGroup.alpha = 0f;
				ReleaseSelectionIntent();
				BridgeInput.Bind(this);
				_compat.ApplyBridgeActiveState(_menuScreen, active: true);
			}
			BridgeFocus.Hold(this, _menuScreen, _stage.Performing);
		}
	}

	internal void BackFromModal()
	{
		if (PortShown)
		{
			HidePort();
		}
		else if ((bool)_stage && _stage.FaceBusy)
		{
			_stage.RequestFaceExit();
		}
	}

	private void BuildWatch(Transform rail)
	{
		GameObject obj = CreatePanel("Pill_Adjutant", rail, Color.clear);
		Image component = obj.GetComponent<Image>();
		Box(component.rectTransform, 10f, 14f, 286f, 68f);
		Button button = ActionButton(obj, component, ToggleAdjutantModal);
		Image light = Art(component.transform, "watch_focus", 0f, 0f, 286f, 68f);
		BridgeWatchPortrait bridgeWatchPortrait = Box(ChartRoot("OnWatch", component.transform), 0f, 0f, 111f, 68f).gameObject.AddComponent<BridgeWatchPortrait>();
		bridgeWatchPortrait.raycastTarget = false;
		bridgeWatchPortrait.enabled = false;
		_operatorBust = bridgeWatchPortrait;
		_operatorFallback = Art(component.transform, "tool_duty", 33f, 14f, 40f, 40f, LightInk);
		Art(component.transform, "watch_seam", 0f, 0f, 111f, 68f);
		TextMeshProUGUI textMeshProUGUI = Ink(component.transform, "Lbl", ExiliumLanguage.Display("更换看板"), 109f, 10f, 116f, 48f, 25.2f, CloudInk, TextAlignmentOptions.Midline, bold: true);
		textMeshProUGUI.characterSpacing = 2.7f;
		textMeshProUGUI.fontSizeMin = 15.3f;
		_adjutantBtnTmp = textMeshProUGUI;
		BridgeWatchKey bridgeWatchKey = obj.AddComponent<BridgeWatchKey>();
		bridgeWatchKey.Arrow = Art(component.transform, "watch_arrow", 225f, 24f, 22f, 17f);
		bridgeWatchKey.Name = textMeshProUGUI;
		OpticalButton opticalButton = obj.AddComponent<OpticalButton>();
		opticalButton.Watch = bridgeWatchKey;
		opticalButton.Init(button, light, null, null);
	}

	private void BuildReadout(RectTransform parent)
	{
		_envelope = Art(parent, "letter", 22f, 16f, 26f, 25f);
		_readout = Box(ChartRoot("Mail.Readout", parent), 91f, 15f, 43f, 28f);
		Image graphic = Art(_readout, "readout", 0f, 0f, 9f, 28f);
		_mailDigits = Box(ChartRoot("NewMail", _readout), 6f, 0f, 36f, 28f).gameObject.AddComponent<BridgeMailSegments>();
		_mailDigits.raycastTarget = false;
		Sprite sprite = Master("digits");
		_mailDigits.texture = (sprite ? sprite.texture : null);
		EmissionPlate emissionPlate = _emission[_emission.Count - 1];
		emissionPlate.Add(_envelope, 1);
		emissionPlate.Add(graphic, 1);
		emissionPlate.Add(_mailDigits, 7);
		SetMail(_compat?.UnreadMailCount ?? 0);
	}

	private void SetMail(int unread)
	{
		if ((bool)_mailDigits && (bool)_mailText && (bool)_envelope)
		{
			unread = Mathf.Max(0, unread);
			if (unread != _mailShown)
			{
				_mailShown = unread;
				bool flag = unread > 0;
				bool flag2 = unread > 99;
				_readout.gameObject.SetActive(flag);
				_mailDigits.SetCount(unread);
				float num = (flag2 ? 80 : ((unread > 9) ? 87 : 92));
				Box(_readout, num, 15f, 135f - num, 28f);
				Box(_mailDigits.rectTransform, 8.75f, 0f, 124.5f - num, 28f);
				Box(_mailText.rectTransform, (!flag) ? 66 : (flag2 ? 41 : 47), 5f, flag2 ? 37 : 43, 48f);
				Box(_envelope.rectTransform, (!flag) ? 34 : (flag2 ? 18 : 21), 16f, flag2 ? 23 : 26, 25f);
				_envelope.color = (flag ? Color.white : new Color(0.83f, 0.96f, 1f, 0.91f));
			}
		}
	}

	private void BuildMusicKey(RectTransform parent, Button key, TextMeshProUGUI caption)
	{
		_musicPlate = parent;
		_musicKey = key;
		_trackInk = caption;
		_record = Art(parent, "helm_record", 23f, 16f, 26f, 26f);
		_record.preserveAspect = true;
		RectTransform rectTransform = _record.rectTransform;
		rectTransform.pivot = Vector2.one * 0.5f;
		rectTransform.anchoredPosition = new Vector2(36f, -29f);
		Box(_trackInk.rectTransform, 54f, 6f, 76f, 46f);
		_trackInk.fontSizeMin = 10.5f;
		_trackInk.lineSpacing = -6f;
		_emission[_emission.Count - 1].Add(_record, 1);
		_trackInk.richText = false;
		_musicKey.interactable = false;
		SyncTrack();
	}

	private void ReleaseMusic()
	{
		Action musicDetach = _musicDetach;
		_musicDetach = null;
		_musicEntry = null;
		_musicNative = null;
		_nativeRecord = null;
		_trackName = null;
		_sourceTitle = null;
		_lastTrack = null;
		if ((bool)_record)
		{
			_record.sprite = Master("helm_record");
			_record.rectTransform.localRotation = Quaternion.identity;
		}
		try
		{
			musicDetach?.Invoke();
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Music entry detach: " + ex.Message);
		}
		if ((bool)_musicSlot)
		{
			_musicSlot.gameObject.SetActive(value: false);
			UnityEngine.Object.Destroy(_musicSlot.gameObject);
		}
		_musicSlot = null;
	}

	private void RefreshMusic()
	{
		Func<RectTransform, Action> musicEntry = ElmoMainMenuApi.MusicEntry;
		if (!_musicPlate || musicEntry == _musicEntry)
		{
			return;
		}
		ReleaseMusic();
		if (musicEntry != null)
		{
			_musicSlot = Box(ChartRoot("Music.Entry", _musicPlate), 0f, 0f, 175f, 65f);
			CanvasGroup canvasGroup = _musicSlot.gameObject.AddComponent<CanvasGroup>();
			canvasGroup.alpha = 0f;
			canvasGroup.blocksRaycasts = false;
			try
			{
				_musicDetach = musicEntry(_musicSlot);
				_musicNative = _musicSlot.GetComponentInChildren<Button>(includeInactive: true);
				if (!_musicNative)
				{
					ReleaseMusic();
				}
				else
				{
					_musicEntry = musicEntry;
					Transform transform = _musicNative.transform;
					_trackName = transform.Find("Root/GrpMaskText/Text_Name")?.GetComponent<Text>() ?? transform.GetComponentInChildren<Text>(includeInactive: true);
					if (!_trackName)
					{
						_sourceTitle = transform.GetComponentInChildren<TMP_Text>(includeInactive: true);
					}
					_nativeRecord = transform.Find("Root/GrpIcon/ImgIcon1")?.GetComponent<Image>();
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[Bridge] Music entry unavailable: " + ex.Message);
				ReleaseMusic();
			}
		}
		SyncTrack();
	}

	private void SyncTrack()
	{
		if (!_musicKey)
		{
			return;
		}
		bool flag = (bool)_musicNative && _musicNative.isActiveAndEnabled && _musicNative.IsInteractable();
		if (_musicKey.interactable != flag)
		{
			_musicKey.interactable = flag;
		}
		if ((bool)_nativeRecord && (bool)_nativeRecord.sprite)
		{
			if (_record.sprite != _nativeRecord.sprite)
			{
				_record.sprite = _nativeRecord.sprite;
			}
			_record.rectTransform.localRotation = Quaternion.Inverse(_musicSlot.rotation) * _nativeRecord.transform.rotation;
		}
		string text = (_trackName ? _trackName.text : (_sourceTitle ? _sourceTitle.text : null));
		if (string.IsNullOrWhiteSpace(text))
		{
			text = ExiliumLanguage.Display("音乐");
		}
		_trackInk.color = (flag ? CloudInk : EtchedInk);
		Color color = (flag ? LightInk : EtchedInk);
		if (_record.color != color)
		{
			_record.color = color;
		}
		if (!(text == _lastTrack))
		{
			_lastTrack = text;
			_trackInk.enableWordWrapping = false;
			TextMeshProUGUI trackInk = _trackInk;
			float fontSize = (_trackInk.fontSizeMax = 19.5f);
			trackInk.fontSize = fontSize;
			if (_trackInk.GetPreferredValues(text).x > _trackInk.rectTransform.rect.width * 1.6386555f)
			{
				text = BalanceTitle(text);
				_trackInk.fontSizeMax = 15.5f;
			}
			_trackInk.text = ExiliumLanguage.Display(text);
		}
	}

	private string BalanceTitle(string title)
	{
		string result = title;
		float num = float.PositiveInfinity;
		bool flag = title.IndexOf(' ') > 0;
		for (int i = 1; i < title.Length; i++)
		{
			if ((flag && !char.IsWhiteSpace(title[i])) || char.IsLowSurrogate(title[i]) || "（(《「".IndexOf(title[i - 1]) >= 0 || "）)》」。，！？".IndexOf(title[i]) >= 0)
			{
				continue;
			}
			string text = title.Substring(0, i).TrimEnd();
			string text2 = title.Substring(i).TrimStart();
			if (text.Length != 0 && text2.Length != 0)
			{
				float num2 = Mathf.Max(_trackInk.GetPreferredValues(text).x, _trackInk.GetPreferredValues(text2).x);
				if (!(num2 >= num))
				{
					num = num2;
					result = text + "\n" + text2;
				}
			}
		}
		return result;
	}

	private void OpenMusic()
	{
		if (Plugin.IsBridgeActive && !BridgeInput.Held && (bool)_musicNative && _musicNative.isActiveAndEnabled && _musicNative.IsInteractable())
		{
			PortCue("SubChip_Music", back: true);
			_musicNative.onClick.Invoke();
		}
	}

	private void ShowDemoNotice()
	{
		if (!_demoNotice)
		{
			_demoNotice = CreatePanel("DemoNotice", _portMount, new Color(0.025f, 0.063f, 0.087f, 0.92f));
			Box((RectTransform)_demoNotice.transform, 107f, 266f, 270f, 58f);
			_demoNotice.GetComponent<Image>().raycastTarget = false;
			Ink(_demoNotice.transform, "Notice", ExiliumLanguage.Display("暂未实装"), 0f, 0f, 270f, 58f, 26f, Snow, TextAlignmentOptions.Midline, bold: true).raycastTarget = false;
		}
		_demoHide = Time.unscaledTime + 1.9f;
		_demoNotice.SetActive(value: true);
	}

	private void BuildPort(Transform parent)
	{
		_portScreen = CreatePanel("Bridge.BaseDestinations", parent, Color.white);
		Image component = _portScreen.GetComponent<Image>();
		component.sprite = Master("port_case");
		StretchFull(component.rectTransform);
		_portView = _portScreen.AddComponent<CanvasGroup>();
		ActionButton(_portScreen, component, HidePort);
		GameObject back = CreatePanel("Base_Return", _portScreen.transform, Color.clear);
		_portBack = (RectTransform)back.transform;
		Box(_portBack, 0f, 0f, 104f, 80f);
		Button key = ActionButton(back, back.GetComponent<Image>(), delegate
		{
			PortCue(back.name, back: true);
			HidePort();
		});
		Image plate = Art(_portBack, "port_back", 0f, 0f, 104f, 80f);
		Image icon = Art(_portBack, "port_glyph", 0f, 0f, 104f, 80f);
		Image halo = Art(_portBack, "port_back_focus", 0f, 0f, 104f, 80f);
		BindPortPlate(2, key, plate, halo, icon, null);
		_portMount = ChartRoot("BaseSelector", _portScreen.transform);
		RectTransform portMount = _portMount;
		RectTransform portMount2 = _portMount;
		Vector2 vector = (_portMount.pivot = new Vector2(0.5f, 0.5f));
		Vector2 anchorMin = (portMount2.anchorMax = vector);
		portMount.anchorMin = anchorMin;
		_portMount.sizeDelta = new Vector2(484f, 239f);
		BuildDoor(lounge: false, 0f);
		BuildDoor(lounge: true, 131f);
		_portScreen.SetActive(value: false);
	}

	private void BuildDoor(bool lounge, float y)
	{
		string text = (lounge ? "port_lounge" : "port_bunker");
		GameObject gameObject = CreatePanel(lounge ? "Base_Lounge" : "Base_Bunker", _portMount, Color.clear);
		Box((RectTransform)gameObject.transform, 0f, y, 484f, 108f);
		Image plate = Art(gameObject.transform, text, 0f, 0f, 484f, 108f);
		Image halo = Art(gameObject.transform, text + "_focus", 0f, 0f, 484f, 108f);
		Button key = ActionButton(gameObject, gameObject.GetComponent<Image>(), delegate
		{
			ChooseDoor(lounge);
		});
		TextMeshProUGUI textMeshProUGUI = Ink(gameObject.transform, "Destination", lounge ? ExiliumLanguage.Display("活动室") : ExiliumLanguage.Display("藏身处"), 27f, 3f, 430f, 97f, 34f, Snow, TextAlignmentOptions.Midline, bold: true);
		textMeshProUGUI.characterSpacing = 7f;
		BindPortPlate(lounge ? 1 : 0, key, plate, halo, null, textMeshProUGUI);
	}

	private void ShowPort()
	{
		if (!PortShown && !DutyOpen && !_pureViewActive && (bool)_stage && !_stage.IsHoloModeTarget && !_stage.FaceBusy && BridgeNavigation.OwnsMenu(_menuScreen))
		{
			_portScreen.SetActive(value: true);
			_portScreen.transform.SetAsLastSibling();
			CanvasGroup l1Group = _l1Group;
			bool interactable = (_l1Group.blocksRaycasts = false);
			l1Group.interactable = interactable;
			_openSeconds = 0f;
			if ((bool)_demoNotice)
			{
				_demoNotice.SetActive(value: false);
			}
			PlacePort(0.001f);
			BridgeInput.Bind(this);
		}
	}

	private void HidePort()
	{
		if (PortShown)
		{
			_portScreen.SetActive(value: false);
			BridgeInput.Release(this);
		}
	}

	private void ChooseDoor(bool lounge)
	{
		if (!PortShown)
		{
			return;
		}
		if (lounge)
		{
			ShowDemoNotice();
			return;
		}
		PortCue("Base_Bunker", back: false);
		HidePort();
		if (BridgeNavigation.OwnsMenu(_menuScreen) && Plugin.Controls.CanForwardNative(_menuScreen, EMenuType.Hideout))
		{
			BridgeNavigation.Open(_menuScreen, EMenuType.Hideout);
		}
	}

	private void PlacePort(float dt)
	{
		if ((bool)_demoNotice && _demoNotice.activeSelf && Time.unscaledTime >= _demoHide)
		{
			_demoNotice.SetActive(value: false);
		}
		_openSeconds += dt;
		Vector2 size = _hudRoot.rect.size;
		float num = Mathf.Min(size.x / 1450f, size.y / 1030f);
		_portBack.localScale = Vector3.one * num;
		_portBack.anchoredPosition = new Vector2(42f, -35f) * num;
		float num2 = Mathf.SmoothStep(0f, 1f, _openSeconds / 0.17f);
		_portMount.localScale = Vector3.one * num;
		_portMount.anchoredPosition = new Vector2((0f - size.x) * 0.254f - (1f - num2) * 14f * num, 14f * num);
		_portView.alpha = num2;
		UpdatePortFilm(dt);
	}

	private void BindPortPlate(int i, Button key, Image plate, Image halo, Image icon, TextMeshProUGUI text)
	{
		OpticalButton opticalButton = key.gameObject.AddComponent<OpticalButton>();
		opticalButton.Film = new BridgeDiffraction(i == 2, port: true);
		opticalButton.Sheet = new BridgeSheet();
		bool flag = i == 2;
		Image graphic = (Image)(opticalButton.WarmEdge = Art(key.transform, flag ? "port_key_edge" : "port_edge", 0f, 0f, flag ? 104 : 484, flag ? 80 : 108));
		opticalButton.Init(key, halo, null, null);
		EmissionPlate emissionPlate = new EmissionPlate
		{
			Sensor = opticalButton
		};
		emissionPlate.Add(plate, (i == 2) ? 5 : 0);
		emissionPlate.Add(halo, 6);
		emissionPlate.Add(graphic, 2);
		emissionPlate.Add(icon, 1);
		emissionPlate.Add(text, 3);
		_portFilms[i] = emissionPlate;
	}

	private void UpdatePortFilm(float delta)
	{
		if (!_stage)
		{
			return;
		}
		Shader emissionShader = _stage.EmissionShader;
		if (!emissionShader || !emissionShader.isSupported)
		{
			return;
		}
		_portClock = Mathf.Repeat(_portClock + delta, 1232f);
		Canvas projectionCanvas = _projectionCanvas;
		Camera camera = (((bool)projectionCanvas && projectionCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? projectionCanvas.worldCamera : null);
		for (int i = 0; i < _portFilms.Length; i++)
		{
			EmissionPlate emissionPlate = _portFilms[i];
			if (emissionPlate != null)
			{
				PumpPlate(emissionPlate, emissionShader, camera, _portClock, (i == 2) ? 6 : i, stationary: true);
			}
		}
	}

	private static void PortCue(string control, bool back)
	{
		try
		{
			if (Chainloader.PluginInfos.TryGetValue("com.gfl2.elmoaudio", out var value) && (bool)value.Instance)
			{
				object obj = value.Instance.GetType().GetField("Links", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(value.Instance);
				if (obj != null)
				{
					Type type = obj.GetType();
					MethodInfo method = type.GetMethod("ButtonSound", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(string) }, null);
					if (method?.Invoke(null, new object[1] { control }) is int num && num > 0)
					{
						return;
					}
					MethodInfo method2 = type.GetMethod("Sound", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(int) }, null);
					if (method2 != null)
					{
						string text = (back ? "SubChip_Handbook" : "Blade_03_Hideout");
						int num2 = ((method?.Invoke(null, new object[1] { text }) is int num3 && num3 > 0) ? num3 : (back ? 1020103 : 1020282));
						method2.Invoke(obj, new object[1] { num2 });
						return;
					}
				}
			}
			if (Singleton<GUISounds>.Instantiated)
			{
				Singleton<GUISounds>.Instance.PlayUISound(EUISoundType.ButtonClick);
			}
		}
		catch (Exception ex)
		{
			if (!_portFallbackLogged)
			{
				Plugin.Log?.LogWarning("[Port] Interface sound unavailable: " + ex.GetBaseException().Message);
			}
			_portFallbackLogged = true;
		}
	}

	private void BuildProjectionSurface(Transform parent)
	{
		_glass = ChartRoot("Bridge.Registration", parent);
		StretchFull(_glass);
		_projectionCanvas = _glass.GetComponentInParent<Canvas>();
		for (int i = 0; i < _receivers.Length; i++)
		{
			_receivers[i] = new BridgeReceiver();
		}
	}

	private void OnDisable()
	{
		HidePort();
		RestoreLease();
		BridgeInput.Release(this);
		ResetTableChoice();
		HideMenuLight();
		if ((bool)_stage)
		{
			_stage.ResetSelection();
		}
		if ((bool)_holoGroup)
		{
			_holoGroup.alpha = 0f;
			_holoGroup.interactable = false;
			_holoGroup.blocksRaycasts = false;
		}
		if ((bool)_l1Group)
		{
			_l1Group.alpha = 1f;
			_l1Group.interactable = true;
			_l1Group.blocksRaycasts = true;
		}
		if (_modDockModal != null)
		{
			_modDockModal.SetActive(value: false);
		}
		if (DutyOpen)
		{
			CloseDuty(confirm: false);
		}
		if (_pureViewHint != null && _pureViewActive)
		{
			SetPureView(pure: false);
		}
		foreach (HoverSlideState hoverItem in _hoverItems)
		{
			if (hoverItem.Hovered)
			{
				hoverItem.Hovered = false;
				if (hoverItem.Target != null)
				{
					hoverItem.Target.anchoredPosition = hoverItem.BasePos;
				}
				if (hoverItem.BgImage != null && hoverItem.IdleSprite != null)
				{
					hoverItem.BgImage.sprite = hoverItem.IdleSprite;
				}
			}
		}
	}

	private void HideMenuLight()
	{
		if (_stage != null)
		{
			_stage.StopMenuBeam();
		}
		ClearSelection();
		if (!_projecting)
		{
			return;
		}
		foreach (EmissionPlate item in _emission)
		{
			if ((bool)item.Sensor)
			{
				item.Sensor.ClearFilm();
			}
		}
		_steering.Clear();
		_projecting = false;
	}

	private bool FollowEmitter(Rect bounds, float dt)
	{
		Camera stageCamera = _stage.StageCamera;
		if (!stageCamera || _emission.Count != 7)
		{
			return false;
		}
		Shader emissionShader = _stage.EmissionShader;
		bool num = (bool)emissionShader && emissionShader.isSupported;
		float num2 = bounds.width * 9f / (bounds.height * 16f);
		float num3 = Mathf.Clamp(num2, 0.76f, 1f + Mathf.Clamp((num2 - 1f) * 0.16f, 0f, 0.07f));
		float num4 = Plugin.CfgProjectionScale?.Value ?? 1.19f;
		float a = num4 * num3;
		Vector2 receiverScale = _stage.ReceiverScale;
		float num5 = bounds.height / 1080f;
		float num6 = Mathf.Lerp(25f, 38f, Mathf.InverseLerp(0.8f, 1f, num2));
		float num7 = _stage.TableAimX() * bounds.width;
		float num8 = num7 / num5 - num6 - 36f - 28f;
		float num9 = (_projectedPlates[2].Target.anchorMax.x - _receiverFrame.pivot.x) * 1920f * receiverScale.x * 0.93f;
		a = Mathf.Min(a, Mathf.Max(0.5f, num8 / num9));
		float num10 = receiverScale.x * 0.93f * a / Mathf.Max(0.1f, num2);
		float num11 = receiverScale.y * a;
		float num12 = _receiverFrame.pivot.x * bounds.width;
		float num13 = (_projectedPlates[2].Target.anchorMax.x - _receiverFrame.pivot.x) * bounds.width;
		float num14 = num7 - num6 * num5 - num12 - num13 * num10;
		float num15 = 36f * num5 - num12;
		float num16 = Mathf.Clamp(num14 - num15, 0f, num5 * 48f);
		float b = num5 * (111f + (Plugin.CfgProjectionX?.Value ?? (-10f))) + 0.101f * bounds.width * (receiverScale.x * a - num10 / 0.93f);
		b = Mathf.Min(Mathf.Max(num15 + num16, b), num14);
		float y = num5 * ((Plugin.CfgProjectionY?.Value ?? 16f) - 15f - _stage.ReceiverDrop) + bounds.height * 0.178f * (num11 - receiverScale.y * num4);
		_receiverFrame.localScale = new Vector3(num10, num11, 1f);
		_receiverFrame.anchoredPosition = new Vector2(b - num16 * 0.5f, y);
		_receiverFrame.localRotation = Quaternion.identity;
		if (!num)
		{
			for (int i = 0; i < 7; i++)
			{
				_emission[i].Sensor.Sheet.Ready = false;
			}
			return false;
		}
		ReadSelection(dt);
		float selectionPhase = _stage.SelectionPhase;
		if (selectionPhase <= 0f && _selectionStarted)
		{
			_selectionStarted = false;
			foreach (EmissionPlate item in _emission)
			{
				if (item.Sensor.Sheet.Coasting)
				{
					_selectionStarted = true;
					break;
				}
			}
		}
		_steering.Push(_stage.ProjectionDrive, dt);
		float num17 = 1.138f * _stage.ReceiverHeight / 1080f;
		Vector2 texel = new Vector2(num10 * num2, num11) * (0.75f * num17);
		Vector2 vector = Rect.NormalizedToPoint(_receiverFrame.rect, new Vector2(0.14902344f, 0.634375f));
		Vector2 vector2 = Rect.PointToNormalized(bounds, _glass.InverseTransformPoint(_receiverFrame.TransformPoint(vector)));
		Vector3 vector3 = new Vector3((vector2.x - 0.5f) * 1080f * stageCamera.aspect * num17, (vector2.y - 0.5f) * 1080f * num17, 1.138f);
		bool flag = selectionPhase > 0f && !_selectionStarted;
		if (flag)
		{
			_selectionOffset = ((_anchorRow < 0) ? Vector2.zero : CaptureSelection(vector3, Socket(_anchorRow), texel, num17));
			_selectionStarted = true;
		}
		float num18 = 540f * stageCamera.aspect;
		Vector3 vector4 = vector3 + Socket(0);
		Vector3 vector5 = vector3 + Socket(2);
		float num19 = (17f - num18) * (vector4.z + -0.02f) / 1.138f - (vector4.x - 223f * texel.x) / num17;
		float b2 = (num7 / num5 - 22f - num18) * (vector5.z + -0.02f) / 1.138f - (vector5.x + 223f * texel.x) / num17;
		float value = 386f * (vector4.z + -0.02f) / 1.138f - (vector4.y + 45.5f * texel.y) / num17;
		Vector3 vector6 = new Vector3(Mathf.Clamp(_selectionOffset.x, num19, Mathf.Max(num19, b2)) * num17, Mathf.Clamp(_selectionOffset.y, -27f, Mathf.Clamp(value, 0f, 27f)) * num17, -0.02f);
		Vector3 vector7 = vector6;
		Vector3 vector8 = vector3 + Socket(6);
		float b3 = (num18 - 17f) * (vector8.z + -0.02f) / 1.138f - (vector8.x + 68.5f * texel.x) / num17;
		vector7.x = Mathf.Clamp(_selectionOffset.x, num19, Mathf.Max(num19, b3)) * num17;
		for (int j = 0; j < 7; j++)
		{
			OpticalButton sensor = _emission[j].Sensor;
			if (!sensor.Rect || !sensor.Rect.gameObject.activeInHierarchy)
			{
				return false;
			}
			Vector3 slot = Socket(j);
			BridgeSheet sheet = sensor.Sheet;
			sheet.Place(stageCamera, _steering.Read(j), vector3, slot, texel, num16 / num5, num17, _stage.ReceiverTilt, j, sensor.Film.Size, selectionPhase, (j < 4) ? vector6 : vector7, _bearing, flag, dt, _driftRoom);
			BridgeReceiver obj = _receivers[j];
			bool flag2 = j > 3;
			obj.Corners[0] = (flag2 ? sheet.At(6f, 7f) : sheet.At(8f, 8f));
			obj.Corners[1] = (flag2 ? sheet.At(134f, 7f) : sheet.At(433f, 8f));
			obj.Corners[2] = (flag2 ? sheet.At(140f, 51f) : sheet.At(448f, 99f));
			obj.Corners[3] = (flag2 ? sheet.At(15f, 51f) : sheet.At(26f, 99f));
			obj.Spot = sheet.Centre;
			obj.Focus = Mathf.Max(sensor.Force, sensor.Pressed);
			obj.Touch = Mathf.Max(sensor.Pressed, 1f - sensor.Flash);
		}
		return true;
		Vector3 Socket(int row)
		{
			RectTransform rect = _emission[row].Sensor.Rect;
			Vector2 vector9 = (rect.anchorMin + rect.anchorMax) * 0.5f;
			return new Vector3((vector9.x * 2560f - 381.5f) * texel.x, (vector9.y * 1440f - 913.5f) * texel.y, (row < 4) ? ((1.5f - (float)row) * 0.0022f) : (-0.014f));
		}
	}

	private void LateUpdate()
	{
		SyncMenuLight(Mathf.Min(0.075f, Time.unscaledDeltaTime));
	}

	private void SyncMenuLight(float dt)
	{
		if (_stage == null || _glass == null || _l1Group == null)
		{
			return;
		}
		float holoFlightProgress = _stage.HoloFlightProgress;
		bool num = !PortShown && !_pureViewActive && _l1Group.isActiveAndEnabled && base.isActiveAndEnabled && holoFlightProgress < 0.22f && _l1Group.alpha > 0.001f;
		Rect rect = _glass.rect;
		if (!num || rect.width < 1f || rect.height < 1f || !FollowEmitter(rect, dt))
		{
			HideMenuLight();
			return;
		}
		_glassTime = Mathf.Repeat(_glassTime + dt, 1232f);
		EmitGlass(_glassTime);
		_projecting = true;
		if (!_menuProjection)
		{
			_stage.StopMenuBeam();
			return;
		}
		float power = FocusVisibility * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.015f, 0.21f, holoFlightProgress)));
		_stage.DrawMenuBeam(_receivers, power, _glassTime);
	}

	private void ReleaseSelectionIntent()
	{
		_anchorRow = -1;
		_linger = (_dwell = 0f);
		_selectionRequested = false;
		if ((bool)_stage)
		{
			_stage.RequestSelection(wanted: false);
		}
	}

	private void ClearSelection()
	{
		ReleaseSelectionIntent();
		_selectionStarted = false;
		foreach (EmissionPlate item in _emission)
		{
			item.Sensor?.Sheet?.ResetFocus();
		}
		_selectionOffset = Vector2.zero;
		_bearing = Vector3.zero;
		_driftRoom = 1f;
	}

	private bool WithinSelection(Vector2 point)
	{
		for (int i = 0; i < _emission.Count; i++)
		{
			BridgeSheet sheet = _emission[i].Sensor.Sheet;
			if (!sheet.Ready || !sheet.Intersect(point, out var design))
			{
				continue;
			}
			float num = Mathf.Clamp01(design.y / sheet.Design.y);
			if (i < 4)
			{
				if (design.y >= (float)((i == 0) ? 3 : (-20)) && design.y <= 127f && design.x >= 3f + 18f * num && design.x <= 438f + 21f * num)
				{
					return true;
				}
			}
			else if (design.y >= -17f && design.y <= 56f && design.x >= (float)((i == 4) ? 2 : (-5)) + 9f * num && design.x <= (float)((i == 6) ? 139 : 147) + 9f * num)
			{
				return true;
			}
		}
		return false;
	}

	private void ReadSelection(float dt)
	{
		if (!_menuProjection || !_l1Group.interactable || _stage.IsHoloModeTarget || ((bool)_modDockModal && _modDockModal.activeInHierarchy))
		{
			ReleaseSelectionIntent();
			return;
		}
		bool flag = false;
		for (int i = 0; i < _emission.Count; i++)
		{
			OpticalButton sensor = _emission[i].Sensor;
			if ((bool)sensor && sensor.OverGlass && sensor.isActiveAndEnabled)
			{
				_anchorRow = i;
				_anchorPointer = sensor.GlassPoint;
				flag = true;
				break;
			}
		}
		if (flag)
		{
			_linger = 0.215f;
			_dwell = Mathf.Min(1f, _dwell + dt);
			if (_dwell >= 0.083f)
			{
				_selectionRequested = true;
			}
		}
		else
		{
			_dwell = 0f;
			if (_selectionRequested && Input.mousePresent && WithinSelection(Input.mousePosition))
			{
				_linger = 0.215f;
			}
			else if (_stage.SelectionPhase <= 0f)
			{
				_linger = 0f;
			}
			else
			{
				_linger = Mathf.Max(0f, _linger - dt);
			}
			if (_linger <= 0f)
			{
				_selectionRequested = false;
			}
		}
		_stage.RequestSelection(_selectionRequested);
	}

	private Vector2 CaptureSelection(Vector3 pivot, Vector3 slot, Vector2 texel, float metres)
	{
		_bearing = Vector3.zero;
		if (_anchorRow < 0 || _anchorRow >= _emission.Count)
		{
			return Vector2.zero;
		}
		BridgeSheet sheet = _emission[_anchorRow].Sensor.Sheet;
		if (sheet == null || !sheet.Ready || !sheet.Intersect(_anchorPointer, out var design))
		{
			return Vector2.zero;
		}
		design.x = Mathf.Clamp(design.x, 0f, sheet.Design.x);
		design.y = Mathf.Clamp(design.y, 0f, sheet.Design.y);
		float num = ((_anchorRow < 4) ? 8 : 7);
		float a = Mathf.Min(design.y - num, sheet.Design.y - num - design.y);
		a = Mathf.Min(a, Mathf.Min(design.x - num, sheet.Design.x - num - design.x));
		_driftRoom = Mathf.Lerp(0.12f, 1f, BridgeSceneStage.EaseSelection((a - 2f) / 8f));
		Vector3 vector = sheet.At(design.x, design.y);
		Vector2 vector2 = Vector2.Scale(design - sheet.Design * 0.5f, texel);
		_bearing = slot + new Vector3(vector2.x, 0f - vector2.y, 0f);
		Vector3 vector3 = pivot + _bearing + new Vector3(0f, 0f, -0.02f);
		return (vector * (vector3.z / vector.z) - vector3) / metres;
	}

	private void OnApplicationFocus(bool focused)
	{
		if (focused)
		{
			return;
		}
		ReleaseSelectionIntent();
		foreach (EmissionPlate item in _emission)
		{
			if ((bool)item.Sensor)
			{
				item.Sensor.ClearFilm();
			}
		}
	}

	public void Setup(MenuScreen menuScreen, BridgeSceneStage stage, CommunityModCompatManager compat, TMP_FontAsset font)
	{
		_menuScreen = menuScreen;
		_stage = stage;
		_compat = compat;
		_eftFont = font;
		V4SpriteBank.EnsureInitialized(Plugin.PluginDir);
		_modernFont = V4SpriteBank.GetModernBoldFont(font);
		_hudRoot = GetComponent<RectTransform>() ?? base.gameObject.AddComponent<RectTransform>();
		StretchFull(_hudRoot);
		BuildUiHierarchy();
		BindHostButtons();
		_stage?.TryBuildRegion();
		RefreshLocationsFromBackend();
		if (_stage != null)
		{
			_stage.OnDisplayTextureChanged += HandleStageDisplayTextureChanged;
		}
		ElmoMainMenuApi.OnRegistryChanged += MarkRegistryDirty;
		RefreshTelemetryNow();
	}

	private void HandleStageDisplayTextureChanged(RenderTexture newRt)
	{
		if (_stageViewportRawImage != null && newRt != null)
		{
			_stageViewportRawImage.texture = newRt;
		}
		SyncFrostedBlurTextures();
	}

	private void BindHostButtons()
	{
		Button[] componentsInChildren = _hudRoot.GetComponentsInChildren<Button>(includeInactive: true);
		foreach (Button button in componentsInChildren)
		{
			switch (button.name)
			{
			case "Blade_01_Stash":
			case "Stash_Gear":
			case "Stash_Tasks":
			case "Stash_Skills":
			case "Blade_02_Wardrobe":
				_hostButtons[button] = EMenuType.Player;
				break;
			case "Blade_03_Hideout":
				_hostButtons[button] = EMenuType.Hideout;
				break;
			case "Blade_04_Traders":
				_hostButtons[button] = EMenuType.Trade;
				break;
			case "Merchant_Flea":
				_hostButtons[button] = EMenuType.RagFair;
				break;
			case "SubChip_Tasks":
				_hostButtons[button] = EMenuType.Player;
				break;
			case "SubChip_Mail":
				_hostButtons[button] = EMenuType.Chat;
				break;
			case "Pill_Settings":
				_hostButtons[button] = EMenuType.Settings;
				break;
			case "Pill_Exit":
				_hostButtons[button] = EMenuType.Exit;
				break;
			}
		}
	}

	private void SyncHostButtons()
	{
		if (_compat == null || !Plugin.IsBridgeActive)
		{
			return;
		}
		foreach (KeyValuePair<Button, EMenuType> hostButton in _hostButtons)
		{
			Button key = hostButton.Key;
			if (!key)
			{
				continue;
			}
			bool flag = _compat.CanForwardNative(_menuScreen, hostButton.Value);
			if (key.interactable != flag)
			{
				key.interactable = flag;
				CanvasGroup obj = key.GetComponent<CanvasGroup>() ?? key.gameObject.AddComponent<CanvasGroup>();
				bool flag2 = key.name.StartsWith("SubChip_", StringComparison.Ordinal);
				obj.alpha = (flag ? 1f : (flag2 ? 0.92f : 0.42f));
				if (flag2 && (bool)key.targetGraphic)
				{
					key.targetGraphic.color = (flag ? Color.white : new Color(0.58f, 0.65f, 0.69f, 1f));
				}
			}
		}
	}

	private void SyncFrostedBlurTextures()
	{
		if (_stage == null)
		{
			return;
		}
		RenderTexture stageFrostedBlurTexture = _stage.StageFrostedBlurTexture;
		if (stageFrostedBlurTexture == null)
		{
			return;
		}
		for (int i = 0; i < _frostedBlurViews.Count; i++)
		{
			RawImage rawImage = _frostedBlurViews[i];
			if (rawImage != null && rawImage.texture != stageFrostedBlurTexture)
			{
				rawImage.texture = stageFrostedBlurTexture;
			}
		}
	}

	private void OnDestroy()
	{
		if (_stage != null)
		{
			_stage.OnDisplayTextureChanged -= HandleStageDisplayTextureChanged;
		}
		ElmoMainMenuApi.OnRegistryChanged -= MarkRegistryDirty;
		if ((bool)_stage)
		{
			_stage.ResetSelection();
		}
		ReleaseMusic();
		ReleaseDutyTextures();
	}

	private void BuildUiHierarchy()
	{
		_hoverItems.Clear();
		_frostedBlurViews.Clear();
		GameObject obj = CreatePanel("StageOpaqueBlackShield", _hudRoot, Color.black);
		obj.GetComponent<Image>().raycastTarget = false;
		StretchFull(obj.GetComponent<RectTransform>());
		GameObject gameObject = new GameObject("StageViewportBackdrop", typeof(RectTransform), typeof(RawImage));
		gameObject.transform.SetParent(_hudRoot, worldPositionStays: false);
		StretchFull(gameObject.GetComponent<RectTransform>());
		_stageViewportRawImage = gameObject.GetComponent<RawImage>();
		_stage.EnsureStageRenderTexture();
		_stageViewportRawImage.texture = _stage.StageDisplayTexture;
		_stageViewportRawImage.color = Color.white;
		_stageViewportRawImage.raycastTarget = true;
		EventTrigger eventTrigger = gameObject.AddComponent<EventTrigger>();
		EventTrigger.Entry entry = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerClick
		};
		entry.callback.AddListener(delegate(BaseEventData data)
		{
			HandleSceneClick((PointerEventData)data);
		});
		eventTrigger.triggers.Add(entry);
		EventTrigger.Entry entry2 = new EventTrigger.Entry
		{
			eventID = EventTriggerType.Scroll
		};
		entry2.callback.AddListener(delegate(BaseEventData data)
		{
			ScrollOnPortrait((PointerEventData)data);
		});
		eventTrigger.triggers.Add(entry2);
		GameObject gameObject2 = CreatePanel("L1ConceptV4Group", _hudRoot, Color.clear);
		gameObject2.GetComponent<Image>().raycastTarget = false;
		StretchFull(gameObject2.GetComponent<RectTransform>());
		_l1Group = gameObject2.AddComponent<CanvasGroup>();
		BuildIdentity(gameObject2.transform);
		BuildBridgeTools(gameObject2.transform);
		_receiverFrame = new GameObject("Bridge.MovingMenu", typeof(RectTransform)).GetComponent<RectTransform>();
		_receiverFrame.SetParent(gameObject2.transform, worldPositionStays: false);
		StretchFull(_receiverFrame);
		_receiverFrame.pivot = new Vector2(7f / 192f, 0.81203705f);
		BuildProjectionControls(_receiverFrame);
		BuildBottomRightDeployTerminal1To1(gameObject2.transform);
		FitInstruments();
		GameObject gameObject3 = CreatePanel("HoloSandtableGroup", _hudRoot, Color.clear);
		gameObject3.GetComponent<Image>().raycastTarget = false;
		StretchFull(gameObject3.GetComponent<RectTransform>());
		_holoGroup = gameObject3.AddComponent<CanvasGroup>();
		_holoGroup.alpha = 0f;
		_holoGroup.interactable = false;
		_holoGroup.blocksRaycasts = false;
		BuildHoloSandtableOverlay(gameObject3.transform);
		BuildModDockModal(_hudRoot);
		BuildAdjutantModal(_hudRoot);
		BuildPureViewRestoreOverlay(_hudRoot);
		BuildPort(_hudRoot);
	}

	private static void SetPxBox2560(RectTransform rt, float x, float yTop, float w, float h)
	{
		rt.anchorMin = new Vector2(x / 2560f, 1f - (yTop + h) / 1440f);
		rt.anchorMax = new Vector2((x + w) / 2560f, 1f - yTop / 1440f);
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}

	private static void SetPxBoxLocal(RectTransform rt, float x, float yTop, float w, float h, float parentW, float parentH)
	{
		rt.anchorMin = new Vector2(x / parentW, 1f - (yTop + h) / parentH);
		rt.anchorMax = new Vector2((x + w) / parentW, 1f - yTop / parentH);
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}

	private GameObject CreateFrostedPlate2560(string name, Transform parent, float x, float yTop, float w, float h, string plateSpriteName, string maskSpriteName, bool raycastTarget, out Image plateImgOut, out RawImage blurRawOut, out Rect baseUvOut)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		gameObject.transform.SetParent(parent, worldPositionStays: false);
		SetPxBox2560(gameObject.GetComponent<RectTransform>(), x, yTop, w, h);
		baseUvOut = new Rect(x / 2560f, 1f - (yTop + h) / 1440f, w / 2560f, h / 1440f);
		blurRawOut = null;
		Sprite sprite = ((!string.IsNullOrEmpty(maskSpriteName)) ? V4SpriteBank.Get(maskSpriteName) : null);
		if (sprite != null)
		{
			GameObject gameObject2 = new GameObject("FrostedStencilMask", typeof(RectTransform), typeof(Image), typeof(Mask));
			gameObject2.transform.SetParent(gameObject.transform, worldPositionStays: false);
			StretchFull(gameObject2.GetComponent<RectTransform>());
			Image component = gameObject2.GetComponent<Image>();
			component.sprite = sprite;
			component.raycastTarget = false;
			gameObject2.GetComponent<Mask>().showMaskGraphic = false;
			GameObject gameObject3 = new GameObject("LiveFrostedBlurBackdrop", typeof(RectTransform), typeof(RawImage));
			gameObject3.transform.SetParent(gameObject2.transform, worldPositionStays: false);
			StretchFull(gameObject3.GetComponent<RectTransform>());
			blurRawOut = gameObject3.GetComponent<RawImage>();
			blurRawOut.texture = ((_stage != null) ? _stage.StageFrostedBlurTexture : null);
			blurRawOut.uvRect = baseUvOut;
			blurRawOut.color = Color.white;
			blurRawOut.raycastTarget = false;
			_frostedBlurViews.Add(blurRawOut);
		}
		Sprite sprite2 = V4SpriteBank.Get(plateSpriteName);
		GameObject gameObject4 = new GameObject("PlateArt", typeof(RectTransform), typeof(Image));
		gameObject4.transform.SetParent(gameObject.transform, worldPositionStays: false);
		StretchFull(gameObject4.GetComponent<RectTransform>());
		plateImgOut = gameObject4.GetComponent<Image>();
		plateImgOut.sprite = sprite2;
		plateImgOut.color = ((sprite2 != null) ? Color.white : ColPanelDark);
		plateImgOut.raycastTarget = raycastTarget;
		return gameObject;
	}

	private void BuildBottomRightDeployTerminal1To1(Transform parent)
	{
		Image plateImgOut;
		RawImage blurRawOut;
		Rect baseUvOut;
		GameObject gameObject = CreateFrostedPlate2560("V4_BottomRightDeployTerminal", parent, 1830f, 1154f, 684f, 224f, "v4_1to1_deploy_idle.png", "v4_1to1_deploy_mask.png", raycastTarget: true, out plateImgOut, out blurRawOut, out baseUvOut);
		Sprite sprite = V4SpriteBank.Get("v4_1to1_deploy_blank.png");
		if ((bool)sprite && (bool)plateImgOut.sprite)
		{
			plateImgOut.type = Image.Type.Filled;
			plateImgOut.fillMethod = Image.FillMethod.Vertical;
			plateImgOut.fillOrigin = 1;
			plateImgOut.fillAmount = ExiliumLanguage.DeployPlateFill(33f / 56f, top: true);
			Image component = CreateSpriteImage("ActionPlate", gameObject.transform, sprite, sliced: false).GetComponent<Image>();
			StretchFull(component.rectTransform);
			component.raycastTarget = false;
			component.type = Image.Type.Filled;
			component.fillMethod = Image.FillMethod.Vertical;
			component.fillOrigin = 0;
			component.fillAmount = ExiliumLanguage.DeployPlateFill(0.41071427f, top: false);
			_directHint = CreateModernTmp("DirectHint", gameObject.transform, ExiliumLanguage.Display("选择身份\u3000选择地点"), 18f, TextAlignmentOptions.MidlineLeft);
			_directHint.color = new Color(0.684f, 0.77f, 0.824f);
			SetPxBoxLocal(_directHint.rectTransform, 66f, 132f, 288f, 34f, 684f, 224f);
			ExiliumLanguage.DecorateDeploy(_directHint);
		}
		RectTransform rectTransform = ChartRoot("MapSweep", gameObject.transform);
		SetPxBoxLocal(rectTransform, 385f, 48f, 136f, 136f, 684f, 224f);
		BridgeSweep bridgeSweep = Plate("Scope", rectTransform, 136f, 136f).gameObject.AddComponent<BridgeSweep>();
		bridgeSweep.raycastTarget = false;
		bridgeSweep.Sites = _sectorNodes;
		_deployReconnectOverlay = new GameObject("ReconnectTextOverlay", typeof(RectTransform));
		_deployReconnectOverlay.transform.SetParent(gameObject.transform, worldPositionStays: false);
		StretchFull(_deployReconnectOverlay.GetComponent<RectTransform>());
		SetPxBoxLocal(CreateModernTmp("RTag", _deployReconnectOverlay.transform, "<color=#DC8842><b>◆ RAID IN PROGRESS</b></color>", 13f, TextAlignmentOptions.MidlineLeft).rectTransform, 72f, 14f, 210f, 24f, 684f, 224f);
		SetPxBoxLocal(CreateModernTmp("RTit", _deployReconnectOverlay.transform, ExiliumLanguage.Display("<b>重连战局</b>"), 42f, TextAlignmentOptions.MidlineLeft).rectTransform, 64f, 60f, 270f, 72f, 684f, 224f);
		TextMeshProUGUI textMeshProUGUI = CreateModernTmp("RSub", _deployReconnectOverlay.transform, ExiliumLanguage.Display("检测到进行中行动 · 立即切回"), 15.5f, TextAlignmentOptions.MidlineLeft);
		textMeshProUGUI.color = new Color(0.68f, 0.74f, 0.79f, 1f);
		SetPxBoxLocal(textMeshProUGUI.rectTransform, 66f, 134f, 290f, 30f, 684f, 224f);
		_deployReconnectOverlay.SetActive(value: false);
		Button button = gameObject.AddComponent<Button>();
		button.targetGraphic = plateImgOut;
		button.transition = Selectable.Transition.None;
		button.onClick.AddListener(OnDirectDeploy);
		_deployHoverState = RegisterHoverSlide(gameObject.GetComponent<RectTransform>(), new Vector2(0f, 3f), plateImgOut, V4SpriteBank.Get("v4_1to1_deploy_idle.png"), V4SpriteBank.Get("v4_1to1_deploy_hover.png"), null, blurRawOut, baseUvOut);
	}

	private static string LocalizeLocationTitle(string mongoId, string codeId)
	{
		if (!string.IsNullOrEmpty(mongoId))
		{
			string text = mongoId + " Name";
			string text2 = text.Localized();
			if (!string.IsNullOrWhiteSpace(text2) && !string.Equals(text2, text, StringComparison.OrdinalIgnoreCase))
			{
				return text2.Trim();
			}
		}
		if (!string.IsNullOrEmpty(codeId))
		{
			string text3 = codeId + " Name";
			string text4 = text3.Localized();
			if (!string.IsNullOrWhiteSpace(text4) && !string.Equals(text4, text3, StringComparison.OrdinalIgnoreCase))
			{
				return text4.Trim();
			}
		}
		return codeId;
	}

	private static string LocalizeLocationDescription(string mongoId, string codeId)
	{
		if (!string.IsNullOrEmpty(mongoId))
		{
			string text = mongoId + " Description";
			string text2 = text.Localized();
			if (!string.IsNullOrWhiteSpace(text2) && !string.Equals(text2, text, StringComparison.OrdinalIgnoreCase))
			{
				return text2.Trim();
			}
		}
		if (!string.IsNullOrEmpty(codeId))
		{
			string text3 = codeId + " Description";
			string text4 = text3.Localized();
			if (!string.IsNullOrWhiteSpace(text4) && !string.Equals(text4, text3, StringComparison.OrdinalIgnoreCase))
			{
				return text4.Trim();
			}
		}
		return "";
	}

	private static bool CanVisitIcebreaker(Profile profile, LocationSettings.Location location)
	{
		if (!_iceChecked)
		{
			_iceChecked = true;
			_iceUnlock = (from a in AppDomain.CurrentDomain.GetAssemblies()
				select a.GetType("Manimal.Icebreaker.IcebreakerMapUnlock", throwOnError: false)).FirstOrDefault((Type t) => t != null)?.GetMethod("IsUnlocked", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(Profile) }, null);
		}
		if (_iceUnlock == null)
		{
			if (location.Enabled)
			{
				return !location.Locked;
			}
			return false;
		}
		try
		{
			bool flag = default(bool);
			int num;
			if (profile != null)
			{
				object obj = _iceUnlock.Invoke(null, new object[1] { profile });
				if (obj is bool)
				{
					flag = (bool)obj;
					num = 1;
				}
				else
				{
					num = 0;
				}
			}
			else
			{
				num = 0;
			}
			return (byte)((uint)num & (flag ? 1u : 0u)) != 0;
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Icebreaker status: " + ex.Message);
			return false;
		}
	}

	private TarkovApplication CurrentApplication()
	{
		if (!_telemetryApp || !_telemetryApp.gameObject.activeInHierarchy)
		{
			_telemetryApp = UnityEngine.Object.FindObjectOfType<TarkovApplication>();
		}
		return _telemetryApp;
	}

	private IEnumerable<HoloSectorNode> Locations()
	{
		IEftSession session = CurrentApplication()?.GetClientBackEndSession();
		Dictionary<string, LocationSettings.Location> dictionary = session?.LocationSettings?.locations;
		if (dictionary == null || session.Profile == null)
		{
			yield break;
		}
		_getTime = () => session.GetCurrentLocationTime;
		_nightFactory = dictionary.Values.FirstOrDefault((LocationSettings.Location x) => x?.Id == "factory4_night");
		HashSet<string> night = new HashSet<string>(LocationSettings.Location.NightTimeAllowedLocations, StringComparer.OrdinalIgnoreCase);
		int level = session.Profile.Info.Level;
		HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (LocationSettings.Location value in dictionary.Values)
		{
			string text = value?.Id;
			if (string.IsNullOrEmpty(text) || text == "factory4_night" || text == "Sandbox_high")
			{
				continue;
			}
			bool flag = text.Equals("icebreaker", StringComparison.OrdinalIgnoreCase);
			if ((value.Enabled || flag) && seen.Add(text))
			{
				bool flag2 = text == "Sandbox" || (level >= value.RequiredPlayerLevelMin && level <= value.RequiredPlayerLevelMax);
				string text2 = LocalizeLocationTitle(value._Id, text);
				if (flag && (text2 == text || text2.Equals("Icebreaker", StringComparison.OrdinalIgnoreCase)))
				{
					text2 = "破冰船";
				}
				HoloSectorNode obj = new HoloSectorNode
				{
					Id = text,
					MongoId = value._Id,
					LocalizedName = text2,
					Description = LocalizeLocationDescription(value._Id, text),
					NormX = value.RelativeMapPos.x,
					NormY = value.RelativeMapPos.y,
					EscapeTimeLimit = value.EscapeTimeLimit,
					MinPlayers = value.MinPlayers,
					MaxPlayers = value.MaxPlayers,
					Locked = ((flag ? (!CanVisitIcebreaker(session.Profile, value)) : value.Locked) || (!flag2 && value.DisabledForScav)),
					DisabledForScav = value.DisabledForScav
				};
				string[] accessKeys = value.AccessKeys;
				obj.HasAccessKeyRequirement = accessKeys != null && accessKeys.Length != 0;
				BossLocationSpawn[] bossLocationSpawn = value.BossLocationSpawn;
				obj.HasBosses = bossLocationSpawn != null && bossLocationSpawn.Length != 0;
				obj.IsModMap = !VanillaLocationIds.Contains(text);
				obj.TimeChoice = night.Contains(text);
				obj.PmcAllowed = flag2;
				obj.MinLevel = value.RequiredPlayerLevelMin;
				obj.MaxLevel = value.RequiredPlayerLevelMax;
				obj.IsIcebreaker = flag;
				yield return obj;
			}
		}
	}

	public void RefreshLocationsFromBackend()
	{
		_sectorNodes.Clear();
		try
		{
			_sectorNodes.AddRange(Locations());
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Location registry: " + ex);
		}
		ResetTableChoice();
		RebuildHoloPinButtons();
		SelectHoloLocation(null);
	}

	private void ResetTableChoice()
	{
		_selectedLocationId = null;
		_activePin = null;
		_selectedDateTime = EDateTime.CURR;
		if ((bool)_confirmHolo)
		{
			_confirmHolo.interactable = false;
		}
		_stage?.SyncHoloBeacons(_sectorNodes, null);
	}

	private void BackFromTable()
	{
		ResetTableChoice();
		_stage?.FlyBackToBridge();
	}

	private void ConfirmHoloSectorAndEnterNativeSideSelection()
	{
		if (!_stage || !_stage.IsHoloModeTarget || !Plugin.IsBridgeActive || string.IsNullOrEmpty(_selectedLocationId))
		{
			return;
		}
		HoloSectorNode holoSectorNode;
		try
		{
			holoSectorNode = Locations().FirstOrDefault((HoloSectorNode n) => n.Id == _selectedLocationId);
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Cannot confirm destination: " + ex.Message);
			RefreshLocationsFromBackend();
			return;
		}
		if (holoSectorNode == null || holoSectorNode.Locked)
		{
			RefreshLocationsFromBackend();
		}
		else if (!Reconnect() && MatchmakerFlowBridge.Open(_menuScreen, holoSectorNode, holoSectorNode.TimeChoice ? _selectedDateTime : EDateTime.CURR))
		{
			BackFromTable();
		}
	}

	private void FitServices()
	{
		int num = 0;
		foreach (Transform item in _modDockListContainer)
		{
			if (item.gameObject.activeSelf)
			{
				num++;
			}
		}
		int num2 = Mathf.Clamp((num + 1) / 2, 1, 4);
		float num3 = (4 - num2) * 74;
		_services.sizeDelta = new Vector2(724f, 436f - num3);
		_serviceTop.fillAmount = (404f - num3) / 436f;
		_serviceUnder.rectTransform.anchoredPosition = new Vector2(0f, num3);
		_serviceViewport.sizeDelta = new Vector2(666f, 301f - num3);
		_serviceLayout.constraintCount = ((num == 1) ? 1 : 2);
		_serviceLayout.cellSize = new Vector2((num == 1) ? 657 : 324, 68f);
		_noServices.gameObject.SetActive(num == 0);
	}

	private static void ServiceChevron(Transform parent)
	{
		RectTransform rectTransform = Surface("Open", parent, BridgeChartGraphic.Form.Arrow, 0f, 0f, 22f, 24f, LightInk).rectTransform;
		Vector2 anchorMin = (rectTransform.anchorMax = new Vector2(1f, 0.5f));
		rectTransform.anchorMin = anchorMin;
		rectTransform.pivot = new Vector2(0.5f, 0.5f);
		rectTransform.anchoredPosition = new Vector2(-23f, 0f);
	}

	private void BuildModDockModal(Transform parent)
	{
		_modDockModal = CreatePanel("CommunityModDockModal", parent, new Color(0.018f, 0.045f, 0.06f, 0.3f));
		RectTransform rectTransform = (RectTransform)_modDockModal.transform;
		StretchFull(rectTransform);
		RectTransform rectTransform2 = (_services = ChartRoot("Services", rectTransform));
		Vector2 vector = (rectTransform2.pivot = Vector2.one * 0.5f);
		Vector2 anchorMin = (rectTransform2.anchorMax = vector);
		rectTransform2.anchorMin = anchorMin;
		rectTransform2.sizeDelta = new Vector2(724f, 436f);
		_serviceTop = Art(rectTransform2, "helm_dock", 0f, 0f, 724f, 436f);
		_serviceUnder = Art(rectTransform2, "helm_dock", 0f, 0f, 724f, 436f);
		Image serviceTop = _serviceTop;
		Image.Type type = (_serviceUnder.type = Image.Type.Filled);
		serviceTop.type = type;
		Image serviceTop2 = _serviceTop;
		Image.FillMethod fillMethod = (_serviceUnder.fillMethod = Image.FillMethod.Vertical);
		serviceTop2.fillMethod = fillMethod;
		_serviceTop.fillOrigin = 1;
		_serviceUnder.fillOrigin = 0;
		_serviceUnder.fillAmount = 0.07339449f;
		_noServices = Ink(rectTransform2, "Empty", ExiliumLanguage.Display("暂无可用的模组入口"), 32f, 114f, 660f, 68f, 19f, EtchedInk, TextAlignmentOptions.Center);
		Ink(rectTransform2, "Title", ExiliumLanguage.Display("模组与联机"), 32f, 32f, 334f, 56f, 29f, CloudInk, TextAlignmentOptions.MidlineLeft, bold: true);
		PlateButton(rectTransform2, "Pill_CloseModModal", "exit", "", 633f, 32f, 58f, 55f, delegate
		{
			_modDockModal.SetActive(value: false);
		});
		GameObject gameObject = CreatePanel("ModButtonsList", rectTransform2, Color.clear);
		RectTransform rectTransform3 = (_serviceViewport = Box((RectTransform)gameObject.transform, 29f, 110f, 666f, 301f));
		gameObject.AddComponent<RectMask2D>();
		ScrollRect scrollRect = gameObject.AddComponent<ScrollRect>();
		scrollRect.horizontal = false;
		scrollRect.movementType = ScrollRect.MovementType.Clamped;
		scrollRect.scrollSensitivity = 66f;
		scrollRect.viewport = rectTransform3;
		_modDockListContainer = ChartRoot("Entries", rectTransform3);
		_modDockListContainer.anchorMin = new Vector2(0f, 1f);
		_modDockListContainer.anchorMax = Vector2.one;
		_modDockListContainer.pivot = new Vector2(0.5f, 1f);
		_modDockListContainer.sizeDelta = Vector2.zero;
		scrollRect.content = _modDockListContainer;
		GridLayoutGroup gridLayoutGroup = (_serviceLayout = _modDockListContainer.gameObject.AddComponent<GridLayoutGroup>());
		gridLayoutGroup.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
		gridLayoutGroup.constraintCount = 2;
		_modDockListContainer.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		gridLayoutGroup.padding = new RectOffset(4, 4, 5, 5);
		gridLayoutGroup.cellSize = new Vector2(324f, 68f);
		gridLayoutGroup.spacing = new Vector2(9f, 6f);
		_modDockModal.SetActive(value: false);
	}

	private void ToggleModDockModal()
	{
		if (DutyOpen)
		{
			CloseDuty(confirm: false);
		}
		bool flag = !_modDockModal.activeSelf;
		_modDockModal.SetActive(flag);
		if (flag)
		{
			_compat.RefreshNow(_menuScreen);
			RefreshModDockList();
			_modDockListContainer.anchoredPosition = Vector2.zero;
		}
	}

	private void AddModAction(string id, string title, Func<string> badge, string fallback, Action action, Sprite pill)
	{
		GameObject gameObject = ((pill != null) ? CreateSpriteImage(id, _modDockListContainer, pill, sliced: false) : CreatePanel(id, _modDockListContainer, ColCardIdle));
		if (pill == null)
		{
			AddOutline(gameObject, ColCyan);
		}
		ServiceChevron(gameObject.transform);
		AddScaleAndColorHover(gameObject, gameObject.GetComponent<Image>(), new Color(0.93f, 0.96f, 1f, 0.97f), Color.white, 1.02f);
		gameObject.AddComponent<Button>().onClick.AddListener(delegate
		{
			if (!base.isActiveAndEnabled || !Plugin.IsBridgeActive)
			{
				return;
			}
			_modDockModal.SetActive(value: false);
			try
			{
				action?.Invoke();
			}
			catch (Exception ex2)
			{
				Plugin.Log?.LogWarning("[Bridge] Extension " + id + " failed: " + ex2.Message);
			}
		});
		string text = fallback;
		try
		{
			text = badge?.Invoke() ?? fallback;
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Bridge] Badge " + id + " failed: " + ex.Message);
		}
		TextMeshProUGUI textMeshProUGUI = CreateModernTmp("Lbl", gameObject.transform, "<b>" + title + "</b>\n<size=78%><color=#92DBEB>" + text + "</color></size>", 16.2f, TextAlignmentOptions.MidlineLeft);
		StretchFull(textMeshProUGUI.rectTransform);
		textMeshProUGUI.rectTransform.offsetMin = new Vector2(19f, 4f);
		textMeshProUGUI.rectTransform.offsetMax = new Vector2(-42f, -4f);
		textMeshProUGUI.overflowMode = TextOverflowModes.Ellipsis;
	}

	private void RefreshModDockList()
	{
		_dockRevision = _compat.Revision;
		foreach (Transform item in _modDockListContainer)
		{
			item.gameObject.SetActive(value: false);
			UnityEngine.Object.Destroy(item.gameObject);
		}
		Sprite sprite = Master("link");
		Sprite sprite2 = Master("link_on");
		foreach (CommunityModCompatManager.DiscoveredModEntry discoveredEntry in _compat.DiscoveredEntries)
		{
			Sprite sprite3 = (discoveredEntry.IsPanelToggle ? sprite2 : sprite);
			GameObject gameObject = ((sprite3 != null) ? CreateSpriteImage("ModItem_" + discoveredEntry.Key, _modDockListContainer, sprite3, sliced: false) : CreatePanel("ModItem_" + discoveredEntry.Key, _modDockListContainer, ColCardIdle));
			if (sprite3 == null)
			{
				AddOutline(gameObject, discoveredEntry.IsPanelToggle ? ColEmerald : ColBorder);
			}
			ServiceChevron(gameObject.transform);
			AddScaleAndColorHover(gameObject, gameObject.GetComponent<Image>(), new Color(0.93f, 0.96f, 1f, 0.97f), Color.white, 1.02f);
			CommunityModCompatManager.DiscoveredModEntry captured = discoveredEntry;
			gameObject.AddComponent<Button>().onClick.AddListener(delegate
			{
				if (!captured.IsPanelToggle)
				{
					_modDockModal.SetActive(value: false);
				}
				captured.InvokeAction?.Invoke();
				if (captured.IsPanelToggle && base.isActiveAndEnabled)
				{
					RefreshModDockList();
				}
			});
			TextMeshProUGUI textMeshProUGUI = CreateModernTmp("Lbl", gameObject.transform, "<b>" + discoveredEntry.Label + "</b>\n<size=78%><color=#B3CCD8>" + discoveredEntry.SourceHint + "</color></size>", 16.2f, TextAlignmentOptions.MidlineLeft);
			RectTransform rectTransform = textMeshProUGUI.rectTransform;
			rectTransform.anchorMin = Vector2.zero;
			rectTransform.anchorMax = Vector2.one;
			rectTransform.offsetMin = new Vector2(19f, 4f);
			rectTransform.offsetMax = new Vector2(-42f, -4f);
			textMeshProUGUI.overflowMode = TextOverflowModes.Ellipsis;
		}
		ElmoMainMenuApi.CustomDeckEntry[] array = ElmoMainMenuApi.DeckEntries.ToArray();
		foreach (ElmoMainMenuApi.CustomDeckEntry customDeckEntry in array)
		{
			AddModAction("ApiItem_" + customDeckEntry.Id, customDeckEntry.Title, customDeckEntry.SubtitleProvider, customDeckEntry.CodeTag, customDeckEntry.OnClick, sprite);
		}
		ElmoMainMenuApi.CustomUtilityEntry[] array2 = ElmoMainMenuApi.UtilityEntries.ToArray();
		foreach (ElmoMainMenuApi.CustomUtilityEntry customUtilityEntry in array2)
		{
			AddModAction("Utility_" + customUtilityEntry.Id, customUtilityEntry.Label, customUtilityEntry.BadgeProvider, ExiliumLanguage.Display("模组工具"), customUtilityEntry.OnClick, sprite);
		}
		FitServices();
	}

	private void BuildPureViewRestoreOverlay(Transform parent)
	{
		_pureViewHint = CreatePanel("PureViewOverlay", parent, Color.clear);
		StretchFull(_pureViewHint.GetComponent<RectTransform>());
		_pureViewHint.AddComponent<Button>().onClick.AddListener(delegate
		{
			SetPureView(pure: false);
		});
		GameObject obj = CreateSpriteImage("HintTag", _pureViewHint.transform, Master("hint"), sliced: false);
		RectTransform rectTransform = (RectTransform)obj.transform;
		Vector2 anchorMin = (rectTransform.anchorMax = new Vector2(0.985f, 0.02f));
		rectTransform.anchorMin = anchorMin;
		rectTransform.pivot = new Vector2(1f, 0f);
		rectTransform.sizeDelta = new Vector2(253f, 43f);
		rectTransform.anchoredPosition = Vector2.zero;
		obj.GetComponent<Image>().raycastTarget = false;
		Art(rectTransform, "view", 17f, 11f, 21f, 21f);
		Ink(rectTransform, "Caption", ExiliumLanguage.Display("点击任意处返回舰桥"), 47f, 0f, 189f, 43f, 14.5f, CloudInk);
		_pureViewHint.SetActive(value: false);
	}

	private void SetPureView(bool pure)
	{
		_pureViewActive = pure;
		_pureViewHint.SetActive(pure);
	}

	private void MarkRegistryDirty()
	{
		_registryDirty = true;
	}

	private bool Reconnect()
	{
		object obj = typeof(MenuScreen).GetField("_reconnectAvailable", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(_menuScreen);
		if (!(obj is bool) || !(bool)obj)
		{
			return false;
		}
		MatchmakerFlowBridge.Cancel();
		TriggerMenuType(EMenuType.Reconnect);
		return true;
	}

	private void OnDirectDeploy()
	{
		if ((bool)_stage && !_stage.IsHoloModeTarget && Plugin.IsBridgeActive && !Reconnect())
		{
			ResetTableChoice();
			MatchmakerFlowBridge.Open(_menuScreen);
		}
	}

	private void OnHoloTableClicked()
	{
		if ((bool)_stage && !_stage.IsHoloModeTarget && Plugin.IsBridgeActive && !Reconnect())
		{
			MatchmakerFlowBridge.Cancel();
			RefreshLocationsFromBackend();
			_stage.FlyToHoloTable();
		}
	}

	private void TriggerMenuType(EMenuType menuType)
	{
		BridgeNavigation.Open(_menuScreen, menuType);
	}

	private void OpenElmoWardrobeDirectly()
	{
		BridgeNavigation.Open(_menuScreen, EMenuType.Player, refit: true);
	}

	private void HandleSceneClick(PointerEventData data)
	{
		if (data.button != PointerEventData.InputButton.Left || data.dragging || PortShown || _pureViewActive || _stage == null || _stage.IsHoloModeTarget || _stage.HoloFlightProgress > 0.01f || (_modDockModal != null && _modDockModal.activeSelf) || (_adjutantModal != null && _adjutantModal.activeSelf))
		{
			return;
		}
		RectTransform rectTransform = _stageViewportRawImage.rectTransform;
		if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position, data.pressEventCamera, out var localPoint))
		{
			return;
		}
		Vector2 vp = Rect.PointToNormalized(rectTransform.rect, localPoint);
		if (!_stage.Performing && (!_faceLease || _stage.FaceBusy))
		{
			if (_stage.StartFace(vp))
			{
				SyncFocusLease();
			}
			else if (_stage.FaceBusy)
			{
				_stage.RequestFaceExit();
			}
			else if (_stage.HitSandtable(vp))
			{
				OnHoloTableClicked();
			}
		}
	}

	private void Update()
	{
		if (_stage == null || !_stage.IsLoaded || (UnityEngine.Object)(object)_menuScreen == null || !((Component)(object)_menuScreen).gameObject.activeInHierarchy)
		{
			return;
		}
		if (_stageViewportRawImage != null && _stage.StageDisplayTexture != null && _stageViewportRawImage.texture != _stage.StageDisplayTexture)
		{
			_stageViewportRawImage.texture = _stage.StageDisplayTexture;
		}
		SyncFrostedBlurTextures();
		SyncFocusLease();
		if (_stage.FaceBusy && Input.GetMouseButtonDown(1))
		{
			_stage.RequestFaceExit();
		}
		if (Input.GetKeyDown(KeyCode.Escape) && !EditingDutySearch)
		{
			if (HasScreenLease)
			{
				BackFromModal();
				return;
			}
			if (_pureViewActive)
			{
				SetPureView(pure: false);
				return;
			}
			if (_modDockModal != null && _modDockModal.activeSelf)
			{
				_modDockModal.SetActive(value: false);
				return;
			}
			if (DutyOpen)
			{
				CloseDuty(confirm: false);
				return;
			}
			if (_stage.IsHoloModeTarget)
			{
				BackFromTable();
				return;
			}
		}
		float num = Mathf.Min(0.05f, Time.unscaledDeltaTime);
		float holoFlightProgress = _stage.HoloFlightProgress;
		FitInstruments();
		SyncTrack();
		TickDuty(num);
		if (PortShown)
		{
			PlacePort(num);
		}
		FadeFocus(Mathf.Min(num, 0.035f));
		float alpha = ((PortShown || _pureViewActive || DutyOpen) ? 0f : (FocusVisibility * Mathf.Clamp01(1f - holoFlightProgress / 0.42f)));
		_l1Group.alpha = alpha;
		bool flag = !HasScreenLease && !_pureViewActive && !DutyOpen && !_stage.IsHoloModeTarget && holoFlightProgress < 0.15f;
		_l1Group.interactable = flag;
		_l1Group.blocksRaycasts = flag;
		float num2 = Mathf.Clamp01((holoFlightProgress - 0.45f) / 0.5f);
		_holoGroup.alpha = num2;
		bool flag2 = _stage.IsHoloModeTarget && holoFlightProgress > 0.65f;
		_holoGroup.interactable = flag2;
		_holoGroup.blocksRaycasts = flag2;
		if (num2 > 0f)
		{
			LayoutProjection(holoFlightProgress);
		}
		float t = 1f - Mathf.Exp(-18f * num);
		for (int i = 0; i < _hoverItems.Count; i++)
		{
			HoverSlideState hoverSlideState = _hoverItems[i];
			if (!(hoverSlideState.Target == null))
			{
				Vector2 b = (hoverSlideState.Hovered ? (hoverSlideState.BasePos + hoverSlideState.HoverOffset) : hoverSlideState.BasePos);
				hoverSlideState.Target.anchoredPosition = Vector2.Lerp(hoverSlideState.Target.anchoredPosition, b, t);
				if (hoverSlideState.FrostedBlurRaw != null && hoverSlideState.Target.parent != _receiverFrame)
				{
					Vector2 vector = hoverSlideState.Target.anchoredPosition - hoverSlideState.BasePos;
					Rect baseUvRect = hoverSlideState.BaseUvRect;
					baseUvRect.x += vector.x / Mathf.Max(1f, _hudRoot.rect.width);
					baseUvRect.y += vector.y / Mathf.Max(1f, _hudRoot.rect.height);
					hoverSlideState.FrostedBlurRaw.uvRect = baseUvRect;
				}
			}
		}
		if (!_registryDirty && !(Time.unscaledTime >= _nextTelemetryRefresh))
		{
			return;
		}
		if (!_stage.RegionReady)
		{
			_stage.TryBuildRegion();
			if (_stage.RegionReady)
			{
				_stage.SyncHoloBeacons(_sectorNodes, _selectedLocationId);
			}
		}
		bool registryDirty = _registryDirty;
		_registryDirty = false;
		_nextTelemetryRefresh = Time.unscaledTime + 0.85f;
		if (_stage.IsHoloModeTarget)
		{
			UpdateClock();
		}
		_compat.PeriodicScan(_menuScreen);
		if ((bool)_modDockModal && _modDockModal.activeSelf && (registryDirty || _dockRevision != _compat.Revision))
		{
			RefreshModDockList();
		}
		RefreshTelemetryNow();
	}

	public void RefreshTelemetryNow()
	{
		RefreshMusic();
		SyncHostButtons();
		try
		{
			Profile profile = CurrentApplication()?.GetClientBackEndSession()?.Profile;
			if (profile != null)
			{
				int num = profile.Info?.Level ?? 1;
				string text = profile.Info?.Nickname ?? "Commander";
				CountStashCurrencies(profile, out var rub, out var usd, out var eur);
				if (_commanderRankTmp != null)
				{
					_commanderRankTmp.text = ExiliumLanguage.Display("<noparse>" + text + "</noparse>");
				}
				if ((bool)_operatorLevel)
				{
					_operatorLevel.text = ExiliumLanguage.Display($"Lv. {num}");
				}
				ShowBalance(_rubTmp, rub);
				ShowBalance(_usdTmp, usd);
				ShowBalance(_eurTmp, eur);
			}
		}
		catch
		{
		}
		if (_stage != null)
		{
			RefreshWatch();
			_stage.GetActiveEscortSummary(out var activeCount);
			if (_holoEscortTmp != null)
			{
				_holoEscortTmp.text = ExiliumLanguage.Display(ExiliumLanguage.Display("护航  ") + activeCount + " / 4");
			}
			int num2 = Mathf.Clamp(activeCount, 0, 4);
			if (num2 != _lastWardrobeEscortCount && (bool)_slotReadout)
			{
				_lastWardrobeEscortCount = num2;
				_slotReadout.text = ExiliumLanguage.Display(ExiliumLanguage.Display("护航编队\u3000") + num2 + " / 4");
			}
		}
		if (_compat != null)
		{
			SetMail(_compat.UnreadMailCount);
		}
		try
		{
			FieldInfo field = typeof(MenuScreen).GetField("_reconnectAvailable", BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			bool flag = default(bool);
			int num3;
			if (field != null)
			{
				object value = field.GetValue(_menuScreen);
				if (value is bool)
				{
					flag = (bool)value;
					num3 = 1;
				}
				else
				{
					num3 = 0;
				}
			}
			else
			{
				num3 = 0;
			}
			bool flag2 = (byte)((uint)num3 & (flag ? 1u : 0u)) != 0;
			if (flag2 != _lastReconnectState && _deployHoverState != null)
			{
				_lastReconnectState = flag2;
				if (_deployReconnectOverlay != null)
				{
					_deployReconnectOverlay.SetActive(flag2);
				}
				if ((bool)_directHint)
				{
					_directHint.gameObject.SetActive(!flag2);
				}
				Sprite sprite = V4SpriteBank.Get(flag2 ? "v4_1to1_deploy_blank.png" : "v4_1to1_deploy_idle.png");
				Sprite sprite2 = V4SpriteBank.Get(flag2 ? "v4_1to1_deploy_blank.png" : "v4_1to1_deploy_hover.png") ?? sprite;
				_deployHoverState.IdleSprite = sprite;
				_deployHoverState.HoverSprite = sprite2;
				if (_deployHoverState.BgImage != null)
				{
					_deployHoverState.BgImage.sprite = (_deployHoverState.Hovered ? sprite2 : sprite);
				}
			}
		}
		catch
		{
		}
	}

	private static void CountStashCurrencies(Profile profile, out long rub, out long usd, out long eur)
	{
		rub = (usd = (eur = 0L));
		Stash stash = profile?.Inventory?.Stash;
		if (stash == null)
		{
			return;
		}
		foreach (Item allItem in stash.GetAllItems())
		{
			if (allItem != null)
			{
				switch (allItem.TemplateId)
				{
				case "5449016a4bdc2d6f028b456f":
					rub += allItem.StackObjectsCount;
					break;
				case "5696686a4bdc2da3298b456a":
					usd += allItem.StackObjectsCount;
					break;
				case "569668774bdc2da2298b4568":
					eur += allItem.StackObjectsCount;
					break;
				}
			}
		}
	}

	private HoverSlideState RegisterHoverSlide(RectTransform target, Vector2 hoverOffset, Image bgImg, Sprite idleSp, Sprite hoverSp, Image spineImg, RawImage frostedRaw, Rect baseUv)
	{
		HoverSlideState state = new HoverSlideState
		{
			Target = target,
			BasePos = target.anchoredPosition,
			HoverOffset = hoverOffset,
			BgImage = bgImg,
			IdleSprite = idleSp,
			HoverSprite = (hoverSp ?? idleSp),
			SpineImage = spineImg,
			FrostedBlurRaw = frostedRaw,
			BaseUvRect = baseUv,
			Hovered = false
		};
		_hoverItems.Add(state);
		float idleSpineAlpha = ((spineImg != null) ? spineImg.color.a : 0f);
		EventTrigger eventTrigger = target.gameObject.AddComponent<EventTrigger>();
		Button button = target.GetComponent<Button>();
		EventTrigger.Entry entry = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerEnter
		};
		entry.callback.AddListener(delegate
		{
			if (!button || button.interactable)
			{
				state.Hovered = true;
				if (state.BgImage != null && state.HoverSprite != null)
				{
					state.BgImage.sprite = state.HoverSprite;
				}
				if (state.SpineImage != null)
				{
					state.SpineImage.color = Color.white;
				}
			}
		});
		eventTrigger.triggers.Add(entry);
		EventTrigger.Entry entry2 = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerExit
		};
		entry2.callback.AddListener(delegate
		{
			state.Hovered = false;
			if (state.BgImage != null && state.IdleSprite != null)
			{
				state.BgImage.sprite = state.IdleSprite;
			}
			if (state.SpineImage != null)
			{
				state.SpineImage.color = new Color(1f, 1f, 1f, idleSpineAlpha);
			}
		});
		eventTrigger.triggers.Add(entry2);
		return state;
	}

	private static void AddScaleAndColorHover(GameObject go, Image img, Color idleCol, Color hoverCol, float hoverScale)
	{
		EventTrigger eventTrigger = go.AddComponent<EventTrigger>();
		RectTransform rt = go.GetComponent<RectTransform>();
		EventTrigger.Entry entry = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerEnter
		};
		entry.callback.AddListener(delegate
		{
			if (img != null)
			{
				img.color = hoverCol;
			}
			if (rt != null)
			{
				rt.localScale = new Vector3(hoverScale, hoverScale, 1f);
			}
		});
		eventTrigger.triggers.Add(entry);
		EventTrigger.Entry entry2 = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerExit
		};
		entry2.callback.AddListener(delegate
		{
			if (img != null)
			{
				img.color = idleCol;
			}
			if (rt != null)
			{
				rt.localScale = Vector3.one;
			}
		});
		eventTrigger.triggers.Add(entry2);
	}

	private static GameObject CreateSpriteImage(string name, Transform parent, Sprite sprite, bool sliced)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
		obj.transform.SetParent(parent, worldPositionStays: false);
		Image component = obj.GetComponent<Image>();
		component.sprite = sprite;
		component.color = ((sprite != null) ? Color.white : ColPanelDark);
		component.type = ((sliced && sprite != null) ? Image.Type.Sliced : Image.Type.Simple);
		return obj;
	}

	private static GameObject CreatePanel(string name, Transform parent, Color bgColor)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image));
		obj.transform.SetParent(parent, worldPositionStays: false);
		obj.GetComponent<Image>().color = bgColor;
		return obj;
	}

	private TextMeshProUGUI CreateModernTmp(string name, Transform parent, string text, float size, TextAlignmentOptions align)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
		obj.transform.SetParent(parent, worldPositionStays: false);
		TextMeshProUGUI component = obj.GetComponent<TextMeshProUGUI>();
		if (_modernFont != null)
		{
			component.font = _modernFont;
		}
		else if (_eftFont != null)
		{
			component.font = _eftFont;
		}
		component.text = ExiliumLanguage.Display(text);
		component.fontSize = size;
		component.color = new Color(0.95f, 0.98f, 1f, 1f);
		component.alignment = align;
		component.enableWordWrapping = false;
		component.raycastTarget = false;
		return component;
	}

	private TextMeshProUGUI CreateTmp(string name, Transform parent, string text, float size, TextAlignmentOptions align)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
		obj.transform.SetParent(parent, worldPositionStays: false);
		TextMeshProUGUI component = obj.GetComponent<TextMeshProUGUI>();
		if (_eftFont != null)
		{
			component.font = _eftFont;
		}
		component.text = ExiliumLanguage.Display(text);
		component.fontSize = size;
		component.color = Color.white;
		component.alignment = align;
		component.raycastTarget = false;
		return component;
	}

	private static void AddOutline(GameObject go, Color col)
	{
		CreateBorderEdge(go.transform, "Border_T", col, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 1f));
		CreateBorderEdge(go.transform, "Border_B", col, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 1f));
		CreateBorderEdge(go.transform, "Border_L", col, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(1f, 0f));
		CreateBorderEdge(go.transform, "Border_R", col, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(1f, 0f));
	}

	private static void CreateBorderEdge(Transform parent, string name, Color col, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 size)
	{
		GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
		obj.transform.SetParent(parent, worldPositionStays: false);
		obj.GetComponent<LayoutElement>().ignoreLayout = true;
		Image component = obj.GetComponent<Image>();
		component.color = col;
		component.raycastTarget = false;
		RectTransform component2 = obj.GetComponent<RectTransform>();
		component2.anchorMin = aMin;
		component2.anchorMax = aMax;
		component2.pivot = pivot;
		component2.anchoredPosition = Vector2.zero;
		component2.sizeDelta = size;
	}

	private static void AddHoverTint(GameObject go, Color idle, Color hover)
	{
		EventTrigger eventTrigger = go.AddComponent<EventTrigger>();
		Image img = go.GetComponent<Image>();
		if (img == null)
		{
			return;
		}
		EventTrigger.Entry entry = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerEnter
		};
		entry.callback.AddListener(delegate
		{
			if (img != null)
			{
				img.color = hover;
			}
		});
		eventTrigger.triggers.Add(entry);
		EventTrigger.Entry entry2 = new EventTrigger.Entry
		{
			eventID = EventTriggerType.PointerExit
		};
		entry2.callback.AddListener(delegate
		{
			if (img != null)
			{
				img.color = idle;
			}
		});
		eventTrigger.triggers.Add(entry2);
	}

	private static void StretchFull(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}
}
