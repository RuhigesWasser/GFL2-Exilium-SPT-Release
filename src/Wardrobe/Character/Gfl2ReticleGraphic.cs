using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2ReticleGraphic : MaskableGraphic
{
	internal float ArmLength = 7f;

	internal float Thickness = 1.5f;

	internal float Inset = 1.5f;

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (!(pixelAdjustedRect.width < 8f) && !(pixelAdjustedRect.height < 8f))
		{
			float num = Mathf.Min(ArmLength, pixelAdjustedRect.width * 0.32f, pixelAdjustedRect.height * 0.32f);
			float num2 = pixelAdjustedRect.xMin + Inset;
			float num3 = pixelAdjustedRect.xMax - Inset;
			float num4 = pixelAdjustedRect.yMin + Inset;
			float num5 = pixelAdjustedRect.yMax - Inset;
			AddBar(vh, num2, num5 - num, num2 + Thickness, num5, color);
			AddBar(vh, num2, num5 - Thickness, num2 + num, num5, color);
			AddBar(vh, num3 - Thickness, num5 - num, num3, num5, color);
			AddBar(vh, num3 - num, num5 - Thickness, num3, num5, color);
			AddBar(vh, num2, num4, num2 + Thickness, num4 + num, color);
			AddBar(vh, num2, num4, num2 + num, num4 + Thickness, color);
			AddBar(vh, num3 - Thickness, num4, num3, num4 + num, color);
			AddBar(vh, num3 - num, num4, num3, num4 + Thickness, color);
		}
	}

	private static void AddBar(VertexHelper vh, float xMin, float yMin, float xMax, float yMax, Color c)
	{
		int currentVertCount = vh.currentVertCount;
		vh.AddVert(new Vector2(xMin, yMin), c, Vector2.zero);
		vh.AddVert(new Vector2(xMin, yMax), c, Vector2.zero);
		vh.AddVert(new Vector2(xMax, yMax), c, Vector2.zero);
		vh.AddVert(new Vector2(xMax, yMin), c, Vector2.zero);
		vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
		vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
	}
}
