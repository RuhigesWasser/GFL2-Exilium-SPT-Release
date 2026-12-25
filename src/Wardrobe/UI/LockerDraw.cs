using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal static class LockerDraw
{
	internal static readonly Color Deep = C(11, 13, 18);

	internal static readonly Color Back = C(17, 20, 27);

	internal static readonly Color Panel = C(24, 28, 37);

	internal static readonly Color Row = C(30, 35, 46);

	internal static readonly Color Raised = C(38, 44, 58);

	internal static readonly Color Line = C(44, 50, 65);

	internal static readonly Color Border = C(58, 66, 84);

	internal static readonly Color BorderBright = C(82, 93, 118);

	internal static readonly Color Black = C(8, 10, 14);

	internal static readonly Color Ink = C(242, 245, 250);

	internal static readonly Color Muted = C(158, 168, 186);

	internal static readonly Color Dim = C(104, 114, 134);

	internal static readonly Color Accent = C(242, 108, 29);

	internal static readonly Color AccentBright = C(byte.MaxValue, 138, 61);

	internal static readonly Color On = C(64, 36, 23);

	internal static readonly Color Gold = C(238, 184, 75);

	internal static readonly Color GoldBg = C(56, 44, 22);

	internal static readonly Color Covenant = C(245, 110, 138);

	internal static readonly Color CovenantBg = C(58, 28, 39);

	internal static readonly Color Green = C(56, 214, 168);

	internal static readonly Color GreenBg = C(20, 50, 44);

	internal static readonly Color Cyan = C(64, 196, 232);

	internal static readonly Color CyanBg = C(20, 46, 60);

	internal static readonly Color Red = C(235, 82, 82);

	internal static readonly Color RedOn = C(62, 24, 28);

	internal static readonly Color RedInk = C(252, 178, 178);

	internal static Color C(byte r, byte g, byte b, byte a = byte.MaxValue)
	{
		return new Color32(r, g, b, a);
	}

	internal static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
	{
		RectTransform component = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
		component.SetParent(parent, worldPositionStays: false);
		Vector2 vector = (component.pivot = new Vector2(0f, 1f));
		Vector2 anchorMin = (component.anchorMax = vector);
		component.anchorMin = anchorMin;
		component.anchoredPosition = new Vector2(x, 0f - y);
		component.sizeDelta = new Vector2(Mathf.Max(0f, w), Mathf.Max(0f, h));
		return component;
	}

	internal static void Stretch(RectTransform box)
	{
		box.anchorMin = Vector2.zero;
		box.anchorMax = Vector2.one;
		Vector2 offsetMin = (box.offsetMax = Vector2.zero);
		box.offsetMin = offsetMin;
	}

	internal static Image Image(Transform parent, string name, float x, float y, float w, float h, Color color, bool raycast = false)
	{
		Image image = Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
		image.color = color;
		image.raycastTarget = raycast;
		return image;
	}

	internal static Gfl2ChamferGraphic Chamfer(Transform parent, string name, float x, float y, float w, float h, Color top, Color bottom, Color border, float trCut = 8f, float blCut = 6f, float stroke = 1f, Color? tickColor = null, bool raycast = false)
	{
		Gfl2ChamferGraphic gfl2ChamferGraphic = Box(parent, name, x, y, w, h).gameObject.AddComponent<Gfl2ChamferGraphic>();
		gfl2ChamferGraphic.Configure(top, bottom, border, trCut, blCut, stroke, tickColor, raycast);
		return gfl2ChamferGraphic;
	}

	internal static LockerIcon Icon(Transform parent, LockerGlyph glyph, float x, float y, float size, Color color)
	{
		LockerIcon lockerIcon = Box(parent, glyph.ToString(), x, y, size, size).gameObject.AddComponent<LockerIcon>();
		lockerIcon.Shape = glyph;
		lockerIcon.color = color;
		lockerIcon.raycastTarget = false;
		return lockerIcon;
	}

	internal static Button Button(RectTransform r, Color normal, bool selected = false)
	{
		Graphic graphic = r.GetComponent<Graphic>();
		if (graphic == null)
		{
			Image image = r.gameObject.AddComponent<Image>();
			image.color = Color.white;
			graphic = image;
		}
		graphic.raycastTarget = true;
		LockerButton lockerButton = r.gameObject.AddComponent<LockerButton>();
		lockerButton.targetGraphic = graphic;
		if (graphic is Gfl2ChamferGraphic)
		{
			StyleChamfer(lockerButton, selected);
		}
		else
		{
			Style(lockerButton, normal, selected);
		}
		return lockerButton;
	}

	internal static void StyleChamfer(Button button, bool selected)
	{
		ColorBlock colors = button.colors;
		colors.normalColor = Color.white;
		colors.highlightedColor = (selected ? new Color(1.12f, 1.08f, 1.05f, 1f) : new Color(1.22f, 1.24f, 1.28f, 1f));
		colors.selectedColor = Color.white;
		colors.pressedColor = new Color(0.82f, 0.82f, 0.85f, 1f);
		colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.75f);
		colors.colorMultiplier = 1f;
		colors.fadeDuration = 0.08f;
		button.colors = colors;
		LockerButton lockerButton = button as LockerButton;
		if (lockerButton != null)
		{
			lockerButton.SyncTint();
		}
	}

	internal static void Style(Button button, Color normal, bool selected = false)
	{
		ColorBlock colors = button.colors;
		colors.normalColor = normal;
		colors.highlightedColor = Color.Lerp(normal, selected ? AccentBright : Ink, 0.18f);
		colors.selectedColor = Color.Lerp(normal, selected ? Accent : Muted, 0.1f);
		colors.pressedColor = Color.Lerp(normal, Black, 0.34f);
		colors.disabledColor = normal;
		colors.fadeDuration = 0.08f;
		button.colors = colors;
		LockerButton lockerButton = button as LockerButton;
		if (lockerButton != null)
		{
			lockerButton.SyncTint();
		}
	}

	internal static void Clear(RectTransform root)
	{
		if (!(root == null))
		{
			for (int num = root.childCount - 1; num >= 0; num--)
			{
				GameObject gameObject = root.GetChild(num).gameObject;
				gameObject.SetActive(value: false);
				Object.Destroy(gameObject);
			}
		}
	}
}
