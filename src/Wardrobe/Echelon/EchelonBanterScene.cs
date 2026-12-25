using System;

namespace Gfl2.Destroyer;

[Serializable]
public sealed class EchelonBanterScene
{
	public string id = "";

	public string occasion = "peace";

	public string[] requiredDolls;

	public float weight = 1f;

	public EchelonBanterLine[] lines;
}
