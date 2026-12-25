using UnityEngine;
using UnityEngine.EventSystems;

namespace Gfl2.ElmoAudio;

internal sealed class RecordScroll : MonoBehaviour, IScrollHandler, IEventSystemHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
	internal RecordPanel owner;

	public void OnScroll(PointerEventData e)
	{
		owner.Wheel(e.scrollDelta.y);
	}

	public void OnBeginDrag(PointerEventData e)
	{
		owner.Drag(0, e.position.y);
	}

	public void OnDrag(PointerEventData e)
	{
		owner.Drag(1, e.position.y);
	}

	public void OnEndDrag(PointerEventData e)
	{
		owner.Drag(2, e.position.y);
	}
}
