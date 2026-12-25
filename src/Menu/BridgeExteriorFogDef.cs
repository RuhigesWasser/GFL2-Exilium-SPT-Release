using System;
using System.Collections.Generic;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeExteriorFogDef
{
	public float amount = 0.52f;

	public float[] colorSrgb = new float[3] { 0.76f, 0.85f, 0.84f };

	public float interiorDepthAmount = 0.18f;

	public List<string> materialNames = new List<string>();
}
