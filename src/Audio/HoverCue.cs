using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.ElmoAudio;

internal sealed class HoverCue : MonoBehaviour, IPointerEnterHandler, IEventSystemHandler
{
	internal AudioLinks Links;

	internal Button Owner;

	public void OnPointerEnter(PointerEventData eventData)
	{
		if (Links != null && (bool)Owner && Owner.IsInteractable())
		{
			Links.Hover();
		}
	}
}
