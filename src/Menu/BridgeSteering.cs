using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeSteering
{
	private const int Slots = 192;

	private readonly float[] at = new float[192];

	private readonly Vector4[] drive = new Vector4[192];

	private int last;

	private int count;

	private float now;

	private static readonly float[] WaitPan = new float[7] { 0.398f, 0.235f, 0.098f, 0f, 0.052f, 0.085f, 0.113f };

	private static readonly float[] WaitLift = new float[7] { 0.216f, 0.141f, 0.071f, 0f, 0.015f, 0.019f, 0.023f };

	private static readonly float[] Aperture = new float[7] { 0.123f, 0.1f, 0.078f, 0.058f, 0.065f, 0.07f, 0.075f };

	internal void Clear()
	{
		count = 0;
		last = 0;
		now = 0f;
	}

	internal void Push(Vector4 sample, float dt)
	{
		if (count > 0 && dt <= 0f)
		{
			return;
		}
		now += Mathf.Max(0f, dt);
		if (now >= 64f)
		{
			for (int i = 0; i < 192; i++)
			{
				at[i] -= 64f;
			}
			now -= 64f;
		}
		if (count <= 0 || !(now - at[last] < 0.004f))
		{
			last = (last + 1) % 192;
			count = Mathf.Min(count + 1, 192);
			sample.y /= Mathf.Sqrt(1f + sample.y * sample.y / 2.9584f);
			sample.z /= Mathf.Sqrt(1f + sample.z * sample.z / 129.95999f);
			at[last] = now;
			drive[last] = sample;
		}
	}

	private Vector4 Past(float age)
	{
		float num = now - age;
		int num2 = last;
		if (num >= at[num2])
		{
			return drive[num2];
		}
		for (int i = 1; i < count; i++)
		{
			int num3 = ((num2 == 0) ? 191 : (num2 - 1));
			if (at[num3] <= num)
			{
				return Vector4.LerpUnclamped(drive[num3], drive[num2], (num - at[num3]) / (at[num2] - at[num3]));
			}
			num2 = num3;
		}
		return drive[num2];
	}

	private Vector4 Sample(float start, float span)
	{
		return (Past(start) + 2f * Past(start + 0.25f * span) + 3f * Past(start + 0.5f * span) + 2f * Past(start + 0.75f * span) + Past(start + span)) * (1f / 9f);
	}

	internal Vector4 Read(int index)
	{
		float num = WaitLift[index];
		float num2 = 0.025f + Aperture[index] * 0.067f;
		Vector4 result = (Past(num) + 2f * Past(num + num2) + 3f * Past(num + 2f * num2) + 4f * Past(num + 3f * num2) + 5f * Past(num + 4f * num2) + 5f * Past(num + 5f * num2) + 4f * Past(num + 6f * num2) + 3f * Past(num + 7f * num2) + 2f * Past(num + 8f * num2) + Past(num + 9f * num2)) / 30f;
		result.x = Sample(WaitPan[index], Aperture[index] * 2.2f).x;
		return result;
	}
}
