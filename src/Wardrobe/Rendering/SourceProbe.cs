using System;

namespace Gfl2.Destroyer.Rendering;

[Serializable]
internal sealed class SourceProbe
{
	public int index;

	public float[] position;

	public float[] sh;

	public string cube;

	public float gain;
}
