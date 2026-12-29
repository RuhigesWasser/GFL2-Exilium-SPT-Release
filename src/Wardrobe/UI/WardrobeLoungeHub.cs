using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    // Screens 3–5: Elmo Private Cabin Lounge (V5.3 60-30-10 Visual Hierarchy + Zero-Stretch @2x Engine)
    //   - Header: Staggered Non-Collinear Leather-Brass Folder Tabs (184×48 Active / 158×40 Idle) + Cabin Cornice Plaque
    //   - 01 衣装 (Screen 3): Auto-Centering Revolving CoverFlow Closet (540×562 Hero Bay + 292×84 Linen Tailor Tag)
    //                         + Permanently Reserved 102px Smoked-Walnut & Espresso-Suede Valet Drawer (96×30 Slider Tags)
    //   - 02 档案 (Screen 4): 70:30 Asymmetric Cabin Desk Spread (Tilted -1.8° Leather Jacket + 492×688 Clamped Clipboard)
    //                         + Stepped-Down Subordinate Frameless Voice Appreciation Rail
    //   - 03 赠礼 (Screen 5): 5-Stage Progressive Bridal Covenant Banner + 3-Tier Keepsake Showcase (368×242 / 196×214 / 166×178)
    //                         + Scalable Rarity-Weighted Suede Stash Drawer
    internal sealed partial class WardrobePage
    {
        private static readonly (int Level, string Title, string Whisper)[] GentleStageSpecs =
        {
            (1, "初识同僚", "✦ 初至静谧午后"),
            (2, "可靠战友", "✦ 暖烛微光茶席"),
            (3, "默契搭档", "✦ 白桃初绽知心"),
            (4, "深度信赖", "✦ 星尘亲昵私语"),
            (5, "唯一铭契", "✦ 执手永恒誓约")
        };

        private static readonly (int Tier, string Label)[] StashTierFilterSpecs =
        {
            (0, "全部"),
            (5, "Ⅴ阶"),
            (4, "Ⅳ阶"),
            (3, "Ⅲ阶"),
            (2, "Ⅱ阶"),
            (1, "Ⅰ阶")
        };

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

        private sealed class GiftCardRuntime
        {
            public RefitV3GiftSpec Gift;
            public bool IsFav;
            public RectTransform Root;
            public CanvasGroup Group;
            public Text StockText;
            public float PulseTimer = 99f;
        }

        private readonly List<LoungeNavTabRuntime> loungeNavTabs = new List<LoungeNavTabRuntime>(4);
        private readonly List<OutfitDrawerRuntime> outfitDrawers = new List<OutfitDrawerRuntime>(8);
        private readonly List<DossierSlipRuntime> dossierSlips = new List<DossierSlipRuntime>(180);
        private readonly List<GiftCardRuntime> giftCardNodes = new List<GiftCardRuntime>(64);

        private RectTransform loungeSubpageHost, activeLoungeSubpage, outgoingLoungeSubpage;
        private CanvasGroup activeLoungeGroup, outgoingLoungeGroup;
        private Text loungeCornicePlaqueText;
        private float loungeSubpageAnimElapsed = 99f;
        private float loungeSubpageDirX;

        // Subview 02 (Wardrobe) state
        private RectTransform outfitAccessoryDock;
        private CanvasGroup outfitAccessoryContentGroup;
        private float accTraySwapElapsed = 99f;
        private int lastCoverFlowActiveIdx = -999;

        // Subview 03 (Dossier) state
        private string dossierVoiceCategory = "all";
        private LockerList dossierSlipsScroll;
        private Text dossierNowTrackTitle;
        private Text dossierNowTrackLyric;
        private Gfl2AnimatedEqGraphic dossierNowEq;

        // Subview 04 (Gift) state
        private RawImage[] covenantStageLayers;
        private Text covenantTitleText;
        private Text covenantWhisperText;
        private RectTransform covenantRightWellBox;
        private Text covenantRightReadoutText;
        private Button covenantVowButton;
        private RectTransform covenantGrooveFill;
        private Image covenantGrooveFillImg;
        private float covenantCurrentPct = -1f;
        private float covenantTargetPct;
        private Text covenantCradleNumText;
        private CanvasGroup gentleRulesPopoverGroup;
        private RectTransform gentleRulesPopoverBox;
        private bool gentleRulesHovered;
        private bool gentleRulesPinned;

        private RectTransform giftShowcaseHost;
        private RectTransform favRailTrack;
        private float favRailCurrentX;
        private float favRailTargetX;
        private float favRailMaxScroll;

        private bool stashOwnedOnlyFilter;
        private int stashPageIdx;

        private void ResetLoungeHubCachedRefs()
        {
            loungeNavTabs.Clear();
            outfitDrawers.Clear();
            dossierSlips.Clear();
            giftCardNodes.Clear();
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
            covenantStageLayers = null;
            covenantTitleText = null;
            covenantWhisperText = null;
            covenantRightWellBox = null;
            covenantRightReadoutText = null;
            covenantVowButton = null;
            covenantGrooveFill = null;
            covenantGrooveFillImg = null;
            covenantCurrentPct = -1f;
            covenantCradleNumText = null;
            gentleRulesPopoverGroup = null;
            gentleRulesPopoverBox = null;
            gentleRulesHovered = false;
            giftShowcaseHost = null;
            favRailTrack = null;
            favRailCurrentX = 0f;
            favRailTargetX = 0f;
            ResetDollPackCachedRefs();
        }

        // ====================================================================================================
        // LOUNGE SHELL (`66px` Staggered Leather-Brass Folder Header + `734px` Cabin Subview Stage)
        // ====================================================================================================
        private void BuildLoungeHubScreen(RectTransform area, bool keepScroll)
        {
            loungeNavTabs.Clear();
            if (loungeChoice == null)
                loungeChoice = plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable;

            const float headerH = 66f;
            var header = Box(area, "AtelierCorniceHeader", 0, 0, LogicW, headerH);

            // Subtle warm cornice baseline rule
            Image(header, "CorniceRule", 32f, headerH - 2f, LogicW - 64f, 1f, new Color(0.84f, 0.68f, 0.45f, 0.18f));

            BuildAtelierFolderTab(header, 0, DollHubTab.Outfit, "01", "衣装");
            BuildAtelierFolderTab(header, 1, DollHubTab.Archive,"02", "档案");
            BuildAtelierFolderTab(header, 2, DollHubTab.Gift,   "03", "赠礼");
            BuildAtelierFolderTab(header, 3, DollHubTab.Pack,   "04", "携行包");

            // Right Frameless Brass Engraving Plaque
            var plaqueBox = Box(header, "CornicePlaque", LogicW - 322f, 18f, 290f, 28f);
            Image(plaqueBox, "AmberDot", 282f, 11f, 6f, 6f, C(232, 168, 88));
            loungeCornicePlaqueText = V5Label(plaqueBox, "Txt", "", 0, 0, 274f, 28f,
                11, new Color(0.84f, 0.73f, 0.56f, 0.54f), TextAnchor.MiddleRight, true, tech: true);

            SyncLoungeFolderTabs(instant: true);

            // Subpage Viewport (`1208 × 734` at y = 66)
            loungeSubpageHost = Box(area, "HubSubpagesViewport", 0, headerH, LogicW, StageH - headerH);
            loungeSubpageHost.gameObject.AddComponent<RectMask2D>();

            RenderActiveLoungeSubpage(keepScroll: keepScroll, animateSlide: false, slideDir: 0f);
        }

        private void BuildAtelierFolderTab(RectTransform header,int index,DollHubTab kind,string number,string title)
        {
            var root=Box(header,"AtelierTab_"+number,0,0,158,40);
            var t=new LoungeNavTabRuntime {
                SlotIndex=index,Tab=kind,Root=root,
                IdleRaw=V5Raw(root,"IdleBg",0,0,158,40,"atelier_idle_folder_tab",Color.white,false),
                ActiveRaw=V5Raw(root,"ActiveBg",0,0,184,48,"atelier_active_folder_tab",Color.clear,false),
                BottomGlow=Image(root,"Gold",18,46,148,2,Color.clear),
                NumText=V5Label(root,"Num",number,14,0,24,40,11,C(205,176,144),TextAnchor.MiddleLeft,true,true,0),
                LabelText=V5Label(root,"Lbl",title,0,0,158,40,15,Ink,TextAnchor.MiddleCenter,true,false,0)
            };
            loungeNavTabs.Add(t);
            var hover=root.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hover.OnEnter=()=>{ t.Hovered=true; SyncLoungeFolderTabs(false); };
            hover.OnExit=()=>{ t.Hovered=false; if(t.Root && t.Root.gameObject.activeInHierarchy) SyncLoungeFolderTabs(false); };
            HitButton(root).onClick.AddListener(()=>SwitchDollHubSubTab(kind));
        }

        private void SyncLoungeFolderTabs(bool instant)
        {
            bool commander=loungeChoice?.Character != null && !DollAffinityStore.IsPlayableDollId(loungeChoice.Character.id);
            // Separate hit boxes, shared centres and a single 58 px baseline.
            foreach(var t in loungeNavTabs)
            {
                if (!t.Root) continue;
                bool act=hubTab==t.Tab;
                bool dim=t.Tab==DollHubTab.Gift || t.Tab==DollHubTab.Pack;
                float w=act?184:158,h=act?48:40;
                t.Root.sizeDelta=new Vector2(w,h);
                t.Root.anchoredPosition=new Vector2(124+188*t.SlotIndex-w*.5f,h-58);
                t.ActiveRaw.gameObject.SetActive(act);
                t.IdleRaw.gameObject.SetActive(!act);
                t.BottomGlow.gameObject.SetActive(act);
                t.BottomGlow.color=C(255,202,121,218);
                t.IdleRaw.color=new Color(1,1,1,dim ? .52f:1f);
                t.ActiveRaw.color=Color.white;
                t.NumText.rectTransform.sizeDelta=new Vector2(24,h);
                t.NumText.color=act?C(141,106,64):C(207,171,122,(byte)(dim?92:204));
                t.LabelText.rectTransform.sizeDelta=new Vector2(w,h);
                t.LabelText.fontSize=act?17:15;
                t.LabelText.color=act?C(41,32,23):dim?C(164,146,119):t.Hovered?Color.white:C(232,213,186);
            }
            if (loungeCornicePlaqueText != null)
            {
                string sub = hubTab == DollHubTab.Archive
                    ? "ELMO CABIN // 心智卷宗与声纹"
                    : (hubTab == DollHubTab.Gift
                        ? "ELMO CABIN // 心智契合与赠礼"
                        : (hubTab == DollHubTab.Pack
                            ? "ELMO CABIN // 专属战术携行包"
                            : "ELMO CABIN // 步入式衣帽间"));
                string caption = ExiliumTypography.Display(sub);
                loungeCornicePlaqueText.font = WardrobeTypeface.ForLabel(caption, techFont, font);
                loungeCornicePlaqueText.text = caption;
            }
        }

        internal void SwitchDollHubSubTab(DollHubTab nextTab)
        {
            if (nextTab == DollHubTab.Gift || nextTab == DollHubTab.Pack)
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                EnqueueSystemToast(
                    nextTab == DollHubTab.Pack ? "整备室携行包" : "赠礼与铭契",
                    "暂未实装",
                    nextTab == DollHubTab.Pack ? "战局内近身按 F 可正常使用战局背包" : "Demo 版暂未开放赠礼与铭契功能",
                    "muted");
                return;
            }
            if ((nextTab == DollHubTab.Gift || nextTab == DollHubTab.Pack) && loungeChoice?.Character != null && !DollAffinityStore.IsPlayableDollId(loungeChoice.Character.id))
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                EnqueueSystemToast("提示", nextTab == DollHubTab.Pack ? "指挥官背包请直接通过游戏主界面【装备】整理" : "指挥官素体无需赠礼互动", "", "muted");
                return;
            }
            if (hubTab == nextTab) return;

            PlayUiSfx(ElmoSfx.FolderTabFlip, 0.74f);
            if (nextTab == DollHubTab.Archive)
                PlayUiSfx(ElmoSfx.DossierPaper, 0.64f);

            StopVoiceAudition();
            float dir = (int)nextTab > (int)hubTab ? 26f : -26f;
            hubTab = nextTab;
            if (hubTab == DollHubTab.Archive)
                dossierVoiceCategory = "all";
            if (hubTab == DollHubTab.Gift)
            {
                favRailCurrentX = 0f;
                favRailTargetX = 0f;
                stashPageIdx = 0;
            }

            SyncLoungeFolderTabs(instant: false);
            RefreshTopGantryState();
            RenderActiveLoungeSubpage(keepScroll: false, animateSlide: true, slideDir: dir);
        }

        private void RenderActiveLoungeSubpage(bool keepScroll, bool animateSlide, float slideDir)
        {
            if (loungeSubpageHost == null) return;

            const float viewW = LogicW;
            const float viewH = StageH - 66f; // 734px

            outfitDrawers.Clear();
            dossierSlips.Clear();
            giftCardNodes.Clear();
            outfitAccessoryDock = null;
            outfitAccessoryContentGroup = null;
            lastCoverFlowActiveIdx = -999;
            dossierSlipsScroll = null;
            dossierNowTrackTitle = null;
            dossierNowTrackLyric = null;
            dossierNowEq = null;
            giftShowcaseHost = null;
            favRailTrack = null;
            covenantStageLayers = null;
            gentleRulesPopoverGroup = null;
            gentleRulesHovered = false;

            if (animateSlide && activeLoungeSubpage != null)
            {
                if (outgoingLoungeSubpage != null)
                {
                    outgoingLoungeSubpage.gameObject.SetActive(false);
                    Object.Destroy(outgoingLoungeSubpage.gameObject);
                }
                outgoingLoungeSubpage = activeLoungeSubpage;
                outgoingLoungeGroup = activeLoungeGroup;
                if (outgoingLoungeGroup != null)
                {
                    outgoingLoungeGroup.interactable = false;
                    outgoingLoungeGroup.blocksRaycasts = false;
                }

                activeLoungeSubpage = Box(loungeSubpageHost, "LoungeSub_" + hubTab, 0, 0, viewW, viewH);
                activeLoungeGroup = activeLoungeSubpage.gameObject.AddComponent<CanvasGroup>();
                activeLoungeGroup.alpha = 0f;
                loungeSubpageAnimElapsed = 0f;
                loungeSubpageDirX = slideDir;
            }
            else
            {
                if (outgoingLoungeSubpage != null)
                {
                    outgoingLoungeSubpage.gameObject.SetActive(false);
                    Object.Destroy(outgoingLoungeSubpage.gameObject);
                    outgoingLoungeSubpage = null;
                    outgoingLoungeGroup = null;
                }
                if (activeLoungeSubpage == null)
                {
                    activeLoungeSubpage = Box(loungeSubpageHost, "LoungeSub_" + hubTab, 0, 0, viewW, viewH);
                    activeLoungeGroup = activeLoungeSubpage.gameObject.AddComponent<CanvasGroup>();
                }
                else
                {
                    Clear(activeLoungeSubpage);
                    activeLoungeSubpage.name = "LoungeSub_" + hubTab;
                }
                activeLoungeSubpage.anchoredPosition = Vector2.zero;
                activeLoungeGroup.alpha = 1f;
                activeLoungeGroup.interactable = true;
                activeLoungeGroup.blocksRaycasts = true;
                loungeSubpageAnimElapsed = 99f;
            }

            switch (hubTab)
            {
                case DollHubTab.Archive:
                    BuildLoungeDossierSubpage(activeLoungeSubpage, viewW, viewH);
                    break;
                case DollHubTab.Gift:
                    BuildLoungeGiftSubpage(activeLoungeSubpage, viewW, viewH, keepScroll);
                    break;
                case DollHubTab.Pack:
                    BuildLoungePackSubpage(activeLoungeSubpage, viewW, viewH);
                    break;
                default:
                    BuildLoungeWardrobeSubpage(activeLoungeSubpage, viewW, viewH);
                    break;
            }
        }

        // ====================================================================================================
        // SUBPAGE 02: WALK-IN COVERFLOW WARDROBE (`衣装` — 540×562 Revolving Closet + 102px Suede Valet Drawer)
        // ====================================================================================================
        private void BuildLoungeWardrobeSubpage(RectTransform subpage, float viewW, float viewH)
        {
            outfitDrawers.Clear();
            if (loungeChoice?.Character == null) return;

            var ch = loungeChoice.Character;
            var skins = ch.skins ?? Array.Empty<WardrobeSkin>();
            if (skins.Length == 0) return;

            const float padX = 32f;
            const float innerW = 1144f; // 1208 - 64
            const float cabinetY = 8f;
            const float cabinetH = 562f;

            var cabinet = Box(subpage, "AtelierWardrobeCabinet", padX, cabinetY, innerW, cabinetH);
            var wheelHit = cabinet.gameObject.AddComponent<Image>();
            wheelHit.color = new Color(1f, 1f, 1f, 0.002f);
            wheelHit.raycastTarget = true;
            var wheel = cabinet.gameObject.AddComponent<Gfl2WheelCatcher>();
            wheel.Cooldown = 0.20f;
            wheel.OnStep = StepLoungeCoverFlow;

            var orbitStage = Box(cabinet, "CoverFlowOrbitStage", 0, 0, innerW, cabinetH);
            var sq = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, ch.id);
            var sqLogo = ThemeTexture(sq.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");

            for (int i = 0; i < skins.Length; i++)
            {
                var sk = skins[i];
                string outfitName = ExiliumLanguage.Clothing(ch.id + "/" + sk.id, sk.name);
                string codeStr = (i + 1).ToString("00");

                var door = Box(orbitStage, "WardrobeDoor_" + sk.id, 302f, 0f, 540f, cabinetH);
                door.gameObject.AddComponent<RectMask2D>();
                var dGroup = door.gameObject.AddComponent<CanvasGroup>();

                // Dark smoked-walnut backing for closed doors
                Image(door, "ClosedBacking", 0, 0, 540f, cabinetH, C(20, 16, 14));
                Stretch(Gfl2Cast.As<RectTransform>(door.Find("ClosedBacking")));

                // Layer 0 (Expanded): 3D Smoked-Walnut Closet Recess + 3000K Warm Ceiling Cone (`540×562` exact @2x!)
                var back9s = V5Sliced(door, "ClosetHeroBack", 0, 0, 540f, cabinetH,
                    "atelier_wardrobe_back", new Vector4(88f, 88f, 88f, 88f), Color.white);
                Stretch(back9s.rectTransform);

                // Etched Brass Faction Crest on Rear Walnut Wall
                RawImage crestRaw = null;
                if (sqLogo != null)
                {
                    crestRaw = ContainRaw(door, "CoutureCrest", sqLogo, 338f, 52f, 152f, 152f, new Color(0.95f, 0.82f, 0.62f, 0.065f));
                }

                // Layer 1: Inner Recess Clipping Viewport + 100% Uniform-Scale Uncropped Official Standee!
                // Dedicated RectMask2D inset inside the wooden stile / bezel walls guarantees ZERO pixels ever poke outside any door!
                var sampleChoice = FirstVariantChoice(ch, sk);
                if (sampleChoice != null)
                    plugin.Catalog.Prefetch(sampleChoice.Id);

                StandeeAnchorSpec standAnchor = StandeeAnchorSpec.Identity;
                var tallTex = (sampleChoice != null ? FullStandeeTexture(sampleChoice, out standAnchor) : null) ?? HeadTexture(ch, sk);

                var standVp = Box(door, "StandeeViewport", 20f, 24f, 500f, cabinetH - 42f);
                standVp.gameObject.AddComponent<RectMask2D>();

                RawImage standRaw = null;
                if (tallTex != null)
                {
                    standRaw = Box(standVp, "StandeeRaw", 0, 0, 260f, 520f).gameObject.AddComponent<RawImage>();
                    standRaw.texture = tallTex;
                    standRaw.raycastTarget = false;
                }

                // 3000K Awakening Soffit Flare + Warm Dressing Light Curtain
                var soffitFlare = Image(door, "SoffitFlare", 48f, 36f, 444f, 12f, Color.clear);
                var curtainBox = Box(door, "DressingCurtain", 48f, 44f, 444f, 140f);
                var curtain = curtainBox.gameObject.AddComponent<Gfl2SweepBeamGraphic>();
                curtain.SetBeamColors(new Color(1f, 0.88f, 0.64f, 0.36f), Color.clear);
                curtainBox.gameObject.SetActive(false);

                // Collapsed Door Pull-Stile (`36px` wide Smoked-Walnut & Brass Pull-Handle Stile)
                // IMPORTANT: pivot MUST be (0.5, 0.5) so `localScale.x = -1` mirrors in-place on right-side doors (`rel > 0`)!
                var stileBox = Box(door, "DoorPullStile", 0, 0, 36f, cabinetH);
                var stile9s = V5Sliced(stileBox, "StileWood", 0, 0, 36f, cabinetH,
                    "atelier_closed_door_stile", new Vector4(0f, 64f, 0f, 64f), new Color(0.86f, 0.84f, 0.82f, 1f));
                stile9s.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                Stretch(stile9s.rectTransform);
                var stileBadge = Chamfer(stileBox, "StileCodeBadge", 4f, 14f, 28f, 20f,
                    C(23, 18, 14, 240), C(16, 12, 10, 245), C(218, 182, 128, 110), 2f, 2f, 1f).rectTransform;
                var stileCodeTxt = V5Label(stileBadge, "Code", codeStr, 0, 0, 28f, 20f, 10, C(226, 196, 150), TextAnchor.MiddleCenter, true, tech: true, minFitDelta: 0);

                // Top Brass Runner Pip on Closed Doors
                var runnerPip = Image(door, "RunnerPip", 0, 0, 540f, 2.5f, new Color(0.86f, 0.72f, 0.50f, 0.45f));

                // Collapsed Bottom Smoked-Glass Label
                var colFoot = Box(door, "CollapsedFoot", 0, cabinetH - 96f, 180f, 96f);
                var colFootGroup = colFoot.gameObject.AddComponent<CanvasGroup>();
                colFootGroup.blocksRaycasts = false;
                var colVig = Box(colFoot, "Vig", 0, 0, 180f, 96f).gameObject.AddComponent<Gfl2VignetteGraphic>();
                Stretch(colVig.rectTransform);
                colVig.SetStops(Color.clear, new Color(0.05f, 0.04f, 0.03f, 0.78f), new Color(0.05f, 0.04f, 0.03f, 0.96f), 0.42f);
                var colSavedDot = V5Label(colFoot, "SavedDot", "● 在穿", 14f, 44f, 140f, 18f, 10, C(234, 179, 102), TextAnchor.MiddleLeft, true);
                var colNameTxt = V5Label(colFoot, "ColName", outfitName, 14f, 64f, 148f, 24f, 13, C(208, 192, 172), TextAnchor.MiddleLeft, true);

                // Layer 2 (Expanded): Front Mitered Walnut-Brass Bezel & Threshold Sill (`540×562` exact @2x!)
                var front9s = V5Sliced(door, "ClosetHeroFrontBezel", 0, 0, 540f, cabinetH,
                    "atelier_wardrobe_front_bezel", new Vector4(88f, 88f, 88f, 88f), Color.white);
                Stretch(front9s.rectTransform);

                // Layer 3 (Expanded): Bespoke Stitched Cream-Linen & 2-Rivet Brass Garment Tailor Tag (`292×84` EXACT @2x!)
                var plaque = Box(door, "AtelierGarmentPlaque", 34f, cabinetH - 116f, 292f, 84f);
                plaque.gameObject.AddComponent<RectMask2D>();
                var plaqueGroup = plaque.gameObject.AddComponent<CanvasGroup>();
                plaqueGroup.blocksRaycasts = false;
                V5Raw(plaque, "TailorTagBg", 0, 0, 292f, 84f, "atelier_tailor_tag", Color.white);

                V5Label(plaque, "Serial", "NO." + codeStr + " // ATELIER", 34f, 9f, 152f, 18f, 10, C(125, 100, 72), TextAnchor.MiddleLeft, true, tech: true);
                var statePill = Box(plaque, "StateChip", 204f, 9f, 74f, 18f);
                var stateBg = Image(statePill, "Bg", 0, 0, 74f, 18f, C(52, 39, 28, 34));
                var stateTxt = V5Label(statePill, "Txt", "当前穿戴", 2f, 0, 70f, 18f, 10, C(92, 68, 43), TextAnchor.MiddleCenter, true);

                V5Label(plaque, "Title", outfitName, 34f, 29f, 244f, 28f, 18, C(29, 22, 18), TextAnchor.MiddleLeft, true);
                var metaTxt = V5Label(plaque, "Meta", "", 34f, 57f, 244f, 18f, 11, C(107, 86, 64), TextAnchor.MiddleLeft, true);

                var plaqueGlint = Image(plaque, "Glint", -70f, 0f, 56f, 84f, new Color(1f, 0.96f, 0.86f, 0f));

                var drt = new OutfitDrawerRuntime
                {
                    Index = i,
                    Skin = sk,
                    Root = door,
                    Group = dGroup,
                    BackFrame9s = back9s,
                    FrontBezel9s = front9s,
                    ClosedStile9s = stile9s,
                    StileBox = stileBox,
                    StileCodeText = stileCodeTxt,
                    RunnerPip = runnerPip,
                    CrestRaw = crestRaw,
                    StandeeViewport = standVp,
                    StandeeTex = tallTex,
                    StandeeRaw = standRaw,
                    Anchor = standAnchor,
                    CollapsedFootGroup = colFootGroup,
                    CollapsedFootBox = colFoot,
                    CollapsedSavedDot = colSavedDot,
                    CollapsedNameText = colNameTxt,
                    TailorPlaqueBox = plaque,
                    TailorPlaqueGroup = plaqueGroup,
                    PlaqueStateBg = stateBg,
                    PlaqueStateText = stateTxt,
                    PlaqueMetaText = metaTxt,
                    PlaqueGlintImg = plaqueGlint,
                    SoffitFlareImg = soffitFlare,
                    DressingCurtain = curtain,
                    DressingCurtainBox = curtainBox
                };
                outfitDrawers.Add(drt);

                var hov = door.gameObject.AddComponent<Gfl2HoverCallbacks>();
                hov.OnEnter = () => drt.Hovered = true;
                hov.OnExit = () => drt.Hovered = false;

                var btn = HitButton(door);
                var capSkin = sk;
                btn.onClick.AddListener(() => SelectLoungeOutfitDrawer(capSkin));
            }

            // Left & Right Brushed-Brass Carousel Step Chevrons (`34 × 76`) when 2+ outfits exist
            if (skins.Length > 1)
            {
                BuildCoverFlowStepButton(cabinet, "StepPrev", 4f, (cabinetH - 76f) * 0.5f, "‹", -1);
                BuildCoverFlowStepButton(cabinet, "StepNext", innerW - 38f, (cabinetH - 76f) * 0.5f, "›", +1);
            }

            ComputeCoverFlowOrbitTargets(instant: true);
            SyncWardrobeAccordionVisualsOnly();

            // Permanently Reserved 102px Smoked-Walnut & Espresso-Suede Valet Drawer (`0.0px` Layout Jump!)
            float trayY = cabinetY + cabinetH + 14f; // y = 584, ends at 686 <= 734
            outfitAccessoryDock = Box(subpage, "CoutureAccessoryConsole", padX, trayY, innerW, 102f);
            RebuildWardrobeAccessoryTray(animateSwap: false);
        }

        private void BuildCoverFlowStepButton(RectTransform parent, string name, float x, float y, string glyph, int delta)
        {
            var box = Chamfer(parent, name, x, y, 34f, 76f,
                C(24, 18, 15, 168), C(16, 12, 10, 198), C(212, 174, 118, 68), 5f, 5f, 1f, null, true).rectTransform;
            V5Label(box, "Glyph", glyph, 0, -2f, 34f, 76f, 24, C(232, 196, 144, 196), TextAnchor.MiddleCenter);
            var btn = Button(box, C(46, 34, 26, 220), false);
            int capDelta = delta;
            btn.onClick.AddListener(() => StepLoungeCoverFlow(capDelta));
        }

        private void StepLoungeCoverFlow(int delta)
        {
            int n = outfitDrawers.Count;
            if (n <= 1 || loungeChoice == null) return;
            int curIdx = 0;
            for (int i = 0; i < n; i++)
            {
                if (outfitDrawers[i].Skin == loungeChoice.Skin)
                {
                    curIdx = i;
                    break;
                }
            }
            int nextIdx = (curIdx + delta + n) % n;
            SelectLoungeOutfitDrawer(outfitDrawers[nextIdx].Skin);
        }

        private void SelectLoungeOutfitDrawer(WardrobeSkin sk)
        {
            if (sk == null || loungeChoice?.Character == null) return;
            if (loungeChoice.Skin == sk) return;

            var nextChoice = FirstVariantChoice(loungeChoice.Character, sk);
            if (nextChoice == null) return;

            PlayUiSfx(ElmoSfx.ClosetGlide, 0.76f);
            loungeChoice = nextChoice;
            auditionSelectedChoiceId = nextChoice.Id;
            try { plugin.PreviewWardrobeChoice(nextChoice.Id); } catch { }

            for (int i = 0; i < outfitDrawers.Count; i++)
            {
                if (outfitDrawers[i].Skin == sk)
                    outfitDrawers[i].AwakeningTimer = 0f;
            }

            RefreshTopGantryState();
            SyncWardrobeAccordionVisualsOnly();
            RebuildWardrobeAccessoryTray(animateSwap: true);

            EnqueueSystemToast("试穿切换",
                ExiliumLanguage.Active
                    ? ExiliumLanguage.Display(loungeChoice.Character.name) + " → " + ExiliumLanguage.Clothing(loungeChoice.Character.id + "/" + sk.id, sk.name)
                    : loungeChoice.Character.name + " → 「" + sk.name + "」",
                ExiliumLanguage.Choice("脚步声学：", "Footsteps: ") + ExiliumLanguage.Display(WardrobeCatalog.DescribeFootwear(sk.footwear)),
                "accent");
        }

        private void ComputeCoverFlowOrbitTargets(bool instant, float dt = 0.016f)
        {
            int n = outfitDrawers.Count;
            if (n == 0) return;

            const float stageCenterX = 1144f * 0.5f; // 572px
            int activeIdx = 0;
            for (int i = 0; i < n; i++)
            {
                if (outfitDrawers[i].Skin == loungeChoice?.Skin)
                {
                    activeIdx = i;
                    break;
                }
            }

            for (int i = 0; i < n; i++)
            {
                var d = outfitDrawers[i];
                int rel;
                if (n <= 3)
                {
                    rel = i - activeIdx;
                }
                else
                {
                    rel = (i - activeIdx + n) % n;
                    if (rel > n / 2) rel -= n;
                }

                bool isExp = rel == 0;
                int absRel = Mathf.Abs(rel);

                float targetOffsetX, targetTop, targetW, targetH, targetAlpha, ringBright;
                if (isExp)
                {
                    targetOffsetX = 0f;
                    targetTop = 0f;
                    targetW = 540f;
                    targetH = 562f;
                    targetAlpha = 1f;
                    ringBright = 1f;
                }
                else if (absRel == 1)
                {
                    targetOffsetX = rel < 0 ? -316f : 316f;
                    targetTop = 32f;
                    targetW = 180f;
                    targetH = 498f;
                    targetAlpha = 1f;
                    ringBright = 0.86f;
                }
                else if (absRel == 2)
                {
                    targetOffsetX = rel < 0 ? -432f : 432f;
                    targetTop = 64f;
                    targetW = 166f;
                    targetH = 438f;
                    targetAlpha = 1f;
                    ringBright = 0.70f;
                }
                else
                {
                    targetOffsetX = rel < 0 ? -180f : 180f;
                    targetTop = 92f;
                    targetW = 148f;
                    targetH = 380f;
                    targetAlpha = 0f;
                    ringBright = 0.45f;
                }

                float targetX = stageCenterX + targetOffsetX - targetW * 0.5f;
                float wantBlend = isExp ? 1f : 0f;
                float wantHover = (!isExp && targetAlpha > 0.5f && d.Hovered) ? 1f : 0f;
                float wantTop = targetTop - wantHover * 8f;

                if (!instant)
                {
                    bool settled =
                        Mathf.Abs(d.CurX - targetX) < 0.05f &&
                        Mathf.Abs(d.CurY - wantTop) < 0.05f &&
                        Mathf.Abs(d.CurW - targetW) < 0.05f &&
                        Mathf.Abs(d.CurH - targetH) < 0.05f &&
                        Mathf.Abs(d.CurAlpha - targetAlpha) < 0.002f &&
                        Mathf.Abs(d.ActiveBlend - wantBlend) < 0.002f &&
                        Mathf.Abs(d.HoverBlend - wantHover) < 0.002f &&
                        d.AwakeningTimer >= 0.74f;
                    if (settled)
                        continue;

                    float k = Mathf.Clamp01(dt * 11.2f);
                    d.CurX = Mathf.MoveTowards(Mathf.Lerp(d.CurX, targetX, k), targetX, 0.04f);
                    d.CurY = Mathf.MoveTowards(Mathf.Lerp(d.CurY, wantTop, k), wantTop, 0.04f);
                    d.CurW = Mathf.MoveTowards(Mathf.Lerp(d.CurW, targetW, k), targetW, 0.04f);
                    d.CurH = Mathf.MoveTowards(Mathf.Lerp(d.CurH, targetH, k), targetH, 0.04f);
                    d.CurAlpha = Mathf.MoveTowards(d.CurAlpha, targetAlpha, dt / 0.28f);
                    d.ActiveBlend = Mathf.MoveTowards(d.ActiveBlend, wantBlend, dt / 0.32f);
                    d.HoverBlend = Mathf.MoveTowards(d.HoverBlend, wantHover, dt / 0.18f);
                }
                else
                {
                    d.CurX = targetX;
                    d.CurY = wantTop;
                    d.CurW = targetW;
                    d.CurH = targetH;
                    d.CurAlpha = targetAlpha;
                    d.ActiveBlend = wantBlend;
                    d.HoverBlend = wantHover;
                }

                d.Root.anchoredPosition = new Vector2(d.CurX, -d.CurY);
                d.Root.sizeDelta = new Vector2(d.CurW, d.CurH);
                if (d.Group != null)
                {
                    d.Group.alpha = d.CurAlpha;
                    d.Group.blocksRaycasts = d.CurAlpha > 0.25f;
                    d.Group.interactable = d.CurAlpha > 0.25f;
                }

                float b = d.ActiveBlend;
                float openAlpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((b - 0.15f) / 0.85f));
                float closedAlpha = 1f - openAlpha;
                bool rightSide = rel > 0;

                if (d.BackFrame9s != null) d.BackFrame9s.color = new Color(1f, 1f, 1f, openAlpha);
                if (d.FrontBezel9s != null) d.FrontBezel9s.color = new Color(1f, 1f, 1f, openAlpha);
                if (d.CrestRaw != null) d.CrestRaw.color = new Color(0.95f, 0.82f, 0.62f, 0.065f * openAlpha);
                if (d.RunnerPip != null)
                {
                    d.RunnerPip.rectTransform.sizeDelta = new Vector2(d.CurW, 2.5f);
                    d.RunnerPip.color = new Color(0.86f, 0.72f, 0.50f, 0.48f * closedAlpha);
                }

                // Closed Stile positioned on outer edge (left edge when rel < 0, right edge when rel > 0)
                if (d.StileBox != null && d.ClosedStile9s != null)
                {
                    d.StileBox.anchoredPosition = new Vector2(rightSide ? (d.CurW - 36f) : 0f, 0f);
                    d.StileBox.sizeDelta = new Vector2(36f, d.CurH);
                    d.ClosedStile9s.rectTransform.localScale = new Vector3(rightSide ? -1f : 1f, 1f, 1f);
                    d.ClosedStile9s.color = new Color(0.86f, 0.84f, 0.82f, closedAlpha);
                    if (d.StileCodeText != null)
                        d.StileCodeText.color = new Color(0.89f, 0.77f, 0.59f, closedAlpha);
                }

                // Inner Recess Clipping Viewport + 100% Uniform-Scale Uncropped Standee
                // Inset inside wooden stile (`32px` on closed edge) and walnut bezel (`20px` L/R, `24px` top, `18px` bottom when open)
                float vpLeft = Mathf.Lerp(rightSide ? 2f : 32f, 20f, openAlpha);
                float vpRight = Mathf.Lerp(rightSide ? (d.CurW - 32f) : (d.CurW - 2f), d.CurW - 20f, openAlpha);
                float vpTop = Mathf.Lerp(3f, 24f, openAlpha);
                float vpBot = Mathf.Lerp(d.CurH - 2f, d.CurH - 18f, openAlpha);
                float vpW = Mathf.Max(24f, vpRight - vpLeft);
                float vpH = Mathf.Max(48f, vpBot - vpTop);

                if (d.StandeeViewport != null)
                {
                    d.StandeeViewport.anchoredPosition = new Vector2(vpLeft, -vpTop);
                    d.StandeeViewport.sizeDelta = new Vector2(vpW, vpH);
                }

                if (d.StandeeRaw != null && d.StandeeTex != null && d.StandeeTex.height > 0)
                {
                    float aspect = (float)d.StandeeTex.width / d.StandeeTex.height;
                    float desiredTallH = Mathf.Lerp(520f, 554f, openAlpha) * (1f + d.HoverBlend * 0.022f);
                    float desiredTopY = Mathf.Lerp(14f, 8f, openAlpha);
                    float dh = desiredTallH / Mathf.Max(0.18f, d.Anchor.TcFracH);
                    float dw = dh * aspect;
                    float sx = vpW * 0.5f - dw * d.Anchor.FocalX;
                    float sy = desiredTopY - dh * d.Anchor.TcTopY;
                    d.StandeeRaw.rectTransform.anchoredPosition = new Vector2(sx, -sy);
                    d.StandeeRaw.rectTransform.sizeDelta = new Vector2(dw, dh);

                    float lum = Mathf.Lerp(ringBright * 0.52f + d.HoverBlend * 0.18f, 1f, openAlpha);
                    d.StandeeRaw.color = new Color(lum, lum * Mathf.Lerp(0.96f, 1f, openAlpha), lum * Mathf.Lerp(0.92f, 1f, openAlpha), 1f);
                }

                // Collapsed Bottom Label
                if (d.CollapsedFootGroup != null && d.CollapsedFootBox != null)
                {
                    d.CollapsedFootGroup.alpha = Mathf.Clamp01(1f - b * 2.2f);
                    float footW = rightSide ? Mathf.Max(48f, d.CurW - 36f) : d.CurW;
                    d.CollapsedFootBox.anchoredPosition = new Vector2(0f, -(d.CurH - 96f));
                    d.CollapsedFootBox.sizeDelta = new Vector2(footW, 96f);
                    float padL = rel < 0 ? 42f : 12f;
                    float txtW = Mathf.Max(48f, d.CurW - 52f);
                    if (d.CollapsedSavedDot != null)
                    {
                        d.CollapsedSavedDot.rectTransform.anchoredPosition = new Vector2(padL, -42f);
                        if (Mathf.Abs(d.CollapsedSavedDot.rectTransform.sizeDelta.x - txtW) > 0.5f)
                            d.CollapsedSavedDot.rectTransform.sizeDelta = new Vector2(txtW, 20f);
                    }
                    if (d.CollapsedNameText != null)
                    {
                        d.CollapsedNameText.rectTransform.anchoredPosition = new Vector2(padL, -62f);
                        if (Mathf.Abs(d.CollapsedNameText.rectTransform.sizeDelta.x - txtW) > 0.5f)
                            d.CollapsedNameText.rectTransform.sizeDelta = new Vector2(txtW, 26f);
                    }
                }

                // Expanded Tailor Tag (`292×84` fixed native ratio, smooth spring rise)
                if (d.TailorPlaqueGroup != null && d.TailorPlaqueBox != null)
                {
                    float pAlpha = Mathf.Clamp01((b - 0.55f) / 0.45f);
                    d.TailorPlaqueGroup.alpha = pAlpha;
                    float rise = Mathf.Lerp(12f, 0f, ElmoMotion.EaseSuppleOut(pAlpha));
                    d.TailorPlaqueBox.anchoredPosition = new Vector2(34f, -(d.CurH - 116f + rise));
                }

                // 3000K Awakening Light Ignition VFX
                if (d.AwakeningTimer < 0.72f)
                {
                    d.AwakeningTimer += dt;
                    float u = Mathf.Clamp01(d.AwakeningTimer / 0.68f);
                    if (d.SoffitFlareImg != null)
                    {
                        float fa = Mathf.Sin(u * Mathf.PI) * 0.85f;
                        d.SoffitFlareImg.color = new Color(1f, 0.88f, 0.62f, fa);
                    }
                    if (d.DressingCurtainBox != null)
                    {
                        d.DressingCurtainBox.gameObject.SetActive(u < 0.98f);
                        d.DressingCurtainBox.anchoredPosition = new Vector2(48f, -Mathf.Lerp(24f, 360f, ElmoMotion.EaseOutCubic(u)));
                        if (d.DressingCurtain != null)
                            d.DressingCurtain.SetBeamColors(new Color(1f, 0.90f, 0.68f, (1f - u) * 0.42f), Color.clear);
                    }
                    if (d.PlaqueGlintImg != null)
                    {
                        float gu = Mathf.Clamp01((d.AwakeningTimer - 0.10f) / 0.52f);
                        d.PlaqueGlintImg.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(-64f, 310f, gu), 0f);
                        d.PlaqueGlintImg.color = new Color(1f, 0.97f, 0.88f, Mathf.Sin(gu * Mathf.PI) * 0.55f);
                    }
                    if (d.AwakeningTimer >= 0.72f)
                    {
                        if (d.SoffitFlareImg != null) d.SoffitFlareImg.color = Color.clear;
                        if (d.DressingCurtainBox != null && d.DressingCurtainBox.gameObject.activeSelf)
                            d.DressingCurtainBox.gameObject.SetActive(false);
                        if (d.PlaqueGlintImg != null) d.PlaqueGlintImg.color = Color.clear;
                        d.AwakeningTimer = 99f;
                    }
                }
            }

            // Z-order ONLY when activeIdx changes or on initial build (avoids invalidating uGUI hierarchy batching every frame!)
            if (instant || lastCoverFlowActiveIdx != activeIdx)
            {
                lastCoverFlowActiveIdx = activeIdx;
                var zSorted = outfitDrawers
                    .OrderByDescending(d =>
                    {
                        int r = n <= 3 ? Mathf.Abs(d.Index - activeIdx) : Mathf.Min((d.Index - activeIdx + n) % n, (activeIdx - d.Index + n) % n);
                        return r;
                    })
                    .ToList();
                for (int z = 0; z < zSorted.Count; z++)
                    zSorted[z].Root.SetSiblingIndex(z);
            }
        }

        internal void SyncWardrobeAccordionVisualsOnly()
        {
            if (outfitDrawers.Count == 0 || loungeChoice == null) return;
            bool dirty = HasUnsavedHubOutfit;

            for (int i = 0; i < outfitDrawers.Count; i++)
            {
                var d = outfitDrawers[i];
                bool isSavedSkin = committedHubChoice != null &&
                                   committedHubChoice.Character == loungeChoice.Character &&
                                   committedHubChoice.Skin == d.Skin;

                if (d.CollapsedSavedDot != null)
                    d.CollapsedSavedDot.gameObject.SetActive(isSavedSkin);

                bool showCommitted = isSavedSkin && !dirty;
                if (d.PlaqueStateBg != null)
                    d.PlaqueStateBg.color = showCommitted ? C(52, 39, 28, 36) : C(184, 93, 30, 240);
                if (d.PlaqueStateText != null)
                {
                    d.PlaqueStateText.text = ExiliumLanguage.Display(showCommitted ? "当前穿戴" : "试穿预览");
                    d.PlaqueStateText.color = showCommitted ? C(92, 68, 43) : C(255, 250, 242);
                }

                var grps = d.Skin.groups ?? Array.Empty<WardrobeGroup>();
                string footDesc = ExiliumLanguage.Display(WardrobeCatalog.DescribeFootwear(d.Skin.footwear));
                if (d.PlaqueMetaText != null)
                {
                    d.PlaqueMetaText.text = grps.Length > 0
                        ? (grps.Length + ExiliumLanguage.Choice(" 组可调配饰 · ", grps.Length == 1 ? " accessory group · " : " accessory groups · ") + footDesc)
                        : (ExiliumLanguage.Choice("一体成衣剪裁 · ", "One-piece outfit · ") + footDesc);
                }
            }
        }

        private void RebuildWardrobeAccessoryTray(bool animateSwap)
        {
            if (outfitAccessoryDock == null || loungeChoice?.Skin == null) return;
            Clear(outfitAccessoryDock);

            const float dockW = 1144f;
            const float dockH = 102f;
            var activeSkin = loungeChoice.Skin;
            var groups = activeSkin.groups ?? Array.Empty<WardrobeGroup>();
            bool onePiece = groups.Length == 0;

            // Smoked-Walnut & Espresso-Suede Console Shell
            var shell = Chamfer(outfitAccessoryDock, "ValetShell", 0, 0, dockW, dockH,
                onePiece ? C(20, 15, 13, 165) : C(24, 18, 15, 228),
                onePiece ? C(14, 11, 10, 195) : C(15, 11, 10, 244),
                onePiece ? C(206, 168, 114, 42) : C(218, 180, 124, 88),
                5f, 5f, 1f).rectTransform;
            Image(shell, "TopBrassLip", 12f, 0f, dockW - 24f, 1.5f,
                onePiece ? new Color(0.85f, 0.71f, 0.49f, 0.22f) : new Color(0.85f, 0.71f, 0.49f, 0.44f));

            var content = Box(shell, "ValetContent", 0, 0, dockW, dockH);
            outfitAccessoryContentGroup = content.gameObject.AddComponent<CanvasGroup>();

            if (onePiece)
            {
                string footDesc = WardrobeCatalog.DescribeFootwear(activeSkin.footwear);
                Image(content, "LeftHairline", 210f, 50.5f, 110f, 1f, new Color(0.83f, 0.68f, 0.46f, 0.28f));
                Image(content, "RightHairline", dockW - 320f, 50.5f, 110f, 1f, new Color(0.83f, 0.68f, 0.46f, 0.28f));
                V5Label(content, "OnePieceNote",
                    ExiliumLanguage.Choice("一体成衣剪裁 · 当前衣装无额外可拆装战术配饰 · 脚步声学：", "No removable accessories · Footsteps: ") + ExiliumLanguage.Display(footDesc),
                    330f, 34f, dockW - 660f, 34f, 12, C(184, 162, 136), TextAnchor.MiddleCenter, true);
            }
            else
            {
                // 3 Exact Zones: each option button is EXACT 96×30 (`atelier_acc_slider_tag` native 1:1!)
                // 3 options × 96 + 2 × 8 gap = 304px per zone; 3 zones × 304 + 2 × 56 corridor = 1024px centered in 1144px (padX = 60px)!
                const float zoneW = 304f;
                const float corridorW = 56f;
                const float startX = 60f;

                for (int gIdx = 0; gIdx < 3; gIdx++)
                {
                    float zx = startX + gIdx * (zoneW + corridorW);
                    if (gIdx > 0)
                    {
                        Image(content, "ZoneDiv_" + gIdx, zx - corridorW * 0.5f, 20f, 1f, 62f, new Color(0.83f, 0.68f, 0.46f, 0.24f));
                    }

                    var grp = gIdx < groups.Length ? groups[gIdx] : null;
                    var zoneBox = Box(content, "AccZone_" + gIdx, zx, 14f, zoneW, 74f);

                    string zTitle = grp != null ? ExiliumLanguage.Choice(grp.name + "配饰", ExiliumLanguage.Display(grp.name)) : "固定剪裁槽位";
                    V5Label(zoneBox, "Idx", "0" + (gIdx + 1), 2f, 2f, 22f, 20f, 11, C(214, 169, 108), TextAnchor.MiddleLeft, true, tech: true);
                    V5Label(zoneBox, "Lbl", zTitle, 24f, 2f, zoneW - 26f, 20f, 12,
                        grp != null ? C(196, 174, 146) : C(128, 114, 98), TextAnchor.MiddleLeft, true);

                    int curOpt = (grp != null && loungeChoice.Variant?.parts != null && gIdx < loungeChoice.Variant.parts.Length)
                        ? loungeChoice.Variant.parts[gIdx]
                        : 0;

                    for (int oIdx = 0; oIdx < 3; oIdx++)
                    {
                        float ox = oIdx * (96f + 8f);
                        const float oy = 34f;
                        var opt = (grp?.options != null && oIdx < grp.options.Length) ? grp.options[oIdx] : null;

                        var slot = Box(zoneBox, "Opt_" + oIdx, ox, oy, 96f, 30f);
                        if (opt == null)
                        {
                            Chamfer(slot, "UnusedGroove", 0, 0, 96f, 30f,
                                C(12, 9, 8, 110), C(10, 8, 7, 120), C(206, 168, 114, 20), 4f, 4f, 1f);
                            V5Label(slot, "Dash", "—", 0, 0, 96f, 30f, 11, C(120, 106, 92, 96), TextAnchor.MiddleCenter);
                            continue;
                        }

                        bool active = curOpt == oIdx;
                        if (active)
                        {
                            // EXACT 96×30 `atelier_acc_slider_tag` — 0.00% distortion!
                            V5Raw(slot, "SilkSliderTag", 0, 0, 96f, 30f, "atelier_acc_slider_tag", Color.white, true);
                        }
                        else
                        {
                            Chamfer(slot, "SuedeGroove", 0, 0, 96f, 30f,
                                C(14, 10, 9, 175), C(10, 8, 7, 195), C(206, 168, 114, 38), 4f, 4f, 1f, null, true);
                        }

                        string optionName = ExiliumLanguage.Clothing(loungeChoice.Character.id + "/" + activeSkin.id + "/" + opt.id, opt.name);
                        var oTxt = V5Label(slot, "OptName", optionName, active ? 10f : 6f, 0f, active ? 80f : 84f, 30f, 12,
                            active ? C(31, 23, 18) : C(196, 180, 162), TextAnchor.MiddleCenter, active);
                        if (!active) AddCrispShadow(oTxt, Color.black);

                        var btn = HitButton(slot);
                        int capGrp = gIdx;
                        int capOpt = oIdx;
                        string capGrpName = grp.name;
                        string capOptName = optionName;
                        btn.onClick.AddListener(() => SelectLoungePartOption(capGrp, capOpt, capGrpName, capOptName));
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
            if (loungeChoice?.Character == null || loungeChoice.Skin == null) return;
            var nextVar = FindMatchingVariant(loungeChoice.Skin, loungeChoice.Variant, groupIdx, optIdx);
            if (nextVar == null) return;
            var nextChoice = plugin.Catalog.Find(loungeChoice.Character.id + "." + loungeChoice.Skin.id + "." + nextVar.id);
            if (nextChoice == null || nextChoice.Id == loungeChoice.Id) return;

            PlayUiSfx(ElmoSfx.AccSilkSnap, 0.76f);
            loungeChoice = nextChoice;
            try { plugin.PreviewWardrobeChoice(nextChoice.Id); } catch { }

            // Refresh Center Standee Texture if variant changed head/part preview
            var activeDrawer = outfitDrawers.FirstOrDefault(d => d.Skin == loungeChoice.Skin);
            if (activeDrawer != null)
            {
                var updatedTex = FullStandeeTexture(nextChoice, out StandeeAnchorSpec upAnc) ?? HeadTexture(nextChoice.Character, nextChoice.Skin);
                if (updatedTex != null && activeDrawer.StandeeRaw != null)
                {
                    activeDrawer.StandeeTex = updatedTex;
                    activeDrawer.StandeeRaw.texture = updatedTex;
                    activeDrawer.Anchor = upAnc;
                }
            }

            RefreshTopGantryState();
            SyncWardrobeAccordionVisualsOnly();
            RebuildWardrobeAccessoryTray(animateSwap: false);
            EnqueueSystemToast(ExiliumLanguage.Choice(grpName + "配饰", ExiliumLanguage.Display(grpName)),
                ExiliumLanguage.Active ? ExiliumLanguage.Display(loungeChoice.Character.name) + " · Equipped: " + optName
                                       : loungeChoice.Character.name + " · 已换装「" + optName + "」",
                "左侧 3D 素体已实时同步拆装", "accent");
        }

        // ====================================================================================================
        // SUBPAGE 03: ASYMMETRIC 70:30 DESK DOSSIER (`档案` — Tilted Jacket + 492×688 Clamped Clipboard + Frameless Voice Rail)
        // ====================================================================================================
        private void BuildLoungeDossierSubpage(RectTransform subpage, float viewW, float viewH)
        {
            dossierSlips.Clear();
            onAuditionPlaybackStateChanged = SyncDossierSlipsPlayingVisuals;
            if (loungeChoice?.Character == null) return;

            // Left-Center 704px: Layered Physical Dossier Spread (Tilted -1.8° Leather Envelope + 492×688 Clamped Clipboard)
            var spread = Box(subpage, "DossierDeskSpread", 32f, 12f, 704f, 688f);
            BuildDossierPhysicalSpread(spread, loungeChoice);

            // Right 412px (Stepped Down +28px): Opaque Smoked-Walnut & Espresso-Suede Acoustic Cabinet (blocks room backdrop bleed!)
            var voiceCabinet = Chamfer(subpage, "VoiceAcousticCabinet", 764f, 40f, 412f, 652f,
                C(28, 21, 18, 248), C(15, 11, 10, 253), C(212, 174, 118, 92), 8f, 8f, 1.2f, C(226, 188, 134, 145)).rectTransform;
            Image(voiceCabinet, "TopBrassInlay", 16f, 0f, 380f, 1.5f, new Color(0.88f, 0.73f, 0.50f, 0.52f));
            var voiceRail = Box(voiceCabinet, "VoiceCabinetInner", 16f, 14f, 380f, 624f);
            PopulateDossierFramelessVoiceRail(voiceRail, 380f, 624f, loungeChoice);
        }

        private void BuildDossierPhysicalSpread(RectTransform spread, WardrobeChoice choice)
        {
            var character = choice.Character;
            var archive = WardrobeArchiveStore.Get(plugin.Catalog.Root, character);
            string Field(string field, string original) => ExiliumLanguage.Term(field + "/" + character.id, original);
            var sq = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, character.id);
            var sqLogo = ThemeTexture(sq.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
            string codeSlug = character.id.Replace("gfl2.", "").Replace(".cn29186", "").ToUpperInvariant();

            // 1A. Tucked Left Dark-Walnut Cord-Tied Personnel Envelope Jacket (`262×624`, rotated -1.8° around bottom-right!)
            var jacket = Chamfer(spread, "PersonnelEnvelopeJacket", 8f, 32f, 262f, 624f,
                C(39, 31, 26), C(20, 15, 12), C(208, 170, 116, 76), 10f, 8f, 1f).rectTransform;
            jacket.pivot = new Vector2(1f, 0f);
            jacket.anchoredPosition = new Vector2(8f + 262f, -(32f + 624f));
            jacket.localEulerAngles = new Vector3(0f, 0f, 1.8f); // Tilts upper-left outward by -1.8°!

            // Inner perimeter stitch rule
            Chamfer(jacket, "InnerStitch", 9f, 9f, 244f, 606f, Color.clear, Color.clear, C(206, 168, 114, 48), 6f, 6f, 1f);

            V5Label(jacket, "JacketSerial", "ELMO // PERSONNEL JACKET", 24f, 28f, 190f, 16f, 10, C(216, 180, 128, 148), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(jacket, "JacketSquad", Field("faction", sq.name), 24f, 48f, 186f, 24f, 15, C(236, 220, 198, 205), TextAnchor.MiddleLeft, true);
            Image(jacket, "JacketRule", 24f, 78f, 54f, 2f, C(212, 170, 110, 115));

            if (sqLogo != null)
                ContainRaw(jacket, "EmbossedCrest", sqLogo, 18f, 210f, 154f, 154f, new Color(0.92f, 0.78f, 0.56f, 0.16f));

            // Brass String-Tie Eyelet Clasp
            var eyelet = Chamfer(jacket, "CordRivet", 24f, 434f, 22f, 22f,
                C(230, 198, 148), C(124, 92, 52), C(255, 238, 206, 160), 9f, 9f, 1f).rectTransform;
            Chamfer(eyelet, "Hole", 7f, 7f, 8f, 8f, C(32, 22, 14), C(32, 22, 14), C(90, 66, 38), 3f, 3f, 1f);
            Image(jacket, "CordString", 48f, 444f, 112f, 1.5f, new Color(0.78f, 0.62f, 0.39f, 0.55f));

            V5Label(jacket, "FootCode1", "ARCHIVE // " + codeSlug, 24f, 556f, 190f, 16f, 10, C(196, 166, 126, 110), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(jacket, "FootCode2", "B.R.I.E.F. VERIFIED", 24f, 574f, 190f, 16f, 10, C(196, 166, 126, 90), TextAnchor.MiddleLeft, true, tech: true);

            // 1B. Primary Hero: Physical Clamped Clipboard (`492 × 688` EXACT @2x `dossier_folio_clean` — Metal Clip OVER Cotton Paper!)
            const float cbW = 492f;
            const float cbH = 688f;
            var board = Box(spread, "DossierMainClipboard", 204f, 0f, cbW, cbH);

            // Soft contact drop-shadow behind clipboard onto jacket
            var dropShad = Box(board, "LeftDropShadow", -24f, 18f, 32f, cbH - 32f).gameObject.AddComponent<Gfl2VignetteGraphic>();
            dropShad.SetStops(Color.clear, new Color(0f, 0f, 0f, 0.42f), new Color(0f, 0f, 0f, 0.72f), 0.65f);

            // Photo Underlay (`left: 17.5%, top: 14.1%, width: 24.0%, height: 24.0%`) seated UNDER `dossier_folio_clean` 3D brass corners!
            float px = Mathf.Round(cbW * 0.175f);
            float py = Mathf.Round(cbH * 0.141f);
            float pw = Mathf.Round(cbW * 0.240f);
            float ph = Mathf.Round(cbH * 0.240f);
            var photoUnderlay = Box(board, "PhotoUnderlay", px, py, pw, ph);
            photoUnderlay.gameObject.AddComponent<RectMask2D>();
            Image(photoUnderlay, "PaperWarmBase", 0, 0, pw, ph, C(222, 210, 194));
            var ht = HeadTexture(character, choice.Skin);
            if (ht != null)
            {
                var pRaw = Box(photoUnderlay, "PhotoAv", 0, 0, pw, ph).gameObject.AddComponent<RawImage>();
                pRaw.raycastTarget = false;
                FitPortrait(pRaw, ht, 0.76f);
            }

            // EXACT 492×688 `dossier_folio_clean` (0.00% stretch — brass clip physically clamps top of paper!)
            V5Raw(board, "FolioCleanPlate", 0, 0, cbW, cbH, "dossier_folio_clean", Color.white);

            // Top-Right Personnel Registry Block (`left: 44.5%, right: 13.5%, top: 15.2%`)
            float hx = Mathf.Round(cbW * 0.445f);
            float hy = Mathf.Round(cbH * 0.152f);
            float hw = Mathf.Round(cbW * 0.420f);
            var idHdr = Box(board, "IdRegistry", hx, hy, hw, 158f);

            if (sqLogo != null)
                ContainRaw(idHdr, "CampStamp", sqLogo, hw - 36f, 2f, 34f, 34f, C(68, 50, 34, 88));

            V5Label(idHdr, "DollName", Field("doll", character.name), 0, 0, hw - 40f, 30f, 22, C(31, 24, 20), TextAnchor.MiddleLeft, true);
            V5Label(idHdr, "DollCode", "ELMO // " + codeSlug, 0, 30f, hw - 40f, 16f, 10, C(140, 112, 81), TextAnchor.MiddleLeft, true, tech: true);
            Image(idHdr, "TopRule", 0, 52f, hw, 1f, C(116, 92, 66, 64));

            BuildDossierCottonMetaRow(idHdr, 0, 60f, hw, "所属编制", Field("faction", sq.name), C(35, 27, 22), true);
            BuildDossierCottonMetaRow(idHdr, 0, 86f, hw, "标准武装", Field("profile_weapon", archive.weapon), C(35, 27, 22), true);
            BuildDossierCottonMetaRow(idHdr, 0, 112f, hw, "声优档案", Field("cv", archive.cv), C(158, 71, 24), false);

            // 3 Editorial Sections Inside Cream Cotton Sheet (`left: 17.8%` aligned flush with photo frame, cleanly inside paper rule!)
            float ex = Mathf.Round(cbW * 0.178f); // 88px
            float ey = Mathf.Round(cbH * 0.404f);
            float ew = Mathf.Round(cbW * 0.680f); // 335px
            float eh = Mathf.Round(cbH * 0.452f); // 311px

            var edScroll = new LockerList(board, "CottonEditorialScroll", ex, ey, ew, eh);
            float cw = ew - 10f;
            float cy = 2f;

            // Section 01: 心智侧写
            cy += BuildCottonSectionHeader(edScroll.Content, 0, cy, cw, "心智侧写", "NEURAL PERSONA");
            string persona = Field("persona", archive.persona ?? "");
            string personaTxt = HighlightDossierQuotesRichText(persona);
            float pH = EstimateMultilineHeight(persona, cw, 12, 19.5f);
            var pLbl = Label(edScroll.Content, "Persona", personaTxt, 0f, cy, cw, pH, 12, C(42, 33, 27), TextAnchor.UpperLeft);
            pLbl.supportRichText = true;
            pLbl.lineSpacing = 1.24f;
            cy += pH + 12f;

            // Section 02: 履历纪要
            cy += BuildCottonSectionHeader(edScroll.Content, 0, cy, cw, "履历纪要", "SERVICE RECORD");
            string bioStr = Field("bio", archive.bio ?? "");
            float bH = EstimateMultilineHeight(bioStr, cw - 12f, 11, 18.5f);
            Image(edScroll.Content, "BioBar", 1f, cy + 2f, 2f, Mathf.Max(14f, bH - 4f), C(156, 122, 84, 130));
            var bLbl = Label(edScroll.Content, "Bio", bioStr, 11f, cy, cw - 12f, bH, 11, C(66, 53, 43), TextAnchor.UpperLeft);
            bLbl.lineSpacing = 1.24f;
            cy += bH + 12f;

            // Section 03: 入列报到铭言 (Interactive: clicking plays greeting voice!)
            if (!string.IsNullOrEmpty(archive.greeting))
            {
                bool commander = character.id == DollAffinityStore.CommanderCharId;
                string id = commander ? "tac:" + character.id + ":Ready:0" :
                    (VoiceArchiveSupplement.Arrival.TryGetValue(character.id, out var take) ? "archive:" + take.File : null);
                var greetItem = GetAuditionItemsForChoice(choice, false, out _)
                    .FirstOrDefault(it => it.AudioReady && it.Id == id && it.Turns.Length == 1 && it.Turns[0].CharId == character.id);
                string header = greetItem == null ? "✦ 入列报到铭言" :
                    (commander ? "✦ 整备确认 · 点击试听" : "✦ 入列报到铭言 · 点击试听报到原声");
                string gStr = (greetItem?.PreviewSubtitle ?? Field("arrival", archive.greeting)).Trim();
                if (!gStr.StartsWith("「") && !gStr.StartsWith("“"))
                    gStr = ExiliumLanguage.Choice("「" + gStr + "」", "“" + gStr + "”");
                float gTxtH = EstimateMultilineHeight(gStr, cw - 24f, 11, 18f);
                float qCardH = 26f + gTxtH + 8f;
                var qCard = Chamfer(edScroll.Content, "ArrivalCard", 0, cy, cw, qCardH,
                    C(168, 134, 88, 28), C(168, 134, 88, 20), C(164, 128, 82, 76), 4f, 4f, 1f, null, true).rectTransform;
                V5Label(qCard, "Hdr", header, 10f, 5f, cw - 20f, 16f, 10, C(140, 75, 32), TextAnchor.MiddleLeft, true);
                var qTxt = Label(qCard, "Quote", gStr, 10f, 23f, cw - 20f, gTxtH + 4f, 11, C(44, 34, 27), TextAnchor.UpperLeft, true);
                qTxt.lineSpacing = 1.20f;

                if (greetItem != null)
                {
                    var qBtn = Button(qCard, C(168, 134, 88, 48), false);
                    qBtn.onClick.AddListener(() => ToggleAuditionItemPlayback(greetItem));
                }
                cy += qCardH + 6f;
            }

            edScroll.SetHeight(cy + 4f);
        }

        private void BuildDossierCottonMetaRow(RectTransform parent, float x, float y, float w, string key, string val, Color valCol, bool dash)
        {
            V5Label(parent, "K_" + key, key, x, y, 60f, 20f, 11, C(124, 104, 83), TextAnchor.MiddleLeft, true);
            V5Label(parent, "V_" + key, string.IsNullOrEmpty(val) ? "—" : val, x + 62f, y, w - 62f, 20f, 12, valCol, TextAnchor.MiddleRight, true);
            if (dash)
                Image(parent, "D_" + key, x, y + 22f, w, 1f, C(116, 92, 66, 42));
        }

        private float BuildCottonSectionHeader(RectTransform parent, float x, float y, float w, string title, string enSub)
        {
            var hdr = Box(parent, "CottonSec_" + title, x, y, w, 18f);
            Image(hdr, "Pip", 0f, 3f, 3f, 12f, C(164, 74, 28));
            V5Label(hdr, "Cn", ExiliumLanguage.Choice(title, enSub), 9f, 0f, ExiliumLanguage.Active ? w - 9f : 84f, 18f, 12, C(140, 63, 25), TextAnchor.MiddleLeft, true);
            if (!ExiliumLanguage.Active)
                V5Label(hdr, "En", enSub, 78f, 1f, 140f, 16f, 9, C(156, 134, 110), TextAnchor.MiddleLeft, true, tech: true);
            return 22f;
        }

        private static string HighlightDossierQuotesRichText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string safe = raw.Replace("<", "＜").Replace(">", "＞");
            return safe
                .Replace("『", "<color=#963b19><b>『")
                .Replace("』", "』</b></color>");
        }

        private void PopulateDossierFramelessVoiceRail(RectTransform rail, float w, float h, WardrobeChoice choice)
        {
            Clear(rail);
            dossierSlips.Clear();
            dossierSlipsScroll = null;

            var allItems = GetAuditionItemsForChoice(choice, hostileMode: false, out _);
            var visibleCats = new List<(string Key, string Title)>(8);
            // The 5.0 archive also exposes the CN bank, between Japanese originals and radio.
            string[] compactNames = ExiliumLanguage.Active
                ? new[] { "All", "Daily", "Fight", "Loot", "Hurt", "Aid", "Bond", "Team", "Refit", "JP", "CN", "Radio" }
                : new[] { "全部", "日常", "交战", "搜撤", "受创", "互救", "陪伴", "协同", "整备", "原声", "中配", "电台" };
            for (int i = 0; i < AuditionCategories.Length; i++)
            {
                string ck = AuditionCategories[i].Key;
                bool any = ck == "all" || allItems.Any(it => it.Category == ck);
                if (any)
                    visibleCats.Add((ck, i < compactNames.Length ? compactNames[i] : AuditionCategories[i].Title));
            }
            if (visibleCats.All(c => c.Key != dossierVoiceCategory))
                dossierVoiceCategory = "all";

            int activeCatCount = dossierVoiceCategory == "all"
                ? allItems.Count
                : allItems.Count(it => it.Category == dossierVoiceCategory);
            string railCntLabel = dossierVoiceCategory == "all"
                ? ExiliumLanguage.Choice("收录 " + allItems.Count + " 条 · 原声监听", "Clips: " + allItems.Count)
                : ExiliumLanguage.Choice("当前 " + activeCatCount + " / 共 " + allItems.Count + " 条", activeCatCount + " / " + allItems.Count + " clips");

            float cy = 0f;

            // 1. Frameless Header (`声纹归档试听` + `收录 N 条原声`)
            V5Label(rail, "RailHdr", "声纹归档试听", 2f, cy, w * 0.48f, 20f, 14, C(214, 197, 176), TextAnchor.MiddleLeft, true);
            V5Label(rail, "RailCnt", railCntLabel, w * 0.44f, cy, w * 0.56f - 2f, 20f,
                11, new Color(0.83f, 0.70f, 0.52f, 0.62f), TextAnchor.MiddleRight, true, tech: true);
            cy += 28f;

            // 2. Featured Now-Auditioning Stitched Linen & 2-Rivet Brass Tape Strip (`392 × 80` via 9-sliced `atelier_tailor_tag`!)
            var npCard = Box(rail, "NowPlayingTapeStrip", 0f, cy, w, 80f);
            V5Sliced(npCard, "TapeBg9s", 0, 0, w, 80f, "atelier_tailor_tag", new Vector4(76f, 24f, 36f, 24f), Color.white, true);

            var playDot = Chamfer(npCard, "PlayBadge", 34f, 14f, 18f, 18f,
                C(158, 75, 25), C(128, 56, 18), C(224, 168, 118), 9f, 9f, 1f).rectTransform;
            V5Label(playDot, "Tri", "▸", 1f, 0f, 17f, 18f, 9, C(255, 250, 242), TextAnchor.MiddleCenter, true);

            dossierNowTrackTitle = V5Label(npCard, "TrackTitle", "点击下方声纹条目试听原声", 58f, 11f, w - 146f, 24f,
                13, C(31, 23, 18), TextAnchor.MiddleLeft, true, minFitDelta: 2);

            dossierNowEq = Box(npCard, "EqBars", w - 82f, 15f, 18f, 16f).gameObject.AddComponent<Gfl2AnimatedEqGraphic>();
            dossierNowEq.color = C(166, 82, 30);
            dossierNowEq.raycastTarget = false;
            dossierNowEq.Playing = false;

            var rndBtnBox = Chamfer(npCard, "RandomBtn", w - 58f, 12f, 44f, 22f,
                C(56, 40, 28, 38), C(42, 30, 20, 48), C(132, 98, 62, 96), 3f, 3f, 1f, null, true).rectTransform;
            V5Label(rndBtnBox, "Txt", "随机", 0, 0, 44f, 22f, 10, C(92, 62, 36), TextAnchor.MiddleCenter, true);
            var rndBtn = Button(rndBtnBox, C(140, 96, 54, 64), false);
            rndBtn.onClick.AddListener(() =>
            {
                var scope = dossierVoiceCategory == "all"
                    ? allItems
                    : (IReadOnlyList<AuditionPlayItem>)allItems.Where(it => it.Category == dossierVoiceCategory).ToList();
                var ready = scope.Where(it => it.AudioReady && (dossierVoiceCategory != "all" || !IsArchiveExtra(it))).ToList();
                var pool = ready.Count > 0 ? ready : scope.ToList();
                if (pool.Count > 0)
                    ToggleAuditionItemPlayback(pool[UnityEngine.Random.Range(0, pool.Count)]);
            });

            dossierNowTrackLyric = V5Label(npCard, "TrackLyric", "支持日常指令、接敌交战、搜撤受创、互救陪伴与小队协同全收录回放",
                34f, 44f, w - 48f, 22f, 11, C(94, 75, 56), TextAnchor.MiddleLeft, false, minFitDelta: 2);

            cy += 92f;

            // 3. Frameless Minimalist Category Filter Bar (ZERO Folder Boxes!)

            var catStrip = Box(rail, "FramelessCatStrip", 0f, cy, w, 28f);
            Image(catStrip, "BaseRule", 0f, 27f, w, 1f, new Color(0.83f, 0.68f, 0.46f, 0.16f));

            float catSlotW = w / Mathf.Max(1, visibleCats.Count);
            for (int i = 0; i < visibleCats.Count; i++)
            {
                var cat = visibleCats[i];
                bool act = dossierVoiceCategory == cat.Key;
                var cBox = Box(catStrip, "VCat_" + cat.Key, i * catSlotW, 0f, catSlotW, 28f);

                V5Label(cBox, "Lbl", cat.Title, 0, 0, catSlotW, 25f, 12,
                    act ? C(248, 232, 206) : C(176, 156, 136), TextAnchor.MiddleCenter, act);
                if (act)
                    Image(cBox, "ActUnderline", 6f, 26f, catSlotW - 12f, 2f, C(228, 182, 114));

                var btn = HitButton(cBox);
                string capKey = cat.Key;
                btn.onClick.AddListener(() =>
                {
                    if (dossierVoiceCategory == capKey) return;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                    dossierVoiceCategory = capKey;
                    PopulateDossierFramelessVoiceRail(rail, w, h, choice);
                });
            }
            cy += 34f;

            // 4. Recessed Espresso-Suede Acoustic Track Well + Single-Column Voice List
            float listH = h - cy - 28f;
            Chamfer(rail, "SuedeTrackWell", 0f, cy - 2f, w, listH + 4f,
                C(12, 9, 8, 228), C(9, 7, 6, 242), C(198, 160, 110, 36), 5f, 5f, 1f);
            dossierSlipsScroll = new LockerList(rail, "FramelessVoiceList", 4f, cy, w - 4f, listH);
            RebuildDossierFramelessList(allItems);

            // 5. Quiet Rail Footer
            V5Label(rail, "FootL", "VOICEPRINT ARCHIVE // 48KHZ", 2f, h - 20f, w * 0.6f, 18f, 10,
                new Color(0.82f, 0.71f, 0.56f, 0.58f), TextAnchor.MiddleLeft, true, tech: true);
            var stopBox = Box(rail, "StopBtn", w - 72f, h - 22f, 70f, 20f);
            V5Label(stopBox, "StopTxt", "■ 停止试听", 0, 0, 70f, 20f, 10, C(218, 186, 144, 210), TextAnchor.MiddleRight, true);
            var stopBtn = HitButton(stopBox);
            stopBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                StopVoiceAudition();
                SyncDossierSlipsPlayingVisuals();
            });
        }

        private void RebuildDossierFramelessList(IReadOnlyList<AuditionPlayItem> allItems)
        {
            if (dossierSlipsScroll?.Content == null) return;
            Clear(dossierSlipsScroll.Content);
            dossierSlips.Clear();

            var filtered = dossierVoiceCategory == "all"
                ? allItems.ToList()
                : allItems.Where(it => it.Category == dossierVoiceCategory).ToList();

            const float rowW = 364f;
            const float rowH = 40f;

            // A commander's full index can exceed 1,500 dialogues. Only materialise
            // the viewport and its overscan; clicks always use the row's current item.
            var view = dossierSlipsScroll;
            int capacity = Mathf.Min(filtered.Count, Mathf.CeilToInt(view.Height / rowH) + 5);
            for (int i = 0; i < capacity; i++)
            {
                float ry = i * rowH;
                var row = Box(dossierSlipsScroll.Content, "VTrack_" + i, 0f, ry, rowW, rowH);
                var hit = row.gameObject.AddComponent<Image>();
                hit.color = new Color(1f, 1f, 1f, 0.002f);
                hit.raycastTarget = true;

                var actWash = Image(row, "ActiveWash", 0f, 1f, rowW, rowH - 2f, Color.clear);
                var leftBar = Image(row, "LeftAmberBar", 0f, 8f, 3f, rowH - 16f, Color.clear);
                Image(row, "Hairline", 0f, rowH - 1f, rowW, 1f, new Color(0.85f, 0.70f, 0.48f, 0.12f));

                var numTxt = V5Label(row, "Num", "", 10f, 0f, 30f, rowH, 11,
                    new Color(0.84f, 0.71f, 0.54f, 0.62f), TextAnchor.MiddleLeft, true, tech: true);

                var nmTxt = V5Label(row, "Name", "", 44f, 0f, rowW - 104f, rowH, 12,
                    C(222, 208, 190), TextAnchor.MiddleLeft, false, minFitDelta: 2);

                var cueTxt = V5Label(row, "Cue", "▷", rowW - 58f, 0f, 50f, rowH, 11,
                    new Color(0.86f, 0.73f, 0.54f, 0.60f), TextAnchor.MiddleRight, true);

                // Empty labels are populated as the list scrolls, after V5Label's initial fit pass.
                if (ExiliumLanguage.Active)
                {
                    nmTxt.resizeTextForBestFit = true;
                    nmTxt.resizeTextMinSize = 9;
                    nmTxt.resizeTextMaxSize = 12;
                    nmTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
                    nmTxt.verticalOverflow = VerticalWrapMode.Truncate;
                }

                var slip = new DossierSlipRuntime
                {
                    Row = row,
                    ActiveWash = actWash,
                    LeftBar = leftBar,
                    NumText = numTxt,
                    NameText = nmTxt,
                    CueText = cueTxt
                };
                dossierSlips.Add(slip);

                var btn = Button(row, new Color(0.84f, 0.69f, 0.47f, 0.08f), false);
                btn.onClick.AddListener(() => ToggleAuditionItemPlayback(slip.Item));
            }

            int previous = -1;
            void BindRows()
            {
                if (view != dossierSlipsScroll || view.Content == null || capacity == 0 || dossierSlips.Count != capacity) return;
                int first = Mathf.Clamp(Mathf.FloorToInt(view.Content.anchoredPosition.y / rowH) - 2, 0, filtered.Count - capacity);
                if (first == previous) return;
                previous = first;
                for (int i = 0; i < capacity; i++)
                {
                    int index = first + i;
                    var s = dossierSlips[i];
                    s.Item = filtered[index];
                    s.ItemId = s.Item.Id;
                    s.Row.anchoredPosition = new Vector2(0f, -index * rowH);
                    s.NumText.text = (index + 1).ToString("000");
                    string shortTitle = s.Item.Title.Replace("（标准好感）", "").Replace("（铭契好感）", "");
                    s.NameText.text = s.Item.Badge + " · " + shortTitle + (s.Item.AudioReady ? "" : ExiliumLanguage.Choice(" (待配音)", " (text only)"));
                }
                SyncDossierSlipsPlayingVisuals();
            }
            view.SetHeight(filtered.Count * rowH + 6f);
            view.Scroll.onValueChanged.AddListener(_ => BindRows());
            BindRows();
        }

        private void SyncDossierSlipsPlayingVisuals()
        {
            bool anyPlaying = IsAuditionItemCurrentlyPlaying(auditionPlayingItemId);
            for (int i = 0; i < dossierSlips.Count; i++)
            {
                var s = dossierSlips[i];
                bool playing = IsAuditionItemCurrentlyPlaying(s.ItemId);

                if (s.ActiveWash != null) s.ActiveWash.color = playing ? new Color(0.88f, 0.65f, 0.36f, 0.16f) : Color.clear;
                if (s.LeftBar != null) s.LeftBar.color = playing ? C(230, 172, 96) : Color.clear;
                if (s.NumText != null) s.NumText.color = playing ? C(234, 182, 112) : new Color(0.84f, 0.71f, 0.54f, 0.62f);
                if (s.NameText != null)
                {
                    s.NameText.color = playing ? C(250, 240, 224) : C(222, 208, 190);
                    s.NameText.fontStyle = playing ? FontStyle.Bold : FontStyle.Normal;
                }
                if (s.CueText != null)
                {
                    s.CueText.text = playing ? ExiliumLanguage.Choice("播放中 ▮▮", "Play ▮▮") : "▷";
                    s.CueText.color = playing ? C(234, 182, 108) : new Color(0.86f, 0.73f, 0.54f, 0.60f);
                }
            }

            if (dossierNowEq != null)
                dossierNowEq.Playing = anyPlaying;
            if (dossierNowTrackTitle != null)
            {
                if (anyPlaying && !string.IsNullOrEmpty(auditionCurrentTitle))
                    dossierNowTrackTitle.text = auditionCurrentTitle;
                else if (!string.IsNullOrEmpty(auditionCurrentTitle))
                    dossierNowTrackTitle.text = ExiliumLanguage.Choice("最近试听 · ", "Last played · ") + auditionCurrentTitle;
                else
                    dossierNowTrackTitle.text = ExiliumLanguage.Display("点击下方声纹条目试听原声");
            }
            if (dossierNowTrackLyric != null)
            {
                dossierNowTrackLyric.text = !string.IsNullOrEmpty(auditionCurrentSubtitle)
                    ? auditionCurrentSubtitle
                    : ExiliumLanguage.Display("支持日常指令、接敌交战、搜撤受创、互救陪伴与小队协同全收录回放");
            }
        }

        // ====================================================================================================
        // SUBPAGE 04: 3-TIER KEEPSAKE & COVENANT WORKSHOP (`赠礼` — 5-Stage Bridal Banner + 3-Tier Favorites + Stash Drawer)
        // ====================================================================================================
        private void BuildLoungeGiftSubpage(RectTransform subpage, float viewW, float viewH, bool keepScroll)
        {
            giftCardNodes.Clear();
            if (loungeChoice?.Character == null) return;

            const float padX = 32f;
            const float padTop = 6f;
            const float innerW = 1144f;

            // 1. Top 5-Stage Progressive Bridal Covenant Banner (`1144 × 138` = 8.29 native ratio matching 1534×186!)
            const float banH = 138f;
            var covWrap = Box(subpage, "GiftCovenantWrap", padX, padTop, innerW, banH);

            string[] stageStems =
            {
                "covenant_banner_stage_01",
                "covenant_banner_stage_02",
                "covenant_banner_stage_03",
                "covenant_banner_stage_04",
                "covenant_banner_stage_05_bridal"
            };
            covenantStageLayers = new RawImage[5];
            for (int i = 0; i < 5; i++)
                covenantStageLayers[i] = V4Raw(covWrap, "StageLayer_" + (i + 1), 0, 0, innerW, banH, stageStems[i], Color.clear);

            // Inlaid Left Nameplate Well (`left: 16.4%..55.0%, top: 23.0%..51.5%`)
            float lx = innerW * 0.164f + 16f;
            float lw = innerW * 0.386f - 32f;
            float ly = banH * 0.230f;
            float lh = banH * 0.285f;
            covenantTitleText = V5Label(covWrap, "StageTitle", "", lx, ly, lw * 0.58f, lh, 15, C(246, 236, 224), TextAnchor.MiddleLeft, true);
            covenantWhisperText = V5Label(covWrap, "StageWhisper", "", lx + lw * 0.50f, ly, lw * 0.50f, lh, 11, C(238, 218, 198), TextAnchor.MiddleRight, true);

            // Inlaid Right XP / Vow Well (`left: 58.6%..77.2%, top: 23.0%..51.5%`)
            float rx = innerW * 0.586f;
            float rw = innerW * 0.186f;
            covenantRightWellBox = Box(covWrap, "InlaidRightWell", rx, ly, rw, lh);
            covenantRightReadoutText = V5Label(covenantRightWellBox, "XpReadout", "", 6f, 0, rw - 12f, lh, 12, C(244, 222, 196), TextAnchor.MiddleCenter, true);
            covenantVowButton = HitButton(covenantRightWellBox);
            covenantVowButton.onClick.AddListener(SignEternalCovenantNow);

            // Recessed Silk Progress Groove (`left: 5.3%, width: 78.1%, top: 58.2%, height: 14.2%`)
            float gx = Mathf.Round(innerW * 0.053f);
            float gy = Mathf.Round(banH * 0.582f);
            float gw = Mathf.Round(innerW * 0.781f);
            float gh = Mathf.Round(banH * 0.142f);
            var grooveTrack = Box(covWrap, "GrooveTrack", gx, gy, gw, gh);
            grooveTrack.gameObject.AddComponent<RectMask2D>();
            covenantGrooveFillImg = Image(grooveTrack, "GrooveFill", 0, 0, gw, gh, C(242, 198, 158, 225));
            covenantGrooveFill = covenantGrooveFillImg.rectTransform;

            // Right Covenant Ring Cradle (`cx = 90.82%, cy = 50.0%`)
            float cxCenter = innerW * 0.9082f;
            float cyCenter = banH * 0.50f;
            var cradleHotspot = Box(covWrap, "CradleHotspot", cxCenter - 38f, cyCenter - 38f, 76f, 76f);

            var ringTex = ThemeTexture("badge_covenant_ring") ?? V4Texture("badge_covenant_ring_lossless");
            if (ringTex != null)
                ContainRaw(cradleHotspot, "CradleRing", ringTex, 9f, 9f, 58f, 58f, Color.white);
            covenantCradleNumText = V5Label(cradleHotspot, "CradleNum", "01", 8f, 8f, 60f, 60f, 19, C(255, 250, 240), TextAnchor.MiddleCenter, true, tech: true);
            AddCrispOutline(covenantCradleNumText, new Color(0.16f, 0.08f, 0.04f, 0.90f), 1f);

            var cradleHov = cradleHotspot.gameObject.AddComponent<Gfl2HoverCallbacks>();
            cradleHov.OnEnter = () => gentleRulesHovered = true;
            cradleHov.OnExit = () => gentleRulesHovered = false;
            var cradleBtn = HitButton(cradleHotspot);
            cradleBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                gentleRulesPinned = !gentleRulesPinned;
            });

            // 2 + 3. Dynamic Showcase & Stash Drawer Host (`1144 × 572` at y = 152)
            giftShowcaseHost = Box(subpage, "GiftShowcaseAndStashHost", padX, padTop + banH + 8f, innerW, viewH - (padTop + banH + 14f));

            // 4. Gentle Silk & Pearl Affinity Rules Hover Popover (rendered on top!)
            BuildGentleRulesPopover(subpage, padX + innerW - 446f, padTop + banH + 2f);

            covenantCurrentPct = -1f;
            SyncGiftCovenantBannerState(instant: true);
            RebuildGiftGridOnly(keepScroll);
        }

        private void BuildGentleRulesPopover(RectTransform parent, float x, float y)
        {
            const float pw = 446f;
            const float ph = 278f;
            gentleRulesPopoverBox = Chamfer(parent, "GentleRulesPopover", x, y, pw, ph,
                C(253, 248, 242, 252), C(244, 232, 220, 252), C(216, 174, 138, 235), 14f, 14f, 1.5f).rectTransform;
            gentleRulesPopoverGroup = gentleRulesPopoverBox.gameObject.AddComponent<CanvasGroup>();
            gentleRulesPopoverGroup.alpha = 0f;
            gentleRulesPopoverGroup.blocksRaycasts = false;
            gentleRulesPopoverGroup.interactable = false;

            V5Label(gentleRulesPopoverBox, "Title", "♥ 心智契合与铭契准则", 18f, 12f, 220f, 22f, 13, C(70, 42, 30), TextAnchor.MiddleLeft, true);
            V5Label(gentleRulesPopoverBox, "Sub", "休息室独处赠礼 · 战地随行共鸣", pw - 210f, 12f, 192f, 22f, 10, C(158, 93, 60), TextAnchor.MiddleRight, true);
            Image(gentleRulesPopoverBox, "Rule", 18f, 38f, pw - 36f, 1f, C(196, 156, 124, 96));

            var items = new[]
            {
                (Pip: "♥", Warn: false, Name: "独处馈赠心意（100% 塔科夫真实物资）", Desc: "直接消耗仓库中搜刮或购入的塔科夫真实道具赠予人形；命中其【偏爱】喜好时享额外心动共鸣加成。"),
                (Pip: "✦", Warn: false, Name: "并肩出击相伴", Desc: "编入外勤小队开启【协同出击】共同歼敌或平安撤离，默契将在实战守护中自然升温。"),
                (Pip: "✧", Warn: true,  Name: "战地误伤折损", Desc: "战局中若不慎友伤随行人形或致其重创倒地，将触发痛惜责备语音并扣减彼此契合度。"),
                (Pip: "∞", Warn: false, Name: "深度信赖与唯一铭契（04 ~ 05）", Desc: "达 04 解锁高好感亲昵私语分支；达 05 缔结【唯一铭契】，点亮左手无名指 3D 誓约光环与专属誓约台词。")
            };

            float ry = 46f;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                var row = Chamfer(gentleRulesPopoverBox, "Rule_" + i, 16f, ry, pw - 32f, 51f,
                    C(255, 252, 248, 190), C(250, 244, 236, 190), C(214, 182, 154, 120), 8f, 8f, 1f).rectTransform;
                var pip = Chamfer(row, "Pip", 8f, 8f, 22f, 22f,
                    it.Warn ? C(249, 226, 226) : C(248, 229, 212),
                    it.Warn ? C(239, 208, 208) : C(236, 208, 184),
                    it.Warn ? C(206, 142, 148) : C(204, 154, 118), 6f, 6f, 1f).rectTransform;
                V5Label(pip, "P", it.Pip, 0, 0, 22f, 22f, 11, it.Warn ? C(156, 59, 68) : C(140, 65, 34), TextAnchor.MiddleCenter, true);
                V5Label(row, "Nm", it.Name, 36f, 4f, pw - 76f, 18f, 11, C(61, 36, 26), TextAnchor.MiddleLeft, true);
                var d = Label(row, "Ds", it.Desc, 36f, 23f, pw - 76f, 26f, 9, C(110, 82, 68), TextAnchor.UpperLeft);
                d.lineSpacing = 1.12f;
                ry += 56f;
            }
        }

        private void SyncGiftCovenantBannerState(bool instant)
        {
            if (covenantStageLayers == null || loungeChoice?.Character == null || plugin.Affinity == null)
                return;

            string charId = loungeChoice.Character.id;
            plugin.Affinity.GetLevelProgress(charId, out int lv, out int curInTier, out int needForTier, out float norm01, out bool vowed);
            lv = Mathf.Clamp(lv, 1, 5);
            var stg = GentleStageSpecs[lv - 1];
            bool isLightSilk = lv >= 4;

            for (int i = 0; i < 5; i++)
            {
                if (covenantStageLayers[i] == null) continue;
                float want = (i == lv - 1) ? 1f : 0f;
                if (instant)
                    covenantStageLayers[i].color = new Color(1f, 1f, 1f, want);
            }

            if (covenantTitleText != null)
            {
                covenantTitleText.text = ExiliumLanguage.Display(loungeChoice.Character.name) + " · " + ExiliumLanguage.Display(stg.Title);
                covenantTitleText.color = isLightSilk ? C(70, 41, 30) : C(246, 236, 224);
            }
            if (covenantWhisperText != null)
            {
                covenantWhisperText.text = ExiliumLanguage.Display((lv >= 5 && !vowed) ? "✦ 心意满盈待缔约" : stg.Whisper);
                covenantWhisperText.color = isLightSilk ? C(132, 87, 67) : C(238, 218, 198, 224);
            }
            if (covenantCradleNumText != null)
                covenantCradleNumText.text = lv.ToString("00");

            if (covenantRightReadoutText != null && covenantVowButton != null)
            {
                if (lv >= 5)
                {
                    if (vowed)
                    {
                        covenantVowButton.interactable = false;
                        covenantRightReadoutText.text = ExiliumLanguage.Display("∞ 唯一铭契 · 已缔誓约");
                    }
                    else
                    {
                        covenantVowButton.interactable = true;
                        covenantRightReadoutText.text = ExiliumLanguage.Display("✦ 点击缔结唯一铭契");
                    }
                }
                else
                {
                    covenantVowButton.interactable = false;
                    covenantRightReadoutText.text = ExiliumLanguage.Choice("契合共鸣 ", "Affinity ") + curInTier + " / " + needForTier;
                }
                covenantRightReadoutText.color = isLightSilk ? C(121, 61, 38) : C(244, 222, 196);
            }

            covenantTargetPct = lv >= 5 ? 1f : Mathf.Clamp(norm01, 0.04f, 1f);
            if (instant || covenantCurrentPct < 0f)
                covenantCurrentPct = covenantTargetPct;

            if (covenantGrooveFillImg != null)
            {
                covenantGrooveFillImg.color = lv >= 5
                    ? new Color(0.98f, 0.90f, 0.76f, 0.28f)
                    : (lv == 4 ? new Color(0.96f, 0.78f, 0.58f, 0.84f) : new Color(0.96f, 0.80f, 0.65f, 0.92f));
            }
            if (covenantGrooveFill != null)
            {
                float maxW = Mathf.Round(1144f * 0.781f);
                covenantGrooveFill.sizeDelta = new Vector2(maxW * covenantCurrentPct, covenantGrooveFill.sizeDelta.y);
            }
        }

        private void SignEternalCovenantNow()
        {
            if (loungeChoice?.Character == null || plugin.Affinity == null) return;
            string charId = loungeChoice.Character.id;
            if (plugin.Affinity.GetLevel(charId) < 5 || plugin.Affinity.IsVowed(charId)) return;

            PlayUiSfx(ElmoSfx.CovenantBell, 0.86f);
            if (plugin.Affinity.SignCovenant(charId))
            {
                plugin.ForceImmediateRefresh();
                SyncGiftCovenantBannerState(instant: false);
                TriggerDormFavorRibbon(charId, 0, true, true, 5);
                EnqueueSystemToast("唯一铭契", ExiliumLanguage.Choice("已与 " + loungeChoice.Character.name + " 缔结永恒誓约", "Covenant signed with " + ExiliumLanguage.Display(loungeChoice.Character.name)),
                    "左手无名指 3D 铭契光环与专属誓约私语已激活", "ok");
                TriggerRefitCovenantOrGiftVoice(loungeChoice, isCovenantVow: true, leveledUp: false, newLevel: 5);
            }
        }

        internal void RebuildGiftGridOnly(bool keepScroll, float explicitPrevY = -1f)
        {
            if (giftShowcaseHost == null || loungeChoice?.Character == null) return;
            Clear(giftShowcaseHost);
            giftCardNodes.Clear();
            favRailTrack = null;

            const float innerW = 1144f;
            string charId = loungeChoice.Character.id;
            var meta = RefitV3MetaStore.EnsureLoaded(plugin.Catalog.Root);
            var allGifts = (meta.gifts ?? Array.Empty<RefitV3GiftSpec>()).Where(g => g != null).ToList();
            var pmcProfile = WardrobeUI.Current?.CurrentPmcProfile ?? plugin.CurrentProfile();
            var stashCounts = RefitV3MetaStore.CountStashGifts(pmcProfile, allGifts.ToArray());

            // Partition into Favorites (sorted by Tier desc -> favXp desc) vs Non-Favorite / All Stash Gifts
            var favGifts = allGifts
                .Where(g => RefitV3MetaStore.IsFavoriteGift(plugin.Catalog.Root, charId, g.id))
                .OrderByDescending(g => g.tier)
                .ThenByDescending(g => g.favXp)
                .ToList();

            if (favGifts.Count == 0 && allGifts.Count > 0)
                favGifts = allGifts.OrderByDescending(g => g.tier).Take(5).ToList();

            // ============================================================================================
            // SECTION A (y = 0..270): 3-TIER INTERNAL WEIGHT FAVORITE KEEPSAKE SHOWCASE
            //   - Left: #1 至臻本命 Signature Wide Card (`368 × 242` EXACT @2x!)
            //   - Right: Scalable Stepped Curio Rail (`196 × 214` Rare vs `166 × 178` Everyday Light!)
            // ============================================================================================
            V5Label(giftShowcaseHost, "FavSecTitle", "♥ 专属偏爱私藏柜", 2f, 0f, 220f, 22f, 13, C(240, 222, 198), TextAnchor.MiddleLeft, true);
            V5Label(giftShowcaseHost, "FavSecSub", "命中偏爱享额外共鸣加成 · 依稀有度呈【至臻本命 / 甄选偏爱 / 日常偏爱】三阶陈列",
                190f, 0f, 560f, 22f, 11, new Color(0.84f, 0.73f, 0.60f, 0.58f), TextAnchor.MiddleLeft);

            var favRow = Box(giftShowcaseHost, "FavHierarchyRow", 0f, 26f, innerW, 242f);

            if (favGifts.Count > 0)
            {
                BuildSignatureHeroGiftCard(favRow, 0f, 0f, favGifts[0], stashCounts);
            }

            // Brass Vertical Divider (`x = 368..384`)
            Image(favRow, "FavDivider", 375.5f, 26f, 1f, 190f, new Color(0.84f, 0.68f, 0.48f, 0.30f));

            // Right 760×242 Scalable Stepped Favorite Curio Rail
            var railZone = Box(favRow, "FavRailZone", 384f, 0f, 760f, 242f);
            var railWheelHit = railZone.gameObject.AddComponent<Image>();
            railWheelHit.color = new Color(1f, 1f, 1f, 0.002f);
            railWheelHit.raycastTarget = true;

            var railItems = favGifts.Skip(1).ToList();
            const float railGap = 11f;
            float totalRailW = 0f;
            for (int i = 0; i < railItems.Count; i++)
            {
                float cw = railItems[i].tier >= 3 ? 196f : 166f;
                totalRailW += cw + (i > 0 ? railGap : 0f);
            }
            favRailMaxScroll = Mathf.Max(0f, totalRailW - 760f);
            favRailTargetX = Mathf.Clamp(favRailTargetX, 0f, favRailMaxScroll);
            if (!keepScroll) { favRailCurrentX = 0f; favRailTargetX = 0f; }

            // Rail Top 22px Architectural Sky Pocket Legend + Pager
            V5Label(railZone, "LegendRare", "◆ 甄选偏爱 (Ⅲ~Ⅴ阶)", 2f, 0f, 148f, 22f, 11, C(230, 190, 134), TextAnchor.MiddleLeft, true);
            V5Label(railZone, "LegendLight", "· 日常偏爱 (Ⅰ~Ⅱ阶)", 154f, 0f, 150f, 22f, 11, C(158, 139, 119), TextAnchor.MiddleLeft, true);

            if (favRailMaxScroll > 4f)
            {
                BuildMiniStepButton(railZone, "RailPrev", 708f, 1f, "‹", favRailTargetX > 2f, () =>
                {
                    PlayUiSfx(ElmoSfx.PickerTick, 0.62f);
                    favRailTargetX = Mathf.Max(0f, favRailTargetX - 207f);
                });
                BuildMiniStepButton(railZone, "RailNext", 734f, 1f, "›", favRailTargetX < favRailMaxScroll - 2f, () =>
                {
                    PlayUiSfx(ElmoSfx.PickerTick, 0.62f);
                    favRailTargetX = Mathf.Min(favRailMaxScroll, favRailTargetX + 207f);
                });
            }

            var railWheel = railZone.gameObject.AddComponent<Gfl2WheelCatcher>();
            railWheel.Cooldown = 0.14f;
            railWheel.OnStep = dir =>
            {
                if (favRailMaxScroll <= 2f) return;
                PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                favRailTargetX = Mathf.Clamp(favRailTargetX + dir * 196f, 0f, favRailMaxScroll);
            };

            var railVp = Box(railZone, "FavRailViewport", 0f, 28f, 760f, 214f);
            railVp.gameObject.AddComponent<RectMask2D>();
            favRailTrack = Box(railVp, "FavRailTrack", -favRailCurrentX, 0f, Mathf.Max(760f, totalRailW), 214f);

            float rx = 0f;
            for (int i = 0; i < railItems.Count; i++)
            {
                var g = railItems[i];
                bool isRare = g.tier >= 3;
                float cw = isRare ? 196f : 166f;
                float ch = isRare ? 214f : 178f;
                float cy = 214f - ch; // Bottom-aligned: Light cards step down 36px lower!
                BuildSteppedFavRailCard(favRailTrack, rx, cy, cw, ch, isRare, g, stashCounts);
                rx += cw + railGap;
            }

            // ============================================================================================
            // SECTION B (y = 282..570): SCALABLE RARITY-WEIGHTED COMPACT STASH DRAWER (`5×3` = 15 per page!)
            // ============================================================================================
            const float drawerY = 282f;
            const float drawerH = 286f;
            var drawer = Chamfer(giftShowcaseHost, "StashDrawer", 0f, drawerY, innerW, drawerH,
                C(20, 15, 14, 208), C(13, 10, 9, 232), C(208, 170, 120, 44), 7f, 7f, 1f).rectTransform;
            Image(drawer, "TopBrassRule", 10f, 0f, innerW - 20f, 1f, new Color(0.86f, 0.71f, 0.51f, 0.32f));

            const bool devFreeGiftMode = false;
            var stashFiltered = allGifts
                .Where(g => selectedGiftTierFilter == 0 || g.tier == selectedGiftTierFilter)
                .Where(g => !stashOwnedOnlyFilter || devFreeGiftMode || (stashCounts.TryGetValue(g.EffectiveTplId, out int oc) && oc > 0))
                .OrderByDescending(g => devFreeGiftMode ? 1 : (stashCounts.TryGetValue(g.EffectiveTplId, out int c) && c > 0 ? 1 : 0))
                .ThenByDescending(g => RefitV3MetaStore.IsFavoriteGift(plugin.Catalog.Root, charId, g.id) ? 1 : 0)
                .ThenByDescending(g => g.tier)
                .ToList();

            const int perPage = 15; // 5 cols × 3 rows
            int totalPages = Mathf.Max(1, Mathf.CeilToInt((float)stashFiltered.Count / perPage));
            stashPageIdx = Mathf.Clamp(stashPageIdx, 0, totalPages - 1);

            // The drawer already owns a Chamfer Graphic. Reuse its hit area for wheel input.
            drawer.GetComponent<Graphic>().raycastTarget = true;
            var stashWheel = drawer.gameObject.AddComponent<Gfl2WheelCatcher>();
            stashWheel.Cooldown = 0.16f;
            stashWheel.OnStep = dir =>
            {
                if (totalPages <= 1) return;
                int nextP = Mathf.Clamp(stashPageIdx + dir, 0, totalPages - 1);
                if (nextP == stashPageIdx) return;
                PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
                stashPageIdx = nextP;
                RebuildGiftGridOnly(keepScroll: true);
            };

            // Drawer Header (`y = 8..38`)
            V5Label(drawer, "StashLbl", "仓库常备心意柜", 16f, 8f, 112f, 24f, 12, C(198, 176, 152), TextAnchor.MiddleLeft, true);
            Image(drawer, "HdrHairline", 16f, 36f, innerW - 32f, 1f, new Color(0.83f, 0.68f, 0.47f, 0.12f));

            float tabX = 138f;
            for (int i = 0; i < StashTierFilterSpecs.Length; i++)
            {
                var sp = StashTierFilterSpecs[i];
                bool act = selectedGiftTierFilter == sp.Tier;
                var tBox = Box(drawer, "StashTier_" + sp.Tier, tabX, 8f, 48f, 26f);
                V5Label(tBox, "Txt", sp.Label, 0, 0, 48f, 24f, 11,
                    act ? C(242, 222, 194) : C(140, 123, 107), TextAnchor.MiddleCenter, act);
                if (act)
                    Image(tBox, "Line", 6f, 26f, 36f, 2f, C(223, 176, 108));
                var tBtn = HitButton(tBox);
                int capTier = sp.Tier;
                tBtn.onClick.AddListener(() =>
                {
                    if (selectedGiftTierFilter == capTier) return;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                    selectedGiftTierFilter = capTier;
                    stashPageIdx = 0;
                    RebuildGiftGridOnly(keepScroll: true);
                });
                tabX += 54f;
            }

            // Right Controls: `[● 仅看持有]` + Optional `[✧ 免消耗测试]` + `‹ 1 / N ›`
            float ctrlRight = innerW - 16f;
            BuildMiniStepButton(drawer, "PageNext", ctrlRight - 22f, 10f, "›", stashPageIdx < totalPages - 1, () =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                stashPageIdx = Mathf.Min(totalPages - 1, stashPageIdx + 1);
                RebuildGiftGridOnly(keepScroll: true);
            });
            V5Label(drawer, "PageLbl", (stashPageIdx + 1) + " / " + totalPages, ctrlRight - 72f, 9f, 46f, 22f,
                11, C(214, 186, 148, 190), TextAnchor.MiddleCenter, true, tech: true);
            BuildMiniStepButton(drawer, "PagePrev", ctrlRight - 98f, 10f, "‹", stashPageIdx > 0, () =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                stashPageIdx = Mathf.Max(0, stashPageIdx - 1);
                RebuildGiftGridOnly(keepScroll: true);
            });

            float toggleRight = ctrlRight - 110f;
            var ownedBtnBox = Chamfer(drawer, "OwnedOnlyToggle", toggleRight - 84f, 9f, 84f, 22f,
                stashOwnedOnlyFilter ? C(62, 42, 28, 190) : C(16, 12, 11, 180),
                stashOwnedOnlyFilter ? C(44, 30, 20, 210) : C(12, 9, 8, 200),
                stashOwnedOnlyFilter ? C(226, 184, 126, 145) : C(206, 168, 118, 48), 3f, 3f, 1f, null, true).rectTransform;
            V5Label(ownedBtnBox, "Txt", stashOwnedOnlyFilter ? "● 仅看持有" : "○ 仅看持有", 0, 0, 84f, 22f,
                10, stashOwnedOnlyFilter ? C(245, 223, 184) : C(158, 140, 122), TextAnchor.MiddleCenter, true);
            var ownedBtn = Button(ownedBtnBox, Color.white, stashOwnedOnlyFilter);
            ownedBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                stashOwnedOnlyFilter = !stashOwnedOnlyFilter;
                stashPageIdx = 0;
                RebuildGiftGridOnly(keepScroll: true);
            });


            // 5×3 Compact Rarity-Weighted Suede Stash Grid (`y = 46`, 3 rows × 72px + 2 × 8px = 232px)
            if (stashFiltered.Count == 0)
            {
                V5Label(drawer, "EmptyNote", "当前筛选条件下暂无持有的心意礼物 · 可取消【仅看持有】检视完整图鉴",
                    40f, 130f, innerW - 80f, 32f, 12, C(158, 140, 122), TextAnchor.MiddleCenter, true);
                return;
            }

            const int cols = 5;
            const float slotGapX = 11f;
            const float slotGapY = 8f;
            float slotW = Mathf.Floor((innerW - 32f - slotGapX * (cols - 1)) / cols); // 213px
            const float slotH = 70f;

            var pageSlice = stashFiltered.Skip(stashPageIdx * perPage).Take(perPage).ToList();
            for (int i = 0; i < pageSlice.Count; i++)
            {
                var g = pageSlice[i];
                int r = i / cols, c = i % cols;
                float sx = 16f + c * (slotW + slotGapX);
                float sy = 46f + r * (slotH + slotGapY);
                bool isFav = RefitV3MetaStore.IsFavoriteGift(plugin.Catalog.Root, charId, g.id);
                BuildCompactStashGiftSlot(drawer, sx, sy, slotW, slotH, g, isFav, stashCounts);
            }
        }

        private void BuildMiniStepButton(RectTransform parent, string name, float x, float y, string glyph, bool enabled, Action onClick)
        {
            var bBox = Chamfer(parent, name, x, y, 22f, 20f,
                C(22, 16, 14, 195), C(14, 10, 9, 215), C(212, 174, 122, enabled ? (byte)76 : (byte)28), 3f, 3f, 1f, null, enabled).rectTransform;
            V5Label(bBox, "Txt", glyph, 0, -1f, 22f, 20f, 13,
                C(222, 192, 152, enabled ? (byte)230 : (byte)80), TextAnchor.MiddleCenter, true);
            if (enabled)
            {
                var btn = Button(bBox, C(52, 38, 28, 220), false);
                btn.onClick.AddListener(() => onClick());
            }
        }

        // Level 1: #1 至臻本命 Signature Wide Card (`368 × 242` EXACT @2x `atelier_fav_signature_wide`!)
        private void BuildSignatureHeroGiftCard(RectTransform parent, float x, float y, RefitV3GiftSpec g, Dictionary<string, int> stashCounts)
        {
            const bool devFreeGiftMode = false;
            const float w = 368f;
            const float h = 242f;
            stashCounts.TryGetValue(g.EffectiveTplId, out int owned);
            string nativeName = RefitV3MetaStore.ResolveNativeGiftName(g);

            var card = Box(parent, "FavSignatureHero_" + g.id, x, y, w, h);
            var cg = card.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = (!devFreeGiftMode && owned <= 0) ? 0.66f : 1f;

            // EXACT 368×242 @2x — 0.00% stretch!
            V5Raw(card, "SigBg", 0, 0, w, h, "atelier_fav_signature_wide", Color.white, true);

            // Left Velvet Pedestal EFT 3D Sprite (`left: 6.3%, top: 30.2%, width: 30.7%, height: 47.5%`)
            BuildEftGiftIconInBox(card, w * 0.063f, h * 0.302f, w * 0.307f, h * 0.475f, g, 0.80f);

            // Right Editorial Inscription Column (`left: 43.2%..95.0%`)
            float ix = Mathf.Round(w * 0.432f);
            float iw = Mathf.Round(w * 0.518f);

            var crownChip = Chamfer(card, "CrownChip", ix, 26f, 84f, 20f,
                C(168, 72, 38, 38), C(196, 132, 84, 42), C(168, 84, 48, 92), 3f, 3f, 1f).rectTransform;
            V5Label(crownChip, "Txt", "♛ 至臻本命", 0, 0, 84f, 20f, 10, C(143, 53, 25), TextAnchor.MiddleCenter, true);

            Color stockCol = (!devFreeGiftMode && owned <= 0) ? C(180, 75, 86) : C(107, 64, 44);
            var stockLbl = V5Label(card, "Stock", devFreeGiftMode ? "×∞" : (ExiliumLanguage.Choice("库存 ×", "Stock ×") + owned),
                ix + 88f, 26f, iw - 90f, 20f, 11, stockCol, TextAnchor.MiddleRight, true, tech: true);

            V5Label(card, "GiftTitle", nativeName, ix, 56f, iw, 26f, 15, C(36, 21, 16), TextAnchor.MiddleLeft, true);

            Image(card, "WhisperBar", ix, 90f, 2f, 54f, C(178, 128, 88, 124));
            string whisper = ExiliumLanguage.Active
                ? "Favorite gift · " + ExiliumLanguage.Display(g.cat ?? "珍藏心意") + "\nGrants the highest affinity bonus and a special thank-you line."
                : "专属心动本命礼 · 所属分类：" + (g.cat ?? "珍藏心意") + "\n馈赠时触发最高阶偏爱共鸣与专属致谢语音。";
            var wLbl = Label(card, "Whisper", whisper, ix + 9f, 88f, iw - 10f, 62f, 10, C(101, 73, 56), TextAnchor.UpperLeft);
            wLbl.lineSpacing = 1.24f;

            V5Label(card, "XpGain", "♥ +" + g.favXp, ix, 186f, 92f, 26f, 15, C(156, 54, 24), TextAnchor.MiddleLeft, true, tech: true);
            var sendCue = Chamfer(card, "SendCue", ix + iw - 82f, 187f, 80f, 24f,
                C(75, 49, 36), C(51, 32, 23), C(216, 172, 124, 140), 3f, 3f, 1f).rectTransform;
            V5Label(sendCue, "Txt", "赠予心意 ▸", 0, 0, 80f, 24f, 10, C(248, 232, 210), TextAnchor.MiddleCenter, true);

            RegisterInteractiveGiftNode(card, cg, stockLbl, g, isFav: true);
        }

        // Level 2 (`196 × 214` `atelier_fav_rare_card`) & Level 3 (`166 × 178` `atelier_fav_light_card`) — EXACT @2x!
        private void BuildSteppedFavRailCard(RectTransform parent, float x, float y, float w, float h, bool isRare, RefitV3GiftSpec g, Dictionary<string, int> stashCounts)
        {
            const bool devFreeGiftMode = false;
            stashCounts.TryGetValue(g.EffectiveTplId, out int owned);
            string nativeName = RefitV3MetaStore.ResolveNativeGiftName(g);

            var card = Box(parent, "FavStepCard_" + g.id, x, y, w, h);
            var cg = card.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = (!devFreeGiftMode && owned <= 0) ? 0.58f : 1f;

            V5Raw(card, "StepBg", 0, 0, w, h, isRare ? "atelier_fav_rare_card" : "atelier_fav_light_card", Color.white, true);

            float metaPad = w * (isRare ? 0.15f : 0.11f);
            float metaY = h * (isRare ? 0.056f : 0.068f);
            V5Label(card, "Tag", isRare ? "◆ 甄选" : "· 日常", metaPad, metaY, w * 0.42f, 18f,
                10, isRare ? C(244, 214, 168) : C(166, 146, 125), TextAnchor.MiddleLeft, true);

            Color stCol = (!devFreeGiftMode && owned <= 0)
                ? C(196, 98, 108)
                : (isRare ? C(235, 208, 168) : C(186, 166, 144));
            var stockLbl = V5Label(card, "Stock", devFreeGiftMode ? "×∞" : ("×" + owned),
                w - metaPad - 54f, metaY, 54f, 18f, 11, stCol, TextAnchor.MiddleRight, true, tech: true);

            if (isRare)
                BuildEftGiftIconInBox(card, w * 0.28f, h * 0.305f, w * 0.44f, h * 0.335f, g, 0.84f);
            else
                BuildEftGiftIconInBox(card, w * 0.25f, h * 0.215f, w * 0.50f, h * 0.450f, g, 0.74f);

            V5Label(card, "Name", nativeName, w * 0.08f, h * (isRare ? 0.740f : 0.722f), w * 0.84f, 22f,
                isRare ? 12 : 11, isRare ? C(244, 230, 212) : C(203, 187, 168), TextAnchor.MiddleCenter, true);

            V5Label(card, "Xp", "♥ +" + g.favXp, w * 0.15f, h * (isRare ? 0.870f : 0.860f), w * 0.70f, 18f,
                11, isRare ? C(240, 186, 120) : C(198, 150, 104), TextAnchor.MiddleCenter, true, tech: true);

            RegisterInteractiveGiftNode(card, cg, stockLbl, g, isFav: true);
        }

        // Level 4: Compact Rarity-Weighted Suede Stash Slot (`213 × 70`)
        private void BuildCompactStashGiftSlot(RectTransform parent, float x, float y, float w, float h, RefitV3GiftSpec g, bool isFav, Dictionary<string, int> stashCounts)
        {
            const bool devFreeGiftMode = false;
            stashCounts.TryGetValue(g.EffectiveTplId, out int owned);
            int gainXp = isFav ? g.favXp : g.xp;
            string nativeName = RefitV3MetaStore.ResolveNativeGiftName(g);

            var slot = Chamfer(parent, "StashSlot_" + g.id, x, y, w, h,
                C(14, 10, 10, 172), C(10, 8, 8, 198),
                isFav ? C(228, 178, 122, 72) : C(206, 168, 118, 28), 5f, 5f, 1f, null, true).rectTransform;
            var cg = slot.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = (!devFreeGiftMode && owned <= 0) ? 0.50f : 1f;

            // Rarity-Weighted Left Edge Pip (Tier 5 Gold -> Tier 4 Champagne -> Tier 3 Bronze -> Tier 1-2 Quiet Suede)
            Color rarityCol = g.tier >= 5 ? C(244, 200, 120)
                : (g.tier == 4 ? C(223, 158, 98)
                : (g.tier == 3 ? C(178, 132, 90) : C(110, 93, 79, 150)));
            Image(slot, "RarityPip", 0f, 8f, 3f, h - 16f, rarityCol);

            // Real EFT 3D Item Icon (`46 × 46` aspect-preserved)
            var iconWell = Chamfer(slot, "IconWell", 9f, (h - 48f) * 0.5f, 48f, 48f,
                C(24, 18, 17, 180), C(16, 12, 11, 195), C(208, 170, 122, 32), 4f, 4f, 1f).rectTransform;
            BuildEftGiftIconInBox(iconWell, 2f, 2f, 44f, 44f, g, 0.88f);

            // Middle Name + XP / Fav Tag
            float mx = 64f;
            float mw = w - 64f - 44f;
            V5Label(slot, "Name", nativeName, mx, 12f, mw, 22f, 12,
                isFav ? C(246, 230, 210) : C(214, 200, 186), TextAnchor.MiddleLeft, true);

            string subMeta = (isFav ? ExiliumLanguage.Choice("♥ 偏爱 +", "♥ Fav +") : "✦ +") + gainXp;
            V5Label(slot, "Xp", subMeta, mx, 36f, mw, 18f, 10,
                isFav ? C(232, 168, 108) : C(154, 134, 114), TextAnchor.MiddleLeft, true, tech: true);

            // Right Stock
            Color stCol = (!devFreeGiftMode && owned <= 0) ? C(196, 98, 108) : C(224, 204, 182);
            var stockLbl = V5Label(slot, "Stock", devFreeGiftMode ? "×∞" : ("×" + owned),
                w - 46f, 0f, 38f, h, 11, stCol, TextAnchor.MiddleRight, true, tech: true);

            RegisterInteractiveGiftNode(slot, cg, stockLbl, g, isFav);
        }

        private void BuildEftGiftIconInBox(RectTransform parent, float x, float y, float w, float h, RefitV3GiftSpec g, float scaleFrac)
        {
            var well = Box(parent, "EftItemSlot", x, y, w, h);
            var eftSprite = RefitV3MetaStore.GetOrLoadEftGiftSprite(g.EffectiveTplId);
            if (eftSprite != null)
            {
                float padX = w * (1f - scaleFrac) * 0.5f;
                float padY = h * (1f - scaleFrac) * 0.5f;
                var spImg = Box(well, "EftSprite", padX, padY, w * scaleFrac, h * scaleFrac).gameObject.AddComponent<Image>();
                spImg.sprite = eftSprite;
                spImg.preserveAspect = true;
                spImg.raycastTarget = false;
                AddCrispShadow(spImg, new Color(0f, 0f, 0f, 0.70f), 0f, -2.5f);
            }
            else
            {
                string shortNm = RefitV3MetaStore.ResolveNativeGiftShortName(g);
                V5Label(well, "ShortFallback", shortNm, 2f, 0f, w - 4f, h, 10, C(224, 198, 172, 200), TextAnchor.MiddleCenter, true);
            }
        }

        private void RegisterInteractiveGiftNode(RectTransform card, CanvasGroup cg, Text stockLbl, RefitV3GiftSpec g, bool isFav)
        {
            var node = new GiftCardRuntime
            {
                Gift = g,
                IsFav = isFav,
                Root = card,
                Group = cg,
                StockText = stockLbl
            };
            giftCardNodes.Add(node);

            var btn = HitButton(card);
            var capNode = node;
            btn.onClick.AddListener(() => SendStashGiftToCurrentDoll(capNode));
        }

        private void SendStashGiftToCurrentDoll(GiftCardRuntime node)
        {
            const bool devFreeGiftMode = false;
            if (node?.Gift == null || loungeChoice?.Character == null || plugin.Affinity == null) return;
            string charId = loungeChoice.Character.id;
            string charName = loungeChoice.Character.name;
            var g = node.Gift;
            string giftName = RefitV3MetaStore.ResolveNativeGiftName(g);

            var pmcProfile = WardrobeUI.Current?.CurrentPmcProfile ?? plugin.CurrentProfile();
            if (!RefitV3MetaStore.TryConsumeOneStashGift(pmcProfile, g.EffectiveTplId, devFreeGiftMode))
            {
                PlayEftSound(EUISoundType.ErrorMessage);
                EnqueueSystemToast("仓库暂无", ExiliumLanguage.Choice("仓库中暂无【" + giftName + "】", "Out of stock: " + giftName), "可在战局搜刮或跳蚤市场/商人处购入后再行馈赠", "muted");
                return;
            }

            int gainXp = node.IsFav ? g.favXp : g.xp;
            bool leveledUp = plugin.Affinity.AddGiftXp(charId, gainXp, out _, out int newLv);
            PlayUiSfx(leveledUp ? ElmoSfx.CovenantBell : ElmoSfx.GiftChime, leveledUp ? 0.84f : 0.76f, node.IsFav ? 1.04f : 1.0f);
            if (leveledUp)
                plugin.ForceImmediateRefresh();

            // Update ALL matching gift cards (both in Favorite Showcase & Stash Drawer) in sync!
            var updatedCounts = RefitV3MetaStore.CountStashGifts(pmcProfile, new[] { g });
            updatedCounts.TryGetValue(g.EffectiveTplId, out int remOwned);
            for (int i = 0; i < giftCardNodes.Count; i++)
            {
                var gn = giftCardNodes[i];
                if (gn.Gift == null || gn.Gift.EffectiveTplId != g.EffectiveTplId) continue;
                if (gn.StockText != null)
                {
                    bool isHero = gn.Root != null && gn.Root.name.StartsWith("FavSignatureHero_", StringComparison.Ordinal);
                    gn.StockText.text = devFreeGiftMode ? "×∞" : ((isHero ? ExiliumLanguage.Choice("库存 ×", "Stock ×") : "×") + remOwned);
                    if (!devFreeGiftMode && remOwned <= 0)
                        gn.StockText.color = C(190, 86, 96);
                }
                if (gn.Group != null && !devFreeGiftMode)
                    gn.Group.alpha = remOwned <= 0 ? 0.56f : 1f;
                if (gn == node)
                    gn.PulseTimer = 0f;
            }

            SyncGiftCovenantBannerState(instant: false);
            TriggerDormFavorRibbon(charId, gainXp, node.IsFav, leveledUp, newLv);

            string stgTitle = GentleStageSpecs[Mathf.Clamp(newLv, 1, 5) - 1].Title;
            EnqueueSystemToast(
                leveledUp ? "契合晋升" : (node.IsFav ? "偏爱共鸣" : "馈赠心意"),
                ExiliumLanguage.Choice("赠予 " + charName + "「" + giftName + "」", "Gave " + giftName + " to " + ExiliumLanguage.Display(charName)),
                leveledUp
                    ? (ExiliumLanguage.Choice("心智契合升至 ", "Affinity level ") + newLv.ToString("00") + " · " + ExiliumLanguage.Display(stgTitle))
                    : (ExiliumLanguage.Choice("契合度 +", "Affinity +") + gainXp + (devFreeGiftMode ? "" : ExiliumLanguage.Choice("（剩余库存 ×" + remOwned + "）", " (remaining: " + remOwned + ")"))),
                leveledUp ? "ok" : "accent");
            TriggerRefitCovenantOrGiftVoice(loungeChoice, isCovenantVow: false, leveledUp: leveledUp, newLevel: newLv);
        }

        // ====================================================================================================
        // 60FPS LOUNGE FOLDER TABS, COVERFLOW CLOSET, KEEPSAKE RAIL & COVENANT BANNER TICKER
        // ====================================================================================================
        private void TickLoungeHubAnimations(float dt)
        {
            if (screenState != RefitScreen.L2_DollHub) return;

            // 1. Directional Subpage Glide (`衣装` <-> `档案` <-> `赠礼`, 0.32s EaseSuppleOut)
            if (loungeSubpageAnimElapsed < 0.34f)
            {
                loungeSubpageAnimElapsed += dt;
                if (outgoingLoungeSubpage != null)
                {
                    float to = Mathf.Clamp01(loungeSubpageAnimElapsed / 0.16f);
                    if (outgoingLoungeGroup != null) outgoingLoungeGroup.alpha = 1f - to;
                    outgoingLoungeSubpage.anchoredPosition = new Vector2(Mathf.Lerp(0f, -loungeSubpageDirX * 0.60f, to), 0f);
                    if (to >= 1f)
                    {
                        outgoingLoungeSubpage.gameObject.SetActive(false);
                        Object.Destroy(outgoingLoungeSubpage.gameObject);
                        outgoingLoungeSubpage = null;
                        outgoingLoungeGroup = null;
                    }
                }
                if (activeLoungeSubpage != null && activeLoungeGroup != null)
                {
                    float ti = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(loungeSubpageAnimElapsed / 0.32f));
                    activeLoungeGroup.alpha = ti;
                    activeLoungeSubpage.anchoredPosition = new Vector2(Mathf.Lerp(loungeSubpageDirX, 0f, ti), 0f);
                }
            }

            // 2. Subview 02: Revolving CoverFlow Closet + Accessory Valet Cross-Slide
            if (hubTab == DollHubTab.Outfit)
            {
                if (outfitDrawers.Count > 0)
                    ComputeCoverFlowOrbitTargets(instant: false, dt: dt);

                if (accTraySwapElapsed < 0.30f && outfitAccessoryContentGroup != null)
                {
                    accTraySwapElapsed += dt;
                    float u = ElmoMotion.EaseOutCubic(Mathf.Clamp01(accTraySwapElapsed / 0.28f));
                    outfitAccessoryContentGroup.alpha = Mathf.Lerp(0.35f, 1f, u);
                    var rt = Gfl2Cast.As<RectTransform>(outfitAccessoryContentGroup.transform);
                    if (rt != null) rt.anchoredPosition = new Vector2(0f, -Mathf.Lerp(6f, 0f, u));
                }
            }

            // 3. Subview 04: Covenant Banner 5-Stage Crossfade, Keepsake Rail Glide & Gift Card Pulse
            if (hubTab == DollHubTab.Gift)
            {
                if (covenantStageLayers != null && loungeChoice?.Character != null && plugin.Affinity != null)
                {
                    int lv = Mathf.Clamp(plugin.Affinity.GetLevel(loungeChoice.Character.id), 1, 5);
                    for (int i = 0; i < 5; i++)
                    {
                        var r = covenantStageLayers[i];
                        if (r == null) continue;
                        float want = (i == lv - 1) ? 1f : 0f;
                        float cur = r.color.a;
                        if (Mathf.Abs(cur - want) > 0.004f)
                            r.color = new Color(1f, 1f, 1f, Mathf.MoveTowards(cur, want, dt / 0.30f));
                    }
                }

                if (covenantGrooveFill != null && Mathf.Abs(covenantCurrentPct - covenantTargetPct) > 0.001f)
                {
                    covenantCurrentPct = Mathf.Lerp(covenantCurrentPct, covenantTargetPct, Mathf.Clamp01(dt * 9.5f));
                    float maxW = Mathf.Round(1144f * 0.781f);
                    covenantGrooveFill.sizeDelta = new Vector2(maxW * covenantCurrentPct, covenantGrooveFill.sizeDelta.y);
                }

                if (favRailTrack != null && Mathf.Abs(favRailCurrentX - favRailTargetX) > 0.2f)
                {
                    favRailCurrentX = Mathf.Lerp(favRailCurrentX, favRailTargetX, Mathf.Clamp01(dt * 12f));
                    favRailTrack.anchoredPosition = new Vector2(-favRailCurrentX, 0f);
                }

                if (gentleRulesPopoverGroup != null && gentleRulesPopoverBox != null)
                {
                    float wantPop = (gentleRulesHovered || gentleRulesPinned) ? 1f : 0f;
                    if (Mathf.Abs(gentleRulesPopoverGroup.alpha - wantPop) > 0.004f)
                    {
                        gentleRulesPopoverGroup.alpha = Mathf.MoveTowards(gentleRulesPopoverGroup.alpha, wantPop, dt / 0.20f);
                        gentleRulesPopoverGroup.blocksRaycasts = gentleRulesPopoverGroup.alpha > 0.5f;
                        gentleRulesPopoverGroup.interactable = gentleRulesPopoverGroup.alpha > 0.5f;
                        float sc = Mathf.Lerp(0.98f, 1f, gentleRulesPopoverGroup.alpha);
                        gentleRulesPopoverBox.localScale = new Vector3(sc, sc, 1f);
                    }
                }

                for (int i = 0; i < giftCardNodes.Count; i++)
                {
                    var gn = giftCardNodes[i];
                    if (gn.PulseTimer < 0.36f && gn.Root != null)
                    {
                        gn.PulseTimer += dt;
                        float u = Mathf.Clamp01(gn.PulseTimer / 0.36f);
                        float sc = 1f + 0.042f * Mathf.Sin(u * Mathf.PI);
                        gn.Root.localScale = new Vector3(sc, sc, 1f);
                        if (u >= 1f) gn.Root.localScale = Vector3.one;
                    }
                }
            }
        }
    }
}
