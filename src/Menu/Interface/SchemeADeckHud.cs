using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using JsonType;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud : MonoBehaviour
    {
        public SchemeADeckHud(IntPtr ptr) : base(ptr) { }
        private const BindingFlags AllFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly HashSet<string> VanillaLocationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bigmap", "factory4_day", "factory4_night", "Woods", "RezervBase",
            "Interchange", "Shoreline", "laboratory", "Lighthouse", "TarkovStreets",
            "Sandbox", "Sandbox_high","Labyrinth","Terminal"
        };

        private const string TplRoubles = "5449016a4bdc2d6f028b456f";
        private const string TplDollars = "5696686a4bdc2da3298b456a";
        private const string TplEuros   = "569668774bdc2da2298b4568";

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

        private MenuScreen _menuScreen;
        private BridgeSceneStage _stage;
        private CommunityModCompatManager _compat;
        private TMP_FontAsset _menuFont;

        private RectTransform _hudRoot;
        private RawImage _stageViewportRawImage;
        private readonly List<RawImage> _frostedBlurViews = new List<RawImage>();
        private CanvasGroup _l1Group;
        private CanvasGroup _holoGroup;
        private GameObject _pureViewHint;
        private bool _pureViewActive;

        // L1 7 Dynamic Telemetry Slots (all fixed modules & hero titles are 2x Retina baked 1:1!)
        private TextMeshProUGUI _commanderRankTmp;
        private TextMeshProUGUI _rubTmp;
        private TextMeshProUGUI _usdTmp;
        private TextMeshProUGUI _eurTmp;
        private TextMeshProUGUI _adjutantBtnTmp;


        // Blade 2 (Wardrobe) pre-baked 0..4 escort readiness state swapper
        // The wardrobe count is a live label in the projection.
        private int _lastWardrobeEscortCount = -1;

        // Deploy Terminal (baked 1:1 idle/hover + dynamic reconnect fallback)
        private HoverSlideState _deployHoverState;
        private GameObject _deployReconnectOverlay;
        private TextMeshProUGUI _directHint;
        private bool _lastReconnectState;

        private readonly List<HoverSlideState> _hoverItems = new List<HoverSlideState>();
        private readonly Dictionary<Button,EMenuType> _hostButtons = new Dictionary<Button,EMenuType>();
        private volatile bool _registryDirty;
        private int _dockRevision=-1;

        // Modals
        private GameObject _modDockModal;
        private RectTransform _modDockListContainer;

        private GameObject _adjutantModal;
        private RectTransform _adjutantListContainer;

        // L1.5 Holo-Map UI refs
        private readonly List<HoloSectorNode> _sectorNodes=new List<HoloSectorNode>();
        private string _selectedLocationId;
        private EDateTime _selectedDateTime=EDateTime.CURR;
        private Button _confirmHolo;
        private TextMeshProUGUI _holoEscortTmp;
        private float _nextTelemetryRefresh;

        private static readonly Color ColPanelDark = new Color(0.035f, 0.055f, 0.082f, 0.90f);
        private static readonly Color ColCardIdle  = new Color(0.065f, 0.095f, 0.135f, 0.93f);
        private static readonly Color ColBorder    = new Color(0.24f, 0.33f, 0.44f, 0.65f);
        private static readonly Color ColOrange    = new Color(0.97f, 0.46f, 0.10f, 1.0f);
        private static readonly Color ColCyan      = new Color(0.24f, 0.82f, 0.98f, 1.0f);
        private static readonly Color ColEmerald   = new Color(0.20f, 0.84f, 0.58f, 1.0f);
        private static readonly Color ColAmber     = new Color(0.98f, 0.75f, 0.18f, 1.0f);

        public void Setup(MenuScreen menuScreen, BridgeSceneStage stage, CommunityModCompatManager compat, TMP_FontAsset font)
        {
            _menuScreen = menuScreen;
            _stage = stage;
            _compat = compat;
            V4SpriteBank.EnsureInitialized(Plugin.PluginDir);
            _menuFont = ExiliumTypography.UiFont(font);

            _hudRoot = GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            StretchFull(_hudRoot);

            BuildUiHierarchy();
            BindHostButtons();
            _stage?.TryBuildRegion();
            RefreshLocationsFromBackend();
            if (_stage != null)
                _stage.OnDisplayTextureChanged += HandleStageDisplayTextureChanged;
            ElmoMainMenuApi.OnRegistryChanged += MarkRegistryDirty;
            RefreshTelemetryNow();
        }

        private void HandleStageDisplayTextureChanged(RenderTexture newRt)
        {
            if (_stageViewportRawImage != null && newRt != null)
                _stageViewportRawImage.texture = newRt;
            SyncFrostedBlurTextures();
        }

        private void BindHostButtons()
        {
            foreach(var b in _hudRoot.GetComponentsInChildren<Button>(true))
            {
                switch(b.name)
                {
                    case "Blade_01_Stash":
                    case "Stash_Gear":
                    case "Stash_Tasks":
                    case "Stash_Skills":
                    case "Blade_02_Wardrobe": _hostButtons[b]=EMenuType.Player;break;
                    case "Blade_03_Hideout": _hostButtons[b]=EMenuType.Hideout;break;
                    case "Blade_04_Traders": _hostButtons[b]=EMenuType.Trade;break;
                    case "Merchant_Flea": _hostButtons[b]=EMenuType.RagFair;break;
                    case "SubChip_Tasks": _hostButtons[b]=EMenuType.Player;break;
                    case "SubChip_Mail": _hostButtons[b]=EMenuType.Chat;break;
                    case "Pill_Season": _hostButtons[b]=EMenuType.Seasons;break;
                    case "Pill_Settings": _hostButtons[b]=EMenuType.Settings;break;
                    case "Pill_Exit": _hostButtons[b]=EMenuType.Exit;break;
                }
            }
        }

        private void SyncHostButtons()
        {
            if(_compat==null || !Plugin.IsBridgeActive)return;
            foreach(var pair in _hostButtons)
            {
                var b=pair.Key;
                if(!b)continue;
                bool available=_compat.CanForwardNative(_menuScreen,pair.Value);
                if(b.interactable==available)continue;
                b.interactable=available;
                var state=b.GetComponent<CanvasGroup>()??b.gameObject.AddComponent<CanvasGroup>();
                // Keep the glass underneath a disabled shortcut opaque enough
                // to separate its text from the moving projector lens.
                bool chip=b.name.StartsWith("SubChip_",StringComparison.Ordinal);
                state.alpha=available?1f:chip?.92f:.42f;
                if(chip && b.targetGraphic)b.targetGraphic.color=available?Color.white:new Color(.58f,.65f,.69f,1f);
            }
        }

        private void SyncFrostedBlurTextures()
        {
            if (_stage == null) return;
            var blurTex = _stage.StageFrostedBlurTexture;
            if (blurTex == null) return;
            for (int i = 0; i < _frostedBlurViews.Count; i++)
            {
                var rv = _frostedBlurViews[i];
                if (rv != null && rv.texture != blurTex)
                    rv.texture = blurTex;
            }
        }

        private void OnDestroy()
        {
            if (_stage != null)
                _stage.OnDisplayTextureChanged -= HandleStageDisplayTextureChanged;
            ElmoMainMenuApi.OnRegistryChanged -= MarkRegistryDirty;
            if(_stage)_stage.ResetSelection();
            ReleaseMusic();
            ReleaseMusicArtwork();
            ReleaseDutyTextures();
        }

        private void BuildUiHierarchy()
        {
            _hoverItems.Clear();
            _frostedBlurViews.Clear();

            // 0a. Solid Opaque Black Shield behind the 3D Stage Viewport
            var blackShieldGo = CreatePanel("StageOpaqueBlackShield", _hudRoot, Color.black);
            blackShieldGo.GetComponent<Image>().raycastTarget = false;
            StretchFull(blackShieldGo.GetComponent<RectTransform>());

            // 0b. Full-Screen 3D Elmo Bridge RenderTexture Backdrop
            var stageBgGo = new GameObject("StageViewportBackdrop");
            var stageBgRt = stageBgGo.AddComponent<RectTransform>();
            _stageViewportRawImage = stageBgGo.AddComponent<RawImage>();
            stageBgGo.transform.SetParent(_hudRoot, false);
            StretchFull(stageBgRt);
            _stage.EnsureStageRenderTexture();
            _stageViewportRawImage.texture = _stage.StageDisplayTexture;
            _stageViewportRawImage.color = Color.white;
            _stageViewportRawImage.raycastTarget = true;
            var hit = stageBgGo.AddComponent<EventTrigger>();
            var click = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
            click.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)(data => { var ped = data?.TryCast<PointerEventData>(); if (ped != null) HandleSceneClick(ped); }));
            hit.triggers.Add(click);
            var wheel=new EventTrigger.Entry{eventID=EventTriggerType.Scroll};
            wheel.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)(data => { var ped = data?.TryCast<PointerEventData>(); if (ped != null) ScrollOnPortrait(ped); }));
            hit.triggers.Add(wheel);

            // 1. L1 Concept V4 1:1 Pixel-Locked Frosted-Glass HUD Group (ZERO LayoutGroups on L1!)
            var l1Go = CreatePanel("L1ConceptV4Group", _hudRoot, Color.clear);
            l1Go.GetComponent<Image>().raycastTarget = false;
            StretchFull(l1Go.GetComponent<RectTransform>());
            _l1Group = l1Go.AddComponent<CanvasGroup>();

            BuildIdentity(l1Go.transform);
            BuildBridgeTools(l1Go.transform);
            var moveGo = new GameObject("Bridge.MovingMenu");
            _receiverFrame = moveGo.AddComponent<RectTransform>();
            _receiverFrame.SetParent(l1Go.transform,false);
            StretchFull(_receiverFrame);
            _receiverFrame.pivot = new Vector2(70f/1920f,1f-203f/1080f);
            BuildProjectionControls(_receiverFrame);

            BuildBottomRightDeployTerminal1To1(l1Go.transform);
            FitInstruments();

            // 2. Stage 2: L1.5 3D Holographic Sandtable Group
            var holoGo = CreatePanel("HoloSandtableGroup", _hudRoot, Color.clear);
            holoGo.GetComponent<Image>().raycastTarget = false;
            StretchFull(holoGo.GetComponent<RectTransform>());
            _holoGroup = holoGo.AddComponent<CanvasGroup>();
            _holoGroup.alpha = 0f;
            _holoGroup.interactable = false;
            _holoGroup.blocksRaycasts = false;

            BuildHoloSandtableOverlay(holoGo.transform);

            // 3. Modals & Pure View Restore Overlay
            BuildModDockModal(_hudRoot);
            BuildMusicModal(_hudRoot);
            BuildAdjutantModal(_hudRoot);
            BuildPureViewRestoreOverlay(_hudRoot);
            BuildPort(_hudRoot);
        }

        // =====================================================================
        // Pixel-Exact 2560x1440 Coordinate & Live Frosted-Glass Module Helpers
        // =====================================================================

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

        /// <summary>
        /// Creates a 1:1 pixel-locked UI plate backed by a stencil-masked live GPU Gaussian frosted-blur view
        /// of the 3D Elmo Command Bridge underneath its translucent smoked-slate glass interior.
        /// </summary>
        private GameObject CreateFrostedPlate2560(
            string name,
            Transform parent,
            float x,
            float yTop,
            float w,
            float h,
            string plateSpriteName,
            string maskSpriteName,
            bool raycastTarget,
            out Image plateImgOut,
            out RawImage blurRawOut,
            out Rect baseUvOut)
        {
            var root = new GameObject(name);
            var rt = root.AddComponent<RectTransform>();
            root.transform.SetParent(parent, false);
            SetPxBox2560(rt, x, yTop, w, h);

            baseUvOut = new Rect(x / 2560f, 1f - (yTop + h) / 1440f, w / 2560f, h / 1440f);
            blurRawOut = null;

            var maskSp = !string.IsNullOrEmpty(maskSpriteName) ? V4SpriteBank.Get(maskSpriteName) : null;
            if (maskSp != null)
            {
                var maskGo = new GameObject("FrostedStencilMask");
                var maskRt = maskGo.AddComponent<RectTransform>();
                var mImg = maskGo.AddComponent<Image>();
                var maskComp = maskGo.AddComponent<UnityEngine.UI.Mask>();
                maskGo.transform.SetParent(root.transform, false);
                StretchFull(maskRt);
                mImg.sprite = maskSp;
                mImg.raycastTarget = false;
                maskComp.showMaskGraphic = false;

                var blurGo = new GameObject("LiveFrostedBlurBackdrop");
                var blurRt = blurGo.AddComponent<RectTransform>();
                blurRawOut = blurGo.AddComponent<RawImage>();
                blurGo.transform.SetParent(maskGo.transform, false);
                StretchFull(blurRt);
                blurRawOut.texture = _stage != null ? _stage.StageFrostedBlurTexture : null;
                blurRawOut.uvRect = baseUvOut;
                blurRawOut.color = Color.white;
                blurRawOut.raycastTarget = false;
                _frostedBlurViews.Add(blurRawOut);
            }

            var plateSp = V4SpriteBank.Get(plateSpriteName);
            var artGo = new GameObject("PlateArt");
            var artRt = artGo.AddComponent<RectTransform>();
            plateImgOut = artGo.AddComponent<Image>();
            artGo.transform.SetParent(root.transform, false);
            StretchFull(artRt);
            plateImgOut.sprite = plateSp;
            plateImgOut.color = plateSp != null ? Color.white : ColPanelDark;
            plateImgOut.raycastTarget = raycastTarget;

            return root;
        }

        // =====================================================================
        // Preserve the existing deployment console and native entry order.
        private void BuildBottomRightDeployTerminal1To1(Transform parent)
        {
            // Exact stereo-overlay locked 2560x1440 bbox: (1830, 1154, 684, 224) — 0.0px aligned to Concept V4!
            var termGo = CreateFrostedPlate2560(
                "V4_BottomRightDeployTerminal", parent,
                1830f, 1154f, 684f, 224f,
                "v4_1to1_deploy_idle.png", "v4_1to1_deploy_mask.png",
                raycastTarget: true, out var plateImg, out var blurRaw, out var baseUv);

            // The old subtitle advertised the sandtable shortcut. Keep the
            // original header and render a live caption on its clean lower plate.
            var plain=V4SpriteBank.Get("v4_1to1_deploy_blank.png");
            if(plain && plateImg.sprite){
                // The upper image has a baked Chinese heading. Keep only its
                // illuminated strip in English and use the blank plate below.
                float cut=ExiliumLanguage.Active?54f/224f:132f/224f;
                plateImg.type=Image.Type.Filled;plateImg.fillMethod=Image.FillMethod.Vertical;
                plateImg.fillOrigin=(int)Image.OriginVertical.Top;plateImg.fillAmount=cut;
                var lower=CreateSpriteImage("ActionPlate",termGo.transform,plain,false).GetComponent<Image>();
                StretchFull(lower.rectTransform);
                lower.raycastTarget=false;lower.type=Image.Type.Filled;lower.fillMethod=Image.FillMethod.Vertical;
                lower.fillOrigin=(int)Image.OriginVertical.Bottom;lower.fillAmount=1f-cut;
                _directHint=CreateModernTmp("DirectHint",termGo.transform,"选择身份　选择地点",18f,TextAlignmentOptions.MidlineLeft);
                _directHint.color=new Color(.684f,.77f,.824f);
                SetPxBoxLocal(_directHint.rectTransform,66,132,288,34,684,224);
                if (ExiliumLanguage.Active)
                {
                    ExiliumLanguage.MenuFace(_directHint);
                    _directHint.enableAutoSizing=true;
                    _directHint.fontSizeMin=16f;
                    _directHint.fontSizeMax=22.5f;
                    // Parenting under the hint also hides the heading on reconnect.
                    var heading=CreateModernTmp("DeployTitleEN",_directHint.transform,"DEPLOY",48f,TextAlignmentOptions.MidlineLeft);
                    SetPxBoxLocal(heading.rectTransform,0,-71,242,66,288,34);
                    heading.enableAutoSizing=true;
                    heading.fontSizeMin=28f;
                    heading.fontSizeMax=48f;
                    heading.characterSpacing=1.5f;
                    heading.fontStyle=ExiliumTypography.Style(heading.font,true);
                    ExiliumLanguage.MenuFace(heading,true);
                }
            }

            var dial=ChartRoot("MapSweep",termGo.transform);
            SetPxBoxLocal(dial,385,48,136,136,684,224);
            var iris=Plate("Scope",dial,136,136);
            var sweep=iris.gameObject.AddComponent<BridgeSweep>();
            sweep.raycastTarget=false;sweep.Sites=_sectorNodes;

            // Optional dynamic overlay shown ONLY during mid-raid crash reconnect (_reconnectAvailable == true)
            _deployReconnectOverlay = new GameObject("ReconnectTextOverlay");
            var recRt = _deployReconnectOverlay.AddComponent<RectTransform>();
            _deployReconnectOverlay.transform.SetParent(termGo.transform, false);
            StretchFull(recRt);

            var rTag = CreateModernTmp("RTag", _deployReconnectOverlay.transform, "<color=#DC8842>"+ExiliumTypography.Emphasis("◆ RAID IN PROGRESS")+"</color>", 13f, TextAlignmentOptions.MidlineLeft);
            SetPxBoxLocal(rTag.rectTransform, 72f, 14f, 210f, 24f, 684f, 224f);
            var rTit = CreateModernTmp("RTit", _deployReconnectOverlay.transform, ExiliumTypography.Emphasis(ExiliumLanguage.Choice("重连战局", "Reconnect")), 42f, TextAlignmentOptions.MidlineLeft);
            SetPxBoxLocal(rTit.rectTransform, 64f, 60f, 270f, 72f, 684f, 224f);
            var rSub = CreateModernTmp("RSub", _deployReconnectOverlay.transform, "检测到进行中行动 · 立即切回", 15.5f, TextAlignmentOptions.MidlineLeft);
            rSub.color = new Color(0.68f, 0.74f, 0.79f, 1f);
            SetPxBoxLocal(rSub.rectTransform, 66f, 134f, 290f, 30f, 684f, 224f);
            _deployReconnectOverlay.SetActive(false);

            var btn = termGo.AddComponent<Button>();
            btn.targetGraphic = plateImg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener((UnityEngine.Events.UnityAction)OnDirectDeploy);

            _deployHoverState = RegisterHoverSlide(
                termGo.GetComponent<RectTransform>(),
                new Vector2(0f, 3f),
                plateImg,
                V4SpriteBank.Get("v4_1to1_deploy_idle.png"),
                V4SpriteBank.Get("v4_1to1_deploy_hover.png"),
                null,
                blurRaw,
                baseUv);
        }

        // =====================================================================
        // Stage 2: L1.5 3D Holographic Sandtable Overlay
        // =====================================================================

        private static string LocalizeLocationTitle(string mongoId, string codeId)
        {
            if (!string.IsNullOrEmpty(mongoId))
            {
                string key1 = mongoId + " Name";
                string val1 = ExiliumTypography.Clean(key1.Localized());
                if (!string.IsNullOrWhiteSpace(val1) && !string.Equals(val1, key1, StringComparison.OrdinalIgnoreCase))
                    return val1.Trim();
            }
            if (!string.IsNullOrEmpty(codeId))
            {
                string key2 = codeId + " Name";
                string val2 = ExiliumTypography.Clean(key2.Localized());
                if (!string.IsNullOrWhiteSpace(val2) && !string.Equals(val2, key2, StringComparison.OrdinalIgnoreCase))
                    return val2.Trim();
            }
            return codeId;
        }

        private static string LocalizeLocationDescription(string mongoId, string codeId)
        {
            if (!string.IsNullOrEmpty(mongoId))
            {
                string key1 = mongoId + " Description";
                string val1 = ExiliumTypography.Clean(key1.Localized());
                if (!string.IsNullOrWhiteSpace(val1) && !string.Equals(val1, key1, StringComparison.OrdinalIgnoreCase))
                    return val1.Trim();
            }
            if (!string.IsNullOrEmpty(codeId))
            {
                string key2 = codeId + " Description";
                string val2 = ExiliumTypography.Clean(key2.Localized());
                if (!string.IsNullOrWhiteSpace(val2) && !string.Equals(val2, key2, StringComparison.OrdinalIgnoreCase))
                    return val2.Trim();
            }
            return "";
        }

        // Icebreaker's own plugin refreshes its location on native Show.
        // Query the same profile predicate for the table without changing
        // quest state or the shared location object.
        private static MethodInfo _iceUnlock;
        private static bool _iceChecked;
        private static bool HasIcebreakerMod()
        {
            if(!_iceChecked){
                _iceChecked=true;
                _iceUnlock=AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a=>a.GetType("Manimal.Icebreaker.IcebreakerMapUnlock",false)).FirstOrDefault(t=>t!=null)
                    ?.GetMethod("IsUnlocked",AllFlags,null,new[]{typeof(Profile)},null);
            }
            return _iceUnlock!=null;
        }
        private static bool CanVisitIcebreaker(Profile profile,LocationSettings.Location location)
        {
            if(!HasIcebreakerMod())return location.Enabled && !location.Locked;
            try{return profile!=null && _iceUnlock.Invoke(null,new object[]{profile}) is bool allowed && allowed;}
            catch(Exception ex){Plugin.Log?.LogWarning("[Bridge] Icebreaker status: "+ex.Message);return false;}
        }

        // Retain only the host for this HUD. Resolve the session and profile afresh
        // after every return from the raid or profile switch.
        private TarkovApplication _telemetryApp;
        private TarkovApplication CurrentApplication()
        {
            if (!_telemetryApp || !_telemetryApp.gameObject.activeInHierarchy)
                _telemetryApp = FindObjectOfType<TarkovApplication>();
            return _telemetryApp;
        }

        private IEnumerable<HoloSectorNode> Locations()
        {
            var session=CurrentApplication()?.GetClientBackEndSession();
            var locations=session?.LocationSettings?.locations;
            if(locations==null || session.Profile==null)yield break;
            _getTime=()=>{ var t=session.GetCurrentLocationTime; return new DateTime(t.Ticks); };
            _nightFactory=null;
            var locValues=new List<LocationSettings.Location>();
            var highLevelMap=new Dictionary<string,LocationSettings.Location>(StringComparer.OrdinalIgnoreCase);
            var highLevelVariants=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Sandbox_high","laboratory_dark"};
            foreach(var kv in locations){
                var v=kv.Value;
                if(v==null)continue;
                locValues.Add(v);
                if(!string.IsNullOrEmpty(v.Id))highLevelMap[v.Id]=v;
                if(!string.IsNullOrEmpty(v.HighLevelLocationId))highLevelVariants.Add(v.HighLevelLocationId);
                if(v.Id=="factory4_night")_nightFactory=v;
            }
            var unlocked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rawUnlocked=session.Profile.UnlockedLocations;
            if(rawUnlocked!=null){
                var uen=rawUnlocked.GetEnumerator();
                while(uen.MoveNext())if(!string.IsNullOrEmpty(uen.Current))unlocked.Add(uen.Current);
            }
            var night=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allowedNight=LocationSettings.Location.NightTimeAllowedLocations;
            if(allowedNight!=null){
                var en=allowedNight.GetEnumerator();
                while(en.MoveNext())if(!string.IsNullOrEmpty(en.Current))night.Add(en.Current);
            }
            int level=session.Profile.Info.Level;
            bool iceMod=HasIcebreakerMod();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var loc in locValues){
                var id=loc?.Id;
                if(string.IsNullOrEmpty(id) || id=="factory4_night" || id=="Sandbox_high" ||
                   id.Equals("Sandbox_start",StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("Tutorial",StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("develop",StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("hideout",StringComparison.OrdinalIgnoreCase))continue;
                if(highLevelVariants.Contains(id))continue;
                bool ice=id.Equals("icebreaker",StringComparison.OrdinalIgnoreCase);
                if((!loc.Enabled && !(ice && iceMod)) || !seen.Add(id))continue;
                bool questLocked=loc.LockedByQuest && !unlocked.Contains(id) &&
                    (string.IsNullOrEmpty(loc._Id) || !unlocked.Contains(loc._Id));
                if(loc.HiddenWhenLockedByQuest && questLocked && !(ice && iceMod))continue;
                bool pmc=id=="Sandbox" || (level>=loc.RequiredPlayerLevelMin && level<=loc.RequiredPlayerLevelMax) ||
                    (!string.IsNullOrEmpty(loc.HighLevelLocationId) && highLevelMap.TryGetValue(loc.HighLevelLocationId,out var hiLoc) &&
                     level>=hiLoc.RequiredPlayerLevelMin && level<=hiLoc.RequiredPlayerLevelMax);
                bool baseLocked=(ice && iceMod)?!CanVisitIcebreaker(session.Profile,loc):(loc.Locked || questLocked);
                bool levelLocked=!pmc && loc.DisabledForScav;
                bool isLocked=baseLocked || levelLocked;
                bool isQuestLocked=questLocked || (ice && iceMod && baseLocked);
                string title=LocalizeLocationTitle(loc._Id,id);
                if(ice && (title==id || title.Equals("Icebreaker",StringComparison.OrdinalIgnoreCase)))title=ExiliumLanguage.Choice("破冰船","Icebreaker");
                bool hasAccessKey=loc.access!=null && ((loc.access.menu_PVP!=null && loc.access.menu_PVP.Count>0) || (loc.access.menu_PVE!=null && loc.access.menu_PVE.Count>0));
                yield return new HoloSectorNode{
                    Id=id,MongoId=loc._Id,LocalizedName=title,Description=LocalizeLocationDescription(loc._Id,id),
                    NormX=loc.RelativeMapPos.x,NormY=loc.RelativeMapPos.y,
                    EscapeTimeLimit=loc.EscapeTimeLimit,MinPlayers=loc.MinPlayers,MaxPlayers=loc.MaxPlayers,
                    Locked=isLocked,QuestLocked=isQuestLocked,LevelLocked=levelLocked && !baseLocked,
                    DisabledForScav=loc.DisabledForScav,HasAccessKeyRequirement=hasAccessKey,
                    HasBosses=loc.BossLocationSpawn?.Length>0,IsModMap=!VanillaLocationIds.Contains(id),
                    TimeChoice=night.Contains(id),PmcAllowed=pmc,MinLevel=loc.RequiredPlayerLevelMin,
                    MaxLevel=loc.RequiredPlayerLevelMax,IsIcebreaker=ice && iceMod
                };
            }
        }

        public void RefreshLocationsFromBackend()
        {
            _sectorNodes.Clear();
            try{_sectorNodes.AddRange(Locations());}
            catch(Exception e){Plugin.Log?.LogWarning("[Bridge] Location registry: "+e);}
            ResetTableChoice();
            RebuildHoloPinButtons();
            SelectHoloLocation(null);
        }

        private void ResetTableChoice()
        {
            _selectedLocationId=null;
            _activePin=null;
            _selectedDateTime=EDateTime.CURR;
            if(_confirmHolo)_confirmHolo.interactable=false;
            _stage?.SyncHoloBeacons(_sectorNodes,null);
        }

        private void BackFromTable()
        {
            ResetTableChoice();
            _stage?.FlyBackToBridge();
        }

        private void ConfirmHoloSectorAndEnterNativeSideSelection()
        {
            if(!_stage || !_stage.IsHoloModeTarget || !Plugin.IsBridgeActive || string.IsNullOrEmpty(_selectedLocationId))return;
            HoloSectorNode current;
            try{current=Locations().FirstOrDefault(n=>n.Id==_selectedLocationId);}
            catch(Exception e){
                Plugin.Log?.LogWarning("[Bridge] Cannot confirm destination: "+e.Message);
                RefreshLocationsFromBackend();return;
            }
            if(current==null || current.Locked){RefreshLocationsFromBackend();return;}
            if(Reconnect())return;
            if(MatchmakerFlowBridge.Open(_menuScreen,current,current.TimeChoice?_selectedDateTime:EDateTime.CURR))
                BackFromTable();
        }

        // =====================================================================
        // Preserve the host API, entry identities and scrollable two-column layout.
        private RectTransform _services,_serviceViewport;
        private Image _serviceTop,_serviceUnder;
        private GridLayoutGroup _serviceLayout;
        private TextMeshProUGUI _noServices;
        private void FitServices()
        {
            // Preserve the machined top and foot. Only the flat list well varies in height.
            int count=0;
            for(int i=0;i<_modDockListContainer.childCount;i++)
                if(_modDockListContainer.GetChild(i).gameObject.activeSelf)count++;
            int rows=Mathf.Clamp((count+1)/2,1,4);
            float less=(4-rows)*74;
            _services.sizeDelta=new Vector2(724,436-less);
            _serviceTop.fillAmount=(404-less)/436f;
            _serviceUnder.rectTransform.anchoredPosition=new Vector2(0,less);
            _serviceViewport.sizeDelta=new Vector2(666,301-less);
            _serviceLayout.constraintCount=count==1?1:2;
            _serviceLayout.cellSize=new Vector2(count==1?657:324,68);
            _noServices.gameObject.SetActive(count==0);
        }
        private static void ServiceChevron(Transform parent)
        {
            var arrow=Surface("Open",parent,BridgeChartGraphic.Form.Arrow,0,0,22,24,LightInk);
            var t=arrow.rectTransform;
            t.anchorMin=t.anchorMax=new Vector2(1,.5f);
            t.pivot=new Vector2(.5f,.5f);t.anchoredPosition=new Vector2(-23,0);
        }
        private void BuildModDockModal(Transform parent)
        {
            _modDockModal=CreatePanel("CommunityModDockModal",parent,new Color(.018f,.045f,.06f,.30f));
            var screen=_modDockModal.GetComponent<RectTransform>();
            StretchFull(screen);
            var panel=_services=ChartRoot("Services",screen);
            panel.anchorMin=panel.anchorMax=panel.pivot=Vector2.one*.5f;
            panel.sizeDelta=new Vector2(724,436);
            _serviceTop=Art(panel,"helm_dock",0,0,724,436);
            _serviceUnder=Art(panel,"helm_dock",0,0,724,436);
            _serviceTop.type=_serviceUnder.type=Image.Type.Filled;
            _serviceTop.fillMethod=_serviceUnder.fillMethod=Image.FillMethod.Vertical;
            _serviceTop.fillOrigin=(int)Image.OriginVertical.Top;
            _serviceUnder.fillOrigin=(int)Image.OriginVertical.Bottom;
            _serviceUnder.fillAmount=32f/436f;
            _noServices=Ink(panel,"Empty","暂无可用的模组入口",32,114,660,68,19,EtchedInk,TextAlignmentOptions.Center);
            Ink(panel,"Title","模组与联机",32,32,334,56,29,CloudInk,TextAlignmentOptions.MidlineLeft,true);
            PlateButton(panel,"Pill_CloseModModal","exit","",633,32,58,55,()=>_modDockModal.SetActive(false));
            var listBox=CreatePanel("ModButtonsList",panel,Color.clear);
            var viewport=_serviceViewport=Box(listBox.GetComponent<RectTransform>(),29,110,666,301);
            listBox.AddComponent<RectMask2D>();
            var scroll=listBox.AddComponent<ScrollRect>();
            scroll.horizontal=false;scroll.vertical=true;scroll.inertia=true;scroll.decelerationRate=.105f;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=76f;scroll.viewport=viewport;
            _modDockListContainer=ChartRoot("Entries",viewport);
            _modDockListContainer.anchorMin=new Vector2(0,1);
            _modDockListContainer.anchorMax=Vector2.one;
            _modDockListContainer.pivot=new Vector2(.5f,1);
            _modDockListContainer.sizeDelta=Vector2.zero;
            scroll.content=_modDockListContainer;
            var grid=_serviceLayout=_modDockListContainer.gameObject.AddComponent<GridLayoutGroup>();
            grid.constraint=GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount=2;
            var fitter=_modDockListContainer.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            grid.padding=new RectOffset(4,4,5,5);
            grid.cellSize=new Vector2(324,68);
            grid.spacing=new Vector2(9,6);
            _modDockModal.SetActive(false);
        }

        private void ToggleModDockModal()
        {
            if (DutyOpen)CloseDuty(false);
            CloseMusicModal();
            bool open = !_modDockModal.activeSelf;
            _modDockModal.SetActive(open);
            if(open)
            {
                _compat.RefreshNow(_menuScreen);
                RefreshModDockList();
                _modDockListContainer.anchoredPosition=Vector2.zero;
            }
        }

        private void AddModAction(string id,string title,Func<string> badge,string fallback,Action action,Sprite pill)
        {
            var item=pill!=null?CreateSpriteImage(id,_modDockListContainer,pill,false):CreatePanel(id,_modDockListContainer,ColCardIdle);
            if(pill==null)AddOutline(item,ColCyan);
            ServiceChevron(item.transform);
            Action onModClick=()=>
            {
                if(!isActiveAndEnabled || !Plugin.IsBridgeActive)return;
                _modDockModal.SetActive(false);
                try {action?.Invoke();}
                catch(Exception ex){Plugin.Log?.LogWarning("[Bridge] Extension "+id+" failed: "+ex.Message);}
            };
            ConfigureScrollListButton(item,item.GetComponent<Image>(),false,onModClick);
            string sub=fallback;
            try {sub=badge?.Invoke()??fallback;}
            catch(Exception ex){Plugin.Log?.LogWarning("[Bridge] Badge "+id+" failed: "+ex.Message);}
            var label=CreateModernTmp("Lbl",item.transform,
                $"{ExiliumTypography.Emphasis(title)}\n<size=78%><color=#92DBEB>{sub}</color></size>",16.2f,TextAlignmentOptions.MidlineLeft);
            StretchFull(label.rectTransform);
            label.rectTransform.offsetMin=new Vector2(19f,4f);label.rectTransform.offsetMax=new Vector2(-42f,-4f);
            label.overflowMode=TextOverflowModes.Ellipsis;
        }

        private void RefreshModDockList()
        {
            _dockRevision=_compat.Revision;
            for (int i = _modDockListContainer.childCount - 1; i >= 0; i--)
            {
                var c = _modDockListContainer.GetChild(i);
                c.gameObject.SetActive(false);
                Destroy(c.gameObject);
            }

            var slatePill=Master("link");
            var emeraldPill=Master("link_on");

            foreach (var entry in _compat.DiscoveredEntries)
            {
                var sp = entry.IsPanelToggle ? emeraldPill : slatePill;
                var item = sp != null
                    ? CreateSpriteImage("ModItem_" + entry.Key, _modDockListContainer, sp, false)
                    : CreatePanel("ModItem_" + entry.Key, _modDockListContainer, ColCardIdle);
                if (sp == null) AddOutline(item, entry.IsPanelToggle ? ColEmerald : ColBorder);
                ServiceChevron(item.transform);

                var captured = entry;
                Action onCapturedClick = () =>
                {
                    if (!captured.IsPanelToggle) _modDockModal.SetActive(false);
                    captured.InvokeAction?.Invoke();
                    if (captured.IsPanelToggle && isActiveAndEnabled) RefreshModDockList();
                };
                ConfigureScrollListButton(item, item.GetComponent<Image>(), entry.IsPanelToggle, onCapturedClick);

                var t = CreateModernTmp("Lbl", item.transform,
                    $"{ExiliumTypography.Emphasis(entry.Label)}\n<size=78%><color=#B3CCD8>{ExiliumLanguage.Display(entry.SourceHint)}</color></size>",
                    16.2f, TextAlignmentOptions.MidlineLeft);
                var trt = t.rectTransform;
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(19f, 4f); trt.offsetMax = new Vector2(-42f, -4f);
                t.overflowMode=TextOverflowModes.Ellipsis;
            }

            // Copy the registries before invoking foreign providers. A mod
            // may unregister an action while its badge is being evaluated.
            foreach(var entry in ElmoMainMenuApi.DeckEntries.ToArray())
                AddModAction("ApiItem_"+entry.Id,entry.Title,entry.SubtitleProvider,entry.CodeTag,entry.OnClick,slatePill);
            foreach(var entry in ElmoMainMenuApi.UtilityEntries.ToArray())
                AddModAction("Utility_"+entry.Id,entry.Label,entry.BadgeProvider,ExiliumLanguage.Display("模组工具"),entry.OnClick,slatePill);

            FitServices();
        }

        private void BuildPureViewRestoreOverlay(Transform parent)
        {
            _pureViewHint = CreatePanel("PureViewOverlay", parent, Color.clear);
            StretchFull(_pureViewHint.GetComponent<RectTransform>());
            _pureViewHint.AddComponent<Button>().onClick.AddListener((UnityEngine.Events.UnityAction)(() => SetPureView(false)));

            var tag=CreateSpriteImage("HintTag",_pureViewHint.transform,Master("hint"),false);
            var rt=tag.GetComponent<RectTransform>();
            rt.anchorMin=rt.anchorMax=new Vector2(.985f,.02f);
            rt.pivot=new Vector2(1f,0);
            rt.sizeDelta=new Vector2(253,43);rt.anchoredPosition=Vector2.zero;
            tag.GetComponent<Image>().raycastTarget=false;
            Art(rt,"view",17,11,21,21);
            Ink(rt,"Caption","点击任意处返回舰桥",47,0,189,43,14.5f,CloudInk);
            _pureViewHint.SetActive(false);
        }

        private void SetPureView(bool pure)
        {
            _pureViewActive = pure;
            _pureViewHint.SetActive(pure);
        }

        // A provider may update its registration from its own callback. Rebuild
        // at a frame boundary, never while its button is being dispatched.
        private void MarkRegistryDirty()=>_registryDirty=true;

        private bool Reconnect()
        {
            if(_menuScreen==null || !_menuScreen._reconnectAvailable)
                return false;
            MatchmakerFlowBridge.Cancel();
            TriggerMenuType(EMenuType.Reconnect);
            return true;
        }

        private void OnDirectDeploy()
        {
            if(!_stage || _stage.IsHoloModeTarget || !Plugin.IsBridgeActive || Reconnect())return;
            ResetTableChoice();
            MatchmakerFlowBridge.Open(_menuScreen);
        }

        private void OnHoloTableClicked()
        {
            if(!_stage || _stage.IsHoloModeTarget || !Plugin.IsBridgeActive || Reconnect())return;
            MatchmakerFlowBridge.Cancel();
            RefreshLocationsFromBackend();
            _stage.FlyToHoloTable();
        }

        private void TriggerMenuType(EMenuType menuType)
        {
            BridgeNavigation.Open(_menuScreen,menuType);
        }

        private void OpenElmoWardrobeDirectly()
        {
            BridgeNavigation.Open(_menuScreen,EMenuType.Player,refit:true);
        }

        private void HandleSceneClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || data.dragging ||
                PortShown || _pureViewActive || _stage == null || _stage.IsHoloModeTarget || _stage.HoloFlightProgress > .01f ||
                (_modDockModal != null && _modDockModal.activeSelf) || MusicModalOpen || (_adjutantModal != null && _adjutantModal.activeSelf)) return;
            var rect = _stageViewportRawImage.rectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.position, data.pressEventCamera, out Vector2 local)) return;
            Vector2 vp = Rect.PointToNormalized(rect.rect, local);
            if(_stage.Performing||(_faceLease&&!_stage.FaceBusy))return;
            if(_stage.StartFace(vp)){SyncFocusLease();return;}
            if(_stage.FaceBusy){_stage.RequestFaceExit();return;}
            if (_stage.HitSandtable(vp)) OnHoloTableClicked();
        }

        private void Update()
        {
            if (_stage == null || !_stage.IsLoaded || _menuScreen == null || !_menuScreen.gameObject.activeInHierarchy)
                return;

            if (_stageViewportRawImage != null && _stage.StageDisplayTexture != null && _stageViewportRawImage.texture != _stage.StageDisplayTexture)
                _stageViewportRawImage.texture = _stage.StageDisplayTexture;
            SyncFrostedBlurTextures();
            SyncFocusLease();
            if(_stage.FaceBusy&&Input.GetMouseButtonDown(1))_stage.RequestFaceExit();

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (EditingDutySearch) { BlurDutySearch();return; }
                if (HasScreenLease) { BackFromModal();return; }
                if (_pureViewActive) { SetPureView(false); return; }
                if (_modDockModal != null && _modDockModal.activeSelf) { _modDockModal.SetActive(false); return; }
                if (MusicModalOpen) { CloseMusicModal(); return; }
                if (DutyOpen) { CloseDuty(false);return; }
                if (_stage.IsHoloModeTarget) { BackFromTable(); return; }
            }

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            float p = _stage.HoloFlightProgress;

            FitInstruments();
            SyncTrack();
            TickDuty(dt);
            if(PortShown)PlacePort(dt);
            FadeFocus(Mathf.Min(dt,.035f));
            float l1Alpha = PortShown || _pureViewActive || DutyOpen ? 0f : FocusVisibility*Mathf.Clamp01(1f - p / 0.42f);
            _l1Group.alpha = l1Alpha;
            bool l1Int = !HasScreenLease && !_pureViewActive && !DutyOpen && !_stage.IsHoloModeTarget && p < 0.15f;
            _l1Group.interactable = l1Int;
            _l1Group.blocksRaycasts = l1Int;

            float holoAlpha = Mathf.Clamp01((p - 0.45f) / 0.50f);
            _holoGroup.alpha = holoAlpha;
            bool holoInt = _stage.IsHoloModeTarget && p > 0.65f;
            _holoGroup.interactable = holoInt;
            _holoGroup.blocksRaycasts = holoInt;
            if(holoAlpha>0f)LayoutProjection(p);

            // Smooth damped hover slide + live frosted-glass refraction UV shift
            float lerpT = 1f - Mathf.Exp(-18f * dt);
            for (int i = 0; i < _hoverItems.Count; i++)
            {
                var h = _hoverItems[i];
                if (h.Target == null) continue;
                Vector2 goal = h.Hovered ? (h.BasePos + h.HoverOffset) : h.BasePos;
                h.Target.anchoredPosition = Vector2.Lerp(h.Target.anchoredPosition, goal, lerpT);
                if (h.FrostedBlurRaw != null && h.Target.parent != _receiverFrame)
                {
                    Vector2 delta = h.Target.anchoredPosition - h.BasePos;
                    Rect uv = h.BaseUvRect;
                    uv.x += delta.x / Mathf.Max(1f,_hudRoot.rect.width);
                    uv.y += delta.y / Mathf.Max(1f,_hudRoot.rect.height);
                    h.FrostedBlurRaw.uvRect = uv;
                }
            }

            if (_registryDirty || Time.unscaledTime >= _nextTelemetryRefresh)
            {
                if(!_stage.RegionReady){
                    _stage.TryBuildRegion();
                    if(_stage.RegionReady)_stage.SyncHoloBeacons(_sectorNodes,_selectedLocationId);
                }
                bool changed=_registryDirty;
                _registryDirty=false;
                _nextTelemetryRefresh = Time.unscaledTime + 0.85f;
                if(_stage.IsHoloModeTarget)UpdateClock();
                _compat.PeriodicScan(_menuScreen);
                if(_modDockModal && _modDockModal.activeSelf && (changed || _dockRevision!=_compat.Revision))
                    RefreshModDockList();
                RefreshTelemetryNow();
            }
        }

        public void RefreshTelemetryNow()
        {
            RefreshMusic();
            SyncHostButtons();
            try
            {
                var app = CurrentApplication();
                var profile = app?.GetClientBackEndSession()?.Profile;
                if (profile != null)
                {
                    int lvl = profile.Info?.Level ?? 1;
                    string nick = ExiliumTypography.Clean(profile.Info?.Nickname ?? "Commander");
                    CountStashCurrencies(profile, out long rub, out long usd, out long eur);
                    if (_commanderRankTmp != null)
                        _commanderRankTmp.text = $"<noparse>{nick}</noparse>";
                    if (_operatorLevel) _operatorLevel.text = $"Lv. {lvl}";
                    ShowBalance(_rubTmp,rub);
                    ShowBalance(_usdTmp,usd);
                    ShowBalance(_eurTmp,eur);
                }
            }
            catch { }

            if (_stage != null)
            {
                RefreshWatch();

                _stage.GetActiveEscortSummary(out int escCnt);
                if (_holoEscortTmp != null)_holoEscortTmp.text = ExiliumLanguage.Display("护航  ") + escCnt + " / 4";

                int clampedEsc = Mathf.Clamp(escCnt, 0, 4);
                if(clampedEsc!=_lastWardrobeEscortCount && _slotReadout){
                    _lastWardrobeEscortCount=clampedEsc;
                    _slotReadout.text=ExiliumLanguage.Display("护航编队　")+clampedEsc+" / 4";
                }
            }

            if (_compat != null) SetMail(_compat.UnreadMailCount);

            try
            {
                bool recon = _menuScreen != null && _menuScreen._reconnectAvailable;
                if (recon != _lastReconnectState && _deployHoverState != null)
                {
                    _lastReconnectState = recon;
                    if (_deployReconnectOverlay != null)
                        _deployReconnectOverlay.SetActive(recon);
                    if(_directHint)_directHint.gameObject.SetActive(!recon);
                    var idleSp = V4SpriteBank.Get(recon ? "v4_1to1_deploy_blank.png" : "v4_1to1_deploy_idle.png");
                    var hoverSp = V4SpriteBank.Get(recon ? "v4_1to1_deploy_blank.png" : "v4_1to1_deploy_hover.png") ?? idleSp;
                    _deployHoverState.IdleSprite = idleSp;
                    _deployHoverState.HoverSprite = hoverSp;
                    if (_deployHoverState.BgImage != null)
                        _deployHoverState.BgImage.sprite = _deployHoverState.Hovered ? hoverSp : idleSp;
                }
            }
            catch { }
        }

        private static void CountStashCurrencies(Profile profile, out long rub, out long usd, out long eur)
        {
            rub = usd = eur = 0;
            var stash = profile?.Inventory?.Stash;
            if (stash == null) return;
            foreach (var item in stash.GetAllItems())
            {
                if (item == null) continue;
                string tpl = item.TemplateId;
                if (tpl == TplRoubles) rub += item.StackObjectsCount;
                else if (tpl == TplDollars) usd += item.StackObjectsCount;
                else if (tpl == TplEuros) eur += item.StackObjectsCount;
            }
        }

        private HoverSlideState RegisterHoverSlide(
            RectTransform target,
            Vector2 hoverOffset,
            Image bgImg,
            Sprite idleSp,
            Sprite hoverSp,
            Image spineImg,
            RawImage frostedRaw,
            Rect baseUv)
        {
            var state = new HoverSlideState
            {
                Target = target,
                BasePos = target.anchoredPosition,
                HoverOffset = hoverOffset,
                BgImage = bgImg,
                IdleSprite = idleSp,
                HoverSprite = hoverSp ?? idleSp,
                SpineImage = spineImg,
                FrostedBlurRaw = frostedRaw,
                BaseUvRect = baseUv,
                Hovered = false
            };
            _hoverItems.Add(state);

            float idleSpineAlpha = spineImg != null ? spineImg.color.a : 0f;
            var trigger = target.gameObject.AddComponent<EventTrigger>();
            var button = target.GetComponent<Button>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            Action<BaseEventData> onEnterSlide = _ =>
            {
                if(button && !button.interactable)return;
                state.Hovered = true;
                if (state.BgImage != null && state.HoverSprite != null)
                    state.BgImage.sprite = state.HoverSprite;
                if (state.SpineImage != null)
                    state.SpineImage.color = Color.white;
            };
            enter.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)onEnterSlide);
            trigger.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            Action<BaseEventData> onExitSlide = _ =>
            {
                state.Hovered = false;
                if (state.BgImage != null && state.IdleSprite != null)
                    state.BgImage.sprite = state.IdleSprite;
                if (state.SpineImage != null)
                    state.SpineImage.color = new Color(1f, 1f, 1f, idleSpineAlpha);
            };
            exit.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)onExitSlide);
            trigger.triggers.Add(exit);
            return state;
        }

        private static void AddScaleAndColorHover(GameObject go, Image img, Color idleCol, Color hoverCol, float hoverScale)
        {
            var trigger = go.AddComponent<EventTrigger>();
            var rt = go.GetComponent<RectTransform>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            Action<BaseEventData> onEnterScale = _ =>
            {
                if (img != null) img.color = hoverCol;
                if (rt != null) rt.localScale = new Vector3(hoverScale, hoverScale, 1f);
            };
            enter.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)onEnterScale);
            trigger.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            Action<BaseEventData> onExitScale = _ =>
            {
                if (img != null) img.color = idleCol;
                if (rt != null) rt.localScale = Vector3.one;
            };
            exit.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)onExitScale);
            trigger.triggers.Add(exit);
        }

        private static GameObject CreateSpriteImage(string name, Transform parent, Sprite sprite, bool sliced)
        {
            var go = new GameObject(name);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            go.transform.SetParent(parent, false);
            img.sprite = sprite;
            img.color = sprite != null ? Color.white : ColPanelDark;
            img.type = (sliced && sprite != null) ? Image.Type.Sliced : Image.Type.Simple;
            return go;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color bgColor)
        {
            var go = new GameObject(name);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            go.transform.SetParent(parent, false);
            img.color = bgColor;
            return go;
        }

        private TextMeshProUGUI CreateModernTmp(string name, Transform parent, string text, float size, TextAlignmentOptions align)
        {
            var tmp = CreateTmp(name, parent, text, size, align);
            tmp.color = new Color(0.95f, 0.98f, 1.0f, 1.0f);
            tmp.enableWordWrapping = false;
            return tmp;
        }

        private TextMeshProUGUI CreateTmp(string name, Transform parent, string text, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name);
            go.AddComponent<RectTransform>();
            var tmp = go.AddComponent<TextMeshProUGUI>();
            go.transform.SetParent(parent, false);
            if (_menuFont) tmp.font = _menuFont;
            tmp.text = ExiliumTypography.Display(text);
            tmp.fontSize = size;
            tmp.color = Color.white;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            return tmp;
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
            var eGo = new GameObject(name);
            var rt = eGo.AddComponent<RectTransform>();
            var img = eGo.AddComponent<Image>();
            var le = eGo.AddComponent<LayoutElement>();
            eGo.transform.SetParent(parent, false);
            le.ignoreLayout = true;
            img.color = col;
            img.raycastTarget = false;
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.pivot = pivot;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
        }

        private static void AddHoverTint(GameObject go, Color idle, Color hover)
        {
            var trigger = go.AddComponent<EventTrigger>();
            var img = go.GetComponent<Image>();
            if (img == null) return;

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)(_ => { if (img != null) img.color = hover; }));
            trigger.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener((UnityEngine.Events.UnityAction<BaseEventData>)(_ => { if (img != null) img.color = idle; }));
            trigger.triggers.Add(exit);
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
