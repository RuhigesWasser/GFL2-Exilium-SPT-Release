using System;
using System.Collections.Generic;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class SecondaryPhysics
    {

        private void UpdateKawaiiColliders(float armedWeight, bool isVmd, bool isDead = false)
        {
            if (solver == null || solver.BoneCount == 0) return;

            Vector3 ToLocal(int idx) { return holder.InverseTransformPoint(proxy[idx].position); }

            // Torso anatomical axes in holder local space (unscaled model units)
            Vector3 pRoot = rootIdx >= 0 ? ToLocal(rootIdx) : new Vector3(0f, 1.05f, 0f);
            Vector3 pChest = chestIdx >= 0 ? ToLocal(chestIdx) : pRoot + new Vector3(0f, 0.35f, 0f);
            Vector3 pNeck = neckIdx >= 0 ? ToLocal(neckIdx) : pChest + new Vector3(0f, 0.18f, 0f);
            Vector3 pHead = headIdx >= 0 ? ToLocal(headIdx) : pNeck + new Vector3(0f, 0.08f, 0f);

            Vector3 torsoUp = pNeck - pRoot;
            torsoUp = torsoUp.sqrMagnitude > 1e-5f ? torsoUp.normalized : Vector3.up;

            Vector3 torsoRight = Vector3.right;
            if (shLIdx >= 0 && shRIdx >= 0)
            {
                Vector3 span = Vector3.ProjectOnPlane(ToLocal(shRIdx) - ToLocal(shLIdx), torsoUp);
                if (span.sqrMagnitude > 1e-5f) torsoRight = span.normalized;
            }
            Vector3 torsoFwd = Vector3.Cross(torsoRight, torsoUp);
            if (torsoFwd.sqrMagnitude > 1e-5f) torsoFwd.Normalize();
            else torsoFwd = Vector3.forward;

            solver.SetTorsoFrame(torsoRight, torsoUp, torsoFwd);

            solver.Spheres.Clear();
            solver.Capsules.Clear();
            solver.TaperedCapsules.Clear();
            // Keep Planes in-place so PrevPoint/PrevNormal overtake guard persists cleanly across frames!
            while (solver.Planes.Count < 2)
                solver.Planes.Add(new KawaiiPhysicsSolver.PlanarLimit());

            // 1. Head Skull Sphere (true anatomical head basis!) + Neck Capsule (LayerHead) + Low Cheek-to-Jaw Guard (LayerFaceCheek)
            Vector3 headUp = torsoUp;
            Vector3 headFwd = torsoFwd;
            if (headIdx >= 0)
            {
                Matrix4x4 headAnat = holder.worldToLocalMatrix * proxy[headIdx].localToWorldMatrix * source[headIdx].EffectiveBind;
                headUp = SafeNormalize(headAnat.MultiplyVector(Vector3.up), torsoUp);
                headFwd = SafeNormalize(headAnat.MultiplyVector(Vector3.forward), torsoFwd);
            }
            float skullRad = RestrainedHair
                ? Mathf.Min(Mathf.Clamp(surface.SkullRadius + 0.008f, 0.056f, 0.084f), safeHairSkullRad)
                : Mathf.Clamp(surface.SkullRadius + 0.024f, 0.074f, 0.106f);
            solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
            {
                Center = pHead + headUp * 0.055f,
                Radius = skullRad,
                LayerBit = KawaiiPhysicsSolver.LayerHead,
                Enabled = headIdx >= 0
            });
            solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
            {
                Start = pChest + torsoUp * 0.06f,
                End = pHead,
                Radius = RestrainedHair ? 0.046f : 0.056f,
                FallbackDir = -torsoFwd,
                LayerBit = KawaiiPhysicsSolver.LayerHead,
                Enabled = chestIdx >= 0 && headIdx >= 0
            });
            solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
            {
                Start = pHead + headUp * 0.006f + headFwd * 0.026f,
                End = pHead - headUp * 0.042f + headFwd * 0.036f,
                Radius0 = 0.064f,
                Radius1 = 0.052f,
                FallbackDir = headFwd,
                LayerBit = KawaiiPhysicsSolver.LayerFaceCheek,
                Enabled = headIdx >= 0
            });

            // 2. Torso Tapered Capsule + Glute Sphere (LayerTorso)
            float backDepth = Mathf.Clamp(surface.UpperBackExtent, 0.068f, 0.135f);
            float gluteDepth = Mathf.Clamp(surface.GluteBackExtent, 0.088f, 0.160f);
            solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
            {
                Start = pRoot + torsoUp * 0.02f,
                End = pNeck - torsoUp * 0.03f,
                Radius0 = Mathf.Max(0.095f, gluteDepth * 0.88f),
                Radius1 = Mathf.Max(0.092f, backDepth * 0.92f),
                FallbackDir = -torsoFwd,
                LayerBit = KawaiiPhysicsSolver.LayerTorso,
                Enabled = rootIdx >= 0 && neckIdx >= 0
            });
            solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
            {
                Center = pRoot - torsoUp * 0.048f - torsoFwd * (gluteDepth * 0.34f),
                Radius = Mathf.Max(0.096f, gluteDepth * 0.88f),
                LayerBit = KawaiiPhysicsSolver.LayerTorso,
                Enabled = rootIdx >= 0
            });

            // 2b. Anterior Abdomen + Oblique Waist-Hip TaperedCapsules (LayerAbdomenFront)
            // Tracks live Root_M -> Spine2_M forward flexion so dresses & high-waisted skirts smoothly drape ahead of the belly!
            int abdEndIdx = spine2Idx >= 0 ? spine2Idx : (spine1Idx >= 0 ? spine1Idx : chestIdx);
            float spineBendFactor = 0f;
            if (rootIdx >= 0 && abdEndIdx >= 0 && !isDead)
            {
                Matrix4x4 w2h = holder.worldToLocalMatrix;
                Matrix4x4 rootSkin = w2h * proxy[rootIdx].localToWorldMatrix * source[rootIdx].EffectiveBind;
                Matrix4x4 abdEndSkin = w2h * proxy[abdEndIdx].localToWorldMatrix * source[abdEndIdx].EffectiveBind;
                Vector3 restRootPt = RestPos(source[rootIdx]);
                Vector3 restEndPt = RestPos(source[abdEndIdx]);

                solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
                {
                    Start = rootSkin.MultiplyPoint3x4(restRootPt + new Vector3(0f, -0.025f, 0.018f)),
                    End = abdEndSkin.MultiplyPoint3x4(restEndPt + new Vector3(0f, 0.035f, 0.014f)),
                    Radius0 = 0.058f,
                    Radius1 = 0.048f,
                    FallbackDir = torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerAbdomenFront,
                    Enabled = true
                });
                solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
                {
                    Start = rootSkin.MultiplyPoint3x4(restRootPt + new Vector3(-0.038f, -0.025f, 0.008f)),
                    End = abdEndSkin.MultiplyPoint3x4(restEndPt + new Vector3(-0.028f, 0.025f, 0.008f)),
                    Radius0 = 0.068f,
                    Radius1 = 0.052f,
                    FallbackDir = torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerAbdomenFront,
                    Enabled = true
                });
                solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
                {
                    Start = rootSkin.MultiplyPoint3x4(restRootPt + new Vector3(0.038f, -0.025f, 0.008f)),
                    End = abdEndSkin.MultiplyPoint3x4(restEndPt + new Vector3(0.028f, 0.025f, 0.008f)),
                    Radius0 = 0.068f,
                    Radius1 = 0.052f,
                    FallbackDir = torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerAbdomenFront,
                    Enabled = true
                });

                if (chestIdx >= 0)
                {
                    Vector3 rootRefUp = SafeNormalize(rootSkin.MultiplyVector(restSpineSpanDir), torsoUp);
                    Vector3 liveSpan = SafeNormalize(pChest - pRoot, rootRefUp);
                    float spineBendDeg = Vector3.Angle(rootRefUp, liveSpan);
                    spineBendFactor = Mathf.Clamp01((spineBendDeg - 1.5f) / 14.0f);
                }
            }
            solver.SetSpineBendFactor(spineBendFactor);

            // 3. KawaiiPhysics Planar Limits: Spine-aligned Back Plane + Ground Floor Plane
            var pBack = solver.Planes[0];
            pBack.Point = pChest - torsoFwd * (backDepth * 0.80f);
            pBack.Normal = -torsoFwd;
            pBack.LayerBit = KawaiiPhysicsSolver.LayerBackPlane;
            pBack.Enabled = chestIdx >= 0 && !isDead;
            solver.Planes[0] = pBack;

            var pFloor = solver.Planes[1];
            if (isDead)
            {
                // Compute true world ground plane underneath the fallen ragdoll so hair/skirts drape onto the real floor!
                Vector3 refWorld = rootIdx >= 0 ? proxy[rootIdx].position : holder.position;
                float minWorldY = refWorld.y;
                if (chestIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[chestIdx].position.y);
                if (headIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[headIdx].position.y);
                if (knLIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[knLIdx].position.y);
                if (knRIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[knRIdx].position.y);
                if (akLIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[akLIdx].position.y);
                if (akRIdx >= 0) minWorldY = Mathf.Min(minWorldY, proxy[akRIdx].position.y);
                float floorWorldY = minWorldY - 0.045f;
                const int worldFloorMask = (1 << 11) | (1 << 12) | (1 << 18) | (1 << 28); // Terrain / HighPolyCollider / LowPolyCollider / Foliage-Floor
                if (Physics.Raycast(new Vector3(refWorld.x, refWorld.y + 0.35f, refWorld.z), Vector3.down, out RaycastHit floorHit, 1.8f, worldFloorMask, QueryTriggerInteraction.Ignore))
                {
                    floorWorldY = Mathf.Min(floorHit.point.y, minWorldY) + 0.012f;
                }
                Vector3 floorLocalPt = holder.InverseTransformPoint(new Vector3(refWorld.x, floorWorldY, refWorld.z));
                Vector3 floorLocalUp = holder.InverseTransformDirection(Vector3.up);
                pFloor.Point = floorLocalPt;
                pFloor.Normal = floorLocalUp.sqrMagnitude > 1e-5f ? floorLocalUp.normalized : Vector3.up;
            }
            else
            {
                pFloor.Point = new Vector3(0f, bootFloorY + 0.015f, 0f);
                pFloor.Normal = Vector3.up;
            }
            pFloor.LayerBit = KawaiiPhysicsSolver.LayerFloor;
            pFloor.Enabled = true;
            solver.Planes[1] = pFloor;

            // 4. Left & Right Shoulder Spheres + Upper-Arm & Forearm Capsules (LayerArmL / LayerArmR)
            // Tight true-anatomy radii when unarmed (prevents bloated 6cm cylinders shoving Charolic's right hair in idle/preview!),
            // smoothly expanding to rifle-clearance radii when holding a weapon!
            float armBlend = isDead ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.70f, armedWeight));
            float shRad = Mathf.Lerp(
                Mathf.Clamp(surface.UpperArmRadius * 1.04f, 0.042f, 0.054f),
                Mathf.Clamp(surface.UpperArmRadius * 1.22f, 0.050f, 0.068f), armBlend);
            float uArmRad = Mathf.Lerp(
                Mathf.Clamp(surface.UpperArmRadius * 0.92f, 0.036f, 0.046f),
                Mathf.Clamp(surface.UpperArmRadius * 1.10f, 0.042f, 0.058f), armBlend);
            float fArmRad = Mathf.Lerp(
                Mathf.Clamp(surface.ForearmRadius * 0.90f, 0.032f, 0.042f),
                Mathf.Clamp(surface.ForearmRadius * 1.06f, 0.036f, 0.054f), armBlend);

            bool hasArmL = shLIdx >= 0 && elLIdx >= 0 && wrLIdx >= 0;
            Vector3 pShL = hasArmL ? ToLocal(shLIdx) : Vector3.zero;
            Vector3 pElL = hasArmL ? ToLocal(elLIdx) : Vector3.zero;
            Vector3 pWrL = hasArmL ? ToLocal(wrLIdx) : Vector3.zero;
            if (hasArmL)
            {
                solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                {
                    Center = pShL,
                    Radius = shRad,
                    LayerBit = KawaiiPhysicsSolver.LayerArmL,
                    Enabled = true
                });
                solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                {
                    Start = pShL, End = pElL, Radius = uArmRad,
                    FallbackDir = (-torsoRight - torsoFwd).normalized,
                    LayerBit = KawaiiPhysicsSolver.LayerArmL, Enabled = true
                });
                solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                {
                    Start = pElL, End = pWrL, Radius = fArmRad,
                    FallbackDir = (-torsoRight - torsoFwd).normalized,
                    LayerBit = KawaiiPhysicsSolver.LayerArmL, Enabled = true
                });
            }

            bool hasArmR = shRIdx >= 0 && elRIdx >= 0 && wrRIdx >= 0;
            Vector3 pShR = hasArmR ? ToLocal(shRIdx) : Vector3.zero;
            Vector3 pElR = hasArmR ? ToLocal(elRIdx) : Vector3.zero;
            Vector3 pWrR = hasArmR ? ToLocal(wrRIdx) : Vector3.zero;
            if (hasArmR)
            {
                solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                {
                    Center = pShR,
                    Radius = shRad,
                    LayerBit = KawaiiPhysicsSolver.LayerArmR,
                    Enabled = true
                });
                solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                {
                    Start = pShR, End = pElR, Radius = uArmRad,
                    FallbackDir = (torsoRight - torsoFwd).normalized,
                    LayerBit = KawaiiPhysicsSolver.LayerArmR, Enabled = true
                });
                solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                {
                    Start = pElR, End = pWrR, Radius = fArmRad,
                    FallbackDir = (torsoRight - torsoFwd).normalized,
                    LayerBit = KawaiiPhysicsSolver.LayerArmR, Enabled = true
                });
            }

            // 5. Armed Rifle-Stock & Forend Envelope (LayerWeapon) — anchored in front shoulder pocket so right back hair hangs straight!
            if (!isVmd && armedWeight > 0.25f && hasArmR)
            {
                Vector3 stockButt = pShR + torsoRight * 0.015f + torsoFwd * 0.018f - torsoUp * 0.025f;
                solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                {
                    Start = stockButt,
                    End = pWrR,
                    Radius = 0.046f,
                    FallbackDir = -torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerWeapon,
                    Enabled = true
                });
                if (hasArmL)
                {
                    solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit
                    {
                        Start = pWrR,
                        End = pWrL,
                        Radius = 0.046f,
                        FallbackDir = -torsoFwd,
                        LayerBit = KawaiiPhysicsSolver.LayerWeapon,
                        Enabled = true
                    });
                }
            }

            // 6. Left & Right Thigh + Knee + Calf Colliders (LayerLegs) & Anatomical Bust Spheres (LayerChestFront)
            if (bust.HasBreasts && safeBustHairRad > 0.040f)
            {
                if (chestLIdx >= 0)
                {
                    solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                    {
                        Center = ToLocal(chestLIdx) - torsoUp * 0.010f + torsoFwd * 0.052f,
                        Radius = safeBustHairRad,
                        LayerBit = KawaiiPhysicsSolver.LayerChestFront,
                        Enabled = true
                    });
                }
                if (chestRIdx >= 0)
                {
                    solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                    {
                        Center = ToLocal(chestRIdx) - torsoUp * 0.010f + torsoFwd * 0.052f,
                        Radius = safeBustHairRad,
                        LayerBit = KawaiiPhysicsSolver.LayerChestFront,
                        Enabled = true
                    });
                }
            }

            float thighRad = Mathf.Clamp(Mathf.Max(surface.ThighRadius, authoredHipRad), 0.072f, 0.118f);
            float calfRad = Mathf.Clamp(Mathf.Max(surface.CalfRadius, authoredKneeRad * 0.85f), 0.052f, 0.088f);
            bool enhancedSkirt = EnhancedSkirtCollision;
            Matrix4x4 worldToHolder = holder.worldToLocalMatrix;

            if (rootIdx >= 0 && enhancedSkirt && proxy[rootIdx] != null && !source[rootIdx].PreserveLowerRig)
                solver.SetDrapeFrame(worldToHolder * proxy[rootIdx].localToWorldMatrix * source[rootIdx].EffectiveBind);

            float maxLegSwing = 0f;

            void AddAnatomicalLeg(int hIdx, int kIdx, int aIdx, float sideSign, Vector3 restDir)
            {
                if (hIdx < 0 || kIdx < 0 || aIdx < 0) return;
                Vector3 h = ToLocal(hIdx), k = ToLocal(kIdx), a = ToLocal(aIdx);
                if (!enhancedSkirt)
                {
                    solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit { Start = h, End = k, Radius = thighRad, FallbackDir = -torsoFwd, LayerBit = KawaiiPhysicsSolver.LayerLegs, Enabled = true });
                    solver.Capsules.Add(new KawaiiPhysicsSolver.CapsuleLimit { Start = k, End = a, Radius = calfRad, FallbackDir = -torsoFwd, LayerBit = KawaiiPhysicsSolver.LayerLegs, Enabled = true });
                    return;
                }

                // Exact rotated anatomical Right/Up/Forward axes in holder local space (invariant across all Maya/Max rigs!)
                Matrix4x4 hipAnat = worldToHolder * proxy[hIdx].localToWorldMatrix * source[hIdx].EffectiveBind;
                Matrix4x4 knAnat = worldToHolder * proxy[kIdx].localToWorldMatrix * source[kIdx].EffectiveBind;
                Vector3 thRight = SafeNormalize(hipAnat.MultiplyVector(Vector3.right), torsoRight);
                Vector3 thUp = SafeNormalize(hipAnat.MultiplyVector(Vector3.up), torsoUp);
                Vector3 thFwd = SafeNormalize(hipAnat.MultiplyVector(Vector3.forward), torsoFwd);
                Vector3 cfFwd = SafeNormalize(knAnat.MultiplyVector(Vector3.forward), torsoFwd);

                Vector3 refDir = SafeNormalize(torsoRight * restDir.x + torsoUp * restDir.y + torsoFwd * restDir.z, -torsoUp);
                Vector3 thDir = SafeNormalize(k - h, refDir);
                Vector3 cfDir = SafeNormalize(a - k, thDir);
                float hipAng = Mathf.Acos(Mathf.Clamp(Vector3.Dot(refDir, thDir), -1f, 1f));
                float knBend = Mathf.Acos(Mathf.Clamp(Vector3.Dot(thDir, cfDir), -1f, 1f));
                // Smoothly engage true anatomical leg clearance starting from ~3.5 deg (zero 14 deg blindspot on tight skirts!),
                // while MeasureRestLegClearance keeps exact standing rest (0 deg) completely un-inflated.
                float sw = Mathf.Clamp01((hipAng - 0.06f) / 0.30f);
                float swc = Mathf.Max(sw, Mathf.Clamp01((knBend - 0.12f) / 0.36f));
                if (swc > maxLegSwing) maxLegSwing = swc;

                Vector3 hipCtr = h;
                Vector3 knCtr = k + cfFwd * (0.008f * swc);

                solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
                {
                    Start = hipCtr,
                    End = knCtr,
                    Radius0 = thighRad * (1.00f + 0.14f * sw),
                    Radius1 = thighRad * (0.84f + 0.16f * swc),
                    FallbackDir = -torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerLegs,
                    Enabled = true
                });
                solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                {
                    Center = h + thRight * (sideSign * 0.012f) - thFwd * 0.052f - thUp * 0.044f,
                    Radius = thighRad * (0.86f + 0.14f * sw),
                    LayerBit = KawaiiPhysicsSolver.LayerLegs,
                    Enabled = true
                });
                solver.Spheres.Add(new KawaiiPhysicsSolver.SphericalLimit
                {
                    Center = k + cfFwd * (0.008f + 0.014f * swc),
                    Radius = thighRad * (0.76f + 0.18f * swc),
                    LayerBit = KawaiiPhysicsSolver.LayerLegs,
                    Enabled = true
                });
                float cbsh = 0.018f * (1f - 0.70f * swc);
                solver.TaperedCapsules.Add(new KawaiiPhysicsSolver.TaperedCapsuleLimit
                {
                    Start = k - cfFwd * cbsh,
                    End = a - cfFwd * (0.004f * (1f - swc)),
                    Radius0 = calfRad * (1.02f + 0.24f * swc),
                    Radius1 = calfRad * (0.72f + 0.24f * swc),
                    FallbackDir = -torsoFwd,
                    LayerBit = KawaiiPhysicsSolver.LayerLegs,
                    Enabled = true
                });
            }

            AddAnatomicalLeg(hipLIdx, knLIdx, akLIdx, -1f, restThighDirL);
            AddAnatomicalLeg(hipRIdx, knRIdx, akRIdx, +1f, restThighDirR);
            solver.SetLegSwingFactor(isVmd ? Mathf.Max(0.35f, maxLegSwing) : maxLegSwing);
        }

        private float accumulatedHalfRateDt;
        private float lastPassiveTime;
        private bool usedPassivePose;

        internal void PosePassivePanel(bool transformsReset)
        {
            if (!transformsReset && hem != null && !portrait && holder != null)
                hem.Step(holder, proxy, solver, Mathf.Clamp(Time.deltaTime, 0f, .05f), false, false);
            if (portrait || holder == null || rootIdx < 0 || proxy[rootIdx] == null ||
                solver == null || !solver.HasPassivePanel || !EnhancedSkirtCollision) return;
            float now = Time.time;
            if (!transformsReset && usedPassivePose && now >= lastPassiveTime && now - lastPassiveTime < .065f) return;
            lastPassiveTime = now;
            usedPassivePose = true;
            accumulatedHalfRateDt = 0;
            Matrix4x4 frame = holder.worldToLocalMatrix * proxy[rootIdx].localToWorldMatrix * source[rootIdx].EffectiveBind;
            solver.PosePassivePanel(holder, proxy, frame);
        }

        internal void Step(
            int bodyId,
            float animationTime = 0f,
            float moveSpeed = 0f,
            float sprintBlend = 0f,
            float crouchBlend = 0f,
            bool fullDetail = true,
            float armedWeight = 0f,
            bool isVmd = false,
            bool isDead = false,
            bool halfRateSecondary = false)
        {
            if (holder == null) return;
            long profStart = RaidPerfProfiler.Begin();
            try
            {
                StepInternal(bodyId, animationTime, moveSpeed, sprintBlend, crouchBlend, fullDetail, armedWeight, isVmd, isDead, halfRateSecondary);
            }
            finally
            {
                RaidPerfProfiler.EndKawaiiPhysics(profStart);
            }
        }

        private void StepInternal(
            int bodyId,
            float animationTime,
            float moveSpeed,
            float sprintBlend,
            float crouchBlend,
            bool fullDetail,
            float armedWeight,
            bool isVmd,
            bool isDead,
            bool halfRateSecondary)
        {
            float now = portrait ? Time.unscaledTime : Time.time;
            float dt = Mathf.Clamp(now - lastClockTime, 0f, 0.05f);
            lastClockTime = now;

            // 1. Restore clean sculpted Rest basis so no secondary transform ever drifts
            for (int i = 0; i < resets.Length; i++)
            {
                ref var r = ref resets[i];
                proxy[r.Index].SetLocalPositionAndRotation(r.LocalPos, r.LocalRot);
            }

            // 1b. Stabilize Shoulder/Scapula-parented long vertical torso coats (e.g. Cheyanne/Basti/Loreley)
            // back toward their Chest_M torso drape so raising arms 70 deg for a rifle never spins coats into torso/skirts!
            if (chestIdx >= 0 && armDrapeAnchors.Length > 0 && !isDead)
            {
                Transform chestTr = proxy[chestIdx];
                Quaternion chestRot = chestTr.rotation;
                for (int i = 0; i < armDrapeAnchors.Length; i++)
                {
                    ref var a = ref armDrapeAnchors[i];
                    Transform bt = proxy[a.BoneIndex];
                    Vector3 targetPos = chestTr.TransformPoint(a.RestPosInChest);
                    Quaternion targetRot = (chestRot * a.RestRotInChest).normalized;
                    bt.position = Vector3.Lerp(bt.position, targetPos, a.PosWeight);
                    bt.rotation = Quaternion.Slerp(bt.rotation, targetRot, a.RotWeight);
                }
            }

            // 1c. Re-anchor Chest_M-parented high-waisted PMX skirts/dresses (e.g. asteria/base, clukay/skin1105205, leva/skin1105603)
            // directly onto Spine2_M so bladed rifle-aim chest yaw/pitch never swings upper pleats backward into the belly!
            if (spine2Idx >= 0 && highWaistSkirtAnchors != null && highWaistSkirtAnchors.Length > 0 && !isDead)
            {
                Transform sp2Tr = proxy[spine2Idx];
                Quaternion sp2Rot = sp2Tr.rotation;
                for (int i = 0; i < highWaistSkirtAnchors.Length; i++)
                {
                    ref var a = ref highWaistSkirtAnchors[i];
                    Transform bt = proxy[a.BoneIndex];
                    bt.position = sp2Tr.TransformPoint(a.RestPosInChest);
                    bt.rotation = (sp2Rot * a.RestRotInChest).normalized;
                }
            }

            // 2. LAYER 1: Optional legacy GFL2 baked idle playback (default OFF — clean sculpted Rest prevents
            //    cross-pose cloth distortion & loop wobble found across 108/172 skins when mapped onto Tarkov poses!)
            if (UseBakedSecondaryIdle && !isDead)
            {
                UpdateLocomotionBlendAndClocks(dt, moveSpeed, sprintBlend, crouchBlend, isVmd);
                if (bakedMotion != null && bakedBoneIds != null)
                {
                    bakedMotion.ApplyBlendedPose(
                        proxy, source, bakedBoneIds, detachedMount,
                        chestIdx, headIdx, rootIdx,
                        idleClock, walkClock, runClock, crouchClock,
                        wIdle, 0f, wWalk, wRun, wCrouch);
                }
                else if (motion != null)
                {
                    for (int i = 0; i < resets.Length; i++)
                    {
                        int bi = resets[i].Index;
                        if (motion.SampleSecondaryIdleWave(bi, animationTime, 0.75f, out Quaternion wRot, out Vector3 wPos))
                        {
                            proxy[bi].localRotation = (resets[i].LocalRot * wRot).normalized;
                            proxy[bi].localPosition = resets[i].LocalPos + wPos * 0.45f;
                        }
                    }
                }
            }

            // 3. LAYER 2: Faithful KawaiiPhysics (MIT) simulation + safe-side anti-clipping + SyncBone + XPBD
            if (solver != null && solver.BoneCount > 0 && (fullDetail || portrait || isVmd || isDead || halfRateSecondary))
            {
                bool runFullSolve = usedPassivePose || !solver.ReadyToCarry || !halfRateSecondary || isDead || (((Time.frameCount + bodyId) & 1) == 0);
                if (runFullSolve)
                {
                    usedPassivePose = false;
                    float simDt = halfRateSecondary ? Mathf.Clamp(dt + accumulatedHalfRateDt, 0f, 0.05f) : dt;
                    accumulatedHalfRateDt = 0f;
                    UpdateKawaiiColliders(isDead ? 0f : armedWeight, isVmd, isDead);
                    solver.StepAndApply(holder, proxy, simDt, portrait, isVmd, isDead ? 0f : armedWeight, isDead);
                }
                else
                {
                    accumulatedHalfRateDt = Mathf.Min(0.05f, accumulatedHalfRateDt + dt);
                    solver.CarryRootsAndWriteBack(holder, proxy);
                }
                if (pmxFollowers != null && pmxFollowers.Length > 0)
                {
                    for (int i = 0; i < pmxFollowers.Length; i++)
                    {
                        ref var f = ref pmxFollowers[i];
                        proxy[f.LegacyIndex].position = proxy[f.PmxIndex].TransformPoint(f.LocalPosInPmx);
                    }
                    for (int i = 0; i < pmxFollowers.Length; i++)
                    {
                        ref var f = ref pmxFollowers[i];
                        Quaternion qBase = (proxy[f.PmxIndex].rotation * f.LocalRotInPmx).normalized;
                        if (f.ChildLegacyIndex >= 0)
                        {
                            Vector3 liveChord = proxy[f.ChildLegacyIndex].position - proxy[f.LegacyIndex].position;
                            if (liveChord.sqrMagnitude > 1e-8f)
                            {
                                Quaternion align = Quaternion.FromToRotation(qBase * f.LocalChildDir, liveChord.normalized);
                                qBase = (align * qBase).normalized;
                            }
                        }
                        proxy[f.LegacyIndex].rotation = qBase;
                    }
                }
            }
            else if (!isDead && !isVmd) PosePassivePanel(true);

            // 3b. Subtle high-damping angular inertia (<= 6.0 deg, 0.000 deg at rest) on pose-driven cuffs & holsters
            StepDrivenGarmentInertia(dt, fullDetail, isVmd, isDead);
            if (hem != null && !isVmd)
                hem.Step(holder, proxy, solver, dt, isDead, fullDetail || portrait || halfRateSecondary || isDead);

            // 4. Authentic GFL2-calibrated anti-clipping breast physics (Raid fullDetail, VMD, & Preview; reset on corpse)
            if (isDead)
            {
                if (!breastZeroed) ResetChestSpringsToRest();
            }
            else
            {
                StepChestSprings(dt, fullDetail, moveSpeed, sprintBlend, isVmd);
            }
        }
    }
}
