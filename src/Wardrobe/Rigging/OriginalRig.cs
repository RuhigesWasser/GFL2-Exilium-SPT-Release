using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Diz.Skinning;
using EFT;
using EFT.NextObservedPlayer;
using HarmonyLib;

namespace Gfl2.Destroyer
{
    internal sealed class SourceBone
    {
        public string Name;
        public int Parent, Driver;
        public Matrix4x4 Rest, Bind;
        public Matrix4x4 EffectiveRest, EffectiveBind;
        public Quaternion Correction;
        internal bool FittedPanel, SewnWaist, FlaredPanel, PreserveLowerRig;
        internal float InnerFold;
    }

    // Authentic GFL2 skeletal posture, proportion normalization, sprint C-curve, and automatic weapon IK:
    // - Undoes the legacy 1.174x giant bake inflation via uniform holder RigScale (0.89x) anchored at exact boot-sole
    //   ground contact (y = 0.000m), preserving 0.000000 relative segment-length error across all GFL2 bones.
    // - Fixes MenuPlayerPoser (IAnimator) detection & weapon root shifting in Overall / Wardrobe / Matchmaker previews.
    // - Reconstructs athletic sprinter forward spine lean (Base HumanRibcage + upper-thoracic chord alignment + horizon
    //   head stabilization) and world-up non-rotating foot sole lift so sprinting never produces ramrod-upright squat poses.
    // - Applies GFL2-measured upper-body weapon pocket ergonomics, Scapula_L forend reach, and outward/cradle elbow poles.
    internal sealed partial class OriginalRig : IDisposable, Tarkov.CharacterRendering.ICharacterRenderAnchor
    {
        private readonly float modelScale;

        private readonly SourceBone[] source;
        private readonly NativeBone[] native;
        private readonly Transform[] proxy, driver;
        private readonly int[] order;
        private readonly int[] drivenOrder;
        private readonly GameObject holder;
        private readonly Dictionary<string, int> ids = new Dictionary<string, int>();
        private readonly int sourceRoot, actorRoot;
        private readonly int spine2Index, chestIndex, neckIndex, headIndex;
        private readonly Quaternion neckRest, headRest;
        private readonly Vector3 neckRestLocalPos, headRestLocalPos;
        private readonly bool hasWornGearSpineScapula;
        private readonly bool hasNativeNeckPivot;
        private readonly Vector3 neckDriverLocalPos;
        private readonly Quaternion nativeNeckBindRot = Quaternion.identity;
        private readonly Quaternion sourceNeckRestWorldRot = Quaternion.identity;
        private readonly Quaternion sourceHeadRestWorldRot = Quaternion.identity;
        private readonly Vector3 scapulaLeftLocalPos, scapulaRightLocalPos;
        private readonly Quaternion nativeNeckRestInSpine3 = Quaternion.identity;
        private readonly Quaternion nativeLCollarRestInSpine3 = Quaternion.identity;
        private readonly Quaternion nativeRCollarRestInSpine3 = Quaternion.identity;
        private readonly Quaternion gfl2LScapRestInSpine3 = Quaternion.identity;
        private readonly Quaternion gfl2RScapRestInSpine3 = Quaternion.identity;
        private readonly int pelvis;
        private readonly Limb[] limbs;
        private readonly Transform mountFrame, neck, shoulderL, shoulderR, eyeL, eyeR;
        private readonly Transform baseEyeL, baseEyeR;
        private readonly Quaternion baseEyeLRestLocal = Quaternion.identity, baseEyeRRestLocal = Quaternion.identity;
        private readonly MountPose sourceMount;
        private readonly Transform mountRoot, mountParent;
        private readonly PresentationMotion motion;
        private readonly Transform[] animatedJoints;
        private readonly bool portrait;
        private readonly RigPolicy policy;
        private readonly JointDeformation deformation;
        private readonly JointResponseProfile jointResponse;
        private readonly SecondaryPhysics secondaryPhysics;

        private readonly Transform nativeSpine3, nativeRibcage;
        private readonly Quaternion nativeSpine3RestRot = Quaternion.identity;
        private readonly Quaternion nativeRibcageRestRot = Quaternion.identity;
        private readonly float restUpperSpineBackwardDeg;
        private readonly float bootFloorY;

        private int ownerBodyId;
        private Player ownerPlayer;
        private ObservedPlayerView ownerObserved;
        private global::MenuPlayerPoser ownerPoser;
        private object cachedGripHost;
        private Transform[] cachedMarkers, cachedGripRefs;
        private RootMotion.FinalIK.LimbIK[] cachedLimbsIk;
        private object cachedLimbsHost;
        private readonly Vector3 nativePelvisRest, sourcePelvisRest;
        private readonly float legHeightRatio;
        private readonly float worldChestClearance;
        private readonly float worldTorsoHalfWidth;
        private readonly float worldThighRadius;
        private readonly float worldUpperBackExtent;
        private readonly float worldGluteBackExtent;
        private readonly float shoulderWidthRatio;
        private readonly float armLengthRatio;

        private bool isDead;
        private float frozenAnimTime;
        private float lastPoseClock;
        private Vector3 prevPelvisWorld;
        private bool hasPrevPelvis;
        private float smoothedHorizSpeed;
        private float sprintBlend;
        private float smoothedArmBlendL;
        private float smoothedArmBlendR;
        private bool hasArmBlend;
        private float smoothedUnarmedGate;
        private bool hasUnarmedGate;
        private bool wornPauldronsTarget;
        private float smoothedPauldronBlend;
        private bool hasPauldronBlend;
        private WornTorsoRigEnvelope wornTorsoEnvelope = WornTorsoRigEnvelope.Empty;
        private Vector3 chestGearAnchorDriverLocal;
        private Vector3 headGearAnchorDriverLocal;
        private bool hasChestGearAnchor;
        private bool hasHeadGearAnchor;

        private Vector3 liveTorsoRight = Vector3.right;
        private Vector3 liveTorsoUp = Vector3.up;
        private Vector3 liveTorsoForward = Vector3.forward;

        internal Transform NativePelvis
        {
            get { return driver != null && sourceRoot >= 0 && sourceRoot < driver.Length ? driver[sourceRoot] : null; }
        }
        internal Transform Holder { get { return holder != null ? holder.transform : null; } }
        internal bool WearsTarkovGear { get { return policy != null && policy.wearTarkovGear; } }
        internal SourceBone[] SourceBones { get { return source; } }
        internal Transform[] ProxyBones { get { return proxy; } }
        internal Dictionary<string, int> BoneIds { get { return ids; } }

        internal float HeadHeightOffset
        {
            get
            {
                return holder != null && driver[headIndex] != null
                    ? proxy[headIndex].position.y - driver[headIndex].position.y
                    : 0f;
            }
        }

        internal static bool SyncEnemyHitboxes = true;
        internal static bool NaturalUnarmedPose = true;
        internal static bool AdaptHolsteredWeapons = true;

        private struct HitboxBinding
        {
            public Collider Col;
            public Transform ColTr;
            public int BoneIndex;
            public Vector3 SavedCenter;
            public Vector3 LastAppliedCenter;
            public float SavedRadius;
            public float SavedHeight;
            public Vector3 SavedSize;
            public Vector3 SubZoneLocalOffset;
            public bool IsHead;
            public bool CenterInitialized;
            public bool HeadScaleApplied;
        }
        private HitboxBinding[] hitboxBindings;
        private object hitboxBoundHost;
        private bool hitboxesActive;
        private float hitboxHeadScale = 1f;
        private readonly Vector3 measuredHeadLocalCenter;
        private readonly float measuredHeadRadius;
        private readonly Vector3 measuredMascotBodyLocalCenter;
        private readonly MascotLocomotion mascotLocomotion;
        private readonly int[] mascotBoneIndices;
        private float mascotWalkClock;
        private float lastMascotClock;

        internal Vector3 WeaponShift { get; private set; }
        private Vector3 pelvisLocalWeaponShift;
        private bool hasValidWeaponShift;
        private int weaponShiftFrame = -1;

        internal Vector3 LiveWeaponShift
        {
            get
            {
                if (!hasValidWeaponShift) return Vector3.zero;
                if (weaponShiftFrame == Time.frameCount || driver == null || sourceRoot < 0 || driver[sourceRoot] == null)
                    return WeaponShift;
                return driver[sourceRoot].TransformVector(pelvisLocalWeaponShift);
            }
        }

        internal void ClearWeaponShift()
        {
            WeaponShift = Vector3.zero;
            hasValidWeaponShift = false;
        }

        internal bool FullPresentation { get { return motion != null && motion.HasFullPresentation; } }
        private readonly float clockStart;
        private bool fullPresentationLast;
        private int[] gearAnchorBones;
        private Vector3[] gearAnchorDriverLocalPos;
        internal float AnimationTime { get { return isDead ? frozenAnimTime : ((portrait ? Time.unscaledTime : Time.time) - clockStart); } }
        internal bool PresentationActive { get; private set; }
        public Transform LightHead { get; private set; }
        public Vector3 ShadowCenter
        {
            get
            {
                Vector3 center = (Position(source[headIndex].Rest) + Position(source[sourceRoot].Rest)) * .5f;
                return (proxy[sourceRoot].localToWorldMatrix * source[sourceRoot].Bind).MultiplyPoint3x4(center);
            }
        }

        private sealed class Limb
        {
            public int A, B, End;
            public bool IsFoot;
            public int SideIndex; // 0 = Left, 1 = Right
            public float SideSign;
            public float RestArmLen, NativeRestArmLen;
            public Vector3 GoalOffset;
            public float WorldSoleAnkleLift;
            public Vector3 RestHorizFromPelvis;
            public Vector3 SourceRestHorizFromPelvis;
            public Vector3 SourcePalm, TargetPalm;
            public Vector3 RestSourcePalm, RestTargetPalm;
            public int[] GripFingers, GripFirst, GripLast;
            public int[] AllHandFingers;
            public Quaternion[] AllHandFingerRestRots;
            public byte[] AllHandFingerCurlTier; // 0 = thumb, 1 = proximal, 2 = middle/distal
            public byte[] AllHandFingerGroup;    // 0 = thumb, 1 = index, 2 = middle, 3 = ring, 4 = pinky
            public byte[] AllHandFingerSeg;      // 1, 2, 3
            public int IndexFinger1 = -1;
            public int PinkyFinger1 = -1;
            public int CupBone = -1;
            public Vector3 CupRestLocalPos = Vector3.zero;
            public Quaternion CupRestLocalRot = Quaternion.identity;
            public Quaternion WristRestLocalRot = Quaternion.identity;
            public int Collar = -1;
            public Quaternion CollarRestLocalRot = Quaternion.identity;
            public CollarRange Range;
            public Vector3 PrevPoleLocal;
            public bool HasPrevPole;
        }

        public OriginalRig(
            SourceBone[] data,
            NativeBone[] nativeBones,
            Dictionary<string, Transform> lookup,
            MountPose mountPose,
            PresentationMotion expressions = null,
            bool display = false,
            RigPolicy definition = null,
            JointResponseProfile response = null,
            Player hostPlayer = null,
            int bodyId = 0,
            ObservedPlayerView hostObserved = null,
            global::MenuPlayerPoser hostPoser = null,
            float measuredChestClearance = 0.18f,
            float measuredTorsoHalfWidth = 0.125f,
            float measuredBootFloorY = 0.0887f,
            BodySurfaceProfile? measuredBodySurface = null,
            MeshSeamEdge[] measuredMeshSeams = null,
            SecondaryMotionLibrary bakedSecondaryMotion = null,
            float measuredHeadCrownY = float.NegativeInfinity,
            BustProfile? measuredBust = null,
            bool[] weightedSourceBones = null,
            Vector3? headHitboxLocalCenter = null,
            float headHitboxRadius = 0.105f,
            Vector3? mascotBodyLocalCenter = null,
            MascotLocomotion mascotMotion = null,
            AppearancePack enemyPack = null)
        {
            motion = expressions;
            portrait = display;
            policy = definition;
            clockStart = portrait ? Time.unscaledTime : Time.time;
            lastPoseClock = portrait ? Time.unscaledTime : Time.time;
            lastMascotClock = lastPoseClock;
            ownerBodyId = bodyId;
            ownerPlayer = hostPlayer;
            ownerObserved = hostObserved;
            ownerPoser = hostPoser;
            bootFloorY = Mathf.Clamp(measuredBootFloorY, -0.02f, 0.26f);
            measuredHeadLocalCenter = headHitboxLocalCenter ?? new Vector3(0f, 0.075f, 0.015f);
            measuredHeadRadius = Mathf.Clamp(headHitboxRadius, 0.080f, 0.280f);
            measuredMascotBodyLocalCenter = mascotBodyLocalCenter ?? new Vector3(0f, 0.25f, 0f);
            mascotLocomotion = mascotMotion;

            source = data;
            if (!display) enemySurface = enemyPack;
            native = nativeBones;
            jointResponse = response;
            int n = data.Length;
            proxy = new Transform[n];
            driver = new Transform[n];
            var sorted = new List<int>(n);

            for (int i = 0; i < n; i++)
            {
                if (!string.IsNullOrEmpty(source[i].Name) && !ids.ContainsKey(source[i].Name))
                    ids.Add(source[i].Name, i);
            }
            foreach (var alias in definition?.aliases ?? Array.Empty<RigPolicy.RigAlias>())
            {
                if (alias == null || string.IsNullOrEmpty(alias.bone) || !ids.TryGetValue(alias.bone, out var target) || ids.ContainsKey(alias.role))
                    throw new InvalidOperationException("Invalid source bone role in " + definition.model);
                ids.Add(alias.role, target);
            }

            sourceRoot = ids["Root_M"];
            pelvis = source[sourceRoot].Driver;
            if (pelvis < 0 || pelvis >= native.Length)
            {
                pelvis = Array.FindIndex(native, nb => nb.Name == "Base HumanPelvis");
                if (pelvis < 0) pelvis = 0;
                source[sourceRoot].Driver = pelvis;
            }
            nativePelvisRest = Position(native[pelvis].Bind.inverse);
            sourcePelvisRest = Position(source[sourceRoot].Rest);

            // In UI previews (Main Menu, Matchmaker Raid Confirm, Overall, Wardrobe), normalize actual visual
            // head/hair CROWN height above boot soles (~1.66m..1.70m) so characters sit cleanly centered below
            // top banners/level badges (e.g. Matchmaker "PVE区域" & "49") while keeping boots squarely on y=0.000m.
            // In raid, preserve genuine petite-vs-tall anime world stature (~1.44m..1.84m) while auto-clamping
            // any oversized enemy models down to human proportions (never stretching short models up).
            bool isMiniShortLegRig = (policy == null || !policy.mascotMode) && (sourcePelvisRest.y - bootFloorY) < 0.45f;
            if (policy != null && (policy.mascotMode || policy.wearTarkovGear))
            {
                modelScale = 1.0f;
            }
            else if (portrait)
            {
                float headJointY = Position(source[ids["Head_M"]].Rest).y;
                float crownY = !float.IsInfinity(measuredHeadCrownY) ? measuredHeadCrownY : (headJointY + 0.19f);
                float rawCrownAboveSole = Mathf.Max(isMiniShortLegRig ? 0.85f : 1.25f, crownY - bootFloorY);
                float targetPortraitCrown = isMiniShortLegRig
                    ? Mathf.Clamp(rawCrownAboveSole, 1.00f, 1.35f)
                    : Mathf.Clamp(Mathf.Lerp(1.66f, rawCrownAboveSole, 0.18f), 1.61f, 1.70f);
                modelScale = isMiniShortLegRig ? 1.0f : Mathf.Clamp(targetPortraitCrown / rawCrownAboveSole, 0.50f, 0.96f);
            }
            else if (isMiniShortLegRig)
            {
                modelScale = 1.0f;
            }
            else
            {
                float rawPelvisAboveSole = Mathf.Max(0.65f, sourcePelvisRest.y - bootFloorY);
                float targetPelvisAboveSole = 0.810f + 0.195f * Mathf.Clamp01((rawPelvisAboveSole - 0.860f) / 0.480f);
                modelScale = Mathf.Clamp(targetPelvisAboveSole / rawPelvisAboveSole, 0.45f, 0.95f);
            }

            var surfProfile = measuredBodySurface ?? BodySurfaceProfile.Default;
            worldChestClearance = Mathf.Clamp(measuredChestClearance, 0.12f, 0.34f) * modelScale;
            worldTorsoHalfWidth = Mathf.Clamp(measuredTorsoHalfWidth, 0.095f, 0.220f) * modelScale;
            worldThighRadius = Mathf.Clamp(surfProfile.ThighRadius, 0.056f, 0.115f) * modelScale;
            worldUpperBackExtent = Mathf.Clamp(surfProfile.UpperBackExtent, 0.068f, 0.145f) * modelScale;
            worldGluteBackExtent = Mathf.Clamp(surfProfile.GluteBackExtent, 0.095f, 0.210f) * modelScale;

            int ankleRef = ids.TryGetValue("Ankle_L", out int al) ? al : (ids.TryGetValue("Ankle_R", out int ar) ? ar : -1);
            float nativeAnkleY = ankleRef >= 0 && source[ankleRef].Driver >= 0 ? Position(native[source[ankleRef].Driver].Bind.inverse).y : 0.0634f;
            float sourceAnkleY = ankleRef >= 0 ? Position(source[ankleRef].Rest).y : 0.215f;
            float nativeLegSpan = nativePelvisRest.y - nativeAnkleY;
            float worldSourceLegSpan = (sourcePelvisRest.y - sourceAnkleY) * modelScale;
            legHeightRatio = isMiniShortLegRig
                ? (nativeLegSpan > 0.2f ? Mathf.Clamp(worldSourceLegSpan / nativeLegSpan, 0.22f, 1.24f) : 0.28f)
                : ((nativeLegSpan > 0.2f && worldSourceLegSpan > 0.2f)
                    ? Mathf.Clamp(worldSourceLegSpan / nativeLegSpan, 0.72f, 1.24f)
                    : 1f);

            actorRoot = string.IsNullOrEmpty(policy?.actorRoot) ? sourceRoot : ids[policy.actorRoot];
            if (actorRoot != sourceRoot && source[actorRoot].Parent >= 0)
                throw new InvalidOperationException("Actor root must own the source hierarchy");

            if (!lookup.TryGetValue(native[pelvis].Name, out Transform nativePelvis) || nativePelvis == null)
                throw new InvalidOperationException("Waiting for the PMC pelvis.");

            lookup.TryGetValue("Base HumanSpine3", out nativeSpine3);
            lookup.TryGetValue("Base HumanRibcage", out nativeRibcage);
            for (int nb = 0; nb < native.Length; nb++)
            {
                if (native[nb].Name == "Base HumanSpine3")
                    nativeSpine3RestRot = native[nb].Bind.inverse.rotation;
                else if (native[nb].Name == "Base HumanRibcage")
                    nativeRibcageRestRot = native[nb].Bind.inverse.rotation;
            }

            holder = new GameObject((policy?.model ?? "GF2") + " source armature");
            holder.transform.SetParent(nativePelvis.parent, false);
            holder.transform.localScale = nativePelvis.localScale * modelScale;
            holder.transform.localPosition = new Vector3(0f, -bootFloorY * modelScale, 0f);

            try
            {
                for (int i = 0; i < n; i++)
                {
                    proxy[i] = new GameObject("GF2::" + source[i].Name).transform;
                    proxy[i].SetParent(holder.transform, false);
                    if (source[i].Driver >= 0) lookup.TryGetValue(native[source[i].Driver].Name, out driver[i]);
                }
                var visited = new byte[n];
                for (int i = 0; i < n; i++) Sort(i, visited, sorted);
                order = sorted.ToArray();
                var drivenSorted = new List<int>(order.Length);
                for (int oi = 0; oi < order.Length; oi++)
                {
                    int bi = order[oi];
                    if (driver[bi] != null) drivenSorted.Add(bi);
                }
                drivenOrder = drivenSorted.ToArray();
                foreach (int i in order)
                {
                    int parent = source[i].Parent;
                    var local = parent < 0 ? source[i].EffectiveRest : source[parent].EffectiveBind * source[i].EffectiveRest;
                    proxy[i].SetParent(parent < 0 ? holder.transform : proxy[parent], false);
                    proxy[i].localPosition = Position(local);
                    proxy[i].localRotation = local.rotation;
                    proxy[i].localScale = local.lossyScale;
                }

                spine2Index = ids.TryGetValue("Spine2_M", out int sp2) ? sp2 : -1;
                chestIndex = ids.TryGetValue("Chest_M", out int ch) ? ch : -1;
                int head = headIndex = ids["Head_M"];
                neckIndex = ids["Neck_M"];
                headRest = proxy[headIndex].localRotation;
                neckRest = proxy[neckIndex].localRotation;
                headRestLocalPos = proxy[headIndex].localPosition;
                neckRestLocalPos = proxy[neckIndex].localPosition;

                if (policy != null && policy.wearTarkovGear)
                {
                    // Anchor Chest_M + Head_M 1:1 to EFT's Base HumanSpine3 & Base HumanHead so armor/rigs/backpacks and
                    // helmets/visors/glasses/balaclavas never drift, while keeping Spine1_M/Spine2_M free of 19cm lever-arm
                    // shear and bridging Neck_M concentrically underneath Head_M.
                    string[] anchorNames = { "Chest_M", "Head_M" };
                    var aBones = new List<int>(anchorNames.Length);
                    var aLocals = new List<Vector3>(anchorNames.Length);
                    for (int ai = 0; ai < anchorNames.Length; ai++)
                    {
                        if (ids.TryGetValue(anchorNames[ai], out int bi) && source[bi].Driver >= 0 && driver[bi] != null)
                        {
                            Vector3 locPos = native[source[bi].Driver].Bind.MultiplyPoint3x4(Position(source[bi].Rest));
                            aBones.Add(bi);
                            aLocals.Add(locPos);
                            if (bi == chestIndex) { chestGearAnchorDriverLocal = locPos; hasChestGearAnchor = true; }
                            else if (bi == headIndex) { headGearAnchorDriverLocal = locPos; hasHeadGearAnchor = true; }
                        }
                    }
                    if (aBones.Count > 0)
                    {
                        gearAnchorBones = aBones.ToArray();
                        gearAnchorDriverLocalPos = aLocals.ToArray();
                    }

                    if (source[neckIndex].Driver >= 0 && driver[neckIndex] != null)
                    {
                        neckDriverLocalPos = native[source[neckIndex].Driver].Bind.MultiplyPoint3x4(Position(source[neckIndex].Rest));
                        nativeNeckBindRot = native[source[neckIndex].Driver].Bind.rotation;
                        sourceNeckRestWorldRot = source[neckIndex].Rest.rotation;
                        sourceHeadRestWorldRot = source[headIndex].Rest.rotation;
                        hasNativeNeckPivot = true;
                    }

                    if (nativeSpine3 != null &&
                        ids.TryGetValue("Scapula_L", out int scL) && source[scL].Driver >= 0 && driver[scL] != null &&
                        ids.TryGetValue("Scapula_R", out int scR) && source[scR].Driver >= 0 && driver[scR] != null)
                    {
                        Quaternion invSp3Rest = Quaternion.Inverse(nativeSpine3RestRot);
                        scapulaLeftLocalPos = proxy[scL].localPosition;
                        scapulaRightLocalPos = proxy[scR].localPosition;
                        if (source[neckIndex].Driver >= 0)
                            nativeNeckRestInSpine3 = invSp3Rest * native[source[neckIndex].Driver].Bind.inverse.rotation;
                        nativeLCollarRestInSpine3 = invSp3Rest * native[source[scL].Driver].Bind.inverse.rotation;
                        nativeRCollarRestInSpine3 = invSp3Rest * native[source[scR].Driver].Bind.inverse.rotation;
                        gfl2LScapRestInSpine3 = invSp3Rest * source[scL].Rest.rotation;
                        gfl2RScapRestInSpine3 = invSp3Rest * source[scR].Rest.rotation;
                        hasWornGearSpineScapula = true;
                    }
                }

                // Measure upper-spine rest chord backward pitch vs EFT's +8.05 deg forward Spine3->Neck chord
                if (chestIndex >= 0)
                {
                    Vector3 chestToNeck = Position(source[neckIndex].Rest) - Position(source[chestIndex].Rest);
                    float srcChordDeg = chestToNeck.y > 0.02f ? Mathf.Atan2(chestToNeck.z, chestToNeck.y) * Mathf.Rad2Deg : -11.5f;
                    restUpperSpineBackwardDeg = Mathf.Clamp(8.05f - srcChordDeg, 6f, 24f);
                }
                else
                {
                    restUpperSpineBackwardDeg = 18f;
                }

                LightHead = new GameObject("Destroyer lighting reference").transform;
                LightHead.SetParent(proxy[head], false);
                LightHead.localRotation = Quaternion.Inverse(source[head].Correction);

                if (ids.TryGetValue("Face_Base_Eye_L", out int bel))
                {
                    baseEyeL = proxy[bel];
                    baseEyeLRestLocal = baseEyeL.localRotation;
                }
                if (ids.TryGetValue("Face_Base_Eye_R", out int ber))
                {
                    baseEyeR = proxy[ber];
                    baseEyeRRestLocal = baseEyeR.localRotation;
                }

                if (motion != null) animatedJoints = motion.Bind(ids, proxy);
                if (mascotLocomotion != null) mascotBoneIndices = mascotLocomotion.Bind(ids);
                if (mountPose != null)
                {
                    sourceMount = mountPose;
                    mountRoot = proxy[ids[mountPose.RootName]];
                    mountParent = mountRoot.parent;
                    neck = proxy[ids["Neck_M"]];
                    shoulderL = proxy[ids["Shoulder_L"]];
                    shoulderR = proxy[ids["Shoulder_R"]];
                    eyeL = proxy[ids["Face_Eye_L"]];
                    eyeR = proxy[ids["Face_Eye_R"]];
                    mountFrame = new GameObject("Destroyer back mount").transform;
                    mountFrame.SetParent(holder.transform, false);
                    mountPose.Apply(mountFrame, ids, proxy);
                }

                bool hasAllFourLimbs = (policy == null || !policy.mascotMode) &&
                    ids.ContainsKey("Shoulder_L") && ids.ContainsKey("Elbow_L") && ids.ContainsKey("Wrist_L") &&
                    ids.ContainsKey("Shoulder_R") && ids.ContainsKey("Elbow_R") && ids.ContainsKey("Wrist_R") &&
                    ids.ContainsKey("Hip_L") && ids.ContainsKey("Knee_L") && ids.ContainsKey("Ankle_L") &&
                    ids.ContainsKey("Hip_R") && ids.ContainsKey("Knee_R") && ids.ContainsKey("Ankle_R");

                if (hasAllFourLimbs)
                {
                    limbs = new[]
                    {
                        BuildLimb("Shoulder_L", "Elbow_L", "Wrist_L", false),
                        BuildLimb("Shoulder_R", "Elbow_R", "Wrist_R", false),
                        BuildLimb("Hip_L", "Knee_L", "Ankle_L", true),
                        BuildLimb("Hip_R", "Knee_R", "Ankle_R", true)
                    };

                    float worldSrcShW = Vector3.Distance(Position(source[limbs[0].A].Rest), Position(source[limbs[1].A].Rest)) * modelScale;
                    float natShW = (source[limbs[0].A].Driver >= 0 && source[limbs[1].A].Driver >= 0)
                        ? Vector3.Distance(Position(native[source[limbs[0].A].Driver].Bind.inverse), Position(native[source[limbs[1].A].Driver].Bind.inverse))
                        : 0.325f;
                    shoulderWidthRatio = Mathf.Clamp(worldSrcShW / Mathf.Max(0.20f, natShW), 0.56f, 1.12f);
                    armLengthRatio = Mathf.Clamp((limbs[1].RestArmLen * modelScale) / Mathf.Max(0.35f, limbs[1].NativeRestArmLen), 0.74f, 1.24f);
                }
                else
                {
                    limbs = null;
                    shoulderWidthRatio = 1f;
                    armLengthRatio = 1f;
                }

                deformation = new JointDeformation(source, proxy, ids, response, policy != null && policy.wearTarkovGear);
                secondaryPhysics = new SecondaryPhysics(
                    holder.transform, source, proxy, ids, mountRoot, motion, bakedSecondaryMotion,
                    policy?.model ?? motion?.SourceModel, portrait,
                    measuredBodySurface ?? BodySurfaceProfile.Default,
                    measuredMeshSeams,
                    Mathf.Clamp(measuredChestClearance, 0.12f, 0.34f),
                    Mathf.Clamp(measuredTorsoHalfWidth, 0.095f, 0.220f),
                    bootFloorY,
                    measuredBust,
                    weightedSourceBones,
                    deformation, enemyPack);
                Pose();
                secondaryPhysics.CaptureRest();
            }
            catch
            {
                UnityEngine.Object.Destroy(holder);
                throw;
            }
        }

        private static Vector3 Position(Matrix4x4 m) { return new Vector3(m.m03, m.m13, m.m23); }

        private void Sort(int i, byte[] marked, List<int> sorted)
        {
            if (marked[i] == 2) return;
            if (marked[i] == 1) throw new InvalidOperationException("Cyclic source skeleton");
            marked[i] = 1;
            int p = source[i].Parent;
            if (p >= 0) Sort(p, marked, sorted);
            marked[i] = 2;
            sorted.Add(i);
        }

        private Limb BuildLimb(string a, string b, string end, bool foot)
        {
            bool isLeft = end.EndsWith("_L", StringComparison.Ordinal);
            var l = new Limb
            {
                A = ids[a],
                B = ids[b],
                End = ids[end],
                GoalOffset = Vector3.zero,
                IsFoot = foot,
                SideIndex = isLeft ? 0 : 1,
                SideSign = isLeft ? -1f : 1f
            };
            if (!foot)
            {
                l.Collar = source[l.A].Parent;
                if (l.Collar >= 0) l.CollarRestLocalRot = proxy[l.Collar].localRotation;
                Vector3 sA = Position(source[l.A].Rest), sB = Position(source[l.B].Rest), sE = Position(source[l.End].Rest);
                l.RestArmLen = Vector3.Distance(sA, sB) + Vector3.Distance(sB, sE);
                if (source[l.A].Driver >= 0 && source[l.B].Driver >= 0 && source[l.End].Driver >= 0)
                {
                    Vector3 nA = Position(native[source[l.A].Driver].Bind.inverse);
                    Vector3 nB = Position(native[source[l.B].Driver].Bind.inverse);
                    Vector3 nE = Position(native[source[l.End].Driver].Bind.inverse);
                    l.NativeRestArmLen = Vector3.Distance(nA, nB) + Vector3.Distance(nB, nE);
                }
                else
                {
                    l.NativeRestArmLen = 0.547f;
                }
                l.Range = jointResponse?.collars == null ? null : Array.Find(jointResponse.collars, r => r.bone == source[l.Collar].Name && r.child == source[l.A].Name);

                string side = isLeft ? "L" : "R";
                if (ids.TryGetValue("IndexFinger1_" + side, out int idxF1)) l.IndexFinger1 = idxF1;
                if (ids.TryGetValue("PinkyFinger1_" + side, out int pnkF1)) l.PinkyFinger1 = pnkF1;
                if (ids.TryGetValue("Cup_" + side, out int cupIdx))
                {
                    l.CupBone = cupIdx;
                    l.CupRestLocalPos = proxy[cupIdx].localPosition;
                    l.CupRestLocalRot = proxy[cupIdx].localRotation;
                }

                Vector3 sourceContact = Vector3.zero, targetContact = Vector3.zero;
                int count = 0;
                foreach (string finger in new[] { "Index", "Middle", "Ring" })
                {
                    if (!ids.TryGetValue(finger + "Finger1_" + side, out int at) || source[at].Driver < 0) continue;
                    sourceContact += Position(source[at].Rest);
                    targetContact += Position(native[source[at].Driver].Bind.inverse);
                    count++;
                }
                if (count > 0)
                {
                    var nativeBind = native[source[l.End].Driver].Bind;
                    var sourceLocal = source[l.End].Bind.MultiplyPoint3x4(sourceContact / count) * .5f;
                    var targetLocal = nativeBind.MultiplyPoint3x4(targetContact / count) * .5f;
                    l.SourcePalm = sourceLocal;
                    l.TargetPalm = targetLocal;
                    l.RestSourcePalm = sourceLocal;
                    l.RestTargetPalm = targetLocal;
                    l.GoalOffset = targetLocal - (source[l.End].Correction * sourceLocal) * modelScale;
                }
                var fingers = new List<int>();
                var firsts = new List<int>();
                var lasts = new List<int>();
                foreach (string finger in new[] { "Index", "Middle", "Ring", "Pinky" })
                {
                    if (ids.TryGetValue(finger + "Finger2_" + side, out int mid) && source[mid].Driver >= 0 &&
                        ids.TryGetValue(finger + "Finger1_" + side, out int first) && ids.TryGetValue(finger + "Finger3_" + side, out int last))
                    {
                        fingers.Add(mid);
                        firsts.Add(first);
                        lasts.Add(last);
                    }
                }
                l.GripFingers = fingers.ToArray();
                l.GripFirst = firsts.ToArray();
                l.GripLast = lasts.ToArray();
                l.WristRestLocalRot = proxy[l.End].localRotation;

                var allFingers = new List<int>(15);
                var allRots = new List<Quaternion>(15);
                var allTiers = new List<byte>(15);
                var allGroups = new List<byte>(15);
                var allSegs = new List<byte>(15);
                string[] groupPrefixes = { "ThumbFinger", "IndexFinger", "MiddleFinger", "RingFinger", "PinkyFinger" };
                for (byte g = 0; g < groupPrefixes.Length; g++)
                {
                    bool isThumb = g == 0;
                    for (byte seg = 1; seg <= 3; seg++)
                    {
                        int fIdx;
                        bool found = ids.TryGetValue(groupPrefixes[g] + seg + "_" + side, out fIdx) ||
                                     (isThumb && ids.TryGetValue("Thumb" + seg + "_" + side, out fIdx));
                        if (found)
                        {
                            allFingers.Add(fIdx);
                            allRots.Add(proxy[fIdx].localRotation);
                            allTiers.Add(isThumb ? (byte)0 : (seg == 1 ? (byte)1 : (byte)2));
                            allGroups.Add(g);
                            allSegs.Add(seg);
                        }
                    }
                }
                l.AllHandFingers = allFingers.ToArray();
                l.AllHandFingerRestRots = allRots.ToArray();
                l.AllHandFingerCurlTier = allTiers.ToArray();
                l.AllHandFingerGroup = allGroups.ToArray();
                l.AllHandFingerSeg = allSegs.ToArray();
            }
            else
            {
                Vector3 natFootRest = Position(native[source[l.End].Driver].Bind.inverse);
                Vector3 srcFootRest = Position(source[l.End].Rest);
                float worldSrcAnkleHeight = (srcFootRest.y - bootFloorY) * modelScale;
                l.WorldSoleAnkleLift = worldSrcAnkleHeight - natFootRest.y;
                Vector3 horiz = natFootRest - nativePelvisRest;
                horiz.y = 0f;
                l.RestHorizFromPelvis = horiz;
                Vector3 srcHoriz = (srcFootRest - sourcePelvisRest) * modelScale;
                srcHoriz.y = 0f;
                l.SourceRestHorizFromPelvis = srcHoriz;
            }
            return l;
        }

        internal bool Active { get { return holder != null && holder.activeInHierarchy; } }
        public bool Alive { get { return holder != null && driver[sourceRoot] != null; } }
        public Transform[] Palette(int[] indices) { return Array.ConvertAll(indices, i => proxy[i]); }
        public Vector3 SourcePoint(int bone, Vector3 local) { return proxy[bone].TransformPoint(local); }
        public Vector3 Direction(Vector3 canonical)
        {
            int h = ids["Head_M"];
            return (proxy[h].localToWorldMatrix * source[h].Bind).MultiplyVector(canonical).normalized;
        }
        public Vector3 StageDirection(Vector3 canonical)
        {
            return (proxy[sourceRoot].localToWorldMatrix * source[sourceRoot].Bind).MultiplyVector(canonical).normalized;
        }

        public string Metrics()
        {
            double worst = 0;
            int tested = 0;
            foreach (int i in order)
            {
                int parent = source[i].Parent;
                if (parent < 0) continue;
                if (mountFrame != null && proxy[i].IsChildOf(mountFrame)) continue;
                var m = source[parent].Bind * source[i].Rest;
                float rest = new Vector3(m.m03, m.m13, m.m23).magnitude;
                if (rest < .0001f) continue;
                worst = Math.Max(worst, Math.Abs(proxy[i].localPosition.magnitude / rest - 1));
                tested++;
            }
            var units = proxy[ids.TryGetValue("Hip_M", out var hip) ? hip : sourceRoot].lossyScale.magnitude / Mathf.Sqrt(3);
            var grips = new List<string>();
            foreach (var l in limbs)
                if (!l.IsFoot && driver[l.End] != null)
                    grips.Add(source[l.End].Name + "=" + (Vector3.Distance(proxy[l.End].TransformPoint(l.SourcePalm), driver[l.End].TransformPoint(l.TargetPalm)) / Mathf.Max(units, .0001f)).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            return "Original GFL2 bones: " + order.Length + "\nMeasured non-zero original segments: " + tested + "\nMaximum relative segment length error in this live pose: " + worst.ToString("G6", System.Globalization.CultureInfo.InvariantCulture) + "\nPalm displacement to the native grip in metres: " + string.Join(", ", grips.ToArray()) + "\n";
        }
    }
}
