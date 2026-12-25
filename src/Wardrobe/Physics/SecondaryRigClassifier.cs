using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal enum SecondaryBoneRole : byte
    {
        DrivenOrInvalid = 0,
        HoldRest = 1,             // Face, fingers, toes, props, _fix, twist helpers, breasts (ChestSpring handles breasts)
        LimbBoundGarment = 2,     // Class S1 tubular/short sleeves, cuffs & leg straps (rides locked to limb)
        LimbBridgeSec = 3,        // Limb-parented *_sec bridges e.g. Elbow_L_sec
        ScapulaCapGarment = 4,    // Class S1 Scapula-parented shoulder capelets e.g. Sextans ShouderCloth_*
        StructuredGarment = 5,    // Class C1 snug <0.21m upper-torso vests/boleros/bodices/collars & torso *_sec bridges
        FlowingHub = 6,           // Bilateral multi-chain yoke/knot hub e.g. Koleda Cloth_MF020
        FlowingChainRoot = 7,     // depth==0 root of cape/coat/skirt/Class-S2-sleeve chain
        FlowingChainChild = 8     // depth>=1 garment child OR hair/head-accessory chain
    }

    internal struct SecondaryBoneInfo
    {
        public SecondaryBoneRole Role;
        public int ChainRootIndex;
        public int ChainDepth;
        public sbyte ArmSide;           // -1 left, +1 right, 0 midline
        public bool IsSimulated;        // Live coupled XPBD secondary chain
        public bool IsArmParentedDrape; // Class S2 hanging coat-sleeve drapes under Shoulder/Scapula (e.g. Sextans Sleeve_01..11)
        public bool IsDistalArmDrape;   // Wide hanging kimono/hanfu sleeves or ribbons under Elbow/Forearm (e.g. Koleda Cloth_L010..20, OTS-14 ElbowCloth)
        public bool IsHairOrHead;       // Head_M hair, bangs, ahoge, ears & head ribbons
        public bool IsUpperTorso;       // Chest_M / Neck_M / Spine2_M secondary chains
        public float SubtreeSpan;
    }

    // Unified 100% generic skeleton topology classifier shared by PresentationMotion and SecondaryPhysics,
    // faithful to GFL2's GF.DarKov.DarKovClothProfile & DynamicBone architecture across all 175 skins.
    internal static class SecondaryRigClassifier
    {
        private static readonly string[] HardHoldRestTokens =
        {
            "face_", "eye", "brow", "mouth", "tongue", "teeth", "jaw", "lip", "cheek", "nose",
            "finger", "thumb", "toe", "hand_", "butt_", "legfront", "legback", "bodyl_", "bodyr_",
            "chest_l_", "chest_r_", "cup_l", "cup_r",
            "weapon", "gun", "rifle", "pistol", "mag", "ammo", "holster", "sheath", "scabbard",
            "knife", "sword", "blade", "shield", "drone", "camera", "mount", "ik_", "_ik",
            "_fix", "twist", "correct", "helper", "mask", "glass", "goggle", "visor", "helmet",
            "rod", "amulet", "wrench", "emitter", "dao_", "fight", "broken"
        };

        private static readonly string[] AnatomicalLimbTokens =
        {
            "wrist", "elbow", "shoulder", "scapula",
            "hip_", "knee", "ankle", "foot", "spine", "root", "pelvis", "neck", "head_m", "head_f"
        };

        internal static bool IsBreastBone(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = name.ToLowerInvariant();
            if (low.Contains("cloth") || low.Contains("armor") || low.Contains("bag") ||
                low.Contains("ribbon") || low.Contains("_fix") || low.Contains("_sec") ||
                low.Contains("_ctrl") || low.Contains("broken"))
                return false;
            return low == "chest_l" || low == "chest_r" ||
                   low == "chest1_l" || low == "chest1_r" ||
                   low == "chest01_l" || low == "chest01_r" ||
                   low == "chestbody_l" || low == "chestbody_r" ||
                   low == "chestp1_l_bnd" || low == "chestp1_r_bnd" ||
                   low == "breast_l" || low == "breast_r" ||
                   low == "breast_root_l" || low == "breast_root_r" ||
                   low.StartsWith("breast", StringComparison.Ordinal) ||
                   low == "mune_l" || low == "mune_r";
        }

        internal static bool IsGarmentOrSleeveKeyword(string low)
        {
            return low.StartsWith("physrig_", StringComparison.Ordinal) ||
                   low.Contains("cloth") || low.Contains("cltoh") || low.Contains("coat") ||
                   low.Contains("cape") || low.Contains("pifeng") || low.Contains("shawl") ||
                   low.Contains("toujian") || low.Contains("dress") || low.Contains("shirt_") ||
                   low.Contains("sleeve") || low.Contains("skirt") || low.Contains("skrit") ||
                   low.Contains("kilt") || low.Contains("piaodai") || low.Contains("ribbon") ||
                   low.Contains("tape") || low.Contains("scarf") || low.Contains("hem") ||
                   low.Contains("lace");
        }

        internal static bool IsLooseRibbonOrOrnamentKeyword(string low)
        {
            return low.Contains("hair") || low.Contains("braid") || low.Contains("ponytail") ||
                   low.Contains("twintail") || low.Contains("bigtail") || low.Contains("bang") || low.Contains("ahoge") ||
                   low.Contains("piaodai") || low.Contains("ribbon") || low.Contains("tape") ||
                   low.Contains("scarf") || low.Contains("lace") || low.Contains("blet") ||
                   low.Contains("belt") || low.Contains("strap") || low.Contains("cord") ||
                   low.Contains("pendant") || low.Contains("necklace") || low.Contains("bowtie") ||
                   low.Contains("tie") || low.Contains("tassel") || low.Contains("earring") ||
                   low.Contains("card_") || low.Contains("line0");
        }

        internal static bool HasSimulatedSecondaryKeyword(string low, bool underHead)
        {
            if (IsGarmentOrSleeveKeyword(low) || IsLooseRibbonOrOrnamentKeyword(low))
                return true;
            if (underHead && (low.Contains("ear") || low.Contains("bow") || low.Contains("veil")))
                return true;
            return false;
        }

        private static bool IsStandaloneLeafOrnament(string low, bool underHead)
        {
            if (low.Contains("pendant") || low.Contains("earring") || low.Contains("tassel") ||
                low.Contains("ahoge") || low.Contains("bowtie") || low.Contains("card_"))
                return true;
            if (underHead && (low.Contains("ear") || low.Contains("bow")))
                return true;
            return false;
        }

        private static bool IsTrueHoldRestHelper(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string low = name.ToLowerInvariant();
            if (low.Contains("_sec")) return false;

            if (low.Contains("_ctrl"))
            {
                if (!low.Contains("piaodai") && !low.Contains("earring") && !low.Contains("ribbon"))
                    return true;
            }

            bool isFightHair = low.Contains("hair") || low.Contains("bang");
            for (int i = 0; i < HardHoldRestTokens.Length; i++)
            {
                string tok = HardHoldRestTokens[i];
                if (isFightHair && tok == "fight") continue;
                if (low.IndexOf(tok, StringComparison.Ordinal) >= 0)
                    return true;
            }

            bool hasExplicitSecondary =
                IsGarmentOrSleeveKeyword(low) || IsLooseRibbonOrOrnamentKeyword(low) ||
                low.Contains("armor") || low.Contains("armour") || low.Contains("collar") ||
                low.Contains("choker") || low.Contains("cuff") || low.Contains("bracelet") ||
                low.Contains("shoe_") || low.Contains("acc") || low.Contains("bag") || low.Contains("pouch");

            if (!hasExplicitSecondary)
            {
                for (int i = 0; i < AnatomicalLimbTokens.Length; i++)
                    if (low.IndexOf(AnatomicalLimbTokens[i], StringComparison.Ordinal) >= 0)
                        return true;
            }
            return false;
        }

        private static Vector3 GetPos(Matrix4x4 m)
        {
            return new Vector3(m.m03, m.m13, m.m23);
        }

        private static sbyte InferArmSide(string nameLow, string driverName, Vector3 restPos)
        {
            if (!string.IsNullOrEmpty(driverName))
            {
                if (driverName.EndsWith("_L", StringComparison.Ordinal)) return -1;
                if (driverName.EndsWith("_R", StringComparison.Ordinal)) return 1;
            }
            if (nameLow.EndsWith("_l", StringComparison.Ordinal) || nameLow.Contains("_l0") ||
                nameLow.Contains("_l_") || nameLow.Contains("_lf") || nameLow.Contains("_lb"))
                return -1;
            if (nameLow.EndsWith("_r", StringComparison.Ordinal) || nameLow.Contains("_r0") ||
                nameLow.Contains("_r_") || nameLow.Contains("_rf") || nameLow.Contains("_rb"))
                return 1;
            if (restPos.x < -0.015f) return -1;
            if (restPos.x > 0.015f) return 1;
            return 0;
        }

        internal static SecondaryBoneInfo[] Classify(SourceBone[] source, Gfl2PhysicsCatalog.ModelPhysics authored)
        {
            if (source == null || source.Length == 0)
                return Array.Empty<SecondaryBoneInfo>();

            int n = source.Length;
            var info = new SecondaryBoneInfo[n];
            var children = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                info[i].ChainRootIndex = i;
                int p = source[i].Parent;
                if (p >= 0 && source[i].Driver < 0 && source[i].EffectiveRest.lossyScale.sqrMagnitude >= 0.05f)
                {
                    if (children[p] == null) children[p] = new List<int>(2);
                    children[p].Add(i);
                }
            }

            var visited = new byte[n];
            var topo = new List<int>(n);
            void Visit(int idx)
            {
                if (visited[idx] == 2) return;
                if (visited[idx] == 1) return;
                visited[idx] = 1;
                int p = source[idx].Parent;
                if (p >= 0) Visit(p);
                visited[idx] = 2;
                topo.Add(idx);
            }
            for (int i = 0; i < n; i++) Visit(i);

            var descCount = new int[n];
            var maxSpan = new float[n];
            var minDropY = new float[n];
            var hasBnd = new bool[n];

            for (int i = 0; i < n; i++)
            {
                string low = source[i].Name != null ? source[i].Name.ToLowerInvariant() : string.Empty;
                if (low.Contains("bnd")) hasBnd[i] = true;
            }

            for (int t = topo.Count - 1; t >= 0; t--)
            {
                int i = topo[t];
                var ch = children[i];
                if (ch == null || ch.Count == 0) continue;

                Vector3 rootPos = GetPos(source[i].EffectiveRest);
                int count = 0;
                for (int c = 0; c < ch.Count; c++)
                {
                    int ci = ch[c];
                    count += 1 + descCount[ci];
                    if (hasBnd[ci]) hasBnd[i] = true;
                }
                descCount[i] = count;

                float bestDist = 0f;
                float lowestDy = 0f;
                var stack = new List<int>(count);
                for (int c = 0; c < ch.Count; c++) stack.Add(ch[c]);
                for (int s = 0; s < stack.Count; s++)
                {
                    int d = stack[s];
                    Vector3 v = GetPos(source[d].EffectiveRest) - rootPos;
                    float dist = v.magnitude;
                    if (dist > bestDist) bestDist = dist;
                    if (v.y < lowestDy) lowestDy = v.y;
                    var dch = children[d];
                    if (dch != null)
                        for (int k = 0; k < dch.Count; k++) stack.Add(dch[k]);
                }
                maxSpan[i] = bestDist;
                minDropY[i] = lowestDy;
            }

            var nearestDriver = new string[n];
            var underHead = new bool[n];
            var underUpperTorso = new bool[n];
            var underScapula = new bool[n];
            var underShoulder = new bool[n];
            var underElbow = new bool[n];
            var underDistalLimb = new bool[n];
            var underHipLeg = new bool[n];

            for (int t = 0; t < topo.Count; t++)
            {
                int i = topo[t];
                int p = source[i].Parent;
                string drv = null;
                bool uHead = false;
                while (p >= 0)
                {
                    if (source[p].Name == "Head_M") uHead = true;
                    if (drv == null && source[p].Driver >= 0) drv = source[p].Name;
                    p = source[p].Parent;
                }
                nearestDriver[i] = drv;
                underHead[i] = uHead;

                if (!string.IsNullOrEmpty(drv))
                {
                    if (uHead || drv == "Head_M")
                        underHead[i] = true;
                    else if (drv == "Chest_M" || drv == "Neck_M" || drv == "Spine2_M")
                        underUpperTorso[i] = true;
                    else if (drv.StartsWith("Scapula", StringComparison.Ordinal))
                        underScapula[i] = true;
                    else if (drv.StartsWith("Shoulder", StringComparison.Ordinal))
                        underShoulder[i] = true;
                    else if (drv == "Hip_L" || drv == "Hip_R" || drv.StartsWith("HipPart", StringComparison.Ordinal))
                        underHipLeg[i] = true;
                    else if (drv.StartsWith("Elbow", StringComparison.Ordinal))
                    {
                        underElbow[i] = true;
                        underDistalLimb[i] = true;
                    }
                    else if (drv.StartsWith("Wrist", StringComparison.Ordinal) ||
                             drv.StartsWith("Thumb", StringComparison.Ordinal) ||
                             drv.IndexOf("Finger", StringComparison.Ordinal) >= 0 ||
                             drv.StartsWith("Knee", StringComparison.Ordinal) ||
                             drv.StartsWith("Ankle", StringComparison.Ordinal) ||
                             drv.StartsWith("Foot", StringComparison.Ordinal) ||
                             drv.StartsWith("Toe", StringComparison.Ordinal))
                        underDistalLimb[i] = true;
                }
            }

            var isCandidate = new bool[n];
            for (int t = 0; t < topo.Count; t++)
            {
                int i = topo[t];
                info[i].SubtreeSpan = maxSpan[i];
                info[i].IsHairOrHead = underHead[i];
                info[i].IsUpperTorso = underUpperTorso[i];

                if (source[i].Driver >= 0 || source[i].Parent < 0 || source[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f)
                {
                    info[i].Role = SecondaryBoneRole.DrivenOrInvalid;
                    continue;
                }

                string name = source[i].Name ?? string.Empty;
                string low = name.ToLowerInvariant();
                Vector3 restPos = GetPos(source[i].EffectiveRest);
                info[i].ArmSide = InferArmSide(low, nearestDriver[i], restPos);

                if (IsBreastBone(name) || IsTrueHoldRestHelper(name))
                {
                    info[i].Role = SecondaryBoneRole.HoldRest;
                    continue;
                }

                if (low.Contains("_sec"))
                {
                    info[i].Role = (underShoulder[i] || underDistalLimb[i] || underHipLeg[i])
                        ? SecondaryBoneRole.LimbBridgeSec
                        : SecondaryBoneRole.StructuredGarment;
                    continue;
                }

                isCandidate[i] = true;
            }

            for (int t = 0; t < topo.Count; t++)
            {
                int i = topo[t];
                if (!isCandidate[i]) continue;
                int p = source[i].Parent;
                if (p >= 0 && isCandidate[p] && info[p].Role != SecondaryBoneRole.FlowingHub)
                    continue;

                var chList = children[i];
                if (chList == null || chList.Count < 2) continue;

                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                Vector3 avgLocal = Vector3.zero;
                int chainedChildren = 0;
                int validCount = 0;
                for (int c = 0; c < chList.Count; c++)
                {
                    int ci = chList[c];
                    if (source[ci].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                    validCount++;
                    float cx = source[ci].EffectiveRest.m03;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    Matrix4x4 locMat = source[i].EffectiveBind * source[ci].EffectiveRest;
                    avgLocal += GetPos(locMat);
                    if (children[ci] != null && children[ci].Count > 0)
                        chainedChildren++;
                }
                if (validCount >= 2) avgLocal /= validCount;
                bool isYokeOrKnotHub = avgLocal.y > -0.025f || avgLocal.magnitude < 0.030f || (validCount >= 6 && (maxX - minX) > 0.18f);
                if (validCount >= 2 && chainedChildren >= 2 && minX < -0.012f && maxX > 0.012f && isYokeOrKnotHub)
                {
                    info[i].Role = SecondaryBoneRole.FlowingHub;
                    isCandidate[i] = false;
                }
            }

            var tipLookup = authored?.LeafTips;
            for (int t = 0; t < topo.Count; t++)
            {
                int i = topo[t];
                if (!isCandidate[i]) continue;

                int r = i;
                int depth = 0;
                int p = source[i].Parent;
                while (p >= 0 && isCandidate[p])
                {
                    r = p;
                    depth++;
                    p = source[p].Parent;
                }

                info[i].ChainRootIndex = r;
                info[i].ChainDepth = depth;
                info[i].SubtreeSpan = maxSpan[r];
                if (info[i].ArmSide == 0 && info[r].ArmSide != 0)
                    info[i].ArmSide = info[r].ArmSide;

                string rName = source[r].Name ?? string.Empty;
                string rLow = rName.ToLowerInvariant();
                bool rHasAuthoredTip = tipLookup != null && tipLookup.ContainsKey(rName);

                if (underDistalLimb[r] || underHipLeg[r])
                {
                    bool isWideElbowDrape =
                        underElbow[r] &&
                        !hasBnd[r] &&
                        (1 + descCount[r]) >= 3 &&
                        maxSpan[r] >= 0.085f &&
                        (IsGarmentOrSleeveKeyword(rLow) || IsLooseRibbonOrOrnamentKeyword(rLow)) &&
                        !rLow.Contains("cuff") && !rLow.Contains("bracelet") &&
                        !rLow.Contains("armor") && !rLow.Contains("armour");

                    if (isWideElbowDrape)
                    {
                        info[i].Role = (i == r) ? SecondaryBoneRole.FlowingChainRoot : SecondaryBoneRole.FlowingChainChild;
                        info[i].IsSimulated = true;
                        info[i].IsDistalArmDrape = true;
                    }
                    else
                    {
                        info[i].Role = SecondaryBoneRole.LimbBoundGarment;
                        info[i].IsSimulated = false;
                    }
                    continue;
                }

                // Shoulder / Scapula garments: unify hanging outer-coat sleeve drapes (e.g. Sextans Sleeve_01, 05, 08)
                // into simulated IsArmParentedDrape so they drape cleanly off the shoulder AND flow with mesh-seam cohesion!
                if (underShoulder[r] || underScapula[r])
                {
                    bool isClassS2ArmDrape =
                        !hasBnd[r] &&
                        (1 + descCount[r]) >= 3 &&
                        maxSpan[r] >= 0.22f &&
                        minDropY[r] < -0.13f &&
                        IsGarmentOrSleeveKeyword(rLow) &&
                        !rLow.Contains("cuff") && !rLow.Contains("bracelet");

                    if (isClassS2ArmDrape)
                    {
                        info[i].Role = (i == r) ? SecondaryBoneRole.FlowingChainRoot : SecondaryBoneRole.FlowingChainChild;
                        info[i].IsSimulated = true;
                        info[i].IsArmParentedDrape = true;
                    }
                    else
                    {
                        info[i].Role = underScapula[r]
                            ? SecondaryBoneRole.ScapulaCapGarment
                            : SecondaryBoneRole.LimbBoundGarment;
                        info[i].IsSimulated = false;
                    }
                    continue;
                }

                if (!HasSimulatedSecondaryKeyword(rLow, underHead[r]) || rLow.Contains("cuff") || rLow.Contains("bracelet"))
                {
                    info[i].Role = SecondaryBoneRole.StructuredGarment;
                    info[i].IsSimulated = false;
                    continue;
                }

                if (underHead[r])
                {
                    if (descCount[r] == 0 && !rHasAuthoredTip && !IsStandaloneLeafOrnament(rLow, true))
                    {
                        info[i].Role = SecondaryBoneRole.StructuredGarment;
                        info[i].IsSimulated = false;
                    }
                    else
                    {
                        info[i].Role = SecondaryBoneRole.FlowingChainChild;
                        info[i].IsSimulated = true;
                    }
                    continue;
                }

                if (underUpperTorso[r])
                {
                    bool isChestHair = rLow.Contains("hair") || rLow.Contains("braid") || rLow.Contains("ponytail") || rLow.Contains("twintail");
                    bool isLoose = IsLooseRibbonOrOrnamentKeyword(rLow);
                    if (isChestHair)
                    {
                        info[i].IsHairOrHead = true;
                        info[i].Role = (i == r) ? SecondaryBoneRole.FlowingChainRoot : SecondaryBoneRole.FlowingChainChild;
                        info[i].IsSimulated = descCount[r] > 0 || rHasAuthoredTip;
                    }
                    else if (descCount[r] == 0)
                    {
                        bool simLeaf = IsStandaloneLeafOrnament(rLow, false) || (rHasAuthoredTip && isLoose);
                        info[i].Role = simLeaf ? SecondaryBoneRole.FlowingChainChild : SecondaryBoneRole.StructuredGarment;
                        info[i].IsSimulated = simLeaf;
                    }
                    else if (hasBnd[r] || (!isLoose && !rLow.StartsWith("physrig_", StringComparison.Ordinal) && maxSpan[r] < 0.22f))
                    {
                        info[i].Role = SecondaryBoneRole.StructuredGarment;
                        info[i].IsSimulated = false;
                    }
                    else
                    {
                        info[i].Role = (i == r) ? SecondaryBoneRole.FlowingChainRoot : SecondaryBoneRole.FlowingChainChild;
                        info[i].IsSimulated = true;
                    }
                    continue;
                }

                // Lower-Torso / Pelvis / Spine1_M (skirts, kilts, lower coat tails, waist ribbons)
                if (descCount[r] == 0)
                {
                    bool simLeaf = IsStandaloneLeafOrnament(rLow, false) || (rHasAuthoredTip && IsLooseRibbonOrOrnamentKeyword(rLow));
                    info[i].Role = simLeaf ? SecondaryBoneRole.FlowingChainChild : SecondaryBoneRole.StructuredGarment;
                    info[i].IsSimulated = simLeaf;
                }
                else if (hasBnd[r])
                {
                    info[i].Role = SecondaryBoneRole.StructuredGarment;
                    info[i].IsSimulated = false;
                }
                else
                {
                    info[i].Role = (i == r) ? SecondaryBoneRole.FlowingChainRoot : SecondaryBoneRole.FlowingChainChild;
                    info[i].IsSimulated = true;
                }
            }

            return info;
        }
    }
}
