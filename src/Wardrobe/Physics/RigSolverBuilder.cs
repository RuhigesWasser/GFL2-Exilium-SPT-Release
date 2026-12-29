using System;
using System.Collections.Generic;
using UnityEngine;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class SecondaryPhysics
    {

        internal SecondaryPhysics(
            Transform holderTransform,
            SourceBone[] sourceBones,
            Transform[] proxyBones,
            Dictionary<string, int> lookup,
            Transform detachedMountRoot,
            PresentationMotion presentationMotion,
            SecondaryMotionLibrary bakedSecondaryMotion,
            string modelName,
            bool isPortrait,
            BodySurfaceProfile bodySurface,
            MeshSeamEdge[] meshSeams = null,
            float measuredChestClearance = 0.18f,
            float measuredTorsoHalfWidth = 0.125f,
            float measuredBootFloorY = 0.0887f,
            BustProfile? measuredBust = null,
            bool[] weightedSourceBones = null,
            JointDeformation jointDeformation = null,
            AppearancePack enemyPack = null)
        {
            holder = holderTransform;
            source = sourceBones;
            proxy = proxyBones;
            detachedMount = detachedMountRoot;
            motion = presentationMotion;
            bakedMotion = bakedSecondaryMotion;
            portrait = isPortrait;
            surface = bodySurface;
            bust = measuredBust ?? BustProfile.Default;
            bootFloorY = Mathf.Clamp(measuredBootFloorY, -0.02f, 0.26f);

            rootIdx = FindIdx(lookup, "Root_M");
            spine1Idx = FindIdx(lookup, "Spine1_M");
            spine2Idx = FindIdx(lookup, "Spine2_M");
            chestIdx = FindIdx(lookup, "Chest_M");
            neckIdx = FindIdx(lookup, "Neck_M");
            headIdx = FindIdx(lookup, "Head_M");
            chestLIdx = FindIdx(lookup, "Chest_L");
            chestRIdx = FindIdx(lookup, "Chest_R");

            shLIdx = FindIdx(lookup, "Shoulder_L");
            elLIdx = FindIdx(lookup, "Elbow_L");
            wrLIdx = FindIdx(lookup, "Wrist_L");
            shRIdx = FindIdx(lookup, "Shoulder_R");
            elRIdx = FindIdx(lookup, "Elbow_R");
            wrRIdx = FindIdx(lookup, "Wrist_R");

            hipLIdx = FindIdx(lookup, "Hip_L");
            knLIdx = FindIdx(lookup, "Knee_L");
            akLIdx = FindIdx(lookup, "Ankle_L");
            hipRIdx = FindIdx(lookup, "Hip_R");
            knRIdx = FindIdx(lookup, "Knee_R");
            akRIdx = FindIdx(lookup, "Ankle_R");
            restThighDirL = (hipLIdx >= 0 && knLIdx >= 0) ? SafeNormalize(RestPos(source[knLIdx]) - RestPos(source[hipLIdx]), Vector3.down) : Vector3.down;
            restThighDirR = (hipRIdx >= 0 && knRIdx >= 0) ? SafeNormalize(RestPos(source[knRIdx]) - RestPos(source[hipRIdx]), Vector3.down) : Vector3.down;
            restSpineSpanDir = (rootIdx >= 0 && chestIdx >= 0) ? SafeNormalize(RestPos(source[chestIdx]) - RestPos(source[rootIdx]), Vector3.up) : Vector3.up;

            if (bakedMotion != null)
                bakedBoneIds = bakedMotion.BindToSkeleton(lookup);

            var authored = Gfl2PhysicsCatalog.Find(modelName);
            if (authored?.Colliders != null)
            {
                for (int ci = 0; ci < authored.Colliders.Length; ci++)
                {
                    var col = authored.Colliders[ci];
                    if (col.Shape != 1 || col.Radius <= 0.01f) continue;
                    if (col.BoneName == "Hip_L" || col.BoneName == "Hip_R")
                        authoredHipRad = Mathf.Max(authoredHipRad, col.Radius);
                    else if (col.BoneName == "Knee_L" || col.BoneName == "Knee_R")
                        authoredKneeRad = Mathf.Max(authoredKneeRad, col.Radius);
                }
            }
            var classified = motion?.ClassifiedBones ?? SecondaryRigClassifier.Classify(source, authored);
            int n = source.Length;
            var lagList = new List<DrivenGarmentInertia>(8);
            if (jointDeformation != null)
            {
                classified = (SecondaryBoneInfo[])classified.Clone();
                for (int i = 0; i < n; i++)
                {
                    if (!jointDeformation.IsDrivenCorrective(i)) continue;
                    var c = classified[i];
                    c.Role = SecondaryBoneRole.HoldRest;
                    c.IsSimulated = false;
                    c.IsArmParentedDrape = false;
                    c.IsDistalArmDrape = false;
                    classified[i] = c;

                    string bName = source[i].Name;
                    if (!string.IsNullOrEmpty(bName) &&
                        (bName.StartsWith("Cloth_", StringComparison.Ordinal) || bName.StartsWith("Bag_R", StringComparison.Ordinal)))
                    {
                        lagList.Add(new DrivenGarmentInertia { BoneIndex = i });
                    }
                }
            }
            if (enemyPack != null)
            {
                if (jointDeformation == null) classified = (SecondaryBoneInfo[])classified.Clone();
                ConfigureEnemyCloth(enemyPack, classified);
            }
            drivenGarmentLag = lagList.Count > 0 ? lagList.ToArray() : Array.Empty<DrivenGarmentInertia>();

            // Build secondary child adjacency (excluding detached back-mount weapon)
            var children = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                if (source[i].Driver >= 0 || source[i].Parent < 0 || source[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f)
                    continue;
                if (detachedMount != null && (proxy[i] == detachedMount || proxy[i].IsChildOf(detachedMount)))
                    continue;
                int p = source[i].Parent;
                if (children[p] == null) children[p] = new List<int>(2);
                children[p].Add(i);
            }

            // Collect clean sculpted Rest resets so no secondary bone ever drifts
            var resetList = new List<BoneReset>(128);
            for (int i = 0; i < n; i++)
            {
                if (source[i].Driver >= 0 || source[i].Parent < 0) continue;
                if (detachedMount != null && (proxy[i] == detachedMount || proxy[i].IsChildOf(detachedMount)))
                    continue;
                var role = classified[i].Role;
                if (role == SecondaryBoneRole.DrivenOrInvalid ||
                    role == SecondaryBoneRole.HoldRest ||
                    role == SecondaryBoneRole.LimbBridgeSec ||
                    (jointDeformation != null && jointDeformation.IsDrivenCorrective(i)))
                    continue;
                int p = source[i].Parent;
                Matrix4x4 loc = source[p].EffectiveBind * source[i].EffectiveRest;
                resetList.Add(new BoneReset
                {
                    Index = i,
                    LocalPos = new Vector3(loc.m03, loc.m13, loc.m23),
                    LocalRot = loc.rotation.normalized
                });
            }
            resets = resetList.ToArray();

            float ctorPelvisY = rootIdx >= 0 ? source[rootIdx].EffectiveRest.m13 : 1.05f;
            var drapeAnchors = new List<ArmDrapeAnchor>(12);
            if (chestIdx >= 0)
            {
                Matrix4x4 chestBind = source[chestIdx].EffectiveBind;
                for (int r = 0; r < n; r++)
                {
                    var info = classified[r];
                    if (!info.IsSimulated || info.ChainRootIndex != r) continue;
                    if (detachedMount != null && (proxy[r] == detachedMount || proxy[r].IsChildOf(detachedMount)))
                        continue;
                    if (!IsArmParentedTorsoCoat(r, info, children, ctorPelvisY))
                        continue;
                    Matrix4x4 inChest = chestBind * source[r].EffectiveRest;
                    drapeAnchors.Add(new ArmDrapeAnchor
                    {
                        BoneIndex = r,
                        RestPosInChest = new Vector3(inChest.m03, inChest.m13, inChest.m23),
                        RestRotInChest = inChest.rotation.normalized,
                        PosWeight = 0.82f,
                        RotWeight = 0.88f
                    });
                }
            }
            armDrapeAnchors = drapeAnchors.ToArray();

            var waistSkirtAnchors = new List<ArmDrapeAnchor>(24);
            if (chestIdx >= 0 && spine2Idx >= 0)
            {
                float sp2Y = RestPos(source[spine2Idx]).y;
                float chY = RestPos(source[chestIdx]).y;
                float midY = 0.5f * (sp2Y + chY) + 0.012f;
                Matrix4x4 spine2Bind = source[spine2Idx].EffectiveBind;
                for (int r = 0; r < n; r++)
                {
                    if (source[r].Parent != chestIdx) continue;
                    string rNm = source[r].Name ?? string.Empty;
                    if (!rNm.StartsWith("PhysRig_Pmx", StringComparison.Ordinal) ||
                        rNm.StartsWith("PhysRig_PmxHair_", StringComparison.Ordinal))
                        continue;
                    string rLow = rNm.ToLowerInvariant();
                    if (rLow.Contains("suit") || rLow.Contains("coat") || rLow.Contains("jacket") ||
                        rLow.Contains("cape") || rLow.Contains("cloak") || rLow.Contains("apron") ||
                        rLow.Contains("outer") || rLow.Contains("outskirt") || rLow.Contains("over"))
                        continue;
                    if (RestPos(source[r]).y > midY) continue;
                    Matrix4x4 inSp2 = spine2Bind * source[r].EffectiveRest;
                    waistSkirtAnchors.Add(new ArmDrapeAnchor
                    {
                        BoneIndex = r,
                        RestPosInChest = new Vector3(inSp2.m03, inSp2.m13, inSp2.m23),
                        RestRotInChest = inSp2.rotation.normalized,
                        PosWeight = 1.0f,
                        RotWeight = 1.0f
                    });
                }
            }
            highWaistSkirtAnchors = waistSkirtAnchors.ToArray();

            var frontRoots = DetectFrontMantleRoots(classified, children);
            solver = BuildKawaiiPhysicsSolver(classified, children, frontRoots, authored, meshSeams, weightedSourceBones, out safeHairSkullRad, out safeBustHairRad, out pmxFollowers);
            if (solver != null) solver.EnemyCloth = enemyPack != null;
            chestSprings = BuildChestSprings();

            lastClockTime = portrait ? Time.unscaledTime : Time.time;
        }

        private KawaiiPhysicsSolver BuildKawaiiPhysicsSolver(
            SecondaryBoneInfo[] classified,
            List<int>[] children,
            HashSet<int> frontRoots,
            Gfl2PhysicsCatalog.ModelPhysics authored,
            MeshSeamEdge[] meshSeams,
            bool[] weightedSourceBones,
            out float measuredSafeSkullRad,
            out float measuredSafeBustRad,
            out PmxFollower[] builtFollowers)
        {
            var modifyBones = new List<KawaiiPhysicsSolver.ModifyBone>(256);
            var proxyToModify = new Dictionary<int, int>(256);
            var clothGrids = new Dictionary<string, Dictionary<int, int>>(4); // groupKey -> ((col << 8) | row -> modIdx)
            var syncTargetsSleeveL = new List<KawaiiPhysicsSolver.SyncTarget>(24);
            var syncTargetsSleeveR = new List<KawaiiPhysicsSolver.SyncTarget>(24);
            var syncTargetsFrontL = new List<KawaiiPhysicsSolver.SyncTarget>(24);
            var syncTargetsFrontR = new List<KawaiiPhysicsSolver.SyncTarget>(24);
            var syncTargetsBackHairR = new List<KawaiiPhysicsSolver.SyncTarget>(32);
            var lowerClothPrePartTargets = new List<int>(128);
            var hairSkullClearances = new List<float>(48);
            var hairBustClearances = new List<float>(32);

            var tips = authored?.LeafTips;
            int n = source.Length;
            Vector3 headRestPos = headIdx >= 0 ? RestPos(source[headIdx]) : new Vector3(0f, 1.50f, -0.045f);
            float headRestY = headRestPos.y;
            float headRestZ = headRestPos.z;
            Vector3 skullRestCenter = headRestPos + new Vector3(0f, 0.055f, 0f);
            float chestRestZ = chestIdx >= 0 ? source[chestIdx].Rest.m23 : -0.012f;
            Vector3 bustCenterL = chestLIdx >= 0 ? RestPos(source[chestLIdx]) + new Vector3(0f, -0.010f, 0.052f) : Vector3.zero;
            Vector3 bustCenterR = chestRIdx >= 0 ? RestPos(source[chestRIdx]) + new Vector3(0f, -0.010f, 0.052f) : Vector3.zero;
            float pelvisRestX = rootIdx >= 0 ? source[rootIdx].EffectiveRest.m03 : 0f;
            float pelvisRestY = rootIdx >= 0 ? source[rootIdx].EffectiveRest.m13 : 1.05f;
            float pelvisRestZ = rootIdx >= 0
                ? source[rootIdx].EffectiveRest.m23
                : ((hipLIdx >= 0 && hipRIdx >= 0) ? 0.5f * (source[hipLIdx].EffectiveRest.m23 + source[hipRIdx].EffectiveRest.m23) : 0f);

            // Precompute sculpted rest-pose anatomical segment points so no collider can ever inflate
            // tight skirts, dresses, blazers, or belts outward past their authored GFL2 silhouette at standing rest!
            Vector3 restRoot = rootIdx >= 0 ? RestPos(source[rootIdx]) : new Vector3(0f, pelvisRestY, pelvisRestZ);
            Vector3 restNeck = neckIdx >= 0 ? RestPos(source[neckIdx]) : restRoot + new Vector3(0f, 0.52f, -0.04f);
            float gluteDepthRest = Mathf.Clamp(surface.GluteBackExtent, 0.088f, 0.160f);
            Vector3 restTorsoA = restRoot + new Vector3(0f, 0.02f, 0f);
            Vector3 restTorsoB = restNeck - new Vector3(0f, 0.03f, 0f);
            Vector3 restGluteCtr = restRoot + new Vector3(0f, -0.048f, -gluteDepthRest * 0.34f);

            bool hasRestLegL = hipLIdx >= 0 && knLIdx >= 0 && akLIdx >= 0;
            bool hasRestLegR = hipRIdx >= 0 && knRIdx >= 0 && akRIdx >= 0;
            Vector3 restHipL = hasRestLegL ? RestPos(source[hipLIdx]) : Vector3.zero;
            Vector3 restKnL = hasRestLegL ? RestPos(source[knLIdx]) : Vector3.zero;
            Vector3 restAkL = hasRestLegL ? RestPos(source[akLIdx]) : Vector3.zero;
            Vector3 restButtL = hasRestLegL ? RestPos(source[hipLIdx]) + new Vector3(-0.012f, -0.044f, -0.052f) : Vector3.zero;
            Vector3 restKnSphL = hasRestLegL ? RestPos(source[knLIdx]) + new Vector3(0f, 0f, 0.008f) : Vector3.zero;

            Vector3 restHipR = hasRestLegR ? RestPos(source[hipRIdx]) : Vector3.zero;
            Vector3 restKnR = hasRestLegR ? RestPos(source[knRIdx]) : Vector3.zero;
            Vector3 restAkR = hasRestLegR ? RestPos(source[akRIdx]) : Vector3.zero;
            Vector3 restButtR = hasRestLegR ? RestPos(source[hipRIdx]) + new Vector3(0.012f, -0.044f, -0.052f) : Vector3.zero;
            Vector3 restKnSphR = hasRestLegR ? RestPos(source[knRIdx]) + new Vector3(0f, 0f, 0.008f) : Vector3.zero;

            float chestRestY = chestIdx >= 0 ? RestPos(source[chestIdx]).y : (pelvisRestY + 0.24f);
            int abdEndIdx = spine2Idx >= 0 ? spine2Idx : (spine1Idx >= 0 ? spine1Idx : chestIdx);
            Vector3 restAbdEnd = abdEndIdx >= 0 ? RestPos(source[abdEndIdx]) : (restRoot + new Vector3(0f, 0.15f, 0f));
            float hipRestMaxY = (hasRestLegL && hasRestLegR)
                ? Mathf.Max(restHipL.y, restHipR.y)
                : (hasRestLegL ? restHipL.y : (hasRestLegR ? restHipR.y : (pelvisRestY - 0.02f)));

            Vector3 abdStartC = restRoot + new Vector3(0f, -0.025f, 0.018f);
            Vector3 abdEndC = restAbdEnd + new Vector3(0f, 0.035f, 0.014f);
            Vector3 abdStartL = restRoot + new Vector3(-0.038f, -0.025f, 0.008f);
            Vector3 abdEndL = restAbdEnd + new Vector3(-0.028f, 0.025f, 0.008f);
            Vector3 abdStartR = restRoot + new Vector3(0.038f, -0.025f, 0.008f);
            Vector3 abdEndR = restAbdEnd + new Vector3(0.028f, 0.025f, 0.008f);

            static float DistPointTaperedGap(Vector3 p, Vector3 a, Vector3 b, float r0, float r1)
            {
                Vector3 ab = b - a;
                float sq = ab.sqrMagnitude;
                float t = sq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / sq) : 0f;
                return Vector3.Distance(p, a + ab * t) - Mathf.Lerp(r0, r1, t);
            }

            float MeasureRestAbdomenClearance(Vector3 p)
            {
                if (rootIdx < 0 || abdEndIdx < 0) return 0f;
                // Compute minimum standing limit (colliderRadius + gap) across the 3 anterior abdomen capsules:
                // storing min(dist) - 0.001f guarantees 0.000mm push at exact standing rest!
                float dC = DistPointSeg(p, abdStartC, abdEndC);
                float dL = DistPointSeg(p, abdStartL, abdEndL);
                float dR = DistPointSeg(p, abdStartR, abdEndR);
                // Match each capsule's local rest distance with zero static push:
                // since ComputeEffectiveLimit checks each capsule individually against maxAbdomenClearance,
                // using min(d - rad) + rad_ref or simply min(dC, dL, dR) - 0.001f ensures ALL 3 capsules stay <= rest distance!
                float gMin = Mathf.Min(
                    DistPointTaperedGap(p, abdStartC, abdEndC, 0.058f, 0.048f),
                    Mathf.Min(
                        DistPointTaperedGap(p, abdStartL, abdEndL, 0.068f, 0.052f),
                        DistPointTaperedGap(p, abdStartR, abdEndR, 0.068f, 0.052f)));
                // Safe ceiling: max(0.032f, 0.068f + gMin - 0.001f) ensures even the widest 0.068m capsule never pushes at 0 deg rest!
                return Mathf.Max(0.032f, Mathf.Min(Mathf.Min(dC, Mathf.Min(dL, dR)), 0.068f + gMin) - 0.001f);
            }
            static float DistPointSeg(Vector3 p, Vector3 a, Vector3 b)
            {
                Vector3 ab = b - a;
                float sq = ab.sqrMagnitude;
                float t = sq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / sq) : 0f;
                return Vector3.Distance(p, a + ab * t);
            }

            float MeasureRestLegClearance(Vector3 p)
            {
                float best = float.PositiveInfinity;
                if (hasRestLegL)
                {
                    best = Mathf.Min(best, DistPointSeg(p, restHipL, restKnL));
                    best = Mathf.Min(best, DistPointSeg(p, restKnL, restAkL));
                    best = Mathf.Min(best, Vector3.Distance(p, restButtL));
                    best = Mathf.Min(best, Vector3.Distance(p, restKnSphL));
                }
                if (hasRestLegR)
                {
                    best = Mathf.Min(best, DistPointSeg(p, restHipR, restKnR));
                    best = Mathf.Min(best, DistPointSeg(p, restKnR, restAkR));
                    best = Mathf.Min(best, Vector3.Distance(p, restButtR));
                    best = Mathf.Min(best, Vector3.Distance(p, restKnSphR));
                }
                return float.IsInfinity(best) ? 0f : Mathf.Max(0.018f, best);
            }

            float MeasureRestTorsoClearance(Vector3 p)
            {
                if (rootIdx < 0) return 0f;
                float dSeg = DistPointSeg(p, restTorsoA, restTorsoB);
                float dGlute = Vector3.Distance(p, restGluteCtr);
                return Mathf.Max(0.030f, Mathf.Min(dSeg, dGlute) - 0.002f);
            }

            Vector3 restFaceTop = headRestPos + new Vector3(0f, 0.006f, 0.026f);
            Vector3 restFaceJaw = headRestPos + new Vector3(0f, -0.042f, 0.036f);
            float MeasureRestFaceClearance(Vector3 p)
            {
                if (headIdx < 0) return 0f;
                return Mathf.Max(0.018f, DistPointSeg(p, restFaceTop, restFaceJaw) - 0.0015f);
            }

            var pmxCandidateIndices = new List<int>(128);
            bool hasPmxCloth = false;
            for (int i = 0; i < n; i++)
            {
                if (source[i].Name != null && source[i].Name.StartsWith("PhysRig_Pmx", StringComparison.Ordinal))
                {
                    hasPmxCloth = true;
                    if (classified[i].IsSimulated && (detachedMount == null || (proxy[i] != detachedMount && !proxy[i].IsChildOf(detachedMount))))
                        pmxCandidateIndices.Add(i);
                }
            }

            int FindExactCoLocatedPmx(int idx)
            {
                if (pmxCandidateIndices.Count == 0 || idx < 0 || idx >= n) return -1;
                Vector3 p = RestPos(source[idx]);
                int bestM = -1;
                float bestSq = 0.0008f * 0.0008f; // Strict 0.8mm exact dual-rig co-location threshold (never touches >=1.1mm separate bang strands!)
                for (int k = 0; k < pmxCandidateIndices.Count; k++)
                {
                    int m = pmxCandidateIndices[k];
                    float sq = (RestPos(source[m]) - p).sqrMagnitude;
                    if (sq <= bestSq)
                    {
                        bestSq = sq;
                        bestM = m;
                    }
                }
                return bestM;
            }

            bool HasWeightedSubtree(int node)
            {
                if (weightedSourceBones == null || node < 0 || node >= weightedSourceBones.Length) return true;
                if (weightedSourceBones[node]) return true;
                var ch = children[node];
                if (ch != null)
                {
                    for (int i = 0; i < ch.Count; i++)
                        if (HasWeightedSubtree(ch[i])) return true;
                }
                return false;
            }

            bool CollectPureCoLocatedWeightedSubtree(int root, List<(int legIdx, int pmxIdx)> outPairs)
            {
                if (pmxCandidateIndices.Count == 0 || weightedSourceBones == null) return false;
                var stack = new List<int>(16) { root };
                bool anyWeighted = false;
                for (int s = 0; s < stack.Count; s++)
                {
                    int u = stack[s];
                    var ch = children[u];
                    if (ch != null)
                    {
                        for (int k = 0; k < ch.Count; k++)
                            if (classified[ch[k]].IsSimulated) stack.Add(ch[k]);
                    }
                }
                var needed = new HashSet<int>();
                for (int s = 0; s < stack.Count; s++)
                {
                    int u = stack[s];
                    if (!weightedSourceBones[u]) continue;
                    anyWeighted = true;
                    int cur = u;
                    while (cur >= 0)
                    {
                        needed.Add(cur);
                        if (cur == root) break;
                        cur = source[cur].Parent;
                    }
                }
                if (!anyWeighted) return false;
                foreach (int req in needed)
                {
                    if (FindExactCoLocatedPmx(req) < 0)
                        return false;
                }
                for (int s = 0; s < stack.Count; s++)
                {
                    int u = stack[s];
                    int pmx = FindExactCoLocatedPmx(u);
                    if (pmx >= 0) outPairs.Add((u, pmx));
                }
                return true;
            }

            var deferredCoLocatedPairs = new List<(int legIdx, int pmxIdx)>(32);

            // Work item allowing multi-branch container hubs (e.g. Koleda's 48-bone Cloth_MF020 spanning front chest + rear cape)
            // to pin their shared root and classify each child branch independently without cross-twisting!
            var branchWork = new List<(int branchRoot, int parentModIdx, int parentProxyIdx, int startDepth)>(96);
            for (int r = 0; r < n; r++)
            {
                var info = classified[r];
                if (!info.IsSimulated || info.ChainRootIndex != r) continue;
                if (info.IsDistalArmDrape) continue;
                if (detachedMount != null && (proxy[r] == detachedMount || proxy[r].IsChildOf(detachedMount)))
                    continue;

                string rName = source[r].Name ?? string.Empty;
                // When official PMX 2D cloth grids replace old sparse Skirt_*/Cloth_* bones, skip dead 0-weight chains
                if (hasPmxCloth && weightedSourceBones != null &&
                    !rName.StartsWith("PhysRig_", StringComparison.Ordinal))
                {
                    if (!HasWeightedSubtree(r))
                        continue;
                    var tmpPairs = new List<(int legIdx, int pmxIdx)>(16);
                    if (CollectPureCoLocatedWeightedSubtree(r, tmpPairs))
                    {
                        deferredCoLocatedPairs.AddRange(tmpPairs);
                        continue;
                    }
                }

                var rCh = children[r];
                var simBranches = new List<int>(4);
                if (rCh != null)
                {
                    for (int c = 0; c < rCh.Count; c++)
                        if (classified[rCh[c]].IsSimulated) simBranches.Add(rCh[c]);
                }
                if (simBranches.Count == 0 && (tips == null || !tips.ContainsKey(source[r].Name)))
                    continue;

                bool denseRoot = rName.StartsWith("PhysRig_Skirt_", StringComparison.Ordinal) ||
                                 rName.StartsWith("PhysRig_Pmx", StringComparison.Ordinal);
                bool splitHub = false;
                if (!info.IsHairOrHead && !denseRoot && simBranches.Count >= 2)
                {
                    float refZ = info.IsUpperTorso ? chestRestZ : pelvisRestZ;
                    float minBZ = float.PositiveInfinity, maxBZ = float.NegativeInfinity;
                    float minBX = float.PositiveInfinity, maxBX = float.NegativeInfinity;
                    for (int b = 0; b < simBranches.Count; b++)
                    {
                        int bi = simBranches[b];
                        float bz = AvgSubtreeZ(bi, children, out _);
                        float bx = source[bi].EffectiveRest.m03;
                        if (bz < minBZ) minBZ = bz;
                        if (bz > maxBZ) maxBZ = bz;
                        if (bx < minBX) minBX = bx;
                        if (bx > maxBX) maxBX = bx;
                    }
                    if ((minBZ < refZ - 0.018f && maxBZ > refZ + 0.018f) ||
                        (simBranches.Count >= 3 && minBX < -0.025f && maxBX > 0.025f))
                    {
                        splitHub = true;
                    }
                }

                if (splitHub)
                {
                    int hubModIdx = modifyBones.Count;
                    modifyBones.Add(new KawaiiPhysicsSolver.ModifyBone
                    {
                        ProxyIndex = r,
                        ParentIndex = -1,
                        FirstChildIndex = -1, // Keep shared hub rotation locked to host skeleton — zero cross-branch twist!
                        IsDummy = false,
                        Group = KawaiiPhysicsSolver.BoneGroup.SmallAccessory,
                        ColliderMask = 0u,
                        Radius = 0.008f,
                        Damping = 0.45f,
                        Stiffness = 0.40f,
                        WorldDampLoc = 0.90f,
                        WorldDampRot = 0.90f,
                        LimitAngle = 0f
                    });
                    proxyToModify[r] = hubModIdx;
                    for (int b = 0; b < simBranches.Count; b++)
                        branchWork.Add((simBranches[b], hubModIdx, r, 1));
                }
                else
                {
                    branchWork.Add((r, -1, -1, 0));
                }
            }

            var chainRanges = new List<(int startMod, int endMod, bool isUpperOrigin, bool isDense)>(96);

            for (int wi = 0; wi < branchWork.Count; wi++)
            {
                var (r, initParentMod, initParentProxy, initDepth) = branchWork[wi];
                var info = classified[r];
                float branchSpan = MaxPathLength(r, children, classified, tips);
                float avgZ = AvgSubtreeZ(r, children, out _);
                float subMinY = MinDescendantY(r, children);

                sbyte side = info.ArmSide;
                if (side == 0)
                {
                    float rx = source[r].EffectiveRest.m03;
                    if (rx < -0.018f) side = -1;
                    else if (rx > 0.018f) side = 1;
                }

                KawaiiPhysicsSolver.BoneGroup group;
                float radius, damp, stiff, wLoc, wRot, limitAng;
                uint baseMask;
                byte layerOrder = 0;
                float layerShellBias = 0f;
                bool useBackPlane = false;
                bool isLongBackHair = false;
                string rootName = source[r].Name ?? string.Empty;
                string rootLow = rootName.ToLowerInvariant();
                bool isPmxHairRoot = rootName.StartsWith("PhysRig_PmxHair_", StringComparison.Ordinal);
                bool isPmxGridRoot = rootName.StartsWith("PhysRig_Pmx", StringComparison.Ordinal) && !isPmxHairRoot;
                bool isDenseSkirtRoot = rootName.StartsWith("PhysRig_Skirt_", StringComparison.Ordinal) || isPmxGridRoot;
                bool isPmxOuterGarment = isPmxGridRoot &&
                    (rootLow.Contains("suit") || rootLow.Contains("coat") || rootLow.Contains("jacket") ||
                     rootLow.Contains("cape") || rootLow.Contains("cloak") || rootLow.Contains("apron") ||
                     rootLow.Contains("outer") || rootLow.Contains("outskirt") || rootLow.Contains("over"));

                if (info.IsHairOrHead)
                {
                    int hairChainDepth = isPmxHairRoot ? MaxSubtreeDepth(r, children, classified) : 0;
                    bool isDensePmxHair = isPmxHairRoot && hairChainDepth >= 7;
                    bool isFrontDrapedHair = avgZ >= chestRestZ - 0.010f && subMinY < headRestY - 0.14f;
                    bool isBackHair = !isFrontDrapedHair && avgZ < headRestZ - 0.015f && branchSpan >= 0.16f;
                    if (isBackHair)
                    {
                        isLongBackHair = branchSpan >= 0.24f || subMinY < headRestY - 0.15f;
                        group = KawaiiPhysicsSolver.BoneGroup.BackHair;
                        radius = isLongBackHair ? (isDensePmxHair ? 0.0125f : 0.017f) : 0.012f;
                        damp = isDensePmxHair ? 0.36f : (isLongBackHair ? 0.27f : 0.30f);
                        stiff = isDensePmxHair ? (isLongBackHair ? 0.23f : 0.27f) : (isLongBackHair ? 0.19f : 0.25f);
                        wLoc = isDensePmxHair ? 0.80f : (isLongBackHair ? 0.74f : 0.78f);
                        wRot = isDensePmxHair ? 0.74f : (isLongBackHair ? 0.64f : 0.68f);
                        limitAng = isDensePmxHair
                            ? Mathf.Clamp(44f * Mathf.Sqrt(4.8f / hairChainDepth), 15f, 28f)
                            : (isLongBackHair ? 48f : 34f);
                        baseMask = KawaiiPhysicsSolver.LayerHead | KawaiiPhysicsSolver.LayerTorso |
                                   KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR |
                                   KawaiiPhysicsSolver.LayerWeapon | KawaiiPhysicsSolver.LayerLegs |
                                   KawaiiPhysicsSolver.LayerFloor;
                        useBackPlane = isLongBackHair;
                    }
                    else
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.SideHair;
                        bool shortBang = branchSpan < 0.14f;
                        radius = shortBang ? 0.009f : 0.012f;
                        damp = isDensePmxHair ? 0.34f : (shortBang ? 0.34f : (isFrontDrapedHair ? 0.30f : 0.28f));
                        stiff = isDensePmxHair ? (shortBang ? 0.38f : 0.28f) : (shortBang ? 0.34f : (isFrontDrapedHair ? 0.23f : 0.22f));
                        wLoc = shortBang ? 0.84f : (isFrontDrapedHair ? 0.76f : 0.74f);
                        wRot = shortBang ? 0.74f : (isFrontDrapedHair ? 0.68f : 0.64f);
                        limitAng = isDensePmxHair
                            ? Mathf.Clamp((shortBang ? 20f : 34f) * Mathf.Sqrt(5.0f / hairChainDepth), 12f, 26f)
                            : (shortBang ? 20f : (isFrontDrapedHair ? 36f : 32f));
                        // Front-draped hair uses fitted LayerHead + LayerChestFront + LayerArmL/R WITHOUT LayerWeapon/LayerTorso
                        // so rifle tubes (-Z) & chest colliders (+Z) NEVER trap front hair (e.g. Koleda) in a 60Hz sandwich!
                        baseMask = KawaiiPhysicsSolver.LayerHead |
                                   (isFrontDrapedHair ? KawaiiPhysicsSolver.LayerChestFront : KawaiiPhysicsSolver.LayerTorso) |
                                   KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR;
                    }
                }
                else if (info.IsArmParentedDrape)
                {
                    if (IsArmParentedTorsoCoat(r, info, children, pelvisRestY))
                    {
                        // Shoulder/Scapula-parented long vertical coats & cloaks (e.g. Cheyanne Coat_*, Basti Coat_*, Loreley Cloth_*):
                        // Chest-stabilized by ArmDrapeAnchor and simulated as outer-layer LowerCloth (LayerOrder = 1)
                        // so raising a rifle never spins the coat 70 deg like a plank and it stays cleanly outside inner skirts!
                        group = KawaiiPhysicsSolver.BoneGroup.LowerCloth;
                        layerOrder = 1;
                        layerShellBias = 0.014f;
                        radius = 0.012f;
                        damp = 0.28f; stiff = 0.18f; wLoc = 0.76f; wRot = 0.68f; limitAng = 44f;
                        baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor |
                                   (side < 0 ? KawaiiPhysicsSolver.LayerArmL :
                                   (side > 0 ? KawaiiPhysicsSolver.LayerArmR :
                                               (KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR)));
                    }
                    else
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.HangingSleeve;
                        radius = 0.020f;
                        damp = 0.26f; stiff = 0.15f; wLoc = 0.68f; wRot = 0.58f; limitAng = 54f;
                        baseMask = KawaiiPhysicsSolver.LayerTorso | KawaiiPhysicsSolver.LayerArmL |
                                   KawaiiPhysicsSolver.LayerArmR | KawaiiPhysicsSolver.LayerWeapon |
                                   KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                    }
                }
                else if (frontRoots.Contains(r))
                {
                    group = KawaiiPhysicsSolver.BoneGroup.FrontMantle;
                    radius = 0.017f;
                    damp = 0.28f; stiff = 0.22f; wLoc = 0.78f; wRot = 0.70f; limitAng = 40f;
                    baseMask = KawaiiPhysicsSolver.LayerChestFront |
                               (side < 0 ? KawaiiPhysicsSolver.LayerArmL :
                               (side > 0 ? (KawaiiPhysicsSolver.LayerArmR | KawaiiPhysicsSolver.LayerWeapon) :
                                           (KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR)));
                }
                else if (isDenseSkirtRoot)
                {
                    bool isPmxRearCape = isPmxGridRoot &&
                        (rootLow.Contains("cape") || rootLow.Contains("cloak") || rootLow.Contains("pifeng")) &&
                        avgZ < chestRestZ - 0.035f;
                    if (isPmxRearCape)
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.RearCape;
                        layerOrder = 1;
                        layerShellBias = 0.012f;
                        radius = 0.013f;
                        damp = 0.25f; stiff = 0.16f; wLoc = 0.72f; wRot = 0.74f; limitAng = 56f;
                        baseMask = KawaiiPhysicsSolver.LayerTorso | KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                        useBackPlane = true;
                    }
                    else
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.LowerCloth;
                        if (isPmxOuterGarment)
                        {
                            layerOrder = 1;
                            layerShellBias = 0.012f;
                            radius = 0.0095f;
                            damp = 0.28f; stiff = 0.20f; wLoc = 0.78f; wRot = 0.84f; limitAng = 52f;
                            baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                        }
                        else
                        {
                            radius = 0.0090f;
                            damp = 0.24f; stiff = 0.14f; wLoc = 0.74f; wRot = 0.84f; limitAng = 72f;
                            baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                        }
                    }
                }
                else if (info.IsUpperTorso)
                {
                    if (branchSpan < 0.12f) continue;
                    string rLow = rootName.ToLowerInvariant();
                    bool isTinyChestItem =
                        rLow.Contains("tie") || rLow.Contains("necklace") || rLow.Contains("card") ||
                        rLow.Contains("badge") || rLow.Contains("pendant") || rLow.Contains("watch") ||
                        rLow.Contains("zipper");
                    bool crossesHips = !isTinyChestItem && subMinY < pelvisRestY + 0.035f && branchSpan >= 0.16f;

                    if (crossesHips)
                    {
                        // Hip-crossing outer coats, blazers, cardigans & waist-draped jackets (e.g. Mityl coat_LF01/RF01/L01/LB01, Welrod Coat_01):
                        // Treated as outer-layer LowerCloth (LayerOrder = 1) so they part over thighs OUTSIDE inner skirts!
                        group = KawaiiPhysicsSolver.BoneGroup.LowerCloth;
                        layerOrder = 1;
                        layerShellBias = 0.014f;
                        radius = 0.012f;
                        damp = 0.27f; stiff = 0.17f; wLoc = 0.75f; wRot = 0.67f; limitAng = 46f;
                        baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor |
                                   (side < 0 ? KawaiiPhysicsSolver.LayerArmL :
                                   (side > 0 ? KawaiiPhysicsSolver.LayerArmR :
                                               (KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR)));
                    }
                    else
                    {
                        bool isFrontOrSideAccessory =
                            avgZ >= chestRestZ - 0.015f || isTinyChestItem ||
                            rLow.Contains("scarf") || rLow.Contains("ribbon") || rLow.Contains("bow") ||
                            rLow.Contains("strap") || rLow.Contains("belt") || rLow.Contains("cord") ||
                            rLow.Contains("tassel");
                        if (isFrontOrSideAccessory)
                        {
                            group = KawaiiPhysicsSolver.BoneGroup.SmallAccessory;
                            radius = 0.008f;
                            damp = 0.46f; stiff = 0.35f; wLoc = 0.85f; wRot = 0.82f; limitAng = 20f;
                            Vector3 rPosRest = RestPos(source[r]);
                            float restHorizDist = new Vector2(rPosRest.x - pelvisRestX, rPosRest.z - chestRestZ).magnitude;
                            bool hugsTorso = restHorizDist < Mathf.Max(0.125f, surface.UpperBackExtent + 0.030f);
                            baseMask = (hugsTorso ? 0u : KawaiiPhysicsSolver.LayerTorso) | KawaiiPhysicsSolver.LayerFloor;
                        }
                        else
                        {
                            if (branchSpan < 0.18f) continue;
                            group = KawaiiPhysicsSolver.BoneGroup.RearCape;
                            radius = 0.017f;
                            damp = 0.25f; stiff = 0.15f; wLoc = 0.70f; wRot = 0.60f; limitAng = 48f;
                            baseMask = KawaiiPhysicsSolver.LayerTorso | KawaiiPhysicsSolver.LayerArmL |
                                       KawaiiPhysicsSolver.LayerArmR | KawaiiPhysicsSolver.LayerWeapon |
                                       KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                            useBackPlane = avgZ < chestRestZ - 0.040f;
                        }
                    }
                }
                else
                {
                    string rLow = rootName.ToLowerInvariant();
                    bool isSmallWaistOrnament = !isDenseSkirtRoot &&
                        (branchSpan < 0.20f ||
                         rLow.Contains("bow") || rLow.Contains("ribbon") || rLow.Contains("card") ||
                         rLow.Contains("badge") || rLow.Contains("belt") || rLow.Contains("blet") ||
                         rLow.Contains("strap") || rLow.Contains("tassel") || rLow.Contains("pendant") ||
                         rLow.Contains("cord") || rLow.Contains("tape") || rLow.Contains("piaodai")) &&
                        !rLow.Contains("skirt") && !rLow.Contains("skrit") && !rLow.Contains("dress") && !rLow.Contains("kilt") && !rLow.Contains("coat");
                    if (isSmallWaistOrnament)
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.SmallAccessory;
                        radius = 0.008f;
                        damp = 0.45f; stiff = 0.33f; wLoc = 0.83f; wRot = 0.79f; limitAng = 22f;
                        baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                    }
                    else
                    {
                        group = KawaiiPhysicsSolver.BoneGroup.LowerCloth;
                        if (isDenseSkirtRoot)
                        {
                            if (isPmxOuterGarment)
                            {
                                layerOrder = 1;
                                layerShellBias = 0.012f;
                                radius = 0.0095f;
                                damp = 0.28f; stiff = 0.20f; wLoc = 0.78f; wRot = 0.84f; limitAng = 52f;
                                baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                            }
                            else
                            {
                                radius = 0.0090f;
                                damp = 0.24f; stiff = 0.14f; wLoc = 0.74f; wRot = 0.84f; limitAng = 72f;
                                baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                            }
                        }
                        else
                        {
                            // Omit oversized LayerTorso glute sphere (which blasted tight skirts like Lorelei/Mityl outward & up!)
                            // and use sleek 1.1cm cloth thickness + per-bone rest clearance cap!
                            radius = 0.011f;
                            damp = 0.26f; stiff = 0.17f; wLoc = 0.74f; wRot = 0.66f; limitAng = 48f;
                            baseMask = KawaiiPhysicsSolver.LayerLegs | KawaiiPhysicsSolver.LayerFloor;
                        }
                    }
                }

                sbyte frontBack = 0;
                Vector3 rootOutDir = Vector3.zero;
                if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth)
                {
                    if (avgZ > pelvisRestZ + 0.022f) frontBack = 1;
                    else if (avgZ < pelvisRestZ - 0.022f) frontBack = -1;
                    Vector3 rPos0 = RestPos(source[r]);
                    Vector3 horiz = new Vector3(rPos0.x - pelvisRestX, 0f, rPos0.z - pelvisRestZ);
                    if (horiz.sqrMagnitude > 1e-5f) rootOutDir = horiz.normalized;
                }
                else if (group == KawaiiPhysicsSolver.BoneGroup.RearCape || group == KawaiiPhysicsSolver.BoneGroup.BackHair)
                {
                    frontBack = -1;
                }
                else if (group == KawaiiPhysicsSolver.BoneGroup.FrontMantle)
                {
                    frontBack = 1;
                }

                float initDist = initParentProxy >= 0
                    ? Vector3.Distance(RestPos(source[initParentProxy]), RestPos(source[r]))
                    : 0f;
                float totalLen = Mathf.Max(0.02f, initDist + branchSpan);

                int chainStartMod = modifyBones.Count;

                // Full Tree DFS (matches real KawaiiPhysics InitModifyBones — zero dropped branch children!)
                int AddSubtreeDfs(int proxyIdx, int parentModIdx, int parentProxyIdx, float distFromRoot, int depth)
                {
                    float lr = Mathf.Clamp01(distFromRoot / totalLen);
                    Vector3 np = RestPos(source[proxyIdx]);
                    float segLen = parentProxyIdx >= 0
                        ? Mathf.Max(0.004f, Vector3.Distance(RestPos(source[parentProxyIdx]), np))
                        : 0f;

                    uint nodeMask = baseMask;
                    if (useBackPlane && lr >= 0.22f)
                        nodeMask |= KawaiiPhysicsSolver.LayerBackPlane;
                    if ((group == KawaiiPhysicsSolver.BoneGroup.BackHair || group == KawaiiPhysicsSolver.BoneGroup.SideHair) &&
                        np.y < headRestY + 0.020f)
                    {
                        nodeMask |= KawaiiPhysicsSolver.LayerFaceCheek;
                    }
                    // For hip-crossing upper-torso coats & Chest_M-anchored PMX dresses/shirts, disable leg collision above upper waist
                    if ((layerOrder > 0 || (isDenseSkirtRoot && info.IsUpperTorso)) && np.y > pelvisRestY + 0.09f)
                        nodeMask &= ~KawaiiPhysicsSolver.LayerLegs;
                    // On hip-crossing outer coats (LayerOrder > 0), keep upper-medial chest lapels calm behind forearms
                    // (do NOT strip LayerArm from FrontMantle vests like Koleda so arms lift front flaps naturally!).
                    if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth && layerOrder > 0 &&
                        np.y > pelvisRestY + 0.14f &&
                        Mathf.Abs(np.x - pelvisRestX) < Mathf.Max(0.11f, surface.UpperBackExtent + 0.055f))
                    {
                        nodeMask &= ~(KawaiiPhysicsSolver.LayerArmL | KawaiiPhysicsSolver.LayerArmR);
                    }

                    float nodeStiff = isPmxOuterGarment
                        ? (depth == 1 ? 0.34f : Mathf.Lerp(0.24f, 0.14f, lr))
                        : (isDenseSkirtRoot
                            ? (depth == 1 ? 0.26f : Mathf.Lerp(0.18f, 0.085f, lr))
                            : Mathf.Lerp(stiff * 1.15f, stiff * 0.72f, lr));
                    float nodeLimit = isPmxOuterGarment
                        ? (depth == 1 ? 20f : Mathf.Lerp(32f, 52f, lr))
                        : (isDenseSkirtRoot
                            ? (depth == 1 ? 24f : Mathf.Lerp(38f, 78f, lr))
                            : Mathf.Lerp(limitAng * 0.85f, limitAng * 1.15f, lr));

                    Vector3 nodeOutDir = rootOutDir;
                    if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth)
                    {
                        Vector3 nh = new Vector3(np.x - pelvisRestX, 0f, np.z - pelvisRestZ);
                        if (nh.sqrMagnitude > 1e-5f) nodeOutDir = nh.normalized;
                    }

                    // Protect front/anterolateral skirts & dresses from belly skin penetration during forward torso bends
                    if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth &&
                        np.z >= pelvisRestZ - 0.015f &&
                        np.y >= hipRestMaxY - 0.045f &&
                        np.y <= chestRestY + 0.025f)
                    {
                        nodeMask |= KawaiiPhysicsSolver.LayerAbdomenFront;
                    }

                    uint effMask = parentModIdx < 0 ? 0u : nodeMask;
                    float maxLegClear = (effMask & KawaiiPhysicsSolver.LayerLegs) != 0u ? MeasureRestLegClearance(np) : 0f;
                    float maxTorsoClear = (effMask & KawaiiPhysicsSolver.LayerTorso) != 0u ? MeasureRestTorsoClearance(np) : 0f;
                    float maxFaceClear = (effMask & KawaiiPhysicsSolver.LayerFaceCheek) != 0u ? MeasureRestFaceClearance(np) : 0f;
                    float maxAbdClear = (effMask & KawaiiPhysicsSolver.LayerAbdomenFront) != 0u ? MeasureRestAbdomenClearance(np) : 0f;
                    float midMaxFaceClear = ((effMask & KawaiiPhysicsSolver.LayerFaceCheek) != 0u && parentProxyIdx >= 0)
                        ? MeasureRestFaceClearance(0.5f * (RestPos(source[parentProxyIdx]) + np))
                        : maxFaceClear;

                    int myModIdx = modifyBones.Count;
                    modifyBones.Add(new KawaiiPhysicsSolver.ModifyBone
                    {
                        ProxyIndex = proxyIdx,
                        ParentIndex = parentModIdx,
                        FirstChildIndex = -1,
                        IsDummy = false,
                        Group = group,
                        Side = side,
                        FrontBack = frontBack,
                        LayerOrder = layerOrder,
                        IsDenseCloth = isDenseSkirtRoot,
                        RestOutwardDir = nodeOutDir,
                        LengthRate = lr,
                        BoneLength = segLen,
                        LocalTipOffset = Vector3.zero,
                        ColliderMask = effMask,
                        MaxLegClearance = maxLegClear,
                        MaxTorsoClearance = maxTorsoClear,
                        MaxFaceClearance = maxFaceClear,
                        MidMaxFaceClearance = midMaxFaceClear,
                        MaxAbdomenClearance = maxAbdClear,
                        LayerShellBias = layerShellBias,
                        Radius = radius,
                        Damping = damp,
                        Stiffness = nodeStiff,
                        WorldDampLoc = wLoc,
                        WorldDampRot = wRot,
                        LimitAngle = nodeLimit
                    });
                    proxyToModify[proxyIdx] = myModIdx;
                    if (isDenseSkirtRoot && TryParseDenseClothGridCoord(source[proxyIdx].Name, out string gridKey, out int gCol, out int gRow))
                    {
                        if (!clothGrids.TryGetValue(gridKey, out var gridMap))
                        {
                            gridMap = new Dictionary<int, int>(128);
                            clothGrids[gridKey] = gridMap;
                        }
                        gridMap[(gCol << 8) | gRow] = myModIdx;
                    }

                    if (depth >= 1 && (group == KawaiiPhysicsSolver.BoneGroup.BackHair || group == KawaiiPhysicsSolver.BoneGroup.SideHair))
                    {
                        Vector3 hp = np;
                        float clear = Vector3.Distance(hp, skullRestCenter) - radius - 0.002f;
                        if (clear >= 0.042f && clear <= 0.105f)
                            hairSkullClearances.Add(clear);
                        if ((baseMask & KawaiiPhysicsSolver.LayerChestFront) != 0u)
                        {
                            if (chestLIdx >= 0 && hp.x <= 0.02f)
                            {
                                float bc = Vector3.Distance(hp, bustCenterL) - radius - 0.003f;
                                if (bc >= 0.040f && bc <= 0.135f) hairBustClearances.Add(bc);
                            }
                            if (chestRIdx >= 0 && hp.x >= -0.02f)
                            {
                                float bc = Vector3.Distance(hp, bustCenterR) - radius - 0.003f;
                                if (bc >= 0.040f && bc <= 0.135f) hairBustClearances.Add(bc);
                            }
                        }
                    }

                    RegisterSyncTargets(group, side, depth, lr, myModIdx, np.y);

                    var ch = children[proxyIdx];
                    List<int> simChildren = null;
                    if (ch != null && ch.Count > 0)
                    {
                        for (int c = 0; c < ch.Count; c++)
                        {
                            int ci = ch[c];
                            if (!classified[ci].IsSimulated) continue;
                            if (simChildren == null) simChildren = new List<int>(ch.Count);
                            simChildren.Add(ci);
                        }
                    }

                    if (simChildren != null && simChildren.Count > 0)
                    {
                        if (simChildren.Count > 1)
                            simChildren.Sort((a, b) => classified[b].SubtreeSpan.CompareTo(classified[a].SubtreeSpan));

                        Vector3 myPos = np;
                        int firstChildMod = -1;
                        bool wideFork = false;
                        if (simChildren.Count >= 2)
                        {
                            Vector3 d0 = RestPos(source[simChildren[0]]) - myPos;
                            for (int c = 1; c < simChildren.Count; c++)
                            {
                                Vector3 dc = RestPos(source[simChildren[c]]) - myPos;
                                if (d0.sqrMagnitude > 1e-6f && dc.sqrMagnitude > 1e-6f && Vector3.Angle(d0, dc) > 55f)
                                {
                                    wideFork = true;
                                    break;
                                }
                            }
                        }

                        for (int c = 0; c < simChildren.Count; c++)
                        {
                            int ci = simChildren[c];
                            float cSeg = Vector3.Distance(myPos, RestPos(source[ci]));
                            int cMod = AddSubtreeDfs(ci, myModIdx, proxyIdx, distFromRoot + cSeg, depth + 1);
                            if (firstChildMod < 0) firstChildMod = cMod;
                        }
                        if (!wideFork)
                        {
                            var updated = modifyBones[myModIdx];
                            updated.FirstChildIndex = firstChildMod;
                            modifyBones[myModIdx] = updated;
                        }
                    }
                    else if (!((isPmxGridRoot || isPmxHairRoot) && weightedSourceBones != null && proxyIdx < weightedSourceBones.Length && !weightedSourceBones[proxyIdx]))
                    {
                        Vector3 tipLocal = ComputeLeafTipOffset(proxyIdx, parentProxyIdx, tips);
                        float tipLen = Mathf.Max(0.008f, tipLocal.magnitude);
                        float tipLr = Mathf.Clamp01((distFromRoot + tipLen) / totalLen);
                        uint tipMask = baseMask;
                        if (useBackPlane && tipLr >= 0.22f)
                            tipMask |= KawaiiPhysicsSolver.LayerBackPlane;
                        Vector3 tipWorldRest = np + source[proxyIdx].EffectiveRest.rotation * tipLocal;
                        if ((group == KawaiiPhysicsSolver.BoneGroup.BackHair || group == KawaiiPhysicsSolver.BoneGroup.SideHair) &&
                            tipWorldRest.y < headRestY + 0.020f)
                        {
                            tipMask |= KawaiiPhysicsSolver.LayerFaceCheek;
                        }
                        if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth &&
                            tipWorldRest.z >= pelvisRestZ - 0.015f &&
                            tipWorldRest.y >= hipRestMaxY - 0.045f &&
                            tipWorldRest.y <= chestRestY + 0.025f)
                        {
                            tipMask |= KawaiiPhysicsSolver.LayerAbdomenFront;
                        }
                        float tipLegClear = (tipMask & KawaiiPhysicsSolver.LayerLegs) != 0u ? MeasureRestLegClearance(tipWorldRest) : 0f;
                        float tipTorsoClear = (tipMask & KawaiiPhysicsSolver.LayerTorso) != 0u ? MeasureRestTorsoClearance(tipWorldRest) : 0f;
                        float tipFaceClear = (tipMask & KawaiiPhysicsSolver.LayerFaceCheek) != 0u ? MeasureRestFaceClearance(tipWorldRest) : 0f;
                        float tipAbdClear = (tipMask & KawaiiPhysicsSolver.LayerAbdomenFront) != 0u ? MeasureRestAbdomenClearance(tipWorldRest) : 0f;
                        float tipMidFaceClear = (tipMask & KawaiiPhysicsSolver.LayerFaceCheek) != 0u
                            ? MeasureRestFaceClearance(0.5f * (np + tipWorldRest))
                            : 0f;

                        int dummyIdx = modifyBones.Count;
                        modifyBones.Add(new KawaiiPhysicsSolver.ModifyBone
                        {
                            ProxyIndex = -1,
                            ParentIndex = myModIdx,
                            FirstChildIndex = -1,
                            IsDummy = true,
                            Group = group,
                            Side = side,
                            FrontBack = frontBack,
                            LayerOrder = layerOrder,
                            IsDenseCloth = isDenseSkirtRoot,
                            RestOutwardDir = nodeOutDir,
                            LengthRate = tipLr,
                            BoneLength = tipLen,
                            LocalTipOffset = tipLocal,
                            ColliderMask = tipMask,
                            MaxLegClearance = tipLegClear,
                            MaxTorsoClearance = tipTorsoClear,
                            MaxFaceClearance = tipFaceClear,
                            MidMaxFaceClearance = tipMidFaceClear,
                            MaxAbdomenClearance = tipAbdClear,
                            LayerShellBias = layerShellBias,
                            Radius = radius,
                            Damping = damp,
                            Stiffness = Mathf.Lerp(stiff * 1.15f, stiff * 0.72f, tipLr),
                            WorldDampLoc = wLoc,
                            WorldDampRot = wRot,
                            LimitAngle = Mathf.Lerp(limitAng * 0.85f, limitAng * 0.85f + limitAng * 0.30f * tipLr, tipLr)
                        });
                        var updated = modifyBones[myModIdx];
                        updated.FirstChildIndex = dummyIdx;
                        modifyBones[myModIdx] = updated;

                        RegisterSyncTargets(group, side, depth + 1, tipLr, dummyIdx, tipWorldRest.y);
                    }

                    return myModIdx;
                }

                void RegisterSyncTargets(KawaiiPhysicsSolver.BoneGroup grp, sbyte s, int d, float lr, int modIdx, float nodeRestY)
                {
                    if (d < 1) return;
                    float w = Mathf.Lerp(0.35f, 0.92f, lr);
                    if (grp == KawaiiPhysicsSolver.BoneGroup.HangingSleeve)
                    {
                        if (s < 0) syncTargetsSleeveL.Add(new KawaiiPhysicsSolver.SyncTarget { BoneIndex = modIdx, Weight = w });
                        else if (s > 0) syncTargetsSleeveR.Add(new KawaiiPhysicsSolver.SyncTarget { BoneIndex = modIdx, Weight = w });
                    }
                    else if (grp == KawaiiPhysicsSolver.BoneGroup.FrontMantle)
                    {
                        if (s < 0) syncTargetsFrontL.Add(new KawaiiPhysicsSolver.SyncTarget { BoneIndex = modIdx, Weight = w * 0.72f });
                        else if (s > 0) syncTargetsFrontR.Add(new KawaiiPhysicsSolver.SyncTarget { BoneIndex = modIdx, Weight = w * 0.72f });
                    }
                    else if (grp == KawaiiPhysicsSolver.BoneGroup.BackHair && isLongBackHair && s >= 0 && lr >= 0.26f)
                    {
                        float sideFactor = s > 0 ? 0.58f : 0.30f;
                        syncTargetsBackHairR.Add(new KawaiiPhysicsSolver.SyncTarget { BoneIndex = modIdx, Weight = w * sideFactor });
                    }
                    else if (grp == KawaiiPhysicsSolver.BoneGroup.LowerCloth && nodeRestY <= hipRestMaxY + 0.015f)
                    {
                        // Chest-anchored tails still collide and sway, but should not rotate as thighs.
                        if (hem == null || isDenseSkirtRoot || source[r].EffectiveRest.m13 < hipRestMaxY + .21f)
                            lowerClothPrePartTargets.Add(modIdx);
                    }
                }

                AddSubtreeDfs(r, initParentMod, initParentProxy, initDist, initDepth);
                if (group == KawaiiPhysicsSolver.BoneGroup.LowerCloth && modifyBones.Count > chainStartMod)
                    chainRanges.Add((chainStartMod, modifyBones.Count, layerOrder > 0, isDenseSkirtRoot));
            }

            // Detect concentric multi-layer Pelvis skirts/wraps (e.g. Mityl base wrap coat Cloth_RB030 outside inner skirt Skrit_*)
            // and build lightweight Outer-vs-Inner GarmentLayerPairs so outer coats NEVER fight or get pierced by inner skirts!
            var garmentPairs = new List<KawaiiPhysicsSolver.GarmentLayerPair>(32);
            if (chainRanges.Count >= 2)
            {
                var pelvisRadii = new List<float>(chainRanges.Count);
                var chainAvgRad = new float[chainRanges.Count];
                for (int ci = 0; ci < chainRanges.Count; ci++)
                {
                    var (sMod, eMod, isUpper, isDense) = chainRanges[ci];
                    float sumR = 0f; int cntR = 0;
                    for (int m = sMod; m < eMod; m++)
                    {
                        var mb = modifyBones[m];
                        if (mb.IsDummy || mb.ProxyIndex < 0 || mb.ParentIndex < 0) continue;
                        Vector3 p = RestPos(source[mb.ProxyIndex]);
                        if (p.y > pelvisRestY + 0.05f) continue;
                        sumR += new Vector2(p.x - pelvisRestX, p.z - pelvisRestZ).magnitude;
                        cntR++;
                    }
                    float avgR = cntR > 0 ? (sumR / cntR) : 0f;
                    chainAvgRad[ci] = avgR;
                    if (!isUpper && cntR > 0) pelvisRadii.Add(avgR);
                }

                if (pelvisRadii.Count >= 2)
                {
                    pelvisRadii.Sort();
                    float innerRefR = pelvisRadii[pelvisRadii.Count / 2];
                    for (int ci = 0; ci < chainRanges.Count; ci++)
                    {
                        var (sMod, eMod, isUpper, isDense) = chainRanges[ci];
                        if (isUpper || isDense || chainAvgRad[ci] <= innerRefR + 0.022f) continue;
                        string firstNm = (modifyBones[sMod].ProxyIndex >= 0 ? source[modifyBones[sMod].ProxyIndex].Name : string.Empty)?.ToLowerInvariant() ?? string.Empty;
                        if (firstNm.Contains("coat") || firstNm.Contains("cloth") || firstNm.Contains("cape") || firstNm.Contains("apron"))
                        {
                            for (int m = sMod; m < eMod; m++)
                            {
                                var mb = modifyBones[m];
                                mb.LayerOrder = 1;
                                mb.LayerShellBias = 0.013f;
                                modifyBones[m] = mb;
                            }
                        }
                    }
                }

                var innerIndices = new List<int>(64);
                var outerIndices = new List<int>(64);
                for (int m = 0; m < modifyBones.Count; m++)
                {
                    var mb = modifyBones[m];
                    if (mb.IsDummy || mb.ProxyIndex < 0 || mb.Group != KawaiiPhysicsSolver.BoneGroup.LowerCloth) continue;
                    Vector3 p = RestPos(source[mb.ProxyIndex]);
                    if (p.y > pelvisRestY + (mb.IsDenseCloth ? 0.18f : 0.06f)) continue;
                    if (mb.LayerOrder > 0)
                    {
                        if (mb.ParentIndex >= 0) outerIndices.Add(m);
                    }
                    else
                    {
                        if (mb.ParentIndex >= 0 || mb.IsDenseCloth) innerIndices.Add(m);
                    }
                }

                if (innerIndices.Count > 0 && outerIndices.Count > 0)
                {
                    var pairedOuter = new HashSet<int>();
                    for (int ii = 0; ii < innerIndices.Count; ii++)
                    {
                        int inMod = innerIndices[ii];
                        var inB = modifyBones[inMod];
                        if (inB.RestOutwardDir.sqrMagnitude < 0.25f) continue;
                        Vector3 inP = RestPos(source[inB.ProxyIndex]);
                        float inR = Vector2.Dot(new Vector2(inP.x - pelvisRestX, inP.z - pelvisRestZ), new Vector2(inB.RestOutwardDir.x, inB.RestOutwardDir.z));

                        int bestOuter = -1;
                        float bestScore = float.PositiveInfinity;
                        float bestGap = 0.010f;
                        for (int oi = 0; oi < outerIndices.Count; oi++)
                        {
                            int outMod = outerIndices[oi];
                            var outB = modifyBones[outMod];
                            if (outB.RestOutwardDir.sqrMagnitude < 0.25f) continue;
                            if (Vector3.Dot(inB.RestOutwardDir, outB.RestOutwardDir) < 0.72f) continue;
                            Vector3 outP = RestPos(source[outB.ProxyIndex]);
                            float dy = Mathf.Abs(outP.y - inP.y);
                            if (dy > 0.11f) continue;
                            float outR = Vector2.Dot(new Vector2(outP.x - pelvisRestX, outP.z - pelvisRestZ), new Vector2(inB.RestOutwardDir.x, inB.RestOutwardDir.z));
                            float gap = outR - inR;
                            if (gap < 0.004f || gap > 0.095f) continue;
                            float d3 = Vector3.Distance(inP, outP);
                            if (d3 < bestScore)
                            {
                                bestScore = d3;
                                bestOuter = outMod;
                                bestGap = Mathf.Clamp(gap * 0.82f, 0.008f, 0.024f);
                            }
                        }
                        if (bestOuter >= 0)
                        {
                            pairedOuter.Add(bestOuter);
                            garmentPairs.Add(new KawaiiPhysicsSolver.GarmentLayerPair
                            {
                                InnerIndex = inMod,
                                OuterIndex = bestOuter,
                                MinRadialGap = bestGap
                            });
                        }
                    }

                    // Ensure every dense outer-layer node (e.g. PMX Suit/Coat rows) also has its nearest inner Skirt reference
                    for (int oi = 0; oi < outerIndices.Count; oi++)
                    {
                        int outMod = outerIndices[oi];
                        var outB = modifyBones[outMod];
                        if (!outB.IsDenseCloth || pairedOuter.Contains(outMod) || outB.RestOutwardDir.sqrMagnitude < 0.25f) continue;
                        Vector3 outP = RestPos(source[outB.ProxyIndex]);
                        float outR = Vector2.Dot(new Vector2(outP.x - pelvisRestX, outP.z - pelvisRestZ), new Vector2(outB.RestOutwardDir.x, outB.RestOutwardDir.z));
                        int bestInner = -1;
                        float bestScore = float.PositiveInfinity;
                        float bestGap = 0.010f;
                        for (int ii = 0; ii < innerIndices.Count; ii++)
                        {
                            int inMod = innerIndices[ii];
                            var inB = modifyBones[inMod];
                            if (inB.RestOutwardDir.sqrMagnitude < 0.25f) continue;
                            if (Vector3.Dot(inB.RestOutwardDir, outB.RestOutwardDir) < 0.72f) continue;
                            Vector3 inP = RestPos(source[inB.ProxyIndex]);
                            if (Mathf.Abs(outP.y - inP.y) > 0.11f) continue;
                            float inR = Vector2.Dot(new Vector2(inP.x - pelvisRestX, inP.z - pelvisRestZ), new Vector2(outB.RestOutwardDir.x, outB.RestOutwardDir.z));
                            float gap = outR - inR;
                            if (gap < 0.004f || gap > 0.095f) continue;
                            float d3 = Vector3.Distance(inP, outP);
                            if (d3 < bestScore)
                            {
                                bestScore = d3;
                                bestInner = inMod;
                                bestGap = Mathf.Clamp(gap * 0.82f, 0.008f, 0.024f);
                            }
                        }
                        if (bestInner >= 0)
                        {
                            garmentPairs.Add(new KawaiiPhysicsSolver.GarmentLayerPair
                            {
                                InnerIndex = bestInner,
                                OuterIndex = outMod,
                                MinRadialGap = bestGap
                            });
                        }
                    }
                }
            }

            // Build soft XPBD sheet constraints directly from real `.mesh` shared-triangle seam edges + 2D cloth grids!
            var xpbdList = new List<KawaiiPhysicsSolver.XpbdBoneConstraint>(256);
            var seenPairs = new HashSet<long>();
            var meshSeamProxyPairs = new HashSet<long>();
            if (meshSeams != null)
            {
                for (int i = 0; i < meshSeams.Length; i++)
                {
                    var e = meshSeams[i];
                    if (e.Strength < 4) continue;
                    int lo = Math.Min(e.BoneA, e.BoneB);
                    int hi = Math.Max(e.BoneA, e.BoneB);
                    meshSeamProxyPairs.Add(((long)lo << 32) | (uint)hi);
                }
            }

            if (clothGrids.Count > 0)
            {
                void TryAddGridEdge(int ma, int mb, float compliance, float maxDist)
                {
                    if (ma == mb || (modifyBones[ma].ParentIndex < 0 && modifyBones[mb].ParentIndex < 0)) return;
                    int lo = Math.Min(ma, mb);
                    int hi = Math.Max(ma, mb);
                    long key = ((long)lo << 32) | (uint)hi;
                    if (!seenPairs.Add(key)) return;
                    float rd = Vector3.Distance(RestPos(source[modifyBones[lo].ProxyIndex]), RestPos(source[modifyBones[hi].ProxyIndex]));
                    if (rd < 0.015f || rd > maxDist) return;
                    xpbdList.Add(new KawaiiPhysicsSolver.XpbdBoneConstraint
                    {
                        IndexA = lo,
                        IndexB = hi,
                        RestLength = rd,
                        Compliance = compliance
                    });
                }

                bool HasMeshBridge(int pA, int pB)
                {
                    if (pA < 0 || pB < 0 || pA == pB) return false;
                    int lo = Math.Min(pA, pB);
                    int hi = Math.Max(pA, pB);
                    return meshSeamProxyPairs.Contains(((long)lo << 32) | (uint)hi);
                }

                foreach (var gKv in clothGrids)
                {
                    string gridKey = gKv.Key;
                    var gridMap = gKv.Value;
                    bool isPmxGrid = gridKey.StartsWith("Pmx", StringComparison.Ordinal);
                    int maxCol = 0, maxRow = 0;
                    foreach (var cell in gridMap)
                    {
                        int c = cell.Key >> 8;
                        int r = cell.Key & 0xFF;
                        if (c > maxCol) maxCol = c;
                        if (r > maxRow) maxRow = r;
                    }

                    // Determine per-column-pair connectivity so true open slits stay open while closed rings wrap seamlessly!
                    int colCount = maxCol + 1;
                    bool checkSlits = isPmxGrid && meshSeamProxyPairs.Count > 0;
                    var pairConnected = new bool[colCount];
                    for (int col = 0; col < colCount; col++)
                    {
                        int nextCol = (col + 1 < colCount) ? (col + 1) : 0;
                        bool isWrap = nextCol == 0;
                        if (isWrap && (!isPmxGrid || colCount < 6))
                        {
                            pairConnected[col] = false;
                            continue;
                        }
                        if (!checkSlits)
                        {
                            pairConnected[col] = true;
                            continue;
                        }
                        bool bridged = false;
                        for (int r = 0; r <= maxRow && !bridged; r++)
                        {
                            if (!gridMap.TryGetValue((col << 8) | r, out int ma)) continue;
                            int pA = modifyBones[ma].ProxyIndex;
                            if (gridMap.TryGetValue((nextCol << 8) | r, out int mb) && HasMeshBridge(pA, modifyBones[mb].ProxyIndex))
                                bridged = true;
                            else if (r + 1 <= maxRow && gridMap.TryGetValue((nextCol << 8) | (r + 1), out int md1) && HasMeshBridge(pA, modifyBones[md1].ProxyIndex))
                                bridged = true;
                            else if (r > 0 && gridMap.TryGetValue((nextCol << 8) | (r - 1), out int md2) && HasMeshBridge(pA, modifyBones[md2].ProxyIndex))
                                bridged = true;
                        }
                        pairConnected[col] = bridged;
                    }

                    float hComp = isPmxGrid ? 0.00038f : 0.00045f;
                    float dComp = isPmxGrid ? 0.00110f : 0.00120f;
                    foreach (var cell in gridMap)
                    {
                        int col = cell.Key >> 8;
                        int row = cell.Key & 0xFF;
                        int ma = cell.Value;
                        int nextCol = (col + 1 < colCount) ? (col + 1) : 0;
                        if (pairConnected[col])
                        {
                            if (gridMap.TryGetValue((nextCol << 8) | row, out int mRight))
                                TryAddGridEdge(ma, mRight, hComp, 0.22f);
                            if (gridMap.TryGetValue((nextCol << 8) | (row + 1), out int mDiag1))
                                TryAddGridEdge(ma, mDiag1, dComp, 0.28f);
                        }
                        int prevCol = (col > 0) ? (col - 1) : (colCount - 1);
                        if (pairConnected[prevCol] && gridMap.TryGetValue((prevCol << 8) | (row + 1), out int mDiag2))
                            TryAddGridEdge(ma, mDiag2, dComp, 0.28f);
                    }
                }
            }
            if (meshSeams != null && meshSeams.Length > 0)
            {
                for (int i = 0; i < meshSeams.Length; i++)
                {
                    var e = meshSeams[i];
                    if (e.Strength < 4) continue;
                    if (!proxyToModify.TryGetValue(e.BoneA, out int ma) || !proxyToModify.TryGetValue(e.BoneB, out int mb))
                        continue;
                    if (ma == mb || (modifyBones[ma].ParentIndex < 0 && modifyBones[mb].ParentIndex < 0))
                        continue;
                    if (modifyBones[ma].ParentIndex == mb || modifyBones[mb].ParentIndex == ma)
                        continue;
                    if (modifyBones[ma].Group != modifyBones[mb].Group)
                        continue;
                    if (modifyBones[ma].IsDenseCloth && modifyBones[mb].IsDenseCloth &&
                        modifyBones[ma].LayerOrder != modifyBones[mb].LayerOrder)
                        continue;

                    int lo = Math.Min(ma, mb);
                    int hi = Math.Max(ma, mb);
                    long key = ((long)lo << 32) | (uint)hi;
                    if (!seenPairs.Add(key)) continue;

                    float restDist = e.RestDist > 1e-4f ? e.RestDist : Vector3.Distance(RestPos(source[e.BoneA]), RestPos(source[e.BoneB]));
                    if (restDist < 0.015f || restDist > 0.32f) continue;

                    xpbdList.Add(new KawaiiPhysicsSolver.XpbdBoneConstraint
                    {
                        IndexA = lo,
                        IndexB = hi,
                        RestLength = restDist,
                        Compliance = 0.00014f
                    });
                }
            }

            // Soft lateral BackHair sheet cohesion so subdivided multi-strand PMX back hair (e.g. Voymastina)
            // flows together as a smooth curtain during sprinting instead of splitting into chaotic strands!
            var backHairNodes = new List<int>(64);
            for (int m = 0; m < modifyBones.Count; m++)
            {
                var mb = modifyBones[m];
                if (!mb.IsDummy && mb.ParentIndex >= 0 && mb.ProxyIndex >= 0 &&
                    mb.Group == KawaiiPhysicsSolver.BoneGroup.BackHair && mb.LengthRate >= 0.16f)
                {
                    backHairNodes.Add(m);
                }
            }
            if (backHairNodes.Count >= 4)
            {
                for (int ia = 0; ia < backHairNodes.Count; ia++)
                {
                    int ma = backHairNodes[ia];
                    int pa = modifyBones[ma].ProxyIndex;
                    int rootA = classified[pa].ChainRootIndex;
                    Vector3 posA = RestPos(source[pa]);
                    int best1 = -1, best2 = -1;
                    float d1 = float.PositiveInfinity, d2 = float.PositiveInfinity;
                    for (int ib = 0; ib < backHairNodes.Count; ib++)
                    {
                        if (ia == ib) continue;
                        int mb = backHairNodes[ib];
                        int pb = modifyBones[mb].ProxyIndex;
                        if (classified[pb].ChainRootIndex == rootA) continue;
                        if (modifyBones[ma].ParentIndex == mb || modifyBones[mb].ParentIndex == ma) continue;
                        Vector3 posB = RestPos(source[pb]);
                        if (Mathf.Abs(posA.y - posB.y) > 0.032f) continue;
                        float rd = Vector3.Distance(posA, posB);
                        if (rd < 0.016f || rd > 0.085f) continue;
                        if (rd < d1) { d2 = d1; best2 = best1; d1 = rd; best1 = mb; }
                        else if (rd < d2) { d2 = rd; best2 = mb; }
                    }
                    int[] picks = { best1, best2 };
                    float[] dists = { d1, d2 };
                    for (int pk = 0; pk < 2; pk++)
                    {
                        int mb = picks[pk];
                        if (mb < 0) continue;
                        int lo = Math.Min(ma, mb);
                        int hi = Math.Max(ma, mb);
                        long key = ((long)lo << 32) | (uint)hi;
                        if (!seenPairs.Add(key)) continue;
                        xpbdList.Add(new KawaiiPhysicsSolver.XpbdBoneConstraint
                        {
                            IndexA = lo,
                            IndexB = hi,
                            RestLength = dists[pk],
                            Compliance = 0.00160f
                        });
                    }
                }
            }

            // Build directional KawaiiPhysics SyncBone rules driven by live Elbow_L (-X) & Elbow_R (+X)
            var syncRules = new List<KawaiiPhysicsSolver.SyncBoneRule>(5);
            if (elLIdx >= 0 && syncTargetsSleeveL.Count > 0)
            {
                syncRules.Add(new KawaiiPhysicsSolver.SyncBoneRule
                {
                    DriverProxyIndex = elLIdx,
                    RefLocalPos = RestPos(source[elLIdx]),
                    SideSign = -1f, // Left = -X
                    OutwardFromFwdZ = 0.24f,
                    OutwardFromUpY = 0.16f,
                    OutwardXFollow = 0.28f,
                    UpFromUpY = 0.34f,
                    UpFromFwdZ = 0.12f,
                    FwdFromFwdZ = -0.38f, // Sweep hanging sleeve cleanly BEHIND raised left rifle arm!
                    MaxShift = 0.13f,
                    InnerRadius = 0.14f,
                    OuterRadius = 0.48f,
                    Targets = syncTargetsSleeveL.ToArray()
                });
            }
            if (elRIdx >= 0 && syncTargetsSleeveR.Count > 0)
            {
                syncRules.Add(new KawaiiPhysicsSolver.SyncBoneRule
                {
                    DriverProxyIndex = elRIdx,
                    RefLocalPos = RestPos(source[elRIdx]),
                    SideSign = +1f, // Right = +X
                    OutwardFromFwdZ = 0.24f,
                    OutwardFromUpY = 0.16f,
                    OutwardXFollow = 0.28f,
                    UpFromUpY = 0.34f,
                    UpFromFwdZ = 0.12f,
                    FwdFromFwdZ = -0.38f, // Sweep hanging sleeve cleanly BEHIND raised right trigger arm!
                    MaxShift = 0.13f,
                    InnerRadius = 0.14f,
                    OuterRadius = 0.48f,
                    Targets = syncTargetsSleeveR.ToArray()
                });
            }
            if (elLIdx >= 0 && syncTargetsFrontL.Count > 0)
            {
                syncRules.Add(new KawaiiPhysicsSolver.SyncBoneRule
                {
                    DriverProxyIndex = elLIdx,
                    RefLocalPos = RestPos(source[elLIdx]),
                    SideSign = -1f,
                    OutwardFromFwdZ = 0.20f,
                    OutwardFromUpY = 0.12f,
                    OutwardXFollow = 0.22f,
                    UpFromUpY = 0.22f,
                    UpFromFwdZ = 0.08f,
                    FwdFromFwdZ = +0.28f, // Front shawl gently parts outward & forward over raised left arm!
                    MaxShift = 0.10f,
                    InnerRadius = 0.12f,
                    OuterRadius = 0.44f,
                    Targets = syncTargetsFrontL.ToArray()
                });
            }
            if (elRIdx >= 0 && syncTargetsFrontR.Count > 0)
            {
                syncRules.Add(new KawaiiPhysicsSolver.SyncBoneRule
                {
                    DriverProxyIndex = elRIdx,
                    RefLocalPos = RestPos(source[elRIdx]),
                    SideSign = +1f,
                    OutwardFromFwdZ = 0.20f,
                    OutwardFromUpY = 0.12f,
                    OutwardXFollow = 0.22f,
                    UpFromUpY = 0.22f,
                    UpFromFwdZ = 0.08f,
                    FwdFromFwdZ = +0.28f, // Front shawl gently parts outward & forward over raised right arm!
                    MaxShift = 0.10f,
                    InnerRadius = 0.12f,
                    OuterRadius = 0.44f,
                    Targets = syncTargetsFrontR.ToArray()
                });
            }
            if (elRIdx >= 0 && syncTargetsBackHairR.Count > 0)
            {
                syncRules.Add(new KawaiiPhysicsSolver.SyncBoneRule
                {
                    DriverProxyIndex = elRIdx,
                    RefLocalPos = RestPos(source[elRIdx]),
                    SideSign = +1f,
                    OutwardFromFwdZ = -0.02f, // Gentle tuck without pulling right-back hair into a mid-air arch
                    OutwardFromUpY = 0f,
                    OutwardXFollow = 0f,
                    UpFromUpY = 0f,           // Zero upward lift so hair never looks statically puffed
                    UpFromFwdZ = 0f,
                    FwdFromFwdZ = -0.05f,     // Subtle clearance behind right shoulder without asymmetric hump
                    MaxShift = 0.018f,
                    InnerRadius = 0.16f,
                    OuterRadius = 0.55f,
                    RequireArmed = true,      // NEVER tug right-side back hair while unarmed in preview/idle!
                    Targets = syncTargetsBackHairR.ToArray()
                });
            }

            if (deferredCoLocatedPairs.Count > 0)
            {
                var followerMap = new Dictionary<int, int>(deferredCoLocatedPairs.Count);
                for (int i = 0; i < deferredCoLocatedPairs.Count; i++)
                {
                    var (legIdx, pmxIdx) = deferredCoLocatedPairs[i];
                    if (proxyToModify.ContainsKey(pmxIdx) && !proxyToModify.ContainsKey(legIdx))
                        followerMap[legIdx] = pmxIdx;
                }
                var orderedLegs = new List<int>(followerMap.Keys);
                var visitedF = new HashSet<int>();
                var topoLegs = new List<int>(orderedLegs.Count);
                void VisitFollower(int u)
                {
                    if (!visitedF.Add(u)) return;
                    int p = source[u].Parent;
                    if (p >= 0 && followerMap.ContainsKey(p)) VisitFollower(p);
                    topoLegs.Add(u);
                }
                for (int i = 0; i < orderedLegs.Count; i++) VisitFollower(orderedLegs[i]);

                var fList = new List<PmxFollower>(topoLegs.Count);
                for (int i = 0; i < topoLegs.Count; i++)
                {
                    int legIdx = topoLegs[i];
                    int pmxIdx = followerMap[legIdx];
                    Matrix4x4 rel = source[pmxIdx].EffectiveBind * source[legIdx].EffectiveRest;
                    int childLeg = -1;
                    Vector3 localChildDir = Vector3.right;
                    var ch = children[legIdx];
                    if (ch != null)
                    {
                        for (int c = 0; c < ch.Count; c++)
                        {
                            int ci = ch[c];
                            if (followerMap.ContainsKey(ci))
                            {
                                Vector3 cd = source[legIdx].EffectiveBind.MultiplyPoint3x4(RestPos(source[ci]));
                                if (cd.sqrMagnitude > 1e-6f)
                                {
                                    childLeg = ci;
                                    localChildDir = cd.normalized;
                                    break;
                                }
                            }
                        }
                    }
                    fList.Add(new PmxFollower
                    {
                        LegacyIndex = legIdx,
                        PmxIndex = pmxIdx,
                        ChildLegacyIndex = childLeg,
                        LocalPosInPmx = new Vector3(rel.m03, rel.m13, rel.m23),
                        LocalRotInPmx = rel.rotation.normalized,
                        LocalChildDir = localChildDir
                    });
                }
                builtFollowers = fList.ToArray();
            }
            else
            {
                builtFollowers = Array.Empty<PmxFollower>();
            }

            measuredSafeSkullRad = 0.084f;
            if (hairSkullClearances.Count >= 4)
            {
                hairSkullClearances.Sort();
                int p15 = Mathf.Clamp((int)(hairSkullClearances.Count * 0.15f), 0, hairSkullClearances.Count - 1);
                measuredSafeSkullRad = Mathf.Clamp(hairSkullClearances[p15], 0.048f, 0.084f);
            }

            measuredSafeBustRad = Mathf.Clamp(0.054f + (bust.HasBreasts ? bust.VolumeFactor * 0.036f : 0.015f), 0.052f, 0.105f);
            if (hairBustClearances.Count >= 1)
            {
                hairBustClearances.Sort();
                measuredSafeBustRad = Mathf.Min(measuredSafeBustRad, Mathf.Clamp(hairBustClearances[0], 0.042f, 0.105f));
            }

            var builtSolver = new KawaiiPhysicsSolver(modifyBones.ToArray(), xpbdList.ToArray(), syncRules.ToArray(), garmentPairs.ToArray());
            if (!portrait) builtSolver.ConfigureStrands(source, headIdx);
            if (lowerClothPrePartTargets.Count > 0)
            {
                builtSolver.ConfigureWaist(source, rootIdx, spine1Idx, spine2Idx, chestIdx, hipRestMaxY, surface);
                builtSolver.ConfigureLegPreParting(
                    hipLIdx, knLIdx, akLIdx, restThighDirL,
                    hipRIdx, knRIdx, akRIdx, restThighDirR,
                    lowerClothPrePartTargets.ToArray());
            }
            return builtSolver;
        }
    }
}
