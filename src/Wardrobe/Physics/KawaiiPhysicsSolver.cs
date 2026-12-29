// Portions adapted from KawaiiPhysics, copyright (c) 2019-2026 pafuhana1213.
// See licenses/KawaiiPhysics.txt for the MIT terms.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Faithful Unity C# port of pafuhana1213/KawaiiPhysics (MIT License):
    //   - Simulates in Component Space (holder.transform local space) for zero world-float drift.
    //   - Pose-Space Stiffness Pull anchored to each bone's live GFL2 baked 6-DOF animation curve.
    //   - Exact KawaiiPhysics Spherical, Capsule, TaperedCapsule, and Planar (with overtake guard) Limits.
    //   - Safe-Side Hemisphere Bias on Arm/Weapon capsules so BackHair & HangingSleeves NEVER split across
    //     a raised rifle stock or elbow (always cascading cleanly behind/outside!).
    //   - Inter-bone Midpoint Collision Dummies (BoneSubdivisionCollisionOnly) stopping thin arms/stocks
    //     from slicing between long hair/cape/sleeve segments.
    //   - XPBD Bone Constraints (real compliance alpha = C / dt^2) preserving continuous cloth & hair sheets.
    //   - Directional SyncBone pose-target shifting for HangingSleeves, FrontMantles & Armed BackHair
    //     using separate RawPoseLocation vs PoseLocation (zero bone-length stretch or rotation shear!).
    //   - Zero-bounce contact damping (PrevLocation absorbs collision impulse) guaranteeing 0.000mm static jitter.
    internal sealed partial class KawaiiPhysicsSolver
    {
        internal const uint LayerHead      = 1u << 0;
        internal const uint LayerTorso     = 1u << 1;
        internal const uint LayerBackPlane = 1u << 2;
        internal const uint LayerArmL      = 1u << 3;
        internal const uint LayerArmR      = 1u << 4;
        internal const uint LayerWeapon    = 1u << 5;
        internal const uint LayerLegs       = 1u << 6;
        internal const uint LayerFloor      = 1u << 7;
        internal const uint LayerChestFront   = 1u << 8;
        internal const uint LayerFaceCheek    = 1u << 9;
        internal const uint LayerAbdomenFront = 1u << 10;

        private const uint ArmWeaponMask = LayerArmL | LayerArmR | LayerWeapon;

        internal enum BoneGroup : byte
        {
            BackHair = 0,
            SideHair = 1,
            RearCape = 2,
            HangingSleeve = 3,
            FrontMantle = 4,
            LowerCloth = 5,
            SmallAccessory = 6
        }

        internal struct ModifyBone
        {
            public int ProxyIndex;          // Index in OriginalRig.proxy (-1 for virtual leaf tip dummy)
            public int ParentIndex;         // Index in ModifyBones (-1 for chain root)
            public int FirstChildIndex;     // Primary child in ModifyBones (-1 if leaf dummy)
            public bool IsDummy;
            public bool FittedPanel, FlaredPanel;
            public BoneGroup Group;
            public sbyte Side;              // -1 Left (-X), 0 Center, +1 Right (+X)
            public sbyte FrontBack;         // +1 Front (+Z), 0 Side, -1 Rear (-Z)
            public byte LayerOrder;         // 0 = Inner garment / single layer, 1 = Outer coat / wrap over skirt
            public bool IsDenseCloth;       // High-density conformal PhysRig skirt grid node
            public Vector3 RestOutwardDir;  // Horizontal unit outward normal (x=Right, z=Fwd) in torso rest frame
            public float LengthRate;        // 0 at root -> 1 at tip
            public float BoneLength;        // Exact unstretched segment length from RawPoseLocation
            public Vector3 LocalTipOffset;  // For dummy leaf: parent-local offset in holder space
            public uint ColliderMask;

            // Per-bone sculpted rest clearance caps & multi-layer garment shell bias
            public float MaxLegClearance;
            public float SeamRelief, SeamSlack;
            public float MaxTorsoClearance;
            public float MaxFaceClearance;
            public float MidMaxFaceClearance;
            public float MaxAbdomenClearance;
            public float LayerShellBias;

            // Per-bone KawaiiPhysics parameters
            public float Radius;
            public float Damping;
            public float Stiffness;
            public float WorldDampLoc;
            public float WorldDampRot;
            public float LimitAngle;

            // Runtime simulation state (all in holder local space)
            public Vector3 Location;
            public Vector3 PrevLocation;
            public Vector3 RawPoseLocation; // Exact live GFL2 animation pose BEFORE SyncBone (matches PoseRotation!)
            public Vector3 PoseLocation;    // Target pose AFTER SyncBone
            public Vector3 SafePoseLocation;// Collision-projected target pose (shared by stiffness & cone limit!)
            public Quaternion PoseRotation;
        }

        internal struct SphericalLimit
        {
            public Vector3 Center;
            public float Radius;
            public uint LayerBit;
            public bool Enabled;
        }

        internal struct CapsuleLimit
        {
            public Vector3 Start;
            public Vector3 End;
            public float Radius;
            public Vector3 FallbackDir;
            public uint LayerBit;
            public bool Enabled;
        }

        internal struct TaperedCapsuleLimit
        {
            public Vector3 Start;
            public Vector3 End;
            public float Radius0;
            public float Radius1;
            public Vector3 FallbackDir;
            public uint LayerBit;
            public bool Enabled;
        }

        internal struct PlanarLimit
        {
            public Vector3 Point;
            public Vector3 Normal; // Unit normal pointing into the SAFE side
            public Vector3 PrevPoint;
            public Vector3 PrevNormal;
            public bool HasPrev;
            public uint LayerBit;
            public bool Enabled;
        }

        internal struct XpbdBoneConstraint
        {
            public int IndexA;
            public int IndexB;
            public float RestLength;
            public float Compliance;
            public float Lambda;
        }

        internal struct GarmentLayerPair
        {
            public int InnerIndex;
            public int OuterIndex;
            public float MinRadialGap;
        }

        internal struct SyncTarget
        {
            public int BoneIndex;
            public float Weight; // 0..1 curve along chain
        }

        // Directional KawaiiPhysics SyncBone rule driven by live Elbow_L / Elbow_R displacement in holder space
        internal struct SyncBoneRule
        {
            public int DriverProxyIndex;       // Elbow_L or Elbow_R
            public Vector3 RefLocalPos;        // Rest position in holder space
            public float SideSign;             // -1f for Left (-X), +1f for Right (+X)
            public float OutwardFromFwdZ;      // Outward push (SideSign * X) per meter of forward elbow reach (+Z)
            public float OutwardFromUpY;       // Outward push (SideSign * X) per meter of upward elbow lift (+Y)
            public float OutwardXFollow;       // Follow only OUTWARD elbow flare (never pulls inward into torso!)
            public float UpFromUpY;            // Vertical lift (+Y) per meter of upward elbow lift (+Y)
            public float UpFromFwdZ;           // Vertical lift (+Y) per meter of forward elbow reach (+Z)
            public float FwdFromFwdZ;          // Forward/Back shift (+Z or -Z) per meter of forward elbow reach (+Z)
            public float MaxShift;             // Hard clamp in model units (e.g. 0.12m)
            public float InnerRadius;
            public float OuterRadius;
            public bool RequireArmed;          // Only apply when armedWeight > 0.25f (prevents unarmed right-arm breathing fighting long hair!)
            public SyncTarget[] Targets;
        }

        private const float FixedDt = 1f / 60f;

        private readonly ModifyBone[] bones;
        private readonly XpbdBoneConstraint[] constraints;
        private readonly SyncBoneRule[] syncRules;
        private readonly GarmentLayerPair[] garmentLayerPairs;
        private readonly bool[] hadContact;
        private struct CollisionDirections { internal Vector3 Arm, Leg; }
        private readonly CollisionDirections[] directions;
        private readonly Vector3[] armDirections = new Vector3[21];
        private readonly Quaternion[] simRotInHolder;
        private float liveMaxLegSwing;
        private float liveSpineBendFactor;
        private int legHipL = -1, legKneeL = -1, legAnkleL = -1, legHipR = -1, legKneeR = -1, legAnkleR = -1;
        private Vector3 restThighDirL = Vector3.down;
        private Vector3 restThighDirR = Vector3.down;
        private int[] legPrePartTargets = Array.Empty<int>();

        internal readonly List<SphericalLimit> Spheres = new List<SphericalLimit>(8);
        internal readonly List<CapsuleLimit> Capsules = new List<CapsuleLimit>(12);
        internal readonly List<TaperedCapsuleLimit> TaperedCapsules = new List<TaperedCapsuleLimit>(4);
        internal readonly List<PlanarLimit> Planes = new List<PlanarLimit>(4);

        // P2-1: Contiguous active-collider cache with precomputed AB, InvAbSq, Y-AABB bounds, and layer bitmasks
        private struct FastSphere { public Vector3 Center; public float Radius, MinY, MaxY; public uint LayerBit; }
        private struct FastCapsule { public Vector3 Start, AB, FallbackDir; public float InvAbSq, Radius, MinY, MaxY, MinX, MaxX, MinZ, MaxZ; public uint LayerBit; }
        private struct FastTapered { public Vector3 Start, AB, FallbackDir; public float InvAbSq, Radius0, Radius1, MinY, MaxY, MinX, MaxX, MinZ, MaxZ; public uint LayerBit; }
        private FastSphere[] fastSpheres = new FastSphere[8];
        private FastCapsule[] fastCapsules = new FastCapsule[12];
        private FastTapered[] fastTapered = new FastTapered[8];
        private PlanarLimit[] fastPlanes = new PlanarLimit[4];
        private int fastSphereCount, fastCapsuleCount, fastTaperedCount, fastPlaneCount;
        private uint sphereLayerMask, capsuleLayerMask, taperedLayerMask, planeLayerMask;
        // Most rigs append the legs last. Track bounds from the actual enabled entries
        // so a mixed layer or a reordered rig only widens the scan, never reorders it.
        private struct LegBounds
        {
            public int FirstLeg, EndOther;

            public void Include(uint layer, int count)
            {
                if ((layer & LayerLegs) != 0u && FirstLeg >= count) FirstLeg = count - 1;
                if ((layer & ~LayerLegs) != 0u) EndOther = count;
            }
        }
        private LegBounds sphereBounds, capsuleBounds, taperedBounds;

        private const float MaxBoneRadiusPad = 0.06f;

        // Live torso anatomical basis in holder local space (updated every frame before StepAndApply)
        private Vector3 torsoRight = Vector3.right;
        private Vector3 torsoUp = Vector3.up;
        private Vector3 torsoFwd = Vector3.forward;

        private Vector3 prevHolderWorldPos;
        private Quaternion prevHolderWorldRot;
        private bool initialized;
        private float accumDt;

        internal int BoneCount { get { return bones.Length; } }

        internal KawaiiPhysicsSolver(
            ModifyBone[] modifyBones,
            XpbdBoneConstraint[] xpbdConstraints,
            SyncBoneRule[] syncBoneRules,
            GarmentLayerPair[] layerPairs = null)
        {
            bones = modifyBones ?? Array.Empty<ModifyBone>();
            constraints = xpbdConstraints ?? Array.Empty<XpbdBoneConstraint>();
            syncRules = syncBoneRules ?? Array.Empty<SyncBoneRule>();
            garmentLayerPairs = layerPairs ?? Array.Empty<GarmentLayerPair>();
            hadContact = new bool[bones.Length];
            directions = new CollisionDirections[bones.Length];
            simRotInHolder = new Quaternion[bones.Length];
        }

        private static float HorizontalPad(Vector3 a, Vector3 b, float radius)
        {
            // The bound covers ordinary holder-local geometry. Fall back to
            // the original test for extreme coordinates or malformed inputs.
            if (!(radius >= 0f && radius <= 8f &&
                  Mathf.Abs(a.x) <= 64f && Mathf.Abs(a.y) <= 64f && Mathf.Abs(a.z) <= 64f &&
                  Mathf.Abs(b.x) <= 64f && Mathf.Abs(b.y) <= 64f && Mathf.Abs(b.z) <= 64f))
                return float.PositiveInfinity;
            return radius + MaxBoneRadiusPad;
        }

        private void BakeColliderCache()
        {
            fastSphereCount = 0;
            sphereBounds = new LegBounds { FirstLeg = int.MaxValue };
            sphereLayerMask = 0u;
            int sc = Spheres.Count;
            if (fastSpheres.Length < sc) fastSpheres = new FastSphere[sc];
            for (int i = 0; i < sc; i++)
            {
                var s = Spheres[i];
                if (!s.Enabled || s.Radius <= 0f) continue;
                float pad = s.Radius + MaxBoneRadiusPad;
                fastSpheres[fastSphereCount++] = new FastSphere
                {
                    Center = s.Center,
                    Radius = s.Radius,
                    MinY = s.Center.y - pad,
                    MaxY = s.Center.y + pad,
                    LayerBit = s.LayerBit
                };
                sphereBounds.Include(s.LayerBit, fastSphereCount);
                sphereLayerMask |= s.LayerBit;
            }

            fastCapsuleCount = 0;
            capsuleBounds = new LegBounds { FirstLeg = int.MaxValue };
            capsuleLayerMask = 0u;
            int cc = Capsules.Count;
            if (fastCapsules.Length < cc) fastCapsules = new FastCapsule[cc];
            for (int i = 0; i < cc; i++)
            {
                var c = Capsules[i];
                if (!c.Enabled || c.Radius <= 0f) continue;
                Vector3 ab = c.End - c.Start;
                float abSq = ab.sqrMagnitude;
                float pad = c.Radius + MaxBoneRadiusPad;
                float loY = c.Start.y < c.End.y ? c.Start.y : c.End.y;
                float hiY = c.Start.y > c.End.y ? c.Start.y : c.End.y;
                float sidePad = HorizontalPad(c.Start, c.End, c.Radius);
                fastCapsules[fastCapsuleCount++] = new FastCapsule
                {
                    Start = c.Start,
                    AB = ab,
                    InvAbSq = abSq > 1e-8f ? (1f / abSq) : 0f,
                    Radius = c.Radius,
                    FallbackDir = c.FallbackDir,
                    MinX = Mathf.Min(c.Start.x, c.End.x) - sidePad,
                    MaxX = Mathf.Max(c.Start.x, c.End.x) + sidePad,
                    MinZ = Mathf.Min(c.Start.z, c.End.z) - sidePad,
                    MaxZ = Mathf.Max(c.Start.z, c.End.z) + sidePad,
                    MinY = loY - pad,
                    MaxY = hiY + pad,
                    LayerBit = c.LayerBit
                };
                capsuleBounds.Include(c.LayerBit, fastCapsuleCount);
                capsuleLayerMask |= c.LayerBit;
            }

            fastTaperedCount = 0;
            taperedBounds = new LegBounds { FirstLeg = int.MaxValue };
            taperedLayerMask = 0u;
            int tc = TaperedCapsules.Count;
            if (fastTapered.Length < tc) fastTapered = new FastTapered[tc];
            for (int i = 0; i < tc; i++)
            {
                var c = TaperedCapsules[i];
                if (!c.Enabled) continue;
                Vector3 ab = c.End - c.Start;
                float abSq = ab.sqrMagnitude;
                float maxR = (c.Radius0 > c.Radius1 ? c.Radius0 : c.Radius1) + MaxBoneRadiusPad;
                float loY = c.Start.y < c.End.y ? c.Start.y : c.End.y;
                float hiY = c.Start.y > c.End.y ? c.Start.y : c.End.y;
                float sidePad = c.Radius0 >= 0f && c.Radius1 >= 0f
                    ? HorizontalPad(c.Start, c.End, Mathf.Max(c.Radius0, c.Radius1)) : float.PositiveInfinity;
                fastTapered[fastTaperedCount++] = new FastTapered
                {
                    Start = c.Start,
                    AB = ab,
                    InvAbSq = abSq > 1e-8f ? (1f / abSq) : 0f,
                    Radius0 = c.Radius0,
                    Radius1 = c.Radius1,
                    FallbackDir = c.FallbackDir,
                    MinX = Mathf.Min(c.Start.x, c.End.x) - sidePad,
                    MaxX = Mathf.Max(c.Start.x, c.End.x) + sidePad,
                    MinZ = Mathf.Min(c.Start.z, c.End.z) - sidePad,
                    MaxZ = Mathf.Max(c.Start.z, c.End.z) + sidePad,
                    MinY = loY - maxR,
                    MaxY = hiY + maxR,
                    LayerBit = c.LayerBit
                };
                taperedBounds.Include(c.LayerBit, fastTaperedCount);
                taperedLayerMask |= c.LayerBit;
            }

            fastPlaneCount = 0;
            planeLayerMask = 0u;
            int pc = Planes.Count;
            if (fastPlanes.Length < pc) fastPlanes = new PlanarLimit[pc];
            for (int i = 0; i < pc; i++)
            {
                var p = Planes[i];
                if (!p.Enabled) continue;
                fastPlanes[fastPlaneCount++] = p;
                planeLayerMask |= p.LayerBit;
            }
        }

        internal void SetTorsoFrame(Vector3 right, Vector3 up, Vector3 forward)
        {
            torsoRight = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.right;
            torsoUp = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
            torsoFwd = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        }

        internal void SetLegSwingFactor(float swingFactor)
        {
            liveMaxLegSwing = Mathf.Clamp01(swingFactor);
        }

        internal void SetSpineBendFactor(float bendFactor)
        {
            liveSpineBendFactor = Mathf.Clamp01(bendFactor);
        }

        internal void ConfigureLegPreParting(
            int hipL, int kneeL, int ankleL, Vector3 restDirL,
            int hipR, int kneeR, int ankleR, Vector3 restDirR,
            int[] targets)
        {
            legHipL = hipL;
            legKneeL = kneeL;
            legAnkleL = ankleL;
            restThighDirL = restDirL.sqrMagnitude > 1e-6f ? restDirL.normalized : Vector3.down;
            legHipR = hipR;
            legKneeR = kneeR;
            legAnkleR = ankleR;
            restThighDirR = restDirR.sqrMagnitude > 1e-6f ? restDirR.normalized : Vector3.down;
            legPrePartTargets = targets ?? Array.Empty<int>();
            bendContacts = new BendContact[legPrePartTargets.Length];
        }

        internal void ResetDynamics()
        {
            liveStrands = false;
            initialized = false;
            passiveLast = hasSolvedPelvis = hadPose = haveVelocity = false;
            accumDt = 0f;
            for (int i = 0; i < Planes.Count; i++)
            {
                var p = Planes[i];
                p.HasPrev = false;
                Planes[i] = p;
            }
        }

        private static void CaptureWorldPose(ref ModifyBone bone, Transform t, Transform holder, Quaternion inv)
        {
            // One native read, including when a previous pass has just changed the hierarchy.
            t.GetPositionAndRotation(out var position, out var rotation);
            bone.RawPoseLocation = holder.InverseTransformPoint(position);
            bone.PoseRotation = (inv * rotation).normalized;
        }

        /// <summary>
        /// Ultra-lightweight odd-frame carry pass for mid-range tiered escort physics (14..28m):
        /// keeps chain roots locked to live shoulders/hips and preserves exact bone lengths with zero collision work!
        /// </summary>
        internal void CarryRootsAndWriteBack(Transform holder, Transform[] proxy)
        {
            if (bones.Length == 0 || holder == null || !initialized) return;
            Quaternion invHolderRot = Quaternion.Inverse(holder.rotation);
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (!b.IsDummy)
                {
                    Transform t = proxy[b.ProxyIndex];
                    CaptureWorldPose(ref b, t, holder, invHolderRot);
                }
                else if (b.ParentIndex >= 0)
                {
                    ref var par = ref bones[b.ParentIndex];
                    b.RawPoseLocation = par.RawPoseLocation + par.PoseRotation * b.LocalTipOffset;
                    b.PoseRotation = par.PoseRotation;
                }
            }
            BeginStrandFrame(holder, proxy, true, false, true);
            CarryFromAnchors();
            WriteBackToTransforms(holder, proxy);
        }

        private void CarryFromAnchors()
        {
            // A non-simulation frame must preserve contact stretch. Renormalizing
            // previously solved cloth here alternates two different shapes above 60 Hz.
            // Builder emits each chain in depth-first order, beginning with its anchor.
            Vector3 carry = Vector3.zero;
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex < 0)
                {
                    carry = b.RawPoseLocation - b.Location;
                    b.Location = b.RawPoseLocation;
                }
                else if (useDrapeFrame && b.Group == BoneGroup.LowerCloth)
                {
                    b.Location += carry;
                    b.PrevLocation += carry;
                }
                else
                {
                    ref var parent = ref bones[b.ParentIndex];
                    Vector3 v = b.Location - parent.Location;
                    float n = v.magnitude;
                    if (n > 1e-5f) b.Location = parent.Location + (v / n) * b.BoneLength;
                }
            }
        }

        private void PrepareSafePoseLocations(bool isDead)
        {
            bool projectSafe = SecondaryPhysics.AntiJitterAccessories && !isDead;
            int prepared = 0;
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex < 0)
                {
                    b.SafePoseLocation = b.RawPoseLocation;
                    continue;
                }
                ref var par = ref bones[b.ParentIndex];
                bool shaped = useDrapeFrame && b.Group == BoneGroup.LowerCloth && b.FittedPanel && b.RestOutwardDir.z > .42f;
                Vector3 poseTarget = shaped
                    ? b.PoseLocation + (par.SafePoseLocation - par.PoseLocation) * 0.48f
                    : par.SafePoseLocation + (b.PoseLocation - par.PoseLocation);
                uint activeMask = isDead ? (b.ColliderMask | LayerFloor) : b.ColliderMask;
                if (UsesStrand(i))
                {
                    activeMask &= ~LayerBackPlane;
                    // Shoulder contact should not move every loose tip in lockstep.
                    poseTarget -= (par.SafePoseLocation - par.PoseLocation) *
                        (strands[i].Hang * Mathf.Min(.44f, b.BoneLength * 4.2f));
                }
                // All substeps below use this same torso basis and bone metadata.
                // Recompute at every pose capture, including resets and teleports.
                ref var axis = ref directions[i];
                // This direction has only two inputs beyond the current torso basis.
                int key = ((int)b.Group * 3) + b.Side + 1;
                if ((uint)(b.Side + 1) < 3u && (uint)key < (uint)armDirections.Length)
                {
                    int bit = 1 << key;
                    if ((prepared & bit) == 0)
                    {
                        armDirections[key] = GetArmWeaponSafeDir(b.Group, b.Side);
                        prepared |= bit;
                    }
                    axis.Arm = armDirections[key];
                }
                else axis.Arm = GetArmWeaponSafeDir(b.Group, b.Side);
                axis.Leg = SecondaryPhysics.EnhancedSkirtCollision &&
                    (b.Group == BoneGroup.RearCape || b.Group == BoneGroup.BackHair)
                    ? axis.Arm : GetLegSafeDir(b.Group, b.Side, b.FrontBack, b.RestOutwardDir, b.FittedPanel);
                if (projectSafe && activeMask != 0u)
                {
                    ResolvePointCollisions(ref poseTarget, poseTarget, b.Radius, activeMask, axis.Arm, axis.Leg,
                        b.MaxLegClearance, b.MaxTorsoClearance, b.LayerShellBias, b.MaxFaceClearance, b.MaxAbdomenClearance, shaped, b.SeamRelief, b.SeamSlack);
                }
                if (UsesStrand(i)) GuardHairTarget(i, ref poseTarget);
                b.SafePoseLocation = poseTarget;
            }
        }

        internal void StepAndApply(
            Transform holder,
            Transform[] proxy,
            float dt,
            bool portrait,
            bool isVmd,
            float armedWeight = 0f,
            bool isDead = false)
        {
            if (bones.Length == 0 || holder == null) return;

            if (passiveLast) liveStrands = false;
            passiveLast = false;
            useDrapeFrame = hasDrapeFrame && !isDead && !isVmd && SecondaryPhysics.EnhancedSkirtCollision;
            if (useDrapeFrame)
            {
                solvedPelvis = drapeSkin;
                hasSolvedPelvis = true;
            }
            drapeSwing = 0f;
            BakeColliderCache();
            Quaternion invHolderRot = Quaternion.Inverse(holder.rotation);

            // 1. Capture exact live GFL2 animation pose in holder (Component) space
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (!b.IsDummy)
                {
                    Transform t = proxy[b.ProxyIndex];
                    CaptureWorldPose(ref b, t, holder, invHolderRot);
                }
                else if (b.ParentIndex >= 0)
                {
                    ref var par = ref bones[b.ParentIndex];
                    b.RawPoseLocation = par.RawPoseLocation + par.PoseRotation * b.LocalTipOffset;
                    b.PoseRotation = par.PoseRotation;
                }
                b.PoseLocation = b.RawPoseLocation;
                b.SafePoseLocation = b.RawPoseLocation;
            }

            // 2. Measure exact unstretched segment lengths from RawPoseLocation BEFORE SyncBone!
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex >= 0)
                {
                    float len = Vector3.Distance(b.RawPoseLocation, bones[b.ParentIndex].RawPoseLocation);
                    if (len > 1e-4f) b.BoneLength = len;
                }
            }

            // 3. Apply directional KawaiiPhysics SyncBone pose-target shifts (skip when dead so ragdoll drapes purely by gravity!)
            if (!isDead)
            {
                ApplySyncBones(holder, proxy, armedWeight);
                if (SecondaryPhysics.EnhancedSkirtCollision)
                    ApplyLegPreParting(holder, proxy);
            }

            // 4. First-frame / teleport initialization with 8 warm-up substeps (zero Frame-1 pop or clipping!)
            Vector3 curWorldPos = holder.position;
            Quaternion curWorldRot = holder.rotation;
            bool teleported = !initialized ||
                              (curWorldPos - prevHolderWorldPos).sqrMagnitude > 0.64f ||
                              Quaternion.Angle(curWorldRot, prevHolderWorldRot) > 65f;

            // Prepare collision-safe targets once, after the hair reference is known.
            PrepareHipContacts(leftGuide, rightGuide, dt, teleported, prevHolderWorldPos - curWorldPos);
            TrackRestingContacts(dt, isDead, teleported, prevHolderWorldPos - curWorldPos);
            BeginStrandFrame(holder, proxy, !portrait && !isVmd && !isDead, teleported);
            // CarryFromAnchors and writeback use the raw pose only. On this one path
            // no substep will read projected targets or collision directions. The next
            // full capture rebuilds both sets of private scratch values before any use.
            float nextAccumDt = 0f;
            int substeps = 0;
            if (!teleported)
            {
                float clampedDt = Mathf.Clamp(dt, 0f, 0.05f);
                nextAccumDt = Mathf.Min(accumDt + clampedDt, FixedDt * 3f);
                substeps = Mathf.FloorToInt(nextAccumDt / FixedDt);
            }
            bool carryOnly = !teleported && substeps <= 0 && SecondaryPhysics.AntiJitterAccessories;
            if (!carryOnly) PrepareSafePoseLocations(isDead);
            if (teleported) hadPose = false;
            UpdateDrapeVelocity(holder, prevHolderWorldPos - curWorldPos, dt, teleported || portrait);
            TrackDrapePose(holder, proxy, dt);
            if (teleported)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    bones[i].Location = bones[i].PoseLocation;
                    bones[i].PrevLocation = bones[i].PoseLocation;
                }
                prevHolderWorldPos = curWorldPos;
                prevHolderWorldRot = curWorldRot;
                initialized = true;
                accumDt = 0f;

                for (int w = 0; w < 8; w++)
                    SimulateSubstep(Vector3.zero, Quaternion.identity, Vector3.zero, portrait, isVmd, true, isDead, FixedDt);

                for (int i = 0; i < bones.Length; i++)
                    bones[i].PrevLocation = bones[i].Location;

                CapturePrevPlanes();
                WriteBackToTransforms(holder, proxy);
                return;
            }

            // Character world motion expressed in holder local space (KawaiiPhysics ComponentSpace inertia)
            Vector3 worldDelta = prevHolderWorldPos - curWorldPos;
            Vector3 simMoveVec = portrait && !isVmd ? Vector3.zero : holder.InverseTransformVector(worldDelta);
            Quaternion rawMoveRot = Quaternion.Inverse(curWorldRot) * prevHolderWorldRot;
            // In preview/portrait mode, tame turntable spin inertia so hair/cape gently swish without flinging tight skirts!
            Quaternion simMoveRot = portrait && !isVmd
                ? Quaternion.Slerp(Quaternion.identity, rawMoveRot, 0.30f)
                : rawMoveRot;
            prevHolderWorldPos = curWorldPos;
            prevHolderWorldRot = curWorldRot;

            Vector3 gravityDir = holder.InverseTransformDirection(Vector3.down);
            if (gravityDir.sqrMagnitude > 1e-6f) gravityDir.Normalize();
            else gravityDir = Vector3.down;

            // P2-1: Break low-FPS physics death spiral in raid!
            // At >60Hz keep fixed 60Hz accumulation (zero high-fps over-simulation);
            // at <60Hz in raid cap to 1 adaptive substep with dt-calibrated damping/stiffness (never multiplying CPU 2-3x when lagging!).
            accumDt = nextAccumDt;
            if (substeps <= 0)
            {
                if (carryOnly)
                {
                    CarryFromAnchors();
                }
                else
                {
                    SimulateSubstep(Vector3.zero, Quaternion.identity, Vector3.zero, portrait, isVmd, true, isDead, FixedDt);
                }
                WriteBackToTransforms(holder, proxy);
                return;
            }

            if (!portrait && !isVmd && substeps > 1 && !(isDead && EnemyCloth))
            {
                float adaptiveDt = Mathf.Min(accumDt, FixedDt * 2.2f);
                accumDt = 0f;
                SimulateSubstep(simMoveVec, simMoveRot, gravityDir, false, false, false, isDead, adaptiveDt);
                CapturePrevPlanes();
                WriteBackToTransforms(holder, proxy);
                return;
            }

            accumDt -= substeps * FixedDt;
            float invSub = 1f / substeps;
            Vector3 stepMoveVec = simMoveVec * invSub;
            Quaternion stepMoveRot = Quaternion.Slerp(Quaternion.identity, simMoveRot, invSub);

            for (int s = 0; s < substeps; s++)
            {
                SimulateSubstep(stepMoveVec, stepMoveRot, gravityDir, portrait, isVmd, false, isDead, FixedDt);
            }

            CapturePrevPlanes();
            WriteBackToTransforms(holder, proxy);
        }

        private void ApplySyncBones(Transform holder, Transform[] proxy, float armedWeight)
        {
            if (syncRules.Length == 0) return;

            for (int r = 0; r < syncRules.Length; r++)
            {
                ref var rule = ref syncRules[r];
                if (rule.DriverProxyIndex < 0 || rule.Targets == null || rule.Targets.Length == 0) continue;
                float ruleScale = 1f;
                if (rule.RequireArmed)
                {
                    if (armedWeight <= 0.25f) continue;
                    ruleScale = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.70f, armedWeight));
                }

                Vector3 driverPos = holder.InverseTransformPoint(proxy[rule.DriverProxyIndex].position);
                Vector3 delta = driverPos - rule.RefLocalPos;

                // Express elbow displacement along live torso axes (works identically even during VMD spins!)
                float fwdZ = Mathf.Max(0f, Vector3.Dot(delta, torsoFwd));
                float upY = Mathf.Max(0f, Vector3.Dot(delta, torsoUp));
                float outX = Mathf.Max(0f, Vector3.Dot(delta, torsoRight * rule.SideSign));

                float shiftOut = fwdZ * rule.OutwardFromFwdZ + upY * rule.OutwardFromUpY + outX * rule.OutwardXFollow;
                float shiftUp = upY * rule.UpFromUpY + fwdZ * rule.UpFromFwdZ;
                float shiftFwd = fwdZ * rule.FwdFromFwdZ;

                Vector3 shiftVec =
                    (torsoRight * (rule.SideSign * shiftOut) +
                     torsoUp * shiftUp +
                     torsoFwd * shiftFwd) * ruleScale;

                float mag = shiftVec.magnitude;
                if (mag < 1e-4f) continue;
                float maxShift = rule.MaxShift > 1e-3f ? rule.MaxShift : 0.12f;
                if (mag > maxShift) shiftVec *= (maxShift / mag);

                for (int t = 0; t < rule.Targets.Length; t++)
                {
                    ref var tgt = ref rule.Targets[t];
                    ref var bone = ref bones[tgt.BoneIndex];
                    float dist = Vector3.Distance(bone.RawPoseLocation, driverPos);
                    float atten = 1f;
                    if (rule.OuterRadius > rule.InnerRadius && dist > rule.InnerRadius)
                    {
                        float u = Mathf.Clamp01((dist - rule.InnerRadius) / (rule.OuterRadius - rule.InnerRadius));
                        atten = 1f - u * 0.65f;
                    }
                    bone.PoseLocation = bone.RawPoseLocation + shiftVec * (tgt.Weight * atten);
                }
            }
        }

        private void ApplyLegPreParting(Transform holder, Transform[] proxy)
        {
            if (legPrePartTargets.Length == 0 || proxy == null) return;
            if (useDrapeFrame)
            {
                ApplyDrapeTargets(holder, proxy);
                GuardDrapeSides(true);
                GuardSeat(true);
                if (!hasLegacyPanels) return;
            }
            bool hasL = legHipL >= 0 && legKneeL >= 0 && legHipL < proxy.Length && legKneeL < proxy.Length;
            bool hasR = legHipR >= 0 && legKneeR >= 0 && legHipR < proxy.Length && legKneeR < proxy.Length;
            if (!hasL && !hasR) return;

            Vector3 pHipL = Vector3.zero, refDirL = -torsoUp, liveDirL = -torsoUp, swDirL = Vector3.zero;
            float angL = 0f, swMagL = 0f;
            if (hasL)
            {
                pHipL = holder.InverseTransformPoint(proxy[legHipL].position);
                Vector3 pK = holder.InverseTransformPoint(proxy[legKneeL].position);
                Vector3 v = pK - pHipL;
                float vLen = v.magnitude;
                refDirL = (torsoRight * restThighDirL.x + torsoUp * restThighDirL.y + torsoFwd * restThighDirL.z).normalized;
                liveDirL = vLen > 1e-6f ? (v / vLen) : refDirL;
                angL = Mathf.Acos(Mathf.Clamp(Vector3.Dot(refDirL, liveDirL), -1f, 1f));
                Vector3 sw = liveDirL - refDirL;
                sw -= torsoUp * Vector3.Dot(sw, torsoUp);
                swMagL = sw.magnitude;
                if (swMagL > 1e-4f) swDirL = sw / swMagL;
            }

            Vector3 pHipR = Vector3.zero, refDirR = -torsoUp, liveDirR = -torsoUp, swDirR = Vector3.zero;
            float angR = 0f, swMagR = 0f;
            if (hasR)
            {
                pHipR = holder.InverseTransformPoint(proxy[legHipR].position);
                Vector3 pK = holder.InverseTransformPoint(proxy[legKneeR].position);
                Vector3 v = pK - pHipR;
                float vLen = v.magnitude;
                refDirR = (torsoRight * restThighDirR.x + torsoUp * restThighDirR.y + torsoFwd * restThighDirR.z).normalized;
                liveDirR = vLen > 1e-6f ? (v / vLen) : refDirR;
                angR = Mathf.Acos(Mathf.Clamp(Vector3.Dot(refDirR, liveDirR), -1f, 1f));
                Vector3 sw = liveDirR - refDirR;
                sw -= torsoUp * Vector3.Dot(sw, torsoUp);
                swMagR = sw.magnitude;
                if (swMagR > 1e-4f) swDirR = sw / swMagR;
            }

            // Unified zero-deadzone spherical hip-rotation follower across ALL LowerCloth (dense & sparse skirts + outer coats):
            // FromToRotation(refDir, liveDir) scales naturally to 0 deg at exact rest and rotates adjacent sparse skirt columns
            // (e.g. Skirt_R + Skirt_RF on tight pencil skirts) together around Hip_L/R with zero standing puff or chord holes!
            bool swingL = hasL && angL > 0.015f;
            bool swingR = hasR && angR > 0.015f;
            if (!swingL && !swingR) return;

            Quaternion qFullL = swingL ? Quaternion.FromToRotation(refDirL, liveDirL) : Quaternion.identity;
            Quaternion qFullR = swingR ? Quaternion.FromToRotation(refDirR, liveDirR) : Quaternion.identity;

            for (int t = 0; t < legPrePartTargets.Length; t++)
            {
                int bi = legPrePartTargets[t];
                ref var b = ref bones[bi];
                if (useDrapeFrame && b.FittedPanel) continue;

                Vector3 liveOut;
                float ox;
                if (b.RestOutwardDir.sqrMagnitude > 0.25f)
                {
                    liveOut = torsoRight * b.RestOutwardDir.x + torsoFwd * b.RestOutwardDir.z;
                    ox = b.RestOutwardDir.x;
                }
                else
                {
                    liveOut = torsoRight * (b.Side * 0.85f) + torsoFwd * (b.FrontBack * 0.85f);
                    ox = b.Side * 0.85f;
                }
                if (liveOut.sqrMagnitude < 1e-5f) continue;
                liveOut.Normalize();

                float affL = Mathf.Clamp((0.55f - ox) / 0.65f, 0.08f, 1.0f);
                float affR = Mathf.Clamp((ox + 0.55f) / 0.65f, 0.08f, 1.0f);

                // Smooth hemisphere push with lateral chord cohesion (dot=+0.45->1.0, dot=0->0.41, dot<=-0.35->0.0)
                float dirPushL = (swingL && swMagL > 1e-4f)
                    ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.35f, 0.45f, Vector3.Dot(liveOut, swDirL)))
                    : 0f;
                float dirPushR = (swingR && swMagR > 1e-4f)
                    ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.35f, 0.45f, Vector3.Dot(liveOut, swDirR)))
                    : 0f;

                float cL = dirPushL * affL;
                float cR = dirPushR * affR;
                if (cL <= 1e-3f && cR <= 1e-3f) continue;

                float lrW;
                if (b.IsDenseCloth)
                {
                    float uLr = Mathf.Clamp01(b.LengthRate / 0.32f);
                    float smLr = uLr * uLr * (3f - 2f * uLr);
                    lrW = 0.35f + 0.61f * smLr;
                }
                else
                {
                    float layerLead = b.LayerOrder > 0 ? 1.06f : 1.0f;
                    lrW = Mathf.Min(0.96f, Mathf.Lerp(0.84f, 0.96f, b.LengthRate) * layerLead);
                }

                // A broad outer panel has its own clearance. A full hip rotation
                // on top of that clearance can launch a long hem up over the waist.
                if (useDrapeFrame && b.FlaredPanel)
                {
                    float excess = SmoothRange(.074f, .218f, b.MaxLegClearance);
                    // A raised knee still needs the full authored clearance of the inner layer.
                    float lift = Mathf.Max(leftGuide.Lift, rightGuide.Lift);
                    float free = 1f - SmoothRange(.37f, .77f, lift);
                    lrW *= 1f - .41f * excess * SmoothRange(.03f, .47f, drapeSwing) * free;
                }

                // Weight dominance by both directional affinity AND actual leg swing angle so a larger stride leads cleanly.
                // Never rotate high-waisted skirt nodes ABOVE the hip joint, which would swing upper pleats backward into the abdomen!
                if (cR * angR >= cL * angL && cR > 1e-3f)
                {
                    Vector3 relHip = b.RawPoseLocation - pHipR;
                    if (Vector3.Dot(relHip, torsoUp) > 0.015f) continue;
                    Quaternion q = Quaternion.Slerp(Quaternion.identity, qFullR, Mathf.Min(0.96f, cR * lrW));
                    b.PoseLocation = pHipR + q * relHip;
                }
                else if (cL > 1e-3f)
                {
                    Vector3 relHip = b.RawPoseLocation - pHipL;
                    if (Vector3.Dot(relHip, torsoUp) > 0.015f) continue;
                    Quaternion q = Quaternion.Slerp(Quaternion.identity, qFullL, Mathf.Min(0.96f, cL * lrW));
                    b.PoseLocation = pHipL + q * relHip;
                }
            }
        }

        private Vector3 GetArmWeaponSafeDir(BoneGroup group, sbyte side)
        {
            switch (group)
            {
                case BoneGroup.BackHair:
                case BoneGroup.RearCape:
                    return (-torsoFwd * 0.90f + torsoRight * (side * 0.28f)).normalized;
                case BoneGroup.SideHair:
                    return (torsoRight * (side != 0 ? side * 0.72f : 0f) + torsoFwd * 0.69f).normalized;
                case BoneGroup.HangingSleeve:
                    return (torsoRight * (side * 0.62f) - torsoFwd * 0.78f).normalized;
                case BoneGroup.FrontMantle:
                    return (torsoRight * (side * 0.58f) + torsoFwd * 0.81f).normalized;
                case BoneGroup.LowerCloth:
                    return (torsoRight * (side * 0.55f) - torsoFwd * 0.83f).normalized;
                case BoneGroup.SmallAccessory:
                    return (torsoRight * (side * 0.65f) + torsoFwd * 0.76f).normalized;
                default:
                    return Vector3.zero;
            }
        }

        private Vector3 GetLegSafeDir(BoneGroup group, sbyte side, sbyte frontBack, Vector3 restOutwardDir, bool fitted)
        {
            if (!SecondaryPhysics.EnhancedSkirtCollision) return Vector3.zero;
            if (group == BoneGroup.RearCape || group == BoneGroup.BackHair)
                return (-torsoFwd * 0.90f + torsoRight * (side * 0.28f)).normalized;
            if (group != BoneGroup.LowerCloth) return Vector3.zero;
            if (restOutwardDir.sqrMagnitude > 0.25f)
            {
                Vector3 liveOut = fitted && useDrapeFrame
                    ? drapeRight * restOutwardDir.x + drapeForward * restOutwardDir.z
                    : torsoRight * restOutwardDir.x + torsoFwd * restOutwardDir.z;
                if (liveOut.sqrMagnitude > 1e-5f) return liveOut.normalized;
            }
            if (frontBack > 0)
                return (torsoFwd * 0.92f + torsoRight * (side * 0.34f)).normalized;
            if (frontBack < 0)
                return (-torsoFwd * 0.92f + torsoRight * (side * 0.34f)).normalized;
            if (side != 0)
                return (torsoRight * (side * 0.90f) - torsoFwd * 0.22f).normalized;
            return -torsoFwd;
        }

        private void SimulateSubstep(
            Vector3 stepMoveVec,
            Quaternion stepMoveRot,
            Vector3 gravityDir,
            bool portrait,
            bool isVmd,
            bool constraintOnly,
            bool isDead = false,
            float stepDt = FixedDt)
        {
            float dtRatio = stepDt * 60f;
            bool adaptiveStep = dtRatio > 1.05f;
            bool rotate = stepMoveRot != Quaternion.identity;
            bool limitDrape = useDrapeFrame && !constraintOnly && supports != null && supports.Length > 0;
            if (limitDrape)
                for (int i = 0; i < supports.Length; i++) previousDrape[i] = bones[supports[i].Index].Location;

            // 1. Root kinematic follow + Verlet integration + World-move follow + Pose-Space stiffness
            for (int i = 0; i < bones.Length; i++)
            {
                ref var b = ref bones[i];
                if (b.ParentIndex < 0)
                {
                    b.PrevLocation = b.Location;
                    b.Location = b.RawPoseLocation;
                    continue;
                }

                ref var par = ref bones[b.ParentIndex];
                if (constraintOnly)
                {
                    Vector3 baseLoc = par.Location + (b.PoseLocation - par.PoseLocation);
                    b.Location = Vector3.Lerp(b.Location, baseLoc, b.Stiffness * 0.55f);
                    continue;
                }

                if (UsesStrand(i))
                {
                    IntegrateHair(i, stepDt, gravityDir);
                    continue;
                }

                bool restrainHair = SecondaryPhysics.RestrainedHair && !isVmd && !isDead &&
                                    (b.Group == BoneGroup.BackHair || b.Group == BoneGroup.SideHair);
                float effDamp = isDead
                    ? Mathf.Clamp(b.Damping + 0.18f, 0.42f, 0.68f)
                    : (isVmd
                        ? Mathf.Max(0.10f, b.Damping * 0.68f)
                        : (portrait
                            ? Mathf.Min(0.58f, b.Damping + (restrainHair ? 0.18f : 0.14f))
                            : (restrainHair ? Mathf.Min(0.52f, b.Damping + 0.06f) : b.Damping)));
                bool freeFall = isDead && FreeFallingLink(in b);
                if (freeFall) effDamp = .206f;
                float effStiff = freeFall ? (b.Group == BoneGroup.LowerCloth || b.Group == BoneGroup.RearCape ? .016f : .0118f) : isDead
                    ? (b.Group == BoneGroup.BackHair || b.Group == BoneGroup.SideHair ? 0.045f : (b.IsDenseCloth ? 0.055f : 0.075f))
                    : (isVmd
                        ? Mathf.Max(0.05f, b.Stiffness * 0.55f)
                        : (restrainHair ? Mathf.Min(0.42f, b.Stiffness * 1.15f) : b.Stiffness));
                if (adaptiveStep)
                {
                    // Exact continuous-time equivalent damping/stiffness so 30fps 1-step matches 60fps 2-step amplitude!
                    effDamp = 1f - Mathf.Pow(Mathf.Clamp01(1f - effDamp), dtRatio);
                    if (!useDrapeFrame || b.Group != BoneGroup.LowerCloth)
                        effStiff = 1f - Mathf.Pow(Mathf.Clamp01(1f - effStiff), dtRatio);
                }
                float effWLoc = isDead ? 0.45f : (isVmd ? b.WorldDampLoc * 0.55f : (restrainHair ? Mathf.Min(0.88f, b.WorldDampLoc + 0.05f) : b.WorldDampLoc));
                // Tight bodycon dense cloth ignores turntable spin whip in preview (effWRot=1.0) so rotating preview NEVER clips legs!
                float effWRot = isDead
                    ? 0.45f
                    : ((b.IsDenseCloth && portrait && !isVmd)
                        ? 1.0f
                        : (isVmd ? b.WorldDampRot * 0.55f : (restrainHair ? Mathf.Min(0.82f, b.WorldDampRot + 0.05f) : b.WorldDampRot)));

                float velocityDt = adaptiveStep && useDrapeFrame && b.Group == BoneGroup.LowerCloth ? stepDt : FixedDt;
                Vector3 vel = (b.Location - b.PrevLocation) / velocityDt;
                b.PrevLocation = b.Location;
                vel *= (1f - effDamp);

                float maxVel = (restrainHair && !portrait) ? 2.4f : 5.0f;
                float vSq = vel.sqrMagnitude;
                if (vSq > maxVel * maxVel) vel *= (maxVel / Mathf.Sqrt(vSq));

                // When dead, apply real downward world gravity so hair/skirts/coats settle naturally onto the floor!
                // When alive, dense sculpted bodycon skirts use zero collapse gravity so the hip curve never sags into thighs.
                float gMag = freeFall ? 8.9f : isDead
                    ? (b.Group == BoneGroup.BackHair || b.Group == BoneGroup.SideHair ? 3.2f : 2.6f)
                    : (b.IsDenseCloth ? (isVmd ? 0.22f : 0.0f) : GetGravityMagnitude(b.Group, isVmd));
                vel += gravityDir * (gMag * stepDt);

                b.Location += vel * stepDt;

                Vector3 translate = useDrapeFrame && b.FittedPanel && !constraintOnly ? drapeImpulse : stepMoveVec;
                if (translate.sqrMagnitude > 1e-10f)
                {
                    Vector3 moveShift = translate * (1f - effWLoc);
                    if (useDrapeFrame && b.FittedPanel)
                    {
                        float cap = .004f + .006f * b.LengthRate;
                        moveShift = Vector3.ClampMagnitude(moveShift * .65f, cap);
                    }
                    if (restrainHair && !portrait)
                    {
                        const float maxHairStepShift = 0.0095f;
                        float capShift = maxHairStepShift * Mathf.Max(1f, dtRatio);
                        float sMag = moveShift.magnitude;
                        if (sMag > 1e-6f)
                            moveShift *= (capShift * (float)Math.Tanh(sMag / capShift)) / sMag;
                    }
                    b.Location += moveShift;
                }
                if (rotate)
                    b.Location += (stepMoveRot * b.PrevLocation - b.PrevLocation) * (1f - effWRot);

                b.Location += (b.SafePoseLocation - b.Location) * effStiff;
            }

            // 2. Pre-Collision XPBD Sheet Constraints (1 soft pass)
            SolveXpbdConstraints();

            // 3. Two Coupled PBD Passes: Collision + Midpoint Dummies + Cone Limit + Exact Bone Length + Sheet Cohesion + Layer Order
            Array.Clear(hadContact, 0, hadContact.Length);
            bool hostNearlyStill = stepMoveVec.sqrMagnitude < 4.0e-6f;
            for (int iter = 0; iter < 2; iter++)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    ref var b = ref bones[i];
                    if (b.ParentIndex < 0) continue;
                    // FinishHair owns the second collision and length pass for these
                    // chains, after the sheet solve and the temporal swing limit.
                    if (iter == 1 && UsesStrand(i)) continue;
                    ref var par = ref bones[b.ParentIndex];

                    Vector3 safeArmDir = directions[i].Arm;
                    Vector3 safeLegDir = directions[i].Leg;
                    bool enhancedLower = SecondaryPhysics.EnhancedSkirtCollision && b.Group == BoneGroup.LowerCloth;
                    bool shaped = useDrapeFrame && enhancedLower && b.FittedPanel && b.RestOutwardDir.z > .42f;
                    float effRadius = (enhancedLower && !b.IsDenseCloth && b.BoneLength > 0.11f)
                        ? Mathf.Lerp(b.Radius, Mathf.Max(b.Radius, 0.017f), b.LengthRate)
                        : b.Radius;
                    Vector3 beforeCol = b.Location;
                    uint iterMask = isDead ? (b.ColliderMask | LayerFloor) : b.ColliderMask;
                    if (UsesStrand(i)) iterMask &= ~LayerBackPlane;
                    ResolvePointCollisions(ref b.Location, b.PrevLocation, effRadius, iterMask, safeArmDir, safeLegDir,
                        b.MaxLegClearance, b.MaxTorsoClearance, b.LayerShellBias, b.MaxFaceClearance, b.MaxAbdomenClearance, shaped, b.SeamRelief, b.SeamSlack);

                    // Inter-bone Segment Collision Dummies (KawaiiPhysics BoneSubdivisionCollisionOnly) on pass 0
                    if (iter == 0 && b.BoneLength > 0.045f)
                    {
                        float midMaxLeg = b.MaxLegClearance > 0f && par.MaxLegClearance > 0f
                            ? 0.5f * (b.MaxLegClearance + par.MaxLegClearance)
                            : b.MaxLegClearance;
                        float midMaxTorso = b.MaxTorsoClearance > 0f && par.MaxTorsoClearance > 0f
                            ? 0.5f * (b.MaxTorsoClearance + par.MaxTorsoClearance)
                            : b.MaxTorsoClearance;
                        float midMaxAbd = b.MaxAbdomenClearance > 0f && par.MaxAbdomenClearance > 0f
                            ? 0.5f * (b.MaxAbdomenClearance + par.MaxAbdomenClearance)
                            : b.MaxAbdomenClearance;
                        float midMaxFace = b.MidMaxFaceClearance > 0f ? b.MidMaxFaceClearance : b.MaxFaceClearance;

                        if (enhancedLower && (b.IsDenseCloth || b.BoneLength > 0.11f))
                        {
                            int sampleCount = b.IsDenseCloth ? 2 : 3;
                            for (int si = 0; si < sampleCount; si++)
                            {
                                float frac = sampleCount == 2 ? (si == 0 ? 0.35f : 0.70f) : (si == 0 ? 0.28f : (si == 1 ? 0.52f : 0.76f));
                                float sLegCap = b.MaxLegClearance > 0f && par.MaxLegClearance > 0f
                                    ? Mathf.Lerp(par.MaxLegClearance, b.MaxLegClearance, frac)
                                    : b.MaxLegClearance;
                                float sAbdCap = b.MaxAbdomenClearance > 0f && par.MaxAbdomenClearance > 0f
                                    ? Mathf.Lerp(par.MaxAbdomenClearance, b.MaxAbdomenClearance, frac)
                                    : b.MaxAbdomenClearance;
                                Vector3 sample = Vector3.Lerp(par.Location, b.Location, frac);
                                Vector3 sampleCol = sample;
                                ResolvePointCollisions(ref sampleCol, sample, effRadius * 0.92f, b.ColliderMask, safeArmDir, safeLegDir,
                                    sLegCap, midMaxTorso, b.LayerShellBias, midMaxFace, sAbdCap, shaped, b.SeamRelief, b.SeamSlack);
                                Vector3 sPush = sampleCol - sample;
                                if (sPush.sqrMagnitude > 1e-10f)
                                {
                                    b.Location += sPush * frac;
                                    if (par.ParentIndex >= 0)
                                    {
                                        par.Location += sPush * (1f - frac);
                                        hadContact[b.ParentIndex] = true;
                                    }
                                    hadContact[i] = true;
                                }
                            }
                        }
                        else
                        {
                            Vector3 mid = 0.5f * (par.Location + b.Location);
                            Vector3 midCol = mid;
                            ResolvePointCollisions(ref midCol, mid, effRadius * 0.88f, b.ColliderMask, safeArmDir, safeLegDir,
                                midMaxLeg, midMaxTorso, b.LayerShellBias, midMaxFace, midMaxAbd, shaped, b.SeamRelief, b.SeamSlack);
                            Vector3 midPush = midCol - mid;
                            if (midPush.sqrMagnitude > 1e-10f)
                            {
                                b.Location += midPush * 0.72f;
                                if (par.ParentIndex >= 0)
                                {
                                    par.Location += midPush * 0.28f;
                                    hadContact[b.ParentIndex] = true;
                                }
                            }
                        }
                    }

                    if ((b.Location - beforeCol).sqrMagnitude > 1e-10f)
                        hadContact[i] = true;

                    // Cone Angle Limit relative to collision-safe SafePoseLocation direction (pass 0)
                    if (UsesStrand(i))
                    {
                        b.Location = par.Location + CapLink(b.Location - par.Location,
                            b.SafePoseLocation - par.SafePoseLocation, b.BoneLength, strands[i].SafeCone);
                        continue;
                    }
                    if (iter == 0)
                    {
                        bool restrainHair = SecondaryPhysics.RestrainedHair && !isVmd && !isDead &&
                                            (b.Group == BoneGroup.BackHair || b.Group == BoneGroup.SideHair);
                        float limDeg = isDead
                            ? (FreeFallingLink(in b) ? 81f : Mathf.Min(95f, b.LimitAngle + 35f))
                            : (isVmd
                                ? (b.IsDenseCloth ? Mathf.Min(92f, b.LimitAngle + 24f) : (enhancedLower ? Mathf.Min(88f, b.LimitAngle + 22f) : Mathf.Min(82f, b.LimitAngle + 14f)))
                                : (restrainHair ? b.LimitAngle * 0.84f : (b.IsDenseCloth ? b.LimitAngle : (enhancedLower ? Mathf.Min(60f, b.LimitAngle + 6f) : b.LimitAngle))));
                        if (limDeg > 0.5f)
                        {
                            Vector3 boneVec = b.Location - par.Location;
                            Vector3 poseVec = b.SafePoseLocation - par.SafePoseLocation;
                            float bLen = boneVec.magnitude;
                            float pLen = poseVec.magnitude;
                            if (bLen > 1e-5f && pLen > 1e-5f)
                            {
                                Vector3 boneDir = boneVec / bLen;
                                Vector3 poseDir = poseVec / pLen;
                                float ang = Vector3.Angle(poseDir, boneDir);
                                if (ang > limDeg)
                                {
                                    Vector3 axis = Vector3.Cross(poseDir, boneDir);
                                    if (axis.sqrMagnitude < 1e-8f) axis = torsoRight;
                                    Quaternion q = Quaternion.AngleAxis(limDeg - ang, axis.normalized);
                                    b.Location = par.Location + (q * boneDir) * bLen;
                                }
                                else
                                {
                                    // Pass 0 has no final collision/plane work. Without a cone correction
                                    // the exact subtraction, length and quotient above are still current.
                                    float targetLen = (b.IsDenseCloth && hadContact[i] && bLen > b.BoneLength)
                                        ? Mathf.Min(bLen, b.BoneLength * 1.14f)
                                        : b.BoneLength;
                                    b.Location = par.Location + boneDir * targetLen;
                                    continue;
                                }
                            }
                        }
                    }

                    // Bone-length restoration (allow gentle bias-cut silk give ONLY when a dense cloth node is actively pushed by a leg!)
                    Vector3 dir = b.Location - par.Location;
                    float curLen = dir.magnitude;
                    if (curLen > 1e-5f)
                    {
                        float targetLen = (b.IsDenseCloth && hadContact[i] && curLen > b.BoneLength)
                            ? Mathf.Min(curLen, b.BoneLength * 1.14f)
                            : b.BoneLength;
                        b.Location = par.Location + (dir / curLen) * targetLen;
                    }
                    else
                        b.Location = par.Location + (b.RawPoseLocation - par.RawPoseLocation);

                    // Final Hard Collision Guarantee on pass 1 for dense cloth (prevents bone-length restoration from pulling a node back inside a leg!)
                    if (iter == 1 && b.IsDenseCloth && iterMask != 0u)
                    {
                        Vector3 preFinal = b.Location;
                        ResolvePointCollisions(ref b.Location, b.PrevLocation, effRadius, iterMask, safeArmDir, safeLegDir,
                            b.MaxLegClearance, b.MaxTorsoClearance, b.LayerShellBias, 0f, b.MaxAbdomenClearance, shaped, b.SeamRelief, b.SeamSlack);
                        if (b.BoneLength > 0.045f)
                        {
                            for (int si = 0; si < 2; si++)
                            {
                                float frac = si == 0 ? 0.35f : 0.70f;
                                float sAbdCap = b.MaxAbdomenClearance > 0f && par.MaxAbdomenClearance > 0f
                                    ? Mathf.Lerp(par.MaxAbdomenClearance, b.MaxAbdomenClearance, frac)
                                    : b.MaxAbdomenClearance;
                                Vector3 sample = Vector3.Lerp(par.Location, b.Location, frac);
                                Vector3 sampleCol = sample;
                                ResolvePointCollisions(ref sampleCol, sample, effRadius * 0.92f, iterMask, safeArmDir, safeLegDir,
                                    b.MaxLegClearance, b.MaxTorsoClearance, b.LayerShellBias, 0f, sAbdCap, shaped, b.SeamRelief, b.SeamSlack);
                                Vector3 sPush = sampleCol - sample;
                                if (sPush.sqrMagnitude > 1e-10f)
                                {
                                    // Push ONLY current node (never kick already-solved parent row backward on pass 1!)
                                    b.Location += sPush * frac;
                                }
                            }
                        }
                        if ((b.Location - preFinal).sqrMagnitude > 1e-10f)
                        {
                            hadContact[i] = true;
                            // Re-clamp max stretch cleanly so 1-substep vs 2-substep frames at ~33fps NEVER hop/oscillate!
                            Vector3 dFin = b.Location - par.Location;
                            float lFin = dFin.magnitude;
                            float maxFin = b.BoneLength * 1.12f;
                            if (lFin > maxFin && lFin > 1e-5f)
                                b.Location = par.Location + (dFin / lFin) * maxFin;
                        }
                    }

                    // Final Planar Overtake Guard on pass 1 (exact KawaiiPhysics L1186-1200)
                    if (iter == 1 && (iterMask & (LayerBackPlane | LayerFloor)) != 0u)
                    {
                        Vector3 prePlane = b.Location;
                        ResolvePointCollisions(ref b.Location, b.PrevLocation, b.Radius, iterMask & (LayerBackPlane | LayerFloor), Vector3.zero, Vector3.zero,
                            0f, 0f, 0f);
                        if ((b.Location - prePlane).sqrMagnitude > 1e-10f)
                        {
                            hadContact[i] = true;
                            Vector3 d2 = b.Location - par.Location;
                            float l2 = d2.magnitude;
                            if (l2 > 1e-5f) b.Location = par.Location + (d2 / l2) * b.BoneLength;
                        }
                    }
                }

                // Soft XPBD sheet pass between collision pass 0 and final pass 1
                if (iter == 0)
                    SolveXpbdConstraints();

                // Concentric outer-coat vs inner-skirt layer separation pass
                if (garmentLayerPairs.Length > 0)
                    EnforceGarmentLayerOrder();
            }

            if (useDrapeFrame && hasBend) GuardBend();
            if (useDrapeFrame)
            {
                GuardDrapeSides(false);
                GuardSeat(false);
                SupportPanelEdges();
                LimitPanelStretch();
                if (limitDrape) LimitContactVelocity(stepDt);
            }

            BeginStrandStep(stepDt);
            // 4. Exact Post-Constraint PBD Contact Friction & Universal Micro-Jitter Sleep:
            //    Applied AFTER bone-length restoration so contact damping can NEVER inject reverse velocity or bounce!
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i].ParentIndex < 0) continue;
                if (UsesStrand(i))
                {
                    FinishHair(i, stepDt, constraintOnly);
                    continue;
                }
                if (isDead && restingFriction > 0f && FreeFallingLink(in bones[i]))
                {
                    // Gradual static friction only after the ragdoll anchors stop.
                    // An impact, roll, drag or changed root releases it immediately.
                    ref var tip = ref bones[i];
                    tip.Location = Vector3.LerpUnclamped(tip.Location, tip.PrevLocation, restingFriction);
                    tip.PrevLocation = Vector3.LerpUnclamped(tip.PrevLocation, tip.Location, restingFriction);
                }
                if (hadContact[i])
                    bones[i].PrevLocation = Vector3.Lerp(bones[i].PrevLocation, bones[i].Location, SecondaryPhysics.AntiJitterAccessories ? 0.96f : 0.88f);
                if (SecondaryPhysics.AntiJitterAccessories && !isVmd &&
                    (portrait || isDead || bones[i].IsDenseCloth ||
                     bones[i].Group == BoneGroup.SmallAccessory || bones[i].Group == BoneGroup.FrontMantle ||
                     (hadContact[i] && hostNearlyStill)))
                {
                    Vector3 d = bones[i].Location - bones[i].PrevLocation;
                    float threshSq = (bones[i].IsDenseCloth || bones[i].Group == BoneGroup.SmallAccessory || isDead)
                        ? 1.6e-7f   // 0.40mm sleep deadband (eliminates tight-skirt & resting-corpse micro-hop!)
                        : 9.0e-8f;  // 0.30mm sleep deadband
                    if (d.sqrMagnitude < threshSq)
                        bones[i].PrevLocation = bones[i].Location;
                }
            }
        }

        private void EnforceGarmentLayerOrder()
        {
            for (int i = 0; i < garmentLayerPairs.Length; i++)
            {
                ref var pair = ref garmentLayerPairs[i];
                ref var inner = ref bones[pair.InnerIndex];
                ref var outer = ref bones[pair.OuterIndex];
                Vector3 rawOut = outer.RestOutwardDir.sqrMagnitude > 0.25f ? outer.RestOutwardDir : inner.RestOutwardDir;
                Vector3 outDir = torsoRight * rawOut.x + torsoFwd * rawOut.z;
                if (outDir.sqrMagnitude < 1e-5f) continue;
                outDir.Normalize();

                Vector3 diff = outer.Location - inner.Location;
                float dy = Mathf.Abs(Vector3.Dot(diff, torsoUp));
                if (dy > 0.16f) continue;
                float radGap = Vector3.Dot(diff, outDir);
                Vector3 tang = diff - outDir * radGap - torsoUp * Vector3.Dot(diff, torsoUp);
                if (tang.sqrMagnitude > 0.0256f) continue; // >16cm apart laterally -> slit/panels parted independently

                if (radGap < pair.MinRadialGap)
                {
                    // Strictly monotonic acyclic order (Body -> Inner Skirt -> Outer Coat):
                    // ONLY push the outer layer outward, NEVER push the inner skirt back inward into LayerLegs
                    // (eliminates the 60Hz Leg <-> Skirt <-> Coat ping-pong jitter loop on Cheyanne & all layered coats!).
                    Vector3 push = outDir * (pair.MinRadialGap - radGap);
                    if (outer.ParentIndex >= 0)
                    {
                        outer.Location += push;
                        ref var op = ref bones[outer.ParentIndex];
                        Vector3 od = outer.Location - op.Location;
                        float ol = od.magnitude;
                        if (ol > 1e-5f) outer.Location = op.Location + (od / ol) * outer.BoneLength;
                        hadContact[pair.OuterIndex] = true;
                    }
                }
            }
        }

        private static float GetGravityMagnitude(BoneGroup group, bool isVmd)
        {
            if (isVmd)
            {
                switch (group)
                {
                    case BoneGroup.BackHair: return 1.80f;
                    case BoneGroup.SideHair: return 1.35f;
                    case BoneGroup.RearCape: return 1.50f;
                    case BoneGroup.HangingSleeve: return 1.40f;
                    case BoneGroup.FrontMantle: return 1.00f;
                    case BoneGroup.SmallAccessory: return 0.45f;
                    default: return 1.60f;
                }
            }
            bool restrainHair = SecondaryPhysics.RestrainedHair;
            switch (group)
            {
                case BoneGroup.BackHair: return restrainHair ? 0.30f : 0.35f;
                case BoneGroup.SideHair: return restrainHair ? 0.22f : 0.25f;
                case BoneGroup.RearCape: return 0.30f;
                case BoneGroup.HangingSleeve: return 0.35f;
                case BoneGroup.FrontMantle: return 0.20f;
                case BoneGroup.SmallAccessory: return 0.14f;
                default: return 0.35f;
            }
        }

        internal bool EnemyCloth;
        private float restingTime, restingFriction;

        private void TrackRestingContacts(float dt, bool dead, bool reset, Vector3 holderChange)
        {
            if (!EnemyCloth) return;
            bool moving = !dead || reset || holderChange.sqrMagnitude > 4e-6f;
            for (int i = 0; !moving && i < bones.Length; i++)
            {
                ref var link = ref bones[i];
                if (link.ParentIndex < 0 && (link.Location - link.RawPoseLocation).sqrMagnitude > 4e-6f)
                    moving = true;
            }
            restingTime = moving ? 0f : Mathf.Min(2f, restingTime + dt);
            restingFriction = .998f * SmoothRange(.37f, 1.62f, restingTime);
        }

        // Long free tips must be able to drop after the wearer falls. Short locks and
        // rigid ornaments keep their tighter limits near the face or mounting point.
        private bool FreeFallingLink(in ModifyBone b)
        {
            return EnemyCloth && !b.IsDenseCloth && b.BoneLength > .064f &&
                (b.Group == BoneGroup.BackHair || b.Group == BoneGroup.SideHair ||
                 b.Group == BoneGroup.RearCape || b.Group == BoneGroup.LowerCloth ||
                 (b.Group == BoneGroup.SmallAccessory && b.BoneLength > .108f));
        }

        private void SolveXpbdConstraints()
        {
            if (constraints.Length == 0) return;
            const float invDt2 = 1f / (FixedDt * FixedDt);

            bool enemy = EnemyCloth;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < constraints.Length; i++)
                {
                    ref var c = ref constraints[i];
                    // Lambda is local to this edge. Carry it across the second sweep only.
                    if (pass == 0) c.Lambda = 0f;
                    ref var a = ref bones[c.IndexA];
                    ref var b = ref bones[c.IndexB];
                    bool pinA = a.ParentIndex < 0;
                    bool pinB = b.ParentIndex < 0;
                    if (pinA && pinB) continue;

                    Vector3 delta = b.Location;
                    delta.x -= a.Location.x;
                    delta.y -= a.Location.y;
                    delta.z -= a.Location.z;
                    float dist = delta.magnitude;
                    if (dist < 1e-5f) continue;

                    float err = dist - c.RestLength;
                    // The old hard 3% switch injects the whole stretch into a slack seam
                    // on the crossing frame, making neighbouring sparse chains chase one another.
                    if (enemy && a.Group == BoneGroup.LowerCloth && b.Group == BoneGroup.LowerCloth)
                    {
                        if (Math.Abs(err) < 0.000002f) continue;
                    }
                    else if (Math.Abs(err) < c.RestLength * 0.03f) continue;

                    float alpha = c.Compliance * invDt2;
                    float wSum = (pinA ? 0f : 1f) + (pinB ? 0f : 1f);
                    float dLambda = (err - alpha * c.Lambda) / (wSum + alpha);
                    c.Lambda += dLambda;
                    Vector3 corr = delta / dist;
                    corr.x *= dLambda;
                    corr.y *= dLambda;
                    corr.z *= dLambda;

                    if (!pinA)
                    {
                        a.Location.x += corr.x;
                        a.Location.y += corr.y;
                        a.Location.z += corr.z;
                    }
                    if (!pinB)
                    {
                        b.Location.x -= corr.x;
                        b.Location.y -= corr.y;
                        b.Location.z -= corr.z;
                    }
                }
            }
        }

        private Vector3 BiasPushDirToSafeSide(Vector3 rawDir, Vector3 safeArmDir, Vector3 safeLegDir, uint layerBit)
        {
            Vector3 safeDir = Vector3.zero;
            bool isLeg = false;
            if ((layerBit & ArmWeaponMask) != 0u && safeArmDir.sqrMagnitude >= 0.5f)
                safeDir = safeArmDir;
            else if ((layerBit & LayerLegs) != 0u && safeLegDir.sqrMagnitude >= 0.5f)
            {
                safeDir = safeLegDir;
                isLeg = true;
            }
            else if ((layerBit & (LayerChestFront | LayerAbdomenFront)) != 0u)
                safeDir = torsoFwd;
            else
                return rawDir;

            float align = Vector3.Dot(rawDir, safeDir);
            // On raised thighs, rawDir legitimately points UP (+Y, dot ~ 0 with horizontal safeLegDir):
            // ONLY steer when the node has actually passed past the femur centerline to the wrong interior side (align < -0.15)!
            float thresh = isLeg ? -0.15f : 0.30f;
            if (align >= thresh) return rawDir;
            float t = Mathf.Clamp01((thresh - align) / (1f + thresh));
            Vector3 steered = rawDir + safeDir * (t * (isLeg ? 1.65f : 1.55f));
            return steered.sqrMagnitude > 1e-6f ? steered.normalized : safeDir;
        }

        private float ComputeEffectiveLimit(
            float colliderRadius,
            float boneRadius,
            uint layerBit,
            float maxLegClearance,
            float maxTorsoClearance,
            float layerShellBias,
            float maxFaceClearance = 0f,
            float maxAbdomenClearance = 0f,
            bool shaped = false,
            float seamRelief = 0f, float seamSlack = 0f)
        {
            if ((layerBit & LayerLegs) != 0u)
            {
                float rawLim = colliderRadius + boneRadius + layerShellBias;
                if (maxLegClearance <= 0.005f) return rawLim;
                if (shaped)
                {
                    // The shell was measured on the garment. At rest it already includes the air gap.
                    float near = Mathf.Min(colliderRadius + 0.0025f, maxLegClearance + 0.001f);
                    return Mathf.Lerp(near, rawLim, drapeSwing);
                }
                float restCap = maxLegClearance + layerShellBias;
                // Act only on extra swing clearance. Retain the garment's rest cap,
                // the measured fabric margin and every other collision layer.
                float opening = liveMaxLegSwing;
                float separation = opening >= .999f ? rawLim : Mathf.Lerp(Mathf.Min(rawLim, restCap), rawLim, opening);
                if (seamRelief > 0f && useDrapeFrame)
                    separation -= Mathf.Max(0f, separation - restCap - seamSlack) * seamRelief;
                return separation;
            }
            if ((layerBit & LayerAbdomenFront) != 0u)
            {
                float standLim = maxAbdomenClearance > 0.005f
                    ? Mathf.Min(colliderRadius + boneRadius, maxAbdomenClearance)
                    : (colliderRadius + boneRadius);
                if (shaped) return Mathf.Lerp(standLim, colliderRadius + 0.003f, liveSpineBendFactor);
                float bendLim = colliderRadius + boneRadius + layerShellBias + 0.006f;
                return Mathf.Lerp(standLim, Mathf.Max(standLim, bendLim), liveSpineBendFactor);
            }
            if ((layerBit & LayerTorso) != 0u)
            {
                float rawLim = colliderRadius + boneRadius;
                return maxTorsoClearance > 0.005f ? Mathf.Min(rawLim, maxTorsoClearance) : rawLim;
            }
            if ((layerBit & LayerFaceCheek) != 0u)
            {
                float rawLim = colliderRadius + boneRadius;
                return maxFaceClearance > 0.005f ? Mathf.Min(rawLim, maxFaceClearance) : rawLim;
            }
            return colliderRadius + boneRadius;
        }

        // These are component-wise only. Leave normalization, division and distance
        // evaluation on the original vector operators, with their original rounding.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static Vector3 CollisionDelta(Vector3 a, Vector3 b)
        {
            a.x -= b.x;
            a.y -= b.y;
            a.z -= b.z;
            return a;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static Vector3 CollisionPoint(Vector3 origin, Vector3 offset, float scale)
        {
            offset.x *= scale;
            offset.y *= scale;
            offset.z *= scale;
            origin.x += offset.x;
            origin.y += offset.y;
            origin.z += offset.z;
            return origin;
        }

        private static void ApplyPushWithAntiSandwichDamper(
            ref Vector3 loc,
            Vector3 candidate,
            ref Vector3 netPushDir,
            ref bool hasPriorPush)
        {
            Vector3 stepPush = CollisionDelta(candidate, loc);
            float stepMag = stepPush.magnitude;
            if (stepMag <= 1e-6f) return;

            Vector3 applied = stepPush;
            if (hasPriorPush)
            {
                float opp = Vector3.Dot(stepPush / stepMag, netPushDir);
                if (opp < -0.25f)
                {
                    float dampOpp = Mathf.Lerp(0.65f, 0.25f, Mathf.Clamp01((-opp - 0.25f) / 0.75f));
                    candidate = CollisionPoint(loc, stepPush, dampOpp);
                    applied = CollisionDelta(candidate, loc);
                }
            }

            if (applied.sqrMagnitude > 1e-10f)
            {
                Vector3 appDir = applied.normalized;
                Vector3 combined = hasPriorPush ? (netPushDir + appDir) : appDir;
                if (combined.sqrMagnitude > 1e-6f)
                {
                    netPushDir = combined.normalized;
                    hasPriorPush = true;
                }
            }
            loc = candidate;
        }

        private void ResolvePointCollisions(
            ref Vector3 loc,
            Vector3 prevLoc,
            float boneRadius,
            uint mask,
            Vector3 safeArmDir,
            Vector3 safeLegDir,
            float maxLegClearance,
            float maxTorsoClearance,
            float layerShellBias,
            float maxFaceClearance = 0f,
            float maxAbdomenClearance = 0f,
            bool shaped = false,
            float seamRelief = 0f, float seamSlack = 0f)
        {
            if (mask == 0u) return;

            Vector3 netPushDir = Vector3.zero;
            bool hasPriorPush = false;
            // The largest pad in ComputeEffectiveLimit is the abdomen shell
            // plus 6 mm. Keep 1 mm of slack for projection roundoff, and
            // retain the original path for larger radii and diagnostic masks.
            float inset = MaxBoneRadiusPad - .007f - (boneRadius + Mathf.Max(0f, layerShellBias));
            bool bounded = boneRadius >= 0f && layerShellBias >= -MaxBoneRadiusPad && inset >= 0f;

            // 1. Spherical Limits (zero-copy ref array + combined layer mask + Y-AABB coarse pruning)
            uint sphereLayers = mask & sphereLayerMask;
            if (sphereLayers != 0u)
            {
                int start = sphereLayers == LayerLegs ? sphereBounds.FirstLeg : 0;
                int end = (sphereLayers & LayerLegs) == 0u ? sphereBounds.EndOther : fastSphereCount;
                for (int i = start; i < end; i++)
                {
                    ref var s = ref fastSpheres[i];
                    if ((s.LayerBit & mask) == 0u || loc.y < s.MinY || loc.y > s.MaxY) continue;
                    float lim = ComputeEffectiveLimit(s.Radius, boneRadius, s.LayerBit, maxLegClearance, maxTorsoClearance, layerShellBias, maxFaceClearance, maxAbdomenClearance, shaped, seamRelief, seamSlack);
                    if (lim <= 0f) continue;
                    Vector3 d = CollisionDelta(loc, s.Center);
                    float sq = d.sqrMagnitude;
                    if (sq >= lim * lim) continue;
                    float dist = Mathf.Sqrt(sq);
                    Vector3 pushDir = dist > 1e-5f ? (d / dist) :
                        ((s.LayerBit & LayerLegs) != 0u && safeLegDir.sqrMagnitude > 0.5f)
                        ? safeLegDir
                        : (safeArmDir.sqrMagnitude > 0.5f ? safeArmDir : -torsoFwd);
                    pushDir = BiasPushDirToSafeSide(pushDir, safeArmDir, safeLegDir, s.LayerBit);
                    ApplyPushWithAntiSandwichDamper(ref loc, CollisionPoint(s.Center, pushDir, lim), ref netPushDir, ref hasPriorPush);
                }
            }

            // 2. Capsule Limits (zero-copy ref array + precomputed AB/InvAbSq + Y-AABB coarse pruning)
            uint capsuleLayers = mask & capsuleLayerMask;
            if (capsuleLayers != 0u)
            {
                int start = capsuleLayers == LayerLegs ? capsuleBounds.FirstLeg : 0;
                int end = (capsuleLayers & LayerLegs) == 0u ? capsuleBounds.EndOther : fastCapsuleCount;
                for (int i = start; i < end; i++)
                {
                    ref var c = ref fastCapsules[i];
                    if ((c.LayerBit & mask) == 0u || loc.y < c.MinY || loc.y > c.MaxY) continue;
                    if (bounded && (loc.x < c.MinX + inset || loc.x > c.MaxX - inset ||
                                    loc.z < c.MinZ + inset || loc.z > c.MaxZ - inset)) continue;
                    float t = c.InvAbSq > 0f ? Mathf.Clamp01(Vector3.Dot(CollisionDelta(loc, c.Start), c.AB) * c.InvAbSq) : 0f;
                    Vector3 closest = CollisionPoint(c.Start, c.AB, t);
                    Vector3 d = CollisionDelta(loc, closest);
                    float lim = ComputeEffectiveLimit(c.Radius, boneRadius, c.LayerBit, maxLegClearance, maxTorsoClearance, layerShellBias, maxFaceClearance, maxAbdomenClearance, shaped, seamRelief, seamSlack);
                    if (lim <= 0f) continue;
                    float sq = d.sqrMagnitude;
                    if (sq >= lim * lim) continue;
                    float dist = Mathf.Sqrt(sq);
                    Vector3 pushDir = dist > 1e-5f ? (d / dist) :
                        ((c.LayerBit & LayerLegs) != 0u && safeLegDir.sqrMagnitude > 0.5f) ? safeLegDir : c.FallbackDir;
                    pushDir = BiasPushDirToSafeSide(pushDir, safeArmDir, safeLegDir, c.LayerBit);
                    ApplyPushWithAntiSandwichDamper(ref loc, CollisionPoint(closest, pushDir, lim), ref netPushDir, ref hasPriorPush);
                }
            }

            // 3. Tapered Capsule Limits (zero-copy ref array + precomputed AB/InvAbSq + Y-AABB coarse pruning)
            uint taperedLayers = mask & taperedLayerMask;
            if (taperedLayers != 0u)
            {
                int start = taperedLayers == LayerLegs ? taperedBounds.FirstLeg : 0;
                int end = (taperedLayers & LayerLegs) == 0u ? taperedBounds.EndOther : fastTaperedCount;
                for (int i = start; i < end; i++)
                {
                    ref var c = ref fastTapered[i];
                    if ((c.LayerBit & mask) == 0u || loc.y < c.MinY || loc.y > c.MaxY) continue;
                    if (bounded && (loc.x < c.MinX + inset || loc.x > c.MaxX - inset ||
                                    loc.z < c.MinZ + inset || loc.z > c.MaxZ - inset)) continue;
                    float t = c.InvAbSq > 0f ? Mathf.Clamp01(Vector3.Dot(CollisionDelta(loc, c.Start), c.AB) * c.InvAbSq) : 0f;
                    Vector3 closest = CollisionPoint(c.Start, c.AB, t);
                    float rad = Mathf.Max(0f, c.Radius0 + (c.Radius1 - c.Radius0) * t);
                    float lim = ComputeEffectiveLimit(rad, boneRadius, c.LayerBit, maxLegClearance, maxTorsoClearance, layerShellBias, maxFaceClearance, maxAbdomenClearance, shaped, seamRelief, seamSlack);
                    if (lim <= 0f) continue;
                    Vector3 d = CollisionDelta(loc, closest);
                    float sq = d.sqrMagnitude;
                    if (sq >= lim * lim) continue;
                    float dist = Mathf.Sqrt(sq);
                    Vector3 pushDir = dist > 1e-5f ? (d / dist) :
                        ((c.LayerBit & LayerLegs) != 0u && safeLegDir.sqrMagnitude > 0.5f) ? safeLegDir : c.FallbackDir;
                    pushDir = BiasPushDirToSafeSide(pushDir, safeArmDir, safeLegDir, c.LayerBit);
                    ApplyPushWithAntiSandwichDamper(ref loc, CollisionPoint(closest, pushDir, lim), ref netPushDir, ref hasPriorPush);
                }
            }

            // 4. The overtake branch also required signedDist < boneRadius.
            if ((mask & planeLayerMask) != 0u)
            {
                for (int i = 0; i < fastPlaneCount; i++)
                {
                    ref var p = ref fastPlanes[i];
                    if ((p.LayerBit & mask) == 0u) continue;
                    float signedDist = Vector3.Dot(CollisionDelta(loc, p.Point), p.Normal);
                    if (signedDist < boneRadius)
                        loc = CollisionPoint(loc, p.Normal, boneRadius - signedDist);
                }
            }
        }

        private void CapturePrevPlanes()
        {
            for (int i = 0; i < Planes.Count; i++)
            {
                var p = Planes[i];
                p.PrevPoint = p.Point;
                p.PrevNormal = p.Normal;
                p.HasPrev = p.Enabled;
                Planes[i] = p;
            }
        }

        private void WriteBackToTransforms(Transform holder, Transform[] proxy,bool reduced=false)
        {
            Quaternion holderRot = holder.rotation;

            // P2-1: Exact KawaiiPhysics ApplySimulateResult in strict top-down DFS order using single-call
            // SetLocalPositionAndRotation for chain children (eliminates O(depth^2) Unity world-matrix cascades!)
            int count = reduced ? passive.Length : bones.Length;
            for (int k = 0; k < count; k++)
            {
                int i = reduced ? passive[k].Index : k;
                ref var b = ref bones[i];
                Quaternion targetRotInHolder = b.PoseRotation;
                bool hasChildRot = false;
                if (b.FirstChildIndex >= 0)
                {
                    ref var ch = ref bones[b.FirstChildIndex];
                    Vector3 poseVec = ch.RawPoseLocation - b.RawPoseLocation;
                    Vector3 simVec = ch.Location - b.Location;
                    if (poseVec.sqrMagnitude > 1e-8f && simVec.sqrMagnitude > 1e-8f)
                    {
                        Quaternion swing = Quaternion.FromToRotation(poseVec.normalized, simVec.normalized);
                        targetRotInHolder = (swing * b.PoseRotation).normalized;
                        hasChildRot = true;
                    }
                }
                simRotInHolder[i] = targetRotInHolder;

                if (b.IsDummy || b.ProxyIndex < 0) continue;
                Transform bt = proxy[b.ProxyIndex];

                if (b.ParentIndex >= 0)
                {
                    ref var par = ref bones[b.ParentIndex];
                    bool hasParentProxy = !par.IsDummy && par.ProxyIndex >= 0;
                    Transform parent = hasParentProxy ? bt.parent : null;
                    if (hasParentProxy && Gfl2Ref.Same(parent, proxy[par.ProxyIndex]) &&
                        (parent.localScale - Vector3.one).sqrMagnitude < 1e-6f)
                    {
                        Quaternion invParRot = Quaternion.Inverse(simRotInHolder[b.ParentIndex]);
                        Vector3 localPos = invParRot * (b.Location - par.Location);
                        if (hasChildRot)
                            bt.SetLocalPositionAndRotation(localPos, (invParRot * targetRotInHolder).normalized);
                        else
                            bt.localPosition = localPos;
                        continue;
                    }

                    Vector3 worldPos = holder.TransformPoint(b.Location);
                    if (hasChildRot)
                        bt.SetPositionAndRotation(worldPos, (holderRot * targetRotInHolder).normalized);
                    else
                        bt.position = worldPos;
                }
                else if (hasChildRot)
                {
                    bt.rotation = (holderRot * targetRotInHolder).normalized;
                }
            }
        }
    }
}
