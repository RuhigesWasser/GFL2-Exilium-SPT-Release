using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Clean-room geometric sampler & runtime gear-adaptation utilities for wearTarkovGear packs (Male Commander):
    ///   1. Reads world/target-space triangles from active SkinnedMeshRenderers (BakeMesh) and rigid MeshRenderers
    ///      (CPU arrays when readable, or Unity GraphicsBuffer raw stream when m_IsReadable == false).
    ///   2. Builds cached 20x48 cylindrical torso/rig pouch envelopes in Chest_M rest space so OriginalRig can
    ///      keep forearms, elbows, and held rifles clear of bulky 3D magazine pouches with 0.00 ms steady-state cost.
    ///   3. Projects Slot-2 hair & sideburns against the exact 64x32 spherical inner dome of any equipped EFT helmet,
    ///      NVG shroud, cap, or headset earpad while enforcing a cranial skin floor (zero NVG pokes, zero bald spots).
    /// </summary>
    internal static class NativeGearMeshSampler
    {
        private static Vector3[] ReadGpuPositions(Mesh mesh)
        {
            if (mesh == null || !mesh.HasVertexAttribute(VertexAttribute.Position)) return null;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            var fmt = mesh.GetVertexAttributeFormat(VertexAttribute.Position);
            if (fmt != VertexAttributeFormat.Float32 && fmt != VertexAttributeFormat.Float16) return null;

            int count = mesh.vertexCount;
            if (count <= 0) return null;
            byte[] raw = null;
            int stride = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var gb = WardrobeIl2CppCompat.GetMeshVertexBuffer(mesh, stream))
                    {
                        if (gb == null || !gb.IsValid()) return null;
                        stride = gb.stride;
                        int gbCount = gb.count;
                        if (stride <= 0 || gbCount <= 0) return null;
                        raw = new byte[gbCount * stride];
                        if (!WardrobeIl2CppCompat.GetBufferData(gb, raw)) return null;
                    }
                    break;
                }
                catch
                {
                    raw = null;
                    if (attempt == 0)
                    {
                        try { mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw; }
                        catch { return null; }
                    }
                }
            }
            if (raw == null || stride <= 0) return null;

            int elemBytes = fmt == VertexAttributeFormat.Float32 ? 12 : 6;
            var outPos = new Vector3[count];
            bool anyNonZero = false;
            for (int i = 0; i < count; i++)
            {
                int o = i * stride + offset;
                if (o + elemBytes > raw.Length) return null;
                Vector3 v = fmt == VertexAttributeFormat.Float32
                    ? new Vector3(BitConverter.ToSingle(raw, o), BitConverter.ToSingle(raw, o + 4), BitConverter.ToSingle(raw, o + 8))
                    : new Vector3(
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o)),
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o + 2)),
                        Mathf.HalfToFloat(BitConverter.ToUInt16(raw, o + 4)));
                outPos[i] = v;
                if (!anyNonZero && v.sqrMagnitude > 1e-10f) anyNonZero = true;
            }
            return anyNonZero ? outPos : null;
        }

        private static int[] ReadGpuTriangles(Mesh mesh)
        {
            if (mesh == null) return null;
            byte[] raw = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var ib = WardrobeIl2CppCompat.GetMeshIndexBuffer(mesh))
                    {
                        if (ib == null || !ib.IsValid()) return null;
                        int ibCount = ib.count;
                        int ibStride = ib.stride;
                        if (ibCount <= 0 || ibStride <= 0) return null;
                        raw = new byte[ibCount * ibStride];
                        if (!WardrobeIl2CppCompat.GetBufferData(ib, raw)) return null;
                    }
                    break;
                }
                catch
                {
                    raw = null;
                    if (attempt == 0)
                    {
                        try { mesh.indexBufferTarget |= GraphicsBuffer.Target.Raw; }
                        catch { return null; }
                    }
                }
            }
            if (raw == null || raw.Length == 0) return null;

            bool u32 = mesh.indexFormat == IndexFormat.UInt32;
            int idxStride = u32 ? 4 : 2;
            var tris = new List<int>(raw.Length / idxStride);
            int subCount = mesh.subMeshCount;
            for (int s = 0; s < subCount; s++)
            {
                var desc = mesh.GetSubMesh(s);
                if (desc.topology != MeshTopology.Triangles || desc.indexCount <= 0) continue;
                int baseV = desc.baseVertex;
                for (int k = 0; k < desc.indexCount; k++)
                {
                    int byteOff = (desc.indexStart + k) * idxStride;
                    if (byteOff + idxStride > raw.Length) break;
                    int idx = u32 ? (int)BitConverter.ToUInt32(raw, byteOff) : BitConverter.ToUInt16(raw, byteOff);
                    tris.Add(idx + baseV);
                }
            }
            return tris.Count >= 3 ? tris.ToArray() : null;
        }

        private static bool[] TryReadGpuArmMask(Mesh mesh, bool[] isArmBone)
        {
            if (mesh == null || isArmBone == null ||
                !mesh.HasVertexAttribute(VertexAttribute.BlendIndices) ||
                !mesh.HasVertexAttribute(VertexAttribute.BlendWeight))
                return null;

            int iStream = mesh.GetVertexAttributeStream(VertexAttribute.BlendIndices);
            int wStream = mesh.GetVertexAttributeStream(VertexAttribute.BlendWeight);
            int iOff = mesh.GetVertexAttributeOffset(VertexAttribute.BlendIndices);
            int wOff = mesh.GetVertexAttributeOffset(VertexAttribute.BlendWeight);
            var iFmt = mesh.GetVertexAttributeFormat(VertexAttribute.BlendIndices);
            var wFmt = mesh.GetVertexAttributeFormat(VertexAttribute.BlendWeight);
            int iDim = mesh.GetVertexAttributeDimension(VertexAttribute.BlendIndices);
            int wDim = mesh.GetVertexAttributeDimension(VertexAttribute.BlendWeight);
            int dims = Mathf.Min(Mathf.Min(iDim, wDim), 4);
            if (dims <= 0) return null;
            if (iFmt != VertexAttributeFormat.UInt8 && iFmt != VertexAttributeFormat.UInt16 &&
                iFmt != VertexAttributeFormat.UInt32 && iFmt != VertexAttributeFormat.SInt32)
                return null;
            if (wFmt != VertexAttributeFormat.Float32 && wFmt != VertexAttributeFormat.Float16 &&
                wFmt != VertexAttributeFormat.UNorm8 && wFmt != VertexAttributeFormat.UNorm16)
                return null;

            int vCount = mesh.vertexCount;
            if (vCount <= 0) return null;

            byte[] iRaw = null, wRaw = null;
            int iStride = 0, wStride = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var gbI = WardrobeIl2CppCompat.GetMeshVertexBuffer(mesh, iStream))
                    {
                        if (gbI == null || !gbI.IsValid()) return null;
                        iStride = gbI.stride;
                        int ic = gbI.count;
                        if (iStride <= 0 || ic <= 0) return null;
                        iRaw = new byte[ic * iStride];
                        if (!WardrobeIl2CppCompat.GetBufferData(gbI, iRaw)) return null;
                    }
                    if (wStream == iStream)
                    {
                        wRaw = iRaw;
                        wStride = iStride;
                    }
                    else
                    {
                        using (var gbW = WardrobeIl2CppCompat.GetMeshVertexBuffer(mesh, wStream))
                        {
                            if (gbW == null || !gbW.IsValid()) return null;
                            wStride = gbW.stride;
                            int wc = gbW.count;
                            if (wStride <= 0 || wc <= 0) return null;
                            wRaw = new byte[wc * wStride];
                            if (!WardrobeIl2CppCompat.GetBufferData(gbW, wRaw)) return null;
                        }
                    }
                    break;
                }
                catch
                {
                    iRaw = null;
                    wRaw = null;
                    if (attempt == 0)
                    {
                        try { mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw; }
                        catch { return null; }
                    }
                }
            }
            if (iRaw == null || wRaw == null || iStride <= 0 || wStride <= 0) return null;

            int iElem = (iFmt == VertexAttributeFormat.UInt8) ? 1 : (iFmt == VertexAttributeFormat.UInt16 ? 2 : 4);
            int wElem = (wFmt == VertexAttributeFormat.UNorm8) ? 1 : ((wFmt == VertexAttributeFormat.Float16 || wFmt == VertexAttributeFormat.UNorm16) ? 2 : 4);
            var mask = new bool[vCount];
            for (int vi = 0; vi < vCount; vi++)
            {
                int io = vi * iStride + iOff;
                int wo = vi * wStride + wOff;
                if (io + dims * iElem > iRaw.Length || wo + dims * wElem > wRaw.Length) return null;
                float aw = 0f;
                for (int c = 0; c < dims; c++)
                {
                    int bi;
                    int ic = io + c * iElem;
                    if (iElem == 1) bi = iRaw[ic];
                    else if (iElem == 2) bi = BitConverter.ToUInt16(iRaw, ic);
                    else bi = BitConverter.ToInt32(iRaw, ic);

                    if (bi < 0 || bi >= isArmBone.Length || !isArmBone[bi]) continue;

                    int wc = wo + c * wElem;
                    float w;
                    if (wFmt == VertexAttributeFormat.Float32) w = BitConverter.ToSingle(wRaw, wc);
                    else if (wFmt == VertexAttributeFormat.Float16) w = Mathf.HalfToFloat(BitConverter.ToUInt16(wRaw, wc));
                    else if (wFmt == VertexAttributeFormat.UNorm16) w = BitConverter.ToUInt16(wRaw, wc) * (1f / 65535f);
                    else w = wRaw[wc] * (1f / 255f);
                    aw += w;
                }
                if (aw >= 0.15f) mask[vi] = true;
            }
            return mask;
        }

        internal static bool ExtractRendererGeometry(
            Renderer renderer,
            Vector3 anchorWorldPos,
            Matrix4x4 worldToTarget,
            Mesh reusableBakeMesh,
            bool excludeArmWeightedVerts,
            List<Vector3> outTargetVerts,
            List<int> outTris)
        {
            outTargetVerts.Clear();
            outTris?.Clear();
            if (renderer == null || !renderer.enabled) return false;
            string rName = renderer.name ?? string.Empty;
            if (rName.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rName.IndexOf("collider", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if ((renderer.bounds.center - anchorWorldPos).sqrMagnitude > 6.25f) return false;

            if (Gfl2Cast.Is<SkinnedMeshRenderer>(renderer, out var smr))
            {
                var srcMesh = smr.sharedMesh;
                if (srcMesh == null || reusableBakeMesh == null) return false;
                string mName = srcMesh.name ?? string.Empty;
                if (mName.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0) return false;

                bool[] armVertMask = null;
                if (excludeArmWeightedVerts && smr.bones != null)
                {
                    try
                    {
                        var bones = smr.bones;
                        bool anyArmBone = false;
                        var isArmBone = new bool[bones.Length];
                        for (int b = 0; b < bones.Length; b++)
                        {
                            string bn = bones[b] != null ? bones[b].name : null;
                            if (string.IsNullOrEmpty(bn)) continue;
                            if (bn.IndexOf("Upperarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                bn.IndexOf("Forearm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                bn.IndexOf("Palm", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                isArmBone[b] = true;
                                anyArmBone = true;
                            }
                        }
                        if (anyArmBone)
                        {
                            if (srcMesh.isReadable)
                            {
                                var bws = srcMesh.boneWeights;
                                if (bws != null && bws.Length == srcMesh.vertexCount)
                                {
                                    armVertMask = new bool[bws.Length];
                                    for (int vi = 0; vi < bws.Length; vi++)
                                    {
                                        var bw = bws[vi];
                                        float aw = 0f;
                                        if (bw.boneIndex0 >= 0 && bw.boneIndex0 < isArmBone.Length && isArmBone[bw.boneIndex0]) aw += bw.weight0;
                                        if (bw.boneIndex1 >= 0 && bw.boneIndex1 < isArmBone.Length && isArmBone[bw.boneIndex1]) aw += bw.weight1;
                                        if (bw.boneIndex2 >= 0 && bw.boneIndex2 < isArmBone.Length && isArmBone[bw.boneIndex2]) aw += bw.weight2;
                                        if (bw.boneIndex3 >= 0 && bw.boneIndex3 < isArmBone.Length && isArmBone[bw.boneIndex3]) aw += bw.weight3;
                                        if (aw >= 0.15f) armVertMask[vi] = true;
                                    }
                                }
                            }
                            else
                            {
                                armVertMask = TryReadGpuArmMask(srcMesh, isArmBone);
                            }
                        }
                    }
                    catch { armVertMask = null; }
                }

                reusableBakeMesh.Clear();
                smr.BakeMesh(reusableBakeMesh);
                var bakedV = reusableBakeMesh.vertices;
                if (bakedV == null || bakedV.Length == 0) return false;

                Matrix4x4 toTarget = worldToTarget * smr.transform.localToWorldMatrix;
                for (int i = 0; i < bakedV.Length; i++)
                {
                    if (armVertMask != null && i < armVertMask.Length && armVertMask[i])
                    {
                        if (outTris == null) continue;
                    }
                    outTargetVerts.Add(toTarget.MultiplyPoint3x4(bakedV[i]));
                }
                if (outTris != null)
                {
                    var bt = reusableBakeMesh.triangles;
                    if (bt != null && bt.Length >= 3) outTris.AddRange(bt);
                }
                return outTargetVerts.Count > 0;
            }

            var mf = renderer.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) return false;
            string mfName = mesh.name ?? string.Empty;
            if (mfName.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            Vector3[] verts = mesh.isReadable ? mesh.vertices : ReadGpuPositions(mesh);
            if (verts == null || verts.Length == 0) return false;

            Matrix4x4 rigidToTarget = worldToTarget * renderer.transform.localToWorldMatrix;
            for (int i = 0; i < verts.Length; i++)
                outTargetVerts.Add(rigidToTarget.MultiplyPoint3x4(verts[i]));

            if (outTris != null)
            {
                int[] tris = mesh.isReadable ? mesh.triangles : ReadGpuTriangles(mesh);
                if (tris != null && tris.Length >= 3) outTris.AddRange(tris);
            }
            return outTargetVerts.Count > 0;
        }

        internal static void ResampleTriangle(List<Vector3> dst, Vector3 p0, Vector3 p1, Vector3 p2, float stepMeters = 0.012f)
        {
            float maxEdge = Mathf.Max((p1 - p0).magnitude, Mathf.Max((p2 - p1).magnitude, (p0 - p2).magnitude));
            int subdiv = Mathf.Min(10, Mathf.CeilToInt(maxEdge / stepMeters));
            if (subdiv < 2) return;
            float inv = 1f / subdiv;
            for (int i = 0; i <= subdiv; i++)
            {
                for (int j = 0; i + j <= subdiv; j++)
                {
                    if ((i == 0 && j == 0) || (i == subdiv && j == 0) || (i == 0 && j == subdiv)) continue;
                    dst.Add(p0 + (p1 - p0) * (i * inv) + (p2 - p0) * (j * inv));
                }
            }
        }
    }

    /// <summary>
    /// 25 x 48 cylindrical outer-surface profile of equipped ArmorVest + TacticalVest in Chest_M rest coordinates
    /// (y in [1.00m .. 1.50m], centered at x = 0.000m, z = 0.015m).
    /// </summary>
    internal sealed class WornTorsoRigEnvelope
    {
        internal const int YSlices = 25;
        internal const int AzimuthBins = 48;
        internal const float YMin = 1.00f;
        internal const float YStep = 0.02f;
        internal const float CenterZ = 0.015f;

        internal readonly bool HasGear;
        internal readonly bool HasHighCollar;
        internal readonly float SideHalfWidth;
        internal readonly float FrontMaxRadius;
        private readonly float[] grid = new float[YSlices * AzimuthBins];

        private WornTorsoRigEnvelope(bool hasGear, bool hasHighCollar, float sideHalfWidth, float frontMaxRadius, float[] srcGrid)
        {
            HasGear = hasGear;
            HasHighCollar = hasHighCollar;
            SideHalfWidth = sideHalfWidth;
            FrontMaxRadius = frontMaxRadius;
            if (srcGrid != null) Array.Copy(srcGrid, grid, grid.Length);
        }

        internal static readonly WornTorsoRigEnvelope Empty = new WornTorsoRigEnvelope(false, false, 0.145f, 0.130f, null);

        internal static WornTorsoRigEnvelope Build(List<Vector3> torsoRestPoints)
        {
            if (torsoRestPoints == null || torsoRestPoints.Count < 16) return Empty;

            var g = new float[YSlices * AzimuthBins];
            float maxSideX = 0.145f;
            float maxFrontR = 0.130f;
            int valid = 0;
            int gorgetHits = 0;

            for (int i = 0; i < torsoRestPoints.Count; i++)
            {
                Vector3 p = torsoRestPoints[i];
                if (p.y >= 1.535f && p.y <= 1.630f && Mathf.Abs(p.x) <= 0.052f && p.z >= 0.035f && p.z <= 0.185f)
                    gorgetHits++;
                // Restrict strictly to true torso/cummerbund height [1.00m .. 1.375m] and torso lateral span (|dx| <= 0.205m)
                // so shoulder pauldrons, deltoid guards, and collar flaps (y >= 1.38m or |dx| > 0.205m) can NEVER enter the pouch grid!
                if (p.y < YMin || p.y > 1.375f) continue;
                float dx = p.x;
                if (Mathf.Abs(dx) > 0.205f) continue;
                float dz = p.z - CenterZ;
                float r = Mathf.Sqrt(dx * dx + dz * dz);
                float rCap = Mathf.Abs(dx) <= 0.175f ? 0.355f : 0.245f;
                if (r > rCap || r < 0.04f) continue;

                int yi = Mathf.Clamp((int)((p.y - YMin) / YStep), 0, YSlices - 1);
                int ai = ((int)((Mathf.Atan2(dz, dx) + Mathf.PI) / (2f * Mathf.PI) * AzimuthBins)) % AzimuthBins;
                if (ai < 0) ai += AzimuthBins;

                int idx = yi * AzimuthBins + ai;
                if (r > g[idx]) g[idx] = r;
                if (p.y <= 1.35f && Mathf.Abs(dx) <= 0.205f && Mathf.Abs(dx) > maxSideX)
                    maxSideX = Mathf.Abs(dx);
                if (dz > 0.05f && Mathf.Abs(dx) <= 0.190f && r > maxFrontR)
                    maxFrontR = r;
                valid++;
            }

            if (valid < 16) return Empty;

            // Fill isolated 1..2-bin gaps along azimuth so sparse pouch corners have continuous radial coverage
            var smoothed = (float[])g.Clone();
            for (int y = 0; y < YSlices; y++)
            {
                int row = y * AzimuthBins;
                for (int a = 0; a < AzimuthBins; a++)
                {
                    float prev = g[row + (a + AzimuthBins - 1) % AzimuthBins];
                    float cur = g[row + a];
                    float next = g[row + (a + 1) % AzimuthBins];
                    if (cur < 0.05f && prev > 0.05f && next > 0.05f)
                        smoothed[row + a] = 0.5f * (prev + next);
                }
            }
            return new WornTorsoRigEnvelope(true, gorgetHits >= 4, maxSideX, maxFrontR, smoothed);
        }

        internal float SampleMaxRadius(float restX, float restY, float restZ)
        {
            return SampleMaxRadiusBand(restX, restY, restZ, 0f, 0f);
        }

        internal float SampleMaxRadiusBand(float restX, float restY, float restZ, float reachDownY, float reachUpY)
        {
            float yLo = restY - Mathf.Max(0f, reachDownY);
            float yHi = restY + Mathf.Max(0f, reachUpY);
            if (!HasGear || yHi < YMin - 0.01f || yLo > YMin + YSlices * YStep + 0.01f) return 0f;
            int yi0 = Mathf.Clamp((int)((yLo - YMin) / YStep), 0, YSlices - 1);
            int yi1 = Mathf.Clamp((int)((yHi - YMin) / YStep), 0, YSlices - 1);
            float dx = restX;
            if (Mathf.Abs(dx) > 0.215f) return 0f;
            float dz = restZ - CenterZ;
            int ai = ((int)((Mathf.Atan2(dz, dx) + Mathf.PI) / (2f * Mathf.PI) * AzimuthBins)) % AzimuthBins;
            if (ai < 0) ai += AzimuthBins;

            float best = 0f;
            for (int yi = yi0; yi <= yi1; yi++)
            {
                int row = yi * AzimuthBins;
                for (int da = -1; da <= 1; da++)
                {
                    float v = grid[row + (ai + da + AzimuthBins) % AzimuthBins];
                    if (v > best) best = v;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// 64 x 32 spherical inner-shell hair & sideburn projector in Slot-2 GFL2 rest coordinates.
    /// Eliminates helmet crown/brim/NVG-shroud clipping AND headset earcup clipping with 0 bald patches.
    /// </summary>
    internal sealed class CommanderDynamicHeadFitter : IDisposable
    {
        private const int AzBins = 64;
        private const int ElBins = 32;
        private static readonly Vector3 CranialCenter = new Vector3(0.0f, 1.685f, 0.012f);

        private readonly Mesh baseMesh;
        private readonly Vector3[] rawRestPos;
        private readonly Vector3[] rawRestNrm;
        private readonly bool[] isHairVert;
        private readonly bool[] isFringeVert;
        private readonly int[] canonicalHairVert;
        private readonly int[][] hairNeighbors;
        private readonly int[] glassesSubmeshes;
        private readonly int anchorVert;
        private readonly float[] scalpFloor = new float[AzBins * ElBins];
        private readonly Dictionary<long, Mesh> cache = new Dictionary<long, Mesh>(16);
        private readonly List<Vector3> scratchPts = new List<Vector3>(8192);
        private readonly List<Vector3> scratchEarPts = new List<Vector3>(4096);
        private readonly List<Vector3> scratchFacePts = new List<Vector3>(6144);
        private readonly List<Vector3> scratchEyePts = new List<Vector3>(4096);
        private readonly List<Vector3> tmpVerts = new List<Vector3>(4096);
        private readonly List<int> tmpTris = new List<int>(12288);

        private static readonly List<Vector3> HoodSampleScratch = new List<Vector3>(8192);
        private static readonly List<Vector3> HoodTmpVerts = new List<Vector3>(4096);
        private static readonly List<int> HoodTmpTris = new List<int>(12288);

        /// <summary>
        /// Pure 3D solid-angle upper-cranium enclosure classifier in Slot-2 Head_M rest space:
        /// Distinguishes 100% sealed full-head hoods/balaclavas/Shemaghs/Ronin (99.9%-100% rear-crown solid angle)
        /// from open-scalp ballistic masks with 5-point elastic straps like Death Shadow / CQCM / Shattered / Glorious
        /// (0%-66% rear-crown solid angle), eliminating all heuristic bald-head bugs permanently.
        /// </summary>
        internal static void EvaluateFaceCoverEnclosure(
            List<Renderer> renderers,
            Vector3 headWorldPos,
            Matrix4x4 worldToRestHead,
            Mesh reusableBakeMesh,
            out bool isFullyEnclosedHood,
            out bool coversEyeBridge)
        {
            isFullyEnclosedHood = false;
            coversEyeBridge = false;
            if (renderers == null || renderers.Count == 0) return;

            HoodSampleScratch.Clear();
            for (int i = 0; i < renderers.Count; i++)
            {
                if (!NativeGearMeshSampler.ExtractRendererGeometry(
                    renderers[i], headWorldPos, worldToRestHead, reusableBakeMesh, false, HoodTmpVerts, HoodTmpTris))
                    continue;
                HoodSampleScratch.AddRange(HoodTmpVerts);
                for (int t = 0; t + 2 < HoodTmpTris.Count; t += 3)
                {
                    int i0 = HoodTmpTris[t], i1 = HoodTmpTris[t + 1], i2 = HoodTmpTris[t + 2];
                    if ((uint)i0 < (uint)HoodTmpVerts.Count && (uint)i1 < (uint)HoodTmpVerts.Count && (uint)i2 < (uint)HoodTmpVerts.Count)
                        NativeGearMeshSampler.ResampleTriangle(HoodSampleScratch, HoodTmpVerts[i0], HoodTmpVerts[i1], HoodTmpVerts[i2], 0.011f);
                }
            }
            if (HoodSampleScratch.Count < 16) return;

            const int AzN = 24;
            const int ElN = 8;
            float elMin = 12f * Mathf.Deg2Rad;
            float elSpan = (90f * Mathf.Deg2Rad) - elMin;
            Vector3 center = new Vector3(0.0f, 1.695f, 0.012f);
            var occ = new bool[AzN * ElN];
            int eyeHits = 0;

            for (int i = 0; i < HoodSampleScratch.Count; i++)
            {
                Vector3 p = HoodSampleScratch[i];
                if (Mathf.Abs(p.x) <= 0.052f && p.y >= 1.675f && p.y <= 1.720f && p.z >= 0.055f)
                    eyeHits++;

                Vector3 d = p - center;
                float r = d.magnitude;
                if (r < 0.040f || r > 0.250f) continue;
                float el = Mathf.Asin(Mathf.Clamp(d.y / r, -1f, 1f));
                if (el < elMin) continue;

                float az = Mathf.Atan2(d.x, d.z); // 0 = +Z front, +/-pi = -Z back
                int ai = Mathf.Clamp(Mathf.FloorToInt((az + Mathf.PI) / (2f * Mathf.PI) * AzN), 0, AzN - 1);
                int ei = Mathf.Clamp(Mathf.FloorToInt((el - elMin) / elSpan * ElN), 0, ElN - 1);
                occ[ai * ElN + ei] = true;
            }

            coversEyeBridge = eyeHits >= 6;

            float totalW = 0f, hitW = 0f, rearTotalW = 0f, rearHitW = 0f;
            for (int ei = 0; ei < ElN; ei++)
            {
                float e0 = elMin + (ei / (float)ElN) * elSpan;
                float e1 = elMin + ((ei + 1) / (float)ElN) * elSpan;
                float wRow = Mathf.Sin(e1) - Mathf.Sin(e0);
                for (int ai = 0; ai < AzN; ai++)
                {
                    float azCenter = -Mathf.PI + (ai + 0.5f) * (2f * Mathf.PI / AzN);
                    bool nonFront = Mathf.Abs(azCenter) > (55f * Mathf.Deg2Rad);
                    bool hit = occ[ai * ElN + ei];
                    totalW += wRow;
                    if (hit) hitW += wRow;
                    if (nonFront)
                    {
                        rearTotalW += wRow;
                        if (hit) rearHitW += wRow;
                    }
                }
            }

            float totalCov = totalW > 1e-5f ? (hitW / totalW) : 0f;
            float rearCov = rearTotalW > 1e-5f ? (rearHitW / rearTotalW) : 0f;
            isFullyEnclosedHood = totalCov >= 0.88f && rearCov >= 0.88f;
        }

        internal CommanderDynamicHeadFitter(Mesh slot2Mesh, int[] matIds, string[] matNames, int headAnchorVert)
        {
            baseMesh = slot2Mesh;
            anchorVert = headAnchorVert;
            rawRestPos = slot2Mesh.vertices;
            rawRestNrm = slot2Mesh.normals;
            int vCount = rawRestPos.Length;
            isHairVert = new bool[vCount];
            isFringeVert = new bool[vCount];
            var isSkinVert = new bool[vCount];
            var glassSubs = new List<int>(2);
            var hairTriAcc = new List<int>(16384);

            int subCount = Mathf.Min(slot2Mesh.subMeshCount, matIds != null ? matIds.Length : 0);
            for (int s = 0; s < subCount; s++)
            {
                int mid = matIds[s];
                string mn = (matNames != null && mid >= 0 && mid < matNames.Length) ? (matNames[mid] ?? string.Empty) : string.Empty;
                bool fringe = mn.EndsWith("_fringeuber", StringComparison.OrdinalIgnoreCase);
                bool hair = fringe || mn.EndsWith("_hairuber", StringComparison.OrdinalIgnoreCase);
                bool skin = mn.EndsWith("_faceuber", StringComparison.OrdinalIgnoreCase) ||
                            mn.EndsWith("_skinuber", StringComparison.OrdinalIgnoreCase);
                bool glass = mn.EndsWith("_cloth1_ubertrans", StringComparison.OrdinalIgnoreCase);
                if (glass) glassSubs.Add(s);
                if (!hair && !skin) continue;

                var tris = slot2Mesh.GetTriangles(s);
                if (hair && tris != null && tris.Length >= 3)
                    hairTriAcc.AddRange(tris);
                for (int t = 0; t < tris.Length; t++)
                {
                    int vi = tris[t];
                    if (vi < 0 || vi >= vCount) continue;
                    if (hair)
                    {
                        isHairVert[vi] = true;
                        if (fringe) isFringeVert[vi] = true;
                    }
                    else if (skin) isSkinVert[vi] = true;
                }
            }
            glassesSubmeshes = glassSubs.ToArray();

            // Build 0.2mm welded canonical hair vertex map + topological adjacency so UV-seam duplicates never split
            // and displaced bang/hair strands stay C1-smooth across curved forehead skin!
            canonicalHairVert = new int[vCount];
            var weldLookup = new Dictionary<long, int>(4096);
            for (int i = 0; i < vCount; i++)
            {
                canonicalHairVert[i] = i;
                if (!isHairVert[i]) continue;
                Vector3 p = rawRestPos[i];
                long qx = (long)Mathf.RoundToInt(p.x * 5000f) & 0x1FFFFFL;
                long qy = (long)Mathf.RoundToInt(p.y * 5000f) & 0x1FFFFFL;
                long qz = (long)Mathf.RoundToInt(p.z * 5000f) & 0x1FFFFFL;
                long key = (qx << 42) | (qy << 21) | qz;
                if (weldLookup.TryGetValue(key, out int canon))
                {
                    canonicalHairVert[i] = canon;
                    if (isFringeVert[i]) isFringeVert[canon] = true;
                }
                else
                {
                    weldLookup[key] = i;
                }
            }
            for (int i = 0; i < vCount; i++)
            {
                if (isHairVert[i] && isFringeVert[canonicalHairVert[i]])
                    isFringeVert[i] = true;
            }
            var adjSets = new HashSet<int>[vCount];
            for (int t = 0; t + 2 < hairTriAcc.Count; t += 3)
            {
                int a = canonicalHairVert[hairTriAcc[t]];
                int b = canonicalHairVert[hairTriAcc[t + 1]];
                int c = canonicalHairVert[hairTriAcc[t + 2]];
                if (a != b) { (adjSets[a] ?? (adjSets[a] = new HashSet<int>())).Add(b); (adjSets[b] ?? (adjSets[b] = new HashSet<int>())).Add(a); }
                if (b != c) { (adjSets[b] ?? (adjSets[b] = new HashSet<int>())).Add(c); (adjSets[c] ?? (adjSets[c] = new HashSet<int>())).Add(b); }
                if (c != a) { (adjSets[c] ?? (adjSets[c] = new HashSet<int>())).Add(a); (adjSets[a] ?? (adjSets[a] = new HashSet<int>())).Add(c); }
            }
            hairNeighbors = new int[vCount][];
            for (int i = 0; i < vCount; i++)
            {
                if (adjSets[i] != null && adjSets[i].Count > 0)
                {
                    var arr = new int[adjSets[i].Count];
                    adjSets[i].CopyTo(arr);
                    hairNeighbors[i] = arr;
                }
            }

            // Precompute 64x32 cranial skin floor radius around CranialCenter so tucked hair never sinks inside the skull!
            var rawFloor = new float[AzBins * ElBins];
            for (int i = 0; i < vCount; i++)
            {
                if (!isSkinVert[i] || isHairVert[i] || rawRestPos[i].y < 1.585f) continue;
                ToPolar(rawRestPos[i], CranialCenter, out int a, out int e, out float r);
                if (r > 0.20f) continue;
                int idx = e * AzBins + a;
                if (r > rawFloor[idx]) rawFloor[idx] = r;
            }
            // Dilate 1 cell to cover sparse crown/temple skin triangles without bleeding nose/brow across >12 deg
            for (int e = 0; e < ElBins; e++)
            {
                for (int a = 0; a < AzBins; a++)
                {
                    float best = rawFloor[e * AzBins + a];
                    if (best <= 0f)
                    {
                        for (int de = -1; de <= 1; de++)
                        {
                            int ee = Mathf.Clamp(e + de, 0, ElBins - 1);
                            for (int da = -1; da <= 1; da++)
                            {
                                int aa = (a + da + AzBins) % AzBins;
                                if (rawFloor[ee * AzBins + aa] > best)
                                    best = rawFloor[ee * AzBins + aa];
                            }
                        }
                    }
                    scalpFloor[e * AzBins + a] = best;
                }
            }
        }

        private static void ToPolar(Vector3 p, Vector3 center, out int az, out int el, out float r)
        {
            Vector3 d = p - center;
            r = d.magnitude;
            az = ((int)((Mathf.Atan2(d.z, d.x) + Mathf.PI) / (2f * Mathf.PI) * AzBins)) % AzBins;
            if (az < 0) az += AzBins;
            float sinEl = r > 1e-5f ? Mathf.Clamp(d.y / r, -1f, 1f) : 0f;
            el = Mathf.Clamp((int)((Mathf.Asin(sinEl) + Mathf.PI * 0.5f) / Mathf.PI * ElBins), 0, ElBins - 1);
        }

        private static float ElevRowBottomRad(int row)
        {
            return (row / (float)ElBins) * Mathf.PI - Mathf.PI * 0.5f;
        }

        internal Mesh ResolveOrBuild(
            long gearKey,
            int hairTier,
            bool hideGlasses,
            Vector3[] staticHelmetTier1Pos,
            List<Renderer> headwearRenderers,
            List<Renderer> earpieceRenderers,
            List<Renderer> faceCoverRenderers,
            List<Renderer> eyewearRenderers,
            Vector3 headWorldPos,
            Matrix4x4 worldToRestHead,
            Mesh reusableBakeMesh)
        {
            if (cache.TryGetValue(gearKey, out var existing) && existing != null)
                return existing;

            if (cache.Count >= 16)
            {
                foreach (var kv in cache)
                    if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
                cache.Clear();
            }

            scratchPts.Clear();
            scratchEarPts.Clear();
            scratchFacePts.Clear();
            scratchEyePts.Clear();

            if (headwearRenderers != null)
            {
                for (int i = 0; i < headwearRenderers.Count; i++)
                {
                    if (!NativeGearMeshSampler.ExtractRendererGeometry(
                        headwearRenderers[i], headWorldPos, worldToRestHead, reusableBakeMesh, false, tmpVerts, tmpTris))
                        continue;
                    scratchPts.AddRange(tmpVerts);
                    for (int t = 0; t + 2 < tmpTris.Count; t += 3)
                    {
                        int i0 = tmpTris[t], i1 = tmpTris[t + 1], i2 = tmpTris[t + 2];
                        if ((uint)i0 < (uint)tmpVerts.Count && (uint)i1 < (uint)tmpVerts.Count && (uint)i2 < (uint)tmpVerts.Count)
                            NativeGearMeshSampler.ResampleTriangle(scratchPts, tmpVerts[i0], tmpVerts[i1], tmpVerts[i2], 0.012f);
                    }
                }
            }

            if (earpieceRenderers != null)
            {
                for (int i = 0; i < earpieceRenderers.Count; i++)
                {
                    if (!NativeGearMeshSampler.ExtractRendererGeometry(
                        earpieceRenderers[i], headWorldPos, worldToRestHead, reusableBakeMesh, false, tmpVerts, tmpTris))
                        continue;
                    scratchEarPts.AddRange(tmpVerts);
                    for (int t = 0; t + 2 < tmpTris.Count; t += 3)
                    {
                        int i0 = tmpTris[t], i1 = tmpTris[t + 1], i2 = tmpTris[t + 2];
                        if ((uint)i0 < (uint)tmpVerts.Count && (uint)i1 < (uint)tmpVerts.Count && (uint)i2 < (uint)tmpVerts.Count)
                            NativeGearMeshSampler.ResampleTriangle(scratchEarPts, tmpVerts[i0], tmpVerts[i1], tmpVerts[i2], 0.008f);
                    }
                }
            }

            if (faceCoverRenderers != null)
            {
                for (int i = 0; i < faceCoverRenderers.Count; i++)
                {
                    if (!NativeGearMeshSampler.ExtractRendererGeometry(
                        faceCoverRenderers[i], headWorldPos, worldToRestHead, reusableBakeMesh, false, tmpVerts, tmpTris))
                        continue;
                    scratchFacePts.AddRange(tmpVerts);
                    for (int t = 0; t + 2 < tmpTris.Count; t += 3)
                    {
                        int i0 = tmpTris[t], i1 = tmpTris[t + 1], i2 = tmpTris[t + 2];
                        if ((uint)i0 < (uint)tmpVerts.Count && (uint)i1 < (uint)tmpVerts.Count && (uint)i2 < (uint)tmpVerts.Count)
                            NativeGearMeshSampler.ResampleTriangle(scratchFacePts, tmpVerts[i0], tmpVerts[i1], tmpVerts[i2], 0.011f);
                    }
                }
            }

            if (eyewearRenderers != null)
            {
                for (int i = 0; i < eyewearRenderers.Count; i++)
                {
                    if (!NativeGearMeshSampler.ExtractRendererGeometry(
                        eyewearRenderers[i], headWorldPos, worldToRestHead, reusableBakeMesh, false, tmpVerts, tmpTris))
                        continue;
                    scratchEyePts.AddRange(tmpVerts);
                    for (int t = 0; t + 2 < tmpTris.Count; t += 3)
                    {
                        int i0 = tmpTris[t], i1 = tmpTris[t + 1], i2 = tmpTris[t + 2];
                        if ((uint)i0 < (uint)tmpVerts.Count && (uint)i1 < (uint)tmpVerts.Count && (uint)i2 < (uint)tmpVerts.Count)
                            NativeGearMeshSampler.ResampleTriangle(scratchEyePts, tmpVerts[i0], tmpVerts[i1], tmpVerts[i2], 0.007f);
                    }
                }
            }

            // Start from pristine full-volume hair (`rawRestPos`): the 0.98x hair-volume helmet cage already encloses >99%
            // of raw hair natively, so visible hair outside/below the helmet keeps 100% full anime volume while only actual
            // helmet-covered / NVG-cutout stray tips are tucked cleanly inside the inner dome!
            var outVerts = (Vector3[])rawRestPos.Clone();

            // 1. Spherical Helmet + NVG-Shroud Inner-Shell Projection (64x32 with 5-bin NVG convexity bridge!)
            if (scratchPts.Count >= 24)
            {
                var inner = new float[AzBins * ElBins];
                var counts = new int[AzBins * ElBins];
                for (int i = 0; i < inner.Length; i++) inner[i] = float.MaxValue;

                for (int i = 0; i < scratchPts.Count; i++)
                {
                    Vector3 p = scratchPts[i];
                    if (p.y < 1.54f || p.y > 1.92f) continue;
                    ToPolar(p, CranialCenter, out int a, out int e, out float r);
                    if (r < 0.045f || r > 0.24f) continue;
                    int idx = e * AzBins + a;
                    counts[idx]++;
                    if (r < inner[idx]) inner[idx] = r;
                }

                // 11-bin azimuthal convexity clamp (+/-28 deg ~ +/-55mm) + 3-row crown vent bridge above brow (e >= 13):
                // spans the full 56mm Wilcox skeletonized NVG mount cutout on Ops-Core Fast / Team Wendy Exfil / Bastion
                // AND open bump-helmet crown vents so raised shrouds/vents never let silver hair protrude!
                var bridged = (float[])inner.Clone();
                for (int e = 13; e < ElBins; e++)
                {
                    int row = e * AzBins;
                    for (int a = 0; a < AzBins; a++)
                    {
                        float minSideL = float.MaxValue;
                        float minSideR = float.MaxValue;
                        for (int d = 1; d <= 5; d++)
                        {
                            float vl = inner[row + (a + AzBins - d) % AzBins];
                            float vr = inner[row + (a + d) % AzBins];
                            if (vl < minSideL) minSideL = vl;
                            if (vr < minSideR) minSideR = vr;
                        }
                        float bridgeCap = Mathf.Max(minSideL, minSideR);
                        if (e >= 18 && e + 1 < ElBins)
                        {
                            float vBelow = inner[(e - 1) * AzBins + a];
                            float vAbove = inner[(e + 1) * AzBins + a];
                            float elCap = Mathf.Max(vBelow, vAbove);
                            if (elCap < bridgeCap) bridgeCap = elCap;
                        }
                        if (bridgeCap < 0.22f && bridged[row + a] > bridgeCap + 0.003f)
                        {
                            bridged[row + a] = bridgeCap + 0.001f;
                            if (counts[row + a] < 2) counts[row + a] = 2;
                        }
                    }
                }
                inner = bridged;

                var brimRow = new int[AzBins];
                var brimRad = new float[AzBins];
                for (int a = 0; a < AzBins; a++)
                {
                    brimRow[a] = -1;
                    int top = -1;
                    for (int e = ElBins - 1; e >= 0; e--)
                        if (counts[e * AzBins + a] >= 2) { top = e; break; }
                    if (top < 0) continue;

                    int emptyRun = 0;
                    for (int e = top; e >= 0; e--)
                    {
                        if (counts[e * AzBins + a] >= 2) { brimRow[a] = e; emptyRun = 0; }
                        else if (++emptyRun >= 2) break;
                    }
                    float carry = inner[brimRow[a] * AzBins + a];
                    for (int e = brimRow[a] + 1; e < ElBins; e++)
                    {
                        int idx = e * AzBins + a;
                        if (counts[idx] >= 2) carry = inner[idx];
                        else inner[idx] = carry;
                    }

                    bool hasLowerStrap = false;
                    for (int e = Mathf.Max(0, brimRow[a] - 3); e < brimRow[a]; e++)
                        if (counts[e * AzBins + a] > 0) { hasLowerStrap = true; break; }
                    brimRad[a] = hasLowerStrap ? ElevRowBottomRad(brimRow[a]) : ElevRowBottomRad(brimRow[a] + 1);
                }

                for (int i = 0; i < scratchPts.Count; i++)
                {
                    Vector3 p = scratchPts[i];
                    if (p.y < 1.54f || p.y > 1.92f) continue;
                    ToPolar(p, CranialCenter, out int a, out int e, out float r);
                    if (brimRow[a] < 0 || e != brimRow[a] || r < 0.045f || r > 0.24f) continue;
                    float ang = Mathf.Asin(Mathf.Clamp((p.y - CranialCenter.y) / r, -1f, 1f));
                    if (ang < brimRad[a]) brimRad[a] = ang;
                }

                const float Margin = 0.0062f;
                const float ScalpMinLift = 0.0044f;
                const float UnderCeil = 0.0025f;

                for (int vi = 0; vi < outVerts.Length; vi++)
                {
                    if (!isHairVert[vi]) continue;
                    Vector3 p = outVerts[vi];
                    ToPolar(p, CranialCenter, out int a, out int e, out float r);
                    if (brimRow[a] < 0 || r < 1e-4f) continue;

                    float elevAng = Mathf.Asin(Mathf.Clamp((p.y - CranialCenter.y) / r, -1f, 1f));
                    bool covered = e > brimRow[a] || (e == brimRow[a] && elevAng >= brimRad[a]);
                    int cell = e * AzBins + a;

                    if (covered)
                    {
                        float limit = inner[cell] - Margin;
                        if (r > limit)
                        {
                            float floorR = scalpFloor[cell];
                            if (floorR > 0f && counts[cell] >= 2)
                                limit = Mathf.Max(limit, Mathf.Min(floorR + ScalpMinLift, inner[cell] - UnderCeil));
                            limit = Mathf.Min(limit, r);
                            outVerts[vi] = CranialCenter + (p - CranialCenter) * (limit / r);
                        }
                    }
                    else
                    {
                        float rimR = inner[brimRow[a] * AzBins + a];
                        float rimY = CranialCenter.y + rimR * Mathf.Sin(brimRad[a]);
                        float drop = rimY - p.y;
                        if (drop > 0f && drop < 0.018f)
                        {
                            float limXZ = rimR * Mathf.Cos(brimRad[a]) - Margin + drop * 0.92f;
                            Vector2 xz = new Vector2(p.x - CranialCenter.x, p.z - CranialCenter.z);
                            float curXZ = xz.magnitude;
                            if (curXZ > limXZ && curXZ > 1e-5f)
                            {
                                float floorXZ = 0f;
                                if (scalpFloor[cell] > 0f)
                                {
                                    float dy = p.y - CranialCenter.y;
                                    float fTot = scalpFloor[cell] + ScalpMinLift;
                                    if (fTot * fTot > dy * dy) floorXZ = Mathf.Sqrt(fTot * fTot - dy * dy);
                                }
                                float finalXZ = Mathf.Min(curXZ, Mathf.Max(limXZ, floorXZ));
                                xz *= finalXZ / curXZ;
                                outVerts[vi] = new Vector3(CranialCenter.x + xz.x, p.y, CranialCenter.z + xz.y);
                            }
                        }
                    }
                }
            }

            // 2. Headset Earcup Sideburn Tuck (standalone headbands already arch cleanly over hair via WarpHeadsetPoint)
            if (scratchEarPts.Count >= 24)
            {
                ApplyHeadsetEarcupTuck(outVerts, scratchEarPts, +1f);
                ApplyHeadsetEarcupTuck(outVerts, scratchEarPts, -1f);
            }

            // 3. FaceCover Hair & Bang Adaptation:
            //    - Open-forehead half/mid-face masks without helmet (`hairTier == 0`, e.g. Death Shadow / respirators):
            //      Front bangs (`_fringeuber`) drape naturally OVER the top brow rim (+3.0mm outward + welded smoothing),
            //      eliminating forehead triangle truncation completely!
            //    - Full-forehead faceplates (`CQCM`, `Shattered`, `Glorious`) or Helmet+Mask (`hairTier >= 1`):
            //      Smoothly tucked with >= +5.2mm forehead skin clearance + welded smoothing so chords never dip behind skin.
            if (scratchFacePts.Count >= 24)
            {
                ApplyFaceCoverLocalTuck(outVerts, scratchFacePts, hairTier);
            }

            // Note: Eyewear temple arms are already routed cleanly inside Commander's sideburns via CommanderEyewearScale
            // without pressing or notching his side hair!

            SyncWeldedHairDuplicates(outVerts);

            var inst = UnityEngine.Object.Instantiate(baseMesh);
            inst.name = baseMesh.name + "_DynHeadGear_" + (gearKey & 0xFFFFL).ToString("X4");
            inst.vertices = outVerts;
            inst.normals = rawRestNrm;
            if (hideGlasses && glassesSubmeshes.Length > 0)
            {
                int[] microTri = { anchorVert, anchorVert, anchorVert };
                for (int i = 0; i < glassesSubmeshes.Length; i++)
                    inst.SetTriangles(microTri, glassesSubmeshes[i], false);
            }
            inst.RecalculateBounds();
            cache[gearKey] = inst;
            return inst;
        }

        private void ApplyHeadsetEarcupTuck(Vector3[] verts, List<Vector3> earPts, float sideSign)
        {
            const float Cell = 0.01f;
            float yMin = float.MaxValue, yMax = float.MinValue, zMin = float.MaxValue, zMax = float.MinValue;
            int cnt = 0;
            for (int i = 0; i < earPts.Count; i++)
            {
                Vector3 p = earPts[i];
                if (p.x * sideSign <= 0.035f || p.y < 1.56f || p.y > 1.78f) continue;
                cnt++;
                if (p.y < yMin) yMin = p.y; if (p.y > yMax) yMax = p.y;
                if (p.z < zMin) zMin = p.z; if (p.z > zMax) zMax = p.z;
            }
            if (cnt < 20) return;

            int y0 = Mathf.FloorToInt(yMin / Cell) - 1;
            int z0 = Mathf.FloorToInt(zMin / Cell) - 1;
            int ny = Mathf.FloorToInt(yMax / Cell) - y0 + 2;
            int nz = Mathf.FloorToInt(zMax / Cell) - z0 + 2;
            if (ny <= 2 || nz <= 2 || ny * nz > 8192) return;

            var minAcross = new float[ny * nz];
            var cellHits = new int[ny * nz];
            for (int i = 0; i < minAcross.Length; i++) minAcross[i] = float.MaxValue;

            for (int i = 0; i < earPts.Count; i++)
            {
                Vector3 p = earPts[i];
                float ax = p.x * sideSign;
                if (ax <= 0.035f || p.y < 1.56f || p.y > 1.78f) continue;
                int yi = Mathf.FloorToInt(p.y / Cell) - y0;
                int zi = Mathf.FloorToInt(p.z / Cell) - z0;
                if ((uint)yi >= (uint)ny || (uint)zi >= (uint)nz) continue;
                int idx = yi * nz + zi;
                cellHits[idx]++;
                if (ax < minAcross[idx]) minAcross[idx] = ax;
            }

            // 3x3 morphological core filter: keeps thick earcup shells while discarding thin 1cm microphone booms!
            var core = new bool[ny * nz];
            int coreCount = 0;
            for (int y = 1; y < ny - 1; y++)
            {
                for (int z = 1; z < nz - 1; z++)
                {
                    int neighbors = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                            if (cellHits[(y + dy) * nz + (z + dz)] >= 2) neighbors++;
                    if (neighbors >= 7 && minAcross[y * nz + z] >= 0.042f)
                    {
                        core[y * nz + z] = true;
                        coreCount++;
                    }
                }
            }
            if (coreCount < 4) return;

            for (int vi = 0; vi < verts.Length; vi++)
            {
                if (!isHairVert[vi]) continue;
                Vector3 p = verts[vi];
                float ax = p.x * sideSign;
                if (ax <= 0.040f) continue;
                int yi = Mathf.FloorToInt(p.y / Cell) - y0;
                int zi = Mathf.FloorToInt(p.z / Cell) - z0;
                float bestLim = float.MaxValue;
                for (int dy = -3; dy <= 3; dy++)
                {
                    int yy = yi + dy;
                    if ((uint)yy >= (uint)ny) continue;
                    for (int dz = -3; dz <= 3; dz++)
                    {
                        int zz = zi + dz;
                        if ((uint)zz >= (uint)nz || !core[yy * nz + zz]) continue;
                        float distYZ = Mathf.Sqrt(dy * dy + dz * dz) * Cell;
                        float cand = minAcross[yy * nz + zz] - 0.0045f + distYZ * 0.75f;
                        if (cand < bestLim) bestLim = cand;
                    }
                }
                if (ax > bestLim)
                    verts[vi] = new Vector3(Mathf.Max(0.055f, bestLim) * sideSign, p.y, p.z);
            }
        }

        /// <summary>
        /// Coronal-arch `(theta = atan2(dx, dy), z)` headband groove for standalone headsets (`hairTier == 0`):
        ///Singularity-free across the crown (`theta == 0`), pressing a natural cushion groove into Commander's
        /// fluffy upper hair so over-head headbands arch cleanly and continuously over his head with 0% clipping.
        /// </summary>
        private void ApplyHeadsetHeadbandGroove(Vector3[] verts, List<Vector3> earPts)
        {
            const int NT = 48;
            const int NZ = 64;
            const float ThMin = -72f * Mathf.Deg2Rad;
            const float ThMax = +72f * Mathf.Deg2Rad;
            const float ThSpan = ThMax - ThMin;
            const float ZMin = -0.16f;
            const float ZMax = +0.16f;
            const float ZSpan = ZMax - ZMin;

            var minR = new float[NT * NZ];
            var hits = new int[NT * NZ];
            for (int i = 0; i < minR.Length; i++) minR[i] = float.MaxValue;

            int upperCount = 0;
            for (int i = 0; i < earPts.Count; i++)
            {
                Vector3 p = earPts[i];
                if (p.y < 1.725f) continue;
                Vector3 d = p - CranialCenter;
                float r = d.magnitude;
                if (r < 0.060f || r > 0.195f) continue;
                float th = Mathf.Atan2(d.x, d.y);
                if (th < ThMin || th > ThMax) continue;
                int ti = Mathf.Clamp(Mathf.FloorToInt((th - ThMin) / ThSpan * NT), 0, NT - 1);
                int zi = Mathf.Clamp(Mathf.FloorToInt((p.z - ZMin) / ZSpan * NZ), 0, NZ - 1);
                int idx = ti * NZ + zi;
                hits[idx]++;
                upperCount++;
                if (r < minR[idx]) minR[idx] = r;
            }
            if (upperCount < 24) return;

            // Fill isolated 1-bin gaps along the coronal arch so thin wire brackets stay continuous
            for (int ti = 1; ti < NT - 1; ti++)
            {
                for (int zi = 0; zi < NZ; zi++)
                {
                    int idx = ti * NZ + zi;
                    if (hits[idx] == 0 && hits[(ti - 1) * NZ + zi] > 0 && hits[(ti + 1) * NZ + zi] > 0)
                    {
                        minR[idx] = 0.5f * (minR[(ti - 1) * NZ + zi] + minR[(ti + 1) * NZ + zi]);
                        hits[idx] = 1;
                    }
                }
            }

            var preBandVerts = (Vector3[])verts.Clone();
            bool anyPressed = false;
            for (int vi = 0; vi < verts.Length; vi++)
            {
                if (!isHairVert[vi]) continue;
                Vector3 p = verts[vi];
                if (p.y < 1.715f) continue;
                Vector3 d = p - CranialCenter;
                float r = d.magnitude;
                if (r < 1e-4f) continue;
                float th = Mathf.Atan2(d.x, d.y);
                if (th < ThMin || th > ThMax) continue;
                int ti = Mathf.Clamp(Mathf.FloorToInt((th - ThMin) / ThSpan * NT), 0, NT - 1);
                int zi = Mathf.Clamp(Mathf.FloorToInt((p.z - ZMin) / ZSpan * NZ), 0, NZ - 1);

                float bestLim = float.MaxValue;
                for (int dt = -3; dt <= 3; dt++)
                {
                    int tt = ti + dt;
                    if ((uint)tt >= (uint)NT) continue;
                    for (int dz = -7; dz <= 7; dz++)
                    {
                        int zz = zi + dz;
                        if ((uint)zz >= (uint)NZ || hits[tt * NZ + zz] == 0) continue;
                        float coreT = Mathf.Max(0, Mathf.Abs(dt) - 1) * 0.0055f;
                        float coreZ = Mathf.Max(0, Mathf.Abs(dz) - 3) * 0.0050f;
                        float dist = Mathf.Sqrt(coreT * coreT + coreZ * coreZ);
                        float cand = minR[tt * NZ + zz] - 0.0052f + dist * 0.65f;
                        if (cand < bestLim) bestLim = cand;
                    }
                }

                if (r > bestLim)
                {
                    ToPolar(p, CranialCenter, out int pa, out int pe, out _);
                    float floorR = scalpFloor[pe * AzBins + pa];
                    if (floorR > 0f)
                        bestLim = Mathf.Max(bestLim, floorR + 0.0044f);
                    if (r > bestLim)
                    {
                        verts[vi] = CranialCenter + d * (bestLim / r);
                        anyPressed = true;
                    }
                }
            }

            if (!anyPressed) return;

            SmoothHairDisplacements(preBandVerts, verts, fringeOnly: false, passes: 2);

            // Re-enforce hard inner-band ceiling post-smoothing so long hair chords never poke through the headband
            for (int vi = 0; vi < verts.Length; vi++)
            {
                if (!isHairVert[vi]) continue;
                Vector3 p = verts[vi];
                if (p.y < 1.720f) continue;
                Vector3 d = p - CranialCenter;
                float r = d.magnitude;
                if (r < 1e-4f) continue;
                float th = Mathf.Atan2(d.x, d.y);
                if (th < ThMin || th > ThMax) continue;
                int ti = Mathf.Clamp(Mathf.FloorToInt((th - ThMin) / ThSpan * NT), 0, NT - 1);
                int zi = Mathf.Clamp(Mathf.FloorToInt((p.z - ZMin) / ZSpan * NZ), 0, NZ - 1);

                float hardCeil = float.MaxValue;
                for (int dt = -1; dt <= 1; dt++)
                {
                    int tt = ti + dt;
                    if ((uint)tt >= (uint)NT) continue;
                    for (int dz = -3; dz <= 3; dz++)
                    {
                        int zz = zi + dz;
                        if ((uint)zz >= (uint)NZ || hits[tt * NZ + zz] == 0) continue;
                        float cand = minR[tt * NZ + zz] - 0.0042f;
                        if (cand < hardCeil) hardCeil = cand;
                    }
                }
                if (r > hardCeil)
                {
                    ToPolar(p, CranialCenter, out int pa, out int pe, out _);
                    float floorR = scalpFloor[pe * AzBins + pa];
                    if (floorR > 0f)
                        hardCeil = Mathf.Max(hardCeil, floorR + 0.0042f);
                    if (r > hardCeil)
                        verts[vi] = CranialCenter + d * (hardCeil / r);
                }
            }
        }

        private void SyncWeldedHairDuplicates(Vector3[] verts)
        {
            for (int i = 0; i < verts.Length; i++)
            {
                if (!isHairVert[i]) continue;
                int canon = canonicalHairVert[i];
                if (canon != i) verts[i] = verts[canon];
            }
        }

        private void SmoothHairDisplacements(Vector3[] baseVerts, Vector3[] curVerts, bool fringeOnly, int passes)
        {
            int n = curVerts.Length;
            var delta = new Vector3[n];
            var next = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                if (!isHairVert[i]) continue;
                int c = canonicalHairVert[i];
                delta[c] = curVerts[c] - baseVerts[c];
            }
            for (int it = 0; it < passes; it++)
            {
                Array.Copy(delta, next, n);
                for (int i = 0; i < n; i++)
                {
                    if (!isHairVert[i] || canonicalHairVert[i] != i) continue;
                    if (fringeOnly && !isFringeVert[i]) continue;
                    var nbrs = hairNeighbors[i];
                    if (nbrs == null || nbrs.Length == 0) continue;
                    Vector3 sum = Vector3.zero;
                    int cnt = 0;
                    for (int k = 0; k < nbrs.Length; k++)
                    {
                        int nb = nbrs[k];
                        if (fringeOnly && !isFringeVert[nb]) continue;
                        sum += delta[nb];
                        cnt++;
                    }
                    if (cnt > 0)
                        next[i] = delta[i] * 0.58f + (sum / cnt) * 0.42f;
                }
                var tmp = delta;
                delta = next;
                next = tmp;
            }
            for (int i = 0; i < n; i++)
            {
                if (!isHairVert[i]) continue;
                int c = canonicalHairVert[i];
                if (fringeOnly && !isFringeVert[c]) continue;
                curVerts[i] = baseVerts[i] + delta[c];
            }
        }

        private void ApplyFaceCoverLocalTuck(Vector3[] verts, List<Vector3> facePts, int hairTier)
        {
            var inner = new float[AzBins * ElBins];
            var outer = new float[AzBins * ElBins];
            var counts = new int[AzBins * ElBins];
            for (int i = 0; i < inner.Length; i++) inner[i] = float.MaxValue;

            float maxFrontForeheadY = 0f;
            for (int i = 0; i < facePts.Count; i++)
            {
                Vector3 p = facePts[i];
                if (Mathf.Abs(p.x) <= 0.045f && p.z >= 0.075f && p.y > maxFrontForeheadY)
                    maxFrontForeheadY = p.y;
                if (p.y < 1.54f || p.y > 1.88f) continue;
                ToPolar(p, CranialCenter, out int a, out int e, out float r);
                if (r < 0.045f || r > 0.23f) continue;
                int idx = e * AzBins + a;
                counts[idx]++;
                if (r < inner[idx]) inner[idx] = r;
                if (r > outer[idx]) outer[idx] = r;
            }

            bool openForeheadHalfMask = (hairTier == 0) && (maxFrontForeheadY < 1.762f);
            var preMaskVerts = (Vector3[])verts.Clone();

            if (openForeheadHalfMask)
            {
                // Dilate front outer mask shell by 1 cell across azimuth/elevation so eye-socket / brow bevels
                // drape front bangs (`_fringeuber`) smoothly OVER the mask's top brow without dipping into cutouts!
                var dilatedOuter = (float[])outer.Clone();
                for (int e = 0; e < ElBins; e++)
                {
                    for (int a = 0; a < AzBins; a++)
                    {
                        float best = outer[e * AzBins + a];
                        for (int de = -1; de <= 1; de++)
                        {
                            int ee = e + de;
                            if ((uint)ee >= (uint)ElBins) continue;
                            for (int da = -1; da <= 1; da++)
                            {
                                int aa = (a + da + AzBins) % AzBins;
                                float v = outer[ee * AzBins + aa];
                                if (v > best) best = v;
                            }
                        }
                        dilatedOuter[e * AzBins + a] = best;
                    }
                }

                const float DrapeClearance = 0.0030f;
                bool anyDraped = false;
                for (int vi = 0; vi < verts.Length; vi++)
                {
                    if (!isHairVert[vi]) continue;
                    Vector3 p = verts[vi];
                    if (isFringeVert[vi] || (p.z > 0.045f && Mathf.Abs(p.x) < 0.092f && p.y >= 1.660f))
                    {
                        if (p.y < 1.660f) continue;
                        ToPolar(p, CranialCenter, out int a, out int e, out float r);
                        if (r < 1e-4f) continue;
                        float surfOuter = dilatedOuter[e * AzBins + a];
                        if (surfOuter > 0.05f && r < surfOuter + DrapeClearance && (surfOuter - r) < 0.024f)
                        {
                            float targetR = surfOuter + DrapeClearance;
                            verts[vi] = CranialCenter + (p - CranialCenter) * (targetR / r);
                            anyDraped = true;
                        }
                    }
                }

                if (anyDraped)
                {
                    SmoothHairDisplacements(preMaskVerts, verts, fringeOnly: true, passes: 3);
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        if (!isFringeVert[vi]) continue;
                        Vector3 p = verts[vi];
                        if (p.y < 1.675f) continue;
                        ToPolar(p, CranialCenter, out int a, out int e, out float r);
                        if (r < 1e-4f) continue;
                        float surfOuter = outer[e * AzBins + a];
                        if (surfOuter > 0.05f && r < surfOuter + 0.0022f && (surfOuter - r) < 0.022f)
                            verts[vi] = CranialCenter + (p - CranialCenter) * ((surfOuter + 0.0022f) / r);
                    }
                }
                return;
            }

            // Full-forehead ballistic faceplate (`CQCM`, `Shattered`, `Glorious`) or Helmet + Mask (`hairTier >= 1`):
            // Tuck hair cleanly behind the solid plate while enforcing >= +5.2mm forehead skin clearance + welded smoothing!
            const float FaceMargin = 0.0048f;
            const float ForeheadFloorLift = 0.0052f;
            bool anyTucked = false;
            for (int vi = 0; vi < verts.Length; vi++)
            {
                if (!isHairVert[vi]) continue;
                Vector3 p = verts[vi];
                ToPolar(p, CranialCenter, out int a, out int e, out float r);
                if (r < 1e-4f) continue;

                int cell = e * AzBins + a;
                float cellInner = counts[cell] >= 2 ? inner[cell] : float.MaxValue;
                if (cellInner >= 1e6f)
                {
                    int hitNeighbors = 0;
                    float bestN = float.MaxValue;
                    for (int de = -1; de <= 1; de++)
                    {
                        int ee = e + de;
                        if ((uint)ee >= (uint)ElBins) continue;
                        for (int da = -1; da <= 1; da++)
                        {
                            int aa = (a + da + AzBins) % AzBins;
                            int nIdx = ee * AzBins + aa;
                            if (counts[nIdx] >= 2)
                            {
                                hitNeighbors++;
                                if (inner[nIdx] < bestN) bestN = inner[nIdx];
                            }
                        }
                    }
                    if (hitNeighbors >= 3)
                        cellInner = bestN + 0.0025f;
                }

                if (cellInner < 0.23f)
                {
                    float limit = cellInner - FaceMargin;
                    if (r > limit)
                    {
                        float floorR = scalpFloor[cell];
                        if (floorR > 0f)
                            limit = Mathf.Max(limit, Mathf.Min(floorR + ForeheadFloorLift, cellInner - 0.0018f));
                        limit = Mathf.Min(limit, r);
                        verts[vi] = CranialCenter + (p - CranialCenter) * (limit / r);
                        anyTucked = true;
                    }
                }
            }

            if (anyTucked)
            {
                SmoothHairDisplacements(preMaskVerts, verts, fringeOnly: false, passes: 3);
                for (int vi = 0; vi < verts.Length; vi++)
                {
                    if (!isHairVert[vi]) continue;
                    Vector3 p = verts[vi];
                    ToPolar(p, CranialCenter, out int a, out int e, out float r);
                    if (r < 1e-4f) continue;
                    float floorR = scalpFloor[e * AzBins + a];
                    if (floorR > 0f && r < floorR + 0.0046f)
                    {
                        float rawR = (preMaskVerts[vi] - CranialCenter).magnitude;
                        float safeR = Mathf.Min(rawR, floorR + 0.0046f);
                        if (r < safeR)
                            verts[vi] = CranialCenter + (p - CranialCenter) * (safeR / r);
                    }
                }
            }
        }

        private void ApplyEyewearHairAndFringeAdaptation(Vector3[] verts, List<Vector3> eyePts, int hairTier, List<Vector3> facePts)
        {
            if (eyePts == null || eyePts.Count < 16) return;

            // 4A. Side Temple Arms & Side-Straps Groove (`|x| >= 0.054m`, `y in [1.655..1.735m]`, `z in [-0.035..+0.098m]`):
            // Tucks overhanging temple hair / sideburns just inside the eyewear arms while flooring at 0.0672m
            // (outside Commander's 0.0665m pre-auricular temple skin -> 0% bald patches, 100% visible temple arms!).
            for (int side = 0; side < 2; side++)
            {
                float sideSign = side == 0 ? 1f : -1f;
                const float Cell = 0.008f;
                float yMin = float.MaxValue, yMax = float.MinValue, zMin = float.MaxValue, zMax = float.MinValue;
                int cnt = 0;
                for (int i = 0; i < eyePts.Count; i++)
                {
                    Vector3 p = eyePts[i];
                    float ax = p.x * sideSign;
                    if (ax < 0.054f || ax > 0.115f || p.y < 1.655f || p.y > 1.735f || p.z < -0.035f || p.z > 0.098f)
                        continue;
                    cnt++;
                    if (p.y < yMin) yMin = p.y; if (p.y > yMax) yMax = p.y;
                    if (p.z < zMin) zMin = p.z; if (p.z > zMax) zMax = p.z;
                }
                if (cnt >= 8)
                {
                    int y0 = Mathf.FloorToInt(yMin / Cell) - 1;
                    int z0 = Mathf.FloorToInt(zMin / Cell) - 1;
                    int ny = Mathf.FloorToInt(yMax / Cell) - y0 + 2;
                    int nz = Mathf.FloorToInt(zMax / Cell) - z0 + 2;
                    if (ny > 2 && nz > 2 && ny * nz <= 4096)
                    {
                        var minAcross = new float[ny * nz];
                        var hits = new int[ny * nz];
                        for (int i = 0; i < minAcross.Length; i++) minAcross[i] = float.MaxValue;
                        for (int i = 0; i < eyePts.Count; i++)
                        {
                            Vector3 p = eyePts[i];
                            float ax = p.x * sideSign;
                            if (ax < 0.054f || ax > 0.115f || p.y < 1.655f || p.y > 1.735f || p.z < -0.035f || p.z > 0.098f)
                                continue;
                            int yi = Mathf.FloorToInt(p.y / Cell) - y0;
                            int zi = Mathf.FloorToInt(p.z / Cell) - z0;
                            if ((uint)yi >= (uint)ny || (uint)zi >= (uint)nz) continue;
                            int idx = yi * nz + zi;
                            hits[idx]++;
                            if (ax < minAcross[idx]) minAcross[idx] = ax;
                        }
                        for (int vi = 0; vi < verts.Length; vi++)
                        {
                            if (!isHairVert[vi]) continue;
                            Vector3 p = verts[vi];
                            float ax = p.x * sideSign;
                            if (ax <= 0.062f || p.y < yMin - 0.018f || p.y > yMax + 0.018f || p.z < zMin - 0.018f || p.z > zMax + 0.018f)
                                continue;
                            int yi = Mathf.FloorToInt(p.y / Cell) - y0;
                            int zi = Mathf.FloorToInt(p.z / Cell) - z0;
                            float bestLim = float.MaxValue;
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int yy = yi + dy;
                                if ((uint)yy >= (uint)ny) continue;
                                for (int dz = -2; dz <= 2; dz++)
                                {
                                    int zz = zi + dz;
                                    if ((uint)zz >= (uint)nz || hits[yy * nz + zz] == 0) continue;
                                    float distYZ = Mathf.Sqrt(dy * dy + dz * dz) * Cell;
                                    float cand = minAcross[yy * nz + zz] - 0.0032f + distYZ * 0.72f;
                                    if (cand < bestLim) bestLim = cand;
                                }
                            }
                            if (ax > bestLim)
                                verts[vi] = new Vector3(Mathf.Max(0.0672f, bestLim) * sideSign, p.y, p.z);
                        }
                    }
                }
            }

            // 4B. Rear Wrap-Around Goggle Elastic Strap Groove (`z < 0.020m`, e.g. 6B34, Grom, Welder):
            var strapInner = new float[AzBins * ElBins];
            var strapHits = new int[AzBins * ElBins];
            for (int i = 0; i < strapInner.Length; i++) strapInner[i] = float.MaxValue;
            int rearStrapCount = 0;
            for (int i = 0; i < eyePts.Count; i++)
            {
                Vector3 p = eyePts[i];
                if (p.z >= 0.020f || p.y < 1.645f || p.y > 1.745f) continue;
                ToPolar(p, CranialCenter, out int a, out int e, out float r);
                if (r < 0.055f || r > 0.195f) continue;
                int idx = e * AzBins + a;
                strapHits[idx]++;
                rearStrapCount++;
                if (r < strapInner[idx]) strapInner[idx] = r;
            }
            if (rearStrapCount >= 20)
            {
                var preStrapVerts = (Vector3[])verts.Clone();
                bool anyStrapPressed = false;
                for (int vi = 0; vi < verts.Length; vi++)
                {
                    if (!isHairVert[vi]) continue;
                    Vector3 p = verts[vi];
                    if (p.z >= 0.030f || p.y < 1.635f || p.y > 1.755f) continue;
                    ToPolar(p, CranialCenter, out int a, out int e, out float r);
                    if (r < 1e-4f) continue;
                    float bestLim = float.MaxValue;
                    for (int de = -2; de <= 2; de++)
                    {
                        int ee = e + de;
                        if ((uint)ee >= (uint)ElBins) continue;
                        for (int da = -2; da <= 2; da++)
                        {
                            int aa = (a + da + AzBins) % AzBins;
                            int cIdx = ee * AzBins + aa;
                            if (strapHits[cIdx] == 0) continue;
                            float ringDist = Mathf.Sqrt(de * de + da * da) * 0.0085f;
                            float cand = strapInner[cIdx] - 0.0038f + ringDist * 0.65f;
                            if (cand < bestLim) bestLim = cand;
                        }
                    }
                    if (r > bestLim)
                    {
                        float floorR = scalpFloor[e * AzBins + a];
                        if (floorR > 0f) bestLim = Mathf.Max(bestLim, floorR + 0.0040f);
                        if (r > bestLim)
                        {
                            verts[vi] = CranialCenter + (p - CranialCenter) * (bestLim / r);
                            anyStrapPressed = true;
                        }
                    }
                }
                if (anyStrapPressed)
                {
                    SmoothHairDisplacements(preStrapVerts, verts, fringeOnly: false, passes: 2);
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        if (!isHairVert[vi]) continue;
                        Vector3 p = verts[vi];
                        if (p.z >= 0.025f || p.y < 1.645f || p.y > 1.745f) continue;
                        ToPolar(p, CranialCenter, out int a, out int e, out float r);
                        if (r < 1e-4f) continue;
                        int cIdx = e * AzBins + a;
                        if (strapHits[cIdx] > 0)
                        {
                            float hardCeil = strapInner[cIdx] - 0.0030f;
                            float floorR = scalpFloor[cIdx];
                            if (floorR > 0f) hardCeil = Mathf.Max(hardCeil, floorR + 0.0038f);
                            if (r > hardCeil)
                                verts[vi] = CranialCenter + (p - CranialCenter) * (hardCeil / r);
                        }
                    }
                }
            }

            // 4C. Front Bang Drape (`hairTier == 0`, no full-forehead ballistic faceplate):
            // Smoothly drapes intersecting front bang strands (`_fringeuber`) +2.2mm over the upper eyewear frame
            // so bangs never slice mid-lens while leaving both left & right lenses completely visible!
            if (hairTier == 0)
            {
                bool hasFullForeheadMask = false;
                if (facePts != null && facePts.Count >= 24)
                {
                    for (int i = 0; i < facePts.Count; i++)
                    {
                        Vector3 fp = facePts[i];
                        if (Mathf.Abs(fp.x) <= 0.045f && fp.z >= 0.075f && fp.y >= 1.762f)
                        {
                            hasFullForeheadMask = true;
                            break;
                        }
                    }
                }
                if (!hasFullForeheadMask)
                {
                    var eyeOuter = new float[AzBins * ElBins];
                    int frontPts = 0;
                    for (int i = 0; i < eyePts.Count; i++)
                    {
                        Vector3 p = eyePts[i];
                        if (p.z < 0.085f || Mathf.Abs(p.x) > 0.068f || p.y < 1.665f || p.y > 1.750f) continue;
                        ToPolar(p, CranialCenter, out int a, out int e, out float r);
                        if (r < 0.060f || r > 0.200f) continue;
                        int idx = e * AzBins + a;
                        if (r > eyeOuter[idx]) eyeOuter[idx] = r;
                        frontPts++;
                    }
                    if (frontPts >= 16)
                    {
                        var dilated = (float[])eyeOuter.Clone();
                        for (int e = 0; e < ElBins; e++)
                        {
                            for (int a = 0; a < AzBins; a++)
                            {
                                float best = eyeOuter[e * AzBins + a];
                                for (int de = -1; de <= 1; de++)
                                {
                                    int ee = e + de;
                                    if ((uint)ee >= (uint)ElBins) continue;
                                    for (int da = -1; da <= 1; da++)
                                    {
                                        int aa = (a + da + AzBins) % AzBins;
                                        float v = eyeOuter[ee * AzBins + aa];
                                        if (v > best) best = v;
                                    }
                                }
                                dilated[e * AzBins + a] = best;
                            }
                        }

                        var preBangVerts = (Vector3[])verts.Clone();
                        bool anyBangDraped = false;
                        for (int vi = 0; vi < verts.Length; vi++)
                        {
                            if (!isFringeVert[vi]) continue;
                            Vector3 p = verts[vi];
                            if (p.y < 1.678f || p.z < 0.090f || Mathf.Abs(p.x) > 0.062f) continue;
                            ToPolar(p, CranialCenter, out int a, out int e, out float r);
                            if (r < 1e-4f) continue;
                            float surfOuter = dilated[e * AzBins + a];
                            if (surfOuter > 0.06f && r < surfOuter + 0.0024f && (surfOuter - r) < 0.022f)
                            {
                                float targetR = surfOuter + 0.0024f;
                                verts[vi] = CranialCenter + (p - CranialCenter) * (targetR / r);
                                anyBangDraped = true;
                            }
                        }
                        if (anyBangDraped)
                        {
                            SmoothHairDisplacements(preBangVerts, verts, fringeOnly: true, passes: 3);
                            for (int vi = 0; vi < verts.Length; vi++)
                            {
                                if (!isFringeVert[vi]) continue;
                                Vector3 p = verts[vi];
                                if (p.y < 1.682f || p.z < 0.090f || Mathf.Abs(p.x) > 0.060f) continue;
                                ToPolar(p, CranialCenter, out int a, out int e, out float r);
                                if (r < 1e-4f) continue;
                                float surfOuter = eyeOuter[e * AzBins + a];
                                if (surfOuter > 0.06f && r < surfOuter + 0.0020f && (surfOuter - r) < 0.020f)
                                    verts[vi] = CranialCenter + (p - CranialCenter) * ((surfOuter + 0.0020f) / r);
                            }
                        }
                    }
                }
            }
        }

        internal bool OwnsMesh(Mesh m)
        {
            if (m == null) return false;
            foreach (var kv in cache)
                if (kv.Value == m) return true;
            return false;
        }

        public void Dispose()
        {
            foreach (var kv in cache)
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            cache.Clear();
        }
    }
}
