using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeReceiver
{
	internal readonly Vector3[] Corners = new Vector3[4];

	internal float Focus;

	internal float Touch;

	internal Vector3 Spot;
}
