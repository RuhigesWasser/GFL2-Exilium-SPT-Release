using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class MarketLegend : MonoBehaviour, ICanvasRaycastFilter, IPointerEnterHandler, IEventSystemHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
	internal OpticalButton Surface;

	internal TextMeshProUGUI Text;

	internal Button Owner;

	internal Color Cold;

	public bool IsRaycastLocationValid(Vector2 p, Camera ui)
	{
		if (!Surface)
		{
			return false;
		}
		BridgeSheet sheet = Surface.Sheet;
		if (sheet == null || !sheet.Ready)
		{
			return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)base.transform, p, ui);
		}
		if (!sheet.Intersect(p, out var design))
		{
			return false;
		}
		RectTransform rectTransform = (RectTransform)base.transform;
		return new Rect(rectTransform.anchoredPosition.x, 0f - rectTransform.anchoredPosition.y, rectTransform.rect.width, rectTransform.rect.height).Contains(design);
	}

	public void OnPointerEnter(PointerEventData e)
	{
		if ((bool)Owner && Owner.IsInteractable())
		{
			Text.color = new Color(1f, 0.81f, 0.48f);
		}
	}

	public void OnPointerExit(PointerEventData e)
	{
		if ((bool)Text)
		{
			Text.color = Cold;
		}
	}

	public void OnPointerDown(PointerEventData e)
	{
		if ((bool)Owner && Owner.IsInteractable())
		{
			Surface.OnPointerDown(e);
		}
	}

	public void OnPointerUp(PointerEventData e)
	{
		if ((bool)Surface)
		{
			Surface.OnPointerUp(e);
		}
	}

	private void OnDisable()
	{
		if ((bool)Text)
		{
			Text.color = Cold;
		}
	}
}
