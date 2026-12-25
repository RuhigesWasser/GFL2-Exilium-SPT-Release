using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2HexSwitchGraphic : MaskableGraphic
{
	private Color fillCol = Color.clear;

	private Color strokeCol = Color.clear;

	private float strokeWidth = 1.5f;

	internal void SetVisual(Color fill, Color stroke, float width = 1.5f)
	{
		fillCol = fill;
		strokeCol = stroke;
		strokeWidth = width;
		SetVerticesDirty();
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (pixelAdjustedRect.width < 8f || pixelAdjustedRect.height < 8f)
		{
			return;
		}
		float num = pixelAdjustedRect.width / 364.5f;
		float num2 = pixelAdjustedRect.height / 37.5f;
		Vector2[] array = new Vector2[6]
		{
			new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax),
			new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax),
			new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMin),
			new Vector2(pixelAdjustedRect.xMin + 19.5f * num, pixelAdjustedRect.yMin),
			new Vector2(pixelAdjustedRect.xMin + 19.5f * num, pixelAdjustedRect.yMax - 30f * num2),
			new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax - 24f * num2)
		};
		if (fillCol.a > 0.004f)
		{
			Color color = fillCol * this.color;
			Vector2 center = pixelAdjustedRect.center;
			vh.AddVert(center, color, Vector2.zero);
			for (int i = 0; i < array.Length; i++)
			{
				vh.AddVert(array[i], color, Vector2.zero);
			}
			for (int j = 0; j < array.Length; j++)
			{
				vh.AddTriangle(0, 1 + j, 1 + (j + 1) % array.Length);
			}
		}
		if (strokeWidth > 0.1f && strokeCol.a > 0.004f)
		{
			Color c = strokeCol * this.color;
			for (int k = 0; k < array.Length; k++)
			{
				AddPolyEdge(vh, array[k], array[(k + 1) % array.Length], strokeWidth, c);
			}
		}
	}

	private static void AddPolyEdge(VertexHelper vh, Vector2 a, Vector2 b, float w, Color c)
	{
		Vector2 vector = b - a;
		float magnitude = vector.magnitude;
		if (!(magnitude < 0.01f))
		{
			vector /= magnitude;
			Vector2 vector2 = new Vector2(0f - vector.y, vector.x) * (w * 0.5f);
			int currentVertCount = vh.currentVertCount;
			vh.AddVert(a - vector2, c, Vector2.zero);
			vh.AddVert(a + vector2, c, Vector2.zero);
			vh.AddVert(b + vector2, c, Vector2.zero);
			vh.AddVert(b - vector2, c, Vector2.zero);
			vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
			vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
		}
	}
}
