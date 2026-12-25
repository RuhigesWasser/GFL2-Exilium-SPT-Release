using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2VignetteGraphic : MaskableGraphic
{
	private Color topC;

	private Color midC;

	private Color botC;

	private float midSplit = 0.48f;

	internal void SetStops(Color top, Color mid, Color bottom, float split = 0.48f)
	{
		topC = top;
		midC = mid;
		botC = bottom;
		midSplit = Mathf.Clamp(split, 0.1f, 0.9f);
		raycastTarget = false;
		SetVerticesDirty();
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		float y = Mathf.Lerp(pixelAdjustedRect.yMin, pixelAdjustedRect.yMax, midSplit);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMin), botC, Vector2.zero);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMin), botC, Vector2.zero);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMin, y), midC, Vector2.zero);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMax, y), midC, Vector2.zero);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax), topC, Vector2.zero);
		vh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax), topC, Vector2.zero);
		vh.AddTriangle(0, 2, 3);
		vh.AddTriangle(0, 3, 1);
		vh.AddTriangle(2, 4, 5);
		vh.AddTriangle(2, 5, 3);
	}
}
