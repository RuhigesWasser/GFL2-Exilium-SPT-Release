using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace Gfl2.MainMenu;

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
		if (!string.IsNullOrEmpty(pluginDir))
		{
			string text = Path.Combine(pluginDir, "Assets", "ui_v4");
			if (!string.Equals(_uiDir, text, StringComparison.OrdinalIgnoreCase))
			{
				_uiDir = text;
			}
		}
	}

	public static TMP_FontAsset GetModernBoldFont(TMP_FontAsset eftFallback)
	{
		if (_modernBoldFont != null)
		{
			return _modernBoldFont;
		}
		if (_fontAttempted)
		{
			return eftFallback;
		}
		_fontAttempted = true;
		try
		{
			Shader shader = ((eftFallback != null && eftFallback.material != null) ? eftFallback.material.shader : Shader.Find("TextMeshPro/Mobile/Distance Field"));
			if (shader != null)
			{
				BindingFlags bindingAttr = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
				typeof(ShaderUtilities).GetField("k_ShaderRef_MobileSDF", bindingAttr)?.SetValue(null, shader);
				typeof(ShaderUtilities).GetField("k_ShaderRef_MobileBitmap", bindingAttr)?.SetValue(null, shader);
			}
			string text = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
			if (string.IsNullOrEmpty(text))
			{
				text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
			}
			List<(Func<Font>, string)> list = new List<(Func<Font>, string)> { (() => Font.CreateDynamicFontFromOSFont(new string[4] { "Microsoft YaHei Bold", "Microsoft YaHei UI Bold", "Microsoft YaHei", "SimHei" }, 36), "OS:MicrosoftYaHeiBold") };
			string[] array = new string[4] { "msyhbd.ttc", "NotoSansSC-VF.ttf", "segoeuib.ttf", "msyh.ttc" };
			foreach (string text2 in array)
			{
				string fp = Path.Combine(text, text2);
				if (File.Exists(fp))
				{
					list.Add((() => new Font(fp), "File:" + text2));
				}
			}
			TMP_FontAsset tMP_FontAsset = null;
			string text3 = null;
			string missingCharacters;
			foreach (var item in list)
			{
				Font font = item.Item1();
				if (!(font == null))
				{
					TMP_FontAsset tMP_FontAsset2 = TMP_FontAsset.CreateFontAsset(font);
					if (tMP_FontAsset2 != null && tMP_FontAsset2.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789,.()[]", out missingCharacters))
					{
						tMP_FontAsset = tMP_FontAsset2;
						text3 = item.Item2;
						break;
					}
					DestroyFailedFontAsset(tMP_FontAsset2, font);
				}
			}
			if (tMP_FontAsset != null)
			{
				tMP_FontAsset.name = "ElmoV4_ModernBoldDynamicTMP";
				if (tMP_FontAsset.fallbackFontAssetTable == null)
				{
					tMP_FontAsset.fallbackFontAssetTable = new List<TMP_FontAsset>();
				}
				if (!tMP_FontAsset.TryAddCharacters("看板闪电模组邮件纯享设置退出手册", out missingCharacters))
				{
					Font font2 = Font.CreateDynamicFontFromOSFont(new string[3] { "Microsoft YaHei Bold", "Microsoft YaHei", "SimHei" }, 36);
					if (font2 != null)
					{
						TMP_FontAsset tMP_FontAsset3 = TMP_FontAsset.CreateFontAsset(font2);
						if (tMP_FontAsset3 != null && tMP_FontAsset3.TryAddCharacters("看板闪电模组邮件手册", out missingCharacters))
						{
							tMP_FontAsset.fallbackFontAssetTable.Add(tMP_FontAsset3);
						}
						else
						{
							DestroyFailedFontAsset(tMP_FontAsset3, font2);
						}
					}
				}
				if (eftFallback != null)
				{
					tMP_FontAsset.fallbackFontAssetTable.Add(eftFallback);
				}
				_modernBoldFont = tMP_FontAsset;
				Plugin.Log?.LogInfo("[ElmoMainMenu] Initialized OS Bold TMP font: " + text3);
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
				{
					if (asset.atlasTextures[i] != null)
					{
						UnityEngine.Object.Destroy(asset.atlasTextures[i]);
					}
				}
			}
			if (asset.material != null)
			{
				UnityEngine.Object.Destroy(asset.material);
			}
			UnityEngine.Object.Destroy(asset);
		}
		if (sourceFont != null)
		{
			UnityEngine.Object.Destroy(sourceFont);
		}
	}

	public static Sprite Get(string fileName, Vector4 nineSliceBorder = default(Vector4), float pixelsPerUnit = 100f)
	{
		string key = fileName + "|" + nineSliceBorder.x + "," + nineSliceBorder.y + "," + nineSliceBorder.z + "," + nineSliceBorder.w + "|" + pixelsPerUnit;
		if (Cache.TryGetValue(key, out var value) && value != null)
		{
			return value;
		}
		if (string.IsNullOrEmpty(_uiDir) && !string.IsNullOrEmpty(Plugin.PluginDir))
		{
			_uiDir = Path.Combine(Plugin.PluginDir, "Assets", "ui_v4");
		}
		if (string.IsNullOrEmpty(_uiDir))
		{
			return null;
		}
		try
		{
			if (!TextureCache.TryGetValue(fileName, out var value2) || value2 == null)
			{
				string text = Path.Combine(_uiDir, fileName);
				if (!File.Exists(text))
				{
					Plugin.Log?.LogWarning("[ElmoMainMenu] Missing V4 UI sprite: " + text);
					return null;
				}
				byte[] data = File.ReadAllBytes(text);
				value2 = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true);
				value2.ignoreMipmapLimit = true;
				if (!value2.LoadImage(data, markNonReadable: false))
				{
					UnityEngine.Object.Destroy(value2);
					return null;
				}
				value2.name = "ElmoV4_" + Path.GetFileNameWithoutExtension(fileName);
				value2.wrapMode = TextureWrapMode.Clamp;
				value2.filterMode = FilterMode.Trilinear;
				value2.anisoLevel = 4;
				value2.Apply(updateMipmaps: true, makeNoLongerReadable: true);
				OwnedTextures.Add(value2);
				TextureCache[fileName] = value2;
			}
			Sprite sprite = Sprite.Create(value2, new Rect(0f, 0f, value2.width, value2.height), new Vector2(0.5f, 0.5f), pixelsPerUnit, 0u, SpriteMeshType.FullRect, nineSliceBorder);
			sprite.name = value2.name + "_Sprite";
			Cache[key] = sprite;
			return sprite;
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
