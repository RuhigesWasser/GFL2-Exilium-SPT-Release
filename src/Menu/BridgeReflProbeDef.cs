using System;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeReflProbeDef
{
	public string name;

	public float[] pos = new float[3] { -21.74f, 1.72f, -0.27f };

	public float[] boxSize = new float[3] { 77.658f, 10f, 30.469f };

	public float[] boxOffset = new float[3] { -0.802f, 0f, 1.13f };

	public bool boxProjection;

	public int importance = 1;

	public float intensity = 0.66f;

	public string cubemapFile;
}
