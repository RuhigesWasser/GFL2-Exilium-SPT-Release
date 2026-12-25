using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SourceShadowAtlas : IDisposable
{
	private sealed class Capture
	{
		internal RenderTexture Depth;

		internal RenderTexture NativeImage;

		internal Light NativeLight;

		internal CommandBuffer NativeCopy;

		internal readonly MaterialPropertyBlock NativeArguments = new MaterialPropertyBlock();

		internal Matrix4x4 View;

		internal Matrix4x4 Projection;

		internal Matrix4x4 WorldToShadow;

		internal Vector3 Position;

		internal Vector3 Direction;

		internal Quaternion Rotation;

		internal float Radius;

		internal float Near;

		internal float Far;

		internal float Fov;

		internal double Expires;

		internal int Mask;

		internal int Frame = -1;

		internal readonly MaterialPropertyBlock Copy = new MaterialPropertyBlock();
	}

	internal static int DirMaxSize = 2048;

	internal static int SpotSize = 1024;

	internal static bool AllowNear2x = true;

	private readonly Capture sun = new Capture();

	private readonly Capture[] spots = new Capture[4]
	{
		new Capture(),
		new Capture(),
		new Capture(),
		new Capture()
	};

	private readonly Light[] owners = new Light[4];

	private readonly bool[] used = new bool[4];

	private readonly Matrix4x4[] spotMatrices = new Matrix4x4[4];

	private Camera camera;

	private Camera host;

	private readonly Shader replacement = Shader.Find("Hidden/Internal-DepthNormalsTexture");

	private readonly Material copy;

	private readonly Mesh triangle;

	private RenderTexture directional;

	private RenderTexture atlas;

	private bool useSun;

	private SourceShadowAtlas worldSource;

	private Matrix4x4 toWorld = Matrix4x4.identity;

	private int spotCount;

	private Action<CommandBuffer, Vector3, int> drawActor;

	private Action<bool> excludeActor;

	internal bool HasSun
	{
		get
		{
			if (useSun && sun.Depth != null)
			{
				return sun.Depth.IsCreated();
			}
			return false;
		}
	}

	internal Matrix4x4 WorldToSun
	{
		get
		{
			if (worldSource != null)
			{
				return worldSource.sun.WorldToShadow * toWorld;
			}
			return sun.WorldToShadow;
		}
	}

	internal RenderTexture Sun => directional;

	internal RenderTexture LocalMap => atlas;

	internal bool Available
	{
		get
		{
			if (replacement != null)
			{
				return SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap);
			}
			return false;
		}
	}

	internal SourceShadowAtlas(Shader depthCopy, Mesh triangle)
	{
		copy = new Material(depthCopy);
		this.triangle = triangle;
	}

	internal void Begin(Camera observer, Action<CommandBuffer, Vector3, int> draw, Action<bool> exclude)
	{
		worldSource = null;
		toWorld = Matrix4x4.identity;
		host = observer;
		drawActor = draw;
		excludeActor = exclude;
		Array.Clear(used, 0, used.Length);
		spotCount = 0;
		useSun = false;
		if (!(camera != null) && Available)
		{
			GameObject gameObject = new GameObject("Destroyer map shadow capture")
			{
				hideFlags = HideFlags.HideAndDontSave
			};
			camera = gameObject.AddComponent<Camera>();
			camera.enabled = false;
			camera.cameraType = CameraType.Reflection;
			camera.renderingPath = RenderingPath.Forward;
			camera.clearFlags = CameraClearFlags.Depth;
			camera.allowHDR = false;
			camera.allowMSAA = false;
			camera.depthTextureMode = DepthTextureMode.None;
			camera.useOcclusionCulling = false;
			camera.aspect = 1f;
		}
	}

	internal void BeginPreview(Camera observer, SourceShadowAtlas from, Matrix4x4 worldFromPreview, Action<CommandBuffer, Vector3, int> draw)
	{
		worldSource = from;
		toWorld = worldFromPreview;
		host = observer;
		drawActor = draw;
		useSun = from?.HasSun ?? false;
		Array.Clear(used, 0, used.Length);
		spotCount = 0;
		if (useSun)
		{
			DepthTarget(ref directional, from.sun.Depth.width, comparison: true, "Destroyer preview directional comparison");
		}
	}

	private static RenderTexture DepthTarget(ref RenderTexture value, int size, bool comparison, string name)
	{
		if (value != null && value.width == size && value.IsCreated())
		{
			return value;
		}
		Free(ref value);
		RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(size, size, RenderTextureFormat.Shadowmap, 24);
		renderTextureDescriptor.shadowSamplingMode = ((!comparison) ? ShadowSamplingMode.RawDepth : ShadowSamplingMode.CompareDepths);
		renderTextureDescriptor.msaaSamples = 1;
		RenderTextureDescriptor desc = renderTextureDescriptor;
		value = new RenderTexture(desc)
		{
			name = name,
			filterMode = (comparison ? FilterMode.Bilinear : FilterMode.Point),
			wrapMode = TextureWrapMode.Clamp
		};
		if (!value.Create())
		{
			throw new InvalidOperationException("Could not allocate " + name);
		}
		return value;
	}

	private void Render(Capture c, int size)
	{
		RenderTexture active = RenderTexture.active;
		RenderTexture renderTexture = DepthTarget(ref c.Depth, size, comparison: false, "Destroyer cached map depth");
		try
		{
			camera.targetTexture = renderTexture;
			camera.ResetProjectionMatrix();
			c.View = camera.worldToCameraMatrix;
			c.Projection = camera.projectionMatrix;
			Matrix4x4 identity = Matrix4x4.identity;
			identity.m00 = 0.5f;
			identity.m03 = 0.5f;
			identity.m11 = (SystemInfo.graphicsUVStartsAtTop ? (-0.5f) : 0.5f);
			identity.m13 = 0.5f;
			c.WorldToShadow = identity * GL.GetGPUProjectionMatrix(c.Projection, renderIntoTexture: true) * c.View;
			excludeActor(obj: true);
			camera.RenderWithShader(replacement, "RenderType");
			c.Copy.SetTexture("_MainTex", renderTexture, RenderTextureSubElement.Depth);
			c.Frame = Time.frameCount;
			c.Mask = camera.cullingMask;
			c.Expires = Time.unscaledTimeAsDouble + 0.1;
		}
		finally
		{
			excludeActor(obj: false);
			camera.targetTexture = null;
			RenderTexture.active = active;
		}
	}

	private void NativeSpot(Capture c, Light lamp, int size, bool updateMatrix)
	{
		RenderTexture renderTexture = DepthTarget(ref c.Depth, size, comparison: false, "Character host spotlight depth");
		bool flag = c.NativeLight != lamp || c.NativeCopy == null || c.NativeImage == null || !c.NativeImage.IsCreated() || c.NativeImage.width != size || c.NativeImage.height != size;
		if (flag)
		{
			ReleaseNative(c);
			c.NativeLight = lamp;
			c.NativeImage = new RenderTexture(size, size, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
			{
				name = "Character native spotlight input",
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp
			};
			if (!c.NativeImage.Create())
			{
				throw new InvalidOperationException("Could not allocate native spotlight input");
			}
			RenderTexture active = RenderTexture.active;
			try
			{
				RenderTexture.active = c.NativeImage;
				GL.Clear(clearDepth: false, clearColor: true, SystemInfo.usesReversedZBuffer ? Color.black : Color.white);
			}
			finally
			{
				RenderTexture.active = active;
			}
			c.NativeCopy = new CommandBuffer
			{
				name = "Character native spotlight snapshot"
			};
			c.NativeArguments.SetTexture("_MainTex", c.NativeImage);
			c.NativeCopy.SetShadowSamplingMode(BuiltinRenderTextureType.CurrentActive, ShadowSamplingMode.RawDepth);
			c.NativeCopy.Blit(BuiltinRenderTextureType.CurrentActive, c.NativeImage);
			c.NativeCopy.SetRenderTarget(renderTexture);
			c.NativeCopy.SetViewport(new Rect(0f, 0f, size, size));
			c.NativeCopy.DrawMesh(triangle, Matrix4x4.identity, copy, 0, 0, c.NativeArguments);
			lamp.AddCommandBuffer(LightEvent.AfterShadowMap, c.NativeCopy);
			CommandBuffer commandBuffer = new CommandBuffer
			{
				name = "Initialize spotlight snapshot"
			};
			try
			{
				commandBuffer.SetRenderTarget(renderTexture);
				commandBuffer.SetViewport(new Rect(0f, 0f, size, size));
				commandBuffer.DrawMesh(triangle, Matrix4x4.identity, copy, 0, 0, c.NativeArguments);
				Graphics.ExecuteCommandBuffer(commandBuffer);
			}
			finally
			{
				commandBuffer.Release();
				RenderTexture.active = active;
			}
		}
		if (flag || updateMatrix)
		{
			c.Copy.SetTexture("_MainTex", renderTexture, RenderTextureSubElement.Depth);
			RenderTexture targetTexture = camera.targetTexture;
			try
			{
				camera.targetTexture = renderTexture;
				camera.ResetProjectionMatrix();
				c.View = camera.worldToCameraMatrix;
				c.Projection = camera.projectionMatrix;
				Matrix4x4 identity = Matrix4x4.identity;
				identity.m00 = 0.5f;
				identity.m03 = 0.5f;
				identity.m11 = (SystemInfo.graphicsUVStartsAtTop ? (-0.5f) : 0.5f);
				identity.m13 = 0.5f;
				c.WorldToShadow = identity * GL.GetGPUProjectionMatrix(c.Projection, renderIntoTexture: true) * c.View;
			}
			finally
			{
				camera.targetTexture = targetTexture;
			}
		}
		c.Frame = Time.frameCount;
		c.Mask = lamp.cullingMask;
		c.Expires = double.PositiveInfinity;
	}

	private static void ReleaseNative(Capture c)
	{
		if (c.NativeLight != null && c.NativeCopy != null)
		{
			c.NativeLight.RemoveCommandBuffer(LightEvent.AfterShadowMap, c.NativeCopy);
		}
		if (c.NativeCopy != null)
		{
			c.NativeCopy.Release();
		}
		c.NativeCopy = null;
		c.NativeLight = null;
		Free(ref c.NativeImage);
	}

	private int ComparisonSize(Vector3 center, float radius, int size)
	{
		if (!AllowNear2x)
		{
			return size;
		}
		float num = Mathf.Max(0.25f, Vector3.Dot(center - host.transform.position, host.transform.forward));
		float b = (host.orthographic ? (2f * host.orthographicSize / (float)Mathf.Max(1, host.pixelHeight)) : (2f * num * Mathf.Tan(0.5f * host.fieldOfView * (MathF.PI / 180f)) / (float)Mathf.Max(1, host.pixelHeight)));
		float num2 = 2f * radius / (float)size / Mathf.Max(0.0001f, b);
		if (!((directional != null && directional.width > size) ? (num2 > 1.4f) : (num2 > 2.2f)))
		{
			return size;
		}
		return Mathf.Min(SystemInfo.maxTextureSize, Mathf.Min(size * 2, 4096));
	}

	internal void CaptureSun(Vector3 center, float radius, Vector3 dir, int mask)
	{
		useSun = true;
		float num = Mathf.Max(15f, Mathf.Min(QualitySettings.shadowDistance, 100f));
		int max = Mathf.Clamp(DirMaxSize, 512, 2048);
		int num2 = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(radius * 4096f / 15f)), 512, max);
		int size = ComparisonSize(center, radius, num2);
		DepthTarget(ref directional, size, comparison: true, "Destroyer directional comparison");
		if (sun.Frame < 0 || !sun.Depth.IsCreated() || sun.Depth.width != num2 || sun.Mask != mask || !(Mathf.Abs(sun.Radius - radius) < 0.001f) || !(Mathf.Abs(sun.Far - num) < 0.01f) || !(Time.unscaledTimeAsDouble < sun.Expires) || !((center - sun.Position).sqrMagnitude < 0.0256f) || !(Vector3.Dot(dir, sun.Direction) > 0.99996f))
		{
			camera.cullingMask = mask;
			camera.orthographic = true;
			camera.orthographicSize = radius;
			camera.nearClipPlane = 0.05f;
			camera.farClipPlane = num + 2f * radius;
			Vector3 vector = ((sun.Frame >= 0) ? (sun.Rotation * Vector3.up) : Vector3.up);
			if (Vector3.Cross(vector, dir).sqrMagnitude < 0.0001f)
			{
				vector = ((Mathf.Abs(dir.z) < 0.9f) ? Vector3.forward : Vector3.right);
			}
			Quaternion quaternion = Quaternion.LookRotation(-dir, vector);
			Vector3 vector2 = quaternion * Vector3.right;
			Vector3 vector3 = quaternion * Vector3.up;
			float num3 = 2f * radius / (float)num2;
			float num4 = Vector3.Dot(center, vector2);
			float num5 = Vector3.Dot(center, vector3);
			Vector3 vector4 = center + vector2 * (Mathf.Round(num4 / num3) * num3 - num4) + vector3 * (Mathf.Round(num5 / num3) * num3 - num5);
			camera.transform.SetPositionAndRotation(vector4 + dir * (num + radius), quaternion);
			sun.Position = center;
			sun.Rotation = quaternion;
			sun.Direction = dir;
			sun.Radius = radius;
			sun.Far = num;
			Render(sun, num2);
		}
	}

	internal int Spot(Light l, bool exact)
	{
		if (!Available || l == null || !l.isActiveAndEnabled || l.type != LightType.Spot || l.shadows == LightShadows.None || l.shadowStrength <= 0f || QualitySettings.shadows == ShadowQuality.Disable)
		{
			return -1;
		}
		if (worldSource != null)
		{
			int num = Array.IndexOf(worldSource.owners, l);
			if (num < 0 || !worldSource.used[num] || worldSource.spots[num].Depth == null)
			{
				return -1;
			}
			if (!used[num])
			{
				used[num] = true;
				spotCount++;
				spotMatrices[num] = worldSource.spotMatrices[num] * toWorld;
			}
			int num2 = ((worldSource.atlas != null) ? (worldSource.atlas.width / 2) : Mathf.Clamp(SpotSize, 256, 1024));
			DepthTarget(ref atlas, num2 * 2, comparison: true, "Destroyer preview spotlight comparison");
			return num;
		}
		int num3 = Array.IndexOf(owners, l);
		if (num3 >= 0 && used[num3])
		{
			return num3;
		}
		if (num3 < 0)
		{
			for (int i = 0; i < 4; i++)
			{
				if (!used[i] && (num3 < 0 || spots[i].Frame < spots[num3].Frame))
				{
					num3 = i;
				}
			}
			if (num3 < 0)
			{
				return -1;
			}
			ReleaseNative(spots[num3]);
			owners[num3] = l;
			spots[num3].Frame = -1;
		}
		int num4 = Mathf.Clamp(SpotSize, 256, 1024);
		Capture capture = spots[num3];
		used[num3] = true;
		spotCount++;
		DepthTarget(ref atlas, num4 * 2, comparison: true, "Destroyer four-light comparison");
		float num5 = Mathf.Max(0.01f, l.shadowNearPlane);
		float num6 = Mathf.Max(num5 + 0.01f, l.range);
		Transform transform = l.transform;
		Vector3 position = transform.position;
		Quaternion rotation = transform.rotation;
		float spotAngle = l.spotAngle;
		bool flag = capture.Frame < 0 || ((!exact) ? ((position - capture.Position).sqrMagnitude > 0.0001f || Quaternion.Angle(rotation, capture.Rotation) > 0.05f || Mathf.Abs(spotAngle - capture.Fov) > 0.01f || Mathf.Abs(num5 - capture.Near) > 0.001f || Mathf.Abs(num6 - capture.Far) > 0.01f) : (!position.Equals(capture.Position) || !rotation.Equals(capture.Rotation) || spotAngle != capture.Fov || num5 != capture.Near || num6 != capture.Far));
		if (flag)
		{
			capture.Near = num5;
			capture.Far = num6;
			capture.Fov = spotAngle;
			capture.Position = position;
			capture.Rotation = rotation;
			capture.Direction = -transform.forward;
			camera.cullingMask = l.cullingMask;
			camera.orthographic = false;
			camera.fieldOfView = capture.Fov;
			camera.nearClipPlane = num5;
			camera.farClipPlane = num6;
			camera.transform.SetPositionAndRotation(capture.Position, capture.Rotation);
		}
		NativeSpot(capture, l, num4, flag);
		Matrix4x4 identity = Matrix4x4.identity;
		identity.m00 = (identity.m11 = 0.5f);
		identity.m03 = (float)(num3 & 1) * 0.5f;
		identity.m13 = (float)(num3 >> 1) * 0.5f;
		spotMatrices[num3] = identity * capture.WorldToShadow;
		return num3;
	}

	internal bool ProbeMap(bool main, Light l, out RenderTexture depth, out Matrix4x4 matrix)
	{
		depth = null;
		matrix = Matrix4x4.identity;
		if (main)
		{
			if (!HasSun)
			{
				return false;
			}
			depth = sun.Depth;
			matrix = sun.WorldToShadow;
			return true;
		}
		if (l == null)
		{
			return false;
		}
		int num = Array.IndexOf(owners, l);
		if (num < 0 || !used[num])
		{
			return false;
		}
		depth = spots[num].Depth;
		matrix = spots[num].WorldToShadow;
		return depth != null;
	}

	internal Matrix4x4 MatrixFor(int i)
	{
		return spotMatrices[i];
	}

	private void Compose(CommandBuffer cb, Capture c, Rect viewport, int slot, bool worldDepth = false)
	{
		cb.SetViewport(viewport);
		cb.DrawMesh(triangle, Matrix4x4.identity, copy, 0, 0, c.Copy);
		if (c.NativeLight == null)
		{
			cb.SetViewProjectionMatrices(c.View * toWorld, c.Projection);
			drawActor(cb, (worldSource == null) ? c.Direction : toWorld.inverse.MultiplyVector(c.Direction).normalized, slot);
		}
		if (worldDepth && worldSource == null && (bool)DestroyerAppearance.Instance)
		{
			cb.SetViewProjectionMatrices(c.View, c.Projection);
			DestroyerAppearance.Instance.RecordWorldCosmeticDepth(cb, host, c.Mask);
		}
	}

	internal void Assemble(CommandBuffer cb, bool worldDepth)
	{
		if (!useSun && spotCount == 0)
		{
			return;
		}
		if (useSun)
		{
			cb.SetRenderTarget(directional);
			cb.ClearRenderTarget(clearDepth: true, clearColor: false, Color.clear);
			Compose(cb, (worldSource == null) ? sun : worldSource.sun, new Rect(0f, 0f, directional.width, directional.height), 0, worldDepth);
		}
		if (spotCount > 0)
		{
			int num = atlas.width / 2;
			cb.SetRenderTarget(atlas);
			cb.ClearRenderTarget(clearDepth: true, clearColor: false, Color.clear);
			for (int i = 0; i < 4; i++)
			{
				if (used[i])
				{
					Compose(cb, (worldSource == null) ? spots[i] : worldSource.spots[i], new Rect((i & 1) * num, (i >> 1) * num, num, num), i + 1, worldDepth);
				}
			}
		}
		cb.SetViewProjectionMatrices(host.worldToCameraMatrix, host.projectionMatrix);
	}

	private static void Free(ref RenderTexture t)
	{
		if (t != null)
		{
			t.Release();
			UnityEngine.Object.Destroy(t);
			t = null;
		}
	}

	public void Dispose()
	{
		if (camera != null)
		{
			UnityEngine.Object.Destroy(camera.gameObject);
		}
		UnityEngine.Object.Destroy(copy);
		Free(ref directional);
		Free(ref atlas);
		Free(ref sun.Depth);
		Capture[] array = spots;
		foreach (Capture obj in array)
		{
			ReleaseNative(obj);
			Free(ref obj.Depth);
		}
	}
}
