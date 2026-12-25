using System;
using System.Reflection;
using EFT;
using EFT.NextObservedPlayer;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class WeaponFireTracker
    {
        private const int Capacity = 16;
        private const float MaxRecoilAge = 0.14f;
        private const float MaxFlashAge = 0.072f;
        private const float MaxFlashRange = 7.2f;
        private const float MaxFlashRangeSqr = MaxFlashRange * MaxFlashRange;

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

        private static readonly ShotRecord[] Ring = new ShotRecord[Capacity];
        private static int writeCursor;
        private static int sequenceCounter;
        private static bool installed;

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            installed = true;
            try
            {
                MethodInfo firearmShot = AccessTools.Method(typeof(Player.FirearmController), "InitiateShot");
                if (firearmShot != null)
                {
                    harmony.Patch(firearmShot, postfix: new HarmonyMethod(typeof(WeaponFireTracker), nameof(OnFirearmShot)));
                }
                MethodInfo observedShot = AccessTools.Method(typeof(ObservedPlayerHandsController), "InvokeShotEffects");
                if (observedShot != null)
                {
                    harmony.Patch(observedShot, postfix: new HarmonyMethod(typeof(WeaponFireTracker), nameof(OnObservedShot)));
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("WeaponFireTracker hook degraded gracefully: " + e.Message);
            }
        }

        internal static void Reset()
        {
            Array.Clear(Ring, 0, Ring.Length);
            writeCursor = 0;
        }

        private static void Record(int bodyId, Vector3 position, Vector3 direction, bool silenced)
        {
            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            int seq = ++sequenceCounter;
            Ring[writeCursor] = new ShotRecord
            {
                Sequence = seq,
                Frame = Time.frameCount,
                BodyId = bodyId,
                Position = position,
                Direction = dir,
                Time = Time.time,
                RecoilScale = silenced ? 0.70f : 1.0f,
                FlashIntensity = silenced ? 0.24f : 2.85f
            };
            writeCursor = (writeCursor + 1) & (Capacity - 1);
            FacialExpressionEngine.NotifyWeaponFired(bodyId);
            FacialExpressionEngine.NotifyNearbyShot(bodyId, position, silenced);
        }

        private static void OnFirearmShot(Player.FirearmController __instance, Vector3 shotDirection, Vector3 fireportPosition)
        {
            if (__instance == null) return;
            Player p = __instance._player;
            int bodyId = p != null && p.PlayerBody != null ? p.PlayerBody.GetInstanceID() : 0;
            bool silenced = false;
            try { silenced = __instance.IsSilenced; } catch { }
            Record(bodyId, fireportPosition, shotDirection, silenced);
        }

        private static void OnObservedShot(ObservedPlayerHandsController __instance, Vector3 shotPosition, Vector3 shotDirection)
        {
            if (__instance == null) return;
            ObservedPlayerView view = __instance.PlayerView;
            int bodyId = view != null && view.PlayerBody != null ? view.PlayerBody.GetInstanceID() : 0;
            Record(bodyId, shotPosition, shotDirection, false);
        }

        // Read-only view of the existing visual event ring. A distant actor's
        // event must not trigger the local appearance. No recoil data is consumed.
        internal static float SampleSurfacePulse(int bodyId,int firstFrame)
        {
            if (bodyId==0 || sequenceCounter==0) return 0;
            float now=Time.time;
            int frame=Time.frameCount;
            for (int i=1;i<=Capacity;++i)
            {
                var e=Ring[(writeCursor-i)&(Capacity-1)];
                if (e.Sequence==0 || e.Frame<firstFrame) break;
                float age=now-e.Time;
                if (age>MaxFlashAge) break;
                if (age<0 || e.BodyId!=bodyId) continue;
                float fade=e.Frame==frame || age<=.007f ? 1f : Mathf.Exp(-(age-.007f)*52f);
                return e.FlashIntensity*fade;
            }
            return 0;
        }

        internal static bool ConsumeRecoil(int bodyId, ref int lastSequence, out Vector3 worldImpulse)
        {
            worldImpulse = Vector3.zero;
            if (bodyId == 0 || sequenceCounter == lastSequence) return false;

            float now = Time.time;
            int newest = lastSequence;
            int hits = 0;
            for (int i = 0; i < Capacity; i++)
            {
                ShotRecord rec = Ring[i];
                if (rec.Sequence <= lastSequence) continue;
                if (rec.Sequence > newest) newest = rec.Sequence;
                if (rec.BodyId != bodyId) continue;
                float age = now - rec.Time;
                if (age < -0.01f || age > MaxRecoilAge) continue;

                Vector3 side = Vector3.Cross(Vector3.up, rec.Direction);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
                else side.Normalize();
                float sign = (rec.Sequence & 1) == 0 ? 1f : -1f;
                Vector3 kick = (-rec.Direction + Vector3.up * 0.34f + side * (0.08f * sign)).normalized;
                worldImpulse += kick * rec.RecoilScale;
                hits++;
            }
            lastSequence = newest;
            if (hits == 0) return false;
            float mag = worldImpulse.magnitude;
            if (mag > 1.85f) worldImpulse *= 1.85f / mag;
            return mag > 1e-4f;
        }

        internal static bool TrySampleMuzzleFlash(Vector3 receiverPos, out Vector3 lightPos, out Color linearColor, out float range, out float eyeSparkle)
        {
            lightPos = Vector3.zero;
            linearColor = Color.clear;
            range = MaxFlashRange;
            eyeSparkle = 0f;
            if (sequenceCounter == 0) return false;

            float now = Time.time;
            float bestScore = 0f;
            float totalEnergy = 0f;
            Vector3 weightedPos = Vector3.zero;
            for (int i = 0; i < Capacity; i++)
            {
                ShotRecord rec = Ring[i];
                if (rec.Sequence == 0) continue;
                float age = now - rec.Time;
                if (age < 0f || age > MaxFlashAge) continue;
                float distSqr = (rec.Position - receiverPos).sqrMagnitude;
                if (distSqr >= MaxFlashRangeSqr) continue;

                float k = distSqr / MaxFlashRangeSqr;
                float spatial = Mathf.Clamp01((1f - k) / 0.36f) / (1f + 18f * k);
                float temporal = age <= 0.007f ? 1f : Mathf.Exp(-(age - 0.007f) * 52f);
                float rawSource = rec.FlashIntensity * temporal;
                float incident = rawSource * spatial;
                if (incident <= 0.002f) continue;

                totalEnergy += rawSource * Mathf.Clamp01(spatial * 2.2f);
                weightedPos += rec.Position * incident;
                if (incident > bestScore) bestScore = incident;
            }
            if (bestScore <= 0.002f) return false;

            float weightNorm = 0f;
            for (int i = 0; i < Capacity; i++)
            {
                ShotRecord rec = Ring[i];
                if (rec.Sequence == 0) continue;
                float age = now - rec.Time;
                if (age < 0f || age > MaxFlashAge) continue;
                float distSqr = (rec.Position - receiverPos).sqrMagnitude;
                if (distSqr >= MaxFlashRangeSqr) continue;
                float k = distSqr / MaxFlashRangeSqr;
                float spatial = Mathf.Clamp01((1f - k) / 0.36f) / (1f + 18f * k);
                float temporal = age <= 0.007f ? 1f : Mathf.Exp(-(age - 0.007f) * 52f);
                float incident = rec.FlashIntensity * temporal * spatial;
                if (incident > 0.002f) weightNorm += incident;
            }
            lightPos = weightNorm > 1e-5f ? weightedPos / weightNorm : receiverPos;
            float sourceStrength = Mathf.Min(totalEnergy, 3.8f);
            linearColor = new Color(1.0f * sourceStrength, 0.56f * sourceStrength, 0.21f * sourceStrength, 1f);
            eyeSparkle = Mathf.Clamp01(bestScore * 0.75f);
            return true;
        }
    }
}
