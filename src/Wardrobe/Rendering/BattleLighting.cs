using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class BattleLighting : IDisposable
{
	internal const string BundleName = "gfl2-raid-lighting-l1.bundle";

	internal const string BundleSha256 = "C91C79A8A7FF447EF7F55290C8C5C6F175CDFB3363BF3517F1767CA8B1A953F9";

	private static volatile int compatible;

	private static string root;

	private static string reason;

	private static int generation;

	internal const string ContourName = "gfl2-raid-contour-l2.bundle";

	internal const string ContourSha256 = "CC3D5AF73A543EF1550FD845EAA783E68858FDB523391314C6B6019AF249BDD1";

	private AssetBundle assets;

	private AssetBundle contourAssets;

	internal static float Definition { get; private set; }

    internal static float EscortFaceBounce { get; private set; }

	private static float raidBrightnessEv;

	private static float ClampEv(float value) => float.IsNaN(value) || float.IsInfinity(value)
		? 0f : Mathf.Clamp(value, -0.6f, 1.5f);

	internal static float ExposureFor(bool worldCamera, RaidVision vision)
	{
		if (raidBrightnessEv == 0f || !worldCamera || vision.Intensified || vision.Thermal) return 0f;
		return RaidWorldReady.IsBattleRaid ? raidBrightnessEv : 0f;
	}

	internal static bool Enabled { get; private set; }

	internal static bool Reproject { get; private set; }

	internal static bool ResponsiveLights { get; private set; }

	internal static bool LowLight { get; private set; }

	internal static bool ReadyForWorld
	{
		get
		{
			if (Enabled)
			{
				return compatible == 1;
			}
			return false;
		}
	}

	internal Shader Contour { get; private set; }

	internal Shader Receiver { get; private set; }

	internal Shader Sun { get; private set; }

	internal Shader Diffuse { get; private set; }

	internal Shader Layered { get; private set; }

	internal static void Initialize(string directory, ConfigFile config)
	{
		Enabled = config.Bind("Rendering", "BattleLightingL1", defaultValue: true, "启用本地战局光影。关闭后使用原有路径，重启游戏生效。").Value;
		Reproject = config.Bind("Rendering", "SunHistoryL1", defaultValue: true, "战局主相机使用独立历史矩阵过滤日照。关闭可对照原有阴影，重启游戏生效。").Value;
		ResponsiveLights = config.Bind("Rendering", "LocalLightResponseL2", defaultValue: true, "战局局部灯响应、曝光、手部采光、外观投影和亮边修正。关闭后使用 L1 路线，重启游戏生效。").Value;
		var bounce = config.Bind("Rendering", "EscortFaceBounce", 1f,
            new ConfigDescription("队友室外逆光面部补光 / Outdoor escort face bounce. 0 = off, 1 = full.",
                new AcceptableValueRange<float>(0f, 1f)));
        EscortFaceBounce = bounce.Value;
        bounce.SettingChanged += delegate { EscortFaceBounce = bounce.Value; };
		var brightness = config.Bind("Rendering", "RaidBrightnessEv", 0f,
			new ConfigDescription("战局角色亮度补偿，实时生效。0 保持原亮度，不影响藏身处、夜视和热成像。 / Raid character exposure (EV). Live, 0 = unchanged. Excludes hideout, night vision and thermal.",
				new AcceptableValueRange<float>(-0.6f, 1.5f)));
		raidBrightnessEv = ClampEv(brightness.Value);
		brightness.SettingChanged += delegate { raidBrightnessEv = ClampEv(brightness.Value); };
        ConfigEntry<bool> low = config.Bind("Rendering", "LowLightResponseL3", defaultValue: true, "战局极暗处的环境光连续衰减。关闭可对照原有暗部，不影响直射灯、主光和轮廓设置。");
		LowLight = low.Value;
		low.SettingChanged += delegate
		{
			LowLight = low.Value;
		};
		ConfigEntry<float> level = config.Bind("Rendering", "DiffuseDefinition", 0.8f, new ConfigDescription("调整战局内发束、衣物的受光和半影。0 保留原曲线，0.8 为默认值。仅作用于角色。", new AcceptableValueRange<float>(0f, 1f)));
		Definition = Level(level.Value);
		level.SettingChanged += delegate
		{
			Definition = Level(level.Value);
		};
		compatible = 0;
		reason = null;
		int serial = Interlocked.Increment(ref generation);
		if (!Enabled)
		{
			return;
		}
		root = Path.GetFullPath(directory);
		if (!File.Exists(Path.Combine(root, "gfl2-raid-lighting-l1.bundle")))
		{
			reason = "optional bundle not installed";
			compatible = -1;
			return;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			string text = null;
			try
			{
				Verify(directory, "gfl2-raid-lighting-l1.bundle", "C91C79A8A7FF447EF7F55290C8C5C6F175CDFB3363BF3517F1767CA8B1A953F9");
				Verify(directory, "Materials/original-d3d11.bundle", "1C17934290A528B856BD875700369638AFDA00D164558EA168534497746B8297");
				Verify(directory, "character-render-shared.bundle", "3D6F346D2545CBB423157C4A2F6F640921CFC32A53DBBAED6F5E2A50567F8463");
				Verify(directory, "Materials/eft-receiver.bundle", "C915B313E023E59C7FC79CC38B9F0ADB02213606DB18F655F5796A09D2D11EB0");
				Verify(directory, "Materials/battle-surfaces.bundle", "9B2632BED433E8D4364A2F638D8240E67B6E3861DE3A6093A604DC0CBDD05953");
				Verify(directory, "Materials/shared-character-shaders.bundle", "78AD18D89EA163DE08742E9FECCD2F198D90390569DE6CCA14061AC6DBC50AAC");
				Verify(directory, "Enemies/shared-enemy-shaders.bundle", "FF9840F66589FF147F8613026DA88BA8581FC1608C84375BC75ECA0A1D143F5B");
			}
			catch (Exception ex)
			{
				text = ex.Message;
			}
			if (serial == generation)
			{
				reason = text;
				compatible = ((text == null) ? 1 : (-1));
			}
		});
	}

	internal static float StrandShare(SubjectEnvironment subject)
	{
		Color paintedSun = subject.PaintedSun;
		SphericalHarmonicsL2 sH = subject.SH;
		float num = paintedSun.r * 0.2126f + paintedSun.g * 0.7152f + paintedSun.b * 0.0722f;
		float num2 = Mathf.Max(0.009f, sH[0, 0] * 0.2126f + sH[1, 0] * 0.7152f + sH[2, 0] * 0.0722f);
		float num3 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.035f, 0.21f, num));
		float num4 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.5f, 6.5f, num / num2));
		return Definition * 0.38f * num4 * num3;
	}

	private static float Level(float value)
	{
		if (!float.IsNaN(value) && !float.IsInfinity(value))
		{
			return Mathf.Clamp01(value);
		}
		return 0f;
	}

	private static void Verify(string directory, string file, string expected)
	{
		using FileStream inputStream = File.OpenRead(Path.Combine(directory, file));
		using SHA256 sHA = SHA256.Create();
		if (BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "") != expected)
		{
			throw new InvalidDataException("unknown shader package " + file);
		}
	}

	internal static BattleLighting Open(string materials)
	{
		if (!Enabled)
		{
			return null;
		}
		BattleLighting battleLighting = new BattleLighting();
		try
		{
			if (compatible != 1)
			{
				throw new InvalidDataException(reason ?? "shader check not ready");
			}
			if (!string.Equals(Path.GetFullPath(materials), Path.Combine(root, "Materials"), StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException("unrecognized character directory");
			}
			if (!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
			{
				throw new NotSupportedException("RGBAFloat");
			}
			battleLighting.assets = BundleLease.Open(Path.Combine(root, "gfl2-raid-lighting-l1.bundle"));
			if (!battleLighting.assets)
			{
				throw new InvalidDataException("lighting bundle unavailable");
			}
			battleLighting.Receiver = battleLighting.Read("receiver");
			battleLighting.Diffuse = battleLighting.Read("diffuse");
			battleLighting.Sun = battleLighting.Read("sun");
			battleLighting.Layered = battleLighting.Read("layered");
			battleLighting.OpenContour();
			Plugin.Log.LogInfo("L1 battle lighting ready: verified character shaders, definition=" + Definition + ", stable shadows=" + Reproject);
			return battleLighting;
		}
		catch (Exception ex)
		{
			battleLighting.Dispose();
			Plugin.Log.LogWarning("L1 inactive; retaining legacy character lighting: " + ex.Message);
			return null;
		}
	}

	private void OpenContour()
	{
		if (!ResponsiveLights || !File.Exists(Path.Combine(root, "gfl2-raid-contour-l2.bundle")))
		{
			return;
		}
		try
		{
			Verify(root, "gfl2-raid-contour-l2.bundle", "CC3D5AF73A543EF1550FD845EAA783E68858FDB523391314C6B6019AF249BDD1");
			contourAssets = BundleLease.Open(Path.Combine(root, "gfl2-raid-contour-l2.bundle"));
			Shader shader = (contourAssets ? contourAssets.LoadAsset<Shader>("assets/gfl2/lighting/l2/contour.shader") : null);
			if (!shader || !shader.isSupported || shader.name != "Hidden/GFL2/RaidL2/contour")
			{
				throw new InvalidDataException("invalid contour program");
			}
			Contour = shader;
			Plugin.Log.LogInfo("L2 material contour ready");
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Keeping the original world composite: " + ex.Message);
			if ((bool)contourAssets)
			{
				BundleLease.Close(contourAssets);
			}
			contourAssets = null;
		}
	}

	private Shader Read(string name)
	{
		Shader shader = assets.LoadAsset<Shader>("assets/gfl2/lighting/l1/" + name + ".shader");
		if (!shader || !shader.isSupported || shader.name != "Hidden/GFL2/RaidL1/" + name)
		{
			throw new InvalidDataException("unsupported L1 " + name);
		}
		return shader;
	}

	public void Dispose()
	{
		if ((bool)contourAssets)
		{
			BundleLease.Close(contourAssets);
		}
		if ((bool)assets)
		{
			BundleLease.Close(assets);
		}
		contourAssets = (assets = null);
	}
}
