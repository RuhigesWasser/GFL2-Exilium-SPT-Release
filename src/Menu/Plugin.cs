using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.UI.Screens;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Gfl2.MainMenu;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("local.gfl2.destroyerappearance", BepInDependency.DependencyFlags.SoftDependency)]
[BepInProcess("EscapeFromTarkov.exe")]
public sealed class Plugin : BaseUnityPlugin
{
	public const string PluginGuid = "com.gfl2.mainmenuoverhaul";

#if FORGE_METADATA
	public const string PluginName = "pxfield-ExiliumBridge";
#else
	public const string PluginName = "GFL2 Elmo Bridge Main Menu Overhaul";
#endif

	public const string PluginVersion = "2.9.5";

	internal static ManualLogSource Log;

	internal static string PluginDir;

	internal static TMP_FontAsset CachedChineseFont;

	private EftScreenManager _screens;

	internal static ConfigEntry<bool> CfgEnableOverhaul;

	internal static ConfigEntry<string> CfgAdjutantChoiceId;

	internal static ConfigEntry<bool> CfgCameraBreathing;

	internal static ConfigEntry<bool> CfgBridgeAntiAliasing;

	internal static ConfigEntry<bool> CfgBridgeHighTierSupersampling;

	internal static ConfigEntry<float> CfgProjectionX;

	internal static ConfigEntry<float> CfgProjectionY;

	internal static ConfigEntry<float> CfgProjectionScale;

	private static Plugin _instance;

	private Harmony _harmony;

	private BridgeSceneStage _stage;

	private CommunityModCompatManager _compat;

	private SchemeADeckHud _hud;

	private MenuScreen _activeMenuScreen;

	private bool _lastBridgeActiveState;
	private bool _menuCallbackObserved;
	private bool _bridgeActivationObserved;

	private bool _releasedForCurrentRaid;

	private static readonly FieldInfo InGameMenu = AccessTools.Field(typeof(MenuScreen), "_inGameScreenStatus");

	private bool _hudEnglish;

	internal static BridgeSceneStage LocalStage => _instance?._stage;

	internal static bool IsBridgeActive
	{
		get
		{
			if (_instance != null)
			{
				return _instance._lastBridgeActiveState;
			}
			return false;
		}
	}

	internal static CommunityModCompatManager Controls => _instance?._compat;

	internal static SchemeADeckHud ActiveHud
	{
		get
		{
			if (!IsBridgeActive)
			{
				return null;
			}
			return _instance._hud;
		}
	}

	private void Awake()
	{
		_instance = this;
		Log = base.Logger;
		PluginDir = Path.GetDirectoryName(base.Info.Location) ?? BepInEx.Paths.PluginPath;
		CfgEnableOverhaul = base.Config.Bind("01. 主界面总控 (General)", "EnableBridgeOverhaul", defaultValue: true, "启用《逃离塔科夫：追放》艾莫号 3D 舰桥指挥台主界面与全息沙盘出击流程（关闭则即时恢复原版主菜单）");
		CfgAdjutantChoiceId = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "AdjutantCharacterId", "gfl2.groza.cn29186", "舰桥值班人形 ID。衣装使用休息室已保存的造型。填 $follow_pmc 则跟随当前主战人形。");
		CfgCameraBreathing = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "EnableCameraBreathing", defaultValue: true, "启用二层舰桥主视角微幅呼吸运镜感");
		CfgBridgeAntiAliasing = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "EnableBridgeAntiAliasing", defaultValue: true, "启用主菜单 3D 舰桥后处理抗锯齿（FXAA 3.11 Quality，消除发丝、描边、蕾丝与背景栏杆锯齿；进局自动释放临时渲染缓冲）");
		CfgBridgeHighTierSupersampling = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "EnableHighTierSupersampling", defaultValue: true, "Ultra（4K）/ High（2K）档位启用 1.25x 适度舰桥超采样（Balanced/Low/Custom 档位不受影响，F12 即时切换）");
		CfgProjectionScale = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionScale", 1.19f, new ConfigDescription("兵蚁光幕尺寸。光束、文字、背景和点击区一起缩放。", new AcceptableValueRange<float>(1f, 1.25f)));
		CfgProjectionX = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionOffsetX", -10f, new ConfigDescription("左侧光幕水平偏移，正值向右。按 1080p 等比缩放。", new AcceptableValueRange<float>(-40f, 55f)));
		CfgProjectionY = base.Config.Bind("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionOffsetY", 16f, new ConfigDescription("左侧光幕垂直偏移，正值向上。按 1080p 等比缩放。", new AcceptableValueRange<float>(-36f, 24f)));
		CfgEnableOverhaul.SettingChanged += OnEnableChanged;
		CfgBridgeAntiAliasing.SettingChanged += OnBridgeAaChanged;
		CfgBridgeHighTierSupersampling.SettingChanged += OnBridgeAaChanged;
		_compat = new CommunityModCompatManager(base.Logger);
		Application.quitting += OnConfirmedQuit;
		_harmony = new Harmony("com.gfl2.mainmenuoverhaul");
		InstallMenuPatches();
		try
		{
			IconRenderScope.Install(_harmony);
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning("[Bridge] Native icon capture retained: " + ex.Message);
		}
		try
		{
			HideoutRenderScope.Install(_harmony);
		}
		catch (Exception ex2)
		{
			base.Logger.LogWarning("[Bridge] Hideout camera context: " + ex2.Message);
		}
		try
		{
			BridgeInput.Install(_harmony);
		}
		catch (Exception ex3)
		{
			base.Logger.LogWarning("[Bridge] Modal input hooks: " + ex3.Message);
		}
		InstallThirdPartyConflictGuards();
		try
		{
			BridgeFocus.Install(_harmony);
		}
		catch (Exception ex4)
		{
			base.Logger.LogWarning("[Bridge] Input manager compatibility: " + ex4.Message);
		}
		try
		{
			BridgeOutfits.Install(_harmony);
		}
		catch (Exception ex5)
		{
			base.Logger.LogWarning("[Bridge] Keeping the wardrobe's native picker: " + ex5.Message);
		}
		try
		{
			BridgeSceneStage.InstallPortrait(_harmony);
		}
		catch (Exception ex6)
		{
			base.Logger.LogWarning("[Bridge] Keeping existing portrait light: " + ex6.Message);
		}
		try
		{
			BridgeSceneStage.InstallVisibleOutfits(_harmony);
		}
		catch (Exception ex7)
		{
			base.Logger.LogWarning("[Bridge] Could not bind visible wardrobe variants: " + ex7.Message);
		}
		try
		{
			BridgeNavigation.Install(_harmony);
		}
		catch (Exception ex8)
		{
			base.Logger.LogWarning("[Bridge] Inventory tab integration unavailable: " + ex8);
		}
		MatchmakerFlowBridge.InstallPatches(_harmony, base.Logger);
		base.Logger.LogInfo("[ElmoMainMenu] " + PluginName + " v" + PluginVersion + " initialized.");
	}

	private void InstallMenuPatches()
	{
		try
		{
			MethodInfo methodInfo = AccessTools.Method(typeof(MenuScreen), "Show", new Type[3]
			{
				typeof(Profile),
				typeof(MatchmakerPlayersController),
				typeof(ESessionMode)
			});
			if (methodInfo != null)
			{
				HarmonyMethod postfix = new HarmonyMethod(typeof(Plugin), "OnMenuScreenShowPostfix")
				{
					priority = 200
				};
				_harmony.Patch(methodInfo, null, postfix);
				base.Logger.LogInfo("[ElmoMainMenu] MenuScreen.Show hook installed. EnableBridgeOverhaul=" + CfgEnableOverhaul.Value);
			}
			else
			{
				base.Logger.LogError("[ElmoMainMenu] No compatible 4.1.6 MenuScreen.Show entry point. Keeping the native menu.");
			}
		}
		catch (Exception ex)
		{
			base.Logger.LogError("[ElmoMainMenu] Failed installing MenuScreen patches: " + ex);
		}
	}

	private void InstallThirdPartyConflictGuards()
	{
		try
		{
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			foreach (Assembly assembly in assemblies)
			{
				if (!(assembly.GetName().Name != "MoxoPixel.MenuOverhaul"))
				{
					MethodInfo methodInfo = assembly.GetType("MoxoPixel.MenuOverhaul.Patches.PlayerProfileViewPatchAdapter")?.GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
					if (methodInfo != null)
					{
						_harmony.Patch(methodInfo, new HarmonyMethod(typeof(Plugin), "SkipMoxoPlayerPreviewWhenBridgeActivePrefix"));
						base.Logger.LogInfo("[ElmoMainMenu] Installed runtime compatibility guard for MoxoPixel.MenuOverhaul.");
					}
					break;
				}
			}
		}
		catch
		{
		}
	}

	private static bool SkipMoxoPlayerPreviewWhenBridgeActivePrefix()
	{
		if (CfgEnableOverhaul != null)
		{
			return !CfgEnableOverhaul.Value;
		}
		return true;
	}

	private void OnScreenChanged(EEftScreenType screen)
	{
		try
		{
			BridgeNavigation.ScreenChanged(screen);
			MatchmakerFlowBridge.ScreenChanged(screen);
			RefreshScreenState();
		}
		catch (Exception ex)
		{
			base.Logger.LogError("[Bridge] Screen handoff failed: " + ex);
		}
	}

	private void OnEnableChanged(object sender, EventArgs args)
	{
		if (!CfgEnableOverhaul.Value)
		{
			BridgeNavigation.Cancel();
			MatchmakerFlowBridge.Cancel();
		}
		if (CfgEnableOverhaul.Value && BridgeNavigation.OwnsMenu(_activeMenuScreen) && _hud == null)
		{
			OnMenuScreenShown(_activeMenuScreen);
		}
		else
		{
			RefreshScreenState();
		}
	}

	private void OnBridgeAaChanged(object sender, EventArgs args)
	{
		try
		{
			_stage?.RefreshAntiAliasingSettings();
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning("[Bridge] Refreshing anti-aliasing failed: " + ex.Message);
		}
	}

	private static void OnMenuScreenShowPostfix(MenuScreen __instance)
	{
		if (!(_instance == null) && !((UnityEngine.Object)(object)__instance == null))
		{
			_instance.OnMenuScreenShown(__instance);
		}
	}

	private void OnMenuScreenShown(MenuScreen menuScreen)
	{
		if (_activeMenuScreen != menuScreen && _lastBridgeActiveState)
		{
			ApplyActiveTransition(bridgeActive: false);
		}
		_activeMenuScreen = menuScreen;
		if (_screens != EftScreenManager.Instance)
		{
			if (_screens != null)
			{
				_screens.OnScreenChanged -= OnScreenChanged;
			}
			_screens = EftScreenManager.Instance;
			_screens.OnScreenChanged += OnScreenChanged;
		}
		if (CachedChineseFont == null)
		{
			TMP_Text tMP_Text = (typeof(MenuScreen).GetField("_playButton", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(menuScreen) as Component)?.GetComponentInChildren<TMP_Text>(includeInactive: true) ?? ((Component)(object)menuScreen).GetComponentInChildren<TMP_Text>(includeInactive: true);
			if (tMP_Text != null && tMP_Text.font != null)
			{
				CachedChineseFont = tMP_Text.font;
			}
		}
		bool inRaidMenu = IsInRaidMenu(menuScreen);
		if (!_menuCallbackObserved)
		{
			_menuCallbackObserved = true;
			base.Logger.LogInfo("[ElmoMainMenu] First menu callback. InRaid=" + inRaidMenu + ", enabled=" + CfgEnableOverhaul.Value);
		}
		if (inRaidMenu || !CfgEnableOverhaul.Value)
		{
			RefreshScreenState();
			return;
		}
		if (_stage == null)
		{
			GameObject gameObject = new GameObject("GFL2_MainMenuStageController");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			_stage = gameObject.AddComponent<BridgeSceneStage>();
			if (!_stage.Initialize(PluginDir, base.Logger))
			{
				UnityEngine.Object.Destroy(gameObject);
				_stage = null;
				return;
			}
		}
		bool created = false;
		if (_hud == null || ((_hud.transform.parent != ((Component)(object)menuScreen).transform) | HudLocaleChanged(_hudEnglish)))
		{
			if (_hud != null)
			{
				_hud.gameObject.SetActive(value: false);
				UnityEngine.Object.Destroy(_hud.gameObject);
			}
			GameObject gameObject2 = new GameObject("ElmoBridgeHudRoot", typeof(RectTransform));
			gameObject2.transform.SetParent(((Component)(object)menuScreen).transform, worldPositionStays: false);
			_hud = gameObject2.AddComponent<SchemeADeckHud>();
			_hudEnglish = ExiliumLanguage.Active;
			_hud.Setup(menuScreen, _stage, _compat, CachedChineseFont);
			created = true;
		}
		RefreshScreenState(created);
	}

	private static bool IsInRaidMenu(MenuScreen menuScreen)
	{
		if ((UnityEngine.Object)(object)menuScreen == null)
		{
			return false;
		}
		try
		{
			bool flag = default(bool);
			int num;
			if (InGameMenu != null)
			{
				object value = InGameMenu.GetValue(menuScreen);
				if (value is bool)
				{
					flag = (bool)value;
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
			if (((uint)num & (flag ? 1u : 0u)) != 0)
			{
				return true;
			}
		}
		catch
		{
		}
		if (Singleton<AbstractGame>.Instantiated)
		{
			return Singleton<AbstractGame>.Instance.InRaid;
		}
		return false;
	}

	private void Update()
	{
		RefreshScreenState();
		if (_lastBridgeActiveState)
		{
			if (HudLocaleChanged(_hudEnglish))
			{
				OnMenuScreenShown(_activeMenuScreen);
			}
			_compat?.CheckMaskedPortrait();
		}
		MatchmakerFlowBridge.Tick();
	}

	private void RefreshScreenState(bool created = false)
	{
		bool flag = CfgEnableOverhaul.Value && _stage != null && _stage.IsLoaded && _hud != null && BridgeNavigation.OwnsMenu(_activeMenuScreen) && !IsInRaidMenu(_activeMenuScreen);
		if (created || flag != _lastBridgeActiveState)
		{
			ApplyActiveTransition(flag);
			if (flag && !_bridgeActivationObserved)
			{
				_bridgeActivationObserved = true;
				base.Logger.LogInfo("[ElmoMainMenu] Command Bridge and HUD active on the main menu.");
			}
			else if (created && !flag)
			{
				base.Logger.LogInfo("[ElmoMainMenu] HUD created, activation pending. Loaded=" + _stage.IsLoaded +
					", owner=" + BridgeNavigation.OwnsMenu(_activeMenuScreen) + ", inRaid=" + IsInRaidMenu(_activeMenuScreen));
			}
		}
		if (!Singleton<GameWorld>.Instantiated || Singleton<GameWorld>.Instance is HideoutGameWorld || !Singleton<AbstractGame>.Instantiated || !Singleton<AbstractGame>.Instance.InRaid)
		{
			_releasedForCurrentRaid = false;
		}
		else if (!_releasedForCurrentRaid && !_lastBridgeActiveState && _stage != null && _stage.IsLoaded)
		{
			_releasedForCurrentRaid = true;
			_stage.ReleaseForRaid();
		}
	}

	private void LateUpdate()
	{
		BridgeFocus.Late();
	}

	private void OnApplicationFocus(bool value)
	{
		BridgeFocus.OnFocus(value);
	}

	private void OnConfirmedQuit()
	{
		try
		{
			_compat?.RetireTeamText(_activeMenuScreen);
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning("[Bridge] Team text shutdown: " + ex.Message);
		}
	}

	private void OnDestroy()
	{
		Application.quitting -= OnConfirmedQuit;
		if (!(_instance != this))
		{
			if (_screens != null)
			{
				_screens.OnScreenChanged -= OnScreenChanged;
			}
			CfgEnableOverhaul.SettingChanged -= OnEnableChanged;
			if (CfgBridgeAntiAliasing != null)
			{
				CfgBridgeAntiAliasing.SettingChanged -= OnBridgeAaChanged;
			}
			if (CfgBridgeHighTierSupersampling != null)
			{
				CfgBridgeHighTierSupersampling.SettingChanged -= OnBridgeAaChanged;
			}
			BridgeNavigation.Cancel();
			MatchmakerFlowBridge.Cancel();
			if (_lastBridgeActiveState)
			{
				ApplyActiveTransition(bridgeActive: false);
			}
			if (_hud != null)
			{
				UnityEngine.Object.Destroy(_hud.gameObject);
			}
			if (_stage != null)
			{
				UnityEngine.Object.Destroy(_stage.gameObject);
			}
			BridgeFocus.Clear();
			_harmony?.UnpatchSelf();
			_instance = null;
		}
	}

	private void ApplyActiveTransition(bool bridgeActive)
	{
		bool num = bridgeActive != _lastBridgeActiveState;
		_lastBridgeActiveState = bridgeActive;
		_compat?.ApplyBridgeActiveState(_activeMenuScreen, bridgeActive);
		Canvas hostUiCanvas = (((UnityEngine.Object)(object)_activeMenuScreen != null) ? ((Component)(object)_activeMenuScreen).GetComponentInParent<Canvas>() : null);
		_stage?.SetStageVisible(bridgeActive, hostUiCanvas);
		if (_hud != null)
		{
			if (_hud.gameObject.activeSelf != bridgeActive)
			{
				_hud.gameObject.SetActive(bridgeActive);
			}
			if (bridgeActive)
			{
				_hud.transform.SetAsFirstSibling();
				_hud.RefreshTelemetryNow();
			}
		}
		if (num)
		{
			ElmoMainMenuApi.NotifyBridgeVisibility(bridgeActive);
		}
	}

	private static bool HudLocaleChanged(bool P_0)
	{
		return P_0 != ExiliumLanguage.Active;
	}
}
