using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2StripeGraphic : MaskableGraphic
{
	internal float Pitch = 11f;

	internal float BarWidth = 3.2f;

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (pixelAdjustedRect.width < 4f || pixelAdjustedRect.height < 4f)
		{
			return;
		}
		float height = pixelAdjustedRect.height;
		for (float num = pixelAdjustedRect.xMin - height; num < pixelAdjustedRect.xMax + height; num += Pitch)
		{
			float num2 = Mathf.Clamp(num, pixelAdjustedRect.xMin, pixelAdjustedRect.xMax);
			if (!(Mathf.Clamp(num + height, pixelAdjustedRect.xMin, pixelAdjustedRect.xMax) - num2 < 0.5f) || !(Mathf.Abs(num - num2) > 0.5f))
			{
				Vector2 vector = new Vector2(num, pixelAdjustedRect.yMin);
				Vector2 vector2 = new Vector2(num + height, pixelAdjustedRect.yMax);
				Vector2 vector3 = new Vector2(num + height + BarWidth, pixelAdjustedRect.yMax);
				Vector2 vector4 = new Vector2(num + BarWidth, pixelAdjustedRect.yMin);
				if (!(vector3.x < pixelAdjustedRect.xMin) && !(vector.x > pixelAdjustedRect.xMax))
				{
					int currentVertCount = vh.currentVertCount;
					vh.AddVert(vector, color, Vector2.zero);
					vh.AddVert(vector2, color, Vector2.zero);
					vh.AddVert(vector3, color, Vector2.zero);
					vh.AddVert(vector4, color, Vector2.zero);
					vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
					vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
				}
			}
		}
	}
}
