using UnityEngine;

namespace Gfl2.Destroyer;

internal static class ElmoMotion
{
	internal static float EaseSuppleOut(float t)
	{
		return EvalCubicBezier(0.16f, 1f, 0.3f, 1f, t);
	}

	internal static float EaseSnapOut(float t)
	{
		return EvalCubicBezier(0.22f, 1f, 0.36f, 1f, t);
	}

	internal static float EaseOutCubic(float t)
	{
		t = Mathf.Clamp01(t);
		float num = 1f - t;
		return 1f - num * num * num;
	}

	private static float EvalCubicBezier(float x1, float y1, float x2, float y2, float t)
	{
		t = Mathf.Clamp01(t);
		if (t <= 0f)
		{
			return 0f;
		}
		if (t >= 1f)
		{
			return 1f;
		}
		float num = t;
		float num2 = 0f;
		float num3 = 1f;
		for (int i = 0; i < 6; i++)
		{
			float num4 = 1f - num;
			float num5 = 3f * num4 * num4 * num * x1 + 3f * num4 * num * num * x2 + num * num * num - t;
			if (Mathf.Abs(num5) < 1E-05f)
			{
				break;
			}
			if (num5 < 0f)
			{
				num2 = num;
			}
			else
			{
				num3 = num;
			}
			float num6 = 3f * num4 * num4 * x1 + 6f * num4 * num * (x2 - x1) + 3f * num * num * (1f - x2);
			if (num6 > 1E-05f)
			{
				float num7 = num - num5 / num6;
				num = ((num7 > num2 && num7 < num3) ? num7 : (0.5f * (num2 + num3)));
			}
			else
			{
				num = 0.5f * (num2 + num3);
			}
		}
		float num8 = 1f - num;
		return 3f * num8 * num8 * num * y1 + 3f * num8 * num * num * y2 + num * num * num;
	}
}
