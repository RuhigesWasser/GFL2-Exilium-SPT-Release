using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack : IDisposable
    {

        private void AddSeamPair(int a, int b, int delta)
        {
            if (a == b || a < 0 || b < 0) return;
            if (originalRig[a].Parent == b || originalRig[b].Parent == a) return;
            int u = a < b ? a : b;
            int v = a < b ? b : a;
            long key = ((long)u << 32) | (uint)v;
            seamCounts.TryGetValue(key, out int prev);
            seamCounts[key] = prev + delta;
        }

        private int[] BuildDominantSecondaryBones(BoneWeight[] weights, int[] palette)
        {
            int n = weights.Length;
            int palLen = palette.Length;
            var dom = new int[n];
            for (int i = 0; i < n; i++)
            {
                BoneWeight bw = weights[i];
                int bestBone = -1;
                float bestW = 0.25f;
                int secondBone = -1;
                float secondW = 0.20f;

                void Consider(int pIdx, float w)
                {
                    if (w < 0.20f || pIdx < 0 || pIdx >= palLen) return;
                    int b = palette[pIdx];
                    if (b < 0 || b >= originalRig.Length || originalRig[b].Driver >= 0) return;
                    if (w > bestW)
                    {
                        if (bestBone >= 0 && bestBone != b && bestW >= secondW)
                        {
                            secondBone = bestBone;
                            secondW = bestW;
                        }
                        bestBone = b;
                        bestW = w;
                    }
                    else if (b != bestBone && w > secondW)
                    {
                        secondBone = b;
                        secondW = w;
                    }
                }

                Consider(bw.boneIndex0, bw.weight0);
                Consider(bw.boneIndex1, bw.weight1);
                Consider(bw.boneIndex2, bw.weight2);
                Consider(bw.boneIndex3, bw.weight3);
                dom[i] = bestBone;
                if (bestBone >= 0 && secondBone >= 0)
                    AddSeamPair(bestBone, secondBone, 1);
            }
            return dom;
        }

        private void AccumulateTriangleSeams(int[] dom, int[] tris)
        {
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = dom[tris[t]];
                int b = dom[tris[t + 1]];
                int c = dom[tris[t + 2]];
                if (a >= 0 && b >= 0 && a != b) AddSeamPair(a, b, 2);
                if (b >= 0 && c >= 0 && b != c) AddSeamPair(b, c, 2);
                if (a >= 0 && c >= 0 && a != c) AddSeamPair(a, c, 2);
            }
        }

        private static readonly HashSet<string> PlayablePrunedPropMaterials = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Dorm / showcase / idle-only stray props
            "c_DaiyanSSR01_slg_fan_uber",
            "c_DaiyanSSR0103_slg_shanzi_uber",
            "cw_FayeSSR01_WL_uber",
            "c_LittaraSR01_slg_notepad",
            "Lene_EMP_uber",
            "c_NikketaSSR0102_slg_handcuffs_uber",
            // Static baked GFL2 weapons, holsters, sheaths, and throwables on playable skins
            "c_AsteriaSSR01_slg_Gun_uber",
            "c_AsteriaSSR01_slg_Bracket_uber",
            "c_JLE_NeedleGalaxy01_pistol_uber",
            "c_SakuraSSR01_slg_fu_uber",
            "c_SakuraSSR01_slg_zhang1_uber",
            "c_SakuraSSR01_slg_zhang2_uber",
            "c_SpringfieldSSR01_slg_Sword_uber",
            "c_ClukaySSR01_slg_axe_uber",
            "c_ClukaySSR01_slg_weapon_uber",
            "c_ClukaySSR0103_slg_glock_uber",
            "c_ClukaySSR01_slg_Peijian3_uber",
            "c_ClukaySSR0103_slg_Peijian_uber",
            "c_ZhaohuiSSR01_slg_knife_uber",
            "c_ZhaohuiSSR0101_slg_knife_uber",
            "cw_Sextans_weapon_slg_left_uber",
            "cw_Sextans_weapon_slg_right_uber",
            "c_LevaSSR01_slg_glock_uber",
            "cw_KseniaR01_WL_uber",
            "c_PeriSSR01_slg_FlashGrenade_uber",
            "c_PeriSSR01_slg_SmokeGrenade_uber",
            "cw_MP443_WL_uber",
            "cw_KseniaSR01_WL_uber",
            "cw_FayeSR01_WL_uber",
            "cw_YooHeeSSR01_WL_DP51_uber",
            "c_KoledaSSR01_slg_glock1_uber",
            "cw_WeaponPart_2_gunsilencer_3_WL_uber",
            "c_LennaSSR01_slg_gun_uber",
            "c_NagantSR01_slg_Gun_uber",
            "c_NagantSR0101_slg_gun_uber",
            "c_MacqiatoSSR01_slg_qiang_uber"
        };

        private static bool ShouldPrunePlayablePropBone(string modelName, SourceBone bone)
        {
            if (bone == null || string.IsNullOrEmpty(bone.Name)) return false;
            string name = bone.Name;

            // Detached unparented prop root (e.g. LittaraSR01 floating clipboard Root_S)
            if (bone.Driver < 0 && bone.Parent < 0)
            {
                if (!string.Equals(name, "root", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "Root_M", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "Bip001", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("PhysRig_", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            if (string.IsNullOrEmpty(modelName)) return false;

            if (string.Equals(modelName, "DaiyanSSR01", StringComparison.Ordinal))
                return string.Equals(name, "Daiyan_line01", StringComparison.Ordinal);

            if (string.Equals(modelName, "DaiyanSSR0103", StringComparison.Ordinal))
                return string.Equals(name, "Gun_L", StringComparison.Ordinal) || string.Equals(name, "fan", StringComparison.Ordinal);

            if (string.Equals(modelName, "NikketaSSR0102", StringComparison.Ordinal))
                return string.Equals(name, "Bracelet_Bnd", StringComparison.Ordinal);

            if (string.Equals(modelName, "GrozaSR0105", StringComparison.Ordinal))
                return string.Equals(name, "Gun", StringComparison.Ordinal);

            if (string.Equals(modelName, "VoymastinaSSR01", StringComparison.Ordinal))
                return string.Equals(name, "Weapon03", StringComparison.Ordinal) || string.Equals(name, "Weapon04", StringComparison.Ordinal);

            if (string.Equals(modelName, "MacqiatoSSR0101", StringComparison.Ordinal))
                return string.Equals(name, "sheath", StringComparison.Ordinal) || string.Equals(name, "Gun", StringComparison.Ordinal);

            if (modelName.StartsWith("ClukaySSR01", StringComparison.Ordinal))
            {
                return string.Equals(name, "holster", StringComparison.Ordinal) ||
                       string.Equals(name, "Gun_skin", StringComparison.Ordinal) ||
                       string.Equals(name, "axe_skin", StringComparison.Ordinal);
            }

            if (string.Equals(modelName, "LevaSSR01", StringComparison.Ordinal))
                return string.Equals(name, "Gun_L", StringComparison.Ordinal) || string.Equals(name, "Gun_R", StringComparison.Ordinal);

            return false;
        }

        private bool ShouldPrunePlayableSubmeshMaterial(int slot, int submeshIndex, OutfitPart part)
        {
            if (isEnemyPack || part?.MaterialIds == null || descriptions == null) return false;
            if ((uint)submeshIndex >= (uint)part.MaterialIds.Length) return false;
            int matId = part.MaterialIds[submeshIndex];
            if ((uint)matId >= (uint)descriptions.Length) return false;
            string matName = descriptions[matId]?.Name;
            if (string.IsNullOrEmpty(matName)) return false;

            if (PlayablePrunedPropMaterials.Contains(matName))
                return true;

            string modelName = rigPolicy?.model ?? Motion?.SourceModel;
            if (string.Equals(modelName, "SharkrySR0102", StringComparison.Ordinal) &&
                string.Equals(matName, "c_SharkrySR0101_slg_P1_weapon_Fight_uber", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private void PruneCollapsedTriangles()
        {
            if (originalRig == null || originalRig.Length == 0) return;

            string modelName = rigPolicy?.model ?? Motion?.SourceModel;
            var collapsedBone = new bool[originalRig.Length];
            bool anyCollapsed = false;
            for (int i = 0; i < originalRig.Length; i++)
            {
                // The alternate left iris is tucked into the head at 1% scale at
                // rest. It is visible in the character's native combat poses.
                // Preserve this paired eye only. Props hidden at rest stay culled.
                if (!isEnemyPack && originalRig[i].Name == "Face_Eye_L01" &&
                    (modelName == "FaelynnSSR01" || modelName == "FaelynnSSR0101"))
                {
                    int parent = originalRig[i].Parent;
                    bool paired = false;
                    for (int j = 0; parent >= 0 && j < originalRig.Length; j++)
                        if (originalRig[j].Parent == parent && originalRig[j].Name == "Face_Eye_L02")
                        {
                            paired = true;
                            break;
                        }
                    if (paired) continue;
                }
                if (originalRig[i].Driver < 0 && originalRig[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f)
                {
                    collapsedBone[i] = true;
                    anyCollapsed = true;
                }
                else if (!isEnemyPack)
                {
                    if ((Motion != null && Motion.IsMotionHiddenBone(i)) ||
                        ShouldPrunePlayablePropBone(modelName, originalRig[i]))
                    {
                        collapsedBone[i] = true;
                        anyCollapsed = true;
                    }
                }
            }

            if (!isEnemyPack && anyCollapsed)
            {
                bool changed = true;
                while (changed)
                {
                    changed = false;
                    for (int i = 0; i < originalRig.Length; i++)
                    {
                        if (collapsedBone[i]) continue;
                        int p = originalRig[i].Parent;
                        if (p >= 0 && p < originalRig.Length && collapsedBone[p])
                        {
                            string bName = originalRig[i].Name ?? string.Empty;
                            if (bName.StartsWith("Face_", StringComparison.OrdinalIgnoreCase) ||
                                bName.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                continue;
                            }
                            collapsedBone[i] = true;
                            changed = true;
                        }
                    }
                }
            }

            for (int slot = 0; slot < parts.Length; slot++)
            {
                var part = parts[slot];
                if (part == null || part.Mesh == null) continue;
                var mesh = part.Mesh;
                int subCount = mesh.subMeshCount;
                bool meshModified = false;

                if (!isEnemyPack)
                {
                    for (int g = 0; g < subCount; g++)
                    {
                        if (ShouldPrunePlayableSubmeshMaterial(slot, g, part))
                        {
                            var existing = mesh.GetTriangles(g);
                            if (existing != null && existing.Length > 0)
                            {
                                mesh.SetTriangles(Array.Empty<int>(), g, false);
                                meshModified = true;
                            }
                        }
                    }
                }

                if (slot >= 3 || !anyCollapsed || part.Bones == null)
                {
                    if (meshModified) mesh.RecalculateBounds();
                    continue;
                }

                var palette = part.Bones;
                bool paletteHasCollapsed = false;
                for (int i = 0; i < palette.Length; i++)
                {
                    int bi = palette[i];
                    if (bi >= 0 && bi < collapsedBone.Length && collapsedBone[bi])
                    {
                        paletteHasCollapsed = true;
                        break;
                    }
                }
                if (!paletteHasCollapsed)
                {
                    if (meshModified) mesh.RecalculateBounds();
                    continue;
                }

                var weights = mesh.boneWeights;
                if (weights == null || weights.Length == 0)
                {
                    if (meshModified) mesh.RecalculateBounds();
                    continue;
                }

                float vertThreshold = isEnemyPack ? 0.99f : 0.85f;
                var collapsedVert = new bool[weights.Length];
                bool anyCollapsedVert = false;
                for (int v = 0; v < weights.Length; v++)
                {
                    var bw = weights[v];
                    float cw = 0f;
                    int b0 = bw.boneIndex0 < palette.Length ? palette[bw.boneIndex0] : -1;
                    int b1 = bw.boneIndex1 < palette.Length ? palette[bw.boneIndex1] : -1;
                    int b2 = bw.boneIndex2 < palette.Length ? palette[bw.boneIndex2] : -1;
                    int b3 = bw.boneIndex3 < palette.Length ? palette[bw.boneIndex3] : -1;
                    if (b0 >= 0 && b0 < collapsedBone.Length && collapsedBone[b0]) cw += bw.weight0;
                    if (b1 >= 0 && b1 < collapsedBone.Length && collapsedBone[b1]) cw += bw.weight1;
                    if (b2 >= 0 && b2 < collapsedBone.Length && collapsedBone[b2]) cw += bw.weight2;
                    if (b3 >= 0 && b3 < collapsedBone.Length && collapsedBone[b3]) cw += bw.weight3;
                    if (cw >= vertThreshold)
                    {
                        collapsedVert[v] = true;
                        anyCollapsedVert = true;
                    }
                }
                if (!anyCollapsedVert)
                {
                    if (meshModified) mesh.RecalculateBounds();
                    continue;
                }

                for (int g = 0; g < subCount; g++)
                {
                    var tris = mesh.GetTriangles(g);
                    if (tris == null || tris.Length < 3) continue;
                    int dropped = 0;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        if (collapsedVert[tris[t]] && collapsedVert[tris[t + 1]] && collapsedVert[tris[t + 2]])
                            dropped++;
                    }
                    if (dropped == 0) continue;

                    int keepCount = tris.Length - dropped * 3;
                    if (keepCount <= 0)
                    {
                        mesh.SetTriangles(Array.Empty<int>(), g, false);
                    }
                    else
                    {
                        var kept = new int[keepCount];
                        int dst = 0;
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                            if (collapsedVert[i0] && collapsedVert[i1] && collapsedVert[i2]) continue;
                            kept[dst++] = i0;
                            kept[dst++] = i1;
                            kept[dst++] = i2;
                        }
                        mesh.SetTriangles(kept, g, false);
                    }
                    meshModified = true;
                }
                if (meshModified) mesh.RecalculateBounds();
            }
        }

        private void MeasureHitboxEnvelopes()
        {
            if (originalRig == null || originalRig.Length == 0) return;
            int n = originalRig.Length;
            int FindRoleBone(string roleName)
            {
                for (int i = 0; i < n; i++)
                    if (originalRig[i].Name == roleName) return i;
                if (rigPolicy?.aliases != null)
                {
                    for (int a = 0; a < rigPolicy.aliases.Length; a++)
                    {
                        var al = rigPolicy.aliases[a];
                        if (al != null && al.role == roleName && !string.IsNullOrEmpty(al.bone))
                        {
                            for (int i = 0; i < n; i++)
                                if (originalRig[i].Name == al.bone) return i;
                        }
                    }
                }
                return -1;
            }

            int headIdx = FindRoleBone("Head_M");
            int rootIdx = FindRoleBone("Root_M");
            if (headIdx < 0) return;

            var isRigidHead = new bool[n];
            isRigidHead[headIdx] = true;
            for (int i = 0; i < n; i++)
            {
                if (i == headIdx || originalRig[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                int cur = i;
                bool underHead = false;
                bool looseChain = false;
                while (cur >= 0)
                {
                    if (cur == headIdx) { underHead = true; break; }
                    string low = (originalRig[cur].Name ?? string.Empty).ToLowerInvariant();
                    if (low.StartsWith("physrig_", StringComparison.Ordinal) ||
                        low.Contains("hair") || low.Contains("bang") || low.Contains("braid") ||
                        low.Contains("ponytail") || low.Contains("twintail") || low.Contains("bigtail") ||
                        low.Contains("ahoge") || low.Contains("ribbon") || low.Contains("piaodai") ||
                        low.Contains("tassel") || low.Contains("earring") || low.Contains("veil") ||
                        low.Contains("scarf") || low.Contains("cape"))
                    {
                        looseChain = true;
                        break;
                    }
                    cur = originalRig[cur].Parent;
                }
                if (underHead && !looseChain)
                    isRigidHead[i] = true;
            }

            Matrix4x4 headBind = originalRig[headIdx].EffectiveBind;
            Matrix4x4 rootBind = rootIdx >= 0 ? originalRig[rootIdx].EffectiveBind : Matrix4x4.identity;
            bool isMascot = rigPolicy != null && rigPolicy.mascotMode;

            Vector3 hMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 hMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            int headVerts = 0;

            Vector3 bMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 bMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            int bodyVerts = 0;

            for (int slot = 0; slot <= 2; slot++)
            {
                var part = parts[slot];
                var mesh = part?.Mesh;
                var pal = part?.Bones;
                if (mesh == null || pal == null || pal.Length == 0) continue;
                var verts = mesh.vertices;
                var weights = mesh.boneWeights;
                if (verts == null || weights == null || verts.Length == 0 || weights.Length != verts.Length) continue;

                var activeV = new bool[verts.Length];
                int sc = mesh.subMeshCount;
                for (int g = 0; g < sc; g++)
                {
                    var tris = mesh.GetTriangles(g);
                    if (tris == null) continue;
                    for (int t = 0; t < tris.Length; t++)
                    {
                        int vi = tris[t];
                        if ((uint)vi < (uint)activeV.Length) activeV[vi] = true;
                    }
                }

                var palHead = new bool[pal.Length];
                bool anyHeadInSlot = false;
                for (int p = 0; p < pal.Length; p++)
                {
                    int bi = pal[p];
                    if (bi >= 0 && bi < n && isRigidHead[bi])
                    {
                        palHead[p] = true;
                        anyHeadInSlot = true;
                    }
                }
                if (!anyHeadInSlot && !isMascot) continue;

                for (int i = 0; i < verts.Length; i++)
                {
                    if (!activeV[i]) continue;
                    var bw = weights[i];
                    float hw =
                        (bw.boneIndex0 < palHead.Length && palHead[bw.boneIndex0] ? bw.weight0 : 0f) +
                        (bw.boneIndex1 < palHead.Length && palHead[bw.boneIndex1] ? bw.weight1 : 0f) +
                        (bw.boneIndex2 < palHead.Length && palHead[bw.boneIndex2] ? bw.weight2 : 0f) +
                        (bw.boneIndex3 < palHead.Length && palHead[bw.boneIndex3] ? bw.weight3 : 0f);
                    if (hw >= 0.50f)
                    {
                        Vector3 hl = headBind.MultiplyPoint3x4(verts[i]);
                        if (hl.x < hMin.x) hMin.x = hl.x;
                        if (hl.y < hMin.y) hMin.y = hl.y;
                        if (hl.z < hMin.z) hMin.z = hl.z;
                        if (hl.x > hMax.x) hMax.x = hl.x;
                        if (hl.y > hMax.y) hMax.y = hl.y;
                        if (hl.z > hMax.z) hMax.z = hl.z;
                        headVerts++;
                    }
                    else if (isMascot && rootIdx >= 0 && hw < 0.15f)
                    {
                        Vector3 bl = rootBind.MultiplyPoint3x4(verts[i]);
                        if (bl.x < bMin.x) bMin.x = bl.x;
                        if (bl.y < bMin.y) bMin.y = bl.y;
                        if (bl.z < bMin.z) bMin.z = bl.z;
                        if (bl.x > bMax.x) bMax.x = bl.x;
                        if (bl.y > bMax.y) bMax.y = bl.y;
                        if (bl.z > bMax.z) bMax.z = bl.z;
                        bodyVerts++;
                    }
                }
            }

            if (headVerts >= 8)
            {
                measuredHeadLocalCenter = 0.5f * (hMin + hMax);
                Vector3 ext = 0.5f * (hMax - hMin);
                float avgExt = (ext.x + ext.y + ext.z) / 3f;
                measuredHeadRadius = Mathf.Clamp(avgExt, 0.082f, 0.280f);
            }
            if (isMascot && bodyVerts >= 8)
            {
                measuredMascotBodyLocalCenter = 0.5f * (bMin + bMax);
            }
        }

        private void MeasureBustProfile()
        {
            bustProfile = BustProfile.Default;
            if (originalRig == null || originalRig.Length == 0 || parts[0]?.Mesh == null || parts[0].Bones == null)
                return;

            int n = originalRig.Length;
            var isBreastBone = new bool[n];
            var isBreastRoot = new bool[n];
            int breastRootCount = 0;
            int chestM = -1;
            for (int i = 0; i < n; i++)
            {
                if (originalRig[i].Name == "Chest_M") chestM = i;
                if (originalRig[i].Driver >= 0 || originalRig[i].Parent < 0) continue;
                if (originalRig[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                if (SecondaryRigClassifier.IsBreastBone(originalRig[i].Name))
                {
                    isBreastRoot[i] = true;
                    isBreastBone[i] = true;
                    breastRootCount++;
                }
            }
            if (breastRootCount == 0) return;

            // Include direct soft-tissue sub-bones (e.g. Chest_L_Upper / Middle / Down)
            for (int i = 0; i < n; i++)
            {
                if (isBreastBone[i] || originalRig[i].Driver >= 0 || originalRig[i].Parent < 0) continue;
                if (originalRig[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                int p = originalRig[i].Parent;
                if (p >= 0 && isBreastRoot[p])
                {
                    string low = (originalRig[i].Name ?? string.Empty).ToLowerInvariant();
                    if (!low.Contains("cloth") && !low.Contains("armor") && !low.Contains("ribbon") && !low.Contains("_fix"))
                        isBreastBone[i] = true;
                }
            }

            var part = parts[0];
            var mesh = part.Mesh;
            var verts = mesh.vertices;
            var weights = mesh.boneWeights;
            var palette = part.Bones;
            if (verts == null || weights == null || verts.Length == 0 || weights.Length != verts.Length)
                return;

            // Only measure vertices that belong to surviving non-pruned triangles
            var activeVert = new bool[verts.Length];
            int subCount = mesh.subMeshCount;
            for (int g = 0; g < subCount; g++)
            {
                var tris = mesh.GetTriangles(g);
                if (tris == null) continue;
                for (int t = 0; t < tris.Length; t++)
                {
                    int vi = tris[t];
                    if ((uint)vi < (uint)activeVert.Length) activeVert[vi] = true;
                }
            }

            // Classify palette entries: 1 = breast tissue/tight-top, 2 = rigid upper-torso shell/armor
            var palRole = new byte[palette.Length];
            for (int p = 0; p < palette.Length; p++)
            {
                int bi = palette[p];
                if (bi < 0 || bi >= n) continue;
                if (isBreastBone[bi]) { palRole[p] = 1; continue; }
                string bn = originalRig[bi].Name ?? string.Empty;
                string low = bn.ToLowerInvariant();
                if (IsLooseSimulatedOrPropName(low)) continue;
                if (bn == "Chest_M" || bn == "Spine2_M" || bn == "Spine1_M" ||
                    bn == "Scapula_L" || bn == "Scapula_R" ||
                    low.Contains("armor") || low.Contains("vest") || low.Contains("chest") || low.Contains("collar"))
                {
                    palRole[p] = 2;
                }
            }

            float chestZ = chestM >= 0 ? originalRig[chestM].EffectiveRest.m23 : 0f;
            float avgRootZ = 0f;
            for (int i = 0; i < n; i++)
                if (isBreastRoot[i]) avgRootZ += originalRig[i].EffectiveRest.m23;
            avgRootZ /= breastRootCount;
            float refZ = Mathf.Min(avgRootZ, chestZ + 0.04f);

            var bustZSamples = new List<float>(256);
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            int bustVertCount = 0;
            int step = verts.Length > 14000 ? 2 : 1;

            for (int i = 0; i < verts.Length; i += step)
            {
                if (!activeVert[i]) continue;
                var bw = weights[i];
                float breastW =
                    (bw.boneIndex0 < palRole.Length && palRole[bw.boneIndex0] == 1 ? bw.weight0 : 0f) +
                    (bw.boneIndex1 < palRole.Length && palRole[bw.boneIndex1] == 1 ? bw.weight1 : 0f) +
                    (bw.boneIndex2 < palRole.Length && palRole[bw.boneIndex2] == 1 ? bw.weight2 : 0f) +
                    (bw.boneIndex3 < palRole.Length && palRole[bw.boneIndex3] == 1 ? bw.weight3 : 0f);
                if (breastW < 0.30f) continue;

                Vector3 v = verts[i];
                bustVertCount++;
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.y > maxY) maxY = v.y;
                float prot = v.z - refZ;
                if (prot > 0.01f && prot < 0.32f) bustZSamples.Add(prot);
            }

            if (bustVertCount < 12 || bustZSamples.Count < 8)
                return;

            bustZSamples.Sort();
            float protrusion = Mathf.Clamp(bustZSamples[Mathf.Clamp((int)(bustZSamples.Count * 0.92f), 0, bustZSamples.Count - 1)], 0.030f, 0.240f);
            float bustFrontZ = refZ + protrusion;
            float bustMidZ = refZ + protrusion * 0.55f;

            // Detect rigid non-breast front cover (chestplates, armored vests, stiff harnesses/jackets)
            // sitting directly in front of the bust envelope so breast motion never pokes through rigid plates.
            var coverGaps = new List<float>(128);
            int coverVertCount = 0;
            for (int i = 0; i < verts.Length; i += step)
            {
                if (!activeVert[i]) continue;
                var bw = weights[i];
                float breastW =
                    (bw.boneIndex0 < palRole.Length && palRole[bw.boneIndex0] == 1 ? bw.weight0 : 0f) +
                    (bw.boneIndex1 < palRole.Length && palRole[bw.boneIndex1] == 1 ? bw.weight1 : 0f) +
                    (bw.boneIndex2 < palRole.Length && palRole[bw.boneIndex2] == 1 ? bw.weight2 : 0f) +
                    (bw.boneIndex3 < palRole.Length && palRole[bw.boneIndex3] == 1 ? bw.weight3 : 0f);
                if (breastW >= 0.15f) continue;

                float rigidW =
                    (bw.boneIndex0 < palRole.Length && palRole[bw.boneIndex0] == 2 ? bw.weight0 : 0f) +
                    (bw.boneIndex1 < palRole.Length && palRole[bw.boneIndex1] == 2 ? bw.weight1 : 0f) +
                    (bw.boneIndex2 < palRole.Length && palRole[bw.boneIndex2] == 2 ? bw.weight2 : 0f) +
                    (bw.boneIndex3 < palRole.Length && palRole[bw.boneIndex3] == 2 ? bw.weight3 : 0f);
                if (rigidW < 0.50f) continue;

                Vector3 v = verts[i];
                if (v.x < minX - 0.010f || v.x > maxX + 0.010f) continue;
                if (v.y < minY + 0.015f || v.y > maxY - 0.015f) continue;
                // Only count genuine solid front armor/vests sitting in front of the bust apex,
                // ignoring thin dress cleavage trim, necklaces, straps, and decorative chest flowers!
                if (v.z >= bustFrontZ - 0.012f && v.z <= bustFrontZ + 0.032f)
                {
                    coverVertCount++;
                    float gap = Mathf.Max(0.001f, v.z - bustFrontZ);
                    coverGaps.Add(gap);
                }
            }

            float minArmorVerts = Mathf.Max(140f, bustVertCount * 0.16f);
            float coverFactor = coverVertCount < minArmorVerts
                ? 0f
                : Mathf.Clamp01((coverVertCount - minArmorVerts) / Mathf.Max(80f, bustVertCount * 0.24f));
            float coverGap = 0.050f;
            if (coverGaps.Count >= 10)
            {
                coverGaps.Sort();
                coverGap = Mathf.Clamp(coverGaps[(int)(coverGaps.Count * 0.20f)], 0.002f, 0.045f);
            }

            float volumeFactor = Mathf.Clamp(Mathf.InverseLerp(0.032f, 0.172f, protrusion) * 1.12f + 0.24f, 0.26f, 1.38f);

            // Detect genuine rigid steel/ballistic chestplate skins (verified against GFL2 _RMOTex metallic plates
            // and 3D chest renders) where the solid metal cuirass is directly weighted to Chest_L/R and must NOT jiggle!
            if (IsRigidArmoredChestSkin())
            {
                coverFactor = 1.0f;
                coverGap = 0.001f;
            }

            bustProfile = new BustProfile
            {
                HasBreasts = true,
                Protrusion = protrusion,
                VolumeFactor = volumeFactor,
                RigidFrontCoverFactor = coverFactor,
                FrontCoverGap = coverGap
            };
        }

        private bool IsRigidArmoredChestSkin()
        {
            string normDir = (directory ?? string.Empty).Replace('\\', '/').ToLowerInvariant();
            if (normDir.EndsWith("/helen/base", StringComparison.Ordinal) ||
                normDir.EndsWith("/voymastina/base", StringComparison.Ordinal) ||
                normDir.EndsWith("/voymastina/skin1106602", StringComparison.Ordinal) ||
                normDir.EndsWith("/ots14/base", StringComparison.Ordinal) ||
                normDir.EndsWith("/alva/base", StringComparison.Ordinal) ||
                normDir.EndsWith("/papasha/base", StringComparison.Ordinal))
                return true;

            string model = (rigPolicy?.model ?? Motion?.SourceModel ?? string.Empty).ToLowerInvariant();
            if (model == "helenssr01" || model == "voymastinassr01" || model == "voymastinassr0102" ||
                model == "ots14ssr01" || model == "alvassr01" || model == "papashasr01")
                return true;

            return false;
        }

        private void FinalizeMeshSeams()
        {
            if (originalRig == null || seamCounts.Count == 0)
            {
                meshSeams = Array.Empty<MeshSeamEdge>();
                seamCounts.Clear();
                return;
            }
            var list = new List<MeshSeamEdge>(seamCounts.Count);
            foreach (var kv in seamCounts)
            {
                if (kv.Value < 8) continue; // >= 4 seam triangles or >= 8 shared-weight vertices
                int u = (int)(kv.Key >> 32);
                int v = (int)(uint)kv.Key;
                Vector3 pu = originalRig[u].EffectiveRest.GetColumn(3);
                Vector3 pv = originalRig[v].EffectiveRest.GetColumn(3);
                float dist = Vector3.Distance(pu, pv);
                if (dist < 0.008f || dist > 0.65f) continue;
                list.Add(new MeshSeamEdge
                {
                    BoneA = u,
                    BoneB = v,
                    Strength = kv.Value,
                    RestDist = dist
                });
            }
            seamCounts.Clear();
            meshSeams = list.ToArray();
        }

        private static float DistancePointSegment(Vector3 p, Vector3 a, Vector3 b, out float t)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq <= 1e-7f)
            {
                t = 0f;
                return (p - a).magnitude;
            }
            t = Vector3.Dot(p - a, ab) / lenSq;
            Vector3 proj = a + ab * Mathf.Clamp01(t);
            return (p - proj).magnitude;
        }

        private static float Percentile85(List<float> samples, float fallback, float minVal, float maxVal)
        {
            if (samples == null || samples.Count < 12) return fallback;
            samples.Sort();
            int idx = Mathf.Clamp((int)(samples.Count * 0.85f), 0, samples.Count - 1);
            return Mathf.Clamp(samples[idx], minVal, maxVal);
        }

        private static bool IsLooseSimulatedOrPropName(string low)
        {
            return low.StartsWith("physrig_", StringComparison.Ordinal) ||
                   low.Contains("skirt") || low.Contains("skrit") || low.Contains("kilt") ||
                   low.Contains("cape") || low.Contains("pifeng") || low.Contains("coat") ||
                   low.Contains("shawl") || low.Contains("piaodai") || low.Contains("ribbon") ||
                   low.Contains("scarf") || low.Contains("toujian") || low.Contains("tassel") ||
                   low.Contains("weapon") || low.Contains("gun") || low.Contains("holster") ||
                   low.Contains("scabbard") || low.Contains("sheath") || low.Contains("sword") ||
                   low.Contains("shield") || low.Contains("rod") || low.Contains("amulet") ||
                   low.Contains("bag") || low.Contains("line0") || low.Contains("hair") ||
                   low.Contains("braid") || low.Contains("ponytail") || low.Contains("twintail") ||
                   low.Contains("bang") || low.Contains("hat") || low.Contains("ear");
        }

        private void MeasureBodySurface(int slot, Vector3[] verts, BoneWeight[] weights, int[] palette)
        {
            if (originalRig == null || palette == null || weights == null || weights.Length != verts.Length)
                return;

            int FindBone(string name)
            {
                for (int i = 0; i < originalRig.Length; i++)
                    if (originalRig[i].Name == name) return i;
                return -1;
            }

            if (slot == 2)
            {
                int headIdx = FindBone("Head_M");
                if (headIdx < 0) return;
                Vector3 headPos = originalRig[headIdx].Rest.GetColumn(3);
                Vector3 skullCenter = headPos + new Vector3(0f, 0.060f, -0.012f);
                var isSkull = new bool[palette.Length];
                for (int p = 0; p < palette.Length; p++)
                {
                    int b = palette[p];
                    if (b < 0 || b >= originalRig.Length) continue;
                    string bn = originalRig[b].Name;
                    string low = bn.ToLowerInvariant();
                    if (IsLooseSimulatedOrPropName(low)) continue;
                    if (bn == "Head_M" || bn.StartsWith("Face_", StringComparison.Ordinal))
                        isSkull[p] = true;
                }
                var skullSamples = new List<float>(512);
                int stepH = verts.Length > 8000 ? 2 : 1;
                for (int i = 0; i < verts.Length; i += stepH)
                {
                    BoneWeight bw = weights[i];
                    float w = (bw.boneIndex0 < isSkull.Length && isSkull[bw.boneIndex0] ? bw.weight0 : 0f) +
                              (bw.boneIndex1 < isSkull.Length && isSkull[bw.boneIndex1] ? bw.weight1 : 0f) +
                              (bw.boneIndex2 < isSkull.Length && isSkull[bw.boneIndex2] ? bw.weight2 : 0f) +
                              (bw.boneIndex3 < isSkull.Length && isSkull[bw.boneIndex3] ? bw.weight3 : 0f);
                    if (w < 0.60f) continue;
                    Vector3 v = verts[i];
                    if (v.y < headPos.y + 0.02f || v.z > headPos.z + 0.04f) continue;
                    float r = Vector3.Distance(v, skullCenter);
                    if (r >= 0.035f && r <= 0.085f) skullSamples.Add(r);
                }
                bodySurface.SkullRadius = Percentile85(skullSamples, bodySurface.SkullRadius, 0.046f, 0.062f);

                // Measure true visual head/hair crown height (99th percentile within +30cm of Head_M,
                // ignoring tall detached hat antennae) so UI portrait scaling never inflates anime crowns into top headers.
                var crownSamples = new List<float>(256);
                for (int i = 0; i < verts.Length; i += stepH)
                {
                    Vector3 v = verts[i];
                    if (v.y >= headPos.y + 0.08f && v.y <= headPos.y + 0.30f &&
                        Mathf.Abs(v.x - headPos.x) <= 0.18f && Mathf.Abs(v.z - headPos.z) <= 0.22f)
                    {
                        crownSamples.Add(v.y);
                    }
                }
                if (crownSamples.Count >= 12)
                {
                    crownSamples.Sort();
                    int idx99 = Mathf.Clamp((int)(crownSamples.Count * 0.99f), 0, crownSamples.Count - 1);
                    bodyHeadCrownY = Mathf.Clamp(crownSamples[idx99], headPos.y + 0.14f, headPos.y + 0.28f);
                }
                return;
            }

            int rootIdx = FindBone("Root_M");
            int chestIdx = FindBone("Chest_M");
            int neckIdx = FindBone("Neck_M");
            int shL = FindBone("Shoulder_L"), shR = FindBone("Shoulder_R");
            int elL = FindBone("Elbow_L"), elR = FindBone("Elbow_R");
            int wrL = FindBone("Wrist_L"), wrR = FindBone("Wrist_R");
            int hipL = FindBone("Hip_L"), hipR = FindBone("Hip_R");
            int knL = FindBone("Knee_L"), knR = FindBone("Knee_R");
            int akL = FindBone("Ankle_L"), akR = FindBone("Ankle_R");

            bool IsDescendantOf(int b, int anc)
            {
                if (anc < 0) return false;
                int cur = b;
                while (cur >= 0)
                {
                    if (cur == anc) return true;
                    cur = originalRig[cur].Parent;
                }
                return false;
            }

            // Palette role tags: 1=Glute/Pelvis, 2=UpperBack, 3=UpperArmL, 4=UpperArmR, 5=ForearmL, 6=ForearmR, 7=ThighL, 8=ThighR, 9=CalfL, 10=CalfR
            var roleTag = new byte[palette.Length];
            var hipSurface = new bool[palette.Length];
            for (int p = 0; p < palette.Length; p++)
            {
                int b = palette[p];
                if (b < 0 || b >= originalRig.Length) continue;
                if (originalRig[b].Rest.lossyScale.sqrMagnitude < 0.05f) continue;
                // A thigh pocket, skirt or belt may extend well beyond the
                // bare limb. Never mistake an arm's own cuffs for an obstacle.
                hipSurface[p] = hipL >= 0 && IsDescendantOf(b,rootIdx) &&
                    !IsDescendantOf(b,shL) && !IsDescendantOf(b,shR) &&
                    !IsDescendantOf(b,chestIdx) && !IsDescendantOf(b,hipR);
                string bn = originalRig[b].Name;
                string low = bn.ToLowerInvariant();
                if (IsLooseSimulatedOrPropName(low)) continue;

                // Forearm + attached puffed/armored sleeve cuffs (children of Elbow_L/R, excluding Wrist_L/R subtree)
                if (elL >= 0 && IsDescendantOf(b, elL) && !IsDescendantOf(b, wrL))
                {
                    roleTag[p] = 5;
                    continue;
                }
                if (elR >= 0 && IsDescendantOf(b, elR) && !IsDescendantOf(b, wrR))
                {
                    roleTag[p] = 6;
                    continue;
                }

                // Upper arm core/tight sleeve (Shoulder_L/R & ShoulderPart* twist helpers, excluding draped cloth)
                if (!low.Contains("cloth") && !low.Contains("armor"))
                {
                    if (shL >= 0 && IsDescendantOf(b, shL) && !IsDescendantOf(b, elL))
                    {
                        roleTag[p] = 3;
                        continue;
                    }
                    if (shR >= 0 && IsDescendantOf(b, shR) && !IsDescendantOf(b, elR))
                    {
                        roleTag[p] = 4;
                        continue;
                    }
                }

                // Core glutes / pelvis (tight bodysuit, pants, skin; excludes cloth/skirt/blet/belt/armor)
                if (!low.Contains("cloth") && !low.Contains("cltoh") && !low.Contains("blet") &&
                    !low.Contains("belt") && !low.Contains("armor") && !low.Contains("armour") && !low.Contains("dress"))
                {
                    if (bn == "Root_M" || bn == "Hip_M" || bn == "Pelvis" ||
                        bn.StartsWith("Butt_", StringComparison.Ordinal))
                    {
                        roleTag[p] = 1;
                        continue;
                    }
                    if (hipL >= 0 && (b == hipL || bn.StartsWith("HipPart", StringComparison.Ordinal) && bn.EndsWith("_L", StringComparison.Ordinal)))
                    {
                        roleTag[p] = 7;
                        continue;
                    }
                    if (hipR >= 0 && (b == hipR || bn.StartsWith("HipPart", StringComparison.Ordinal) && bn.EndsWith("_R", StringComparison.Ordinal)))
                    {
                        roleTag[p] = 8;
                        continue;
                    }
                    if (knL >= 0 && (b == knL || bn.StartsWith("KneePart", StringComparison.Ordinal) && bn.EndsWith("_L", StringComparison.Ordinal)))
                    {
                        roleTag[p] = 9;
                        continue;
                    }
                    if (knR >= 0 && (b == knR || bn.StartsWith("KneePart", StringComparison.Ordinal) && bn.EndsWith("_R", StringComparison.Ordinal)))
                    {
                        roleTag[p] = 10;
                        continue;
                    }
                    if (bn == "Spine1_M" || bn == "Spine2_M" || bn == "Chest_M" || bn == "Scapula_L" || bn == "Scapula_R")
                    {
                        roleTag[p] = 2;
                        continue;
                    }
                }
            }

            Vector3 pRoot = rootIdx >= 0 ? (Vector3)originalRig[rootIdx].Rest.GetColumn(3) : new Vector3(0f, 1.05f, -0.01f);
            Vector3 pChest = chestIdx >= 0 ? (Vector3)originalRig[chestIdx].Rest.GetColumn(3) : pRoot + new Vector3(0f, 0.35f, 0f);
            Vector3 pNeck = neckIdx >= 0 ? (Vector3)originalRig[neckIdx].Rest.GetColumn(3) : pChest + new Vector3(0f, 0.18f, -0.05f);
            Vector3 pShL = shL >= 0 ? (Vector3)originalRig[shL].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pShR = shR >= 0 ? (Vector3)originalRig[shR].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pElL = elL >= 0 ? (Vector3)originalRig[elL].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pElR = elR >= 0 ? (Vector3)originalRig[elR].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pWrL = wrL >= 0 ? (Vector3)originalRig[wrL].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pWrR = wrR >= 0 ? (Vector3)originalRig[wrR].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pHipL = hipL >= 0 ? (Vector3)originalRig[hipL].Rest.GetColumn(3) : pRoot + new Vector3(-0.08f, -0.06f, 0f);
            Vector3 pHipR = hipR >= 0 ? (Vector3)originalRig[hipR].Rest.GetColumn(3) : pRoot + new Vector3(0.08f, -0.06f, 0f);
            Vector3 pKnL = knL >= 0 ? (Vector3)originalRig[knL].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pKnR = knR >= 0 ? (Vector3)originalRig[knR].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pAkL = akL >= 0 ? (Vector3)originalRig[akL].Rest.GetColumn(3) : Vector3.zero;
            Vector3 pAkR = akR >= 0 ? (Vector3)originalRig[akR].Rest.GetColumn(3) : Vector3.zero;

            var gluteExtents = new List<float>(256);
            var backExtents = new List<float>(256);
            var uArmSamples = new List<float>(256);
            var fArmSamples = new List<float>(512);
            var thighSamples = new List<float>(256);
            var calfSamples = new List<float>(256);

            float hipAvgY = 0.5f * (pHipL.y + pHipR.y);
            int step = verts.Length > 12000 ? 2 : 1;
            for (int i = 0; i < verts.Length; i += step)
            {
                BoneWeight bw = weights[i];
                byte r0 = bw.boneIndex0 < roleTag.Length ? roleTag[bw.boneIndex0] : (byte)0;
                byte r1 = bw.boneIndex1 < roleTag.Length ? roleTag[bw.boneIndex1] : (byte)0;
                byte r2 = bw.boneIndex2 < roleTag.Length ? roleTag[bw.boneIndex2] : (byte)0;
                byte r3 = bw.boneIndex3 < roleTag.Length ? roleTag[bw.boneIndex3] : (byte)0;

                float SumRole(byte targetA, byte targetB = 255)
                {
                    float s = 0f;
                    if (r0 == targetA || r0 == targetB) s += bw.weight0;
                    if (r1 == targetA || r1 == targetB) s += bw.weight1;
                    if (r2 == targetA || r2 == targetB) s += bw.weight2;
                    if (r3 == targetA || r3 == targetB) s += bw.weight3;
                    return s;
                }

                Vector3 v = verts[i];

                if (v.x < pHipL.x - .068f && bw.weight0 > .5f &&
                    bw.boneIndex0 < hipSurface.Length && hipSurface[bw.boneIndex0])
                    IncludeHipSurface(v,pHipL,palette[bw.boneIndex0]);

                // Posterior glute surface (includes Hip_L/R upper gluteal blend!)
                float gluteW = SumRole(1) + SumRole(7, 8) * 0.85f;
                if (gluteW >= 0.50f && v.y >= hipAvgY - 0.14f && v.y <= pRoot.y + 0.05f &&
                    Mathf.Abs(v.x) <= 0.19f && v.z < pRoot.z - 0.04f)
                {
                    float ext = pRoot.z - v.z;
                    if (ext <= 0.23f) gluteExtents.Add(ext);
                }

                // Posterior upper back
                if (SumRole(2) >= 0.50f && v.y >= pChest.y - 0.12f && v.y <= pNeck.y &&
                    Mathf.Abs(v.x) <= 0.16f && v.z < pChest.z - 0.03f)
                {
                    float ext = pChest.z - v.z;
                    if (ext <= 0.17f) backExtents.Add(ext);
                }

                // Forearm + puffed sleeve
                if (elL >= 0 && wrL >= 0 && SumRole(5) >= 0.45f)
                {
                    float d = DistancePointSegment(v, pElL, pWrL, out float t);
                    if (t >= 0.10f && t <= 0.88f && d <= 0.088f) fArmSamples.Add(d);
                }
                else if (elR >= 0 && wrR >= 0 && SumRole(6) >= 0.45f)
                {
                    float d = DistancePointSegment(v, pElR, pWrR, out float t);
                    if (t >= 0.10f && t <= 0.88f && d <= 0.088f) fArmSamples.Add(d);
                }

                // Upper arm
                if (shL >= 0 && elL >= 0 && SumRole(3) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pShL, pElL, out float t);
                    if (t >= 0.18f && t <= 0.86f && d <= 0.075f) uArmSamples.Add(d);
                }
                else if (shR >= 0 && elR >= 0 && SumRole(4) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pShR, pElR, out float t);
                    if (t >= 0.18f && t <= 0.86f && d <= 0.075f) uArmSamples.Add(d);
                }

                // Thigh & Calf
                if (hipL >= 0 && knL >= 0 && SumRole(7) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pHipL, pKnL, out float t);
                    if (t >= 0.22f && t <= 0.85f && d <= 0.135f) thighSamples.Add(d);
                }
                else if (hipR >= 0 && knR >= 0 && SumRole(8) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pHipR, pKnR, out float t);
                    if (t >= 0.22f && t <= 0.85f && d <= 0.135f) thighSamples.Add(d);
                }

                if (knL >= 0 && akL >= 0 && SumRole(9) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pKnL, pAkL, out float t);
                    if (t >= 0.15f && t <= 0.85f && d <= 0.090f) calfSamples.Add(d);
                }
                else if (knR >= 0 && akR >= 0 && SumRole(10) >= 0.50f)
                {
                    float d = DistancePointSegment(v, pKnR, pAkR, out float t);
                    if (t >= 0.15f && t <= 0.85f && d <= 0.090f) calfSamples.Add(d);
                }
            }

            if (gluteExtents.Count >= 12)
            {
                gluteExtents.Sort();
                int idx95 = Mathf.Clamp((int)(gluteExtents.Count * 0.95f), 0, gluteExtents.Count - 1);
                bodySurface.GluteBackExtent = Mathf.Max(bodySurface.GluteBackExtent, Mathf.Clamp(gluteExtents[idx95], 0.105f, 0.205f));
            }
            if (backExtents.Count >= 12)
            {
                backExtents.Sort();
                int idx90 = Mathf.Clamp((int)(backExtents.Count * 0.90f), 0, backExtents.Count - 1);
                bodySurface.UpperBackExtent = Mathf.Max(bodySurface.UpperBackExtent, Mathf.Clamp(backExtents[idx90], 0.076f, 0.140f));
            }
            if (uArmSamples.Count >= 12)
                bodySurface.UpperArmRadius = Mathf.Max(bodySurface.UpperArmRadius, Percentile85(uArmSamples, bodySurface.UpperArmRadius, 0.029f, 0.062f));
            if (fArmSamples.Count >= 12)
                bodySurface.ForearmRadius = Mathf.Max(bodySurface.ForearmRadius, Percentile85(fArmSamples, bodySurface.ForearmRadius, 0.025f, 0.072f));
            if (thighSamples.Count >= 12)
            {
                thighSamples.Sort();
                int idx90 = Mathf.Clamp((int)(thighSamples.Count * 0.90f), 0, thighSamples.Count - 1);
                bodySurface.ThighRadius = Mathf.Max(bodySurface.ThighRadius, Mathf.Clamp(thighSamples[idx90], 0.064f, 0.115f));
            }
            if (calfSamples.Count >= 12)
                bodySurface.CalfRadius = Mathf.Max(bodySurface.CalfRadius, Percentile85(calfSamples, bodySurface.CalfRadius, 0.045f, 0.076f));
        }

        // Keep a sparse outer profile in the source pose. The selected
        // vertices follow their own joints even when a pocket swings.
        private SurfaceSample[] hipPoints;
        private void IncludeHipSurface(Vector3 v,Vector3 hip,int bone)
        {
            var d=v-hip;
            if (d.x < -.235f || d.y < -.32f || d.y >= .16f || Mathf.Abs(d.z) >= .20f) return;
            int row=Mathf.Clamp((int)((d.y+.32f)*31.25f),0,14);
            int col=Mathf.Clamp((int)((d.z+.20f)*30f),0,11);
            if (hipPoints == null) hipPoints=new SurfaceSample[180];
            ref var sample=ref hipPoints[row*12+col];
            if (sample.Valid && sample.Score <= v.x) return;
            sample.Bone=bone;
            sample.Local=originalRig[bone].Bind.MultiplyPoint3x4(v);
            sample.Score=v.x;
            sample.Valid=true;
        }

        // Sample heel, toe and both edges of the actual rendered shoe.
        // Ignore loose panels and ambiguous mixed weights. A stance correction
        // is allowed only if an actual point on the sole is below the surface.
        internal struct SurfaceSample
        {
            internal int Bone;
            internal float Score;
            internal Vector3 Local;
            internal bool Valid;
        }
        internal const int SoleDirections = 9;
        internal SurfaceSample[] SolePoints { get; private set; }

        private void IncludeSole(int bone, Vector3 v)
        {
            string name = originalRig[bone].Name;
            bool left = name == "Ankle_L" || name == "Toes_L" || name == "Foot_L";
            if (!left && name != "Ankle_R" && name != "Toes_R" && name != "Foot_R") return;
            if (SolePoints == null) SolePoints = new SurfaceSample[SoleDirections * 2];
            for (int k = 0; k < SoleDirections; k++)
            {
                float score = v.y + (k % 3 - 1) * .38f * v.z + (k / 3 - 1) * .33f * v.x;
                ref var point = ref SolePoints[(left ? 0 : SoleDirections) + k];
                if (point.Valid && point.Score <= score) continue;
                point.Bone = bone;
                point.Local = originalRig[bone].Bind.MultiplyPoint3x4(v);
                point.Score = score;
                point.Valid = true;
            }
        }

        private void MeasureBootFloor(Vector3[] verts, BoneWeight[] weights, int[] palette)
        {
            if (originalRig == null || palette == null || weights == null || weights.Length != verts.Length)
                return;

            float ankleMinY = float.PositiveInfinity;
            for (int b = 0; b < originalRig.Length; b++)
            {
                string bn = originalRig[b].Name;
                if (bn == "Ankle_L" || bn == "Ankle_R" || bn == "Foot_L" || bn == "Foot_R")
                {
                    float ay = originalRig[b].Rest.m13;
                    if (ay < ankleMinY) ankleMinY = ay;
                }
            }
            if (float.IsInfinity(ankleMinY)) ankleMinY = 0.19f;

            var isFootPalette = new bool[palette.Length];
            bool anyFootBone = false;
            for (int p = 0; p < palette.Length; p++)
            {
                int bIdx = palette[p];
                if (bIdx < 0 || bIdx >= originalRig.Length) continue;
                if (originalRig[bIdx].Rest.lossyScale.sqrMagnitude < 0.05f) continue;

                string low = originalRig[bIdx].Name.ToLowerInvariant();
                if (low.Contains("rod") || low.Contains("amulet") || low.Contains("fan") ||
                    low.Contains("shanzi") || low.Contains("weapon") || low.Contains("gun") ||
                    low.Contains("sword") || low.Contains("scabbard") || low.Contains("holster"))
                    continue;

                int cur = bIdx;
                while (cur >= 0)
                {
                    string cn = originalRig[cur].Name;
                    if (cn == "Ankle_L" || cn == "Ankle_R" || cn == "Toes_L" || cn == "Toes_R" ||
                        cn == "Foot_L" || cn == "Foot_R")
                    {
                        isFootPalette[p] = true;
                        anyFootBone = true;
                        break;
                    }
                    cur = originalRig[cur].Parent;
                }
            }
            if (!anyFootBone) return;

            float minY = bodyBootFloorY;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                if (v.y > ankleMinY + 0.02f || v.y < ankleMinY - 0.24f) continue;
                if (Mathf.Abs(v.x) > 0.30f || Mathf.Abs(v.z) > 0.30f) continue;

                BoneWeight bw = weights[i];
                if (bw.weight0 >= .995f && bw.boneIndex0 < isFootPalette.Length && isFootPalette[bw.boneIndex0])
                    IncludeSole(palette[bw.boneIndex0], v);
                if (v.y >= minY) continue;
                float footW = 0f;
                if (bw.boneIndex0 < isFootPalette.Length && isFootPalette[bw.boneIndex0]) footW += bw.weight0;
                if (bw.boneIndex1 < isFootPalette.Length && isFootPalette[bw.boneIndex1]) footW += bw.weight1;
                if (bw.boneIndex2 < isFootPalette.Length && isFootPalette[bw.boneIndex2]) footW += bw.weight2;
                if (bw.boneIndex3 < isFootPalette.Length && isFootPalette[bw.boneIndex3]) footW += bw.weight3;
                if (footW >= 0.45f)
                    minY = v.y;
            }
            if (!float.IsInfinity(minY))
                bodyBootFloorY = Mathf.Clamp(minY, -0.02f, 0.26f);
        }

        private void MeasureTorsoEnvelope(Vector3[] verts)
        {
            int shL = -1, shR = -1, root = -1;
            for (int i = 0; i < originalRig.Length; i++)
            {
                string n = originalRig[i].Name;
                if (n == "Shoulder_L") shL = i;
                else if (n == "Shoulder_R") shR = i;
                else if (n == "Root_M") root = i;
            }
            if (shL < 0 || shR < 0) return;
            Vector3 pL = originalRig[shL].Rest.GetColumn(3);
            Vector3 pR = originalRig[shR].Rest.GetColumn(3);
            Vector3 pRoot = root >= 0 ? (Vector3)originalRig[root].Rest.GetColumn(3) : new Vector3(0f, pL.y - 0.50f, pL.z);
            float shY = 0.5f * (pL.y + pR.y);
            float shZ = 0.5f * (pL.z + pR.z);
            float halfShoulder = Mathf.Max(0.09f, 0.5f * Mathf.Abs(pR.x - pL.x));
            float maxChestZ = -999f;
            float maxRibAbsX = 0f;
            int step = verts.Length > 8000 ? 2 : 1;
            for (int i = 0; i < verts.Length; i += step)
            {
                Vector3 v = verts[i];
                if (v.y >= shY - 0.32f && v.y <= shY - 0.02f && Mathf.Abs(v.x) <= halfShoulder + 0.055f)
                {
                    if (v.z > maxChestZ) maxChestZ = v.z;
                }
                if (v.y >= pRoot.y + 0.05f && v.y <= shY - 0.04f && v.z >= shZ - 0.14f && v.z <= shZ + 0.24f)
                {
                    float ax = Mathf.Abs(v.x);
                    if (ax <= halfShoulder + 0.050f && ax > maxRibAbsX) maxRibAbsX = ax;
                }
            }
            if (maxChestZ > -10f)
                bodyChestClearance = Mathf.Clamp(maxChestZ - shZ, 0.12f, 0.34f);
            if (maxRibAbsX > 0.06f)
                bodyTorsoHalfWidth = Mathf.Clamp(maxRibAbsX, 0.095f, 0.220f);
        }
    }
}
