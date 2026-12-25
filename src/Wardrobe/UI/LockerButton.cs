using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class LockerButton : Button
{
	internal void SyncTint()
	{
		DoStateTransition(base.currentSelectionState, instant: true);
	}
}
