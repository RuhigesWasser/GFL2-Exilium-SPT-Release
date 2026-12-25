using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class LockerFinish : MaskableGraphic
{
	private Color high;

	private Color low;

	private bool hatch;

	internal void Set(Color light, Color shadow, bool marking)
	{
		high = light;
		low = shadow;
		hatch = marking;
		raycastTarget = false;
		SetVerticesDirty();
	}

	protected override void OnPopulateMesh(VertexHelper mesh)
	{
		mesh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		mesh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMin), low, Vector2.zero);
		mesh.AddVert(new Vector2(pixelAdjustedRect.xMin, pixelAdjustedRect.yMax), high, Vector2.zero);
		mesh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMax), Color.Lerp(high, low, 0.52f), Vector2.zero);
		mesh.AddVert(new Vector2(pixelAdjustedRect.xMax, pixelAdjustedRect.yMin), low, Vector2.zero);
		mesh.AddTriangle(0, 1, 2);
		mesh.AddTriangle(0, 2, 3);
		if (hatch && !(pixelAdjustedRect.width < 60f) && !(pixelAdjustedRect.height < 22f))
		{
			Color color = new Color(0.95f, 0.45f, 0.12f, 0.08f);
			float num = Mathf.Min(30f, pixelAdjustedRect.height * 0.28f);
			for (int i = 0; i < 6; i++)
			{
				float num2 = pixelAdjustedRect.xMin + 4f + (float)(i * 7);
				int currentVertCount = mesh.currentVertCount;
				mesh.AddVert(new Vector2(num2, pixelAdjustedRect.yMin), color, Vector2.zero);
				mesh.AddVert(new Vector2(num2 + num, pixelAdjustedRect.yMin + num), color, Vector2.zero);
				mesh.AddVert(new Vector2(num2 + num + 1.6f, pixelAdjustedRect.yMin + num), color, Vector2.zero);
				mesh.AddVert(new Vector2(num2 + 1.6f, pixelAdjustedRect.yMin), color, Vector2.zero);
				mesh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
				mesh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
			}
		}
	}
}
