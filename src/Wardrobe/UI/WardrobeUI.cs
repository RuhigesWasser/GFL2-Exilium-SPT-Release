using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EFT;
using EFT.UI;
using HarmonyLib;
using Newtonsoft.Json;
using SPT.Common.Http;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Attaches the "整备室" (Elmo Refitting Room) tab cleanly to EFT's InventoryScreen.
    internal sealed class WardrobeUI : IDisposable
    {
        internal const EInventoryTab TabId = (EInventoryTab)0x475732;
        private static EftFieldBinding NativeController => EftReflectionBindings.TabControllerField;
        private static EftFieldBinding NativeNormalSprite => EftReflectionBindings.TabNormalSpriteField;
        private static EftFieldBinding NativeGroup => EftReflectionBindings.InventoryTabsField;
        private static EftFieldBinding SizedTabs => EftReflectionBindings.SizedTabsField;
        private static EftFieldBinding TabSelectedField => EftReflectionBindings.TabSelectedField;
        private static EftFieldBinding TabUiSelectedField => EftReflectionBindings.TabUiSelectedField;
        private static WardrobeUI current;
        private static int pendingOpenMode; // 0 = none, 1 = RefittingRoom, 2 = Gear
        private static float pendingOpenUntil;
        private readonly DestroyerAppearance plugin;
        private InventoryScreen screen;
        private global::Tab tab;
        private global::Tab overallTab;
        private GameObject slot;
        private int tabLanguageRevision;
        private static string RefitTabText => ExiliumLanguage.Choice("整备室", "Refit");
        private TabSizeController tabSizing;
        private TabElement tabElement;
        private Il2CppSystem.Action releaseSize;
        private Il2CppSystem.Collections.Generic.IReadOnlyDictionary<EInventoryTab, global::Tab> previous, registered;
        private NativePage controller;
        private RectTransform host, contentFrame, previewFrame;
        private RectTransform[] regions;
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        private readonly List<Visibility> hidden = new List<Visibility>();
        private readonly HashSet<CanvasGroup> addedGroups = new HashSet<CanvasGroup>();
        private WardrobePage page;
        private bool mounted;
        private bool tabAvailable;
        private bool awaitingInitialTabShow;
        private float awaitingInitialTabSince;
        private bool deferredInitialRefitTab;
        private bool inNativeShow;
        private int lastPosScreenW = -1, lastPosScreenH = -1;
        private Vector2 lastPosContentSize;

        private static readonly EftFieldBinding OverallPmcProfileField = EftFieldBinding.Bind(typeof(OverallScreen), "_pmcProfile");
        internal static WardrobeUI Current => current;
        internal EFT.Profile CurrentPmcProfile =>
            screen != null && screen._overallScreen != null && OverallPmcProfileField != null
                ? Gfl2Cast.As<EFT.Profile>(OverallPmcProfileField.GetValue(screen._overallScreen))
                : null;
        private Texture2D customTabIconTex;
        private Sprite customTabIconSprite;
        private Texture2D metallicNormalTex, metallicHoverTex, metallicSelectedTex;
        private Sprite metallicNormalSprite, metallicHoverSprite, metallicSelectedSprite;

        private readonly Dictionary<string, Profile> cachedVanillaEnemyProfiles = new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<Action> pendingStageActions = new ConcurrentQueue<Action>();
        private int mainThreadId;
        private int previewRequestVersion;
        private bool showingCustomPreviewProfile;
        private bool pendingRestoreOnNextMount;
        private string activeCustomPreviewRole;

        [Serializable]
        private sealed class EnemyPreviewRequestPayload
        {
            public int protocol = 1;
            public string roleKey = "";
        }

        [Serializable]
        private sealed class EnemyPreviewResponsePayload
        {
            public int protocol;
            public string roleKey;
            public string resolvedRole;
            public string profileJson;
            public string error;
        }

        internal bool IsOpen { get { return page != null && host != null && host.gameObject.activeInHierarchy; } }
        internal bool IsEscortRefitBody(EFT.PlayerBody body) =>
            IsOpen && page.IsEscortPreview && IsLeftPortrait(body);
        internal bool IsCommanderRefitBody(EFT.PlayerBody body) =>
            IsOpen && page.IsCommanderPreview && !showingCustomPreviewProfile && IsLeftPortrait(body);

        private bool IsLeftPortrait(EFT.PlayerBody body)
        {
            if (body == null || screen == null || screen._overallScreen == null) return false;
            var panel = screen._overallScreen.PlayerModelWithStatsWindow;
            return panel != null && panel._playerModelView != null && panel._playerModelView.PlayerBody == body;
        }

        internal static void RequestOpenOnNextInventoryShow()
        {
            pendingOpenMode = 1;
            pendingOpenUntil = Time.realtimeSinceStartup + 5f;
        }

        internal static void RequestGearOnNextInventoryShow()
        {
            pendingOpenMode = 2;
            pendingOpenUntil = Time.realtimeSinceStartup + 5f;
        }

        private static int ConsumePendingOpenMode()
        {
            int mode = (pendingOpenMode != 0 && Time.realtimeSinceStartup <= pendingOpenUntil) ? pendingOpenMode : 0;
            pendingOpenMode = 0;
            pendingOpenUntil = 0f;
            return mode;
        }

        internal static bool IsBlockingInput()
        {
            if (current == null) return false;
            if (current.IsOpen) return true;
            return current.screen != null && current.screen.isActiveAndEnabled;
        }

        internal WardrobeUI(DestroyerAppearance owner, Harmony harmony)
        {
            plugin = owner;
            current = this;
            harmony.CreateClassProcessor(typeof(CharacterScreenOpening)).Patch();
            harmony.CreateClassProcessor(typeof(CreateTabControllerPatch)).Patch();
            harmony.CreateClassProcessor(typeof(CharacterScreenClosing)).Patch();
            harmony.CreateClassProcessor(typeof(TabGroupSelectionGuard)).Patch();
            harmony.CreateClassProcessor(typeof(TabGroupShowGuard)).Patch();
            harmony.CreateClassProcessor(typeof(TabGroupSelectTabGuard)).Patch();
            harmony.CreateClassProcessor(typeof(OverallScreenShowGuard)).Patch();
            // uGUI consumes the text, but EFT also processes a separate keyboard command stream.
            foreach (var type in new[] { typeof(InventoryScreen), typeof(MenuTaskBar) })
            {
                var translate = AccessTools.DeclaredMethod(type, "TranslateCommand", new[] { typeof(EFT.InputSystem.ECommand) });
                if (translate != null && translate.ReturnType == typeof(EFT.InputSystem.InputNode.ETranslateResult))
                    harmony.Patch(translate, prefix: new HarmonyMethod(typeof(WardrobeUI), nameof(GuardDollSearchCommand))
                        { priority = Priority.First });
            }
        }

        private static bool GuardDollSearchCommand(ref EFT.InputSystem.InputNode.ETranslateResult __result)
        {
            if (current?.IsOpen != true || !current.page.IsDollSearchTyping) return true;
            __result = EFT.InputSystem.InputNode.ETranslateResult.BlockAll;
            return false;
        }

        private bool IsActiveGroup(TabGroup group)
        {
            if (group == null || screen == null) return false;
            var active = Gfl2Cast.As<TabGroup>(NativeGroup?.GetValue(screen));
            return Gfl2Ref.Same(active, group);
        }

        private static bool IsTabSelected(global::Tab targetTab)
        {
            if (targetTab == null) return false;
            bool sel = TabSelectedField != null && TabSelectedField.GetValue(targetTab) is bool b1 && b1;
            bool uiSel = TabUiSelectedField != null && TabUiSelectedField.GetValue(targetTab) is bool b2 && b2;
            return sel || uiSel;
        }

        private void ForceCleanExit(bool closeOverall)
        {
            controller?.ForceReset();
            try
            {
                Unmount();
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] ForceCleanExit Unmount warning: " + e.Message);
            }

            if (tab != null)
            {
                try { tab.UpdateVisual(false, false); } catch { }
            }

            if (closeOverall && screen != null && screen._overallScreen != null && screen._overallScreen.gameObject.activeSelf)
            {
                try { screen._overallScreen.Close(); }
                catch (Exception e) { Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] ForceCleanExit OverallScreen.Close warning: " + e.Message); }
            }
        }

        private void OnInventoryScreenClosing()
        {
            awaitingInitialTabShow = false;
            deferredInitialRefitTab = false;
            ForceCleanExit(closeOverall: true);
        }

        [HarmonyPatch(typeof(InventoryScreen), nameof(InventoryScreen.Show), typeof(InventoryScreen.InventoryScreenController))]
        private static class CharacterScreenOpening
        {
            [HarmonyPriority(Priority.Last)]
            [HarmonyAfter("com.hysocs.operatortraits")]
            private static void Prefix(InventoryScreen __instance, InventoryScreen.InventoryScreenController __0)
            {
                try { current?.Register(__instance, __0); }
                catch (Exception e)
                {
                    current?.Detach();
                    if (__0.LastSelectedTab != null && __0.LastSelectedTab.HasValue && __0.LastSelectedTab.Value == TabId) __0.LastSelectedTab = EInventoryTab.Gear;
                    Rendering.Plugin.Log.LogError("Cannot attach refitting room to character navigation: " + e);
                }
            }
        }

        // EFT 1.3.5.1 InitTabs() calls CreateTabController(tab) for every entry in _tabDictionary.
        [HarmonyPatch(typeof(InventoryScreen), nameof(InventoryScreen.CreateTabController))]
        private static class CreateTabControllerPatch
        {
            private static bool Prefix(InventoryScreen __instance, EInventoryTab __0, ref ITabController __result)
            {
                try
                {
                    var inst = current;
                    if (__0 == TabId && inst != null && Gfl2Ref.Same(inst.screen, __instance) && inst.controller != null)
                    {
                        __result = inst.controller.Cast<ITabController>();
                        return false;
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] CreateTabControllerPatch warning: " + e.Message);
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(InventoryScreen), nameof(InventoryScreen.Close))]
        private static class CharacterScreenClosing
        {
            private static void Prefix(InventoryScreen __instance)
            {
                try
                {
                    var inst = current;
                    if (inst != null && inst.screen == __instance)
                        inst.OnInventoryScreenClosing();
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] CharacterScreenClosing warning: " + e.Message);
                }
            }
        }

        // Defends against premature clicks on the Refitting Room tab during InventoryScreen.ShowWithTab's
        // 2-frame initialization window (e.g., MainMenuOverhaul shortcut or rapid clicks), deferring the
        // switch until TabGroup.Show() runs so ShowWithTab never overwrites _selectedTab back to Gear.
        [HarmonyPatch(typeof(TabGroup), nameof(TabGroup.SelectionChangedHandler))]
        private static class TabGroupSelectionGuard
        {
            private static bool Prefix(TabGroup __instance, global::Tab __0, bool __1)
            {
                try
                {
                    var inst = current;
                    if (inst == null || !inst.IsActiveGroup(__instance)) return true;

                    if (inst.awaitingInitialTabShow)
                    {
                        if (__0 == inst.tab && __1 && inst.tabAvailable)
                        {
                            inst.deferredInitialRefitTab = true;
                            return false;
                        }
                        if (__1 && __0 != null)
                        {
                            inst.deferredInitialRefitTab = false;
                        }
                    }
                    else if (__0 == inst.tab && __1 && !inst.tabAvailable)
                    {
                        return false;
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupSelectionGuard warning: " + e.Message);
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(TabGroup), nameof(TabGroup.Show))]
        private static class TabGroupShowGuard
        {
            private static void Prefix(TabGroup __instance, ref global::Tab __0, bool __1)
            {
                try
                {
                    var inst = current;
                    if (inst == null || !inst.IsActiveGroup(__instance)) return;

                    inst.awaitingInitialTabShow = false;
                    if (inst.deferredInitialRefitTab)
                    {
                        inst.deferredInitialRefitTab = false;
                        if (inst.tabAvailable && inst.tab != null)
                            __0 = inst.tab;
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupShowGuard warning: " + e.Message);
                }
            }
        }

        // Guarantees mutual exclusion whenever InventoryScreen._tabs selects any tab:
        // - Selecting any non-Refit tab forcibly unmounts Refitting Room, clears refit tab selection, and closes leaked OverallScreen (unless target is Overall).
        // - Selecting the Refit tab ensures no sibling tab stays visually selected and ItemsPanel cannot linger underneath.
        [HarmonyPatch(typeof(TabGroup), nameof(TabGroup.SelectTab))]
        private static class TabGroupSelectTabGuard
        {
            private static void Prefix(TabGroup __instance, global::Tab __0)
            {
                try
                {
                    var inst = current;
                    if (inst == null || !inst.IsActiveGroup(__instance)) return;

                    inst.awaitingInitialTabShow = false;
                    if (__0 != inst.tab)
                    {
                        bool targetIsOverall = inst.overallTab != null && __0 == inst.overallTab;
                        bool refitDirty = inst.mounted || inst.IsOpen ||
                            (inst.controller != null && inst.controller.IsShowing) ||
                            IsTabSelected(inst.tab);
                        if (refitDirty)
                        {
                            inst.ForceCleanExit(closeOverall: !targetIsOverall);
                        }
                        else if (!targetIsOverall && inst.screen != null &&
                                 inst.screen._overallScreen != null && inst.screen._overallScreen.gameObject.activeSelf)
                        {
                            inst.screen._overallScreen.Close();
                        }
                    }
                    else
                    {
                        if (__instance._tabs != null)
                        {
                            for (int i = 0; i < __instance._tabs.Length; i++)
                            {
                                var other = __instance._tabs[i];
                                if (other != null && other != inst.tab && IsTabSelected(other))
                                {
                                    try { other.UpdateVisual(false, false); } catch { }
                                }
                            }
                        }
                        if (inst.screen != null && inst.screen._itemsPanel != null && inst.screen._itemsPanel.gameObject.activeSelf)
                        {
                            inst.screen._itemsPanel.Close();
                        }
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] TabGroupSelectTabGuard warning: " + e.Message);
                }
            }
        }

        // Guarantees vanilla Overview tab never renders underneath a leftover Refitting Room host or hidden CanvasGroups.
        [HarmonyPatch(typeof(OverallScreen), nameof(OverallScreen.Show))]
        private static class OverallScreenShowGuard
        {
            private static void Prefix(OverallScreen __instance)
            {
                try
                {
                    var inst = current;
                    if (inst == null || inst.screen == null || inst.screen._overallScreen != __instance) return;
                    if (inst.inNativeShow) return;

                    if (inst.mounted || inst.IsOpen || (inst.controller != null && inst.controller.IsShowing) || IsTabSelected(inst.tab))
                    {
                        inst.ForceCleanExit(closeOverall: false);
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] OverallScreenShowGuard warning: " + e.Message);
                }
            }
        }

        private Sprite GetOrLoadRefitTabSprite()
        {
            if (customTabIconSprite != null) return customTabIconSprite;
            try
            {
                string themeDir = Path.Combine(plugin.Catalog.Root, "WardrobeUI", "Theme");
                string p = Path.Combine(themeDir, "tab_refit.png");
                if (!File.Exists(p)) p = Path.Combine(themeDir, "tab_refit_alt.png");
                if (!File.Exists(p)) p = Path.Combine(themeDir, "icon_skin.png");
                if (!File.Exists(p)) return null;

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!WardrobeIl2CppCompat.LoadImageBytes(tex, File.ReadAllBytes(p), true))
                {
                    Object.Destroy(tex);
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                customTabIconTex = tex;
                customTabIconSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                return customTabIconSprite;
            }
            catch
            {
                return null;
            }
        }

        private Sprite TryLoadThemeTabSprite(string fileName, out Texture2D loadedTex)
        {
            loadedTex = null;
            try
            {
                string p = Path.Combine(plugin.Catalog.Root, "WardrobeUI", "Theme", fileName);
                if (!File.Exists(p)) return null;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!WardrobeIl2CppCompat.LoadImageBytes(tex, File.ReadAllBytes(p), true))
                {
                    Object.Destroy(tex);
                    return null;
                }
                tex.name = "GFL2_" + Path.GetFileNameWithoutExtension(fileName);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                loadedTex = tex;
                return Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f),
                    200f,
                    0,
                    SpriteMeshType.FullRect,
                    new Vector4(32f, 0f, 108f, 0f));
            }
            catch
            {
                if (loadedTex != null) { Object.Destroy(loadedTex); loadedTex = null; }
                return null;
            }
        }

        private static Image ApplyStateTabBackground(GameObject stateContainer, Sprite tabSprite, Image iconImg)
        {
            if (stateContainer == null || tabSprite == null) return null;
            Transform maskTr = stateContainer.transform.Find("FillingMask");
            if (maskTr != null)
                maskTr.gameObject.SetActive(false);

            Transform outlineTr = stateContainer.transform.Find("Outline");
            Image targetImg = outlineTr != null
                ? outlineTr.GetComponent<Image>()
                : FindTabBackgroundImage(stateContainer, iconImg);
            if (targetImg != null)
            {
                targetImg.sprite = tabSprite;
                targetImg.type = Image.Type.Sliced;
                targetImg.pixelsPerUnitMultiplier = 1f;
                targetImg.color = Color.white;
                targetImg.enabled = true;
            }
            return targetImg;
        }

        private static Image FindTabBackgroundImage(GameObject stateRoot, Image iconImg)
        {
            if (stateRoot == null) return null;
            var direct = stateRoot.GetComponent<Image>();
            if (direct != null && direct != iconImg && direct.sprite != null) return direct;
            var all = stateRoot.GetComponentsInChildren<Image>(true);
            Image fallback = null;
            for (int i = 0; i < all.Length; i++)
            {
                var img = all[i];
                if (img == null || img == iconImg) continue;
                if (img.name != null && img.name.IndexOf("Icon", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (img.sprite != null) return img;
                if (fallback == null) fallback = img;
            }
            return fallback;
        }

        private static bool TryExtractNativeSpriteAlpha(Sprite src, out float[] alpha, out int sw, out int sh)
        {
            alpha = null;
            sw = sh = 0;
            if (src == null || src.texture == null) return false;
            var atlas = src.texture;
            Rect sr = src.rect;
            sw = Mathf.RoundToInt(sr.width);
            sh = Mathf.RoundToInt(sr.height);
            if (sw < 8 || sh < 8 || sw > 1024 || sh > 512) return false;

            RenderTexture prevRt = RenderTexture.active;
            RenderTexture tempRt = null;
            Texture2D readTex = null;
            try
            {
                tempRt = RenderTexture.GetTemporary(atlas.width, atlas.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(atlas, tempRt);
                RenderTexture.active = tempRt;
                readTex = new Texture2D(sw, sh, TextureFormat.RGBA32, false);
                float readY = atlas.height - (sr.y + sr.height);
                readTex.ReadPixels(new Rect(sr.x, Mathf.Clamp(readY, 0f, atlas.height - sh), sw, sh), 0, 0, false);
                readTex.Apply(false, false);

                var px = readTex.GetPixels32();
                alpha = new float[sw * sh];
                int opaqueCount = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    float a = px[i].a / 255f;
                    alpha[i] = a;
                    if (a > 0.25f) opaqueCount++;
                }

                float ratio = (float)opaqueCount / (sw * sh);
                if (ratio < 0.15f)
                {
                    alpha = null;
                    return false;
                }

                // EFT top-bar tabs slant down-and-right ('\'): top rows end further left than bottom rows.
                // In Unity Texture2D coordinates (y=0 bottom, y=sh-1 top), rightEdge(top) < rightEdge(bottom).
                float topRightSum = 0f, botRightSum = 0f;
                int topCnt = 0, botCnt = 0;
                for (int y = 0; y < sh; y++)
                {
                    int rx = -1;
                    int rowOff = y * sw;
                    for (int x = sw - 1; x >= 0; x--)
                    {
                        if (alpha[rowOff + x] > 0.35f) { rx = x; break; }
                    }
                    if (rx < 0) continue;
                    if (y >= sh * 2 / 3) { topRightSum += rx; topCnt++; }
                    else if (y <= sh / 3) { botRightSum += rx; botCnt++; }
                }
                if (topCnt > 0 && botCnt > 0 && (topRightSum / topCnt) > (botRightSum / botCnt) + 1.0f)
                {
                    var flipped = new float[sw * sh];
                    for (int y = 0; y < sh; y++)
                        Array.Copy(alpha, y * sw, flipped, (sh - 1 - y) * sw, sw);
                    alpha = flipped;
                }
                return true;
            }
            catch
            {
                alpha = null;
                return false;
            }
            finally
            {
                RenderTexture.active = prevRt;
                if (tempRt != null) RenderTexture.ReleaseTemporary(tempRt);
                if (readTex != null) Object.Destroy(readTex);
            }
        }

        private static float SampleAlphaBilinear(float[] src, int sw, int sh, float u, float v)
        {
            float fx = Mathf.Clamp(u * sw - 0.5f, 0f, sw - 1f);
            float fy = Mathf.Clamp(v * sh - 0.5f, 0f, sh - 1f);
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(x0 + 1, sw - 1), y1 = Mathf.Min(y0 + 1, sh - 1);
            float tx = fx - x0, ty = fy - y0;
            float a00 = src[y0 * sw + x0], a10 = src[y0 * sw + x1];
            float a01 = src[y1 * sw + x0], a11 = src[y1 * sw + x1];
            return Mathf.Lerp(Mathf.Lerp(a00, a10, tx), Mathf.Lerp(a01, a11, tx), ty);
        }

        private static float Smooth01(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.0001f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float HashRow(int y, int seed)
        {
            unchecked
            {
                uint n = (uint)(y * 374761393 + seed * 668265263);
                n = (n ^ (n >> 13)) * 1274126177u;
                return ((n ^ (n >> 16)) & 0xFFFF) / 65535f;
            }
        }

        private static float Hash2D(int x, int y, int seed)
        {
            unchecked
            {
                uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                n = (n ^ (n >> 13)) * 1274126177u;
                return ((n ^ (n >> 16)) & 0xFFFF) / 65535f;
            }
        }

        private static float ValueNoise2D(float x, float y, int seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix;
            float fy = y - iy;
            float ux = fx * fx * (3f - 2f * fx);
            float uy = fy * fy * (3f - 2f * fy);
            float n00 = Hash2D(ix, iy, seed);
            float n10 = Hash2D(ix + 1, iy, seed);
            float n01 = Hash2D(ix, iy + 1, seed);
            float n11 = Hash2D(ix + 1, iy + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(n00, n10, ux), Mathf.Lerp(n01, n11, ux), uy);
        }

        private static float Fbm2D(float x, float y, int seed)
        {
            float v = 0f;
            v += 0.55f * ValueNoise2D(x, y, seed);
            v += 0.30f * ValueNoise2D(x * 2.07f + 5.3f, y * 2.07f + 2.9f, seed + 41);
            v += 0.15f * ValueNoise2D(x * 4.19f + 11.7f, y * 4.19f + 8.1f, seed + 97);
            return v;
        }

        private static Sprite SynthesizeMetallicTabSprite(Sprite templateSprite, int mode, out Texture2D createdTex)
        {
            // mode: 0 = Cold Weathered Rolled Silver-Steel + Subtle Ferric Rust Patina (Idle)
            //       1 = Cold Frosted Gunmetal-Silver + Patina (Hover)
            //       2 = Forged Brushed Silver-Titanium Plate + Weathered Seam Patina (Selected)
            float[] srcAlpha;
            int sw, sh;
            bool hasNative = TryExtractNativeSpriteAlpha(templateSprite, out srcAlpha, out sw, out sh);

            float peakSrcAlpha = 1f;
            if (hasNative && srcAlpha != null)
            {
                float pk = 0f;
                for (int i = 0; i < srcAlpha.Length; i++)
                    if (srcAlpha[i] > pk) pk = srcAlpha[i];
                // EFT's unselected tab background sprites bake ~0.35..0.58 peak alpha directly into the texture;
                // normalizing by peakSrcAlpha preserves 100% of the outer 3px top/bottom bevel frame so the tab's
                // rendered height matches neighboring `转生` (`Prestige`) pixel-for-pixel!
                peakSrcAlpha = Mathf.Max(0.25f, pk);
            }

            int w = hasNative ? sw * 2 : 196;
            int h = hasNative ? sh * 2 : 48;
            Vector4 border = hasNative
                ? templateSprite.border * 2f
                : (mode == 2 ? new Vector4(14f, 8f, 48f, 8f) : new Vector4(48f, 8f, 48f, 8f));
            float ppu = hasNative ? templateSprite.pixelsPerUnit * 2f : 200f;
            Vector2 pivot = hasNative && templateSprite.rect.width > 0f && templateSprite.rect.height > 0f
                ? new Vector2(templateSprite.pivot.x / templateSprite.rect.width, templateSprite.pivot.y / templateSprite.rect.height)
                : new Vector2(0.5f, 0.5f);

            var covBuf = new float[w * h];
            var leftEdges = new float[h];
            var rightEdges = new float[h];
            int minOpaqueY = h, maxOpaqueY = -1;

            float fallbackSlant = h * 0.92f;
            for (int py = 0; py < h; py++)
            {
                // py = 0 is BOTTOM, py = h-1 is TOP in Unity Texture2D!
                float v = (py + 0.5f) / h;
                float yDown = 1f - v;
                float fbLeft = (mode == 2) ? 0.5f : (yDown * fallbackSlant);
                float fbRight = (w - 1f - fallbackSlant) + yDown * fallbackSlant;

                float rowL = -1f, rowR = -1f;
                for (int px = 0; px < w; px++)
                {
                    float a;
                    if (hasNative)
                    {
                        float rawA = SampleAlphaBilinear(srcAlpha, sw, sh, (px + 0.5f) / w, v);
                        a = Smooth01(0.08f, 0.48f, rawA / peakSrcAlpha);
                    }
                    else
                    {
                        float pL = (mode == 2) ? ((px + 0.5f) - fbLeft) : (((px + 0.5f) - fbLeft) * 0.73f);
                        float pR = (fbRight - (px + 0.5f)) * 0.73f;
                        a = Mathf.Clamp01(pL + 0.6f) * Mathf.Clamp01(pR + 0.6f);
                    }
                    covBuf[py * w + px] = a;
                    if (a > 0.25f)
                    {
                        if (rowL < 0f) rowL = px;
                        rowR = px;
                    }
                }
                leftEdges[py] = rowL >= 0f ? rowL : fbLeft;
                rightEdges[py] = rowR >= 0f ? rowR : fbRight;
                if (rowR >= rowL && rowL >= 0f)
                {
                    if (py < minOpaqueY) minOpaqueY = py;
                    if (py > maxOpaqueY) maxOpaqueY = py;
                }
            }
            if (maxOpaqueY < minOpaqueY) { minOpaqueY = 0; maxOpaqueY = h - 1; }

            // Extrapolate the native parallelogram slant cleanly across any transparent top/bottom sprite padding
            // (`0 .. minOpaqueY-1` and `maxOpaqueY+1 .. h-1`) so the synthesized metallic tab fills 100.0% of the
            // full vertical slot height and matches neighboring `转生` / `成就` tabs to 0.0 pixels!
            if (minOpaqueY > 0 || maxOpaqueY < h - 1)
            {
                int yLo = Mathf.Clamp(minOpaqueY + 2, 0, h - 1);
                int yHi = Mathf.Clamp(maxOpaqueY - 2, yLo, h - 1);
                float spanY = Mathf.Max(1f, yHi - yLo);
                float dLdy = (leftEdges[yHi] - leftEdges[yLo]) / spanY;
                float dRdy = (rightEdges[yHi] - rightEdges[yLo]) / spanY;

                for (int py = 0; py < h; py++)
                {
                    float fullL = leftEdges[yLo] + (py - yLo) * dLdy;
                    float fullR = rightEdges[yLo] + (py - yLo) * dRdy;
                    if (py < minOpaqueY + 2 || py > maxOpaqueY - 2)
                    {
                        leftEdges[py] = fullL;
                        rightEdges[py] = fullR;
                        for (int px = 0; px < w; px++)
                        {
                            float pL = (mode == 2 && Mathf.Abs(dLdy) < 0.15f)
                                ? ((px + 0.5f) - fullL)
                                : (((px + 0.5f) - fullL) * 0.75f);
                            float pR = (fullR - (px + 0.5f)) * 0.75f;
                            float edgeCov = Mathf.Clamp01(pL + 0.55f) * Mathf.Clamp01(pR + 0.55f);
                            if (edgeCov > covBuf[py * w + px])
                                covBuf[py * w + px] = edgeCov;
                        }
                    }
                }
                minOpaqueY = 0;
                maxOpaqueY = h - 1;
            }
            float activeH = Mathf.Max(1f, maxOpaqueY - minOpaqueY + 1f);

            var pixels = new Color32[w * h];
            for (int py = 0; py < h; py++)
            {
                int yPrev = Mathf.Max(minOpaqueY, py - 2), yNext = Mathf.Min(maxOpaqueY, py + 2);
                float dySpan = Mathf.Max(1f, yNext - yPrev);
                float slopeL = Mathf.Abs((leftEdges[yNext] - leftEdges[yPrev]) / dySpan);
                float slopeR = Mathf.Abs((rightEdges[yNext] - rightEdges[yPrev]) / dySpan);
                float cosL = 1f / Mathf.Sqrt(1f + slopeL * slopeL);
                float cosR = 1f / Mathf.Sqrt(1f + slopeR * slopeR);

                // vNorm: 0 at bottom of active tab, 1 at top of active tab
                float vNorm = Mathf.Clamp01((py - minOpaqueY + 0.5f) / activeH);
                float dTop = Mathf.Max(0f, maxOpaqueY - py + 0.5f);
                float dBot = Mathf.Max(0f, py - minOpaqueY + 0.5f);

                float brush1 = HashRow(py, 17) - 0.5f;
                float brush2 = (HashRow(py / 2, 53) - 0.5f) * 0.7f;
                float brush = brush1 * 0.68f + brush2 * 0.32f;

                float lEdge = leftEdges[py], rEdge = rightEdges[py];
                float spanW = Mathf.Max(1f, rEdge - lEdge);

                for (int px = 0; px < w; px++)
                {
                    float cov = covBuf[py * w + px];
                    if (cov <= 0.004f)
                    {
                        pixels[py * w + px] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float perpLeft = Mathf.Max(0f, ((px + 0.5f) - lEdge) * cosL);
                    float perpRight = Mathf.Max(0f, (rEdge - (px + 0.5f)) * cosR);
                    float edgeMin = Mathf.Min(Mathf.Min(perpLeft, perpRight), Mathf.Min(dTop, dBot));
                    float u = Mathf.Clamp01((px - lEdge) / spanW);

                    // High-frequency cold-drawn steel hairline striations + fine forged micro-pitting (zero blurry camo blobs!)
                    float hairline = ValueNoise2D(px * 0.032f, py * 1.10f, 179) - 0.5f;
                    float microGrain = (Hash2D(px, py, 71) - 0.5f) * 0.55f + (ValueNoise2D(px * 0.42f, py * 0.48f, 113) - 0.5f) * 0.45f;
                    float plateTone = Fbm2D(px * 0.024f, py * 0.040f, 37) - 0.5f;

                    // Localized high-detail ferric rust & dark iron-oxide pitting concentrated along the sunken inner
                    // bevel groove (`edgeMin ~ 5.5px`), bottom moisture lip, and sheared corner weld seams!
                    float rustDetail = Fbm2D(px * 0.16f + 9.3f, py * 0.20f + 4.1f, 223) * 0.56f +
                                       ValueNoise2D(px * 0.52f + 2.7f, py * 0.56f + 6.3f, 311) * 0.44f;
                    float grooveBand = Mathf.Exp(-Mathf.Abs(edgeMin - 5.4f) / 3.4f);
                    float bottomLip = Mathf.Exp(-dBot / 6.8f);
                    float cornerPocket = (Mathf.Exp(-perpLeft / 14f) + Mathf.Exp(-perpRight / 14f)) *
                                         (Mathf.Exp(-dBot / 14f) * 0.8f + Mathf.Exp(-dTop / 16f) * 0.4f);
                    float weatherZone = Mathf.Clamp01(grooveBand * 0.68f + bottomLip * 0.44f + cornerPocket * 0.42f + 0.08f);
                    float rustPot = rustDetail * (0.42f + 0.78f * weatherZone);
                    float oxideScale = Smooth01(0.46f, 0.62f, rustPot) * weatherZone;
                    float rustSpeck = Smooth01(0.58f, 0.80f, rustPot) * Mathf.Clamp01(weatherZone * 1.15f);

                    Color c;
                    if (mode == 0 || mode == 1)
                    {
                        bool hov = mode == 1;
                        // IDLE / HOVER STATE: Cold forged bright brushed silver-titanium armor plate + dark charcoal caption/icon
                        Color cTop = hov ? new Color(0.84f, 0.88f, 0.93f) : new Color(0.76f, 0.80f, 0.85f);
                        Color cMid = hov ? new Color(0.72f, 0.76f, 0.81f) : new Color(0.66f, 0.70f, 0.75f);
                        Color cLow = hov ? new Color(0.61f, 0.65f, 0.70f) : new Color(0.56f, 0.60f, 0.65f);

                        c = vNorm > 0.50f
                            ? Color.Lerp(cMid, cTop, Smooth01(0.50f, 0.94f, vNorm))
                            : Color.Lerp(cLow, cMid, Smooth01(0.06f, 0.50f, vNorm));

                        float steelGrain = hairline * 0.042f + brush * 0.032f + microGrain * 0.028f + plateTone * 0.030f;
                        c.r += steelGrain * 0.94f;
                        c.g += steelGrain * 0.98f;
                        c.b += steelGrain * 1.03f;

                        if (edgeMin < 4.6f && dTop >= 3.8f)
                        {
                            float frameT = Smooth01(4.6f, 3.0f, edgeMin);
                            c = Color.Lerp(c, new Color(0.28f, 0.31f, 0.35f), frameT * 0.78f);
                        }
                        if (oxideScale > 0.001f)
                            c = Color.Lerp(c, new Color(0.30f, 0.28f, 0.27f), oxideScale * 0.34f);
                        if (rustSpeck > 0.001f)
                            c = Color.Lerp(c, new Color(0.48f, 0.30f, 0.19f), rustSpeck * 0.46f);

                        if (dTop < 4.0f)
                        {
                            float barT = Mathf.Clamp01((4.0f - dTop) / 1.8f);
                            Color steelCrest = Color.Lerp(
                                hov ? new Color(0.96f, 0.98f, 1.00f) : new Color(0.89f, 0.92f, 0.96f),
                                hov ? new Color(0.85f, 0.89f, 0.94f) : new Color(0.78f, 0.82f, 0.87f),
                                u);
                            steelCrest = Color.Lerp(steelCrest, new Color(0.55f, 0.36f, 0.24f), rustSpeck * 0.55f);
                            c = Color.Lerp(c, steelCrest, barT * 0.90f);
                        }
                        else if (dBot < 2.6f)
                        {
                            c = Color.Lerp(c, new Color(0.20f, 0.23f, 0.26f), Mathf.Clamp01((2.6f - dBot) / 1.8f) * 0.84f);
                        }
                    }
                    else
                    {
                        // SELECTED STATE: Darkened blackened-titanium / gunmetal CNC plate preserving full brushed grain, bevels & subtle rust
                        Color cTop = new Color(0.27f, 0.30f, 0.34f);
                        Color cMid = new Color(0.20f, 0.22f, 0.25f);
                        Color cLow = new Color(0.14f, 0.16f, 0.19f);

                        c = vNorm > 0.50f
                            ? Color.Lerp(cMid, cTop, Smooth01(0.50f, 0.94f, vNorm))
                            : Color.Lerp(cLow, cMid, Smooth01(0.06f, 0.50f, vNorm));

                        float steelGrain = hairline * 0.048f + brush * 0.036f + microGrain * 0.030f + plateTone * 0.034f;
                        c.r += steelGrain * 0.92f;
                        c.g += steelGrain * 0.97f;
                        c.b += steelGrain * 1.05f;

                        if (edgeMin < 5.2f)
                        {
                            float frameT = Smooth01(5.2f, 3.6f, edgeMin);
                            c = Color.Lerp(c, new Color(0.12f, 0.14f, 0.17f), frameT * 0.88f);
                        }
                        if (edgeMin >= 4.4f && edgeMin <= 7.0f)
                        {
                            float grooveT = 1f - Mathf.Abs(edgeMin - 5.7f) / 1.3f;
                            c = Color.Lerp(c, new Color(0.06f, 0.07f, 0.09f), Mathf.Clamp01(grooveT) * 0.72f);
                        }
                        if (oxideScale > 0.001f)
                            c = Color.Lerp(c, new Color(0.13f, 0.12f, 0.11f), oxideScale * 0.45f);
                        if (rustSpeck > 0.001f)
                            c = Color.Lerp(c, new Color(0.36f, 0.22f, 0.14f), rustSpeck * 0.52f);

                        if (dTop < 2.2f)
                        {
                            float tRim = Mathf.Clamp01((2.2f - dTop) / 1.5f);
                            Color crestCol = Color.Lerp(new Color(0.46f, 0.50f, 0.56f), new Color(0.35f, 0.23f, 0.16f), rustSpeck * 0.65f);
                            c = Color.Lerp(c, crestCol, tRim * 0.76f);
                        }
                        else if (dBot < 2.2f)
                        {
                            float bRim = Mathf.Clamp01((2.2f - dBot) / 1.5f);
                            c = Color.Lerp(c, new Color(0.06f, 0.07f, 0.09f), bRim * 0.85f);
                        }
                    }

                    byte br = (byte)Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f);
                    byte bg = (byte)Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f);
                    byte bb = (byte)Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f);
                    byte ba = (byte)Mathf.RoundToInt(Mathf.Clamp01(cov) * 255f);
                    pixels[py * w + px] = new Color32(br, bg, bb, ba);
                }
            }

            createdTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "GFL2_RefitTab_ColdSteel_" + mode,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            createdTex.SetPixels32(pixels);
            createdTex.Apply(false, true);

            return Sprite.Create(createdTex, new Rect(0, 0, w, h), pivot, ppu, 0, SpriteMeshType.FullRect, border);
        }

        private static void EnsureCaptionBevelBackplate(TMP_Text caption, Color backColor, Vector2 offset)
        {
            if (caption == null || caption.transform.parent == null) return;
            var parent = caption.transform.parent;
            const string backName = "GFL2_CaptionBevelShadow";
            var existing = parent.Find(backName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            var cloneGo = Object.Instantiate(caption.gameObject, parent, false);
            cloneGo.name = backName;
            foreach (var loc in cloneGo.GetComponents<LocalizedText>()) Object.DestroyImmediate(loc);
            foreach (var le in cloneGo.GetComponents<LayoutElement>()) Object.DestroyImmediate(le);
            var addLe = cloneGo.AddComponent<LayoutElement>();
            addLe.ignoreLayout = true;

            var cloneTmp = cloneGo.GetComponent<TMP_Text>();
            if (cloneTmp != null)
            {
                cloneTmp.text = RefitTabText;
                cloneTmp.color = backColor;
                cloneTmp.raycastTarget = false;
            }

            var srcRt = caption.rectTransform;
            var dstRt = cloneGo.GetComponent<RectTransform>();
            dstRt.anchorMin = srcRt.anchorMin;
            dstRt.anchorMax = srcRt.anchorMax;
            dstRt.pivot = srcRt.pivot;
            dstRt.sizeDelta = srcRt.sizeDelta;
            dstRt.anchoredPosition = srcRt.anchoredPosition + offset;
            dstRt.SetSiblingIndex(caption.transform.GetSiblingIndex());
        }

        internal sealed class RefitTabHoverPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public RefitTabHoverPolish(IntPtr ptr) : base(ptr) { }
            internal Image NormalIcon;
            internal TMP_Text NormalCaption;
            internal Image FallbackBg;
            internal Sprite IdleSprite;
            internal Sprite HoverSprite;
            internal Color IdleIconColor;
            internal Color HoverIconColor;
            internal Color IdleTextColor;
            internal Color HoverTextColor;

            public void OnPointerEnter(PointerEventData eventData) { SetHovered(true); }
            public void OnPointerExit(PointerEventData eventData) { SetHovered(false); }
            private void OnDisable() { SetHovered(false); }

            private void SetHovered(bool hovered)
            {
                if (NormalIcon != null) NormalIcon.color = hovered ? HoverIconColor : IdleIconColor;
                if (NormalCaption != null) NormalCaption.color = hovered ? HoverTextColor : IdleTextColor;
                if (FallbackBg != null && IdleSprite != null && HoverSprite != null)
                    FallbackBg.sprite = hovered ? HoverSprite : IdleSprite;
            }
        }

        private static void CopyRectTransform(RectTransform src, RectTransform dst)
        {
            if (src == null || dst == null) return;
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.sizeDelta = src.sizeDelta;
            dst.anchoredPosition = src.anchoredPosition;
            dst.offsetMin = src.offsetMin;
            dst.offsetMax = src.offsetMax;
            dst.localScale = src.localScale;
        }

        private void ApplyRefitTabMetallicTheme(global::Tab targetTab, GameObject tabSlot, Sprite iconSprite, global::Tab referenceNeighborTab = null)
        {
            if (targetTab == null || tabSlot == null) return;

            var normalRoot = targetTab._normalVersion;
            var selectedRoot = targetTab._selectedVersion;
            var normalIcon = normalRoot != null ? normalRoot.transform.Find("Icon")?.GetComponent<Image>() : null;
            var selectedIcon = selectedRoot != null ? selectedRoot.transform.Find("Icon")?.GetComponent<Image>() : null;

            GameObject idleContainer = targetTab._idleGraphic != null
                ? targetTab._idleGraphic
                : (normalRoot != null ? normalRoot.transform.Find("Background")?.gameObject : null);
            GameObject hoverContainer = targetTab._hoverGraphic != null
                ? targetTab._hoverGraphic
                : (normalRoot != null ? normalRoot.transform.Find("Hover")?.gameObject : null);
            GameObject selBgContainer = selectedRoot != null
                ? (selectedRoot.transform.Find("Background")?.gameObject ?? selectedRoot)
                : null;

            Image initNormalBg = idleContainer != null
                ? (idleContainer.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(idleContainer, normalIcon))
                : FindTabBackgroundImage(normalRoot, normalIcon);
            Image initSelectedBg = selBgContainer != null
                ? (selBgContainer.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(selBgContainer, selectedIcon))
                : null;

            Sprite refNormalSprite = initNormalBg != null ? initNormalBg.sprite : null;
            Sprite refSelectedSprite = initSelectedBg != null ? initSelectedBg.sprite : null;
            if (referenceNeighborTab != null)
            {
                var refNormRoot = referenceNeighborTab._normalVersion;
                var refSelRoot = referenceNeighborTab._selectedVersion;
                var refNormIcon = refNormRoot != null ? refNormRoot.transform.Find("Icon")?.GetComponent<Image>() : null;
                var refSelIcon = refSelRoot != null ? refSelRoot.transform.Find("Icon")?.GetComponent<Image>() : null;
                GameObject refIdleCont = referenceNeighborTab._idleGraphic != null
                    ? referenceNeighborTab._idleGraphic
                    : (refNormRoot != null ? refNormRoot.transform.Find("Background")?.gameObject : null);
                GameObject refHoverCont = referenceNeighborTab._hoverGraphic != null
                    ? referenceNeighborTab._hoverGraphic
                    : (refNormRoot != null ? refNormRoot.transform.Find("Hover")?.gameObject : null);
                GameObject refSelBgCont = refSelRoot != null
                    ? (refSelRoot.transform.Find("Background")?.gameObject ?? refSelRoot)
                    : null;

                Image refNormOutline = refIdleCont != null
                    ? (refIdleCont.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(refIdleCont, refNormIcon))
                    : FindTabBackgroundImage(refNormRoot, refNormIcon);
                Image refSelOutline = refSelBgCont != null
                    ? (refSelBgCont.transform.Find("Outline")?.GetComponent<Image>() ?? FindTabBackgroundImage(refSelBgCont, refSelIcon))
                    : null;

                if (refNormRoot != null && normalRoot != null)
                    CopyRectTransform(refNormRoot.GetComponent<RectTransform>(), normalRoot.GetComponent<RectTransform>());
                if (refSelRoot != null && selectedRoot != null)
                    CopyRectTransform(refSelRoot.GetComponent<RectTransform>(), selectedRoot.GetComponent<RectTransform>());
                if (refIdleCont != null && idleContainer != null)
                    CopyRectTransform(refIdleCont.GetComponent<RectTransform>(), idleContainer.GetComponent<RectTransform>());
                if (refHoverCont != null && hoverContainer != null)
                    CopyRectTransform(refHoverCont.GetComponent<RectTransform>(), hoverContainer.GetComponent<RectTransform>());
                if (refSelBgCont != null && selBgContainer != null && refSelBgCont != refSelRoot && selBgContainer != selectedRoot)
                    CopyRectTransform(refSelBgCont.GetComponent<RectTransform>(), selBgContainer.GetComponent<RectTransform>());

                if (refNormOutline != null)
                {
                    if (initNormalBg != null) CopyRectTransform(refNormOutline.rectTransform, initNormalBg.rectTransform);
                    var hovOutline = hoverContainer != null ? hoverContainer.transform.Find("Outline")?.GetComponent<Image>() : null;
                    if (hovOutline != null) CopyRectTransform(refNormOutline.rectTransform, hovOutline.rectTransform);
                    if (refNormOutline.sprite != null) refNormalSprite = refNormOutline.sprite;
                }
                if (refSelOutline != null)
                {
                    if (initSelectedBg != null) CopyRectTransform(refSelOutline.rectTransform, initSelectedBg.rectTransform);
                    if (refSelOutline.sprite != null) refSelectedSprite = refSelOutline.sprite;
                }
                if (refNormIcon != null && normalIcon != null)
                    CopyRectTransform(refNormIcon.rectTransform, normalIcon.rectTransform);
                if (refSelIcon != null && selectedIcon != null)
                    CopyRectTransform(refSelIcon.rectTransform, selectedIcon.rectTransform);
            }

            if (metallicNormalSprite == null)
            {
                metallicNormalSprite = TryLoadThemeTabSprite("tab_refit_bg_idle.png", out metallicNormalTex)
                    ?? SynthesizeMetallicTabSprite(refNormalSprite, 0, out metallicNormalTex);
            }
            if (metallicHoverSprite == null)
            {
                metallicHoverSprite = TryLoadThemeTabSprite("tab_refit_bg_hover.png", out metallicHoverTex)
                    ?? SynthesizeMetallicTabSprite(refNormalSprite, 1, out metallicHoverTex);
            }
            if (metallicSelectedSprite == null)
            {
                metallicSelectedSprite = TryLoadThemeTabSprite("tab_refit_bg_selected.png", out metallicSelectedTex)
                    ?? SynthesizeMetallicTabSprite(refSelectedSprite, 2, out metallicSelectedTex);
            }

            Image normalBg = ApplyStateTabBackground(idleContainer ?? normalRoot, metallicNormalSprite, normalIcon);
            Image hoverBg = ApplyStateTabBackground(hoverContainer, metallicHoverSprite, normalIcon);
            ApplyStateTabBackground(selBgContainer, metallicSelectedSprite, selectedIcon);

            if (normalBg != null && metallicNormalSprite != null)
            {
                // Point _targetImage directly to Normal/Background/Outline (never the disabled FillingMask/Filling)
                targetTab._targetImage = normalBg;
                NativeNormalSprite?.SetValue(targetTab, metallicNormalSprite);
                if (metallicHoverSprite != null) targetTab._hoverSprite = metallicHoverSprite;
            }

            // Idle & Hover = Bright forged CNC silver plate + crisp dark charcoal text/icon;
            // Selected     = Darkened gunmetal-titanium CNC plate + crisp pure white text/icon!
            Color idleIconCol = new Color(0.08f, 0.09f, 0.11f, 1f);
            Color hoverIconCol = new Color(0.03f, 0.04f, 0.06f, 1f);
            Color idleTextCol = new Color(0.07f, 0.08f, 0.10f, 1f);
            Color hoverTextCol = new Color(0.02f, 0.03f, 0.05f, 1f);
            Color selIconCol = new Color(0.93f, 0.96f, 0.99f, 1f);
            Color selTextCol = new Color(0.95f, 0.98f, 1.00f, 1f);
            Vector2 refitIconSize = new Vector2(28f, 18f);

            TMP_Text normalCaption = null;
            if (normalRoot != null)
            {
                foreach (var t in normalRoot.GetComponentsInChildren<TMP_Text>(true))
                    if (t != null && t.name != "GFL2_CaptionBevelShadow") { normalCaption = t; break; }
                if (normalCaption != null)
                {
                    normalCaption.color = idleTextCol;
                    ExiliumTypography.SetCaption(normalCaption, ExiliumTypography.UiFont(normalCaption.font));
                    EnsureCaptionBevelBackplate(normalCaption, new Color(0.95f, 0.97f, 0.99f, 0.56f), new Vector2(0f, -0.8f));
                }
                if (normalIcon != null)
                {
                    normalIcon.rectTransform.sizeDelta = refitIconSize;
                    if (iconSprite != null) { normalIcon.sprite = iconSprite; normalIcon.preserveAspect = true; }
                    normalIcon.color = idleIconCol;
                    var sh = normalIcon.GetComponent<Shadow>();
                    if (sh != null) sh.enabled = false;
                }
            }

            if (selectedRoot != null)
            {
                TMP_Text selectedCaption = null;
                foreach (var t in selectedRoot.GetComponentsInChildren<TMP_Text>(true))
                    if (t != null && t.name != "GFL2_CaptionBevelShadow") { selectedCaption = t; break; }
                if (selectedCaption != null)
                {
                    selectedCaption.color = selTextCol;
                    ExiliumTypography.SetCaption(selectedCaption, ExiliumTypography.UiFont(selectedCaption.font));
                    EnsureCaptionBevelBackplate(selectedCaption, new Color(0.04f, 0.05f, 0.07f, 0.92f), new Vector2(1f, -1f));
                }
                if (selectedIcon != null)
                {
                    selectedIcon.rectTransform.sizeDelta = refitIconSize;
                    if (iconSprite != null) { selectedIcon.sprite = iconSprite; selectedIcon.preserveAspect = true; }
                    selectedIcon.color = selIconCol;
                    var selSh = selectedIcon.GetComponent<Shadow>() ?? selectedIcon.gameObject.AddComponent<Shadow>();
                    selSh.enabled = true;
                    selSh.effectColor = new Color(0.04f, 0.05f, 0.07f, 0.92f);
                    selSh.effectDistance = new Vector2(1f, -1f);
                }
            }

            var polish = tabSlot.GetComponent<RefitTabHoverPolish>() ?? tabSlot.AddComponent<RefitTabHoverPolish>();
            polish.NormalIcon = normalIcon;
            polish.NormalCaption = normalCaption;
            polish.FallbackBg = (targetTab._targetImage == null && hoverContainer == null) ? normalBg : null;
            polish.IdleSprite = metallicNormalSprite;
            polish.HoverSprite = metallicHoverSprite;
            polish.IdleIconColor = idleIconCol;
            polish.HoverIconColor = hoverIconCol;
            polish.IdleTextColor = idleTextCol;
            polish.HoverTextColor = hoverTextCol;
        }

        private void Register(InventoryScreen target, InventoryScreen.InventoryScreenController navigation)
        {
            if (screen != target) Detach();
            bool available = !navigation.InRaid && !navigation.IsInventoryBlocked;
            tabAvailable = available;
            awaitingInitialTabShow = true;
            awaitingInitialTabSince = Time.realtimeSinceStartup;
            deferredInitialRefitTab = false;

            // Always reset any prior Refitting Room / OverallScreen residue before InventoryScreen builds its TabGroup.
            ForceCleanExit(closeOverall: false);
            if (target != null && target._overallScreen != null && target._overallScreen.gameObject.activeSelf)
            {
                try { target._overallScreen.Close(); } catch { }
            }

            int requestedMode = ConsumePendingOpenMode();
            bool lastIsRefit = navigation.LastSelectedTab != null && navigation.LastSelectedTab.HasValue && navigation.LastSelectedTab.Value == TabId;
            if (available && requestedMode == 1)
                navigation.LastSelectedTab = TabId;
            else if (requestedMode == 2 && lastIsRefit)
                navigation.LastSelectedTab = EInventoryTab.Gear;
            else if (!available && lastIsRefit)
                navigation.LastSelectedTab = EInventoryTab.Gear;

            if (screen == target && slot != null && target._tabDictionary != null &&
                target._tabDictionary.TryGetValue(TabId, out var existing) && existing == tab)
            {
                if (target._tabDictionary.TryGetValue(EInventoryTab.Overall, out var currentOverall))
                {
                    overallTab = currentOverall;
                    if (controller == null)
                        controller = new NativePage(this, currentOverall);
                    else
                        controller.SetOriginalTab(currentOverall);
                }
                controller?.ForceReset();
                tab.Init(controller?.Cast<ITabController>());
                tab.UpdateVisual(false, false);
                slot.SetActive(available);
                tab.SetInteractable(available);
                return;
            }
            if (!available) return;
            if (screen == target) Detach();
            var tabs = target._tabDictionary;
            if (tabs == null || !tabs.TryGetValue(EInventoryTab.Gear, out var gear) ||
                !tabs.TryGetValue(EInventoryTab.Overall, out var overall) || !tabs.TryGetValue(EInventoryTab.Prestige, out var last)) return;
            if (tabs.ContainsKey(TabId)) throw new InvalidOperationException("Refitting Room tab identifier is already assigned.");

            screen = target;
            previous = tabs;
            var header = CommonAncestor(gear.transform, last.transform);
            var gearSlot = Gfl2Cast.As<RectTransform>(Branch(gear.transform, header));
            var lastSlot = Gfl2Cast.As<RectTransform>(Branch(last.transform, header));
            var before = Gfl2Cast.As<RectTransform>(Branch(tabs[EInventoryTab.Achievements].transform, header));
            if (gearSlot == null || lastSlot == null || before == null) throw new InvalidOperationException("Inventory navigation row has no layout.");
            slot = Object.Instantiate(gearSlot.gameObject, header, false);
            slot.name = "GFL2 Elmo Refitting Room Tab";
            var rect = Gfl2Cast.As<RectTransform>(slot.transform);
            rect.SetSiblingIndex(lastSlot.GetSiblingIndex() + 1);
            rect.sizeDelta = lastSlot.sizeDelta;
            rect.localScale = lastSlot.localScale;
            var srcLe = lastSlot.GetComponent<LayoutElement>();
            if (srcLe != null)
            {
                var dstLe = slot.GetComponent<LayoutElement>() ?? slot.AddComponent<LayoutElement>();
                dstLe.minWidth = srcLe.minWidth;
                dstLe.preferredWidth = srcLe.preferredWidth;
                dstLe.flexibleWidth = srcLe.flexibleWidth;
                dstLe.minHeight = srcLe.minHeight;
                dstLe.preferredHeight = srcLe.preferredHeight;
                dstLe.flexibleHeight = srcLe.flexibleHeight;
            }
            var layout = header.GetComponent<LayoutGroup>();
            if (layout == null || !layout.isActiveAndEnabled)
            {
                rect.anchorMin = lastSlot.anchorMin;
                rect.anchorMax = lastSlot.anchorMax;
                rect.pivot = lastSlot.pivot;
                rect.sizeDelta = lastSlot.sizeDelta;
                Vector3 step = lastSlot.localPosition - before.localPosition;
                rect.localPosition = lastSlot.localPosition + step;
            }
            tab = slot.GetComponentInChildren<global::Tab>(true);
            if (tab == null) throw new InvalidOperationException("Inventory tab template has no Tab component.");
            foreach (var label in slot.GetComponentsInChildren<LocalizedText>(true))
            {
                label.enabled = false;
                label.SetLabelText(RefitTabText);
            }
            RefreshTabLanguage();

            var refitSprite = GetOrLoadRefitTabSprite();
            if (refitSprite == null)
            {
                var clothing = target._overallScreen.PlayerModelWithStatsWindow._clothingPanel;
                var shirt = clothing != null ? clothing.transform.Find("Upper/Icon")?.GetComponent<Image>() : null;
                if (shirt != null) refitSprite = shirt.sprite;
            }
            ApplyRefitTabMetallicTheme(tab, slot, refitSprite, last);

            overallTab = overall;
            controller = new NativePage(this, overall);
            tab.Init(controller.Cast<ITabController>());
            tab.UpdateVisual(false, false);
            tab.SetInteractable(true);
            slot.SetActive(true);
            if (tab._targetImage != null && metallicNormalSprite != null)
            {
                NativeNormalSprite?.SetValue(tab, metallicNormalSprite);
                if (metallicHoverSprite != null) tab._hoverSprite = metallicHoverSprite;
            }
            tabSizing = header.GetComponent<TabSizeController>();
            tabElement = slot.GetComponent<TabElement>();
            if (tabSizing != null && tabElement != null)
            {
                int maxOrder = 0;
                var valEnum = tabs.Values.GetEnumerator();
                while (valEnum.MoveNext())
                {
                    var te = valEnum.Current?.GetComponent<TabElement>();
                    if (te != null && te.OrderNumber > maxOrder) maxOrder = te.OrderNumber;
                }
                tabElement.OrderNumber = maxOrder + 1;
                var sized = tabSizing._tabs;
                if (sized != null && sized.Count > 0 && !sized.Contains(tabElement))
                {
                    sized.Add(tabElement);
                    releaseSize = tabElement.OnLayoutUpdatedEvent.Subscribe((Il2CppSystem.Action)tabSizing.UpdateLayout);
                    if (tabElement.isActiveAndEnabled) tabSizing.UpdateLayout();
                }
            }
            var extended = new Il2CppSystem.Collections.Generic.Dictionary<EInventoryTab, global::Tab>();
            var tEnum = tabs.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Il2CppSystem.Collections.Generic.KeyValuePair<EInventoryTab, global::Tab>>>().GetEnumerator();
            while (tEnum.MoveNext()) extended[tEnum.Current.Key] = tEnum.Current.Value;
            extended[TabId] = tab;
            registered = extended.Cast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<EInventoryTab, global::Tab>>();
            target._tabDictionary = registered;
        }

        private static Transform CommonAncestor(Transform first, Transform second)
        {
            for (Transform t = first; t != null; t = t.parent)
                if (second.IsChildOf(t)) return t;
            return null;
        }

        private static Transform Branch(Transform leaf, Transform parent)
        {
            if (parent == null || leaf == null || leaf == parent) return null;
            while (leaf != null && leaf.parent != parent) leaf = leaf.parent;
            return leaf;
        }

        internal sealed class NativePage : Il2CppSystem.Object
        {
            public NativePage(IntPtr ptr) : base(ptr) { }
            private WardrobeUI owner;
            private global::Tab originalTab;
            private ITabController showing;

            internal bool IsShowing => showing != null;

            internal NativePage(WardrobeUI owner, global::Tab originalTab)
                : base(Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorPointer<NativePage>())
            {
                Il2CppInterop.Runtime.Injection.ClassInjector.DerivedConstructorBody(this);
                this.owner = owner;
                this.originalTab = originalTab;
            }

            internal void SetOriginalTab(global::Tab nextOriginalTab)
            {
                if (nextOriginalTab != null)
                    originalTab = nextOriginalTab;
            }

            internal void ForceReset()
            {
                showing = null;
            }

            public void Show()
            {
                var overallCtrl = originalTab != null ? Gfl2Cast.As<ITabController>(NativeController.GetValue(originalTab)) : null;
                if (overallCtrl == null)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] OverallTabController is not initialized yet; skipping premature refit show.");
                    owner.ForceCleanExit(closeOverall: false);
                    return;
                }

                if (showing != null && owner.IsOpen && owner.screen != null &&
                    owner.screen._overallScreen != null && owner.screen._overallScreen.gameObject.activeSelf)
                {
                    return;
                }

                showing = overallCtrl;
                bool overallShown = false;
                owner.inNativeShow = true;
                try
                {
                    overallCtrl.Show();
                    overallShown = true;
                    owner.Mount();
                }
                catch (Exception e)
                {
                    showing = null;
                    try { owner.Unmount(); } catch { }
                    if (overallShown)
                    {
                        try { overallCtrl.TryHide(); } catch { }
                    }
                    try { owner.tab?.UpdateVisual(false, false); } catch { }
                    Rendering.Plugin.Log.LogError("Opening refitting room page: " + e);
                }
                finally
                {
                    owner.inNativeShow = false;
                }
            }

            public Il2CppSystem.Threading.Tasks.Task<bool> TryHide()
            {
                var original = showing;
                showing = null;
                try
                {
                    if (owner.IsOpen)
                        ElmoV5SfxEngine.Play(ElmoSfx.HangarClose, 0.68f);
                }
                catch { }
                try
                {
                    owner.Unmount();
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] Error unmounting refitting room: " + e.Message);
                }

                try
                {
                    if (original != null)
                        return original.TryHide();
                    if (owner.screen != null && owner.screen._overallScreen != null &&
                        owner.screen._overallScreen.gameObject.activeSelf)
                    {
                        owner.screen._overallScreen.Close();
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] Error closing OverallScreen in TryHide: " + e.Message);
                }
                return Il2CppSystem.Threading.Tasks.Task.FromResult(true);
            }
        }

        private sealed class Visibility
        {
            private readonly CanvasGroup group;
            private readonly bool interactable, blocks;
            private readonly float alpha;
            internal Visibility(GameObject target, HashSet<CanvasGroup> addedGroups)
            {
                group = target.GetComponent<CanvasGroup>();
                if (group == null) { group = target.AddComponent<CanvasGroup>(); addedGroups.Add(group); }
                alpha = group.alpha;
                interactable = group.interactable;
                blocks = group.blocksRaycasts;
                group.alpha = 0;
                group.interactable = false;
                group.blocksRaycasts = false;
            }
            internal void SetVisible(bool show)
            {
                if (group == null) return;
                group.alpha = show ? 1f : 0f;
                group.interactable = show;
                group.blocksRaycasts = show;
            }
            internal void Restore()
            {
                if (group == null) return;
                group.alpha = alpha;
                group.interactable = interactable;
                group.blocksRaycasts = blocks;
            }
        }

        private void Mount()
        {
            Unmount();
            var overall = screen._overallScreen;
            var nextContentFrame = Gfl2Cast.As<RectTransform>(overall.transform);
            var model = overall.PlayerModelWithStatsWindow;
            previewFrame = Gfl2Cast.As<RectTransform>(model.transform);
            var back = overall._backButton.transform;
            var anchors = new Component[] { overall.OverallStatsPanel, overall._statsSpawn, overall._overallToggle,
                                            overall._pmcToggle, overall._scavToggle };
            var masks = new HashSet<RectTransform>();
            foreach (var anchor in anchors)
            {
                if (anchor == null) continue;
                var branch = anchor.transform;
                while (branch.parent != null && branch.parent != nextContentFrame &&
                       !previewFrame.IsChildOf(branch.parent) && !back.IsChildOf(branch.parent))
                    branch = branch.parent;
                if (!previewFrame.IsChildOf(branch) && !back.IsChildOf(branch) && Gfl2Cast.Is<RectTransform>(branch, out var r)) masks.Add(r);
            }
            regions = masks.ToArray();
            if (regions.Length == 0) throw new InvalidOperationException("Overall statistics layout is unavailable.");

            if (contentFrame != nextContentFrame && page != null)
                DestroyMountedPage();
            contentFrame = nextContentFrame;

            foreach (var r in regions) hidden.Add(new Visibility(r.gameObject, addedGroups));
            foreach (var decoration in new Component[] { model._shortStatsPanel, model._playerLevelPanel, model._sideImage,
                                                         model._prestigeImage, model._clothingPanel,
                                                         model._nicknameLabel, model._specialIcon, model._experienceLabel })
                if (decoration != null && decoration.gameObject.activeSelf) hidden.Add(new Visibility(decoration.gameObject, addedGroups));

            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            if (pendingRestoreOnNextMount)
            {
                pendingRestoreOnNextMount = false;
                showingCustomPreviewProfile = true;
                RestoreOwnModelViewIfOverridden();
            }

            if (host != null && page != null)
            {
                // Fast O(1) remount: reuse warm sub-Canvas + 150+ GPU textures in <1ms without re-decoding PNGs!
                host.gameObject.SetActive(true);
                host.SetAsLastSibling();
                mounted = true;
                PositionContent(force: true);
                page.OnRemounted();
                return;
            }

            host = new GameObject("GFL2 Refitting Room Content", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>(), Il2CppInterop.Runtime.Il2CppType.Of<LayoutElement>()).GetComponent<RectTransform>();
            host.SetParent(contentFrame, false);
            host.SetAsLastSibling();
            host.GetComponent<LayoutElement>().ignoreLayout = true;
            host.anchorMin = host.anchorMax = host.pivot = Vector2.zero;
            Canvas.ForceUpdateCanvases();
            mounted = true;
            PositionContent(force: true);
            try
            {
                page = new WardrobePage(plugin, host);
            }
            catch
            {
                DestroyMountedPage();
                throw;
            }
        }

        private Rect BoundsInFrame(RectTransform rect)
        {
            rect.GetWorldCorners(corners);
            Vector2 min = contentFrame.InverseTransformPoint(corners[0]), max = min;
            for (int i = 1; i < corners.Length; ++i)
            {
                Vector2 p = contentFrame.InverseTransformPoint(corners[i]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private void PositionContent(bool force = false)
        {
            var bounds = contentFrame.rect;
            if (!force && Screen.width == lastPosScreenW && Screen.height == lastPosScreenH &&
                (bounds.size - lastPosContentSize).sqrMagnitude < 0.05f)
                return;
            lastPosScreenW = Screen.width;
            lastPosScreenH = Screen.height;
            lastPosContentSize = bounds.size;

            Rect right = BoundsInFrame(regions[0]);
            for (int i = 1; i < regions.Length; ++i)
            {
                Rect other = BoundsInFrame(regions[i]);
                right = Rect.MinMaxRect(Mathf.Min(right.xMin, other.xMin), Mathf.Min(right.yMin, other.yMin),
                                        Mathf.Max(right.xMax, other.xMax), Mathf.Max(right.yMax, other.yMax));
            }
            // Native EFT half-screen split: left ~28% keeps EFT's live rotatable 3D PlayerModelView stage,
            // while the right ~72% hosts the Elmo Refitting Room UI cleanly!
            float left = Mathf.Max(bounds.xMin, right.xMin);
            float playerEdge = BoundsInFrame(previewFrame).xMax;
            if (playerEdge > left && playerEdge < bounds.xMax - bounds.width * .25f) left = playerEdge;
            float bottom = Mathf.Max(bounds.yMin, right.yMin);
            Vector2 position = new Vector2(left - bounds.xMin, bottom - bounds.yMin);
            Vector2 size = new Vector2(Mathf.Max(1f, Mathf.Min(bounds.xMax, right.xMax) - left),
                                       Mathf.Max(1f, Mathf.Min(bounds.yMax, right.yMax) - bottom));
            if ((host.anchoredPosition - position).sqrMagnitude > .01f) host.anchoredPosition = position;
            if ((host.sizeDelta - size).sqrMagnitude > .01f) host.sizeDelta = size;
        }

        private void RefreshTabLanguage()
        {
            tabLanguageRevision = ExiliumLanguage.Revision;
            foreach (var label in slot.GetComponentsInChildren<TMP_Text>(true))
            {
                ExiliumTypography.SetCaption(label, ExiliumTypography.UiFont(label.font));
                label.text = RefitTabText;
            }
        }

        internal void Tick()
        {
            if (slot != null && tabLanguageRevision != ExiliumLanguage.Revision) RefreshTabLanguage();
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            while (pendingStageActions.TryDequeue(out var act))
            {
                try { act?.Invoke(); }
                catch (Exception e) { Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] Stage preview callback warning: " + e.Message); }
            }
            if (awaitingInitialTabShow &&
                (screen == null || !screen.isActiveAndEnabled || Time.realtimeSinceStartup - awaitingInitialTabSince > 1.5f))
            {
                awaitingInitialTabShow = false;
                deferredInitialRefitTab = false;
            }
            if (!mounted || page == null) return;
            if (host == null || screen == null || !screen.isActiveAndEnabled || !host.gameObject.activeInHierarchy)
            {
                ForceCleanExit(closeOverall: false);
                return;
            }
            PositionContent(force: false);
            page.Tick();
        }

        internal void LateTick()
        {
            if (!mounted || page == null || host == null || screen == null || !screen.isActiveAndEnabled || !host.gameObject.activeInHierarchy)
                return;
            page.LateTick();
        }

        internal void ShowVanillaEnemyPreview(string roleKey)
        {
            string normalized = (roleKey ?? "").Trim();
            if (normalized.StartsWith("role.", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(5);
            if (string.IsNullOrEmpty(normalized))
                normalized = "assault";

            if (showingCustomPreviewProfile && string.Equals(activeCustomPreviewRole, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            int reqVer = ++previewRequestVersion;
            showingCustomPreviewProfile = true;
            activeCustomPreviewRole = normalized;

            if (cachedVanillaEnemyProfiles.TryGetValue(normalized, out var cachedProfile) && cachedProfile != null)
            {
                ApplyProfileToModelView(cachedProfile, isVanillaEnemy: true);
                return;
            }

            _ = FetchAndShowVanillaEnemyAsync(normalized, reqVer);
        }

        private async Task FetchAndShowVanillaEnemyAsync(string normalizedRole, int reqVer)
        {
            try
            {
                string reqJson = JsonConvert.SerializeObject(new EnemyPreviewRequestPayload
                {
                    protocol = 1,
                    roleKey = normalizedRole
                });
                string respJson = await RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/preview-enemy", reqJson);

                void FinishOnMainThread()
                {
                    if (reqVer != previewRequestVersion || !IsOpen)
                        return;
                    if (string.IsNullOrEmpty(respJson))
                        return;

                    var resp = JsonConvert.DeserializeObject<EnemyPreviewResponsePayload>(respJson);
                    if (resp == null || string.IsNullOrEmpty(resp.profileJson))
                        return;

                    var descriptor = WardrobeIl2CppCompat.ParseEftJson<ProfileDescriptor>(resp.profileJson);
                    if (descriptor == null)
                        return;

                    var enemyProfile = new Profile(descriptor);
                    CustomizationFallback.SanitizeProfile(enemyProfile);
                    AppearanceLifecycle.RememberProfileRole(enemyProfile);
                    plugin?.RegisterVanillaPreviewProfile(enemyProfile.Id);
                    cachedVanillaEnemyProfiles[normalizedRole] = enemyProfile;
                    ApplyProfileToModelView(enemyProfile, isVanillaEnemy: true);
                }

                if (mainThreadId != 0 && Thread.CurrentThread.ManagedThreadId != mainThreadId)
                    pendingStageActions.Enqueue(FinishOnMainThread);
                else
                    FinishOnMainThread();
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Wardrobe] Vanilla enemy 3D preview load failed (" + normalizedRole + "): " + e.GetBaseException().Message);
            }
        }

        internal bool RestoreOwnModelViewIfOverridden()
        {
            previewRequestVersion++;
            activeCustomPreviewRole = null;
            if (!showingCustomPreviewProfile)
                return false;

            showingCustomPreviewProfile = false;
            var ownRaw = CurrentPmcProfile ?? plugin?.CurrentProfile();
            var ownProfile = plugin != null ? plugin.PresentedProfile(ownRaw) : ownRaw;
            if (ownProfile == null || !ApplyProfileToModelView(ownProfile, isVanillaEnemy: false))
                pendingRestoreOnNextMount = true;
            return true;
        }

        private bool ApplyProfileToModelView(Profile targetProfile, bool isVanillaEnemy)
        {
            if (targetProfile == null || screen == null || screen._overallScreen == null)
                return false;
            var modelWin = screen._overallScreen.PlayerModelWithStatsWindow;
            var pmv = modelWin != null ? modelWin._playerModelView : null;
            if (pmv == null || !pmv.gameObject.activeInHierarchy)
                return false;

            var cam = pmv.GetComponentInChildren<Camera>(true);
            if (isVanillaEnemy && cam != null)
                DefaultPortraitFraming.Native(cam);

            var showTask = pmv.Show(targetProfile, null, () =>
            {
                try
                {
                    if (modelWin != null && pmv != null && pmv.ModelPlayerPoser != null && modelWin._rotator != null)
                        modelWin._rotator.Init(pmv.ModelPlayerPoser.transform);
                    var viewCam = pmv != null ? pmv.GetComponentInChildren<Camera>(true) : null;
                    if (isVanillaEnemy)
                    {
                        if (viewCam != null) DefaultPortraitFraming.Native(viewCam);
                    }
                    else if (pmv != null)
                    {
                        DefaultPortraitFraming.Open(pmv);
                    }
                    plugin?.ForceImmediateRefresh();
                }
                catch { }
            }, 0f, null, true);

            showTask?.ContinueWith((Il2CppSystem.Action<Il2CppSystem.Threading.Tasks.Task>)(t => { var _ = t?.Exception; }));
            return true;
        }

        internal void Open()
        {
            if (tab != null && tab.isActiveAndEnabled && tab.Interactable && !IsOpen) tab.HandlePointerClick(false);
        }

        internal void Close()
        {
            var targetOverall = overallTab;
            if (targetOverall == null && previous != null)
                previous.TryGetValue(EInventoryTab.Overall, out targetOverall);
            if (IsOpen && targetOverall != null) targetOverall.HandlePointerClick(false);
        }

        internal void ReleaseForBattleRaid()
        {
            if (!mounted && page != null)
                DestroyMountedPage();
        }

        private void Unmount()
        {
            mounted = false;
            page?.OnSuspended();
            RestoreOwnModelViewIfOverridden();
            if (host != null) host.gameObject.SetActive(false);
            for (int i = hidden.Count - 1; i >= 0; --i) hidden[i].Restore();
            hidden.Clear();
            if (Rendering.RaidWorldReady.IsBattleRaid)
                DestroyMountedPage();
        }

        private void DestroyMountedPage()
        {
            mounted = false;
            page?.Dispose();
            page = null;
            if (host != null) { host.gameObject.SetActive(false); Object.Destroy(host.gameObject); }
            host = null;
            lastPosScreenW = -1;
            lastPosScreenH = -1;
        }

        private void Detach()
        {
            Unmount();
            DestroyMountedPage();
            foreach (var added in addedGroups)
                if (added != null) Object.Destroy(added);
            addedGroups.Clear();
            releaseSize?.Invoke();
            releaseSize = null;
            if (tabSizing != null && tabElement != null)
            {
                tabSizing._tabs?.Remove(tabElement);
            }
            tabSizing = null;
            tabElement = null;
            if (screen != null && previous != null && tab != null)
            {
                var group = Gfl2Cast.As<TabGroup>(NativeGroup.GetValue(screen));
                if (group != null && group._tabs.Contains(tab))
                {
                    tab.OnSelectionChanged -= group.SelectionChangedHandler;
                    if (group._selectedTab == tab)
                    {
                        controller.TryHide();
                        var overview = previous[EInventoryTab.Overall];
                        if (screen.isActiveAndEnabled) group.SelectTab(overview);
                        else group._selectedTab = overview;
                    }
                    group._tabs = group._tabs.Where(item => item != tab).ToArray();
                }
                var live = screen._tabDictionary;
                if (WardrobeIl2CppCompat.SameNative(live, registered)) screen._tabDictionary = previous;
                else if (live != null && live.TryGetValue(TabId, out var owned) && owned == tab)
                {
                    var trimmed = new Il2CppSystem.Collections.Generic.Dictionary<EInventoryTab, global::Tab>();
                    var lEnum = live.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Il2CppSystem.Collections.Generic.KeyValuePair<EInventoryTab, global::Tab>>>().GetEnumerator();
                    while (lEnum.MoveNext())
                        if (lEnum.Current.Key != TabId) trimmed[lEnum.Current.Key] = lEnum.Current.Value;
                    screen._tabDictionary = trimmed.Cast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<EInventoryTab, global::Tab>>();
                }
            }
            if (slot != null) { slot.SetActive(false); Object.Destroy(slot); }
            slot = null;
            tab = null;
            overallTab = null;
            screen = null;
            registered = previous = null;
            controller = null;
            tabAvailable = false;
            awaitingInitialTabShow = false;
            deferredInitialRefitTab = false;
            inNativeShow = false;
        }

        public void Dispose()
        {
            Detach();
            if (customTabIconSprite != null) Object.Destroy(customTabIconSprite);
            if (customTabIconTex != null) Object.Destroy(customTabIconTex);
            if (metallicNormalSprite != null) Object.Destroy(metallicNormalSprite);
            if (metallicHoverSprite != null) Object.Destroy(metallicHoverSprite);
            if (metallicSelectedSprite != null) Object.Destroy(metallicSelectedSprite);
            if (metallicNormalTex != null) Object.Destroy(metallicNormalTex);
            if (metallicHoverTex != null) Object.Destroy(metallicHoverTex);
            if (metallicSelectedTex != null) Object.Destroy(metallicSelectedTex);
            customTabIconSprite = null;
            customTabIconTex = null;
            metallicNormalSprite = metallicHoverSprite = metallicSelectedSprite = null;
            metallicNormalTex = metallicHoverTex = metallicSelectedTex = null;
            if (current == this) current = null;
        }
    }
}
