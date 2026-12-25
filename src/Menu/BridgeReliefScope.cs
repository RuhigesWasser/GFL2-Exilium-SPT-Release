using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal sealed class BridgeReliefScope : MaskableGraphic
{
	private BridgeSceneStage _stage;

	private HoloSectorNode _focus;

	private IReadOnlyList<HoloSectorNode> _sites;

	private const int U = 47;

	private const int V = 22;

	private readonly Vector2[] _samples = new Vector2[1104];

	private readonly float[] _h = new float[1104];

	private bool _sampled;

	public void Set(BridgeSceneStage owner, IReadOnlyList<HoloSectorNode> sites, HoloSectorNode focus)
	{
		_stage = owner;
		_sites = sites;
		_focus = focus;
		raycastTarget = false;
		SetVerticesDirty();
	}

	private void Update()
	{
		if (!_sampled && (bool)_stage && _stage.RegionReady)
		{
			SetVerticesDirty();
		}
	}

	private static void Draw(VertexHelper v, Vector2 a, Vector2 b, float w, Color col)
	{
		Vector2 vector = b - a;
		Vector2 vector2 = new Vector2(0f - vector.y, vector.x).normalized * (w * 0.5f);
		int currentVertCount = v.currentVertCount;
		v.AddVert(a + vector2, col, Vector2.zero);
		v.AddVert(b + vector2, col, Vector2.zero);
		v.AddVert(b - vector2, col, Vector2.zero);
		v.AddVert(a - vector2, col, Vector2.zero);
		v.AddTriangle(currentVertCount, currentVertCount + 1, currentVertCount + 2);
		v.AddTriangle(currentVertCount, currentVertCount + 2, currentVertCount + 3);
	}

	private static void Dot(VertexHelper v, Vector2 at, float radius, Color color)
	{
		float num = 0f;
		Vector2 a = at + Vector2.right * radius;
		for (int i = 1; i <= 18; i++)
		{
			num = (float)i * (MathF.PI / 9f);
			Vector2 vector = at + new Vector2(Mathf.Cos(num), Mathf.Sin(num)) * radius;
			Draw(v, a, vector, 1.22f, color);
			a = vector;
		}
	}

	protected override void OnPopulateMesh(VertexHelper v)
	{
		v.Clear();
		if (!_stage || _sites == null)
		{
			return;
		}
		_sampled = _stage.RegionReady;
		Rect bounds = base.rectTransform.rect;
		Vector2 target = ((_focus == null) ? new Vector2(0.5f, 0.5f) : _stage.ScopePoint(_focus));
		float span = ((_focus == null) ? 1.12f : 0.54f);
		float vertical = span * 0.83f;
		for (int i = 0; i <= 22; i++)
		{
			for (int j = 0; j <= 47; j++)
			{
				float x = target.x + ((float)j / 47f - 0.5f) * span;
				float y = target.y + ((float)i / 22f - 0.5f) * vertical;
				int num = i * 48 + j;
				float num2 = (_h[num] = _stage.ScopeHeight(x, y));
				_samples[num] = Project(x, y, num2);
				Color color = Color.Lerp(new Color(0.02f, 0.113f, 0.15f, 0.44f), new Color(0.06f, 0.61f, 0.724f, 0.92f), num2);
				v.AddVert(_samples[num], color, Vector2.zero);
				if (i != 0 && j != 0)
				{
					v.AddTriangle(num - 48 - 1, num - 1, num);
					v.AddTriangle(num - 48 - 1, num, num - 48);
				}
			}
		}
		for (int k = 0; k <= 22; k++)
		{
			for (int l = 0; l <= 47; l++)
			{
				int num3 = k * 48 + l;
				float num4 = _h[num3];
				Color col = new Color(0.12f + 0.26f * num4, 0.68f + 0.24f * num4, 0.875f, 0.2f + 0.53f * num4);
				if (l > 0)
				{
					Draw(v, _samples[num3 - 1], _samples[num3], 0.8f, col);
				}
				col.a *= 0.48f;
				if (k > 0 && l % 2 == 0)
				{
					Draw(v, _samples[num3 - 48], _samples[num3], 0.73f, col);
				}
				if (k == 0 && l % 3 == 0)
				{
					Vector2 vector = _samples[num3];
					col.a = 0.34f;
					Draw(v, vector, vector - Vector2.up * (4f + num4 * 14f), 0.8f, col);
				}
			}
		}
		foreach (HoloSectorNode site in _sites)
		{
			Vector2 vector2 = _stage.ScopePoint(site);
			if (!(Mathf.Abs(vector2.x - target.x) > 0.48f * span) && !(Mathf.Abs(vector2.y - target.y) > 0.46f * vertical))
			{
				Vector2 vector3 = Project(vector2.x, vector2.y, _stage.ScopeHeight(vector2.x, vector2.y));
				bool flag = site == _focus;
				float num5 = (flag ? 6 : 2);
				Color color2 = (site.Locked ? new Color(0.64f, 0.7f, 0.72f, 0.9f) : (flag ? new Color(1f, 0.68f, 0.274f) : new Color(0.72f, 0.98f, 1f, (_focus == null) ? 0.96f : 0.49f)));
				Dot(v, vector3, num5, color2);
				if (flag)
				{
					Color color3 = color2;
					color3.a = 0.42f;
					Dot(v, vector3, num5 + 5f, color3);
					Draw(v, vector3 - Vector2.up * 2f, vector3 + Vector2.up * 2f, 3f, color2);
					Draw(v, vector3 + Vector2.up * 5f, vector3 + Vector2.up * 24f, 1.2f, color2);
					Draw(v, vector3 + Vector2.up * 24f, vector3 + Vector2.up * 24f + Vector2.right * 15f, 1.4f, color2);
				}
			}
		}
		Vector2 Project(float num7, float num9, float z)
		{
			float num6 = (num7 - target.x) / span;
			float num8 = (num9 - target.y) / vertical;
			return new Vector2(bounds.center.x + (num6 * 0.79f + num8 * 0.17f) * bounds.width, bounds.yMin + (0.38f + num8 * 0.54f - num6 * 0.084f + z * 0.42f) * bounds.height);
		}
	}
}
