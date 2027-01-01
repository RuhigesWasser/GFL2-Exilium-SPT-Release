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

        internal void SetWornPauldronsActive(bool active)
        {
            wornPauldronsTarget = active;
        }

        internal void SetWornTorsoEnvelope(WornTorsoRigEnvelope envelope)
        {
            wornTorsoEnvelope = envelope ?? WornTorsoRigEnvelope.Empty;
        }

        internal bool TryGetRestChestSpaceMatrix(out Matrix4x4 worldToRestChest, out Vector3 chestWorldPos)
        {
            if (chestIndex >= 0 && driver[chestIndex] != null && hasChestGearAnchor)
            {
                Transform drv = driver[chestIndex];
                chestWorldPos = drv.TransformPoint(chestGearAnchorDriverLocal);
                Quaternion rot = drv.rotation * source[chestIndex].Correction;
                Matrix4x4 live = Matrix4x4.TRS(chestWorldPos, rot, Vector3.one * modelScale);
                worldToRestChest = source[chestIndex].Rest * live.inverse;
                return true;
            }
            worldToRestChest = Matrix4x4.identity;
            chestWorldPos = Vector3.zero;
            return false;
        }

        private bool wearingSkinnedHood;

        internal void SetWearingSkinnedHood(bool active)
        {
            wearingSkinnedHood = active;
        }

        internal enum CommanderHeadGearMode : byte
        {
            HelmetOrMask = 0,
            StandaloneEarpiece = 1,
            Eyewear = 2,
            IdentityHeadM = 3
        }

        internal bool TryGetProxyBoneByName(string boneName, out Transform proxyTransform)
        {
            proxyTransform = null;
            if (string.IsNullOrEmpty(boneName) || ids == null || proxy == null) return false;
            if (ids.TryGetValue(boneName, out int idx) && (uint)idx < (uint)proxy.Length)
            {
                proxyTransform = proxy[idx];
                return proxyTransform != null;
            }
            return false;
        }

        private Vector3 ComputeWornGearHeadWorldPos()
        {
            Transform drv = driver[headIndex];
            Vector3 rawHeadPos = drv.TransformPoint(headGearAnchorDriverLocal);
            if (policy == null || !policy.wearTarkovGear || policy.headOnlyMode || wearingSkinnedHood ||
                chestIndex < 0 || !hasChestGearAnchor || driver[chestIndex] == null)
            {
                return rawHeadPos;
            }

            Transform chDrv = driver[chestIndex];
            Vector3 liveChestPos = chDrv.TransformPoint(chestGearAnchorDriverLocal);
            Quaternion liveChestRot = chDrv.rotation * source[chestIndex].Correction;
            Vector3 neckBottomSocket = liveChestPos + (liveChestRot * (neckRestLocalPos * modelScale));

            Quaternion liveHeadRot = drv.rotation * source[headIndex].Correction;
            Vector3 headImpliedNeckTop = rawHeadPos - (liveHeadRot * (headRestLocalPos * modelScale));
            Vector3 dislocation = headImpliedNeckTop - neckBottomSocket;

            // Compensate 68% of Spine3's +85mm forward-pitch lever-arm drop (C1 soft-clamped at 22mm)
            // + 4.5mm rest chin-to-collar settle so Head_M + all rigid headgear stay seated in the collar!
            Vector3 rawComp = -dislocation * 0.68f;
            float compMag = rawComp.magnitude;
            float maxComp = 0.022f * modelScale;
            if (compMag > 1e-5f)
                rawComp = (rawComp / compMag) * (maxComp * (float)Math.Tanh(compMag / maxComp));

            Vector3 upAxis = holder != null ? holder.transform.up : Vector3.up;
            return rawHeadPos + rawComp - upAxis * (0.0045f * modelScale);
        }

        internal bool TryGetRestHeadSpaceMatrix(out Matrix4x4 worldToRestHead, out Vector3 headWorldPos)
        {
            if (headIndex >= 0 && driver[headIndex] != null && hasHeadGearAnchor)
            {
                Transform drv = driver[headIndex];
                headWorldPos = restoreSpineNodes ? proxy[headIndex].position : ComputeWornGearHeadWorldPos();
                Quaternion rot = drv.rotation * source[headIndex].Correction;
                Matrix4x4 live = Matrix4x4.TRS(headWorldPos, rot, Vector3.one * modelScale);
                worldToRestHead = source[headIndex].Rest * live.inverse;
                return true;
            }
            worldToRestHead = Matrix4x4.identity;
            headWorldPos = Vector3.zero;
            return false;
        }

        // Hair-volume anatomical head-cage mapping from Vanilla Tarkov Male (`Bear_Head_0` on `Base HumanHead`,
        // bald cranium 195.6mm wide x 228.0mm deep, crown y=+0.1808m) onto GFL2 Male Commander (`CommanderMale` Slot 2
        // WITH full hair envelope: 203.9mm wide x 242.9mm deep, crown y=+0.1949m, ear x=+-0.0820m, y=+0.0461m, z=-0.0053m).
        // Treating Commander's outer hair volume as Bear's bald cranium (`Scale = 0.98` isotropic so hinged visors/NVGs
        // experience 0.000 deg sagittal shear) encloses >99% of raw hair natively while locking rail-mounted RAC/EXFIL
        // headsets coaxially onto Commander's ears and pairing with `WarpHelmetChinstrapPoint` + live inner-dome guard!
        internal static readonly Vector3 CommanderHeadGearScale = new Vector3(0.98f, 0.98f, 0.98f);
        private static readonly Vector3 CommanderHeadGearOffsetInHeadM = new Vector3(0.0005f, 0.0145f, -0.0330f);
        internal static Vector3 CommanderHeadGearOffsetVal => CommanderHeadGearOffsetInHeadM;

        // When wearing an over-head headset WITHOUT a helmet, Commander's anime hair crown (`_hairuber`, Y=1.836m)
        // stays full-volume rather than tucked into a helmet shell (`hairTier == 0`). Anchoring the headset at his
        // ear center (Y=1.682m, Z=+0.020m) with natural vertical arch (`ScaleY = 0.97f`) keeps the earcups locked
        // on his ears while routing the headband cleanly over his hair crown (+ subtle crown hair cushion groove).
        internal static readonly Vector3 CommanderStandaloneEarpieceScale = new Vector3(0.87f, 0.97f, 0.86f);
        private static readonly Vector3 CommanderStandaloneEarpieceOffsetInHeadM = new Vector3(0.0006f, 0.0065f, -0.0160f);

        // Dedicated anatomical eye-plane & temple-sulcus cage for all 33 EFT eyewear/goggle items:
        // Seats nose pads directly on Commander's nasal bridge (Z=+0.1135m), centers lenses cleanly in front of
        // eyes/eyelashes while tucking the top frame bar naturally behind front bangs (`_fringeuber`), and routes
        // temple arms outside pre-auricular temple skin while staying tucked inside sideburns & ear-back hair!
        internal static readonly Vector3 CommanderEyewearScale = new Vector3(0.85f, 0.80f, 0.76f);
        private static readonly Vector3 CommanderEyewearOffsetInHeadM = new Vector3(0.0005f, 0.0070f, -0.0195f);

        internal bool TryComputeCommanderHeadGearBoneLocal(
            Transform slotBone,
            Vector3 savedBoneLocalPos,
            Quaternion savedBoneLocalRot,
            CommanderHeadGearMode mode,
            out Vector3 fittedBoneLocalPos,
            out Vector3 fittedLocalScale)
        {
            fittedBoneLocalPos = savedBoneLocalPos;
            fittedLocalScale = Vector3.one;
            if (slotBone == null || headIndex < 0 || driver[headIndex] == null || !hasHeadGearAnchor)
                return false;

            Transform drv = driver[headIndex];
            Vector3 liveHeadPos = restoreSpineNodes ? proxy[headIndex].position : ComputeWornGearHeadWorldPos();
            Quaternion liveHeadRot = drv.rotation * source[headIndex].Correction;

            if (mode == CommanderHeadGearMode.IdentityHeadM)
            {
                fittedBoneLocalPos = slotBone.InverseTransformPoint(liveHeadPos);
                fittedLocalScale = Vector3.one * modelScale;
                return true;
            }

            Vector3 cageScale = mode == CommanderHeadGearMode.Eyewear
                ? CommanderEyewearScale
                : (mode == CommanderHeadGearMode.StandaloneEarpiece ? CommanderStandaloneEarpieceScale : CommanderHeadGearScale);
            Vector3 cageOffset = mode == CommanderHeadGearMode.Eyewear
                ? CommanderEyewearOffsetInHeadM
                : (mode == CommanderHeadGearMode.StandaloneEarpiece ? CommanderStandaloneEarpieceOffsetInHeadM : CommanderHeadGearOffsetInHeadM);

            // Preserve any item-specific SlotModelPositionTuner offset scaled in the upright model frame
            Vector3 savedUprightOff = Quaternion.Inverse(savedBoneLocalRot) * savedBoneLocalPos;
            Vector3 scaledExtra = Vector3.Scale(savedUprightOff, cageScale);
            Vector3 localInHeadM = (cageOffset + scaledExtra) * modelScale;

            Vector3 targetWorldPos = liveHeadPos + (liveHeadRot * localInHeadM);
            fittedBoneLocalPos = slotBone.InverseTransformPoint(targetWorldPos);
            fittedLocalScale = cageScale * modelScale;
            return true;
        }

        public void Pose(bool inspecting = false, bool fullBody = false, bool fullDetail = true, bool dead = false, bool skipSecondary = false, bool skipWeaponShift = false, bool halfRateSecondary = false, float opticalDistSqr = 0f)
        {
            WeaponShift = Vector3.zero;
            hasValidWeaponShift = false;
            directMelee = false;
            if (!Alive) return;
            ReleaseSpineNodes();
            if (dead)
            {
                ResetFootPlacement();
                walkWaistFrame = -10;
            }
            if (dead && !isDead) { frozenAnimTime = (portrait ? Time.unscaledTime : Time.time) - clockStart; isDead = true; hasArmBlend = false; secondaryPhysics?.ResetState(); }
            else if (!dead && isDead) { isDead = false; hasArmBlend = false; secondaryPhysics?.ResetState(); }

            UpdateSprintAndLocomotionState(dead);

            bool ownFullPose = !dead && fullBody && portrait && FullPresentation;
            PresentationActive = ownFullPose || (!dead && inspecting);
            if (mountRoot != null && ownFullPose != fullPresentationLast)
            {
                if (ownFullPose) mountRoot.SetParent(mountParent, false);
                else sourceMount.Apply(mountFrame, ids, proxy);
            }
            if (fullPresentationLast && !ownFullPose) motion.RestoreGameplayBasis(animatedJoints);
            fullPresentationLast = ownFullPose;

            Transform stageParent = holder.transform.parent;
            Vector3 currentPelvisStage = driver[sourceRoot].parent == stageParent
                ? driver[sourceRoot].localPosition
                : (stageParent != null ? stageParent.InverseTransformPoint(driver[sourceRoot].position) : driver[sourceRoot].position);
            Vector3 deltaPelvis = currentPelvisStage - nativePelvisRest;

            Vector3 pelvisTarget;
            if (dead)
            {
                // 1:1 follow EFT PhysX Ragdoll pelvis directly — never apply standing legHeightRatio scaling on corpses!
                pelvisTarget = driver[sourceRoot].position;
            }
            else if (policy != null && policy.wearTarkovGear)
            {
                // 1:1 pure pelvis translation with Base HumanPelvis (zero female sprint pelvis damping, zero 19cm rotational lever arm!)
                Vector3 targetHolderLocal = sourcePelvisRest + (deltaPelvis / modelScale);
                pelvisTarget = holder.transform.TransformPoint(targetHolderLocal);
            }
            else
            {
                // Damp EFT's excessive T-pose-to-sprint pelvis drop (-13 cm) toward GFL2 slg_Run's athletic -5.5 cm drop
                float verticalRatio = legHeightRatio * (deltaPelvis.y < 0f ? Mathf.Lerp(1f, 0.58f, sprintBlend) : 1f);
                float horizStrideRatio = Mathf.Lerp(1f, legHeightRatio, 0.65f);
                Vector3 scaledStageDelta = new Vector3(
                    deltaPelvis.x * horizStrideRatio,
                    deltaPelvis.y * verticalRatio,
                    deltaPelvis.z * horizStrideRatio);

                if (policy != null && policy.mascotMode)
                {
                    scaledStageDelta.y = 0f;
                }
                Vector3 targetHolderLocal = sourcePelvisRest + (scaledStageDelta / modelScale);
                pelvisTarget = holder.transform.TransformPoint(targetHolderLocal);
            }
            if (actorRoot == sourceRoot) proxy[sourceRoot].position = pelvisTarget;
            if (driver[neckIndex] == null) proxy[neckIndex].localRotation = neckRest;
            if (driver[headIndex] == null) proxy[headIndex].localRotation = headRest;
            for (int di = 0; di < drivenOrder.Length; di++)
            {
                int i = drivenOrder[di];
                var drv = driver[i];
                if (drv != null) proxy[i].rotation = drv.rotation * source[i].Correction;
            }
            ApplyGearAnchors(ownFullPose);
            if (policy != null && policy.mascotMode && driver[sourceRoot] != null)
            {
                Vector3 upAxis = holder.transform.up;
                Vector3 rawFwd = (driver[sourceRoot].rotation * source[sourceRoot].Correction) * Vector3.forward;
                Vector3 flatFwd = Vector3.ProjectOnPlane(rawFwd, upAxis);
                if (flatFwd.sqrMagnitude > 0.0001f)
                    proxy[sourceRoot].rotation = Quaternion.LookRotation(flatFwd.normalized, upAxis);
            }
            if (actorRoot != sourceRoot) proxy[actorRoot].position += pelvisTarget - proxy[sourceRoot].position;
            if (limbs == null)
            {
                if (!dead && mascotLocomotion != null)
                {
                    float nowClk = portrait ? Time.unscaledTime : Time.time;
                    float mDt = Mathf.Clamp(nowClk - lastMascotClock, 0f, 0.05f);
                    lastMascotClock = nowClk;
                    mascotWalkClock += mDt * Mathf.Clamp(smoothedHorizSpeed / 1.55f, 0.70f, 1.85f);
                    Quaternion rootRestLocal = source[sourceRoot].Parent >= 0
                        ? (source[source[sourceRoot].Parent].Bind * source[sourceRoot].Rest).rotation
                        : source[sourceRoot].Rest.rotation;
                    mascotLocomotion.Apply(proxy, mascotBoneIndices, actorRoot, sourceRoot, rootRestLocal, holder.transform, portrait ? 0f : smoothedHorizSpeed, AnimationTime, mascotWalkClock);
                }
                SyncEnemyHitboxesLive(dead);
                return;
            }

            bool lockTarkovGear = policy != null && policy.wearTarkovGear;
            if (!ownFullPose && !dead && !lockTarkovGear)
                ApplySprintAndSpineAlignment();

            UpdateLiveTorsoFrame(limbs[0], limbs[1]);
            float crouchBlend = portrait ? 0f : Mathf.Clamp01(Mathf.InverseLerp(-0.10f, -0.34f, deltaPelvis.y) * (1f - sprintBlend));
            if (motion != null)
                motion.ApplyPose(animatedJoints, PresentationActive || portrait, AnimationTime, ownFullPose, ownFullPose, ownFullPose ? null : mountRoot, skipSecondary || dead, crouchBlend, dead);

            float liveLeftGrip = 0f, liveRightGrip = 0f;
            if (!ownFullPose && !dead)
            {
                bool headOnlyGear = policy != null && policy.headOnlyMode;
                bool fixedBody = CanPlaceCommander(dead, skipSecondary);
                bool freePosture = fixedBody && !hasTorsoKit && !wornPauldronsTarget &&
                    (wornTorsoEnvelope == null || !wornTorsoEnvelope.HasGear) && smoothedPauldronBlend < .001f;
                commanderBodyActive = fixedBody;
                lightArms = freePosture;
                if (fixedBody) UpdateCommanderTravel(holder.transform);
                stanceLock = freePosture ? StandingWeight() : 0f;
                float kneeSettle = 0f;

                // Smooth C1 foot-grounding reach guard: prevents both petite dolls AND Male Commander from ever
                // locking knees into 180 deg hyper-extension when EFT's pelvis sits above comfortable leg reach!
                float groundGate = portrait ? 1f : (1f - GlslSmoothStep(0.03f, 0.11f, deltaPelvis.y));
                if (!headOnlyGear && groundGate > 0.001f)
                {
                    Vector3 worldUp = holder.transform.up;
                    float neededPelvisDrop = 0f;
                    float reachFactor = lockTarkovGear ? 0.994f : 0.992f;
                    for (int li = 2; li <= 3; li++)
                    {
                        var leg = limbs[li];
                        if (driver[leg.End] == null) continue;
                        Vector3 hipPos = proxy[leg.A].position;
                        Vector3 kneePos = proxy[leg.B].position;
                        Vector3 ankPos = proxy[leg.End].position;
                        float maxLegReach = (Vector3.Distance(hipPos, kneePos) + Vector3.Distance(kneePos, ankPos)) * reachFactor;
                        Vector3 footGoal = ComputeFootWorldGoal(leg, Vector3.zero);
                        Vector3 hipToGoal = footGoal - hipPos;
                        float vertSpan = -Vector3.Dot(hipToGoal, worldUp);
                        if (vertSpan <= 0.05f) continue;
                        Vector3 horizSpan = hipToGoal + worldUp * vertSpan;
                        float horizSq = horizSpan.sqrMagnitude;
                        float reachSq = maxLegReach * maxLegReach;
                        if (horizSq + vertSpan * vertSpan > reachSq && horizSq < reachSq * 0.85f)
                        {
                            float maxVert = Mathf.Sqrt(Mathf.Max(0.01f, reachSq - horizSq));
                            neededPelvisDrop = Mathf.Max(neededPelvisDrop, vertSpan - maxVert);
                        }
                    }
                    if (fixedBody) kneeSettle = (MatchStance(neededPelvisDrop, worldUp) - neededPelvisDrop) * groundGate;
                    float maxPelvisDrop = lockTarkovGear ? 0.048f : 0.16f;
                    float appliedDrop = Mathf.Min(neededPelvisDrop, maxPelvisDrop) * groundGate;
                    if (appliedDrop > 0.0001f)
                    {
                        proxy[actorRoot].position -= worldUp * appliedDrop;
                        if (lockTarkovGear)
                        {
                            // Keep Chest_M (armor/collar) + Head_M (helmet/visor/glasses) 100.000% locked after pelvis settle!
                            ApplyGearAnchors(ownFullPose);
                            UpdateLiveTorsoFrame(limbs[0], limbs[1]);
                        }
                    }
                }

                // The local first-person lower body is positioned separately after this pass.
                if (skipSecondary && ownerPlayer != null && ownerPlayer.IsYourPlayer)
                    ResetFootPlacement();
                else
                    PrepareFootPlacement(deltaPelvis.y);
                if (!fixedBody)
                {
                    SolveLimb(limbs[2], Vector3.zero, dead);
                    SolveLimb(limbs[3], Vector3.zero, dead);
                }
                var leftArm = limbs[0];
                var rightArm = limbs[1];
                float leftGrip = 0f, rightGrip = 0f, meleeHand = 0f;
                if (!dead && !skipWeaponShift) ComputeGripWeights(out leftGrip, out rightGrip);
                liveLeftGrip = leftGrip;
                liveRightGrip = rightGrip;
                // Skip 15-bone finger-level curls beyond 16m optical distance (sub-pixel on screen, restored instantly when zooming!)
                if (fullDetail && !dead && (portrait || opticalDistSqr <= 256f))
                {
                    UpdateGrip(leftArm);
                    float closure = UpdateGrip(rightArm);
                    if (portrait && !skipWeaponShift && !headOnlyGear && rightGrip <= .001f &&
                        closure > .001f && HasMeleePreview())
                        meleeHand = closure;
                    float relaxFingers = freePosture && IsUnarmedEmptyHands() ? .32f : 1f;
                    if (leftGrip < 0.99f) RelaxUnarmedHandFingers(leftArm, (1f - leftGrip) * relaxFingers);
                    if (rightGrip < 0.99f && meleeHand < .99f)
                        RelaxUnarmedHandFingers(rightArm, (1f - Mathf.Max(rightGrip, meleeHand)) * relaxFingers);
                }

                float targetUnarmed = (NaturalUnarmedPose && !dead && !headOnlyGear && IsUnarmedEmptyHands()) ? 1f : 0f;
                if (portrait || !hasUnarmedGate)
                {
                    smoothedUnarmedGate = targetUnarmed;
                    hasUnarmedGate = true;
                }
                else
                {
                    float gateStep = Mathf.Clamp(Time.deltaTime * 6.5f, 0.01f, 0.25f);
                    smoothedUnarmedGate = Mathf.MoveTowards(smoothedUnarmedGate, targetUnarmed, gateStep);
                }

                float targetPauldron = (lockTarkovGear && !headOnlyGear && !dead && wornPauldronsTarget) ? 1f : 0f;
                if (portrait || !hasPauldronBlend)
                {
                    smoothedPauldronBlend = targetPauldron;
                    hasPauldronBlend = true;
                }
                else
                {
                    float pauldronStep = Mathf.Clamp(Time.deltaTime * 8.0f, 0.02f, 0.30f);
                    smoothedPauldronBlend = Mathf.MoveTowards(smoothedPauldronBlend, targetPauldron, pauldronStep);
                }

                if (!dead)
                {
                    UpdateLiveTorsoFrame(leftArm, rightArm);
                    if (lockTarkovGear)
                    {
                        ApplyWornGearLiveCollarPair(leftArm, rightArm);
                    }
                    else
                    {
                        RelaxCollar(leftArm, Mathf.Max(leftGrip, rightGrip * 0.5f));
                        RelaxCollar(rightArm, rightGrip);
                    }
                    UpdateLiveTorsoFrame(leftArm, rightArm);
                }

                float pocketActive = rightGrip * (1f - 0.72f * sprintBlend);
                if (headOnlyGear)
                {
                    // Tarkov native body/arms own the held weapon in head-only tactical mode; keep WeaponShift = 0.
                    SolveLimb(rightArm, Vector3.zero, dead, rightGrip);
                    SolveLimb(leftArm, Vector3.zero, dead, leftGrip);
                }
                else if (lockTarkovGear)
                {
                    // Unified C1-continuous Armed <-> Unarmed pipeline for 1.0x Male Commander wearing native EFT vests/rigs:
                    // 1) Stage-2 2:1 Scapulohumeral Rhythm in Base HumanSpine3 frame (elevate on raise, depress -4.5 deg on hang, protract on forward reach);
                    // 2) Continuous weapon reach protection (both right comfort reach & smooth leftPullW) + exact 0.000mm palm lock;
                    // 3) Smoothly gated GFL2 Male Commander unarmed stance clearing forearm twist + Bag_R01 thigh holster!
                    float rawMaleUnarmed = GlslSmoothStep(0f, 1f, smoothedUnarmedGate) *
                                           GlslSmoothStep(0f, 1f, 1f - rightGrip) *
                                           (1f - GlslSmoothStep(0.15f, 0.75f, sprintBlend));
                    // The equipment-free player already has a complete animated
                    // hands track. A second hanging pose can override its release.
                    float maleUnarmedGate = rawMaleUnarmed * (1f - smoothedPauldronBlend);
                    if (freePosture)
                    {
                        float held = Mathf.Min(leftGrip, rightGrip);
                        lowLeft = held * CrossBodyLow(leftArm);
                        lowRight = held * CrossBodyLow(rightArm);
                    }

                    if (!dead)
                    {
                        float rhythmKeep = (1f - smoothedPauldronBlend) * ((wornTorsoEnvelope != null && wornTorsoEnvelope.HasGear) ? 0.25f : 1f);
                        if (rhythmKeep > 0.001f)
                        {
                            Vector3 intendedL = ComputeMaleIntendedArmGoal(leftArm, leftGrip, maleUnarmedGate, 0.956f, +0.032f, 0.068f);
                            Vector3 intendedR = ComputeMaleIntendedArmGoal(rightArm, rightGrip, maleUnarmedGate, 0.952f, -0.018f, 0.105f);
                            ApplyWornGearScapulaRhythm(leftArm, intendedL, rhythmKeep);
                            ApplyWornGearScapulaRhythm(rightArm, intendedR, rhythmKeep);
                        }
                        if (smoothedPauldronBlend > 0.001f)
                        {
                            AlignWornPauldronShoulder(leftArm, smoothedPauldronBlend);
                            AlignWornPauldronShoulder(rightArm, smoothedPauldronBlend);
                        }
                        UpdateLiveTorsoFrame(leftArm, rightArm);
                    }

                    if (rightGrip > 0.0001f && driver[rightArm.End] != null)
                    {
                        float leftPullW = GlslSmoothStep(0.02f, 0.22f, leftGrip) * leftGrip;
                        bool hasTorsoGear = wornTorsoEnvelope != null && wornTorsoEnvelope.HasGear;
                        Vector3 natRightGoal0 = driver[rightArm.End].TransformPoint(rightArm.GoalOffset * rightGrip);
                        Vector3 chestWorldRef = chestIndex >= 0 ? proxy[chestIndex].position : (proxy[leftArm.A].position + proxy[rightArm.A].position) * 0.5f;
                        Vector3 offFromChest = natRightGoal0 - chestWorldRef;
                        float offUpChest = Vector3.Dot(offFromChest, liveTorsoUp);
                        float offFwdChest = Vector3.Dot(offFromChest, liveTorsoForward);
                        float rigFrontGate = hasTorsoGear
                            ? (GlslSmoothStep(0.02f, 0.10f, offFwdChest) *
                               GlslSmoothStep(-0.40f, -0.28f, offUpChest) *
                               (1f - GlslSmoothStep(0.14f, 0.22f, offUpChest)) *
                               (1f - 0.75f * sprintBlend) * rightGrip)
                            : 0f;

                        // Proportional kinematic extension matching:
                        // EFT's native arms are 547.5mm (296.5mm upper + 251.0mm fore) while Commander's are 511.8mm.
                        // Matching EFT's live extension fraction prevents BOTH arms from ever hyper-extending into
                        // straight diagonal sticks (which previously drove elbow height -> 0 and pierced pauldrons),
                        // while keeping standard across-chest holds (70%..82% reach) at 0mm weapon shift!
                        float natRightFrac = 0.80f;
                        if (driver[rightArm.A] != null)
                        {
                            float natDistR = Vector3.Distance(driver[rightArm.A].position, driver[rightArm.End].position);
                            natRightFrac = natDistR / Mathf.Max(0.45f, rightArm.NativeRestArmLen * modelScale);
                        }
                        float natLeftFrac = 0.82f;
                        if (driver[leftArm.A] != null && driver[leftArm.End] != null)
                        {
                            float natDistL = Vector3.Distance(driver[leftArm.A].position, driver[leftArm.End].position);
                            natLeftFrac = natDistL / Mathf.Max(0.45f, leftArm.NativeRestArmLen * modelScale);
                        }

                        Vector3 shift = Vector3.zero;
                        Vector3 rightOrigin0 = proxy[rightArm.A].position;
                        float rightArmWorldLen = Vector3.Distance(rightOrigin0, proxy[rightArm.B].position) +
                                                 Vector3.Distance(proxy[rightArm.B].position, proxy[rightArm.End].position);
                        // Note: 547.5 / 511.8 = 1.070 (+7% natural fraction offset at shift=0), so +0.085 keeps all
                        // comfortably bent rifle holds (<= 91.5%..93.5%, <= 138 deg) at 0mm shift while preventing straight-arm lockout!
                        float rightComfortRatio = Mathf.Clamp(natRightFrac + 0.090f, 0.915f, 0.938f);
                        float rightComfortReach = rightArmWorldLen * rightComfortRatio;
                        Vector3 toRight0 = natRightGoal0 - rightOrigin0;
                        float distRight0 = toRight0.magnitude;
                        if (distRight0 > rightComfortReach && distRight0 > 1e-4f)
                        {
                            float excessR = SoftExcess(distRight0 - rightComfortReach, 0.014f * modelScale);
                            shift -= (toRight0 / distRight0) * (excessR * rightGrip);
                        }

                        float leftComfortRatio = Mathf.Clamp(natLeftFrac + 0.095f, 0.935f, 0.952f);
                        if (leftPullW > 0.0001f && driver[leftArm.End] != null)
                        {
                            Vector3 leftOrigin = proxy[leftArm.A].position;
                            float leftArmWorldLen = Vector3.Distance(leftOrigin, proxy[leftArm.B].position) +
                                                    Vector3.Distance(proxy[leftArm.B].position, proxy[leftArm.End].position);
                            float leftComfortReach = leftArmWorldLen * leftComfortRatio;
                            Vector3 toLeft = (driver[leftArm.End].TransformPoint(leftArm.GoalOffset * leftGrip) + shift) - leftOrigin;
                            float distLeft = toLeft.magnitude;
                            if (distLeft > leftComfortReach && distLeft > 1e-4f)
                            {
                                float excessL = SoftExcess(distLeft - leftComfortReach, 0.014f * modelScale);
                                shift -= (toLeft / distLeft) * (excessL * leftPullW);
                            }
                        }

                        // Finish weapon reach first. The shoulder may only adapt to this target.
                        if (freePosture)
                        {
                            TurnThoraxForReach(leftGrip, rightGrip);
                            MatchUnladenShoulder(leftArm, leftGrip, shift * leftGrip);
                            MatchUnladenShoulder(rightArm, rightGrip, shift);
                        }
                        SolveLimb(rightArm, shift, dead, rightGrip);

                        // Bounded mid-forearm front-pouch cushion (<= 18mm pauldron / <= 28mm sleeveless, vs legacy 92mm):
                        // Clears bulky front magazine pouches cleanly while strictly preserving bent elbow comfort AND
                        // < 7 deg coaxial pauldron alignment on BOTH shoulders!
                        if (rigFrontGate > 0.001f && TryGetRestChestSpaceMatrix(out Matrix4x4 worldToRestChest, out _))
                        {
                            float effSleeveR = Mathf.Lerp(0.049f, 0.045f, smoothedPauldronBlend) * modelScale;
                            float minClear = EvaluateForearmTorsoClearance(
                                proxy[rightArm.B].position, proxy[rightArm.End].position,
                                worldToRestChest, effSleeveR, out Vector3 pushOutWorld);
                            if (minClear < 0.007f)
                            {
                                float maxMicroPush = Mathf.Lerp(0.028f, 0.018f, smoothedPauldronBlend) * modelScale;
                                float stepPush = Mathf.Min(maxMicroPush, (0.007f - minClear) * 0.95f) * rigFrontGate;
                                if (stepPush > 0.0005f)
                                {
                                    shift += pushOutWorld * stepPush;
                                    if (leftPullW > 0.05f && driver[leftArm.End] != null)
                                    {
                                        Vector3 lOrig = proxy[leftArm.A].position;
                                        float postRatio = Mathf.Lerp(0.952f, 0.936f, smoothedPauldronBlend);
                                        float lMax = (Vector3.Distance(lOrig, proxy[leftArm.B].position) +
                                                      Vector3.Distance(proxy[leftArm.B].position, proxy[leftArm.End].position)) * postRatio;
                                        Vector3 toLAft = (driver[leftArm.End].TransformPoint(leftArm.GoalOffset * leftGrip) + shift) - lOrig;
                                        float dLAft = toLAft.magnitude;
                                        if (dLAft > lMax && dLAft > 1e-4f)
                                        {
                                            Vector3 unitL = toLAft / dLAft;
                                            Vector3 latPull = Vector3.ProjectOnPlane(unitL, liveTorsoForward);
                                            Vector3 pullDir = latPull.sqrMagnitude > 0.04f
                                                ? Vector3.Slerp(latPull.normalized, unitL, 0.32f).normalized
                                                : unitL;
                                            shift -= pullDir * (Mathf.Min(0.024f * modelScale, (dLAft - lMax) * 1.05f) * leftPullW);
                                        }
                                    }
                                    SolveLimb(rightArm, shift, dead, rightGrip);
                                }
                            }
                        }

                        Vector3 rightPalmActual = proxy[rightArm.End].TransformPoint(rightArm.SourcePalm);
                        Vector3 rightPalmTarget = driver[rightArm.End].TransformPoint(rightArm.TargetPalm) + shift;
                        shift += (rightPalmActual - rightPalmTarget) * rightGrip;
                        SolveLimb(leftArm, shift * leftGrip, dead, leftGrip);
                        WeaponShift = shift;
                        pelvisLocalWeaponShift = driver[sourceRoot] != null
                            ? driver[sourceRoot].InverseTransformVector(shift)
                            : shift;
                        hasValidWeaponShift = shift.sqrMagnitude >= 1e-8f;
                        weaponShiftFrame = Time.frameCount;
                    }
                    else
                    {
                        if (freePosture)
                        {
                            TurnThoraxForReach(leftGrip, rightGrip);
                            MatchUnladenShoulder(leftArm, 0f, Vector3.zero);
                            MatchUnladenShoulder(rightArm, 0f, Vector3.zero);
                        }
                        SolveLimb(leftArm, Vector3.zero, dead, 0f);
                        SolveLimb(rightArm, Vector3.zero, dead, 0f);
                    }

                    if (meleeHand > .001f)
                        PoseLoweredMelee(leftArm, rightArm, meleeHand);

                    if (!freePosture && maleUnarmedGate > 0.001f)
                    {
                        ApplyMaleCommanderUnarmedPose(leftArm, rightArm, maleUnarmedGate);
                    }
                    if (fixedBody)
                    {
                        SettleUnladenPelvis(kneeSettle);
                        SolveLimb(limbs[2], Vector3.zero);
                        SolveLimb(limbs[3], Vector3.zero);
                    }
                    if (freePosture)
                    {
                        float freeHands = smoothedUnarmedGate * (1f-Mathf.Max(leftGrip, rightGrip));
                        FreeWrist(leftArm, freeHands);
                        FreeWrist(rightArm, freeHands);
                        KneeRoom(limbs[2], leftArm, rightArm, unladenKneel, rightGrip);
                        KneeRoom(limbs[3], leftArm, rightArm, unladenKneel, rightGrip);
                        SleeveRoom(leftArm, leftGrip);
                        SleeveRoom(rightArm, rightGrip);
                    }
                    float pauldronUnarmedHandW = rawMaleUnarmed * smoothedPauldronBlend;
                    if (pauldronUnarmedHandW > 0.005f)
                    {
                        ApplyMalePauldronUnarmedHands(leftArm, pauldronUnarmedHandW);
                        ApplyMalePauldronUnarmedHands(rightArm, pauldronUnarmedHandW);
                    }
                }
                else if (rightGrip > 0.001f && driver[leftArm.A] != null && driver[rightArm.A] != null && driver[rightArm.End] != null)
                {
                    Vector3 nativeChest = (driver[leftArm.A].position + driver[rightArm.A].position) * .5f;
                    Vector3 sourceChest = (proxy[leftArm.A].position + proxy[rightArm.A].position) * .5f;

                    Vector3 natUp = (driver[neckIndex] != null ? (driver[neckIndex].position - driver[sourceRoot].position) : liveTorsoUp);
                    natUp = natUp.sqrMagnitude > 1e-6f ? natUp.normalized : liveTorsoUp;
                    Vector3 natRight = Vector3.ProjectOnPlane(driver[rightArm.A].position - driver[leftArm.A].position, natUp);
                    natRight = natRight.sqrMagnitude > 1e-6f ? natRight.normalized : liveTorsoRight;
                    Vector3 natFwd = Vector3.Cross(natRight, natUp);
                    natFwd = natFwd.sqrMagnitude > 1e-6f ? natFwd.normalized : liveTorsoForward;
                    if (Vector3.Dot(natFwd, liveTorsoForward) < 0f) natFwd = -natFwd;

                    Vector3 nativeGoalR = driver[rightArm.End].TransformPoint(rightArm.GoalOffset);
                    Vector3 nativeOff = nativeGoalR - nativeChest;
                    float offRight = Vector3.Dot(nativeOff, natRight);
                    float offUp = Vector3.Dot(nativeOff, natUp);
                    float offFwd = Vector3.Dot(nativeOff, natFwd);

                    float worldArmLenR = Vector3.Distance(proxy[rightArm.A].position, proxy[rightArm.B].position) +
                                         Vector3.Distance(proxy[rightArm.B].position, proxy[rightArm.End].position);

                    // Keep trigger hand outside the right bust/ribcage across narrow & wide shoulder spans
                    float minRightClear = worldTorsoHalfWidth * 0.66f;
                    float desRight = offRight >= 0f
                        ? Mathf.Max(offRight * Mathf.Lerp(1f, shoulderWidthRatio, 0.45f), Mathf.Min(offRight + 0.032f, minRightClear))
                        : offRight * shoulderWidthRatio;

                    // Cradle low-ready/patrol rifles at natural GFL2 chest-pocket height (-0.48 * ArmLen max drop)
                    // while keeping ADS high-ready shouldered sights 100% aligned
                    float upScale = armLengthRatio < 1f ? Mathf.Lerp(1f, armLengthRatio, 0.88f) : Mathf.Lerp(1f, armLengthRatio, 0.35f);
                    float petiteDrop = Mathf.Clamp01((0.92f - armLengthRatio) / 0.16f) * 0.018f;
                    float desUp = Mathf.Max(offUp * upScale - petiteDrop, -worldArmLenR * 0.48f);
                    float desFwd = offFwd * Mathf.Lerp(1f, armLengthRatio, 0.55f);

                    // Enforce physical 3D front bust/chestplate clearance + short-arm Scav (hoc_*) weapon forward clearance
                    float shortArmT = Mathf.Clamp01((0.44f - worldArmLenR) / 0.12f);
                    float frontGate = Mathf.InverseLerp(0.01f, 0.11f, offFwd) *
                                      Mathf.InverseLerp(-0.56f, -0.36f, offUp) *
                                      Mathf.InverseLerp(0.24f, 0.06f, offUp);
                    float minSafeFwd = worldChestClearance + Mathf.Lerp(0.096f, 0.145f, shortArmT);
                    if (frontGate > 0.001f)
                    {
                        float twoHandFactor = Mathf.Max(leftGrip, rightGrip * 0.92f) * (1f - 0.72f * sprintBlend);
                        if (desFwd < minSafeFwd)
                            desFwd = Mathf.Lerp(desFwd, minSafeFwd, frontGate * twoHandFactor);
                    }

                    Vector3 desiredGoalR = sourceChest + liveTorsoRight * desRight + liveTorsoUp * desUp + liveTorsoForward * desFwd;

                    // Keep trigger arm comfortably bent within 84% (94.5% on short-armed Scavs so rifles never recess into puffy winter parkas)
                    Vector3 fromRightShoulder = desiredGoalR - proxy[rightArm.A].position;
                    float maxComfortR = Mathf.Max(0.16f, worldArmLenR * Mathf.Lerp(0.84f, 0.945f, shortArmT));
                    float curDistR = fromRightShoulder.magnitude;
                    if (curDistR > maxComfortR && curDistR > 1e-4f)
                    {
                        Vector3 clampedR = proxy[rightArm.A].position + (fromRightShoulder / curDistR) * maxComfortR;
                        float clampedFwd = Vector3.Dot(clampedR - sourceChest, liveTorsoForward);
                        float fwdFloor = minSafeFwd * Mathf.Lerp(0.94f, 1.00f, shortArmT);
                        float floorBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.35f, frontGate));
                        if (floorBlend > 0.001f && clampedFwd < fwdFloor)
                            clampedR += liveTorsoForward * ((fwdFloor - clampedFwd) * floorBlend);
                        desiredGoalR = clampedR;
                    }

                    Vector3 sprintFollowGoalR = sourceChest +
                        liveTorsoRight * (offRight * shoulderWidthRatio) +
                        liveTorsoUp * (offUp * Mathf.Lerp(1f, armLengthRatio, 0.65f)) +
                        liveTorsoForward * (offFwd * Mathf.Lerp(1f, armLengthRatio, 0.65f));
                    desiredGoalR = Vector3.Lerp(sprintFollowGoalR, desiredGoalR, 1f - 0.72f * sprintBlend);

                    Vector3 shift = (desiredGoalR - nativeGoalR) * rightGrip;
                    if (leftGrip > 0.05f && driver[leftArm.End] != null)
                    {
                        Vector3 leftOrigin = proxy[leftArm.A].position;
                        float leftReach = (Vector3.Distance(leftOrigin, proxy[leftArm.B].position) +
                                           Vector3.Distance(proxy[leftArm.B].position, proxy[leftArm.End].position)) * Mathf.Lerp(0.935f, 0.97f, shortArmT);
                        Vector3 toLeft = (driver[leftArm.End].TransformPoint(leftArm.GoalOffset) + shift) - leftOrigin;
                        float leftDist = toLeft.magnitude;
                        if (leftDist > leftReach && leftDist > 0.001f)
                        {
                            Vector3 pull = (toLeft / leftDist) * (Mathf.Min(leftDist - leftReach, 0.16f) * leftGrip);
                            float pocketPullDamp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.28f, frontGate)) *
                                                   Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.35f, pocketActive));
                            if (pocketPullDamp > 0.001f)
                            {
                                float backComp = Vector3.Dot(pull, liveTorsoForward);
                                if (backComp > 0f) pull -= liveTorsoForward * (backComp * 0.85f * pocketPullDamp);
                            }
                            shift -= pull;
                        }
                    }

                    // Prevent excessive backward weapon shift from slamming rifles inside puffy torso coats/parkas
                    float shiftBack = Vector3.Dot(shift, liveTorsoForward);
                    float maxBackShift = Mathf.Lerp(-0.14f, -0.075f, shortArmT);
                    float backLimitBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.28f, frontGate));
                    if (backLimitBlend > 0.001f && shiftBack < maxBackShift)
                        shift += liveTorsoForward * ((maxBackShift - shiftBack) * backLimitBlend);

                    if (leftGrip > 0.1f && driver[leftArm.End] != null)
                    {
                        Vector3 leftOrigin = proxy[leftArm.A].position;
                        float leftArmWorldLen = Vector3.Distance(leftOrigin, proxy[leftArm.B].position) +
                                                Vector3.Distance(proxy[leftArm.B].position, proxy[leftArm.End].position);
                        float hardMaxReach = leftArmWorldLen * 0.98f + (leftArm.Collar >= 0 ? 0.030f : 0f);
                        Vector3 toLeftAfter = (driver[leftArm.End].TransformPoint(leftArm.GoalOffset) + shift) - leftOrigin;
                        float distAfter = toLeftAfter.magnitude;
                        if (distAfter > hardMaxReach && distAfter > 1e-4f)
                            shift -= (toLeftAfter / distAfter) * ((distAfter - hardMaxReach) * leftGrip);
                    }

                    SolveLimb(rightArm, shift, dead, rightGrip);
                    Vector3 rightPalmActual = proxy[rightArm.End].TransformPoint(rightArm.SourcePalm);
                    Vector3 rightPalmTarget = driver[rightArm.End].TransformPoint(rightArm.TargetPalm) + shift;
                    shift += (rightPalmActual - rightPalmTarget) * rightGrip;
                    SolveLimb(leftArm, shift * leftGrip, dead, leftGrip);
                    WeaponShift = shift;
                    pelvisLocalWeaponShift = driver[sourceRoot] != null
                        ? driver[sourceRoot].InverseTransformVector(shift)
                        : shift;
                    hasValidWeaponShift = shift.sqrMagnitude >= 1e-8f;
                    weaponShiftFrame = Time.frameCount;
                }
                else
                {
                    bool emptyHandsRelax = NaturalUnarmedPose && !dead && !headOnlyGear && IsUnarmedEmptyHands();
                    float sprintFade = emptyHandsRelax ? (1f - GlslSmoothStep(0.15f, 0.75f, sprintBlend)) : 0f;
                    // Only suppress collar protraction toward EFT's discarded 1.85m male wrist in exact proportion to
                    // ApplyUnarmedArm's own hangWeight — if an empty-handed character waves, vaults, climbs, or sprints
                    // (hangWeight -> 0), 100% of natural collar reach remains active!
                    float hangL = sprintFade > 0.005f ? ComputeUnarmedHangWeight(leftArm, sprintFade) : 0f;
                    float hangR = sprintFade > 0.005f ? ComputeUnarmedHangWeight(rightArm, sprintFade) : 0f;

                    SolveLimb(leftArm, Vector3.zero, dead, 0f, 1f - hangL);
                    SolveLimb(rightArm, Vector3.zero, dead, 0f, 1f - hangR);
                    if (meleeHand > .001f)
                        PoseLoweredMelee(leftArm, rightArm, meleeHand);
                    else if (emptyHandsRelax)
                    {
                        if (sprintBlend < 0.85f)
                            ApplyNaturalUnarmedArms(leftArm, rightArm);
                        else
                        {
                            RelaxUnarmedHandFingers(leftArm, 1f);
                            RelaxUnarmedHandFingers(rightArm, 1f);
                        }
                    }
                }
            }
            if (dead) RestOnGround();
            else previousLift = 0f;
            if (!ownFullPose) deformation?.Apply(!fullDetail, smoothedPauldronBlend);
            if (!ownFullPose && !dead && !skipSecondary && motion != null)
            {
                var la = limbs[0];
                var ra = limbs[1];
                Vector3 dL = proxy[la.B].position - proxy[la.A].position;
                Vector3 dR = proxy[ra.B].position - proxy[ra.A].position;
                float fwdL = dL.sqrMagnitude > 1e-6f ? Vector3.Dot(dL.normalized, liveTorsoForward) : 0f;
                float fwdR = dR.sqrMagnitude > 1e-6f ? Vector3.Dot(dR.normalized, liveTorsoForward) : 0f;
                float targetL = Mathf.Clamp01(Mathf.Max(liveLeftGrip, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.42f, fwdL))));
                float targetR = Mathf.Clamp01(Mathf.Max(liveRightGrip, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.36f, fwdR))));
                if (portrait || !hasArmBlend)
                {
                    smoothedArmBlendL = targetL;
                    smoothedArmBlendR = targetR;
                    hasArmBlend = true;
                }
                else
                {
                    float blendStep = Mathf.Clamp(Time.deltaTime * 10f, 0.02f, 0.35f);
                    smoothedArmBlendL = Mathf.MoveTowards(smoothedArmBlendL, targetL, blendStep);
                    smoothedArmBlendR = Mathf.MoveTowards(smoothedArmBlendR, targetR, blendStep);
                }
                motion.ApplySecondaryPose(animatedJoints, mountRoot, smoothedArmBlendL, smoothedArmBlendR);
            }
            if (!ownFullPose && !dead && !portrait && !inspecting && ownerPlayer != null &&
                !ownerPlayer.IsYourPlayer && headIndex >= 0 && neckIndex >= 0 && baseEyeL != null && baseEyeR != null)
                FacialExpressionEngine.ApplyNearbyPose(ownerBodyId, proxy[neckIndex], proxy[headIndex]);
            if (ownFullPose)
                secondaryPhysics?.ResetState();
            else if (!skipSecondary)
            {
                if (dead)
                {
                    // Settle corpse cloth/hair smoothly onto the real floor under world gravity until CorpseSettled!
                    secondaryPhysics?.Step(ownerBodyId, AnimationTime, 0f, 0f, 0f, true, 0f, false, isDead: true);
                }
                else
                {
                    float armedW = Mathf.Max(liveLeftGrip, liveRightGrip);
                    if (armedW < 0.01f && portrait && ResolveWeaponTransform() != null) armedW = 1f;
                    secondaryPhysics?.Step(ownerBodyId, AnimationTime, smoothedHorizSpeed, sprintBlend, crouchBlend, fullDetail, armedW, false, isDead: false, halfRateSecondary: halfRateSecondary);
                }
            }
            else if (dead && !portrait)
                secondaryPhysics?.PoseDistantHem();
            else if (!dead && !portrait && (ownerPlayer == null || !ownerPlayer.IsYourPlayer))
                secondaryPhysics?.PosePassivePanel(false);
            if (ownFullPose)
            {
                var up = holder.transform.up;
                float lift = float.PositiveInfinity;
                foreach (var l in limbs)
                    if (l.IsFoot && driver[l.End] != null)
                    {
                        var floor = driver[l.End].position + up * l.WorldSoleAnkleLift;
                        lift = Mathf.Min(lift, Vector3.Dot(proxy[l.End].position - floor, up));
                    }
                if (!float.IsInfinity(lift)) proxy[actorRoot].position -= up * lift;
            }
            if (mountFrame != null && !ownFullPose) PlaceMount();
            UpdateOrnaments();
            if (baseEyeL != null && baseEyeR != null && headIndex >= 0)
                FacialExpressionEngine.ApplyEyeGaze(ownerBodyId, portrait, dead, ownFullPose, proxy[headIndex], baseEyeL, baseEyeR, baseEyeLRestLocal, baseEyeRRestLocal);
            SyncEnemyHitboxesLive(dead);
        }

        private void ApplyGearAnchors(bool ownFullPose)
        {
            if (gearAnchorBones == null) return;
            for (int gi = 0; gi < gearAnchorBones.Length; gi++)
            {
                int bi = gearAnchorBones[gi];
                var drv = driver[bi];
                if (drv == null) continue;
                if (bi == headIndex && !ownFullPose)
                    proxy[bi].position = ComputeWornGearHeadWorldPos();
                else
                    proxy[bi].position = drv.TransformPoint(gearAnchorDriverLocalPos[gi]);
            }
            if (policy != null && policy.wearTarkovGear && !ownFullPose)
                StabilizeWornGearNeck(policy.headOnlyMode);
        }

        private Vector3 ComputeMaleIntendedArmGoal(Limb l, float gripWeight, float unarmedGate, float dropFrac, float fwdMeters, float outFromShoulder)
        {
            Transform a = proxy[l.A], b = proxy[l.B], end = proxy[l.End];
            Vector3 origin = a.position;
            Vector3 natGoal = driver[l.End] != null
                ? driver[l.End].TransformPoint(l.GoalOffset * gripWeight)
                : end.position;
            if (unarmedGate <= 0.001f) return natGoal;

            float armLen = Vector3.Distance(origin, b.position) + Vector3.Distance(b.position, end.position);
            Vector3 outward = liveTorsoRight * l.SideSign;
            Vector3 spineRef = proxy[sourceRoot].position;
            float shLat = Mathf.Max(0.08f, Vector3.Dot(origin - spineRef, outward));
            float baseHalfW = (wornTorsoEnvelope != null && wornTorsoEnvelope.HasGear)
                ? Mathf.Max(worldTorsoHalfWidth, wornTorsoEnvelope.SideHalfWidth * modelScale)
                : worldTorsoHalfWidth;
            float minClearLat = baseHalfW + (l.SideSign > 0f ? 0.082f : 0.062f) * modelScale;
            float latFromShoulder = Mathf.Max(outFromShoulder * modelScale, minClearLat - shLat);

            Vector3 unarmedGoal = origin
                - liveTorsoUp * (armLen * dropFrac)
                + outward * latFromShoulder
                + liveTorsoForward * (fwdMeters * modelScale);

            return Vector3.Lerp(natGoal, unarmedGoal, unarmedGate);
        }

        private void ApplyMaleCommanderUnarmedPose(Limb leftArm, Limb rightArm, float unarmedGate)
        {
            // Asymmetric holster-clearing GFL2 Control_CommanderMale_Idle_0_Loop posture:
            // Left hangs naturally at +0.068m out / +0.032m fwd; Right hangs at +0.105m out / -0.018m fwd
            // to clear the Bag_R01 right-thigh pistol holster & holstered grip cleanly!
            ApplyMaleUnarmedArm(leftArm, unarmedGate, 0.956f, +0.032f, 0.068f);
            ApplyMaleUnarmedArm(rightArm, unarmedGate, 0.952f, -0.018f, 0.105f);
        }

        private void ApplyMaleUnarmedArm(Limb l, float gateWeight, float dropFrac, float fwdMeters, float outFromShoulder)
        {
            Transform a = proxy[l.A], b = proxy[l.B], end = proxy[l.End];
            Vector3 origin = a.position;
            Vector3 curEnd = end.position;
            Vector3 curDelta = curEnd - origin;
            float curLen = curDelta.magnitude;
            if (curLen < 0.05f) return;

            float downDot = Vector3.Dot(curDelta / curLen, -liveTorsoUp);
            float hangWeight = GlslSmoothStep(-0.05f, 0.22f, downDot) * gateWeight;
            if (hangWeight <= 0.005f) return;

            // Step 1: Purge EFT RForearm1..3 residual twist on serial ElbowPart1..4 BEFORE touching Wrist.localRotation!
            deformation?.ResetForearmChainToRest(l.SideIndex, hangWeight);

            float u = Vector3.Distance(origin, b.position);
            float v = Vector3.Distance(b.position, end.position);
            float armLen = u + v;
            if (armLen < 0.12f) return;

            // Step 2: Asymmetric holster-clearing relaxed wrist goal + natural ~14 deg backward-outward elbow bend
            Vector3 outward = liveTorsoRight * l.SideSign;
            Vector3 spineRef = proxy[sourceRoot].position;
            float shLat = Mathf.Max(0.08f, Vector3.Dot(origin - spineRef, outward));
            float baseHalfW = (wornTorsoEnvelope != null && wornTorsoEnvelope.HasGear)
                ? Mathf.Max(worldTorsoHalfWidth, wornTorsoEnvelope.SideHalfWidth * modelScale)
                : worldTorsoHalfWidth;
            float minClearLat = baseHalfW + (l.SideSign > 0f ? 0.082f : 0.062f) * modelScale;
            float latFromShoulder = Mathf.Max(outFromShoulder * modelScale, minClearLat - shLat);

            Vector3 niceWrist = origin
                - liveTorsoUp * (armLen * dropFrac)
                + outward * latFromShoulder
                + liveTorsoForward * (fwdMeters * modelScale);

            Vector3 goal = Vector3.Lerp(curEnd, niceWrist, hangWeight);
            Vector3 delta = goal - origin;
            float requested = delta.magnitude;
            float minSpan = Mathf.Abs(u - v) + 0.001f;
            float maxSpan = armLen * 0.988f;
            float softStart = Mathf.Max(minSpan, maxSpan - 0.015f * modelScale);
            float dist = requested <= minSpan ? minSpan
                : (requested <= softStart ? requested
                    : softStart + Mathf.Max(0.002f, maxSpan - softStart) * (float)Math.Tanh((requested - softStart) / Mathf.Max(0.002f, maxSpan - softStart)));
            if (dist < 0.05f) return;
            Vector3 dir = delta / Mathf.Max(1e-5f, requested);

            Vector3 curPole = Vector3.ProjectOnPlane(b.position - origin, dir);
            Vector3 nicePole = Vector3.ProjectOnPlane(outward * 0.36f - liveTorsoForward * 0.90f - liveTorsoUp * 0.15f, dir);
            Vector3 pole = curPole.sqrMagnitude > 1e-5f ? curPole.normalized : (nicePole.sqrMagnitude > 1e-5f ? nicePole.normalized : outward);
            if (nicePole.sqrMagnitude > 1e-5f)
            {
                Vector3 mixed = Vector3.Slerp(pole, nicePole.normalized, hangWeight * 0.94f);
                mixed = Vector3.ProjectOnPlane(mixed, dir);
                if (mixed.sqrMagnitude > 1e-5f) pole = mixed.normalized;
            }

            float along = (u * u - v * v + dist * dist) / (2f * dist);
            float height = Mathf.Sqrt(Mathf.Max(0f, u * u - along * along));
            Vector3 wanted = origin + dir * along + pole * height;

            a.rotation = Quaternion.FromToRotation(b.position - origin, wanted - origin) * a.rotation;
            Vector3 reachable = origin + dir * dist;
            b.rotation = Quaternion.FromToRotation(end.position - b.position, reachable - b.position) * b.rotation;

            // Step 3: Restore pure GFL2 WristRestLocalRot, then apply ~14 deg anatomical pronation around forearm axis
            // so thumbs point forward-inward and palms face inward-back (~22 deg) toward thighs on BOTH sides!
            Quaternion preBlendRot = end.rotation;
            end.localRotation = l.WristRestLocalRot;
            Vector3 forearmVec = end.position - b.position;
            if (forearmVec.sqrMagnitude > 1e-6f && l.IndexFinger1 >= 0 && l.PinkyFinger1 >= 0)
            {
                Vector3 forearmAxis = forearmVec.normalized;
                Vector3 curRadial = Vector3.ProjectOnPlane(proxy[l.IndexFinger1].position - proxy[l.PinkyFinger1].position, forearmAxis);
                Vector3 desRadial = Vector3.ProjectOnPlane(liveTorsoForward * 0.92f - outward * 0.38f, forearmAxis);
                if (curRadial.sqrMagnitude > 1e-6f && desRadial.sqrMagnitude > 1e-6f)
                {
                    curRadial.Normalize();
                    desRadial.Normalize();
                    float signedDeg = Vector3.SignedAngle(curRadial, desRadial, forearmAxis);
                    float pronationDeg = Mathf.Clamp(signedDeg * 0.68f, -18f, 18f);
                    end.rotation = Quaternion.AngleAxis(pronationDeg, forearmAxis) * end.rotation;
                }
            }
            if (hangWeight < 0.999f)
                end.rotation = Quaternion.Slerp(preBlendRot, end.rotation, hangWeight);

            // Step 4: Natural progressive finger cascade (10 / 16 / 12 deg) + Cup_L/R arch around true transverse knuckle axis
            ApplyAnatomicalHandRelaxation(l, hangWeight, maleLadder: true);
        }

        private void ApplyMalePauldronUnarmedHands(Limb l, float gateWeight)
        {
            Transform a = proxy[l.A], b = proxy[l.B], end = proxy[l.End];
            Vector3 curDelta = end.position - a.position;
            float curLen = curDelta.magnitude;
            if (curLen < 0.05f) return;

            float downDot = Vector3.Dot(curDelta / curLen, -liveTorsoUp);
            float hangWeight = GlslSmoothStep(-0.05f, 0.22f, downDot) * gateWeight;
            if (hangWeight <= 0.005f) return;

            deformation?.ResetForearmChainToRest(l.SideIndex, hangWeight);

            Vector3 outward = liveTorsoRight * l.SideSign;
            Quaternion preBlendRot = end.rotation;
            end.localRotation = l.WristRestLocalRot;
            Vector3 forearmVec = end.position - b.position;
            if (forearmVec.sqrMagnitude > 1e-6f && l.IndexFinger1 >= 0 && l.PinkyFinger1 >= 0)
            {
                Vector3 forearmAxis = forearmVec.normalized;
                Vector3 curRadial = Vector3.ProjectOnPlane(proxy[l.IndexFinger1].position - proxy[l.PinkyFinger1].position, forearmAxis);
                Vector3 desRadial = Vector3.ProjectOnPlane(liveTorsoForward * 0.92f - outward * 0.38f, forearmAxis);
                if (curRadial.sqrMagnitude > 1e-6f && desRadial.sqrMagnitude > 1e-6f)
                {
                    curRadial.Normalize();
                    desRadial.Normalize();
                    float signedDeg = Vector3.SignedAngle(curRadial, desRadial, forearmAxis);
                    float pronationDeg = Mathf.Clamp(signedDeg * 0.68f, -18f, 18f);
                    end.rotation = Quaternion.AngleAxis(pronationDeg, forearmAxis) * end.rotation;
                }
            }
            if (hangWeight < 0.999f)
                end.rotation = Quaternion.Slerp(preBlendRot, end.rotation, hangWeight);

            ApplyAnatomicalHandRelaxation(l, hangWeight, maleLadder: true);
        }

        private void ApplyNaturalUnarmedArms(Limb leftArm, Limb rightArm)
        {
            float sprintFade = 1f - GlslSmoothStep(0.15f, 0.75f, sprintBlend);
            if (sprintFade <= 0.01f) return;

            if (policy != null && policy.wearTarkovGear)
            {
                ApplyMaleCommanderUnarmedPose(leftArm, rightArm, sprintFade);
                return;
            }
            // Gentle, graceful feminine standing arms: replaces EFT's chest-floating "air-rifle" EmptyHands pose
            // & wide male A-pose with soft waist-draped posture (clean floor shadow + clean 3rd-person silhouette!).
            ApplyUnarmedArm(leftArm, sprintFade, 0.906f, 0.036f, 0.066f);
            ApplyUnarmedArm(rightArm, sprintFade, 0.898f, 0.044f, 0.072f);
        }

        private void StabilizeWornGearNeck(bool headOnly)
        {
            if (chestIndex < 0 || neckIndex < 0 || headIndex < 0 || driver[headIndex] == null) return;
            Vector3 headTargetPos = proxy[headIndex].position;
            Quaternion headTargetRot = proxy[headIndex].rotation;

            proxy[neckIndex].localPosition = neckRestLocalPos;
            proxy[neckIndex].localRotation = neckRest;
            Vector3 neckBottomSocket = proxy[neckIndex].position;
            Quaternion neckChestRot = proxy[neckIndex].rotation;

            if (hasNativeNeckPivot && driver[neckIndex] != null)
            {
                Quaternion nkSkinDelta = driver[neckIndex].rotation * nativeNeckBindRot;
                Quaternion nkSkinRot = nkSkinDelta * sourceNeckRestWorldRot;
                Quaternion hdSkinDelta = headTargetRot * Quaternion.Inverse(sourceHeadRestWorldRot);
                Quaternion hdImpliedNeckRot = hdSkinDelta * sourceNeckRestWorldRot;
                Quaternion neckMidRot = Quaternion.Slerp(nkSkinRot, hdImpliedNeckRot, headOnly ? 0.50f : 0.44f);

                Vector3 neckTopSocket = headTargetPos - (neckMidRot * (headRestLocalPos * modelScale));
                Vector3 neckPos = Vector3.Lerp(neckBottomSocket, neckTopSocket, headOnly ? 0.35f : 0.44f);

                Vector3 diffNb = neckPos - neckBottomSocket;
                float maxCompliance = (headOnly ? 0.010f : 0.012f) * modelScale;
                if (diffNb.magnitude > maxCompliance)
                    neckPos = neckBottomSocket + diffNb.normalized * maxCompliance;

                proxy[neckIndex].position = neckPos;
                proxy[neckIndex].rotation = neckMidRot;
            }
            else
            {
                Quaternion headImpliedNeckRot = headTargetRot * Quaternion.Inverse(headRest);
                Quaternion neckMidRot = Quaternion.Slerp(neckChestRot, headImpliedNeckRot, 0.45f);
                Vector3 neckTopSocket = headTargetPos - (neckMidRot * (headRestLocalPos * modelScale));
                Vector3 sockDiff = (neckTopSocket - neckBottomSocket) * (headOnly ? 0.24f : 0.36f);
                float maxCompliance = (headOnly ? 0.010f : 0.012f) * modelScale;
                if (sockDiff.magnitude > maxCompliance)
                    sockDiff = sockDiff.normalized * maxCompliance;
                proxy[neckIndex].position = neckBottomSocket + sockDiff;
                proxy[neckIndex].rotation = neckMidRot;
            }

            proxy[headIndex].rotation = headTargetRot;
            proxy[headIndex].position = headTargetPos;
        }

        private void ApplyWornGearLiveCollarPair(Limb left, Limb right)
        {
            if (left.IsFoot || right.IsFoot || left.Collar < 0 || right.Collar < 0) return;
            if (!hasWornGearSpineScapula || nativeSpine3 == null || driver[left.Collar] == null || driver[right.Collar] == null)
            {
                ConstrainCollar(left);
                ConstrainCollar(right);
                return;
            }

            // NOTE: In EFT, Base HumanRibcage is a world-aligned camera/weapon stabilizer (rotation == Identity in
            // GUI_Gun_Idle while Spine3 yaws +25 deg and pitches +22 deg!), and vanilla Tarkov's bear_body has 0.0%
            // skinning weight on Ribcage (100% Spine3 + Collarbones). Framing Scapula_L/R strictly in Base HumanSpine3
            // (Chest_M) eliminates the +82mm Ribcage high/low shoulder bug AND keeps shoulders coupled to torso peeks!
            Transform colL = proxy[left.Collar], armL = proxy[left.A];
            Transform colR = proxy[right.Collar], armR = proxy[right.A];
            Quaternion savedArmL = armL.rotation, savedArmR = armR.rotation;

            colL.localPosition = scapulaLeftLocalPos;
            colR.localPosition = scapulaRightLocalPos;

            Quaternion sp3Live = nativeSpine3.rotation;
            Quaternion invSp3Live = Quaternion.Inverse(sp3Live);

            Quaternion lLiveSp3 = invSp3Live * driver[left.Collar].rotation;
            Quaternion lDeltaW = sp3Live * (lLiveSp3 * Quaternion.Inverse(nativeLCollarRestInSpine3)) * invSp3Live;
            Quaternion lEftBindW = sp3Live * (nativeLCollarRestInSpine3 * source[left.Collar].Correction);
            Quaternion lGfl2RestW = sp3Live * gfl2LScapRestInSpine3;
            colL.rotation = lDeltaW * Quaternion.Slerp(lEftBindW, lGfl2RestW, 0.68f);

            Quaternion rLiveSp3 = invSp3Live * driver[right.Collar].rotation;
            Quaternion rDeltaW = sp3Live * (rLiveSp3 * Quaternion.Inverse(nativeRCollarRestInSpine3)) * invSp3Live;
            Quaternion rEftBindW = sp3Live * (nativeRCollarRestInSpine3 * source[right.Collar].Correction);
            Quaternion rGfl2RestW = sp3Live * gfl2RScapRestInSpine3;
            colR.rotation = rDeltaW * Quaternion.Slerp(rEftBindW, rGfl2RestW, 0.68f);

            Vector3 scaledArmL = Vector3.Scale(colL.localScale, armL.localPosition);
            Vector3 scaledArmR = Vector3.Scale(colR.localScale, armR.localPosition);
            Transform parent = colL.parent;
            if (parent != null && scaledArmL.sqrMagnitude > 1e-8f && scaledArmR.sqrMagnitude > 1e-8f)
            {
                Vector3 restLocalL = (left.CollarRestLocalRot * scaledArmL).normalized;
                Vector3 curLocalL = (colL.localRotation * scaledArmL).normalized;
                Vector3 restWorldL = parent.TransformDirection(restLocalL);
                Vector3 diffWorldL = parent.TransformDirection(curLocalL) - restWorldL;

                Vector3 restLocalR = (right.CollarRestLocalRot * scaledArmR).normalized;
                Vector3 curLocalR = (colR.localRotation * scaledArmR).normalized;
                Vector3 restWorldR = parent.TransformDirection(restLocalR);
                Vector3 diffWorldR = parent.TransformDirection(curLocalR) - restWorldR;

                float upL = Vector3.Dot(diffWorldL, liveTorsoUp);
                float upR = Vector3.Dot(diffWorldR, liveTorsoUp);
                float fwdL = Vector3.Dot(diffWorldL, liveTorsoForward);
                float fwdR = Vector3.Dot(diffWorldR, liveTorsoForward);
                float inwL = Vector3.Dot(diffWorldL, liveTorsoRight);
                float inwR = Vector3.Dot(diffWorldR, -liveTorsoRight);

                // Stage 1: Independent L/R native collarbone motion in Base HumanSpine3 frame (zero Ribcage usage,
                // zero rigid 72% cross-side lock so each shoulder responds naturally to its own arm!)
                float upShare = Mathf.Lerp(0.72f, 0.95f, smoothedPauldronBlend);
                float fwdShare = Mathf.Lerp(0.78f, 0.95f, smoothedPauldronBlend);
                float inwShare = Mathf.Lerp(0.24f, 0.85f, smoothedPauldronBlend);
                float balUpL = Mathf.Clamp(upL * upShare, -0.055f, 0.13f);
                float balUpR = Mathf.Clamp(upR * upShare, -0.055f, 0.13f);
                float balFwdL = Mathf.Clamp(fwdL * fwdShare, -0.040f, 0.24f);
                float balFwdR = Mathf.Clamp(fwdR * fwdShare, -0.040f, 0.24f);
                float balInwL = Mathf.Max(0f, inwL * inwShare);
                float balInwR = Mathf.Max(0f, inwR * inwShare);

                Vector3 desWorldL = (restWorldL + liveTorsoUp * balUpL + liveTorsoForward * balFwdL + liveTorsoRight * balInwL).normalized;
                Vector3 desWorldR = (restWorldR + liveTorsoUp * balUpR + liveTorsoForward * balFwdR - liveTorsoRight * balInwR).normalized;
                Vector3 desLocalL = parent.InverseTransformDirection(desWorldL);
                Vector3 desLocalR = parent.InverseTransformDirection(desWorldR);
                if (desLocalL.sqrMagnitude > 1e-6f)
                    colL.localRotation = Quaternion.FromToRotation(curLocalL, desLocalL.normalized) * colL.localRotation;
                if (desLocalR.sqrMagnitude > 1e-6f)
                    colR.localRotation = Quaternion.FromToRotation(curLocalR, desLocalR.normalized) * colR.localRotation;
            }

            armL.rotation = savedArmL;
            armR.rotation = savedArmR;
            ConstrainCollar(left);
            ConstrainCollar(right);
        }

        // Stage 2: Authentic GFL2 2:1 Scapulohumeral Rhythm strictly within Chest_M / Base HumanSpine3 frame!
        private void ApplyWornGearScapulaRhythm(Limb l, Vector3 targetWristWorld, float weight = 1f)
        {
            if (l.IsFoot || l.Collar < 0 || weight <= 0.001f) return;
            Transform col = proxy[l.Collar];
            Transform arm = proxy[l.A];
            Transform parent = col.parent;
            if (parent == null) return;

            Vector3 scaledArm = Vector3.Scale(col.localScale, arm.localPosition);
            if (scaledArm.sqrMagnitude < 1e-8f) return;

            Vector3 toGoal = targetWristWorld - arm.position;
            if (toGoal.sqrMagnitude < 1e-4f) return;
            Vector3 armDir = toGoal.normalized;

            float armUpDot = Mathf.Clamp(Vector3.Dot(armDir, liveTorsoUp), -1f, 1f);
            float armFwdDot = Mathf.Clamp(Vector3.Dot(armDir, liveTorsoForward), -1f, 1f);

            // 1. High-arm / overhead raise (> -0.18): smooth 32% scapular elevation up to +18 deg
            //    (Never trigger upward shrug on bent-elbow rifle/ADS holds where elbows stay below shoulders!)
            float elevDeg = 0f;
            if (armUpDot > -0.18f)
            {
                float deltaUpDeg = (Mathf.Asin(armUpDot) - Mathf.Asin(-0.15f)) * Mathf.Rad2Deg;
                if (deltaUpDeg > 0f)
                    elevDeg = Mathf.Min(18f, deltaUpDeg * 0.32f * GlslSmoothStep(-0.18f, -0.04f, armUpDot));
            }
            // 2. Relaxed unarmed hang (< -0.72): gentle -4.5 deg shoulder settle matching Control_CommanderMale_Idle_0_Loop
            float depressDeg = -4.5f * GlslSmoothStep(0.72f, 0.92f, -armUpDot);
            float netElevDeg = (elevDeg + depressDeg) * weight;

            // 3. Forward reach (> +0.12, e.g., left forend cradle / reload / punch): smooth 30% protraction up to +18 deg (+28mm reach!)
            float protractDeg = 0f;
            if (armFwdDot > 0.08f)
            {
                float deltaFwdDeg = (Mathf.Asin(armFwdDot) - Mathf.Asin(0.12f)) * Mathf.Rad2Deg;
                if (deltaFwdDeg > 0f)
                    protractDeg = Mathf.Min(18f, deltaFwdDeg * 0.30f * GlslSmoothStep(0.08f, 0.22f, armFwdDot)) * weight;
            }

            if (Mathf.Abs(netElevDeg) < 0.01f && protractDeg < 0.01f) return;

            Quaternion savedArmRot = arm.rotation;
            Vector3 curLocal = (col.localRotation * scaledArm).normalized;
            Vector3 curWorld = parent.TransformDirection(curLocal);
            Vector3 desWorld = curWorld;

            if (Mathf.Abs(netElevDeg) > 0.01f)
            {
                Vector3 upGoal = netElevDeg >= 0f ? liveTorsoUp : -liveTorsoUp;
                desWorld = Vector3.RotateTowards(desWorld, upGoal, Mathf.Abs(netElevDeg) * Mathf.Deg2Rad, 0f);
            }
            if (protractDeg > 0.01f)
            {
                desWorld = Vector3.RotateTowards(desWorld, liveTorsoForward, protractDeg * Mathf.Deg2Rad, 0f);
            }

            Vector3 desLocal = parent.InverseTransformDirection(desWorld.normalized);
            if (desLocal.sqrMagnitude > 1e-6f)
                col.localRotation = Quaternion.FromToRotation(curLocal, desLocal.normalized) * col.localRotation;

            arm.rotation = savedArmRot;
            ConstrainCollar(l);
        }

        // Coaxially aligns Shoulder_L/R onto EFT's live Base HumanLUpperarm/RUpperarm socket when wearing heavy
        // bicep-pauldron armors (6B43, IOTV Full/Assault, Redut-T5, THOR Integrated, Osprey, etc.).
        // Paired with `pauldronMesh.bindposes` (which shifts arm-subtree bindposes by `natArmRest - cmdArmRest`),
        // `M_proxy[b] * BindPose_pauldron[b] == Identity` in rest pose — zero Scapula/back/armpit folding or shear!
        private void AlignWornPauldronShoulder(Limb l, float blend)
        {
            if (l.IsFoot || blend <= 0.001f) return;
            Transform arm = proxy[l.A];
            Transform natArm = driver[l.A];
            if (arm == null || natArm == null) return;
            arm.position = Vector3.Lerp(arm.position, natArm.position, blend);
        }

        private void SolveLimb(Limb l, Vector3 worldGoalShift, bool dead = false, float gripWeight = 0f, float collarReachScale = 1f)
        {
            Transform a = proxy[l.A], b = proxy[l.B], end = proxy[l.End];
            var mid = driver[l.B];
            var target = driver[l.End];
            if (mid == null || target == null) return;

            bool maleWornGear = policy != null && policy.wearTarkovGear;
            bool scaleGoalOffset = !l.IsFoot && maleWornGear && !policy.headOnlyMode;
            if (l.IsFoot || !(scaleGoalOffset && smoothedPauldronBlend > 0.001f))
                ConstrainCollar(l);
            Vector3 effGoalOffset = scaleGoalOffset ? (l.GoalOffset * gripWeight) : l.GoalOffset;

            Vector3 origin = a.position;
            Vector3 goal = l.IsFoot
                ? FootPlacement(l, worldGoalShift)
                : (target.TransformPoint(effGoalOffset) + worldGoalShift);

            if (l.IsFoot && !dead && !portrait && !maleWornGear && supportFrame == Time.frameCount)
                goal = ClearStandingSole(l, end, target, goal);

            Vector3 delta = goal - origin;
            float requested = delta.magnitude;
            Vector3 initialMid = b.position;
            float u = Vector3.Distance(origin, initialMid), v = Vector3.Distance(initialMid, end.position);
            if (Mathf.Min(requested, Mathf.Min(u, v)) < .00001f) return;

            // Smooth C1-continuous collar protraction on non-worn-gear rigs:
            // Passing collarTrigger itself (instead of 0.95*(u+v)) makes bisection start at 0.000mm/0.000deg at the
            // boundary while preserving 100% full collar reach on long forends, grenades, vaults, and overhead gestures!
            if (!maleWornGear && l.Collar >= 0 && l.Range != null && collarReachScale > 0.001f)
            {
                float collarTrigger = l.SideSign < 0f
                    ? (u + v) * Mathf.Lerp(1.0f, 0.93f, GlslSmoothStep(0.05f, 0.35f, gripWeight))
                    : (u + v);
                float sideGate = l.SideSign < 0f ? 1f : (1f - GlslSmoothStep(0.10f, 0.32f, gripWeight));
                float reachWeight = collarReachScale * sideGate;
                if (reachWeight > 0.001f && requested > collarTrigger)
                {
                    ReachWithCollar(l, goal, collarTrigger, reachWeight);
                    origin = a.position;
                    delta = goal - origin;
                    requested = delta.magnitude;
                    if (requested < .00001f) return;
                }
            }

            // 1. C1-continuous span + Math.Tanh soft-knee compression in final 18mm band (zero infinite angular velocity!)
            Vector3 dir = delta / requested;
            float gripSpanT = GlslSmoothStep(0.02f, 0.30f, gripWeight);
            float maxRatio = l.IsFoot ? 0.9965f : Mathf.Lerp(0.9960f, 0.9850f, gripSpanT);
            float maxSpan = (u + v) * maxRatio;
            float minSpan = Mathf.Abs(u - v) + 0.0001f;
            float softKneeStart = Mathf.Max(minSpan, maxSpan - 0.018f * modelScale);
            float dist;
            if (requested <= minSpan) dist = minSpan;
            else if (requested <= softKneeStart) dist = requested;
            else
            {
                float band = Mathf.Max(0.002f, maxSpan - softKneeStart);
                dist = softKneeStart + band * (float)Math.Tanh((requested - softKneeStart) / band);
            }

            // Compute the anatomical fallback only when the original pole
            // selection uses it. Never cache across joints or frame boundaries.
            Vector3 nativeProjSide = Vector3.zero;
            float wPole = 0f;
            var nativeStart = driver[l.A];
            if (nativeStart != null)
            {
                Vector3 nativeEndPosition = target.position;
                Vector3 nativeStartPosition = nativeStart.position;
                Vector3 nativeDelta = nativeEndPosition - nativeStartPosition;
                float nativeLen = nativeDelta.magnitude;
                if (nativeLen > 0.001f)
                {
                    Vector3 nativeDir = nativeDelta / nativeLen;
                    Vector3 nativePole = Vector3.ProjectOnPlane(mid.position - nativeStartPosition, nativeDir);
                    float poleMag = nativePole.magnitude;
                    if (poleMag > 1e-5f)
                    {
                        Vector3 mapped = Vector3.ProjectOnPlane(Quaternion.FromToRotation(nativeDir, dir) * (nativePole / poleMag), dir);
                        if (mapped.sqrMagnitude > 1e-5f)
                        {
                            nativeProjSide = mapped.normalized;
                            wPole = GlslSmoothStep(0.002f, 0.018f, poleMag);
                        }
                    }
                }
            }

            Vector3 side;
            if (wPole >= 0.9999f && nativeProjSide.sqrMagnitude > 1e-5f)
                side = nativeProjSide;
            else
            {
                Vector3 outwardPole = liveTorsoRight * l.SideSign;
                Vector3 anatRaw = l.IsFoot
                    ? (liveTorsoForward + outwardPole * 0.08f)
                    : (outwardPole * 0.45f - liveTorsoForward * 0.82f - liveTorsoUp * 0.25f);
                Vector3 fallbackSide = Vector3.ProjectOnPlane(anatRaw, dir);
                if (fallbackSide.sqrMagnitude < 1e-6f)
                    fallbackSide = Vector3.ProjectOnPlane(b.position - origin, dir);
                if (fallbackSide.sqrMagnitude > 1e-6f)
                    fallbackSide.Normalize();

                if (l.HasPrevPole && !dead)
                {
                    Vector3 prevWorld = holder.transform.TransformDirection(l.PrevPoleLocal);
                    Vector3 prevProj = Vector3.ProjectOnPlane(prevWorld, dir);
                    if (prevProj.sqrMagnitude > 1e-5f)
                    {
                        prevProj.Normalize();
                        if (fallbackSide.sqrMagnitude > 1e-5f && Vector3.Dot(prevProj, fallbackSide) > -0.25f)
                            fallbackSide = Vector3.Slerp(prevProj, fallbackSide, 0.18f).normalized;
                        else if (fallbackSide.sqrMagnitude <= 1e-5f)
                            fallbackSide = prevProj;
                    }
                }

                if (wPole <= 0.0001f || nativeProjSide.sqrMagnitude <= 1e-5f)
                    side = fallbackSide;
                else
                {
                    Vector3 slerped = Vector3.Slerp(fallbackSide, nativeProjSide, wPole);
                    slerped = Vector3.ProjectOnPlane(slerped, dir);
                    side = slerped.sqrMagnitude > 1e-5f ? slerped.normalized : nativeProjSide;
                }
            }
            if (side.sqrMagnitude < .000001f) return;
            side.Normalize();
            l.PrevPoleLocal = holder.transform.InverseTransformDirection(side);
            l.HasPrevPole = true;

            // Blend GFL2's native tactical elbow pole on non-worn-gear dolls
            if (!maleWornGear && !l.IsFoot && !dead)
            {
                float ergoGate = GlslSmoothStep(0.05f, 0.30f, gripWeight);
                if (ergoGate > 0.001f)
                {
                    Vector3 gfl2RawPole = l.SideSign > 0f
                        ? (liveTorsoRight * 0.88f - liveTorsoUp * 0.42f - liveTorsoForward * 0.12f)
                        : (-liveTorsoRight * 0.50f - liveTorsoUp * 0.64f - liveTorsoForward * 0.58f);
                    Vector3 gfl2Pole = Vector3.ProjectOnPlane(gfl2RawPole, dir);
                    if (gfl2Pole.sqrMagnitude > 1e-5f)
                    {
                        float ergoBlend = 0.30f * gripWeight * ergoGate * (1f - 0.5f * sprintBlend);
                        Vector3 mixed = Vector3.Slerp(side, gfl2Pole.normalized, ergoBlend);
                        mixed = Vector3.ProjectOnPlane(mixed, dir);
                        if (mixed.sqrMagnitude > 1e-5f) side = mixed.normalized;
                    }
                }
            }

            float along = (u * u - v * v + dist * dist) / (2f * dist);
            float height = Mathf.Sqrt(Mathf.Max(0f, u * u - along * along));
            Vector3 wanted = origin + dir * along + side * height;

            // Cylindrical 3D chest-rig / armor pouch chord-clearing elbow swivel for Male Commander (`maleWornGear`):
            // Only active on sleeveless vests/rigs (`smoothedPauldronBlend < 0.85f`), swiveling the elbow gently
            // outward around Shoulder -> Wrist (`0.000mm` wrist drift) when Commander's mid-forearm sits closer to a
            // front pouch than EFT's own live native forearm!
            if (maleWornGear && !policy.headOnlyMode && !l.IsFoot && !dead && height > 0.006f &&
                smoothedPauldronBlend < 0.85f &&
                wornTorsoEnvelope != null && wornTorsoEnvelope.HasGear &&
                TryGetRestChestSpaceMatrix(out Matrix4x4 wToRestCh, out _))
            {
                Vector3 reachPt = origin + dir * dist;
                float effR = Mathf.Lerp(0.042f, 0.034f, smoothedPauldronBlend) * modelScale;
                float natClear = EvaluateForearmTorsoClearance(mid.position, target.position, wToRestCh, 0.034f * modelScale, out _);
                float clear0 = EvaluateForearmTorsoClearance(wanted, reachPt, wToRestCh, effR, out _);
                float clearFloor = Mathf.Min(0.006f, natClear - 0.002f);
                if (clear0 < clearFloor)
                {
                    Vector3 outward = liveTorsoRight * l.SideSign;
                    Vector3 prefPole = Vector3.ProjectOnPlane(outward * 0.90f - liveTorsoUp * 0.16f - liveTorsoForward * 0.24f, dir);
                    if (prefPole.sqrMagnitude > 1e-5f)
                    {
                        prefPole.Normalize();
                        float swivT = Mathf.Clamp01((clearFloor - clear0) / 0.036f) * 0.55f * (1f - smoothedPauldronBlend / 0.85f);
                        Vector3 curPole = (wanted - (origin + dir * along)) / height;
                        Vector3 mixedPole = Vector3.Slerp(curPole, prefPole, swivT);
                        mixedPole = Vector3.ProjectOnPlane(mixedPole, dir);
                        if (mixedPole.sqrMagnitude > 1e-5f)
                        {
                            Vector3 candWanted = origin + dir * along + mixedPole.normalized * height;
                            float clearCand = EvaluateForearmTorsoClearance(candWanted, reachPt, wToRestCh, effR, out _);
                            if (clearCand > clear0)
                                wanted = candWanted;
                        }
                    }
                }
            }

            // Coupled pauldron humerus cone lock: keeps Commander's upper-arm axis coaxially inside EFT's
            // Base HumanLUpperarm/RUpperarm pauldron shell on the IK circle (0.000mm wrist drift!)
            if (maleWornGear && !policy.headOnlyMode && !l.IsFoot && !dead && smoothedPauldronBlend > 0.01f &&
                height > 0.006f && nativeStart != null)
            {
                Vector3 natUpper = mid.position - nativeStart.position;
                Vector3 natPole = Vector3.ProjectOnPlane(natUpper, dir);
                if (natPole.sqrMagnitude > 1e-5f)
                {
                    natPole.Normalize();
                    Vector3 curPole = (wanted - (origin + dir * along)) / height;
                    float poleDeg = Vector3.Angle(curPole, natPole);
                    float maxPoleDeg = Mathf.Lerp(180f, 7.5f, smoothedPauldronBlend);
                    if (poleDeg > maxPoleDeg && poleDeg > 1e-3f)
                    {
                        Vector3 clampedPole = Vector3.Slerp(natPole, curPole, maxPoleDeg / poleDeg);
                        clampedPole = Vector3.ProjectOnPlane(clampedPole, dir);
                        if (clampedPole.sqrMagnitude > 1e-5f)
                            wanted = origin + dir * along + clampedPole.normalized * height;
                    }
                }
            }

            // Analytical 3D bust + ribcage envelope clearance swivel around dir
            if (!maleWornGear && !l.IsFoot && !dead && height > 0.006f)
            {
                Vector3 spineA = proxy[sourceRoot].position;
                Vector3 spineB = proxy[neckIndex].position;
                Vector3 ab = spineB - spineA;
                float abSqr = ab.sqrMagnitude;
                Vector3 outward = liveTorsoRight * l.SideSign;

                float tElbow = abSqr > 1e-5f ? Mathf.Clamp01(Vector3.Dot(wanted - spineA, ab) / abSqr) : 0.5f;
                Vector3 spinePt = spineA + ab * tElbow;
                float latElbow = Vector3.Dot(wanted - spinePt, outward);
                Vector3 midUpper = Vector3.Lerp(origin, wanted, 0.48f);
                float tUpper = abSqr > 1e-5f ? Mathf.Clamp01(Vector3.Dot(midUpper - spineA, ab) / abSqr) : 0.75f;
                Vector3 upperSpinePt = spineA + ab * tUpper;
                float latUpper = Vector3.Dot(midUpper - upperSpinePt, outward);

                Vector3 bustCenter = spineA + ab * 0.72f + liveTorsoForward * (worldChestClearance * 0.42f);
                Vector3 relBust = midUpper - bustCenter;
                float bx = Vector3.Dot(relBust, outward) / Mathf.Max(0.09f, worldTorsoHalfWidth + 0.030f);
                float by = Vector3.Dot(relBust, liveTorsoUp) / (0.145f * modelScale);
                float bz = Vector3.Dot(relBust, liveTorsoForward) / Mathf.Max(0.09f, worldChestClearance * 0.72f + 0.032f);
                float bustEllipsoid = bx * bx + by * by + bz * bz;

                float minLat = worldTorsoHalfWidth + 0.036f;
                float deficit = Mathf.Max(minLat - latElbow, minLat * 0.92f - latUpper);
                if (bustEllipsoid < 1.0f)
                    deficit = Mathf.Max(deficit, (1f - Mathf.Sqrt(Mathf.Max(0f, bustEllipsoid))) * 0.13f);

                if (deficit > 0.001f)
                {
                    Vector3 preferredPoleDir = Vector3.ProjectOnPlane(outward * 0.86f + liveTorsoForward * 0.22f - liveTorsoUp * 0.42f, dir);
                    Vector3 curPoleDir = (wanted - (origin + dir * along)) / height;
                    if (preferredPoleDir.sqrMagnitude > 1e-5f)
                    {
                        preferredPoleDir.Normalize();
                        float swivelBlend = Mathf.Clamp01(deficit / Mathf.Max(0.032f, height * 0.85f));
                        Vector3 blendedPole = Vector3.Slerp(curPoleDir, preferredPoleDir, swivelBlend);
                        blendedPole = Vector3.ProjectOnPlane(blendedPole, dir);
                        if (blendedPole.sqrMagnitude > 1e-5f)
                            wanted = origin + dir * along + blendedPole.normalized * height;
                    }
                }
            }

            a.rotation = Quaternion.FromToRotation(b.position - origin, wanted - origin) * a.rotation;
            Vector3 reachable = origin + dir * dist;
            // The parent was rotated above. Read this joint again after that write.
            Vector3 liveEnd = end.position;
            b.GetPositionAndRotation(out var liveMid, out var liveRotation);
            b.rotation = Quaternion.FromToRotation(liveEnd - liveMid, reachable - liveMid) * liveRotation;
            end.rotation = target.rotation * source[l.End].Correction;
        }
    }
}
