using System;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2CloudHoloRingsGraphic : MaskableGraphic
{
	internal Vector2 FocusPointNormalized = new Vector2(0.8f, 0.84f);

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (!(pixelAdjustedRect.width < 16f) && !(pixelAdjustedRect.height < 16f))
		{
			Vector2 c = new Vector2(Mathf.Lerp(pixelAdjustedRect.xMin, pixelAdjustedRect.xMax, FocusPointNormalized.x), Mathf.Lerp(pixelAdjustedRect.yMax, pixelAdjustedRect.yMin, FocusPointNormalized.y));
			AddCircleRing(vh, c, 150f, 1f, new Color(0.22f, 0.74f, 0.97f, 0.055f), 48, dashed: false);
			AddCircleRing(vh, c, 220f, 1.1f, new Color(0.22f, 0.74f, 0.97f, 0.075f), 64, dashed: true);
			AddCircleRing(vh, c, 305f, 1f, new Color(0.96f, 0.25f, 0.37f, 0.065f), 72, dashed: false);
			float y = Mathf.Lerp(pixelAdjustedRect.yMax, pixelAdjustedRect.yMin, 0.925f);
			AddLine(vh, new Vector2(pixelAdjustedRect.xMin + 64f, y), new Vector2(pixelAdjustedRect.xMax - 36f, y), 1f, new Color(0.58f, 0.64f, 0.72f, 0.07f));
		}
	}

	private static void AddCircleRing(VertexHelper vh, Vector2 c, float radius, float thickness, Color col, int segs, bool dashed)
	{
		for (int i = 0; i < segs; i++)
		{
			if (!dashed || i % 2 != 1)
			{
				float f = (float)i / (float)segs * MathF.PI * 2f;
				float f2 = (float)(i + 1) / (float)segs * MathF.PI * 2f;
				Vector2 a = c + new Vector2(Mathf.Cos(f), Mathf.Sin(f)) * radius;
				Vector2 b = c + new Vector2(Mathf.Cos(f2), Mathf.Sin(f2)) * radius;
				AddLine(vh, a, b, thickness, col);
			}
		}
	}

	private static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float w, Color col)
	{
		Vector2 vector = b - a;
		float magnitude = vector.magnitude;
		if (!(magnitude < 0.01f))
		{
			vector /= magnitude;
			Vector2 vector2 = new Vector2(0f - vector.y, vector.x) * (w * 0.5f);
			int currentVertCount = vh.currentVertCount;
			vh.AddVert(a - vector2, col, Vector2.zero);
			vh.AddVert(a + vector2, col, Vector2.zero);
			vh.AddVert(b + vector2, col, Vector2.zero);
			vh.AddVert(b - vector2, col, Vector2.zero);
			vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
			vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
		}
	}
}
