using System;
using System.Collections.Generic;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class SecondaryPhysics
    {

        private ChestSpring[] BuildChestSprings()
        {
            var list = new List<ChestSpring>(2);
            var rootIndices = new List<int>(2);
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i].Driver >= 0 || source[i].Parent < 0) continue;
                if (source[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                if (!SecondaryRigClassifier.IsBreastBone(source[i].Name)) continue;
                if (detachedMount != null && (proxy[i] == detachedMount || proxy[i].IsChildOf(detachedMount)))
                    continue;
                rootIndices.Add(i);
            }

            for (int r = 0; r < rootIndices.Count; r++)
            {
                int i = rootIndices[r];
                int p = source[i].Parent;
                Matrix4x4 loc = source[p].EffectiveBind * source[i].EffectiveRest;
                string lowName = (source[i].Name ?? string.Empty).ToLowerInvariant();
                float side = lowName.EndsWith("_l", StringComparison.Ordinal) || lowName.Contains("_l_") || source[i].EffectiveRest.m03 < -0.005f
                    ? -1f
                    : 1f;

                // Collect soft-tissue sub-bones directly parented under Chest_L / Chest_R (87/172 skins incl. Helen/Sextans)
                var subs = new List<ChestSubBone>(3);
                for (int c = 0; c < source.Length; c++)
                {
                    if (source[c].Parent != i || source[c].Driver >= 0) continue;
                    if (source[c].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                    string cLow = (source[c].Name ?? string.Empty).ToLowerInvariant();
                    if (cLow.Contains("cloth") || cLow.Contains("armor") || cLow.Contains("ribbon") || cLow.Contains("_fix"))
                        continue;

                    BreastSubRole role;
                    if (cLow.Contains("upper") || cLow.Contains("up") || cLow.Contains("top"))
                        role = BreastSubRole.Upper;
                    else if (cLow.Contains("down") || cLow.Contains("low") || cLow.Contains("bot"))
                        role = BreastSubRole.Down;
                    else if (cLow.Contains("mid") || cLow.Contains("center") || cLow.Contains("front"))
                        role = BreastSubRole.Middle;
                    else
                        continue;

                    Matrix4x4 cLoc = source[i].EffectiveBind * source[c].EffectiveRest;
                    subs.Add(new ChestSubBone
                    {
                        BoneIndex = c,
                        Role = role,
                        RestLocalPos = new Vector3(cLoc.m03, cLoc.m13, cLoc.m23),
                        RestLocalRot = cLoc.rotation.normalized,
                        RestLocalScale = cLoc.lossyScale.sqrMagnitude > 1e-4f ? cLoc.lossyScale : Vector3.one,
                        ParentRight = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.right), Vector3.right),
                        ParentUp = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.up), Vector3.up),
                        ParentFwd = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.forward), Vector3.forward),
                        BoneRight = SafeNormalize(source[c].EffectiveBind.MultiplyVector(Vector3.right), Vector3.right),
                        BoneUp = SafeNormalize(source[c].EffectiveBind.MultiplyVector(Vector3.up), Vector3.up),
                        BoneFwd = SafeNormalize(source[c].EffectiveBind.MultiplyVector(Vector3.forward), Vector3.forward)
                    });
                }

                list.Add(new ChestSpring
                {
                    BoneIndex = i,
                    SideSign = side,
                    FreqScale = side < 0f ? 0.96f : 1.04f,
                    RestLocalPos = new Vector3(loc.m03, loc.m13, loc.m23),
                    RestLocalRot = loc.rotation.normalized,
                    ParentRight = SafeNormalize(source[p].EffectiveBind.MultiplyVector(Vector3.right), Vector3.right),
                    ParentUp = SafeNormalize(source[p].EffectiveBind.MultiplyVector(Vector3.up), Vector3.up),
                    ParentFwd = SafeNormalize(source[p].EffectiveBind.MultiplyVector(Vector3.forward), Vector3.forward),
                    BoneRight = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.right), Vector3.right),
                    BoneUp = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.up), Vector3.up),
                    BoneFwd = SafeNormalize(source[i].EffectiveBind.MultiplyVector(Vector3.forward), Vector3.forward),
                    SubBones = subs.Count > 0 ? subs.ToArray() : Array.Empty<ChestSubBone>()
                });
            }
            return list.ToArray();
        }

        private void ResetChestSpringsToRest()
        {
            for (int i = 0; i < chestSprings.Length; i++)
            {
                ref var sp = ref chestSprings[i];
                sp.Disp = Vector3.zero;
                sp.Vel = Vector3.zero;
                sp.SubDisp = Vector3.zero;
                sp.SubVel = Vector3.zero;
                proxy[sp.BoneIndex].localPosition = sp.RestLocalPos;
                proxy[sp.BoneIndex].localRotation = sp.RestLocalRot;
                for (int s = 0; s < sp.SubBones.Length; s++)
                {
                    ref var sub = ref sp.SubBones[s];
                    proxy[sub.BoneIndex].localPosition = sub.RestLocalPos;
                    proxy[sub.BoneIndex].localRotation = sub.RestLocalRot;
                    proxy[sub.BoneIndex].localScale = sub.RestLocalScale;
                }
            }
            smoothDriveAccel = Vector3.zero;
            breastZeroed = true;
        }

        internal void ResetState()
        {
            wIdle = 1f; wWalk = 0f; wRun = 0f; wCrouch = 0f;
            hasPrevTorso = false;
            hasPrevTorsoVel = false;
            prevTorsoVel = Vector3.zero;
            smoothDriveAccel = Vector3.zero;
            if (drivenGarmentLag != null)
            {
                for (int i = 0; i < drivenGarmentLag.Length; i++)
                {
                    drivenGarmentLag[i].HasState = false;
                    drivenGarmentLag[i].LagRotRad = Vector3.zero;
                    drivenGarmentLag[i].LagAngVel = Vector3.zero;
                }
            }
            hem?.Reset();
            solver?.ResetDynamics();
            ResetChestSpringsToRest();
            lastClockTime = portrait ? Time.unscaledTime : Time.time;
        }

        private void StepChestSprings(float dt, bool fullDetail, float moveSpeed, float sprintBlend, bool isVmd)
        {
            if (chestSprings.Length == 0 || chestIdx < 0) return;

            float intensity = Mathf.Clamp(BreastIntensity, 0f, 1.5f);
            // Solid rigid steel/ballistic chestplates (e.g. Helen base cuirass, Voymastina base mech armor,
            // OTs-14 base metal chestplate, Alva/Papasha hard plate rigs) must stay 100% rigid — zero rubber-metal jiggle!
            if (intensity <= 0.001f || (bust.HasBreasts && bust.RigidFrontCoverFactor >= 0.95f) || (!fullDetail && !portrait && !isVmd))
            {
                if (!breastZeroed) ResetChestSpringsToRest();
                hasPrevTorso = false;
                hasPrevTorsoVel = false;
                return;
            }

            Transform chestTr = proxy[chestIdx];
            Vector3 curPos = chestTr.position;
            Quaternion curRot = chestTr.rotation;

            // Exact live anatomical chest basis in world space via EffectiveBind (invariant across all 172 Maya/Max rigs)
            Matrix4x4 chestAnatWorld = chestTr.localToWorldMatrix * source[chestIdx].EffectiveBind;
            Vector3 anatRight = SafeNormalize(chestAnatWorld.MultiplyVector(Vector3.right), holder.right);
            Vector3 anatUp = SafeNormalize(chestAnatWorld.MultiplyVector(Vector3.up), holder.up);
            Vector3 anatFwd = SafeNormalize(chestAnatWorld.MultiplyVector(Vector3.forward), holder.forward);

            float safeDt = Mathf.Clamp(dt, 0.0005f, 0.045f);
            Vector3 rawAccel = Vector3.zero;

            if (!hasPrevTorso || (curPos - prevTorsoPos).sqrMagnitude > 0.49f || Quaternion.Angle(curRot, prevTorsoRot) > 65f)
            {
                prevTorsoPos = curPos;
                prevTorsoRot = curRot;
                prevTorsoVel = Vector3.zero;
                smoothDriveAccel = Vector3.zero;
                hasPrevTorso = true;
                hasPrevTorsoVel = false;
            }
            else if (dt > 0.0002f)
            {
                Vector3 curVel = (curPos - prevTorsoPos) / safeDt;
                if (curVel.sqrMagnitude > 144f) curVel = curVel.normalized * 12f;

                if (hasPrevTorsoVel)
                {
                    Vector3 worldAccel = (curVel - prevTorsoVel) / safeDt;
                    float aMag = worldAccel.magnitude;
                    if (aMag > 36f) worldAccel *= (36f / aMag);

                    // Pure inertial acceleration opposing torso motion (captures real footsteps, landings, crouch, VMD bounce!)
                    rawAccel = new Vector3(
                        -Vector3.Dot(worldAccel, anatRight),
                        -Vector3.Dot(worldAccel, anatUp),
                        -Vector3.Dot(worldAccel, anatFwd));
                }

                // Angular turn / pitch inertia (smooth sway on raid turns, aiming, VMD spins, & preview turntable drag!)
                Quaternion dq = curRot * Quaternion.Inverse(prevTorsoRot);
                dq.ToAngleAxis(out float angDeg, out Vector3 angAxis);
                if (angDeg > 180f) angDeg -= 360f;
                if (Mathf.Abs(angDeg) > 0.01f && !float.IsNaN(angAxis.x) && angAxis.sqrMagnitude > 1e-6f)
                {
                    Vector3 omegaWorld = angAxis.normalized * (angDeg * Mathf.Deg2Rad / safeDt);
                    float yawVel = Mathf.Clamp(Vector3.Dot(omegaWorld, anatUp), -9f, 9f);
                    float pitchVel = Mathf.Clamp(Vector3.Dot(omegaWorld, anatRight), -9f, 9f);
                    float rollVel = Mathf.Clamp(Vector3.Dot(omegaWorld, anatFwd), -9f, 9f);
                    rawAccel.x += -yawVel * 0.56f + rollVel * 0.24f;
                    rawAccel.y += pitchVel * 0.46f;
                    rawAccel.z += Mathf.Min(2.0f, yawVel * yawVel * 0.045f);
                }

                prevTorsoVel = curVel;
                hasPrevTorsoVel = true;
                prevTorsoPos = curPos;
                prevTorsoRot = curRot;
            }

            // Velvety low-pass on raw frame-diff acceleration (eliminates quantized animation spikes while keeping full bounce!)
            float accelAlpha = 1f - Mathf.Exp(-safeDt * 28f);
            smoothDriveAccel = Vector3.Lerp(smoothDriveAccel, rawAccel, accelAlpha);

            // Real gravity-tilt sag delta relative to upright rest (0.000 at upright idle; natural forward/side sag when leaning!)
            Vector3 gravInChest = new Vector3(
                Vector3.Dot(Vector3.down, anatRight),
                Vector3.Dot(Vector3.down, anatUp) + 1.0f, // 0 at upright (anatUp == +Y), >0 when leaning/tilting
                Vector3.Dot(Vector3.down, anatFwd));
            Vector3 gravShiftAccel = new Vector3(gravInChest.x * 1.45f, gravInChest.y * 0.55f, Mathf.Max(-0.45f, gravInChest.z) * 1.65f);

            // Volume & real-armor calibration (no false dampening from necklaces/chest flowers!)
            float vol = bust.HasBreasts ? bust.VolumeFactor : 0.78f;
            float cover = bust.HasBreasts ? bust.RigidFrontCoverFactor : 0f;
            float coverDamp = Mathf.Lerp(1.0f, 0.42f, cover);
            float effScale = vol * coverDamp * intensity;

            // Authentic GFL2 / Daiyan lush soft-tissue frequency & damping:
            //   Heavy bust (Helen, vol~1.38) -> omega = 10.2 rad/s (1.62 Hz), zeta = 0.19 (slow, heavy, silky 2-3 wave settle!)
            //   Petite bust (Florence)       -> omega = 16.0 rad/s (2.55 Hz), zeta = 0.33 (crisp, natural, subtle!)
            float volT = Mathf.Clamp01((vol - 0.30f) / 1.02f);
            float baseOmega = Mathf.Lerp(16.0f, 10.2f, volT);
            float baseZeta = Mathf.Lerp(0.33f, 0.19f, volT);
            float vmdBoost = isVmd ? 1.15f : 1.0f;

            // Smooth asymptotic soft-limit scales (tanh cushions approaches softly — ZERO brick-wall slamming!)
            float softY = Mathf.Clamp(0.0115f * effScale * vmdBoost, 0.0022f, 0.0175f);
            float softX = Mathf.Clamp(0.0080f * effScale * vmdBoost, 0.0014f, 0.0125f);
            float softFwd = Mathf.Clamp(0.0068f * effScale * vmdBoost, 0.0012f, 0.0105f);
            if (cover > 0.15f)
            {
                float gapLimit = Mathf.Max(0.0012f, bust.FrontCoverGap * 0.45f);
                softFwd = Mathf.Min(softFwd, Mathf.Lerp(softFwd, gapLimit, cover));
            }
            float softBack = Mathf.Min(0.0032f, softFwd * 0.48f);

            float maxPitchDown = Mathf.Clamp(12.5f * effScale * vmdBoost, 2.2f, 16.8f);
            float maxPitchUp = Mathf.Clamp(10.0f * effScale * vmdBoost, 1.8f, 13.8f);
            float maxYawDeg = Mathf.Clamp(7.8f * effScale * vmdBoost, 1.4f, 11.0f);

            int substeps = safeDt > 0.014f ? 2 : 1;
            float h = safeDt / substeps;

            bool anyMoved = false;
            for (int i = 0; i < chestSprings.Length; i++)
            {
                ref var sp = ref chestSprings[i];
                float omega = baseOmega * sp.FreqScale;
                float k = omega * omega;
                float c = 2f * baseZeta * omega;

                // Stage 2 coupled gelatin wave oscillator (clean 60-80ms soft-tissue ripple, zero resonant overshoot!)
                float omegaSub = omega * 0.90f;
                float kSub = omegaSub * omegaSub;
                float cSub = 2f * Mathf.Clamp(baseZeta * 1.48f, 0.28f, 0.58f) * omegaSub;

                Vector3 drive = new Vector3(
                    (smoothDriveAccel.x + gravShiftAccel.x) * 0.34f,
                    (smoothDriveAccel.y + gravShiftAccel.y) * 0.48f,
                    (smoothDriveAccel.z + gravShiftAccel.z) * 0.28f
                ) * (effScale * vmdBoost);

                for (int step = 0; step < substeps; step++)
                {
                    // Stage 1: Primary breast mass
                    Vector3 acc1 = drive - sp.Disp * k - sp.Vel * c;
                    sp.Vel += acc1 * h;
                    sp.Disp += sp.Vel * h;

                    // Gentle overflow safety (at 2.4x soft limit, well above tanh saturation, prevents blowup on extreme spikes)
                    float capY = softY * 2.4f, capX = softX * 2.4f, capF = softFwd * 2.4f, capB = -softBack * 2.4f;
                    if (sp.Disp.y > capY) { sp.Disp.y = capY; if (sp.Vel.y > 0f) sp.Vel.y *= 0.25f; }
                    else if (sp.Disp.y < -capY) { sp.Disp.y = -capY; if (sp.Vel.y < 0f) sp.Vel.y *= 0.25f; }
                    if (sp.Disp.x > capX) { sp.Disp.x = capX; if (sp.Vel.x > 0f) sp.Vel.x *= 0.25f; }
                    else if (sp.Disp.x < -capX) { sp.Disp.x = -capX; if (sp.Vel.x < 0f) sp.Vel.x *= 0.25f; }
                    if (sp.Disp.z > capF) { sp.Disp.z = capF; if (sp.Vel.z > 0f) sp.Vel.z *= 0.25f; }
                    else if (sp.Disp.z < capB) { sp.Disp.z = capB; if (sp.Vel.z < 0f) sp.Vel.z *= 0.25f; }

                    // Stage 2: Independent gelatin sub-tissue chasing Stage 1 with genuine momentum & overshoot!
                    Vector3 acc2 = (sp.Disp - sp.SubDisp) * kSub - sp.SubVel * cSub;
                    sp.SubVel += acc2 * h;
                    sp.SubDisp += sp.SubVel * h;
                }

                // Exact zero-jitter deadband at total rest
                if (sp.Disp.sqrMagnitude < 1e-10f && sp.Vel.sqrMagnitude < 1e-7f &&
                    sp.SubDisp.sqrMagnitude < 1e-10f && sp.SubVel.sqrMagnitude < 1e-7f &&
                    drive.sqrMagnitude < 1e-4f)
                {
                    sp.Disp = Vector3.zero;
                    sp.Vel = Vector3.zero;
                    sp.SubDisp = Vector3.zero;
                    sp.SubVel = Vector3.zero;
                    proxy[sp.BoneIndex].localPosition = sp.RestLocalPos;
                    proxy[sp.BoneIndex].localRotation = sp.RestLocalRot;
                    for (int s = 0; s < sp.SubBones.Length; s++)
                    {
                        ref var sub = ref sp.SubBones[s];
                        proxy[sub.BoneIndex].localPosition = sub.RestLocalPos;
                        proxy[sub.BoneIndex].localRotation = sub.RestLocalRot;
                        proxy[sub.BoneIndex].localScale = sub.RestLocalScale;
                    }
                    continue;
                }

                anyMoved = true;

                // Apply silky asymptotic tanh soft-limits (ZERO brick-wall discontinuity!)
                Vector3 d1 = new Vector3(
                    SoftTanhLimit(sp.Disp.x, softX, softX),
                    SoftTanhLimit(sp.Disp.y, softY, softY),
                    SoftTanhLimit(sp.Disp.z, softFwd, softBack));
                Vector3 d2 = new Vector3(
                    SoftTanhLimit(sp.SubDisp.x, softX * 1.12f, softX * 1.12f),
                    SoftTanhLimit(sp.SubDisp.y, softY * 1.12f, softY * 1.12f),
                    SoftTanhLimit(sp.SubDisp.z, softFwd * 1.12f, softBack * 1.12f));

                float normY1 = softY > 1e-5f ? (d1.y / softY) : 0f;
                float normX1 = softX > 1e-5f ? (d1.x / softX) : 0f;
                float normY2 = softY > 1e-5f ? (d2.y / softY) : 0f;
                float normX2 = softX > 1e-5f ? (d2.x / softX) : 0f;

                // When 4-bone sub-rig is present (Helen/Sextans/87 skins), split rotation smoothly across Root + Down + Middle
                // instead of locking 100% into a single rigid bowling-ball hinge!
                float rootRotShare = sp.SubBones.Length > 0 ? 0.64f : 1.0f;
                float pitch1 = (normY1 < 0f ? (-normY1 * maxPitchDown) : (-normY1 * maxPitchUp)) * rootRotShare;
                float yaw1 = normX1 * maxYawDeg * rootRotShare;
                float roll1 = -normX1 * (maxYawDeg * 0.28f) * sp.SideSign * rootRotShare;

                Vector3 localOffset =
                    sp.ParentRight * (d1.x * 0.50f) +
                    sp.ParentUp * (d1.y * 0.54f) +
                    sp.ParentFwd * (d1.z * 0.65f);

                Quaternion rotDelta =
                    Quaternion.AngleAxis(pitch1, sp.BoneRight) *
                    Quaternion.AngleAxis(yaw1, sp.BoneUp) *
                    Quaternion.AngleAxis(roll1, sp.BoneFwd);

                proxy[sp.BoneIndex].localPosition = sp.RestLocalPos + localOffset;
                proxy[sp.BoneIndex].localRotation = (sp.RestLocalRot * rotDelta).normalized;

                // Stage 2: 4-bone soft-tissue gelatin ripple + subtle volume-preserving squash & stretch!
                if (sp.SubBones.Length > 0)
                {
                    float pitch2 = normY2 < 0f ? (-normY2 * maxPitchDown) : (-normY2 * maxPitchUp);
                    float yaw2 = normX2 * maxYawDeg;
                    // Phase difference (d2 - d1) drives genuine soft-tissue deformation wave!
                    Vector3 waveDiff = d2 - d1;
                    // Upward bounce compresses vertically & widens (+squash); downward drop elongates gently (-squash)
                    float squash = Mathf.Clamp((normY2 * 0.028f + (waveDiff.y / Mathf.Max(0.002f, softY)) * 0.035f) * (1f - cover * 0.6f), -0.042f, 0.045f);

                    for (int s = 0; s < sp.SubBones.Length; s++)
                    {
                        ref var sub = ref sp.SubBones[s];
                        Vector3 upAbs = new Vector3(Mathf.Abs(sub.BoneUp.x), Mathf.Abs(sub.BoneUp.y), Mathf.Abs(sub.BoneUp.z));

                        if (sub.Role == BreastSubRole.Upper)
                        {
                            // Smooth upper-slope skin stretch & strap protection (never rigidly fights Root!)
                            Quaternion subRot = Quaternion.AngleAxis(-pitch1 * 0.24f + (pitch2 - pitch1) * 0.14f, sub.BoneRight);
                            Vector3 subPos = sub.ParentUp * (waveDiff.y * 0.14f);
                            proxy[sub.BoneIndex].localPosition = sub.RestLocalPos + subPos;
                            proxy[sub.BoneIndex].localRotation = (sub.RestLocalRot * subRot).normalized;
                            proxy[sub.BoneIndex].localScale = sub.RestLocalScale;
                        }
                        else if (sub.Role == BreastSubRole.Down)
                        {
                            // Heavy under-cup lobe: lush phase-lagged gravity droop + lateral swing + soft squash!
                            Quaternion subRot =
                                Quaternion.AngleAxis(pitch2 * 0.44f, sub.BoneRight) *
                                Quaternion.AngleAxis(yaw2 * 0.36f, sub.BoneUp);
                            Vector3 subPos =
                                sub.ParentRight * (d2.x * 0.24f + waveDiff.x * 0.28f) +
                                sub.ParentUp * (d2.y * 0.34f + waveDiff.y * 0.36f) +
                                sub.ParentFwd * (d2.z * 0.22f);
                            Vector3 scMult = Vector3.one + (Vector3.one - upAbs) * (squash * 0.48f) - upAbs * (squash * 0.85f);
                            proxy[sub.BoneIndex].localPosition = sub.RestLocalPos + subPos;
                            proxy[sub.BoneIndex].localRotation = (sub.RestLocalRot * subRot).normalized;
                            proxy[sub.BoneIndex].localScale = Vector3.Scale(sub.RestLocalScale, scMult);
                        }
                        else
                        {
                            // Front apex (Middle): visible secondary gelatin wave + volume-preserving squash & stretch!
                            float apexScale = 1f - cover * 0.7f;
                            Quaternion subRot =
                                Quaternion.AngleAxis(pitch2 * 0.38f * apexScale, sub.BoneRight) *
                                Quaternion.AngleAxis(yaw2 * 0.42f * apexScale, sub.BoneUp);
                            Vector3 subPos =
                                sub.ParentRight * ((d2.x * 0.22f + waveDiff.x * 0.38f) * apexScale) +
                                sub.ParentUp * ((d2.y * 0.26f + waveDiff.y * 0.42f) * apexScale) +
                                sub.ParentFwd * ((d2.z * 0.32f + waveDiff.z * 0.30f) * apexScale);
                            Vector3 scMult = Vector3.one + (Vector3.one - upAbs) * (squash * 0.52f) - upAbs * squash;
                            proxy[sub.BoneIndex].localPosition = sub.RestLocalPos + subPos;
                            proxy[sub.BoneIndex].localRotation = (sub.RestLocalRot * subRot).normalized;
                            proxy[sub.BoneIndex].localScale = Vector3.Scale(sub.RestLocalScale, scMult);
                        }
                    }
                }
            }
            breastZeroed = !anyMoved;
        }
    }
}
