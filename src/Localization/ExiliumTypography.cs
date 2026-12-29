using System;
using System.IO;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.TextCore.LowLevel;
using FontList = Il2CppSystem.Collections.Generic.List<TMPro.TMP_FontAsset>;

// Compiled into both client plugins. Each owns its fonts and fallback tables.
internal static class ExiliumTypography
{
    private const string Chinese = "看板舰桥唱片机电子幻境与霓虹灯翡图萨整备室护航编队芙铃科谢尼娅曲目选择战局音乐地点：…ⅠⅡあシ";
    private const string Latin = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 /&.-";
    private const string Symbols = "♪▶";
    private static TMP_FontAsset menu, symbols, native;
    private static Font symbolSource;
    private static bool bakedBold;
    private static bool failed;
    private static string uiSource;

    internal static string LocalUiSource(TMP_FontAsset face) =>
        menu && face && menu == face ? uiSource : null;

    // A BOM can occur in the middle of a composed EFT location description.
    // Remove it before translation and measuring, including dynamic titles.
    internal static string Clean(string value) =>
        value != null && value.IndexOf('\uFEFF') >= 0 ? value.Replace("\uFEFF", "") : value;

    internal static string Display(string value) => Clean(ExiliumLanguage.Display(Clean(value)));

    // A physical bold face already has the requested weight in every language.
    internal static FontStyles Style(TMP_FontAsset font, bool emphasize) =>
        emphasize && (!bakedBold || !menu || font != menu)
            ? FontStyles.Bold : FontStyles.Normal;

    internal static string Emphasis(string value) =>
        Style(menu, true) == FontStyles.Bold ? "<b>" + value + "</b>" : value;

    internal static void SetCaption(TMP_Text label, TMP_FontAsset face)
    {
        if (face) label.font = face;
        label.fontStyle = (label.fontStyle & ~FontStyles.Bold) | Style(face, true);
    }

    internal static TMP_FontAsset UiFont(TMP_FontAsset original)
    {
        if (menu)
        {
            // Retain a stable last resort across labels. Only rebind when the
            // original scene's asset was unloaded, never to another mod face.
            if (!native && original && original != menu &&
                !(original.name ?? "").StartsWith("Exilium ", StringComparison.Ordinal))
                SetFallbacks(original);
            return menu;
        }
        if (failed && original == native) return original;
        failed = false;
        native = original;
        try
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
            // Load the installed face by file. In IL2CPP a family name can
            // silently resolve to a Latin-only alias even on Chinese Windows.
            // The installed Noto Sans SC variable face can default to Thin.
            // Prefer static bold faces, then regular ones, before that file.
            foreach (string file in new[] { "msyhbd.ttc", "Dengb.ttf", "msjhbd.ttc",
                "msyh.ttc", "Deng.ttf", "msjh.ttc", "simhei.ttf", "NotoSansSC-VF.ttf" })
            {
                menu = Load(Path.Combine(dir, file), Latin + Chinese, 2048);
                if (!menu) continue;
                uiSource = Path.Combine(dir, file);
                bakedBold = file == "msyhbd.ttc" || file == "Dengb.ttf" || file == "msjhbd.ttc";
                break;
            }
            if (!menu)
            {
                // Windows without the optional language fonts still needs
                // Latin telemetry, the jukebox symbols and EFT's own fallback.
                uiSource = null;
                menu = Load(Path.Combine(dir, "segoeuib.ttf"), Latin, 1024);
                bakedBold = menu;
                Debug.LogWarning("[ExiliumTypography] No complete local Chinese face. Chinese text will use the game fallback.");
                if (!menu) { failed = true; return original; }
            }
            // YaHei lacks both jukebox marks. A small separate atlas keeps
            // musical symbols out of the Chinese and English face selection.
            if (!menu.HasCharacter('♪', false, true) || !menu.HasCharacter('▶', false, true))
            {
                // The primary can be unloaded independently of this assembly's symbol atlas.
                if (!CanReuseSymbols())
                {
                    symbols = Load(Path.Combine(dir, "seguisym.ttf"), Symbols, 512, out symbolSource);
                    if (!symbols) symbols = Load(Path.Combine(dir, "seguiemj.ttf"), Symbols, 512, out symbolSource);
                }
            }
            else
            {
                symbols = null;
                symbolSource = null;
            }
            SetFallbacks(original);
            Debug.Log("[ExiliumTypography] UI font " + menu.name + ", symbols " + (symbols ? symbols.name : "default"));
        }
        catch (Exception ex)
        {
            failed = !menu;
            Debug.LogWarning("[ExiliumTypography] UI font setup: " + ex.Message);
        }
        return menu ? menu : original;
    }

    private static bool CanReuseSymbols()
    {
        if (!symbols || !symbolSource || !symbols.material || !symbols.material.shader) return false;
        var pages = symbols.atlasTextures;
        // A lookup hit alone cannot confirm the texture of a glyph on another page.
        return pages != null && pages.Length == 1 && pages[0] &&
            symbols.HasCharacter('♪', false, false) && symbols.HasCharacter('▶', false, false);
    }

    private static void SetFallbacks(TMP_FontAsset original)
    {
        var fallbacks = new FontList();
        if (symbols) fallbacks.Add(symbols);
        if (original && original != menu) fallbacks.Add(original);
        menu.fallbackFontAssetTable = fallbacks;
        native = original;
    }

    internal static TMP_FontAsset EnglishFont(TMP_FontAsset face, string file, TMP_FontAsset original)
    {
        if (!menu && original != face) UiFont(original);
        if (!face) face = Load(Path.Combine(ExiliumLanguage.Folder, "fonts", file), Latin, 1024);
        if (menu) original = menu;
        if (face && original && original != face)
        {
            var fallback = face.fallbackFontAssetTable;
            if (fallback != null && fallback.Count == 1 && fallback[0] == original) return face;
            face.fallbackFontAssetTable = new FontList();
            face.fallbackFontAssetTable.Add(original);
        }
        return face;
    }

    private static TMP_FontAsset Create(Font source, int size)
    {
        // EFT strips the mobile SDF shader from Resources. Borrow its
        // existing shader for creation only. Native TMP settings stay intact.
        var shader = native && native.material ? native.material.shader : Shader.Find("TextMeshPro/Mobile/Distance Field");
        var previous = ShaderUtilities.k_ShaderRef_MobileSDF;
        if (!previous && !shader) throw new InvalidOperationException("TMP distance field shader is not ready");
        if (!previous) ShaderUtilities.k_ShaderRef_MobileSDF = shader;
        try
        {
            // Preserve the original 90/9 Latin sampling. A single default
            // atlas fills up while browsing the roster and map descriptions.
            int pointSize = size == 2048 ? 72 : 90;
            return TMP_FontAsset.CreateFontAsset(source, pointSize, pointSize / 10, GlyphRenderMode.SDFAA,
                size, size, AtlasPopulationMode.Dynamic, true);
        }
        finally { if (!previous) ShaderUtilities.k_ShaderRef_MobileSDF = previous; }
    }

    private static TMP_FontAsset Load(string path, string sample, int size) =>
        Load(path, sample, size, out _);

    private static TMP_FontAsset Load(string path, string sample, int size, out Font source)
    {
        source = null;
        if (!File.Exists(path)) return null;
        TMP_FontAsset face = null;
        try
        {
            source = new Font(path);
            face = Create(source, size);
            if (!face || !face.material || !face.material.shader)
                throw new InvalidDataException("Missing TMP material or shader");
            if (!face.TryAddCharacters(sample, out _))
                throw new InvalidDataException("Incomplete glyph coverage");
            face.name = "Exilium " + Path.GetFileName(path);
            Object.DontDestroyOnLoad(source);
            Object.DontDestroyOnLoad(face);
            return face;
        }
        catch (Exception ex)
        {
            if (face)
            {
                var pages = face.atlasTextures;
                if (pages != null)
                    foreach (var page in pages)
                        if (page) Object.Destroy(page);
                if (face.material) Object.Destroy(face.material);
                Object.Destroy(face);
            }
            if (source) Object.Destroy(source);
            source = null;
            Debug.LogWarning("[ExiliumTypography] Unable to load " + Path.GetFileName(path) + ": " + ex.Message);
            return null;
        }
    }
}
