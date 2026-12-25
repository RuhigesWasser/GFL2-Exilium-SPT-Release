using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class CommunityModCompatManager
{
	public sealed class DiscoveredModEntry
	{
		public string Key;

		public string Label;

		public string SourceHint;

		public GameObject TargetObject;

		public bool IsPanelToggle;

		public Action InvokeAction;
	}

	private sealed class TemporaryMask
	{
		public readonly CanvasGroup Group;

		private readonly bool _created;

		private float _alpha;

		private bool _raycasts;

		private bool _held;

		private readonly bool _isStockPortrait;

		private CameraImage _suspendedPortrait;

		public bool AllowsInput
		{
			get
			{
				if ((bool)Group && Group.enabled)
				{
					if (Group.interactable && _raycasts)
					{
						return _alpha > 0.001f;
					}
					return false;
				}
				return true;
			}
		}

		public void SuspendMaskedPortrait()
		{
			if (!_isStockPortrait || !Group || !Group.isActiveAndEnabled || Group.alpha != 0f)
			{
				return;
			}
			CameraImage cameraImage = (_suspendedPortrait ? _suspendedPortrait : Group.GetComponent<CameraImage>());
			if (!cameraImage || (!cameraImage.isActiveAndEnabled && cameraImage != _suspendedPortrait) || !cameraImage.targetCamera)
			{
				return;
			}
			RawImage component = cameraImage.GetComponent<RawImage>();
			RenderTexture targetTexture = cameraImage.targetCamera.targetTexture;
			if ((bool)component && (bool)targetTexture && !(component.texture != targetTexture) && cameraImage.targetCamera.enabled)
			{
				_suspendedPortrait = cameraImage;
				if (cameraImage.enabled)
				{
					cameraImage.enabled = false;
				}
				else
				{
					cameraImage.CleanUp();
				}
			}
		}

		private void ResumePortrait()
		{
			CameraImage suspendedPortrait = _suspendedPortrait;
			_suspendedPortrait = null;
			if ((bool)suspendedPortrait && !suspendedPortrait.enabled)
			{
				suspendedPortrait.enabled = true;
			}
		}

		public TemporaryMask(GameObject go)
		{
			_isStockPortrait = go.name == "MainMenuPlayerModelView" && (bool)go.transform.parent && (bool)(UnityEngine.Object)(object)go.transform.parent.GetComponent<MenuScreen>();
			Group = go.GetComponent<CanvasGroup>();
			if (!Group)
			{
				Group = go.AddComponent<CanvasGroup>();
				_created = true;
			}
			Hide();
		}

		public void Hide()
		{
			if ((bool)Group)
			{
				if (!_held || Group.alpha != 0f)
				{
					_alpha = Group.alpha;
				}
				if (!_held || Group.blocksRaycasts)
				{
					_raycasts = Group.blocksRaycasts;
				}
				if (Group.alpha != 0f)
				{
					Group.alpha = 0f;
				}
				if (Group.blocksRaycasts)
				{
					Group.blocksRaycasts = false;
				}
				_held = true;
				SuspendMaskedPortrait();
			}
		}

		public void Release()
		{
			ResumePortrait();
			if ((bool)Group && _held)
			{
				if (Group.alpha == 0f)
				{
					Group.alpha = _alpha;
				}
				if (!Group.blocksRaycasts)
				{
					Group.blocksRaycasts = _raycasts;
				}
				_held = false;
				if (_created && Group.enabled && Group.interactable && Group.blocksRaycasts && !Group.ignoreParentGroups && Group.alpha == 1f)
				{
					UnityEngine.Object.Destroy(Group);
				}
			}
		}
	}

	private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

	private static readonly FieldInfo FiNewMessages = typeof(MenuTaskBar).GetField("_newMessagesCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly FieldInfo FiAttachments = typeof(MenuTaskBar).GetField("_newAttachmentsMessagesCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly FieldInfo FiBarBackground = typeof(PreloaderUI).GetField("_bottomPanelBackground", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly FieldInfo FiVersion = typeof(PreloaderUI).GetField("_alphaVersionLabel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

	private static readonly HashSet<string> MenuControls = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PlayButton", "DisconnectButton", "CharacterButton", "TradeButton", "HideoutButton", "HideButton", "ToggleGameModeButton", "ExitButtonGroup", "Warning Panel", "BetaWarningPanel" };

	private static readonly HashSet<string> BarControls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"MainMenuButton", "HideoutButton", "CharacterButton", "MerchantsButton", "FleaMarketButton", "EditBuildButton", "HandbookButton", "ChatButton", "SettingsButton", "NewNodes",
		"NewInformation", "ReadAllMarkers", "ReadAllButton", "ProducedItems", "FailedItems", "MatchMakerContextMenu", "InRaidButton", "BackToMatchingContainer"
	};

	private readonly ManualLogSource _log;

	private readonly Dictionary<GameObject, TemporaryMask> _masks = new Dictionary<GameObject, TemporaryMask>();

	private readonly HashSet<GameObject> _wanted = new HashSet<GameObject>();

	private readonly List<GameObject> _removed = new List<GameObject>();

	private readonly HashSet<GameObject> _fika = new HashSet<GameObject>();

	private readonly HashSet<GameObject> _stockToggles = new HashSet<GameObject>();

	private readonly HashSet<GameObject> _seen = new HashSet<GameObject>();

	private MenuScreen _owner;

	private RectTransform _version;

	private RectTransform _versionRoot;

	private float _nativeY;

	private float _placedY;

	private bool _movedVersion;

	private TemporaryMask _barMask;

	private TemporaryMask _backdropMask;

	private bool _fikaPinned;

	private bool _forwarding;

	private float _nextScanTime;

	private bool _moxoChecked;

	private bool _moxoPresent;

	private MethodInfo _moxoHideCustomElements;

	private readonly List<string> _previousMenu = new List<string>();

	public readonly List<DiscoveredModEntry> DiscoveredEntries = new List<DiscoveredModEntry>();

	private TemporaryMask _portraitMask;

	private CanvasGroup _labelFade;

	private float _labelAlpha;

	private float _sentAlpha;

	private bool _ownsLabelFade;

	internal int Revision { get; private set; }

	public int UnreadMailCount { get; private set; }

	public bool IsFikaPanelPinnedOpen => _fikaPinned;

	private static MenuTaskBar Bar
	{
		get
		{
			if (!MonoBehaviourSingleton<PreloaderUI>.Instantiated || !(MonoBehaviourSingleton<PreloaderUI>.Instance != null))
			{
				return null;
			}
			return MonoBehaviourSingleton<PreloaderUI>.Instance.MenuTaskBar;
		}
	}

	public CommunityModCompatManager(ManualLogSource log)
	{
		_log = log;
	}

	public void ApplyBridgeActiveState(MenuScreen menu, bool active)
	{
		if (!active || _owner != menu)
		{
			Release();
		}
		if (active && !((UnityEngine.Object)(object)menu == null))
		{
			if (!(UnityEngine.Object)(object)_owner)
			{
				Canvas.willRenderCanvases += AlignFooter;
			}
			_owner = menu;
			RefreshNow(menu);
		}
	}

	internal void CheckMaskedPortrait()
	{
		_portraitMask?.SuspendMaskedPortrait();
	}

	private void AlignFooter()
	{
		if (!(UnityEngine.Object)(object)_owner || !Plugin.IsBridgeActive)
		{
			return;
		}
		_barMask?.Hide();
		_backdropMask?.Hide();
		if (!_version || !_versionRoot || !_version.parent || !_version.gameObject.activeInHierarchy)
		{
			return;
		}
		Vector2 anchoredPosition = _version.anchoredPosition;
		if (!_movedVersion || Mathf.Abs(anchoredPosition.y - _placedY) > 0.01f)
		{
			_nativeY = anchoredPosition.y;
			_movedVersion = false;
		}
		float num = _versionRoot.rect.yMin - _versionRoot.InverseTransformPoint(_version.TransformPoint(_version.rect.min)).y;
		if (!(Mathf.Abs(num) < 0.01f) && !(_version.anchorMin.y > 0.001f) && !(_version.anchorMax.y > 0.001f) && !(_version.pivot.y > 0.001f))
		{
			float y = _version.parent.InverseTransformVector(_versionRoot.TransformVector(Vector3.up * num)).y;
			float num2 = anchoredPosition.y + y;
			if (!(num2 > _nativeY + 0.1f) && !float.IsNaN(num2) && !float.IsInfinity(num2))
			{
				_placedY = num2;
				_movedVersion = true;
				_version.anchoredPosition = new Vector2(anchoredPosition.x, num2);
			}
		}
	}

	internal void SetVersionOpacity(float value)
	{
		if (!(UnityEngine.Object)(object)_owner || !_version)
		{
			return;
		}
		if (!_labelFade)
		{
			if (value >= 1f)
			{
				return;
			}
			_labelFade = _version.GetComponent<CanvasGroup>();
			_ownsLabelFade = !_labelFade;
			if (!_labelFade)
			{
				_labelFade = _version.gameObject.AddComponent<CanvasGroup>();
			}
			_sentAlpha = (_labelAlpha = _labelFade.alpha);
		}
		if (!Mathf.Approximately(_sentAlpha, _labelFade.alpha))
		{
			_labelAlpha = _labelFade.alpha;
		}
		_sentAlpha = _labelAlpha * value;
		if (!Mathf.Approximately(_sentAlpha, _labelFade.alpha))
		{
			_labelFade.alpha = _sentAlpha;
		}
	}

	private void ReleaseVersion()
	{
		if ((bool)_labelFade && Mathf.Approximately(_sentAlpha, _labelFade.alpha))
		{
			_labelFade.alpha = _labelAlpha;
			if (_ownsLabelFade && _labelAlpha == 1f && !_labelFade.ignoreParentGroups && _labelFade.enabled && _labelFade.blocksRaycasts && _labelFade.interactable)
			{
				UnityEngine.Object.Destroy(_labelFade);
			}
		}
		_labelFade = null;
		_ownsLabelFade = false;
		if (_movedVersion && (bool)_version && Mathf.Abs(_version.anchoredPosition.y - _placedY) < 0.01f)
		{
			_version.anchoredPosition = new Vector2(_version.anchoredPosition.x, _nativeY);
		}
		_movedVersion = false;
		_version = (_versionRoot = null);
	}

	private void Release()
	{
		Canvas.willRenderCanvases -= AlignFooter;
		ReleaseVersion();
		_barMask = (_backdropMask = null);
		_portraitMask = null;
		foreach (TemporaryMask value in _masks.Values)
		{
			value.Release();
		}
		_masks.Clear();
		_fika.Clear();
		_owner = null;
		DiscoveredEntries.Clear();
		_nextScanTime = 0f;
	}

	private void SyncMasks(MenuScreen menu, MenuTaskBar bar)
	{
		_wanted.Clear();
		foreach (Transform item in ((Component)(object)menu).transform)
		{
			if ((bool)item && (MenuControls.Contains(item.name) || item.name == "MainMenuPlayerModelView"))
			{
				_wanted.Add(item.gameObject);
			}
		}
		PreloaderUI preloaderUI = (MonoBehaviourSingleton<PreloaderUI>.Instantiated ? MonoBehaviourSingleton<PreloaderUI>.Instance : null);
		GameObject gameObject = (preloaderUI ? (FiBarBackground?.GetValue(preloaderUI) as GameObject) : null);
		RectTransform rectTransform = (preloaderUI ? ((FiVersion?.GetValue(preloaderUI) as Component)?.transform as RectTransform) : null);
		if (rectTransform != _version)
		{
			ReleaseVersion();
		}
		_version = rectTransform;
		_versionRoot = (rectTransform ? (rectTransform.GetComponentInParent<Canvas>()?.rootCanvas.transform as RectTransform) : null);
		if ((bool)(UnityEngine.Object)(object)bar)
		{
			_wanted.Add(((Component)(object)bar).gameObject);
		}
		if ((bool)gameObject)
		{
			_wanted.Add(gameObject);
		}
		if (!_fikaPinned)
		{
			foreach (GameObject item2 in _fika)
			{
				if ((bool)item2)
				{
					_wanted.Add(item2);
				}
			}
		}
		_removed.Clear();
		foreach (KeyValuePair<GameObject, TemporaryMask> mask in _masks)
		{
			if (!mask.Key || !mask.Value.Group || !_wanted.Contains(mask.Key))
			{
				_removed.Add(mask.Key);
			}
		}
		foreach (GameObject item3 in _removed)
		{
			_masks[item3].Release();
			_masks.Remove(item3);
		}
		_portraitMask = (_barMask = (_backdropMask = null));
		foreach (GameObject item4 in _wanted)
		{
			if ((bool)item4)
			{
				if (_masks.TryGetValue(item4, out var value))
				{
					value.Hide();
				}
				else
				{
					_masks.Add(item4, value = new TemporaryMask(item4));
				}
				if (item4.name == "MainMenuPlayerModelView")
				{
					_portraitMask = value;
				}
				if ((bool)(UnityEngine.Object)(object)bar && item4 == ((Component)(object)bar).gameObject)
				{
					_barMask = value;
				}
				if (item4 == gameObject)
				{
					_backdropMask = value;
				}
			}
		}
	}

	private void FindFika(MenuScreen menu)
	{
		_fika.Clear();
		MonoBehaviour[] components = ((Component)(object)menu).GetComponents<MonoBehaviour>();
		foreach (MonoBehaviour monoBehaviour in components)
		{
			if (!monoBehaviour || monoBehaviour.GetType().FullName != "Fika.Core.UI.Custom.MainMenuUIScript")
			{
				continue;
			}
			string[] array = new string[2] { "_userInterface", "_mainMenuUI" };
			foreach (string name in array)
			{
				object obj = monoBehaviour.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(monoBehaviour);
				GameObject gameObject = (obj as GameObject) ?? (obj as Component)?.gameObject;
				if ((bool)gameObject && gameObject != ((Component)(object)menu).gameObject && !((Component)(object)menu).transform.IsChildOf(gameObject.transform))
				{
					_fika.Add(gameObject);
				}
			}
		}
		Transform transform = ((Component)(object)menu).transform.Find("MainMenuUI(Clone)");
		if (!transform)
		{
			return;
		}
		components = transform.GetComponents<MonoBehaviour>();
		foreach (MonoBehaviour monoBehaviour2 in components)
		{
			if ((bool)monoBehaviour2 && monoBehaviour2.GetType().FullName == "Fika.Core.UI.Custom.MainMenuUI")
			{
				_fika.Add(transform.gameObject);
			}
		}
	}

	internal void RetireTeamText(MenuScreen menu)
	{
		if (!(UnityEngine.Object)(object)menu || !((Component)(object)menu).gameObject.activeInHierarchy)
		{
			return;
		}
		FindFika(menu);
		foreach (GameObject item in _fika)
		{
			if (!item || !item.activeInHierarchy)
			{
				continue;
			}
			TMP_SubMeshUI[] componentsInChildren = item.GetComponentsInChildren<TMP_SubMeshUI>(includeInactive: false);
			foreach (TMP_SubMeshUI tMP_SubMeshUI in componentsInChildren)
			{
				if ((bool)tMP_SubMeshUI && tMP_SubMeshUI.isActiveAndEnabled)
				{
					TMP_Text textComponent = tMP_SubMeshUI.textComponent;
					if ((bool)textComponent && (bool)textComponent.fontSharedMaterial)
					{
						tMP_SubMeshUI.enabled = false;
					}
				}
			}
		}
	}

	public void PeriodicScan(MenuScreen menu)
	{
		if (Time.unscaledTime >= _nextScanTime)
		{
			RefreshNow(menu);
		}
	}

	public void RefreshNow(MenuScreen menu)
	{
		if ((UnityEngine.Object)(object)menu == null || _owner != menu || !Plugin.IsBridgeActive)
		{
			return;
		}
		_nextScanTime = Time.unscaledTime + 0.85f;
		try
		{
			NeutralizeConflictingThirdPartyMenuOverhaul(menu);
			MenuTaskBar bar = Bar;
			FindFika(menu);
			SyncMasks(menu, bar);
			Discover(menu, bar);
			bool flag = _previousMenu.Count != DiscoveredEntries.Count;
			for (int i = 0; i < DiscoveredEntries.Count; i++)
			{
				DiscoveredModEntry discoveredModEntry = DiscoveredEntries[i];
				string text = discoveredModEntry.Key + "|" + discoveredModEntry.Label;
				if (i >= _previousMenu.Count)
				{
					_previousMenu.Add(text);
				}
				else if (_previousMenu[i] != text)
				{
					_previousMenu[i] = text;
					flag = true;
				}
			}
			if (_previousMenu.Count > DiscoveredEntries.Count)
			{
				_previousMenu.RemoveRange(DiscoveredEntries.Count, _previousMenu.Count - DiscoveredEntries.Count);
			}
			if (flag)
			{
				Revision++;
			}
		}
		catch (Exception ex)
		{
			_log.LogWarning("[Bridge] Optional menu controls: " + ex.Message);
		}
	}

	private void NeutralizeConflictingThirdPartyMenuOverhaul(MenuScreen menuScreen)
	{
		if ((UnityEngine.Object)(object)menuScreen == null)
		{
			return;
		}
		try
		{
			if (!_moxoChecked)
			{
				_moxoChecked = true;
				Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
				foreach (Assembly assembly in assemblies)
				{
					if (!(assembly.GetName().Name != "MoxoPixel.MenuOverhaul"))
					{
						_moxoPresent = true;
						_moxoHideCustomElements = assembly.GetType("MoxoPixel.MenuOverhaul.Helpers.MenuScreenVisibilityPolicy")?.GetMethod("HideCustomElements", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
						break;
					}
				}
			}
			if (_moxoPresent)
			{
				Transform transform = ((Component)(object)menuScreen).transform.Find("MainMenuPlayerModelView");
				if (transform != null && transform.gameObject.activeSelf)
				{
					transform.gameObject.SetActive(value: false);
				}
				_moxoHideCustomElements?.Invoke(null, null);
			}
		}
		catch
		{
		}
	}

	private void Discover(MenuScreen menu, MenuTaskBar bar)
	{
		DiscoveredEntries.Clear();
		_seen.Clear();
		_stockToggles.Clear();
		UnreadMailCount = 0;
		foreach (GameObject item in _fika)
		{
			if (!item || !item.activeInHierarchy)
			{
				continue;
			}
			DiscoveredEntries.Add(new DiscoveredModEntry
			{
				Key = "fika_online_panel",
				Label = (_fikaPinned ? "收起" : "展开") + " Fika 在线玩家",
				SourceHint = "Fika.Core",
				TargetObject = item,
				IsPanelToggle = true,
				InvokeAction = delegate
				{
					if (Owns(menu))
					{
						_fikaPinned = !_fikaPinned;
						RefreshNow(menu);
					}
				}
			});
			break;
		}
		if ((bool)(UnityEngine.Object)(object)bar)
		{
			UnreadMailCount = Mathf.Max(0, ReadInt(bar, FiNewMessages) + ReadInt(bar, FiAttachments));
			if (bar._toggleButtons != null)
			{
				foreach (KeyValuePair<EMenuType, AnimatedToggle> toggleButton in bar._toggleButtons)
				{
					if ((bool)toggleButton.Value && Enum.IsDefined(typeof(EMenuType), toggleButton.Key))
					{
						_stockToggles.Add(toggleButton.Value.gameObject);
					}
				}
			}
			Collect(menu, ((Component)(object)bar).transform, onMenu: false);
		}
		Collect(menu, ((Component)(object)menu).transform, onMenu: true);
	}

	private static int ReadInt(MenuTaskBar bar, FieldInfo fi)
	{
		object obj = fi?.GetValue(bar);
		if (obj is int)
		{
			return (int)obj;
		}
		return 0;
	}

	private bool IsExtension(GameObject go, Transform root, bool onMenu)
	{
		if (!go || !go.activeInHierarchy || !root || !go.transform.IsChildOf(root))
		{
			return false;
		}
		Transform transform = go.transform;
		while ((bool)transform && transform != root)
		{
			if (_fika.Contains(transform.gameObject) || _stockToggles.Contains(transform.gameObject))
			{
				return false;
			}
			if (onMenu && transform.parent == root && (MenuControls.Contains(transform.name) || transform.name == "ElmoBridgeHudRoot" || transform.name == "MainMenuPlayerModelView"))
			{
				return false;
			}
			if (!onMenu && BarControls.Contains(transform.name))
			{
				return false;
			}
			transform = transform.parent;
		}
		return true;
	}

	private void Collect(MenuScreen menu, Transform root, bool onMenu)
	{
		foreach (Transform item in root)
		{
			if (!item || !IsExtension(item.gameObject, root, onMenu))
			{
				continue;
			}
			DefaultUIButton[] componentsInChildren = item.GetComponentsInChildren<DefaultUIButton>(includeInactive: false);
			foreach (DefaultUIButton defaultUIButton in componentsInChildren)
			{
				if ((bool)(UnityEngine.Object)(object)defaultUIButton)
				{
					AddControl(menu, root, onMenu, (Behaviour)(object)defaultUIButton);
				}
			}
			Selectable[] componentsInChildren2 = item.GetComponentsInChildren<Selectable>(includeInactive: false);
			foreach (Selectable selectable in componentsInChildren2)
			{
				if ((bool)selectable && (selectable is Button || selectable is Toggle))
				{
					AddControl(menu, root, onMenu, selectable);
				}
			}
		}
	}

	private void AddControl(MenuScreen menu, Transform root, bool onMenu, Behaviour control)
	{
		GameObject go = control.gameObject;
		if (!control.isActiveAndEnabled || !IsExtension(go, root, onMenu) || !_seen.Add(go) || !Permitted(control, out var _))
		{
			return;
		}
		string text = ExtractButtonLabel(go, go.name);
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}
		DiscoveredEntries.Add(new DiscoveredModEntry
		{
			Key = (onMenu ? "menuscreen_" : "taskbar_") + go.name + "_" + go.GetInstanceID(),
			Label = text,
			TargetObject = go,
			SourceHint = (onMenu ? "主界面扩展" : "底栏扩展"),
			InvokeAction = delegate
			{
				if (Owns(menu) && (bool)control && IsExtension(go, root, onMenu) && (onMenu || ((bool)(UnityEngine.Object)(object)Bar && !(((Component)(object)Bar).transform != root))))
				{
					Forward(control);
				}
			}
		});
	}

	private bool Owns(MenuScreen menu)
	{
		if (Plugin.IsBridgeActive && menu == _owner)
		{
			return BridgeNavigation.OwnsMenu(menu);
		}
		return false;
	}

	private static Behaviour NativeControl(MenuScreen menu, EMenuType type)
	{
		switch (type)
		{
		case EMenuType.Play:
			return (Behaviour)(object)menu._playButton;
		case EMenuType.Player:
			return (Behaviour)(object)menu._playerButton;
		case EMenuType.Trade:
			return (Behaviour)(object)menu._tradeButton;
		case EMenuType.Hideout:
			return (Behaviour)(object)menu._hideoutButton;
		case EMenuType.Exit:
			return (Behaviour)(object)menu._exitButton;
		default:
		{
			MenuTaskBar bar = Bar;
			if (!(UnityEngine.Object)(object)bar || bar._toggleButtons == null || !bar._toggleButtons.TryGetValue(type, out var value))
			{
				return null;
			}
			return value;
		}
		}
	}

	internal bool CanForwardNative(MenuScreen menu, EMenuType type)
	{
		if (!Owns(menu))
		{
			return false;
		}
		Behaviour behaviour = NativeControl(menu, type);
		CanvasGroup gate;
		if (!(behaviour == null))
		{
			return Permitted(behaviour, out gate);
		}
		return true;
	}

	internal void ForwardNative(MenuScreen menu, EMenuType type)
	{
		if (Owns(menu))
		{
			Behaviour behaviour = NativeControl(menu, type);
			if ((bool)behaviour)
			{
				Forward(behaviour);
			}
			else
			{
				menu.Click(type);
			}
		}
	}

	private bool Permitted(Behaviour control, out CanvasGroup gate)
	{
		gate = null;
		if (!control || !control.isActiveAndEnabled)
		{
			return false;
		}
		if (control is Selectable selectable && !selectable.IsInteractable())
		{
			return false;
		}
		if (control is DefaultUIButton { Interactable: false })
		{
			return false;
		}
		Transform transform = control.transform;
		while (transform != null)
		{
			if (_masks.TryGetValue(transform.gameObject, out var value))
			{
				if (!value.AllowsInput)
				{
					return false;
				}
				gate = value.Group;
				break;
			}
			transform = transform.parent;
		}
		return Permitted(control.gameObject, gate);
	}

	private void Forward(Behaviour control)
	{
		if (_forwarding || !control || !control.isActiveAndEnabled)
		{
			return;
		}
		GameObject gameObject = control.gameObject;
		MenuScreen owner = _owner;
		EventSystem current = EventSystem.current;
		GameObject gameObject2 = (current ? current.currentSelectedGameObject : null);
		if (!Permitted(control, out var gate))
		{
			return;
		}
		_forwarding = true;
		try
		{
			if (control is DefaultUIButton defaultUIButton)
			{
				defaultUIButton.OnClick?.Invoke();
			}
			else if (control is Selectable selectable && (bool)EventSystem.current)
			{
				RectTransform rectTransform = selectable.transform as RectTransform;
				Canvas componentInParent = selectable.GetComponentInParent<Canvas>();
				Vector2 vector = RectTransformUtility.WorldToScreenPoint(((bool)componentInParent && componentInParent.renderMode != RenderMode.ScreenSpaceOverlay) ? componentInParent.worldCamera : null, rectTransform ? rectTransform.TransformPoint(rectTransform.rect.center) : selectable.transform.position);
				PointerEventData pointerEventData = new PointerEventData(EventSystem.current)
				{
					button = PointerEventData.InputButton.Left,
					position = vector,
					pressPosition = vector,
					pointerPress = gameObject,
					rawPointerPress = gameObject,
					clickCount = 1,
					eligibleForClick = true
				};
				pointerEventData.pointerCurrentRaycast = new RaycastResult
				{
					gameObject = gameObject,
					screenPosition = vector
				};
				pointerEventData.pointerPressRaycast = pointerEventData.pointerCurrentRaycast;
				ExecuteEvents.Execute(gameObject, pointerEventData, ExecuteEvents.pointerDownHandler);
				if ((bool)gameObject)
				{
					ExecuteEvents.Execute(gameObject, pointerEventData, ExecuteEvents.pointerUpHandler);
				}
				if (Owns(owner) && (bool)selectable && Permitted(selectable, out var _) && pointerEventData.eligibleForClick)
				{
					ExecuteEvents.Execute(gameObject, pointerEventData, ExecuteEvents.pointerClickHandler);
				}
			}
		}
		catch (Exception ex)
		{
			_log.LogWarning("[Bridge] Native button failed: " + ex);
		}
		finally
		{
			_forwarding = false;
			if ((bool)current && (bool)gameObject && current.currentSelectedGameObject == gameObject && (bool)gate && gate.enabled && Owns(owner))
			{
				current.SetSelectedGameObject(((bool)gameObject2 && gameObject2.activeInHierarchy) ? gameObject2 : null);
			}
		}
	}

	internal static bool Permitted(GameObject target, CanvasGroup gate)
	{
		Transform transform = target.transform;
		while ((bool)transform)
		{
			bool flag = false;
			CanvasGroup[] components = transform.GetComponents<CanvasGroup>();
			foreach (CanvasGroup canvasGroup in components)
			{
				if ((bool)canvasGroup && canvasGroup.isActiveAndEnabled && !(canvasGroup == gate))
				{
					if (!canvasGroup.interactable || !canvasGroup.blocksRaycasts || canvasGroup.alpha <= 0.001f)
					{
						return false;
					}
					flag |= canvasGroup.ignoreParentGroups;
				}
			}
			if (flag)
			{
				break;
			}
			transform = transform.parent;
		}
		return true;
	}

	private static string ExtractButtonLabel(GameObject go, string fallback)
	{
		TMP_Text[] componentsInChildren = go.GetComponentsInChildren<TMP_Text>(includeInactive: true);
		int result;
		foreach (TMP_Text tMP_Text in componentsInChildren)
		{
			if ((bool)tMP_Text && !string.IsNullOrWhiteSpace(tMP_Text.text) && !int.TryParse(tMP_Text.text, out result))
			{
				return tMP_Text.text.Trim();
			}
		}
		Text[] componentsInChildren2 = go.GetComponentsInChildren<Text>(includeInactive: true);
		foreach (Text text in componentsInChildren2)
		{
			if ((bool)text && !string.IsNullOrWhiteSpace(text.text) && !int.TryParse(text.text, out result))
			{
				return text.text.Trim();
			}
		}
		return fallback.Replace("Button", "").Trim();
	}
}
