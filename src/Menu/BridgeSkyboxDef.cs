using System;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeSkyboxDef
{
	public string texFile;

	public float exposure = 1f;

	public float rotation = 266f;

	public float[] tint = new float[4] { 0.9002f, 0.9098f, 0.8431f, 1f };

	public float[] fogColor = new float[4] { 1f, 0.9978f, 0.8868f, 0.94f };

	public float fogMinAngle = -0.22f;

	public float fogMaxAngle = 0.36f;
}
