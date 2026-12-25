using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeWatchPortrait : RawImage
{
	private static readonly Vector2[] Cut = BridgeWatchProfile.Portrait;

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Rect rect = base.rectTransform.rect;
		Color32 color = this.color;
		for (int i = 0; i < Cut.Length; i++)
		{
			Vector2 vector = Cut[i];
			vh.AddVert(uv0: new Vector2(0.5f + (vector.x - 51.5f) / 102f, 0.562f - (vector.y - 33f) / 102f), position: new Vector3(rect.xMin + vector.x, rect.yMax - vector.y, 0f), color: color);
			if (i > 1)
			{
				vh.AddTriangle(0, i - 1, i);
			}
		}
	}
}
