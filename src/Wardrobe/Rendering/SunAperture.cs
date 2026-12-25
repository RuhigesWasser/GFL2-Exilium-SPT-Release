using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SunAperture : IDisposable
{
	private struct Grid
	{
		internal Vector3 Center;

		internal Vector3 Right;

		internal Vector3 Up;

		internal Vector3 Light;

		internal float Radius;

		internal int Width;
	}

	private const int Fine = 32;

	private const int Coarse = 16;

	private const int Depth = 24;

	private const int MaxHits = 4;

	private static int envRayMask = -1;

	private readonly Dictionary<int, bool> opaque = new Dictionary<int, bool>();

	private NativeArray<RaycastCommand> rays;

	private NativeArray<RaycastHit> hits;

	private JobHandle job;

	private Texture3D texture;

	private readonly byte[] valuesFine = new byte[24576];

	private readonly byte[] valuesCoarse = new byte[6144];

	private readonly Texture3D[] volumes = new Texture3D[2];

	private Grid prior;

	private Texture3D previous;

	private double changedAt;

	private double blendTime;

	private bool discontinuity;

	private Vector3 requestCenter;

	private int activeSlot;

	private int scheduledFrame = -1;

	private bool pending;

	private bool valid;

	private double checkedAt;

	private Grid shown;

	private Grid scheduled;

	private Transform owner;

	private static readonly Dictionary<int, bool> colliderTransmits = new Dictionary<int, bool>(2048);

	internal Texture3D Texture
	{
		get
		{
			if (!valid)
			{
				return null;
			}
			return texture;
		}
	}

	internal Texture3D Previous
	{
		get
		{
			if (!(previous != null))
			{
				return texture;
			}
			return previous;
		}
	}

	internal float OpenFraction { get; private set; }

	private float Blend
	{
		get
		{
			if (!(previous == null))
			{
				return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((float)((Time.unscaledTimeAsDouble - changedAt) / blendTime)));
			}
			return 1f;
		}
	}

	internal static int GetSkyBlockerMask()
	{
		if (envRayMask < 0)
		{
			int mask = LayerMask.GetMask("Player", "HitCollider", "Deadbody", "Triggers", "TransparentCollider", "Loot", "Water");
			int num = -5 & ~mask;
			envRayMask = ((num != 0) ? num : (-5));
		}
		return envRayMask;
	}

	internal float At(Vector3 point)
	{
		if (!valid)
		{
			return 1f;
		}
		float num = Sample(texture, shown, point);
		float blend = Blend;
		if (!(blend >= 1f))
		{
			return Mathf.LerpUnclamped(Sample(previous, prior, point), num, blend);
		}
		return num;
	}

	private static float Sample(Texture3D field, Grid grid, Vector3 point)
	{
		Vector3 lhs = (point - grid.Center) * (0.5f / grid.Radius);
		float r = field.GetPixelBilinear(0.5f + Vector3.Dot(lhs, grid.Right), 0.5f + Vector3.Dot(lhs, grid.Up), 0.5f + Vector3.Dot(lhs, grid.Light)).r;
		return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 0.6f, r));
	}

	internal static bool TransmitsCollider(Collider c)
	{
		if (c == null)
		{
			return false;
		}
		int instanceID = c.GetInstanceID();
		if (colliderTransmits.TryGetValue(instanceID, out var value))
		{
			return value;
		}
		if (colliderTransmits.Count > 8192)
		{
			colliderTransmits.Clear();
		}
		PhysicMaterial sharedMaterial = c.sharedMaterial;
		bool flag = Transmits(c.name) || (sharedMaterial != null && Transmits(sharedMaterial.name));
		colliderTransmits[instanceID] = flag;
		return flag;
	}

	internal static bool Transmits(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		if (name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("chainfence", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("chainlink", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("grate", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return name.IndexOf("foliage", StringComparison.OrdinalIgnoreCase) >= 0;
		}
		return true;
	}

	private bool Blocks(Collider c)
	{
		if (c == null)
		{
			return false;
		}
		int instanceID = c.GetInstanceID();
		if (opaque.TryGetValue(instanceID, out var value))
		{
			return value;
		}
		if (opaque.Count > 4096)
		{
			opaque.Clear();
		}
		value = (!(owner != null) || !c.transform.IsChildOf(owner)) && !Transmits(c.name) && (!(c.sharedMaterial != null) || !Transmits(c.sharedMaterial.name));
		Renderer component = c.GetComponent<Renderer>();
		if (value && component != null && component.enabled && component.sharedMaterial != null)
		{
			Material sharedMaterial = component.sharedMaterial;
			value = component.shadowCastingMode != ShadowCastingMode.Off && !string.Equals(sharedMaterial.GetTag("RenderType", searchFallbacks: false, ""), "Transparent", StringComparison.OrdinalIgnoreCase);
		}
		opaque[instanceID] = value;
		return value;
	}

	private Grid Basis(Vector3 center, Vector3 light, float radius, int width)
	{
		Vector3 lhs = ((Mathf.Abs(light.y) < 0.96f) ? Vector3.up : Vector3.forward);
		Vector3 vector = (valid ? Vector3.ProjectOnPlane(shown.Right, light) : Vector3.zero);
		if (vector.sqrMagnitude < 0.05f)
		{
			vector = Vector3.Cross(lhs, light);
		}
		vector.Normalize();
		Vector3 normalized = Vector3.Cross(light, vector).normalized;
		float num = 2f * radius / (float)width;
		float num2 = Vector3.Dot(center, vector);
		float num3 = Vector3.Dot(center, normalized);
		float num4 = Vector3.Dot(center, light);
		center += vector * (Mathf.Round(num2 / num) * num - num2) + normalized * (Mathf.Round(num3 / num) * num - num3) + light * (Mathf.Round(num4 / (2f * radius / 24f)) * (2f * radius / 24f) - num4);
		return new Grid
		{
			Center = center,
			Right = vector,
			Up = normalized,
			Light = light,
			Radius = radius,
			Width = width
		};
	}

	internal void CompletePendingDiscard()
	{
		if (pending)
		{
			job.Complete();
			pending = false;
			scheduledFrame = -1;
		}
	}

	internal void CompleteIfStale(int currentFrame)
	{
		if (pending && (scheduledFrame < 0 || currentFrame - scheduledFrame >= 3))
		{
			if (job.IsCompleted && ((object)owner == null || owner != null))
			{
				Finish();
			}
			else
			{
				CompletePendingDiscard();
			}
		}
	}

	internal void Update(Vector3 position, float radius, Light sun, Vector3 direction, Transform self, double now, bool reducedRes = false)
	{
		if (sun == null || !sun.isActiveAndEnabled || sun.intensity <= 0f || direction.sqrMagnitude < 0.5f)
		{
			CompletePendingDiscard();
			valid = false;
			return;
		}
		if (pending && (job.IsCompleted || (scheduledFrame >= 0 && Time.frameCount - scheduledFrame >= 2)))
		{
			Finish();
		}
		bool flag = !valid || (position - requestCenter).sqrMagnitude > 0.010000001f || Vector3.Dot(shown.Light, direction) < 0.99998f;
		bool flag2 = !valid || (position - shown.Center).sqrMagnitude > 2.25f || Vector3.Dot(shown.Light, direction) < 0.97f;
		if (pending)
		{
			return;
		}
		double num = (reducedRes ? 0.24 : 0.16);
		double num2 = (reducedRes ? 0.8 : 0.6);
		if (!flag2 && now - checkedAt < (flag ? num : num2))
		{
			return;
		}
		if (self != owner)
		{
			opaque.Clear();
			owner = self;
		}
		if (!rays.IsCreated)
		{
			rays = new NativeArray<RaycastCommand>(2048, Allocator.Persistent);
			hits = new NativeArray<RaycastHit>(8192, Allocator.Persistent);
		}
		if (!flag2 && previous != null && Blend < 1f)
		{
			return;
		}
		int num3 = (reducedRes ? 16 : 32);
		discontinuity = flag2;
		requestCenter = position;
		scheduled = Basis(position, direction.normalized, Mathf.Clamp(radius, 1.55f, 2.2f), num3);
		checkedAt = now;
		float radius2 = scheduled.Radius;
		Vector3 vector = scheduled.Light * radius2;
		float distance = Mathf.Max(80f, QualitySettings.shadowDistance);
		QueryParameters queryParameters = new QueryParameters(GetSkyBlockerMask(), hitMultipleFaces: false, QueryTriggerInteraction.Ignore, hitBackfaces: true);
		for (int i = 0; i < num3; i++)
		{
			for (int j = 0; j < num3; j++)
			{
				int num4 = i * num3 + j;
				Vector3 vector2 = scheduled.Center + scheduled.Right * ((float)(2 * j + 1 - num3) * radius2 / (float)num3) + scheduled.Up * ((float)(2 * i + 1 - num3) * radius2 / (float)num3) + vector;
				rays[2 * num4] = new RaycastCommand(vector2, scheduled.Light, queryParameters, distance);
				rays[2 * num4 + 1] = new RaycastCommand(vector2, -scheduled.Light, queryParameters, 2f * radius2);
			}
		}
		int num5 = 2 * num3 * num3;
		job = RaycastCommand.ScheduleBatch(rays.GetSubArray(0, num5), hits.GetSubArray(0, num5 * 4), 32, 4);
		pending = true;
		scheduledFrame = Time.frameCount;
		JobHandle.ScheduleBatchedJobs();
		RaidPerfProfiler.AddSunScheduled(num5, reducedRes);
	}

	private void Finish()
	{
		long startTicks = RaidPerfProfiler.Begin();
		job.Complete();
		RaidPerfProfiler.EndSunWait(startTicks);
		pending = false;
		scheduledFrame = -1;
		float radius = scheduled.Radius;
		int num = 0;
		int width = scheduled.Width;
		int num2 = width * width;
		int num3 = 1 - activeSlot;
		byte[] array = ((width == 16) ? valuesCoarse : valuesFine);
		for (int i = 0; i < num2; i++)
		{
			float num4 = 0f - radius - 0.1f;
			for (int j = 0; j < 4; j++)
			{
				RaycastHit raycastHit = hits[2 * i * 4 + j];
				if (raycastHit.collider == null)
				{
					break;
				}
				if (Blocks(raycastHit.collider))
				{
					num4 = radius + 0.1f;
					break;
				}
			}
			if (num4 < radius)
			{
				for (int k = 0; k < 4; k++)
				{
					RaycastHit raycastHit2 = hits[(2 * i + 1) * 4 + k];
					if (raycastHit2.collider == null)
					{
						break;
					}
					if (Blocks(raycastHit2.collider))
					{
						num4 = Mathf.Max(num4, Vector3.Dot(raycastHit2.point - scheduled.Center, scheduled.Light));
					}
				}
			}
			if (num4 < 0f)
			{
				num++;
			}
			for (int l = 0; l < 24; l++)
			{
				float num5 = (float)(2 * l + 1 - 24) * radius / 24f;
				array[l * num2 + i] = (byte)((num5 >= num4) ? 255u : 0u);
			}
		}
		previous = ((valid && !discontinuity) ? texture : null);
		prior = shown;
		activeSlot = num3;
		double unscaledTimeAsDouble = Time.unscaledTimeAsDouble;
		blendTime = Math.Min(0.16, Math.Max(0.075, unscaledTimeAsDouble - changedAt));
		changedAt = unscaledTimeAsDouble;
		if (volumes[num3] != null && volumes[num3].width != width)
		{
			if ((object)previous == volumes[num3])
			{
				previous = null;
			}
			UnityEngine.Object.Destroy(volumes[num3]);
			volumes[num3] = null;
		}
		if (volumes[num3] == null)
		{
			volumes[num3] = new Texture3D(width, width, 24, TextureFormat.R8, mipChain: false)
			{
				name = "Character sunlight through scene geometry",
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
		}
		texture = volumes[num3];
		texture.SetPixelData(array, 0);
		texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
		shown = scheduled;
		valid = true;
		OpenFraction = (float)num / (float)num2;
	}

	internal void Write(Vector4[] data, Matrix4x4 toWorld, bool use)
	{
		data[28] = Vector4.zero;
		if (use && valid)
		{
			RaidPerfProfiler.AddSunConsumed();
			WriteGrid(data, 24, shown, toWorld);
			WriteGrid(data, 29, (previous != null) ? prior : shown, toWorld);
			data[27] = new Vector4(0f, 0f, 0f, 1f);
			data[28] = new Vector4(1f, Blend, 0f, 0f);
		}
	}

	private static void WriteGrid(Vector4[] data, int offset, Grid grid, Matrix4x4 toWorld)
	{
		Matrix4x4 identity = Matrix4x4.identity;
		float num = 0.5f / grid.Radius;
		for (int i = 0; i < 3; i++)
		{
			Vector3 lhs = i switch
			{
				1 => grid.Up,
				0 => grid.Right,
				_ => grid.Light,
			} * num;
			identity.SetRow(i, new Vector4(lhs.x, lhs.y, lhs.z, 0.5f - Vector3.Dot(lhs, grid.Center)));
		}
		Matrix4x4 matrix4x = identity * toWorld;
		for (int j = 0; j < 3; j++)
		{
			data[offset + j] = matrix4x.GetRow(j);
		}
	}

	public void Dispose()
	{
		CompletePendingDiscard();
		if (rays.IsCreated)
		{
			rays.Dispose();
		}
		if (hits.IsCreated)
		{
			hits.Dispose();
		}
		Texture3D[] array = volumes;
		foreach (Texture3D texture3D in array)
		{
			if (texture3D != null)
			{
				UnityEngine.Object.Destroy(texture3D);
			}
		}
	}
}
