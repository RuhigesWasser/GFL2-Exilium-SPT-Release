using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeSweep : MaskableGraphic
{
	private const float Tau = MathF.PI * 2f;

	private const float Cycle = 4.8f;

	private const float Radius = 66.8f;

	internal List<HoloSectorNode> Sites;

	private float angle;

	private float redraw;

	private static readonly Color32 Echo = new Color32(126, 249, 253, byte.MaxValue);

	private static readonly Color32 Rim = new Color32(183, byte.MaxValue, byte.MaxValue, byte.MaxValue);

	private static readonly Color32 Ocean = new Color32(39, 186, 213, byte.MaxValue);

	private static Vector2 Vector(float a)
	{
		return new Vector2(Mathf.Sin(a), Mathf.Cos(a));
	}

	private void Update()
	{
		float unscaledTime = Time.unscaledTime;
		if (!(unscaledTime < redraw) && !base.canvasRenderer.cull)
		{
			redraw = unscaledTime + 1f / 60f;
			angle = Mathf.Repeat(unscaledTime, 4.8f) * (MathF.PI * 2f) / 4.8f;
			SetVerticesDirty();
		}
	}

	private static Color32 Alpha(Color32 c, float a)
	{
		c.a = (byte)(Mathf.Clamp01(a) * 255f);
		return c;
	}

	private static void Vertex(VertexHelper v, Vector2 p, Color32 c, float a)
	{
		v.AddVert(p, Alpha(c, a), Vector2.zero);
	}

	private static void Fan(VertexHelper v, Vector2 center, Vector2 a, Vector2 b, Color32 c, float strength, float edgeA, float edgeB)
	{
		int currentVertCount = v.currentVertCount;
		Vertex(v, center, c, strength);
		Vertex(v, a, c, edgeA);
		Vertex(v, b, c, edgeB);
		v.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
	}

	private static void Spot(VertexHelper v, Vector2 p, float r, float fade, Color32 color)
	{
		int currentVertCount = v.currentVertCount;
		Vertex(v, p, color, fade);
		for (int i = 0; i < 12; i++)
		{
			Vertex(v, p + Vector((float)i * (MathF.PI * 2f) / 12f) * r, color, 0f);
		}
		for (int j = 0; j < 12; j++)
		{
			v.AddTriangle(currentVertCount, currentVertCount + 1 + j, currentVertCount + 1 + (j + 1) % 12);
		}
	}

	private static void Wipe(VertexHelper v, Vector2 c, Vector2 d, float width, float alpha, Color32 col)
	{
		Vector2 vector = new Vector2(d.y, 0f - d.x) * width;
		int currentVertCount = v.currentVertCount;
		Vertex(v, c + 2.4f * d - vector, col, alpha * 0.39f);
		Vertex(v, c + 2.4f * d + vector, col, alpha * 0.39f);
		Vertex(v, c + 66.8f * d + vector, col, alpha);
		Vertex(v, c + 66.8f * d - vector, col, alpha);
		v.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
		v.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		vh.Clear();
		Vector2 center = base.rectTransform.rect.center;
		for (int i = 0; i < 54; i++)
		{
			float num = 1f - (float)i / 54f;
			float num2 = 1f - (float)(i + 1) / 54f;
			Vector2 a = center + Vector(angle - 1.72f * (1f - num)) * 66.8f;
			Vector2 b = center + Vector(angle - 1.72f * (1f - num2)) * 66.8f;
			Fan(vh, center, a, b, Ocean, 0.084f * num * num, 0.52f * num * num, 0.52f * num2 * num2);
		}
		Vector2 vector = Vector(angle);
		Wipe(vh, center, vector, 2.9f, 0.085f, Echo);
		Wipe(vh, center, vector, 1.42f, 0.23f, Echo);
		Wipe(vh, center, vector, 0.62f, 0.96f, Rim);
		Spot(vh, center + 66.8f * vector, 5f, 0.66f, Echo);
		if (Sites == null || Sites.Count == 0)
		{
			return;
		}
		Vector2 vector2 = Vector2.one;
		Vector2 vector3 = Vector2.zero;
		float num3 = 0.001f;
		for (int j = 0; j < Sites.Count; j++)
		{
			HoloSectorNode holoSectorNode = Sites[j];
			Vector2 rhs = new Vector2(holoSectorNode.NormX, holoSectorNode.NormY);
			vector2 = Vector2.Min(vector2, rhs);
			vector3 = Vector2.Max(vector3, rhs);
		}
		Vector2 vector4 = (vector2 + vector3) * 0.5f;
		for (int k = 0; k < Sites.Count; k++)
		{
			HoloSectorNode holoSectorNode2 = Sites[k];
			num3 = Mathf.Max(num3, (new Vector2(holoSectorNode2.NormX, holoSectorNode2.NormY) - vector4).sqrMagnitude);
		}
		float num4 = 58.784004f / Mathf.Sqrt(num3);
		for (int l = 0; l < Sites.Count && l < 128; l++)
		{
			HoloSectorNode holoSectorNode3 = Sites[l];
			if (holoSectorNode3.Locked)
			{
				continue;
			}
			Vector2 vector5 = (new Vector2(holoSectorNode3.NormX, holoSectorNode3.NormY) - vector4) * num4;
			if (vector5.sqrMagnitude < 23f)
			{
				continue;
			}
			float num5 = Mathf.Atan2(vector5.x, vector5.y);
			float num6 = Mathf.Repeat(angle - num5, MathF.PI * 2f) * 4.8f / (MathF.PI * 2f);
			float num7 = Mathf.Exp((0f - num6) * 1.76f);
			if (!(num7 < 0.026f))
			{
				Vector2 vector6 = vector5 + center;
				Spot(vh, vector6, 4.8f + 2.5f * num7, 0.45f * num7, Echo);
				Spot(vh, vector6, 2.64f, 1.3f * Mathf.Sqrt(num7), Rim);
				if (num6 < 0.38f)
				{
					float num8 = 1f - num6 / 0.38f;
					Vector2 normalized = new Vector2(vector5.y, 0f - vector5.x).normalized;
					Spot(vh, vector6 + normalized * 1.9f, 1.9f, 0.85f * num8, Echo);
					Spot(vh, vector6 - normalized * 1.9f, 1.9f, 0.85f * num8, Echo);
				}
			}
		}
	}
}
