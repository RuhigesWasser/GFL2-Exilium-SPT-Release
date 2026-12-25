using System;
using System.Reflection;
using EFT;
using EFT.NextObservedPlayer;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class WeaponFireTracker
{
	private struct ShotRecord
	{
		public int Sequence;

		public int Frame;

		public int BodyId;

		public Vector3 Position;

		public Vector3 Direction;

		public float Time;

		public float RecoilScale;

		public float FlashIntensity;
	}

	private const int Capacity = 16;

	private const float MaxRecoilAge = 0.14f;

	private const float MaxFlashAge = 0.072f;

	private const float MaxFlashRange = 7.2f;

	private const float MaxFlashRangeSqr = 51.839996f;

	private static readonly ShotRecord[] Ring = new ShotRecord[16];

	private static int writeCursor;

	private static int sequenceCounter;

	private static bool installed;

	internal static void Install(Harmony harmony)
	{
		if (installed || harmony == null)
		{
			return;
		}
		installed = true;
		try
		{
			MethodInfo methodInfo = AccessTools.Method(typeof(Player.FirearmController), "InitiateShot");
			if (methodInfo != null)
			{
				harmony.Patch(methodInfo, null, new HarmonyMethod(typeof(WeaponFireTracker), "OnFirearmShot"));
			}
			MethodInfo methodInfo2 = AccessTools.Method(typeof(ObservedPlayerHandsController), "InvokeShotEffects");
			if (methodInfo2 != null)
			{
				harmony.Patch(methodInfo2, null, new HarmonyMethod(typeof(WeaponFireTracker), "OnObservedShot"));
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("WeaponFireTracker hook degraded gracefully: " + ex.Message);
		}
	}

	internal static void Reset()
	{
		Array.Clear(Ring, 0, Ring.Length);
		writeCursor = 0;
	}

	private static void Record(int bodyId, Vector3 position, Vector3 direction, bool silenced)
	{
		Vector3 direction2 = ((direction.sqrMagnitude > 1E-06f) ? direction.normalized : Vector3.forward);
		int sequence = ++sequenceCounter;
		Ring[writeCursor] = new ShotRecord
		{
			Sequence = sequence,
			Frame = Time.frameCount,
			BodyId = bodyId,
			Position = position,
			Direction = direction2,
			Time = Time.time,
			RecoilScale = (silenced ? 0.7f : 1f),
			FlashIntensity = (silenced ? 0.24f : 2.85f)
		};
		writeCursor = (writeCursor + 1) & 0xF;
		FacialExpressionEngine.NotifyWeaponFired(bodyId);
		FacialExpressionEngine.NotifyNearbyShot(bodyId, position, silenced);
	}

	private static void OnFirearmShot(Player.FirearmController __instance, Vector3 shotDirection, Vector3 fireportPosition)
	{
		if (!(__instance == null))
		{
			Player player = __instance._player;
			int bodyId = ((player != null && player.PlayerBody != null) ? player.PlayerBody.GetInstanceID() : 0);
			bool silenced = false;
			try
			{
				silenced = __instance.IsSilenced;
			}
			catch
			{
			}
			Record(bodyId, fireportPosition, shotDirection, silenced);
		}
	}

	private static void OnObservedShot(ObservedPlayerHandsController __instance, Vector3 shotPosition, Vector3 shotDirection)
	{
		if (__instance != null)
		{
			ObservedPlayerView playerView = __instance._playerView;
			Record((playerView != null && playerView.PlayerBody != null) ? playerView.PlayerBody.GetInstanceID() : 0, shotPosition, shotDirection, silenced: false);
		}
	}

	internal static float SampleSurfacePulse(int bodyId, int firstFrame)
	{
		if (bodyId == 0 || sequenceCounter == 0)
		{
			return 0f;
		}
		float time = Time.time;
		int frameCount = Time.frameCount;
		for (int i = 1; i <= 16; i++)
		{
			ShotRecord shotRecord = Ring[(writeCursor - i) & 0xF];
			if (shotRecord.Sequence == 0 || shotRecord.Frame < firstFrame)
			{
				break;
			}
			float num = time - shotRecord.Time;
			if (num > 0.072f)
			{
				break;
			}
			if (!(num < 0f) && shotRecord.BodyId == bodyId)
			{
				float num2 = ((shotRecord.Frame == frameCount || num <= 0.007f) ? 1f : Mathf.Exp((0f - (num - 0.007f)) * 52f));
				return shotRecord.FlashIntensity * num2;
			}
		}
		return 0f;
	}

	internal static bool ConsumeRecoil(int bodyId, ref int lastSequence, out Vector3 worldImpulse)
	{
		worldImpulse = Vector3.zero;
		if (bodyId == 0 || sequenceCounter == lastSequence)
		{
			return false;
		}
		float time = Time.time;
		int num = lastSequence;
		int num2 = 0;
		for (int i = 0; i < 16; i++)
		{
			ShotRecord shotRecord = Ring[i];
			if (shotRecord.Sequence <= lastSequence)
			{
				continue;
			}
			if (shotRecord.Sequence > num)
			{
				num = shotRecord.Sequence;
			}
			if (shotRecord.BodyId != bodyId)
			{
				continue;
			}
			float num3 = time - shotRecord.Time;
			if (!(num3 < -0.01f) && !(num3 > 0.14f))
			{
				Vector3 vector = Vector3.Cross(Vector3.up, shotRecord.Direction);
				if (vector.sqrMagnitude < 0.0001f)
				{
					vector = Vector3.right;
				}
				else
				{
					vector.Normalize();
				}
				float num4 = (((shotRecord.Sequence & 1) == 0) ? 1f : (-1f));
				Vector3 normalized = (-shotRecord.Direction + Vector3.up * 0.34f + vector * (0.08f * num4)).normalized;
				worldImpulse += normalized * shotRecord.RecoilScale;
				num2++;
			}
		}
		lastSequence = num;
		if (num2 == 0)
		{
			return false;
		}
		float magnitude = worldImpulse.magnitude;
		if (magnitude > 1.85f)
		{
			worldImpulse *= 1.85f / magnitude;
		}
		return magnitude > 0.0001f;
	}

	internal static bool TrySampleMuzzleFlash(Vector3 receiverPos, out Vector3 lightPos, out Color linearColor, out float range, out float eyeSparkle)
	{
		lightPos = Vector3.zero;
		linearColor = Color.clear;
		range = 7.2f;
		eyeSparkle = 0f;
		if (sequenceCounter == 0)
		{
			return false;
		}
		float time = Time.time;
		float num = 0f;
		float num2 = 0f;
		Vector3 zero = Vector3.zero;
		for (int i = 0; i < 16; i++)
		{
			ShotRecord shotRecord = Ring[i];
			if (shotRecord.Sequence == 0)
			{
				continue;
			}
			float num3 = time - shotRecord.Time;
			if (num3 < 0f || num3 > 0.072f)
			{
				continue;
			}
			float sqrMagnitude = (shotRecord.Position - receiverPos).sqrMagnitude;
			if (sqrMagnitude >= 51.839996f)
			{
				continue;
			}
			float num4 = sqrMagnitude / 51.839996f;
			float num5 = Mathf.Clamp01((1f - num4) / 0.36f) / (1f + 18f * num4);
			float num6 = ((num3 <= 0.007f) ? 1f : Mathf.Exp((0f - (num3 - 0.007f)) * 52f));
			float num7 = shotRecord.FlashIntensity * num6;
			float num8 = num7 * num5;
			if (!(num8 <= 0.002f))
			{
				num2 += num7 * Mathf.Clamp01(num5 * 2.2f);
				zero += shotRecord.Position * num8;
				if (num8 > num)
				{
					num = num8;
				}
			}
		}
		if (num <= 0.002f)
		{
			return false;
		}
		float num9 = 0f;
		for (int j = 0; j < 16; j++)
		{
			ShotRecord shotRecord2 = Ring[j];
			if (shotRecord2.Sequence == 0)
			{
				continue;
			}
			float num10 = time - shotRecord2.Time;
			if (num10 < 0f || num10 > 0.072f)
			{
				continue;
			}
			float sqrMagnitude2 = (shotRecord2.Position - receiverPos).sqrMagnitude;
			if (!(sqrMagnitude2 >= 51.839996f))
			{
				float num11 = sqrMagnitude2 / 51.839996f;
				float num12 = Mathf.Clamp01((1f - num11) / 0.36f) / (1f + 18f * num11);
				float num13 = ((num10 <= 0.007f) ? 1f : Mathf.Exp((0f - (num10 - 0.007f)) * 52f));
				float num14 = shotRecord2.FlashIntensity * num13 * num12;
				if (num14 > 0.002f)
				{
					num9 += num14;
				}
			}
		}
		lightPos = ((num9 > 1E-05f) ? (zero / num9) : receiverPos);
		float num15 = Mathf.Min(num2, 3.8f);
		linearColor = new Color(1f * num15, 0.56f * num15, 0.21f * num15, 1f);
		eyeSparkle = Mathf.Clamp01(num * 0.75f);
		return true;
	}
}
