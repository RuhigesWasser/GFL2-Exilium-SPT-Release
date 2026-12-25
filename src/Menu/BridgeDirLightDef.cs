using System;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeDirLightDef
{
	public float[] dir = new float[3] { 0.7714f, 0.6018f, 0.2067f };

	public float[] color = new float[3] { 0.9395f, 0.949f, 0.9486f };

	public float intensity = 1f;

	public float shadowMaskBoost = 0.55f;
}
