using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SpotCookies : IDisposable
{
	private const int Size = 256;

	private readonly Texture[] sources = new Texture[4];

	private readonly uint[] stamps = new uint[4];

	internal RenderTexture Atlas { get; private set; }

	internal bool Set(int slot, Light lamp)
	{
		Texture texture = ((lamp != null && lamp.type == LightType.Spot) ? lamp.cookie : null);
		if (texture == null || texture.dimension != TextureDimension.Tex2D || !SystemInfo.supports2DArrayTextures)
		{
			sources[slot] = null;
			return false;
		}
		if (Atlas == null)
		{
			Atlas = new RenderTexture(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
			{
				name = "Nearby projected light cookies",
				dimension = TextureDimension.Tex2DArray,
				volumeDepth = 4,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			if (!Atlas.Create())
			{
				UnityEngine.Object.Destroy(Atlas);
				Atlas = null;
				return false;
			}
		}
		if (texture == sources[slot] && texture.updateCount == stamps[slot])
		{
			return true;
		}
		RenderTexture temporary = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
		RenderTexture active = RenderTexture.active;
		try
		{
			Graphics.Blit(texture, temporary);
			Graphics.CopyTexture(temporary, 0, 0, Atlas, slot, 0);
		}
		finally
		{
			RenderTexture.active = active;
			RenderTexture.ReleaseTemporary(temporary);
		}
		sources[slot] = texture;
		stamps[slot] = texture.updateCount;
		return true;
	}

	public void Dispose()
	{
		if (Atlas != null)
		{
			Atlas.Release();
			UnityEngine.Object.Destroy(Atlas);
			Atlas = null;
		}
	}
}
