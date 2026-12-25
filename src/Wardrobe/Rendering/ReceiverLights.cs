using System.Collections.Generic;
using System.Reflection;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class ReceiverLights
{
	private struct Sample
	{
		internal double At;

		internal Vector3 Position;

		internal Vector3 Lamp;

		internal Quaternion Turn;

		internal float Reach;

		internal float Peak;

		internal float Head;

		internal float Body;
	}

	internal readonly float[] Visible = new float[4] { 1f, 1f, 1f, 1f };

	internal readonly float[] Shoulder = new float[4];

	internal readonly bool[] DiffuseOnly = new bool[4];

	private readonly int[] owner = new int[4];

	private readonly float[] target = new float[4];

	private readonly float[] energy = new float[4];

	private readonly Dictionary<int, Sample> estimates = new Dictionary<int, Sample>();

	private Transform receiverRoot;

	private double clock;

	private readonly Vector3[] samples = new Vector3[9];

	private readonly float[] incident = new float[9];

	private readonly float[] gains = new float[4] { 1f, 1f, 1f, 1f };

	private readonly float[] atHead = new float[4];

	private readonly float[] atBody = new float[4];

	private static readonly PropertyInfo slotPolicy = typeof(LocalLightSet).GetProperty("ResponsiveSelection");

	private bool responsive;

	private bool firstPerson;

	private bool escortLegs;
    internal bool EscortLegs => escortLegs;

	private float cameraWhite;

	private int sampleCount = 7;

	private readonly RaycastHit[] hits = new RaycastHit[32];

	private double last;

	private static int envBlockerMask = -1;

	internal bool Responsive => responsive;

	internal float Contribution(int i)
	{
		return Visible[i] * gains[i];
	}

	internal void Configure(LocalLightSet lights, bool enable, float limit)
	{
		enable &= slotPolicy != null;
		if (enable != responsive)
		{
			slotPolicy.SetValue(lights, enable, null);
			responsive = enable;
			estimates.Clear();
		}
		cameraWhite = limit;
	}

	internal float AddHands(Vector3 center, float radius, Transform left, Transform right)
	{
		firstPerson = responsive;
		if (!responsive || sampleCount != 7)
		{
			return radius;
		}
		if (left != null)
		{
			samples[sampleCount++] = left.position;
			radius = Mathf.Max(radius, (left.position - center).magnitude + 0.09f);
		}
		if (right != null)
		{
			samples[sampleCount++] = right.position;
			radius = Mathf.Max(radius, (right.position - center).magnitude + 0.09f);
		}
		return radius;
	}

	internal float AddEscortLegs(ICharacterRenderAnchor anchor, Vector3 center, float radius)
	{
		if (!responsive || firstPerson || sampleCount != 7 || !(anchor is OriginalRig rig) ||
			!rig.TryGetProxyBoneByName("Knee_L", out var leftKnee) ||
			!rig.TryGetProxyBoneByName("Knee_R", out var rightKnee) ||
			!rig.TryGetProxyBoneByName("Ankle_L", out var leftAnkle) ||
			!rig.TryGetProxyBoneByName("Ankle_R", out var rightAnkle))
			return radius;

		// The two extrapolated points between the legs can both miss a narrow beam.
		// Reuse them for the shins and the first-person hand slots for the ankles.
		samples[7] = leftAnkle.position;
		samples[8] = rightAnkle.position;
		samples[5] = (leftKnee.position + samples[7]) * 0.5f;
		samples[6] = (rightKnee.position + samples[8]) * 0.5f;
		sampleCount = 9;
		escortLegs = true;
		for (int i = 5; i < sampleCount; ++i)
			radius = Mathf.Max(radius, (samples[i] - center).magnitude + 0.09f);
		return radius;
	}

	private static int GetEnvBlockerMask()
	{
		if (envBlockerMask < 0)
		{
			int num = LayerMask.GetMask("LowPolyCollider", "HighPolyWithTerrainCollider", "Terrain", "Interactive");
			if (num == 0)
			{
				num = -5 & ~LayerMask.GetMask("Player", "HitCollider", "Deadbody", "Triggers");
			}
			envBlockerMask = ((num != 0) ? num : (-5));
		}
		return envBlockerMask;
	}

	internal bool Clear(Vector3 p, Light lamp, Transform self)
	{
		bool flag = lamp.type == LightType.Directional;
		Vector3 vector = (flag ? (-lamp.transform.forward) : (lamp.transform.position - p));
		float num = (flag ? Mathf.Max(QualitySettings.shadowDistance, 50f) : vector.magnitude);
		if (num <= 0.04f)
		{
			return true;
		}
		Vector3 normalized = vector.normalized;
		int num2 = Physics.RaycastNonAlloc(p + normalized * 0.012f, normalized, hits, num - 0.032f, GetEnvBlockerMask(), QueryTriggerInteraction.Ignore);
		RaidPerfProfiler.AddReceiverLightRay(num2 >= hits.Length);
		if (num2 == 0)
		{
			return true;
		}
		Transform transform = (flag ? null : (responsive ? lamp.transform : lamp.transform.root));
		for (int i = 0; i < num2; i++)
		{
			Transform transform2 = hits[i].transform;
			if (transform2 == null || (self != null && transform2.IsChildOf(self)) || (transform != null && (transform2 == transform || transform2.IsChildOf(transform))))
			{
				continue;
			}
			Collider collider = hits[i].collider;
			if (SunAperture.TransmitsCollider(collider) || (!flag && lamp.type == LightType.Spot && lamp.shadows != LightShadows.None && Vector3.Dot(lamp.transform.forward, hits[i].point - lamp.transform.position) < Mathf.Max(0.01f, lamp.shadowNearPlane)))
			{
				continue;
			}
			if (!flag && num - hits[i].distance <= Mathf.Clamp(lamp.shadowNearPlane + 0.15f, 0.15f, 0.65f))
			{
				Transform transform3 = lamp.transform;
				if (responsive)
				{
					Transform parent = transform3.parent;
					if (parent != null && (transform2 == parent || transform2.parent == parent) && num - hits[i].distance < 0.22f && collider.bounds.extents.sqrMagnitude < 0.5f)
					{
						continue;
					}
				}
				else
				{
					for (int j = 0; j < 3; j++)
					{
						if (!(transform3.parent != null))
						{
							break;
						}
						if (transform3.parent.childCount > 30)
						{
							break;
						}
						transform3 = transform3.parent;
						if (transform2 == transform3 || transform2.IsChildOf(transform3))
						{
							break;
						}
					}
					if (transform2 == lamp.transform || lamp.transform.IsChildOf(transform2) || transform2 == transform3 || transform2.IsChildOf(transform3))
					{
						continue;
					}
				}
			}
			return false;
		}
		return num2 < hits.Length;
	}

	internal void Prepare(ICharacterRenderAnchor anchor, Transform self, double now, bool compact = false)
	{
		firstPerson = false;
		escortLegs = false;
		receiverRoot = self;
		clock = now;
		Vector3 position = anchor.LightHead.position;
		Vector3 shadowCenter = anchor.ShadowCenter;
		if (compact)
		{
			sampleCount = 2;
			samples[0] = position;
			samples[1] = shadowCenter;
			return;
		}
		sampleCount = 7;
		Vector3 vector = anchor.LightHead.right * Mathf.Clamp(Vector3.Distance(position, shadowCenter) * 0.27f, 0.1f, 0.23f);
		samples[0] = position;
		samples[1] = Vector3.Lerp(position, shadowCenter, 0.45f);
		samples[2] = samples[1] + vector;
		samples[3] = samples[1] - vector;
		samples[4] = shadowCenter;
		samples[5] = shadowCenter + (shadowCenter - position) * 0.4f;
		samples[6] = shadowCenter + (shadowCenter - position) * 0.8f;
	}

	internal float Reach(Light lamp)
	{
		return Evaluate(lamp).Reach;
	}

	// Aim the shin ray at the point nearest the beam axis. The ankle already
	// has its own ray, and the midpoint remains useful for a parallel beam.
	internal static Vector3 ShinPoint(Vector3 ankle, Vector3 midpoint, Vector3 origin, Vector3 axis)
	{
		Vector3 shin = (midpoint - ankle) * 2f;
		Vector3 across = shin - axis * Vector3.Dot(shin, axis);
		float span = across.sqrMagnitude;
		if (span < 0.0001f)
			return midpoint;
		float t = Vector3.Dot(origin - ankle, across) / span;
		return ankle + shin * Mathf.Clamp(t, 0.15f, 1f);
	}

	private Sample Evaluate(Light lamp)
	{
		long startTicks = RaidPerfProfiler.Begin();
		int instanceID = lamp.GetInstanceID();
		Transform transform = lamp.transform;
		Vector3 position = transform.position;
		Quaternion rotation = transform.rotation;
		bool num = lamp.type == LightType.Spot && lamp.spotAngle <= 90f;
		bool legSpot = escortLegs && num;
		bool flag = legSpot || (responsive && sampleCount >= 7 && (samples[0] - position).sqrMagnitude < 16f);
		double num2 = (num ? 0.03 : 0.12);
		if (estimates.TryGetValue(instanceID, out var value) && (flag ? (clock == value.At) : (clock - value.At < num2)) && (samples[0] - value.Position).sqrMagnitude < 0.012f && (position - value.Lamp).sqrMagnitude < 0.012f && Quaternion.Angle(rotation, value.Turn) < 1f)
		{
			RaidPerfProfiler.AddReceiverLightEval(flag, cacheHit: true);
			RaidPerfProfiler.EndReceiverLightEval(startTicks);
			return value;
		}
		RaidPerfProfiler.AddReceiverLightEval(flag, cacheHit: false);
		float num3 = 0f;
		float num4 = 0f;
		float num5 = 0f;
		int num6 = 0;
		Vector3 left = default, right = default;
		if (legSpot)
		{
			left = samples[5];
			right = samples[6];
			Vector3 axis = transform.forward;
			samples[5] = ShinPoint(samples[7], left, position, axis);
			samples[6] = ShinPoint(samples[8], right, position, axis);
		}
		for (int i = 0; i < sampleCount; i++)
		{
			float num7 = LocalLightSet.Falloff(lamp, samples[i]);
			incident[i] = num7;
			num4 += num7;
			num5 = Mathf.Max(num5, num7);
		}
		// Weight every hit on a narrow beam. If it merely grazes the model
		// between samples, keep the original occlusion test and pixel cone.
		bool weighted = legSpot ? num4 > 0f : num4 > 0.0001f;
		for (int j = 0; j < sampleCount; j++)
		{
			if ((!weighted || incident[j] > 0f) && Clear(samples[j], lamp, receiverRoot))
			{
				num3 += incident[j];
				num6++;
			}
		}
		if (legSpot)
		{
			samples[5] = left;
			samples[6] = right;
		}
		if (estimates.Count > 384)
		{
			estimates.Clear();
		}
		Sample sample = new Sample
		{
			At = clock,
			Position = samples[0],
			Lamp = position,
			Turn = rotation,
			Peak = num5,
			Head = incident[0],
			Body = incident[(sampleCount == 2) ? 1 : 4],
			Reach = weighted ? num3 / num4 : (float)num6 / sampleCount
		};
		estimates[instanceID] = sample;
		RaidPerfProfiler.EndReceiverLightEval(startTicks);
		return sample;
	}

	internal void Update(LocalLightSet set, ICharacterRenderAnchor anchor, Transform self, float white, double now)
	{
		double elapsed = now - last;
		float num = 0f;
		float num2 = TemporalResponse.Fraction(elapsed, 0.09f);
		float num3 = TemporalResponse.Fraction(elapsed, 0.025f);
		last = now;
		for (int i = 0; i < 4; i++)
		{
			LocalLightSet.Slot slot = set[i];
			Light source = slot.Source;
			energy[i] = 0f;
			Shoulder[i] = 0f;
			gains[i] = 1f;
			DiffuseOnly[i] = false;
			atHead[i] = (atBody[i] = 0f);
			if (source == null || slot.Weight <= 0f)
			{
				if (responsive)
				{
					owner[i] = 0;
					Visible[i] = 0f;
				}
				continue;
			}
			int instanceID = source.GetInstanceID();
			bool flag = owner[i] != instanceID;
			bool flag2 = source.type == LightType.Spot && source.spotAngle <= 90f;
			Sample sample = Evaluate(source);
			target[i] = sample.Reach;
			owner[i] = instanceID;
			Visible[i] = (flag ? target[i] : Mathf.LerpUnclamped(Visible[i], target[i], flag2 ? num3 : num2));
			DiffuseOnly[i] = set[i].Bounce;
			float num4 = sample.Peak;
			atHead[i] = sample.Head;
			atBody[i] = sample.Body;
			if (sample.At != clock)
			{
				num4 = 0f;
				for (int j = 0; j < sampleCount; j++)
				{
					float num5 = LocalLightSet.Falloff(source, samples[j]);
					num4 = Mathf.Max(num4, num5);
					if (j == 0)
					{
						atHead[i] = num5;
					}
					if (j == ((sampleCount == 2) ? 1 : 4))
					{
						atBody[i] = num5;
					}
				}
			}
			energy[i] = Mathf.Max(slot.Color.x, Mathf.Max(slot.Color.y, slot.Color.z)) * slot.Weight * Visible[i] * num4;
			if (!DiffuseOnly[i])
			{
				num += energy[i];
			}
		}
		int num6 = 0;
		float num7 = ((cameraWhite > 0f) ? Mathf.Sqrt(Mathf.Clamp(cameraWhite / 0.22f, 0.55f, 4f)) : 1.35f);
		float unit = Mathf.Max(0.01f, white) * num7;
		float num8 = Mathf.Max(0.01f, white * 0.52f);
		float num9 = Mathf.Max(1.15f, white * 1.45f);
		for (int k = 0; k < 4; k++)
		{
			if (!(set[k].Weight <= 0f) && !(Visible[k] <= 0f) && !DiffuseOnly[k])
			{
				Light source2 = set[k].Source;
				float num10 = ((source2 != null && source2.type == LightType.Spot && source2.spotAngle <= 90f) ? num9 : num8);
				Vector4 color = set[k].Color;
				float num11 = Mathf.Max(color.x, Mathf.Max(color.y, color.z)) * set[k].Weight * Visible[k];
				Shoulder[k] = Mathf.Max(0.65f, num11 / num10 * ((energy[k] > 1E-05f) ? Mathf.Max(1f, num / energy[k]) : 1f));
				if (responsive && !firstPerson && source2 != null && source2.type != LightType.Directional)
				{
					gains[k] = ExposureGain(set[k], Visible[k], Shoulder[k], unit);
					num6++;
				}
				else
				{
					atHead[k] = (atBody[k] = 0f);
				}
			}
		}
		if (num6 <= 2)
		{
			return;
		}
		float num12 = Mathf.Min(GroupGain(set, atHead, unit), GroupGain(set, atBody, unit));
		for (int l = 0; l < 4; l++)
		{
			if (atHead[l] > 0f || atBody[l] > 0f)
			{
				gains[l] *= num12;
			}
		}
	}

	private float GroupGain(LocalLightSet set, float[] falloff, float unit)
	{
		float num = 0f;
		float num2 = 0f;
		float num3 = 0f;
		for (int i = 0; i < 4; i++)
		{
			LocalLightSet.Slot slot = set[i];
			float num4 = falloff[i];
			if (!(slot.Weight <= 0f) && !(num4 <= 0f) && !(Visible[i] <= 0f) && !DiffuseOnly[i])
			{
				Vector4 color = slot.Color;
				float num5 = (0.2126f * color.x + 0.7152f * color.y + 0.0722f * color.z) * slot.Weight * Contribution(i) * num4 / (1f + num4 * Shoulder[i]);
				num += num5;
				num3 = Mathf.Max(num3, Mathf.Min(num2, num5));
				num2 = Mathf.Max(num2, num5);
			}
		}
		float num6 = num - unit * 0.086f;
		if (num6 <= 0f)
		{
			return 1f;
		}
		float num7 = Mathf.SmoothStep(0f, 1f, (num - num2 - num3) / (num * 0.42f));
		return 1f - num7 * num6 * num6 / ((unit * 0.046f + num6) * num);
	}

	private float ExposureGain(LocalLightSet.Slot slot, float visibility, float shoulder, float unit)
	{
		Light source = slot.Source;
		Vector3 position = source.transform.position;
		float num = float.MaxValue;
		for (int i = 0; i < sampleCount; i++)
		{
			num = Mathf.Min(num, (samples[i] - position).sqrMagnitude);
		}
		Vector4 color = slot.Color;
		float b = Mathf.Max(color.x, Mathf.Max(color.y, color.z));
		float num2 = Mathf.LerpUnclamped(0.2126f * color.x + 0.7152f * color.y + 0.0722f * color.z, b, 0.13f) * slot.Weight * visibility;
		float num3 = Mathf.Max(0.0001f, source.range * source.range);
		float num4 = num / num3;
		float num5 = Mathf.Sqrt(Mathf.Clamp01((1f - num4) / 0.36f) / (1f + 25f * num4));
		float num6 = num2 * num5 / (1f + shoulder * num5);
		float num7 = unit * 0.065f;
		if (num6 <= num7)
		{
			return 1f;
		}
		float num8 = unit * (0.005f + 0.0115f * Mathf.Log(1f + Mathf.Min(128f, num2), 2f));
		float num9 = num6 - num7;
		return Mathf.Clamp01((num7 + num9 * (num8 + 0.016f * num9) / (num8 + num9)) / num6);
	}

	internal void AddDiffuse(LocalLightSet set, Vector3 position, float referenceWhite, ref SphericalHarmonicsL2 sh)
	{
		Color clear = Color.clear;
		for (int i = 0; i < 4; i++)
		{
			LocalLightSet.Slot slot = set[i];
			if (DiffuseOnly[i] && !(slot.Source == null) && !(Visible[i] <= 0f))
			{
				clear += (Color)slot.Color * (slot.Weight * Visible[i] * LocalLightSet.Falloff(slot.Source, position));
			}
		}
		if (clear.maxColorComponent > 0f)
		{
			sh.AddAmbientLight(clear * (0.25f / (1f + clear.maxColorComponent / Mathf.Max(0.01f, referenceWhite))));
		}
	}
}
