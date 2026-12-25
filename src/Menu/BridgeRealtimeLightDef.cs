using System;

namespace Gfl2.MainMenu;

[Serializable]
internal sealed class BridgeRealtimeLightDef
{
	public string name;

	public string type = "point";

	public float[] pos;

	public float[] fwd;

	public float[] color;

	public float intensity = 1f;

	public float range = 8f;

	public float outerAngle = 90f;

	public float innerAngle = 45f;
}
