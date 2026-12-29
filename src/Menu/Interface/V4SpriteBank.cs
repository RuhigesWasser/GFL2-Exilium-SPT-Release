using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Gfl2.MainMenu
{
    /// <summary>
    /// Loads and caches UI module plates, frosted-glass stencil masks and icons.
    /// </summary>
    internal static class V4SpriteBank
    {
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Texture2D> OwnedTextures = new List<Texture2D>();
        private static string _uiDir;

        public static void EnsureInitialized(string pluginDir)
        {
            if (string.IsNullOrEmpty(pluginDir)) return;
            string candidate = Path.Combine(pluginDir, "Assets", "ui_v4");
            if (!string.Equals(_uiDir, candidate, StringComparison.OrdinalIgnoreCase))
                _uiDir = candidate;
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
