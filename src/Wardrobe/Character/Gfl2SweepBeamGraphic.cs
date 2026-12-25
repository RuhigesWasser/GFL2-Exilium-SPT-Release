using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2SweepBeamGraphic : MaskableGraphic
{
	private Color coreCol = new Color(0.2f, 0.85f, 0.62f, 0.55f);

	private Color edgeCol = new Color(0.96f, 0.68f, 0.2f, 0f);

	internal void SetBeamColors(Color center, Color outer)
	{
		coreCol = center;
		edgeCol = outer;
		raycastTarget = false;
		SetVerticesDirty();
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (!(pixelAdjustedRect.width < 2f) && !(pixelAdjustedRect.height < 4f))
		{
			float y = pixelAdjustedRect.center.y;
			Color color = coreCol * this.color;
			Color color2 = new Color(edgeCol.r, edgeCol.g, edgeCol.b, 0f);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMin), color2, Vector2.zero);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMin), color2, Vector2.zero);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMin, y), color, Vector2.zero);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMax, y), color, Vector2.zero);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax), color2, Vector2.zero);
			vh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax), color2, Vector2.zero);
			vh.AddTriangle(0, 2, 3);
			vh.AddTriangle(0, 3, 1);
			vh.AddTriangle(2, 4, 5);
			vh.AddTriangle(2, 5, 3);
		}
	}
}
