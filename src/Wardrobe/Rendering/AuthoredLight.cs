using System;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class AuthoredLight
{
	public float[] dir;

	public float[] color;

	public float key;

	public float shadowStrength;

	public bool characterOnly;

	public int sampleCount;

	public SourceProbe[] samples;
}
