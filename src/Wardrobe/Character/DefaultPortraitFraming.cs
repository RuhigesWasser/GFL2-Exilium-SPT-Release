using System.Collections.Generic;
using EFT.UI;
using Gfl2.Destroyer.Rendering;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class DefaultPortraitFraming
{
	private sealed class View
	{
		internal Vector3 Home;

		internal Vector3 BeforeRender;

		internal Vector3 DuringRender;

		internal Quaternion Rotation;

		internal float Field;

		internal object Subject;

		internal string Choice;

		internal int FirstFrame;

		internal bool Measured;

		internal bool Rendering;

		internal float Up;

		internal float Back;

		internal float FadeDistance;
	}

	private struct Extent
	{
		internal bool Cut;

		internal int Count;

		internal float Upper;

		internal float Lower;

		internal float Tan;

		internal float Nearest;

		internal void Sample(Vector4 clip, bool gateUpper, bool gateLower)
		{
			if (!(clip.w <= 0.02f))
			{
				float num = clip.y / clip.w;
				if ((gateUpper && num > 0.755f) || (gateLower && num < -0.705f))
				{
					Cut = true;
				}
				Nearest = Mathf.Min(Nearest, clip.w);
				if (gateUpper)
				{
					Upper = Mathf.Max(Upper, (clip.y - 0.755f * clip.w) * Tan);
				}
				if (gateLower)
				{
					Lower = Mathf.Min(Lower, (clip.y + 0.705f * clip.w) * Tan);
				}
				Count++;
			}
		}
	}

	private const float TopSafeNdc = 0.755f;

	private const float BottomSafeAbsNdc = 0.705f;

	private const float SpanNdc = 1.46f;

	private static readonly Dictionary<Camera, View> views = new Dictionary<Camera, View>();

	private static Mesh scratch;

	private static bool Close(Vector3 a, Vector3 b)
	{
		return (a - b).sqrMagnitude < 1E-08f;
	}

	internal static void Open(PlayerModelView view)
	{
		if ((Object)(object)view == null)
		{
			return;
		}
		Camera componentInChildren = ((Component)(object)view).GetComponentInChildren<Camera>(includeInactive: true);
		if (componentInChildren == null || componentInChildren.orthographic)
		{
			return;
		}
		if (views.TryGetValue(componentInChildren, out var value))
		{
			End(componentInChildren);
			if (!Close(componentInChildren.transform.localPosition, value.Home))
			{
				return;
			}
		}
		views[componentInChildren] = new View
		{
			Home = componentInChildren.transform.localPosition,
			Rotation = componentInChildren.transform.localRotation,
			Field = componentInChildren.fieldOfView
		};
	}

	internal static void Native(Camera cam)
	{
		if (!(cam == null) && views.TryGetValue(cam, out var value))
		{
			End(cam);
			value.Subject = null;
			value.Choice = null;
			value.Measured = false;
			value.Up = (value.Back = 0f);
		}
	}

	internal static void CloseView(Camera cam)
	{
		if ((object)cam != null)
		{
			if (cam == null)
			{
				PruneDead();
				return;
			}
			Native(cam);
			views.Remove(cam);
		}
	}

	internal static void PruneDead()
	{
		EftSceneBridge.PruneDeadKeys(views);
	}

	internal static void Reset()
	{
		foreach (Camera key in views.Keys)
		{
			Native(key);
		}
		views.Clear();
		if (scratch != null)
		{
			Object.Destroy(scratch);
		}
		scratch = null;
	}

	internal static bool NeedsMeasure(Camera cam, object subject)
	{
		if (!views.TryGetValue(cam, out var value))
		{
			return false;
		}
		End(cam);
		string text = DestroyerAppearance.Instance?.PreviewOrSelectedId;
		if (value.Subject != subject || value.Choice != text)
		{
			value.Up = (value.Back = 0f);
			value.Measured = false;
			value.Subject = subject;
			value.Choice = text;
			value.FirstFrame = Time.frameCount;
		}
		if (!value.Measured && Close(cam.transform.localPosition, value.Home) && Quaternion.Angle(cam.transform.localRotation, value.Rotation) < 0.05f)
		{
			return Mathf.Abs(cam.fieldOfView - value.Field) < 0.005f;
		}
		return false;
	}

	internal static void Apply(Camera cam)
	{
		if (views.TryGetValue(cam, out var value) && value.Measured && (value.Up != 0f || value.Back != 0f))
		{
			Vector3 localPosition = cam.transform.localPosition;
			float num = ((cam.transform.parent == null) ? (localPosition - value.Home).magnitude : cam.transform.parent.TransformVector(localPosition - value.Home).magnitude);
			float num2 = Mathf.Clamp01(1f - num / value.FadeDistance);
			if (!(num2 <= 0f) && !(Quaternion.Angle(cam.transform.localRotation, value.Rotation) > 0.05f) && !(Mathf.Abs(cam.fieldOfView - value.Field) > 0.005f))
			{
				value.BeforeRender = localPosition;
				cam.transform.position += num2 * (cam.transform.up * value.Up - cam.transform.forward * value.Back);
				value.DuringRender = cam.transform.localPosition;
				value.Rendering = true;
			}
		}
	}

	internal static void End(Camera cam)
	{
		if (views.TryGetValue(cam, out var value) && value.Rendering)
		{
			if (Close(cam.transform.localPosition, value.DuringRender))
			{
				cam.transform.localPosition = value.BeforeRender;
			}
			value.Rendering = false;
		}
	}

	private static void Read(Camera cam, SkinnedMeshRenderer renderer, bool gateUpper, bool gateLower, float floorBaseY, ref Extent extent)
	{
		if (renderer == null)
		{
			return;
		}
		if (scratch == null)
		{
			scratch = new Mesh
			{
				name = "Wardrobe overview framing"
			};
		}
		renderer.BakeMesh(scratch);
		Vector3[] vertices = scratch.vertices;
		// Hidden attachments can be animated far outside the visible character.
		// BakeMesh still includes their vertices (e.g. Helen's third outfit).
		Bounds bounds = renderer.bounds;
		bounds.Expand(0.2f);
		Matrix4x4 localToWorldMatrix = renderer.transform.localToWorldMatrix;
		Matrix4x4 matrix4x = cam.projectionMatrix * cam.worldToCameraMatrix * localToWorldMatrix;
		int num = ((vertices.Length <= 12000) ? 1 : 2);
		for (int i = 0; i < vertices.Length; i += num)
		{
			Vector3 vector = vertices[i];
			float num2 = localToWorldMatrix.m10 * vector.x + localToWorldMatrix.m11 * vector.y + localToWorldMatrix.m12 * vector.z + localToWorldMatrix.m13;
			bool flag = gateLower && num2 >= floorBaseY - 0.06f && num2 <= floorBaseY + 0.35f;
			bool flag2 = gateUpper && num2 >= floorBaseY + 1.15f;
			if ((flag2 || flag) && bounds.Contains(localToWorldMatrix.MultiplyPoint3x4(vector)))
			{
				Vector4 vector2 = vector;
				vector2.w = 1f;
				extent.Sample(matrix4x * vector2, flag2, flag);
			}
		}
	}

	internal static void Measure(Camera cam, SkinnedMeshRenderer head, bool[] faceSlots, SkinnedMeshRenderer feet, SkinnedMeshRenderer body = null)
	{
		if (head == null || feet == null || !views.TryGetValue(cam, out var value))
		{
			return;
		}
		float y = feet.transform.position.y;
		Extent extent = new Extent
		{
			Upper = float.NegativeInfinity,
			Lower = float.PositiveInfinity,
			Tan = 1f / cam.projectionMatrix.m11,
			Nearest = float.PositiveInfinity
		};
		Read(cam, head, gateUpper: true, gateLower: false, y, ref extent);
		Read(cam, feet, gateUpper: false, gateLower: true, y, ref extent);
		if (body != null)
		{
			Read(cam, body, gateUpper: true, gateLower: true, y, ref extent);
		}
		if (extent.Count != 0 && !float.IsInfinity(extent.Upper) && !float.IsInfinity(extent.Lower))
		{
			value.Measured = true;
			if (extent.Cut)
			{
				float num = Mathf.Max(0f, (extent.Upper - extent.Lower) / (1.46f * extent.Tan));
				// Leave the native framing intact if the whole subject would be clipped.
				if (!(extent.Nearest + num < cam.farClipPlane))
				{
					return;
				}
				float num2 = extent.Upper - 0.755f * num * extent.Tan;
				float num3 = extent.Lower + 0.705f * num * extent.Tan;
				float up = ((num2 > num3) ? ((num2 + num3) * 0.5f) : Mathf.Clamp(0f, num2, num3));
				value.Up = up;
				value.Back = num;
				value.FadeDistance = Mathf.Max(cam.nearClipPlane, extent.Nearest * 0.75f);
			}
		}
	}
}
