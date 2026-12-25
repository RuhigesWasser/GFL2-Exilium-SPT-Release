using System;
using Tarkov.CharacterRendering;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering;

internal sealed class ReceiverFrame : IDisposable
{
	private struct View
	{
		internal int Frame;

		internal int W;

		internal int H;

		internal int Target;

		internal int SunId;

		internal double Time;

		internal Vector3 Position;

		internal Vector3 Sun;

		internal Quaternion Rotation;

		internal Matrix4x4 Stable;

		internal Matrix4x4 InverseView;

		internal Matrix4x4 ViewMatrix;

		internal float Near;

		internal float Far;

		internal float Fov;

		internal bool Valid;

		internal bool CanFollow(View prev)
		{
			if (Valid && prev.Valid && Frame == prev.Frame + 1 && Time >= prev.Time && Time - prev.Time < 0.24 && Target == prev.Target && SunId == prev.SunId && W == prev.W && H == prev.H && (prev.Position - Position).sqrMagnitude < 0.8f && Quaternion.Angle(prev.Rotation, Rotation) < 13f && Mathf.Abs(prev.Near - Near) < 1E-05f && Mathf.Abs(prev.Far - Far) < 0.02f && Mathf.Abs(prev.Fov - Fov) < 2f)
			{
				return Vector3.Dot(prev.Sun, Sun) > 0.993f;
			}
			return false;
		}
	}

	private struct Pose
	{
		internal int Frame;

		internal Vector3 Body;

		internal Vector3 Head;

		internal Vector3 Left;

		internal Vector3 Right;

		internal Vector3 Forward;

		internal Quaternion HeadRotation;

		internal Quaternion LeftRotation;

		internal Quaternion RightRotation;

		internal bool Hands;

		internal bool FirstPerson;
	}

	private struct Track
	{
		internal SubjectEnvironment Subject;

		internal Pose Last;

		internal Pose Prior;
	}

	internal const int Width = 14;

	internal const int Capacity = 27;

	// Head rows are temporary copies. All real actors register first and keep
    // their own motion history, regardless of available spare rows.
    private readonly int[] headRows = new int[Capacity+1];
    private int spare;
    private readonly Track[] tracks = new Track[28];

	private readonly Color[] rows = new Color[392];

	private View last;

	private View prior;

	private View current;

	private Matrix4x4 firstClip;

	private Matrix4x4 secondClip;

	private bool continuous;

	private int sameFrame = -1;

	private readonly Texture2D table;

	internal bool Ready { get; private set; }

	internal Texture Data => table;

	internal float Weight { get; private set; }

	internal bool UseLowLight { get; private set; }

	internal ReceiverFrame()
	{
		table = new Texture2D(14, 28, TextureFormat.RGBAFloat, mipChain: false, linear: true)
		{
			name = "GFL2 current and previous receiver views",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Point
		};
	}

	private static bool Perspective(Matrix4x4 p)
	{
		if (p.m00 > 0.0001f && p.m11 > 0.0001f && Mathf.Abs(p.m32 + 1f) < 1E-05f && Mathf.Abs(p.m33) < 1E-05f)
		{
			return Mathf.Abs(p.m01) + Mathf.Abs(p.m10) + Mathf.Abs(p.m20) + Mathf.Abs(p.m21) + Mathf.Abs(p.m03) + Mathf.Abs(p.m13) < 1E-05f;
		}
		return false;
	}

	private Matrix4x4 HistoryProjection(View prev, int index)
	{
		Matrix4x4 matrix4x = prev.ViewMatrix * current.InverseView;
		Vector3 vector = prev.ViewMatrix.MultiplyVector(current.Position - prev.Position);
		matrix4x.SetColumn(3, new Vector4(vector.x, vector.y, vector.z, 1f));
		Matrix4x4 matrix4x2 = prev.Stable * matrix4x;
		rows[index] = matrix4x2.GetRow(0);
		rows[index + 1] = matrix4x2.GetRow(1);
		rows[index + 2] = matrix4x2.GetRow(3);
		return prev.Stable * prev.ViewMatrix;
	}

	internal void Begin(Camera cam, int w, int h, Light sun, bool hasMask, bool useLowLight)
	{
		UseLowLight = useLowLight;
        spare = Capacity;
        Array.Clear(headRows, 0, headRows.Length);
		Ready = false;
		Matrix4x4 nonJitteredProjectionMatrix = cam.nonJitteredProjectionMatrix;
		Matrix4x4 projectionMatrix = cam.projectionMatrix;
		Transform transform = cam.transform;
		current = new View
		{
			W = w,
			H = h,
			Frame = Time.frameCount,
			Time = Time.unscaledTimeAsDouble,
			Position = transform.position,
			Rotation = transform.rotation,
			Sun = ((sun != null) ? (-sun.transform.forward) : Vector3.zero),
			SunId = ((sun != null) ? sun.GetInstanceID() : 0),
			Stable = nonJitteredProjectionMatrix,
			InverseView = cam.cameraToWorldMatrix,
			ViewMatrix = cam.worldToCameraMatrix,
			Near = cam.nearClipPlane,
			Far = cam.farClipPlane,
			Fov = cam.fieldOfView,
			Target = (cam.targetTexture ? cam.targetTexture.GetInstanceID() : 0),
			Valid = (BattleLighting.Reproject && hasMask && sun != null && !cam.orthographic && !cam.stereoEnabled && Perspective(projectionMatrix) && Perspective(nonJitteredProjectionMatrix) && SystemInfo.usesReversedZBuffer && Time.frameCount != sameFrame)
		};
		sameFrame = current.Frame;
		continuous = current.CanFollow(last) && last.CanFollow(prior);
		Weight = 0f;
		if (Perspective(projectionMatrix) && SystemInfo.usesReversedZBuffer && !cam.orthographic)
		{
			rows[0] = new Color(1f / projectionMatrix.m00, 1f / projectionMatrix.m11, projectionMatrix.m02 / projectionMatrix.m00, projectionMatrix.m12 / projectionMatrix.m11);
			rows[8] = new Color(1f / (float)w, 1f / (float)h, 1f / current.Far, 1f / current.Near - 1f / current.Far);
		}
		else
		{
			rows[8] = Color.clear;
		}
		if (continuous)
		{
			rows[1] = new Color(nonJitteredProjectionMatrix.m00, nonJitteredProjectionMatrix.m11, 0f - nonJitteredProjectionMatrix.m02, 0f - nonJitteredProjectionMatrix.m12);
			firstClip = HistoryProjection(last, 2);
			secondClip = HistoryProjection(prior, 5);
			Weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.24f, (float)(current.Time - prior.Time)));
		}
		rows[13] = Color.clear;
	}

	private static Color Shift(Matrix4x4 clip, Vector3 delta, float confidence)
	{
		Vector4 vector = clip * new Vector4(delta.x, delta.y, delta.z, 0f);
		return new Color(vector.x, vector.y, vector.w, confidence);
	}

	private void Pair(int offset, Vector3 now, Vector3 previous, Vector3 old, float confidence)
	{
		rows[offset] = Shift(firstClip, previous - now, confidence);
		rows[offset + 1] = Shift(secondClip, old - now, confidence);
	}

	private Color ViewPoint(Vector3 p)
	{
		Vector3 vector = current.ViewMatrix.MultiplyVector(p - current.Position);
		return new Color(vector.x, vector.y, vector.z, 1f);
	}

	private static float Limit(float magnitude, float low, float high)
	{
		return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(low, high, magnitude));
	}

	internal int Register(SubjectEnvironment state)
	{
		int num = 0;
		int num2 = 0;
		for (int i = 1; i <= 27; i++)
		{
			ref Track reference = ref tracks[i];
			if (reference.Subject == state)
			{
				num = i;
				break;
			}
			if (num2 == 0 && (reference.Subject == null || reference.Last.Frame < current.Frame - 1))
			{
				num2 = i;
			}
		}
		if (num == 0)
		{
			if (num2 == 0)
			{
				return 0;
			}
			num = num2;
			tracks[num] = new Track
			{
				Subject = state
			};
		}
		ref Track reference2 = ref tracks[num];
		if (reference2.Last.Frame == current.Frame && current.Frame != 0)
		{
			return num;
		}
		ICharacterRenderAnchor anchor = state.Anchor;
		Transform lightHead = anchor.LightHead;
		Pose pose = new Pose
		{
			Frame = current.Frame,
			Body = anchor.ShadowCenter,
			Head = (lightHead ? lightHead.position : anchor.ShadowCenter),
			HeadRotation = (lightHead ? lightHead.rotation : Quaternion.identity),
			Forward = anchor.Direction(Vector3.forward),
			FirstPerson = (state.IsLocal && state.OwnerPlayer != null && state.OwnerPlayer.FirstPersonPointOfView)
		};
		if (pose.FirstPerson)
		{
			PlayerBones playerBones = state.OwnerPlayer.PlayerBones;
			Transform transform = playerBones?.LeftPalm;
			Transform transform2 = playerBones?.RightPalm;
			if ((bool)transform && (bool)transform2)
			{
				pose.Hands = true;
				pose.Left = transform.position;
				pose.Right = transform2.position;
				pose.LeftRotation = transform.rotation;
				pose.RightRotation = transform2.rotation;
			}
		}
		Pose pose2 = reference2.Last;
		Pose pose3 = reference2.Prior;
		int num3 = num * 14;
		bool flag = continuous && pose2.Frame == last.Frame && pose3.Frame == prior.Frame && pose2.FirstPerson == pose.FirstPerson && pose3.FirstPerson == pose.FirstPerson;
		Color measuredBounceFill = state.MeasuredBounceFill;
		rows[num3] = new Color(measuredBounceFill.r, measuredBounceFill.g, measuredBounceFill.b, flag ? 1f : 0f);
		rows[num3 + 11] = (lightHead ? ViewPoint(pose.Head) : Color.clear);
		Color paintedSun = state.PaintedSun;
		if (UseLowLight)
		{
			paintedSun *= state.KeySupport;
		}
		paintedSun.a = BattleLighting.StrandShare(state);
		rows[num3 + 12] = paintedSun;
		rows[num3 + 13] = new Color(state.LocalSupport, Mathf.Clamp01(state.Sky), 0f, 0f);
		if (flag)
		{
			float magnitude = Vector3.Angle(pose.Forward, pose2.Forward);
			float confidence = Limit((pose.Body - pose2.Body).magnitude, 0.05f, 0.3f) * Limit(magnitude, 2f, 18f);
			float confidence2 = Limit((pose.Head - pose2.Head).magnitude, 0.05f, 0.28f) * Limit(Quaternion.Angle(pose.HeadRotation, pose2.HeadRotation), 1.5f, 14f);
			if ((pose2.Body - pose3.Body).sqrMagnitude > 0.09f || Vector3.Angle(pose2.Forward, pose3.Forward) > 18f)
			{
				confidence = 0f;
			}
			if ((pose2.Head - pose3.Head).sqrMagnitude > 0.0784f || Quaternion.Angle(pose2.HeadRotation, pose3.HeadRotation) > 14f)
			{
				confidence2 = 0f;
			}
			Pair(num3 + 1, pose.Body, pose2.Body, pose3.Body, confidence);
			Pair(num3 + 3, pose.Head, pose2.Head, pose3.Head, confidence2);
			bool flag2 = pose.Hands && pose2.Hands && pose3.Hands;
			rows[num3 + 9] = (flag2 ? ViewPoint(pose.Left) : Color.clear);
			rows[num3 + 10] = (flag2 ? ViewPoint(pose.Right) : Color.clear);
			if (flag2)
			{
				float confidence3 = Limit(Quaternion.Angle(pose.LeftRotation, pose2.LeftRotation), 1f, 9f) * Limit((pose.Left - pose2.Left).magnitude, 0.03f, 0.2f);
				float confidence4 = Limit(Quaternion.Angle(pose.RightRotation, pose2.RightRotation), 1f, 9f) * Limit((pose.Right - pose2.Right).magnitude, 0.03f, 0.2f);
				if ((pose2.Left - pose3.Left).sqrMagnitude > 0.040000003f || Quaternion.Angle(pose2.LeftRotation, pose3.LeftRotation) > 9f)
				{
					confidence3 = 0f;
				}
				if ((pose2.Right - pose3.Right).sqrMagnitude > 0.040000003f || Quaternion.Angle(pose2.RightRotation, pose3.RightRotation) > 9f)
				{
					confidence4 = 0f;
				}
				Pair(num3 + 5, pose.Left, pose2.Left, pose3.Left, confidence3);
				Pair(num3 + 7, pose.Right, pose2.Right, pose3.Right, confidence4);
			}
		}
		reference2.Prior = pose2;
		reference2.Last = pose;
		return num;
	}

	internal int HeadRow(int actor, Color bounce)
    {
        if (actor == 0 || !(bounce.g > 0f)) return actor;
        if (headRows[actor] != 0) return headRows[actor];
        while (spare > 0 && tracks[spare].Subject != null) --spare;
        if (spare == 0) return actor;
        int row = spare--;
        Array.Copy(rows, actor * Width, rows, row * Width, Width);
        rows[row * Width] += bounce; // alpha is zero, preserving history confidence
        return headRows[actor] = row;
    }

    internal float StrandShare(SubjectEnvironment subject)
	{
		if (!Ready)
		{
			return 0f;
		}
		for (int i = 1; i <= 27; i++)
		{
			if (tracks[i].Subject == subject)
			{
				return rows[i * 14 + 12].a;
			}
		}
		return 0f;
	}

	internal void Publish()
	{
		for (int i = 1; i <= 27; i++)
		{
			if (tracks[i].Subject != null && tracks[i].Last.Frame != current.Frame)
			{
				tracks[i] = default(Track);
			}
		}
		table.SetPixels(rows);
		table.Apply(updateMipmaps: false, makeNoLongerReadable: false);
		prior = last;
		last = current;
		Ready = true;
	}

	internal void Break()
	{
		last = (prior = default(View));
		Weight = 0f;
		Ready = false;
		Array.Clear(tracks, 0, tracks.Length);
	}

	public void Dispose()
	{
		if ((bool)table)
		{
			UnityEngine.Object.Destroy(table);
		}
	}
}
