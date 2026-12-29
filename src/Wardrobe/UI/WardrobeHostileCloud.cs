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
    // Screen 6: Hostile L1 Neural Cloud Vault (`#pane-hostile-l1` — V5.2 Staggered Hot-Swap Manifold + 01U–16U Fiber Conduit
    //           + Tier-1 Smoked-Quartz Prime Blades [358×150 / 544×150] + Tier-2 Recessed 1U Server Drawers [354×64])
    // Screen 7: Hostile L2 CNC Archive Mainframe & Plug-In Data Cartridges (`#pane-hostile-l2` — V5.3 68:32 Asymmetric Workbench:
    //           01U Specimen/Sovereign Pod + 07U HOST-01~03 Mainframe Bays [376×398 Open / 173×334 Closed]
    //           + ROM-01 / BYP-02 / MIM-03 3-Zone Cartridges + Stepped-Down Frameless Voiceprint Telemetry Rail [340×82])
    internal sealed partial class WardrobePage
    {
        private static string HostileDisplayName(WardrobeChoice choice, WardrobeTarget target = null)
        {
            string original = WardrobeAssignments.EnemySurfaceName(choice, target);
            // Several Scav roles use the same model. Retain the active role's callsign.
            if (!ExiliumLanguage.Active || choice?.Character == null || WardrobeAssignments.UseScavRole(target))
                return original;
            return ExiliumLanguage.Term("enemy/" + choice.Character.id + "/" + choice.Skin?.id, ExiliumLanguage.Display(original));
        }

        private static void FitEnemyTitle(Text label, int size)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 9;
            label.resizeTextMaxSize = size;
        }

        private static readonly HashSet<string> HostilePrimeRoleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Sector 01: Core Scav Forces (3 -> 3-col)
            "role.assault", "role.assaultGroup", "role.marksman",
            // Sector 02: Western Bosses & Leads (5 -> 3-col + 1 PCIe Standby Socket)
            "role.bossKnight", "role.followerBigPipe", "role.followerBirdEye", "role.blackdivboss", "role.bossuntarlead",
            // Sector 03: Russian Commanding Warlords (2 -> Exact 544×150 2-col!)
            "role.bossGluhar", "role.bossKolontay",
            // Sector 04: Regional Kingpins (6 -> 3-col)
            "role.bossTagilla", "role.bossKilla", "role.bossKojaniy", "role.bossPartisan", "role.bossBully", "role.bossBoar",
            // Sector 05: Paradeus & Lighthouse Hierarchs (6 -> 3-col)
            "role.sectantPriest", "role.bossZryachiy", "role.sectantPredvestnik", "role.sectantPrizrak", "role.sectantOni", "role.sectantPriestEvent",
            // Sector 06: Sanatorium & Apex ELID (2 -> Exact 544×150 2-col!)
            "role.bossSanitar", "role.infectedTagilla"
        };

        private static readonly (string Code, string PrimeHdr, string PrimeEn, string SubHdr, string SubEn)[] HostileSectorHeaders =
        {
            ("SEC-01", "Scav", "SCAV", "活动与中立单位", "EVENTS & NEUTRALS"),
            ("SEC-02", "Boss 与指挥官", "BOSSES & OFFICERS", "常规作战单位", "UNITS"),
            ("SEC-03", "Boss", "BOSSES", "作战单位与护卫", "UNITS & GUARDS"),
            ("SEC-04", "Boss", "BOSSES", "活动与护卫", "EVENTS & GUARDS"),
            ("SEC-05", "Boss", "BOSSES", "护卫与活动单位", "GUARDS & EVENTS"),
            ("SEC-06", "Boss", "BOSSES", "护卫与感染者", "GUARDS & INFECTED")
        };

        private static readonly (string Key, string Name)[] Hl2VoiceCategories =
        {
            ("all",    "全部"),
            ("daily",  "指令"),
            ("combat", "接战"),
            ("loot",   "搜撤"),
            ("injury", "受创"),
            ("rescue", "互救"),
            ("solo",   "陪伴"),
            ("squad",  "交锋")
        };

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

        private readonly List<HostileFactionBladeRuntime> hostileBlades = new List<HostileFactionBladeRuntime>(6);
        private readonly List<HostileL1CardRuntime> hostileL1Cards = new List<HostileL1CardRuntime>(32);
        private readonly List<Hl2CassetteRuntime> hl2CassetteNodes = new List<Hl2CassetteRuntime>(120);

        // Hostile L2 Draft / Commit & Mainframe Cartridge state
        private string hl2TargetKey = "";
        private int hl2SliceIdx;
        private int hl2SlicePageOffset;
        private string hl2VoiceCat = "all";
        private EnemyAssignmentMode hl2CommittedMode = EnemyAssignmentMode.Default;
        private List<string> hl2CommittedPool = new List<string>(8);
        private EnemyAssignmentMode hl2DraftMode = EnemyAssignmentMode.Default;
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

        // Cartridge insertion animation state (`-18px -> 0px` vertical drop + bottom reader flash!)
        private RectTransform hl2ActiveCartridgeRig;
        private Image hl2ActiveReaderFlash;
        private Color hl2ActiveReaderFlashColor;
        private float hl2CartInsertElapsed = 99f;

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

        // ====================================================================================================
        // SCREEN 6: HOSTILE L1 (`#pane-hostile-l1` — V5.2 Neural Cloud Vault)
        // ====================================================================================================
        private bool IsSelectedHostileCategoryAllOriginal()
        {
            string catName = WardrobeAssignments.EnemyCategories[Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1)];
            var items = plugin.Assignments.EnemyTargets.Where(t => t.Category == catName).ToList();
            return items.Count > 0 && items.All(t => plugin.Assignments.GetEnemyMode(t.Key) == EnemyAssignmentMode.Original);
        }

        private void ToggleSelectedHostileCategoryMode()
        {
            string catName = WardrobeAssignments.EnemyCategories[Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1)];
            bool allVanilla = IsSelectedHostileCategoryAllOriginal();
            var nextMode = allVanilla ? EnemyAssignmentMode.Default : EnemyAssignmentMode.Original;
            PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.74f);
            plugin.Assignments.SetCategoryEnemiesMode(catName, nextMode);

            var cur = plugin.Assignments.FindTarget(activeSlotKey);
            if (cur == null || !cur.IsEnemy || cur.Category != catName)
                cur = plugin.Assignments.EnemyTargets.FirstOrDefault(t => t.Category == catName);
            if (cur != null)
            {
                activeSlotKey = cur.Key;
                PreviewEnemyTargetOnStage(cur);
            }

            RefreshTopGantryState();
            RebuildHostileL1GridContent(keepScroll: true);
            EnqueueSystemToast(
                nextMode == EnemyAssignmentMode.Original ? "阵营原版" : "阵营少前覆写",
                (ExiliumLanguage.Active ? "[" + ExiliumLanguage.Display(catName) + "] switched to " : "【" + catName + "】已切换为") +
                    ExiliumLanguage.Display(nextMode == EnemyAssignmentMode.Original ? "塔科夫原版" : "少前2默认武装"),
                "",
                nextMode == EnemyAssignmentMode.Original ? "muted" : "hostile");
        }

        private void BuildHostileL1Screen(RectTransform area, bool keepScroll)
        {
            hostileBlades.Clear();
            hostileL1Cards.Clear();

            // 0. Ambient Neural-Cloud Holographic Rings + Faction Crest Underlay + Vault Watermark
            BuildCloudAmbientUnderlay(area, out hostileL1HoloCrest, out hostileL1WatermarkSecText);

            const float padX = 21f;
            const float padTop = 12f;
            const float innerW = 1166f; // 1208 - 42

            // 1. Staggered Hot-Swap Server Cartridge Patch-Bay Manifold (`64px` tall)
            var manifold = Box(area, "CloudPatchManifold", padX, padTop, innerW, 64f);
            // Gold PCIe Backplane Bus Channel behind cartridges (`x = 42..1164`)
            var backplane = Box(manifold, "BackplaneRail", 42f, 52f, innerW - 44f, 10f);
            Image(backplane, "Bg", 0, 0, innerW - 44f, 10f, C(11, 15, 24, 230));
            Image(backplane, "TopRim", 0, 0, innerW - 44f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.24f));
            Image(backplane, "BotRim", 0, 9f, innerW - 44f, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));

            float[] staggerDepths = { 13f, 11f, 15f, 12f, 14f, 11f };
            for (int i = 0; i < WardrobeAssignments.EnemyCategories.Length; i++)
            {
                BuildHostileSectorCartridge(manifold, i, staggerDepths[i % staggerDepths.Length]);
            }
            SyncHostileFactionBladeVisuals(instant: true);

            // 2. Mainframe Body (`y = 88`, height `696px`): Left 42px `01U–16U` Fiber Conduit + Right `1118px` Rack Stage
            const float bodyY = 88f;
            float bodyH = StageH - bodyY - 14f; // 698px
            BuildCloudFiberConduit(area, padX, bodyY, bodyH,
                new[] { "01U", "04U", "08U", "11U", "14U", "16U" }, litIdxA: 0, litIdxB: 3);

            boardScroll = new LockerList(area, "CloudRackStageScroll", padX + 48f, bodyY, 1118f, bodyH);
            RebuildHostileL1GridContent(keepScroll);
        }

        private void BuildCloudAmbientUnderlay(RectTransform area, out RawImage crestOut, out Text secTextOut)
        {
            var underlay = Box(area, "CloudHoloUnderlay", 0, 0, LogicW, StageH);
            var rings = Box(underlay, "HoloRings", 0, 0, LogicW, StageH).gameObject.AddComponent<Gfl2CloudHoloRingsGraphic>();
            rings.raycastTarget = false;

            var crestBox = Box(underlay, "HoloCrestBox", LogicW - 320f, StageH - 258f, 276f, 276f);
            crestBox.localEulerAngles = new Vector3(0f, 0f, 6f);
            crestOut = crestBox.gameObject.AddComponent<RawImage>();
            crestOut.color = new Color(0.75f, 0.90f, 1f, 0.055f);
            crestOut.raycastTarget = false;

            var wm = Box(underlay, "VaultWatermark", LogicW - 520f, StageH - 28f, 492f, 18f);
            V5Label(wm, "L", "ELMO NEURAL CLOUD // SUB-VAULT 04", 0f, 0f, 224f, 18f,
                9, new Color(0.58f, 0.64f, 0.72f, 0.32f), TextAnchor.MiddleRight, true, tech: true);
            V5Label(wm, "M", "SYNC 99.8% · AES-512", 232f, 0f, 122f, 18f,
                9, new Color(0.96f, 0.25f, 0.37f, 0.48f), TextAnchor.MiddleCenter, true, tech: true);
            secTextOut = V5Label(wm, "R", "", 358f, 0f, 134f, 18f,
                9, new Color(0.58f, 0.64f, 0.72f, 0.34f), TextAnchor.MiddleRight, true, tech: true);
        }

        private void BuildHostileSectorCartridge(RectTransform manifold, int idx, float staggerY)
        {
            string cName = WardrobeAssignments.EnemyCategories[idx];
            string logoKey = idx < EnemyCategoryIcons.Length ? EnemyCategoryIcons[idx] : "Img_CampLogo_Paradeus";
            string secCode = idx < HostileSectorHeaders.Length ? HostileSectorHeaders[idx].Code : ("SEC-0" + (idx + 1));
            int cnt = plugin.Assignments.EnemyTargets.Count(t => t.Category == cName);

            // Exact native aspect ratio (943×238 = 3.962): Active = 214×54, Idle = 174×44!
            var root = Box(manifold, "SectorCart_" + idx, 42f + idx * 182f, staggerY, 214f, 54f);
            var idleRaw = V4Raw(root, "IdleBg", 0f, 5f, 174f, 44f, "hostile_faction_blade_idle", new Color(0.66f, 0.68f, 0.74f, 1f), false);
            var actRaw = V4Raw(root, "ActBg", 0f, 0f, 214f, 54f, "hostile_faction_blade_active", Color.clear, false);
            var glow = Image(root, "CrimsonGlow", 18f, 53f, 178f, 2.5f, Color.clear);

            var lgTex = ThemeTexture(logoKey) ?? ThemeTexture("Img_CampLogo_Paradeus");
            RawImage icoRaw = null;
            if (lgTex != null)
            {
                icoRaw = ContainRaw(root, "Logo", lgTex, 18f, 15f, 22f, 22f, Color.white);
            }

            var nmTxt = V5Label(root, "Name", cName, 56f, 10f, 108f, 24f, 13, C(203, 213, 225), TextAnchor.MiddleLeft, true);
            var cntTxt = V5Label(root, "Count", cnt.ToString("00"), 142f, 15f, 24f, 24f, 10, C(124, 141, 166), TextAnchor.MiddleRight, true, tech: true);
            var subActTxt = V5Label(root, "SubAct", secCode + ExiliumLanguage.Choice(" // 收录 ", " // ") + cnt + ExiliumLanguage.Choice(" 编组", " groups"), 68f, 28f, 134f, 18f,
                10, C(190, 18, 60), TextAnchor.MiddleLeft, true, tech: true);

            var rt = new HostileFactionBladeRuntime
            {
                CategoryIndex = idx,
                Root = root,
                IdleRaw = idleRaw,
                ActiveRaw = actRaw,
                UnderGlow = glow,
                IconRaw = icoRaw,
                NameText = nmTxt,
                CountText = cntTxt,
                SubActiveText = subActTxt,
                BaseStaggerY = staggerY
            };
            hostileBlades.Add(rt);

            var hov = root.gameObject.AddComponent<Gfl2HoverCallbacks>();
            hov.OnEnter = () => rt.Hovered = true;
            hov.OnExit = () => rt.Hovered = false;

            var btn = HitButton(root);
            int capIdx = idx;
            btn.onClick.AddListener(() =>
            {
                if (selectedEnemyCategory == capIdx) return;
                PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.76f);
                selectedEnemyCategory = capIdx;
                string nextCat = WardrobeAssignments.EnemyCategories[capIdx];
                var catTargets = plugin.Assignments.EnemyTargets.Where(t => t.Category == nextCat).ToList();
                var firstFocus = catTargets.FirstOrDefault(t => HostilePrimeRoleKeys.Contains(t.Key)) ?? catTargets.FirstOrDefault();
                if (firstFocus != null)
                {
                    activeSlotKey = firstFocus.Key;
                    PreviewEnemyTargetOnStage(firstFocus);
                }
                SyncHostileFactionBladeVisuals(instant: false);
                RefreshTopGantryState();
                RebuildHostileL1GridContent(keepScroll: false);
            });
        }

        private void SyncHostileFactionBladeVisuals(bool instant)
        {
            int catIdx = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
            float curX = 42f;

            for (int i = 0; i < hostileBlades.Count; i++)
            {
                var b = hostileBlades[i];
                bool act = b.CategoryIndex == catIdx;
                float bw = act ? 214f : 174f;

                b.TargetX = curX;
                b.TargetY = act ? 4f : b.BaseStaggerY;
                if (instant)
                {
                    b.CurX = b.TargetX;
                    b.CurY = b.TargetY;
                    b.Root.anchoredPosition = new Vector2(b.CurX, -b.CurY);
                }
                b.Root.sizeDelta = new Vector2(bw, 54f);

                if (b.ActiveRaw != null) b.ActiveRaw.color = act ? Color.white : Color.clear;
                if (b.IdleRaw != null) b.IdleRaw.color = act ? Color.clear : new Color(0.68f, 0.71f, 0.77f, 1f);
                if (b.UnderGlow != null) b.UnderGlow.color = act ? new Color(0.96f, 0.25f, 0.37f, 0.88f) : Color.clear;

                if (b.IconRaw != null)
                {
                    b.IconRaw.rectTransform.anchoredPosition = new Vector2(act ? 22f : 17f, act ? -14f : -16f);
                    b.IconRaw.rectTransform.sizeDelta = act ? new Vector2(24f, 24f) : new Vector2(19f, 19f);
                    b.IconRaw.color = act ? Color.white : new Color(0.78f, 0.82f, 0.88f, 0.75f);
                }
                if (b.NameText != null)
                {
                    b.NameText.rectTransform.anchoredPosition = new Vector2(act ? 68f : 54f, act ? -7f : -15f);
                    b.NameText.rectTransform.sizeDelta = new Vector2(act ? 134f : 90f, 24f);
                    b.NameText.fontSize = act ? 14 : 12;
                    b.NameText.color = act ? C(17, 21, 32) : C(203, 213, 225);
                }
                if (b.CountText != null)
                    b.CountText.gameObject.SetActive(!act);
                if (b.SubActiveText != null)
                    b.SubActiveText.gameObject.SetActive(act);

                if (act) b.Root.SetAsLastSibling();
                curX += bw + 8f;
            }

            // Sync ambient holographic crest & sector watermark
            string logoKey = catIdx < EnemyCategoryIcons.Length ? EnemyCategoryIcons[catIdx] : "Img_CampLogo_Paradeus";
            if (hostileL1HoloCrest != null)
                hostileL1HoloCrest.texture = ThemeTexture(logoKey) ?? ThemeTexture("Img_CampLogo_Paradeus");
            if (hostileL1WatermarkSecText != null)
            {
                string cName = WardrobeAssignments.EnemyCategories[catIdx];
                int cnt = plugin.Assignments.EnemyTargets.Count(t => t.Category == cName);
                string sCode = catIdx < HostileSectorHeaders.Length ? HostileSectorHeaders[catIdx].Code : "SEC-01";
                hostileL1WatermarkSecText.text = sCode + " // NODES: " + cnt + " / 68";
            }
        }

        internal void RebuildHostileL1GridInPlace()
        {
            if (boardScroll?.Content != null)
                SyncHostileL1CardsInPlace();
        }

        private void RebuildHostileL1GridContent(bool keepScroll)
        {
            if (boardScroll?.Content == null) return;
            float prevY = keepScroll ? boardScroll.Content.anchoredPosition.y : 0f;
            Clear(boardScroll.Content);
            hostileL1Cards.Clear();

            int catIdx = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
            string activeCat = WardrobeAssignments.EnemyCategories[catIdx];
            var hdrSpec = catIdx < HostileSectorHeaders.Length ? HostileSectorHeaders[catIdx] : HostileSectorHeaders[0];

            var allInCat = plugin.Assignments.EnemyTargets.Where(t => t.Category == activeCat).ToList();
            var primeList = allInCat.Where(t => HostilePrimeRoleKeys.Contains(t.Key)).ToList();
            var subList = allInCat.Where(t => !HostilePrimeRoleKeys.Contains(t.Key)).ToList();
            if (primeList.Count == 0 && subList.Count > 0)
            {
                primeList = subList.Take(Mathf.Min(3, subList.Count)).ToList();
                subList = subList.Skip(primeList.Count).ToList();
            }

            const float stageW = 1102f;
            float cy = 2f;

            // ===================== TIER 1: SMOKED-QUARTZ & GOLD-PIN PRIME CLOUD BLADES (`150px` tall!) =====================
            BuildRackLaserSectionHeader(boardScroll.Content, 0f, cy, stageW,
                hdrSpec.PrimeHdr, hdrSpec.PrimeEn, primeList.Count.ToString("00") + " CORE", subordinate: false, showSyncTelemetry: true);
            cy += 34f;

            bool twoCol = primeList.Count == 2;
            int primeCols = twoCol ? 2 : 3;
            float primeW = twoCol ? 544f : 358f; // EXACT @2x native logical widths (544×150 & 358×150 -> 0.00% stretch!)
            const float primeH = 150f;
            const float primeGapX = 14f;
            const float primeGapY = 12f;

            for (int i = 0; i < primeList.Count; i++)
            {
                var target = primeList[i];
                int r = i / primeCols, c = i % primeCols;
                float bx = c * (primeW + primeGapX);
                float by = cy + r * (primeH + primeGapY);
                BuildPrimeCloudBlade(boardScroll.Content, bx, by, primeW, primeH, twoCol, i + 1, target);
            }

            // Fill trailing partial 3-column rack slots with Authentic Unpopulated PCIe Rack Sockets!
            if (!twoCol && primeList.Count % 3 != 0)
            {
                int emptyCnt = 3 - (primeList.Count % 3);
                int overrideCnt = allInCat.Count(t => plugin.Assignments.GetEnemyMode(t.Key) != EnemyAssignmentMode.Default);
                for (int k = 0; k < emptyCnt; k++)
                {
                    int slotIdx = primeList.Count + k;
                    int r = slotIdx / 3, c = slotIdx % 3;
                    float sx = c * (primeW + primeGapX);
                    float sy = cy + r * (primeH + primeGapY);
                    BuildUnpopulatedPcieStandbySocket(boardScroll.Content, sx, sy, primeW, primeH, slotIdx + 1, overrideCnt, allInCat.Count);
                }
            }

            int primeRows = Mathf.CeilToInt((float)primeList.Count / primeCols);
            cy += primeRows * primeH + Mathf.Max(0, primeRows - 1) * primeGapY + 20f;

            // ===================== TIER 2: RECESSED `1U` SERVER DRAWER ARRAY (`354 × 64` EXACT @2x!) =====================
            if (subList.Count > 0)
            {
                BuildRackLaserSectionHeader(boardScroll.Content, 0f, cy, stageW,
                    hdrSpec.SubHdr, hdrSpec.SubEn, subList.Count.ToString("00") + " · 1U ARRAY", subordinate: true, showSyncTelemetry: false);
                cy += 32f;

                const int subCols = 3;
                const float slotW = 354f; // EXACT @2x native logical width (708×128 -> 354×64 -> 0.00% stretch!)
                const float slotH = 64f;
                const float subGapX = 10f;
                const float subGapY = 9f;
                int subRows = Mathf.CeilToInt((float)subList.Count / subCols);
                float chassisH = 22f + subRows * slotH + Mathf.Max(0, subRows - 1) * subGapY;

                var chassis = Chamfer(boardScroll.Content, "SubRackChassis", 0f, cy, stageW, chassisH,
                    C(10, 14, 22, 165), C(7, 10, 16, 200), C(148, 163, 184, 34), 4f, 4f, 1f).rectTransform;
                Image(chassis, "CyanLeftEdge", 0f, 4f, 2f, chassisH - 8f, new Color(0.22f, 0.74f, 0.97f, 0.34f));

                for (int i = 0; i < subList.Count; i++)
                {
                    int r = i / subCols, c = i % subCols;
                    float sx = 10f + c * (slotW + subGapX);
                    float sy = 11f + r * (slotH + subGapY);
                    BuildSubordinate1USlot(chassis, sx, sy, slotW, slotH, i + 1, subList[i]);
                }

                cy += chassisH + 10f;
            }

            boardScroll.SetHeight(cy + 8f);
            if (keepScroll)
                boardScroll.Content.anchoredPosition = new Vector2(0, Mathf.Clamp(prevY, 0, Mathf.Max(0, cy + 8f - boardScroll.Height)));
            else
                boardScroll.Top();

            SyncHostileL1CardsInPlace();
        }

        private void BuildRackLaserSectionHeader(RectTransform parent, float x, float y, float w,
            string title, string enCode, string rightBadge, bool subordinate, bool showSyncTelemetry)
        {
            var hdr = Box(parent, "RackLaserHdr_" + title, x, y, w, 24f);
            Color pipCol = subordinate ? C(56, 189, 248) : C(251, 113, 133);
            var pip = Box(hdr, "Pip", 2f, 9f, 6f, 6f);
            pip.localEulerAngles = new Vector3(0f, 0f, 45f);
            Image(pip, "Fill", 0, 0, 6f, 6f, pipCol);

            float tx = 16f;
            if (ExiliumLanguage.Active) title = enCode;
            float tw = EstimateTextWidth(title, subordinate ? 12 : 13) + 12f;
            V5Label(hdr, "Title", title, tx, 0f, tw, 24f, subordinate ? 12 : 13,
                subordinate ? C(203, 213, 225) : C(248, 250, 252), TextAnchor.MiddleLeft, true);

            float ex = tx + tw + 6f;
            float ew = ExiliumLanguage.Active ? 0f : EstimateTextWidth(enCode, 10) + 20f;
            if (!ExiliumLanguage.Active)
                V5Label(hdr, "En", enCode, ex, 1f, ew, 22f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, true, tech: true);

            float badgeW = Mathf.Max(78f, EstimateTextWidth(rightBadge, 10) + 18f);
            var cntBox = Chamfer(hdr, "CntBadge", w - badgeW, 2f, badgeW, 20f,
                C(15, 23, 42, 195), C(11, 17, 30, 215), C(148, 163, 184, 58), 2f, 2f, 1f).rectTransform;
            V5Label(cntBox, "Cnt", rightBadge, 4f, 0f, badgeW - 8f, 20f, 10, C(226, 232, 240), TextAnchor.MiddleCenter, true, tech: true);

            float ruleEnd = w - badgeW - 12f;
            if (showSyncTelemetry)
            {
                V5Label(hdr, "SyncTel", "▮▮▮▮▯ MIND-CLOUD READY", ruleEnd - 156f, 1f, 150f, 22f,
                    10, new Color(0.49f, 0.83f, 0.99f, 0.75f), TextAnchor.MiddleRight, true, tech: true);
                ruleEnd -= 168f;
            }

            float rx = ex + ew + 8f;
            if (ruleEnd > rx + 16f)
                Image(hdr, "LaserRule", rx, 11.5f, ruleEnd - rx, 1f,
                    subordinate ? new Color(0.22f, 0.74f, 0.97f, 0.22f) : new Color(0.96f, 0.25f, 0.37f, 0.32f));
        }

        private void BuildPrimeCloudBlade(RectTransform parent, float x, float y, float w, float h, bool twoCol, int indexOneBased, WardrobeTarget target)
        {
            var card = Box(parent, "PrimeBlade_" + target.Key, x, y, w, h);
            string idleStem = twoCol ? "cloud_blade_prime_2col_idle" : "cloud_blade_prime_idle";
            string lockStem = twoCol ? "cloud_blade_prime_2col_locked" : "cloud_blade_prime_locked";

            // EXACT @2x native sizes (358×150 or 544×150) — 0.00% stretch!
            var idleBg = V5Raw(card, "IdleBg", 0, 0, w, h, idleStem, Color.white, true);
            var lockBg = V5Raw(card, "LockedBg", 0, 0, w, h, lockStem, Color.clear, false);

            var ghostTxt = V5Label(card, "GhostIdx", indexOneBased.ToString("00"), w - 68f, 26f, 52f, 42f,
                34, new Color(0.88f, 0.91f, 0.95f, 0.05f), TextAnchor.MiddleRight, true, tech: true);

            // Smoked-Quartz Hologram Portrait Pod (`left: 5.5%, width: 30.0% / 24.2%, top: 6.5%, height: 84.5%`)
            float px = Mathf.Round(w * 0.055f);
            float pw = Mathf.Round(w * (twoCol ? 0.242f : 0.300f));
            float py = Mathf.Round(h * 0.065f);
            float ph = Mathf.Round(h * 0.845f);
            var portPod = Box(card, "PortraitPod", px, py, pw, ph);
            portPod.gameObject.AddComponent<RectMask2D>();

            var fallbackChoice = ResolveEnemyPortraitChoiceAlways(target);
            var headTex = HostileRoleRepresentativeHead(target.Key, fallbackChoice);
            RawImage portRaw = null;
            if (headTex != null)
                portRaw = ContainRaw(portPod, "RoleHead", headTex, 0f, 2f, pw, ph - 2f, Color.white, verticalAlign: 1f);

            FormatHostileCardCopy(target, out string cnTitle, out string enCallsign, out string gflCodename);

            float ix = Mathf.Round(w * (twoCol ? 0.332f : 0.386f));
            float iw = Mathf.Round(w * 0.958f) - ix;

            string titleLine = string.IsNullOrEmpty(enCallsign) ? cnTitle : (cnTitle + "  " + enCallsign.ToUpperInvariant());
            var uName = V5Label(card, "UnitName", titleLine, ix, 22f, iw - 82f, 24f, 15, C(248, 250, 252), TextAnchor.MiddleLeft, true);
            FitEnemyTitle(uName, 15);
            AddCrispShadow(uName, Color.black);

            var codeLbl = V5Label(card, "Codename", gflCodename, ix, 52f, iw - 6f, 22f, 12, C(203, 213, 225), TextAnchor.MiddleLeft, true);
            AddCrispShadow(codeLbl, Color.black);

            var poolLbl = V5Label(card, "PoolMeta", "", ix, 108f, iw - 74f, 20f, 10, C(124, 141, 166), TextAnchor.MiddleLeft, true);

            // Card Body Click: 1st click locks 3D stage preview; 2nd click opens Screen 7!
            var mainBtn = HitButton(card);
            var capTarget = target;
            mainBtn.onClick.AddListener(() => OnHostileL1CardBodyClicked(capTarget));

            // Direct `云档 ▸` L2 Launcher Button in Bottom-Right
            var cueBox = Box(card, "InspectCueBtn", ix + iw - 74f, 104f, 74f, 26f);
            var cueHit = cueBox.gameObject.AddComponent<Image>();
            cueHit.color = new Color(1f, 1f, 1f, 0.002f);
            cueHit.raycastTarget = true;
            var cueLbl = V5Label(cueBox, "CueTxt", "云档 ▸", 0f, 0f, 72f, 26f, 11, C(148, 163, 184), TextAnchor.MiddleRight, true);
            var cueBtn = cueBox.gameObject.AddComponent<LockerButton>();
            cueBtn.targetGraphic = cueHit;
            Style(cueBtn, Color.white, false);
            cueBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.76f);
                OpenHostileL2Screen(capTarget);
            });

            // Top-Right Quick Protocol Cycle Badge (`· 默认` -> `○ 原版外观` -> `✦ 心智幻化`)
            var protoBox = Box(card, "ProtoQuickChip", ix + iw - 78f, 21f, 78f, 22f);
            var protoBg = Image(protoBox, "Bg", 0, 0, 78f, 22f, Color.clear);
            protoBg.raycastTarget = true;
            var protoTxt = V5Label(protoBox, "Txt", "· 默认", 2f, 0f, 74f, 22f, 10, C(111, 128, 153), TextAnchor.MiddleRight, true);

            var node = new HostileL1CardRuntime
            {
                Target = target,
                IsPrime = true,
                Root = card,
                IdleBg = idleBg,
                LockedBg = lockBg,
                PortraitRaw = portRaw,
                GhostIndexText = ghostTxt,
                UnitNameText = uName,
                CodenameOrPoolText = codeLbl,
                CuePair = new TextInspectCuePair { PoolMetaText = poolLbl, InspectCueText = cueLbl },
                ProtoBadgeBg = protoBg,
                ProtoBadgeText = protoTxt
            };
            hostileL1Cards.Add(node);

            var protoBtn = protoBox.gameObject.AddComponent<LockerButton>();
            protoBtn.targetGraphic = protoBg;
            Style(protoBtn, Color.white, false);
            protoBtn.onClick.AddListener(() => CycleSingleHostileRoleQuickMode(node));
        }

        private void BuildUnpopulatedPcieStandbySocket(RectTransform parent, float x, float y, float w, float h, int bayNum, int overrideCnt, int totalCnt)
        {
            var sock = Chamfer(parent, "UnpopulatedRackSocket_" + bayNum, x, y, w, h,
                C(8, 11, 18, 168), C(5, 7, 12, 204), C(148, 163, 184, 38), 10f, 10f, 1f).rectTransform;

            // Left PCIe Gold Connector Strip
            var pcie = Chamfer(sock, "PcieBus", 14f, 24f, 8f, h - 48f,
                C(36, 30, 18, 180), C(14, 16, 24, 210), C(212, 174, 104, 72), 2f, 2f, 1f).rectTransform;
            for (int p = 0; p < 8; p++)
                Image(pcie, "Pin_" + p, 1f, 6f + p * 11f, 6f, 2f, new Color(0.83f, 0.68f, 0.41f, 0.36f));

            V5Label(sock, "HdrL", "BAY-0" + bayNum + " // UNPOPULATED RACK SOCKET", 32f, 14f, w - 110f, 18f,
                10, new Color(0.58f, 0.64f, 0.72f, 0.45f), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(sock, "HdrR", "IDLE · 28°C", w - 82f, 14f, 66f, 18f,
                10, new Color(0.22f, 0.74f, 0.97f, 0.58f), TextAnchor.MiddleRight, true, tech: true);

            float[] barH = { 10f, 22f, 14f, 26f, 18f, 9f, 20f, 12f, 24f, 15f };
            for (int b = 0; b < barH.Length; b++)
                Image(sock, "Wave_" + b, 34f + b * 6f, 84f - barH[b], 3f, barH[b], new Color(0.22f, 0.74f, 0.97f, 0.42f));

            V5Label(sock, "MidCn", "云机房热插拔预留母座", 106f, 52f, w - 122f, 20f, 11, new Color(0.58f, 0.64f, 0.72f, 0.50f), TextAnchor.MiddleLeft, true);
            V5Label(sock, "MidEn", "PCIe GEN5 OPTICAL BACKPLANE // READY", 106f, 72f, w - 122f, 16f, 9, new Color(0.39f, 0.45f, 0.55f, 0.55f), TextAnchor.MiddleLeft, true, tech: true);

            Image(sock, "FootRule", 32f, h - 34f, w - 48f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.10f));
            V5Label(sock, "FootL", "战区链路延迟 0.4ms", 32f, h - 28f, 130f, 18f, 10, new Color(0.39f, 0.45f, 0.55f, 0.58f), TextAnchor.MiddleLeft, true);
            V5Label(sock, "FootR", ExiliumLanguage.Choice("异常覆写：", "Overrides: ") + overrideCnt + " / " + totalCnt + ExiliumLanguage.Choice(" 编组", " groups"), w - 168f, h - 28f, 152f, 18f,
                10, new Color(0.98f, 0.75f, 0.14f, 0.72f), TextAnchor.MiddleRight, true);
        }

        private void BuildSubordinate1USlot(RectTransform parent, float x, float y, float w, float h, int uIdx, WardrobeTarget target)
        {
            var slot = Box(parent, "Sub1USlot_" + target.Key, x, y, w, h);
            // EXACT 354×64 @2x `cloud_1u_slot_idle` — 0.00% stretch!
            var idleBg = V5Raw(slot, "Slot1UBg", 0, 0, w, h, "cloud_1u_slot_idle", Color.white, true);

            // Exception-Only Left Optical Fiber Strip
            var fiberBar = Image(slot, "ExceptionFiber", 4f, 12f, 2.5f, h - 24f, Color.clear);

            // 44×44 Avatar Well
            var avWell = Chamfer(slot, "AvWell", 20f, 10f, 44f, 44f,
                C(7, 10, 16), C(7, 10, 16), C(148, 163, 184, 52), 4f, 4f, 1f).rectTransform;
            var avMask = Box(avWell, "Mask", 1f, 1f, 42f, 42f);
            avMask.gameObject.AddComponent<RectMask2D>();
            var fallbackChoice = ResolveEnemyPortraitChoiceAlways(target);
            var headTex = HostileRoleRepresentativeHead(target.Key, fallbackChoice);
            RawImage portRaw = null;
            if (headTex != null)
                portRaw = ContainRaw(avMask, "Head", headTex, 0f, 1f, 42f, 41f, Color.white, verticalAlign: 1f);

            FormatHostileCardCopy(target, out string cnTitle, out _, out string gflCodename);

            V5Label(slot, "UCode", "U" + uIdx.ToString("00"), 72f, 11f, 28f, 20f, 10, new Color(0.39f, 0.45f, 0.55f, 0.72f), TextAnchor.MiddleLeft, true, tech: true);
            var uName = V5Label(slot, "Name", cnTitle, 100f, 10f, w - 172f, 22f, 13, C(220, 228, 240), TextAnchor.MiddleLeft, true);
            FitEnemyTitle(uName, 13);
            var subPool = V5Label(slot, "PoolSub", gflCodename, 72f, 33f, w - 144f, 20f, 10, C(108, 124, 148), TextAnchor.MiddleLeft);

            var mainBtn = HitButton(slot);
            var capTarget = target;
            mainBtn.onClick.AddListener(() => OnHostileL1CardBodyClicked(capTarget));

            // Compact Right Protocol Quick-Cycle Chip
            var protoBox = Box(slot, "ProtoChip", w - 66f, 21f, 56f, 22f);
            var protoBg = Image(protoBox, "Bg", 0, 0, 56f, 22f, Color.clear);
            protoBg.raycastTarget = true;
            var protoTxt = V5Label(protoBox, "Txt", "· 默认", 2f, 0f, 52f, 22f, 10, C(111, 128, 153), TextAnchor.MiddleRight, true);

            var node = new HostileL1CardRuntime
            {
                Target = target,
                IsPrime = false,
                Root = slot,
                IdleBg = idleBg,
                ExceptionFiberBar = fiberBar,
                PortraitRaw = portRaw,
                UnitNameText = uName,
                CodenameOrPoolText = subPool,
                ProtoBadgeBg = protoBg,
                ProtoBadgeText = protoTxt
            };
            hostileL1Cards.Add(node);

            var protoBtn = protoBox.gameObject.AddComponent<LockerButton>();
            protoBtn.targetGraphic = protoBg;
            Style(protoBtn, Color.white, false);
            protoBtn.onClick.AddListener(() => CycleSingleHostileRoleQuickMode(node));
        }

        private void OnHostileL1CardBodyClicked(WardrobeTarget target)
        {
            if (target == null) return;
            if (string.Equals(activeSlotKey, target.Key, StringComparison.Ordinal))
            {
                PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.78f);
                OpenHostileL2Screen(target);
                return;
            }

            PlayUiSfx(ElmoSfx.PickerTick, 0.70f);
            activeSlotKey = target.Key;
            PreviewEnemyTargetOnStage(target);
            SyncHostileL1CardsInPlace();
            RefreshTopGantryState();
            EnqueueSystemToast("3D 视窗锁定", ExiliumLanguage.Choice("左侧视窗已同步预览【" + target.Name + "】", "Previewing " + ExiliumLanguage.Display(target.Name)), "再次点击卡片或点【云档 ▸】打开插卡主机", "hostile");
        }

        private void CycleSingleHostileRoleQuickMode(HostileL1CardRuntime node)
        {
            if (node?.Target == null) return;
            PlayUiSfx(ElmoSfx.MainframeCartInsert, 0.68f, 1.06f);

            var curMode = plugin.Assignments.GetEnemyMode(node.Target.Key);
            EnemyAssignmentMode nextMode;
            if (curMode == EnemyAssignmentMode.Default)
            {
                plugin.Assignments.Assign(node.Target.Key, WardrobeAssignments.Original);
                nextMode = EnemyAssignmentMode.Original;
            }
            else if (curMode == EnemyAssignmentMode.Original)
            {
                var curPool = plugin.Assignments.GetCustomPool(node.Target.Key);
                if (curPool.Length > 0)
                {
                    plugin.Assignments.AssignPool(node.Target.Key, curPool);
                }
                else
                {
                    var firstDoll = plugin.Catalog.PlayableCharacters.FirstOrDefault(c => c != null && !c.selfOnly && c.skins != null && c.skins.Length > 0);
                    var defMimic = firstDoll != null ? FirstVariantChoice(firstDoll, firstDoll.skins[0]) : null;
                    if (defMimic != null)
                        plugin.Assignments.Assign(node.Target.Key, plugin.Assignments.CoerceEnemyMaskedVariant(defMimic.Id));
                }
                nextMode = plugin.Assignments.GetEnemyMode(node.Target.Key);
            }
            else
            {
                plugin.Assignments.Assign(node.Target.Key, WardrobeAssignments.DefaultEnemy);
                nextMode = EnemyAssignmentMode.Default;
            }

            activeSlotKey = node.Target.Key;
            PreviewEnemyTargetOnStage(node.Target);
            SyncHostileL1CardsInPlace();
            RefreshTopGantryState();

            string mDesc = nextMode == EnemyAssignmentMode.Original
                ? "塔科夫原版外观"
                : (nextMode == EnemyAssignmentMode.Custom ? "心智投影幻化" : "少前默认覆写");
            EnqueueSystemToast("协议快切", ExiliumLanguage.Choice("【" + node.Target.Name + "】", ExiliumLanguage.Display(node.Target.Name) + " ") + "→ " + ExiliumLanguage.Display(mDesc), "", nextMode == EnemyAssignmentMode.Original ? "muted" : "hostile");
        }

        private void SyncHostileL1CardsInPlace()
        {
            for (int i = 0; i < hostileL1Cards.Count; i++)
                SyncSingleHostileL1Card(hostileL1Cards[i]);
        }

        private void SyncSingleHostileL1Card(HostileL1CardRuntime n)
        {
            if (n?.Target == null) return;
            var mode = plugin.Assignments.GetEnemyMode(n.Target.Key);
            bool isVan = mode == EnemyAssignmentMode.Original;
            bool isMimic = mode == EnemyAssignmentMode.Custom;
            bool isLocked = string.Equals(activeSlotKey, n.Target.Key, StringComparison.Ordinal);
            int defCnt = plugin.Assignments.GetDefaultPool(n.Target.Key).Length;

            if (n.PortraitRaw != null)
                n.PortraitRaw.color = isVan ? new Color(0.58f, 0.62f, 0.68f, 0.85f) : Color.white;

            // Protocol Quick-Cycle Badge Styling
            if (n.ProtoBadgeBg != null && n.ProtoBadgeText != null)
            {
                if (isMimic)
                {
                    n.ProtoBadgeBg.color = new Color(0.57f, 0.25f, 0.05f, 0.55f);
                    n.ProtoBadgeText.text = ExiliumLanguage.Display(n.IsPrime ? "✦ 心智幻化" : "✦ 幻化");
                    n.ProtoBadgeText.color = C(254, 243, 199);
                    n.ProtoBadgeText.alignment = TextAnchor.MiddleCenter;
                }
                else if (isVan)
                {
                    n.ProtoBadgeBg.color = new Color(0.05f, 0.29f, 0.43f, 0.55f);
                    n.ProtoBadgeText.text = ExiliumLanguage.Display(n.IsPrime ? "○ 原版外观" : "○ 原版");
                    n.ProtoBadgeText.color = C(224, 242, 254);
                    n.ProtoBadgeText.alignment = TextAnchor.MiddleCenter;
                }
                else
                {
                    n.ProtoBadgeBg.color = new Color(1f, 1f, 1f, 0.002f);
                    n.ProtoBadgeText.text = ExiliumLanguage.Display("· 默认");
                    n.ProtoBadgeText.color = C(111, 128, 153);
                    n.ProtoBadgeText.alignment = TextAnchor.MiddleRight;
                }
            }

            if (n.IsPrime)
            {
                if (n.LockedBg != null) n.LockedBg.color = isLocked ? Color.white : Color.clear;
                if (n.IdleBg != null) n.IdleBg.color = isLocked ? Color.clear : Color.white;
                if (n.GhostIndexText != null)
                    n.GhostIndexText.color = isLocked ? new Color(0.98f, 0.44f, 0.52f, 0.09f) : new Color(0.88f, 0.91f, 0.95f, 0.045f);
                if (n.CodenameOrPoolText != null)
                    n.CodenameOrPoolText.color = isVan ? C(124, 140, 163) : (isLocked ? C(254, 205, 211) : C(203, 213, 225));

                if (n.CuePair?.PoolMetaText != null)
                {
                    n.CuePair.PoolMetaText.text = ExiliumLanguage.Display(isMimic
                        ? "✦ 已覆写：战术人形心智幻化投影"
                        : (isVan ? "○ 已旁路：还原封锁区塔科夫原版" : (defCnt > 1 ? (defCnt + ExiliumLanguage.Choice(" 款少前差分素体", " GFL2 variants")) : (n.Target.Name == "Cultist Priest" ? n.Target.Key.Substring(5) : "独立首领 · 专属声纹信道"))));
                    n.CuePair.PoolMetaText.color = isMimic ? C(252, 211, 77) : (isVan ? C(125, 211, 252) : C(124, 141, 166));
                }
                if (n.CuePair?.InspectCueText != null)
                {
                    n.CuePair.InspectCueText.text = ExiliumLanguage.Display(isLocked ? "● 预览 · 云档 ▸" : "云档 ▸");
                    n.CuePair.InspectCueText.color = isLocked ? C(253, 164, 175) : C(148, 163, 184);
                }
            }
            else
            {
                if (n.ExceptionFiberBar != null)
                {
                    n.ExceptionFiberBar.color = isLocked
                        ? C(244, 63, 94)
                        : (isMimic ? C(251, 191, 36) : (isVan ? C(56, 189, 248) : Color.clear));
                }
                if (n.UnitNameText != null)
                    n.UnitNameText.color = isVan ? C(148, 163, 184) : C(220, 228, 240);
                if (n.CodenameOrPoolText != null)
                {
                    FormatHostileCardCopy(n.Target, out _, out _, out string gflCode);
                    n.CodenameOrPoolText.text = ExiliumLanguage.Display(isMimic
                        ? "✦ 已启用心智投影幻化"
                        : (isVan ? "○ 还原封锁区塔科夫原版" : (n.Target.Name == "Infected" ? n.Target.Key.Substring(5) + "  ·  " + gflCode : gflCode)));
                    n.CodenameOrPoolText.color = isMimic ? C(251, 191, 36) : (isVan ? C(125, 211, 252) : C(108, 124, 148));
                }
            }
        }

        // ====================================================================================================
        // SCREEN 7: HOSTILE L2 (`#pane-hostile-l2` — V5.3 CNC Archive Mainframe & Plug-In Data Cartridges)
        // ====================================================================================================
        internal void OpenHostileL2Screen(WardrobeTarget target)
        {
            if (target == null) return;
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
                var firstDoll = plugin.Catalog.PlayableCharacters.FirstOrDefault(c => c != null && !c.selfOnly && c.skins != null && c.skins.Length > 0);
                var defMimic = firstDoll != null ? FirstVariantChoice(firstDoll, firstDoll.skins[0]) : null;
                hl2DraftPool = defMimic != null
                    ? new List<string> { plugin.Assignments.CoerceEnemyMaskedVariant(defMimic.Id) }
                    : new List<string>();
            }
            else
            {
                hl2DraftPool = new List<string>(hl2CommittedPool);
            }

            hl2DraftMode = hl2CommittedMode;
            hl2MimicMultiMode = target.AllowCustomPool && hl2DraftPool.Count > 1;
            hl2MimicFocusCharId = hl2DraftPool.Count > 0
                ? (plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0])?.Character?.id ?? "")
                : "";

            screenState = RefitScreen.L2_EnemyVoice;
            PlayUiSfx(ElmoSfx.MainframeCartInsert, 0.72f);
            SyncHostileL2StagePreview(target);
            RenderCurrentScreen(keepScroll: false, animatePane: true, dirX: 18f, dirY: 0f);
        }

        internal bool IsHostileL2Dirty()
        {
            if (screenState != RefitScreen.L2_EnemyVoice && screenState != RefitScreen.L3_EnemyMimicry)
                return false;
            if (hl2DraftMode != hl2CommittedMode)
                return true;
            if (hl2DraftMode == EnemyAssignmentMode.Custom)
            {
                if (hl2DraftPool.Count != hl2CommittedPool.Count) return true;
                for (int i = 0; i < hl2DraftPool.Count; i++)
                    if (!string.Equals(hl2DraftPool[i], hl2CommittedPool[i], StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        internal void RevertHostileL2Draft()
        {
            hl2DraftMode = hl2CommittedMode;
            hl2DraftPool = new List<string>(hl2CommittedPool);
            hl2MimicOverlayOpen = false;
            var t = plugin.Assignments.FindTarget(hl2TargetKey);
            if (t != null) SyncHostileL2StagePreview(t);
        }

        internal void CommitHostileL2Draft(bool silentToast)
        {
            var t = plugin.Assignments.FindTarget(hl2TargetKey);
            if (t == null) return;

            PlayUiSfx(ElmoSfx.DispatchConfirm, 0.80f);
            if (hl2DraftMode == EnemyAssignmentMode.Original)
            {
                plugin.Assignments.Assign(t.Key, WardrobeAssignments.Original);
                hl2CommittedPool.Clear();
            }
            else if (hl2DraftMode == EnemyAssignmentMode.Default)
            {
                plugin.Assignments.Assign(t.Key, WardrobeAssignments.DefaultEnemy);
                hl2CommittedPool.Clear();
            }
            else
            {
                var coercedPool = hl2DraftPool
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Select(id => plugin.Assignments.CoerceEnemyMaskedVariant(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                if (coercedPool.Count == 0)
                {
                    plugin.Assignments.Assign(t.Key, WardrobeAssignments.DefaultEnemy);
                    hl2DraftMode = EnemyAssignmentMode.Default;
                    hl2CommittedPool.Clear();
                }
                else if (t.AllowCustomPool && coercedPool.Count > 1)
                {
                    plugin.Assignments.AssignPool(t.Key, coercedPool);
                    hl2DraftPool = coercedPool;
                    hl2CommittedPool = new List<string>(coercedPool);
                }
                else
                {
                    plugin.Assignments.Assign(t.Key, coercedPool[0]);
                    hl2DraftPool = new List<string> { coercedPool[0] };
                    hl2CommittedPool = new List<string>(hl2DraftPool);
                }
            }

            hl2CommittedMode = hl2DraftMode;
            hl2JustSaved = true;
            SyncHostileL2StagePreview(t);
            RebuildHostileL2MainframeSection(t, animateInsert: false);
            RefreshTopGantryState();

            if (!silentToast)
            {
                string modeDesc = hl2DraftMode == EnemyAssignmentMode.Original
                    ? "BYP-02 · 封锁区原版旁路卡"
                    : (hl2DraftMode == EnemyAssignmentMode.Custom ? "MIM-03 · 心智投影幻化卡" : "ROM-01 · 少前默认档案卡");
                EnqueueSystemToast("卡带已锁入主机", ExiliumLanguage.Display(t.Name) + " → " + ExiliumLanguage.Display(modeDesc), "右上按钮已转为【✦ 归档生效】，再按返回云机房一级", "ok");
            }
        }

        internal void HandleHostileL2Socket2Click()
        {
            if (IsHostileL2Dirty())
            {
                CommitHostileL2Draft(silentToast: false);
                return;
            }
            ReturnToHostileL1();
        }

        internal void CloseHostileMimicryOverlay()
        {
            PlayUiSfx(ElmoSfx.MainframeCartInsert, 0.72f);
            hl2MimicOverlayOpen = false;
            if (hl2MimicOverlayRoot != null)
                hl2MimicOverlayRoot.gameObject.SetActive(false);
            var t = plugin.Assignments.FindTarget(hl2TargetKey);
            if (t != null)
            {
                RebuildHostileL2MainframeSection(t, animateInsert: true);
                RebuildHostileL2VoiceRail(t);
            }
            RefreshTopGantryState();
        }

        private void SyncHostileL2StagePreview(WardrobeTarget target)
        {
            if (target == null) return;
            if (hl2DraftMode == EnemyAssignmentMode.Original)
            {
                try { plugin.PreviewVanillaEnemyRole(target.Key); } catch { }
                return;
            }
            if (hl2DraftMode == EnemyAssignmentMode.Custom && hl2DraftPool.Count > 0)
            {
                string pickId = hl2DraftPool[0];
                if (!string.IsNullOrEmpty(hl2MimicFocusCharId))
                {
                    var focused = hl2DraftPool.FirstOrDefault(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character?.id == hl2MimicFocusCharId);
                    if (!string.IsNullOrEmpty(focused)) pickId = focused;
                }
                try { plugin.PreviewWardrobeChoice(plugin.Assignments.CoerceEnemyMaskedVariant(pickId)); } catch { }
                return;
            }

            var defPool = plugin.Assignments.GetDefaultPool(target.Key);
            if (defPool.Length > 0)
            {
                int idx = Mathf.Clamp(hl2SliceIdx, 0, defPool.Length - 1);
                try { plugin.PreviewWardrobeChoice(defPool[idx]); } catch { }
            }
        }

        private List<WardrobeChoice> GetHostileDefaultSlices(WardrobeTarget target)
        {
            var defPoolIds = plugin.Assignments.GetDefaultPool(target.Key);
            var list = defPoolIds.Select(id => plugin.Catalog.Find(id)).Where(c => c != null).ToList();
            if (list.Count == 0)
            {
                var fb = ResolveEnemyPortraitChoiceAlways(target);
                if (fb != null) list.Add(fb);
            }
            return list;
        }

        private void BuildHostileL2Screen(RectTransform area, bool keepScroll)
        {
            hl2CassetteNodes.Clear();
            onAuditionPlaybackStateChanged = SyncHl2CassettesPlayingVisuals;

            var target = plugin.Assignments.FindTarget(hl2TargetKey) ?? plugin.Assignments.EnemyTargets.FirstOrDefault();
            if (target == null) return;
            hl2TargetKey = target.Key;

            int catIdx = Mathf.Max(0, Array.IndexOf(WardrobeAssignments.EnemyCategories, target.Category));
            string campKey = catIdx < EnemyCategoryIcons.Length ? EnemyCategoryIcons[catIdx] : "Img_CampLogo_Paradeus";

            // 0. Ambient Neural-Cloud Holo Rings + Faction Crest
            BuildCloudAmbientUnderlay(area, out var holoCrest, out var wmSec);
            if (holoCrest != null)
                holoCrest.texture = ThemeTexture(campKey) ?? ThemeTexture("Img_CampLogo_Paradeus");
            if (wmSec != null)
                wmSec.text = "SEC-0" + (catIdx + 1) + " // MAINFRAME WORKBENCH";

            // 1. Continuous Left 42px `01U–16U` Fiber-Optic Rack Conduit (`x = 24, y = 16, h = 766`)
            BuildCloudFiberConduit(area, 24f, 16f, 766f,
                new[] { "01U", "04U", "07U", "10U", "13U", "16U" }, litIdxA: 0, litIdxB: 2);

            // 2. Center-Left 746px Primary Cloud Override Workbench (`x = 68, y = 16, w = 746, h = 766`)
            //    `hl2MainframeHost` at `y = 296` aligns dead-flush with `07U` T-junction (`y ≈ 308`) and lands cleanly at `global y = 740`!
            var workbench = Box(area, "Hl2PrimaryWorkbench", 68f, 16f, 746f, 766f);
            hl2SpecimenHost = Box(workbench, "Hl2SpecimenSec", 0f, 0f, 746f, 234f);
            hl2MainframeHost = Box(workbench, "Hl2MainframeSec", 0f, 296f, 746f, 428f);

            // 3. Vertical Cryo-Laser Divider (`x = 828`)
            Image(area, "CryoLaserDivider", 828f, 36f, 1f, 708f, new Color(0.58f, 0.64f, 0.72f, 0.14f));

            // 4. Right 340px Stepped-Down Subordinate Voiceprint Telemetry Rail (`x = 842, y = 44, w = 340, h = 696` -> bottom `global y = 740`)
            hl2VoiceRailHost = Box(area, "Hl2FramelessVoiceRail", 842f, 44f, 340f, 696f);

            // 5. Slide-Over Smoked-Quartz Neural Mimicry Matrix Configurator
            hl2MimicOverlayRoot = Box(area, "Hl2MimicryOverlayHost", 14f, 10f, 1180f, StageH - 20f);
            hl2MimicOverlayRoot.gameObject.SetActive(hl2MimicOverlayOpen);

            RebuildHostileL2SpecimenSection(target);
            RebuildHostileL2MainframeSection(target, animateInsert: true);
            RebuildHostileL2VoiceRail(target);
            if (hl2MimicOverlayOpen)
                RebuildHl2MimicryOverlayContent(target, keepScroll: false);
        }

        // --------------------- 01U SPECIMEN / SOVEREIGN SMOKED-QUARTZ HOLOGRAM BAY (`746 × 234`) ---------------------
        private void RebuildHostileL2SpecimenSection(WardrobeTarget target)
        {
            if (hl2SpecimenHost == null || target == null) return;
            Clear(hl2SpecimenHost);

            int catIdx = Mathf.Max(0, Array.IndexOf(WardrobeAssignments.EnemyCategories, target.Category));
            string campKey = catIdx < EnemyCategoryIcons.Length ? EnemyCategoryIcons[catIdx] : "Img_CampLogo_Paradeus";
            var campTex = ThemeTexture(campKey) ?? ThemeTexture("Img_CampLogo_Paradeus");
            FormatHostileCardCopy(target, out string cnTitle, out string enCallsign, out string gflCodename);

            var defChoices = GetHostileDefaultSlices(target);
            hl2SliceIdx = Mathf.Clamp(hl2SliceIdx, 0, Mathf.Max(0, defChoices.Count - 1));
            bool isGroup = defChoices.Count > 1;

            // Top 24px Laser Breadcrumb Header
            var hdr = Box(hl2SpecimenHost, "SpecimenHdr", 0f, 0f, 746f, 24f);
            var pip = Box(hdr, "Pip", 2f, 9f, 6f, 6f);
            pip.localEulerAngles = new Vector3(0f, 0f, 45f);
            Image(pip, "Fill", 0, 0, 6f, 6f, C(251, 113, 133));

            float tx = 16f;
            if (campTex != null)
            {
                ContainRaw(hdr, "CrumbLogo", campTex, tx, 3f, 18f, 18f, Color.white);
                tx += 24f;
            }
            float titleW = EstimateTextWidth(ExiliumLanguage.Display(cnTitle), 14) + 12f;
            V5Label(hdr, "UnitTitle", cnTitle, tx, 0f, titleW, 24f, 14, C(248, 250, 252), TextAnchor.MiddleLeft, true);

            string crumbEn = "CLOUD DOSSIER // SEC-0" + (catIdx + 1) + " · " + ExiliumLanguage.Display(target.SubGroup ?? target.Category);
            float ex = tx + titleW + 8f;
            float ew = EstimateTextWidth(crumbEn, 10) + 16f;
            V5Label(hdr, "CrumbEn", crumbEn, ex, 1f, ew, 22f, 10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, true, tech: true);

            string badgeStr = isGroup
                ? (ExiliumLanguage.Choice("个体切片 ", "Variant ") + (hl2SliceIdx + 1).ToString("00") + " / " + defChoices.Count.ToString("00"))
                : ExiliumLanguage.Display("SOVEREIGN // 独立首领");
            float badgeW = Mathf.Max(118f, EstimateTextWidth(badgeStr, 10) + 18f);
            var cntBox = Chamfer(hdr, "SliceBadge", 746f - badgeW, 2f, badgeW, 20f,
                C(15, 23, 42, 195), C(11, 17, 30, 215), C(148, 163, 184, 58), 2f, 2f, 1f).rectTransform;
            V5Label(cntBox, "Txt", badgeStr, 4f, 0f, badgeW - 8f, 20f, 10, C(226, 232, 240), TextAnchor.MiddleCenter, true, tech: true);

            float ruleStart = ex + ew + 6f;
            float ruleEnd = 746f - badgeW - 10f;
            if (ruleEnd > ruleStart + 12f)
                Image(hdr, "LaserRule", ruleStart, 11.5f, ruleEnd - ruleStart, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));

            // Bay Body (`746 × 200` at y = 34)
            var bay = Box(hl2SpecimenHost, "SpecimenBayBody", 0f, 34f, 746f, 200f);

            if (isGroup)
            {
                BuildGroupMultiSliceRack(bay, target, defChoices, gflCodename);
            }
            else
            {
                BuildSoloSovereignBlade(bay, target, defChoices.FirstOrDefault(), enCallsign, gflCodename);
            }
        }

        private void BuildGroupMultiSliceRack(RectTransform bay, WardrobeTarget target, List<WardrobeChoice> slices, string gflCodename)
        {
            var curChoice = slices[hl2SliceIdx];
            string curName = HostileDisplayName(curChoice);
            string curSkin = WardrobeAssignments.UseScavRole(target) ? ExiliumLanguage.Choice("外观 ", "Look ") + (hl2SliceIdx + 1).ToString("00") : ExiliumLanguage.Display(target.Name);

            // 1. Active Expanded Smoked-Quartz Slice Pod (`366 × 200` EXACT @2x `cloud_slice_pod_active` — 0.00% stretch!)
            var actPod = Box(bay, "ActiveSlicePod", 0f, 0f, 366f, 200f);
            V5Raw(actPod, "Bg", 0, 0, 366f, 200f, "cloud_slice_pod_active", Color.white, true);

            var actPort = Box(actPod, "ActivePort", 20f, 12f, 127f, 170f);
            actPort.gameObject.AddComponent<RectMask2D>();
            var actTex = HostileVariantHeadTexture(curChoice) ?? HostileRoleRepresentativeHead(target.Key, curChoice);
            if (actTex != null)
                ContainRaw(actPort, "Img", actTex, 0f, 4f, 127f, 166f, Color.white, verticalAlign: 1f);

            float ix = 158f;
            float iw = 192f;
            string codeStr = "#" + (hl2SliceIdx + 1).ToString("00");
            V5Label(actPod, "Kicker", "SPECIMEN " + codeStr + " / " + slices.Count.ToString("00") + ExiliumLanguage.Choice(" · 激活切片", " · Active"),
                ix, 28f, iw, 18f, 10, C(251, 113, 133), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(actPod, "Title", curName, ix, 50f, iw, 24f, 15, C(248, 250, 252), TextAnchor.MiddleLeft, true);
            V5Label(actPod, "Voice", "◆ " + curSkin, ix, 78f, iw, 20f, 11, C(253, 164, 175), TextAnchor.MiddleLeft, true);
            V5Label(actPod, "Sub", target.Key.Substring(5), ix, 100f, iw, 18f, 10, C(148, 163, 184), TextAnchor.MiddleLeft);

            V5Label(actPod, "FootL", "● 3D 视窗与声纹实时联动", ix, 156f, 136f, 18f, 10, C(125, 211, 252), TextAnchor.MiddleLeft, true);
            V5Label(actPod, "FootR", "SLICE " + codeStr, ix + iw - 58f, 156f, 58f, 18f, 10, C(125, 211, 252), TextAnchor.MiddleRight, true, tech: true);

            // 2. Collapsed Stepped-Down Idle Slice Cartridges (`67 × 164` EXACT @2x `cloud_slice_pod_idle` — 36px shorter skyline!)
            var idleIndices = Enumerable.Range(0, slices.Count).Where(i => i != hl2SliceIdx).ToList();
            const int maxVisibleIdle = 5;
            if (idleIndices.Count > maxVisibleIdle)
            {
                hl2SlicePageOffset = Mathf.Clamp(hl2SlicePageOffset, 0, idleIndices.Count - maxVisibleIdle);
                var wheelHit = bay.gameObject.AddComponent<Image>();
                wheelHit.color = new Color(1f, 1f, 1f, 0.001f);
                wheelHit.raycastTarget = true;
                var wh = bay.gameObject.AddComponent<Gfl2WheelCatcher>();
                wh.Cooldown = 0.14f;
                wh.OnStep = d =>
                {
                    hl2SlicePageOffset = Mathf.Clamp(hl2SlicePageOffset + d, 0, idleIndices.Count - maxVisibleIdle);
                    RebuildHostileL2SpecimenSection(target);
                };

                BuildMiniStepButton(bay, "SlicePrev", 696f, 6f, "‹", hl2SlicePageOffset > 0, () =>
                {
                    PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
                    hl2SlicePageOffset = Mathf.Max(0, hl2SlicePageOffset - 1);
                    RebuildHostileL2SpecimenSection(target);
                });
                BuildMiniStepButton(bay, "SliceNext", 722f, 6f, "›", hl2SlicePageOffset < idleIndices.Count - maxVisibleIdle, () =>
                {
                    PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
                    hl2SlicePageOffset = Mathf.Min(idleIndices.Count - maxVisibleIdle, hl2SlicePageOffset + 1);
                    RebuildHostileL2SpecimenSection(target);
                });
            }
            else
            {
                hl2SlicePageOffset = 0;
            }

            var shownIdle = idleIndices.Skip(hl2SlicePageOffset).Take(maxVisibleIdle).ToList();
            const float idleAreaX = 375f;
            const float idleAreaW = 371f; // 746 - 375
            const float cardW = 67f;      // EXACT @2x native width (134×328 -> 67×164 -> 0.00% stretch!)
            const float cardH = 164f;
            float gap = shownIdle.Count > 1
                ? Mathf.Min(9f, (idleAreaW - shownIdle.Count * cardW) / (shownIdle.Count - 1))
                : 0f;

            for (int k = 0; k < shownIdle.Count; k++)
            {
                int slIdx = shownIdle[k];
                var slChoice = slices[slIdx];
                float cx = idleAreaX + k * (cardW + gap);
                const float cy = 36f; // Bottom-aligned: 200 - 164 = 36px stepped-down skyline!

                var idlePod = Box(bay, "IdleSlice_" + slIdx, cx, cy, cardW, cardH);
                V5Raw(idlePod, "Bg", 0, 0, cardW, cardH, "cloud_slice_pod_idle", new Color(0.88f, 0.90f, 0.94f, 1f), true);

                var pBox = Box(idlePod, "Port", 7f, 12f, cardW - 14f, 62f);
                pBox.gameObject.AddComponent<RectMask2D>();
                var sTex = HostileVariantHeadTexture(slChoice) ?? HostileRoleRepresentativeHead(target.Key, slChoice);
                if (sTex != null)
                    ContainRaw(pBox, "Img", sTex, 0f, 2f, cardW - 14f, 60f, new Color(0.90f, 0.92f, 0.95f, 1f), verticalAlign: 1f);

                V5Label(idlePod, "Num", "#" + (slIdx + 1).ToString("00"), 4f, 84f, cardW - 8f, 18f, 11, C(148, 163, 184), TextAnchor.MiddleCenter, true, tech: true);
                string shortNm = HostileDisplayName(slChoice);
                var sliceLabel = V5Label(idlePod, "Lbl", shortNm, 2f, 100f, cardW - 4f, 24f, 10, C(226, 232, 240), TextAnchor.MiddleCenter, true);
                sliceLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
                sliceLabel.resizeTextForBestFit = true;
                sliceLabel.resizeTextMinSize = 8;
                sliceLabel.resizeTextMaxSize = 10;
                V5Label(idlePod, "Role", "点击调阅", 3f, 126f, cardW - 6f, 16f, 9, C(100, 116, 139), TextAnchor.MiddleCenter);

                var btn = HitButton(idlePod);
                int capIdx = slIdx;
                btn.onClick.AddListener(() =>
                {
                    PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.72f);
                    StopVoiceAudition();
                    hl2SliceIdx = capIdx;
                    if (hl2DraftMode == EnemyAssignmentMode.Default)
                        SyncHostileL2StagePreview(target);
                    RebuildHostileL2SpecimenSection(target);
                    RebuildHostileL2VoiceRail(target);
                });
            }
        }

        private void BuildSoloSovereignBlade(RectTransform bay, WardrobeTarget target, WardrobeChoice soloChoice, string enCallsign, string gflCodename)
        {
            // EXACT 746×200 @2x `cloud_sovereign_master_blade` — 0.00% stretch!
            var pod = Box(bay, "SoloSovereignPod", 0f, 0f, 746f, 200f);
            V5Raw(pod, "SovBg", 0, 0, 746f, 200f, "cloud_sovereign_master_blade", Color.white);

            string ghostStr = !string.IsNullOrEmpty(enCallsign) ? ("OMEGA // " + enCallsign.ToUpperInvariant()) : "SOVEREIGN // ENTITY";
            V5Label(pod, "GhostCall", ghostStr, 420f, 18f, 304f, 44f, 32, new Color(0.98f, 0.44f, 0.52f, 0.068f), TextAnchor.MiddleRight, true, tech: true);

            var port = Box(pod, "SovPort", 19f, 12f, 157f, 171f);
            port.gameObject.AddComponent<RectMask2D>();
            var pTex = HostileRoleRepresentativeHead(target.Key, soloChoice) ?? HostileVariantHeadTexture(soloChoice);
            if (pTex != null)
                ContainRaw(port, "Img", pTex, 0f, 3f, 157f, 168f, Color.white, verticalAlign: 1f);

            float ix = 196f;
            float iw = 524f;
            V5Label(pod, "Kicker", "SINGLE SOVEREIGN ENTITY // 独立高阶首领独占云档", ix, 26f, iw, 18f,
                10, C(251, 113, 133), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(pod, "MainTitle", gflCodename, ix, 48f, iw, 28f, 18, C(248, 250, 252), TextAnchor.MiddleLeft, true);

            string desc = "艾莫号心智云机房独立首领锁相卷宗 · 专属战地武装网格与战术指挥声纹信道直连，支持原版旁路与我方人形幻化覆写。";
            var dLbl = V5Paragraph(pod, "IntelDesc", desc, ix, 82f, iw, 46f, 11, C(203, 213, 225), lineSpacing: 1.32f);

            string spkName = soloChoice?.Character != null ? HostileDisplayName(soloChoice) : ExiliumLanguage.Display(target.Name);
            V5Label(pod, "M1", "编组结构：独立首领 / 唯一素体", ix, 156f, 178f, 20f, 11, C(226, 232, 240), TextAnchor.MiddleLeft, true);
            V5Label(pod, "M2", ExiliumLanguage.Choice("声纹信道：", "Voice: ") + spkName, ix + 184f, 156f, 176f, 20f, 11, C(253, 164, 175), TextAnchor.MiddleLeft, true);
            V5Label(pod, "M3", ExiliumLanguage.Choice("投影权限：", "Override: ") + ExiliumLanguage.Display(target.AllowCustomPool ? "支持单人/随机池幻化" : "单人形定装幻化"),
                ix + 364f, 156f, 160f, 20f, 11, C(148, 163, 184), TextAnchor.MiddleRight, true);
        }

        // --------------------- 07U CNC ARCHIVE MAINFRAME (`HOST-01~03`) + PLUG-IN 3-ZONE CARTRIDGES (`746 × 436`) ---------------------
        private void RebuildHostileL2MainframeSection(WardrobeTarget target, bool animateInsert)
        {
            if (hl2MainframeHost == null || target == null) return;
            Clear(hl2MainframeHost);
            hl2ActiveCartridgeRig = null;
            hl2ActiveReaderFlash = null;

            // Top 24px Laser Header
            var hdr = Box(hl2MainframeHost, "MainframeHdr", 0f, 0f, 746f, 24f);
            var pip = Box(hdr, "Pip", 2f, 9f, 6f, 6f);
            pip.localEulerAngles = new Vector3(0f, 0f, 45f);
            Image(pip, "Fill", 0, 0, 6f, 6f, C(251, 113, 133));

            V5Label(hdr, "Title", "心智档案覆写主机", 16f, 0f, 128f, 24f, 13, C(248, 250, 252), TextAnchor.MiddleLeft, true);
            V5Label(hdr, "Code", "ARCHIVE MAINFRAME // PLUG-IN CARTRIDGE", 148f, 1f, 254f, 22f,
                10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, true, tech: true);

            bool dirty = IsHostileL2Dirty();
            if (dirty)
            {
                Image(hdr, "Rule", 408f, 11.5f, 112f, 1f, new Color(0.98f, 0.75f, 0.14f, 0.35f));
                V5Label(hdr, "DirtyHint", "● 卡带待写入 · 点击右上【覆写云档】", 524f, 0f, 222f, 24f, 11, C(251, 191, 36), TextAnchor.MiddleRight, true);
            }
            else
            {
                Image(hdr, "Rule", 408f, 11.5f, 198f, 1f, new Color(0.96f, 0.25f, 0.37f, 0.32f));
                var cntBox = Chamfer(hdr, "LockedBadge", 614f, 2f, 132f, 20f,
                    C(15, 23, 42, 195), C(11, 17, 30, 215), C(148, 163, 184, 58), 2f, 2f, 1f).rectTransform;
                V5Label(cntBox, "Txt", "已锁卡生效 · 03 主机舱", 4f, 0f, 124f, 20f, 10, C(226, 232, 240), TextAnchor.MiddleCenter, true);
            }

            // Mainframe Stage (`746 × 398` at y = 30):
            // 1 Open Mainframe (`376 × 398`) + 2 Closed Standby Bays (`173 × 334` at y = 64) + 2 × 12px gaps = EXACT 746px!
            var stageBox = Box(hl2MainframeHost, "MainframeBaysStage", 0f, 30f, 746f, 398f);
            var defChoices = GetHostileDefaultSlices(target);

            EnemyAssignmentMode[] bayModes =
            {
                EnemyAssignmentMode.Default,
                EnemyAssignmentMode.Original,
                EnemyAssignmentMode.Custom
            };

            float curX = 0f;
            for (int i = 0; i < 3; i++)
            {
                var m = bayModes[i];
                bool isOpen = hl2DraftMode == m;
                if (isOpen)
                {
                    BuildOpenMainframeCartridgeBay(stageBox, curX, 0f, m, target, defChoices, animateInsert);
                    curX += 376f + 12f;
                }
                else
                {
                    // Bottom-aligned: 398 - 334 = 64px shorter skyline!
                    BuildClosedStandbyMainframeBay(stageBox, curX, 64f, m, target, defChoices);
                    curX += 173f + 12f;
                }
            }
        }

        private void BuildOpenMainframeCartridgeBay(RectTransform parent, float x, float y,
            EnemyAssignmentMode mode, WardrobeTarget target, List<WardrobeChoice> defChoices, bool animateInsert)
        {
            const float w = 376f;
            const float h = 398f;
            bool isVan = mode == EnemyAssignmentMode.Original;
            bool isMimic = mode == EnemyAssignmentMode.Custom;

            string openStem = isVan
                ? "mainframe_cart_vanilla_open"
                : (isMimic ? "mainframe_cart_mimic_open" : "mainframe_cart_native_open");
            string hostId = isVan ? "HOST-02" : (isMimic ? "HOST-03" : "HOST-01");
            Color hiCol = isVan ? C(125, 211, 252) : (isMimic ? C(252, 211, 77) : C(253, 164, 175));
            Color pipCol = isVan ? C(56, 189, 248) : (isMimic ? C(251, 191, 36) : C(244, 63, 94));

            var bay = Box(parent, "MainframeOpen_" + hostId, x, y, w, h);
            // EXACT 376×398 @2x (`752×796`) — 0.00% stretch!
            V5Raw(bay, "OpenPlate2x", 0, 0, w, h, openStem, Color.white, true);

            // Fixed Outer Mainframe CNC Wing Stencils
            V5Label(bay, "WingL", hostId, 15f, 35f, 64f, 16f, 9, new Color(0.80f, 0.84f, 0.90f, 0.56f), TextAnchor.MiddleLeft, true, tech: true);
            Image(bay, "WingPip", w - 52f, 40.5f, 5f, 5f, pipCol);
            V5Label(bay, "WingR", "LOCK", w - 44f, 35f, 32f, 16f, 9, hiCol, TextAnchor.MiddleRight, true, tech: true);

            // Bottom Reader Throat Optical Flash Bar (pulses when cartridge plugs in!)
            hl2ActiveReaderFlashColor = pipCol;
            hl2ActiveReaderFlash = Image(bay, "ReaderLockFlash", 94f, 316f, 188f, 6f, Color.clear);

            // Plug-In Cartridge Rig (Zones 1–3 slide vertically `-16px -> 0px` on insert!)
            var cartRig = Box(bay, "PlugInCartridgeRig", 0f, 0f, w, h);
            hl2ActiveCartridgeRig = cartRig;
            hl2CartInsertElapsed = animateInsert ? 0f : 99f;

            // Main Bay Click (transparent HitButton — ZERO white background box behind CNC handles & shoulders!)
            var bayBtn = HitButton(bay);
            bayBtn.onClick.AddListener(() => SelectHl2ProtocolMode(mode, target));

            // Pixel-exact symmetric inner cartridge bounds (`x = 96..280`, `mid_x = 188.0` out of `376.0`!)
            const float z1x = 96f;
            const float z1w = 184f;

            // --- CARTRIDGE ZONE 1: Anodized Cartridge Nameplate & ROM Serial (`y = 66..126`, `mid_y = 96.0`) ---
            const float z1y = 66f;
            var z1 = Box(cartRig, "CartZone1", z1x, z1y, z1w, 60f);

            string cartCode = isVan ? "BYP-02 · RAW" : (isMimic ? "MIM-03 · OVERRIDE" : "ROM-01 · NATIVE");
            string barcode = isVan ? "▮▏▮▏ 硬旁路" : (isMimic ? "▮▏▮▏ 覆写卡" : "▮▏▮▏ 已锁卡");
            string cTitle = isVan ? "封锁区原版旁路卡" : (isMimic ? "心智投影幻化卡" : "少前默认档案卡");
            string cSub = isVan ? "硬件跳线旁路 · 原版武装电台透传"
                : (isMimic ? "我方战术人形 · 定装或随机池覆写" : "原生敌对素体 · 专属滤波声纹芯片");

            var romChip = Chamfer(z1, "RomChip", 6f, 4f, 94f, 16f,
                new Color(pipCol.r, pipCol.g, pipCol.b, 0.20f),
                new Color(pipCol.r, pipCol.g, pipCol.b, 0.14f),
                new Color(hiCol.r, hiCol.g, hiCol.b, 0.48f), 2f, 2f, 1f).rectTransform;
            V5Label(romChip, "Txt", cartCode, 2f, 0f, 90f, 16f, 9, hiCol, TextAnchor.MiddleCenter, true, tech: true, minFitDelta: 2);
            V5Label(z1, "Barcode", barcode, z1w - 72f, 4f, 66f, 16f, 9, C(226, 232, 240, 200), TextAnchor.MiddleRight, true);
            V5Label(z1, "MainTitle", cTitle, 6f, 23f, z1w - 12f, 20f, 14, Color.white, TextAnchor.MiddleLeft, true);
            V5Label(z1, "SubLine", cSub, 6f, 42f, z1w - 12f, 15f, 9, C(203, 213, 225), TextAnchor.MiddleLeft, false, minFitDelta: 2);

            // --- CARTRIDGE ZONE 2: Smoked-Quartz IC Core & Specimen Wafer Window (`y = 151..237`, `mid_y = 194.0`) ---
            const float z2y = 151f;
            var z2 = Box(cartRig, "CartZone2Quartz", z1x, z2y, z1w, 86f);

            string wHdrL = isVan ? "JUMPER-BUS // 硬件直通" : (isMimic ? "IMPRINT-CORE // 投影晶圆" : "IC-WAFER // 素体晶圆簇");
            string wHdrR = isVan ? "RAW 100%" : (isMimic ? "OVERRIDE" : "CRC 99.8%");
            V5Label(z2, "WaferL", wHdrL, 7f, 5f, 118f, 14f, 8, new Color(0.58f, 0.64f, 0.72f, 0.82f), TextAnchor.MiddleLeft, true, tech: true, minFitDelta: 1);
            V5Label(z2, "WaferR", wHdrR, z1w - 58f, 5f, 51f, 14f, 8, hiCol, TextAnchor.MiddleRight, true, tech: true, minFitDelta: 1);
            Image(z2, "WaferDash", 7f, 22f, z1w - 14f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.16f));

            if (isVan)
            {
                var waveBox = Chamfer(z2, "VanillaJumper", 7f, 28f, z1w - 14f, 50f,
                    C(8, 24, 38, 220), C(6, 18, 30, 235), C(56, 189, 248, 128), 3f, 3f, 1f).rectTransform;
                V5Label(waveBox, "JL", "J1 ═══●═══ J2", 8f, 6f, 92f, 18f, 9, C(125, 211, 252), TextAnchor.MiddleLeft, true, tech: true);
                V5Label(waveBox, "JR", "BYPASS ON", z1w - 82f, 6f, 60f, 18f, 9, C(125, 211, 252), TextAnchor.MiddleRight, true, tech: true);
                V5Label(waveBox, "Sub", "旁路云覆写 · 还原原生装备电台", 8f, 26f, z1w - 30f, 18f, 9, C(224, 242, 254), TextAnchor.MiddleLeft, true, minFitDelta: 2);
            }
            else if (isMimic)
            {
                var firstMimic = hl2DraftPool.Count > 0 ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null;
                var mTex = firstMimic != null ? HeadTexture(firstMimic.Character, firstMimic.Skin) : null;
                BuildWaferThumb(z2, 7f, 30f, 40f, 46f, mTex, C(251, 191, 36, 210));

                string mMain = (target.AllowCustomPool && hl2DraftPool.Count > 1)
                    ? ExiliumLanguage.Choice("随机池 (" + hl2DraftPool.Count + "人)", "Pool (" + hl2DraftPool.Count + ")")
                    : (firstMimic?.Character?.name ?? "未指派");
                string mSub = (target.AllowCustomPool && hl2DraftPool.Count > 1)
                    ? "按刷怪个体随机"
                    : (firstMimic?.Skin != null ? ExiliumLanguage.Clothing(firstMimic.Character.id + "/" + firstMimic.Skin.id, firstMimic.Skin.name) : "点击换卡");

                V5Label(z2, "MimicMain", mMain, 52f, 32f, 74f, 20f, 11, C(254, 243, 199), TextAnchor.MiddleLeft, true);
                V5Label(z2, "MimicSub", mSub, 52f, 52f, 74f, 18f, 9, C(203, 213, 225), TextAnchor.MiddleLeft);

                var swapBtnBox = Chamfer(z2, "SwapCartBtn", z1w - 55f, 38f, 48f, 28f,
                    C(217, 119, 6), C(146, 64, 14), C(252, 211, 77), 3f, 3f, 1f, null, true).rectTransform;
                V5Label(swapBtnBox, "Txt", "✦ 换卡", 0f, 0f, 48f, 28f, 10, C(255, 251, 235), TextAnchor.MiddleCenter, true);
                var swapBtn = swapBtnBox.gameObject.AddComponent<LockerButton>();
                swapBtn.targetGraphic = swapBtnBox.GetComponent<Graphic>();
                Style(swapBtn, C(245, 158, 11), true);
                swapBtn.onClick.AddListener(() => OpenHl2MimicryDrawerOverlay(target));
            }
            else
            {
                if (defChoices.Count > 1)
                {
                    int showN = Mathf.Min(3, defChoices.Count);
                    for (int s = 0; s < showN; s++)
                    {
                        var st = HostileVariantHeadTexture(defChoices[s]) ?? HostileRoleRepresentativeHead(target.Key, defChoices[s]);
                        BuildWaferThumb(z2, 8f + s * 44f, 30f, 40f, 46f, st, C(251, 113, 133, 135));
                    }
                    if (defChoices.Count > 3)
                    {
                        var more = Chamfer(z2, "MoreChip", 8f + showN * 44f, 30f, 38f, 46f,
                            C(30, 16, 24, 225), C(20, 11, 17, 235), C(251, 113, 133, 120), 3f, 3f, 1f).rectTransform;
                        V5Label(more, "Txt", "+" + (defChoices.Count - 3) + ExiliumLanguage.Choice("组", " more"), 0f, 0f, 38f, 46f, 9, C(253, 164, 175), TextAnchor.MiddleCenter, true);
                    }
                }
                else
                {
                    var soloC = defChoices.FirstOrDefault();
                    var st = HostileRoleRepresentativeHead(target.Key, soloC) ?? HostileVariantHeadTexture(soloC);
                    BuildWaferThumb(z2, 8f, 30f, 40f, 46f, st, C(251, 113, 133, 165));
                    V5Label(z2, "SovMain", "首领独占晶圆", 56f, 32f, 118f, 20f, 11, C(254, 205, 211), TextAnchor.MiddleLeft, true);
                    V5Label(z2, "SovSub", "原生网格与命中直连", 56f, 52f, 118f, 18f, 9, C(203, 213, 225), TextAnchor.MiddleLeft);
                }
            }

            // --- CARTRIDGE ZONE 3: 3-Row Engraved ROM Spec Sticker (`y = 255..307`, `mid_y = 281.0`) ---
            const float z3x = 96f;
            const float z3w = 184f;
            const float z3y = 255f;
            var z3 = Box(cartRig, "CartZone3Specs", z3x, z3y, z3w, 52f);

            if (isVan)
            {
                BuildCartridgeSpecRow(z3, 0f, z3w, "档案模组", "100% 塔科夫原版武装", hiCol, true);
                BuildCartridgeSpecRow(z3, 17f, z3w, "声学信道", "EFT 原生俄/英电台", C(226, 232, 240), true);
                BuildCartridgeSpecRow(z3, 34f, z3w, "主机校验", "● BYPASS · 硬直通", hiCol, false);
            }
            else if (isMimic)
            {
                var firstMimic = hl2DraftPool.Count > 0 ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null;
                string pVal = (target.AllowCustomPool && hl2DraftPool.Count > 1)
                    ? (hl2DraftPool.Count + ExiliumLanguage.Choice(" 人随机轮换池", " random Dolls"))
                    : (firstMimic != null ? (ExiliumLanguage.Display(firstMimic.Character.name) + " · " +
                        ExiliumLanguage.Clothing(firstMimic.Character.id + "/" + firstMimic.Skin.id, firstMimic.Skin.name)) : "待指派人形");
                BuildCartridgeSpecRow(z3, 0f, z3w, "投影素体", pVal, hiCol, true);
                BuildCartridgeSpecRow(z3, 17f, z3w, "分派策略", (target.AllowCustomPool && hl2DraftPool.Count > 1) ? "入局按个体随机" : "单人固定定装", C(226, 232, 240), true);
                BuildCartridgeSpecRow(z3, 34f, z3w, "主机校验", "✦ WRITE · 覆写就绪", hiCol, false);
            }
            else
            {
                BuildCartridgeSpecRow(z3, 0f, z3w, "档案模组", defChoices.Count > 1 ? (defChoices.Count + ExiliumLanguage.Choice(" 款少前原生素体", " GFL2 models")) : "独立高阶首领素体", hiCol, true);
                BuildCartridgeSpecRow(z3, 17f, z3w, "声学信道", defChoices.Count > 1 ? "班组特调滤波声纹" : "首领专属主频电台", C(226, 232, 240), true);
                BuildCartridgeSpecRow(z3, 34f, z3w, "主机校验", "● READ · 锁卡生效", hiCol, false);
            }
        }

        private void BuildWaferThumb(RectTransform parent, float x, float y, float w, float h, Texture2D tex, Color borderCol)
        {
            var box = Chamfer(parent, "WaferThumb", x, y, w, h,
                C(16, 21, 32, 242), C(8, 11, 18, 250), borderCol, 3f, 3f, 1f).rectTransform;
            var mask = Box(box, "M", 1f, 1f, w - 2f, h - 4f);
            mask.gameObject.AddComponent<RectMask2D>();
            if (tex != null)
                ContainRaw(mask, "Img", tex, 0f, 1f, w - 2f, h - 5f, Color.white, verticalAlign: 1f);
            // Gold IC contact teeth along bottom
            for (int k = 0; k < 5; k++)
                Image(box, "Pin_" + k, 4f + k * ((w - 8f) / 5f), h - 2.5f, 3f, 2f, new Color(0.90f, 0.76f, 0.48f, 0.85f));
        }

        private void BuildCartridgeSpecRow(RectTransform parent, float y, float w, string key, string val, Color valCol, bool line)
        {
            V5Label(parent, "K_" + key, key, 6f, y, 52f, 16f, 9, C(124, 141, 166), TextAnchor.MiddleLeft, true, minFitDelta: 1);
            V5Label(parent, "V_" + key, val, 58f, y, w - 64f, 16f, 9, valCol, TextAnchor.MiddleRight, true, minFitDelta: 2);
            if (line)
                Image(parent, "L_" + key, 6f, y + 16f, w - 12f, 1f, new Color(0.58f, 0.64f, 0.72f, 0.10f));
        }

        private void BuildClosedStandbyMainframeBay(RectTransform parent, float x, float y,
            EnemyAssignmentMode mode, WardrobeTarget target, List<WardrobeChoice> defChoices)
        {
            const float w = 173f;
            const float h = 334f;
            bool isVan = mode == EnemyAssignmentMode.Original;
            bool isMimic = mode == EnemyAssignmentMode.Custom;

            var bay = Box(parent, "MainframeClosed_" + mode, x, y, w, h);
            // EXACT 173×334 @2x (`346×668`) — 0.00% stretch!
            V5Raw(bay, "ClosedPlate2x", 0, 0, w, h, "mainframe_bay_closed", new Color(0.86f, 0.89f, 0.94f, 1f), true);

            string hostCode = isVan ? "HOST-02" : (isMimic ? "HOST-03" : "HOST-01");
            string title = isVan ? "封锁区原版旁路卡" : (isMimic ? "心智投影幻化卡" : "少前默认档案卡");
            string shortDesc = isVan
                ? "防尘舱门闭合\n原版旁路卡带待命"
                : (isMimic ? "防尘舱门闭合\n可烧录我方人形投影" : "防尘舱门闭合\n少前敌对卡带在槽待命");

            var firstMimic = hl2DraftPool.Count > 0 ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]) : null;
            string mimicDollNm = ExiliumLanguage.Display(firstMimic?.Character?.name ?? "战术人形");
            string parkedTag = isVan ? "BYP-02 // 旁路跳线" : (isMimic ? ("MIM-03 // " + mimicDollNm) : "ROM-01 // 在槽待命");
            string cueStr = isMimic ? "开舱烧录 ▸" : "开舱读卡 ▸";
            string footL = isVan ? "原版外观电台" : (isMimic ? (ExiliumLanguage.Choice("映射·", "As ") + mimicDollNm) : (defChoices.Count > 1 ? (defChoices.Count + ExiliumLanguage.Choice(" 款原生素体", " models")) : "首领原生素体"));
            string footR = isVan ? "VANILLA" : (isMimic ? "MIMICRY" : "NATIVE");

            // Upper Standby Label (`x: 11%..89%, y: 18.2%`)
            float ux = 19f;
            float uw = w - 38f;
            V5Label(bay, "HostCode", hostCode, ux, 60f, 68f, 16f, 9, C(124, 141, 166), TextAnchor.MiddleLeft, true, tech: true);
            V5Label(bay, "Stb", "STANDBY", ux + uw - 58f, 60f, 58f, 16f, 9, C(100, 116, 139), TextAnchor.MiddleRight, true, tech: true);
            V5Label(bay, "Title", title, ux, 80f, uw, 20f, 13, C(219, 228, 240), TextAnchor.MiddleLeft, true);
            V5Paragraph(bay, "Desc", shortDesc, ux, 104f, uw, 34f, 9, C(120, 136, 160), lineSpacing: 1.25f);

            // Middle Parked Cartridge Tag + Open Cue (`y = 46%..74%`)
            var tagBox = Chamfer(bay, "ParkedTag", 22f, 162f, w - 44f, 22f,
                C(15, 23, 36, 190), C(11, 17, 28, 210), C(148, 163, 184, 48), 2f, 2f, 1f).rectTransform;
            V5Label(tagBox, "Txt", parkedTag, 4f, 0f, w - 52f, 22f, 9, C(164, 180, 204), TextAnchor.MiddleCenter, true, minFitDelta: 2);

            Color cueCol = isVan ? C(125, 211, 252) : (isMimic ? C(252, 211, 77) : C(253, 164, 175));
            var openPill = Chamfer(bay, "OpenCue", 32f, 216f, w - 64f, 26f,
                C(18, 26, 40, 215), C(12, 18, 30, 235), new Color(cueCol.r, cueCol.g, cueCol.b, 0.42f), 3f, 3f, 1f).rectTransform;
            V5Label(openPill, "Txt", cueStr, 4f, 0f, w - 72f, 26f, 10, cueCol, TextAnchor.MiddleCenter, true);

            // Bottom Foot (`y = 85.5%`)
            V5Label(bay, "FootL", footL, 20f, 286f, 84f, 18f, 9, C(124, 141, 166), TextAnchor.MiddleLeft, true);
            V5Label(bay, "FootR", footR, w - 68f, 286f, 48f, 18f, 9, C(100, 116, 139), TextAnchor.MiddleRight, true, tech: true);

            var btn = HitButton(bay);
            btn.onClick.AddListener(() => SelectHl2ProtocolMode(mode, target));
        }

        private void SelectHl2ProtocolMode(EnemyAssignmentMode nextMode, WardrobeTarget target)
        {
            if (hl2DraftMode == nextMode)
            {
                if (nextMode == EnemyAssignmentMode.Custom)
                    OpenHl2MimicryDrawerOverlay(target);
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

        // --------------------- RIGHT `340px` STEPPED-DOWN FRAMELESS VOICEPRINT TELEMETRY RAIL ---------------------
        private void RebuildHostileL2VoiceRail(WardrobeTarget target)
        {
            if (hl2VoiceRailHost == null || target == null) return;
            Clear(hl2VoiceRailHost);
            hl2CassetteNodes.Clear();
            hl2CassetteScroll = null;
            hl2OscTrackText = null;
            hl2OscEq = null;

            const float w = 340f;
            const float h = 696f;

            // 1. Mode == Vanilla (`BYP-02`): Raw Radio Bypass Telemetry State
            if (hl2DraftMode == EnemyAssignmentMode.Original)
            {
                V5Label(hl2VoiceRailHost, "HdrL", "云端声纹鉴赏", 2f, 0f, 140f, 22f, 14, C(226, 232, 240), TextAnchor.MiddleLeft, true);
                V5Label(hl2VoiceRailHost, "HdrR", "RAW RADIO BYPASS", w - 150f, 0f, 148f, 22f, 10, C(125, 211, 252), TextAnchor.MiddleRight, true, tech: true);

                // EXACT 340×82 @2x `cloud_voice_oscilloscope` — 0.00% stretch!
                var osc = Box(hl2VoiceRailHost, "OscilloscopeBypass", 0f, 30f, w, 82f);
                V5Raw(osc, "OscBg", 0, 0, w, 82f, "cloud_voice_oscilloscope", Color.white);
                V5Label(osc, "Track", "封锁区原生电台透传中", 20f, 16f, w - 40f, 22f, 13, C(186, 230, 253), TextAnchor.MiddleLeft, true);
                V5Label(osc, "Chan", "当前信道：EFT 原版俄/英战术语音", 20f, 44f, w - 40f, 20f, 11, C(125, 211, 252), TextAnchor.MiddleLeft, true);

                var noteBox = Chamfer(hl2VoiceRailHost, "BypassDiagnostic", 0f, 128f, w, 176f,
                    C(8, 22, 36, 175), C(6, 16, 28, 205), C(56, 189, 248, 72), 6f, 6f, 1f).rectTransform;
                V5Label(noteBox, "Title", "○ 已挂起少前2敌方特调声纹库", 16f, 16f, w - 32f, 22f, 13, C(224, 242, 254), TextAnchor.MiddleLeft, true);
                V5Paragraph(noteBox, "P1", "当前主机舱处于【BYP-02 · 封锁区原版旁路卡】模式，战局内将 100% 还原塔科夫原生 AI 语音与无线电滤波，不介入少前心智音频覆写。",
                    16f, 46f, w - 32f, 72f, 11, C(148, 163, 184), lineSpacing: 1.35f);
                V5Label(noteBox, "P2", "切入 HOST-01 默认卡或 HOST-03 幻化卡即可试听云端声纹。",
                    16f, 132f, w - 32f, 24f, 10, C(125, 211, 252), TextAnchor.MiddleLeft, true);
                return;
            }

            // 2. Resolve Active Speaker Choice (either Default Slice or Custom Mimicry Doll)
            WardrobeChoice speakerChoice;
            bool speakerIsHostile;
            string channelName;
            if (hl2DraftMode == EnemyAssignmentMode.Custom && hl2DraftPool.Count > 0)
            {
                speakerChoice = plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0]);
                speakerIsHostile = false;
                channelName = HostileDisplayName(speakerChoice, target) + ExiliumLanguage.Choice(" · 幻化接管信道", " · Custom");
            }
            else
            {
                var defChoices = GetHostileDefaultSlices(target);
                speakerChoice = defChoices.Count > 0 ? defChoices[Mathf.Clamp(hl2SliceIdx, 0, defChoices.Count - 1)] : null;
                speakerIsHostile = true;
                channelName = speakerChoice?.Character != null
                    ? (HostileDisplayName(speakerChoice, target) + ExiliumLanguage.Choice(" · 战术滤波主频", " · Radio"))
                    : (ExiliumLanguage.Display(target.Name) + ExiliumLanguage.Choice(" · 战术滤波主频", " · Radio"));
            }

            var allItems = speakerChoice != null
                ? GetAuditionItemsForChoice(speakerChoice, hostileMode: speakerIsHostile, out _)
                : Array.Empty<AuditionPlayItem>();

            V5Label(hl2VoiceRailHost, "HdrL", "云端声纹鉴赏", 2f, 0f, 140f, 22f, 14, C(226, 232, 240), TextAnchor.MiddleLeft, true);
            V5Label(hl2VoiceRailHost, "HdrR", ExiliumLanguage.Choice("收录 " + allItems.Count + " 组声纹", "Clips: " + allItems.Count), w - 130f, 0f, 128f, 22f,
                11, new Color(0.58f, 0.64f, 0.72f, 0.78f), TextAnchor.MiddleRight, true, tech: true);

            // Oscilloscope Monitor Pod (`340 × 82` EXACT @2x `cloud_voice_oscilloscope` — 0.00% stretch!)
            var oscPod = Box(hl2VoiceRailHost, "OscilloscopePod", 0f, 30f, w, 82f);
            V5Raw(oscPod, "OscBg", 0, 0, w, 82f, "cloud_voice_oscilloscope", Color.white);

            hl2OscTrackText = V5Label(oscPod, "TrackName", "点击下方声纹条目解码试听", 18f, 14f, w - 108f, 24f,
                13, C(248, 250, 252), TextAnchor.MiddleLeft, true);

            hl2OscEq = Box(oscPod, "OscEq", w - 84f, 18f, 18f, 16f).gameObject.AddComponent<Gfl2AnimatedEqGraphic>();
            hl2OscEq.color = C(251, 113, 133);
            hl2OscEq.raycastTarget = false;
            hl2OscEq.Playing = false;

            var visibleHl2Cats = new List<(string Key, string Name)>(8);
            string[] shortLabels = ExiliumLanguage.Active
                ? new[] { "All", "Orders", "Fight", "Loot", "Hurt", "Aid", "Bond", speakerIsHostile ? "Clash" : "Team" }
                : null;
            for (int i = 0; i < Hl2VoiceCategories.Length; i++)
            {
                var hc = Hl2VoiceCategories[i];
                if (hc.Key == "all" || allItems.Any(it => it.Category == hc.Key))
                {
                    string cname = (hc.Key == "squad" && !speakerIsHostile) ? "协同" : hc.Name;
                    visibleHl2Cats.Add((hc.Key, shortLabels != null && i < shortLabels.Length ? shortLabels[i] : cname));
                }
            }
            if (visibleHl2Cats.All(c => c.Key != hl2VoiceCat))
                hl2VoiceCat = "all";

            var rndBtnBox = Chamfer(oscPod, "RndBtn", w - 58f, 15f, 42f, 22f,
                C(30, 41, 59, 180), C(15, 23, 42, 210), C(251, 113, 133, 110), 3f, 3f, 1f, null, true).rectTransform;
            V5Label(rndBtnBox, "Txt", "随机", 0f, 0f, 42f, 22f, 10, C(253, 164, 175), TextAnchor.MiddleCenter, true);
            var rndBtn = Button(rndBtnBox, C(244, 63, 94, 80), false);
            rndBtn.onClick.AddListener(() =>
            {
                var scope = hl2VoiceCat == "all"
                    ? allItems
                    : (IReadOnlyList<AuditionPlayItem>)allItems.Where(it => it.Category == hl2VoiceCat).ToList();
                var ready = scope.Where(it => it.AudioReady).ToList();
                var pool = ready.Count > 0 ? ready : scope.ToList();
                if (pool.Count > 0)
                    ToggleAuditionItemPlayback(pool[UnityEngine.Random.Range(0, pool.Count)]);
            });

            V5Label(oscPod, "ChanLine", ExiliumLanguage.Choice("声纹信道：", "Voice: ") + channelName, 18f, 45f, w - 36f, 20f, 11, C(253, 164, 175), TextAnchor.MiddleLeft, true);

            // Frameless Dynamic Category Bar (`y = 124`)
            var catBar = Box(hl2VoiceRailHost, "Hl2VCatBar", 0f, 124f, w, 28f);
            Image(catBar, "Rule", 0f, 27f, w, 1f, new Color(0.58f, 0.64f, 0.72f, 0.16f));

            float cSlotW = w / Mathf.Max(1, visibleHl2Cats.Count);
            for (int i = 0; i < visibleHl2Cats.Count; i++)
            {
                var cat = visibleHl2Cats[i];
                bool act = hl2VoiceCat == cat.Key;
                var cBox = Box(catBar, "Cat_" + cat.Key, i * cSlotW, 0f, cSlotW, 28f);
                V5Label(cBox, "Lbl", cat.Name, 0f, 0f, cSlotW, 25f, 12,
                    act ? C(254, 226, 226) : C(124, 141, 166), TextAnchor.MiddleCenter, act);
                if (act)
                    Image(cBox, "Line", 6f, 26f, cSlotW - 12f, 2f, C(244, 63, 94));
                var cBtn = HitButton(cBox);
                string capKey = cat.Key;
                cBtn.onClick.AddListener(() =>
                {
                    if (hl2VoiceCat == capKey) return;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
                    hl2VoiceCat = capKey;
                    RebuildHostileL2VoiceRail(target);
                });
            }

            // Single-Column Smoked-Quartz Voice List (`y = 158`, height `h - 188`)
            Chamfer(hl2VoiceRailHost, "Hl2VoiceWell", 0f, 156f, w, h - 184f,
                C(8, 12, 20, 178), C(6, 9, 15, 198), C(148, 163, 184, 30), 4f, 4f, 1f);
            hl2CassetteScroll = new LockerList(hl2VoiceRailHost, "Hl2FramelessVoiceScroll", 4f, 158f, w - 4f, h - 188f);
            RebuildHostileL2VoiceListOnly(allItems);

            // Footer
            V5Label(hl2VoiceRailHost, "FootL", "OPUS 48kHz // 战地无线电滤波", 2f, h - 22f, 196f, 20f,
                10, new Color(0.58f, 0.64f, 0.72f, 0.56f), TextAnchor.MiddleLeft, true, tech: true);
            var stopBox = Box(hl2VoiceRailHost, "StopBtn", w - 74f, h - 22f, 72f, 20f);
            V5Label(stopBox, "Txt", "■ 停止试听", 0f, 0f, 72f, 20f, 10, C(253, 164, 175, 200), TextAnchor.MiddleRight, true);
            var stopBtn = HitButton(stopBox);
            stopBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                StopVoiceAudition();
                SyncHl2CassettesPlayingVisuals();
            });
        }

        private void RebuildHostileL2VoiceListOnly(IReadOnlyList<AuditionPlayItem> allItems)
        {
            if (hl2CassetteScroll?.Content == null) return;
            Clear(hl2CassetteScroll.Content);
            hl2CassetteNodes.Clear();

            var filtered = hl2VoiceCat == "all"
                ? allItems.ToList()
                : allItems.Where(it => it.Category == hl2VoiceCat).ToList();

            const float rowW = 328f;
            const float rowH = 38f;

            for (int i = 0; i < filtered.Count; i++)
            {
                var item = filtered[i];
                float ry = i * rowH;
                string codeStr = i < 99 ? ("#" + (i + 1).ToString("00")) : (i + 1).ToString("000");

                var row = Box(hl2CassetteScroll.Content, "Hl2VRow_" + i, 0f, ry, rowW, rowH);
                var hit = row.gameObject.AddComponent<Image>();
                hit.color = new Color(1f, 1f, 1f, 0.002f);
                hit.raycastTarget = true;

                var actWash = Image(row, "Wash", 0f, 1f, rowW, rowH - 2f, Color.clear);
                var leftBar = Image(row, "Bar", 0f, 8f, 3f, rowH - 16f, Color.clear);
                Image(row, "Hairline", 0f, rowH - 1f, rowW, 1f, new Color(0.58f, 0.64f, 0.72f, 0.10f));

                var numTxt = V5Label(row, "Num", codeStr, 8f, 0f, 28f, rowH, 11,
                    new Color(0.58f, 0.64f, 0.72f, 0.50f), TextAnchor.MiddleLeft, true, tech: true);
                var badgeTxt = V5Label(row, "Badge", item.Badge, 40f, 0f, 88f, rowH, 12,
                    C(214, 224, 238), TextAnchor.MiddleLeft, true);
                var descTxt = V5Label(row, "Desc", item.AudioReady ? item.Title : (item.Title + ExiliumLanguage.Choice("·待配音", " · Text only")), 130f, 0f, rowW - 162f, rowH,
                    10, C(116, 132, 156), TextAnchor.MiddleRight);
                var cueTxt = V5Label(row, "Cue", "▷", rowW - 28f, 0f, 24f, rowH, 11,
                    new Color(0.58f, 0.64f, 0.72f, 0.48f), TextAnchor.MiddleRight, true);

                hl2CassetteNodes.Add(new Hl2CassetteRuntime
                {
                    ItemId = item.Id,
                    ActiveWash = actWash,
                    LeftBar = leftBar,
                    NumText = numTxt,
                    BadgeText = badgeTxt,
                    DescText = descTxt,
                    CueText = cueTxt
                });

                var btn = Button(row, new Color(0.96f, 0.25f, 0.37f, 0.08f), false);
                var capItem = item;
                btn.onClick.AddListener(() => ToggleAuditionItemPlayback(capItem));
            }

            hl2CassetteScroll.SetHeight(filtered.Count * rowH + 6f);
            SyncHl2CassettesPlayingVisuals();
        }

        private void SyncHl2CassettesPlayingVisuals()
        {
            bool anyPlaying = false;
            for (int i = 0; i < hl2CassetteNodes.Count; i++)
            {
                var c = hl2CassetteNodes[i];
                bool playing = IsAuditionItemCurrentlyPlaying(c.ItemId);
                if (playing) anyPlaying = true;

                if (c.ActiveWash != null) c.ActiveWash.color = playing ? new Color(0.96f, 0.25f, 0.37f, 0.14f) : Color.clear;
                if (c.LeftBar != null) c.LeftBar.color = playing ? C(244, 63, 94) : Color.clear;
                if (c.NumText != null) c.NumText.color = playing ? C(253, 164, 175) : new Color(0.58f, 0.64f, 0.72f, 0.50f);
                if (c.BadgeText != null) c.BadgeText.color = playing ? C(255, 241, 242) : C(214, 224, 238);
                if (c.DescText != null) c.DescText.color = playing ? C(253, 164, 175) : C(116, 132, 156);
                if (c.CueText != null)
                {
                    c.CueText.text = playing ? "▮▮" : "▷";
                    c.CueText.color = playing ? C(251, 113, 133) : new Color(0.58f, 0.64f, 0.72f, 0.48f);
                }
            }

            if (hl2OscEq != null)
                hl2OscEq.Playing = anyPlaying;
            if (hl2OscTrackText != null)
            {
                hl2OscTrackText.text = anyPlaying && !string.IsNullOrEmpty(auditionCurrentTitle)
                    ? auditionCurrentTitle
                    : ExiliumLanguage.Display("点击下方声纹条目解码试听");
            }
        }

        // --------------------- SLIDE-OVER SMOKED-QUARTZ NEURAL MIMICRY MATRIX OVERLAY ---------------------
        private void OpenHl2MimicryDrawerOverlay(WardrobeTarget target)
        {
            PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.74f);
            StopVoiceAudition();
            hl2DraftMode = EnemyAssignmentMode.Custom;
            hl2JustSaved = false;
            hl2MimicOverlayOpen = true;
            ResetDollSearch();
            SyncHostileL2StagePreview(target);
            if (hl2MimicOverlayRoot != null)
            {
                RebuildHl2MimicryOverlayContent(target, keepScroll: false);
                hl2MimicOverlayRoot.gameObject.SetActive(true);
            }
            RefreshTopGantryState();
        }

        private void RebuildHl2MimicryOverlayContent(WardrobeTarget target, bool keepScroll)
        {
            if (hl2MimicOverlayRoot == null || target == null) return;
            float prevY = (keepScroll && mimicryAvatarScroll?.Content != null) ? mimicryAvatarScroll.Content.anchoredPosition.y : 0f;
            Clear(hl2MimicOverlayRoot);

            float w = hl2MimicOverlayRoot.rect.width;  // 1180
            float h = hl2MimicOverlayRoot.rect.height; // 780

            var panel = Chamfer(hl2MimicOverlayRoot, "MimicryQuartzGlass", 0, 0, w, h,
                C(14, 16, 24, 250), C(9, 11, 17, 253), C(251, 191, 36, 175), 10f, 8f, 1.5f, Gold, true).rectTransform;

            V5Label(panel, "Title", ExiliumLanguage.Choice("✦ 心智投影幻化烧录矩阵 // 指派【" + target.Name + "】映射素体", "✦ Assign Doll to " + ExiliumLanguage.Display(target.Name)),
                18f, 12f, 456f, 30f, 14, C(254, 243, 199), TextAnchor.MiddleLeft, true);

            if (target.AllowCustomPool)
            {
                string mCap = hl2MimicMultiMode
                    ? ExiliumLanguage.Choice("多人随机池 (" + hl2DraftPool.Count + " 人) · 点击切单人", "Random pool (" + hl2DraftPool.Count + ") · Use one")
                    : "单人固定定装 · 点击切多人随机池";
                ActionButton(panel, mCap, 480f, 11f, 248f, 32f, () =>
                {
                    PlayUiSfx(ElmoSfx.PickerTick, 0.66f);
                    hl2MimicMultiMode = !hl2MimicMultiMode;
                    if (!hl2MimicMultiMode && hl2DraftPool.Count > 1)
                        hl2DraftPool = new List<string> { hl2DraftPool[0] };
                    hl2JustSaved = false;
                    RefreshTopGantryState();
                    RebuildHl2MimicryOverlayContent(target, keepScroll: true);
                }, hl2MimicMultiMode, LockerGlyph.Sync, dangerAccent: false);
            }
            else
            {
                V5Label(panel, "SoloTag", "独立首领个体 · 单人形定装映射", 480f, 12f, 240f, 30f, 11, C(252, 211, 77), TextAnchor.MiddleLeft, true);
            }

            var doneBtn = Chamfer(panel, "DoneBtn", w - 208f, 11f, 190f, 32f,
                C(217, 119, 6), C(146, 64, 14), C(253, 224, 71), 6f, 4f, 1.2f, null, true).rectTransform;
            var dBtn = Button(doneBtn, Gold, true);
            var dLbl = V5Label(doneBtn, "Txt", "✓ 锁定卡带返回覆写主机", 6f, 0, 178f, 32f, 11, C(255, 251, 235), TextAnchor.MiddleCenter, true);
            AddCrispShadow(dLbl, Color.black);
            dBtn.onClick.AddListener(CloseHostileMimicryOverlay);

            Image(panel, "HdrRule", 14f, 54f, w - 28f, 1f, new Color(0.98f, 0.75f, 0.14f, 0.24f));

            var dolls = plugin.Catalog.PlayableCharacters
                .Where(c => c != null && !c.selfOnly && c.skins != null && c.skins.Length > 0)
                .ToList();
            if (dolls.Count == 0) return;

            var focusChar = dolls.FirstOrDefault(c => c.id == hl2MimicFocusCharId)
                ?? (hl2DraftPool.Count > 0 ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[0])?.Character : null)
                ?? dolls[0];
            hl2MimicFocusCharId = focusChar.id;

            string activePoolChoiceId = hl2DraftPool.FirstOrDefault(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character == focusChar);
            var focusChoice = (!string.IsNullOrEmpty(activePoolChoiceId) ? plugin.Catalog.FindNonSelfPlayable(activePoolChoiceId) : null)
                ?? FirstVariantChoice(focusChar, focusChar.skins[0]);
            if (focusChoice != null)
            {
                string coerced = plugin.Assignments.CoerceEnemyMaskedVariant(focusChoice.Id);
                focusChoice = plugin.Catalog.FindNonSelfPlayable(coerced) ?? focusChoice;
            }

            float bodyY = 64f;
            float bodyH = h - bodyY - 14f;
            const float leftW = 276f;

            var leftCol = Chamfer(panel, "MimicLeftFocus", 14f, bodyY, leftW, bodyH,
                C(16, 20, 30), C(10, 13, 20), C(251, 191, 36, 76), 7f, 5f, 1f).rectTransform;
            BuildHl2MimicLeftInspector(leftCol, leftW, bodyH, target, focusChar, focusChoice);

            float rightX = 14f + leftW + 12f;
            float rightW = w - rightX - 14f;
            mimicryAvatarScroll = new LockerList(panel, "MimicDollMatrixScroll", rightX, bodyY, rightW, bodyH);
            // Keep the search field and left inspector alive while the grid changes.
            BuildDollSearch(panel, 740f, 11f, w - 960f, () =>
            {
                Clear(mimicryAvatarScroll.Content);
                BuildHl2MimicryGrid(target, focusChar, dolls, rightW, false, 0f);
            }, () =>
            {
                var found = dolls.Where(DollMatchesSearch).Take(2).ToList();
                if (found.Count != 1 || found[0] == focusChar) return;
                // A search should never toggle the entry in a random pool.
                hl2MimicFocusCharId = found[0].id;
                RebuildHl2MimicryOverlayContent(target, keepScroll: true);
            });
            BuildHl2MimicryGrid(target, focusChar, dolls, rightW, keepScroll, prevY);
        }

        private void BuildHl2MimicryGrid(WardrobeTarget target, WardrobeCharacter focusChar,
            List<WardrobeCharacter> dolls, float rightW, bool keepScroll, float prevY)
        {
            float gw = rightW - 12f;
            if (dollSearchQuery.Length != 0)
            {
                dolls = dolls.Where(DollMatchesSearch).ToList();
                if (dolls.Count == 0) DrawDollSearchEmpty(mimicryAvatarScroll, gw);
            }
            const int cols = 6;
            const float gap = 8f;
            float cardW = Mathf.Floor((gw - gap * (cols - 1)) / cols);
            float cardH = cardW + 26f;

            for (int i = 0; i < dolls.Count; i++)
            {
                var role = dolls[i];
                int r = i / cols, c = i % cols;
                float cx = c * (cardW + gap);
                float cy = 2f + r * (cardH + gap);

                int poolIdx = hl2DraftPool.FindIndex(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character == role);
                bool picked = poolIdx >= 0;
                bool isFocus = role == focusChar;
                var entryChoice = picked ? plugin.Catalog.FindNonSelfPlayable(hl2DraftPool[poolIdx]) : null;
                var skin = entryChoice?.Skin ?? role.skins[0];

                Color bd = isFocus ? C(252, 211, 77) : (picked ? C(245, 158, 11) : C(148, 163, 184, 38));
                var tile = Chamfer(mimicryAvatarScroll.Content, "MimicDoll_" + role.id, cx, cy, cardW, cardH,
                    C(18, 22, 32), C(11, 14, 22), bd, 6f, 4f, (picked || isFocus) ? 1.6f : 1f,
                    (picked || isFocus) ? (Color?)Gold : null, true).rectTransform;
                var btn = Button(tile, Row, picked);

                float avSz = cardW - 4f;
                var mask = Box(tile, "Mask", 2f, 2f, avSz, avSz);
                mask.gameObject.AddComponent<RectMask2D>();
                var ht = HeadTexture(role, skin);
                if (ht != null)
                {
                    var raw = Box(mask, "Img", 0, 0, avSz, avSz).gameObject.AddComponent<RawImage>();
                    raw.raycastTarget = false;
                    FitPortrait(raw, ht, 0.72f);
                }

                if (picked)
                {
                    string bTxt = hl2MimicMultiMode ? ("#" + (poolIdx + 1).ToString("00")) : "已烧录";
                    Pill(tile, bTxt, 5f, 5f, hl2MimicMultiMode ? 34f : 44f, 17f, C(180, 83, 9), C(255, 251, 235), C(253, 224, 71));
                }

                var foot = Box(tile, "Foot", 2f, avSz + 2f, avSz, 22f);
                Image(foot, "Bg", 0, 0, avSz, 22f, picked ? C(146, 64, 14) : C(14, 18, 26));
                V5Label(foot, "Nm", role.name, 2f, 0, avSz - 4f, 22f, 11, Ink, TextAnchor.MiddleCenter, true);

                var capRole = role;
                btn.onClick.AddListener(() => PickHl2MimicDoll(capRole, target));
            }

            int rows = Mathf.CeilToInt((float)dolls.Count / cols);
            float totalH = rows * (cardH + gap) + 10f;
            mimicryAvatarScroll.SetHeight(totalH);
            if (keepScroll)
                mimicryAvatarScroll.Content.anchoredPosition = new Vector2(0, Mathf.Clamp(prevY, 0, Mathf.Max(0, totalH - mimicryAvatarScroll.Height)));
            else
                mimicryAvatarScroll.Top();
        }

        private void BuildHl2MimicLeftInspector(RectTransform leftCol, float w, float h, WardrobeTarget target, WardrobeCharacter focusChar, WardrobeChoice focusChoice)
        {
            V5Label(leftCol, "FocusHdr", ExiliumLanguage.Choice("当前聚焦：", "Selected: ") + ExiliumLanguage.Display(focusChar.name), 12f, 10f, w - 24f, 22f, 13, C(254, 243, 199), TextAnchor.MiddleLeft, true);

            var artMask = Box(leftCol, "TallPreview", 12f, 36f, w - 24f, 224f);
            artMask.gameObject.AddComponent<RectMask2D>();
            Image(artMask, "Well", 0, 0, w - 24f, 224f, C(8, 11, 16));
            if (focusChoice != null)
            {
                var raw = UniformStandeeRaw(artMask, "Img", focusChoice, w - 24f, 224f, Color.white, desiredTallH: 262f, desiredTopY: 6f);
                if (raw == null)
                {
                    var fb = HeadTexture(focusChar, focusChoice.Skin);
                    if (fb != null)
                        ContainRaw(artMask, "Img", fb, 0f, 4f, w - 24f, 220f, Color.white, verticalAlign: 1f);
                }
            }

            var scroll = new LockerList(leftCol, "MimicSkinPartScroll", 10f, 268f, w - 16f, h - 278f);
            float sw = w - 28f;
            float cy = 2f;

            V5Label(scroll.Content, "SkHdr", "作战衣装选择", 2f, cy, sw, 20f, 11, C(252, 211, 77), TextAnchor.MiddleLeft, true);
            cy += 22f;

            for (int i = 0; i < focusChar.skins.Length; i++)
            {
                var sk = focusChar.skins[i];
                bool sel = focusChoice != null && focusChoice.Skin == sk;
                var row = Chamfer(scroll.Content, "Sk_" + sk.id, 0, cy, sw, 32f,
                    sel ? C(146, 64, 14) : C(18, 23, 34),
                    sel ? C(110, 48, 10) : C(12, 16, 24),
                    sel ? Gold : Border, 5f, 4f, sel ? 1.3f : 1f, null, true).rectTransform;
                var btn = Button(row, sel ? Gold : Row, sel);
                V5Label(row, "Nm", ExiliumLanguage.Clothing(focusChar.id + "/" + sk.id, sk.name), 10f, 0, sw - 74f, 32f, 12, Ink, TextAnchor.MiddleLeft, true);
                V5Label(row, "St", sel ? "● 当前" : "选用", sw - 64f, 0, 54f, 32f, 10, sel ? C(254, 243, 199) : Muted, TextAnchor.MiddleRight, true);

                var capSkin = sk;
                btn.onClick.AddListener(() =>
                {
                    var next = FirstVariantChoice(focusChar, capSkin);
                    if (next != null) ApplyHl2MimicFocusChoice(next, target);
                });
                cy += 36f;
            }

            bool lockBossMask = focusChoice?.Skin != null && focusChoice.Skin.id == "base" &&
                (focusChar.id == "gfl2.alva.cn29186" || focusChar.id == "gfl2.voymastina.cn29186");
            if (lockBossMask)
            {
                cy += 6f;
                V5Label(scroll.Content, "MaskLock", "敌方编成固定佩戴战术面罩", 2f, cy, sw, 22f, 10, C(252, 211, 77), TextAnchor.MiddleLeft, true);
                cy += 26f;
            }
            else if (focusChoice?.Skin?.groups != null && focusChoice.Skin.groups.Length > 0)
            {
                cy += 6f;
                V5Label(scroll.Content, "PtHdr", "战术配饰精细拆装", 2f, cy, sw, 20f, 11, C(252, 211, 77), TextAnchor.MiddleLeft, true);
                cy += 22f;

                var activeSkin = focusChoice.Skin;
                for (int g = 0; g < activeSkin.groups.Length; g++)
                {
                    int gIdx = g;
                    var grp = activeSkin.groups[gIdx];
                    if (grp?.options == null || grp.options.Length == 0) continue;
                    int curOpt = (focusChoice.Variant?.parts != null && gIdx < focusChoice.Variant.parts.Length)
                        ? focusChoice.Variant.parts[gIdx] : 0;

                    V5Label(scroll.Content, "G_" + gIdx, grp.name, 2f, cy, sw, 18f, 10, Muted, TextAnchor.MiddleLeft, true);
                    cy += 20f;

                    float gx = 0f;
                    for (int o = 0; o < grp.options.Length; o++)
                    {
                        int oIdx = o;
                        var opt = grp.options[oIdx];
                        bool act = curOpt == oIdx;
                        float ow = Mathf.Floor((sw - 6f) * 0.5f);
                        if (gx + ow > sw + 1f) { gx = 0f; cy += 30f; }

                        var chip = Chamfer(scroll.Content, "O_" + gIdx + "_" + oIdx, gx, cy, ow, 26f,
                            act ? C(180, 83, 9) : C(18, 23, 34),
                            act ? C(120, 53, 15) : C(12, 16, 24),
                            act ? Gold : Border, 4f, 3f, 1f, null, true).rectTransform;
                        var cBtn = Button(chip, act ? Gold : Row, act);
                        V5Label(chip, "T", ExiliumLanguage.Clothing(focusChar.id + "/" + activeSkin.id + "/" + opt.id, opt.name), 4f, 0, ow - 8f, 26f, 10, Ink, TextAnchor.MiddleCenter, true);

                        var nextVar = FindMatchingVariant(activeSkin, focusChoice.Variant, gIdx, oIdx);
                        cBtn.onClick.AddListener(() =>
                        {
                            if (nextVar == null) return;
                            var nc = plugin.Catalog.Find(focusChar.id + "." + activeSkin.id + "." + nextVar.id);
                            if (nc != null) ApplyHl2MimicFocusChoice(nc, target);
                        });
                        gx += ow + 6f;
                    }
                    cy += 32f;
                }
            }

            scroll.SetHeight(cy + 8f);
        }

        private void PickHl2MimicDoll(WardrobeCharacter ch, WardrobeTarget target)
        {
            if (ch == null || target == null) return;
            PlayUiSfx(ElmoSfx.PickerTick, 0.70f);
            hl2MimicFocusCharId = ch.id;
            var first = FirstVariantChoice(ch, ch.skins[0]);
            if (first == null) return;
            string coerced = plugin.Assignments.CoerceEnemyMaskedVariant(first.Id);

            if (target.AllowCustomPool && hl2MimicMultiMode)
            {
                int idx = hl2DraftPool.FindIndex(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character == ch);
                if (idx >= 0 && hl2DraftPool.Count > 1)
                    hl2DraftPool.RemoveAt(idx);
                else if (idx < 0)
                    hl2DraftPool.Add(coerced);
            }
            else
            {
                hl2DraftPool = new List<string> { coerced };
            }

            hl2JustSaved = false;
            SyncHostileL2StagePreview(target);
            RefreshTopGantryState();
            RebuildHl2MimicryOverlayContent(target, keepScroll: true);
        }

        private void ApplyHl2MimicFocusChoice(WardrobeChoice nextChoice, WardrobeTarget target)
        {
            if (nextChoice == null || target == null) return;
            PlayUiSfx(ElmoSfx.AccSilkSnap, 0.72f);
            string coerced = plugin.Assignments.CoerceEnemyMaskedVariant(nextChoice.Id);
            int idx = hl2DraftPool.FindIndex(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character == nextChoice.Character);
            if (idx >= 0)
                hl2DraftPool[idx] = coerced;
            else if (target.AllowCustomPool && hl2MimicMultiMode)
                hl2DraftPool.Add(coerced);
            else
                hl2DraftPool = new List<string> { coerced };

            hl2JustSaved = false;
            SyncHostileL2StagePreview(target);
            RefreshTopGantryState();
            RebuildHl2MimicryOverlayContent(target, keepScroll: true);
        }

        // --------------------- 60FPS HOSTILE CLOUD MANIFOLD & CARTRIDGE PLUG-IN TICKER ---------------------
        private void TickHostileCloudAnimations(float dt)
        {
            // 1. Screen 6 Staggered Hot-Swap Cartridge Manifold Smooth Pop-Up & Glide (zero writes once converged!)
            if (screenState == RefitScreen.L1_Hostile && hostileBlades.Count > 0)
            {
                int catIdx = Mathf.Clamp(selectedEnemyCategory, 0, WardrobeAssignments.EnemyCategories.Length - 1);
                for (int i = 0; i < hostileBlades.Count; i++)
                {
                    var b = hostileBlades[i];
                    if (b.Root == null) continue;
                    bool act = b.CategoryIndex == catIdx;
                    float wantY = act ? 4f : (b.Hovered ? b.BaseStaggerY - 4f : b.BaseStaggerY);
                    if (Mathf.Abs(b.CurX - b.TargetX) > 0.04f || Mathf.Abs(b.CurY - wantY) > 0.04f)
                    {
                        b.CurX = Mathf.MoveTowards(Mathf.Lerp(b.CurX, b.TargetX, Mathf.Clamp01(dt * 14f)), b.TargetX, 0.03f);
                        b.CurY = Mathf.MoveTowards(Mathf.Lerp(b.CurY, wantY, Mathf.Clamp01(dt * 14f)), wantY, 0.03f);
                        b.Root.anchoredPosition = new Vector2(b.CurX, -b.CurY);
                    }
                }
            }

            // 2. Screen 7 Plug-In Data Cartridge Insertion Drop (`-18px -> 0px` + Reader Optical Lock Flash!)
            if (screenState == RefitScreen.L2_EnemyVoice && hl2CartInsertElapsed < 0.36f)
            {
                hl2CartInsertElapsed += dt;
                float u = Mathf.Clamp01(hl2CartInsertElapsed / 0.28f);
                float ease = ElmoMotion.EaseSnapOut(u);
                if (hl2ActiveCartridgeRig != null)
                {
                    float dropY = Mathf.Lerp(-18f, 0f, ease);
                    hl2ActiveCartridgeRig.anchoredPosition = new Vector2(0f, -dropY);
                }
                if (hl2ActiveReaderFlash != null)
                {
                    float fu = Mathf.Clamp01((hl2CartInsertElapsed - 0.08f) / 0.26f);
                    float a = Mathf.Sin(fu * Mathf.PI) * 0.85f;
                    hl2ActiveReaderFlash.color = new Color(hl2ActiveReaderFlashColor.r, hl2ActiveReaderFlashColor.g, hl2ActiveReaderFlashColor.b, a);
                }
            }
        }
    }
}
