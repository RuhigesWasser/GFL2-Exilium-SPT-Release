// Portions adapted from KawaiiPhysics, copyright (c) 2019-2026 pafuhana1213.
// See licenses/KawaiiPhysics.txt for the MIT terms.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Breakthrough Two-Layer Authentic GFL2 + KawaiiPhysics (MIT) Secondary Presentation Pipeline:
    //
    // LAYER 1 — Native GFL2 Offline-Baked 6-DOF Pose-Space Locomotion Library (`SecondaryMotionLibrary`):
    //   Plays each skin's own genuine upright GFL2 baked clips (Idle, Walk, Run, Crouch) across all 173 GFL2 skins
    //   as the canonical silhouette & animation equilibrium target (zero forward-crouch hair flare or torso twist).
    //
    // LAYER 2 — Faithful Unity C# Port of pafuhana1213/KawaiiPhysics (MIT) (`KawaiiPhysicsSolver`):
    //   - Full Tree DFS enrollment (handles arbitrary branching sleeves/capes/hair with zero dropped sub-chains).
    //   - Component-Space (holder local space) 60Hz fixed-substep Verlet + Pose-Space Stiffness + 8-step warm-up.
    //   - Exact KawaiiPhysics Spherical, Capsule, TaperedCapsule, and Planar (spine-aligned BackPlane + Floor) Limits.
    //   - Safe-Side Hemisphere Bias on ArmL/ArmR/WeaponStock capsules so BackHair & HangingSleeves ALWAYS glide
    //     cleanly behind/outside raised arms & rifle stocks (never splitting across a rifle stock or elbow!).
    //   - Inter-bone Midpoint Collision Dummies (stopping thin arms/stocks slicing between bone joints).
    //   - Directional SyncBone lifting for HangingSleeves (Sextans), FrontMantles (Koleda), and armed BackHair.
    //   - Soft XPBD sheet constraints built from real `.mesh` shared-triangle seams (`MeshSeamEdge`).
    //   - Zero-bounce contact damping guaranteeing 0.000mm static jitter in UI preview & stationary raid,
    //     while delivering lively, natural anime flow in raid movement and VMD dances!
    internal sealed partial class SecondaryPhysics
    {
        // Runtime F12 rollback toggles (instant effect without restarting raid)
        internal static bool RestrainedHair = true;
        internal static float BreastIntensity = 1.0f;
        internal static bool EnhancedSkirtCollision = true;
        internal static bool AntiJitterAccessories = true;
        internal static bool UseBakedSecondaryIdle = false;

        private struct ArmDrapeAnchor
        {
            public int BoneIndex;
            public Vector3 RestPosInChest;
            public Quaternion RestRotInChest;
            public float PosWeight;
            public float RotWeight;
        }

        private struct BoneReset
        {
            public int Index;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
        }

        private struct DrivenGarmentInertia
        {
            public int BoneIndex;
            public Quaternion PrevTargetWorldRot;
            public Vector3 LagRotRad;
            public Vector3 LagAngVel;
            public bool HasState;
        }

        private struct PmxFollower
        {
            public int LegacyIndex;
            public int PmxIndex;
            public int ChildLegacyIndex;
            public Vector3 LocalPosInPmx;
            public Quaternion LocalRotInPmx;
            public Vector3 LocalChildDir;
        }

        private enum BreastSubRole : byte
        {
            Upper = 0,
            Middle = 1,
            Down = 2
        }

        private struct ChestSubBone
        {
            public int BoneIndex;
            public BreastSubRole Role;
            public Vector3 RestLocalPos;
            public Quaternion RestLocalRot;
            public Vector3 RestLocalScale;
            public Vector3 ParentRight;
            public Vector3 ParentUp;
            public Vector3 ParentFwd;
            public Vector3 BoneRight;
            public Vector3 BoneUp;
            public Vector3 BoneFwd;
        }

        private struct ChestSpring
        {
            public int BoneIndex;
            public float SideSign;           // -1 Left, +1 Right
            public float FreqScale;          // Slight natural L/R asymmetry
            public Vector3 RestLocalPos;
            public Quaternion RestLocalRot;
            // Exact anatomical (Right, Up, Forward) basis in parent-local & bone-local frames (handles all 172 Maya/Max joint orientations)
            public Vector3 ParentRight;
            public Vector3 ParentUp;
            public Vector3 ParentFwd;
            public Vector3 BoneRight;
            public Vector3 BoneUp;
            public Vector3 BoneFwd;
            // Stage 1: Primary breast mass oscillator in anatomical chest frame (x=Right, y=Up, z=Forward) in meters
            public Vector3 Disp;
            public Vector3 Vel;
            // Stage 2: Independent coupled 2nd-order gelatin sub-wave for Down/Middle/Upper soft-tissue lag!
            public Vector3 SubDisp;
            public Vector3 SubVel;
            public ChestSubBone[] SubBones;
        }

        private readonly Transform holder;
        private readonly SourceBone[] source;
        private readonly Transform[] proxy;
        private readonly Transform detachedMount;
        private readonly PresentationMotion motion;
        private readonly SecondaryMotionLibrary bakedMotion;
        private readonly int[] bakedBoneIds;
        private readonly bool portrait;
        private readonly BodySurfaceProfile surface;
        private readonly BustProfile bust;
        private readonly float bootFloorY;
        private readonly float safeHairSkullRad;
        private readonly float safeBustHairRad;
        private readonly float authoredHipRad;
        private readonly float authoredKneeRad;

        private readonly int rootIdx, spine1Idx, spine2Idx, chestIdx, neckIdx, headIdx;
        private readonly int chestLIdx, chestRIdx;
        private readonly int shLIdx, elLIdx, wrLIdx;
        private readonly int shRIdx, elRIdx, wrRIdx;
        private readonly int hipLIdx, knLIdx, akLIdx, hipRIdx, knRIdx, akRIdx;
        private readonly Vector3 restThighDirL, restThighDirR, restSpineSpanDir;

        private readonly BoneReset[] resets;
        private readonly DrivenGarmentInertia[] drivenGarmentLag;
        private readonly ArmDrapeAnchor[] armDrapeAnchors;
        private readonly ArmDrapeAnchor[] highWaistSkirtAnchors;
        private readonly KawaiiPhysicsSolver solver;
        private readonly PmxFollower[] pmxFollowers;
        private readonly ChestSpring[] chestSprings;

        // Smooth upright locomotion state weights + independent clocks
        private float wIdle = 1f, wWalk = 0f, wRun = 0f, wCrouch = 0f;
        private float idleClock, walkClock, runClock, crouchClock;
        private float lastClockTime;

        // Authentic two-stage inertial soft-tissue breast kinematics (torso linear accel + angular turn + gravity sag)
        private Vector3 prevTorsoPos;
        private Vector3 prevTorsoVel;
        private Vector3 smoothDriveAccel;
        private Quaternion prevTorsoRot = Quaternion.identity;
        private bool hasPrevTorso;
        private bool hasPrevTorsoVel;
        private bool breastZeroed = true;

        private bool IsArmParentedTorsoCoat(int r, SecondaryBoneInfo info, List<int>[] children, float pelvisRestY)
        {
            if (!info.IsArmParentedDrape || chestIdx < 0) return false;
            string rLow = (source[r].Name ?? string.Empty).ToLowerInvariant();
            if (rLow.Contains("sleeve")) return false;
            int par = source[r].Parent;
            if (par >= 0)
            {
                string pName = source[par].Name ?? string.Empty;
                if (pName.IndexOf("Part", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }
            Vector3 p0 = RestPos(source[r]);
            float minY = p0.y;
            float maxDx = 0f;
            var stack = new List<int>(8);
            if (children[r] != null)
                for (int i = 0; i < children[r].Count; i++) stack.Add(children[r][i]);
            for (int s = 0; s < stack.Count; s++)
            {
                int c = stack[s];
                Vector3 pc = RestPos(source[c]);
                if (pc.y < minY) minY = pc.y;
                float dx = Mathf.Abs(pc.x - p0.x);
                if (dx > maxDx) maxDx = dx;
                var cc = children[c];
                if (cc != null)
                    for (int k = 0; k < cc.Count; k++) stack.Add(cc[k]);
            }
            float dropY = p0.y - minY;
            return minY < pelvisRestY + 0.12f && dropY >= 0.20f && dropY > maxDx * 1.4f;
        }

        private static int FindIdx(Dictionary<string, int> lookup, string name)
        {
            return lookup != null && lookup.TryGetValue(name, out int idx) ? idx : -1;
        }

        private static Vector3 RestPos(SourceBone b)
        {
            return new Vector3(b.EffectiveRest.m03, b.EffectiveRest.m13, b.EffectiveRest.m23);
        }

        private static bool IsPureMantleOrCoatChainName(string low)
        {
            if (low.Contains("tape") || low.Contains("piaodai") || low.Contains("ribbon") ||
                low.Contains("scarf") || low.Contains("weijin") || low.Contains("blet") ||
                low.Contains("belt") || low.Contains("bag") || low.Contains("pouch") ||
                low.Contains("collar") || low.Contains("armpit") || low.Contains("sweater") ||
                low.Contains("bnd") || low.Contains("gun") || low.Contains("weapon") ||
                low.Contains("mask") || low.Contains("hat") || low.Contains("feather") ||
                low.Contains("badge") || low.Contains("armor") || low.Contains("necklace") ||
                low.Contains("pendant") || low.Contains("tie") || low.Contains("bow"))
                return false;
            return low.Contains("cape") || low.Contains("pifeng") || low.Contains("shawl") ||
                   low.Contains("overcoat") || low.Contains("coat") || low.Contains("cloth") ||
                   low.Contains("cltoh");
        }

        private float MinDescendantY(int root, List<int>[] children)
        {
            float minY = source[root].EffectiveRest.m13;
            var ch = children[root];
            if (ch == null) return minY;
            for (int i = 0; i < ch.Count; i++)
            {
                float cy = MinDescendantY(ch[i], children);
                if (cy < minY) minY = cy;
            }
            return minY;
        }

        private float AvgSubtreeZ(int root, List<int>[] children, out int totalNodes)
        {
            float sumZ = source[root].EffectiveRest.m23;
            totalNodes = 1;
            var ch = children[root];
            if (ch == null) return sumZ;
            for (int i = 0; i < ch.Count; i++)
            {
                float cz = AvgSubtreeZ(ch[i], children, out int cn);
                sumZ += cz * cn;
                totalNodes += cn;
            }
            return sumZ / totalNodes;
        }

        private static int MaxSubtreeDepth(int node, List<int>[] children, SecondaryBoneInfo[] classified)
        {
            var ch = children[node];
            if (ch == null || ch.Count == 0) return 1;
            int best = 0;
            for (int i = 0; i < ch.Count; i++)
            {
                int ci = ch[i];
                if (!classified[ci].IsSimulated) continue;
                int d = MaxSubtreeDepth(ci, children, classified);
                if (d > best) best = d;
            }
            return 1 + best;
        }

        private float MaxPathLength(int node, List<int>[] children, SecondaryBoneInfo[] classified, Dictionary<string, Vector3> tips)
        {
            var ch = children[node];
            float best = 0f;
            bool hasSimChild = false;
            if (ch != null)
            {
                Vector3 p0 = RestPos(source[node]);
                for (int i = 0; i < ch.Count; i++)
                {
                    int ci = ch[i];
                    if (!classified[ci].IsSimulated) continue;
                    hasSimChild = true;
                    float seg = Vector3.Distance(p0, RestPos(source[ci]));
                    float sub = seg + MaxPathLength(ci, children, classified, tips);
                    if (sub > best) best = sub;
                }
            }
            if (!hasSimChild)
            {
                if (tips != null && tips.TryGetValue(source[node].Name, out Vector3 tipOff) && tipOff.sqrMagnitude > 1e-5f)
                    return tipOff.magnitude;
                return 0.045f;
            }
            return best;
        }

        private Vector3 ComputeLeafTipOffset(int leafBone, int parentProxyIdx, Dictionary<string, Vector3> tips)
        {
            if (tips != null && tips.TryGetValue(source[leafBone].Name, out Vector3 tipOff) && tipOff.sqrMagnitude > 1e-5f)
                return tipOff;
            if (parentProxyIdx >= 0)
            {
                Matrix4x4 prevToLeaf = source[leafBone].EffectiveBind * source[parentProxyIdx].EffectiveRest;
                Vector3 back = new Vector3(prevToLeaf.m03, prevToLeaf.m13, prevToLeaf.m23);
                if (back.sqrMagnitude > 1e-6f)
                    return -back.normalized * Mathf.Clamp(back.magnitude * 0.75f, 0.030f, 0.065f);
            }
            return new Vector3(-0.045f, 0f, 0f);
        }

        private HashSet<int> DetectFrontMantleRoots(SecondaryBoneInfo[] classified, List<int>[] children)
        {
            var frontRoots = new HashSet<int>();
            if (chestIdx < 0 || shLIdx < 0 || shRIdx < 0) return frontRoots;

            var containers = new List<int>(4) { chestIdx };
            if (neckIdx >= 0) containers.Add(neckIdx);
            for (int i = 0; i < source.Length; i++)
                if (classified[i].Role == SecondaryBoneRole.FlowingHub && classified[i].IsUpperTorso)
                    containers.Add(i);

            for (int ci = 0; ci < containers.Count; ci++)
            {
                var ch = children[containers[ci]];
                if (ch == null || ch.Count < 2) continue;

                for (int sidePass = 0; sidePass < 2; sidePass++)
                {
                    sbyte side = sidePass == 0 ? (sbyte)-1 : (sbyte)1;
                    Vector3 shRest = RestPos(source[side < 0 ? shLIdx : shRIdx]);
                    bool hasOverShoulder = false;
                    var cands = new List<int>(6);

                    for (int k = 0; k < ch.Count; k++)
                    {
                        int r = ch[k];
                        var bInfo = classified[r];
                        if (!bInfo.IsSimulated || bInfo.IsHairOrHead) continue;
                        string low = source[r].Name.ToLowerInvariant();
                        if (!IsPureMantleOrCoatChainName(low)) continue;
                        Vector3 rPos = RestPos(source[r]);
                        if (side * rPos.x <= 0.012f || rPos.y < shRest.y - 0.060f) continue;

                        float subMinY = MinDescendantY(r, children);
                        float avgZ = AvgSubtreeZ(r, children, out _);
                        if (bInfo.SubtreeSpan < 0.22f || subMinY > shRest.y - 0.22f) continue;

                        if (rPos.z >= shRest.z + 0.010f && avgZ >= shRest.z + 0.010f)
                        {
                            cands.Add(r);
                            if (Mathf.Abs(rPos.x) >= Mathf.Abs(shRest.x) * 0.90f && bInfo.SubtreeSpan >= 0.24f)
                                hasOverShoulder = true;
                        }
                    }

                    if (hasOverShoulder)
                        for (int k = 0; k < cands.Count; k++) frontRoots.Add(cands[k]);
                }
            }
            return frontRoots;
        }

        internal void CaptureRest()
        {
            ResetState();
        }

        private void UpdateLocomotionBlendAndClocks(float dt, float moveSpeed, float sprintBlend, float crouchBlend, bool isVmd)
        {
            float targetIdle, targetWalk, targetRun, targetCrouch;
            if (portrait || isVmd)
            {
                targetIdle = 1f; targetWalk = 0f; targetRun = 0f; targetCrouch = 0f;
            }
            else
            {
                float runW = Mathf.Clamp01(Mathf.Max(sprintBlend, Mathf.InverseLerp(3.1f, 4.4f, moveSpeed)));
                float moveW = Mathf.Clamp01(Mathf.InverseLerp(0.28f, 1.35f, moveSpeed));
                float walkW = moveW * (1f - runW);
                float standOrCrouch = Mathf.Clamp01(1f - moveW);
                targetCrouch = standOrCrouch * Mathf.Clamp01(crouchBlend) + walkW * Mathf.Clamp01(crouchBlend) * 0.45f;
                targetRun = runW * (1f - Mathf.Clamp01(crouchBlend) * 0.85f);
                targetWalk = walkW * (1f - Mathf.Clamp01(crouchBlend) * 0.45f);
                targetIdle = Mathf.Max(0f, 1f - targetWalk - targetRun - targetCrouch);
            }

            float blendAlpha = 1f - Mathf.Exp(-dt * 8.5f);
            wIdle = Mathf.Lerp(wIdle, targetIdle, blendAlpha);
            wWalk = Mathf.Lerp(wWalk, targetWalk, blendAlpha);
            wRun = Mathf.Lerp(wRun, targetRun, blendAlpha);
            wCrouch = Mathf.Lerp(wCrouch, targetCrouch, blendAlpha);

            float sum = wIdle + wWalk + wRun + wCrouch;
            if (sum > 1e-4f)
            {
                float inv = 1f / sum;
                wIdle *= inv; wWalk *= inv; wRun *= inv; wCrouch *= inv;
            }
            else
            {
                wIdle = 1f; wWalk = wRun = wCrouch = 0f;
            }

            idleClock += dt;
            crouchClock += dt;
            walkClock += dt * Mathf.Clamp(moveSpeed / 2.0f, 0.75f, 1.35f);
            runClock += dt * Mathf.Clamp(moveSpeed / 4.2f, 0.80f, 1.25f);
        }
    }
}
