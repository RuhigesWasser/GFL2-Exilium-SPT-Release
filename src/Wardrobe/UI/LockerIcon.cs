using System;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class LockerIcon : MaskableGraphic
{
	internal LockerGlyph Shape;

	protected override void OnPopulateMesh(VertexHelper mesh)
	{
		mesh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		float unit = Mathf.Min(pixelAdjustedRect.width, pixelAdjustedRect.height) / 24f;
		Vector2 origin = pixelAdjustedRect.center + new Vector2(-12f * unit, 12f * unit);
		Action<float, float, float, float> action = delegate(float x, float y, float ex, float ey)
		{
			Vector2 vector = origin + new Vector2(x, 0f - y) * unit;
			Vector2 vector2 = origin + new Vector2(ex, 0f - ey) * unit;
			Vector2 vector3 = vector2 - vector;
			if (!(vector3.sqrMagnitude < 1E-05f))
			{
				vector3.Normalize();
				Vector2 vector4 = new Vector2(0f - vector3.y, vector3.x) * (unit * 0.92f);
				int currentVertCount = mesh.currentVertCount;
				mesh.AddVert(vector - vector4, color, Vector2.zero);
				mesh.AddVert(vector + vector4, color, Vector2.zero);
				mesh.AddVert(vector2 + vector4, color, Vector2.zero);
				mesh.AddVert(vector2 - vector4, color, Vector2.zero);
				mesh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
				mesh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
			}
		};
		switch (Shape)
		{
		case LockerGlyph.Hanger:
			action(9f, 7f, 10f, 5f);
			action(10f, 5f, 13f, 5f);
			action(13f, 5f, 15f, 7f);
			action(15f, 7f, 15f, 9f);
			action(15f, 9f, 12f, 11f);
			action(12f, 11f, 12f, 12f);
			action(12f, 12f, 22f, 18f);
			action(22f, 18f, 21f, 20f);
			action(21f, 20f, 3f, 20f);
			action(3f, 20f, 2f, 18f);
			action(2f, 18f, 12f, 12f);
			break;
		case LockerGlyph.Search:
		{
			for (int num = 0; num < 20; num++)
			{
				float f = (float)num * MathF.PI / 10f;
				float f2 = (float)(num + 1) * MathF.PI / 10f;
				action(10f + 5.8f * Mathf.Cos(f), 10f + 5.8f * Mathf.Sin(f), 10f + 5.8f * Mathf.Cos(f2), 10f + 5.8f * Mathf.Sin(f2));
			}
			action(14.3f, 14.3f, 20.5f, 20.5f);
			break;
		}
		case LockerGlyph.Clear:
			action(6f, 6f, 18f, 18f);
			action(18f, 6f, 6f, 18f);
			break;
		case LockerGlyph.Check:
			action(4f, 12.5f, 9.5f, 18f);
			action(9.5f, 18f, 20.5f, 6.5f);
			break;
		case LockerGlyph.Sound:
			action(3f, 9f, 7f, 9f);
			action(7f, 9f, 12f, 5f);
			action(12f, 5f, 12f, 19f);
			action(12f, 19f, 7f, 15f);
			action(7f, 15f, 3f, 15f);
			action(3f, 15f, 3f, 9f);
			action(15.5f, 8.5f, 18f, 11f);
			action(18f, 11f, 18f, 13f);
			action(18f, 13f, 15.5f, 15.5f);
			action(18.5f, 5.5f, 21.5f, 10f);
			action(21.5f, 10f, 21.5f, 14f);
			action(21.5f, 14f, 18.5f, 18.5f);
			break;
		case LockerGlyph.Folder:
			action(3f, 6f, 9f, 6f);
			action(9f, 6f, 12f, 9f);
			action(12f, 9f, 21f, 9f);
			action(21f, 9f, 21f, 19f);
			action(21f, 19f, 3f, 19f);
			action(3f, 19f, 3f, 6f);
			break;
		case LockerGlyph.Arrow:
			action(9f, 5f, 16f, 12f);
			action(16f, 12f, 9f, 19f);
			break;
		case LockerGlyph.Back:
			action(15f, 5f, 8f, 12f);
			action(8f, 12f, 15f, 19f);
			action(8.5f, 12f, 19.5f, 12f);
			break;
		case LockerGlyph.Plus:
			action(12f, 5f, 12f, 19f);
			action(5f, 12f, 19f, 12f);
			break;
		case LockerGlyph.Reset:
			action(4f, 5f, 4f, 11f);
			action(4f, 11f, 10f, 11f);
			action(4f, 11f, 9f, 6f);
			action(9f, 6f, 16f, 6f);
			action(16f, 6f, 20f, 10f);
			action(20f, 10f, 20f, 15f);
			action(20f, 15f, 16f, 19f);
			action(16f, 19f, 8f, 19f);
			break;
		case LockerGlyph.Stop:
			action(6f, 6f, 18f, 6f);
			action(18f, 6f, 18f, 18f);
			action(18f, 18f, 6f, 18f);
			action(6f, 18f, 6f, 6f);
			break;
		case LockerGlyph.Play:
			action(7f, 5f, 19f, 12f);
			action(19f, 12f, 7f, 19f);
			action(7f, 19f, 7f, 5f);
			break;
		case LockerGlyph.Sync:
			action(6f, 9f, 10f, 5f);
			action(10f, 5f, 17f, 5f);
			action(17f, 5f, 20f, 9f);
			action(18f, 15f, 14f, 19f);
			action(14f, 19f, 7f, 19f);
			action(7f, 19f, 4f, 15f);
			break;
		case LockerGlyph.Shield:
			action(12f, 3.5f, 19.5f, 6.5f);
			action(19.5f, 6.5f, 18.5f, 14.5f);
			action(18.5f, 14.5f, 12f, 20.5f);
			action(12f, 20.5f, 5.5f, 14.5f);
			action(5.5f, 14.5f, 4.5f, 6.5f);
			action(4.5f, 6.5f, 12f, 3.5f);
			break;
		case LockerGlyph.Spark:
			action(12f, 3f, 14.5f, 9.5f);
			action(14.5f, 9.5f, 21f, 12f);
			action(21f, 12f, 14.5f, 14.5f);
			action(14.5f, 14.5f, 12f, 21f);
			action(12f, 21f, 9.5f, 14.5f);
			action(9.5f, 14.5f, 3f, 12f);
			action(3f, 12f, 9.5f, 9.5f);
			action(9.5f, 9.5f, 12f, 3f);
			break;
		}
	}
}
