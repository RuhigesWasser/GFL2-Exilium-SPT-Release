using System;

namespace Gfl2.Destroyer;

[Serializable]
public sealed class EchelonBanterLine
{
	public string speakerSlug = "";

	public string trigger = "OnMutter";

	public string customTriggerKey = "";

	public string exactClip = "";

	public float delayAfterPrev = 1.85f;
}
