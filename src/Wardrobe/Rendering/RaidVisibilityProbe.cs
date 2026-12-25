using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class RaidVisibilityProbe : IDisposable
{
	private readonly Material material;

	private readonly CommandBuffer cmd = new CommandBuffer
	{
		name = "Remember battlefield light visibility"
	};

	private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

	private readonly float[] strength = new float[5];

	private readonly int[] ids = new int[4];

	private RenderTexture target;

	private SubjectEnvironment subject;

	private bool pending;

	private bool disposed;

	private bool mainMeasured;

	private double next;

	internal RaidVisibilityProbe(Shader shader)
	{
		material = new Material(shader);
	}

	internal void Request(SubjectEnvironment state, SourceShadowAtlas atlas, double now)
	{
		if (pending || now < next || !SystemInfo.supportsAsyncGPUReadback || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))
		{
			return;
		}
		next = now + 0.75;
		mainMeasured = atlas.HasSun;
		if (!mainMeasured)
		{
			bool flag = false;
			for (int i = 0; i < 4; i++)
			{
				if (atlas.ProbeMap(main: false, state.LocalLights[i].Source, out var _, out var _))
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				return;
			}
		}
		if (target == null)
		{
			target = new RenderTexture(15, 1, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
			{
				name = "Battlefield probe comparisons"
			};
			target.Create();
		}
		cmd.Clear();
		cmd.SetRenderTarget(target);
		cmd.ClearRenderTarget(clearDepth: false, clearColor: true, Color.white);
		subject = state;
		for (int j = 0; j < 5; j++)
		{
			Light light = ((j == 0) ? null : state.LocalLights[j - 1].Source);
			strength[j] = ((j == 0) ? state.ShadowStrength : ((light != null) ? light.shadowStrength : 0f));
			if (j > 0)
			{
				ids[j - 1] = ((light != null) ? light.GetInstanceID() : 0);
			}
			if (!atlas.ProbeMap(j == 0, light, out var depth2, out var matrix2))
			{
				continue;
			}
			block.SetTexture("_MainTex", depth2, RenderTextureSubElement.Depth);
			for (int k = 0; k < 3; k++)
			{
				Vector3 vector = Vector3.Lerp(state.Anchor.LightHead.position, state.Anchor.ShadowCenter, (float)k * 0.5f);
				Vector4 vector2 = matrix2 * new Vector4(vector.x, vector.y, vector.z, 1f);
				if (!(vector2.w <= 1E-05f))
				{
					block.SetVector("_FinalTint", new Vector4(vector2.x / vector2.w, vector2.y / vector2.w, vector2.z / vector2.w, SystemInfo.usesReversedZBuffer ? 1 : (-1)));
					cmd.SetViewport(new Rect(j * 3 + k, 0f, 1f, 1f));
					cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, block);
				}
			}
		}
		RenderTexture active = RenderTexture.active;
		try
		{
			Graphics.ExecuteCommandBuffer(cmd);
		}
		finally
		{
			RenderTexture.active = active;
		}
		pending = true;
		AsyncGPUReadback.Request(target, 0, Collect);
	}

	private void Collect(AsyncGPUReadbackRequest result)
	{
		pending = false;
		if (disposed || result.hasError || subject == null || subject.References == 0)
		{
			return;
		}
		NativeArray<float> data = result.GetData<float>();
		if (data.Length != 15)
		{
			return;
		}
		for (int i = 0; i < 5; i++)
		{
			float num = 1f - strength[i] * (1f - Mathf.Clamp01((2f * data[i * 3] + data[i * 3 + 1] + data[i * 3 + 2]) * 0.25f));
			if (i == 0)
			{
				subject.ReplayVisibility = (mainMeasured ? num : subject.DirectVisibility);
				subject.ReplayReadAt = Time.unscaledTimeAsDouble;
			}
			else
			{
				subject.ReplayLightIds[i - 1] = ids[i - 1];
				subject.ReplayLocalVisibility[i - 1] = num;
			}
		}
	}

	public void Dispose()
	{
		disposed = true;
		cmd.Release();
		UnityEngine.Object.Destroy(material);
		if (target != null)
		{
			target.Release();
			UnityEngine.Object.Destroy(target);
		}
	}
}
