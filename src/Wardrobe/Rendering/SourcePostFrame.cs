using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SourcePostFrame : IDisposable
{
	private readonly NativeLibrary library;

	private readonly Material opaque;

	private readonly Material uber;

	private readonly Material final;

	private readonly Material prepare;

	private readonly Material bloomSetup;

	private readonly Material bloomDown;

	private readonly Material temporal;

	private readonly bool world;

	private readonly Material gradeBlend;

	private readonly Material[] grades;

	private readonly MaterialPropertyBlock gradeProperties = new MaterialPropertyBlock();

	private RenderTexture gradeScratch;

	private int gradeScratchIdleFrames;

	private readonly Material[] bloomUp = new Material[3];

	private readonly Material shaftDown;

	private readonly Material shaftAdd;

	private readonly Material shaftMask;

	private readonly Material sceneDecode;

	private readonly Material[] shaftBlur = new Material[3];

	private RenderTexture shaftA;

	private RenderTexture shaftB;

	private RenderTexture shaftRaw;

	private RenderTexture shaftWorld;

	private RenderTexture shaftMix;

	private Vector3 shaftSun;

	private bool worldShaft;

	private readonly RenderTexture[] down = new RenderTexture[5];

	private readonly RenderTexture[] up = new RenderTexture[3];

	private readonly Vector4[] heightFog = new Vector4[4];

	private readonly Dictionary<string, Color> black = new Dictionary<string, Color>();

	private RenderTexture aoMain;

	private RenderTexture aoHorizontal;

	private RenderTexture aoFinal;

	private readonly RenderTexture[] historyColor = new RenderTexture[2];

	private readonly RenderTexture[] historyLum = new RenderTexture[2];

	private readonly RenderTexture[] historyDepth = new RenderTexture[2];

	private int previousFrame = -2;

	private int writeIndex;

	private string previousProfile;

	private Vector3 previousPosition;

	private Quaternion previousRotation;

	private float previousFov;

	private Matrix4x4 previousViewProjection;

	private readonly Mesh fullscreen;

	private readonly Mesh fullscreenCullSafe;

	internal RenderTexture OpaqueColor;

	internal RenderTexture Straight;

	internal RenderTexture Graded;

	internal RenderTexture Output;

	private static readonly int DepthInput = Shader.PropertyToID("_DepthTexture");

	private bool warnedAO;

	internal bool UsedAO;

	internal bool UsedBloom;

	internal bool UsedFog;

	internal bool UsedTemporal;

	internal bool UsedShaft;

	internal string ActiveProfile;

	internal bool SceneReferred;

	internal bool HostBloom;

	// Set on every camera pass. The same authored grade is shared with inventory previews.
	internal float ExposureOffsetEv;

	private readonly ShadowTransitionHistory edgeHistory;

	internal RenderTexture EdgeResult { get; private set; }

	private static void BindCameraDepth(CommandBuffer cb, ComputeShader shader, int kernel, Camera camera)
	{
		if (camera.actualRenderingPath == RenderingPath.DeferredShading)
		{
			cb.SetComputeTextureParam(shader, kernel, DepthInput, BuiltinRenderTextureType.ResolvedDepth);
		}
		else if (camera.targetTexture != null && camera.targetTexture.depth > 0 && camera.targetTexture.antiAliasing == 1)
		{
			cb.SetComputeTextureParam(shader, kernel, DepthInput, camera.targetTexture, 0, RenderTextureSubElement.Depth);
		}
		else
		{
			cb.SetComputeTextureParam(shader, kernel, DepthInput, BuiltinRenderTextureType.Depth);
		}
	}

	internal SourcePostFrame(NativeLibrary source, bool world)
	{
		if (world)
		{
			edgeHistory = new ShadowTransitionHistory(source.Host.ShadowEdgeHistory);
		}
		this.world = world;
		library = source;
		SourceEnvironments environments = source.Environments;
		if (world)
		{
			gradeBlend = new Material(source.Host.AddColor);
			grades = new Material[environments.Grades.Count];
			for (int i = 0; i < grades.Length; i++)
			{
				grades[i] = new Material(environments.Uber);
			}
		}
		opaque = new Material(environments.Opaque);
		uber = new Material(environments.Uber);
		final = new Material(environments.Final);
		prepare = new Material(source.Prepare);
		bloomSetup = new Material(environments.Bloom);
		bloomDown = new Material(environments.Bloom);
		if (!world)
		{
			temporal = new Material(environments.Temporal);
			shaftDown = new Material(environments.Shaft);
			shaftAdd = new Material(environments.Shaft);
			shaftMask = new Material(source.Prepare);
			sceneDecode = new Material(source.ColorTransfer);
			for (int j = 0; j < 3; j++)
			{
				shaftBlur[j] = new Material(environments.Shaft);
			}
		}
		Vector3[] vertices = new Vector3[4]
		{
			new Vector3(-1f, -1f, 0f),
			new Vector3(-1f, 1f, 0f),
			new Vector3(1f, -1f, 0f),
			new Vector3(1f, 1f, 0f)
		};
		fullscreen = new Mesh
		{
			name = "Destroyer native post quad"
		};
		fullscreen.vertices = vertices;
		float num = 1f;
		Vector2[] uv = new Vector2[4]
		{
			new Vector2(0f, 1f - num),
			new Vector2(0f, num),
			new Vector2(1f, 1f - num),
			new Vector2(1f, num)
		};
		fullscreen.uv = uv;
		fullscreen.triangles = new int[6] { 0, 2, 1, 2, 3, 1 };
		fullscreen.UploadMeshData(markNoLongerReadable: true);
		fullscreenCullSafe = new Mesh
		{
			name = "Destroyer native post quad (cull-safe)"
		};
		fullscreenCullSafe.vertices = vertices;
		fullscreenCullSafe.uv = uv;
		fullscreenCullSafe.triangles = new int[12]
		{
			0, 2, 1, 2, 3, 1, 0, 1, 2, 2,
			1, 3
		};
		fullscreenCullSafe.UploadMeshData(markNoLongerReadable: true);
		for (int k = 0; k < 3; k++)
		{
			bloomUp[k] = new Material(environments.Bloom);
		}
	}

	private static void Keyword(Material m, string key, bool on)
	{
		if (on)
		{
			m.EnableKeyword(key);
		}
		else
		{
			m.DisableKeyword(key);
		}
	}

	internal void CaptureShaftInput(CommandBuffer cb, Camera camera, SourceEnvironment scene, Vector3 direction, int w, int h, Mesh triangle)
	{
		worldShaft = false;
		UsedShaft = false;
		if (world || scene.post.shaftIntensity <= 0f)
		{
			return;
		}
		shaftSun = camera.WorldToViewportPoint(camera.transform.position - direction * 10000f);
		if (!(shaftSun.z >= 0f) && !(shaftSun.x < -0.5f) && !(shaftSun.x > 1.5f) && !(shaftSun.y < -0.5f) && !(shaftSun.y > 1.5f))
		{
			Target(ref shaftRaw, w, h, RenderTextureFormat.ARGBHalf, "source shaft world feed");
			cb.Blit(BuiltinRenderTextureType.CameraTarget, shaftRaw);
			if (QualitySettings.activeColorSpace == ColorSpace.Gamma)
			{
				Target(ref shaftWorld, w, h, RenderTextureFormat.ARGBHalf, "linear world shaft feed");
				sceneDecode.SetTexture("_MainTex", shaftRaw);
				sceneDecode.SetVector("_FinalTint", Vector4.zero);
				cb.SetRenderTarget(shaftWorld);
				cb.SetViewport(new Rect(0f, 0f, w, h));
				cb.DrawMesh(triangle, Matrix4x4.identity, sceneDecode, 0, 0);
			}
			worldShaft = true;
		}
	}

	private void RecordShaft(CommandBuffer cb, AuthoredPost p, RenderTexture coverage, Mesh triangle)
	{
		UsedShaft = worldShaft;
		if (worldShaft)
		{
			int width = Straight.width;
			int height = Straight.height;
			int num = Mathf.Clamp(p.shaftScale, 0, 5);
			Target(ref shaftA, width >> num, height >> num, RenderTextureFormat.ARGBHalf, "source shaft A");
			Target(ref shaftB, width >> num, height >> num, RenderTextureFormat.ARGBHalf, "source shaft B");
			Target(ref shaftMix, width, height, RenderTextureFormat.ARGBHalf, "source surface plus shaft");
			Vector4 value = new Vector4(shaftSun.x, shaftSun.y, shaftSun.z, 1f);
			Vector4 value2 = new Vector4(p.shaftTint[0], p.shaftTint[1], p.shaftTint[2], p.shaftThreshold);
			Vector4 value3 = new Vector4(p.shaftDepth, p.shaftIntensity, 1f, p.shaftMax);
			shaftDown.SetVector("_LightShaftParams1", value);
			shaftDown.SetVector("_LightShaftParams2", value2);
			shaftDown.SetVector("_LightShaftParams3", value3);
			cb.Blit((QualitySettings.activeColorSpace == ColorSpace.Gamma) ? shaftWorld : shaftRaw, shaftA, shaftDown, 0);
			RenderTexture renderTexture = shaftA;
			RenderTexture renderTexture2 = shaftB;
			for (int i = 0; i < 3; i++)
			{
				Material material = shaftBlur[i];
				material.SetVector("_LightShaftParams1", value);
				material.SetVector("_LightShaftParams2", value2);
				material.SetVector("_LightShaftParams3", value3);
				material.SetVector("_LightShaftParams4", new Vector4(p.shaftSamples, (float)i * p.shaftDistance, i, p.shaftBase));
				cb.Blit(renderTexture, renderTexture2, material, 1);
				RenderTexture renderTexture3 = renderTexture;
				renderTexture = renderTexture2;
				renderTexture2 = renderTexture3;
			}
			cb.Blit(Straight, shaftMix);
			shaftAdd.SetTexture("_LightShaft_Texture", renderTexture);
			cb.Blit(renderTexture, shaftMix, shaftAdd, 2);
			shaftMask.SetTexture("_MainTex", shaftMix);
			shaftMask.SetTexture("_Specularmap", coverage);
			shaftMask.SetVector("_FinalTint", new Vector4(0f, 1f, 0f, 0f));
			cb.SetRenderTarget(Straight);
			cb.SetViewport(new Rect(0f, 0f, width, height));
			cb.DrawMesh(triangle, Matrix4x4.identity, shaftMask, 0, 0);
		}
	}

	private static void Drop(ref RenderTexture t)
	{
		if (t != null)
		{
			t.Release();
			UnityEngine.Object.Destroy(t);
			t = null;
		}
	}

	private static void Target(ref RenderTexture t, int w, int h, RenderTextureFormat format, string name, bool rw = false, int samples = 1, int depth = 0)
	{
		w = Mathf.Max(1, w);
		h = Mathf.Max(1, h);
		if (!(t != null) || t.width != w || t.height != h || t.antiAliasing != samples || !t.IsCreated())
		{
			Drop(ref t);
			t = new RenderTexture(w, h, depth, format, RenderTextureReadWrite.Linear)
			{
				name = "Destroyer " + name,
				antiAliasing = samples,
				enableRandomWrite = rw,
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
			if (!t.Create())
			{
				throw new NotSupportedException("Cannot create native " + name);
			}
		}
	}

	private static Vector4 ZParams(Camera c)
	{
		float num = c.farClipPlane / c.nearClipPlane;
		float num2 = (SystemInfo.usesReversedZBuffer ? (num - 1f) : (1f - num));
		float num3 = (SystemInfo.usesReversedZBuffer ? 1f : num);
		return new Vector4(num2, num3, num2 / c.farClipPlane, num3 / c.farClipPlane);
	}

	internal RenderTexture OpaquePass(CommandBuffer cb, Camera cam, SourceEnvironment scene, RenderTexture lit, RenderTexture normals, bool depthReady)
	{
		ActiveProfile = scene.post.name;
		AuthoredPost post = scene.post;
		ComputeShader gtao = library.Environments.Gtao;
		bool flag = !world && !PreviewResources.LoadingOrMultiPreviewActive;
		UsedAO = flag && depthReady && post.ao > 0f && gtao != null && SystemInfo.supportsComputeShaders && SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8) && SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32);
		if (flag && depthReady && post.ao > 0f && !UsedAO && !warnedAO)
		{
			warnedAO = true;
			Plugin.Log.LogWarning("This backend cannot dispatch the original PC GTAO kernels.");
		}
		UsedFog = !world && (post.fogLinear || post.fogHeightEnabled);
		if (!UsedAO && !UsedFog)
		{
			return lit;
		}
		int width = lit.width;
		int height = lit.height;
		Target(ref OpaqueColor, width, height, RenderTextureFormat.ARGBHalf, "opaque source effects", rw: false, lit.antiAliasing);
		Matrix4x4 gPUProjectionMatrix = GL.GetGPUProjectionMatrix(cam.projectionMatrix, renderIntoTexture: true);
		if (UsedAO)
		{
			RecordAO(cb, gtao, cam, gPUProjectionMatrix, normals, post, width, height);
		}
		Keyword(opaque, "_SSAO", UsedAO);
		Keyword(opaque, "_MRT", on: true);
		Keyword(opaque, "_EXPONENTIAL_HEIGHT_FOG_OPAQUE_POST", UsedFog && post.fogHeightEnabled);
		Keyword(opaque, "_LINEAR_FOG_ONLY", UsedFog && post.fogLinear && !post.fogHeightEnabled);
		opaque.SetTexture("_CameraColorTexture", lit);
		opaque.SetTexture("_CameraColorTextureExt", normals);
		if (UsedAO)
		{
			opaque.SetTexture("_ScreenSpaceOcclusionTexture", aoFinal);
			opaque.SetFloat("_AOIntensity", post.ao);
		}
		opaque.SetMatrix("_ViewProjInv", (gPUProjectionMatrix * cam.worldToCameraMatrix).inverse);
		float num = Mathf.Max(0.0001f, post.fogFar - post.fogNear);
		opaque.SetVector("_GFFogParams", post.fogLinear ? new Vector4(0f, 1f, 1f / num, (0f - post.fogNear) / num) : new Vector4(0f, 1f, -1f, -100000f));
		opaque.SetVector("_GFFogColor", SourceEnvironments.Rgb(post.fogColor).linear);
		opaque.SetVector("_GlobalSceneColor", Color.white);
		opaque.SetFloat("_GlobalSceneColorWeight", 0f);
		if (post.fogHeightEnabled)
		{
			float num2 = post.fogHeight * 100f;
			float num3 = num2 + post.fogHeightOffset * 100f;
			float num4 = float.MaxValue;
			if (post.fogDensity > 0f)
			{
				num4 = num2 + 65536f;
			}
			if (post.fogSecondDensity > 0f)
			{
				num4 = Mathf.Min(num4, num3 + 65536f);
			}
			float num5 = Mathf.Min(cam.transform.position.y * 100f, num4);
			float num6 = post.fogFalloff / 1000f;
			float num7 = post.fogSecondFalloff / 1000f;
			float num8 = post.fogDensity / 1000f;
			float num9 = post.fogSecondDensity / 1000f;
			heightFog[0] = new Vector4(num8 * Mathf.Pow(2f, Mathf.Clamp((0f - num6) * (num5 - num2), -125f, 126f)), num6, num4, post.fogStart * 100f);
			heightFog[1] = new Vector4(num9 * Mathf.Pow(2f, Mathf.Clamp((0f - num7) * (num5 - num3), -125f, 126f)), num7, num9, num3);
			heightFog[2] = new Vector4(num8, num2, 1f, 0f);
			Color linear = SourceEnvironments.Rgb(post.fogScatter).linear;
			heightFog[3] = new Vector4(linear.r, linear.g, linear.b, 1f - post.fogMax);
			opaque.SetVectorArray("_ExponentialHeightFogParameters", heightFog);
		}
		cb.Blit(lit, OpaqueColor, opaque, 0);
		return OpaqueColor;
	}

	private void RecordAO(CommandBuffer cb, ComputeShader cs, Camera cam, Matrix4x4 proj, RenderTexture extra, AuthoredPost p, int w, int h)
	{
		int num = Mathf.Max(1, p.aoScale);
		int w2 = (w + num - 1) / num;
		int h2 = (h + num - 1) / num;
		Target(ref aoMain, w2, h2, RenderTextureFormat.ARGB32, "GTAO horizons", rw: true);
		Target(ref aoHorizontal, w, h2, RenderTextureFormat.ARGB32, "GTAO horizontal", rw: true);
		Target(ref aoFinal, w, h, RenderTextureFormat.R8, "GTAO vertical", rw: true);
		int num2 = cs.FindKernel("GTAOMain");
		int num3 = cs.FindKernel("BlurHorizontalMain");
		int num4 = cs.FindKernel("BlurVerticalMain");
		cb.SetComputeIntParam(cs, "_FrameIndex", (!world) ? (Time.frameCount % 64) : 0);
		cb.SetComputeIntParam(cs, "_DownsamplingFactor", num);
		cb.SetComputeVectorParam(cs, "_TextureSize", new Vector4(w, h, 1f / (float)w, 1f / (float)h));
		cb.SetComputeFloatParam(cs, "_SampleRadius", p.aoRadius);
		cb.SetComputeFloatParam(cs, "_DistributionPower", p.aoPower);
		cb.SetComputeFloatParam(cs, "_FalloffRange", p.aoFalloff);
		cb.SetComputeVectorParam(cs, "_ZBufferParams", ZParams(cam));
		cb.SetComputeMatrixParam(cs, "glstate_matrix_projection", proj);
		cb.SetComputeMatrixParam(cs, "unity_MatrixV", cam.worldToCameraMatrix);
		cb.SetComputeTextureParam(cs, num2, "_CameraColorTextureExt", extra);
		BindCameraDepth(cb, cs, num2, cam);
		cb.SetComputeTextureParam(cs, num2, "_RW_GTAOTexture", aoMain);
		Dispatch(cb, cs, num2, w2, h2);
		BindCameraDepth(cb, cs, num3, cam);
		cb.SetComputeTextureParam(cs, num3, "_GTAOTexture", aoMain);
		cb.SetComputeTextureParam(cs, num3, "_RW_BlurTexture", aoHorizontal);
		Dispatch(cb, cs, num3, w, h2);
		BindCameraDepth(cb, cs, num4, cam);
		cb.SetComputeTextureParam(cs, num4, "_GTAOTexture", aoHorizontal);
		cb.SetComputeTextureParam(cs, num4, "_RW_FinalAOTexture", aoFinal);
		Dispatch(cb, cs, num4, w, h);
	}

	private static void Dispatch(CommandBuffer cb, ComputeShader shader, int kernel, int w, int h)
	{
		shader.GetKernelThreadGroupSizes(kernel, out var x, out var y, out var _);
		cb.DispatchCompute(shader, kernel, (w + (int)x - 1) / (int)x, (h + (int)y - 1) / (int)y, 1);
	}

	private static Color BloomTint(AuthoredPost p, int i)
	{
		int num = 3 * i;
		return new Color(p.bloomTints[num], p.bloomTints[num + 1], p.bloomTints[num + 2], 0f);
	}

	private void RecordBloom(CommandBuffer cb, AuthoredPost p, RenderTexture input, RenderTexture extra)
	{
		int num = input.width;
		int num2 = input.height;
		RenderTexture renderTexture = input;
		bloomSetup.SetVector("_ParamsMobile", new Vector4(p.threshold, p.bloom, p.bloomClamping, 0f));
		bloomSetup.SetTexture("_CameraColorTextureExt", extra);
		Keyword(bloomSetup, "_MRT", on: true);
		Keyword(bloomSetup, "_BLOOM_USE_LUMINACE", p.bloomType == 0);
		for (int i = 0; i < 5; i++)
		{
			num = Mathf.Max(1, num >> 1);
			num2 = Mathf.Max(1, num2 >> 1);
			Target(ref down[i], num, num2, RenderTextureFormat.ARGBHalf, "source bloom down " + i);
			cb.Blit(renderTexture, down[i], (i == 0) ? bloomSetup : bloomDown, (i == 0) ? (UsedTemporal ? 5 : 0) : (p.bloomHigh ? 1 : 3));
			renderTexture = down[i];
		}
		for (int num3 = 2; num3 >= 0; num3--)
		{
			RenderTexture renderTexture2 = down[num3 + 1];
			Target(ref up[num3], renderTexture2.width, renderTexture2.height, RenderTextureFormat.ARGBHalf, "source bloom up " + num3);
			Material material = bloomUp[num3];
			Color color = BloomTint(p, num3);
			material.SetVector("_ParamsMobileTintA", color * (p.bloom * (p.bloomHigh ? 1f : 2.5f) * ((num3 == 0) ? 0.5f : 1f)));
			material.SetVector("_ParamsMobileTintB", color);
			material.SetTexture("_MainTexLowMip", renderTexture);
			cb.Blit(renderTexture2, up[num3], material, p.bloomHigh ? 2 : 4);
			renderTexture = up[num3];
		}
	}

	private void BindBloom(Material m, AuthoredPost p)
	{
		Keyword(m, "_BLOOM_TOON", UsedBloom && p.toon);
		Keyword(m, "_BLOOM_LQ", UsedBloom && !p.toon);
		if (UsedBloom)
		{
			m.SetFloat("_Bloom_RGBM", 0f);
			m.SetVector("_Bloom_ColorParams", new Vector4(p.bloomExposure, p.bloomContrast, p.bloomSourceMix, p.bloomMix));
			m.SetTexture("_Bloom_Texture", up[0]);
			m.SetTexture("_Bloom_Texture_Setup", down[0]);
		}
	}

	private void ConfigureUber(Material m, SourceEnvironment scene, int w, int h, RenderTexture source)
	{
		AuthoredPost post = scene.post;
		RenderTexture renderTexture = library.Lookup(scene, SceneReferred);
		Texture texture = library.Environments.TextureFor(post.lookup);
		m.EnableKeyword("_HDR_GRADING");
		m.SetTexture("_CameraColorTexture", source);
		m.SetTexture("_InternalLut", renderTexture);
		m.SetVector("_Lut_Params", new Vector4(1f / (float)renderTexture.width, 1f / (float)renderTexture.height, (float)renderTexture.height - 1f, Mathf.Pow(2f, post.exposure + ExposureOffsetEv)));
		m.SetTexture("_UserLut", (texture != null) ? texture : Texture2D.blackTexture);
		m.SetVector("_UserLut_Params", (texture != null) ? new Vector4(1f / (float)texture.width, 1f / (float)texture.height, (float)texture.height - 1f, post.lookupStrength) : Vector4.zero);
		Color color = SourceEnvironments.Rgb(post.vignetteColor);
		m.SetVector("_Vignette_Params1", new Vector4(color.r, color.g, color.b, post.rounded ? ((float)w / (float)h) : 1f));
		m.SetVector("_Vignette_Params2", new Vector4(post.vignette[0], post.vignette[1], world ? 0f : (post.vignette[2] * 3f), post.vignette[3] * 5f));
		m.SetFloat("_VignetteWhiteCapable", post.whiteCapable ? 1f : 0f);
		m.SetFloat("_AlphaOutput", 1f);
		m.SetFloat("_Use_Distortion", 0f);
		m.SetFloat("_Use_GfEffect_Distortion", 0f);
		m.SetFloat("_FOWEnabled", 0f);
		m.SetFloat("_DarKovFOWEnabled", 0f);
		m.SetFloat("_VisionFogCameraEnabled", 0f);
		m.SetVector("_GF_PlayerLocalBrightnessParams", Vector4.zero);
		m.SetVector("_OutlineParams", Vector4.zero);
	}

	internal void ResetHistory()
	{
		previousFrame = -2;
		previousProfile = null;
	}

	private RenderTexture TemporalPass(CommandBuffer cb, Camera cam, SourceEnvironment scene, RenderTexture input, RenderTexture extra)
	{
		UsedTemporal = false;
		if (world)
		{
			return input;
		}
		if (!scene.post.taa || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf))
		{
			ResetHistory();
			return input;
		}
		int width = input.width;
		int height = input.height;
		int frameCount = Time.frameCount;
		bool flag = historyColor[0] == null || historyColor[0].width != width || historyColor[0].height != height || previousProfile != scene.id || frameCount - previousFrame > 1 || frameCount < previousFrame || (cam.transform.position - previousPosition).sqrMagnitude > 4f || Quaternion.Angle(cam.transform.rotation, previousRotation) > 30f || Mathf.Abs(cam.fieldOfView - previousFov) > 3f;
		for (int i = 0; i < 2; i++)
		{
			Target(ref historyColor[i], width, height, RenderTextureFormat.ARGBHalf, "temporal color " + i, rw: false, 1, 16);
			Target(ref historyLum[i], width, height, RenderTextureFormat.RHalf, "temporal luminance " + i);
			Target(ref historyDepth[i], width, height, RenderTextureFormat.RHalf, "temporal depth " + i);
		}
		Matrix4x4 matrix4x = GL.GetGPUProjectionMatrix(cam.projectionMatrix, renderIntoTexture: true) * cam.worldToCameraMatrix;
		if (frameCount != previousFrame)
		{
			writeIndex = 1 - writeIndex;
		}
		int num = 1 - writeIndex;
		Matrix4x4 nonJitteredProjectionMatrix = cam.nonJitteredProjectionMatrix;
		Matrix4x4 projectionMatrix = cam.projectionMatrix;
		float num2 = (projectionMatrix.m02 - nonJitteredProjectionMatrix.m02) * (float)width * 0.5f;
		float num3 = (projectionMatrix.m12 - nonJitteredProjectionMatrix.m12) * (float)height * 0.5f;
		if (Mathf.Abs(num2) > 1.5f || Mathf.Abs(num3) > 1.5f)
		{
			num2 = 0f;
			num3 = 0f;
		}
		if (Mathf.Abs(num2) < 0.0001f && Mathf.Abs(num3) < 0.0001f)
		{
			ResetHistory();
			return input;
		}
		temporal.EnableKeyword("_MRT");
		Keyword(temporal, "_TAA_MEDIUM_QUALITY", scene.post.taaQuality == 1);
		Keyword(temporal, "_TAA_HIGH_QUALITY", scene.post.taaQuality == 2);
		Keyword(temporal, "_ENABLE_ALPHA", scene.post.taaAlpha);
		temporal.SetTexture("_CameraColorTexture", input);
		temporal.SetTexture("_CameraColorTextureExt", extra);
		temporal.SetTexture("_HistoryBuffer", historyColor[num]);
		temporal.SetTexture("_HistoryLuminance", historyLum[num]);
		temporal.SetTexture("_HistoryDepthTexture", historyDepth[num]);
		temporal.SetVector("_TextureSize", new Vector4(width, height, 1f / (float)width, 1f / (float)height));
		temporal.SetFloat("_Sharpen", scene.post.taaSharp);
		temporal.SetVector("_TAAOffsets", new Vector4(num2, num3, 0f, 0f));
		temporal.SetMatrix("_InvCameraViewProj", matrix4x.inverse);
		temporal.SetMatrix("_PrevViewProjMatrix", flag ? matrix4x : previousViewProjection);
		if (flag)
		{
			cb.Blit(input, historyColor[num]);
			cb.SetRenderTarget(historyLum[num]);
			cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
			cb.Blit(input, historyDepth[num], temporal, 1);
		}
		cb.SetRenderTarget(new RenderTargetIdentifier[2]
		{
			new RenderTargetIdentifier(historyColor[writeIndex]),
			new RenderTargetIdentifier(historyLum[writeIndex])
		}, historyColor[writeIndex]);
		cb.SetViewport(new Rect(0f, 0f, width, height));
		cb.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
		cb.DrawMesh(fullscreenCullSafe, Matrix4x4.identity, temporal, 0, 0);
		cb.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
		cb.Blit(input, historyDepth[writeIndex], temporal, 1);
		previousPosition = cam.transform.position;
		previousRotation = cam.transform.rotation;
		previousFov = cam.fieldOfView;
		previousViewProjection = matrix4x;
		previousFrame = frameCount;
		previousProfile = scene.id;
		bloomSetup.SetTexture("_LuminanceTexture", historyLum[writeIndex]);
		UsedTemporal = !flag;
		if (!flag)
		{
			return historyColor[writeIndex];
		}
		return input;
	}

	private void DrawPostQuad(CommandBuffer cb, RenderTexture dest, Material mat, int pass, int w, int h, IReadOnlyList<Rect> scissorRects, bool cullBackSafe = false)
	{
		Mesh mesh = (cullBackSafe ? fullscreenCullSafe : fullscreen);
		cb.SetRenderTarget(dest);
		cb.SetViewport(new Rect(0f, 0f, w, h));
		cb.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
		if (scissorRects != null && scissorRects.Count > 0)
		{
			for (int i = 0; i < scissorRects.Count; i++)
			{
				cb.EnableScissorRect(scissorRects[i]);
				cb.DrawMesh(mesh, Matrix4x4.identity, mat, 0, pass);
				cb.DisableScissorRect();
			}
		}
		else
		{
			cb.DrawMesh(mesh, Matrix4x4.identity, mat, 0, pass);
		}
	}

	private void GradeWorld(CommandBuffer cb, SubjectEnvironment actor, RenderTexture input, IReadOnlyList<Rect> scissorRects)
	{
		int width = input.width;
		int height = input.height;
		bool flag = scissorRects != null && scissorRects.Count > 0;
		float num = 0f;
		int num2 = 0;
		int num3 = 0;
		float num4 = -1f;
		for (int i = 0; i < grades.Length; i++)
		{
			float num5 = actor.GradeWeights[i];
			if (num5 > num4)
			{
				num4 = num5;
				num3 = i;
			}
			if (num5 >= 0.08f)
			{
				num += num5;
				num2++;
			}
		}
		if (num2 <= 1 && gradeScratch != null && ++gradeScratchIdleFrames > 180)
		{
			Drop(ref gradeScratch);
			gradeScratchIdleFrames = 0;
		}
		if (num2 == 0)
		{
			if (num4 <= 1E-05f)
			{
				throw new InvalidOperationException("No active world grade");
			}
			Material material = grades[num3];
			ConfigureUber(material, library.Environments.Grades[num3], width, height, input);
			material.SetTexture("_MainTex", input);
			BindBloom(material, actor.WorldPost.post);
			if (flag)
			{
				DrawPostQuad(cb, Graded, material, 0, width, height, scissorRects, cullBackSafe: true);
			}
			else
			{
				cb.Blit(input, Graded, material, 0);
			}
			return;
		}
		if (num2 > 1)
		{
			gradeScratchIdleFrames = 0;
			Target(ref gradeScratch, width, height, RenderTextureFormat.ARGBHalf, "grade blend input");
			cb.SetRenderTarget(Graded);
			if (flag)
			{
				for (int j = 0; j < scissorRects.Count; j++)
				{
					cb.EnableScissorRect(scissorRects[j]);
					cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
					cb.DisableScissorRect();
				}
			}
			else
			{
				cb.ClearRenderTarget(clearDepth: false, clearColor: true, Color.clear);
			}
		}
		for (int k = 0; k < grades.Length; k++)
		{
			float num6 = actor.GradeWeights[k];
			if (num6 < 0.08f)
			{
				continue;
			}
			Material material2 = grades[k];
			ConfigureUber(material2, library.Environments.Grades[k], width, height, input);
			material2.SetTexture("_MainTex", input);
			BindBloom(material2, actor.WorldPost.post);
			if (num2 == 1)
			{
				if (flag)
				{
					DrawPostQuad(cb, Graded, material2, 0, width, height, scissorRects, cullBackSafe: true);
				}
				else
				{
					cb.Blit(input, Graded, material2, 0);
				}
				break;
			}
			if (flag)
			{
				DrawPostQuad(cb, gradeScratch, material2, 0, width, height, scissorRects, cullBackSafe: true);
			}
			else
			{
				cb.Blit(input, gradeScratch, material2, 0);
			}
			cb.SetRenderTarget(Graded, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
			cb.SetViewport(new Rect(0f, 0f, width, height));
			gradeProperties.SetTexture("_MainTex", gradeScratch);
			gradeProperties.SetVector("_FinalTint", new Vector4(num6 / num, 0f, 0f, 0f));
			if (flag)
			{
				for (int l = 0; l < scissorRects.Count; l++)
				{
					cb.EnableScissorRect(scissorRects[l]);
					cb.DrawProcedural(Matrix4x4.identity, gradeBlend, 0, MeshTopology.Triangles, 3, 1, gradeProperties);
					cb.DisableScissorRect();
				}
			}
			else
			{
				cb.DrawProcedural(Matrix4x4.identity, gradeBlend, 0, MeshTopology.Triangles, 3, 1, gradeProperties);
			}
		}
	}

	internal void Finish(CommandBuffer cb, Camera camera, SourceEnvironment scene, RenderTexture shaded, RenderTexture coverage, RenderTexture extra, Mesh triangle, SubjectEnvironment actor, IReadOnlyList<Rect> scissorRects = null)
	{
		int width = shaded.width;
		int height = shaded.height;
		bool flag = world && EftSceneBridge.IsRaidWorldCamera(camera);
		bool flag2 = scissorRects != null && scissorRects.Count > 0;
		Target(ref Straight, width, height, RenderTextureFormat.ARGBHalf, "straight foreground");
		Target(ref Graded, width, height, RenderTextureFormat.ARGBHalf, "original UberPost");
		if (flag)
		{
			if ((object)Output != Straight)
			{
				Drop(ref Output);
				Output = Straight;
			}
		}
		else
		{
			if ((object)Output == Straight)
			{
				Output = null;
			}
			Target(ref Output, width, height, RenderTextureFormat.ARGBHalf, "original FinalPost");
		}
		prepare.SetTexture("_MainTex", shaded);
		prepare.SetTexture("_Specularmap", coverage);
		cb.SetRenderTarget(Straight);
		cb.SetViewport(new Rect(0f, 0f, width, height));
		if (flag2)
		{
			for (int i = 0; i < scissorRects.Count; i++)
			{
				cb.EnableScissorRect(scissorRects[i]);
				cb.DrawMesh(triangle, Matrix4x4.identity, prepare, 0, 0);
				cb.DisableScissorRect();
			}
		}
		else
		{
			cb.DrawMesh(triangle, Matrix4x4.identity, prepare, 0, 0);
		}
		if (!world)
		{
			RecordShaft(cb, scene.post, coverage, triangle);
		}
		RenderTexture renderTexture = (EdgeResult = (flag ? Straight : TemporalPass(cb, camera, scene, Straight, extra)));
		UsedBloom = !HostBloom && !PreviewResources.MultiPreviewActive && scene.post.bloom > 0f;
		if (UsedBloom)
		{
			RecordBloom(cb, scene.post, renderTexture, extra);
		}
		if (world)
		{
			GradeWorld(cb, actor, renderTexture, scissorRects);
		}
		else
		{
			ConfigureUber(uber, scene, width, height, renderTexture);
			BindBloom(uber, scene.post);
			cb.Blit(renderTexture, Graded, uber, 0);
		}
		final.SetTexture("_CameraColorTexture", Graded);
		final.SetTexture("_MainTex", Graded);
		if (flag2)
		{
			DrawPostQuad(cb, Output, final, 0, width, height, scissorRects, cullBackSafe: true);
			cb.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
		}
		else
		{
			cb.Blit(Graded, Output, final, 0);
		}
	}

	internal Color Black(SourceEnvironment scene)
	{
		if (black.TryGetValue(scene.id, out var value))
		{
			return value;
		}
		Material material = new Material(uber);
		RenderTexture temporary = RenderTexture.GetTemporary(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
		Texture2D texture2D = new Texture2D(1, 1, TextureFormat.RGBAFloat, mipChain: false, linear: true);
		RenderTexture active = RenderTexture.active;
		try
		{
			material.DisableKeyword("_BLOOM_TOON");
			material.SetTexture("_CameraColorTexture", Texture2D.blackTexture);
			Graphics.Blit(Texture2D.blackTexture, temporary, material, 0);
			RenderTexture.active = temporary;
			texture2D.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0);
			value = texture2D.GetPixel(0, 0);
			black.Add(scene.id, value);
			return value;
		}
		finally
		{
			RenderTexture.active = active;
			RenderTexture.ReleaseTemporary(temporary);
			UnityEngine.Object.Destroy(texture2D);
			UnityEngine.Object.Destroy(material);
		}
	}

	public void Dispose()
	{
		Material[] array = new Material[11]
		{
			opaque, uber, final, prepare, bloomSetup, bloomDown, temporal, shaftDown, shaftAdd, shaftMask,
			sceneDecode
		};
		for (int i = 0; i < array.Length; i++)
		{
			UnityEngine.Object.Destroy(array[i]);
		}
		array = shaftBlur;
		for (int i = 0; i < array.Length; i++)
		{
			UnityEngine.Object.Destroy(array[i]);
		}
		Drop(ref shaftA);
		Drop(ref shaftB);
		Drop(ref shaftRaw);
		Drop(ref shaftWorld);
		Drop(ref shaftMix);
		if (edgeHistory != null)
		{
			edgeHistory.Dispose();
		}
		EdgeResult = null;
		if (fullscreen != null)
		{
			UnityEngine.Object.Destroy(fullscreen);
		}
		if (fullscreenCullSafe != null)
		{
			UnityEngine.Object.Destroy(fullscreenCullSafe);
		}
		for (int j = 0; j < 2; j++)
		{
			Drop(ref historyColor[j]);
			Drop(ref historyLum[j]);
			Drop(ref historyDepth[j]);
		}
		array = bloomUp;
		for (int i = 0; i < array.Length; i++)
		{
			UnityEngine.Object.Destroy(array[i]);
		}
		for (int k = 0; k < down.Length; k++)
		{
			Drop(ref down[k]);
		}
		for (int l = 0; l < up.Length; l++)
		{
			Drop(ref up[l]);
		}
		if ((object)Output == Straight)
		{
			Output = null;
		}
		Drop(ref aoMain);
		Drop(ref aoHorizontal);
		Drop(ref aoFinal);
		Drop(ref OpaqueColor);
		Drop(ref Straight);
		Drop(ref Graded);
		Drop(ref Output);
		Drop(ref gradeScratch);
		if (gradeBlend != null)
		{
			UnityEngine.Object.Destroy(gradeBlend);
		}
		if (grades != null)
		{
			array = grades;
			for (int i = 0; i < array.Length; i++)
			{
				UnityEngine.Object.Destroy(array[i]);
			}
		}
	}
}
