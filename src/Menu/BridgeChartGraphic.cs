using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeChartGraphic : MaskableGraphic, IPointerEnterHandler, IEventSystemHandler, IPointerExitHandler
{
	internal enum Form
	{
		Panel,
		Row,
		Tag,
		Lock,
		Target,
		Arrow,
		Clock,
		Rule,
		Marker,
		Signal
	}

	internal Form Style;

	internal Color Edge;

	internal Color Accent;

	internal float Cut;

	internal bool Chosen;

	private Sprite _art;

	internal Action<bool> Pointed;

	public override Texture mainTexture
	{
		get
		{
			if (!(_art != null))
			{
				return base.mainTexture;
			}
			return _art.texture;
		}
	}

	internal void Artwork(Sprite art)
	{
		if (!(_art == art))
		{
			_art = art;
			SetMaterialDirty();
			SetVerticesDirty();
		}
	}

	public void OnPointerEnter(PointerEventData data)
	{
		Pointed?.Invoke(obj: true);
	}

	public void OnPointerExit(PointerEventData data)
	{
		Pointed?.Invoke(obj: false);
	}

	internal void Tint(Color face, Color border, Color accent, bool selected = false)
	{
		color = face;
		Edge = border;
		Accent = accent;
		Chosen = selected;
		SetVerticesDirty();
	}

	private static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
	{
		int currentVertCount = vh.currentVertCount;
		vh.AddVert(a, color, Vector2.zero);
		vh.AddVert(b, color, Vector2.zero);
		vh.AddVert(c, color, Vector2.zero);
		vh.AddVert(d, color, Vector2.zero);
		vh.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
		vh.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
	}

	private static void Stroke(VertexHelper vh, Vector2 a, Vector2 b, float width, Color color)
	{
		Vector2 vector = b - a;
		if (!(vector.sqrMagnitude < 0.001f))
		{
			Vector2 vector2 = new Vector2(0f - vector.y, vector.x).normalized * (width * 0.5f);
			Quad(vh, a - vector2, b - vector2, b + vector2, a + vector2, color);
		}
	}

	private static void Ring(VertexHelper vh, Vector2 c, float r, float from, float to, Color col, float w = 1.5f)
	{
		int num = Mathf.CeilToInt(Mathf.Abs(to - from) * r * 0.75f) + 1;
		Vector2 a = At(from);
		for (int i = 1; i <= num; i++)
		{
			Vector2 vector = At(Mathf.Lerp(from, to, (float)i / (float)num));
			Stroke(vh, a, vector, w, col);
			a = vector;
		}
		Vector2 At(float f)
		{
			return c + new Vector2(Mathf.Cos(f), Mathf.Sin(f)) * r;
		}
	}

	protected override void OnPopulateMesh(VertexHelper v)
	{
		v.Clear();
		Rect rect = base.rectTransform.rect;
		if ((bool)_art)
		{
			v.AddVert(rect.min, Color.white, new Vector2(0f, 0f));
			v.AddVert(new Vector3(rect.xMin, rect.yMax, 0f), Color.white, new Vector2(0f, 1f));
			v.AddVert(rect.max, Color.white, Vector2.one);
			v.AddVert(new Vector3(rect.xMax, rect.yMin, 0f), Color.white, new Vector2(1f, 0f));
			v.AddTriangle(0, 1, 2);
			v.AddTriangle(0, 2, 3);
			return;
		}
		Vector2 c = rect.center;
		float left = rect.xMin;
		float yMin = rect.yMin;
		float xMax = rect.xMax;
		float top = rect.yMax;
		float num = Mathf.Min(rect.width, rect.height) * 0.5f;
		switch (Style)
		{
		case Form.Lock:
			Ring(v, P(0f, 1f), 4.5f, 0f, MathF.PI, this.color, 1.65f);
			Quad(v, P(-6f, -7f), P(-6f, 1f), P(6f, 1f), P(6f, -7f), this.color);
			Stroke(v, P(0f, -2f), P(0f, -5f), 2f, new Color(0.023f, 0.052f, 0.078f, 0.96f));
			return;
		case Form.Arrow:
			Line(-3f, 7f, 4f, 0f, 2.5f);
			Line(4f, 0f, -3f, -7f, 2.5f);
			return;
		case Form.Clock:
			Ring(v, c, 8f, 0f, MathF.PI * 2f, this.color);
			Line(0f, 5f, 0f, 0f, 1.7f);
			Line(0f, 0f, 4f, -2.5f, 1.7f);
			return;
		case Form.Target:
		case Form.Marker:
		{
			bool num2 = Style == Form.Target;
			float num3 = (num2 ? (num * 0.67f) : (Chosen ? 10f : 8f));
			if (num2)
			{
				for (int j = 0; j < 4; j++)
				{
					Ring(v, c, num * 0.93f, ((float)j + 0.06f) * 1.5708f, ((float)j + 0.45f) * 1.5708f, this.color, 1.35f);
				}
			}
			else
			{
				float num4 = (Chosen ? 18f : 14f);
				for (int k = 0; k < 4; k++)
				{
					float num5 = (float)k * 1.5707963f + 0.14f;
					Ring(v, c, num4, num5, num5 + 1.27f, Edge, Chosen ? 1.7f : 1.05f);
					Vector2 vector = new Vector2(Mathf.Cos(num5 - 0.14f), Mathf.Sin(num5 - 0.14f));
					Stroke(v, c + vector * (num4 - 0.8f), c + vector * (num4 + 3.2f), 1.25f, this.color);
				}
				Quad(v, P(0f - num3, 0f), P(0f, num3), P(num3, 0f), P(0f, 0f - num3), new Color(0.01f, 0.035f, 0.056f, 0.97f));
			}
			Line(0f - num3, 0f, 0f, num3, 2f);
			Line(0f, num3, num3, 0f, 2f);
			Line(num3, 0f, 0f, 0f - num3, 2f);
			Line(0f, 0f - num3, 0f - num3, 0f, 2f);
			num3 *= 0.4f;
			Quad(v, P(0f - num3, 0f), P(0f, num3), P(num3, 0f), P(0f, 0f - num3), this.color);
			return;
		}
		case Form.Signal:
		{
			for (int i = 0; i < 5; i++)
			{
				Line(-10 + 5 * i, -6f, -10 + 5 * i, -2 + 2 * i, 2.5f);
			}
			return;
		}
		case Form.Rule:
			Quad(v, rect.min, new Vector2(left, top), rect.max, new Vector2(xMax, yMin), this.color);
			return;
		}
		if (Style == Form.Tag && base.name.StartsWith("Locator_", StringComparison.Ordinal))
		{
			float num6 = (Chosen ? 1f : 0.57f);
			Quad(color: new Color(0.008f, 0.016f, 0.026f, 0.46f), vh: v, a: L(-1f, 3f), b: L(-1f, rect.height + 2f), c: L(rect.width - 7f, rect.height + 2f), d: L(rect.width, 3f));
			Quad(v, L(0f, 0f), L(0f, rect.height), L(rect.width - 9f, rect.height), L(rect.width - 1f, 0f), this.color);
			Quad(v, L(rect.width - 11f, 0f), L(rect.width - 10f, rect.height), L(rect.width, rect.height - 8f), L(rect.width, 0f), this.color);
			Color accent = Accent;
			accent.a = 0.13f * num6;
			Quad(v, L(1f, 1f), L(1f, rect.height - 1f), L(13f, rect.height - 1f), L(24f, 1f), accent);
			Stroke(v, L(0f, 0f), L(rect.width, 0f), 1f, Edge);
			Stroke(v, L(0f, 0f), L(0f, rect.height), 1f, Edge);
			Stroke(v, L(0f, rect.height), L(rect.width - 9f, rect.height), 1f, Edge);
			Stroke(v, L(rect.width - 9f, rect.height), L(rect.width, rect.height - 8f), 1.3f, Accent);
			Stroke(v, L(rect.width, rect.height - 8f), L(rect.width, 0f), 1f, Edge);
			Stroke(v, L(2.2f, 4f), L(2.2f, 17f), 2.6f, Accent);
			Stroke(v, L(rect.width - 20f, 1.4f), L(rect.width - 6f, 1.4f), 1.5f, Accent);
			return;
		}
		float num7 = Mathf.Min(num, Cut);
		Vector2 vector2 = new Vector2(left, yMin);
		Vector2 vector3 = new Vector2(left, top);
		Vector2 vector4 = new Vector2(xMax, yMin + num7);
		Vector2 vector5 = new Vector2(xMax - num7, yMin);
		Color color = this.color;
		if (Style == Form.Panel)
		{
			color = new Color(this.color.r * 1.72f, this.color.g * 1.59f, this.color.b * 1.43f, this.color.a);
		}
		else if (Style == Form.Tag)
		{
			color = new Color(this.color.r * 1.1f, this.color.g * 1.25f, this.color.b * 1.23f, this.color.a);
		}
		v.AddVert(vector2, this.color, Vector2.zero);
		v.AddVert(vector3, color, Vector2.zero);
		v.AddVert(rect.max, color, Vector2.zero);
		v.AddVert(vector4, this.color, Vector2.zero);
		v.AddVert(vector5, this.color, Vector2.zero);
		v.AddTriangle(0, 1, 2);
		v.AddTriangle(0, 2, 3);
		v.AddTriangle(0, 3, 4);
		if (Edge.a > 0.001f)
		{
			Stroke(v, vector2, vector3, 1f, Edge);
			Stroke(v, vector3, rect.max, 1f, Edge);
			Stroke(v, rect.max, vector4, 1f, Edge);
			Stroke(v, vector4, vector5, 1.3f, Edge);
			Stroke(v, vector5, vector2, 1f, Edge);
		}
		if (Accent.a > 0.001f)
		{
			if (Style == Form.Panel)
			{
				Stroke(v, vector3, vector3 + Vector2.right * Mathf.Min(67f, rect.width), 3f, Accent);
			}
			else
			{
				Stroke(v, vector2 + new Vector2(1.6f, 1f), vector3 + new Vector2(1.6f, -1f), 3.2f, Accent);
			}
		}
		Vector2 L(float x, float y)
		{
			return new Vector2(left + x, top - y);
		}
		void Line(float ax, float ay, float bx, float by, float w)
		{
			Stroke(v, P(ax, ay), P(bx, by), w, this.color);
		}
		Vector2 P(float x, float y)
		{
			return c + new Vector2(x, y);
		}
	}
}
