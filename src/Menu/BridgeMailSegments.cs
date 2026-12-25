using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeMailSegments : RawImage
{
	private string symbols = string.Empty;

	internal string Value => symbols;

	internal void SetCount(int n)
	{
		string text = ((n <= 0) ? string.Empty : ((n > 999) ? "999+" : n.ToString(CultureInfo.InvariantCulture)));
		if (!(symbols == text))
		{
			symbols = text;
			SetVerticesDirty();
		}
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		if (symbols.Length != 0)
		{
			Rect rect = base.rectTransform.rect;
			float num = 22.5f;
			float num2 = 27.4f;
			float num3 = 18.2f;
			float num4 = Mathf.Min(1f, rect.width / (num + num3 * (float)(symbols.Length - 1)));
			num *= num4;
			num2 *= num4;
			num3 *= num4;
			float num5 = rect.center.x - 0.5f * (num + num3 * (float)(symbols.Length - 1));
			float num6 = rect.center.y - num2 * 0.5f;
			int num7 = 0;
			while (num7 < symbols.Length)
			{
				int num8 = ((symbols[num7] == '+') ? 10 : (symbols[num7] - 48));
				float x = ((float)num8 + 0.021f) / 11f;
				float x2 = ((float)num8 + 0.979f) / 11f;
				int currentVertCount = vh.currentVertCount;
				vh.AddVert(new Vector3(num5, num6), color, new Vector2(x, 0f));
				vh.AddVert(new Vector3(num5, num6 + num2), color, new Vector2(x, 1f));
				vh.AddVert(new Vector3(num5 + num, num6 + num2), color, new Vector2(x2, 1f));
				vh.AddVert(new Vector3(num5 + num, num6), color, new Vector2(x2, 0f));
				vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
				vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
				num7++;
				num5 += num3;
			}
		}
	}
}
