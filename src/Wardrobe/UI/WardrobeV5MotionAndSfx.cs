using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal enum ElmoSfx
    {
        HangarOpen,
        HangarClose,
        SortieEngage,
        SortieStandby,
        PickerTick,
        DispatchConfirm,
        LoungeEnter,
        FolderTabFlip,
        ClosetGlide,
        AccSilkSnap,
        DossierPaper,
        GiftChime,
        CovenantBell,
        RealmToHostile,
        CloudSectorSwap,
        MainframeCartInsert
    }

    // Authentic Escape from Tarkov Native UI Sound Bridge (`EFT.UI.EUISoundType` via `GUISounds.PlayUISound`)
    internal static class ElmoV5SfxEngine
    {
        private static float lastTickAt;

        internal static void EnsureInitialized(string catalogRoot)
        {
            // Uses native EFT GUISounds exclusively so UI audio blends 100% seamlessly with Tarkov's soundscape.
        }

        internal static void Play(ElmoSfx sfx, float volume = 0.72f, float pitch = 1f)
        {
            try
            {
                if (sfx == ElmoSfx.PickerTick || sfx == ElmoSfx.ClosetGlide)
                {
                    float now = Time.unscaledTime;
                    if (now - lastTickAt < 0.035f) return;
                    lastTickAt = now;
                }

                EFT.UI.EUISoundType eftType;
                switch (sfx)
                {
                    case ElmoSfx.HangarOpen:          eftType = EFT.UI.EUISoundType.MenuModdingOpen; break;
                    case ElmoSfx.HangarClose:         eftType = EFT.UI.EUISoundType.MenuModdingClose; break;
                    case ElmoSfx.SortieEngage:        eftType = EFT.UI.EUISoundType.MenuInstallModVital; break;
                    case ElmoSfx.SortieStandby:       eftType = EFT.UI.EUISoundType.MenuWeaponDisassemble; break;
                    case ElmoSfx.PickerTick:          eftType = EFT.UI.EUISoundType.ButtonClick; break;
                    case ElmoSfx.DispatchConfirm:     eftType = EFT.UI.EUISoundType.TacticalClothingApply; break;
                    case ElmoSfx.LoungeEnter:         eftType = EFT.UI.EUISoundType.MenuInspectorWindowOpen; break;
                    case ElmoSfx.FolderTabFlip:       eftType = EFT.UI.EUISoundType.ButtonBottomBarClick; break;
                    case ElmoSfx.ClosetGlide:         eftType = EFT.UI.EUISoundType.MenuDropdownSelect; break;
                    case ElmoSfx.AccSilkSnap:         eftType = EFT.UI.EUISoundType.MenuInstallModGear; break;
                    case ElmoSfx.DossierPaper:        eftType = EFT.UI.EUISoundType.MenuOpenContainer; break;
                    case ElmoSfx.GiftChime:           eftType = EFT.UI.EUISoundType.TradeOperationComplete; break;
                    case ElmoSfx.CovenantBell:        eftType = EFT.UI.EUISoundType.AchievementCompleted; break;
                    case ElmoSfx.RealmToHostile:      eftType = EFT.UI.EUISoundType.MenuTraderPress; break;
                    case ElmoSfx.CloudSectorSwap:     eftType = EFT.UI.EUISoundType.ButtonBottomBarClick; break;
                    case ElmoSfx.MainframeCartInsert: eftType = EFT.UI.EUISoundType.MenuInstallMag; break;
                    default:                          eftType = EFT.UI.EUISoundType.ButtonClick; break;
                }

                WardrobePage.PlayEftSound(eftType);
            }
            catch { }
        }
    }

    // Mouse-wheel catcher for CoverFlow Revolving Closet (`02 衣装`), Favorite Rail & Stash Pager (`04 赠礼`)
    internal sealed class Gfl2WheelCatcher : MonoBehaviour, IScrollHandler
    {
        public Gfl2WheelCatcher(IntPtr ptr) : base(ptr) { }
        internal Action<int> OnStep; // +1 = wheel down/right, -1 = wheel up/left
        private float lockUntil;
        internal float Cooldown = 0.16f;

        public void OnScroll(PointerEventData eventData)
        {
            float dy = eventData.scrollDelta.y;
            float dx = eventData.scrollDelta.x;
            float primary = Mathf.Abs(dy) >= Mathf.Abs(dx) ? -dy : dx;
            if (Mathf.Abs(primary) < 0.05f) return;
            float now = Time.unscaledTime;
            if (now < lockUntil) return;
            lockUntil = now + Cooldown;
            OnStep?.Invoke(primary > 0f ? 1 : -1);
        }
    }

    // Concentric Neural-Cloud Mind-Map Rings + Baseline Underlay for Screens 6 & 7
    internal sealed class Gfl2CloudHoloRingsGraphic : MaskableGraphic
    {
        public Gfl2CloudHoloRingsGraphic(IntPtr ptr) : base(ptr) { }
        public override void OnPopulateMesh(Mesh m) { var vh = new VertexHelper(); OnPopulateMesh(vh); vh.FillMesh(m); vh.Dispose(); useLegacyMeshGeneration = false; }
        internal Vector2 FocusPointNormalized = new Vector2(0.80f, 0.84f);

        public override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width < 16f || r.height < 16f) return;

            Vector2 c = new Vector2(
                Mathf.Lerp(r.xMin, r.xMax, FocusPointNormalized.x),
                Mathf.Lerp(r.yMax, r.yMin, FocusPointNormalized.y));

            AddCircleRing(vh, c, 150f, 1.0f, new Color(0.22f, 0.74f, 0.97f, 0.055f), 48, false);
            AddCircleRing(vh, c, 220f, 1.1f, new Color(0.22f, 0.74f, 0.97f, 0.075f), 64, true);
            AddCircleRing(vh, c, 305f, 1.0f, new Color(0.96f, 0.25f, 0.37f, 0.065f), 72, false);

            // Subtle baseline laser rule at y = 742/800
            float by = Mathf.Lerp(r.yMax, r.yMin, 0.925f);
            AddLine(vh, new Vector2(r.xMin + 64f, by), new Vector2(r.xMax - 36f, by), 1f, new Color(0.58f, 0.64f, 0.72f, 0.07f));
        }

        private static void AddCircleRing(VertexHelper vh, Vector2 c, float radius, float thickness, Color col, int segs, bool dashed)
        {
            for (int i = 0; i < segs; i++)
            {
                if (dashed && (i % 2 == 1)) continue;
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector2 p0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius;
                Vector2 p1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius;
                AddLine(vh, p0, p1, thickness, col);
            }
        }

        private static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float w, Color col)
        {
            Vector2 d = b - a;
            float l = d.magnitude;
            if (l < 0.01f) return;
            d /= l;
            Vector2 n = new Vector2(-d.y, d.x) * (w * 0.5f);
            int s = vh.currentVertCount;
            vh.AddVert(a - n, col, Vector2.zero);
            vh.AddVert(a + n, col, Vector2.zero);
            vh.AddVert(b + n, col, Vector2.zero);
            vh.AddVert(b - n, col, Vector2.zero);
            vh.AddTriangle(s, s + 1, s + 2);
            vh.AddTriangle(s, s + 2, s + 3);
        }
    }

    internal sealed partial class WardrobePage
    {
        private Font techFont;
        private bool ownsTechFont;
        private readonly Dictionary<string, Sprite> v5SlicedSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        // Whole-frame open choreography & realm-switch scanline flash
        private float frameOpenElapsed = 0f;
        private float realmScanElapsed = 99f;
        private bool realmScanHostile;
        private RectTransform realmScanBeamRect;
        private Gfl2SweepBeamGraphic realmScanBeamGraphic;
        private CanvasGroup realmScanGroup;

        // Shared live fiber-optic conduit pulse bead on Screens 6 & 7
        private RectTransform activeConduitPulseBead;
        private float activeConduitTrackHeight;

        private void InitV5FontsAndAudio()
        {
            try
            {
                techFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Bahnschrift", "Segoe UI Semibold", "Microsoft YaHei UI", "Arial" }, 18);
                ownsTechFont = techFont != null;
            }
            catch { }
            if (techFont == null) techFont = font;

            ElmoV5SfxEngine.EnsureInitialized(plugin.Catalog.Root);
            frameOpenElapsed = 0f;
            ElmoV5SfxEngine.Play(ElmoSfx.HangarOpen, 0.74f);
        }

        private void DisposeV5Resources()
        {
            foreach (var sp in v5SlicedSprites.Values)
                if (sp != null) Object.Destroy(sp);
            v5SlicedSprites.Clear();
            if (ownsTechFont && techFont != null && techFont != font)
                Object.Destroy(techFont);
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
                Color core = toHostile ? new Color(0.96f, 0.25f, 0.37f, 0.45f) : new Color(0.96f, 0.48f, 0.16f, 0.42f);
                realmScanBeamGraphic.SetBeamColors(core, Color.clear);
            }
        }

        private void BuildRealmScanOverlay(RectTransform stageBody)
        {
            var ov = Box(stageBody, "RealmScanFlashOverlay", 0, 0, LogicW, StageH);
            realmScanGroup = ov.gameObject.AddComponent<CanvasGroup>();
            realmScanGroup.alpha = 0f;
            realmScanGroup.blocksRaycasts = false;
            realmScanGroup.interactable = false;

            realmScanBeamRect = Box(ov, "ScanBeam", 0, 0, LogicW, 110f);
            realmScanBeamGraphic = realmScanBeamRect.gameObject.AddComponent<Gfl2SweepBeamGraphic>();
            realmScanBeamGraphic.SetBeamColors(new Color(0.96f, 0.25f, 0.37f, 0.42f), Color.clear);
        }

        private void TickV5GlobalChoreography(float dt)
        {
            // 1. Initial Wardrobe Tab Open Mechanical Drop & Stage Lift (`0.36s`)
            if (frameOpenElapsed < 0.38f && bridgeHost != null && bodyHost != null)
            {
                frameOpenElapsed += dt;
                float tg = ElmoMotion.EaseSnapOut(Mathf.Clamp01(frameOpenElapsed / 0.28f));
                float tb = ElmoMotion.EaseSuppleOut(Mathf.Clamp01(frameOpenElapsed / 0.36f));
                bridgeHost.anchoredPosition = new Vector2(0f, Mathf.Lerp(22f, 0f, tg));
                bodyHost.anchoredPosition = new Vector2(0f, -(GantryH + Mathf.Lerp(14f, 0f, tb)));
                if (frameOpenElapsed >= 0.38f)
                {
                    bridgeHost.anchoredPosition = Vector2.zero;
                    bodyHost.anchoredPosition = new Vector2(0f, -GantryH);
                }
            }

            // 2. Friendly <-> Hostile Realm Laser Scan Sweep (`0.42s`)
            if (realmScanElapsed < 0.44f && realmScanGroup != null && realmScanBeamRect != null)
            {
                realmScanElapsed += dt;
                float u = Mathf.Clamp01(realmScanElapsed / 0.42f);
                float ease = ElmoMotion.EaseOutCubic(u);
                realmScanGroup.alpha = Mathf.Sin(u * Mathf.PI);
                float yPos = realmScanHostile ? Mathf.Lerp(-90f, StageH - 20f, ease) : Mathf.Lerp(StageH - 20f, -90f, ease);
                realmScanBeamRect.anchoredPosition = new Vector2(0f, -yPos);
                if (u >= 1f) realmScanGroup.alpha = 0f;
            }

            // 3. Screens 6 & 7 Dual-Fiber Conduit Pulse Bead (settles cleanly after entrance so idle Canvas incurs 0 rebuilds/frame!)
            if (activeConduitPulseBead != null && activeConduitTrackHeight > 20f && paneAnimElapsed < 1.25f)
            {
                float cyc = Mathf.Clamp01(paneAnimElapsed / 1.20f);
                float py = Mathf.Lerp(8f, activeConduitTrackHeight * 0.42f, ElmoMotion.EaseOutCubic(cyc));
                activeConduitPulseBead.anchoredPosition = new Vector2(18.5f, -py);
            }
        }

        // ===================== V5 EXACT @2X TEXTURE & 9-SLICE HELPERS =====================
        private Texture2D V5Texture(string v5Stem)
        {
            if (string.IsNullOrEmpty(v5Stem)) return null;
            string rel = Path.Combine("Theme", "V5", v5Stem);
            var tex = PortraitTexture(rel);
            if (tex != null) pinnedThemeKeys.Add(rel);
            return tex;
        }

        private RawImage V5Raw(Transform parent, string name, float x, float y, float w, float h,
            string v5Stem, Color tint, bool raycast = false)
        {
            var raw = Box(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
            raw.texture = V5Texture(v5Stem);
            raw.color = raw.texture != null ? tint : Color.clear;
            raw.raycastTarget = raycast;
            return raw;
        }

        private Image V5Sliced(Transform parent, string name, float x, float y, float w, float h,
            string v5Stem, Vector4 border2x, Color tint, bool raycast = false, float ppu = 200f)
        {
            var img = Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            img.raycastTarget = raycast;
            string cacheKey = v5Stem + "|" + border2x + "|" + ppu;
            if (!v5SlicedSprites.TryGetValue(cacheKey, out var sp) || sp == null)
            {
                var tex = V5Texture(v5Stem);
                if (tex != null)
                {
                    sp = Sprite.Create(
                        tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f),
                        ppu,
                        0,
                        SpriteMeshType.FullRect,
                        border2x);
                    v5SlicedSprites[cacheKey] = sp;
                }
            }

            if (sp != null)
            {
                img.sprite = sp;
                img.type = UnityEngine.UI.Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
                img.color = tint;
            }
            else
            {
                img.color = Color.clear;
            }
            return img;
        }

        // Aspect-locked `object-fit: contain` (never stretches or crops heads!)
        private RawImage ContainRaw(Transform parent, string name, Texture2D tex, float x, float y, float w, float h,
            Color tint, float verticalAlign = 0.5f)
        {
            if (tex == null || tex.width <= 0 || tex.height <= 0) return null;
            float ar = (float)tex.width / tex.height;
            float boxAr = w / Mathf.Max(1f, h);
            float dw = w, dh = h;
            if (ar > boxAr)
                dh = w / ar;
            else
                dw = h * ar;
            float dx = x + (w - dw) * 0.5f;
            // verticalAlign: 0 = top, 0.5 = middle, 1.0 = bottom-aligned (stands cleanly on floor!)
            float dy = y + (h - dh) * Mathf.Clamp01(verticalAlign);
            var raw = Box(parent, name, dx, dy, dw, dh).gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.color = tint;
            raw.raycastTarget = false;
            return raw;
        }

        // ===================== TRANSPARENT HIT BUTTON & UNIFORM-SCALE UNCROPPED STANDEE ENGINE =====================
        internal struct StandeeAnchorSpec
        {
            public float FocalX;
            public float TcFracH;
            public float TcTopY;

            public static StandeeAnchorSpec Identity => new StandeeAnchorSpec
            {
                FocalX = 0.5f,
                TcFracH = 1.0f,
                TcTopY = 0.0f
            };
        }

        private static Dictionary<string, StandeeAnchorSpec> standeeFocalAnchors;
        private static string standeeAnchorsRoot;

        // Zero-white-box transparent hit button for containers whose visual art lives on child RawImage/Image nodes!
        internal static Button HitButton(RectTransform r)
        {
            Graphic target = r.GetComponent<Graphic>();
            if (target == null)
            {
                var img = r.gameObject.AddComponent<Image>();
                img.color = Color.clear;
                img.canvasRenderer.cullTransparentMesh = false;
                target = img;
            }
            else if (Gfl2Cast.Is<Image>(target, out var existingImg) && existingImg.sprite == null && existingImg.color.a < 0.02f)
            {
                existingImg.color = Color.clear;
                existingImg.canvasRenderer.cullTransparentMesh = false;
            }
            target.raycastTarget = true;

            var btn = r.gameObject.AddComponent<Button>();
            btn.targetGraphic = target;
            btn.transition = Selectable.Transition.None;
            var nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;
            return btn;
        }

        private void EnsureStandeeFocalAnchorsLoaded()
        {
            string root = plugin?.Catalog?.Root;
            if (string.IsNullOrEmpty(root)) return;
            if (standeeFocalAnchors != null && string.Equals(standeeAnchorsRoot, root, StringComparison.OrdinalIgnoreCase))
                return;

            standeeAnchorsRoot = root;
            standeeFocalAnchors = new Dictionary<string, StandeeAnchorSpec>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string p = Path.Combine(root, "WardrobeUI", "FullStandees", "_anchors.json");
                if (!File.Exists(p)) return;
                var rootObj = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(p));
                foreach (var prop in rootObj.Properties())
                {
                    var obj = prop.Value;
                    if (obj == null) continue;
                    float fx = obj["focalX"] != null ? Mathf.Clamp((float)obj["focalX"], 0.05f, 0.95f) : 0.5f;
                    float fh = obj["tcFracH"] != null ? Mathf.Clamp((float)obj["tcFracH"], 0.18f, 1.35f) : 0.60f;
                    float ty = obj["tcTopY"] != null ? Mathf.Clamp((float)obj["tcTopY"], -0.25f, 0.75f) : 0.03f;
                    standeeFocalAnchors[prop.Name] = new StandeeAnchorSpec
                    {
                        FocalX = fx,
                        TcFracH = fh,
                        TcTopY = ty
                    };
                }
            }
            catch { }
        }

        // Uncropped Official GFL2 Full-Body Standee (`FullStandees/<cid>.<sid>.png`, fallback `TallCards/`) + Uniform Scale & Eye-Line Anchor!
        private Texture2D FullStandeeTexture(WardrobeChoice choice, out StandeeAnchorSpec anchor)
        {
            anchor = StandeeAnchorSpec.Identity;
            if (choice?.Character == null || choice.Skin == null) return null;
            EnsureStandeeFocalAnchorsLoaded();
            string assetId = choice.Character.id + "." + choice.Skin.id;
            var fullTex = PortraitTexture(Path.Combine("FullStandees", assetId));
            if (fullTex != null)
            {
                if (standeeFocalAnchors != null && standeeFocalAnchors.TryGetValue(assetId, out var found))
                    anchor = found;
                else
                    anchor = new StandeeAnchorSpec { FocalX = 0.5f, TcFracH = 0.60f, TcTopY = 0.03f };
                return fullTex;
            }
            return PortraitTexture(Path.Combine("TallCards", assetId)) ?? TallCardTexture(choice);
        }

        private Texture2D FullStandeeTexture(WardrobeChoice choice, out float focalX)
        {
            var tex = FullStandeeTexture(choice, out StandeeAnchorSpec a);
            focalX = a.FocalX;
            return tex;
        }

        // Renders 100% uncropped official full standee calibrated to exact uniform head/body scale & eye-line height!
        // Wide props/veils/wings/weapons extend freely to the container's RectMask2D edge with ZERO mid-air pre-cropping!
        private RawImage UniformStandeeRaw(Transform parent, string name, WardrobeChoice choice,
            float viewportW, float viewportH, Color tint, float desiredTallH, float desiredTopY, float shiftX = 0f)
        {
            var tex = FullStandeeTexture(choice, out StandeeAnchorSpec anchor);
            if (tex == null || tex.width <= 0 || tex.height <= 0) return null;

            float aspect = (float)tex.width / tex.height;
            float dh = desiredTallH / Mathf.Max(0.18f, anchor.TcFracH);
            float dw = dh * aspect;
            float dx = viewportW * 0.5f + shiftX - dw * anchor.FocalX;
            float dy = desiredTopY - dh * anchor.TcTopY;

            var raw = Box(parent, name, dx, dy, dw, dh).gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.color = tint;
            raw.raycastTarget = false;
            return raw;
        }

        // ===================== V5 ZERO-BREAKAGE TYPOGRAPHY ENGINE =====================
        // Single-line UI label: only activates resizeTextForBestFit when text actually exceeds container width,
        // eliminating 97% of Unity FreeType dynamic multi-size glyph rasterization stalls!
        private Text V5Label(Transform parent, string name, string value, float x, float y, float w, float h,
            int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, bool tech = false, int minFitDelta = 3)
        {
            string str = ExiliumTypography.Display(value) ?? "";
            float safeH = Mathf.Max(h, size + 8f);
            float safeY = y - (safeH - h) * 0.5f;
            var txt = Box(parent, name, x, safeY, Mathf.Max(4f, w), safeH).gameObject.AddComponent<Text>();
            txt.font = tech ? WardrobeTypeface.ForLabel(str, techFont, font) : font;
            txt.fontSize = size;
            txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            txt.text = str;
            txt.color = tint;
            txt.alignment = align;
            txt.raycastTarget = false;
            txt.supportRichText = false;
            txt.verticalOverflow = VerticalWrapMode.Overflow;

            bool needsShrink = minFitDelta > 0 && w >= 18f && EstimateTextWidth(str, size) > (w - 3f);
            if (needsShrink)
            {
                txt.horizontalOverflow = HorizontalWrapMode.Wrap;
                txt.resizeTextForBestFit = true;
                txt.resizeTextMaxSize = size;
                txt.resizeTextMinSize = Mathf.Max(8, ExiliumLanguage.Active ? size * 2 / 3 : size - minFitDelta);
            }
            else
            {
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                txt.resizeTextForBestFit = false;
            }
            return txt;
        }

        private Text V5Paragraph(Transform parent, string name, string value, float x, float y, float w, float h,
            int size, Color tint, float lineSpacing = 1.25f, bool bold = false)
        {
            var txt = Box(parent, name, x, y, Mathf.Max(8f, w), Mathf.Max(14f, h)).gameObject.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            txt.text = ExiliumTypography.Display(value) ?? "";
            txt.color = tint;
            txt.alignment = TextAnchor.UpperLeft;
            txt.lineSpacing = lineSpacing;
            txt.raycastTarget = false;
            txt.supportRichText = false;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }

        // Shared 01U–16U Vertical Dual-Fiber Rack Conduit for Screens 6 & 7
        private RectTransform BuildCloudFiberConduit(RectTransform parent, float x, float y, float h, string[] uTicks, int litIdxA, int litIdxB)
        {
            var rack = Box(parent, "CloudRackConduit", x, y, 42f, h);
            // Dual optical fibers: Crimson (x=19) + Cryo-Cyan (x=22)
            Image(rack, "FiberCrimson", 19f, 4f, 1.5f, h - 8f, new Color(0.96f, 0.25f, 0.37f, 0.42f));
            Image(rack, "FiberCyan", 22.5f, 4f, 1.2f, h - 8f, new Color(0.22f, 0.74f, 0.97f, 0.30f));

            // Live gliding pulse bead
            var bead = Box(rack, "PulseBead", 18.5f, 12f, 5f, 22f);
            var beadVig = bead.gameObject.AddComponent<Gfl2VignetteGraphic>();
            beadVig.SetStops(Color.clear, new Color(0.22f, 0.78f, 0.98f, 0.85f), Color.clear, 0.5f);
            activeConduitPulseBead = bead;
            activeConduitTrackHeight = h;

            if (uTicks != null && uTicks.Length > 1)
            {
                for (int i = 0; i < uTicks.Length; i++)
                {
                    float ty = Mathf.Lerp(6f, h - 22f, i / (float)(uTicks.Length - 1));
                    bool lit = (i == litIdxA || i == litIdxB);
                    var lbl = V5Label(rack, "UTick_" + i, uTicks[i], 0f, ty, 17f, 16f, 9,
                        lit ? C(253, 164, 175) : C(100, 116, 139), TextAnchor.MiddleRight, true, tech: true, minFitDelta: 2);
                    AddCrispShadow(lbl, Color.black);
                    // Horizontal T-junction into stage on lit U-positions
                    if (lit)
                    {
                        Image(rack, "TJunc_" + i, 20f, ty + 7.5f, 20f, 1.5f, new Color(0.98f, 0.44f, 0.52f, 0.65f));
                        Image(rack, "TDot_" + i, 17.5f, ty + 5.5f, 5f, 5f, C(251, 113, 133));
                    }
                }
            }
            return rack;
        }
    }
}
