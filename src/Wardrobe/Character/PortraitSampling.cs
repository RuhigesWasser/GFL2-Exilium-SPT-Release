using UnityEngine;

namespace Gfl2.Destroyer;

internal static class PortraitSampling
{
	internal const int Automatic = 2160;

	internal static Vector2Int Size(float width, float height, float uvWidth, float uvHeight, int configured, int hardwareEdge, int memoryMiB, bool multi)
	{
		float num = width / Mathf.Clamp(Mathf.Abs(uvWidth), 0.0625f, 1f);
		float num2 = height / Mathf.Clamp(Mathf.Abs(uvHeight), 0.0625f, 1f);
		float num3;
		int a;
		if (PerformanceProfile.Initialized)
		{
			a = ((configured == 2160) ? PerformanceProfile.PortraitAutoEdge : configured);
			num3 = PerformanceProfile.PortraitArea;
			if (multi)
			{
				num3 = Mathf.Min(num3, PerformanceProfile.PortraitMultiArea);
			}
		}
		else
		{
			bool flag = memoryMiB >= 15000;
			bool flag2 = memoryMiB >= 11264;
			a = ((configured != 2160) ? configured : (flag ? 4096 : (flag2 ? 2560 : 1920)));
			num3 = (flag ? 8294400f : (flag2 ? 3686400f : 2073600f));
			if (multi)
			{
				num3 = Mathf.Min(num3, flag ? 3686400f : (flag2 ? 2304000f : 1474560f));
			}
		}
		a = Mathf.Min(a, (hardwareEdge > 0) ? hardwareEdge : 4096);
		float b = Mathf.Min((float)a / Mathf.Max(num, num2), Mathf.Sqrt(num3 / (num * num2)));
		float num4 = Mathf.Min(2f, b);
		int x = Mathf.Max(1, Mathf.RoundToInt(num * num4));
		int y = Mathf.Max(1, Mathf.RoundToInt(num2 * num4));
		return new Vector2Int(x, y);
	}
}
