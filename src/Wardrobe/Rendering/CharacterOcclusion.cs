using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class CharacterOcclusion : IDisposable
{
	private readonly Material material;

	private readonly MaterialPropertyBlock input = new MaterialPropertyBlock();

	private readonly CommandBuffer commands = new CommandBuffer
	{
		name = "Character coverage in battlefield AO"
	};

	private static readonly int Map = Shader.PropertyToID("_HBAOTex");

	private static readonly int Scale = Shader.PropertyToID("_TargetScale");

	internal CharacterOcclusion(Shader shader)
	{
		material = new Material(shader);
	}

	internal bool Apply(Material effect, RenderTexture coverage, CommandBuffer queued)
	{
		RenderTexture renderTexture = Shader.GetGlobalTexture(Map) as RenderTexture;
		if (renderTexture == null || !renderTexture.IsCreated() || coverage == null || !coverage.IsCreated())
		{
			return false;
		}
		Vector4 vector = effect.GetVector(Scale);
		int num = ((vector.z > 0f && vector.z <= 1.001f) ? Mathf.Clamp(Mathf.RoundToInt((float)renderTexture.width * vector.z), 1, renderTexture.width) : renderTexture.width);
		int num2 = ((vector.w > 0f && vector.w <= 1.001f) ? Mathf.Clamp(Mathf.RoundToInt((float)renderTexture.height * vector.w), 1, renderTexture.height) : renderTexture.height);
		input.SetTexture("_MainTex", coverage);
		input.SetVector("_FinalTint", new Vector4(num, num2, 0f, 0f));
		CommandBuffer commandBuffer = queued ?? commands;
		if (queued == null)
		{
			commandBuffer.Clear();
		}
		commandBuffer.SetRenderTarget(renderTexture, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
		commandBuffer.SetViewport(new Rect(0f, 0f, num, num2));
		commandBuffer.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, input);
		if (queued != null)
		{
			return true;
		}
		RenderTexture active = RenderTexture.active;
		try
		{
			Graphics.ExecuteCommandBuffer(commands);
		}
		finally
		{
			RenderTexture.active = active;
		}
		return true;
	}

	public void Dispose()
	{
		commands.Release();
		UnityEngine.Object.Destroy(material);
	}
}
