using System;
using System.Collections.Generic;
using EFT;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SubjectEnvironment : IDisposable
{
	private readonly SourceEnvironments set;

	private static readonly Vector3[] ProbeDirections = new Vector3[6]
	{
		Vector3.right,
		Vector3.left,
		Vector3.up,
		Vector3.down,
		Vector3.forward,
		Vector3.back
	};

	private readonly Color[] sampledAmbient = new Color[6];

	private readonly ReflectionMixer reflections;

	private readonly EnvironmentReflection environmentReflection;

	private readonly List<ReflectionProbeBlendInfo> probes = new List<ReflectionProbeBlendInfo>();

	private readonly Vector4[] emitterDirs = new Vector4[4];

	private readonly Vector4[] emitterColors = new Vector4[4];

	internal readonly ICharacterRenderAnchor Anchor;

	internal readonly EnvironmentMixer Mix;

	private readonly EnvironmentMixer daylight;

	internal readonly SourceEnvironment WorldPost;

	internal readonly float[] GradeWeights;

	internal SphericalHarmonicsL2 SH;
    internal SphericalHarmonicsL2 DaylightSource;

	private SphericalHarmonicsL2 measuredSH;

	private Color measuredSun;

	private Color measuredBounce;

	internal Texture Reflection;

	internal Vector4 ReflectionDecode;

	internal Color MainColor;

	internal Color PaintedSun;

	internal Color BakedSky;

	internal Color MeasuredBounceFill;

	internal Color AuthoredSkyKey;

	internal Color AuthoredModelKey;

	internal Vector3 AuthoredModelDirection;

	internal float AuthoredModelAmbient;

	internal float AuthoredSkyAmbient;

	internal float DirectBudget;

	internal float LocalBudget;

	internal float EyeIlluminance;

	internal float ActiveEyeSparkle;

	internal float HighlightSupport = 1f;

	internal float LocalSupport;

	internal float KeySupport = 1f;

	internal Vector3 Direction;

	internal Vector3 CastVector;

	internal float ShadowStrength;

	internal float Sky;

	internal float DirectVisibility = 1f;

	internal bool IsPortrait;

	internal bool IsLocal;
	internal bool EscortSheltered;

	internal string ProfileId;

	internal Transform OwnerRoot;

	internal Player OwnerPlayer;

	internal float SunVisibility = 1f;

	internal float NextSunQuery;

	internal float ReplayVisibility = 1f;

	internal double ReplayReadAt = -100.0;

	internal readonly int[] ReplayLightIds = new int[4];

	internal readonly float[] ReplayLocalVisibility = new float[4] { 1f, 1f, 1f, 1f };

	internal Vector3 SunQueryPoint;

	internal Vector3 SunQueryDir;

	internal float ShadowRadius = 2f;

	internal readonly SpotCookies Cookies = new SpotCookies();

	internal SunAperture Aperture;

	internal readonly LocalLightSet LocalLights = new LocalLightSet();

	internal readonly ReceiverLights LocalResponse = new ReceiverLights();

	internal readonly float ReferenceWhite;

	internal float NextSkyQuery;

	internal float SkyOpenness;

	internal Vector3 SkyPosition;

	internal double NextWorldRefresh;

	internal double LastApertureIndoorCheck;

	internal double LastActualRefreshAt;
	// Borrowed light is usable by held surfaces, but must not qualify us as a fresh donor.
	private double borrowedLightingAt;
	internal double LastLightingSampleAt => Math.Max(LastActualRefreshAt, borrowedLightingAt);
	internal double LastSunBlendAt;

    internal static float SunResponse(double elapsed, float halfLife)
    {
        if (elapsed <= 0.12) return TemporalResponse.Fraction(elapsed, halfLife);
        float step = TemporalResponse.Fraction(elapsed * 0.5, halfLife);
        return step * (2f - step);
    }

	internal double LastLocalLightAt;

	internal Vector3 LastRefreshHead;

	internal bool WorldInitialized;

	internal float LastInterior;

	internal int References;

	internal int WorldFrame = -1;

	internal Transform CorpseCheckedRoot;

	internal int CorpseCheckedSeq = -1;

	internal bool IsCorpseCached;

	internal int CachedShadowCenterSeq = -1;

	internal Vector3 CachedShadowCenter;

	internal Renderer ProbeRenderer;

	private readonly Dictionary<Renderer, int> receivers = new Dictionary<Renderer, int>();

	private int stamp = -1;

	private double lastTime;

	private readonly AuthoredPost livePost;

	private readonly AuthoredPost studioPost;

	private readonly float[] studioWeights;

	internal int ReceiverMask { get; private set; }

	private void TrackLowLight(float fraction)
	{
		float num = Mathf.Max(0.01f, ReferenceWhite);
		float value = SanitizeUnit((MainColor.r * 0.2126f + MainColor.g * 0.7152f + MainColor.b * 0.0722f) / num);
		float b = Mathf.SmoothStep(0.085f, 1f, Mathf.InverseLerp(0.018f, 0.165f, value));
		KeySupport = Mathf.LerpUnclamped(KeySupport, b, fraction);
		float num2 = Mathf.Max(0f, DirectBudget - LocalBudget) / num;
		float value2 = SanitizeUnit(EyeIlluminance - num2 * (1f - KeySupport));
		float b2 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.005f, 0.088f, value2));
		float b3 = ((LocalBudget > 0f && !float.IsInfinity(LocalBudget)) ? (0.8f * LocalBudget / (LocalBudget + Mathf.Max(0.001f, ReferenceWhite * 0.052f))) : 0f);
		HighlightSupport = Mathf.LerpUnclamped(HighlightSupport, b2, fraction);
		LocalSupport = Mathf.LerpUnclamped(LocalSupport, b3, fraction);
	}

	internal void SetReceiver(Renderer r, int slot, bool present)
	{
		if (present)
		{
			receivers[r] = slot;
		}
		else
		{
			receivers.Remove(r);
		}
		ProbeRenderer = null;
		ReceiverMask = 0;
		int num = 5;
		foreach (KeyValuePair<Renderer, int> receiver in receivers)
		{
			if (!(receiver.Key == null))
			{
				ReceiverMask |= 1 << receiver.Key.gameObject.layer;
				int num2 = ((receiver.Value != 2) ? ((receiver.Value == 0) ? 1 : ((receiver.Value == 1) ? 2 : 3)) : 0);
				if (num2 < num || (num2 == num && receiver.Key.GetInstanceID() < ProbeRenderer.GetInstanceID()))
				{
					ProbeRenderer = receiver.Key;
					num = num2;
				}
			}
		}
	}

	internal void RefreshReceiverMask()
	{
		int num = 0;
		foreach (KeyValuePair<Renderer, int> receiver in receivers)
		{
			Renderer key = receiver.Key;
			if (!(key == null) && key.enabled && !key.forceRenderingOff && key.gameObject.activeInHierarchy && key.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
			{
				num |= 1 << key.gameObject.layer;
			}
		}
		if (num != 0)
		{
			ReceiverMask = num;
		}
	}

	internal SubjectEnvironment(ICharacterRenderAnchor anchor, NativeLibrary library)
	{
		LocalLights.ReceiverVisibility = LocalResponse.Reach;
		Anchor = anchor;
		set = library.Environments;
		ReferenceWhite = library.MainColor.maxColorComponent;
		Mix = set.NewMixer();
		daylight = set.NewMixer();
		reflections = new ReflectionMixer(library.Host.CubemapBlend);
		environmentReflection = new EnvironmentReflection(library.Host);
		GradeWeights = new float[set.Grades.Count];
		WorldPost = new SourceEnvironment
		{
			id = "world",
			post = new AuthoredPost
			{
				name = "Continuous world lighting",
				bloomTints = new float[9],
				fogColor = new float[3]
			}
		};
		livePost = WorldPost.post;
		studioPost = WardrobeJson.FromJson<AuthoredPost>(WardrobeJson.ToJson(set.Preview.post));
		studioWeights = new float[set.Profiles.Length];
		studioWeights[Array.IndexOf(set.Profiles, set.Preview)] = 1f;
	}

	internal void UpdateStudio(Camera camera, double now)
	{
		stamp = Time.frameCount;
		lastTime = now;
		SourceEnvironment preview = set.Preview;
		AuthoredLight lighting = preview.lighting;
		SourceProbe sourceProbe = lighting.samples[0];
		WorldPost.post = studioPost;
		Array.Clear(GradeWeights, 0, GradeWeights.Length);
		int num = Array.IndexOf(set.Profiles, preview);
		GradeWeights[set.GradeIndices[num]] = 1f;
		Mix.RestoreWeights(studioWeights, now);
		MainColor = (PaintedSun = SourceEnvironments.LinearKey(lighting));
		Quaternion quaternion = Quaternion.LookRotation(-camera.transform.forward, camera.transform.up);
		Direction = quaternion * SourceEnvironments.Vec(lighting.dir).normalized;
		CastVector = Direction;
		SphericalHarmonicsL2 source = default(SphericalHarmonicsL2);
		for (int i = 0; i < 3; i++)
		{
			for (int j = 0; j < 9; j++)
			{
				source[i, j] = sourceProbe.sh[i * 9 + j];
			}
		}
		SH = (measuredSH = RaidLightMemory.Rotate(source, quaternion));
		Reflection = set.TextureFor(sourceProbe.cube);
		ReflectionDecode = new Vector4(sourceProbe.gain, 1f, 0f, 0f);
		ShadowStrength = lighting.shadowStrength;
		Sky = (DirectVisibility = 1f);
		LocalBudget = 0f;
		DirectBudget = MainColor.grayscale;
		EyeIlluminance = Mathf.Clamp01((DirectBudget + SH[0, 0]) / Mathf.Max(0.01f, ReferenceWhite));
	}

	internal void Update(EnvironmentSample sample, float openness, Renderer renderer, Light sun, int frame, double now, bool map = true, RaidLightSample saved = null, bool shareReflection = false, Texture sharedReflection = null, Vector4 sharedDecode = default(Vector4), CommandBuffer asyncCubeCb = null, int maxCubeSize = 128)
	{
		if (stamp == frame)
		{
			return;
		}
		bool flag = stamp < 0 || now < lastTime;
		double elapsed = (flag ? 0.0 : (now - lastTime));
		float t = (flag ? 1f : TemporalResponse.Fraction(elapsed, 0.3f));
		stamp = frame;
		lastTime = now;
		WorldPost.post = livePost;
		if (!map && saved != null)
		{
			Mix.RestoreWeights(saved.weights, now);
		}
		else
		{
			Mix.Update(sample.Hour, sample.Cloud, sample.Interior, now);
		}
		daylight.Update(sample.Hour, sample.Cloud, 0f, now);
		Color black = Color.black;
		float num = 0f;
		for (int i = 0; i < daylight.Count; i++)
		{
			if (daylight[i] > 0f)
			{
				AuthoredLight lighting = set.Profiles[i].lighting;
				black += SourceEnvironments.LinearKey(lighting) * daylight[i];
				SourceProbe sourceProbe = lighting.samples[lighting.samples.Length - 1];
				num += (sourceProbe.sh[0] * 0.2126f + sourceProbe.sh[9] * 0.7152f + sourceProbe.sh[18] * 0.0722f) * daylight[i];
			}
		}
		AuthoredSkyKey = black;
		AuthoredSkyAmbient = Mathf.Max(1E-05f, num);
		Sky = (flag ? openness : Mathf.LerpUnclamped(Sky, openness, t));
		SphericalHarmonicsL2 sh = default(SphericalHarmonicsL2);
		Color color = Color.clear;
		float num2 = 0f;
		bool flag2 = sun != null && sun.isActiveAndEnabled && sun.intensity > 0f;
		Vector3 vector = ((!map) ? Vector3.up : ((sun != null) ? (-sun.transform.forward) : ((Direction.sqrMagnitude > 0.5f) ? Direction : Vector3.up)));
		float num3 = 0f;
		Vector3 zero = Vector3.zero;
		if (ProbeRenderer != null)
		{
			renderer = ProbeRenderer;
		}
		Array.Clear(GradeWeights, 0, GradeWeights.Length);
		AuthoredPost post = WorldPost.post;
		post.bloom = (post.threshold = (post.bloomClamping = (post.bloomContrast = (post.bloomExposure = (post.bloomMix = (post.bloomSourceMix = 0f))))));
		post.ao = (post.aoRadius = (post.aoPower = (post.aoFalloff = 0f)));
		Array.Clear(post.bloomTints, 0, post.bloomTints.Length);
		AuthoredPost worldSampling = set.WorldSampling;
		post.aoScale = worldSampling.aoScale;
		post.bloomHigh = worldSampling.bloomHigh;
		post.toon = worldSampling.toon;
		post.bloomType = worldSampling.bloomType;
		for (int j = 0; j < Mix.Count; j++)
		{
			float num4 = Mix[j];
			if (num4 <= 0f)
			{
				continue;
			}
			SourceEnvironment obj = set.Profiles[j];
			AuthoredLight lighting2 = obj.lighting;
			AuthoredPost post2 = obj.post;
			color += SourceEnvironments.LinearKey(lighting2) * num4;
			num2 += lighting2.shadowStrength * num4;
			zero += SourceEnvironments.Vec(lighting2.dir).normalized * num4;
			Vector3 vector2 = (flag2 ? (-sun.transform.forward) : SourceEnvironments.Vec(lighting2.dir));
			if (!map && vector2.sqrMagnitude > 1E-06f)
			{
				vector = ((num3 <= 0f) ? vector2.normalized : Vector3.Slerp(vector, vector2.normalized, num4 / (num3 + num4)).normalized);
				num3 += num4;
			}
			set.ProbePair(j, Sky, out var a, out var b, out var u);
			for (int k = 0; k < 3; k++)
			{
				for (int l = 0; l < 9; l++)
				{
					int num5 = 9 * k + l;
					sh[k, l] += Mathf.LerpUnclamped(a.sh[num5], b.sh[num5], u) * num4;
				}
			}
			GradeWeights[set.GradeIndices[j]] += num4;
			post.ao += num4 * post2.ao;
			post.aoRadius += num4 * post2.aoRadius;
			post.aoPower += num4 * post2.aoPower;
			post.aoFalloff += num4 * post2.aoFalloff;
			post.bloom += num4 * post2.bloom;
			post.threshold += num4 * post2.threshold;
			post.bloomClamping += num4 * post2.bloomClamping;
			post.bloomContrast += num4 * post2.bloomContrast;
			post.bloomExposure += num4 * post2.bloomExposure;
			post.bloomMix += num4 * post2.bloomMix;
			post.bloomSourceMix += num4 * post2.bloomSourceMix;
			for (int m = 0; m < 9; m++)
			{
				post.bloomTints[m] += num4 * post2.bloomTints[m];
			}
		}
		AuthoredModelKey = color;
		DaylightSource = sh;
        AuthoredModelDirection = ((zero.sqrMagnitude > 0.001f) ? zero.normalized : Vector3.up);
		AuthoredModelAmbient = Mathf.Max(1E-05f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
		SphericalHarmonicsL2 probe = default(SphericalHarmonicsL2);
		bool flag3 = false;
		if (map)
		{
			SphericalHarmonicsL2 sh2;
			bool flag4 = EftAmbientBridge.TryGetSkyHarmonics(out sh2);
			if (flag4)
			{
				sh = sh2;
			}
			else
			{
				SphericalHarmonicsL2 ambientProbe = RenderSettings.ambientProbe;
				if (ambientProbe[0, 0] + ambientProbe[1, 0] + ambientProbe[2, 0] > 0f)
				{
					sh2 = (sh = ambientProbe);
					flag4 = true;
				}
			}
			if (LightmapSettings.lightProbes != null && LightmapSettings.lightProbes.count > 0)
			{
				LightProbes.GetInterpolatedProbe(Anchor.LightHead.position, renderer, out probe);
				flag3 = true;
				sh = probe;
				float num6 = Mathf.Max(0f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
				if (flag4)
				{
					float num7 = Mathf.Max(0f, sh2[0, 0] * 0.2126f + sh2[1, 0] * 0.7152f + sh2[2, 0] * 0.0722f);
					if (Sky > 0.15f && num7 > 0.01f && num6 < num7 * Sky * 0.65f)
					{
						float t2 = Mathf.Clamp01((Sky - 0.15f) / 0.65f) * 0.85f;
						for (int n = 0; n < 3; n++)
						{
							for (int num8 = 0; num8 < 9; num8++)
							{
								sh[n, num8] = Mathf.LerpUnclamped(sh[n, num8], sh2[n, num8] * Sky, t2);
							}
						}
						num6 = Mathf.Max(0f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
					}
					float num9 = Mathf.Max(0.065f, ReferenceWhite * 0.13f);
					if (num6 < num9)
					{
						sh2.Evaluate(ProbeDirections, sampledAmbient);
						Color color2 = sampledAmbient[0];
						for (int num10 = 1; num10 < sampledAmbient.Length; num10++)
						{
							if (sampledAmbient[num10].grayscale < color2.grayscale)
							{
								color2 = sampledAmbient[num10];
							}
						}
						float num11 = Mathf.Max(color2.grayscale, num7 * 0.32f);
						if (num11 > 0.012f)
						{
							float num12 = Mathf.Min(ReferenceWhite * 0.13f, num11 * 0.48f) - num6;
							if (num12 > 0.002f)
							{
								Color color3 = ((color2.maxColorComponent > 0.001f) ? (color2 / color2.maxColorComponent) : Color.white);
								sh.AddAmbientLight(color3 * num12);
								num6 = Mathf.Max(0f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
							}
						}
					}
				}
				float num13 = Mathf.Min(0.068f, ReferenceWhite * 0.13f);
				if (num6 < num13 && (!flag4 || Sky < 0.25f))
				{
					sh.AddAmbientLight(new Color(0.92f, 0.95f, 1f, 1f) * (num13 - num6));
				}
			}
			else
			{
				SphericalHarmonicsL2 sphericalHarmonicsL = default(SphericalHarmonicsL2);
				if (flag4)
				{
					sh.Evaluate(ProbeDirections, sampledAmbient);
					Color color4 = sampledAmbient[0];
					Color[] array = sampledAmbient;
					for (int num14 = 0; num14 < array.Length; num14++)
					{
						Color color5 = array[num14];
						if (color5.grayscale < color4.grayscale)
						{
							color4 = color5;
						}
					}
					sphericalHarmonicsL.AddAmbientLight(new Color(Mathf.Max(color4.r, 0f), Mathf.Max(color4.g, 0f), Mathf.Max(color4.b, 0f), 1f));
				}
				for (int num15 = 0; num15 < 3; num15++)
				{
					for (int num16 = 0; num16 < 9; num16++)
					{
						sh[num15, num16] = Mathf.LerpUnclamped(sphericalHarmonicsL[num15, num16], sh[num15, num16], Sky);
					}
				}
			}
			float num17 = Mathf.Max(0.05f, ReferenceWhite * 0.46f);
			for (int num18 = 0; num18 < 3; num18++)
			{
				float num19 = sh[num18, 0] - sh[num18, 6];
				float num20 = sh[num18, 1];
				float num21 = num19 + num20;
				float num22 = num19 - num20;
				if (num21 > 0.0001f && num21 < num17 && num22 < num21 * 0.5f)
				{
					float num23 = 1f - num21 / num17;
					float num24 = (num21 * 0.5f - Mathf.Max(0f, num22)) * num23;
					sh[num18, 0] += num24 * 0.44f;
					sh[num18, 1] -= num24 * 0.4f;
				}
			}
			float num25 = Mathf.Max(0f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
			float num26 = ReferenceWhite * 0.34f;
			if (num25 > num26 && num26 > 0.001f)
			{
				float num27 = num25 - num26;
				float num28 = ReferenceWhite * 0.2f;
				float num29 = (num26 + num27 * num28 / (num27 + num28)) / num25;
				for (int num30 = 0; num30 < 3; num30++)
				{
					for (int num31 = 0; num31 < 9; num31++)
					{
						sh[num30, num31] *= num29;
					}
				}
			}
			float num32 = sh[0, 0];
			float num33 = sh[1, 0];
			float num34 = sh[2, 0];
			LocalResponse.AddDiffuse(LocalLights, Anchor.LightHead.position, ReferenceWhite, ref sh);
			EftSceneBridge.AccumulateOverflowVertexFill(Anchor.LightHead.position, ReceiverMask, LocalLights, ReferenceWhite, ref sh);
			Color color6 = new Color(Mathf.Max(0f, sh[0, 0] - num32), Mathf.Max(0f, sh[1, 0] - num33), Mathf.Max(0f, sh[2, 0] - num34), 1f);
			measuredBounce = (flag ? color6 : Color.LerpUnclamped(measuredBounce, color6, t));
			Color color7 = (flag2 ? SunColor(sun) : Color.black);
			num2 *= ((flag2 && sun.shadows != LightShadows.None) ? Mathf.Clamp01(sun.shadowStrength) : 0f);
			float num35 = color7.r * 0.2126f + color7.g * 0.7152f + color7.b * 0.0722f;
			float num36 = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
			color = ((num35 > 1E-06f) ? (color7 * Mathf.Min(1f, num36 / num35)) : Color.black);
		}
		else if (saved != null)
		{
			color = new Color(saved.key.x, saved.key.y, saved.key.z, 1f);
			Quaternion quaternion = RaidLightMemory.Basis(Anchor);
			vector = quaternion * saved.direction;
			CastVector = quaternion * saved.cast;
			SphericalHarmonicsL2 source = default(SphericalHarmonicsL2);
			for (int num37 = 0; num37 < 3; num37++)
			{
				for (int num38 = 0; num38 < 9; num38++)
				{
					source[num37, num38] = saved.irradiance[num37 * 9 + num38];
				}
			}
			sh = RaidLightMemory.Rotate(source, quaternion);
			DirectVisibility = saved.visibility;
		}
		for (int num39 = 0; num39 < 3; num39++)
		{
			for (int num40 = 0; num40 < 9; num40++)
			{
				float num41 = sh[num39, num40];
				if (float.IsNaN(num41) || float.IsInfinity(num41))
				{
					num41 = 0f;
				}
				float num42 = measuredSH[num39, num40];
				if (float.IsNaN(num42) || float.IsInfinity(num42))
				{
					num42 = num41;
				}
				measuredSH[num39, num40] = Mathf.LerpUnclamped(num42, num41, t);
			}
		}
		SH = measuredSH;
		color = SanitizeColor(color);
		color.a = 1f;
		measuredSun = (flag ? color : Color.LerpUnclamped(SanitizeColor(measuredSun), color, t));
		MainColor = SanitizeColor(measuredSun);
		ShadowStrength = SanitizeUnit(num2);
		SphericalHarmonicsL2 sphericalHarmonicsL2 = (flag3 ? probe : RenderSettings.ambientProbe);
		float a2 = Mathf.Max(0.025f, ReferenceWhite * 0.2f);
		float num43 = 1f - Mathf.Clamp01((Sky - 0.25f) / 0.6f);
		float a3 = Mathf.Max(0f, SH[0, 0] - SH[0, 6]) * 0.55f * num43;
		float a4 = Mathf.Max(0f, SH[1, 0] - SH[1, 6]) * 0.55f * num43;
		float a5 = Mathf.Max(0f, SH[2, 0] - SH[2, 6]) * 0.55f * num43;
		MeasuredBounceFill = (map ? new Color(Mathf.Min(a2, Mathf.Max(a3, measuredBounce.r * 0.35f)), Mathf.Min(a2, Mathf.Max(a4, measuredBounce.g * 0.35f)), Mathf.Min(a2, Mathf.Max(a5, measuredBounce.b * 0.35f)), 1f) : Color.clear);
		Color color8 = (map ? MeasuredBounceFill : Color.clear);
		BakedSky = new Color(Mathf.Max(0f, sphericalHarmonicsL2[0, 0]) + color8.r, Mathf.Max(0f, sphericalHarmonicsL2[1, 0]) + color8.g, Mathf.Max(0f, sphericalHarmonicsL2[2, 0]) + color8.b, 1f);
		float num44 = 0f;
		for (int num45 = 0; num45 < 4; num45++)
		{
			LocalLightSet.Slot slot = LocalLights[num45];
			if (!(slot.Source == null) && !LocalResponse.DiffuseOnly[num45])
			{
				float num46 = LocalLightSet.Falloff(slot.Source, Anchor.LightHead.position);
				num44 += ((Color)slot.Color).grayscale * slot.Weight * LocalResponse.Contribution(num45) * num46 / (1f + num46 * LocalResponse.Shoulder[num45]);
			}
		}
		float num47 = ((map && Aperture != null && Aperture.Texture != null) ? Aperture.At(Anchor.LightHead.position) : DirectVisibility);
		LocalBudget = num44;
		DirectBudget = num44 + MainColor.grayscale * num47;
		float num48 = Mathf.Max(0f, SH[0, 0] * 0.2126f + SH[1, 0] * 0.7152f + SH[2, 0] * 0.0722f);
		EyeIlluminance = Mathf.Clamp01((DirectBudget + num48) / Mathf.Max(0.01f, ReferenceWhite));
		TrackLowLight(flag ? 1f : TemporalResponse.Fraction(elapsed, 0.05f));
		float num49 = MainColor.r * 0.2126f + MainColor.g * 0.7152f + MainColor.b * 0.0722f;
		float num50 = black.r * 0.2126f + black.g * 0.7152f + black.b * 0.0722f;
		PaintedSun = ((num50 > 1E-05f) ? (black * (num49 / num50)) : MainColor);
		if (!map && (saved == null || saved.surfaceResponse < 3))
		{
			PaintedSun = MainColor;
		}
		PaintedSun *= SolarHighlightScale(MainColor, ReferenceWhite);
		float num51 = PaintedSun.r * 0.2126f + PaintedSun.g * 0.7152f + PaintedSun.b * 0.0722f;
		float num52 = num48 + num51;
		float num53 = Mathf.Max(0.05f, ReferenceWhite * 0.54f);
		if (map && num52 > num53 && num51 > 0.0001f)
		{
			float num54 = num52 - num53;
			float num55 = Mathf.Max(0.05f, ReferenceWhite * 0.26f);
			float num56 = num53 + num54 * num55 / (num54 + num55);
			float num57 = Mathf.Max(num51 * 0.38f, num56 - num48);
			PaintedSun *= Mathf.Clamp(num57 / num51, 0.38f, 1f);
		}
		PaintedSun = SanitizeColor(PaintedSun);
		PaintedSun.a = 1f;
		if (float.IsNaN(vector.x) || float.IsNaN(vector.y) || float.IsNaN(vector.z) || vector.sqrMagnitude < 1E-06f)
		{
			vector = Vector3.up;
		}
		Direction = ((map || flag) ? vector.normalized : Vector3.Slerp((Direction.sqrMagnitude > 1E-06f) ? Direction : Vector3.up, vector, t).normalized);
		if (shareReflection && sharedReflection != null)
		{
			Reflection = sharedReflection;
			ReflectionDecode = ReflectionMixer.SanitizeDecode(sharedDecode);
			return;
		}
		reflections.Begin();
		probes.Clear();
		float num58 = 0f;
		float num59 = (map ? Mathf.Clamp(EyeIlluminance * 1.25f + 0.26f, 0.28f, 1.05f) : 1f);
		float num60 = (map ? (Mathf.Lerp(0.42f, 1f, Mathf.Clamp01(Sky / 0.45f)) * Mathf.Clamp01(EyeIlluminance * 1.25f + 0.32f)) : 1f);
		if (map && renderer != null)
		{
			renderer.GetClosestReflectionProbes(probes);
			for (int num61 = 0; num61 < probes.Count; num61++)
			{
				ReflectionProbeBlendInfo reflectionProbeBlendInfo = probes[num61];
				ReflectionProbe probe2 = reflectionProbeBlendInfo.probe;
				if (probe2 != null && probe2.texture != null && reflectionProbeBlendInfo.weight > 0f && (probe2.textureHDRDecodeValues.x > 0f || probe2.intensity <= 0f))
				{
					num58 += reflectionProbeBlendInfo.weight;
				}
			}
			float num62 = Mathf.Max(1f, num58);
			float num63 = 0f;
			for (int num64 = 0; num64 < probes.Count; num64++)
			{
				ReflectionProbeBlendInfo reflectionProbeBlendInfo2 = probes[num64];
				ReflectionProbe probe3 = reflectionProbeBlendInfo2.probe;
				if (probe3 != null && probe3.texture != null && reflectionProbeBlendInfo2.weight > 0f && (probe3.textureHDRDecodeValues.x > 0f || probe3.intensity <= 0f))
				{
					Vector4 textureHDRDecodeValues = probe3.textureHDRDecodeValues;
					textureHDRDecodeValues.x = Mathf.Min(textureHDRDecodeValues.x, Mathf.Max(0.08f, ReferenceWhite * num59));
					float num65 = reflectionProbeBlendInfo2.weight / num62 * num60;
					reflections.Add(probe3.texture, textureHDRDecodeValues, num65);
					num63 += num65;
				}
			}
			num58 = num63;
		}
		float num66 = Mathf.Max(0f, 1f - num58);
		Texture texture = (map ? Shader.GetGlobalTexture("_MyGlobalReflectionProbe") : null);
		if (num66 > 0f)
		{
			float x = 1f;
			Texture texture2;
			if (texture != null && texture.dimension == TextureDimension.Cube && Sky > 0.08f)
			{
				float bottomShadeOffset = EftAmbientBridge.GetBottomShadeOffset(texture);
				texture2 = environmentReflection.FromGlobal(texture, new Vector4(1f, 1f, 0f, 0f), SH, bottomShadeOffset, now, asyncCubeCb, maxCubeSize);
				x = EftAmbientBridge.GetWetnessReflectionGain(texture) * num59;
			}
			else
			{
				int num67 = 0;
				Vector3 position = Anchor.LightHead.position;
				for (int num68 = 0; num68 < 4; num68++)
				{
					LocalLightSet.Slot slot2 = LocalLights[num68];
					if (!(slot2.Source == null) && !(slot2.Weight <= 0f) && !(LocalResponse.Visible[num68] <= 0.001f))
					{
						float num69 = LocalLightSet.Falloff(slot2.Source, position);
						Color color9 = slot2.Color * (slot2.Weight * LocalResponse.Contribution(num68) * num69 / (1f + num69 * LocalResponse.Shoulder[num68]));
						if (!(color9.maxColorComponent <= 0.002f))
						{
							Vector3 vector3 = ((slot2.Source.type == LightType.Directional) ? (-slot2.Source.transform.forward) : (slot2.Source.transform.position - position).normalized);
							emitterDirs[num67] = new Vector4(vector3.x, vector3.y, vector3.z, 0f);
							emitterColors[num67] = new Vector4(color9.r, color9.g, color9.b, 1f);
							num67++;
						}
					}
				}
				texture2 = environmentReflection.FromSceneRig(SH, Direction, MainColor * num47, emitterDirs, emitterColors, num67, now);
			}
			reflections.Add(texture2, new Vector4(x, 1f, 0f, 0f), num66);
		}
		Reflection = reflections.Resolve(now, out ReflectionDecode, asyncCubeCb, maxCubeSize);
		if (map)
		{
			ReflectionDecode.x *= Mathf.Lerp(0.38f, 0.56f, Mathf.Clamp01(EyeIlluminance * 0.8f + Sky * 0.25f));
		}
		ReflectionDecode = ReflectionMixer.SanitizeDecode(ReflectionDecode);
	}

	private static float SanitizeUnit(float v)
	{
		if (!float.IsNaN(v) && !float.IsInfinity(v))
		{
			return Mathf.Clamp01(v);
		}
		return 0f;
	}

	private static Color SanitizeColor(Color c)
	{
		float r = ((float.IsNaN(c.r) || float.IsInfinity(c.r)) ? 0f : Mathf.Max(0f, c.r));
		float g = ((float.IsNaN(c.g) || float.IsInfinity(c.g)) ? 0f : Mathf.Max(0f, c.g));
		float b = ((float.IsNaN(c.b) || float.IsInfinity(c.b)) ? 0f : Mathf.Max(0f, c.b));
		return new Color(r, g, b, 1f);
	}

	internal void InitializeColdStartFast(EnvironmentSample sample, Light sun, double now, Texture fallbackCube)
	{
		bool flag = sample.Interior > 0.5f;
		Sky = (flag ? 0.15f : 0.9f);
		SunVisibility = (DirectVisibility = (flag ? 0f : 1f));
		WorldPost.post = livePost;
		Mix.Update(sample.Hour, sample.Cloud, sample.Interior, now);
		daylight.Update(sample.Hour, sample.Cloud, 0f, now);
		Array.Clear(GradeWeights, 0, GradeWeights.Length);
		Color black = Color.black;
		Color clear = Color.clear;
		float num = 0f;
		for (int i = 0; i < daylight.Count; i++)
		{
			if (daylight[i] > 0f)
			{
				black += SourceEnvironments.LinearKey(set.Profiles[i].lighting) * daylight[i];
			}
		}
		for (int j = 0; j < Mix.Count; j++)
		{
			float num2 = Mix[j];
			if (!(num2 <= 0f))
			{
				AuthoredLight lighting = set.Profiles[j].lighting;
				clear += SourceEnvironments.LinearKey(lighting) * num2;
				num += lighting.shadowStrength * num2;
				GradeWeights[set.GradeIndices[j]] += num2;
			}
		}
		AuthoredSkyKey = black;
		AuthoredModelKey = clear;
		SphericalHarmonicsL2 sphericalHarmonicsL = default(SphericalHarmonicsL2);
		SphericalHarmonicsL2 sh;
		bool flag2 = EftAmbientBridge.TryGetSkyHarmonics(out sh);
		sphericalHarmonicsL = ((!flag2) ? RenderSettings.ambientProbe : sh);
		if (flag)
		{
			for (int k = 0; k < 3; k++)
			{
				for (int l = 0; l < 9; l++)
				{
					sphericalHarmonicsL[k, l] *= 0.35f;
				}
			}
		}
		float num3 = Mathf.Max(0f, sphericalHarmonicsL[0, 0] * 0.2126f + sphericalHarmonicsL[1, 0] * 0.7152f + sphericalHarmonicsL[2, 0] * 0.0722f);
		float num4 = Mathf.Max(0.065f, ReferenceWhite * 0.13f);
		if (num3 < num4 && flag2)
		{
			float num5 = Mathf.Max(0f, sh[0, 0] * 0.2126f + sh[1, 0] * 0.7152f + sh[2, 0] * 0.0722f);
			if (num5 > 0.015f)
			{
				sphericalHarmonicsL.AddAmbientLight(Color.white * Mathf.Min(num4 - num3, num5 * 0.35f));
				num3 = Mathf.Max(0f, sphericalHarmonicsL[0, 0] * 0.2126f + sphericalHarmonicsL[1, 0] * 0.7152f + sphericalHarmonicsL[2, 0] * 0.0722f);
			}
		}
		float num6 = Mathf.Min(0.068f, ReferenceWhite * 0.13f);
		if (num3 < num6 && (flag || !flag2))
		{
			sphericalHarmonicsL.AddAmbientLight(new Color(0.92f, 0.95f, 1f, 1f) * (num6 - num3));
		}
		DaylightSource = default;
        SH = (measuredSH = sphericalHarmonicsL);
		bool flag3 = sun != null && sun.isActiveAndEnabled && sun.intensity > 0f;
		Direction = (flag3 ? (-sun.transform.forward) : Vector3.up);
		Color color = (flag3 ? SunColor(sun) : Color.black);
		num *= ((flag3 && sun.shadows != LightShadows.None) ? Mathf.Clamp01(sun.shadowStrength) : 0f);
		float num7 = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
		float num8 = clear.r * 0.2126f + clear.g * 0.7152f + clear.b * 0.0722f;
		clear = ((num7 > 1E-06f) ? (color * Mathf.Min(1f, num8 / num7)) : Color.black);
		clear.a = 1f;
		MainColor = (measuredSun = clear);
		ShadowStrength = num;
		float num9 = MainColor.r * 0.2126f + MainColor.g * 0.7152f + MainColor.b * 0.0722f;
		float num10 = black.r * 0.2126f + black.g * 0.7152f + black.b * 0.0722f;
		PaintedSun = ((num10 > 1E-05f) ? (black * (num9 / num10)) : MainColor) * SolarHighlightScale(MainColor, ReferenceWhite);
		PaintedSun.a = 1f;
		float num11 = Mathf.Max(0f, SH[0, 0] * 0.2126f + SH[1, 0] * 0.7152f + SH[2, 0] * 0.0722f);
		LocalBudget = 0f;
		DirectBudget = MainColor.grayscale * DirectVisibility;
		EyeIlluminance = Mathf.Clamp01((DirectBudget + num11) / Mathf.Max(0.01f, ReferenceWhite));
		CastVector = Direction * ((DirectVisibility > 0.01f) ? 1f : 0f);
		TrackLowLight(1f);
		BakedSky = new Color(Mathf.Max(0f, SH[0, 0]), Mathf.Max(0f, SH[1, 0]), Mathf.Max(0f, SH[2, 0]), 1f);
		MeasuredBounceFill = Color.clear;
		Texture globalTexture = Shader.GetGlobalTexture("_MyGlobalReflectionProbe");
		Reflection = ((globalTexture != null && globalTexture.dimension == TextureDimension.Cube) ? globalTexture : fallbackCube);
		ReflectionDecode = new Vector4(Mathf.Lerp(0.35f, 0.55f, EyeIlluminance), 1f, 0f, 0f);
		LastInterior = sample.Interior;
	}

	private static Color SunColor(Light l)
	{
		Color result = l.color.linear * l.intensity;
		if (l.useColorTemperature && GraphicsSettings.lightsUseColorTemperature)
		{
			result *= Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature);
		}
		return result;
	}

	internal static float SolarHighlightScale(Color solar, float referenceWhite)
	{
		float num = 0.2126f * solar.r + 0.7152f * solar.g + 0.0722f * solar.b;
		float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f, 0.78f, num / Mathf.Max(0.0001f, referenceWhite)));
		return Mathf.Lerp(1f, 0.68f, t);
	}

	internal void CopyLightingFrom(SubjectEnvironment donor)
	{
		if (donor != null && donor != this)
		{
			borrowedLightingAt = donor.LastLightingSampleAt;
			SH = (measuredSH = donor.SH);
            DaylightSource = donor.DaylightSource;
			MainColor = (measuredSun = donor.MainColor);
			PaintedSun = donor.PaintedSun;
			BakedSky = donor.BakedSky;
			MeasuredBounceFill = donor.MeasuredBounceFill;
			measuredBounce = donor.measuredBounce;
			AuthoredSkyKey = donor.AuthoredSkyKey;
			AuthoredModelKey = donor.AuthoredModelKey;
			AuthoredModelDirection = donor.AuthoredModelDirection;
			AuthoredModelAmbient = donor.AuthoredModelAmbient;
			AuthoredSkyAmbient = donor.AuthoredSkyAmbient;
			DirectBudget = donor.DirectBudget;
			LocalBudget = donor.LocalBudget;
			EyeIlluminance = donor.EyeIlluminance;
			HighlightSupport = donor.HighlightSupport;
			LocalSupport = donor.LocalSupport;
			KeySupport = donor.KeySupport;
			ActiveEyeSparkle = donor.ActiveEyeSparkle;
			Direction = donor.Direction;
			CastVector = donor.CastVector;
			ShadowStrength = donor.ShadowStrength;
			Sky = donor.Sky;
			SunVisibility = donor.SunVisibility;
			DirectVisibility = donor.DirectVisibility;
			Reflection = donor.Reflection;
			ReflectionDecode = donor.ReflectionDecode;
			WorldPost.post = donor.WorldPost.post;
			if (GradeWeights.Length == donor.GradeWeights.Length)
			{
				Array.Copy(donor.GradeWeights, GradeWeights, GradeWeights.Length);
			}
		}
	}

	public void Dispose()
	{
		Aperture?.Dispose();
		Cookies.Dispose();
		reflections.Dispose();
		environmentReflection.Dispose();
	}
}
