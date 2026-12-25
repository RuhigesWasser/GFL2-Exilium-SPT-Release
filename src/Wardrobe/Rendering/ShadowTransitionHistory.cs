using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class ShadowTransitionHistory : IDisposable
{
	private readonly Material material;

	private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();

	private readonly RenderTexture[] history = new RenderTexture[2];

	private readonly RenderTexture[] observations = new RenderTexture[2];

	private readonly RenderTargetIdentifier[] targets = new RenderTargetIdentifier[2];

	private static readonly int Motion = Shader.PropertyToID("_DstEdgeMotion");

	private static readonly int CameraMotion = Shader.PropertyToID("_CameraMotionVectorsTexture");

	private Camera camera;

	private int frame = -1;

	private int write;

	private Vector2 head;

	private Vector2 body;

	private Vector3 cameraPosition;

	private Vector3 light;

	private Vector3 anchor;

	private Quaternion rotation;

	private float fov;

	private double recordedAt;

	private RenderTexture lastResult;

	internal ShadowTransitionHistory(Shader shader)
	{
		material = new Material(shader);
	}

	private static Vector2 Uv(Camera cam, Vector3 p)
	{
		Vector3 vector = cam.WorldToViewportPoint(p);
		return new Vector2(vector.x, 1f - vector.y);
	}

	internal RenderTexture Record(CommandBuffer cb, Camera cam, RenderTexture input, SubjectEnvironment state)
	{
		int width = input.width;
		int height = input.height;
		double unscaledTimeAsDouble = Time.unscaledTimeAsDouble;
		if (camera == cam && frame == Time.frameCount && lastResult != null)
		{
			return lastResult;
		}
		Vector3 position = cam.transform.position;
		Quaternion a = cam.transform.rotation;
		Vector3 shadowCenter = state.Anchor.ShadowCenter;
		Vector2 vector = Uv(cam, state.Anchor.LightHead.position);
		Vector2 vector2 = Uv(cam, shadowCenter);
		Vector3 vector3 = new Vector3(state.MainColor.r, state.MainColor.g, state.MainColor.b);
		bool flag = camera != cam || frame != Time.frameCount - 1 || history[0] == null || history[0].width != width || history[0].height != height || (position - cameraPosition).sqrMagnitude > 1f || Quaternion.Angle(a, rotation) > 18f || Mathf.Abs(cam.fieldOfView - fov) > 2f || (shadowCenter - anchor).sqrMagnitude > 0.4f || (vector3 - light).magnitude > 0.25f + light.magnitude * 0.4f || unscaledTimeAsDouble - recordedAt > 0.16;
		if (history[0] == null || history[0].width != width || history[0].height != height)
		{
			ClearTargets();
			for (int i = 0; i < 2; i++)
			{
				history[i] = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
				{
					name = "Character shadow edges " + i,
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp
				};
				history[i].Create();
				observations[i] = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
				{
					name = "Character raw lighting history " + i,
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp
				};
				observations[i].Create();
			}
		}
		write = 1 - write;
		Vector2 a2 = vector - head;
		Vector2 a3 = vector2 - body;
		properties.SetTexture("_MainTex", input);
		properties.SetTexture("_Specularmap", history[1 - write]);
		properties.SetVector("_FinalTint", new Vector4(a2.x, a2.y, vector2.y, vector.y));
		properties.SetFloat("_SpecularIntensity", a3.x);
		properties.SetFloat("_CorneaParallax", a3.y);
		float num = (float)(unscaledTimeAsDouble - recordedAt);
		float value = Mathf.Max(Vector2.Scale(a2, new Vector2(width, height)).magnitude, Vector2.Scale(a3, new Vector2(width, height)).magnitude);
		float a4 = Mathf.Clamp(Mathf.Exp((0f - num) / 0.045f), 0f, 0.8f);
		float num2 = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 3f, value));
		a4 = Mathf.Max(a4, 0.3f * num2 * Mathf.Clamp01((0.16f - num) / 0.05f));
		properties.SetFloat("_SpecularParallax", flag ? 0f : a4);
		RenderTexture renderTexture = (((cam.depthTextureMode & DepthTextureMode.MotionVectors) != DepthTextureMode.None) ? (Shader.GetGlobalTexture(CameraMotion) as RenderTexture) : null);
		bool flag2 = renderTexture != null && renderTexture.IsCreated() && renderTexture.width == width && renderTexture.height == height;
		properties.SetFloat("_ShadowIntensity", flag2 ? 1 : 0);
		if (flag2)
		{
			properties.SetTexture(Motion, renderTexture);
		}
		properties.SetTexture("_DstEdgeSamples", observations[1 - write]);
		cb.SetGlobalTexture("_DstEdgeDepth", BuiltinRenderTextureType.ResolvedDepth);
		targets[0] = history[write];
		targets[1] = observations[write];
		cb.SetRenderTarget(targets, BuiltinRenderTextureType.None);
		cb.SetViewport(new Rect(0f, 0f, width, height));
		cb.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, properties);
		camera = cam;
		frame = Time.frameCount;
		recordedAt = unscaledTimeAsDouble;
		head = vector;
		body = vector2;
		anchor = shadowCenter;
		light = vector3;
		rotation = a;
		cameraPosition = position;
		fov = cam.fieldOfView;
		return lastResult = history[write];
	}

	private void ClearTargets()
	{
		for (int i = 0; i < history.Length; i++)
		{
			if (history[i] != null)
			{
				history[i].Release();
				UnityEngine.Object.Destroy(history[i]);
				history[i] = null;
			}
		}
		for (int j = 0; j < observations.Length; j++)
		{
			if (observations[j] != null)
			{
				observations[j].Release();
				UnityEngine.Object.Destroy(observations[j]);
				observations[j] = null;
			}
		}
		lastResult = null;
	}

	public void Dispose()
	{
		ClearTargets();
		UnityEngine.Object.Destroy(material);
	}
}
