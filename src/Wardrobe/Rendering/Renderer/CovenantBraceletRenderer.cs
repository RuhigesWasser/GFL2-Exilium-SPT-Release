using System;
using System.Collections.Generic;
using Diz.Skinning;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Real-Time 3D Covenant Projection Bracelet ("铭契手环" / GFL2 FX_Love_Vow):
    //   - Renders on the left wrist (Wrist_L / Base HumanLPalm<-LForearm3) of playable Dolls at Affinity Lv.5 (唯一铭契).
    //   - Uses 100% opaque PBR + HDR Emission dual-ring geometry (beveled platinum-champagne Covenant inner ring +
    //     counter-rotating cyan/rose-gold holographic projection arcs) so it writes clean Alpha=1.0 in EFT's
    //     PlayerModelView RenderTexture previews AND integrates natively with Raid Deferred G-Buffer + HDR Bloom.
    internal sealed class CovenantBraceletRenderer : IDisposable
    {
        private sealed class WristMount
        {
            public GameObject Root;
            public Transform InnerRing;
            public Transform OuterHoloA;
            public Transform OuterHoloB;
            public MeshRenderer InnerMr;
            public MeshRenderer HoloMrA;
            public MeshRenderer HoloMrB;
            public Transform FpHandsForearm;
            public Transform FpHandsPalm;
            public Skeleton CachedHandsSkeleton;
            public int LastLayer = -1;

            public void SetVisible(bool visible)
            {
                if (Root != null && Root.activeSelf != visible)
                    Root.SetActive(visible);
            }

            public void SetLayer(int layer)
            {
                if (layer < 0 || layer > 31 || LastLayer == layer || Root == null) return;
                LastLayer = layer;
                Root.layer = layer;
                if (InnerRing != null) InnerRing.gameObject.layer = layer;
                if (OuterHoloA != null) OuterHoloA.gameObject.layer = layer;
                if (OuterHoloB != null) OuterHoloB.gameObject.layer = layer;
            }

            public void Destroy()
            {
                if (Root != null)
                {
                    Root.SetActive(false);
                    Object.Destroy(Root);
                    Root = null;
                }
            }
        }

        private readonly Dictionary<int, WristMount> mounts = new Dictionary<int, WristMount>(16);
        private Mesh innerBandMesh;
        private Mesh outerArcsMesh;
        private Material innerBandMat;
        private Material outerCyanRoseMat;
        private Material outerGoldMat;
        private Texture2D holoGradTex;
        private MaterialPropertyBlock pulseBlockA;
        private MaterialPropertyBlock pulseBlockB;
        private bool assetsBuilt;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        internal void RemoveBody(int bodyId)
        {
            if (mounts.TryGetValue(bodyId, out var m))
            {
                m?.Destroy();
                mounts.Remove(bodyId);
            }
        }

        internal void SyncBody(
            int bodyId,
            PlayerBody body,
            OriginalRig rig,
            string charId,
            bool allowCovenantVisual,
            bool isDead,
            bool useFirstPersonHands,
            int targetLayer,
            DollAffinityStore affinity)
        {
            if (mounts.TryGetValue(bodyId, out var existingDemo))
                existingDemo.SetVisible(false);
            return;
        }

        private bool TryResolveRigLeftWrist(OriginalRig rig, out Vector3 wristPos, out Vector3 axis, out Vector3 upHint, out float scale)
        {
            wristPos = Vector3.zero;
            axis = Vector3.forward;
            upHint = Vector3.up;
            scale = 1f;

            if (rig == null || !rig.Alive || rig.BoneIds == null || rig.ProxyBones == null)
                return false;

            var ids = rig.BoneIds;
            var proxies = rig.ProxyBones;

            Transform wrist = null;
            if ((ids.TryGetValue("Wrist_L", out int wIdx) || ids.TryGetValue("Bip001 L Hand", out wIdx)) &&
                wIdx >= 0 && wIdx < proxies.Length)
            {
                wrist = proxies[wIdx];
            }
            if (wrist == null) return false;

            Transform elbow = null;
            if ((ids.TryGetValue("ElbowPart1_L", out int eIdx) || ids.TryGetValue("Elbow_L", out eIdx) || ids.TryGetValue("Bip001 L Forearm", out eIdx)) &&
                eIdx >= 0 && eIdx < proxies.Length)
            {
                elbow = proxies[eIdx];
            }

            wristPos = wrist.position;
            if (elbow != null)
            {
                Vector3 delta = wristPos - elbow.position;
                float len = delta.magnitude;
                if (len > 0.02f)
                {
                    axis = delta / len;
                    // Normalize scale subtly across petite (0.81) to tall (1.10) GFL2 bodies
                    if (ids.TryGetValue("Elbow_L", out int fullElbowIdx) && fullElbowIdx >= 0 && fullElbowIdx < proxies.Length && proxies[fullElbowIdx] != null)
                    {
                        float forearmLen = Vector3.Distance(wristPos, proxies[fullElbowIdx].position);
                        if (forearmLen > 0.08f && forearmLen < 0.40f)
                            scale = Mathf.Clamp(forearmLen / 0.225f, 0.80f, 1.12f);
                    }
                }
                else
                {
                    axis = wrist.right;
                }
            }
            else
            {
                axis = wrist.right;
            }

            upHint = wrist.up;
            if (Mathf.Abs(Vector3.Dot(axis, upHint)) > 0.92f)
                upHint = wrist.forward;
            return true;
        }

        private bool TryResolveFirstPersonLeftWrist(PlayerBody body, int bodyId, out Vector3 wristPos, out Vector3 axis, out Vector3 upHint, ref int layer)
        {
            wristPos = Vector3.zero;
            axis = Vector3.forward;
            upHint = Vector3.up;

            if (body?.SkeletonHands == null) return false;

            // Only show in 1st-person if the Hands SkinnedMeshRenderer is actually enabled
            if (body.BodySkins != null && body.BodySkins.TryGetValue(EBodyModelPart.Hands, out var handsSkin) && handsSkin?._lods != null)
            {
                bool anyEnabled = false;
                for (int i = 0; i < handsSkin._lods.Length; i++)
                {
                    var smr = handsSkin._lods[i]?.SkinnedMeshRenderer;
                    if (smr != null && smr.enabled && smr.gameObject.activeInHierarchy)
                    {
                        anyEnabled = true;
                        layer = smr.gameObject.layer;
                        break;
                    }
                }
                if (!anyEnabled) return false;
            }

            mounts.TryGetValue(bodyId, out var mount);
            Transform palm = mount?.FpHandsPalm;
            Transform forearm = mount?.FpHandsForearm;
            if (palm == null || forearm == null || mount?.CachedHandsSkeleton != body.SkeletonHands)
            {
                var dict = body.SkeletonHands.Bones;
                if (dict != null)
                {
                    dict.TryGetValue("Base HumanLPalm", out palm);
                    if (!dict.TryGetValue("Base HumanLForearm3", out forearm))
                        if (!dict.TryGetValue("Base HumanLForearm2", out forearm))
                            dict.TryGetValue("Base HumanLForearm1", out forearm);
                }
                if (mount != null)
                {
                    mount.CachedHandsSkeleton = body.SkeletonHands;
                    mount.FpHandsPalm = palm;
                    mount.FpHandsForearm = forearm;
                }
            }

            if (palm == null || forearm == null) return false;
            Vector3 delta = palm.position - forearm.position;
            float d = delta.magnitude;
            if (d < 0.01f) return false;

            wristPos = palm.position;
            axis = delta / d;
            upHint = palm.up;
            if (Mathf.Abs(Vector3.Dot(axis, upHint)) > 0.92f)
                upHint = palm.forward;
            return true;
        }

        private WristMount CreateMount(int bodyId, Transform parent)
        {
            var root = new GameObject("Gfl2_CovenantBracelet_" + bodyId);
            root.transform.SetParent(parent, false);

            var innerGo = new GameObject("InnerCovenantRing");
            innerGo.transform.SetParent(root.transform, false);
            var innerMf = innerGo.AddComponent<MeshFilter>();
            innerMf.sharedMesh = innerBandMesh;
            var innerMr = innerGo.AddComponent<MeshRenderer>();
            innerMr.sharedMaterial = innerBandMat;
            ConfigureAccessoryRenderer(innerMr);

            var holoGoA = new GameObject("OuterPledgeArc_Cyan");
            holoGoA.transform.SetParent(root.transform, false);
            var holoMfA = holoGoA.AddComponent<MeshFilter>();
            holoMfA.sharedMesh = outerArcsMesh;
            var holoMrA = holoGoA.AddComponent<MeshRenderer>();
            holoMrA.sharedMaterial = outerCyanRoseMat;
            ConfigureAccessoryRenderer(holoMrA);

            var holoGoB = new GameObject("OuterPledgeArc_RoseGold");
            holoGoB.transform.SetParent(root.transform, false);
            holoGoB.transform.localScale = new Vector3(1.045f, 1.045f, 0.92f);
            var holoMfB = holoGoB.AddComponent<MeshFilter>();
            holoMfB.sharedMesh = outerArcsMesh;
            var holoMrB = holoGoB.AddComponent<MeshRenderer>();
            holoMrB.sharedMaterial = outerGoldMat;
            ConfigureAccessoryRenderer(holoMrB);

            return new WristMount
            {
                Root = root,
                InnerRing = innerGo.transform,
                OuterHoloA = holoGoA.transform,
                OuterHoloB = holoGoB.transform,
                InnerMr = innerMr,
                HoloMrA = holoMrA,
                HoloMrB = holoMrB
            };
        }

        private static void ConfigureAccessoryRenderer(MeshRenderer mr)
        {
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.BlendProbes;
            mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            mr.allowOcclusionWhenDynamic = false;
        }

        private void EnsureSharedAssets()
        {
            if (assetsBuilt) return;
            assetsBuilt = true;

            try
            {
                Shader std = Shader.Find("Standard");
                if (std == null) return;

                pulseBlockA = new MaterialPropertyBlock();
                pulseBlockB = new MaterialPropertyBlock();

                // Synthesize smooth iridescent Covenant gradient texture (matching GFL2 shouhuan02/03 + Eff_Rainbow_00_l)
                holoGradTex = new Texture2D(64, 16, TextureFormat.RGBA32, false);
                holoGradTex.wrapMode = TextureWrapMode.Repeat;
                holoGradTex.filterMode = FilterMode.Bilinear;
                for (int y = 0; y < 16; y++)
                {
                    float v = y / 15f;
                    float core = Mathf.Sin(v * Mathf.PI);
                    for (int x = 0; x < 64; x++)
                    {
                        float u = x / 64f;
                        Color c1 = new Color(0.38f, 0.94f, 1.00f, 1f); // Elmo Neural Cyan
                        Color c2 = new Color(1.00f, 0.62f, 0.88f, 1f); // Covenant Rose
                        Color c3 = new Color(1.00f, 0.88f, 0.62f, 1f); // Pledge Champagne Gold
                        float w1 = 0.5f + 0.5f * Mathf.Cos(u * Mathf.PI * 2f);
                        Color mix = Color.Lerp(c2, c1, w1);
                        mix = Color.Lerp(mix, c3, 0.35f * core);
                        holoGradTex.SetPixel(x, y, mix);
                    }
                }
                holoGradTex.Apply(false, true);

                // 1. Inner Beveled Platinum-Gold Covenant Band (r = 31.8mm, thickness = 2.2mm, width = 3.6mm)
                innerBandMesh = BuildBeveledTorusMesh("Gfl2_CovenantInnerBand", majorRadius: 0.0318f, radialHalfThick: 0.0011f, axialHalfWidth: 0.0018f, segments: 48);
                innerBandMat = new Material(std) { name = "Gfl2_CovenantInnerMat" };
                innerBandMat.SetColor(ColorId, new Color(0.96f, 0.90f, 0.84f, 1f));
                innerBandMat.SetFloat("_Metallic", 0.86f);
                innerBandMat.SetFloat("_Glossiness", 0.90f);
                innerBandMat.EnableKeyword("_EMISSION");
                innerBandMat.SetTexture("_EmissionMap", holoGradTex);
                innerBandMat.SetColor(EmissionColorId, new Color(0.55f, 0.46f, 0.58f, 1f));

                // 2. Outer Segmented Holographic Projection Arcs + 3 Covenant Star Pips (r = 36.2mm, floating 4.4mm outside wrist band!)
                outerArcsMesh = BuildSegmentedHoloRingMesh("Gfl2_CovenantOuterArcs", radius: 0.0362f, arcCount: 3, arcSpanDeg: 78f, radialHalfThick: 0.00055f, axialHalfWidth: 0.0011f, segsPerArc: 18);

                outerCyanRoseMat = new Material(std) { name = "Gfl2_CovenantHoloCyan" };
                outerCyanRoseMat.SetColor(ColorId, new Color(0.55f, 0.95f, 1.0f, 1f));
                outerCyanRoseMat.SetTexture("_MainTex", holoGradTex);
                outerCyanRoseMat.SetFloat("_Metallic", 0.25f);
                outerCyanRoseMat.SetFloat("_Glossiness", 0.92f);
                outerCyanRoseMat.EnableKeyword("_EMISSION");
                outerCyanRoseMat.SetTexture("_EmissionMap", holoGradTex);
                outerCyanRoseMat.SetColor(EmissionColorId, new Color(0.35f, 1.25f, 1.40f, 1f));

                outerGoldMat = new Material(std) { name = "Gfl2_CovenantHoloRose" };
                outerGoldMat.SetColor(ColorId, new Color(1.0f, 0.72f, 0.90f, 1f));
                outerGoldMat.SetTexture("_MainTex", holoGradTex);
                outerGoldMat.SetFloat("_Metallic", 0.35f);
                outerGoldMat.SetFloat("_Glossiness", 0.92f);
                outerGoldMat.EnableKeyword("_EMISSION");
                outerGoldMat.SetTexture("_EmissionMap", holoGradTex);
                outerGoldMat.SetColor(EmissionColorId, new Color(1.38f, 0.56f, 0.95f, 1f));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("CovenantBraceletRenderer asset init warning: " + e.Message);
            }
        }

        // Builds a clean octagonal-cross-section beveled ring in the XY plane around the Z (forearm) axis
        private static Mesh BuildBeveledTorusMesh(string name, float majorRadius, float radialHalfThick, float axialHalfWidth, int segments)
        {
            const int profilePts = 8;
            var profile = new Vector2[profilePts];
            for (int p = 0; p < profilePts; p++)
            {
                float a = (p / (float)profilePts) * Mathf.PI * 2f;
                profile[p] = new Vector2(Mathf.Cos(a) * radialHalfThick, Mathf.Sin(a) * axialHalfWidth);
            }

            int vCount = (segments + 1) * profilePts;
            var verts = new Vector3[vCount];
            var norms = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            var tris = new int[segments * profilePts * 6];

            int vi = 0;
            for (int s = 0; s <= segments; s++)
            {
                float u = s / (float)segments;
                float theta = u * Mathf.PI * 2f;
                float ct = Mathf.Cos(theta), st = Mathf.Sin(theta);
                Vector3 radialDir = new Vector3(ct, st, 0f);

                for (int p = 0; p < profilePts; p++)
                {
                    Vector2 pr = profile[p];
                    float r = majorRadius + pr.x;
                    verts[vi] = new Vector3(ct * r, st * r, pr.y);
                    Vector3 n = radialDir * (pr.x / Mathf.Max(1e-5f, radialHalfThick)) + new Vector3(0f, 0f, pr.y / Mathf.Max(1e-5f, axialHalfWidth));
                    norms[vi] = n.normalized;
                    uvs[vi] = new Vector2(u, p / (float)profilePts);
                    vi++;
                }
            }

            int ti = 0;
            for (int s = 0; s < segments; s++)
            {
                int row0 = s * profilePts;
                int row1 = (s + 1) * profilePts;
                for (int p = 0; p < profilePts; p++)
                {
                    int pNext = (p + 1) % profilePts;
                    int a = row0 + p;
                    int b = row1 + p;
                    int c = row1 + pNext;
                    int d = row0 + pNext;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = d;
                }
            }

            var mesh = new Mesh { name = name };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        // Builds 3 tapered holographic light-arcs + 3 diamond Covenant star nodes in the XY plane around Z axis
        private static Mesh BuildSegmentedHoloRingMesh(string name, float radius, int arcCount, float arcSpanDeg, float radialHalfThick, float axialHalfWidth, int segsPerArc)
        {
            var verts = new List<Vector3>(512);
            var norms = new List<Vector3>(512);
            var uvs = new List<Vector2>(512);
            var tris = new List<int>(1536);

            const int profN = 4;
            Vector2[] unitProf =
            {
                new Vector2( 1f,  0f),
                new Vector2( 0f,  1f),
                new Vector2(-1f,  0f),
                new Vector2( 0f, -1f)
            };

            float stepDeg = 360f / arcCount;
            for (int aIdx = 0; aIdx < arcCount; aIdx++)
            {
                float startDeg = aIdx * stepDeg;
                int baseVert = verts.Count;

                for (int s = 0; s <= segsPerArc; s++)
                {
                    float t = s / (float)segsPerArc;
                    // Smooth taper at both ends of each holographic arc so ends pinch cleanly to 0!
                    float taper = Mathf.Sin(t * Mathf.PI);
                    taper = Mathf.Pow(Mathf.Max(0.04f, taper), 0.55f);

                    float deg = startDeg + (t - 0.5f) * arcSpanDeg;
                    float rad = deg * Mathf.Deg2Rad;
                    float cr = Mathf.Cos(rad), sr = Mathf.Sin(rad);
                    Vector3 rDir = new Vector3(cr, sr, 0f);

                    for (int p = 0; p < profN; p++)
                    {
                        float rx = unitProf[p].x * radialHalfThick * taper;
                        float rz = unitProf[p].y * axialHalfWidth * taper;
                        verts.Add(new Vector3(cr * (radius + rx), sr * (radius + rx), rz));
                        Vector3 n = rDir * unitProf[p].x + new Vector3(0f, 0f, unitProf[p].y);
                        norms.Add(n.normalized);
                        uvs.Add(new Vector2(t, p / (float)profN));
                    }
                }

                for (int s = 0; s < segsPerArc; s++)
                {
                    int r0 = baseVert + s * profN;
                    int r1 = baseVert + (s + 1) * profN;
                    for (int p = 0; p < profN; p++)
                    {
                        int pn = (p + 1) % profN;
                        tris.Add(r0 + p); tris.Add(r1 + p); tris.Add(r1 + pn);
                        tris.Add(r0 + p); tris.Add(r1 + pn); tris.Add(r0 + pn);
                    }
                }

                // Add a small octahedron Covenant Star node in the gap between arcs!
                float gapDeg = startDeg + stepDeg * 0.5f;
                float gRad = gapDeg * Mathf.Deg2Rad;
                Vector3 gCenter = new Vector3(Mathf.Cos(gRad) * radius, Mathf.Sin(gRad) * radius, 0f);
                Vector3 gOut = new Vector3(Mathf.Cos(gRad), Mathf.Sin(gRad), 0f);
                Vector3 gTan = new Vector3(-Mathf.Sin(gRad), Mathf.Cos(gRad), 0f);
                float srR = radialHalfThick * 2.1f;
                float srT = axialHalfWidth * 1.9f;
                float srZ = axialHalfWidth * 2.3f;

                int ob = verts.Count;
                verts.Add(gCenter + Vector3.forward * srZ); norms.Add(Vector3.forward); uvs.Add(new Vector2(0.5f, 1f)); // 0 top
                verts.Add(gCenter - Vector3.forward * srZ); norms.Add(Vector3.back);    uvs.Add(new Vector2(0.5f, 0f)); // 1 bot
                verts.Add(gCenter + gOut * srR);            norms.Add(gOut);            uvs.Add(new Vector2(0.5f, 0.5f)); // 2 out
                verts.Add(gCenter + gTan * srT);            norms.Add(gTan);            uvs.Add(new Vector2(1f, 0.5f)); // 3 +tan
                verts.Add(gCenter - gOut * srR);            norms.Add(-gOut);           uvs.Add(new Vector2(0.5f, 0.5f)); // 4 in
                verts.Add(gCenter - gTan * srT);            norms.Add(-gTan);           uvs.Add(new Vector2(0f, 0.5f)); // 5 -tan

                int[] oct = {
                    0,2,3,  0,3,4,  0,4,5,  0,5,2,
                    1,3,2,  1,4,3,  1,5,4,  1,2,5
                };
                for (int k = 0; k < oct.Length; k++) tris.Add(ob + oct[k]);
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Dispose()
        {
            foreach (var kv in mounts)
                kv.Value?.Destroy();
            mounts.Clear();

            if (innerBandMesh != null) { Object.Destroy(innerBandMesh); innerBandMesh = null; }
            if (outerArcsMesh != null) { Object.Destroy(outerArcsMesh); outerArcsMesh = null; }
            if (innerBandMat != null) { Object.Destroy(innerBandMat); innerBandMat = null; }
            if (outerCyanRoseMat != null) { Object.Destroy(outerCyanRoseMat); outerCyanRoseMat = null; }
            if (outerGoldMat != null) { Object.Destroy(outerGoldMat); outerGoldMat = null; }
            if (holoGradTex != null) { Object.Destroy(holoGradTex); holoGradTex = null; }
        }
    }
}
