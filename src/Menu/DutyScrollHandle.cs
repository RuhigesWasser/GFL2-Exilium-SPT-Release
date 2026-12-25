using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class DutyScrollHandle : MonoBehaviour, IPointerDownHandler, IEventSystemHandler, IDragHandler, IScrollHandler
{
	private ScrollRect _owner;

	internal void Initialize(ScrollRect owner)
	{
		_owner = owner;
	}

	public void OnPointerDown(PointerEventData e)
	{
		OnDrag(e);
	}

	public void OnScroll(PointerEventData e)
	{
		if ((bool)_owner)
		{
			_owner.OnScroll(e);
		}
	}

	public void OnDrag(PointerEventData e)
	{
		if (!_owner || !_owner.content || !_owner.viewport)
		{
			return;
		}
		RectTransform rectTransform = (RectTransform)base.transform;
		if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out var localPoint))
		{
			float height = _owner.viewport.rect.height;
			if (!(_owner.content.rect.height <= height))
			{
				float num = Mathf.Clamp(height * height / _owner.content.rect.height, 54f, height);
				_owner.StopMovement();
				_owner.verticalNormalizedPosition = Mathf.InverseLerp(rectTransform.rect.yMin + 0.5f * num, rectTransform.rect.yMax - 0.5f * num, localPoint.y);
			}
		}
	}
}
