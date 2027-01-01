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

        internal Transform ResolveWeaponTransform()
        {
            if (ownerPlayer != null)
            {
                if (ownerPlayer.FirstPersonPointOfView) return null;
                return ownerPlayer.HandsController?.HandsHierarchy?.Self ?? ownerPlayer.PlayerBones?.Weapon_Root_Anim;
            }
            if (ownerObserved != null)
            {
                var bab = ownerObserved.BundleAnimationBones;
                return bab?._handsHierarchy?.Self ?? ownerObserved.WeaponRoot?.Original ?? ownerObserved.PlayerBones?.Weapon_Root_Anim;
            }
            if (ownerPoser != null)
            {
                object wAnim = PoserWeaponAnimatorField?.GetValue(ownerPoser);
                var wRoot = ownerPoser.PBones?.Weapon_Root_Anim;
                if (wAnim == null || wRoot == null || !wRoot.gameObject.activeInHierarchy) return null;
                return wRoot;
            }
            return null;
        }

        private static FieldInfo PlayerMarkersField => EftReflectionBindings.PlayerMarkersField;
        private static FieldInfo PlayerGripRefsField => EftReflectionBindings.PlayerGripRefsField;
        private static FieldInfo PlayerLimbsField => EftReflectionBindings.PlayerLimbsField;
        private static FieldInfo PlayerRawWeightField => EftReflectionBindings.PlayerRawWeightField;
        private static FieldInfo BabLimbsField => EftReflectionBindings.BabLimbsField;
        private static FieldInfo PoserWeaponAnimatorField => EftReflectionBindings.PoserWeaponAnimatorField;

        private static readonly Func<Player, float> PlayerRawWeightGetter = BuildPlayerRawWeightGetter();

        private static Func<Player, float> BuildPlayerRawWeightGetter()
        {
            var f = PlayerRawWeightField;
            if (f == null || f.FieldType != typeof(float)) return null;
            try
            {
                var p = System.Linq.Expressions.Expression.Parameter(typeof(Player), "p");
                var access = System.Linq.Expressions.Expression.Field(p, f);
                return System.Linq.Expressions.Expression.Lambda<Func<Player, float>>(access, p).Compile();
            }
            catch
            {
                return null;
            }
        }

        private void ComputeGripWeights(out float leftGrip, out float rightGrip)
        {
            leftGrip = 0f;
            rightGrip = 0f;
            if (ownerPlayer != null)
            {
                if (ownerPlayer.FirstPersonPointOfView) return;
                var hands = ownerPlayer.HandsController;
                if (hands == null || hands is Player.EmptyHandsController) return;

                if (!ReferenceEquals(cachedLimbsHost, ownerPlayer))
                {
                    cachedLimbsHost = ownerPlayer;
                    cachedLimbsIk = PlayerLimbsField?.GetValue(ownerPlayer) as RootMotion.FinalIK.LimbIK[];
                }
                var limbsIk = cachedLimbsIk;
                if (limbsIk != null && limbsIk.Length > 1 && limbsIk[0]?.solver != null && limbsIk[1]?.solver != null)
                {
                    rightGrip = Mathf.Clamp01(limbsIk[1].solver.IKPositionWeight);
                    if (rightGrip > 0.001f)
                        leftGrip = Mathf.Clamp01(limbsIk[0].solver.IKPositionWeight);
                }
                else
                {
                    if (!ReferenceEquals(cachedGripHost, ownerPlayer) || cachedMarkers == null)
                    {
                        cachedGripHost = ownerPlayer;
                        cachedMarkers = PlayerMarkersField?.GetValue(ownerPlayer) as Transform[];
                        cachedGripRefs = PlayerGripRefsField?.GetValue(ownerPlayer) as Transform[];
                    }
                    EvaluateMarkerDistances(cachedMarkers, cachedGripRefs, ownerPlayer.PlayerBones, 0.12f, 0.02f, out leftGrip, out rightGrip);
                }
                if (leftGrip > 0f && ownerPlayer.LeftHandInteractionTarget != null && ownerPlayer.ThirdIkWeight != null)
                    leftGrip *= 1f - Mathf.Clamp01(ownerPlayer.ThirdIkWeight.Value);
                if (leftGrip > 0f)
                {
                    float rawW = PlayerRawWeightGetter != null
                        ? PlayerRawWeightGetter(ownerPlayer)
                        : (PlayerRawWeightField?.GetValue(ownerPlayer) is float boxedW ? boxedW : 0f);
                    if (rawW > 0.005f)
                        leftGrip *= 1f - Mathf.Clamp01(rawW);
                }
                return;
            }

            if (ownerObserved != null)
            {
                var bab = ownerObserved.BundleAnimationBones;
                if (bab == null || bab._itemInHands == null) return;
                if (!ReferenceEquals(cachedLimbsHost, bab))
                {
                    cachedLimbsHost = bab;
                    cachedLimbsIk = BabLimbsField?.GetValue(bab) as RootMotion.FinalIK.LimbIK[];
                }
                var limbsIk = cachedLimbsIk;
                if (limbsIk != null && limbsIk.Length > 1 && limbsIk[0]?.solver != null && limbsIk[1]?.solver != null)
                {
                    rightGrip = Mathf.Clamp01(limbsIk[1].solver.IKPositionWeight);
                    if (rightGrip > 0.001f)
                        leftGrip = Mathf.Clamp01(limbsIk[0].solver.IKPositionWeight);
                }
                else
                {
                    EvaluateMarkerDistances(bab._markers, bab._gripReferences, ownerObserved.PlayerBones, 0.14f, 0.025f, out leftGrip, out rightGrip);
                }
                if (leftGrip > 0f && bab.LeftHandInteractionTarget != null && bab.ThirdIkWeight != null)
                    leftGrip *= 1f - Mathf.Clamp01(bab.ThirdIkWeight.Value);
                return;
            }

            if (portrait && ownerPoser != null)
            {
                object wAnim = PoserWeaponAnimatorField?.GetValue(ownerPoser);
                var wRoot = ownerPoser.PBones?.Weapon_Root_Anim;
                if (wAnim == null || wRoot == null || !wRoot.gameObject.activeInHierarchy) return;

                var limbsIk = ownerPoser.Limbs;
                rightGrip = (limbsIk != null && limbsIk.Length > 1 && limbsIk[1]?.solver != null)
                    ? Mathf.Clamp01(limbsIk[1].solver.IKPositionWeight)
                    : 1f;
                if (rightGrip > 0.001f)
                {
                    leftGrip = (limbsIk != null && limbsIk.Length > 0 && limbsIk[0]?.solver != null)
                        ? Mathf.Clamp01(limbsIk[0].solver.IKPositionWeight)
                        : 1f;
                }
            }
        }

        private static void EvaluateMarkerDistances(
            Transform[] markers,
            Transform[] refs,
            PlayerBones bones,
            float farDist,
            float nearDist,
            out float leftGrip,
            out float rightGrip)
        {
            leftGrip = 0f;
            rightGrip = 0f;
            if (markers != null && markers.Length > 1 && markers[1] != null)
            {
                Transform rightRef = (refs != null && refs.Length > 1 && refs[1] != null) ? refs[1] : bones?.RightPalm;
                if (rightRef != null)
                    rightGrip = Mathf.InverseLerp(farDist, nearDist, Vector3.Distance(markers[1].position, rightRef.position));
            }
            if (rightGrip > 0.001f && markers != null && markers.Length > 0 && markers[0] != null)
            {
                Transform leftRef = (refs != null && refs.Length > 0 && refs[0] != null) ? refs[0] : bones?.LeftPalm;
                if (leftRef != null)
                    leftGrip = Mathf.InverseLerp(farDist, nearDist, Vector3.Distance(markers[0].position, leftRef.position));
            }
        }

        private void RelaxCollar(Limb l, float gripWeight)
        {
            if (l.IsFoot || l.Collar < 0) return;
            Transform collar = proxy[l.Collar], arm = proxy[l.A], parent = collar.parent;
            if (parent == null) return;
            Vector3 scaledLocalArm = Vector3.Scale(collar.localScale, arm.localPosition);
            if (scaledLocalArm.sqrMagnitude < 1e-8f) return;
            Vector3 curLocalDir = (collar.localRotation * scaledLocalArm).normalized;
            Vector3 restLocalDir = (l.CollarRestLocalRot * scaledLocalArm).normalized;

            Vector3 curWorld = parent.TransformDirection(curLocalDir);
            Vector3 restWorld = parent.TransformDirection(restLocalDir);
            Vector3 diff = curWorld - restWorld;

            float fwdComp = Vector3.Dot(diff, liveTorsoForward);
            float upComp = Vector3.Dot(diff, liveTorsoUp);
            float inwardComp = Vector3.Dot(diff, -liveTorsoRight * l.SideSign);

            // Allow natural Scapula_L forward protraction for two-handed rifle support & sprint arm swing,
            // while keeping Scapula_R squared and preventing inward shoulder crush (100% C1 continuous across gripWeight)!
            float supportT = l.SideSign < 0f ? GlslSmoothStep(0.05f, 0.35f, gripWeight) : 0f;
            float baseFwdKeep = Mathf.Lerp(Mathf.Lerp(0.42f, 0.22f, gripWeight), 0.56f, supportT);
            float fwdKeep = Mathf.Lerp(baseFwdKeep, 0.78f, sprintBlend);
            float inwardKeep = Mathf.Lerp(0.18f, 0.45f, sprintBlend);

            if (fwdComp > 0f) diff -= liveTorsoForward * (fwdComp * (1f - fwdKeep));
            if (inwardComp > 0f) diff -= (-liveTorsoRight * l.SideSign) * (inwardComp * (1f - inwardKeep));
            if (upComp < 0f) diff -= liveTorsoUp * (upComp * Mathf.Lerp(0.68f, 0.25f, sprintBlend));

            Vector3 desiredWorld = (restWorld + diff).normalized;
            Vector3 desiredLocal = parent.InverseTransformDirection(desiredWorld);
            if (desiredLocal.sqrMagnitude > 1e-6f)
            {
                Quaternion savedArmRot = arm.rotation;
                collar.localRotation = Quaternion.FromToRotation(curLocalDir, desiredLocal.normalized) * collar.localRotation;
                arm.rotation = savedArmRot;
            }
            ConstrainCollar(l);
        }

        private static Quaternion AxialTwist(Quaternion q, Vector3 axis)
        {
            if (axis.sqrMagnitude < 1e-8f) return Quaternion.identity;
            axis.Normalize();
            float dot = q.x * axis.x + q.y * axis.y + q.z * axis.z;
            var res = new Quaternion(axis.x * dot, axis.y * dot, axis.z * dot, q.w);
            float len = Mathf.Sqrt(Quaternion.Dot(res, res));
            if (len < 1e-5f) return Quaternion.identity;
            float inv = (res.w < 0f ? -1f : 1f) / len;
            return new Quaternion(res.x * inv, res.y * inv, res.z * inv, res.w * inv);
        }

        private static Quaternion ClampRotationAngle(Quaternion q, float maxDeg)
        {
            if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            float deg = 2f * Mathf.Acos(Mathf.Clamp(q.w, -1f, 1f)) * Mathf.Rad2Deg;
            if (deg <= maxDeg || deg < 1e-4f) return q;
            return Quaternion.Slerp(Quaternion.identity, q, maxDeg / deg);
        }

        private float EvaluateForearmTorsoClearance(
            Vector3 elbowWorld,
            Vector3 wristWorld,
            Matrix4x4 worldToRestChest,
            float sleeveRadius,
            out Vector3 pushOutWorld)
        {
            pushOutWorld = liveTorsoForward;
            if (wornTorsoEnvelope == null || !wornTorsoEnvelope.HasGear) return 1f;

            Vector3 elRest = worldToRestChest.MultiplyPoint3x4(elbowWorld);
            Vector3 wrRest = worldToRestChest.MultiplyPoint3x4(wristWorld);
            float worstClear = 1f;
            Vector2 worstHoriz = new Vector2(0f, 1f);

            // Sample interior mid-forearm [0.18 .. 0.72] ONLY — excluding the elbow socket (t=0, which sits inside
            // shoulder pauldrons / outside the torso) and excluding the wrist/hand (t=0.8..1.0, which holds the
            // pistol grip right in front of front pouches in vanilla Tarkov!).
            float reachDownY = sleeveRadius * 0.55f;
            float reachUpY = sleeveRadius * 0.35f;
            for (int k = 0; k <= 6; k++)
            {
                float t = 0.18f + (0.54f / 6f) * k;
                Vector3 p = Vector3.Lerp(elRest, wrRest, t);
                if (Mathf.Abs(p.x) > 0.205f) continue;
                float gearR = wornTorsoEnvelope.SampleMaxRadiusBand(p.x, p.y, p.z, reachDownY, reachUpY);
                if (gearR <= 0.05f) continue;

                float dx = p.x;
                float dz = p.z - WornTorsoRigEnvelope.CenterZ;
                if (dz <= 0.02f) continue;
                float r = Mathf.Sqrt(dx * dx + dz * dz);
                float clear = r - (gearR + sleeveRadius);
                if (clear < worstClear)
                {
                    worstClear = clear;
                    if (r > 1e-4f) worstHoriz = new Vector2(dx / r, dz / r);
                }
            }

            // Bias outward push primarily forward (+Z) + mildly outward (+X) so weapon grip clears front pouches
            // without flaring the upper arm outside heavy bicep pauldrons!
            Vector3 rawPush = liveTorsoRight * (worstHoriz.x * 0.34f) + liveTorsoForward * Mathf.Max(0.62f, worstHoriz.y);
            pushOutWorld = rawPush.sqrMagnitude > 1e-5f ? rawPush.normalized : liveTorsoForward;
            return worstClear;
        }

        private Vector3 ComputeFootWorldGoal(Limb l, Vector3 worldGoalShift)
        {
            Transform target = driver[l.End];
            Vector3 worldUp = holder.transform.up;
            if (policy != null && policy.wearTarkovGear)
            {
                if (policy.headOnlyMode)
                    return target.position + worldUp * l.WorldSoleAnkleLift + worldGoalShift;

                Vector3 stRight = Vector3.ProjectOnPlane(StageDirection(Vector3.right), worldUp);
                Vector3 stFwd = Vector3.ProjectOnPlane(StageDirection(Vector3.forward), worldUp);
                if (stRight.sqrMagnitude > 1e-6f) stRight.Normalize(); else stRight = holder.transform.right;
                if (stFwd.sqrMagnitude > 1e-6f) stFwd.Normalize(); else stFwd = holder.transform.forward;

                Vector3 natRestH = stRight * l.RestHorizFromPelvis.x + stFwd * l.RestHorizFromPelvis.z;
                // Natural masculine tactical shoulder-width boot spacing (~±0.118m), fading smoothly on stride & sprint
                Vector3 maleRestH = stRight * (l.SideSign * 0.118f) + stFwd * l.SourceRestHorizFromPelvis.z;
                Vector3 curRel = Vector3.ProjectOnPlane(target.position - driver[sourceRoot].position, worldUp);
                float strideFade = 1f - GlslSmoothStep(0.04f, 0.22f, (curRel - natRestH).magnitude);
                Vector3 maleStanceShift = (maleRestH - natRestH) * (0.85f * strideFade * (1f - sprintBlend));
                // The legacy stance shift also peaks when a moving ankle
                // passes the rest position. Fade both stance offsets together.
                if (lightArms)
                {
                    float legacy = Mathf.Max(0f, 1f - commanderTravel - feetPlanted);
                    maleStanceShift = maleStanceShift * legacy
                        - holder.transform.right * (l.SideSign * .021f * modelScale * feetPlanted);
                }
                else if (commanderBodyActive && commanderTravel > 0f)
                {
                    maleStanceShift *= (1f - commanderTravel);
                }
                var standing = target.position + worldUp * l.WorldSoleAnkleLift + maleStanceShift + worldGoalShift;
                return ProneAnkle(l, worldUp, standing);
            }
            Vector3 stageRight = Vector3.ProjectOnPlane(StageDirection(Vector3.right), worldUp);
            Vector3 stageFwd = Vector3.ProjectOnPlane(StageDirection(Vector3.forward), worldUp);
            if (stageRight.sqrMagnitude > 1e-6f) stageRight.Normalize(); else stageRight = holder.transform.right;
            if (stageFwd.sqrMagnitude > 1e-6f) stageFwd.Normalize(); else stageFwd = holder.transform.forward;

            Vector3 curFootRel = target.position - driver[sourceRoot].position;
            Vector3 curHoriz = Vector3.ProjectOnPlane(curFootRel, worldUp);

            // Decompose foot offset in pelvis horizontal basis so narrowing wide male A-frame idle stance
            // toward GFL2's feminine stance can NEVER invert lateral sign across midline during slow walk.
            float curLat = Vector3.Dot(curHoriz, stageRight);
            float curFwd = Vector3.Dot(curHoriz, stageFwd);
            float curOut = curLat * l.SideSign; // >0 on foot's anatomical side
            float srcOut = Mathf.Abs(l.SourceRestHorizFromPelvis.x);

            float moveFade = Mathf.Max(sprintBlend, GlslSmoothStep(0.15f, 1.20f, smoothedHorizSpeed));
            float compressStrength = Mathf.Lerp(0.86f, 0.30f, moveFade);
            float targetOut = curOut > srcOut
                ? srcOut + (curOut - srcOut) * (1f - compressStrength)
                : curOut;

            float fwdStrideScale = Mathf.Lerp(1f, legHeightRatio, 0.72f);
            float targetFwd = l.SourceRestHorizFromPelvis.z + (curFwd - l.RestHorizFromPelvis.z) * fwdStrideScale;

            Vector3 goalHoriz = stageRight * (targetOut * l.SideSign) + stageFwd * targetFwd;
            Vector3 goal = driver[sourceRoot].position + goalHoriz;
            goal.y = target.position.y + l.WorldSoleAnkleLift;
            return goal + worldGoalShift;
        }

        private void ConstrainCollar(Limb l)
        {
            var range = l.Range;
            if (range == null || l.Collar < 0) return;
            var collar = proxy[l.Collar];
            var arm = proxy[l.A];
            var axis = new Vector3(range.axis[0], range.axis[1], range.axis[2]);
            var up = new Vector3(range.up[0], range.up[1], range.up[2]);
            var right = Vector3.Cross(axis, up);
            var direction = (collar.localRotation * Vector3.Scale(collar.localScale, arm.localPosition)).normalized;
            float yaw = Mathf.Atan2(Vector3.Dot(direction, right), Vector3.Dot(direction, axis)) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(direction, up), -1, 1)) * Mathf.Rad2Deg;
            float y = Mathf.Clamp(yaw, range.yawMin, range.yawMax) * Mathf.Deg2Rad;
            float p = Mathf.Clamp(pitch, range.pitchMin, range.pitchMax) * Mathf.Deg2Rad;
            var bounded = (axis * Mathf.Cos(y) + right * Mathf.Sin(y)) * Mathf.Cos(p) + up * Mathf.Sin(p);
            var armRotation = arm.rotation;
            collar.localRotation = Quaternion.FromToRotation(direction, bounded) * collar.localRotation;
            arm.rotation = armRotation;
        }

        private Transform previewMeleeRoot;
        private Transform previewMeleeMarker;
        private Animator previewMeleeAnimator;
        private bool directMelee;

        // A menu melee clip drives the hand directly. Its arm IK can be zero
        // even while the authored finger rotations form a closed grip.
        private bool HasMeleePreview()
        {
            if (!portrait || ownerPlayer || ownerObserved || !ownerPoser) return false;
            var animator = ownerPoser.PlayerAnimatorController;
            if (!animator || !animator.isInitialized ||
                animator.GetInteger(EFT.PlayerAnimator.WEAPON_TYPE) != (int)EFT.PlayerAnimator.EWeaponAnimationType.Knife)
                return false;

            var held = ResolveWeaponTransform();
            if (!held) return false;
            if (previewMeleeRoot != held || !previewMeleeMarker)
            {
                previewMeleeRoot = null;
                previewMeleeMarker = null;
                var links = held.GetComponentInParent<TransformLinks>();
                if (!links) return false;
                var marker = links.GetTransformOutOfRangeSafe(ECharacterWeaponBones.weapon_R_IK_marker);
                if (!marker || !marker.IsChildOf(held)) return false;
                // Some non-playable actions have a melee controller and bones,
                // but no actual item. Do not turn an empty hand into a fist.
                var skinned = held.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (!skinned && !held.GetComponentInChildren<MeshRenderer>(true)) return false;
                previewMeleeAnimator = skinned ? links.GetComponent<Animator>() : null;
                previewMeleeRoot = held;
                previewMeleeMarker = marker;
            }
            return previewMeleeMarker.gameObject.activeInHierarchy;
        }

        internal Animator PreviewMeleeAnimator(Transform held)
        {
            return directMelee && held == previewMeleeRoot && weaponShiftFrame == Time.frameCount
                ? previewMeleeAnimator : null;
        }

        private float UpdateGrip(Limb l)
        {
            if (l.GripFingers == null || l.GripFingers.Length < 2 || driver[l.End] == null) return 0f;
            var hand = proxy[l.End];
            var target = driver[l.End];
            Vector3 from = Vector3.zero, to = Vector3.zero;
            float bend = 0;
            int count = 0;
            for (int i = 0; i < l.GripFingers.Length; i++)
            {
                int mid = l.GripFingers[i], first = l.GripFirst[i], last = l.GripLast[i];
                if (driver[first] == null || driver[mid] == null || driver[last] == null) continue;
                Vector3 midPosition = driver[mid].position;
                bend += Vector3.Angle(midPosition - driver[first].position, driver[last].position - midPosition);
                from += hand.InverseTransformPoint(proxy[mid].position);
                to += target.InverseTransformPoint(midPosition);
                count++;
            }
            if (count < 2) return 0f;
            float closed = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(15f, 45f, bend / count));
            l.SourcePalm = Vector3.Lerp(l.RestSourcePalm, from / count, closed);
            l.TargetPalm = Vector3.Lerp(l.RestTargetPalm, to / count, closed);
            l.GoalOffset = l.TargetPalm - (source[l.End].Correction * l.SourcePalm) * modelScale;
            return closed;
        }

        private void PoseLoweredMelee(Limb left, Limb right, float grip)
        {
            // Keep the animation's wrist orientation and finger articulation.
            // Match the displayed handle to the smaller hand through the normal
            // reversible render shift, including when the arm reaches its limit.
            var wrist = proxy[right.End];
            if (NaturalUnarmedPose && !WearsTarkovGear)
            {
                ApplyUnarmedArm(left, grip, .906f, .036f, .066f);
                PoseLoweredArm(right, grip, .79f, .145f, .14f, true);
            }
            var nativeWrist = driver[right.End];
            Vector3 shift = wrist.TransformPoint(right.SourcePalm) - nativeWrist.TransformPoint(right.TargetPalm);
            directMelee = true;
            WeaponShift = shift;
            pelvisLocalWeaponShift = driver[sourceRoot].InverseTransformVector(shift);
            hasValidWeaponShift = shift.sqrMagnitude >= 1e-8f;
            weaponShiftFrame = Time.frameCount;
        }

        private static Vector3 CollarDirection(Vector3 axis, Vector3 up, Vector3 right, float yaw, float pitch)
        {
            return (axis * Mathf.Cos(yaw) + right * Mathf.Sin(yaw)) * Mathf.Cos(pitch) + up * Mathf.Sin(pitch);
        }

        private void ReachWithCollar(Limb l, Vector3 goal, float reach, float weight = 1f)
        {
            var range = l.Range;
            var collar = proxy[l.Collar];
            var arm = proxy[l.A];
            var parent = collar.parent;
            if (parent == null || weight <= 0.0001f) return;
            var axis = new Vector3(range.axis[0], range.axis[1], range.axis[2]);
            var up = new Vector3(range.up[0], range.up[1], range.up[2]);
            var right = Vector3.Cross(axis, up);
            var localOffset = collar.localRotation * Vector3.Scale(collar.localScale, arm.localPosition);
            float length = parent.TransformVector(localOffset).magnitude;
            if (length < .00001f) return;
            var current = localOffset.normalized;
            var target = parent.InverseTransformDirection(goal - collar.position);
            float x = Vector3.Dot(target, axis), y = Vector3.Dot(target, up), z = Vector3.Dot(target, right);

            // Smooth continuous projection onto [yawMin, yawMax] x [pitchMin, pitchMax] (zero 3x3 corner-hopping!)
            float yaw = Mathf.Clamp(Mathf.Atan2(z, Mathf.Max(0.01f, x)) * Mathf.Rad2Deg, range.yawMin, range.yawMax) * Mathf.Deg2Rad;
            float horizAlong = Mathf.Max(0.01f, x * Mathf.Cos(yaw) + z * Mathf.Sin(yaw));
            float pitch = Mathf.Clamp(Mathf.Atan2(y, horizAlong) * Mathf.Rad2Deg, range.pitchMin, range.pitchMax) * Mathf.Deg2Rad;
            Vector3 best = CollarDirection(axis, up, right, yaw, pitch);

            var origin = collar.position;
            float curDistance = Vector3.Distance(arm.position, goal);
            float bestDistance = Vector3.Distance(origin + parent.TransformDirection(best) * length, goal);
            if (bestDistance >= curDistance) return;
            if (bestDistance <= reach)
            {
                float cyDeg = Mathf.Atan2(Vector3.Dot(current, right), Vector3.Dot(current, axis)) * Mathf.Rad2Deg;
                float yawDeg = yaw * Mathf.Rad2Deg;
                float cp = Mathf.Asin(Mathf.Clamp(Vector3.Dot(current, up), -1, 1));
                float lo = 0, hi = 1;
                for (int i = 0; i < 14; i++)
                {
                    float t = (lo + hi) * .5f;
                    var d = CollarDirection(axis, up, right, Mathf.LerpAngle(cyDeg, yawDeg, t) * Mathf.Deg2Rad, Mathf.Lerp(cp, pitch, t));
                    if (Vector3.Distance(origin + parent.TransformDirection(d) * length, goal) > reach) lo = t; else hi = t;
                }
                best = CollarDirection(axis, up, right, Mathf.LerpAngle(cyDeg, yawDeg, hi) * Mathf.Deg2Rad, Mathf.Lerp(cp, pitch, hi));
            }
            var armRotation = arm.rotation;
            Quaternion targetLocalRot = Quaternion.FromToRotation(current, best) * collar.localRotation;
            collar.localRotation = weight >= 0.999f ? targetLocalRot : Quaternion.Slerp(collar.localRotation, targetLocalRot, weight);
            arm.rotation = armRotation;
        }

        internal bool TryComputeHolsteredSlotPose(
            Transform modelTr,
            EFT.InventoryLogic.EquipmentSlot slot,
            bool wornGearVisible,
            out Vector3 newWorldPos,
            out Quaternion newWorldRot)
        {
            newWorldPos = Vector3.zero;
            newWorldRot = Quaternion.identity;
            if (!AdaptHolsteredWeapons || !Alive || modelTr == null || limbs == null) return false;
            if (policy != null && policy.mascotMode) return false;

            Transform drvHipL = driver[limbs[2].A];
            Transform drvHipR = driver[limbs[3].A];
            Transform drvPelvis = driver[sourceRoot];

            int legIdx = -1;
            bool onRibcage = false, onSpine3 = false, onPelvis = false;
            for (Transform anc = modelTr.parent; anc != null; anc = anc.parent)
            {
                if (drvHipR != null && ReferenceEquals(anc, drvHipR)) { legIdx = 3; break; }
                if (drvHipL != null && ReferenceEquals(anc, drvHipL)) { legIdx = 2; break; }
                if (nativeRibcage != null && ReferenceEquals(anc, nativeRibcage)) { onRibcage = true; break; }
                if (nativeSpine3 != null && ReferenceEquals(anc, nativeSpine3)) { onSpine3 = true; break; }
                if (drvPelvis != null && ReferenceEquals(anc, drvPelvis)) { onPelvis = true; break; }
            }

            if (legIdx >= 2)
            {
                var leg = limbs[legIdx];
                Transform drvHip = driver[leg.A], prxHip = proxy[leg.A], prxKnee = proxy[leg.B];
                if (drvHip == null || prxHip == null || prxKnee == null) return false;

                Quaternion expectedRot = drvHip.rotation * source[leg.A].Correction;
                Quaternion thighSwing = prxHip.rotation * Quaternion.Inverse(expectedRot);
                newWorldRot = (thighSwing * modelTr.rotation).normalized;

                Vector3 swungOff = thighSwing * (modelTr.position - drvHip.position);
                Vector3 downAxis = prxKnee.position - prxHip.position;
                downAxis = downAxis.sqrMagnitude > 1e-6f ? downAxis.normalized : -liveTorsoUp;
                Vector3 outAxis = Vector3.ProjectOnPlane(liveTorsoRight * leg.SideSign, downAxis);
                outAxis = outAxis.sqrMagnitude > 1e-6f ? outAxis.normalized : (liveTorsoRight * leg.SideSign);
                Vector3 fwdAxis = Vector3.Cross(downAxis, outAxis) * leg.SideSign;
                fwdAxis = fwdAxis.sqrMagnitude > 1e-6f ? fwdAxis.normalized : liveTorsoForward;

                float downDist = Vector3.Dot(swungOff, downAxis);
                float fwdDist = Vector3.Dot(swungOff, fwdAxis);
                float outDist = Vector3.Dot(swungOff, outAxis);

                float newDown = downDist * modelScale;
                float newFwd = fwdDist * modelScale;

                float hipLatFromSpine = Mathf.Abs(Vector3.Dot(prxHip.position - proxy[sourceRoot].position, liveTorsoRight));
                float hipClear = Mathf.Max(0f, worldTorsoHalfWidth * 0.94f - hipLatFromSpine);
                float hipBlend = Mathf.Clamp01(1f - newDown / Mathf.Max(0.06f, 0.18f * modelScale));
                float surfaceOut = Mathf.Max(worldThighRadius, Mathf.Lerp(worldThighRadius, hipClear, hipBlend * 0.65f));
                float halfThick = slot == EFT.InventoryLogic.EquipmentSlot.Scabbard
                    ? (0.013f * modelScale + 0.004f)
                    : (0.018f * modelScale + 0.005f);
                float flushOut = surfaceOut + halfThick;

                float newOut = outDist > 0.01f
                    ? (wornGearVisible ? Mathf.Lerp(flushOut, outDist * modelScale, 0.55f) : flushOut)
                    : (outDist * modelScale);

                newWorldPos = prxHip.position + outAxis * newOut + downAxis * newDown + fwdAxis * newFwd;
                return true;
            }

            if (onSpine3 || onRibcage)
            {
                Transform drvL = driver[limbs[0].A], drvR = driver[limbs[1].A];
                Transform prxL = proxy[limbs[0].A], prxR = proxy[limbs[1].A];
                if (drvL == null || drvR == null || prxL == null || prxR == null) return false;

                Transform drvSpine = onRibcage ? nativeRibcage : nativeSpine3;
                Quaternion drvSpineRest = onRibcage ? nativeRibcageRestRot : nativeSpine3RestRot;
                Vector3 natShoulderMid = 0.5f * (drvL.position + drvR.position);
                Vector3 srcShoulderMid = 0.5f * (prxL.position + prxR.position);

                if (!wornGearVisible && drvSpine != null)
                {
                    Vector3 natShMidInSpine = 0.5f * (drvSpine.InverseTransformPoint(drvL.position) + drvSpine.InverseTransformPoint(drvR.position));
                    Vector3 modelInSpine = drvSpine.InverseTransformPoint(modelTr.position);
                    Vector3 canOffFromShMid = drvSpineRest * (modelInSpine - natShMidInSpine);

                    if (canOffFromShMid.z < -0.04f)
                    {
                        Vector3 chestPos = (chestIndex >= 0 && proxy[chestIndex] != null) ? proxy[chestIndex].position : srcShoulderMid;
                        Vector3 pelPos = proxy[sourceRoot].position;
                        Vector3 hipMidPos = (proxy[limbs[2].A] != null && proxy[limbs[3].A] != null)
                            ? 0.5f * (proxy[limbs[2].A].position + proxy[limbs[3].A].position)
                            : pelPos;

                        float propPad = mountRoot != null ? (0.055f * modelScale) : 0f;
                        float fUpperSurf = Mathf.Min(
                            Vector3.Dot(chestPos, liveTorsoForward) - worldUpperBackExtent,
                            Vector3.Dot(srcShoulderMid, liveTorsoForward) - worldUpperBackExtent * 0.85f) - propPad;
                        // Account for both Root_M and live Hip_L/R backward shift under anime S-curve anterior pelvic tilt!
                        float pelRefFwd = Mathf.Min(Vector3.Dot(pelPos, liveTorsoForward), Vector3.Dot(hipMidPos, liveTorsoForward));
                        float fGluteSurf = pelRefFwd - worldGluteBackExtent - 0.012f * modelScale;

                        float uUpper = Vector3.Dot(srcShoulderMid, liveTorsoUp) - 0.04f * modelScale;
                        float uGlute = Mathf.Min(Vector3.Dot(pelPos, liveTorsoUp), Vector3.Dot(hipMidPos, liveTorsoUp)) - 0.02f * modelScale;
                        float spanU = Mathf.Max(0.20f * modelScale, uUpper - uGlute);

                        // Posterior tangent slope from glutes up to shoulder blades: never negative beyond -0.02 so
                        // anime S-curve lordosis never tilts the lower rifle barrel/stock inward into the waist/buttocks.
                        float backSlope = Mathf.Clamp((fUpperSurf - fGluteSurf) / spanU, -0.02f, 0.30f);
                        Vector3 backTangentUp = (liveTorsoUp + liveTorsoForward * backSlope).normalized;
                        Vector3 backTangentFwd = Vector3.Cross(liveTorsoRight, backTangentUp);
                        if (backTangentFwd.sqrMagnitude < 1e-6f)
                            backTangentFwd = liveTorsoForward;
                        else
                            backTangentFwd.Normalize();
                        Vector3 backOut = -backTangentFwd;

                        Quaternion canonicalWeaponRot = drvSpineRest * (Quaternion.Inverse(drvSpine.rotation) * modelTr.rotation);
                        newWorldRot = (Quaternion.LookRotation(backTangentFwd, backTangentUp) * canonicalWeaponRot).normalized;

                        float lat = canOffFromShMid.x * shoulderWidthRatio;
                        float upFromSh = canOffFromShMid.y * modelScale;
                        Vector3 basePos = srcShoulderMid + liveTorsoRight * lat + backTangentUp * upFromSh;

                        float backOutDotFwd = Mathf.Min(-0.5f, Vector3.Dot(backOut, liveTorsoForward));
                        float nominalAxisFwd = Mathf.Min(fUpperSurf, fGluteSurf * 0.55f + fUpperSurf * 0.45f) - (0.056f * modelScale + 0.010f);
                        float curFwd = Vector3.Dot(basePos, liveTorsoForward);
                        basePos += backOut * ((nominalAxisFwd - curFwd) / backOutDotFwd);

                        Vector3[] corners = GetCachedHolsteredWeaponLocalCorners(modelTr);
                        if (corners != null && corners.Length > 0)
                        {
                            float maxPen = float.NegativeInfinity;
                            float maxLatCheck = worldTorsoHalfWidth + 0.15f * modelScale;
                            float minUCheck = uGlute - 0.26f * modelScale;
                            float maxUCheck = uUpper + 0.18f * modelScale;
                            float airGap = 0.024f * modelScale + 0.008f;

                            for (int ci = 0; ci < corners.Length; ci++)
                            {
                                Vector3 wPt = basePos + (newWorldRot * corners[ci]);
                                float u = Vector3.Dot(wPt, liveTorsoUp);
                                if (u < minUCheck || u > maxUCheck) continue;
                                float r = Mathf.Abs(Vector3.Dot(wPt - pelPos, liveTorsoRight));
                                if (r > maxLatCheck) continue;

                                float tH = Mathf.Clamp01((u - uGlute) / spanU);
                                // Convex glute-to-lumbar envelope (holds full glute clearance across lower waist & upper glutes)
                                float tCurve = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((tH - 0.18f) / 0.82f));
                                float fBody = Mathf.Lerp(fGluteSurf, fUpperSurf, tCurve);
                                if (u < uGlute - 0.12f * modelScale)
                                {
                                    float tLow = Mathf.Clamp01((uGlute - 0.12f * modelScale - u) / (0.18f * modelScale));
                                    float fThighBack = pelRefFwd - worldThighRadius * 1.25f;
                                    fBody = Mathf.Lerp(fGluteSurf, fThighBack, tLow);
                                }

                                float pen = Vector3.Dot(wPt, liveTorsoForward) - (fBody - airGap);
                                if (pen > maxPen) maxPen = pen;
                            }

                            if (!float.IsNegativeInfinity(maxPen))
                            {
                                float clampedShift = Mathf.Clamp(maxPen / (-backOutDotFwd), -0.010f * modelScale, 0.165f * modelScale);
                                basePos += backOut * clampedShift;
                            }
                        }

                        newWorldPos = basePos;
                        return true;
                    }
                }

                Quaternion spineSwing = (chestIndex >= 0 && driver[chestIndex] != null)
                    ? prxL.parent != null && proxy[chestIndex] != null
                        ? proxy[chestIndex].rotation * Quaternion.Inverse(driver[chestIndex].rotation * source[chestIndex].Correction)
                        : Quaternion.identity
                    : Quaternion.identity;
                newWorldRot = (spineSwing * modelTr.rotation).normalized;

                Vector3 swungOff = spineSwing * (modelTr.position - natShoulderMid);

                float offRight = Vector3.Dot(swungOff, liveTorsoRight) * shoulderWidthRatio;
                float offUp = Vector3.Dot(swungOff, liveTorsoUp) * modelScale;
                float offFwd = Vector3.Dot(swungOff, liveTorsoForward);
                float newFwd = offFwd * modelScale;

                newWorldPos = srcShoulderMid + liveTorsoRight * offRight + liveTorsoUp * offUp + liveTorsoForward * newFwd;
                return true;
            }

            if (onPelvis && drvPelvis != null && proxy[sourceRoot] != null)
            {
                Transform prxPel = proxy[sourceRoot];
                Quaternion pelSwing = prxPel.rotation * Quaternion.Inverse(drvPelvis.rotation * source[sourceRoot].Correction);
                newWorldRot = (pelSwing * modelTr.rotation).normalized;

                Vector3 swungOff = pelSwing * (modelTr.position - drvPelvis.position);
                float rComp = Vector3.Dot(swungOff, liveTorsoRight);
                float uComp = Vector3.Dot(swungOff, liveTorsoUp) * modelScale;
                float fComp = Vector3.Dot(swungOff, liveTorsoForward) * modelScale;
                float newR = (!wornGearVisible && Mathf.Abs(rComp) > 0.04f)
                    ? Mathf.Sign(rComp) * (worldTorsoHalfWidth + 0.018f * modelScale + 0.005f)
                    : (rComp * modelScale);

                newWorldPos = prxPel.position + liveTorsoRight * newR + liveTorsoUp * uComp + liveTorsoForward * fComp;
                return true;
            }

            return false;
        }

        private struct CachedHolsterCornersEntry
        {
            public Transform Target;
            public int DirectChildren;
            public Vector3[] LocalCorners;
        }

        private static readonly Dictionary<int, CachedHolsterCornersEntry> HolsterCornerCache =
            new Dictionary<int, CachedHolsterCornersEntry>(32);
        private static readonly List<Renderer> HolsterRendererScratch = new List<Renderer>(32);
        private static readonly List<Vector3> HolsterCornerScratch = new List<Vector3>(160);

        private static Vector3[] GetCachedHolsteredWeaponLocalCorners(Transform modelTr)
        {
            if (modelTr == null) return Array.Empty<Vector3>();
            int id = modelTr.GetInstanceID();
            int directChildren = modelTr.childCount;
            if (HolsterCornerCache.TryGetValue(id, out var cached) &&
                ReferenceEquals(cached.Target, modelTr) &&
                cached.DirectChildren == directChildren)
            {
                return cached.LocalCorners;
            }

            if (HolsterCornerCache.Count >= 64)
                HolsterCornerCache.Clear();

            HolsterRendererScratch.Clear();
            HolsterCornerScratch.Clear();
            modelTr.GetComponentsInChildren(false, HolsterRendererScratch);

            Matrix4x4 worldToRoot = modelTr.worldToLocalMatrix;
            for (int i = 0; i < HolsterRendererScratch.Count; i++)
            {
                Renderer r = HolsterRendererScratch[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;

                Bounds localB;
                if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    localB = mf.sharedMesh.bounds;
                }
                else if (r is SkinnedMeshRenderer smr)
                {
                    if (smr.sharedMesh == null) continue;
                    localB = smr.localBounds;
                }
                else
                {
                    continue;
                }

                Vector3 sz = localB.size;
                if (sz.sqrMagnitude < 1e-7f || sz.magnitude > 1.85f) continue;

                string nm = r.name;
                if (!string.IsNullOrEmpty(nm) && nm.Length >= 4)
                {
                    if (nm.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        nm.IndexOf("cull", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        nm.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        nm.IndexOf("beam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        nm.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        nm.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                }

                Matrix4x4 toModelLocal = worldToRoot * r.transform.localToWorldMatrix;
                Vector3 c = localB.center;
                Vector3 e = localB.extents;
                for (int mask = 0; mask < 8; mask++)
                {
                    Vector3 pt = new Vector3(
                        c.x + ((mask & 1) != 0 ? e.x : -e.x),
                        c.y + ((mask & 2) != 0 ? e.y : -e.y),
                        c.z + ((mask & 4) != 0 ? e.z : -e.z));
                    Vector3 mPt = toModelLocal.MultiplyPoint3x4(pt);
                    if (mPt.sqrMagnitude <= 1.6f)
                        HolsterCornerScratch.Add(mPt);
                }
            }

            HolsterRendererScratch.Clear();
            Vector3[] arr = HolsterCornerScratch.Count > 0 ? HolsterCornerScratch.ToArray() : Array.Empty<Vector3>();
            HolsterCornerScratch.Clear();
            HolsterCornerCache[id] = new CachedHolsterCornersEntry
            {
                Target = modelTr,
                DirectChildren = directChildren,
                LocalCorners = arr
            };
            return arr;
        }
    }
}
