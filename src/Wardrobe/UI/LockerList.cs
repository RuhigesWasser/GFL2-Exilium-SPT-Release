using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class LockerList
{
	internal readonly ScrollRect Scroll;

	internal readonly RectTransform Content;

	private readonly RectTransform viewport;

	private readonly GameObject rail;

	internal float Height => viewport.rect.height;

	internal LockerList(RectTransform parent, string name, float x, float y, float width, float height)
	{
		RectTransform rectTransform = LockerDraw.Box(parent, name, x, y, width, height);
		rectTransform.gameObject.AddComponent<Image>().color = Color.clear;
		Scroll = rectTransform.gameObject.AddComponent<ScrollRect>();
		viewport = LockerDraw.Box(rectTransform, "Viewport", 0f, 0f, width - 8f, height);
		viewport.gameObject.AddComponent<RectMask2D>();
		Content = LockerDraw.Box(viewport, "Content", 0f, 0f, width - 8f, height);
		Scroll.viewport = viewport;
		Scroll.content = Content;
		Scroll.horizontal = false;
		Scroll.movementType = ScrollRect.MovementType.Clamped;
		Scroll.scrollSensitivity = 48f;
		Image image = LockerDraw.Image(rectTransform, "Scroll track", width - 6f, 0f, 6f, height, LockerDraw.Deep, raycast: true);
		rail = image.gameObject;
		Scrollbar scrollbar = image.gameObject.AddComponent<Scrollbar>();
		RectTransform rectTransform2 = LockerDraw.Box(image.rectTransform, "Thumb area", 0f, 0f, 6f, height);
		LockerDraw.Stretch(rectTransform2);
		Image image2 = LockerDraw.Image(rectTransform2, "Scroll thumb", 0f, 0f, 4f, height, LockerDraw.BorderBright, raycast: true);
		LockerDraw.Stretch(image2.rectTransform);
		image2.rectTransform.offsetMin = new Vector2(1f, 0f);
		image2.rectTransform.offsetMax = new Vector2(-1f, 0f);
		scrollbar.handleRect = rectTransform2;
		scrollbar.targetGraphic = image2;
		scrollbar.direction = Scrollbar.Direction.BottomToTop;
		Scroll.verticalScrollbar = scrollbar;
	}

	internal void SetHeight(float height)
	{
		Content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(Height, height));
		rail.SetActive(height > Height + 1f);
		if (height <= Height)
		{
			Top();
		}
	}

	internal void Top()
	{
		Scroll.StopMovement();
		Content.anchoredPosition = Vector2.zero;
		Scroll.verticalNormalizedPosition = 1f;
	}
}
