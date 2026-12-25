using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;

namespace Gfl2.MainMenu
{
    /// <summary>
    /// Loads and caches 2x Retina 1:1 RGBA UI module plates, frosted-glass stencil masks, icons,
    /// and a dynamic OS bold sans-serif TMP_FontAsset (Microsoft YaHei Bold / Segoe UI Semibold)
    /// so runtime telemetry numbers match baked commercial typography without EFT Bender distortion.
    /// </summary>
    internal static class V4SpriteBank
    {
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Texture2D> OwnedTextures = new List<Texture2D>();
        private static string _uiDir;
        private static TMP_FontAsset _modernBoldFont;
        private static bool _fontAttempted;

        public static void EnsureInitialized(string pluginDir)
        {
            if (string.IsNullOrEmpty(pluginDir)) return;
            string candidate = Path.Combine(pluginDir, "Assets", "ui_v4");
            if (!string.Equals(_uiDir, candidate, StringComparison.OrdinalIgnoreCase))
                _uiDir = candidate;
        }

        public static TMP_FontAsset GetModernBoldFont(TMP_FontAsset eftFallback)
        {
            if (_modernBoldFont != null)
                return _modernBoldFont;
            if (_fontAttempted)
                return eftFallback;
            _fontAttempted = true;

            try
            {
                // BSG strips TMP Resources/Shaders into bundles, leaving ShaderUtilities.k_ShaderRef_MobileSDF null
                // so TMP_FontAsset.CreateFontAsset throws ArgumentNullException(shader) unless seeded from eftFallback!
                Shader sdfShader = eftFallback != null && eftFallback.material != null
                    ? eftFallback.material.shader
                    : Shader.Find("TextMeshPro/Mobile/Distance Field");
                if (sdfShader != null)
                {
                    ShaderUtilities.k_ShaderRef_MobileSDF = sdfShader;
                    ShaderUtilities.k_ShaderRef_MobileBitmap = sdfShader;
                }

                string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (string.IsNullOrEmpty(fontsDir))
                    fontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

                var candidateFactories = new List<(Func<Font> create, string label)>
                {
                    (() => Font.CreateDynamicFontFromOSFont(
                        new[] { "Microsoft YaHei Bold", "Microsoft YaHei UI Bold", "Microsoft YaHei", "SimHei" }, 36),
                        "OS:MicrosoftYaHeiBold")
                };

                foreach (string fn in new[] { "msyhbd.ttc", "NotoSansSC-VF.ttf", "segoeuib.ttf", "msyh.ttc" })
                {
                    string fp = Path.Combine(fontsDir, fn);
                    if (File.Exists(fp))
                        candidateFactories.Add((() => new Font(fp), "File:" + fn));
                }

                TMP_FontAsset primaryTmp = null;
                string loadedPrimaryName = null;
                foreach (var item in candidateFactories)
                {
                    Font font = item.create();
                    if (font == null) continue;
                    var candidate = TMP_FontAsset.CreateFontAsset(font);
                    if (candidate != null && candidate.TryAddCharacters("0123456789,Lv.pxfield()[]", out _))
                    {
                        primaryTmp = candidate;
                        loadedPrimaryName = item.label;
                        break;
                    }
                    DestroyFailedFontAsset(candidate, font);
                }

                if (primaryTmp != null)
                {
                    primaryTmp.name = "ElmoV4_ModernBoldDynamicTMP";
                    if (primaryTmp.fallbackFontAssetTable == null)
                        primaryTmp.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();

                    if (!primaryTmp.TryAddCharacters("看板闪电模组邮件纯享设置退出手册", out _))
                    {
                        var dynCjk = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei Bold", "Microsoft YaHei", "SimHei" }, 36);
                        if (dynCjk != null)
                        {
                            var cjkTmp = TMP_FontAsset.CreateFontAsset(dynCjk);
                            if (cjkTmp != null && cjkTmp.TryAddCharacters("看板闪电模组邮件手册", out _))
                                primaryTmp.fallbackFontAssetTable.Add(cjkTmp);
                            else
                                DestroyFailedFontAsset(cjkTmp, dynCjk);
                        }
                    }

                    if (eftFallback != null)
                        primaryTmp.fallbackFontAssetTable.Add(eftFallback);

                    _modernBoldFont = primaryTmp;
                    Plugin.Log?.LogInfo("[ElmoMainMenu] Initialized OS Bold TMP font: " + loadedPrimaryName);
                    return _modernBoldFont;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[ElmoMainMenu] OS Bold TMP creation fallback: " + ex);
            }

            return eftFallback;
        }

        private static void DestroyFailedFontAsset(TMP_FontAsset asset, Font sourceFont)
        {
            if (asset != null)
            {
                if (asset.atlasTextures != null)
                {
                    for (int i = 0; i < asset.atlasTextures.Length; i++)
                        if (asset.atlasTextures[i] != null) UnityEngine.Object.Destroy(asset.atlasTextures[i]);
                }
                if (asset.material != null)
                    UnityEngine.Object.Destroy(asset.material);
                UnityEngine.Object.Destroy(asset);
            }
            if (sourceFont != null)
                UnityEngine.Object.Destroy(sourceFont);
        }

        public static Sprite Get(string fileName, Vector4 nineSliceBorder = default, float pixelsPerUnit = 100f)
        {
            string key = fileName + "|" + nineSliceBorder.x + "," + nineSliceBorder.y + "," + nineSliceBorder.z + "," + nineSliceBorder.w + "|" + pixelsPerUnit;
            if (Cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            if (string.IsNullOrEmpty(_uiDir) && !string.IsNullOrEmpty(Plugin.PluginDir))
                _uiDir = Path.Combine(Plugin.PluginDir, "Assets", "ui_v4");

            if (string.IsNullOrEmpty(_uiDir))
                return null;

            try
            {
                if (!TextureCache.TryGetValue(fileName, out var tex) || tex == null)
                {
                    string fullPath = Path.Combine(_uiDir, fileName);
                    if (!File.Exists(fullPath))
                    {
                        Plugin.Log?.LogWarning("[ElmoMainMenu] Missing V4 UI sprite: " + fullPath);
                        return null;
                    }

                    byte[] bytes = File.ReadAllBytes(fullPath);
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true);
                    tex.ignoreMipmapLimit = true;
                    if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: false))
                    {
                        UnityEngine.Object.Destroy(tex);
                        return null;
                    }

                    tex.name = "ElmoV4_" + Path.GetFileNameWithoutExtension(fileName);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 4;
                    tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
                    OwnedTextures.Add(tex);
                    TextureCache[fileName] = tex;
                }

                var sp = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f),
                    pixelsPerUnit,
                    0u,
                    SpriteMeshType.FullRect,
                    nineSliceBorder);
                sp.name = tex.name + "_Sprite";
                Cache[key] = sp;
                return sp;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError("[ElmoMainMenu] Error loading V4 UI sprite " + fileName + ": " + ex.Message);
                return null;
            }
        }

        public static Sprite GetSlicedPill(string fileName)
        {
            return Get(fileName, new Vector4(36f, 26f, 36f, 26f), 265f);
        }

        public static Sprite GetSlicedCalloutBox()
        {
            return Get("v4_callout_box.png", new Vector4(44f, 40f, 44f, 40f), 280f);
        }

        public static Sprite GetSlicedTopBar()
        {
            return Get("v4_top_left_bar.png", new Vector4(52f, 20f, 72f, 20f), 175f);
        }
    }
}
