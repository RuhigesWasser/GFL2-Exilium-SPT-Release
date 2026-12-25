using System;
using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeDiffraction
{
	private readonly bool key;

	private readonly bool destination;

	private readonly int columns;

	private readonly int rows;

	private readonly float dx;

	private readonly float dy;

	private readonly float[] energy;

	private readonly Color32[] data;

	private readonly bool[] surface;

	internal readonly Vector2 Size;

	internal readonly Texture2D State;

	internal bool Active { get; private set; }

	internal BridgeDiffraction(bool small, bool port = false)
	{
		key = small;
		destination = port;
		Size = (key ? new Vector2(149f, 58f) : new Vector2(462f, 107f));
		columns = (key ? 60 : 176);
		rows = (key ? 24 : 42);
		dx = Size.x / (float)columns;
		dy = Size.y / (float)rows;
		energy = new float[columns * rows];
		surface = new bool[energy.Length];
		data = new Color32[energy.Length];
		int i = 0;
		int num = 0;
		for (; i < rows; i++)
		{
			int num2 = 0;
			while (num2 < columns)
			{
				surface[num] = Contains(new Vector2(((float)num2 + 0.5f) * dx, ((float)i + 0.5f) * dy));
				num2++;
				num++;
			}
		}
		State = new Texture2D(columns, rows, TextureFormat.RGBA32, mipChain: false, linear: true)
		{
			name = "Bridge.ReceiverState",
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp,
			hideFlags = HideFlags.DontSave
		};
		Upload();
	}

	internal bool Contains(Vector2 p)
	{
		float y = p.y;
		if (destination)
		{
			float num = p.x * (float)(key ? 104 : 484) / Size.x;
			y *= (float)(key ? 80 : 108) / Size.y;
			if (key)
			{
				if (y >= 5f && y <= 72f && num >= Mathf.Max(18f - 14f * (y - 5f) / 57f, 4f + (y - 62f)))
				{
					return num <= Mathf.Min(89f + (y - 5f), 99f - 14f * (y - 15f) / 57f);
				}
				return false;
			}
			if (y >= 7f && y <= 99f && num >= Mathf.Max(21f - 17f * (y - 7f) / 75f, 4f + (y - 82f)))
			{
				return num <= Mathf.Min(462f + (y - 7f), 479f - 17f * (y - 24f) / 75f);
			}
			return false;
		}
		if (key)
		{
			if (y >= 7f && y <= 51f && p.x >= 6f + (y - 7f) * 9f / 44f)
			{
				return p.x <= Mathf.Min(134f + (y - 7f) * 9f / 40f, 143f - (y - 47f) * 0.75f);
			}
			return false;
		}
		if (y >= 8f && y <= 99f && p.x >= 8f + (y - 8f) * 18f / 91f)
		{
			return p.x <= Mathf.Min(433f + (y - 8f) * 21f / 85f, 454f - (y - 93f));
		}
		return false;
	}

	private static byte Encode(float f)
	{
		return (byte)Mathf.Clamp(Mathf.RoundToInt(128f + f * 126f), 1, 254);
	}

	internal void Stamp(Vector2 a, Vector2 b, bool press)
	{
		Vector2 vector = (key ? new Vector2(52f, 29f) : new Vector2(109f, 54f));
		if (press)
		{
			vector *= 1.16f;
		}
		Vector2 b2 = new Vector2(1f / vector.x, 1f / vector.y);
		Vector2 vector2 = Vector2.Scale(b - a, b2);
		float num = 1f / Mathf.Max(vector2.sqrMagnitude, 1E-07f);
		Vector2 normalized = vector2.normalized;
		float num2 = (press ? 1f : 0.85f);
		int num3 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - vector.x) / dx));
		int num4 = Mathf.Min(columns - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + vector.x) / dx));
		int num5 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - vector.y) / dy));
		int num6 = Mathf.Min(rows - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + vector.y) / dy));
		for (int i = num5; i <= num6; i++)
		{
			for (int j = num3; j <= num4; j++)
			{
				int num7 = i * columns + j;
				if (!surface[num7])
				{
					continue;
				}
				Vector2 vector3 = new Vector2((((float)j + 0.5f) * dx - a.x) * b2.x, (((float)i + 0.5f) * dy - a.y) * b2.y);
				float num8 = Mathf.Clamp01(Vector2.Dot(vector3, vector2) * num);
				Vector2 vector4 = vector3 - vector2 * num8;
				float sqrMagnitude = vector4.sqrMagnitude;
				if (!(sqrMagnitude >= 1f))
				{
					float num9 = num2 * (1f - sqrMagnitude * sqrMagnitude) * (1f - 0.36f * sqrMagnitude);
					if (!(num9 <= energy[num7]))
					{
						Vector2 vector5 = vector4 * 0.85f + normalized * 0.28f;
						energy[num7] = num9;
						data[num7] = new Color32((byte)(255f * num9), Encode(vector5.x), Encode(vector5.y), (byte)(press ? byte.MaxValue : 0));
						Active = true;
					}
				}
			}
		}
	}

	private void Upload()
	{
		State.SetPixels32(data);
		State.Apply(updateMipmaps: false, makeNoLongerReadable: false);
	}

	internal void Advance(float dt)
	{
		if (!Active)
		{
			return;
		}
		bool active = false;
		for (int i = 0; i < energy.Length; i++)
		{
			float num = energy[i];
			if (!(num <= 0f))
			{
				num = Mathf.Max(0f, num - dt * ((data[i].a == 0) ? 2.67f : 2.31f));
				energy[i] = num;
				data[i].r = (byte)(255f * num);
				if (num > 0f)
				{
					active = true;
				}
			}
		}
		Active = active;
		Upload();
	}

	internal void Reset()
	{
		if (Active)
		{
			Array.Clear(data, 0, data.Length);
			Array.Clear(energy, 0, energy.Length);
			Active = false;
			Upload();
		}
	}

	internal void Release()
	{
		if ((bool)State)
		{
			UnityEngine.Object.Destroy(State);
		}
	}
}
