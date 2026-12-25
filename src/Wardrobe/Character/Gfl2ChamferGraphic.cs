using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2ChamferGraphic : MaskableGraphic
{
	private Color topCol = LockerDraw.Panel;

	private Color botCol = LockerDraw.Back;

	private Color borderCol = LockerDraw.Border;

	private Color cornerTickCol = Color.clear;

	private float cutTR = 8f;

	private float cutBL = 6f;

	private float borderWidth = 1f;

	internal void Configure(Color top, Color bottom, Color border, float trCut = 8f, float blCut = 6f, float stroke = 1f, Color? tickColor = null, bool raycast = false)
	{
		topCol = top;
		botCol = bottom;
		borderCol = border;
		cutTR = Mathf.Max(0f, trCut);
		cutBL = Mathf.Max(0f, blCut);
		borderWidth = Mathf.Max(0f, stroke);
		cornerTickCol = tickColor ?? Color.clear;
		raycastTarget = raycast;
		color = Color.white;
		SetVerticesDirty();
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (pixelAdjustedRect.width < 2f || pixelAdjustedRect.height < 2f)
		{
			return;
		}
		float b = Mathf.Min(pixelAdjustedRect.width * 0.35f, pixelAdjustedRect.height * 0.45f);
		float num = Mathf.Min(cutTR, b);
		float num2 = Mathf.Min(cutBL, b);
		Vector2[] array = new Vector2[6];
		int num3 = 0;
		array[num3++] = new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax);
		if (num > 0.5f)
		{
			array[num3++] = new Vector2(pixelAdjustedRect.xMax - num, pixelAdjustedRect.yMax);
			array[num3++] = new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax - num);
		}
		else
		{
			array[num3++] = new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax);
		}
		array[num3++] = new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMin);
		if (num2 > 0.5f)
		{
			array[num3++] = new Vector2(pixelAdjustedRect.xMin + num2, pixelAdjustedRect.yMin);
			array[num3++] = new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMin + num2);
		}
		else
		{
			array[num3++] = new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMin);
		}
		Color color = this.color;
		Vector2 center = pixelAdjustedRect.center;
		Color color2 = Color.Lerp(botCol, topCol, 0.5f) * color;
		vh.AddVert(center, color2, Vector2.zero);
		for (int i = 0; i < num3; i++)
		{
			float t = Mathf.InverseLerp(pixelAdjustedRect.yMin, pixelAdjustedRect.yMax, array[i].y);
			Color color3 = Color.Lerp(botCol, topCol, t) * color;
			vh.AddVert(array[i], color3, Vector2.zero);
		}
		for (int j = 0; j < num3; j++)
		{
			int idx = 1 + j;
			int idx2 = 1 + (j + 1) % num3;
			vh.AddTriangle(0, idx, idx2);
		}
		if (borderWidth > 0.1f && borderCol.a > 0.01f)
		{
			Color c = new Color(borderCol.r, borderCol.g, borderCol.b, borderCol.a * color.a);
			for (int k = 0; k < num3; k++)
			{
				AddSegment(vh, array[k], array[(k + 1) % num3], borderWidth, c);
			}
		}
		if (cornerTickCol.a > 0.02f && pixelAdjustedRect.width >= 40f && pixelAdjustedRect.height >= 26f)
		{
			Color c2 = new Color(cornerTickCol.r, cornerTickCol.g, cornerTickCol.b, cornerTickCol.a * color.a);
			float num4 = Mathf.Min(10f, pixelAdjustedRect.width * 0.18f, pixelAdjustedRect.height * 0.28f);
			AddSegment(vh, new Vector2(pixelAdjustedRect.xMin + 1f, pixelAdjustedRect.yMax - 1f), new Vector2(pixelAdjustedRect.xMin + 1f + num4, pixelAdjustedRect.yMax - 1f), 2f, c2);
			AddSegment(vh, new Vector2(pixelAdjustedRect.xMin + 1f, pixelAdjustedRect.yMax - 1f), new Vector2(pixelAdjustedRect.xMin + 1f, pixelAdjustedRect.yMax - 1f - num4), 2f, c2);
			AddSegment(vh, new Vector2(pixelAdjustedRect.xMax - 1f, pixelAdjustedRect.yMin + 1f), new Vector2(pixelAdjustedRect.xMax - 1f - num4, pixelAdjustedRect.yMin + 1f), 2f, c2);
			AddSegment(vh, new Vector2(pixelAdjustedRect.xMax - 1f, pixelAdjustedRect.yMin + 1f), new Vector2(pixelAdjustedRect.xMax - 1f, pixelAdjustedRect.yMin + 1f + num4), 2f, c2);
		}
	}

	private static void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color c)
	{
		Vector2 vector = b - a;
		float magnitude = vector.magnitude;
		if (!(magnitude < 0.01f))
		{
			vector /= magnitude;
			Vector2 vector2 = new Vector2(0f - vector.y, vector.x) * (thickness * 0.5f);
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
