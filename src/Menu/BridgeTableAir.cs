using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu;

internal sealed class BridgeTableAir : IDisposable
{
	private const int Count = 117;

	private const int AirSlices = 18;

	private const int FirstMote = 100;

	private readonly GameObject holder;

	private readonly Mesh mesh;

	private readonly Material material;

	private readonly Transform root;

	private readonly Vector3[] vertices = new Vector3[568];

	private readonly Vector3[] normals = new Vector3[568];

	private readonly Color32[] colors = new Color32[568];

	private readonly Vector2[] uv = new Vector2[568];

	private readonly Vector3[] motes = new Vector3[117];

	private readonly float[] speed = new float[117];

	private readonly float[] radius = new float[117];

	private readonly float[] power = new float[117];

	private static readonly Vector3 Center = new Vector3(-14.375f, 0.127f, 0f);

	public BridgeTableAir(Transform stage, Material top, Shader shader)
	{
		root = stage;
		List<int> list = new List<int>();
		Vector3[] array = new Vector3[3]
		{
			Vector3.right,
			Vector3.up,
			Vector3.forward
		};
		Vector3 b = new Vector3(1.885f, 0.34f, 1.14f);
		for (int i = 0; i < 142; i++)
		{
			int num = i * 4;
			list.AddRange(new int[6]
			{
				num,
				num + 1,
				num + 2,
				num,
				num + 2,
				num + 3
			});
			int num2 = i / 2;
			int num3 = ((i % 2 != 0) ? 1 : (-1));
			for (int j = 0; j < 4; j++)
			{
				bool flag = j == 0 || j == 3;
				uv[num + j] = new Vector2((!flag) ? 1 : 0, (j >= 2) ? 1 : 0);
				if (i < 6)
				{
					Vector3 a = array[num2] * num3;
					a += array[(num2 + 1) % 3] * ((!flag) ? 1 : (-1));
					a += array[(num2 + 2) % 3] * ((j >= 2) ? 1 : (-1));
					vertices[num + j] = Vector3.Scale(a, b);
					normals[num + j] = array[num2] * num3;
					colors[num + j] = new Color32(0, 0, 0, 0);
				}
			}
		}
		Vector3 vector = new Vector3(-14.58f, 3.59f, 0f);
		Vector3 vector2 = new Vector3(-14.35f, -0.16f, 0f);
		Vector3 vector3 = vector - Center;
		Vector3 vector4 = vector2 - Center;
		Vector3 normalized = (vector4 - vector3).normalized;
		Vector3 normalized2 = Vector3.Cross(normalized, Vector3.up).normalized;
		Vector3 normalized3 = Vector3.Cross(normalized2, normalized).normalized;
		float num4 = 2.45f;
		for (int k = 0; k < 18; k++)
		{
			float num5 = 2f * ((float)k + 0.5f) / 18f - 1f;
			for (int l = 0; l < 4; l++)
			{
				int num6 = 24 + k * 4 + l;
				float num7 = uv[num6].x * 2f - 1f;
				float y = uv[num6].y;
				vertices[num6] = Vector3.Lerp(vector3, vector4, y) + normalized2 * (num7 * (0.72f + 1.06f * y)) + normalized3 * (num5 * (0.084f + y * num4));
				normals[num6] = normalized3;
				colors[num6] = new Color32((byte)(((float)k + 0.5f) * 255f / 18f), 0, 0, 50);
			}
		}
		for (int m = 0; m < 4; m++)
		{
			int num8 = 96 + m;
			float num9 = 0.81f;
			vertices[num8] = vector3 + Vector3.up * (0.009f + 0.106f * (uv[num8].y * 2f - 1f)) + normalized2 * ((uv[num8].x * 2f - 1f) * num9) + Vector3.right * 0.211f;
			normals[num8] = Vector3.right;
			colors[num8] = new Color32(0, 0, 0, 112);
		}
		System.Random random = new System.Random(92065);
		for (int n = 0; n < 117; n++)
		{
			bool flag2 = n < 58;
			float num10 = Draw();
			Vector3 vector5 = (flag2 ? new Vector3((Draw() - 0.5f) * 3.67f, num10 * 0.64f - 0.151f, (Draw() - 0.5f) * 2.12f) : (Vector3.Lerp(vector3, vector4, 0.07f + 0.883f * num10) + normalized2 * ((0.93f + 1.15f * num10) * (Draw() - 0.5f)) + normalized3 * ((Draw() - 0.5f) * 1.42f * num10)));
			motes[n] = vector5;
			power[n] = Mathf.Lerp(0.32f, 0.88f, Draw()) * (flag2 ? 0.76f : 1f);
			speed[n] = Mathf.Lerp(0.32f, 1.08f, Draw());
			radius[n] = Mathf.Lerp(0.01f, 0.031f, Mathf.Pow(Draw(), 2f));
		}
		mesh = new Mesh
		{
			name = "Bridge.ChartScatter"
		};
		mesh.MarkDynamic();
		mesh.vertices = vertices;
		mesh.normals = normals;
		mesh.colors32 = colors;
		mesh.uv = uv;
		mesh.SetTriangles(list, 0, calculateBounds: false);
		mesh.bounds = new Bounds(Vector3.up, new Vector3(14f, 9f, 12f));
		holder = new GameObject("Chart lighting volume", typeof(MeshFilter), typeof(MeshRenderer));
		holder.layer = stage.gameObject.layer;
		holder.transform.SetParent(root, worldPositionStays: false);
		holder.transform.localPosition = Center;
		MeshRenderer component = holder.GetComponent<MeshRenderer>();
		holder.GetComponent<MeshFilter>().sharedMesh = mesh;
		component.shadowCastingMode = ShadowCastingMode.Off;
		component.receiveShadows = false;
		component.lightProbeUsage = LightProbeUsage.Off;
		component.reflectionProbeUsage = ReflectionProbeUsage.Off;
		material = new Material(top)
		{
			name = "Chart light and dust",
			shader = shader,
			renderQueue = 3029
		};
		material.SetVector("_AoeSelectColor", root.TransformPoint(Center));
		component.sharedMaterial = material;
		float Draw()
		{
			return (float)random.NextDouble();
		}
	}

	public void SetVisible(bool show)
	{
		if ((bool)holder && holder.activeSelf != show)
		{
			holder.SetActive(show);
		}
	}

	public void Tick(Camera camera, Vector4 phase)
	{
		float x = phase.x;
		material.SetVector("_FinalTint", phase);
		Vector3 vector = root.InverseTransformDirection(camera.transform.right);
		Vector3 vector2 = root.InverseTransformDirection(camera.transform.up);
		for (int i = 0; i < 117; i++)
		{
			float num = x * speed[i] + (float)i * 1.7403f;
			float num2 = Mathf.Cos(num);
			float num3 = Mathf.Sin(num);
			Vector3 vector3 = motes[i] + new Vector3(num3 * 0.13f, num2 * 0.093f, Mathf.Sin(num * 0.75f) * 0.09f);
			Color32 color = new Color((i < 58) ? 0.145f : 0.68f, power[i] * (0.52f + 0.46f * num2 * num2), 0.1f, 1f);
			int num4 = 100 + i * 4;
			for (int j = num4; j < num4 + 4; j++)
			{
				colors[j] = color;
				vertices[j] = vector3 + (vector * (uv[j].x * 2f - 1f) + vector2 * (uv[j].y * 2f - 1f) * 1.27f) * radius[i];
			}
		}
		mesh.vertices = vertices;
		mesh.colors32 = colors;
	}

	public void Dispose()
	{
		SetVisible(show: false);
		UnityEngine.Object.Destroy(holder);
		UnityEngine.Object.Destroy(mesh);
		UnityEngine.Object.Destroy(material);
	}
}
