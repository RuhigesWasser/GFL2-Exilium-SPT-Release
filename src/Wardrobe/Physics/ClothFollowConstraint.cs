using System;
using System.Collections.Generic;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class SecondaryPhysics
    {

        private static bool TryParseDenseClothGridCoord(string name, out string groupKey, out int col, out int row)
        {
            groupKey = null; col = 0; row = 0;
            if (string.IsNullOrEmpty(name) || !name.StartsWith("PhysRig_", StringComparison.Ordinal))
                return false;
            int cIdx = name.IndexOf("_C", 8, StringComparison.Ordinal);
            if (cIdx <= 8) return false;
            int rIdx = name.IndexOf("_R", cIdx + 2, StringComparison.Ordinal);
            if (rIdx <= cIdx + 2 || rIdx + 2 >= name.Length) return false;
            if (!int.TryParse(name.Substring(cIdx + 2, rIdx - (cIdx + 2)), out col) ||
                !int.TryParse(name.Substring(rIdx + 2), out row))
                return false;
            groupKey = name.Substring(8, cIdx - 8);
            return groupKey.Length > 0;
        }

        private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            return v.sqrMagnitude > 1e-6f ? v.normalized : fallback;
        }

        private static float SoftTanhLimit(float val, float maxPos, float maxNeg)
        {
            if (val >= 0f)
                return maxPos > 1e-6f ? maxPos * (float)Math.Tanh(val / maxPos) : 0f;
            float neg = Mathf.Abs(maxNeg);
            return neg > 1e-6f ? -neg * (float)Math.Tanh(-val / neg) : 0f;
        }

        private void StepDrivenGarmentInertia(float dt, bool fullDetail, bool isVmd, bool isDead)
        {
            if (drivenGarmentLag == null || drivenGarmentLag.Length == 0) return;

            bool active = !isDead && (fullDetail || portrait || isVmd);
            const float omega = 22f;
            const float zeta = 0.78f;
            const float a = zeta * omega;
            float wd = omega * Mathf.Sqrt(1f - zeta * zeta);
            const float maxLagRad = 6.0f * Mathf.Deg2Rad;

            for (int i = 0; i < drivenGarmentLag.Length; i++)
            {
                ref var g = ref drivenGarmentLag[i];
                Transform tr = proxy[g.BoneIndex];
                Quaternion targetRot = tr.rotation;

                if (!active || !g.HasState || dt <= 0.0001f || Quaternion.Angle(g.PrevTargetWorldRot, targetRot) > 65f)
                {
                    g.PrevTargetWorldRot = targetRot;
                    g.LagRotRad = Vector3.zero;
                    g.LagAngVel = Vector3.zero;
                    g.HasState = active;
                    continue;
                }

                Quaternion stepQ = targetRot * Quaternion.Inverse(g.PrevTargetWorldRot);
                if (stepQ.w < 0f) stepQ = new Quaternion(-stepQ.x, -stepQ.y, -stepQ.z, -stepQ.w);
                g.PrevTargetWorldRot = targetRot;

                Vector3 stepVec = new Vector3(stepQ.x, stepQ.y, stepQ.z);
                float sinHalf = stepVec.magnitude;
                if (sinHalf > 1e-6f)
                {
                    float stepRad = Mathf.Min(0.35f, 2f * Mathf.Atan2(sinHalf, Mathf.Max(0f, stepQ.w)));
                    g.LagRotRad -= (stepVec / sinHalf) * (stepRad * 0.58f);
                }

                float safeDt = Mathf.Clamp(dt, 0.0005f, 0.045f);
                float exp = Mathf.Exp(-a * safeDt);
                float c = Mathf.Cos(wd * safeDt);
                float s = Mathf.Sin(wd * safeDt);
                Vector3 B = (g.LagAngVel + a * g.LagRotRad) / wd;
                Vector3 nextDisp = exp * (g.LagRotRad * c + B * s);
                Vector3 nextVel = exp * (g.LagAngVel * c - (a * B + wd * g.LagRotRad) * s);

                if (nextDisp.sqrMagnitude < 1e-10f && nextVel.sqrMagnitude < 1e-8f)
                {
                    g.LagRotRad = Vector3.zero;
                    g.LagAngVel = Vector3.zero;
                    continue;
                }

                g.LagRotRad = nextDisp;
                g.LagAngVel = nextVel;

                float mag = nextDisp.magnitude;
                if (mag > 1e-5f)
                {
                    float limitedRad = maxLagRad * (float)Math.Tanh(mag / maxLagRad);
                    tr.rotation = (Quaternion.AngleAxis(limitedRad * Mathf.Rad2Deg, nextDisp / mag) * targetRot).normalized;
                }
            }
        }
    }
}
