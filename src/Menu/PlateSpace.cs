using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class PlateSpace : MonoBehaviour
{
	private RectTransform bounds;

	private RectTransform canvas;

	internal void Size(float w, float h)
	{
		canvas = (RectTransform)base.transform;
		bounds = (RectTransform)canvas.parent;
		RectTransform rectTransform = canvas;
		RectTransform rectTransform2 = canvas;
		Vector2 vector = (canvas.pivot = new Vector2(0.5f, 0.5f));
		Vector2 anchorMin = (rectTransform2.anchorMax = vector);
		rectTransform.anchorMin = anchorMin;
		canvas.sizeDelta = new Vector2(w, h);
		canvas.anchoredPosition = Vector2.zero;
		OnRectTransformDimensionsChange();
	}

	private void OnRectTransformDimensionsChange()
	{
		if (!canvas || !bounds)
		{
			return;
		}
		Vector2 size = bounds.rect.size;
		if (!(size.x <= 0f) && !(size.y <= 0f))
		{
			Vector3 vector = new Vector3(size.x / canvas.sizeDelta.x, size.y / canvas.sizeDelta.y, 1f);
			if ((vector - canvas.localScale).sqrMagnitude > 1E-08f)
			{
				canvas.localScale = vector;
			}
		}
	}
}
