using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed class PluginHost : MonoBehaviour
    {
        public PluginHost(IntPtr ptr) : base(ptr) { }
        internal Plugin Owner;
        private void Start() => Owner?.OnHostStart();
        private void Update() => Owner?.OnHostUpdate();
        private void LateUpdate() => Owner?.OnHostLateUpdate();
        private void OnApplicationFocus(bool value) => Owner?.OnHostApplicationFocus(value);
        private void OnDestroy() => Owner?.OnHostDestroy();
    }

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("local.gfl2.destroyerappearance", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.gfl2.mainmenuoverhaul";
        public const string PluginName = "GFL2 Elmo Bridge Main Menu Overhaul";
        public const string PluginVersion = "2.9.5-rc1";

        internal ManualLogSource Logger => base.Log;
        private PluginHost _host;
        internal static new ManualLogSource Log;
        internal static string PluginDir;
        internal static TMP_FontAsset CachedChineseFont;
        internal static BridgeSceneStage LocalStage => _instance?._stage;
        internal static bool IsBridgeActive => _instance != null && _instance._lastBridgeActiveState;
        // A covered MenuScreen may remain enabled during native controller handoff.
        internal static bool ContactForeground => IsBridgeActive && _instance._hud && _instance._hud.isActiveAndEnabled &&
            BridgeNavigation.OwnsMenu(_instance._activeMenuScreen);
        internal static CommunityModCompatManager Controls => _instance?._compat;
        internal static SchemeADeckHud ActiveHud => IsBridgeActive ? _instance._hud : null;
        private EftScreenManager _screens;

        internal static ConfigEntry<bool> CfgEnableOverhaul;
        internal static ConfigEntry<string> CfgAdjutantChoiceId;
        internal static ConfigEntry<bool> CfgCameraBreathing;
        internal static ConfigEntry<float> CfgProjectionX, CfgProjectionY, CfgProjectionScale;

        private static Plugin _instance;
        private Harmony _harmony;
        private BridgeSceneStage _stage;
        private CommunityModCompatManager _compat;
        private SchemeADeckHud _hud;
        private int _hudLanguage;
        private MenuScreen _activeMenuScreen;
        private bool _lastBridgeActiveState;
        private bool _releasedForCurrentRaid;

        public override void Load()
        {
            ExiliumLanguage.Initialize();
            Il2CppBridge.RegisterTypes();
            _host = AddComponent<PluginHost>();
            _host.Owner = this;
            InitializePlugin(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? BepInEx.Paths.PluginPath);
        }
        private void InitializePlugin(string pluginDir)
        {
            _instance = this;
            Log = Logger;
            PluginDir = pluginDir;

            CfgEnableOverhaul = Config.BindLocalized(
                "01. 主界面总控 (General)",
                "EnableBridgeOverhaul",
                true,
                "启用《逃离塔科夫：追放》艾莫号 3D 舰桥指挥台主界面与全息沙盘出击流程（关闭则即时恢复原版主菜单）");

            CfgAdjutantChoiceId = Config.BindLocalized(
                "02. 舰桥看板与演出 (Bridge Stage)",
                "AdjutantCharacterId",
                "gfl2.groza.cn29186",
                "舰桥值班人形 ID。衣装使用休息室已保存的造型。填 $follow_pmc 则跟随当前主战人形。");

            CfgCameraBreathing = Config.BindLocalized(
                "02. 舰桥看板与演出 (Bridge Stage)",
                "EnableCameraBreathing",
                true,
                "启用二层舰桥主视角微幅呼吸运镜感");

            CfgProjectionScale = Config.BindLocalized("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionScale", 1.19f,
                new ConfigDescription("兵蚁光幕尺寸。光束、文字、背景和点击区一起缩放。",
                    new AcceptableValueRange<float>(1f,1.25f)));
            CfgProjectionX = Config.BindLocalized("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionOffsetX", -10f,
                new ConfigDescription("左侧光幕水平偏移，正值向右。按 1080p 等比缩放。",
                    new AcceptableValueRange<float>(-40f,55f)));
            CfgProjectionY = Config.BindLocalized("02. 舰桥看板与演出 (Bridge Stage)", "ProjectionOffsetY", 16f,
                new ConfigDescription("左侧光幕垂直偏移，正值向上。按 1080p 等比缩放。",
                    new AcceptableValueRange<float>(-36f,24f)));
            CfgEnableOverhaul.SettingChanged += OnEnableChanged;

            _compat = new CommunityModCompatManager(Logger);
            Application.quitting+=OnConfirmedQuit;
            _harmony = new Harmony(PluginGuid);

            InstallMenuPatches();
            try { IconRenderScope.Install(_harmony); }
            catch(Exception ex){Logger.LogWarning("[Bridge] Native icon capture retained: "+ex.Message);}
            try { HideoutRenderScope.Install(_harmony); }
            catch(Exception ex){Logger.LogWarning("[Bridge] Hideout camera context: "+ex.Message);}
            try { BridgeInput.Install(_harmony); }
            catch(Exception e){Logger.LogWarning("[Bridge] Modal input hooks: "+e.Message);}
            InstallThirdPartyConflictGuards();
            try { BridgeFocus.Install(_harmony); }
            catch(Exception ex){Logger.LogWarning("[Bridge] Input manager compatibility: "+ex.Message);}
            try { BridgeOutfits.Install(_harmony); }
            catch(Exception ex){Logger.LogWarning("[Bridge] Keeping the wardrobe's native picker: "+ex.Message);}
            try { BridgeSceneStage.InstallPortrait(_harmony); }
            catch(Exception ex){ Logger.LogWarning("[Bridge] Keeping existing portrait light: "+ex.Message); }
            try { BridgeSceneStage.InstallVisibleOutfits(_harmony); }
            catch(Exception ex) { Logger.LogWarning("[Bridge] Could not bind visible wardrobe variants: "+ex.Message); }
            try { BridgeNavigation.Install(_harmony); }
            catch(Exception ex) { Logger.LogWarning("[Bridge] Inventory tab integration unavailable: "+ex); }
            MatchmakerFlowBridge.InstallPatches(_harmony, Logger);

            Logger.LogInfo($"[ElmoMainMenu] {PluginName} v{PluginVersion} initialized.");
        }

        private void InstallMenuPatches()
        {
            try
            {
                MethodInfo menuShowMi = null;
                foreach (var m in typeof(MenuScreen).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (m.Name != nameof(MenuScreen.Show)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length >= 3)
                    {
                        for (int i = 0; i < ps.Length; i++)
                        {
                            if (ps[i].ParameterType == typeof(Profile)) { menuShowMi = m; break; }
                        }
                    }
                    if (menuShowMi != null) break;
                }
                if (menuShowMi == null)
                    menuShowMi = AccessTools.Method(typeof(MenuScreen), nameof(MenuScreen.Show), new[] { typeof(MenuScreen.MainMenuBaseScreenController) });
                if (menuShowMi != null)
                {
                    var postfix = new HarmonyMethod(typeof(Plugin), nameof(OnMenuScreenShowPostfix))
                    {
                        priority = Priority.Low
                    };
                    _harmony.Patch(menuShowMi, postfix: postfix);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("[ElmoMainMenu] Failed installing MenuScreen patches: " + ex);
            }
        }

        private void InstallThirdPartyConflictGuards()
        {
            try
            {
                // Skip MoxoPixel.MenuOverhaul's duplicate MainMenuPlayerModelView preview loader while the Bridge is enabled.
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name != "MoxoPixel.MenuOverhaul") continue;
                    var patchAdapter = asm.GetType("MoxoPixel.MenuOverhaul.Patches.PlayerProfileViewPatchAdapter");
                    var postfixMi = patchAdapter?.GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (postfixMi != null)
                    {
                        _harmony.Patch(postfixMi, prefix: new HarmonyMethod(typeof(Plugin), nameof(SkipMoxoPlayerPreviewWhenBridgeActivePrefix)));
                        Logger.LogInfo("[ElmoMainMenu] Installed runtime compatibility guard for MoxoPixel.MenuOverhaul.");
                    }
                    break;
                }
            }
            catch { }
        }

        private static bool SkipMoxoPlayerPreviewWhenBridgeActivePrefix()
        {
            return CfgEnableOverhaul == null || !CfgEnableOverhaul.Value;
        }

        private void OnScreenChanged(EEftScreenType screen)
        {
            // A listener on EFT's multicast event must never prevent the
            // next screen or another plugin from receiving the same event.
            try
            {
                BridgePort.Screen(screen);
                BridgeNavigation.ScreenChanged(screen);
                MatchmakerFlowBridge.ScreenChanged(screen);
                RefreshScreenState();
            }
            catch(Exception ex){Logger.LogError("[Bridge] Screen handoff failed: "+ex);}
        }

        private void OnEnableChanged(object sender,EventArgs args)
        {
            if(!CfgEnableOverhaul.Value){BridgePort.Cancel();BridgeNavigation.Cancel();MatchmakerFlowBridge.Cancel();}
            if(CfgEnableOverhaul.Value && BridgeNavigation.OwnsMenu(_activeMenuScreen) && _hud==null)
                OnMenuScreenShown(_activeMenuScreen);
            else RefreshScreenState();
        }

        private static void OnMenuScreenShowPostfix(MenuScreen __instance)
        {
            if (_instance == null || __instance == null) return;
            _instance.OnMenuScreenShown(__instance);
        }

        private void OnMenuScreenShown(MenuScreen menuScreen)
        {
            if (!Il2CppBridge.SameObject(_activeMenuScreen, menuScreen) && _lastBridgeActiveState)
                ApplyActiveTransition(false);
            _activeMenuScreen = menuScreen;
            if (!Il2CppBridge.SameObject(_screens, EftScreenManager.Instance))
            {
                if (_screens != null) _screens.OnScreenChanged -= OnScreenChanged;
                _screens = EftScreenManager.Instance;
                if (_screens != null) _screens.OnScreenChanged += OnScreenChanged;
            }

            if (CachedChineseFont == null)
            {
                Component playBtn = menuScreen._playButton;
                var tmp = playBtn?.GetComponentInChildren<TMP_Text>(true) ?? menuScreen.GetComponentInChildren<TMP_Text>(true);
                if (tmp != null && tmp.font != null)
                    CachedChineseFont = tmp.font;
            }

            if (IsInRaidMenu(menuScreen) || !CfgEnableOverhaul.Value)
            {
                RefreshScreenState();
                return;
            }

            if (_stage == null)
            {
                var hostGo = new GameObject("GFL2_MainMenuStageController");
                UnityEngine.Object.DontDestroyOnLoad(hostGo);
                _stage = hostGo.AddComponent<BridgeSceneStage>();
                if (!_stage.Initialize(PluginDir, Logger))
                {
                    UnityEngine.Object.Destroy(hostGo);
                    _stage = null;
                    return;
                }
            }

            bool created=false;
            if (_hud == null || _hud.transform.parent != menuScreen.transform || _hudLanguage != ExiliumLanguage.Revision)
            {
                if (_hud != null) { _hud.gameObject.SetActive(false); UnityEngine.Object.Destroy(_hud.gameObject); }
                var hudRootGo = new GameObject("ElmoBridgeHudRoot");
                hudRootGo.AddComponent<RectTransform>();
                hudRootGo.transform.SetParent(menuScreen.transform, false);
                _hud = hudRootGo.AddComponent<SchemeADeckHud>();
                _hudLanguage = ExiliumLanguage.Revision;
                _hud.Setup(menuScreen, _stage, _compat, CachedChineseFont);
                created=true;
            }
            // A newly built root may already be covered by another controller.
            RefreshScreenState(created);
        }

        private static bool IsInRaidMenu(MenuScreen menuScreen)
        {
            if (menuScreen == null) return false;
            try
            {
                if (menuScreen._inGameScreenStatus) return true;
            }
            catch { }
            return Comfort.Common.Singleton<AbstractGame>.Instantiated && Comfort.Common.Singleton<AbstractGame>.Instance.InRaid;
        }

        internal void OnHostUpdate() => TickUpdate();
        private void TickUpdate()
        {
            ExiliumLanguage.RefreshSettings();
            // A retained MenuScreen may still be active underneath another
            // controller. Always use the same ownership test as the event path.
            RefreshScreenState();
            if (_lastBridgeActiveState && _hudLanguage != ExiliumLanguage.Revision)
                OnMenuScreenShown(_activeMenuScreen);
            if (_lastBridgeActiveState) _compat?.CheckMaskedPortrait();
            BridgePort.Tick();
            MatchmakerFlowBridge.Tick();
        }

        private void RefreshScreenState(bool created=false)
        {
            bool active=CfgEnableOverhaul.Value && _stage!=null && _stage.IsLoaded && _hud!=null &&
                        BridgeNavigation.OwnsMenu(_activeMenuScreen) && !IsInRaidMenu(_activeMenuScreen);
            if(created || active!=_lastBridgeActiveState)ApplyActiveTransition(active);

            bool inBattleRaid = Comfort.Common.Singleton<GameWorld>.Instantiated &&
                                Comfort.Common.Singleton<GameWorld>.Instance.TryCast<global::HideoutGameWorld>() == null &&
                                Comfort.Common.Singleton<AbstractGame>.Instantiated &&
                                Comfort.Common.Singleton<AbstractGame>.Instance.InRaid;
            if (!inBattleRaid)
            {
                _releasedForCurrentRaid = false;
            }
            else if (!_releasedForCurrentRaid && !_lastBridgeActiveState && _stage != null && _stage.IsLoaded)
            {
                _releasedForCurrentRaid = true;
                _stage.ReleaseForRaid();
            }
        }

        internal void OnHostStart()
        {
            try { BridgeOrbit.Install(_harmony); }
            catch(Exception ex){Logger.LogWarning("[Bridge] Room orbit integration unavailable: "+ex.Message);}
        }
        internal void OnHostLateUpdate() => BridgeFocus.Late();
        internal void OnHostApplicationFocus(bool value) => BridgeFocus.OnFocus(value);
        internal void OnHostDestroy() => ShutdownPlugin();

        private void OnConfirmedQuit()
        {
            try{_compat?.RetireTeamText(_activeMenuScreen);}
            catch(Exception ex){Logger.LogWarning("[Bridge] Team text shutdown: "+ex.Message);}
        }

        private void ShutdownPlugin()
        {
            Application.quitting-=OnConfirmedQuit;
            if(_instance!=this)return;
            if(_screens!=null)_screens.OnScreenChanged-=OnScreenChanged;
            CfgEnableOverhaul.SettingChanged-=OnEnableChanged;
            BridgePort.Cancel();
            BridgeNavigation.Cancel();
            MatchmakerFlowBridge.Cancel();
            if(_lastBridgeActiveState)ApplyActiveTransition(false);
            if(_hud!=null)UnityEngine.Object.Destroy(_hud.gameObject);
            if(_stage!=null)UnityEngine.Object.Destroy(_stage.gameObject);
            BridgeFocus.Clear();
            _harmony?.UnpatchSelf();
            _instance=null;
        }

        private void ApplyActiveTransition(bool bridgeActive)
        {
            bool changed=bridgeActive!=_lastBridgeActiveState;
            _lastBridgeActiveState = bridgeActive;
            _compat?.ApplyBridgeActiveState(_activeMenuScreen,bridgeActive);

            Canvas hostCanvas = _activeMenuScreen != null ? _activeMenuScreen.GetComponentInParent<Canvas>() : null;
            _stage?.SetStageVisible(bridgeActive, hostCanvas);

            if (_hud != null)
            {
                if (_hud.gameObject.activeSelf != bridgeActive)
                    _hud.gameObject.SetActive(bridgeActive);
                if (bridgeActive)
                {
                    _hud.transform.SetAsFirstSibling();
                    _hud.RefreshTelemetryNow();
                }
            }

            if(changed)ElmoMainMenuApi.NotifyBridgeVisibility(bridgeActive);
        }
    }
}
