using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class NativeLibrary : IDisposable
{
	internal struct ColorViewKey : IEquatable<ColorViewKey>
	{
		internal Texture Src;

		internal int Width;

		internal int Height;

		internal int FirstMip;

		internal bool EyeSampler;

		internal GraphicsFormat Format;

		public bool Equals(ColorViewKey other)
		{
			if ((object)Src == other.Src && Width == other.Width && Height == other.Height && FirstMip == other.FirstMip && EyeSampler == other.EyeSampler)
			{
				return Format == other.Format;
			}
			return false;
		}

		public override bool Equals(object obj)
		{
			if (obj is ColorViewKey other)
			{
				return Equals(other);
			}
			return false;
		}

		public override int GetHashCode()
		{
			return (int)(((uint)((((((((((object)Src != null) ? Src.GetHashCode() : 0) * 397) ^ Width) * 397) ^ Height) * 397) ^ FirstMip) * 397) ^ (EyeSampler ? 1u : 0u)) * 397) ^ (int)Format;
		}
	}

	internal sealed class PackScope
	{
		internal AssetBundle Source;

		internal AssetBundle Battle;

		internal Material[] Adapters;

		internal readonly List<Material> ExtraAdapters = new List<Material>();

		internal Material ConsolidatedShadowSupportBack;

		internal Material ConsolidatedShadowSupportOff;

		internal Material ConsolidatedNativeCasterBaseBack;

		internal Material ConsolidatedNativeCasterBaseOff;

		internal readonly Material[] ConsolidatedNativeCasterBack = new Material[5];

		internal readonly Material[] ConsolidatedNativeCasterOff = new Material[5];

		internal int ConsolidatedNativeCasterPassBack = -1;

		internal int ConsolidatedNativeCasterPassOff = -1;

		internal SharedBattleBindings BattleBindings;

		internal bool IsEnemyPack;

		internal int ColorMaxEdge;

		internal bool UnverifiedLighting;

		internal readonly HashSet<UnityEngine.Object> Objects = new HashSet<UnityEngine.Object>();

		internal readonly HashSet<ColorViewKey> ColorKeys = new HashSet<ColorViewKey>();
	}

	[Serializable]
	internal sealed class SharedBattleBindings
	{
		public Dictionary<string, string> battleRamps;

		public Dictionary<string, string> battleFields;
	}

	internal sealed class Surface
	{
		internal PackScope Scope;

		internal Material Material;

		internal Material World;

		internal Material Battle;

		internal Material BattleScreen;

		internal Material Receiver;

		internal Material PrepassGBuffer;

		internal Material PrepassDepth;

		internal Material TransDepth;

		internal Material TaggedReceiver;

		internal Material CasterMaterial;

		internal readonly Material[] PerLightCaster = new Material[5];

		internal int Caster;

		internal bool ReceivesScreenShadow;

		internal bool NeedsSurfaceDepth;

		internal bool IsEye;

		internal int Base;

		internal int Outline;

		internal int HairShadow;

		internal int FaceShadow;

		internal int Fringe;

		internal int Back;

		internal int Front;

		internal int LiquidBack;

		internal int TransOutline;

		internal int Under;

		internal int UnderOutline;

		internal int HairBattle;

		internal int FaceSign;

		internal bool Transparent;

		internal int LiquidAnchor = -1;

		internal Vector3 LiquidLocal;

		internal float LiquidFill;

		internal bool Glint;

		internal bool IsStrandHair;

		internal bool UsesHairLight;

		internal bool UsesStocking;

		internal bool NoShadowCaster;

		internal bool IsAlphaTest;

		internal bool CullOff;

		internal bool IsPhysicalAccessory;

		internal bool MergeExempt;

		internal string MergeSignature;
	}

	private sealed class EnemyNativeManifest
	{
		public int version;

		public Dictionary<string, EnemyNativeMaterial> materials;
	}

	private sealed class EnemyNativeMaterial
	{
		public string name;

		public string shaderLeaf;

		public int renderQueue = -1;

		public bool physicalAccessory;

		public string liquidAnchor;

		public string[] keywords;

		public string[] disabledPasses;

		public string[] sourceTextures;

		public string[] colorTextures;

		public Dictionary<string, float[]> texTransforms;

		public Dictionary<string, float> floats;

		public Dictionary<string, int> ints;

		public Dictionary<string, float[]> colors;
	}

	internal static int SelfColorMaxEdge = 2048;

	internal static int EscortColorMaxEdge = 1024;

	internal static int EnemyColorMaxEdge = 1024;

	internal static bool CapPlayableColorTo1024 = false;

	internal readonly Dictionary<Material, Surface> Surfaces = new Dictionary<Material, Surface>();

	private readonly Dictionary<ColorViewKey, Texture> srgbViews = new Dictionary<ColorViewKey, Texture>();

	private readonly Dictionary<ColorViewKey, int> srgbRefs = new Dictionary<ColorViewKey, int>();

	private readonly HashSet<Material> noShadowFoldedClones = new HashSet<Material>();

	private readonly HashSet<Material> noShadowMicroClones = new HashSet<Material>();

	private readonly HashSet<Material> consolidatedShadowBackSet = new HashSet<Material>();

	private readonly HashSet<Material> consolidatedShadowOffSet = new HashSet<Material>();

	private readonly Dictionary<Material, Material> foldedCloneBySource = new Dictionary<Material, Material>();

	private readonly Dictionary<Material, Material> microCloneBySource = new Dictionary<Material, Material>();

	private Material consolidatedPrepassDepthBack;

	private Material consolidatedPrepassDepthOff;

	private static readonly ShaderTagId LightModeTagId = new ShaderTagId("LightMode");

	private static readonly string[] SupportNonShadowPasses = new string[15]
	{
		"DEFERRED", "FORWARD_DELTA", "Meta", "ForwardBase", "ForwardAdd", "FORWARDBASE", "FORWARDADD", "Always", "FORWARD", "FORWARD_ADD",
		"OUTLINE", "FRONT", "BACK", "FRONT_ADD", "BACK_ADD"
	};

	private bool supportsR11G11B10;

	private readonly bool r11IsFmtSupported;

	private readonly bool r11LegacySupported;

	private int r11RejNoSup;

	private int r11RejSlot;

	private int r11RejLeaf;

	private int r11RejQueue;

	private int r11RejAt;

	private int r11RejSt;

	private int r11RejTr;

	private int r11RejEm;

	private int r11RejBt;

	private int r11RejName;

	private int r11RejNull;

	private readonly List<string> r11Samples = new List<string>(8);

	private bool r11DiagLogged;

	private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

	private AssetBundle bundle;

	private AssetBundle battle;

	private AssetBundle coverageAssets;

	private AssetBundle enemyShaders;

	private AssetBundle charShaders;

	private AssetBundle sharedBattleMaps;

	private string commonRoot;

	private bool enemyShadersChecked;

	private bool charShadersChecked;

	private bool sharedBattleMapsChecked;

	private PackScope scope;

	private static NativeLibrary shared;

	private readonly Dictionary<Material, PackScope> scopes = new Dictionary<Material, PackScope>();

	private AssetBundle receivers;

	private Shader receiverShader;

	private Shader prepassGBufferShader;

	private Shader prepassDepthShader;

	internal Cubemap StudioCube;

	internal Shader Composite;

	internal Shader Prepare;

	internal Shader DepthCopy;

	private readonly Dictionary<string, RenderTexture> lookups = new Dictionary<string, RenderTexture>();

	private readonly Dictionary<string, RenderTexture> sceneLookups = new Dictionary<string, RenderTexture>();

	private Texture2D neutralCurve;

	private Texture2D identityCurve;

	internal Vector3 Direction;

	internal Color MainColor;

	internal float Reflection;

	internal SphericalHarmonicsL2[] StudioSH;

	internal float Saturation;

	internal float Contrast;

	private float[] film;

	private Material decodeColor;

	private const float IrisLodBias = -0.48542684f;

	internal SharedRenderShaders Host { get; private set; }

	internal SourceEnvironments Environments { get; private set; }

	internal RenderTexture Lut => Lookup(Environments.Preview);

	internal Shader ColorTransfer => decodeColor.shader;

	internal NativeLayer Layer { get; private set; }

	internal BattleLighting Lighting { get; private set; }

	internal static NativeLibrary Acquire(string common, string directory, Material[] adapters, bool isEnemyPack = false, int colorMaxEdge = 0)
	{
		if (shared == null)
		{
			shared = new NativeLibrary(common);
		}
		shared.AttachPack(directory, adapters, isEnemyPack, colorMaxEdge);
		return shared;
	}

	internal static void ReleaseSharedCamera(Camera camera)
	{
		shared?.Layer?.ReleaseCamera(camera);
	}

	internal static void ShutdownShared()
	{
		if (shared != null)
		{
			shared.Dispose();
			shared = null;
		}
	}

	internal static string FormatColorViewLedger()
	{
		NativeLibrary nativeLibrary = shared;
		if (nativeLibrary == null || nativeLibrary.srgbViews == null)
		{
			return "ColorViews=0";
		}
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		int num5 = 0;
		int num6 = 0;
		long num7 = 0L;
		long num8 = 0L;
		long num9 = 0L;
		long num10 = 0L;
		HashSet<int> hashSet = new HashSet<int>();
		foreach (KeyValuePair<ColorViewKey, Texture> srgbView in nativeLibrary.srgbViews)
		{
			ColorViewKey key = srgbView.Key;
			num++;
			int num11 = ((key.Format == GraphicsFormat.R16G16B16A16_SFloat) ? 8 : ((key.Format == GraphicsFormat.B10G11R11_UFloatPack32) ? 4 : 4));
			bool num12 = srgbView.Value is RenderTexture { useMipMap: not false } renderTexture && renderTexture.mipmapCount > 1;
			long num13 = (long)key.Width * (long)key.Height * num11;
			long num14 = (num12 ? (num13 * 4 / 3) : num13);
			num7 += num14;
			if (key.Format == GraphicsFormat.R16G16B16A16_SFloat)
			{
				num2++;
				num8 += num14;
			}
			else if (key.Format == GraphicsFormat.B10G11R11_UFloatPack32)
			{
				num3++;
				num9 += num14;
			}
			if (key.Width > 1024 || key.Height > 1024)
			{
				num4++;
				num10 += num14;
			}
			else
			{
				num5++;
			}
			if (key.Src != null && !hashSet.Add(key.Src.GetInstanceID()))
			{
				num6++;
			}
		}
		if (!nativeLibrary.r11DiagLogged && num2 >= 8 && num3 == 0)
		{
			nativeLibrary.r11DiagLogged = true;
			Plugin.Log?.LogInfo(string.Format("[ColorViewsDiag] r11=0/{0} sup={1}(isFmt={2},leg={3}) rej: noSup={4} slot={5} leaf={6} rq={7} at={8} st={9} tr={10} em={11} bt={12} name={13} null={14} samples=[{15}]", num, nativeLibrary.supportsR11G11B10 ? 1 : 0, nativeLibrary.r11IsFmtSupported ? 1 : 0, nativeLibrary.r11LegacySupported ? 1 : 0, nativeLibrary.r11RejNoSup, nativeLibrary.r11RejSlot, nativeLibrary.r11RejLeaf, nativeLibrary.r11RejQueue, nativeLibrary.r11RejAt, nativeLibrary.r11RejSt, nativeLibrary.r11RejTr, nativeLibrary.r11RejEm, nativeLibrary.r11RejBt, nativeLibrary.r11RejName, nativeLibrary.r11RejNull, string.Join(" | ", nativeLibrary.r11Samples)));
		}
		return $"ColorViews={num}({(double)num7 / 1048576.0:F1}MiB) f16={num2}({(double)num8 / 1048576.0:F1}MiB) r11={num3}({(double)num9 / 1048576.0:F1}MiB) >1k={num4}({(double)num10 / 1048576.0:F1}MiB) <=1k={num5} dupSrc={num6}";
	}

	private void AttachPack(string directory, Material[] adapters, bool isEnemyPack, int colorMaxEdge = 0)
	{
		PackScope packScope = (scope = new PackScope
		{
			Adapters = adapters,
			IsEnemyPack = isEnemyPack,
			ColorMaxEdge = colorMaxEdge
		});
		try
		{
			string path = Path.Combine(directory, "original-d3d11.bundle");
			if (File.Exists(path))
			{
				packScope.UnverifiedLighting = !string.Equals(Path.GetFullPath(directory), Path.GetFullPath(commonRoot), StringComparison.OrdinalIgnoreCase);
				packScope.Source = BundleLease.Open(path);
				packScope.Battle = BundleLease.Open(Path.Combine(directory, "battle-surfaces.bundle"));
				Material[] array = adapters;
				foreach (Material material in array)
				{
					scopes.Add(material, packScope);
					BindSurface(material);
				}
			}
			else
			{
				string text = Path.Combine(directory, "character-native.json");
				bool flag = File.Exists(text);
				string text2 = (flag ? text : Path.Combine(directory, "enemy-native.json"));
				if (!File.Exists(text2))
				{
					throw new FileNotFoundException("Missing native surface manifest", text2);
				}
				if (flag)
				{
					EnsureCharacterShaders();
				}
				else
				{
					EnsureEnemyShaders();
				}
				EnemyNativeManifest enemyNativeManifest = JsonConvert.DeserializeObject<EnemyNativeManifest>(File.ReadAllText(text2));
				Dictionary<string, EnemyNativeMaterial> dictionary = new Dictionary<string, EnemyNativeMaterial>(StringComparer.OrdinalIgnoreCase);
				if (enemyNativeManifest?.materials != null)
				{
					foreach (KeyValuePair<string, EnemyNativeMaterial> material3 in enemyNativeManifest.materials)
					{
						if (material3.Value != null)
						{
							dictionary[material3.Key] = material3.Value;
						}
					}
				}
				string path2 = Path.Combine(directory, "shared-tex-bindings.json");
				if (File.Exists(path2))
				{
					packScope.BattleBindings = JsonConvert.DeserializeObject<SharedBattleBindings>(File.ReadAllText(path2));
					if ((packScope.BattleBindings?.battleRamps != null && packScope.BattleBindings.battleRamps.Count > 0) || (packScope.BattleBindings?.battleFields != null && packScope.BattleBindings.battleFields.Count > 0))
					{
						EnsureSharedBattleMaps();
					}
				}
				string path3 = Path.Combine(directory, "battle-maps.bundle");
				if (File.Exists(path3))
				{
					packScope.Battle = BundleLease.OpenOutfit(path3);
				}
				else
				{
					string path4 = Path.Combine(directory, "battle-surfaces.bundle");
					if (File.Exists(path4))
					{
						packScope.Battle = BundleLease.Open(path4);
					}
				}
				Material[] array = adapters;
				foreach (Material material2 in array)
				{
					scopes.Add(material2, packScope);
					BindEnemySurface(material2, dictionary, flag);
				}
			}
			if (!r11DiagLogged && srgbViews.Count >= 8)
			{
				FormatColorViewLedger();
			}
		}
		catch
		{
			DetachPack(adapters);
			throw;
		}
		finally
		{
			scope = null;
		}
	}

	private void EnsureSharedBattleMaps()
	{
		if (sharedBattleMapsChecked)
		{
			return;
		}
		sharedBattleMapsChecked = true;
		try
		{
			string path = Path.Combine(commonRoot, "shared-battle-maps.bundle");
			if (File.Exists(path))
			{
				sharedBattleMaps = BundleLease.Open(path);
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Shared battle-maps bundle fallback: " + ex.Message);
		}
	}

	private void EnsureCharacterShaders()
	{
		if (charShadersChecked)
		{
			return;
		}
		charShadersChecked = true;
		try
		{
			string path = Path.Combine(commonRoot, "shared-character-shaders.bundle");
			if (File.Exists(path))
			{
				charShaders = BundleLease.Open(path);
				Plugin.Log.LogInfo("Loaded unified shared character D3D11 + battlefield shader bundle.");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Shared character shader bundle fallback: " + ex.Message);
		}
	}

	private void EnsureEnemyShaders()
	{
		if (enemyShadersChecked)
		{
			return;
		}
		enemyShadersChecked = true;
		try
		{
			string path = Path.Combine(Path.GetDirectoryName(commonRoot), "Enemies", "shared-enemy-shaders.bundle");
			if (File.Exists(path))
			{
				enemyShaders = BundleLease.Open(path);
				Plugin.Log.LogInfo("Loaded shared enemy D3D11 + battlefield shader bundle.");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("Shared enemy shader bundle fallback to common shaders: " + ex.Message);
		}
	}

	private Shader SharedOrigShader(string stem, bool preferChar)
	{
		AssetBundle assetBundle = (preferChar ? charShaders : enemyShaders);
		AssetBundle assetBundle2 = (preferChar ? enemyShaders : charShaders);
		Shader shader = ((assetBundle != null) ? assetBundle.LoadAsset<Shader>("assets/destroyer/original/shaders/" + stem + ".shader") : null);
		if (shader == null && assetBundle2 != null)
		{
			shader = assetBundle2.LoadAsset<Shader>("assets/destroyer/original/shaders/" + stem + ".shader");
		}
		if (shader == null)
		{
			shader = ((bundle != null) ? bundle.LoadAsset<Shader>("assets/destroyer/original/shaders/" + stem + ".shader") : null);
		}
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Unsupported shared native shader " + stem);
		}
		return shader;
	}

	private Shader SharedWorldShader(string stem, bool preferChar)
	{
		AssetBundle assetBundle = (preferChar ? charShaders : enemyShaders);
		AssetBundle assetBundle2 = (preferChar ? enemyShaders : charShaders);
		Shader shader = ((assetBundle != null) ? assetBundle.LoadAsset<Shader>("assets/destroyer/original/world-" + stem + ".shader") : null);
		if (shader == null && assetBundle2 != null)
		{
			shader = assetBundle2.LoadAsset<Shader>("assets/destroyer/original/world-" + stem + ".shader");
		}
		if (shader == null)
		{
			shader = ((bundle != null) ? bundle.LoadAsset<Shader>("assets/destroyer/original/world-" + stem + ".shader") : null);
		}
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Unsupported shared world shader " + stem);
		}
		return shader;
	}

	private Shader SharedBattleShader(string leaf, bool preferChar)
	{
		AssetBundle assetBundle = (preferChar ? charShaders : enemyShaders);
		AssetBundle assetBundle2 = (preferChar ? enemyShaders : charShaders);
		Shader shader = ((assetBundle != null) ? assetBundle.LoadAsset<Shader>("assets/destroyer/battle/" + leaf + ".shader") : null);
		if (shader == null && assetBundle2 != null)
		{
			shader = assetBundle2.LoadAsset<Shader>("assets/destroyer/battle/" + leaf + ".shader");
		}
		if (shader == null)
		{
			shader = ((battle != null) ? battle.LoadAsset<Shader>("assets/destroyer/battle/" + leaf + ".shader") : null);
		}
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Unsupported shared battle shader " + leaf);
		}
		return shader;
	}

	internal void DetachPack(Material[] adapters)
	{
		if (adapters == null)
		{
			return;
		}
		PackScope packScope = null;
		Material[] array = adapters;
		foreach (Material key in array)
		{
			if (scopes.TryGetValue(key, out var value))
			{
				packScope = value;
				break;
			}
		}
		if (packScope == null)
		{
			return;
		}
		array = adapters;
		foreach (Material key2 in array)
		{
			Surfaces.Remove(key2);
			scopes.Remove(key2);
			foldedCloneBySource.Remove(key2);
			microCloneBySource.Remove(key2);
		}
		for (int j = 0; j < packScope.ExtraAdapters.Count; j++)
		{
			Material material = packScope.ExtraAdapters[j];
			if (!(material == null))
			{
				Surfaces.Remove(material);
				scopes.Remove(material);
				noShadowFoldedClones.Remove(material);
				noShadowMicroClones.Remove(material);
			}
		}
		packScope.ExtraAdapters.Clear();
		if (packScope.ConsolidatedShadowSupportBack != null)
		{
			consolidatedShadowBackSet.Remove(packScope.ConsolidatedShadowSupportBack);
			scopes.Remove(packScope.ConsolidatedShadowSupportBack);
			packScope.ConsolidatedShadowSupportBack = null;
		}
		if (packScope.ConsolidatedShadowSupportOff != null)
		{
			consolidatedShadowOffSet.Remove(packScope.ConsolidatedShadowSupportOff);
			scopes.Remove(packScope.ConsolidatedShadowSupportOff);
			packScope.ConsolidatedShadowSupportOff = null;
		}
		packScope.ConsolidatedNativeCasterBaseBack = (packScope.ConsolidatedNativeCasterBaseOff = null);
		Array.Clear(packScope.ConsolidatedNativeCasterBack, 0, packScope.ConsolidatedNativeCasterBack.Length);
		Array.Clear(packScope.ConsolidatedNativeCasterOff, 0, packScope.ConsolidatedNativeCasterOff.Length);
		packScope.ConsolidatedNativeCasterPassBack = (packScope.ConsolidatedNativeCasterPassOff = -1);
		foreach (ColorViewKey colorKey in packScope.ColorKeys)
		{
			if (!srgbRefs.TryGetValue(colorKey, out var value2))
			{
				continue;
			}
			if (value2 <= 1)
			{
				srgbRefs.Remove(colorKey);
				if (srgbViews.TryGetValue(colorKey, out var value3))
				{
					srgbViews.Remove(colorKey);
					owned.Remove(value3);
					RenderTexture renderTexture = value3 as RenderTexture;
					if (renderTexture != null)
					{
						renderTexture.Release();
					}
					if (value3 != null)
					{
						UnityEngine.Object.Destroy(value3);
					}
				}
			}
			else
			{
				srgbRefs[colorKey] = value2 - 1;
			}
		}
		packScope.ColorKeys.Clear();
		foreach (UnityEngine.Object @object in packScope.Objects)
		{
			owned.Remove(@object);
			RenderTexture renderTexture2 = @object as RenderTexture;
			if (renderTexture2 != null)
			{
				renderTexture2.Release();
			}
			if (@object != null)
			{
				UnityEngine.Object.Destroy(@object);
			}
		}
		packScope.Objects.Clear();
		BundleLease.Close(packScope.Source);
		BundleLease.Close(packScope.Battle);
	}

	private NativeLibrary(string directory)
	{
		commonRoot = directory;
		try
		{
			if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
			{
				throw new NotSupportedException("The source client supplies D3D11 programs and uses an HDR colour layer.");
			}
			r11IsFmtSupported = SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, FormatUsage.Render) && SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, FormatUsage.Sample);
			r11LegacySupported = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float);
			supportsR11G11B10 = r11IsFmtSupported;
			if (!supportsR11G11B10 && r11LegacySupported)
			{
				RenderTexture renderTexture = new RenderTexture(new RenderTextureDescriptor(4, 4, GraphicsFormat.B10G11R11_UFloatPack32, 0)
				{
					useMipMap = true,
					autoGenerateMips = false,
					mipCount = 2,
					msaaSamples = 1
				});
				try
				{
					supportsR11G11B10 = renderTexture.Create() && renderTexture.mipmapCount == 2;
				}
				catch
				{
					supportsR11G11B10 = false;
				}
				finally
				{
					if (renderTexture != null)
					{
						renderTexture.Release();
						UnityEngine.Object.Destroy(renderTexture);
					}
				}
			}
			ReadStudio(Path.Combine(directory, "select-player.light"));
			receivers = BundleLease.Open(Path.Combine(directory, "eft-receiver.bundle"));
			if (receivers == null)
			{
				throw new InvalidDataException("Missing EFT receiver passes");
			}
			receiverShader = receivers.LoadAsset<Shader>("assets/character-render/receiver/surface-receiver.shader");
			prepassGBufferShader = receivers.LoadAsset<Shader>("assets/character-render/receiver/prepass-gbuffer.shader");
			prepassDepthShader = receivers.LoadAsset<Shader>("assets/character-render/receiver/prepass-depth.shader");
			if (receiverShader == null || !receiverShader.isSupported || prepassGBufferShader == null || !prepassGBufferShader.isSupported || prepassDepthShader == null || !prepassDepthShader.isSupported)
			{
				throw new InvalidDataException("Clean-room EFT G-buffer/receiver shaders are unsupported.");
			}
			bundle = BundleLease.Open(Path.Combine(directory, "original-d3d11.bundle"));
			if (bundle == null)
			{
				throw new InvalidDataException("Source shader bundle could not be loaded.");
			}
			battle = BundleLease.Open(Path.Combine(directory, "battle-surfaces.bundle"));
			if (battle == null)
			{
				throw new InvalidDataException("Battlefield lighting shaders could not be loaded.");
			}
			StudioCube = bundle.LoadAsset<Cubemap>("assets/destroyer/original/selectplayer.cubemap");
			Composite = ShaderAsset("composite");
			Prepare = ShaderAsset("prepare");
			Host = new SharedRenderShaders(Path.Combine(Path.GetDirectoryName(directory), "character-render-shared.bundle"));
			DepthCopy = ShaderAsset("depth");
			decodeColor = Own(new Material(ShaderAsset("linearcolor")));
			if (StudioCube == null)
			{
				throw new InvalidDataException("Missing authored studio reflection probe.");
			}
			Environments = new SourceEnvironments(directory);
			foreach (SourceEnvironment grade in Environments.Grades)
			{
				if (grade != Environments.Preview)
				{
					Lookup(grade);
				}
			}
			coverageAssets = BundleLease.Open(Path.Combine(directory, "destroyer-29186-head.bundle"));
			Material coverage = Own(new Material(coverageAssets.LoadAsset<Shader>("assets/destroyer/portraitcoverage.shader")));
			Lighting = BattleLighting.Open(directory);
			Layer = new NativeLayer(this, coverage);
			Plugin.Log.LogInfo("Original GF2 D3D11 colour programs bound for " + Surfaces.Count + " materials; studio probe " + StudioCube.width + "px / " + StudioCube.mipmapCount + " mips, original 32-step UnrealFilmic LUT; R11G11B10=" + supportsR11G11B10 + " (isFmt=" + r11IsFmtSupported + ", legacy=" + r11LegacySupported + ").");
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	internal Material Caster(Surface s, int slot)
	{
		if (s.PerLightCaster[slot] == null)
		{
			scope = s.Scope;
			try
			{
				s.PerLightCaster[slot] = ((slot == 0) ? s.CasterMaterial : Own(new Material(s.CasterMaterial)));
			}
			finally
			{
				scope = null;
			}
		}
		return s.PerLightCaster[slot];
	}

	private Shader ShaderAsset(string stem)
	{
		Shader shader = ((scope == null) ? bundle : scope.Source).LoadAsset<Shader>("assets/destroyer/original/" + stem + ".shader");
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Unsupported native render stage " + stem);
		}
		return shader;
	}

	private void ReadStudio(string file)
	{
		using FileStream fileStream = File.OpenRead(file);
		using BinaryReader binaryReader = new BinaryReader(fileStream);
		if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "DSTLGT01")
		{
			throw new InvalidDataException("Unknown studio profile");
		}
		Direction = new Vector3(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle()).normalized;
		MainColor = new Color(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle(), 1f) * binaryReader.ReadSingle();
		Reflection = binaryReader.ReadSingle();
		Saturation = binaryReader.ReadSingle();
		Contrast = binaryReader.ReadSingle();
		film = new float[5];
		for (int i = 0; i < 5; i++)
		{
			film[i] = binaryReader.ReadSingle();
		}
		StudioSH = new SphericalHarmonicsL2[4];
		for (int j = 0; j < 4; j++)
		{
			for (int k = 0; k < 3; k++)
			{
				for (int l = 0; l < 9; l++)
				{
					StudioSH[j][k, l] = binaryReader.ReadSingle();
				}
			}
		}
		if (fileStream.Position != fileStream.Length)
		{
			throw new InvalidDataException("Trailing studio profile data");
		}
	}

	private T Own<T>(T obj) where T : UnityEngine.Object
	{
		owned.Add(obj);
		if (scope != null)
		{
			scope.Objects.Add(obj);
		}
		return obj;
	}

	private T OwnShared<T>(T obj) where T : UnityEngine.Object
	{
		owned.Add(obj);
		return obj;
	}

	private static bool IsFacialMaterialName(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		if (!name.EndsWith("_faceuber", StringComparison.OrdinalIgnoreCase) && !name.EndsWith("_eyelashuber", StringComparison.OrdinalIgnoreCase) && !name.EndsWith("_eyenew", StringComparison.OrdinalIgnoreCase) && !name.EndsWith("_eyenewadd", StringComparison.OrdinalIgnoreCase))
		{
			return name.EndsWith("_eyenewmul", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static bool IsMicroNoShadowMaterial(string name, string leaf, Surface surface, Material m)
	{
		if (surface == null)
		{
			return false;
		}
		if (surface.IsEye || surface.Glint || surface.Transparent || surface.LiquidBack >= 0)
		{
			return true;
		}
		if (string.Equals(leaf, "eye", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "eyeblend_add", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "eyeblend_multiply", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "ubertrans", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "wobble_liquid", StringComparison.OrdinalIgnoreCase) || string.Equals(leaf, "uv_effect_uvall_fast_2", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (m != null && m.renderQueue >= 2500)
		{
			return true;
		}
		if (!string.IsNullOrEmpty(name) && (name.IndexOf("_eyelash", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("eyelash", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_eyebrow", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_eyenew", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_teeth", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_tongue", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_cornea", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_tear", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_glint", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("_lens", StringComparison.OrdinalIgnoreCase) >= 0))
		{
			return true;
		}
		return false;
	}

	internal static void DisableShadowCasterPass(Material m)
	{
		if (m == null || m.shader == null)
		{
			return;
		}
		m.SetShaderPassEnabled("ShadowCaster", enabled: false);
		Shader shader = m.shader;
		int passCount = m.passCount;
		for (int i = 0; i < passCount; i++)
		{
			string passName = m.GetPassName(i);
			string name = shader.FindPassTagValue(i, LightModeTagId).name;
			if (string.Equals(passName, "ShadowCaster", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "ShadowCaster", StringComparison.OrdinalIgnoreCase))
			{
				if (!string.IsNullOrEmpty(passName))
				{
					m.SetShaderPassEnabled(passName, enabled: false);
				}
				if (!string.IsNullOrEmpty(name))
				{
					m.SetShaderPassEnabled(name, enabled: false);
				}
			}
		}
	}

	private static void EnableOnlyShadowCasterPass(Material m)
	{
		if (m == null || m.shader == null)
		{
			return;
		}
		Shader shader = m.shader;
		int passCount = m.passCount;
		for (int i = 0; i < passCount; i++)
		{
			string passName = m.GetPassName(i);
			string name = shader.FindPassTagValue(i, LightModeTagId).name;
			if (!string.Equals(passName, "ShadowCaster", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "ShadowCaster", StringComparison.OrdinalIgnoreCase))
			{
				if (!string.IsNullOrEmpty(passName))
				{
					m.SetShaderPassEnabled(passName, enabled: false);
				}
				if (!string.IsNullOrEmpty(name))
				{
					m.SetShaderPassEnabled(name, enabled: false);
				}
			}
			else
			{
				if (!string.IsNullOrEmpty(passName))
				{
					m.SetShaderPassEnabled(passName, enabled: true);
				}
				if (!string.IsNullOrEmpty(name))
				{
					m.SetShaderPassEnabled(name, enabled: true);
				}
			}
		}
		for (int j = 0; j < SupportNonShadowPasses.Length; j++)
		{
			m.SetShaderPassEnabled(SupportNonShadowPasses[j], enabled: false);
		}
		m.SetShaderPassEnabled("MotionVectors", enabled: false);
		m.SetShaderPassEnabled("ShadowCaster", enabled: true);
		m.SetOverrideTag("RenderType", "ShadowProxy");
	}

	private void EnsureConsolidatedShadowMaterials(Material companionTemplate, Material nativeUberTemplate, int nativeCasterPass, bool cullOff)
	{
		PackScope packScope = scope;
		if (packScope == null)
		{
			return;
		}
		if (cullOff)
		{
			if (packScope.ConsolidatedShadowSupportOff == null && companionTemplate != null)
			{
				Material material = Own(new Material(companionTemplate)
				{
					name = "Destroyer Consolidated ShadowProxy (Off)"
				});
				material.DisableKeyword("_ALPHATEST_ON");
				if (material.HasProperty("_UseAlphaTest"))
				{
					material.SetFloat("_UseAlphaTest", 0f);
				}
				if (material.HasProperty("_Cull"))
				{
					material.SetFloat("_Cull", 0f);
				}
				if (material.HasProperty("_BaseMap"))
				{
					material.SetTexture("_BaseMap", Texture2D.whiteTexture);
				}
				if (material.HasProperty("_MainTex"))
				{
					material.SetTexture("_MainTex", Texture2D.whiteTexture);
				}
				material.renderQueue = 2000;
				EnableOnlyShadowCasterPass(material);
				packScope.ConsolidatedShadowSupportOff = material;
				consolidatedShadowOffSet.Add(material);
				scopes[material] = packScope;
			}
			if (packScope.ConsolidatedNativeCasterBaseOff == null && nativeUberTemplate != null && nativeCasterPass >= 0)
			{
				Material material2 = Own(new Material(nativeUberTemplate)
				{
					name = "Destroyer Consolidated NativeCaster (Off)"
				});
				material2.DisableKeyword("_ALPHATEST_ON");
				if (material2.HasProperty("_UseAlphaTest"))
				{
					material2.SetFloat("_UseAlphaTest", 0f);
				}
				if (material2.HasProperty("_Cull"))
				{
					material2.SetFloat("_Cull", 0f);
				}
				if (material2.HasProperty("_BaseMap"))
				{
					material2.SetTexture("_BaseMap", Texture2D.whiteTexture);
				}
				if (material2.HasProperty("_MainTex"))
				{
					material2.SetTexture("_MainTex", Texture2D.whiteTexture);
				}
				packScope.ConsolidatedNativeCasterBaseOff = material2;
				packScope.ConsolidatedNativeCasterPassOff = nativeCasterPass;
			}
			if (consolidatedPrepassDepthOff == null && prepassDepthShader != null)
			{
				Material material3 = OwnShared(new Material(prepassDepthShader)
				{
					name = "Destroyer Consolidated PrepassDepth (Off)"
				});
				material3.SetTexture("_BaseMap", Texture2D.whiteTexture);
				material3.SetFloat("_Cull", 0f);
				material3.SetVector("_DstRecCfg", new Vector4(-1f, 0f, 0f, 0f));
				consolidatedPrepassDepthOff = material3;
			}
			return;
		}
		if (packScope.ConsolidatedShadowSupportBack == null && companionTemplate != null)
		{
			Material material4 = Own(new Material(companionTemplate)
			{
				name = "Destroyer Consolidated ShadowProxy (Back)"
			});
			material4.DisableKeyword("_ALPHATEST_ON");
			if (material4.HasProperty("_UseAlphaTest"))
			{
				material4.SetFloat("_UseAlphaTest", 0f);
			}
			if (material4.HasProperty("_Cull"))
			{
				material4.SetFloat("_Cull", 2f);
			}
			if (material4.HasProperty("_BaseMap"))
			{
				material4.SetTexture("_BaseMap", Texture2D.whiteTexture);
			}
			if (material4.HasProperty("_MainTex"))
			{
				material4.SetTexture("_MainTex", Texture2D.whiteTexture);
			}
			material4.renderQueue = 2000;
			EnableOnlyShadowCasterPass(material4);
			packScope.ConsolidatedShadowSupportBack = material4;
			consolidatedShadowBackSet.Add(material4);
			scopes[material4] = packScope;
		}
		if (packScope.ConsolidatedNativeCasterBaseBack == null && nativeUberTemplate != null && nativeCasterPass >= 0)
		{
			Material material5 = Own(new Material(nativeUberTemplate)
			{
				name = "Destroyer Consolidated NativeCaster (Back)"
			});
			material5.DisableKeyword("_ALPHATEST_ON");
			if (material5.HasProperty("_UseAlphaTest"))
			{
				material5.SetFloat("_UseAlphaTest", 0f);
			}
			if (material5.HasProperty("_Cull"))
			{
				material5.SetFloat("_Cull", 2f);
			}
			if (material5.HasProperty("_BaseMap"))
			{
				material5.SetTexture("_BaseMap", Texture2D.whiteTexture);
			}
			if (material5.HasProperty("_MainTex"))
			{
				material5.SetTexture("_MainTex", Texture2D.whiteTexture);
			}
			packScope.ConsolidatedNativeCasterBaseBack = material5;
			packScope.ConsolidatedNativeCasterPassBack = nativeCasterPass;
		}
		if (consolidatedPrepassDepthBack == null && prepassDepthShader != null)
		{
			Material material6 = OwnShared(new Material(prepassDepthShader)
			{
				name = "Destroyer Consolidated PrepassDepth (Back)"
			});
			material6.SetTexture("_BaseMap", Texture2D.whiteTexture);
			material6.SetFloat("_Cull", 2f);
			material6.SetVector("_DstRecCfg", new Vector4(-1f, 0f, 0f, 0f));
			consolidatedPrepassDepthBack = material6;
		}
	}

	internal Material GetConsolidatedShadowSupport(Material anyPackAdapter, bool cullOff)
	{
		if (anyPackAdapter == null || !scopes.TryGetValue(anyPackAdapter, out var value) || value == null)
		{
			return null;
		}
		if (!cullOff)
		{
			return value.ConsolidatedShadowSupportBack;
		}
		return value.ConsolidatedShadowSupportOff;
	}

	internal Material GetConsolidatedPrepassDepth(bool cullOff)
	{
		if (!cullOff)
		{
			return consolidatedPrepassDepthBack;
		}
		return consolidatedPrepassDepthOff;
	}

	internal Material GetConsolidatedNativeCaster(Material supportShadowMat, int lightSlot, bool cullOff, out int passIndex)
	{
		passIndex = -1;
		if (supportShadowMat == null || !scopes.TryGetValue(supportShadowMat, out var value) || value == null)
		{
			return null;
		}
		Material[] array = (cullOff ? value.ConsolidatedNativeCasterOff : value.ConsolidatedNativeCasterBack);
		Material material = (cullOff ? value.ConsolidatedNativeCasterBaseOff : value.ConsolidatedNativeCasterBaseBack);
		passIndex = (cullOff ? value.ConsolidatedNativeCasterPassOff : value.ConsolidatedNativeCasterPassBack);
		if (material == null || passIndex < 0 || (uint)lightSlot >= (uint)array.Length)
		{
			return null;
		}
		if (array[lightSlot] == null)
		{
			scope = value;
			try
			{
				array[lightSlot] = ((lightSlot == 0) ? material : Own(new Material(material)));
			}
			finally
			{
				scope = null;
			}
		}
		return array[lightSlot];
	}

	internal bool IsConsolidatedShadowMaterial(Material m, out bool cullOff)
	{
		if (m != null)
		{
			if (consolidatedShadowBackSet.Contains(m))
			{
				cullOff = false;
				return true;
			}
			if (consolidatedShadowOffSet.Contains(m))
			{
				cullOff = true;
				return true;
			}
		}
		cullOff = false;
		return false;
	}

	internal bool IsNoShadowFoldedClone(Material m)
	{
		if (m != null)
		{
			return noShadowFoldedClones.Contains(m);
		}
		return false;
	}

	internal bool IsNoShadowMicroClone(Material m)
	{
		if (m != null)
		{
			return noShadowMicroClones.Contains(m);
		}
		return false;
	}

	internal Material GetOrCreateNoShadowSupportClone(Material original, bool foldedIntoConsolidated)
	{
		if (original == null || !Surfaces.TryGetValue(original, out var value) || value == null || !scopes.TryGetValue(original, out var value2) || value2 == null)
		{
			return original;
		}
		Dictionary<Material, Material> dictionary = (foldedIntoConsolidated ? foldedCloneBySource : microCloneBySource);
		if (dictionary.TryGetValue(original, out var value3) && value3 != null)
		{
			return value3;
		}
		Material material = new Material(original)
		{
			name = original.name + (foldedIntoConsolidated ? " (folded-noshadow)" : " (micro-noshadow)")
		};
		DisableShadowCasterPass(material);
		owned.Add(material);
		value2.Objects.Add(material);
		value2.ExtraAdapters.Add(material);
		Surfaces[material] = value;
		scopes[material] = value2;
		if (foldedIntoConsolidated)
		{
			noShadowFoldedClones.Add(material);
		}
		else
		{
			noShadowMicroClones.Add(material);
		}
		dictionary[original] = material;
		return material;
	}

	private static void AppendMaterialState(StringBuilder sb, Material m)
	{
		if (m == null || m.shader == null)
		{
			sb.Append("null;");
			return;
		}
		Shader shader = m.shader;
		CultureInfo invariantCulture = CultureInfo.InvariantCulture;
		sb.Append(shader.GetInstanceID()).Append('|').Append(m.renderQueue)
			.Append('|');
		string[] shaderKeywords = m.shaderKeywords;
		if (shaderKeywords != null && shaderKeywords.Length != 0)
		{
			string[] array = new string[shaderKeywords.Length];
			Array.Copy(shaderKeywords, array, shaderKeywords.Length);
			Array.Sort(array, StringComparer.Ordinal);
			for (int i = 0; i < array.Length; i++)
			{
				sb.Append(array[i]).Append(',');
			}
		}
		sb.Append('|');
		int propertyCount = shader.GetPropertyCount();
		for (int j = 0; j < propertyCount; j++)
		{
			int propertyNameId = shader.GetPropertyNameId(j);
			ShaderPropertyType propertyType = shader.GetPropertyType(j);
			sb.Append(propertyNameId).Append('=');
			switch (propertyType)
			{
			case ShaderPropertyType.Texture:
			{
				Texture texture = m.GetTexture(propertyNameId);
				sb.Append((texture != null) ? texture.GetInstanceID() : 0);
				Vector2 textureScale = m.GetTextureScale(propertyNameId);
				Vector2 textureOffset = m.GetTextureOffset(propertyNameId);
				sb.Append('(').Append(((textureScale.x == 0f) ? 0f : textureScale.x).ToString("R", invariantCulture)).Append(',')
					.Append(((textureScale.y == 0f) ? 0f : textureScale.y).ToString("R", invariantCulture))
					.Append(',')
					.Append(((textureOffset.x == 0f) ? 0f : textureOffset.x).ToString("R", invariantCulture))
					.Append(',')
					.Append(((textureOffset.y == 0f) ? 0f : textureOffset.y).ToString("R", invariantCulture))
					.Append(')');
				break;
			}
			case ShaderPropertyType.Color:
			case ShaderPropertyType.Vector:
			{
				Vector4 vector = m.GetVector(propertyNameId);
				sb.Append(((vector.x == 0f) ? 0f : vector.x).ToString("R", invariantCulture)).Append(',').Append(((vector.y == 0f) ? 0f : vector.y).ToString("R", invariantCulture))
					.Append(',')
					.Append(((vector.z == 0f) ? 0f : vector.z).ToString("R", invariantCulture))
					.Append(',')
					.Append(((vector.w == 0f) ? 0f : vector.w).ToString("R", invariantCulture));
				break;
			}
			case ShaderPropertyType.Int:
				sb.Append(m.GetInt(propertyNameId));
				break;
			default:
			{
				float num = m.GetFloat(propertyNameId);
				if (num == 0f)
				{
					num = 0f;
				}
				sb.Append(num.ToString("R", invariantCulture));
				break;
			}
			}
			sb.Append(';');
		}
	}

	internal string GetCanonicalMergeSignature(Material companion)
	{
		if (companion == null || !Surfaces.TryGetValue(companion, out var value) || value == null || value.MergeExempt)
		{
			return null;
		}
		if (value.MergeSignature != null)
		{
			return value.MergeSignature;
		}
		StringBuilder stringBuilder = new StringBuilder(1024);
		stringBuilder.Append(value.Base).Append(',').Append(value.Outline)
			.Append(',')
			.Append(value.HairShadow)
			.Append(',')
			.Append(value.FaceShadow)
			.Append(',')
			.Append(value.Fringe)
			.Append(',')
			.Append(value.Back)
			.Append(',')
			.Append(value.Front)
			.Append(',')
			.Append(value.LiquidBack)
			.Append(',')
			.Append(value.TransOutline)
			.Append(',')
			.Append(value.Under)
			.Append(',')
			.Append(value.UnderOutline)
			.Append(',')
			.Append(value.HairBattle)
			.Append(',')
			.Append(value.FaceSign)
			.Append(',')
			.Append(value.Caster)
			.Append('|')
			.Append(value.ReceivesScreenShadow ? '1' : '0')
			.Append(value.NeedsSurfaceDepth ? '1' : '0')
			.Append(value.Transparent ? '1' : '0')
			.Append(value.IsStrandHair ? '1' : '0')
			.Append(value.NoShadowCaster ? '1' : '0')
			.Append(value.IsAlphaTest ? '1' : '0')
			.Append(value.CullOff ? '1' : '0')
			.Append('#');
		AppendMaterialState(stringBuilder, value.Material);
		stringBuilder.Append("#B#");
		if (value.Battle != null && (object)value.Battle != value.Material)
		{
			stringBuilder.Append((value.Battle.shader != null) ? value.Battle.shader.GetInstanceID() : 0).Append('|');
			if (value.Battle.HasProperty("_RampMap"))
			{
				Texture texture = value.Battle.GetTexture("_RampMap");
				stringBuilder.Append((texture != null) ? texture.GetInstanceID() : 0);
			}
			stringBuilder.Append('|');
			if (value.Battle.HasProperty("_BlendTex"))
			{
				Texture texture2 = value.Battle.GetTexture("_BlendTex");
				stringBuilder.Append((texture2 != null) ? texture2.GetInstanceID() : 0);
			}
		}
		stringBuilder.Append("#R#");
		if (value.PrepassGBuffer != null)
		{
			AppendMaterialState(stringBuilder, value.PrepassGBuffer);
		}
		else if (value.Receiver != null)
		{
			AppendMaterialState(stringBuilder, value.Receiver);
		}
		stringBuilder.Append("#C#");
		AppendMaterialState(stringBuilder, companion);
		value.MergeSignature = stringBuilder.ToString();
		return value.MergeSignature;
	}

	internal bool AnyAdapterReferencedByLayer(Material[] adapters)
	{
		if (Layer == null || adapters == null || adapters.Length == 0)
		{
			return false;
		}
		if (Layer.ReferencesAnyMaterial(adapters))
		{
			return true;
		}
		PackScope value = null;
		for (int i = 0; i < adapters.Length && (!(adapters[i] != null) || !scopes.TryGetValue(adapters[i], out value) || value == null); i++)
		{
		}
		if (value == null || value.ExtraAdapters.Count == 0)
		{
			return false;
		}
		return Layer.ReferencesAnyMaterial(value.ExtraAdapters);
	}

	private void RecordR11Reject(string reason, Material m, string slotName, Texture src, string extra = null)
	{
		if (r11Samples.Count < 8)
		{
			string text = ((m != null) ? m.name : "null");
			string text2 = ((src != null) ? src.name : "null");
			string text3 = ((src != null) ? src.graphicsFormat.ToString() : "?");
			r11Samples.Add(string.IsNullOrEmpty(extra) ? (text + "/" + slotName + "=" + text2 + "(" + text3 + "):" + reason) : (text + "/" + slotName + "=" + text2 + "(" + text3 + "):" + reason + "[" + extra + "]"));
		}
	}

	private bool SlotNeedsAlpha(Material m, string leaf, string slotName, Texture src)
	{
		if (src is Texture2D texture2D && !GraphicsFormatUtility.HasAlphaChannel(texture2D.graphicsFormat))
		{
			return false;
		}
		if (!string.Equals(slotName, "_BaseMap", StringComparison.Ordinal) && !string.Equals(slotName, "_MainTex", StringComparison.Ordinal))
		{
			r11RejSlot++;
			RecordR11Reject("slot", m, slotName, src);
			return true;
		}
		if (!string.Equals(leaf, "uber", StringComparison.OrdinalIgnoreCase) && !string.Equals(leaf, "eye", StringComparison.OrdinalIgnoreCase))
		{
			r11RejLeaf++;
			RecordR11Reject("leaf", m, slotName, src, leaf);
			return true;
		}
		if (m == null)
		{
			r11RejNull++;
			return true;
		}
		if (m.renderQueue >= 2450)
		{
			r11RejQueue++;
			RecordR11Reject("rq", m, slotName, src, m.renderQueue.ToString());
			return true;
		}
		if (m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest") > 0.5f))
		{
			r11RejAt++;
			RecordR11Reject("at", m, slotName, src);
			return true;
		}
		if (IsStencilMasked(m))
		{
			r11RejSt++;
			RecordR11Reject("st", m, slotName, src);
			return true;
		}
		if (m.HasProperty("_Transparent") && m.GetFloat("_Transparent") > 0.5f)
		{
			r11RejTr++;
			RecordR11Reject("tr", m, slotName, src, m.GetFloat("_Transparent").ToString("0.###"));
			return true;
		}
		if (m.HasProperty("_EmissiveIntensity") && m.GetFloat("_EmissiveIntensity") > 0.001f)
		{
			r11RejEm++;
			RecordR11Reject("em", m, slotName, src, m.GetFloat("_EmissiveIntensity").ToString("0.###"));
			return true;
		}
		if (m.HasProperty("_BangsTrans") && m.GetFloat("_BangsTrans") > 0.001f)
		{
			r11RejBt++;
			RecordR11Reject("bt", m, slotName, src, m.GetFloat("_BangsTrans").ToString("0.###"));
			return true;
		}
		string text = ((src != null) ? src.name : null);
		if (!string.IsNullOrEmpty(text) && (text.EndsWith("_da", StringComparison.OrdinalIgnoreCase) || text.IndexOf("_da_", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("_alpha", StringComparison.OrdinalIgnoreCase) >= 0))
		{
			r11RejName++;
			RecordR11Reject("name", m, slotName, src);
			return true;
		}
		return false;
	}

	private static bool IsEyeMap(string shader, string slot)
	{
		if (shader == "eye")
		{
			if (!(slot == "_MainTex"))
			{
				return slot == "_Specularmap";
			}
			return true;
		}
		if (slot == "_MainTex")
		{
			if (!(shader == "eyeblend_add"))
			{
				return shader == "eyeblend_multiply";
			}
			return true;
		}
		return false;
	}

	private Texture NativeColorTexture(Texture src, bool needsAlpha, bool eyeSampler)
	{
		if (QualitySettings.activeColorSpace == ColorSpace.Linear || GraphicsFormatUtility.IsSRGBFormat(src.graphicsFormat))
		{
			return src;
		}
		Texture2D texture2D = src as Texture2D;
		if (texture2D == null)
		{
			throw new InvalidDataException("Expected a 2D source colour map");
		}
		if (!GraphicsFormatUtility.HasAlphaChannel(texture2D.graphicsFormat))
		{
			needsAlpha = false;
		}
		bool flag = scope != null && scope.IsEnemyPack;
		int num = ((scope != null && scope.ColorMaxEdge > 0) ? Mathf.Clamp(scope.ColorMaxEdge, 512, 2048) : (flag ? Mathf.Clamp(EnemyColorMaxEdge, 512, 2048) : (CapPlayableColorTo1024 ? 1024 : Mathf.Clamp(SelfColorMaxEdge, 512, 2048))));
		int num2 = Mathf.Clamp(texture2D.activeMipmapLimit, 0, texture2D.mipmapCount - 1);
		int num3 = num2;
		int num4 = Mathf.Max(1, texture2D.width >> num3);
		int num5 = Mathf.Max(1, texture2D.height >> num3);
		int num6 = texture2D.mipmapCount - num3;
		while ((num4 > num || num5 > num) && num3 < texture2D.mipmapCount - 1)
		{
			num3++;
			num4 = Mathf.Max(1, texture2D.width >> num3);
			num5 = Mathf.Max(1, texture2D.height >> num3);
			num6 = texture2D.mipmapCount - num3;
		}
		int num7 = num3 - num2;
		if (!needsAlpha && !supportsR11G11B10)
		{
			r11RejNoSup++;
		}
		GraphicsFormat graphicsFormat = ((!needsAlpha && supportsR11G11B10) ? GraphicsFormat.B10G11R11_UFloatPack32 : GraphicsFormat.R16G16B16A16_SFloat);
		ColorViewKey colorViewKey = new ColorViewKey
		{
			Src = src,
			Width = num4,
			Height = num5,
			FirstMip = num3,
			EyeSampler = eyeSampler,
			Format = graphicsFormat
		};
		if (graphicsFormat == GraphicsFormat.B10G11R11_UFloatPack32 && !srgbViews.ContainsKey(colorViewKey))
		{
			ColorViewKey colorViewKey2 = new ColorViewKey
			{
				Src = src,
				Width = num4,
				Height = num5,
				FirstMip = num3,
				EyeSampler = eyeSampler,
				Format = GraphicsFormat.R16G16B16A16_SFloat
			};
			if (srgbViews.TryGetValue(colorViewKey2, out var value) && value != null && (!(value is RenderTexture renderTexture) || renderTexture.IsCreated()))
			{
				if (scope != null && scope.ColorKeys.Add(colorViewKey2))
				{
					srgbRefs[colorViewKey2] = (srgbRefs.TryGetValue(colorViewKey2, out var value2) ? value2 : 0) + 1;
				}
				return value;
			}
		}
		if (srgbViews.TryGetValue(colorViewKey, out var value3))
		{
			if (value3 != null && (!(value3 is RenderTexture renderTexture2) || renderTexture2.IsCreated()))
			{
				if (scope != null && scope.ColorKeys.Add(colorViewKey))
				{
					srgbRefs[colorViewKey] = (srgbRefs.TryGetValue(colorViewKey, out var value4) ? value4 : 0) + 1;
				}
				return value3;
			}
			if (value3 is RenderTexture renderTexture3)
			{
				owned.Remove(renderTexture3);
				renderTexture3.Release();
				UnityEngine.Object.Destroy(renderTexture3);
			}
			srgbViews.Remove(colorViewKey);
		}
		RenderTextureDescriptor desc = new RenderTextureDescriptor(num4, num5, graphicsFormat, 0);
		desc.useMipMap = num6 > 1;
		desc.autoGenerateMips = false;
		desc.mipCount = num6;
		desc.msaaSamples = 1;
		RenderTexture renderTexture4 = new RenderTexture(desc)
		{
			name = texture2D.name + " (native linear)",
			wrapModeU = texture2D.wrapModeU,
			wrapModeV = texture2D.wrapModeV,
			filterMode = texture2D.filterMode,
			anisoLevel = texture2D.anisoLevel,
			mipMapBias = texture2D.mipMapBias
		};
		owned.Add(renderTexture4);
		if (!renderTexture4.Create() || renderTexture4.mipmapCount != num6)
		{
			owned.Remove(renderTexture4);
			renderTexture4.Release();
			UnityEngine.Object.Destroy(renderTexture4);
			if (graphicsFormat == GraphicsFormat.B10G11R11_UFloatPack32)
			{
				supportsR11G11B10 = false;
				r11RejNoSup++;
				Plugin.Log?.LogWarning("R11G11B10 mip-chain RT create failed for " + texture2D.name + "; falling back to RGBA16F.");
				return NativeColorTexture(src, needsAlpha: true, eyeSampler);
			}
			AdaptiveMemoryGovernor.NotifyAllocationFailure("ColorView:" + texture2D.name + " " + num4 + "x" + num5);
			throw new InvalidDataException("Source mip chain could not be decoded for " + texture2D.name);
		}
		if (eyeSampler && num6 > 1 && texture2D.filterMode != FilterMode.Point)
		{
			renderTexture4.filterMode = FilterMode.Trilinear;
			renderTexture4.mipMapBias = texture2D.mipMapBias + -0.48542684f;
		}
		CommandBuffer commandBuffer = new CommandBuffer
		{
			name = "Destroyer source texture transfer"
		};
		MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
		materialPropertyBlock.SetTexture("_MainTex", texture2D);
		try
		{
			for (int i = 0; i < num6; i++)
			{
				materialPropertyBlock.SetVector("_FinalTint", new Vector4(0f, 0f, i + num7, 0f));
				commandBuffer.SetRenderTarget(renderTexture4, i);
				commandBuffer.SetViewport(new Rect(0f, 0f, Mathf.Max(1, num4 >> i), Mathf.Max(1, num5 >> i)));
				commandBuffer.DrawProcedural(Matrix4x4.identity, decodeColor, 0, MeshTopology.Triangles, 3, 1, materialPropertyBlock);
			}
			Graphics.ExecuteCommandBuffer(commandBuffer);
		}
		finally
		{
			commandBuffer.Release();
		}
		srgbViews.Add(colorViewKey, renderTexture4);
		if (scope != null && scope.ColorKeys.Add(colorViewKey))
		{
			srgbRefs[colorViewKey] = 1;
		}
		else
		{
			srgbRefs[colorViewKey] = 1;
		}
		return renderTexture4;
	}

	private Material BattleVariant(string leaf, Material input)
	{
		Shader shader = ((scope == null) ? battle : scope.Battle).LoadAsset<Shader>("assets/destroyer/battle/" + leaf + ".shader");
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Unsupported battlefield surface " + leaf);
		}
		Material material = Own(new Material(shader));
		material.CopyPropertiesFromMaterial(input);
		material.shaderKeywords = input.shaderKeywords;
		material.renderQueue = input.renderQueue;
		material.name = input.name;
		return material;
	}

	private static bool IsStencilMasked(Material mat)
	{
		if (mat == null || !mat.HasProperty("_StencilComp"))
		{
			return false;
		}
		float num = mat.GetFloat("_StencilComp");
		if (num != 0f)
		{
			return num != 8f;
		}
		return false;
	}

	private Material CreateHostStageMaterial(Shader stageShader, string matName, Texture baseTex, Vector2 baseScale, Vector2 baseOffset, Texture bumpTex, Vector2 bumpScaleVec, Vector2 bumpOffsetVec, Color srgbColor, float cullMode, float cutoff, float bumpStrength, float sphereNormalBlend, float areaAlbedoScale)
	{
		Material material = Own(new Material(stageShader)
		{
			name = matName
		});
		material.SetTexture("_BaseMap", (baseTex != null) ? baseTex : Texture2D.whiteTexture);
		material.SetTextureScale("_BaseMap", baseScale);
		material.SetTextureOffset("_BaseMap", baseOffset);
		if (bumpTex != null)
		{
			material.SetTexture("_BumpMap", bumpTex);
			material.SetTextureScale("_BumpMap", bumpScaleVec);
			material.SetTextureOffset("_BumpMap", bumpOffsetVec);
		}
		material.SetColor("_BaseColor", srgbColor);
		material.SetFloat("_Cull", cullMode);
		material.SetVector("_DstRecCfg", new Vector4(cutoff, bumpStrength, sphereNormalBlend, areaAlbedoScale));
		return material;
	}

	private static bool IsTranslucentDepthEligible(string name, Color rawBaseColor)
	{
		if (rawBaseColor.a < 0.35f)
		{
			return false;
		}
		if (string.IsNullOrEmpty(name))
		{
			return true;
		}
		if (IsFacialMaterialName(name))
		{
			return false;
		}
		if (name.IndexOf("saihong", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("_glass", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("_goggle", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("_lens", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("jingpian", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("_glint", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return name.IndexOf("_visor", StringComparison.OrdinalIgnoreCase) < 0;
		}
		return false;
	}

	// Generated from the Demo Feet slot scan. Do not give glasses, hair or
    // stockings over intact skin a second receiver.
    private static readonly HashSet<string> BareStockingMaterials = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Faelynn P1 receives light via its continuous skin lining.
        "c_jiangyussr0101_slg_p1_silkstock_ubertrans",
        "c_jiangyussr0101_slg_p2_silkstock_ubertrans",
        "c_qiuhuassr0101_slg_p2_body_silkstock_ubertrans",
        "c_sakurassr0101_slg_p1_silkstock_ubertrans",
        "c_sakurassr0101_slg_p2_silkstock_ubertrans",
        "c_sharkrysr0101_slg_p2_silkstock_ubertrans",
        "c_sharkrysr0101_slg_p3_silkstock_ubertrans",
        "c_yooheessr0101_slg_silkstock1_ubertrans",
    };

    private void PopulateHostStages(Material companion, Surface surface, string leaf, Color rawBaseColor, EnemyNativeMaterial author = null)
	{
		Material material = surface.Material;
		bool flag = (surface.IsEye = leaf == "eye");
		if (leaf == "ubertrans")
		{
			if (prepassDepthShader != null && IsTranslucentDepthEligible(companion.name, rawBaseColor))
			{
				Texture texture = null;
				Vector2 baseScale = Vector2.one;
				Vector2 baseOffset = Vector2.zero;
				string name = ((companion.HasProperty("_BaseMap") && companion.GetTexture("_BaseMap") != null) ? "_BaseMap" : ((companion.HasProperty("_MainTex") && companion.GetTexture("_MainTex") != null) ? "_MainTex" : "_BaseMap"));
				if (companion.HasProperty(name))
				{
					texture = companion.GetTexture(name);
					baseScale = companion.GetTextureScale(name);
					baseOffset = companion.GetTextureOffset(name);
				}
				if (texture == null && material.HasProperty("_BaseMap"))
				{
					texture = material.GetTexture("_BaseMap");
				}
				float cullMode = (material.HasProperty("_Cull") ? material.GetFloat("_Cull") : 0f);
				bool num = (material.HasProperty("_UseAlphaTest") && material.GetFloat("_UseAlphaTest") > 0.5f) || material.IsKeywordEnabled("_ALPHATEST_ON");
				float b = (material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : 0.5f);
				float cutoff = Mathf.Clamp(num ? Mathf.Max(0.35f, b) : 0.35f, 0.35f, 0.9f);
				surface.TransDepth = CreateHostStageMaterial(prepassDepthShader, companion.name + " (trans-depth)", texture, baseScale, baseOffset, null, Vector2.one, Vector2.zero, rawBaseColor, cullMode, cutoff, 0f, 0f, 0f);
                if (!surface.Scope.IsEnemyPack && BareStockingMaterials.Contains(companion.name))
                {
                    // Only the light receiver uses the alpha cut. Never change the visible blend
                    // or inject these translucent surfaces into the opaque world G-buffer.
                    float receiverCut = num ? Mathf.Clamp(b, 0.05f, 0.9f) : cutoff;
                    surface.Receiver = CreateHostStageMaterial(receiverShader, companion.name + " (sock receiver)", texture, baseScale, baseOffset, null, Vector2.one, Vector2.zero, rawBaseColor, cullMode, receiverCut, 0f, 0f, 1f);
                    if (Lighting != null && !surface.Scope.UnverifiedLighting)
                        surface.TaggedReceiver = CreateHostStageMaterial(Lighting.Receiver, companion.name + " (sock L1 receiver)", texture, baseScale, baseOffset, null, Vector2.one, Vector2.zero, rawBaseColor, cullMode, receiverCut, 0f, 0f, 6f);
                }
			}
		}
		else
		{
			if (leaf != "uber" && !flag)
			{
				return;
			}
			Texture texture2 = null;
			Vector2 baseScale2 = Vector2.one;
			Vector2 baseOffset2 = Vector2.zero;
			Texture texture3 = null;
			Vector2 bumpScaleVec = Vector2.one;
			Vector2 bumpOffsetVec = Vector2.zero;
			float cullMode2 = (flag ? 2f : (material.HasProperty("_Cull") ? material.GetFloat("_Cull") : 0f));
			float cutoff2 = -1f;
			float bumpStrength = 0f;
			float num2 = 0f;
			float num3 = 4f;
			if (flag)
			{
				if (companion.HasProperty("_MainTex"))
				{
					texture2 = companion.GetTexture("_MainTex");
					baseScale2 = companion.GetTextureScale("_MainTex");
					baseOffset2 = companion.GetTextureOffset("_MainTex");
				}
				if (texture2 == null && material.HasProperty("_MainTex"))
				{
					texture2 = material.GetTexture("_MainTex");
				}
				rawBaseColor = Color.white;
				num2 = 0.72f;
			}
			else
			{
				string name2 = ((companion.HasProperty("_BaseMap") && companion.GetTexture("_BaseMap") != null) ? "_BaseMap" : ((companion.HasProperty("_MainTex") && companion.GetTexture("_MainTex") != null) ? "_MainTex" : "_BaseMap"));
				if (companion.HasProperty(name2))
				{
					texture2 = companion.GetTexture(name2);
					baseScale2 = companion.GetTextureScale(name2);
					baseOffset2 = companion.GetTextureOffset(name2);
				}
				if (texture2 == null && material.HasProperty("_BaseMap"))
				{
					texture2 = material.GetTexture("_BaseMap");
				}
				if (companion.HasProperty("_BumpMap") && companion.GetTexture("_BumpMap") != null)
				{
					texture3 = companion.GetTexture("_BumpMap");
					bumpScaleVec = companion.GetTextureScale("_BumpMap");
					bumpOffsetVec = companion.GetTextureOffset("_BumpMap");
				}
				else if (material.HasProperty("_BumpMap"))
				{
					texture3 = material.GetTexture("_BumpMap");
				}
				cutoff2 = (((!material.HasProperty("_UseAlphaTest") || !(material.GetFloat("_UseAlphaTest") > 0.5f)) && !material.IsKeywordEnabled("_ALPHATEST_ON")) ? (-1f) : (material.HasProperty("_Cutoff") ? Mathf.Clamp(material.GetFloat("_Cutoff"), 0.02f, 0.98f) : 0.5f));
				bool flag2 = IsFacialMaterialName(companion.name) || (surface.FaceShadow >= 0 && material.IsKeywordEnabled("_USE_BLEND_TEX"));
				bool flag3 = surface.IsStrandHair || companion.name.EndsWith("_hairuber", StringComparison.OrdinalIgnoreCase) || companion.name.EndsWith("_fringeuber", StringComparison.OrdinalIgnoreCase);
				bumpStrength = ((!(texture3 != null) || flag2) ? 0f : (flag3 ? 0.14f : 0.34f));
				num2 = (flag2 ? 0.68f : (flag3 ? 0.36f : 0f));
				bool flag4 = companion.name.EndsWith("_skinuber", StringComparison.OrdinalIgnoreCase);
				bool flag5 = companion.name.IndexOf("_cloth", StringComparison.OrdinalIgnoreCase) >= 0;
				bool flag6 = companion.name.IndexOf("_silkstock", StringComparison.OrdinalIgnoreCase) >= 0;
				float value;
				bool flag7 = (author?.keywords != null && Array.IndexOf(author.keywords, "_RAMPMAP") >= 0) || (author?.floats != null && author.floats.TryGetValue("_UseRampMap", out value) && value > 0.5f) || (material.HasProperty("_UseRampMap") && material.GetFloat("_UseRampMap") > 0.5f) || material.IsKeywordEnabled("_RAMPMAP");
				num3 = (flag2 ? 4f : (surface.IsPhysicalAccessory ? 1f : (flag3 ? 2f : (flag4 ? 3f : ((!flag7) ? 1f : (flag6 ? 6f : (flag5 ? 5f : 1f)))))));
			}
			surface.UsesHairLight = num3 == 2f;
			surface.UsesStocking = num3 == 6f;
			surface.Receiver = CreateHostStageMaterial(receiverShader, companion.name + " (receiver)", texture2, baseScale2, baseOffset2, texture3, bumpScaleVec, bumpOffsetVec, rawBaseColor, cullMode2, cutoff2, bumpStrength, num2, 1f);
			if (Lighting != null && !surface.Scope.UnverifiedLighting)
			{
				surface.TaggedReceiver = CreateHostStageMaterial(Lighting.Receiver, companion.name + " (L1 receiver)", texture2, baseScale2, baseOffset2, texture3, bumpScaleVec, bumpOffsetVec, rawBaseColor, cullMode2, cutoff2, bumpStrength, num2, num3);
			}
			if (!surface.NeedsSurfaceDepth && !surface.Transparent)
			{
				surface.PrepassGBuffer = CreateHostStageMaterial(prepassGBufferShader, companion.name + " (gbuffer)", texture2, baseScale2, baseOffset2, texture3, bumpScaleVec, bumpOffsetVec, rawBaseColor, cullMode2, cutoff2, bumpStrength, num2, 0.88f);
				if (!flag)
				{
					surface.PrepassDepth = CreateHostStageMaterial(prepassDepthShader, companion.name + " (depth)", texture2, baseScale2, baseOffset2, null, Vector2.one, Vector2.zero, rawBaseColor, cullMode2, cutoff2, 0f, 0f, 0f);
				}
			}
		}
	}

	private void BindSurface(Material companion)
	{
		string name = "assets/destroyer/original/materials/" + companion.name.ToLowerInvariant() + ".mat";
		Material material = scope.Source.LoadAsset<Material>(name);
		if (material == null || material.shader == null || !material.shader.isSupported)
		{
			throw new InvalidDataException("Unsupported source material " + companion.name);
		}
		Material m = Own(new Material(material)
		{
			name = companion.name + " native"
		});
		HashSet<string> hashSet = new HashSet<string>(m.GetTag("DSTColorTextures", searchFallbacks: false, "").Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
		string text = m.shader.name.Substring(m.shader.name.LastIndexOf('/') + 1);
		string[] array = m.GetTag("DSTSourceTextures", searchFallbacks: false, "").Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		foreach (string text2 in array)
		{
			Texture texture = (companion.HasProperty(text2) ? companion.GetTexture(text2) : null);
			if (texture == null)
			{
				texture = material.GetTexture(text2);
			}
			if (texture == null)
			{
				throw new InvalidDataException("Unresolved source texture " + companion.name + "/" + text2);
			}
			m.SetTexture(text2, hashSet.Contains(text2) ? NativeColorTexture(texture, SlotNeedsAlpha(m, text, text2, texture), IsEyeMap(text, text2)) : texture);
		}
		Color rawBaseColor = (companion.HasProperty("_BaseColor") ? companion.GetColor("_BaseColor") : (material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white));
		if (QualitySettings.activeColorSpace == ColorSpace.Gamma)
		{
			for (int j = 0; j < m.shader.GetPropertyCount(); j++)
			{
				if (m.shader.GetPropertyType(j) == ShaderPropertyType.Color)
				{
					int propertyNameId = m.shader.GetPropertyNameId(j);
					Color color = m.GetColor(propertyNameId);
					Color linear = color.linear;
					linear.a = color.a;
					m.SetVector(propertyNameId, linear);
				}
			}
		}
		HashSet<string> disabled = new HashSet<string>(m.GetTag("DSTDisabledPasses", searchFallbacks: false, "").Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
		Func<string, int> func = (string n) => (!disabled.Contains(n)) ? m.FindPass(n) : (-1);
		Surface surface = new Surface
		{
			Scope = scope,
			Material = m,
			Base = func("GFCharForward"),
			Outline = func("GFOutline"),
			HairShadow = func("GFHairShadow"),
			FaceShadow = func("GFCharFaceShadow"),
			Fringe = func("GFCharHairTransE"),
			Back = func("GFCharTransBack"),
			Front = func("GFCharTransFront"),
			TransOutline = func("GFCharTransOutline")
		};
		surface.LiquidBack = func("GFLiquidTransBack");
		if (m.GetTag("DSTPhysicalAccessory", searchFallbacks: false, "") == "1")
		{
			m.SetFloat("_GlobalSfxIntensityScale", 1f);
			surface.IsPhysicalAccessory = true;
		}
		if (surface.LiquidBack >= 0)
		{
			string[] array2 = m.GetTag("DSTLiquidAnchor", searchFallbacks: false, "").Split(' ');
			if (array2.Length != 5)
			{
				throw new InvalidDataException("Missing native liquid renderer origin " + companion.name);
			}
			CultureInfo invariantCulture = CultureInfo.InvariantCulture;
			surface.LiquidAnchor = int.Parse(array2[0], invariantCulture);
			surface.LiquidLocal = new Vector3(float.Parse(array2[1], invariantCulture), float.Parse(array2[2], invariantCulture), float.Parse(array2[3], invariantCulture));
			surface.LiquidFill = m.GetFloat("_FillAmount") * float.Parse(array2[4], invariantCulture);
		}
		surface.Under = func("GFCharUnderBG");
		surface.UnderOutline = func("GFCharUnderBGOutline");
		surface.HairBattle = func("GFCharHairTransBattle");
		surface.FaceSign = func("GFCharFaceSign");
		surface.Transparent = surface.Front >= 0;
		surface.NeedsSurfaceDepth = IsStencilMasked(companion) || IsStencilMasked(m) || surface.Transparent;
		string text3 = m.shader.name.Substring(m.shader.name.LastIndexOf('/') + 1);
		surface.IsAlphaTest = m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest") > 0.5f);
		surface.CullOff = m.HasProperty("_Cull") && m.GetFloat("_Cull") < 0.5f;
		surface.NoShadowCaster = IsMicroNoShadowMaterial(companion.name, text3, surface, m);
		if (surface.NoShadowCaster)
		{
			surface.Caster = -1;
			DisableShadowCasterPass(companion);
		}
		else
		{
			surface.Caster = func("ShadowCaster");
			if (surface.Caster >= 0)
			{
				surface.CasterMaterial = Own(new Material(m));
			}
		}
		surface.ReceivesScreenShadow = text3 == "uber" || text3 == "eye" || text3 == "ubertrans";
		if (surface.ReceivesScreenShadow)
		{
			surface.World = Own(new Material(ShaderAsset("world-" + text3)));
			surface.World.CopyPropertiesFromMaterial(m);
			surface.World.shaderKeywords = m.shaderKeywords;
			surface.World.name = m.name + " (map)";
			surface.World.renderQueue = m.renderQueue;
			surface.World.DisableKeyword("_MAIN_LIGHT_SHADOWS_CASCADE");
			bool flag = (surface.IsStrandHair = m.IsKeywordEnabled("_ANISOTROPIC_SPECULAR") && m.HasProperty("_UseSpecularUV2") && m.GetFloat("_UseSpecularUV2") > 0.5f && (!m.HasProperty("_UseBlendTex") || m.GetFloat("_UseBlendTex") < 0.5f) && text3 != "eye");
			surface.Battle = BattleVariant((flag ? "strand-" : "") + text3, m);
			surface.BattleScreen = BattleVariant((flag ? "strand-screen-" : "screen-") + text3, surface.World);
			if (surface.FaceShadow >= 0 && m.IsKeywordEnabled("_USE_BLEND_TEX") && m.HasProperty("_BlendTex"))
			{
				Texture2D texture2D = scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/facefields/" + companion.name.ToLowerInvariant() + ".asset");
				if (texture2D != null)
				{
					surface.Battle.SetTexture("_BlendTex", texture2D);
					surface.BattleScreen.SetTexture("_BlendTex", texture2D);
				}
			}
			if (!flag && m.HasProperty("_RampMap") && m.GetTexture("_RampMap") != null)
			{
				Texture2D texture2D2 = scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/ramps/" + companion.name.ToLowerInvariant() + ".asset");
				if (texture2D2 == null)
				{
					throw new InvalidDataException("Missing battlefield diffuse palette for " + companion.name);
				}
				surface.Battle.SetTexture("_RampMap", texture2D2);
				surface.BattleScreen.SetTexture("_RampMap", texture2D2);
			}
		}
		else if (text3 == "eyeblend_add")
		{
			surface.Glint = true;
			surface.World = (surface.Battle = (surface.BattleScreen = m));
		}
		else
		{
			surface.World = (surface.Battle = (surface.BattleScreen = m));
		}
		if (surface.Base < 0 && !surface.Transparent)
		{
			throw new InvalidDataException("Missing source forward pass " + companion.name);
		}
		PopulateHostStages(companion, surface, text3, rawBaseColor);
		surface.MergeExempt = surface.IsEye || surface.Glint || surface.FaceShadow >= 0 || surface.FaceSign >= 0 || surface.LiquidAnchor >= 0 || surface.IsPhysicalAccessory || IsFacialMaterialName(companion.name);
		if (!surface.NoShadowCaster && !surface.Transparent && !surface.NeedsSurfaceDepth && !surface.IsAlphaTest && text3 == "uber")
		{
			EnsureConsolidatedShadowMaterials(companion, m, surface.Caster, cullOff: false);
			EnsureConsolidatedShadowMaterials(companion, m, surface.Caster, cullOff: true);
		}
		Surfaces.Add(companion, surface);
	}

	private void BindEnemySurface(Material companion, Dictionary<string, EnemyNativeMaterial> byName, bool preferChar = false)
	{
		if (companion == null)
		{
			return;
		}
		byName.TryGetValue(companion.name, out var value);
		string text = ((value != null && !string.IsNullOrEmpty(value.shaderLeaf)) ? value.shaderLeaf.ToLowerInvariant() : "uber");
		if (text != "uber" && text != "ubertrans" && text != "eye" && text != "eyeblend_add" && text != "eyeblend_multiply" && text != "uv_effect_uvall_fast_2" && text != "wobble_liquid")
		{
			text = "uber";
		}
		Shader shader = SharedOrigShader(text, preferChar);
		Material m = Own(new Material(shader)
		{
			name = companion.name + " native"
		});
		string[] keywords;
		if (value != null)
		{
			if (value.floats != null)
			{
				foreach (KeyValuePair<string, float> @float in value.floats)
				{
					if (m.HasProperty(@float.Key))
					{
						m.SetFloat(@float.Key, @float.Value);
					}
				}
			}
			if (value.ints != null)
			{
				foreach (KeyValuePair<string, int> @int in value.ints)
				{
					if (m.HasProperty(@int.Key))
					{
						m.SetInt(@int.Key, @int.Value);
					}
				}
			}
			if (value.colors != null)
			{
				foreach (KeyValuePair<string, float[]> color2 in value.colors)
				{
					if (color2.Value != null && color2.Value.Length >= 4 && m.HasProperty(color2.Key))
					{
						m.SetColor(color2.Key, new Color(color2.Value[0], color2.Value[1], color2.Value[2], color2.Value[3]));
					}
				}
			}
			if (value.keywords != null)
			{
				keywords = value.keywords;
				foreach (string text2 in keywords)
				{
					if (!string.IsNullOrEmpty(text2))
					{
						m.EnableKeyword(text2);
					}
				}
			}
			if (value.renderQueue >= 0)
			{
				m.renderQueue = value.renderQueue;
			}
			else
			{
				m.renderQueue = companion.renderQueue;
			}
		}
		else
		{
			m.CopyPropertiesFromMaterial(companion);
			m.shaderKeywords = companion.shaderKeywords;
			m.renderQueue = companion.renderQueue;
		}
		HashSet<string> hashSet = new HashSet<string>(value?.colorTextures ?? Array.Empty<string>(), StringComparer.Ordinal);
		keywords = value?.sourceTextures ?? new string[7] { "_BaseMap", "_MainTex", "_BumpMap", "_RMOTex", "_RampMap", "_BlendTex", "_EmissionMap" };
		foreach (string text3 in keywords)
		{
			if (string.IsNullOrEmpty(text3) || !m.HasProperty(text3))
			{
				continue;
			}
			Texture texture = (companion.HasProperty(text3) ? companion.GetTexture(text3) : null);
			if (texture == null && text3 == "_BaseMap" && companion.HasProperty("_MainTex"))
			{
				texture = companion.GetTexture("_MainTex");
			}
			if (!(texture == null))
			{
				m.SetTexture(text3, hashSet.Contains(text3) ? NativeColorTexture(texture, SlotNeedsAlpha(m, text, text3, texture), IsEyeMap(text, text3)) : texture);
				if (value?.texTransforms != null && value.texTransforms.TryGetValue(text3, out var value2) && value2 != null && value2.Length >= 4)
				{
					m.SetTextureScale(text3, new Vector2(value2[0], value2[1]));
					m.SetTextureOffset(text3, new Vector2(value2[2], value2[3]));
				}
			}
		}
		if ((text == "uber" || text == "ubertrans") && m.HasProperty("_UseRampMap") && m.GetFloat("_UseRampMap") > 0.5f && m.HasProperty("_RampMap") && m.GetTexture("_RampMap") != null && !m.IsKeywordEnabled("_RAMPMAP"))
		{
			m.EnableKeyword("_RAMPMAP");
		}
		Color rawBaseColor = (m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : (companion.HasProperty("_BaseColor") ? companion.GetColor("_BaseColor") : Color.white));
		if (QualitySettings.activeColorSpace == ColorSpace.Gamma)
		{
			for (int j = 0; j < m.shader.GetPropertyCount(); j++)
			{
				if (m.shader.GetPropertyType(j) == ShaderPropertyType.Color)
				{
					int propertyNameId = m.shader.GetPropertyNameId(j);
					Color color = m.GetColor(propertyNameId);
					Color linear = color.linear;
					linear.a = color.a;
					m.SetVector(propertyNameId, linear);
				}
			}
		}
		HashSet<string> disabled = new HashSet<string>(value?.disabledPasses ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		Func<string, int> func = (string n) => (!disabled.Contains(n)) ? m.FindPass(n) : (-1);
		Surface surface = new Surface
		{
			Scope = scope,
			Material = m,
			Base = func("GFCharForward"),
			Outline = func("GFOutline"),
			HairShadow = func("GFHairShadow"),
			FaceShadow = func("GFCharFaceShadow"),
			Fringe = func("GFCharHairTransE"),
			Back = func("GFCharTransBack"),
			Front = func("GFCharTransFront"),
			TransOutline = func("GFCharTransOutline")
		};
		surface.LiquidBack = func("GFLiquidTransBack");
		if (value != null && value.physicalAccessory)
		{
			m.SetFloat("_GlobalSfxIntensityScale", 1f);
			surface.IsPhysicalAccessory = true;
		}
		if (surface.LiquidBack >= 0 && value != null && !string.IsNullOrEmpty(value.liquidAnchor))
		{
			string[] array = value.liquidAnchor.Split(' ');
			if (array.Length == 5)
			{
				CultureInfo invariantCulture = CultureInfo.InvariantCulture;
				surface.LiquidAnchor = int.Parse(array[0], invariantCulture);
				surface.LiquidLocal = new Vector3(float.Parse(array[1], invariantCulture), float.Parse(array[2], invariantCulture), float.Parse(array[3], invariantCulture));
				surface.LiquidFill = m.GetFloat("_FillAmount") * float.Parse(array[4], invariantCulture);
			}
		}
		surface.Under = func("GFCharUnderBG");
		surface.UnderOutline = func("GFCharUnderBGOutline");
		surface.HairBattle = func("GFCharHairTransBattle");
		surface.FaceSign = func("GFCharFaceSign");
		surface.Transparent = surface.Front >= 0;
		surface.NeedsSurfaceDepth = IsStencilMasked(companion) || IsStencilMasked(m) || surface.Transparent;
		surface.IsAlphaTest = m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_UseAlphaTest") && m.GetFloat("_UseAlphaTest") > 0.5f);
		if (scope.IsEnemyPack && surface.IsAlphaTest && !surface.Transparent && text == "uber" && companion.name.EndsWith("_ubertrans", StringComparison.OrdinalIgnoreCase) && m.HasProperty("_Cull") && m.GetFloat("_Cull") > 0.5f)
		{
			companion.SetOverrideTag("RenderType", "Transparent");
			companion.renderQueue = 3000;
		}
		surface.CullOff = m.HasProperty("_Cull") && m.GetFloat("_Cull") < 0.5f;
		surface.NoShadowCaster = IsMicroNoShadowMaterial(companion.name, text, surface, m);
		if (surface.NoShadowCaster)
		{
			surface.Caster = -1;
			DisableShadowCasterPass(companion);
		}
		else
		{
			surface.Caster = func("ShadowCaster");
			if (surface.Caster >= 0)
			{
				surface.CasterMaterial = Own(new Material(m));
			}
		}
		surface.ReceivesScreenShadow = text == "uber" || text == "eye" || text == "ubertrans";
		if (surface.ReceivesScreenShadow)
		{
			surface.World = Own(new Material(SharedWorldShader(text, preferChar)));
			surface.World.CopyPropertiesFromMaterial(m);
			surface.World.shaderKeywords = m.shaderKeywords;
			surface.World.name = m.name + " (map)";
			surface.World.renderQueue = m.renderQueue;
			surface.World.DisableKeyword("_MAIN_LIGHT_SHADOWS_CASCADE");
			bool flag = (surface.IsStrandHair = m.IsKeywordEnabled("_ANISOTROPIC_SPECULAR") && m.HasProperty("_UseSpecularUV2") && m.GetFloat("_UseSpecularUV2") > 0.5f && (!m.HasProperty("_UseBlendTex") || m.GetFloat("_UseBlendTex") < 0.5f) && text != "eye");
			Shader shader2 = SharedBattleShader((flag ? "strand-" : "") + text, preferChar);
			surface.Battle = Own(new Material(shader2));
			surface.Battle.CopyPropertiesFromMaterial(m);
			surface.Battle.shaderKeywords = m.shaderKeywords;
			surface.Battle.renderQueue = m.renderQueue;
			surface.Battle.name = m.name;
			Shader shader3 = SharedBattleShader((flag ? "strand-screen-" : "screen-") + text, preferChar);
			surface.BattleScreen = Own(new Material(shader3));
			surface.BattleScreen.CopyPropertiesFromMaterial(surface.World);
			surface.BattleScreen.shaderKeywords = surface.World.shaderKeywords;
			surface.BattleScreen.renderQueue = surface.World.renderQueue;
			surface.BattleScreen.name = surface.World.name;
			string text4 = companion.name.ToLowerInvariant();
			if (surface.FaceShadow >= 0 && m.IsKeywordEnabled("_USE_BLEND_TEX") && m.HasProperty("_BlendTex"))
			{
				Texture2D texture2D = null;
				if (sharedBattleMaps != null && scope?.BattleBindings?.battleFields != null && scope.BattleBindings.battleFields.TryGetValue(text4, out var value3) && !string.IsNullOrEmpty(value3))
				{
					texture2D = sharedBattleMaps.LoadAsset<Texture2D>(value3);
				}
				if (texture2D == null && scope?.Battle != null)
				{
					texture2D = scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/facefields/" + text4 + ".asset");
				}
				if (texture2D != null)
				{
					surface.Battle.SetTexture("_BlendTex", texture2D);
					surface.BattleScreen.SetTexture("_BlendTex", texture2D);
				}
			}
			if (!flag && m.HasProperty("_RampMap") && m.GetTexture("_RampMap") != null)
			{
				Texture2D texture2D2 = null;
				if (sharedBattleMaps != null && scope?.BattleBindings?.battleRamps != null && scope.BattleBindings.battleRamps.TryGetValue(text4, out var value4) && !string.IsNullOrEmpty(value4))
				{
					texture2D2 = sharedBattleMaps.LoadAsset<Texture2D>(value4);
				}
				if (texture2D2 == null && scope?.Battle != null)
				{
					texture2D2 = scope.Battle.LoadAsset<Texture2D>("assets/destroyer/battle/ramps/" + text4 + ".asset");
				}
				if (texture2D2 != null)
				{
					surface.Battle.SetTexture("_RampMap", texture2D2);
					surface.BattleScreen.SetTexture("_RampMap", texture2D2);
				}
			}
		}
		else if (text == "eyeblend_add")
		{
			surface.Glint = true;
			surface.World = (surface.Battle = (surface.BattleScreen = m));
		}
		else
		{
			surface.World = (surface.Battle = (surface.BattleScreen = m));
		}
		if (surface.Base >= 0 || surface.Transparent)
		{
			PopulateHostStages(companion, surface, text, rawBaseColor, value);
			surface.MergeExempt = surface.IsEye || surface.Glint || surface.FaceShadow >= 0 || surface.FaceSign >= 0 || surface.LiquidAnchor >= 0 || surface.IsPhysicalAccessory || IsFacialMaterialName(companion.name);
			if (!surface.NoShadowCaster && !surface.Transparent && !surface.NeedsSurfaceDepth && !surface.IsAlphaTest && text == "uber")
			{
				EnsureConsolidatedShadowMaterials(companion, m, surface.Caster, cullOff: false);
				EnsureConsolidatedShadowMaterials(companion, m, surface.Caster, cullOff: true);
			}
			Surfaces.Add(companion, surface);
		}
	}

	private Texture2D Curve(bool identity)
	{
		Texture2D texture2D = Own(new Texture2D(128, 1, TextureFormat.RGBAHalf, mipChain: false, linear: true));
		Color[] array = new Color[128];
		for (int i = 0; i < 128; i++)
		{
			float num = (identity ? ((float)i / 128f) : 0.5f);
			array[i] = new Color(num, num, num, 1f);
		}
		texture2D.SetPixels(array);
		texture2D.wrapMode = TextureWrapMode.Clamp;
		texture2D.filterMode = FilterMode.Bilinear;
		texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		return texture2D;
	}

	internal RenderTexture Lookup(SourceEnvironment scene, bool sceneReferred = false)
	{
		Dictionary<string, RenderTexture> dictionary = (sceneReferred ? sceneLookups : lookups);
		if (!dictionary.TryGetValue(scene.id, out var value) || value == null || !value.IsCreated())
		{
			if (value != null)
			{
				owned.Remove(value);
				value.Release();
				UnityEngine.Object.Destroy(value);
			}
			value = CreateLut(Environments.LutBuilder, scene.post, sceneReferred);
			dictionary[scene.id] = value;
		}
		return value;
	}

	private RenderTexture CreateLut(Shader shader, AuthoredPost profile, bool sceneReferred)
	{
		Material material = Own(new Material(shader));
		if (!sceneReferred && profile.tone == 3)
		{
			material.EnableKeyword("_TONEMAP_UNREAL_FILMIC");
		}
		else if (!sceneReferred && profile.tone == 2)
		{
			material.EnableKeyword("_TONEMAP_ACES");
		}
		else if (!sceneReferred && profile.tone == 1)
		{
			material.EnableKeyword("_TONEMAP_NEUTRAL");
		}
		material.SetFloat("_FilmSlope", profile.film[0]);
		material.SetFloat("_FilmToe", profile.film[1]);
		material.SetFloat("_FilmShoulder", profile.film[2]);
		material.SetFloat("_FilmBlackClip", profile.film[3]);
		material.SetFloat("_FilmWhiteClip", profile.film[4]);
		material.SetVector("_Lut_Params", new Vector4(32f, 0.00048828125f, 1f / 64f, 1.032258f));
		Vector4 value = new Vector4(1f, 1f, 1f, 0f);
		material.SetVector("_ColorBalance", value);
		material.SetVector("_ColorFilter", SourceEnvironments.Rgb(profile.filter).linear);
		material.SetVector("_ChannelMixerRed", new Vector4(1f, 0f, 0f, 0f));
		material.SetVector("_ChannelMixerGreen", new Vector4(0f, 1f, 0f, 0f));
		material.SetVector("_ChannelMixerBlue", new Vector4(0f, 0f, 1f, 0f));
		material.SetVector("_HueSatCon", new Vector4(profile.hue / 360f, 1f + profile.saturation * 0.01f, 1f + profile.contrast * 0.01f, 0f));
		material.SetVector("_Lift", Vector4.zero);
		material.SetVector("_Gamma", value);
		material.SetVector("_Gain", value);
		material.SetVector("_Shadows", value);
		material.SetVector("_Midtones", value);
		material.SetVector("_Highlights", value);
		material.SetVector("_ShaHiLimits", new Vector4(0f, 0.3f, 0.55f, 1f));
		Vector4 value2 = new Vector4(0.5f, 0.5f, 0.5f, 0f);
		material.SetVector("_SplitShadows", value2);
		material.SetVector("_SplitHighlights", value2);
		if (identityCurve == null)
		{
			identityCurve = Curve(identity: true);
			neutralCurve = Curve(identity: false);
		}
		Texture2D value3 = identityCurve;
		Texture2D value4 = neutralCurve;
		string[] array = new string[4] { "_CurveMaster", "_CurveRed", "_CurveGreen", "_CurveBlue" };
		foreach (string name in array)
		{
			material.SetTexture(name, value3);
		}
		array = new string[4] { "_CurveHueVsHue", "_CurveHueVsSat", "_CurveSatVsSat", "_CurveLumVsSat" };
		foreach (string name2 in array)
		{
			material.SetTexture(name2, value4);
		}
		RenderTexture renderTexture = Own(new RenderTexture(1024, 32, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
		{
			name = "Destroyer source studio LUT",
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp
		});
		if (!renderTexture.Create())
		{
			throw new NotSupportedException("Could not allocate the original HDR LUT");
		}
		RenderTexture active = RenderTexture.active;
		try
		{
			Graphics.Blit(null, renderTexture, material, 0);
			return renderTexture;
		}
		finally
		{
			RenderTexture.active = active;
		}
	}

	public void Dispose()
	{
		if (Layer != null)
		{
			Layer.Dispose();
			Layer = null;
		}
		foreach (UnityEngine.Object item in owned)
		{
			RenderTexture renderTexture = item as RenderTexture;
			if (renderTexture != null)
			{
				renderTexture.Release();
			}
			if (item != null)
			{
				UnityEngine.Object.Destroy(item);
			}
		}
		owned.Clear();
		Surfaces.Clear();
		scopes.Clear();
		srgbViews.Clear();
		srgbRefs.Clear();
		lookups.Clear();
		sceneLookups.Clear();
		noShadowFoldedClones.Clear();
		noShadowMicroClones.Clear();
		foldedCloneBySource.Clear();
		microCloneBySource.Clear();
		consolidatedShadowBackSet.Clear();
		consolidatedShadowOffSet.Clear();
		consolidatedPrepassDepthBack = (consolidatedPrepassDepthOff = null);
		if (Environments != null)
		{
			Environments.Dispose();
			Environments = null;
		}
		if (Lighting != null)
		{
			Lighting.Dispose();
			Lighting = null;
		}
		if (Host != null)
		{
			Host.Dispose();
			Host = null;
		}
		if (coverageAssets != null)
		{
			BundleLease.Close(coverageAssets);
			coverageAssets = null;
		}
		if (sharedBattleMaps != null)
		{
			BundleLease.Close(sharedBattleMaps);
			sharedBattleMaps = null;
			sharedBattleMapsChecked = false;
		}
		if (charShaders != null)
		{
			BundleLease.Close(charShaders);
			charShaders = null;
			charShadersChecked = false;
		}
		if (enemyShaders != null)
		{
			BundleLease.Close(enemyShaders);
			enemyShaders = null;
			enemyShadersChecked = false;
		}
		if (receivers != null)
		{
			BundleLease.Close(receivers);
			receivers = null;
		}
		if (battle != null)
		{
			BundleLease.Close(battle);
			battle = null;
		}
		if (bundle != null)
		{
			BundleLease.Close(bundle);
			bundle = null;
		}
	}
}
