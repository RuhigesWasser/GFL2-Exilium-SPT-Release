using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    // V5.3 Screen 1: Friendly L1 Hangar (`364px` Primary PMC Hero Platform + `748px` Stepped-Down Escort Gantry + Live Catapult VFX)
    // V5.3 Screen 2: Friendly L2A Character Picker (`264px` Frameless Crest Spine + Giant Watermark + `5-Col` `158x192` Aspect-Locked Matrix)
    internal sealed partial class WardrobePage
    {
        private sealed class EscortBayV5Runtime
        {
            public int SeatIndex; // 1..4
            public string SlotKey;
            public WardrobeChoice Choice;
            public bool IsAssigned;
            public bool Deployed;
            public bool SortieDeferred;
            public float StandbyBlend; // 0 = Sortie, 1 = Standby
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

        // ====================================================================================================
        // SCREEN 1: FRIENDLY L1 HANGAR (`364px` Frameless Hero Platform vs `748px` Stepped-Down Escort Gantry)
        // Exact 1:1 implementation of approved `render_l1_vfx_mid.png` / `elmo_v5_refit_suite.html`
        // ====================================================================================================
        private void BuildFriendlyL1Screen(RectTransform area, float topOffset)
        {
            escortBaysV5.Clear();
            l1StaggerElapsed = 0f;

            float padTop = 20f + topOffset;
            float availH = StageH - padTop - 22f; // 758px when dev drawer closed

            // 1. LEFT 364px PRIMARY PMC HERO PLATFORM (Frameless architectural stage)
            const float heroX = 30f;
            const float heroW = 364f;
            BuildPmcHeroPlatformV5(area, heroX, padTop, heroW, availH);

            // 2. CENTER 34px HANGAR CORRIDOR SUBTLE DIVIDER
            var corr = Box(area, "HangarCorridor", heroX + heroW, padTop + 36f, 34f, availH - 44f);
            var divLine = Box(corr, "LaserRule", 16.5f, 0f, 1f, availH - 44f).gameObject.AddComponent<Gfl2VignetteGraphic>();
            divLine.SetStops(Color.clear, new Color(0.66f, 0.72f, 0.82f, 0.16f), Color.clear, 0.5f);

            // 3. RIGHT 748px STEPPED-DOWN ESCORT GANTRY ZONE (`16px` lower skyline!)
            float gantryX = heroX + heroW + 34f; // 428f
            const float gantryW = 748f;          // 428 + 748 = 1176 (32px right margin!)
            float gantryY = padTop + 16f;
            float gantryH = availH - 16f;

            var gantryZone = Box(area, "EscortGantryZone", gantryX, gantryY, gantryW, gantryH);

            // Single-line Header (`26px` — title + English code side-by-side on the SAME row, zero overlap with rail!)
            var hdr = Box(gantryZone, "GantryHeader", 0, 0, gantryW, 26f);
            V5Label(hdr, "H2", "外勤随行整备工位", 2f, 0f, 144f, 24f, 15, C(222, 230, 244), TextAnchor.MiddleLeft, true);
            V5Label(hdr, "SubEn", "ESCORT BAYS // 01-04", 150f, 2f, 168f, 22f, 10, C(112, 126, 148), TextAnchor.MiddleLeft, true, tech: true);
            BuildDemoTierSelector(hdr);

            var statusBox = Box(hdr, "SortieStatus", gantryW - 196f, 1f, 194f, 24f);
            Image(statusBox, "Pip", 26f, 8.5f, 6f, 6f, Green);
            l1SortieCountLabel = V5Label(statusBox, "CntLbl", "", 38f, 0f, 154f, 24f, 12, C(214, 226, 240), TextAnchor.MiddleRight, true);
            RefreshL1SortieCounterLabel();

            // 4 Escort Bays (`4 * 178 + 3 * 12 = 748px` EXACTLY!)
            float bayTop = 56f;
            float bayH = gantryH - bayTop;
            const float bayW = 178f;
            const float bayGap = 12f;

            for (int seat = 1; seat <= WardrobeAssignments.EscortSeats; seat++)
            {
                float bx = (seat - 1) * (bayW + bayGap);
                BuildSingleEscortBayV5(gantryZone, seat, bx, bayTop, bayW, bayH);
            }

            // Overhead CNC Gantry Rail (`gantryW + 14 x 36` rendered on top of bay crowns at `y = 28` for authentic clamp overlap!)
            var rail = V5Raw(gantryZone, "OverheadGantryRail", -7f, 28f, gantryW + 14f, 36f, "cnc_gantry_rail", Color.white);
            if (rail != null) rail.rectTransform.SetAsLastSibling();
        }

        private string[] l1RequestedEscortIds501;

        private void ReadBaySortie501(EscortBayV5Runtime bay)
        {
            bay.Deployed = bay.IsAssigned && !string.IsNullOrEmpty(l1RequestedEscortIds501[bay.SeatIndex - 1]);
            bay.SortieDeferred = bay.IsAssigned && !bay.Deployed && EchelonSettings.Current.MasterEnabled
                && EchelonSettings.GetSlot(bay.SeatIndex).DeployEnabled;
        }

        private void RefreshL1SortieCounterLabel()
        {
            // One snapshot on screen build or explicit user change, never in the animation loop.
            l1RequestedEscortIds501 = plugin.GetRequestedEscortIds501();
            foreach (var bay in escortBaysV5)
            {
                ReadBaySortie501(bay);
                ApplyEscortBayV5VisualState(bay);
            }
            if (l1SortieCountLabel == null) return;
            int n = CountDeployedEscorts(l1RequestedEscortIds501);
            l1SortieCountLabel.text = ExiliumLanguage.Choice("已锁定 " + n + " / 4 协同出击", n + " / 4 deployed");
        }

        private void BuildPmcHeroPlatformV5(RectTransform parent, float x, float y, float w, float h)
        {
            // Frameless architectural Hero column (NO loud orange box border around column — exact match to render_l1_vfx_mid.png!)
            var hero = Box(parent, "PmcHeroPlatform", x, y, w, h);
            pmcHeroRoot = hero;

            var choice = (plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null)
                ?? plugin.Catalog.FindPlayable(plugin.ChoiceId)
                ?? plugin.Catalog.FirstPlayable;

            if (choice != null)
            {
                plugin.Catalog.Prefetch(choice.Id);
                if (choice.Character?.skins != null)
                {
                    for (int si = 0; si < choice.Character.skins.Length; si++)
                        PrefetchPortraitBytesAsync(System.IO.Path.Combine("FullStandees", choice.Character.id + "." + choice.Character.skins[si].id));
                }
            }

            var sq = choice?.Character != null
                ? RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, choice.Character.id)
                : new RefitV3SquadSpec { name = "艾莫号·指挥部", shortName = "艾莫号", logo = "Img_CampLogo_ElmoG" };

            // 1. Hero Standee & Open Calibration Stage (`w + 16 = 380px` wide so full uncropped veils/wings/weapons breathe naturally!)
            const float consoleH = 206f;
            float stageY = 18f;
            float stageH = Mathf.Max(280f, h - stageY - consoleH);
            float sw = w + 16f;
            var stageBox = Box(hero, "HeroStandeeStage", -8f, stageY, sw, stageH);
            stageBox.gameObject.AddComponent<RectMask2D>();
            var stageBtn = HitButton(stageBox);

            // Open architectural `.hero-calibration-rails` (left & right C-brackets + `180 / 160 / 140 / 120` height ticks)
            float railTop = 84f;
            float railH = Mathf.Max(140f, stageH - railTop - 22f);
            Image(stageBox, "CalRailL", 8f, railTop, 1f, railH, new Color(0.74f, 0.80f, 0.88f, 0.16f));
            Image(stageBox, "CalRailLT", 8f, railTop, 14f, 1f, new Color(0.94f, 0.43f, 0.12f, 0.42f));
            Image(stageBox, "CalRailLB", 8f, railTop + railH, 14f, 1f, new Color(0.74f, 0.80f, 0.88f, 0.16f));

            Image(stageBox, "CalRailR", sw - 9f, railTop, 1f, railH, new Color(0.74f, 0.80f, 0.88f, 0.16f));
            Image(stageBox, "CalRailRT", sw - 22f, railTop, 14f, 1f, new Color(0.74f, 0.80f, 0.88f, 0.16f));
            Image(stageBox, "CalRailRB", sw - 22f, railTop + railH, 14f, 1f, new Color(0.74f, 0.80f, 0.88f, 0.16f));

            string[] calTicks = { "180", "160", "140", "120" };
            for (int t = 0; t < calTicks.Length; t++)
            {
                float ty = railTop + 44f + t * 52f;
                if (ty > stageH - 54f) break;
                V5Label(stageBox, "TickLbl_" + t, calTicks[t], 14f, ty, 28f, 14f, 9, new Color(0.66f, 0.72f, 0.80f, 0.34f), TextAnchor.MiddleLeft, false, tech: true, minFitDelta: 0);
            }

            // Right-aligned Camp Emblem Watermark (`158 x 158` at `right: 12px, top: 34px`, opacity `0.08`)
            var campTex = ThemeTexture(sq.logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
            if (campTex != null)
                ContainRaw(stageBox, "HeroCampWatermark", campTex, sw - 170f, 34f, 158f, 158f, new Color(1f, 1f, 1f, 0.08f));

            // Uniform-Scale Uncropped Full Standee (`desiredTallH = 566`, `desiredTopY = 10` — 100% consistent head/body scale!)
            if (choice != null)
            {
                float wrapH = stageH - 22f;
                var wrap = Box(stageBox, "HeroStandeeWrap", 0f, 0f, sw, wrapH);
                wrap.pivot = new Vector2(0.5f, 0.5f);
                wrap.anchoredPosition = new Vector2(sw * 0.5f, -wrapH * 0.5f);
                wrap.gameObject.AddComponent<RectMask2D>();
                pmcHeroStandeeWrap = wrap;
                pmcHeroStandeeRaw = UniformStandeeRaw(wrap, "HeroStandee", choice, sw, wrapH,
                    plugin.AppearanceEnabled ? Color.white : new Color(0.48f, 0.52f, 0.58f, 0.80f),
                    desiredTallH: 566f, desiredTopY: 10f);

                // Smooth lower-edge fade melting legs seamlessly into the 3D turntable pedestal (`mask-image: linear-gradient`)
                var seamFade = Box(wrap, "PlinthSeamFade", 0f, wrapH - 68f, sw, 68f).gameObject.AddComponent<Gfl2VignetteGraphic>();
                seamFade.SetStops(Color.clear, new Color(0.035f, 0.048f, 0.072f, 0.56f), new Color(0.032f, 0.044f, 0.066f, 0.96f), 0.45f);
            }

            // 3D Turntable Plinth (`376 x 84` anchored cleanly over the lower seam!)
            V5Raw(stageBox, "TurntablePlinth", (sw - 376f) * 0.5f, stageH - 76f, 376f, 82f, "cnc_turntable_plinth", new Color(1f, 1f, 1f, 0.96f));

            var hov = stageBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hov.OnEnter = () => pmcHeroHovered = true;
            hov.OnExit = () => pmcHeroHovered = false;

            stageBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.72f);
                OpenCharacterPicker(SelfKey);
            });

            // 2. Top Clamp (`244 x 40` `crown_pmc` + muted `BAY-00 // LEAD` — rendered above standee head!)
            var topClamp = Box(hero, "HeroTopClamp", 0f, 0f, w, 40f);
            var crownBox = Box(topClamp, "PmcCrown", 0f, 0f, 244f, 40f);
            V4Raw(crownBox, "CrownImg", 0f, 0f, 244f, 40f, "crown_pmc", Color.white, true);
            string crownTxt = !plugin.AppearanceEnabled ? "本人 · 原版外观" : "本人 · 主战席";
            var crLbl = V5Label(crownBox, "CrownLbl", crownTxt, 86f, 0f, 148f, 38f, 13, C(25, 29, 38), TextAnchor.MiddleCenter, true);
            AddCrispShadow(crLbl, new Color(1f, 1f, 1f, 0.55f), 0f, -0.8f);

            var crownBtn = HitButton(crownBox);
            var capChoice = choice;
            crownBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.68f);
                activeSlotKey = SelfKey;
                if (!plugin.AppearanceEnabled)
                {
                    try { plugin.PreviewWardrobeChoice(WardrobeAssignments.Original); } catch { }
                    EnqueueSystemToast("3D 视窗", "本人 · 塔科夫原版外观", "左侧角色建模已同步切换", "muted");
                }
                else if (capChoice != null)
                {
                    try { plugin.PreviewWardrobeChoice(capChoice.Id); } catch { }
                    EnqueueSystemToast("3D 视窗", ExiliumLanguage.Display(capChoice.Character.name) + " · " + ExiliumLanguage.Clothing(capChoice.Character.id + "/" + capChoice.Skin.id, capChoice.Skin.name), "左侧角色建模预览已同步切换", "accent");
                }
            });

            V5Label(topClamp, "BayZero", "BAY-00 // LEAD", w - 122f, 0f, 120f, 40f, 10, new Color(0.69f, 0.75f, 0.83f, 0.48f), TextAnchor.MiddleRight, true, tech: true, minFitDelta: 0);
            BuildCommanderDeck(hero, capChoice, w, h - consoleH);
        }

        private void CycleOwnScavModeV5(WardrobeChoice pmcChoice, WardrobeChoice customScavChoice)
        {
            var sm = plugin.Assignments.GetOwnScavMode();
            if (sm == OwnScavMode.SyncWithPmc)
            {
                var fallback = customScavChoice
                    ?? plugin.Catalog.PlayableCharacters.Where(c => c != null && !c.selfOnly).Select(c => FirstVariantChoice(c, c.skins[0])).FirstOrDefault()
                    ?? pmcChoice;
                if (fallback != null)
                    plugin.Assignments.Assign(WardrobeAssignments.OwnScav, fallback.Id);
                EnqueueSystemToast("潜伏策略", "Scav 已设为：独立指定人形", "可点右侧【换人】单独指定潜伏人形", "accent");
            }
            else if (sm == OwnScavMode.Custom)
            {
                plugin.Assignments.Assign(WardrobeAssignments.OwnScav, WardrobeAssignments.Original);
                EnqueueSystemToast("潜伏策略", "Scav 已设为：塔科夫原版外观", "", "muted");
            }
            else
            {
                plugin.Assignments.Assign(WardrobeAssignments.OwnScav, WardrobeAssignments.SyncPmc);
                EnqueueSystemToast("潜伏策略", "Scav 已设为：与 PMC 同步", "", "ok");
            }
            RenderCurrentScreen(keepScroll: true, animatePane: false);
        }

        private void BuildSingleEscortBayV5(RectTransform parent, int seatIdx, float x, float y, float bayW, float bayH)
        {
            string slotKey = "escort." + seatIdx;
            var choice = ResolveEscortSeatDisplayChoice(seatIdx, out bool isAssigned);

            var sq = choice?.Character != null
                ? RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, choice.Character.id)
                : new RefitV3SquadSpec { name = "艾莫号", shortName = "艾莫号", logo = "Img_CampLogo_ElmoG" };

            var bayRoot = Box(parent, "EscortBay_0" + seatIdx, x, y, bayW, bayH);
            var bayCg = bayRoot.gameObject.AddComponent<CanvasGroup>();

            var rt = new EscortBayV5Runtime
            {
                SeatIndex = seatIdx,
                SlotKey = slotKey,
                Choice = choice,
                IsAssigned = isAssigned,
                EntranceDelay = (seatIdx - 1) * 0.045f,
                BayRoot = bayRoot,
                BayEntranceGroup = bayCg
            };
            ReadBaySortie501(rt);
            bool deployed = rt.Deployed;
            rt.StandbyBlend = deployed ? 0f : 1f;

            // 1. Dark-Anodized Bay Crown (`178 x 34` — exact @2x `356 x 68`)
            const float crownH = 34f;
            var crownBox = Box(bayRoot, "AnodizedCrown", 0f, 0f, bayW, crownH);
            rt.CrownActiveRaw = V5Raw(crownBox, "CrownAct", 0f, 0f, bayW, crownH, "crown_0" + seatIdx + "_anodized_active", Color.white, true);
            rt.CrownStandbyRaw = V5Raw(crownBox, "CrownStb", 0f, 0f, bayW, crownH, "crown_0" + seatIdx + "_anodized_standby", Color.clear, false);
            var crownBtn = HitButton(crownBox);

            string sqShort = !isAssigned ? "空缺待命" : (sq.shortName ?? sq.name);
            rt.CrownTitleText = V5Label(crownBox, "SqLbl", sqShort, 48f, 1f, bayW - 54f, crownH - 2f, 11, C(226, 234, 246), TextAnchor.MiddleCenter, true);
            AddCrispShadow(rt.CrownTitleText, Color.black);

            var capChoice = choice;
            crownBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.68f);
                if (capChoice != null)
                {
                    activeSlotKey = slotKey;
                    try { plugin.PreviewWardrobeChoice(capChoice.Id); } catch { }
                    EnqueueSystemToast("3D 视窗", ExiliumLanguage.Display(capChoice.Character.name) + " · " + ExiliumLanguage.Clothing(capChoice.Character.id + "/" + capChoice.Skin.id, capChoice.Skin.name), ExiliumLanguage.Choice("左侧建模已切换至 0" + seatIdx + " 号随行人形", "Previewing escort 0" + seatIdx), "accent");
                }
            });

            // 2. Bay Cradle (`bayH - 34 - 6 - 50 - 7`)
            const float mfdH = 50f;
            float cradleY = crownH + 6f;
            float cradleH = Mathf.Max(260f, bayH - cradleY - mfdH - 7f);
            var cradle = Chamfer(bayRoot, "BayCradle", 0f, cradleY, bayW, cradleH,
                C(16, 21, 30, 198), C(10, 14, 21, 242), C(168, 184, 208, 36), 0f, 6f, 1.0f, null, false).rectTransform;
            cradle.gameObject.AddComponent<RectMask2D>();

            if (choice != null)
            {
                plugin.Catalog.Prefetch(choice.Id);
                if (choice.Character?.skins != null)
                {
                    for (int si = 0; si < choice.Character.skins.Length; si++)
                        PrefetchPortraitBytesAsync(System.IO.Path.Combine("FullStandees", choice.Character.id + "." + choice.Character.skins[si].id));
                }
            }

            // Catapult Warm-Amber + Emerald Uplight (`elmo_v5_refit_suite.html` line 567)
            var upBox = Box(cradle, "CatapultUplight", 0f, cradleH - 180f, bayW, 180f);
            rt.UplightGroup = upBox.gameObject.AddComponent<CanvasGroup>();
            rt.UplightGroup.blocksRaycasts = false;
            var upVig = upBox.gameObject.AddComponent<Gfl2VignetteGraphic>();
            upVig.SetStops(Color.clear, new Color(0.94f, 0.49f, 0.15f, 0.08f), new Color(0.94f, 0.46f, 0.14f, 0.24f), 0.48f);

            // Portrait Click Zone (100% Uniform-Scale Uncropped Standee — ALL 4 bays share identical head size & eye-line!)
            float portH = cradleH - 4f;
            float portW = bayW - 2f;
            var portBox = Box(cradle, "BayPortrait", 1f, 2f, portW, portH);
            var portBtn = HitButton(portBox);

            if (choice != null)
            {
                var zoomWrap = Box(portBox, "PortZoomWrap", 0f, 0f, portW, portH);
                zoomWrap.pivot = new Vector2(0.5f, 0.5f);
                zoomWrap.anchoredPosition = new Vector2(portW * 0.5f, -portH * 0.5f);
                rt.PortraitZoomRoot = zoomWrap;
                rt.PortraitRaw = UniformStandeeRaw(zoomWrap, "Standee", choice, portW, portH,
                    Color.white, desiredTallH: 556f, desiredTopY: 16f);
            }

            var bHov = portBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
            bHov.OnEnter = () => rt.Hovered = true;
            bHov.OnExit = () => rt.Hovered = false;
            portBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.72f);
                OpenCharacterPicker(slotKey);
            });

            // Standby Shutter Veil
            var veilBox = Box(cradle, "StandbyVeil", 0f, 0f, bayW, portH);
            rt.StandbyVeilGroup = veilBox.gameObject.AddComponent<CanvasGroup>();
            rt.StandbyVeilGroup.blocksRaycasts = false;
            Image(veilBox, "Dim", 0f, 0f, bayW, portH, new Color(0.03f, 0.05f, 0.08f, 0.52f));
            var stHatch = Box(veilBox, "Hatch", 0f, 0f, bayW, portH).gameObject.AddComponent<Gfl2StripeGraphic>();
            stHatch.Pitch = 12f;
            stHatch.BarWidth = 2f;
            stHatch.color = new Color(0.58f, 0.64f, 0.72f, 0.05f);
            stHatch.raycastTarget = false;

            // Launch Clear HUD Stamp (`LAUNCH CLEAR // 出击放行` flashes during catapult launch!)
            var stampBox = Chamfer(cradle, "LaunchStamp", 14f, portH * 0.44f, bayW - 28f, 24f,
                C(12, 46, 36, 238), C(8, 28, 22, 244), Green, 4f, 4f, 1.2f).rectTransform;
            rt.LaunchStampGroup = stampBox.gameObject.AddComponent<CanvasGroup>();
            rt.LaunchStampGroup.alpha = 0f;
            rt.LaunchStampGroup.blocksRaycasts = false;
            V5Label(stampBox, "Txt", "LAUNCH CLEAR // 出击放行", 4f, 0f, bayW - 36f, 24f, 9, C(167, 243, 208), TextAnchor.MiddleCenter, true, tech: true);

            // Top-Right Affinity Ring
            if (choice?.Character != null && !choice.Character.selfOnly)
            {
                var ab = DrawFriendlyL1AffinityWidget(cradle, choice.Character.id, bayW - 42f, 8f, 34f, 34f);
                if (ab != null) rt.AffinityGroup = ab.gameObject.AddComponent<CanvasGroup>();
            }

            BuildEscortDeck(cradle,rt,bayW,cradleH);

            // Persimmon-orange 2px bottom lip along BayCradle (`border-bottom: 2px solid rgba(240,110,30,0.68)` in render_l1_vfx_mid.png!)
            rt.CradleBottomLip = Image(cradle, "CradleBottomLip", 0f, cradleH - 2f, bayW, 2f, new Color(0.94f, 0.43f, 0.12f, 0.72f));

            // Whole-Cradle Catapult Scan-Beam Overlay
            var fxBox = Box(cradle, "CatapultBeamOverlay", 0f, 0f, bayW, cradleH);
            rt.SweepOverlayGroup = fxBox.gameObject.AddComponent<CanvasGroup>();
            rt.SweepOverlayGroup.alpha = 0f;
            rt.SweepOverlayGroup.blocksRaycasts = false;
            var beamRect = Box(fxBox, "Beam", -6f, 0f, bayW + 12f, 130f);
            rt.SweepBeam = beamRect.gameObject.AddComponent<Gfl2SweepBeamGraphic>();

            // 3. Gundam MFD Dispatch Panel (`178 x 50`)
            float mfdY = bayH - mfdH;
            var mfdBox = Box(bayRoot, "MfdDispatchPanel", 0f, mfdY, bayW, mfdH);
            rt.MfdActiveRaw = V5Raw(mfdBox, "MfdAct", 0f, 0f, bayW, mfdH, "mfd_gundam_sortie_active", Color.white, true);
            rt.MfdStandbyRaw = V5Raw(mfdBox, "MfdStb", 0f, 0f, bayW, mfdH, "mfd_gundam_sortie_standby", Color.clear, false);
            rt.MfdFlashOverlay = Image(mfdBox, "IgniteFlash", 4f, 4f, bayW - 8f, mfdH - 8f, Color.clear);
            var mfdBtn = HitButton(mfdBox);

            rt.MfdCaptionText = V5Label(mfdBox, "ReticleTxt", deployed ? "协同出击" : "驻车待命",
                24f, 0f, bayW - 48f, mfdH, 13, C(255, 243, 223), TextAnchor.MiddleCenter, true, minFitDelta: 0);
            AddCrispShadow(rt.MfdCaptionText, Color.black);

            mfdBtn.onClick.AddListener(() => ToggleEscortBaySortieV5(rt));

            ApplyEscortBayV5VisualState(rt);
            escortBaysV5.Add(rt);
        }

        private void ToggleEscortBaySortieV5(EscortBayV5Runtime rt)
        {
            if (rt == null) return;
            // An empty bay can have a sample portrait. Only the picker confirmation assigns a doll.
            if (!rt.IsAssigned)
            {
                OpenCharacterPicker(rt.SlotKey);
                return;
            }

            var slot = EchelonSettings.GetSlot(rt.SeatIndex);
            bool nextDeploy = !(slot.DeployEnabled && EchelonSettings.Current.MasterEnabled);
            slot.DeployEnabled = nextDeploy;
            if (nextDeploy && !EchelonSettings.Current.MasterEnabled)
                EchelonSettings.Current.MasterEnabled = true;
            EchelonSettings.Save();

            RefreshL1SortieCounterLabel();
            if (nextDeploy && !rt.Deployed)
            {
                PlayUiSfx(ElmoSfx.SortieStandby, 0.78f);
                EnqueueSystemToast("BAY-0" + rt.SeatIndex, ExiliumLanguage.Choice(
                    "出击设置已保留，当前席位暂不可用", "Preference saved. Seat currently unavailable."), "", "muted");
                return;
            }
            PlayUiSfx(nextDeploy ? ElmoSfx.SortieEngage : ElmoSfx.SortieStandby, 0.78f);

            rt.SweepUpward = nextDeploy;
            rt.SweepDuration = nextDeploy ? 0.62f : 0.50f;
            rt.SweepTimer = 0f;
            if (rt.SweepBeam != null)
            {
                if (nextDeploy)
                    rt.SweepBeam.SetBeamColors(new Color(0.98f, 0.88f, 0.45f, 0.68f), new Color(0.20f, 0.85f, 0.62f, 0f));
                else
                    rt.SweepBeam.SetBeamColors(new Color(0.58f, 0.65f, 0.74f, 0.48f), Color.clear);
            }

            string charNm = rt.Choice?.Character?.name ?? ("0" + rt.SeatIndex);
            EnqueueSystemToast(
                nextDeploy ? ("BAY-0" + rt.SeatIndex + ExiliumLanguage.Choice(" 弹射放行", " deployed")) : ("BAY-0" + rt.SeatIndex + ExiliumLanguage.Choice(" 机库挂起", " on standby")),
                ExiliumLanguage.Display(charNm) + (nextDeploy ? ExiliumLanguage.Choice(" 已锁定协同出击序列", " joins the squad") : ExiliumLanguage.Choice(" 已转入驻车休整待命", " returns to standby")),
                "",
                nextDeploy ? "ok" : "muted");

            if (nextDeploy && rt.Choice != null)
                TriggerRefitSlotOrSortieVoice(rt.SlotKey, rt.Choice);
            else if (!nextDeploy)
                OnRefitStandby(rt.Choice);
        }

        private void ApplyEscortBayV5VisualState(EscortBayV5Runtime rt)
        {
            float s = rt.StandbyBlend;
            float h = rt.HoverBlend;

            if (rt.CrownActiveRaw != null) rt.CrownActiveRaw.color = new Color(1f, 1f, 1f, 1f - s);
            if (rt.CrownStandbyRaw != null) rt.CrownStandbyRaw.color = new Color(1f, 1f, 1f, s);
            if (rt.CrownTitleText != null)
                rt.CrownTitleText.color = Color.Lerp(C(236, 242, 252), C(148, 160, 178), s);

            if (rt.PortraitRaw != null)
            {
                float lum = Mathf.Lerp(1.0f, 0.56f, s) + h * 0.07f;
                rt.PortraitRaw.color = new Color(lum, lum, Mathf.Lerp(lum, lum * 1.05f, s), 1f);
            }
            if (rt.PortraitZoomRoot != null)
            {
                float sc = Mathf.Lerp(1f, 0.978f, s) + h * 0.022f;
                rt.PortraitZoomRoot.localScale = new Vector3(sc, sc, 1f);
            }

            if (rt.UplightGroup != null) rt.UplightGroup.alpha = 1f - s;
            if (rt.StandbyVeilGroup != null) rt.StandbyVeilGroup.alpha = s;
            if (rt.AffinityGroup != null) rt.AffinityGroup.alpha = Mathf.Lerp(1f, 0.42f, s);
            if (rt.CradleBottomLip != null)
                rt.CradleBottomLip.color = Color.Lerp(new Color(0.94f, 0.43f, 0.12f, 0.74f), new Color(0.58f, 0.64f, 0.72f, 0.12f), s);

            if (rt.MfdActiveRaw != null) rt.MfdActiveRaw.color = new Color(1f, 1f, 1f, 1f - s);
            if (rt.MfdStandbyRaw != null) rt.MfdStandbyRaw.color = new Color(1f, 1f, 1f, s);
            if (rt.MfdCaptionText != null)
            {
                rt.MfdCaptionText.text = rt.SortieDeferred ? ExiliumLanguage.Choice("暂缓出击", "Deferred") :
                    ExiliumLanguage.Display(!rt.IsAssigned ? "待调遣" : (rt.Deployed ? "协同出击" : "驻车待命"));
                rt.MfdCaptionText.color = Color.Lerp(C(255, 243, 223), C(124, 134, 150), s);
            }
        }

        private void TickFriendlyL1Animations(float dt)
        {
            if (screenState == RefitScreen.L2_CharPicker)
            {
                if (pickerStaggerElapsed < 0.45f)
                {
                    pickerStaggerElapsed += dt;
                    for (int i = 0; i < pickerCardsV5.Count; i++)
                    {
                        var c = pickerCardsV5[i];
                        if (c.Root == null) continue;
                        float delay = Mathf.Min(0.18f, (i / 5) * 0.035f + (i % 5) * 0.012f);
                        float u = ElmoMotion.EaseSnapOut(Mathf.Clamp01((pickerStaggerElapsed - delay) / 0.24f));
                        float sc = Mathf.Lerp(0.94f, c.TargetScale, u);
                        c.Root.localScale = new Vector3(sc, sc, 1f);
                    }
                }
                return;
            }

            if (screenState != RefitScreen.L1_Friendly) return;

            // Staggered Hangar Bay Entrance (`0.38s`)
            if (l1StaggerElapsed < 0.46f)
            {
                l1StaggerElapsed += dt;
                for (int i = 0; i < escortBaysV5.Count; i++)
                {
                    var b = escortBaysV5[i];
                    if (b.BayRoot == null || b.BayEntranceGroup == null) continue;
                    float u = ElmoMotion.EaseSuppleOut(Mathf.Clamp01((l1StaggerElapsed - b.EntranceDelay) / 0.28f));
                    b.BayEntranceGroup.alpha = u;
                }
            }

            // Hero Standee subtle hover lift
            float wantHeroHov = pmcHeroHovered ? 1f : 0f;
            if (Mathf.Abs(pmcHeroHoverBlend - wantHeroHov) > 0.002f)
            {
                pmcHeroHoverBlend = Mathf.MoveTowards(pmcHeroHoverBlend, wantHeroHov, dt / 0.18f);
                if (pmcHeroStandeeWrap != null)
                {
                    float sc = 1f + pmcHeroHoverBlend * 0.022f;
                    pmcHeroStandeeWrap.localScale = new Vector3(sc, sc, 1f);
                }
            }

            // Escort Bays Sortie/Standby + Catapult Scan-Beam VFX
            for (int i = 0; i < escortBaysV5.Count; i++)
            {
                var rt = escortBaysV5[i];
                if (rt.BayRoot == null) continue;

                float wantStandby = rt.Deployed ? 0f : 1f;
                float wantHover = rt.Hovered ? 1f : 0f;
                bool dirty = false;

                if (Mathf.Abs(rt.StandbyBlend - wantStandby) > 0.002f)
                {
                    rt.StandbyBlend = Mathf.MoveTowards(rt.StandbyBlend, wantStandby, dt / 0.34f);
                    dirty = true;
                }
                if (Mathf.Abs(rt.HoverBlend - wantHover) > 0.002f)
                {
                    rt.HoverBlend = Mathf.MoveTowards(rt.HoverBlend, wantHover, dt / 0.18f);
                    dirty = true;
                }
                if (dirty)
                    ApplyEscortBayV5VisualState(rt);

                if (rt.SweepOverlayGroup != null && rt.SweepBeam != null && rt.SweepTimer < rt.SweepDuration)
                {
                    rt.SweepTimer += dt;
                    float u = Mathf.Clamp01(rt.SweepTimer / rt.SweepDuration);
                    float eased = rt.SweepUpward ? ElmoMotion.EaseSuppleOut(u) : ElmoMotion.EaseSnapOut(u);
                    float h = rt.SweepOverlayGroup.transform.GetComponent<RectTransform>().rect.height;
                    float yPos = rt.SweepUpward ? Mathf.Lerp(h + 10f, -130f, eased) : Mathf.Lerp(-130f, h + 10f, eased);
                    rt.SweepBeam.rectTransform.anchoredPosition = new Vector2(-6f, -yPos);

                    float alpha = Mathf.Sin(u * Mathf.PI);
                    rt.SweepOverlayGroup.alpha = alpha * 0.92f;
                    if (rt.LaunchStampGroup != null)
                        rt.LaunchStampGroup.alpha = rt.SweepUpward ? Mathf.Sin(Mathf.Clamp01(u * 1.2f) * Mathf.PI) : 0f;
                    if (rt.MfdFlashOverlay != null)
                    {
                        float flash = rt.SweepUpward ? Mathf.Max(0f, 1f - u * 2.8f) * 0.32f : 0f;
                        rt.MfdFlashOverlay.color = new Color(0.45f, 0.98f, 0.78f, flash);
                    }
                    if (u >= 1f)
                    {
                        rt.SweepOverlayGroup.alpha = 0f;
                        if (rt.LaunchStampGroup != null) rt.LaunchStampGroup.alpha = 0f;
                        if (rt.MfdFlashOverlay != null) rt.MfdFlashOverlay.color = Color.clear;
                    }
                }
            }
        }

        private RectTransform DrawFriendlyL1AffinityWidget(Transform parent, string charId, float x, float y, float w, float h)
        {
            return null;
        }

        // ====================================================================================================
        // SCREEN 2: FRIENDLY L2A CHARACTER PICKER (`264px` Frameless Crest Spine + `5-Col` `158x192` Matrix)
        // ====================================================================================================
        private List<RefitV3SquadSpec> GetOrderedSquadsForActivePickerSeat()
        {
            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            var meta = RefitV3MetaStore.EnsureLoaded(plugin.Catalog.Root);
            var allSquads = (meta.squads ?? Array.Empty<RefitV3SquadSpec>())
                .Where(sq => sq != null && (allowSelfOnly || !sq.selfOnlySquad))
                .ToList();

            if (!allowSelfOnly)
                return allSquads;

            var cmdSquads = allSquads.Where(sq => sq.selfOnlySquad).ToList();
            var others = allSquads.Where(sq => !sq.selfOnlySquad).ToList();
            cmdSquads.AddRange(others);
            return cmdSquads;
        }

        private bool RemotePickerReady => screenState == RefitScreen.L2_CharPicker &&
            activeSlotKey == WardrobeAssignments.RemotePlayer && !pickerPreviewPending;

        private void SetRemoteMode(string mode)
        {
            if (!RemotePickerReady) return;
            plugin.Assignments.Assign(WardrobeAssignments.RemotePlayer, mode);
            ReturnToFriendlyL1();
        }

        private void BuildFriendlyCharPickerScreen(RectTransform area, bool keepScroll)
        {
            pickerSpineRows.Clear();
            pickerCardsV5.Clear();
            pickerStaggerElapsed = 0f;

            const float padX = 26f;
            const float padTop = 16f;
            float innerW = LogicW - padX * 2f; // 1156px

            // 1. Top MFD Dispatch Bar (`1156 x 42`)
            var bar = Chamfer(area, "PickerDispatchBar", padX, padTop, innerW, 42f,
                C(18, 23, 33, 228), C(11, 14, 21, 240), C(90, 106, 134, 96), 6f, 5f, 1f).rectTransform;

            bool remote = activeSlotKey == WardrobeAssignments.RemotePlayer;
            string bayCode = remote ? "CO-OP // TEAMMATES" : activeSlotKey == SelfKey
                ? "BAY-00 // COMMAND LEAD"
                : (activeSlotKey == WardrobeAssignments.OwnScav ? "SCAV // COVERT OPS" : ("BAY-0" + activeSlotKey.Replace("escort.", "") + " // ESCORT SLOT"));
            var chip = Chamfer(bar, "BayChip", 10f, 8f, 168f, 26f, C(48, 28, 16), C(28, 16, 10), Accent, 4f, 4f, 1f).rectTransform;
            V5Label(chip, "Code", bayCode, 6f, 0f, 156f, 26f, 10, AccentBright, TextAnchor.MiddleCenter, true, tech: true);

            var curHolder = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
            string holderStr = curHolder?.Character != null ? curHolder.Character.name : "未指派";
            string targetDesc = ExiliumLanguage.Choice("正在调配：", "Assign to ") + ExiliumLanguage.Display(DescribeSlotDisplayName(activeSlotKey)) + ExiliumLanguage.Choice("（当前在岗：", " (Current: ") + ExiliumLanguage.Display(holderStr) + ExiliumLanguage.Choice("）", ")");
            if (remote && curHolder == null)
                targetDesc = plugin.Assignments.GetRawRule(activeSlotKey) == WardrobeAssignments.Original
                    ? ExiliumLanguage.Choice("当前：塔科夫原版外观", "Current: EFT original")
                    : ExiliumLanguage.Choice("当前：同步队友外观", "Current: Synced");
            ConsoleText(bar, "TargetDesc", targetDesc, 190f, 0f, remote ? 286f : IsEscortPreview ? 356f : 480f, 42f, 13, Ink, TextAnchor.MiddleLeft, true, 11);

            if (remote)
            {
                ConsoleButton(bar, "CoopSync", "secondary", 484f, 5f, 108f, 32f, null, ExiliumLanguage.Choice("同步少前", "Sync"), () => SetRemoteMode(null), 13);
                ConsoleButton(bar, "CoopOriginal", "secondary", 600f, 5f, 108f, 32f, null, ExiliumLanguage.Choice("原版外观", "Original"), () => SetRemoteMode(WardrobeAssignments.Original), 13);
                ConsoleButton(bar, "CoopOutfit", "secondary", 716f, 5f, 108f, 32f, null, ExiliumLanguage.Choice("更换衣装", "Outfit"), () =>
                {
                    if (RemotePickerReady && loungeChoice != null && CanDispatchSearchChoice)
                        OpenDollHub(activeSlotKey, loungeChoice, DollHubTab.Outfit, RefitScreen.L2_CharPicker);
                }, 13);
            }
            else if (IsEscortPreview)
            {
                ConsoleButton(bar, "Replay", "secondary", 560f, 5f, 128f, 32f, "refresh", PickerMotionLabel(false), () => PlayPickerMotion(false), 13);
                ConsoleButton(bar, "Inspect", "secondary", 696f, 5f, 128f, 32f, "eye", PickerMotionLabel(true), () => PlayPickerMotion(true), 13);
            }

            BuildDollSearch(bar, innerW - 320f, 5f, 306f, RefreshFriendlyDollSearch, PreviewSinglePickerResult);

            // 2. Body (`y = 70, h = 710`)
            float bodyY = padTop + 54f; // 70f
            float bodyH = StageH - bodyY - 18f; // 712f
            const float spineW = 264f;

            // Left 264px Solid Dark Carbon-Obsidian Crest Spine + Vertical Calibration Axis + Monumental Watermark!
            // Grounded dark surface (`render_l2_picker_v5.png`) — NEVER white and NEVER transparent!
            var spineRack = Chamfer(area, "PickerFramelessSpine", padX, bodyY, spineW, bodyH,
                C(12, 16, 23, 242), C(8, 11, 16, 248), C(168, 184, 208, 30), 6f, 6f, 1f, Accent, false).rectTransform;
            spineRack.gameObject.AddComponent<RectMask2D>();

            // Continuous Vertical Precision Calibration Line along Emblem Centers (`x = 28px`, `elmo_v5_refit_suite.html` line 838)
            var calAxis = Box(spineRack, "SpineCalibrationAxis", 28f, 10f, 1f, bodyH - 42f).gameObject.AddComponent<Gfl2VignetteGraphic>();
            calAxis.SetStops(new Color(0.94f, 0.43f, 0.12f, 0.42f), new Color(0.66f, 0.72f, 0.82f, 0.13f), Color.clear, 0.25f);

            var defLogo = ThemeTexture("Img_CampLogo_ElmoG");
            if (defLogo != null)
                pickerGiantCrestRaw = ContainRaw(spineRack, "GiantCrestAnchor", defLogo, -24f, bodyH - 224f, 224f, 224f, new Color(1f, 1f, 1f, 0.065f));

            pickerSquadScroll = new LockerList(spineRack, "SpineScroll", 0f, 4f, spineW - 2f, bodyH - 30f);
            pickerScopeValueLabel = V5Label(spineRack, "ScopeVal", "", 12f, bodyH - 22f, spineW - 24f, 18f, 12, Muted, TextAnchor.MiddleLeft, true);

            BuildFramelessPickerSpineRows();

            // Right 868px Spacious 5-Column Candidate Matrix (`850px` viewport -> `838px` content = `5 * 158 + 4 * 12`!)
            float rightX = padX + spineW + 24f; // 314f
            float rightW = LogicW - padX - rightX; // 868f
            var matrixWrap = Box(area, "PickerMatrixWrap", rightX, bodyY, rightW, bodyH);
            pickerGridScroll = new LockerList(matrixWrap, "MatrixScroll", 0f, 0f, rightW, bodyH);
            RebuildPickerRosterGridV5(keepScroll);
        }

        private void BuildFramelessPickerSpineRows()
        {
            if (pickerSquadScroll?.Content == null) return;
            Clear(pickerSquadScroll.Content);
            pickerSpineRows.Clear();

            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            var allowedChars = plugin.Catalog.PlayableCharacters
                .Where(c => c != null && (allowSelfOnly || !c.selfOnly))
                .ToList();
            var orderedSquads = GetOrderedSquadsForActivePickerSeat();

            var entries = new List<(string Key, string Name, string En, string Logo, int Count)>
            {
                ("all", "全部所属小队", "ALL ELMO & ALLIED", "Img_CampLogo_ElmoG", allowedChars.Count)
            };

            for (int i = 0; i < orderedSquads.Count; i++)
            {
                var sq = orderedSquads[i];
                int cnt = allowedChars.Count(c => string.Equals(
                    RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key, sq.key, StringComparison.OrdinalIgnoreCase));
                if (cnt <= 0) continue;
                string en = !string.IsNullOrEmpty(sq.en) ? sq.en : sq.key.ToUpperInvariant();
                entries.Add((sq.key, sq.name, en, sq.logo, cnt));
            }

            const float rowW = 252f;
            const float rowH = 54f;
            float cy = 2f;

            for (int i = 0; i < entries.Count; i++)
            {
                var item = entries[i];
                var row = Box(pickerSquadScroll.Content, "SpineItem_" + item.Key, 0f, cy, rowW, rowH);

                // Dark emblem halo masks the 1px vertical calibration line cleanly behind the emblem (`elmo_v5_refit_suite.html` line 900)
                Image(row, "EmblemHalo", 10f, 9f, 36f, 36f, C(10, 14, 20, 235));

                // Active Warm Ceramic-Ivory Cantilever Pointer Strip (`left: 48px` -> `rowW - 4`, with Persimmon bar on RIGHT edge — exact match to render_l2_picker_v5.png!)
                var ptrBg = Image(row, "CeramicPointer", 48f, 5f, rowW - 52f, rowH - 10f, Color.clear, true);
                var pBar = Image(row, "PersimmonEdge", rowW - 9f, 5f, 5f, rowH - 10f, Color.clear);

                var logoTex = ThemeTexture(item.Logo) ?? ThemeTexture("Img_CampLogo_ElmoG");
                RawImage embRaw = null;
                if (logoTex != null)
                    embRaw = ContainRaw(row, "Emblem", logoTex, 11f, 10f, 34f, 34f, Color.white);

                var nmTxt = V5Label(row, "SqName", item.Name, 58f, 8f, 146f, 22f, 13, Ink, TextAnchor.MiddleLeft, true);
                var enTxt = V5Label(row, "SqEn", item.En, 58f, 28f, 146f, 16f, 9, C(120, 104, 88), TextAnchor.MiddleLeft, true, tech: true);
                var cntTxt = V5Label(row, "SqCnt", item.Count.ToString("00"), rowW - 44f, 0f, 28f, rowH, 12, Muted, TextAnchor.MiddleRight, true, tech: true, minFitDelta: 0);

                pickerSpineRows.Add(new PickerSpineRowRuntime
                {
                    SquadKey = item.Key,
                    SquadName = item.Name,
                    LogoKey = item.Logo,
                    CeramicPointerBg = ptrBg,
                    PersimmonBar = pBar,
                    EmblemRaw = embRaw,
                    NameText = nmTxt,
                    EnText = enTxt,
                    CountText = cntTxt
                });

                var btn = HitButton(row);
                string capKey = item.Key;
                btn.onClick.AddListener(() =>
                {
                    if (string.Equals(selectedSquadFilter, capKey, StringComparison.OrdinalIgnoreCase)) return;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.72f);
                    selectedSquadFilter = capKey;
                    pickerStaggerElapsed = 0f;
                    SyncPickerSpineActiveVisuals();
                    RebuildPickerRosterGridV5(keepScroll: false);
                });

                cy += rowH;
            }

            pickerSquadScroll.SetHeight(cy + 8f);
            SyncPickerSpineActiveVisuals();
        }

        private void SyncPickerSpineActiveVisuals()
        {
            for (int i = 0; i < pickerSpineRows.Count; i++)
            {
                var r = pickerSpineRows[i];
                bool act = string.Equals(r.SquadKey, selectedSquadFilter, StringComparison.OrdinalIgnoreCase);
                if (r.CeramicPointerBg != null) r.CeramicPointerBg.color = act ? C(238, 233, 223, 248) : Color.clear;
                if (r.PersimmonBar != null) r.PersimmonBar.color = act ? Accent : Color.clear;
                if (r.EmblemRaw != null) r.EmblemRaw.color = act ? Color.white : new Color(0.76f, 0.82f, 0.90f, 0.56f);
                if (r.NameText != null)
                {
                    r.NameText.rectTransform.anchoredPosition = new Vector2(58f, act ? -8f : -16f);
                    r.NameText.color = act ? C(20, 25, 34) : C(154, 168, 188);
                }
                if (r.EnText != null)
                {
                    r.EnText.gameObject.SetActive(act);
                    if (act) r.EnText.color = C(122, 102, 82);
                }
                if (r.CountText != null) r.CountText.color = act ? C(214, 90, 24) : C(96, 110, 132);

                if (act)
                {
                    if (pickerScopeValueLabel != null)
                    {
                        pickerScopeValueLabel.text = ExiliumLanguage.Choice("检索范围：", "Squad: ") + ExiliumTypography.Display(r.SquadName);
                        pickerScopeValueLabel.fontSize = 12;
                        FitLine(pickerScopeValueLabel, pickerScopeValueLabel.rectTransform.rect.width, 12, 10);
                    }
                    if (pickerGiantCrestRaw != null)
                    {
                        var lg = ThemeTexture(r.LogoKey) ?? ThemeTexture("Img_CampLogo_ElmoG");
                        if (lg != null) pickerGiantCrestRaw.texture = lg;
                    }
                }
            }
        }

        private string FindAssignedSeatBadgeForCharacter(WardrobeCharacter ch)
        {
            if (ch == null) return null;
            var pmcC = plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null;
            if (pmcC != null && pmcC.Character == ch) return "主战在编";
            for (int s = 1; s <= WardrobeAssignments.EscortSeats; s++)
            {
                var p = plugin.Assignments.GetCustomPool("escort." + s);
                if (p.Length > 0 && plugin.Catalog.FindNonSelfPlayable(p[0])?.Character == ch)
                    return "0" + s + ExiliumLanguage.Choice(" 在编", " in squad");
            }
            return null;
        }

        private void RebuildPickerRosterGridV5(bool keepScroll)
        {
            if (pickerGridScroll?.Content == null) return;
            float prevY = keepScroll ? pickerGridScroll.Content.anchoredPosition.y : 0f;
            Clear(pickerGridScroll.Content);
            pickerCardsV5.Clear();

            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            var allowed = plugin.Catalog.PlayableCharacters
                .Where(c => c != null && (allowSelfOnly || !c.selfOnly) && c.skins != null && c.skins.Length > 0)
                .ToList();
            var orderedSquads = GetOrderedSquadsForActivePickerSeat();

            var filtered = selectedSquadFilter == "all"
                ? allowed
                : allowed.Where(c => string.Equals(
                    RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key,
                    selectedSquadFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            if (dollSearchQuery.Length != 0) filtered = filtered.Where(DollMatchesSearch).ToList();

            var squadOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < orderedSquads.Count; i++)
                squadOrder[orderedSquads[i].key] = i;

            var groups = filtered
                .GroupBy(c => RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, c.id).key)
                .OrderBy(g => squadOrder.TryGetValue(g.Key, out int ord) ? ord : 999)
                .ToList();

            var equippedChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);

            // 5 Columns of EXACT `158 x 192` (@2x `316 x 384`) + `12px` gap = `838px`!
            const float contentW = 838f;
            const int cols = 5;
            const float cardW = 158f;
            const float cardH = 192f;
            const float gap = 12f;

            if (groups.Count == 0 && dollSearchQuery.Length != 0) DrawDollSearchEmpty(pickerGridScroll, contentW);
            float cy = 0f;
            foreach (var grp in groups)
            {
                var chars = grp.ToList();
                var sq = RefitV3MetaStore.GetCharacterSquad(plugin.Catalog.Root, chars[0].id);

                // Frameless Editorial Hairline Group Header (`28px` — ZERO metal bricks!)
                var hdrRow = Box(pickerGridScroll.Content, "GroupHairline_" + sq.key, 0f, cy, contentW, 28f);
                Image(hdrRow, "Pip", 0f, 8f, 3.5f, 12f, Accent);
                float nameW = Mathf.Clamp(EstimateTextWidth(ExiliumLanguage.Display(sq.name), 14) + 14f, 84f, 220f);
                V5Label(hdrRow, "Title", sq.name, 10f, 0f, nameW, 28f, 14, Ink, TextAnchor.MiddleLeft, true);

                string enStr = !string.IsNullOrEmpty(sq.en) ? sq.en : sq.key.ToUpperInvariant();
                float enX = 12f + nameW;
                float enW = Mathf.Clamp(EstimateTextWidth(enStr, 10) + 16f, 60f, 220f);
                V5Label(hdrRow, "En", enStr, enX, 1f, enW, 26f, 10, C(124, 138, 162), TextAnchor.MiddleLeft, true, tech: true);

                float ruleX = enX + enW + 8f;
                if (ruleX < contentW - 58f)
                    Image(hdrRow, "Hairline", ruleX, 14f, contentW - 54f - ruleX, 1f, new Color(1f, 1f, 1f, 0.10f));

                V5Label(hdrRow, "Cnt", chars.Count + ExiliumLanguage.Choice(" 人", " Dolls"), contentW - 48f, 0f, 48f, 28f, 11, AccentBright, TextAnchor.MiddleRight, true);

                cy += 34f;

                for (int i = 0; i < chars.Count; i++)
                {
                    var ch = chars[i];
                    int r = i / cols, c = i % cols;
                    float cx = c * (cardW + gap);
                    float yCard = cy + r * (cardH + gap);

                    bool isSlotEquipped = equippedChoice != null && equippedChoice.Character == ch;
                    var skin = (isSlotEquipped && equippedChoice.Skin != null) ? equippedChoice.Skin : ch.skins[0];

                    var cardBox = Box(pickerGridScroll.Content, "CandCard_" + ch.id, cx, yCard, cardW, cardH);
                    cardBox.pivot = new Vector2(0.5f, 0.5f);
                    cardBox.anchoredPosition = new Vector2(cx + cardW * 0.5f, -(yCard + cardH * 0.5f));

                    var idleFr = V5Raw(cardBox, "FrameIdle", 0f, 0f, cardW, cardH, "l2_card_idle", Color.white, true);
                    var selFr = V5Raw(cardBox, "FrameSel", 0f, 0f, cardW, cardH, "l2_card_selected", Color.clear, false);

                    // Portrait Window (`8.2%..91.8%, top 6.2%, height 71.0%`)
                    float vx = Mathf.Round(cardW * 0.082f);
                    float vy = Mathf.Round(cardH * 0.062f);
                    float vw = Mathf.Round(cardW * 0.836f);
                    float vh = Mathf.Round(cardH * 0.710f);
                    var vp = Box(cardBox, "PortraitWin", vx, vy, vw, vh);
                    vp.gameObject.AddComponent<RectMask2D>();

                    var hdAv = HeadTexture(ch, skin);
                    if (hdAv != null)
                    {
                        var avRaw = Box(vp, "Bust", 0f, 0f, vw, vh).gameObject.AddComponent<RawImage>();
                        avRaw.raycastTarget = false;
                        FitPortrait(avRaw, hdAv, 0.74f);
                    }

                    var hudOv = V5Raw(cardBox, "HudReticle", 0f, 0f, cardW, cardH, "l2_card_selected_hud_overlay", Color.clear, false);

                    if (!ch.selfOnly)
                        DrawFriendlyL1AffinityWidget(cardBox, ch.id, 10f, 10f, 30f, 30f);

                    string seatTag = FindAssignedSeatBadgeForCharacter(ch);
                    if (!string.IsNullOrEmpty(seatTag))
                    {
                        var bTag = Chamfer(cardBox, "SeatTag", cardW - 64f, 11f, 54f, 19f,
                            C(14, 34, 28, 232), C(9, 22, 18, 240), Green, 4f, 3f, 1f).rectTransform;
                        V5Label(bTag, "T", seatTag, 3f, 0f, 48f, 19f, 9, C(167, 243, 208), TextAnchor.MiddleCenter, true);
                    }

                    var nm = V5Label(cardBox, "NameDock", ExiliumLanguage.Term("doll/" + ch.id, ch.name), cardW * 0.08f, cardH * 0.790f, cardW * 0.84f, cardH * 0.175f,
                        13, C(235, 241, 250), TextAnchor.MiddleCenter, true);

                    pickerCardsV5.Add(new PickerCardV5Runtime
                    {
                        Character = ch,
                        Root = cardBox,
                        IdleFrame = idleFr,
                        SelectedFrame = selFr,
                        HudReticleOverlay = hudOv,
                        NameText = nm
                    });

                    var btn = HitButton(cardBox);
                    var capChar = ch;
                    var capSkin = skin;
                    var cHov = cardBox.gameObject.AddComponent<Gfl2HoverCallbacks>();
                    cHov.OnEnter = () =>
                    {
                        var hoverChoice = FirstVariantChoice(capChar, capSkin);
                        if (hoverChoice != null)
                            plugin.Catalog.Prefetch(hoverChoice.Id);
                    };
                    btn.onClick.AddListener(() => OnPickerCardClickedV5(capChar, capSkin));
                }

                int rows = Mathf.CeilToInt((float)chars.Count / cols);
                cy += rows * (cardH + gap) + 12f;
            }

            pickerGridScroll.SetHeight(cy + 10f);
            if (keepScroll)
                pickerGridScroll.Content.anchoredPosition = new Vector2(0f, Mathf.Clamp(prevY, 0f, Mathf.Max(0f, cy + 10f - pickerGridScroll.Height)));
            else
                pickerGridScroll.Top();

            SyncPickerCardSelectionVisualsV5();
            RefreshTopGantryState();
        }

        private void OnPickerCardClickedV5(WardrobeCharacter ch, WardrobeSkin preferredSkin)
        {
            if (screenState != RefitScreen.L2_CharPicker || pickerPreviewPending || ch == null) return;
            if (loungeChoice != null && loungeChoice.Character == ch)
            {
                ConfirmCharacterPickerDispatch();
                return;
            }

            PlayUiSfx(ElmoSfx.PickerTick, 0.74f);
            if (preferredSkin == null && (ch.skins == null || ch.skins.Length == 0)) return;
            var next = FirstVariantChoice(ch, preferredSkin ?? ch.skins[0]);
            if (!TryPickerPreview(next)) return;
            SyncPickerCardSelectionVisualsV5();
            RefreshTopGantryState();
        }

        private bool pickerPreviewPending;

        private bool TryPickerPreview(WardrobeChoice next)
        {
            if (next == null || pickerPreviewPending || screenState != RefitScreen.L2_CharPicker) return false;
            string seat = activeSlotKey;
            pickerPreviewPending = true;
            try
            {
                // Clicking the selected card a second time confirms dispatch.
                // Only publish a new selection after its portrait loaded.
                plugin.PreviewWardrobeChoice(next.Id);
                if (screenState != RefitScreen.L2_CharPicker || activeSlotKey != seat) return false;
                loungeChoice = next;
                return true;
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[Refit] Preview failed for " + seat + " / " + next.Id + ": " + ex);
                EnqueueSystemToast(ExiliumLanguage.Choice("人形预览", "Doll Preview"),
                    ExiliumLanguage.Choice("预览加载失败，请重新选择", "Preview failed. Select the Doll again."),
                    "", "muted");
                return false;
            }
            finally { pickerPreviewPending = false; }
        }

        private void SyncPickerCardSelectionVisualsV5()
        {
            for (int i = 0; i < pickerCardsV5.Count; i++)
            {
                var n = pickerCardsV5[i];
                bool sel = loungeChoice != null && loungeChoice.Character == n.Character;
                n.TargetScale = sel ? 1.028f : 1.0f;
                if (pickerStaggerElapsed >= 0.45f && n.Root != null)
                    n.Root.localScale = new Vector3(n.TargetScale, n.TargetScale, 1f);
                if (n.SelectedFrame != null) n.SelectedFrame.color = sel ? Color.white : Color.clear;
                if (n.HudReticleOverlay != null) n.HudReticleOverlay.color = sel ? Color.white : Color.clear;
                if (n.IdleFrame != null) n.IdleFrame.color = sel ? Color.clear : Color.white;
                if (n.NameText != null) n.NameText.color = sel ? C(24, 28, 36) : C(235, 241, 250);
            }
        }

        private void ConfirmCharacterPickerDispatch()
        {
            if (screenState != RefitScreen.L2_CharPicker || pickerPreviewPending || loungeChoice == null) return;
            if (!CanDispatchSearchChoice) return;
            var dispatchedChoice = loungeChoice;
            string dispatchedSlot = activeSlotKey;
            PlayUiSfx(ElmoSfx.DispatchConfirm, 0.80f);
            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            ApplyChoiceToSlot(activeSlotKey, loungeChoice, allowSelfOnly, suppressToast: false);
            ReturnToFriendlyL1();
            TriggerRefitSlotOrSortieVoice(dispatchedSlot, dispatchedChoice);
        }
    }
}
