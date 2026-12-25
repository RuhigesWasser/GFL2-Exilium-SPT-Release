using UnityEngine;

namespace Gfl2.MainMenu;

internal sealed class BridgeSheet
{
	internal Vector3 ClipOrigin;

	internal Vector3 ClipX;

	internal Vector3 ClipY;

	internal Vector2 MetresPerUnit;

	internal Vector2 Design;

	internal Vector3 Normal;

	internal Vector3 Centre;

	internal Vector3 Right;

	internal Vector3 Down;

	internal float Heading;

	internal float Pitch;

	internal float Roll;

	internal const float FocusDepth = -0.02f;

	private static readonly float[] FaceDelay = new float[7] { 0.204f, 0.128f, 0.061f, 0f, 0.019f, 0.039f, 0.059f };

	internal Vector4 Command;

	internal bool Ready;

	private float ix;

	private float iy;

	private float bx;

	private float by;

	private Vector3 lastAngles;

	private float focus;

	private float speed;

	private float lastDemand;

	private float retain;

	private Vector3 approachPoint;

	private Vector3 approachAngles;

	internal Transform Pose { get; private set; }

	internal bool Coasting => focus > 0f;

	internal void ResetFocus()
	{
		focus = (speed = (lastDemand = (retain = 0f)));
	}

	private float Follow(float phase, int index, float dt)
	{
		float num = 0.05f + FaceDelay[index] * 1.25f;
		float num2 = BridgeSceneStage.EaseSelection((phase - num) / (1f - num));
		if (dt <= 0f)
		{
			return focus;
		}
		bool releasing = num2 < lastDemand || phase <= 0f;
		if (releasing)
		{
			retain = Mathf.Max(0f, retain - dt * 2.85f);
		}
		int num4 = Mathf.Max(1, Mathf.CeilToInt(dt * 120f));
		float num5 = dt / (float)num4;
		float num6 = (releasing ? 14.8f : 10.9f) - FaceDelay[index] * 5.2f;
		float num7 = (releasing ? 0.95f : 0.57f) * num6;
		float num8 = Mathf.Sqrt(num6 * num6 - num7 * num7);
		float num9 = Mathf.Exp((0f - num7) * num5);
		float num10 = Mathf.Cos(num8 * num5) * num9;
		float num11 = Mathf.Sin(num8 * num5) * num9 / num8;
		for (int i = 0; i < num4; i++)
		{
			float num12 = Mathf.LerpUnclamped(lastDemand, num2, ((float)i + 0.5f) / (float)num4);
			float num13 = focus - num12;
			focus = num12 + (num10 + num7 * num11) * num13 + num11 * speed;
			speed = (num10 - num7 * num11) * speed - num6 * num6 * num11 * num13;
		}
		lastDemand = num2;
		if (num2 <= 0f && focus < 5E-05f && speed <= 0.0001f)
		{
			focus = (speed = 0f);
		}
		return focus;
	}

	private static float Soft(float v, float top)
	{
		return v / Mathf.Sqrt(1f + v * v / (top * top));
	}

	internal void Place(Camera camera, Vector4 command, Vector3 pivot, Vector3 slot, Vector2 texel, float travel, float unit, float cant, int index, Vector2 design, float phase, Vector3 stable, Vector3 bearing, bool start, float dt, float driftRoom)
	{
		if (!Pose)
		{
			GameObject gameObject = new GameObject("Bridge.Projector.Panel." + index)
			{
				hideFlags = HideFlags.DontSave
			};
			Pose = gameObject.transform;
		}
		if (Pose.parent != camera.transform)
		{
			Pose.SetParent(camera.transform, worldPositionStays: false);
		}
		Command = command;
		Design = design;
		MetresPerUnit = texel;
		float num = Mathf.Clamp01(command.x);
		float num2 = 0.13f * num + 0.87f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.105f, 0.893f, num));
		float y = command.y;
		float z = command.z;
		float num3 = Soft(command.w, 3f);
		Heading = -27f + 26f * num2 + 0.76f * y + 0.104f * z;
		Pitch = 1.6f + 4.26f * y + 0.203f * z;
		Roll = cant - 0.84f + 1.12f * num2 + num3 * 0.2f;
		Vector3 vector = new Vector3(Pitch, Heading, Roll);
		Quaternion quaternion = Quaternion.Euler(vector);
		Vector3 vector2 = new Vector3((travel * (0.5f - num2) + y * 2.4f - num3 * 1.1f) * unit, (5.2f * y + z * 0.108f) * unit, -0.029f * num2);
		if (start)
		{
			retain = 1f;
			if (Ready)
			{
				approachPoint = Centre - pivot + Pose.localRotation * (bearing - slot);
				approachAngles = lastAngles;
			}
			else
			{
				approachPoint = vector2 + quaternion * bearing;
				approachAngles = vector;
			}
		}
		float t = Follow(phase, index, dt);
		float num4 = Soft(y, 1.3f);
		float num5 = Soft(z, 5f);
		Vector3 b = new Vector3(0.28f * num4 + 0.037f * num5, 0.25f * num4 - 0.086f * num3, 0.041f * num3);
		Vector3 vector3 = driftRoom * new Vector3((0.46f * num4 - 0.24f * num3) * unit, (1.7f * num4 + 0.095f * num5) * unit, -0.00032f * num4);
		float t2 = BridgeSceneStage.EaseSelection(retain);
		Vector3 a = Vector3.LerpUnclamped(vector, approachAngles, t2);
		lastAngles = Vector3.LerpUnclamped(a, b, t);
		Pitch = lastAngles.x;
		Heading = lastAngles.y;
		Roll = lastAngles.z;
		Quaternion quaternion2 = Quaternion.Euler(lastAngles);
		Vector3 a2 = Vector3.LerpUnclamped(vector2 + quaternion * bearing, approachPoint, t2);
		Pose.localPosition = pivot + Vector3.LerpUnclamped(a2, stable + bearing + vector3, t) + quaternion2 * (slot - bearing);
		Pose.localRotation = quaternion2;
		Centre = Pose.localPosition;
		Right = quaternion2 * Vector3.right;
		Down = quaternion2 * Vector3.down;
		Normal = quaternion2 * Vector3.forward;
		Matrix4x4 p = camera.projectionMatrix;
		ix = 1f / p.m00;
		iy = 1f / p.m11;
		bx = p.m02;
		by = p.m12;
		ClipOrigin = Clip(Centre, 1f);
		ClipX = Clip(Right * texel.x, 0f);
		ClipY = Clip(Down * texel.y, 0f);
		Ready = true;
		Vector3 Clip(Vector3 v, float w)
		{
			Vector4 vector4 = p * new Vector4(v.x, v.y, 0f - v.z, w);
			return new Vector3(vector4.x, vector4.y, vector4.w);
		}
	}

	internal Vector3 At(float x, float y)
	{
		return Centre + Right * ((x - 0.5f * Design.x) * MetresPerUnit.x) + Down * ((y - 0.5f * Design.y) * MetresPerUnit.y);
	}

	internal Vector2 Display(Vector2 design)
	{
		Vector2 vector = design - Design * 0.5f;
		Vector3 vector2 = ClipOrigin + ClipX * vector.x + ClipY * vector.y;
		return new Vector2((1f + vector2.x / vector2.z) * 0.5f * (float)Screen.width, (1f + vector2.y / vector2.z) * 0.5f * (float)Screen.height);
	}

	internal bool Intersect(Vector2 pixels, out Vector2 design)
	{
		Vector3 vector = new Vector3((2f * pixels.x / (float)Screen.width - 1f + bx) * ix, (2f * pixels.y / (float)Screen.height - 1f + by) * iy, 1f);
		float num = Vector3.Dot(vector, Normal);
		if (num <= 0.01f)
		{
			design = Vector2.zero;
			return false;
		}
		Vector3 lhs = vector * (Vector3.Dot(Centre, Normal) / num) - Centre;
		design = Design * 0.5f + new Vector2(Vector3.Dot(lhs, Right) / MetresPerUnit.x, Vector3.Dot(lhs, Down) / MetresPerUnit.y);
		return true;
	}

	internal void Release()
	{
		if ((bool)Pose)
		{
			Object.Destroy(Pose.gameObject);
		}
		Pose = null;
		Ready = false;
	}
}
