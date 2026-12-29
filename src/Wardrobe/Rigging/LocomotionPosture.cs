using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using HarmonyLib;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig : IDisposable, Tarkov.CharacterRendering.ICharacterRenderAnchor
    {

        private void UpdateLiveTorsoFrame(Limb leftArm, Limb rightArm)
        {
            Vector3 shSpan = proxy[rightArm.A].position - proxy[leftArm.A].position;
            Vector3 spineSpan = proxy[neckIndex].position - proxy[sourceRoot].position;
            liveTorsoUp = spineSpan.sqrMagnitude > 1e-6f ? spineSpan.normalized : Vector3.up;
            Vector3 rightProj = Vector3.ProjectOnPlane(shSpan, liveTorsoUp);
            liveTorsoRight = rightProj.sqrMagnitude > 1e-6f ? rightProj.normalized : StageDirection(Vector3.right);
            liveTorsoForward = Vector3.Cross(liveTorsoRight, liveTorsoUp);
            if (liveTorsoForward.sqrMagnitude < 1e-6f)
                liveTorsoForward = StageDirection(Vector3.forward);
            else
                liveTorsoForward.Normalize();
            if (Vector3.Dot(liveTorsoForward, StageDirection(Vector3.forward)) < -0.25f)
                liveTorsoForward = -liveTorsoForward;
        }

        private int lastCommanderLocomotionFrame = -1;

        private void UpdateSprintAndLocomotionState(bool dead)
        {
            float now = portrait ? Time.unscaledTime : Time.time;
            float dt = Mathf.Clamp(now - lastPoseClock, 0f, 0.1f);
            lastPoseClock = now;

            bool actorDowned = ownerPlayer != null && EchelonRescueSystem.IsActorDowned(ownerPlayer);
            if (portrait || dead || actorDowned || driver[sourceRoot] == null)
            {
                smoothedHorizSpeed = 0f;
                sprintBlend = 0f;
                hasPrevPelvis = false;
                return;
            }

            // Pre-cull and the pre-skinning pass can both request this pose.
            // Time.time can also stand still across distinct frames while paused.
            if (gearEvaluated && policy != null && policy.model == "CommanderMale" && policy.wearTarkovGear &&
                !policy.headOnlyMode && ownerPlayer != null && ownerPlayer.IsYourPlayer &&
                (!ownerPlayer.FirstPersonPointOfView || ExternalCameraBridge.IsExternalThirdPersonActive || ExternalCameraBridge.IsAnyFreecamActive))
            {
                int frame = Time.frameCount;
                if (hasPrevPelvis && lastCommanderLocomotionFrame == frame) return;
                lastCommanderLocomotionFrame = frame;
            }

            Vector3 curPelvisWorld = driver[sourceRoot].position;
            if (!hasPrevPelvis || dt <= 0.0001f || (curPelvisWorld - prevPelvisWorld).sqrMagnitude > 1.44f)
            {
                prevPelvisWorld = curPelvisWorld;
                hasPrevPelvis = true;
            }
            else
            {
                Vector3 horizDelta = curPelvisWorld - prevPelvisWorld;
                horizDelta.y = 0f;
                float instSpeed = horizDelta.magnitude / dt;
                smoothedHorizSpeed = Mathf.Lerp(smoothedHorizSpeed, Mathf.Min(instSpeed, 10f), Mathf.Clamp01(dt * 12f));
                prevPelvisWorld = curPelvisWorld;
            }

            bool playerSprinting = false;
            if (ownerPlayer != null)
            {
                try { playerSprinting = ownerPlayer.MovementContext != null && ownerPlayer.IsSprintEnabled; }
                catch { playerSprinting = false; }
            }
            else if (ownerObserved != null)
            {
                var sc = ownerObserved.ObservedPlayerController?.StateContext;
                if (sc != null && sc.CurrentStateName == EPlayerState.Sprint)
                    playerSprinting = true;
                else if (smoothedHorizSpeed > 3.75f)
                    playerSprinting = true;
            }
            else if (smoothedHorizSpeed > 3.75f)
            {
                playerSprinting = true;
            }

            float targetSprint = playerSprinting ? 1f : 0f;
            sprintBlend = dt > 0f
                ? Mathf.MoveTowards(sprintBlend, targetSprint, dt * 8.5f)
                : targetSprint;
        }

        private void ApplySprintAndSpineAlignment()
        {
            if (portrait || chestIndex < 0) return;

            // 1. Transfer Base HumanRibcage's live rotation delta relative to Base HumanSpine3
            //    (Layer 4 Sync_SprintHands & procedural weapon animations drive Ribcage directly in EFT!)
            if (nativeRibcage != null && nativeSpine3 != null)
            {
                Quaternion sp3Delta = nativeSpine3.rotation * Quaternion.Inverse(nativeSpine3RestRot);
                Quaternion ribDelta = nativeRibcage.rotation * Quaternion.Inverse(nativeRibcageRestRot);
                Quaternion ribRel = ribDelta * Quaternion.Inverse(sp3Delta);
                ribRel.ToAngleAxis(out float ribDeg, out Vector3 ribAxis);
                if (ribDeg > 180f) ribDeg -= 360f;
                if (Mathf.Abs(ribDeg) > 0.05f && Mathf.Abs(ribDeg) < 75f && !float.IsNaN(ribAxis.x))
                {
                    float clampedDeg = Mathf.Clamp(ribDeg, -36f, 36f);
                    Quaternion boundedRib = Quaternion.AngleAxis(clampedDeg, ribAxis);
                    Quaternion savedNeck = proxy[neckIndex].rotation;
                    Quaternion savedHead = proxy[headIndex].rotation;

                    float ribShare = Mathf.Lerp(0.32f, 0.85f, sprintBlend);
                    if (spine2Index >= 0)
                        proxy[spine2Index].rotation = Quaternion.Slerp(Quaternion.identity, boundedRib, ribShare * 0.25f) * proxy[spine2Index].rotation;
                    proxy[chestIndex].rotation = Quaternion.Slerp(Quaternion.identity, boundedRib, ribShare * 0.75f) * proxy[chestIndex].rotation;

                    // Keep Neck/Head driven by EFT's neck/head track rather than double-rotating with Ribcage
                    proxy[neckIndex].rotation = Quaternion.Slerp(savedNeck, proxy[neckIndex].rotation, sprintBlend * 0.25f);
                    proxy[headIndex].rotation = savedHead;
                }
            }

            // 2. Compensate GFL2's backward upper-thoracic rest chord (-11.5 deg vs EFT's +8.05 deg) during locomotion & sprint
            //    so running produces GFL2 slg_Run's smooth forward C-curve instead of a vertical hyper-lordotic chest!
            float moveFactor = Mathf.Max(sprintBlend, Mathf.InverseLerp(1.3f, 3.5f, smoothedHorizSpeed) * 0.48f);
            if (moveFactor > 0.01f)
            {
                Vector3 pitchAxis = StageDirection(Vector3.right);
                float spine2Pitch = restUpperSpineBackwardDeg * 0.28f * moveFactor;
                float chestPitch = restUpperSpineBackwardDeg * 0.72f * moveFactor;

                Quaternion savedHead = proxy[headIndex].rotation;
                if (spine2Index >= 0)
                    proxy[spine2Index].rotation = Quaternion.AngleAxis(spine2Pitch, pitchAxis) * proxy[spine2Index].rotation;
                if (chestIndex >= 0)
                    proxy[chestIndex].rotation = Quaternion.AngleAxis(chestPitch, pitchAxis) * proxy[chestIndex].rotation;

                // Horizon gaze stabilization matching GFL2 slg_Run (Chest +60 deg, Neck +39 deg, Head +15 deg)
                Quaternion neckFollow = proxy[neckIndex].rotation;
                proxy[neckIndex].rotation = Quaternion.AngleAxis(-chestPitch * 0.42f, pitchAxis) * neckFollow;
                proxy[headIndex].rotation = Quaternion.AngleAxis(-chestPitch * 0.22f * sprintBlend, pitchAxis) * savedHead;
            }
        }

        private bool IsUnarmedEmptyHands()
        {
            if (portrait)
                return ResolveWeaponTransform() == null;
            if (ownerPlayer != null)
                return ownerPlayer.HandsController == null || Gfl2Cast.Is<Player.EmptyHandsController>(ownerPlayer.HandsController);
            if (ownerObserved != null)
                return ownerObserved.BundleAnimationBones == null || ownerObserved.BundleAnimationBones._itemInHands == null;
            return false;
        }

        private static float GlslSmoothStep(float edge0, float edge1, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));
        }

        private static float SoftExcess(float excess, float knee)
        {
            if (excess <= 0f) return 0f;
            return excess * GlslSmoothStep(0f, Mathf.Max(0.0005f, knee), excess);
        }

        private float ComputeUnarmedHangWeight(Limb l, float sprintFade)
        {
            if (driver[l.End] == null || sprintFade <= 0.005f) return 0f;
            Vector3 origin = proxy[l.A].position;
            Vector3 natEnd = driver[l.End].TransformPoint(l.GoalOffset);
            Vector3 delta = natEnd - origin;
            float len = delta.magnitude;
            if (len < 0.05f) return 0f;
            float downDot = Vector3.Dot(delta / len, -liveTorsoUp);
            return GlslSmoothStep(-0.05f, 0.22f, downDot) * sprintFade;
        }

        private void ApplyUnarmedArm(Limb l, float weight, float dropFrac, float fwdMeters, float outExtra)
        {
            PoseLoweredArm(l, weight, dropFrac, fwdMeters, outExtra, false);
        }

        private void PoseLoweredArm(Limb l, float weight, float dropFrac, float fwdMeters, float outExtra, bool keepGrip)
        {
            Transform a = proxy[l.A], b = proxy[l.B], end = proxy[l.End];
            Vector3 origin = a.position;
            Vector3 curEnd = end.position;
            Vector3 curDelta = curEnd - origin;
            float curLen = curDelta.magnitude;
            if (curLen < 0.05f) return;

            // Lower both wide male A-pose AND EFT's horizontal chest-floating EmptyHands "air-rifle" pose (downDot ~ 0.25..0.40),
            // while still yielding cleanly if an overhead wave/salute raises the wrist above shoulder height (downDot < -0.05).
            float downDot = Vector3.Dot(curDelta / curLen, -liveTorsoUp);
            float hangWeight = GlslSmoothStep(-0.05f, 0.22f, downDot) * weight;
            if (hangWeight <= 0.01f) return;

            float u = Vector3.Distance(origin, b.position);
            float v = Vector3.Distance(b.position, curEnd);
            float armLen = u + v;
            if (armLen < 0.12f) return;

            Vector3 outward = liveTorsoRight * l.SideSign;
            Vector3 spineRef = proxy[sourceRoot].position;
            float shLat = Mathf.Max(0.08f, Vector3.Dot(origin - spineRef, outward));
            // Keep wrist cleanly outside hip/thigh holsters, magazine pouches & flared skirts while removing wide male A-pose splay
            float desiredLatFromSpine = Mathf.Max(shLat + outExtra * modelScale, worldTorsoHalfWidth + 0.096f * modelScale);
            float latFromShoulder = desiredLatFromSpine - shLat;

            Vector3 niceWrist = origin
                - liveTorsoUp * (armLen * dropFrac)
                + outward * latFromShoulder
                + liveTorsoForward * (fwdMeters * modelScale);

            Vector3 goal = Vector3.Lerp(curEnd, niceWrist, hangWeight * 0.94f);
            Vector3 delta = goal - origin;
            float dist = Mathf.Clamp(delta.magnitude, Mathf.Abs(u - v) + 0.001f, armLen * 0.985f);
            if (dist < 0.05f) return;
            Vector3 dir = delta.normalized;

            // Soft backward-outward elbow bend (~14-18 deg natural elbow relaxation)
            Vector3 curPole = Vector3.ProjectOnPlane(b.position - origin, dir);
            Vector3 nicePole = Vector3.ProjectOnPlane(outward * 0.44f - liveTorsoForward * 0.86f - liveTorsoUp * 0.18f, dir);
            Vector3 pole = curPole.sqrMagnitude > 1e-5f ? curPole.normalized : (nicePole.sqrMagnitude > 1e-5f ? nicePole.normalized : outward);
            if (nicePole.sqrMagnitude > 1e-5f)
            {
                Vector3 mixed = Vector3.Slerp(pole, nicePole.normalized, hangWeight * 0.88f);
                mixed = Vector3.ProjectOnPlane(mixed, dir);
                if (mixed.sqrMagnitude > 1e-5f) pole = mixed.normalized;
            }

            float along = (u * u - v * v + dist * dist) / (2f * dist);
            float height = Mathf.Sqrt(Mathf.Max(0f, u * u - along * along));
            Vector3 wanted = origin + dir * along + pole * height;

            var wristRotation = end.rotation;
            a.rotation = Quaternion.FromToRotation(b.position - origin, wanted - origin) * a.rotation;
            Vector3 reachable = origin + dir * dist;
            b.rotation = Quaternion.FromToRotation(end.position - b.position, reachable - b.position) * b.rotation;
            if (keepGrip)
            {
                end.rotation = wristRotation;
                return;
            }
            // Restore clean GFL2 sculpted wrist alignment relative to forearm so palms face naturally inward toward thighs
            end.localRotation = Quaternion.Slerp(end.localRotation, l.WristRestLocalRot, hangWeight * 0.92f);

            RelaxUnarmedHandFingers(l, hangWeight);
        }

        private void RelaxUnarmedHandFingers(Limb l, float weight)
        {
            ApplyAnatomicalHandRelaxation(l, Mathf.Clamp01(weight * 0.95f), maleLadder: policy != null && policy.wearTarkovGear);
        }

        private void ApplyAnatomicalHandRelaxation(Limb l, float blend, bool maleLadder)
        {
            if (l.AllHandFingers == null || l.AllHandFingers.Length == 0 || blend <= 0.01f) return;
            blend = Mathf.Clamp01(blend);

            for (int fi = 0; fi < l.AllHandFingers.Length; fi++)
            {
                int idx = l.AllHandFingers[fi];
                proxy[idx].localRotation = Quaternion.Slerp(proxy[idx].localRotation, l.AllHandFingerRestRots[fi], blend);
            }
            if (l.CupBone >= 0)
            {
                proxy[l.CupBone].localPosition = l.CupRestLocalPos;
                proxy[l.CupBone].localRotation = Quaternion.Slerp(proxy[l.CupBone].localRotation, l.CupRestLocalRot, blend);
            }

            // SO(3)-invariant transverse knuckle flexion axis: acrossAxis points from PinkyFinger1 to IndexFinger1,
            // and flexAxis = -SideSign * acrossAxis ALWAYS curls fingers strictly into the palm at any wrist orientation!
            Vector3 acrossAxis = Vector3.zero;
            if (l.IndexFinger1 >= 0 && l.PinkyFinger1 >= 0)
                acrossAxis = proxy[l.IndexFinger1].position - proxy[l.PinkyFinger1].position;

            Vector3 flexAxis;
            Vector3 handDistal = proxy[l.End].position - proxy[l.B].position;
            if (acrossAxis.sqrMagnitude > 1e-6f)
            {
                acrossAxis.Normalize();
                flexAxis = -l.SideSign * acrossAxis;
            }
            else if (handDistal.sqrMagnitude > 1e-6f)
            {
                Vector3 outward = liveTorsoRight * l.SideSign;
                Vector3 fallback = Vector3.Cross(handDistal.normalized, -outward);
                if (fallback.sqrMagnitude <= 1e-5f) return;
                flexAxis = fallback.normalized * l.SideSign;
                acrossAxis = -l.SideSign * flexAxis;
            }
            else
            {
                return;
            }

            if (l.CupBone >= 0 && maleLadder)
            {
                proxy[l.CupBone].rotation = Quaternion.AngleAxis(4.0f * blend, flexAxis) * proxy[l.CupBone].rotation;
            }

            // Cross(acrossAxis, handDir) ALWAYS adducts ThumbFinger1 ulnarly from 45 deg A-pose spread toward IndexFinger1 on BOTH hands!
            Vector3 handDir = handDistal.sqrMagnitude > 1e-6f ? handDistal.normalized : -liveTorsoUp;
            Vector3 adductAxis = Vector3.Cross(acrossAxis, handDir);
            if (adductAxis.sqrMagnitude > 1e-6f) adductAxis.Normalize();
            else adductAxis = flexAxis;

            for (int fi = 0; fi < l.AllHandFingers.Length; fi++)
            {
                byte grp = l.AllHandFingerGroup != null ? l.AllHandFingerGroup[fi] : (byte)2;
                byte seg = l.AllHandFingerSeg != null ? l.AllHandFingerSeg[fi] : l.AllHandFingerCurlTier[fi];
                int fBone = l.AllHandFingers[fi];

                if (grp == 0)
                {
                    if (seg == 1)
                    {
                        float addDeg = maleLadder ? 14.5f : 6.0f;
                        float flxDeg = maleLadder ? 4.5f : 2.5f;
                        proxy[fBone].rotation =
                            Quaternion.AngleAxis(flxDeg * blend, flexAxis) *
                            Quaternion.AngleAxis(addDeg * blend, adductAxis) *
                            proxy[fBone].rotation;
                    }
                    else
                    {
                        float tDeg = maleLadder ? (seg == 2 ? 7.0f : 4.5f) : 4.5f;
                        proxy[fBone].rotation = Quaternion.AngleAxis(tDeg * blend, flexAxis) * proxy[fBone].rotation;
                    }
                }
                else
                {
                    float ladder = grp == 1 ? 0.85f : (grp == 2 ? 0.96f : (grp == 3 ? 1.07f : 1.16f));
                    float baseDeg;
                    if (maleLadder)
                        baseDeg = seg == 1 ? 10f : (seg == 2 ? 16f : 12f);
                    else
                        baseDeg = seg == 1 ? 9f : 12f;
                    proxy[fBone].rotation = Quaternion.AngleAxis(baseDeg * ladder * blend, flexAxis) * proxy[fBone].rotation;
                }
            }
        }

        private void PlaceMount()
        {
            var space = holder.transform;
            var up = space.InverseTransformVector(neck.position - proxy[sourceRoot].position);
            var right = space.InverseTransformVector(eyeR.position - eyeL.position);
            var forward = Vector3.Cross(right, up);
            mountFrame.localPosition = space.InverseTransformPoint((shoulderL.position + shoulderR.position) * .5f);
            if (forward.sqrMagnitude > 1e-8f)
                mountFrame.localRotation = Quaternion.LookRotation(forward, up);
        }
    }
}
