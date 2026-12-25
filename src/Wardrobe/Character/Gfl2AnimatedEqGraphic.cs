using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal sealed class Gfl2AnimatedEqGraphic : MaskableGraphic
{
	internal bool Playing;

	internal float BarWidth = 2.6f;

	internal float Gap = 2.2f;

	private void Update()
	{
		if (Playing)
		{
			SetVerticesDirty();
		}
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect pixelAdjustedRect = GetPixelAdjustedRect();
		if (!(pixelAdjustedRect.width < 4f) && !(pixelAdjustedRect.height < 4f))
		{
			float unscaledTime = Time.unscaledTime;
			float[] array = ((!Playing) ? new float[3] { 0.35f, 0.72f, 0.48f } : new float[3]
			{
				0.28f + 0.7f * Mathf.Abs(Mathf.Sin(unscaledTime * 7.8f + 0.2f)),
				0.34f + 0.66f * Mathf.Abs(Mathf.Sin(unscaledTime * 9.6f + 1.4f)),
				0.24f + 0.72f * Mathf.Abs(Mathf.Sin(unscaledTime * 6.9f + 2.7f))
			});
			float num = BarWidth * 3f + Gap * 2f;
			float num2 = pixelAdjustedRect.center.x - num * 0.5f;
			for (int i = 0; i < 3; i++)
			{
				float num3 = Mathf.Max(2f, pixelAdjustedRect.height * Mathf.Clamp01(array[i]));
				float num4 = num2 + (float)i * (BarWidth + Gap);
				float x = num4 + BarWidth;
				float yMin = pixelAdjustedRect.yMin;
				float y = pixelAdjustedRect.yMin + num3;
				int currentVertCount = vh.currentVertCount;
				vh.AddVert(new Vector2(num4, yMin), color, Vector2.zero);
				vh.AddVert(new Vector2(num4, y), color, Vector2.zero);
				vh.AddVert(new Vector2(x, y), color, Vector2.zero);
				vh.AddVert(new Vector2(x, yMin), color, Vector2.zero);
				vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
				vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
			}
		}
	}
}
