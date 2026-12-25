using System;
using System.IO;
using BepInEx;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using Tarkov.CharacterRendering;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class RaidCameraColor : IDisposable
{
	internal static RaidCameraColor Active;

	private const int N = 32;

	private readonly string file;

	private Material process;

	private readonly Material meter;

	private RenderTexture meterTarget;

	private readonly MaterialPropertyBlock meterInput = new MaterialPropertyBlock();

	private bool meterPending;

	private Vector2 limits = new Vector2(0.18f, 1f);

	private Vector2 targetLimits = new Vector2(0.18f, 1f);

	private double limitTime = -1.0;

	private Texture2D neutral;

	private Texture2D saved;

	private RenderTexture lookup;

	private double next;

	private double nextSave;

	private double bakedAt = -1.0;

	private double queuedAt = -1.0;

	private double savedAt = -1.0;

	internal bool Watching;

	private bool pending;

	private bool disposed;

	private bool failed;

	private Camera witnessed;

	private PrismEffects cachedEffect;

	private Camera cachedEffectCam;

	private readonly Action<AsyncGPUReadbackRequest> readMeterCb;

	private readonly Action<AsyncGPUReadbackRequest> storeCb;

	private GameWorld witnessWorld;

	private readonly CommandBuffer cmd = new CommandBuffer
	{
		name = "Sample battlefield exposure and colour"
	};

	private readonly bool[] enabledSpatial = new bool[SpatialKeywords.Length];

	private static readonly string[] SpatialKeywords = new string[12]
	{
		"PRISM_SIMPLE_BLOOM", "PRISM_HDR_BLOOM", "PRISM_USE_STABLEBLOOM", "PRISM_USE_BLOOM", "PRISM_BLOOM_SCREENBLEND", "PRISM_UIBLUR", "PRISM_DOF_LOWSAMPLE", "PRISM_DOF_MEDSAMPLE", "PRISM_DOF_USENEARBLUR", "PRISM_USE_NIGHTVISION",
		"_AOCUTOFF_ON", "_SOURCE_GBUFFER"
	};

	private static readonly string[] SpatialStrength = new string[13]
	{
		"_BloomIntensity", "_DirtIntensity", "_VignetteIntensity", "_FogIntensity", "_GrainIntensity", "_ChromaticIntensity", "_SharpenAmount", "_DofRadius", "_DofUseLerp", "_SunWeight",
		"_AOIntensity", "useNoise", "useNightVision"
	};

	private static readonly string[] BlackInputs = new string[9] { "_Bloom1", "_Bloom2", "_Bloom3", "_Bloom4", "_BloomAcc", "_RaysTexture", "_DirtTex", "_GrainTex", "_BlurredScreenTex" };

	internal float LocalWhitePoint
	{
		get
		{
			if (!Live || !UsesTone || !(limitTime >= 0.0))
			{
				return 0f;
			}
			return limits.y;
		}
	}

	internal bool UsesTone { get; private set; }

	internal bool Live
	{
		get
		{
			if (RaidWorldReady.IsBattleRaid && witnessed != null && CameraManager.Exist && witnessed == CameraManager.Instance.Camera)
			{
				return witnessWorld == Singleton<GameWorld>.Instance;
			}
			return false;
		}
	}

	internal Vector2 HighlightRange(double now)
	{
		if (limitTime < 0.0)
		{
			limitTime = now;
			return limits;
		}
		limits = Vector2.LerpUnclamped(limits, targetLimits, TemporalResponse.Fraction(now - limitTime, 0.1f));
		limitTime = now;
		return limits;
	}

	internal RaidCameraColor(SharedRenderShaders shaders)
	{
		meter = new Material(shaders.ExposureHeadroom);
		readMeterCb = ReadMeter;
		storeCb = Store;
		file = Path.Combine(BepInEx.Paths.CachePath, "gfl2-destroyer-battle-colour-v1-" + QualitySettings.activeColorSpace.ToString() + ".bin");
		Active = this;
		try
		{
			if (File.Exists(file) && new FileInfo(file).Length == 262144)
			{
				byte[] data = File.ReadAllBytes(file);
				saved = new Texture2D(1024, 32, TextureFormat.RGBAHalf, mipChain: false, linear: true);
				saved.LoadRawTextureData(data);
				saved.Apply(updateMipmaps: false, makeNoLongerReadable: true);
				saved.name = "Last battlefield exposure and colour";
			}
		}
		catch (IOException)
		{
		}
	}

	internal Texture ForPreview(bool live)
	{
		if (live && !Live)
		{
			return null;
		}
		if (!(lookup != null))
		{
			return saved;
		}
		return lookup;
	}

	private void Prepare(Shader sh)
	{
		if (process == null || process.shader != sh)
		{
			if (process != null)
			{
				UnityEngine.Object.Destroy(process);
			}
			process = new Material(sh);
		}
		if (neutral != null)
		{
			return;
		}
		neutral = new Texture2D(1024, 32, TextureFormat.RGBAHalf, mipChain: false, linear: true)
		{
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		Color[] array = new Color[32768];
		for (int i = 0; i < 32; i++)
		{
			for (int j = 0; j < 32; j++)
			{
				for (int k = 0; k < 32; k++)
				{
					float num = 0.0020811656f;
					array[j * 32 * 32 + i * 32 + k] = new Color((float)(k * k) * num, (float)(j * j) * num, (float)(i * i) * num, 1f);
				}
			}
		}
		neutral.SetPixels(array);
		neutral.Apply(updateMipmaps: false, makeNoLongerReadable: true);
		lookup = new RenderTexture(1024, 32, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
		{
			name = "Battlefield exposure and colour",
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		lookup.Create();
		meterTarget = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
		{
			name = "Character exposure headroom"
		};
		meterTarget.Create();
	}

	internal void Observe(PrismEffects effect, Material original)
	{
		if (!Watching || disposed || failed || original == null || Time.unscaledTimeAsDouble < next || !CameraManager.Exist || !RaidWorldReady.IsBattleRaid)
		{
			return;
		}
		if ((object)effect != cachedEffect || cachedEffectCam == null)
		{
			cachedEffect = effect;
			cachedEffectCam = effect.GetComponent<Camera>();
		}
		Camera camera = cachedEffectCam;
		if (camera != CameraManager.Instance.Camera || Singleton<GameWorld>.Instance.MainPlayer == null || (Live && Singleton<GameWorld>.Instance.MainPlayer.IsInventoryOpened))
		{
			return;
		}
		RenderTexture active = RenderTexture.active;
		try
		{
			next = Time.unscaledTimeAsDouble + 0.35;
			GameWorld instance = Singleton<GameWorld>.Instance;
			bool flag = witnessed != camera || witnessWorld != instance;
			witnessed = camera;
			witnessWorld = instance;
			UsesTone = effect.useTonemap;
			Prepare(original.shader);
			process.CopyPropertiesFromMaterial(original);
			process.shaderKeywords = original.shaderKeywords;
			string[] spatialStrength = SpatialStrength;
			foreach (string name in spatialStrength)
			{
				process.SetFloat(name, 0f);
			}
			spatialStrength = BlackInputs;
			foreach (string name2 in spatialStrength)
			{
				process.SetTexture(name2, Texture2D.blackTexture);
			}
			process.SetTexture("_AOTex", Texture2D.whiteTexture);
			if (effect.useExposure && effect.AdaptationTexture != null)
			{
				process.SetTexture("_BrightnessTexture", effect.AdaptationTexture);
			}
			cmd.Clear();
			for (int j = 0; j < SpatialKeywords.Length; j++)
			{
				string keyword = SpatialKeywords[j];
				enabledSpatial[j] = Shader.IsKeywordEnabled(keyword);
				process.DisableKeyword(keyword);
				if (enabledSpatial[j])
				{
					cmd.DisableShaderKeyword(keyword);
				}
			}
			cmd.Blit(neutral, lookup, process, 0);
			for (int k = 0; k < SpatialKeywords.Length; k++)
			{
				if (enabledSpatial[k])
				{
					cmd.EnableShaderKeyword(SpatialKeywords[k]);
				}
			}
			bool flag2 = QualitySettings.activeColorSpace == ColorSpace.Gamma;
			meterInput.SetTexture("_MainTex", lookup);
			meterInput.SetVector("_FinalTint", new Vector4(flag2 ? 1 : 0, flag2 ? 0.74f : Mathf.GammaToLinearSpace(0.74f), flag2 ? 0.96f : Mathf.GammaToLinearSpace(0.96f), 0f));
			cmd.SetRenderTarget(meterTarget);
			cmd.SetViewport(new Rect(0f, 0f, 1f, 1f));
			cmd.DrawProcedural(Matrix4x4.identity, meter, 0, MeshTopology.Triangles, 3, 1, meterInput);
			Graphics.ExecuteCommandBuffer(cmd);
			if (!meterPending && SystemInfo.supportsAsyncGPUReadback)
			{
				meterPending = true;
				AsyncGPUReadback.Request(meterTarget, 0, readMeterCb);
			}
			bakedAt = Time.unscaledTimeAsDouble;
			if (flag)
			{
				Plugin.Log.LogInfo("Using battlefield colour settings for inventory: tone=" + effect.useTonemap + " " + effect.tonemapType.ToString() + ", exposure=" + effect.useExposure + ", gamma=" + effect.useGammaCorrection + ", LUT=" + effect.useLut);
			}
			if (!pending && SystemInfo.supportsAsyncGPUReadback && Time.unscaledTimeAsDouble >= nextSave)
			{
				nextSave = Time.unscaledTimeAsDouble + 20.0;
				RememberLatest();
			}
		}
		catch (Exception ex)
		{
			failed = true;
			Plugin.Log.LogWarning("Battlefield camera colour unavailable: " + ex.Message);
		}
		finally
		{
			RenderTexture.active = active;
		}
	}

	private void ReadMeter(AsyncGPUReadbackRequest request)
	{
		meterPending = false;
		if (disposed || request.hasError)
		{
			return;
		}
		NativeArray<float> data = request.GetData<float>();
		if (data.Length < 2)
		{
			return;
		}
		float num = data[0];
		float num2 = data[1];
		if (!float.IsNaN(num) && !float.IsNaN(num2) && !float.IsInfinity(num) && !float.IsInfinity(num2))
		{
			if (num2 > num + 0.0001f)
			{
				targetLimits = new Vector2(num, num2);
			}
			else
			{
				targetLimits = new Vector2(1f, 4f);
			}
		}
	}

	internal void RememberLatest()
	{
		if (!pending && !(lookup == null) && !(savedAt >= bakedAt) && SystemInfo.supportsAsyncGPUReadback)
		{
			pending = true;
			queuedAt = bakedAt;
			AsyncGPUReadback.Request(lookup, 0, storeCb);
		}
	}

	private void Store(AsyncGPUReadbackRequest request)
	{
		pending = false;
		if (disposed || request.hasError)
		{
			return;
		}
		try
		{
			NativeArray<byte> data = request.GetData<byte>();
			if (data.Length == 262144)
			{
				byte[] bytes = data.ToArray();
				AsyncFileReplace.Enqueue(file, bytes, null, "CameraColor");
				savedAt = queuedAt;
			}
		}
		catch (IOException)
		{
		}
	}

	public void Dispose()
	{
		if (lookup != null && !failed && bakedAt > savedAt && SystemInfo.supportsAsyncGPUReadback)
		{
			try
			{
				AsyncGPUReadbackRequest asyncGPUReadbackRequest = AsyncGPUReadback.Request(lookup);
				asyncGPUReadbackRequest.WaitForCompletion();
				if (!asyncGPUReadbackRequest.hasError)
				{
					NativeArray<byte> data = asyncGPUReadbackRequest.GetData<byte>();
					if (data.Length == 262144)
					{
						AsyncFileReplace.FlushPathSync(file, data.ToArray(), null, "CameraColor");
						savedAt = bakedAt;
					}
				}
			}
			catch (InvalidOperationException)
			{
			}
		}
		else
		{
			AsyncFileReplace.FlushPathSync(file);
		}
		disposed = true;
		if (Active == this)
		{
			Active = null;
		}
		cmd.Release();
		UnityEngine.Object.Destroy(meter);
		if (meterTarget != null)
		{
			meterTarget.Release();
			UnityEngine.Object.Destroy(meterTarget);
		}
		if (process != null)
		{
			UnityEngine.Object.Destroy(process);
		}
		if (neutral != null)
		{
			UnityEngine.Object.Destroy(neutral);
		}
		if (saved != null)
		{
			UnityEngine.Object.Destroy(saved);
		}
		if (lookup != null)
		{
			lookup.Release();
			UnityEngine.Object.Destroy(lookup);
		}
	}
}
