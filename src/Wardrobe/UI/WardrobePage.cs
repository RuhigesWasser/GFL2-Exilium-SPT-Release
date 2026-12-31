using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        // Read-only managed interface shared with the bridge. Preserve physical seat numbers:
        // a standby member, a vacancy or an MCS seat leaves a hole, never a replacement.
        [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
        internal string[] GetRequestedEscortIds501()
        {
            var ids = new string[WardrobeAssignments.EscortSeats];
            if (echelon == null || Assignments == null || Catalog == null ||
                !EchelonSettings.Current.MasterEnabled || EchelonRaidManager.IsRemoteFikaClient())
                return ids;
            var profile = WardrobeUI.Current?.CurrentPmcProfile ?? CurrentProfile();
            foreach (var slot in echelon.BuildRequestedSlotsForProfile(profile?.Id))
                if (slot.seat >= 1 && slot.seat <= ids.Length)
                    ids[slot.seat - 1] = slot.dollId;
            return ids;
        }
    }

    // Girls' Frontline 2: Exilium ("艾莫号整备室 · 休息室 · 云机房") v0.27.0 Lossless Half-Screen Viewport
    // Fixed logical design frame: 1208 × 882 (Gantry 1208×82 + Stage 1208×800), right-aligned beside EFT's live 3D PlayerModelView.
    internal sealed partial class WardrobePage : IDisposable
    {
        internal const float LogicW = 1208f;
        internal const float LogicH = 882f;
        internal const float GantryH = 82f;
        internal const float StageH = 800f;

        internal enum RefitScreen
        {
            L1_Friendly,
            L1_Hostile,
            L2_CharPicker,
            L2_Signature,
            L2_DollHub,
            L2_EnemyVoice,
            L3_EnemyMimicry,
            L2_Growth
        }

        internal enum DollHubTab
        {
            Outfit = 1,
            Archive = 2,
            Gift = 3,
            Pack = 4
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

        private readonly DestroyerAppearance plugin;
        private readonly RectTransform host, page;
        private readonly Font font;
        private readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly HashSet<string> pinnedThemeKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> age = new Dictionary<string, int>(StringComparer.Ordinal);

        // Persistent hierarchy nodes (#ui-frame = stage, #top-gantry = bridgeHost, #stage-body = bodyHost)
        private RectTransform stage, bridgeHost, bodyHost, screenPaneHost, activeScreenPane, outgoingScreenPane;
        private RectTransform favorRibbonHost, modalHost, toastHost;
        private CanvasGroup activePaneGroup, outgoingPaneGroup;
        private float paneAnimElapsed = 99f;
        private float paneIncomingDirX;
        private float paneIncomingDirY;

        // Persistent Top Gantry elements (NEVER destroyed across screen switches)
        private RawImage gantryFriendlyRaw;
        private RawImage gantryHostileRaw;
        private float gantryHostileAlpha;
        private Gfl2HexSwitchGraphic gantryHexGraphic;
        private bool gantryHexHovered;
        private RectTransform gantryTooltipBox;
        private CanvasGroup gantryTooltipGroup;
        private Image gantryTooltipAccent;
        private Text gantryTooltipLabel;

        // Persistent Gantry Sockets (sock1: 862,16,119,43 | sock2: 1006,16,161.5,43)
        private RectTransform gantrySock1Box, gantrySock2Box;
        private Image gantrySock1Highlight, gantrySock2Highlight;
        private CanvasGroup gantrySock1ContentGroup, gantrySock2ContentGroup;
        private Image gantrySock1Dot, gantrySock2Dot;
        private Text gantrySock1Text, gantrySock2Text;
        private string lastSock1Signature = "", lastSock2Signature = "";
        private float sock1SwapTimer = 1f, sock2SwapTimer = 1f;

        // Persistent Stage Backdrops (0 = elmo, 1 = lounge, 2 = hostile)
        private RawImage backdropElmoRaw, backdropLoungeRaw, backdropHostileRaw;
        private float backdropElmoAlpha = 0.44f, backdropLoungeAlpha, backdropHostileAlpha;

        // Async background PNG byte pre-reader so Texture2D.LoadImage never stalls on disk I/O!
        private static readonly ConcurrentDictionary<string, byte[]> asyncPngBytes = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        private static readonly object asyncPngGate = new object();
        private static int asyncPngEpoch;
        private static readonly ConcurrentDictionary<string, byte> asyncPngInFlight = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

        // Scroll containers
        private LockerList boardScroll, pickerSquadScroll, pickerGridScroll, mimicryAvatarScroll;
        private float width = LogicW, height = LogicH, uiScale = 1f;
        private Vector2 lastBounds;
        private int clock;

        // Navigation state
        private RefitScreen screenState = RefitScreen.L1_Friendly;
        private RefitScreen hubReturnScreen = RefitScreen.L1_Friendly;
        private DollHubTab hubTab = DollHubTab.Outfit;

        // Enemy L1 state
        private int selectedEnemyCategory;

        // Active target slot ("self", "self.scav", "escort.1..4", "player.remote", "role.*")
        private string activeSlotKey = SelfKey;
        // The same outfit can be previewed in both the PMC and an escort seat.
        internal bool IsCommanderPreview => activeSlotKey == SelfKey && !IsHostileScreen(screenState);
        internal bool IsEscortPreview => activeSlotKey is "escort.1" or "escort.2" or "escort.3" or "escort.4";
        private WardrobeChoice loungeChoice;
        private WardrobeChoice committedHubChoice;
        private string selectedSquadFilter = "all";

        // Gift Workshop state (0 = ALL, 1..5 = Tier 1..5)
        private int selectedGiftTierFilter;
        private bool asyncGiftIconDirty;

        // Modals & Overlays
        private bool growthGuideOpen;
        private Action pendingUnsavedDiscardAction;
        private CanvasGroup activeModalCanvasGroup;
        private RectTransform activeModalDialogRect;
        private float modalAnimElapsed = 99f;

        // Dorm Favorability Light-Ribbon Toast state (`v3_dorm_favor_ribbon`)
        private string favorRibbonDollId = "";
        private int favorRibbonDeltaXp;
        private bool favorRibbonIsFav;
        private bool favorRibbonLeveledUp;
        private int favorRibbonLevel = 1;
        private float favorRibbonStartTime = -999f;
        private float favorRibbonUntil = -999f;

        // The central annunciator never obscures a control, even during a screen change.
        private readonly List<SystemToastItem> systemToasts = new List<SystemToastItem>(6);

        internal WardrobePage(DestroyerAppearance owner, RectTransform parent)
        {
            plugin = owner;
            host = parent;
            font = WardrobeTypeface.Regular;

            EchelonSettings.EnsureLoaded();
            RefitV3MetaStore.EnsureLoaded(plugin.Catalog.Root);
            RefitV3MetaStore.OnAnyGiftIconReady += MarkGiftIconsDirty;

            InitV5FontsAndAudio();

            loungeChoice = plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;
            committedHubChoice = loungeChoice;
            page = Box(host, "GFL2 Elmo Refitting Room v5.3", 0, 0, 0, 0);
            Stretch(page);
            Tick();
        }

        private void MarkGiftIconsDirty()
        {
            asyncGiftIconDirty = true;
        }

        private int languageRevision;

        internal void Tick()
        {
            if (page == null || host == null) return;
            var bounds = host.rect.size;
            if (bounds.x < 4f || bounds.y < 4f) return;

            if (stage == null || languageRevision != ExiliumLanguage.Revision)
            {
                languageRevision = ExiliumLanguage.Revision;
                lastBounds = bounds;
                Build(bounds);
                return;
            }
            if ((lastBounds - bounds).sqrMagnitude > 0.5f)
            {
                lastBounds = bounds;
                UpdateStageViewportTransform(bounds);
            }

            if (EchelonSettings.PollBuilds())
            {
                RenderCurrentScreen(keepScroll: true);
            }
            PollDollPackAsync();
            PollGrowthDesk();
            if (asyncGiftIconDirty)
            {
                asyncGiftIconDirty = false;
                if (screenState == RefitScreen.L2_DollHub && hubTab == DollHubTab.Gift)
                    RebuildGiftGridOnly(keepScroll: true);
                else if (screenState == RefitScreen.L2_DollHub && hubTab == DollHubTab.Pack)
                    RebuildDollPackSubpageContent(keepScroll: true);
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0005f, 0.05f);
            TickDollSearch();
            FlushPendingSignatureOpen();
            TickVoiceAudition();
            TickCoreAnimations(dt);
            TickV5GlobalChoreography(dt);
            TickFriendlyL1Animations(dt);
            TickSignatureViews();
            TickLoungeHubAnimations(dt);
            TickHostileCloudAnimations(dt);
            TickSystemToasts(dt);

            if (favorRibbonHost != null && favorRibbonHost.gameObject.activeSelf && Time.unscaledTime >= favorRibbonUntil)
            {
                favorRibbonDollId = "";
                RenderFavorRibbon();
            }
        }

        internal void LateTick()
        {
            if (page == null || host == null || stage == null) return;
            LateTickSignatureViews();
        }

        private void UpdateStageViewportTransform(Vector2 bounds)
        {
            if (stage == null) return;
            uiScale = Mathf.Clamp(Mathf.Min(bounds.x / LogicW, bounds.y / LogicH), 0.35f, 2.5f);
            width = LogicW;
            height = LogicH;
            float scaledW = LogicW * uiScale;
            float scaledH = LogicH * uiScale;
            // Right-align inside host so EFT's left-side rotatable 3D PlayerModelView always enjoys maximum breathing room
            float posX = Mathf.Max(0f, bounds.x - scaledW - Mathf.Min(12f, Mathf.Max(0f, bounds.x - scaledW)));
            float posY = Mathf.Max(0f, (bounds.y - scaledH) * 0.5f);
            stage.anchoredPosition = new Vector2(Mathf.Round(posX), -Mathf.Round(posY));
            stage.sizeDelta = new Vector2(LogicW, LogicH);
            stage.localScale = new Vector3(uiScale, uiScale, 1f);
        }

        private void Build(Vector2 bounds)
        {
            Clear(page);
            systemToasts.Clear();
            ResetScreenCachedRefs();

            width = LogicW;
            height = LogicH;
            stage = Box(page, "ElmoUIFrame_1208x882", 0, 0, LogicW, LogicH);
            UpdateStageViewportTransform(bounds);

            // Isolate Wardrobe UI inside its own nested uGUI sub-Canvas so animations NEVER dirty EFT's root InventoryScreen Canvas!
            var subCanvas = stage.gameObject.AddComponent<Canvas>();
            subCanvas.overrideSorting = false;
            subCanvas.pixelPerfect = false;
            stage.gameObject.AddComponent<GraphicRaycaster>();

            stage.gameObject.AddComponent<RectMask2D>();
            var bg = stage.gameObject.AddComponent<Image>();
            bg.color = C(8, 10, 15);
            bg.raycastTarget = true;

            // 1. Stage Body (#stage-body: 1208 × 800 at y = 82)
            bodyHost = Box(stage, "StageBody_1208x800", 0, GantryH, LogicW, StageH);
            bodyHost.gameObject.AddComponent<RectMask2D>();
            BuildPersistentStageBackdrops(bodyHost);

            screenPaneHost = Box(bodyHost, "ScreenPaneHost", 0, 0, LogicW, StageH);
            BuildRealmScanOverlay(bodyHost);

            // 2. Persistent Top Gantry (#top-gantry: 1208 × 82 at y = 0 — rendered above stage body for crisp drop shadow/tooltip)
            bridgeHost = Box(stage, "PersistentTopGantry_1208x82", 0, 0, LogicW, GantryH);
            BuildPersistentTopGantry();

            // 3. Overlays: Dorm Favorability Ribbon, Modal Host, Top-Right Queued Countdown Toasts
            favorRibbonHost = Box(stage, "DormFavorRibbonHost", 0, GantryH, LogicW, StageH);
            favorRibbonHost.gameObject.SetActive(false);

            modalHost = Box(stage, "ModalOverlayHost", 0, 0, LogicW, LogicH);
            modalHost.gameObject.SetActive(false);

            toastHost = Box(stage, "SystemToastHost", 427f, 10f, 356f, 54f);

            bool hostileInit = IsHostileScreen(screenState);
            gantryHostileAlpha = hostileInit ? 1f : 0f;
            backdropElmoAlpha = screenState == RefitScreen.L2_CharPicker ? 0.24f : 0.44f;
            backdropLoungeAlpha = screenState == RefitScreen.L2_DollHub ? 1f : 0f;
            backdropHostileAlpha = hostileInit ? 1f : 0f;
            SyncPersistentBackdropAlphas();

            RenderCurrentScreen(keepScroll: false, animatePane: false);
        }

        internal void OnSuspended()
        {
            if (screenState == RefitScreen.L1_Friendly) activeSlotKey = SelfKey;
            ReleaseSignatureViews();
            CancelFrontPopup();
            plugin.PreviewSignature(null, null);
            plugin.EndSignaturePreview();
            StopVoiceAudition();
            try { plugin.PreviewWardrobeChoice(null); } catch { }
        }

        internal void OnRemounted()
        {
            frameOpenElapsed = 0f;
            ElmoV5SfxEngine.Play(ElmoSfx.HangarOpen, 0.72f);
            if (stage != null)
            {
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
                else if (IsEscortPreview && loungeChoice != null && screenState == RefitScreen.L2_CharPicker)
                {
                    if (!TryPickerPreview(loungeChoice))
                    {
                        loungeChoice = null;
                        SyncPickerCardSelectionVisualsV5();
                        RefreshTopGantryState();
                    }
                }
                else if (IsEscortPreview && loungeChoice != null &&
                         (screenState == RefitScreen.L2_DollHub || screenState == RefitScreen.L2_Growth))
                {
                    // Suspension cleared the preview. Do not animate the PMC in place of the escort.
                    try { plugin.PreviewWardrobeChoice(loungeChoice.Id); }
                    catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Refit preview: " + e.Message); }
                }
                else if (screenState == RefitScreen.L1_Friendly)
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
            return s == RefitScreen.L1_Hostile || s == RefitScreen.L2_EnemyVoice || s == RefitScreen.L3_EnemyMimicry;
        }

        // ===================== PERSISTED STAGE BACKDROPS =====================
        private void BuildPersistentStageBackdrops(RectTransform parent)
        {
            var bgRoot = Box(parent, "StageBackdrops", 0, 0, LogicW, StageH);
            backdropElmoRaw = V4Raw(bgRoot, "BackdropElmo", 0, 0, LogicW, StageH, "stage_backdrop_elmo", new Color(1f, 1f, 1f, 0.44f));
            backdropLoungeRaw = V4Raw(bgRoot, "BackdropLounge", 0, 0, LogicW, StageH, "stage_backdrop_lounge", new Color(1f, 1f, 1f, 0f));
            backdropHostileRaw = V4Raw(bgRoot, "BackdropHostile", 0, 0, LogicW, StageH, "stage_backdrop_hostile", new Color(1f, 1f, 1f, 0f));

            // Full-stage `.hangar-atmosphere-veil` from approved elmo_v5_refit_suite.html (rgba(7,10,15,0.50) -> 0.30 -> 0.86)
            var atmoVeil = Box(bgRoot, "HangarAtmosphereVeil", 0, 0, LogicW, StageH).gameObject.AddComponent<Gfl2VignetteGraphic>();
            atmoVeil.SetStops(
                new Color(0.027f, 0.039f, 0.059f, 0.50f),
                new Color(0.027f, 0.039f, 0.059f, 0.28f),
                new Color(0.024f, 0.035f, 0.055f, 0.84f),
                0.42f);
        }

        private void SyncPersistentBackdropAlphas()
        {
            if (gantryHostileRaw != null)
                gantryHostileRaw.color = new Color(1f, 1f, 1f, gantryHostileAlpha);
            if (backdropElmoRaw != null)
                backdropElmoRaw.color = new Color(1f, 1f, 1f, backdropElmoAlpha);
            if (backdropLoungeRaw != null)
                backdropLoungeRaw.color = new Color(1f, 1f, 1f, backdropLoungeAlpha * 0.78f);
            if (backdropHostileRaw != null)
                backdropHostileRaw.color = new Color(1f, 1f, 1f, backdropHostileAlpha * 0.88f);
        }

        // ===================== PERSISTENT TOP GANTRY (1208 × 82, 2x Retina 2416×164) =====================
        private void BuildPersistentTopGantry()
        {
            Clear(bridgeHost);
            lastSock1Signature = "";
            lastSock2Signature = "";

            Image(bridgeHost, "GantryBacking", 0, 0, LogicW, GantryH, C(11, 13, 18));
            gantryFriendlyRaw = V4Raw(bridgeHost, "GantryFriendly2x", 0, 0, LogicW, GantryH, "gantry_friendly_2416x164", Color.white);
            gantryHostileRaw = V4Raw(bridgeHost, "GantryHostile2x", 0, 0, LogicW, GantryH, "gantry_hostile_2416x164", new Color(1f, 1f, 1f, 0f));

            BuildRoomIdentification();

            // Left Hexagonal Faction Switch Hotspot (x=35, y=18.5, w=364.5, h=37.5)
            var hexBox = Box(bridgeHost, "GantryHexSwitch", 35f, 18.5f, 364.5f, 37.5f);
            gantryHexGraphic = hexBox.gameObject.AddComponent<Gfl2HexSwitchGraphic>();
            gantryHexGraphic.raycastTarget = true;
            gantryHexGraphic.SetVisual(Color.clear, new Color(1f, 1f, 1f, 0.06f), 1.3f);

            var hexBtn = hexBox.gameObject.AddComponent<LockerButton>();
            hexBtn.targetGraphic = gantryHexGraphic;
            Style(hexBtn, Color.white, false);
            hexBtn.onClick.AddListener(OnGantryHexSwitchClicked);

            var hexHover = hexBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hexHover.OnEnter = () => { gantryHexHovered = true; RefreshGantryHexHoverVisual(); };
            hexHover.OnExit = () => { gantryHexHovered = false; RefreshGantryHexHoverVisual(); };

            // Floating Tooltip (#gantry-switch-tooltip at x=35, y=62)
            gantryTooltipBox = Chamfer(bridgeHost, "GantrySwitchTooltip", 35f, 61f, 308f, 24f,
                C(18, 22, 31, 244), C(11, 14, 20, 248), BorderBright, 5f, 4f, 1f).rectTransform;
            gantryTooltipGroup = gantryTooltipBox.gameObject.AddComponent<CanvasGroup>();
            gantryTooltipGroup.alpha = 0f;
            gantryTooltipGroup.blocksRaycasts = false;
            gantryTooltipGroup.interactable = false;
            gantryTooltipAccent = Image(gantryTooltipBox, "AccentPip", 0, 3f, 3f, 18f, Red);
            gantryTooltipLabel = Label(gantryTooltipBox, "TipTxt", "", 10f, 0, 292f, 24f, 11, Ink, TextAnchor.MiddleLeft, true);


            // Right Socket 1 (left: 862px, top: 16px, width: 119px, height: 43px)
            BuildGantrySocket(bridgeHost, "GantrySock1", 862f, 16f, 119f, 43f,
                out gantrySock1Box, out gantrySock1Highlight, out gantrySock1ContentGroup, out gantrySock1Dot, out gantrySock1Text,
                OnGantrySocket1Clicked);

            // Right Socket 2 (left: 1006px, top: 16px, width: 161.5px, height: 43px)
            BuildGantrySocket(bridgeHost, "GantrySock2", 1006f, 16f, 161.5f, 43f,
                out gantrySock2Box, out gantrySock2Highlight, out gantrySock2ContentGroup, out gantrySock2Dot, out gantrySock2Text,
                OnGantrySocket2Clicked);
        }

        private void BuildGantrySocket(
            RectTransform parent, string name, float x, float y, float w, float h,
            out RectTransform sockBox, out Image sockHighlight, out CanvasGroup contentGroup,
            out Image dotImg, out Text labelTxt, Action onClick)
        {
            sockBox = Box(parent, name, x, y, w, h);
            var hitImg = sockBox.gameObject.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0.002f);
            hitImg.raycastTarget = true;

            // Subtle inner glow rim inside the recessed socket well (y=8..35 inside 43px container => global y=24..51)
            var hl = Box(sockBox, "WellGlow", 2f, 7f, w - 4f, 28f).gameObject.AddComponent<Image>();
            hl.color = Color.clear;
            hl.raycastTarget = false;
            sockHighlight = hl;

            var content = Box(sockBox, "Content", 0, 6f, w, 30f);
            contentGroup = content.gameObject.AddComponent<CanvasGroup>();
            contentGroup.blocksRaycasts = false;

            dotImg = Image(content, "StatusDot", 12f, 11.5f, 7f, 7f, Green);
            dotImg.gameObject.SetActive(false);

            labelTxt = Label(content, "SockLabel", "", 4f, 0, w - 8f, 30f, 12, Ink, TextAnchor.MiddleCenter, true);
            labelTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddCrispShadow(labelTxt, new Color(0f, 0f, 0f, 0.92f), 1f, -1f);

            var btn = sockBox.gameObject.AddComponent<LockerButton>();
            btn.targetGraphic = hitImg;
            Style(btn, Color.white, false);
            btn.onClick.AddListener(() => onClick());

            var capHl = hl;
            var hov = sockBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hov.OnEnter = () =>
            {
                bool hostile = IsHostileScreen(screenState);
                Color baseCol = hostile ? new Color(0.95f, 0.28f, 0.38f, 0.16f) : new Color(0.96f, 0.52f, 0.18f, 0.16f);
                if (capHl != null && capHl.color.a < 0.15f) capHl.color = baseCol;
            };
            hov.OnExit = () => RefreshTopGantryState();
        }

        private void RefreshGantryHexHoverVisual()
        {
            if (gantryHexGraphic == null) return;
            bool currentlyHostile = IsHostileScreen(screenState);
            // Tooltip previews the TARGET faction we will switch to on click!
            if (gantryHexHovered)
            {
                Color stroke = currentlyHostile ? C(251, 146, 60, 235) : C(251, 113, 133, 235);
                Color fill = currentlyHostile ? new Color(0.98f, 0.56f, 0.20f, 0.11f) : new Color(0.96f, 0.26f, 0.36f, 0.12f);
                gantryHexGraphic.SetVisual(fill, stroke, 1.6f);
                if (gantryTooltipAccent != null) gantryTooltipAccent.color = currentlyHostile ? AccentBright : Red;
                if (gantryTooltipLabel != null)
                {
                    gantryTooltipLabel.text = ExiliumLanguage.Display(currentlyHostile
                        ? "✦ 点击切换回【艾莫号整备室 - 外勤小队】"
                        : "✦ 点击切换至【艾莫号云机房 - 敌人档案】");
                    gantryTooltipLabel.color = currentlyHostile ? C(255, 232, 210) : C(255, 220, 226);
                }
            }
            else
            {
                gantryHexGraphic.SetVisual(Color.clear, new Color(1f, 1f, 1f, 0.05f), 1.2f);
            }
        }

        private void OnGantryHexSwitchClicked()
        {
            if (screenState == RefitScreen.L2_Growth && GrowthLocked()) return;
            bool currentlyHostile = IsHostileScreen(screenState);
            GuardLeaveCurrentScreen(() =>
            {
                TriggerRealmSwitchScanVfx(toHostile: !currentlyHostile);
                if (currentlyHostile)
                {
                    ReturnToFriendlyL1();
                    EnqueueSystemToast("阵营切换", "已切回【艾莫号整备室 · 外勤小队】", "", "accent");
                }
                else
                {
                    OpenHostileL1Screen();
                    EnqueueSystemToast("云机房接入", "已切入【艾莫号云机房 · 敌人档案】", "可按阵营检阅 68 类敌方作战编组", "hostile");
                }
            });
        }

        // ===================== 7-SCREEN GANTRY SOCKET TRUTH TABLE =====================
        internal void RefreshTopGantryState()
        {
            if (bridgeHost == null || gantrySock1Text == null || gantrySock2Text == null) return;
            SetRoomIdentification();
            RefreshGantryHexHoverVisual();

            string s1Text = "";
            Color s1Color = C(228, 234, 244);
            Color? s1Dot = null;
            Color s1Glow = Color.clear;

            string s2Text = "";
            Color s2Color = Ink;
            Color? s2Dot = null;
            Color s2Glow = Color.clear;

            switch (screenState)
            {
                case RefitScreen.L1_Friendly:
                {
                    string rawRemote = plugin.Assignments.GetRawRule(WardrobeAssignments.RemotePlayer);
                    if (rawRemote == WardrobeAssignments.Original)
                    {
                        s1Text = "联机：原版外观";
                        s1Color = C(176, 198, 224);
                    }
                    else if (!string.IsNullOrEmpty(rawRemote) && rawRemote != WardrobeAssignments.SyncPmc)
                    {
                        var rc = plugin.Catalog.FindPlayable(rawRemote);
                        s1Text = rc != null ? (ExiliumLanguage.Display("指定：") + ExiliumLanguage.Display(rc.Character.name)) : "联机：指定人形";
                        s1Color = AccentBright;
                    }
                    else
                    {
                        s1Text = "联机：同步少前";
                        s1Color = C(236, 240, 248);
                    }

                    s2Text = "整备完成";
                    s2Dot = Green;
                    s2Color = C(236, 253, 245);
                    s2Glow = new Color(0.16f, 0.78f, 0.56f, 0.16f);
                    break;
                }

                case RefitScreen.L2_Growth:
                    s1Text = growthSubpage ? "◁ 返回培养" : "◁ 返回小队";
                    s1Color = Ink;
                    s2Text = GrowthBusy ? "正在同步" : "完成整备";
                    s2Dot = GrowthBusy ? Gold : Green;
                    s2Color = Ink;
                    break;

                case RefitScreen.L2_Signature:
                    s1Text = "◁ 返回";
                    s1Color = Ink;
                    s2Text = SignatureDirty ? "应用并返回" : "完成整备";
                    s2Dot = SignatureDirty ? Gold : Green;
                    s2Color = Ink;
                    s2Glow = SignatureDirty ? C(240, 110, 30, 70) : C(42, 200, 136, 45);
                    break;

                case RefitScreen.L2_CharPicker:
                {
                    s1Text = "◁ 返回";
                    s1Color = C(232, 236, 244);

                    s2Text = loungeChoice?.Character == null
                        || !CanDispatchSearchChoice
                        ? ExiliumLanguage.Choice("请选择人形", "Select a Doll")
                        : ExiliumLanguage.Choice("确认派遣 · ", "Assign · ") + ExiliumLanguage.Display(loungeChoice.Character.name);
                    s2Color = C(255, 244, 230);
                    s2Glow = new Color(0.95f, 0.44f, 0.12f, 0.28f);
                    break;
                }

                case RefitScreen.L2_DollHub:
                {
                    s1Text = "◁ 返回";
                    s1Color = C(232, 236, 244);

                    if (hubTab == DollHubTab.Archive)
                    {
                        s2Text = "查阅完毕";
                        s2Dot = Green;
                        s2Color = C(236, 253, 245);
                        s2Glow = new Color(0.16f, 0.78f, 0.56f, 0.15f);
                    }
                    else if (hubTab == DollHubTab.Gift)
                    {
                        s2Text = "馈赠礼成";
                        s2Dot = Green;
                        s2Color = C(236, 253, 245);
                        s2Glow = new Color(0.16f, 0.78f, 0.56f, 0.15f);
                    }
                    else if (hubTab == DollHubTab.Pack)
                    {
                        s2Text="整理完成";
                        s2Dot=Green;
                        s2Color=Ink;
                    }
                    else if (HasUnsavedHubOutfit)
                    {
                        s2Text = "保存方案";
                        s2Dot = Gold;
                        s2Color = C(254, 243, 199);
                        s2Glow = new Color(0.96f, 0.64f, 0.14f, 0.24f);
                    }
                    else
                    {
                        s2Text = "更衣完成";
                        s2Dot = Green;
                        s2Color = C(236, 253, 245);
                        s2Glow = new Color(0.16f, 0.78f, 0.56f, 0.16f);
                    }
                    break;
                }

                case RefitScreen.L1_Hostile:
                {
                    bool catAllVanilla = IsSelectedHostileCategoryAllOriginal();
                    if (catAllVanilla)
                    {
                        s1Text = "本阵营：塔科夫原版";
                        s1Color = Cyan;
                        s1Glow = new Color(0.22f, 0.72f, 0.90f, 0.14f);
                    }
                    else
                    {
                        s1Text = "本阵营少前默认";
                        s1Color = RedInk;
                    }

                    s2Text = "全敌军少前默认";
                    s2Dot = Red;
                    s2Color = C(255, 228, 232);
                    s2Glow = new Color(0.90f, 0.22f, 0.32f, 0.18f);
                    break;
                }

                case RefitScreen.L2_EnemyVoice:
                case RefitScreen.L3_EnemyMimicry:
                {
                    s1Text = hl2MimicOverlayOpen ? "◁ 收起矩阵" : "◁ 返回";
                    s1Color = C(244, 226, 230);

                    if (IsHostileL2Dirty())
                    {
                        s2Text = "覆写云档";
                        s2Dot = Gold;
                        s2Color = C(254, 243, 199);
                        s2Glow = new Color(0.96f, 0.62f, 0.14f, 0.25f);
                    }
                    else if (hl2JustSaved)
                    {
                        s2Text = "✦ 归档生效";
                        s2Color = C(209, 250, 229);
                        s2Glow = new Color(0.16f, 0.78f, 0.56f, 0.22f);
                    }
                    else
                    {
                        s2Text = "调阅完毕";
                        s2Dot = Red;
                        s2Color = C(255, 228, 232);
                        s2Glow = new Color(0.90f, 0.22f, 0.32f, 0.16f);
                    }
                    break;
                }
            }

            ApplyGantrySocketVisual(1, gantrySock1Box.rect.width, gantrySock1Highlight, gantrySock1Dot, gantrySock1Text,
                s1Text, s1Color, s1Dot, s1Glow, ref lastSock1Signature, ref sock1SwapTimer);
            ApplyGantrySocketVisual(2, gantrySock2Box.rect.width, gantrySock2Highlight, gantrySock2Dot, gantrySock2Text,
                s2Text, s2Color, s2Dot, s2Glow, ref lastSock2Signature, ref sock2SwapTimer);
        }

        private void ApplyGantrySocketVisual(
            int idx, float sockW, Image hlImg, Image dotImg, Text txt,
            string label, Color textCol, Color? dotCol, Color glowCol,
            ref string lastSig, ref float swapTimer)
        {
            string sig = label + "|" + (dotCol.HasValue ? ColorUtility.ToHtmlStringRGBA(dotCol.Value) : "none");
            if (sig != lastSig)
            {
                if (!string.IsNullOrEmpty(lastSig))
                    swapTimer = 0f;
                lastSig = sig;
            }

            if (hlImg != null) hlImg.color = glowCol;

            label = ExiliumLanguage.Display(label);
            int fSize = label.Length >= 9 ? 11 : 12;
            txt.fontSize = fSize;
            txt.text = label;
            txt.color = textCol;

            if (dotCol.HasValue)
            {
                dotImg.gameObject.SetActive(true);
                dotImg.color = dotCol.Value;
                float textW = EstimateTextWidth(label, fSize);
                float totalW = 7f + 5f + textW;
                float startX = Mathf.Max(6f, (sockW - totalW) * 0.5f);
                dotImg.rectTransform.anchoredPosition = new Vector2(startX, -11.5f);
                txt.alignment = TextAnchor.MiddleLeft;
                txt.rectTransform.anchoredPosition = new Vector2(startX + 12f, 0f);
                txt.rectTransform.sizeDelta = new Vector2(Mathf.Max(20f, sockW - startX - 14f), 30f);
            }
            else
            {
                dotImg.gameObject.SetActive(false);
                txt.alignment = TextAnchor.MiddleCenter;
                txt.rectTransform.anchoredPosition = new Vector2(4f, 0f);
                txt.rectTransform.sizeDelta = new Vector2(sockW - 8f, 30f);
            }
        }

        private void OnGantrySocket1Clicked()
        {
            PlayEftSound(EUISoundType.ButtonClick);
            switch (screenState)
            {
                case RefitScreen.L1_Friendly:
                    CycleRemoteCoopSyncMode();
                    break;

                case RefitScreen.L2_Growth:
                    if (growthSubpage) { growthSubpage=false; RedrawGrowth(); RefreshTopGantryState(); }
                    else if (!GrowthLocked()) ReturnToFriendlyL1();
                    break;
                case RefitScreen.L2_Signature:
                    GuardLeaveCurrentScreen(ReturnToFriendlyL1);
                    break;

                case RefitScreen.L2_CharPicker:
                    ReturnToFriendlyL1();
                    EnqueueSystemToast("返回总览", "已回到【外勤小队】五席编成总览", "", "muted");
                    break;

                case RefitScreen.L2_DollHub:
                    if (hubTab == DollHubTab.Archive || hubTab == DollHubTab.Gift)
                    {
                        StopVoiceAudition();
                        SwitchDollHubSubTab(DollHubTab.Outfit);
                        EnqueueSystemToast("返回衣装", ExiliumLanguage.Choice("已回到 ", "Outfits · ") + ExiliumLanguage.Display(loungeChoice?.Character?.name ?? "") + ExiliumLanguage.Choice("【02 · 衣装】界面", ""), "", "muted");
                    }
                    else
                    {
                        GuardLeaveCurrentScreen(() =>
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
                    }
                    else
                    {
                        GuardLeaveCurrentScreen(() =>
                        {
                            ReturnToHostileL1();
                            EnqueueSystemToast("返回云机房", "已返回【艾莫号云机房 · 敌人档案】", "", "muted");
                        });
                    }
                    break;
            }
        }

        private void OnGantrySocket2Clicked()
        {
            switch (screenState)
            {
                case RefitScreen.L1_Friendly:
                    PlayEftSound(EUISoundType.TacticalClothingApply);
                    EchelonSettings.Save();
                    WardrobeUI.Current?.Close();
                    break;

                case RefitScreen.L2_Growth:
                    if (!GrowthLocked()) ReturnToFriendlyL1();
                    break;
                case RefitScreen.L2_Signature:
                    if (!SignatureDirty || SaveSignature()) ReturnToFriendlyL1();
                    break;

                case RefitScreen.L2_CharPicker:
                    ConfirmCharacterPickerDispatch();
                    break;

                case RefitScreen.L2_DollHub:
                {
                    string chName = ExiliumLanguage.Display(loungeChoice?.Character?.name ?? "人形");
                    if (hubTab == DollHubTab.Archive)
                    {
                        PlayEftSound(EUISoundType.ButtonClick);
                        GuardLeaveCurrentScreen(() =>
                        {
                            ReturnToFriendlyL1();
                            EnqueueSystemToast("查阅完毕", chName + ExiliumLanguage.Choice(" 档案查阅完毕，已返回【外勤小队】", " · Files closed. Back to Field Squad."), "", "ok");
                        });
                    }
                    else if (hubTab == DollHubTab.Gift)
                    {
                        PlayEftSound(EUISoundType.ButtonClick);
                        GuardLeaveCurrentScreen(() =>
                        {
                            ReturnToFriendlyL1();
                            EnqueueSystemToast("馈赠礼成", chName + ExiliumLanguage.Choice(" 休息室馈赠礼成，已返回【外勤小队】", " · Gift sent. Back to Field Squad."), "", "ok");
                        });
                    }
                    else if (hubTab == DollHubTab.Pack)
                    {
                        GuardLeaveCurrentScreen(ReturnToFriendlyL1);
                    }
                    else if (HasUnsavedHubOutfit)
                    {
                        CommitCurrentHubOutfit(silentReturn: false);
                        EnqueueSystemToast("方案已保存",
                            chName + ExiliumLanguage.Choice(" 当前穿搭设为「", " · ") + ExiliumLanguage.Clothing(loungeChoice?.Character?.id + "/" + loungeChoice?.Skin?.id, loungeChoice?.Skin?.name ?? "") + ExiliumLanguage.Choice("」", ""),
                            "右上按钮已转为【更衣完成】，再按即退回一级", "ok");
                    }
                    else
                    {
                        PlayEftSound(EUISoundType.ButtonClick);
                        ReturnToFriendlyL1();
                        EnqueueSystemToast("更衣完成", chName + ExiliumLanguage.Choice(" 衣装整备就绪，已返回【外勤小队】", " · Outfit ready. Back to Field Squad."), "", "ok");
                    }
                    break;
                }

                case RefitScreen.L1_Hostile:
                    PlayEftSound(EUISoundType.TacticalClothingApply);
                    plugin.Assignments.SetAllEnemiesMode(EnemyAssignmentMode.Default);
                    var curT = plugin.Assignments.FindTarget(activeSlotKey);
                    if (curT != null && curT.IsEnemy) PreviewEnemyTargetOnStage(curT);
                    RefreshTopGantryState();
                    RebuildHostileL1GridInPlace();
                    EnqueueSystemToast("全局少前覆写", "全部 68 类敌军编组已恢复少前2默认武装", "", "hostile");
                    break;

                case RefitScreen.L2_EnemyVoice:
                case RefitScreen.L3_EnemyMimicry:
                    HandleHostileL2Socket2Click();
                    break;
            }
        }

        private void CycleRemoteCoopSyncMode()
        {
            string raw = plugin.Assignments.GetRawRule(WardrobeAssignments.RemotePlayer);
            if (string.IsNullOrEmpty(raw) || raw == WardrobeAssignments.SyncPmc)
            {
                var fallbackDoll = plugin.Catalog.PlayableCharacters.FirstOrDefault(c => c != null && !c.selfOnly);
                var pick = fallbackDoll != null ? FirstVariantChoice(fallbackDoll, fallbackDoll.skins[0]) : plugin.Catalog.FirstPlayable;
                if (pick != null)
                {
                    plugin.Assignments.Assign(WardrobeAssignments.RemotePlayer, pick.Id);
                    EnqueueSystemToast("联机协战", ExiliumLanguage.Choice("联机队友：指定人形 · ", "Co-op Doll · ") + ExiliumLanguage.Display(pick.Character.name), "可随时再次点击切换为原版或同步少前", "accent");
                }
            }
            else if (raw != WardrobeAssignments.Original)
            {
                plugin.Assignments.Assign(WardrobeAssignments.RemotePlayer, WardrobeAssignments.Original);
                EnqueueSystemToast("联机协战", "联机队友：塔科夫原版外观", "局内联机协战队友将显示原版装备模型", "muted");
            }
            else
            {
                plugin.Assignments.Assign(WardrobeAssignments.RemotePlayer, WardrobeAssignments.SyncPmc);
                EnqueueSystemToast("联机协战", "联机队友：同步少前形象", "自动接收并渲染队友所选少前2人形穿搭", "ok");
            }
            RefreshTopGantryState();
        }

        private void GuardLeaveCurrentScreen(Action nextAction)
        {
            if (IsHostileScreen(screenState) && IsHostileL2Dirty())
            {
                PlayEftSound(EUISoundType.ButtonClick);
                pendingUnsavedDiscardAction = nextAction;
                RenderActiveModals();
                return;
            }
            if (HasUnsavedHubOutfit || SignatureDirty)
            {
                PlayEftSound(EUISoundType.ButtonClick);
                pendingUnsavedDiscardAction = nextAction;
                RenderActiveModals();
                return;
            }
            nextAction?.Invoke();
        }

        // ===================== SCREEN ROUTER & ASYMMETRIC PANE CHOREOGRAPHY =====================
        internal void RenderCurrentScreen(bool keepScroll)
        {
            RenderCurrentScreen(keepScroll, animatePane: false);
        }

        internal void RenderCurrentScreen(bool keepScroll, bool animatePane, float dirX = 0f, float dirY = 10f)
        {
            if (stage == null || screenPaneHost == null) return;
            pendingSignatureOpen = null;
            ReleaseSignatureViews();
            if (screenState != RefitScreen.L2_Growth) ReleaseGrowthDesk();
            if (screenState != RefitScreen.L2_Signature && (signatureDoll != null || IsCommanderSignature))
            {
                plugin.PreviewSignature(null, null);
                signatureDoll = null;
                ClearCommanderSession();
            }

            RefreshTopGantryState();

            if (animatePane && activeScreenPane != null)
            {
                if (outgoingScreenPane != null)
                {
                    outgoingScreenPane.gameObject.SetActive(false);
                    Object.Destroy(outgoingScreenPane.gameObject);
                }
                outgoingScreenPane = activeScreenPane;
                outgoingPaneGroup = activePaneGroup;
                if (outgoingPaneGroup != null)
                {
                    outgoingPaneGroup.interactable = false;
                    outgoingPaneGroup.blocksRaycasts = false;
                }

                activeScreenPane = Box(screenPaneHost, "ScreenPane_" + screenState, 0, 0, LogicW, StageH);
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
                    outgoingScreenPane.gameObject.SetActive(false);
                    Object.Destroy(outgoingScreenPane.gameObject);
                    outgoingScreenPane = null;
                    outgoingPaneGroup = null;
                }
                if (activeScreenPane == null)
                {
                    activeScreenPane = Box(screenPaneHost, "ScreenPane_" + screenState, 0, 0, LogicW, StageH);
                    activePaneGroup = activeScreenPane.gameObject.AddComponent<CanvasGroup>();
                }
                else
                {
                    Clear(activeScreenPane);
                    activeScreenPane.name = "ScreenPane_" + screenState;
                }
                activeScreenPane.anchoredPosition = Vector2.zero;
                activeScreenPane.localScale = Vector3.one;
                activePaneGroup.alpha = 1f;
                activePaneGroup.interactable = true;
                activePaneGroup.blocksRaycasts = true;
                paneAnimElapsed = 99f;
            }

            // Reset screen-specific cached pointers before populating activeScreenPane
            boardScroll = null;
            pickerSquadScroll = null;
            pickerGridScroll = null;
            mimicryAvatarScroll = null;
            auditionLineScroll = null;
            ResetFriendlyL1CachedRefs();
            ResetLoungeHubCachedRefs();
            ResetHostileCloudCachedRefs();

            // Optional Developer Test Drawer at top of Friendly L1 when toggled on
            float devOffset = 0f;

            switch (screenState)
            {
                case RefitScreen.L1_Friendly:
                    BuildFriendlyL1Screen(activeScreenPane, devOffset);
                    break;
                case RefitScreen.L2_CharPicker:
                    BuildFriendlyCharPickerScreen(activeScreenPane, keepScroll);
                    break;
                case RefitScreen.L2_Growth:
                    BuildGrowthDesk(activeScreenPane);
                    break;
                case RefitScreen.L2_Signature:
                    BuildSignatureScreen(activeScreenPane);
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

            RenderFavorRibbon();
            RenderActiveModals();
            PruneImages();
        }

        private void TickCoreAnimations(float dt)
        {
            // 1. Gantry Friendly <-> Hostile crossfade (0.30s) & Backdrop crossfade (0.34s)
            float targetHostile = IsHostileScreen(screenState) ? 1f : 0f;
            float targetLounge = screenState == RefitScreen.L2_DollHub ? 1f : 0f;
            float targetElmo = (targetHostile > 0.5f || targetLounge > 0.5f)
                ? 0f
                : (screenState == RefitScreen.L2_CharPicker ? 0.24f : 0.44f);

            bool dirtyBackdrop = false;
            if (Mathf.Abs(gantryHostileAlpha - targetHostile) > 0.002f)
            {
                gantryHostileAlpha = Mathf.MoveTowards(gantryHostileAlpha, targetHostile, dt / 0.28f);
                dirtyBackdrop = true;
            }
            if (Mathf.Abs(backdropElmoAlpha - targetElmo) > 0.002f)
            {
                backdropElmoAlpha = Mathf.MoveTowards(backdropElmoAlpha, targetElmo, dt / 0.30f);
                dirtyBackdrop = true;
            }
            if (Mathf.Abs(backdropHostileAlpha - targetHostile) > 0.002f)
            {
                backdropHostileAlpha = Mathf.MoveTowards(backdropHostileAlpha, targetHostile, dt / 0.32f);
                dirtyBackdrop = true;
            }
            if (Mathf.Abs(backdropLoungeAlpha - targetLounge) > 0.002f)
            {
                backdropLoungeAlpha = Mathf.MoveTowards(backdropLoungeAlpha, targetLounge, dt / 0.32f);
                dirtyBackdrop = true;
            }
            if (dirtyBackdrop)
                SyncPersistentBackdropAlphas();

            // 2. Gantry Tooltip hover fade
            if (gantryTooltipGroup != null)
            {
                float wantTip = gantryHexHovered ? 1f : 0f;
                if (Mathf.Abs(gantryTooltipGroup.alpha - wantTip) > 0.005f)
                {
                    gantryTooltipGroup.alpha = Mathf.MoveTowards(gantryTooltipGroup.alpha, wantTip, dt / 0.16f);
                    gantryTooltipBox.anchoredPosition = new Vector2(35f, -(58f + 3f * gantryTooltipGroup.alpha));
                }
            }

            // 3. Gantry Socket text swap micro-fade (0.15s)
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

            // 4. Asymmetric Screen Pane Choreography (0.17s out, 0.32s EaseSuppleOut in)
            if (paneAnimElapsed < 0.34f)
            {
                paneAnimElapsed += dt;
                if (outgoingScreenPane != null)
                {
                    float to = Mathf.Clamp01(paneAnimElapsed / 0.17f);
                    if (outgoingPaneGroup != null) outgoingPaneGroup.alpha = 1f - to;
                    float s = Mathf.Lerp(1f, 0.992f, to);
                    outgoingScreenPane.localScale = new Vector3(s, s, 1f);
                    if (to >= 1f)
                    {
                        outgoingScreenPane.gameObject.SetActive(false);
                        Object.Destroy(outgoingScreenPane.gameObject);
                        outgoingScreenPane = null;
                        outgoingPaneGroup = null;
                    }
                }
                if (activeScreenPane != null && activePaneGroup != null)
                {
                    float ti = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(paneAnimElapsed / 0.32f));
                    activePaneGroup.alpha = ti;
                    activeScreenPane.anchoredPosition = new Vector2(
                        Mathf.Lerp(paneIncomingDirX, 0f, ti),
                        -Mathf.Lerp(paneIncomingDirY, 0f, ti));
                }
            }

            // 5. Modal dialog fade/scale-in (0.20s)
            if (modalAnimElapsed < 0.22f && activeModalCanvasGroup != null)
            {
                modalAnimElapsed += dt;
                float tm = ElmoMotion.EaseSnapOut(Mathf.Clamp01(modalAnimElapsed / 0.20f));
                activeModalCanvasGroup.alpha = tm;
                if (activeModalDialogRect != null)
                {
                    float sc = Mathf.Lerp(0.965f, 1f, tm);
                    activeModalDialogRect.localScale = new Vector3(sc, sc, 1f);
                }
            }
        }

        // ===================== DORM FAVORABILITY RIBBON TOAST (`v3_dorm_favor_ribbon`) =====================
        internal void TriggerDormFavorRibbon(string charId, int deltaXp, bool isFav, bool leveledUp, int newLevel)
        {
            favorRibbonDollId = charId ?? "";
            favorRibbonDeltaXp = deltaXp;
            favorRibbonIsFav = isFav;
            favorRibbonLeveledUp = leveledUp;
            favorRibbonLevel = newLevel;
            favorRibbonStartTime = Time.unscaledTime;
            favorRibbonUntil = Time.unscaledTime + 2.65f;
            RenderFavorRibbon();
        }

        private void RenderFavorRibbon()
        {
            if (favorRibbonHost == null) return;
            Clear(favorRibbonHost);
            if (string.IsNullOrEmpty(favorRibbonDollId) || Time.unscaledTime >= favorRibbonUntil)
            {
                favorRibbonHost.gameObject.SetActive(false);
                return;
            }
            favorRibbonHost.gameObject.SetActive(true);

            const float rw = 472f;
            const float rh = 62f;
            float rx = Mathf.Floor((LogicW - rw) * 0.5f);
            var box = Box(favorRibbonHost, "DormFavorToast", rx, 10f, rw, rh);
            var ribTex = ThemeTexture("v3_dorm_favor_ribbon");
            if (ribTex != null)
                RawIcon(box, "RibbonBg", ribTex, 0, 0, rw, rh, Color.white, false);
            else
                Chamfer(box, "RibbonFb", 0, 0, rw, rh, C(52, 34, 28, 244), C(28, 18, 16, 246), Gold, 8f, 6f, 1.2f);

            DrawNumberedAffinityBadge(box, favorRibbonDollId, 20f, 11f, 40f);

            string title = favorRibbonLeveledUp
                ? (ExiliumLanguage.Choice("契合度晋升 · Lv.", "Affinity · Lv.") + favorRibbonLevel + ExiliumLanguage.Choice(" 达成！", " reached!"))
                : (favorRibbonIsFav ? "命中偏爱礼物 · 心智共鸣升温" : "休息室馈赠 · 契合度提升");
            string xpStr = favorRibbonDeltaXp > 0 ? ("+" + favorRibbonDeltaXp + ExiliumLanguage.Choice(" 契合", " Affinity")) : "唯一铭契缔结";

            var tLbl = Label(box, "Title", title, 70f, 9f, rw - 178f, 24f, 13, C(255, 248, 236), TextAnchor.MiddleLeft, true);
            AddCrispShadow(tLbl, Color.black);
            var sLbl = Label(box, "Sub", DollAffinityStore.DescribeLevel(favorRibbonLevel, plugin.Affinity != null && plugin.Affinity.IsVowed(favorRibbonDollId)),
                70f, 32f, rw - 178f, 20f, 11, C(238, 214, 184), TextAnchor.MiddleLeft);
            AddCrispShadow(sLbl, Color.black);

            var xpLbl = Label(box, "Delta", xpStr, rw - 108f, 0, 90f, rh, 14, Gold, TextAnchor.MiddleRight, true);
            AddCrispShadow(xpLbl, Color.black);
        }

        // ===================== TOP-RIGHT QUEUED COUNTDOWN TOAST (#systemToastHost, max 4, 2.60s) =====================
        internal void EnqueueSystemToast(string tag, string title, string subtitle = "", string tone = "accent")
        {
            if (toastHost == null) return;
            tag = ExiliumLanguage.Display(tag);
            title = ExiliumLanguage.Display(title);
            subtitle = ExiliumLanguage.Display(subtitle);

            while (systemToasts.Count >= 4)
            {
                var oldest = systemToasts[0];
                systemToasts.RemoveAt(0);
                if (oldest.Root != null)
                {
                    oldest.Root.gameObject.SetActive(false);
                    Object.Destroy(oldest.Root.gameObject);
                }
            }

            const float tw = 356f;
            bool hasSub = !string.IsNullOrWhiteSpace(subtitle);
            float th = hasSub ? 50f : 38f;

            Color accentCol;
            switch ((tone ?? "").ToLowerInvariant())
            {
                case "ok": accentCol = Green; break;
                case "hostile": accentCol = Red; break;
                case "muted": accentCol = C(148, 163, 184); break;
                default: accentCol = AccentBright; break;
            }

            float targetY = (54f-th)*.5f;
            if(systemToasts.Count!=0)
            {
                var current=systemToasts[0];
                // Shorten the current notice only if a newer result is ready.
                current.Duration=Mathf.Min(current.Duration,Mathf.Max(1.05f,Time.unscaledTime-current.SpawnTime+.12f));
            }

            var card = Chamfer(toastHost, "SysToast", 18f, targetY, tw, th,
                C(20, 24, 34, 242), C(12, 15, 22, 246), Color.Lerp(accentCol, Border, 0.45f), 6f, 5f, 1f).rectTransform;
            var cg = card.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.blocksRaycasts = false;
            cg.interactable = false;

            Image(card, "LeftStatus", 0, 2f, 3.2f, th - 4f, accentCol);

            string fullHdr = string.IsNullOrEmpty(tag) ? (title ?? "") : ("[" + tag + "]  " + (title ?? ""));
            var hLbl = Label(card, "Hdr", fullHdr, 12f, hasSub ? 2f : 6f, tw - 22f, 22f, 12, Ink, TextAnchor.MiddleLeft, true);
            AddCrispShadow(hLbl, Color.black);

            if (hasSub)
            {
                var sLbl = Label(card, "Sub", subtitle, 12f, 22f, tw - 22f, 20f, 11, Muted, TextAnchor.MiddleLeft);
                AddCrispShadow(sLbl, Color.black);
            }

            Image(card, "TimerTrack", 4f, th - 3.5f, tw - 10f, 2.5f, C(255, 255, 255, 22));
            var fill = Image(card, "TimerFill", 4f, th - 3.5f, tw - 10f, 2.5f, Color.Lerp(accentCol, Gold, 0.45f)).rectTransform;

            systemToasts.Add(new SystemToastItem
            {
                Root = card,
                Group = cg,
                TimerFill = fill,
                MaxTimerWidth = tw - 10f,
                SpawnTime = systemToasts.Count==0?Time.unscaledTime:-1f,
                Duration = 2.60f,
                CurrentY = targetY,
                TargetY = targetY
            });
        }

        private void TickSystemToasts(float dt)
        {
            if (systemToasts.Count == 0) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < systemToasts.Count; i++)
            {
                var it = systemToasts[i];
                if (it.Root == null)
                {
                    systemToasts.RemoveAt(i--);
                    continue;
                }
                if(i>0){ it.Group.alpha=0;continue; }
                if(it.SpawnTime<0)it.SpawnTime=now;
                if(systemToasts.Count>1)it.Duration=Mathf.Min(it.Duration,1.30f);
                float elapsed = now - it.SpawnTime;
                if (elapsed >= it.Duration + 0.22f)
                {
                    it.Root.gameObject.SetActive(false);
                    Object.Destroy(it.Root.gameObject);
                    systemToasts.RemoveAt(i--);
                    continue;
                }


                float enterT = ElmoMotion.EaseSnapOut(Mathf.Clamp01(elapsed / 0.22f));
                float exitT = elapsed > it.Duration ? Mathf.Clamp01((elapsed - it.Duration) / 0.22f) : 0f;
                float alpha = enterT * (1f - exitT);
                float slideX = (1f - enterT) * 18f + exitT * 14f;

                it.Group.alpha = alpha;
                it.Root.anchoredPosition = new Vector2(slideX, -it.CurrentY);

                float rem01 = Mathf.Clamp01(1f - elapsed / it.Duration);
                it.TimerFill.sizeDelta = new Vector2(it.MaxTimerWidth * rem01, 2.5f);
            }
        }

        private void Notify(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            string m = message.Trim();
            string tag = "系统提示";
            string tone = IsHostileScreen(screenState) ? "hostile" : "accent";
            if (m.StartsWith("[") && m.IndexOf(']') > 1)
            {
                int idx = m.IndexOf(']');
                tag = m.Substring(1, idx - 1).Trim();
                m = m.Substring(idx + 1).Trim();
            }
            else if (m.Contains("恢复") || m.Contains("原版") || m.Contains("待命"))
            {
                tone = "muted";
            }
            else if (m.Contains("保存") || m.Contains("已切换") || m.Contains("已设") || m.Contains("协同出击"))
            {
                tone = "ok";
            }
            EnqueueSystemToast(tag, m, "", tone);
        }

        // ===================== UI PRIMITIVES & LOSSLESS TEXTURE ENGINE =====================
        private RectTransform TexturedPlate(Transform parent, string name, float x, float y, float w, float h,
            string plateTheme, Color bgCol, Color borderCol, bool raycast = false)
        {
            var g = Chamfer(parent, name, x, y, w, h,
                Color.Lerp(bgCol, Ink, 0.05f), bgCol, borderCol, 7f, 5f, 1f, null, raycast);
            var root = g.rectTransform;
            var pTex = ThemeTexture(plateTheme);
            if (pTex != null)
            {
                var raw = Box(root, "Tex", 2f, 2f, Mathf.Max(0f, w - 4f), Mathf.Max(0f, h - 4f)).gameObject.AddComponent<RawImage>();
                raw.texture = pTex;
                raw.color = new Color(1f, 1f, 1f, 0.24f);
                raw.raycastTarget = false;
            }
            return root;
        }

        private Text Label(Transform parent, string name, string value, float x, float y, float w, float h,
                           int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
        {
            string str = ExiliumTypography.Display(value) ?? "";
            bool singleLine = h <= size * 2.25f && str.IndexOf('\n') < 0;
            float safeH = singleLine ? Mathf.Max(h, size + 8f) : h;
            float safeY = singleLine ? (y - (safeH - h) * 0.5f) : y;
            var text = Box(parent, name, x, safeY, Mathf.Max(1f, w), safeH).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.text = str;
            text.color = tint;
            text.alignment = align;
            text.raycastTarget = false;
            text.verticalOverflow = singleLine ? VerticalWrapMode.Overflow : VerticalWrapMode.Truncate;
            text.supportRichText = false;
            if (singleLine && w >= 20f && EstimateTextWidth(str, size) > (w - 3f))
            {
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.resizeTextForBestFit = true;
                text.resizeTextMaxSize = size;
                text.resizeTextMinSize = Mathf.Max(8, ExiliumLanguage.Active ? size * 2 / 3 : size - 2);
            }
            else
            {
                text.horizontalOverflow = singleLine ? HorizontalWrapMode.Overflow : HorizontalWrapMode.Wrap;
                text.resizeTextForBestFit = false;
            }
            return text;
        }

        private RawImage RawIcon(Transform parent, string name, Texture2D tex, float x, float y, float w, float h, Color tint, bool preserveAspect = true)
        {
            if (tex == null) return null;
            float dx = x, dy = y, dw = w, dh = h;
            if (preserveAspect && tex.width > 0 && tex.height > 0)
            {
                float ar = (float)tex.width / tex.height;
                float boxAr = w / Mathf.Max(1f, h);
                if (ar > boxAr)
                {
                    dh = w / ar;
                    dy = y + (h - dh) * 0.5f;
                }
                else
                {
                    dw = h * ar;
                    dx = x + (w - dw) * 0.5f;
                }
            }
            var raw = Box(parent, name, dx, dy, dw, dh).gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.color = tint;
            raw.raycastTarget = false;
            return raw;
        }

        private Button ActionButton(RectTransform parent, string caption, float x, float y, float w, float h,
                                    Action action, bool chosen = false, LockerGlyph? icon = null, bool dangerAccent = false, string themeIcon = null)
        {
            Color top = chosen ? (dangerAccent ? C(88, 32, 36) : C(96, 50, 24)) : C(38, 44, 58);
            Color bot = chosen ? (dangerAccent ? RedOn : On) : C(22, 26, 36);
            Color bd = chosen ? (dangerAccent ? Red : Accent) : Border;
            Color accentBar = dangerAccent ? Red : Accent;

            var cham = Chamfer(parent, caption, x, y, w, h, top, bot, bd, 7f, 5f, chosen ? 1.4f : 1f, chosen ? (Color?)accentBar : null, true);
            var button = Button(cham.rectTransform, bot, chosen);

            float inset = 8f;
            var tTex = !string.IsNullOrEmpty(themeIcon) ? ThemeTexture(themeIcon) : null;
            if (tTex != null)
            {
                RawIcon(cham.rectTransform, "ThemeIcon", tTex, 9f, (h - 17f) * 0.5f, 17f, 17f, chosen ? (dangerAccent ? RedInk : AccentBright) : C(206, 214, 228));
                inset = 30f;
            }
            else if (icon.HasValue)
            {
                Icon(cham.rectTransform, icon.Value, 9f, (h - 15f) * 0.5f, 15f, chosen ? (dangerAccent ? RedInk : AccentBright) : C(206, 214, 228));
                inset = 28f;
            }

            bool hasIcon = tTex != null || icon.HasValue;
            var lbl = Label(cham.rectTransform, "Label", caption, inset, 0, w - inset - (hasIcon ? 7f : 8f), h, 12,
                  chosen ? (dangerAccent ? RedInk : Ink) : C(232, 237, 246),
                  hasIcon ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, true);
            AddCrispShadow(lbl, new Color(0f, 0f, 0f, 0.85f));

            if (chosen)
                Image(cham.rectTransform, "ActiveBar", 0, h - 2.5f, w - 6f, 2.5f, accentBar);

            button.onClick.AddListener(() => action());
            return button;
        }

        private void Pill(Transform parent, string text, float x, float y, float w, float h, Color bg, Color fg, Color border)
        {
            var g = Chamfer(parent, "Pill", x, y, w, h, Color.Lerp(bg, Ink, 0.06f), bg, border, 5f, 4f, 1f);
            var lbl = Label(g.rectTransform, "Text", text, 3f, 0, w - 6f, h, 10, fg, TextAnchor.MiddleCenter, true);
            lbl.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddCrispShadow(lbl, new Color(0f, 0f, 0f, 0.78f));
        }

        private InputField Input(RectTransform parent, string hint, float x, float y, float w, float h,
                                 string value, bool magnify, Action<string> change)
        {
            var g = Chamfer(parent, hint, x, y, w, h, C(16, 20, 28), C(10, 13, 19), Border, 6f, 5f, 1f, null, true);
            var box = g.rectTransform;
            Image(box, "AccentLeft", 0, 5f, 2.5f, h - 10f, Accent);
            float left = magnify ? 32f : 10f;
            if (magnify) Icon(box, LockerGlyph.Search, 9f, (h - 15f) * 0.5f, 15f, Muted);
            var field = box.gameObject.AddComponent<InputField>();
            field.targetGraphic = g;
            field.characterLimit = 64;
            field.textComponent = Label(box, "Input", "", left, 0, w - left - (magnify ? 30f : 10f), h, 12, Ink);
            field.placeholder = Label(box, "Placeholder", hint, left, 0, w - left - (magnify ? 30f : 10f), h, 12, Dim);
            field.caretColor = Accent;
            field.customCaretColor = true;
            field.selectionColor = new Color(0.95f, 0.42f, 0.11f, 0.35f);
            field.text = value ?? "";
            field.onValueChanged.AddListener(s => change(s));
            return field;
        }

        internal static float EstimateTextWidth(string s, int fontSize)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            float sum = 0f;
            for (int i = 0; i < s.Length; i++)
                sum += s[i] > 127 ? fontSize * 1.02f : fontSize * 0.56f;
            return sum;
        }

        internal static float EstimateMultilineHeight(string text, float boxW, int fontSize, float lineH)
        {
            if (string.IsNullOrEmpty(text)) return lineH;
            string[] paragraphs = text.Split('\n');
            int totalLines = 0;
            float avail = Mathf.Max(72f, boxW - 10f);
            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p];
                if (string.IsNullOrEmpty(para)) { totalLines += 1; continue; }
                totalLines += Mathf.Max(1, Mathf.CeilToInt(EstimateTextWidth(para, fontSize) / avail));
            }
            return totalLines * lineH + 4f;
        }

        private static int CountDeployedEscorts(string[] requested)
        {
            int count = 0;
            foreach (string id in requested)
                if (!string.IsNullOrEmpty(id)) count++;
            return count;
        }

        private void CountEnemyStates(out int defCount, out int custCount, out int origCount)
        {
            defCount = 0; custCount = 0; origCount = 0;
            foreach (var t in plugin.Assignments.EnemyTargets)
            {
                var m = plugin.Assignments.GetEnemyMode(t.Key);
                if (m == EnemyAssignmentMode.Custom) custCount++;
                else if (m == EnemyAssignmentMode.Original) origCount++;
                else defCount++;
            }
        }

        private static bool Contains(string value, string term)
        {
            return (value ?? "").IndexOf(term ?? "", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ===================== CHAPTER 0 LOSSLESS 32-BIT RGBA TEXTURE & SPRITE LOADERS =====================
        private Texture2D V4Texture(string v4Stem)
        {
            if (string.IsNullOrEmpty(v4Stem)) return null;
            string rel = Path.Combine("Theme", "V4", v4Stem);
            var tex = PortraitTexture(rel);
            if (tex != null) pinnedThemeKeys.Add(rel);
            return tex;
        }

        private Texture2D ThemeTexture(string themeName)
        {
            if (string.IsNullOrEmpty(themeName)) return null;
            string rel = Path.Combine("Theme", themeName);
            var tex = PortraitTexture(rel);
            if (tex != null) pinnedThemeKeys.Add(rel);
            return tex;
        }

        internal void PrefetchPortraitBytesAsync(string key)
        {
            if (string.IsNullOrEmpty(key) || images.ContainsKey(key) || missing.Contains(key))
                return;
            if (asyncPngBytes.ContainsKey(key) || !asyncPngInFlight.TryAdd(key, 1))
                return;

            string root = plugin?.Catalog?.Root;
            if (string.IsNullOrEmpty(root))
            {
                asyncPngInFlight.TryRemove(key, out byte _);
                return;
            }

            int epoch;
            lock (asyncPngGate) epoch = asyncPngEpoch;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    lock (asyncPngGate) { if (asyncPngEpoch != epoch) return; }
                    string path = Path.Combine(root, "WardrobeUI", key + ".png");
                    if (File.Exists(path) && asyncPngBytes.Count < 96)
                    {
                        byte[] bytes = File.ReadAllBytes(path);
                        lock (asyncPngGate)
                        {
                            if (asyncPngEpoch == epoch && asyncPngBytes.Count < 96)
                                asyncPngBytes[key] = bytes;
                        }
                    }
                }
                catch { }
                finally
                {
                    asyncPngInFlight.TryRemove(key, out byte _);
                }
            });
        }

        private Texture2D PortraitTexture(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (images.TryGetValue(key, out var cached) && cached != null)
            {
                age[key] = ++clock;
                return cached;
            }
            if (missing.Contains(key)) return null;

            byte[] rawBytes = null;
            if (asyncPngBytes.TryRemove(key, out var preRead) && preRead != null && preRead.Length > 0)
            {
                rawBytes = preRead;
            }
            else
            {
                var path = Path.Combine(plugin.Catalog.Root, "WardrobeUI", key + ".png");
                if (!File.Exists(path)) { missing.Add(key); return null; }
                try { rawBytes = File.ReadAllBytes(path); } catch { return null; }
            }

            Texture2D texture = null;
            try
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                // M3: Upload with markNonReadable=true to release ~150-250 MiB of duplicate CPU pixel buffers!
                if (!WardrobeIl2CppCompat.LoadImageBytes(texture, rawBytes, true))
                    throw new InvalidDataException("Unreadable UI texture.");
                texture.name = key + " lossless_ui";
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Bilinear;
                texture.anisoLevel = 2;
                images[key] = texture;
                age[key] = ++clock;
                return texture;
            }
            catch (Exception e)
            {
                if (texture != null) Object.Destroy(texture);
                missing.Add(key);
                Rendering.Plugin.Log?.LogWarning("Refitting Room texture " + key + ": " + e.Message);
                return null;
            }
        }

        // Lossless Uncropped Full-Body Standee (`FullStandees/<cid>.<sid>.png` preferred, fallback `TallCards/`, NEVER legacy 128×128 root!)
        private Texture2D TallCardTexture(WardrobeChoice choice)
        {
            if (choice?.Character == null || choice.Skin == null) return null;
            string assetId = choice.Character.id + "." + choice.Skin.id;
            return PortraitTexture(Path.Combine("FullStandees", assetId))
                ?? PortraitTexture(Path.Combine("TallCards", assetId))
                ?? PortraitTexture(Path.Combine("Cards", assetId))
                ?? PortraitTexture(Path.Combine("Enemies", assetId))
                ?? PortraitTexture(Path.Combine("Enemies", choice.Character.id));
        }

        // Lossless 512×512 Big-Head Avatar (`Cards/` for friendly dolls, `Enemies/` for hostile units — NEVER legacy 128×128 root!)
        private Texture2D HeadTexture(WardrobeCharacter character, WardrobeSkin skin = null)
        {
            if (character == null) return null;
            var s = skin ?? ((character.skins != null && character.skins.Length > 0) ? character.skins[0] : null);
            string fullKey = s != null ? (character.id + "." + s.id) : character.id;

            if (character.id.StartsWith("gfl2.enemy.", StringComparison.OrdinalIgnoreCase))
            {
                return PortraitTexture(Path.Combine("Enemies", fullKey))
                    ?? PortraitTexture(Path.Combine("Enemies", character.id));
            }

            return PortraitTexture(Path.Combine("Cards", fullKey))
                ?? (character.skins != null && character.skins.Length > 0
                    ? PortraitTexture(Path.Combine("Cards", character.id + "." + character.skins[0].id))
                    : null)
                ?? PortraitTexture(Path.Combine("Enemies", fullKey))
                ?? PortraitTexture(Path.Combine("Enemies", character.id));
        }

        // Hostile L2 512×512 Variant Big-Head (prefers `Enemies/` first so masked guest bosses Alva/Voymastina/Mosin/Groza show exact boss art!)
        private Texture2D HostileVariantHeadTexture(WardrobeChoice choice)
        {
            if (choice == null || choice.Character == null) return null;
            string fullWithVar = choice.Id;
            string charSkin = choice.Skin != null ? (choice.Character.id + "." + choice.Skin.id) : choice.Character.id;
            return PortraitTexture(Path.Combine("Enemies", fullWithVar))
                ?? PortraitTexture(Path.Combine("Enemies", charSkin))
                ?? PortraitTexture(Path.Combine("Enemies", choice.Character.id))
                ?? HeadTexture(choice.Character, choice.Skin);
        }

        // Hostile L1 68-Role Dedicated 512×512 Representative Portrait (`Enemies/Roles_68/<roleKey>.png`)
        private Texture2D HostileRoleRepresentativeHead(string roleKey, WardrobeChoice fallbackChoice = null)
        {
            if (!string.IsNullOrEmpty(roleKey))
            {
                var rep = PortraitTexture(Path.Combine("Enemies", "Roles_68", roleKey));
                if (rep != null) return rep;
            }
            return fallbackChoice != null ? HostileVariantHeadTexture(fallbackChoice) : null;
        }

        private static void FitPortrait(RawImage target, Texture2D art, float verticalAnchor = 0.65f)
        {
            target.texture = art;
            target.enabled = art != null;
            if (art == null) return;
            float w = target.rectTransform.rect.width;
            float h = target.rectTransform.rect.height;
            if (w <= 0.5f) w = target.rectTransform.sizeDelta.x;
            if (h <= 0.5f) h = target.rectTransform.sizeDelta.y;
            float canvasRatio = Mathf.Max(1f, w) / Mathf.Max(1f, h);
            float sourceRatio = (float)art.width / Mathf.Max(1, art.height);
            float u = Mathf.Min(1f, canvasRatio / sourceRatio);
            float v = Mathf.Min(1f, sourceRatio / canvasRatio);
            target.uvRect = new Rect((1f - u) * 0.5f, (1f - v) * verticalAnchor, u, v);
        }

        // High-watermark GPU UI texture cache (280 non-readable textures => zero CPU RAM overhead & zero tab-switch churn!)
        private void PruneImages()
        {
            const int HighWater = 280;
            const int LowWater = 230;
            bool trimAll = images.Count > HighWater;
            if ((!trimAll && residentFinishes.Count <= FinishBudget) || page == null) return;
            var visible = new HashSet<Texture>();
            foreach (var r in page.GetComponentsInChildren<RawImage>(true))
                if (r != null && r.texture != null) visible.Add(r.texture);
            foreach (var img in page.GetComponentsInChildren<Image>(true))
                if (img != null && img.sprite != null && img.sprite.texture != null) visible.Add(img.sprite.texture);

            foreach (var key in age.OrderBy(p => p.Value).Select(p => p.Key).ToArray())
            {
                if (images.Count <= LowWater) trimAll = false;
                if (!trimAll && residentFinishes.Count <= FinishBudget) break;
                if (!trimAll && !residentFinishes.Contains(key)) continue;
                if (pinnedThemeKeys.Contains(key)) continue;
                if (!images.TryGetValue(key, out var tex) || visible.Contains(tex)) continue;
                if (tex != null) Object.Destroy(tex);
                images.Remove(key);
                residentFinishes.Remove(key);
                age.Remove(key);
            }
        }

        public void Dispose()
        {
            pendingSignatureOpen = null;
            ReleaseSignatureViews();
            CancelFrontPopup();
            plugin.PreviewSignature(null, null);
            plugin.EndSignaturePreview();
            ReleaseGrowthDesk();
            RefitV3MetaStore.OnAnyGiftIconReady -= MarkGiftIconsDirty;
            DisposeVoiceAudition();
            DisposeSlicedThemeSprites();
            DisposeV5Resources();
            try { plugin.PreviewWardrobeChoice(null); } catch { }
            if (page != null) { page.gameObject.SetActive(false); Object.Destroy(page.gameObject); }
            foreach (var texture in images.Values) if (texture != null) Object.Destroy(texture);
            images.Clear(); age.Clear(); missing.Clear(); pinnedThemeKeys.Clear(); residentFinishes.Clear();
            lock (asyncPngGate)
            {
                asyncPngEpoch++;
                asyncPngBytes.Clear();
            }
        }
    }
}
