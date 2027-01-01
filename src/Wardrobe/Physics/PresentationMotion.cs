using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed class PresentationMotion
    {
        internal sealed class Track
        {
            internal string Name;
            internal byte Mode;
            internal Vector3 RestPosition;
            internal Quaternion RestRotation;
        }

        private struct JointFrame
        {
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
        }

        private sealed class Clip
        {
            internal float Duration;
            internal int Frames;
            internal float[] Weights;
            internal JointFrame[] Poses;
        }

        private struct SecondaryMeta
        {
            internal int TrackIndex;
            internal SecondaryBoneRole Role;
            internal sbyte ArmSide;
            internal Vector3 UnarmedPosition;
            internal Quaternion UnarmedRotation;
            internal Vector3 ArmedPosition;
            internal Quaternion ArmedRotation;
            internal Vector3 CalmScale;
        }

        private struct SecondaryWaveTrack
        {
            internal int TrackIndex;
            internal Quaternion InvMeanRot;
            internal Vector3 MeanPos;
            internal float WaveGain;
            internal bool NeedsLoopFade;
        }

        private readonly Clip display, combat;
        private readonly Track[] tracks;
        private readonly int[] modeZeroTracks;
        private readonly int[] modeFourTracks;
        private Vector3[] trackRestScales;
        private SecondaryMeta[] secondaryMeta;
        private SecondaryWaveTrack[] waveTracks;
        private int[] boneToWaveTrack;
        private bool[] motionHiddenBoneFlags;
        private int chestTrackIndex = -1;
        private int calmDisplayFrame;
        private readonly HashSet<int> eyelids = new HashSet<int>();
        private readonly float maxBlinkWeight = 48f;
        private readonly float[] deathWeights;
        private readonly float blinkInterval, blinkDuration;
        private readonly bool blink;

        internal bool HasFullPresentation { get; private set; }
        internal string SourceModel { get; private set; }
        internal int ShapeCount { get; private set; }
        internal FacialChannelMap ChannelMap { get; private set; }
        internal Track[] Tracks { get { return tracks; } }
        internal SecondaryBoneInfo[] ClassifiedBones { get; private set; }
        internal Quaternion CalmRootModelRotation { get; private set; } = Quaternion.identity;
        internal Quaternion CalmChestModelRotation { get; private set; } = Quaternion.identity;
        internal Quaternion CalmHeadModelRotation { get; private set; } = Quaternion.identity;
        internal Quaternion[] CalmBoneModelRotations { get; private set; }
        internal bool IsMotionHiddenBone(int boneIndex) =>
            motionHiddenBoneFlags != null && boneIndex >= 0 && boneIndex < motionHiddenBoneFlags.Length && motionHiddenBoneFlags[boneIndex];

        private static bool IsFacialOrEyeBoneChain(SourceBone[] bones, int idx)
        {
            int guard = 0;
            while (idx >= 0 && idx < bones.Length && guard++ < 64)
            {
                string n = bones[idx].Name ?? "";
                if (n.StartsWith("Face_", StringComparison.OrdinalIgnoreCase) ||
                    n.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                idx = bones[idx].Parent;
            }
            return false;
        }

        public PresentationMotion(string file, Mesh head)
        {
            using (var f = CompressedStream.OpenRead(file))
            using (var input = new BinaryReader(f))
            {
                string signature = Encoding.ASCII.GetString(input.ReadBytes(8));
                bool isV3 = signature == "DSTEXP03";
                bool extended = signature == "DSTEXP02" || isV3;
                if ((!extended && signature != "DSTEXP01") || input.ReadInt32() != head.vertexCount)
                    throw new InvalidDataException("The authored expression data belongs to a different head.");
                ShapeCount = Count(input, 1, 128);
                tracks = new Track[Count(input, 0, 1024)];
                if (extended)
                {
                    blinkInterval = input.ReadSingle();
                    blinkDuration = input.ReadSingle();
                    blink = input.ReadBoolean();
                    SourceModel = Text(input);
                    if (blink && (!(blinkInterval > blinkDuration) || blinkDuration <= 0))
                        throw new InvalidDataException("Invalid native blink settings.");
                }

                int vCount = head.vertexCount;
                var dp = new Vector3[vCount];
                var dn = new Vector3[vCount];
                var dt = new Vector3[vCount];
                var shapeNames = new string[ShapeCount];
                var candidateDeltas = new Dictionary<int, Vector3[]>(16);

                for (int channel = 0; channel < ShapeCount; channel++)
                {
                    string name = Text(input);
                    int frames = Count(input, 1, 32);
                    shapeNames[channel] = name;
                    bool keepDelta = IsCandidateFaceShape(name);
                    Vector3[] savedDelta = null;

                    for (int k = 0; k < frames; k++)
                    {
                        float weight = input.ReadSingle();
                        int changes = Count(input, 0, vCount);
                        bool normals = input.ReadBoolean(), tangents = input.ReadBoolean();
                        for (int j = 0; j < changes; j++)
                        {
                            int i = Count(input, 0, vCount - 1);
                            dp[i] = Vector(input);
                            if (normals) dn[i] = Vector(input);
                            if (tangents) dt[i] = Vector(input);
                        }
                        if (keepDelta && k == frames - 1)
                        {
                            savedDelta = new Vector3[vCount];
                            float invScale = weight > 1e-4f ? (1f / weight) : 0.01f;
                            for (int v = 0; v < vCount; v++)
                                savedDelta[v] = dp[v] * invScale;
                        }
                        head.AddBlendShapeFrame(name, weight, dp, normals ? dn : null, tangents ? dt : null);
                        Array.Clear(dp, 0, vCount);
                        if (normals) Array.Clear(dn, 0, vCount);
                        if (tangents) Array.Clear(dt, 0, vCount);
                    }
                    if (savedDelta != null)
                        candidateDeltas[channel] = savedDelta;
                }

                ConfigureEyelidsAndDeathWeights(head, shapeNames, candidateDeltas, out maxBlinkWeight, out deathWeights);
                ChannelMap = FacialChannelMap.Build(shapeNames, eyelids, SourceModel, maxBlinkWeight);

                var zeroList = new List<int>();
                var fourList = new List<int>();
                for (int i = 0; i < tracks.Length; i++)
                {
                    var track = new Track { Name = Text(input), Mode = input.ReadByte() };
                    if (track.Mode > 4) throw new InvalidDataException("Invalid source track mode.");
                    if (extended)
                    {
                        track.RestPosition = Vector(input);
                        track.RestRotation = new Quaternion(input.ReadSingle(), input.ReadSingle(), input.ReadSingle(), input.ReadSingle()).normalized;
                    }
                    tracks[i] = track;
                    if (track.Mode == 0) zeroList.Add(i);
                    else if (track.Mode == 4) fourList.Add(i);
                    if (track.Name == "Chest_M") chestTrackIndex = i;
                }
                modeZeroTracks = zeroList.ToArray();
                modeFourTracks = fourList.ToArray();
                display = isV3 ? ReadClipV3(input) : ReadClip(input);
                combat = isV3 ? ReadClipV3(input) : ReadClip(input);
                if (f.Position != f.Length || head.blendShapeCount != ShapeCount)
                    throw new InvalidDataException("Incomplete expression channels.");
            }
        }

        private static bool IsCandidateFaceShape(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("Eyes_Close_", StringComparison.Ordinal) ||
                   name.IndexOf("Eye_close", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.StartsWith("Mouth_", StringComparison.Ordinal) ||
                   name == "Viseme_M" ||
                   name.StartsWith("Brow_Out_Down_", StringComparison.Ordinal);
        }

        private void ConfigureEyelidsAndDeathWeights(
            Mesh head,
            string[] names,
            Dictionary<int, Vector3[]> deltas,
            out float safeBlinkWeight,
            out float[] outDeathWeights)
        {
            var map = new Dictionary<string, int>(names.Length, StringComparer.Ordinal);
            for (int i = 0; i < names.Length; i++)
                if (!string.IsNullOrEmpty(names[i]) && !map.ContainsKey(names[i]))
                    map.Add(names[i], i);

            int leftEye = -1, rightEye = -1;
            bool isGfl2StandardBlink = false;
            if (map.TryGetValue("Eyes_Close_Down_Left", out int dl) && map.TryGetValue("Eyes_Close_Down_Right", out int dr))
            {
                leftEye = dl;
                rightEye = dr;
                isGfl2StandardBlink = true;
            }
            else if (map.TryGetValue("Eyes_Close_Up_Left", out int ul) && map.TryGetValue("Eyes_Close_Up_Right", out int ur))
            {
                leftEye = ul;
                rightEye = ur;
                isGfl2StandardBlink = true;
            }
            else
            {
                foreach (string candL in new[] { "L_Eye_close_Spcl_Ty_neg_1", "Eye_Close_L", "Eyes_Close_Left" })
                    if (map.TryGetValue(candL, out leftEye)) break;
                foreach (string candR in new[] { "R_Eye_close_Spcl_Ty_neg_1", "Eye_Close_R", "Eyes_Close_Right" })
                    if (map.TryGetValue(candR, out rightEye)) break;
            }

            if (leftEye >= 0) eyelids.Add(leftEye);
            if (rightEye >= 0) eyelids.Add(rightEye);

            Vector3[] baseVerts = head.vertices;
            int[] tris = head.triangles;
            Vector3[] restNormals = BuildTriangleNormals(baseVerts, tris);

            // GFL2 head meshes author Eyes_Close_Down_Left/Right for full eyelid closure at weight 100.0
            // (MorphController.maxWeight = 0.5 in GF2Exilium is gaze-follow lid tracking, not blink weight,
            // and curved outer eyelash strips naturally rotate >84 deg as the lid closes).
            float startEyeWeight = isGfl2StandardBlink ? 100f : 88f;
            float verifiedEyeWeight = startEyeWeight;
            if (!isGfl2StandardBlink &&
                leftEye >= 0 && rightEye >= 0 &&
                deltas.TryGetValue(leftEye, out var dLeft) &&
                deltas.TryGetValue(rightEye, out var dRight))
            {
                var combinedEye = new Vector3[baseVerts.Length];
                for (int v = 0; v < combinedEye.Length; v++)
                    combinedEye[v] = dLeft[v] + dRight[v];
                verifiedEyeWeight = FindZeroFlipWeight(baseVerts, tris, restNormals, combinedEye, startEyeWeight, 18f);
            }

            safeBlinkWeight = verifiedEyeWeight;
            outDeathWeights = new float[names.Length];
            if (leftEye >= 0) outDeathWeights[leftEye] = verifiedEyeWeight;
            if (rightEye >= 0) outDeathWeights[rightEye] = verifiedEyeWeight;

            int mouthIdx = -1;
            float mouthNominal = 0f;
            if (map.TryGetValue("Mouth_Sleep", out mouthIdx)) mouthNominal = 16f;
            else if (map.TryGetValue("Mouth_Sad", out mouthIdx)) mouthNominal = 12f;
            else if (map.TryGetValue("Mouth_Sad2", out mouthIdx)) mouthNominal = 12f;
            else if (map.TryGetValue("Mouth_Down", out mouthIdx)) mouthNominal = 10f;

            if (mouthIdx >= 0 && mouthNominal > 0f && deltas.TryGetValue(mouthIdx, out var dMouth))
            {
                var testDisp = new Vector3[baseVerts.Length];
                if (leftEye >= 0 && deltas.TryGetValue(leftEye, out var dl2))
                    for (int v = 0; v < testDisp.Length; v++) testDisp[v] += dl2[v] * verifiedEyeWeight;
                if (rightEye >= 0 && deltas.TryGetValue(rightEye, out var dr2))
                    for (int v = 0; v < testDisp.Length; v++) testDisp[v] += dr2[v] * verifiedEyeWeight;

                var testWithMouth = new Vector3[baseVerts.Length];
                for (int v = 0; v < testWithMouth.Length; v++)
                    testWithMouth[v] = testDisp[v] + dMouth[v] * mouthNominal;

                if (!HasFlippedMovedTriangle(baseVerts, tris, restNormals, testWithMouth, 1f))
                    outDeathWeights[mouthIdx] = mouthNominal;
            }
        }

        private static Vector3[] BuildTriangleNormals(Vector3[] verts, int[] tris)
        {
            int triCount = tris.Length / 3;
            var normals = new Vector3[triCount];
            for (int t = 0; t < triCount; t++)
            {
                int i0 = tris[t * 3], i1 = tris[t * 3 + 1], i2 = tris[t * 3 + 2];
                normals[t] = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]);
            }
            return normals;
        }

        private static bool HasFlippedMovedTriangle(
            Vector3[] baseVerts,
            int[] tris,
            Vector3[] restNormals,
            Vector3[] unitDisp,
            float weight)
        {
            int triCount = restNormals.Length;
            for (int t = 0; t < triCount; t++)
            {
                Vector3 n0 = restNormals[t];
                float n0Sq = n0.sqrMagnitude;
                if (n0Sq <= 1e-16f) continue;
                int i0 = tris[t * 3], i1 = tris[t * 3 + 1], i2 = tris[t * 3 + 2];
                Vector3 d0 = unitDisp[i0] * weight;
                Vector3 d1 = unitDisp[i1] * weight;
                Vector3 d2 = unitDisp[i2] * weight;
                if (d0.sqrMagnitude + d1.sqrMagnitude + d2.sqrMagnitude <= 1e-10f) continue;

                Vector3 p0 = baseVerts[i0] + d0;
                Vector3 p1 = baseVerts[i1] + d1;
                Vector3 p2 = baseVerts[i2] + d2;
                Vector3 nd = Vector3.Cross(p1 - p0, p2 - p0);
                float ndSq = nd.sqrMagnitude;
                if (ndSq <= 1e-16f) return true;
                float cosAngle = Vector3.Dot(n0, nd) / Mathf.Sqrt(n0Sq * ndSq);
                if (cosAngle < 0.14f) return true;
            }
            return false;
        }

        private static float FindZeroFlipWeight(
            Vector3[] baseVerts,
            int[] tris,
            Vector3[] restNormals,
            Vector3[] unitDisp,
            float maxWeight,
            float minWeight)
        {
            for (float w = maxWeight; w >= minWeight; w -= 4f)
            {
                if (!HasFlippedMovedTriangle(baseVerts, tris, restNormals, unitDisp, w))
                    return w;
            }
            return 0f;
        }

        private static Vector3 ClampPosOffset(Vector3 basePos, Vector3 targetPos, float maxDist)
        {
            Vector3 diff = targetPos - basePos;
            float sqr = diff.sqrMagnitude;
            if (sqr <= maxDist * maxDist || sqr <= 1e-10f)
                return targetPos;
            return basePos + (diff / Mathf.Sqrt(sqr)) * maxDist;
        }

        private static Quaternion ClampRotAngle(Quaternion baseRot, Quaternion targetRot, float maxDeg)
        {
            float ang = Quaternion.Angle(baseRot, targetRot);
            if (ang <= maxDeg || ang <= 0.01f)
                return targetRot.normalized;
            return Quaternion.Slerp(baseRot, targetRot, maxDeg / ang).normalized;
        }

        private static bool IsCollapsedWeaponOrPropName(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string low = name.ToLowerInvariant();
            return low.Contains("weapon") || low.Contains("gun") || low.Contains("rifle") ||
                   low.Contains("pistol") || low.Contains("sword") || low.Contains("scabbard") ||
                   low.Contains("sheath") || low.Contains("blade") || low.Contains("knife") ||
                   low.Contains("laser") || low.Contains("shield") || low.Contains("drone") ||
                   low.Contains("bomb") || low.Contains("bag") || low.Contains("box") ||
                   low.Contains("stick") || low.Contains("baton") || low.Contains("wrench") ||
                   low.Contains("emitter") || low.Contains("mask") || low.Contains("glass") ||
                   low.Contains("goggle") || low.Contains("visor") || low.Contains("hat") ||
                   low.Contains("rod") || low.Contains("amulet") || low.Contains("ammo") ||
                   low.Contains("mag") || low.Contains("holster") || low.Contains("recorder") ||
                   low.Contains("fan") || low.Contains("sanzi") || low.Contains("bracelet");
        }

        private void BuildUprightSecondaryMetadata(SourceBone[] bones)
        {
            if (display == null || combat == null || modeZeroTracks.Length == 0)
            {
                ClassifiedBones = SecondaryRigClassifier.Classify(bones, Gfl2PhysicsCatalog.Find(SourceModel));
                secondaryMeta = Array.Empty<SecondaryMeta>();
                return;
            }

            int stride = tracks.Length;
            var trackByBone = new Dictionary<string, int>(stride, StringComparer.Ordinal);
            for (int i = 0; i < stride; i++) trackByBone[tracks[i].Name] = i;

            int rootTrack = trackByBone.TryGetValue("Root_M", out int rt) ? rt : -1;
            int headTrack = trackByBone.TryGetValue("Head_M", out int ht) ? ht : -1;

            // Locate the most upright, calm standing frame in GFL2's BarrackIdle (display) clip.
            int step = Mathf.Max(1, (display.Frames - 1) / 32);
            float bestScore = float.PositiveInfinity;
            calmDisplayFrame = 0;
            for (int f = 0; f < display.Frames; f += step)
            {
                float score = f * 0.015f;
                if (rootTrack >= 0)
                    score += Quaternion.Angle(display.Poses[f * stride + rootTrack].Rotation, tracks[rootTrack].RestRotation) * 1.2f;
                if (chestTrackIndex >= 0)
                    score += Quaternion.Angle(display.Poses[f * stride + chestTrackIndex].Rotation, tracks[chestTrackIndex].RestRotation) * 1.5f;
                if (headTrack >= 0)
                    score += Quaternion.Angle(display.Poses[f * stride + headTrack].Rotation, tracks[headTrack].RestRotation) * 0.8f;
                if (score < bestScore)
                {
                    bestScore = score;
                    calmDisplayFrame = f;
                }
            }

            // Detect non-weapon body/hair bones whose prefab bind pose is collapsed to ~0.01 scale
            // (e.g., GFL2 dual Dorm/Fight hair rigs where the active Fight hair is scaled to 0.01 in
            // the prefab and popped to 1.0 in BOTH display and combat animations) and promote their
            // EffectiveRest/EffectiveBind to the symmetrical upright combat frame-0 pose while leaving
            // SourceBone.Bind untouched for mesh bindposes.
            var boneIndexByName = new Dictionary<string, int>(bones.Length, StringComparer.Ordinal);
            for (int b = 0; b < bones.Length; b++) boneIndexByName[bones[b].Name] = b;

            var animActivatedCollapsed = new bool[bones.Length];
            var foldedExtraLimbBones = new bool[bones.Length];
            bool anyActivatedCollapsed = false;

            // Detect non-driven extra mechanical arm subtrees (strictly OTs-14 skin1107402 Scapula1_L/R -> Robot*Finger*)
            // whose bind pose is horizontal 180-deg T-pose and promote their EffectiveRest to the native folded BarrackIdle pose.
            var childMap = new List<int>[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                int p = bones[b].Parent;
                if (p >= 0 && p < bones.Length)
                {
                    if (childMap[p] == null) childMap[p] = new List<int>(2);
                    childMap[p].Add(b);
                }
            }
            for (int r = 0; r < bones.Length; r++)
            {
                if (bones[r].Driver >= 0 || bones[r].Parent < 0) continue;
                string rn = bones[r].Name ?? string.Empty;
                if (rn != "Scapula1_L" && rn != "Scapula1_R" && rn != "Shoulder2_L" && rn != "Shoulder2_R")
                    continue;
                bool ancestorMarked = false;
                for (int p = bones[r].Parent; p >= 0; p = bones[p].Parent)
                    if (foldedExtraLimbBones[p]) { ancestorMarked = true; break; }
                if (ancestorMarked) continue;

                var sub = new List<int>(32) { r };
                bool hasRobotWristOrFinger = false;
                bool anyDrivenDescendant = false;
                for (int s = 0; s < sub.Count; s++)
                {
                    int u = sub[s];
                    if (bones[u].Driver >= 0) { anyDrivenDescendant = true; break; }
                    string un = bones[u].Name ?? string.Empty;
                    if (un.IndexOf("Robot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        un.StartsWith("Wrist1_", StringComparison.OrdinalIgnoreCase))
                        hasRobotWristOrFinger = true;
                    if (childMap[u] != null)
                        for (int k = 0; k < childMap[u].Count; k++) sub.Add(childMap[u][k]);
                }
                if (hasRobotWristOrFinger && !anyDrivenDescendant)
                {
                    for (int s = 0; s < sub.Count; s++)
                    {
                        foldedExtraLimbBones[sub[s]] = true;
                        anyActivatedCollapsed = true;
                    }
                }
            }

            for (int b = 0; b < bones.Length; b++)
            {
                if (foldedExtraLimbBones[b]) continue;
                if (bones[b].Driver >= 0 || bones[b].Parent < 0) continue;
                var rawLocal = bones[bones[b].Parent].Bind * bones[b].Rest;
                if (rawLocal.lossyScale.sqrMagnitude >= 0.05f) continue;
                if (IsCollapsedWeaponOrPropName(bones[b].Name)) continue;
                if (!trackByBone.TryGetValue(bones[b].Name, out int tIdx)) continue;

                // Ensure this collapsed bone is not a weapon/prop attached to a hand/wrist/finger
                bool underHand = false;
                for (int p = bones[b].Parent; p >= 0; p = bones[p].Parent)
                {
                    if (bones[p].Driver >= 0)
                    {
                        string dn = bones[p].Name ?? string.Empty;
                        if (dn.StartsWith("Wrist", StringComparison.Ordinal) ||
                            dn.StartsWith("Hand", StringComparison.Ordinal) ||
                            dn.IndexOf("Finger", StringComparison.Ordinal) >= 0 ||
                            dn.StartsWith("Thumb", StringComparison.Ordinal))
                            underHand = true;
                        break;
                    }
                }
                if (underHand) continue;

                var dPose = display.Poses[calmDisplayFrame * stride + tIdx];
                var cPose = combat.Poses[tIdx];
                if (dPose.Scale.sqrMagnitude > 0.25f && cPose.Scale.sqrMagnitude > 0.25f)
                {
                    animActivatedCollapsed[b] = true;
                    anyActivatedCollapsed = true;
                }
            }

            if (anyActivatedCollapsed)
            {
                var visited = new byte[bones.Length];
                var topo = new List<int>(bones.Length);
                void VisitBone(int idx)
                {
                    if (visited[idx] != 0) return;
                    visited[idx] = 1;
                    int p = bones[idx].Parent;
                    if (p >= 0) VisitBone(p);
                    visited[idx] = 2;
                    topo.Add(idx);
                }
                for (int b = 0; b < bones.Length; b++) VisitBone(b);

                for (int ti = 0; ti < topo.Count; ti++)
                {
                    int b = topo[ti];
                    int p = bones[b].Parent;
                    Matrix4x4 effLocal;
                    if (foldedExtraLimbBones[b] && trackByBone.TryGetValue(bones[b].Name, out int fIdx))
                    {
                        var dPose = display.Poses[calmDisplayFrame * stride + fIdx];
                        Vector3 dScale = dPose.Scale.sqrMagnitude > 0.25f ? dPose.Scale : Vector3.one;
                        effLocal = Matrix4x4.TRS(dPose.Position, dPose.Rotation.normalized, dScale);
                    }
                    else if (animActivatedCollapsed[b])
                    {
                        int tIdx = trackByBone[bones[b].Name];
                        var cPose = combat.Poses[tIdx];
                        effLocal = Matrix4x4.TRS(cPose.Position, cPose.Rotation.normalized, cPose.Scale);
                    }
                    else
                    {
                        effLocal = p < 0 ? bones[b].Rest : bones[p].Bind * bones[b].Rest;
                    }
                    bones[b].EffectiveRest = p < 0 ? effLocal : bones[p].EffectiveRest * effLocal;
                    bones[b].EffectiveBind = bones[b].EffectiveRest.inverse;
                }
            }

            ClassifiedBones = SecondaryRigClassifier.Classify(bones, Gfl2PhysicsCatalog.Find(SourceModel));
            for (int b = 0; b < bones.Length; b++)
            {
                if (foldedExtraLimbBones[b])
                {
                    var locked = ClassifiedBones[b];
                    locked.Role = SecondaryBoneRole.HoldRest;
                    ClassifiedBones[b] = locked;
                }
            }

            var boneRestScales = new Vector3[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                int p = bones[b].Parent;
                var localMat = p < 0 ? bones[b].EffectiveRest : bones[p].EffectiveBind * bones[b].EffectiveRest;
                boneRestScales[b] = localMat.lossyScale;
            }
            trackRestScales = new Vector3[stride];
            for (int t = 0; t < stride; t++)
            {
                trackRestScales[t] = boneIndexByName.TryGetValue(tracks[t].Name, out int bi)
                    ? boneRestScales[bi]
                    : Vector3.one;
            }

            // Reconstruct symmetrical model-space rotations for SecondaryPhysics CalmModelDir
            // (all simulated hair/cape/coat/sleeve chains use clean sculpted bind pose; rigid collars keep display angle).
            var calmBoneRots = new Quaternion[bones.Length];
            var computedCalm = new bool[bones.Length];
            Quaternion EvalCalmRot(int bIdx)
            {
                if (bIdx < 0) return Quaternion.identity;
                if (computedCalm[bIdx]) return calmBoneRots[bIdx];
                int p = bones[bIdx].Parent;
                Quaternion parentWorld = p >= 0 ? EvalCalmRot(p) : Quaternion.identity;
                string bn = bones[bIdx].Name;
                Quaternion localRot;
                bool isRigidCollar = !ClassifiedBones[bIdx].IsSimulated &&
                                     ClassifiedBones[bIdx].Role == SecondaryBoneRole.StructuredGarment &&
                                     (bn.IndexOf("Armor_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      bn.IndexOf("Collar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      bn.IndexOf("Necklace", StringComparison.OrdinalIgnoreCase) >= 0);
                if (isRigidCollar && trackByBone.TryGetValue(bn, out int tIdx))
                {
                    localRot = display.Poses[calmDisplayFrame * stride + tIdx].Rotation;
                }
                else
                {
                    var localMat = p < 0 ? bones[bIdx].EffectiveRest : bones[p].EffectiveBind * bones[bIdx].EffectiveRest;
                    localRot = localMat.rotation;
                }
                calmBoneRots[bIdx] = (parentWorld * localRot).normalized;
                computedCalm[bIdx] = true;
                return calmBoneRots[bIdx];
            }
            for (int b = 0; b < bones.Length; b++) EvalCalmRot(b);

            CalmBoneModelRotations = calmBoneRots;
            if (boneIndexByName.TryGetValue("Root_M", out int rootBoneIdx))
                CalmRootModelRotation = bones[rootBoneIdx].EffectiveRest.rotation.normalized;
            if (boneIndexByName.TryGetValue("Head_M", out int headBoneIdx))
                CalmHeadModelRotation = bones[headBoneIdx].EffectiveRest.rotation.normalized;
            if (boneIndexByName.TryGetValue("Chest_M", out int chestRestIdx))
                CalmChestModelRotation = bones[chestRestIdx].EffectiveRest.rotation.normalized;

            secondaryMeta = new SecondaryMeta[modeZeroTracks.Length];
            motionHiddenBoneFlags = new bool[bones.Length];

            for (int k = 0; k < modeZeroTracks.Length; k++)
            {
                int tIdx = modeZeroTracks[k];
                var track = tracks[tIdx];
                var dPose = display.Poses[calmDisplayFrame * stride + tIdx];
                var cPose = combat.Poses[tIdx]; // Frame 0 of c_{Model}_slg_Idle (two-handed weapon stance)

                int boneIdx = boneIndexByName.TryGetValue(track.Name, out int bi) ? bi : -1;
                SecondaryBoneInfo bInfo = boneIdx >= 0
                    ? ClassifiedBones[boneIdx]
                    : new SecondaryBoneInfo { Role = SecondaryBoneRole.HoldRest };

                bool activated = boneIdx >= 0 && animActivatedCollapsed[boneIdx];
                bool foldedExtra = boneIdx >= 0 && foldedExtraLimbBones[boneIdx];
                Vector3 restScale = boneIdx >= 0 ? boneRestScales[boneIdx] : Vector3.one;
                bool collapsedRestScale = restScale.sqrMagnitude < 0.05f;
                bool isFaceOrEye = boneIdx >= 0 && IsFacialOrEyeBoneChain(bones, boneIdx);
                bool bothCollapsed = !collapsedRestScale && !isFaceOrEye && dPose.Scale.sqrMagnitude < 0.05f && cPose.Scale.sqrMagnitude < 0.05f;
                bool dormOnlyProp = !collapsedRestScale && !isFaceOrEye && !foldedExtra && !activated && cPose.Scale.sqrMagnitude < 0.05f && dPose.Scale.sqrMagnitude >= 0.05f;
                bool animHiddenProp = bothCollapsed || dormOnlyProp;
                if (animHiddenProp && boneIdx >= 0)
                    motionHiddenBoneFlags[boneIdx] = true;
                Vector3 resolvedScale = foldedExtra
                    ? (dPose.Scale.sqrMagnitude > 0.25f ? dPose.Scale : Vector3.one)
                    : (activated ? cPose.Scale : (collapsedRestScale ? restScale : (animHiddenProp ? Vector3.zero : restScale)));
                Vector3 basePos = foldedExtra ? dPose.Position : (activated ? cPose.Position : track.RestPosition);
                Quaternion baseRot = foldedExtra ? dPose.Rotation.normalized : (activated ? cPose.Rotation.normalized : track.RestRotation);

                var meta = new SecondaryMeta
                {
                    TrackIndex = tIdx,
                    Role = bInfo.Role,
                    ArmSide = bInfo.ArmSide,
                    UnarmedPosition = basePos,
                    UnarmedRotation = baseRot,
                    ArmedPosition = basePos,
                    ArmedRotation = baseRot,
                    CalmScale = resolvedScale
                };

                // All garments, hair, capes, sleeves, vests, and pendants start from their clean, 100% symmetrical
                // sculpted bind pose (RestPosition & RestRotation), avoiding asymmetric Barrack tilts and avoiding
                // slg_Idle's 45-deg yawed torso counter-rotations. Only limb-parented *_sec armpit bridges (e.g.
                // Elbow_L_sec) blend gently when holding a weapon.
                if (bInfo.Role == SecondaryBoneRole.LimbBridgeSec)
                {
                    meta.ArmedPosition = ClampPosOffset(track.RestPosition, cPose.Position, 0.045f);
                    meta.ArmedRotation = ClampRotAngle(track.RestRotation, cPose.Rotation, 28f);
                }

                secondaryMeta[k] = meta;
            }

            // Extract pure zero-mean GFL2 cyclic breathing & breeze waves from display (BarrackIdle)
            // for every secondary bone (0 static torso/head tilt bias, seamless loop closure!).
            boneToWaveTrack = new int[bones.Length];
            for (int b = 0; b < bones.Length; b++) boneToWaveTrack[b] = -1;
            var waveList = new List<SecondaryWaveTrack>(modeZeroTracks.Length);

            int fCount = display.Frames;
            if (fCount >= 4)
            {
                for (int k = 0; k < modeZeroTracks.Length; k++)
                {
                    int tIdx = modeZeroTracks[k];
                    string tName = tracks[tIdx].Name;
                    if (!boneIndexByName.TryGetValue(tName, out int bIdx)) continue;
                    var role = ClassifiedBones[bIdx].Role;
                    if (role == SecondaryBoneRole.HoldRest || role == SecondaryBoneRole.DrivenOrInvalid)
                        continue;

                    Quaternion qRef = display.Poses[tIdx].Rotation;
                    float sx = 0f, sy = 0f, sz = 0f, sw = 0f;
                    Vector3 posSum = Vector3.zero;
                    for (int f = 0; f < fCount; f++)
                    {
                        var pose = display.Poses[f * stride + tIdx];
                        Quaternion q = pose.Rotation;
                        if (Quaternion.Dot(q, qRef) < 0f)
                        {
                            q.x = -q.x; q.y = -q.y; q.z = -q.z; q.w = -q.w;
                        }
                        sx += q.x; sy += q.y; sz += q.z; sw += q.w;
                        posSum += pose.Position;
                    }
                    float qNorm = Mathf.Sqrt(sx * sx + sy * sy + sz * sz + sw * sw);
                    if (qNorm < 1e-5f) continue;
                    Quaternion qMean = new Quaternion(sx / qNorm, sy / qNorm, sz / qNorm, sw / qNorm);
                    Vector3 pMean = posSum / fCount;

                    float maxAng = 0f;
                    float maxDisp = 0f;
                    for (int f = 0; f < fCount; f++)
                    {
                        var pose = display.Poses[f * stride + tIdx];
                        float ang = Quaternion.Angle(qMean, pose.Rotation);
                        if (ang > maxAng) maxAng = ang;
                        float dp = (pose.Position - pMean).magnitude;
                        if (dp > maxDisp) maxDisp = dp;
                    }
                    if (maxAng < 0.08f && maxDisp < 0.0004f) continue;

                    Quaternion qLast = display.Poses[(fCount - 1) * stride + tIdx].Rotation;
                    float loopGap = Quaternion.Angle(qRef, qLast);
                    // Attenuate overly dramatic emote clips gently while preserving 100% of natural BarrackIdle sway
                    float gain = maxAng > 14f ? Mathf.Clamp(14f / maxAng, 0.35f, 1.0f) : 1.0f;

                    boneToWaveTrack[bIdx] = waveList.Count;
                    waveList.Add(new SecondaryWaveTrack
                    {
                        TrackIndex = tIdx,
                        InvMeanRot = Quaternion.Inverse(qMean),
                        MeanPos = pMean,
                        WaveGain = gain,
                        NeedsLoopFade = loopGap > 1.5f
                    });
                }
            }
            waveTracks = waveList.ToArray();
        }

        internal bool SampleSecondaryIdleWave(
            int sourceBoneIndex,
            float time,
            float amplitudeScale,
            out Quaternion localRotDelta,
            out Vector3 localPosDelta)
        {
            localRotDelta = Quaternion.identity;
            localPosDelta = Vector3.zero;
            if (amplitudeScale <= 0.001f || display == null || boneToWaveTrack == null ||
                sourceBoneIndex < 0 || sourceBoneIndex >= boneToWaveTrack.Length)
                return false;

            int wi = boneToWaveTrack[sourceBoneIndex];
            if (wi < 0) return false;

            ref var wt = ref waveTracks[wi];
            Clock(display, time, out int a, out int b, out float u);
            int stride = tracks.Length;
            var left = display.Poses[a * stride + wt.TrackIndex];
            var right = display.Poses[b * stride + wt.TrackIndex];

            Quaternion qCur = Quaternion.SlerpUnclamped(left.Rotation, right.Rotation, u);
            Vector3 pCur = Vector3.LerpUnclamped(left.Position, right.Position, u);

            float scale = amplitudeScale * wt.WaveGain;
            if (wt.NeedsLoopFade)
            {
                float normT = Mathf.Repeat(time, display.Duration) / Mathf.Max(0.01f, display.Duration);
                float edge = Mathf.Min(normT, 1f - normT);
                if (edge < 0.08f)
                {
                    float s = edge / 0.08f;
                    scale *= s * s * (3f - 2f * s);
                }
            }

            Quaternion rawDelta = (wt.InvMeanRot * qCur).normalized;
            if (rawDelta.w < 0f)
            {
                rawDelta.x = -rawDelta.x; rawDelta.y = -rawDelta.y; rawDelta.z = -rawDelta.z; rawDelta.w = -rawDelta.w;
            }
            localRotDelta = ClampRotAngle(Quaternion.identity, Quaternion.Slerp(Quaternion.identity, rawDelta, scale), 10.5f);
            localPosDelta = ClampPosOffset(Vector3.zero, (pCur - wt.MeanPos) * scale, 0.010f);
            return true;
        }

        private static Vector3 Vector(BinaryReader r) { return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }
        private static int Count(BinaryReader r, int lo, int hi) { int count = r.ReadInt32(); if (count < lo || count > hi) throw new InvalidDataException("Invalid expression data count."); return count; }
        private static string Text(BinaryReader r) { int n = r.ReadUInt16(); if (n < 1 || n > 200) throw new InvalidDataException("Invalid expression name."); return Encoding.UTF8.GetString(r.ReadBytes(n)); }

        private Clip ReadClip(BinaryReader r)
        {
            string sourceClip = Text(r);
            float rate = r.ReadSingle(), duration = r.ReadSingle();
            int frames = Count(r, 2, 3601);
            if (!(rate > 0 && duration > 0 && Mathf.Abs(duration * rate + 1f - frames) < .05f))
                throw new InvalidDataException("Invalid clipclock.");
            var clip = new Clip { Duration = duration, Frames = frames, Weights = new float[frames * ShapeCount], Poses = new JointFrame[frames * tracks.Length] };
            for (int i = 0; i < clip.Weights.Length; i++) clip.Weights[i] = r.ReadSingle();
            for (int i = 0; i < clip.Poses.Length; i++)
            {
                var position = Vector(r);
                var rotation = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                clip.Poses[i] = new JointFrame { Position = position, Rotation = rotation.normalized, Scale = Vector(r) };
            }
            return clip;
        }

        private Clip ReadClipV3(BinaryReader r)
        {
            string sourceClip = Text(r);
            float rate = r.ReadSingle(), duration = r.ReadSingle();
            int frames = Count(r, 2, 3601);
            if (!(rate > 0 && duration > 0 && Mathf.Abs(duration * rate + 1f - frames) < .05f))
                throw new InvalidDataException("Invalid clip clock.");
            int tCount = tracks.Length;
            var clip = new Clip { Duration = duration, Frames = frames, Weights = new float[frames * ShapeCount], Poses = new JointFrame[frames * tCount] };
            float[] halfTbl = SkinMeshPack.HalfToFloatTable;

            byte[] wBytes = r.ReadBytes(clip.Weights.Length * 2);
            for (int i = 0; i < clip.Weights.Length; i++)
                clip.Weights[i] = halfTbl[wBytes[i * 2] | (wBytes[i * 2 + 1] << 8)];

            if (tCount > 0)
            {
                float[] cur = new float[tCount * 10];
                byte[] f0Bytes = r.ReadBytes(tCount * 40);
                Buffer.BlockCopy(f0Bytes, 0, cur, 0, f0Bytes.Length);
                for (int ti = 0; ti < tCount; ti++)
                {
                    int b = ti * 10;
                    var q0 = new Quaternion(cur[b + 3], cur[b + 4], cur[b + 5], cur[b + 6]);
                    clip.Poses[ti] = new JointFrame
                    {
                        Position = new Vector3(cur[b], cur[b + 1], cur[b + 2]),
                        Rotation = q0.normalized,
                        Scale = new Vector3(cur[b + 7], cur[b + 8], cur[b + 9])
                    };
                }

                byte[] dBytes = r.ReadBytes((frames - 1) * tCount * 20);
                int dp = 0;
                for (int fr = 1; fr < frames; fr++)
                {
                    int rowBase = fr * tCount;
                    for (int ti = 0; ti < tCount; ti++)
                    {
                        int b = ti * 10;
                        for (int c = 0; c < 10; c++)
                        {
                            cur[b + c] += halfTbl[dBytes[dp] | (dBytes[dp + 1] << 8)];
                            dp += 2;
                        }
                        var q = new Quaternion(cur[b + 3], cur[b + 4], cur[b + 5], cur[b + 6]);
                        clip.Poses[rowBase + ti] = new JointFrame
                        {
                            Position = new Vector3(cur[b], cur[b + 1], cur[b + 2]),
                            Rotation = q.normalized,
                            Scale = new Vector3(cur[b + 7], cur[b + 8], cur[b + 9])
                        };
                    }
                }
            }
            return clip;
        }

        private static void Clock(Clip clip, float time, out int a, out int b, out float u)
        {
            float t = Mathf.Repeat(time, clip.Duration) / clip.Duration * (clip.Frames - 1);
            a = Mathf.Min(Mathf.FloorToInt(t), clip.Frames - 2);
            b = a + 1;
            u = t - a;
        }

        internal void ApplyDeathFace(SkinnedMeshRenderer target, float[] last)
        {
            for (int i = 0; i < ShapeCount; i++)
            {
                float w = deathWeights[i];
                if (Mathf.Abs(last[i] - w) < .0001f) continue;
                target.SetBlendShapeWeight(i, w);
                last[i] = w;
            }
        }

        internal void SampleBaseFaceWeights(bool portrait, float time, float blinkTime, float extraBlinkClosure, float[] dest)
        {
            var clip = portrait ? display : combat;
            Clock(clip, time, out int a, out int b, out float u);
            float closure = extraBlinkClosure;
            if (blink)
            {
                float phase = Mathf.Repeat(blinkTime, blinkInterval);
                if (phase > blinkInterval - blinkDuration)
                {
                    float t = (phase - blinkInterval + blinkDuration) / blinkDuration;
                    float wave = Mathf.Sin(t * Mathf.PI);
                    float nativeClosure = wave * wave * maxBlinkWeight;
                    if (nativeClosure > closure) closure = nativeClosure;
                }
            }
            float eyelidMax = Mathf.Max(100f, maxBlinkWeight);
            for (int i = 0; i < ShapeCount; i++)
            {
                float w = Mathf.LerpUnclamped(clip.Weights[a * ShapeCount + i], clip.Weights[b * ShapeCount + i], u);
                if (eyelids.Contains(i))
                    w = Mathf.Min(eyelidMax, Mathf.Max(w, closure));
                dest[i] = w;
            }
        }

        internal void ApplyFace(SkinnedMeshRenderer target, bool portrait, float time, float[] last)
        {
            var clip = portrait ? display : combat;
            Clock(clip, time, out int a, out int b, out float u);
            float closure = 0f;
            if (blink)
            {
                float phase = Mathf.Repeat(time, blinkInterval);
                if (phase > blinkInterval - blinkDuration)
                {
                    float t = (phase - blinkInterval + blinkDuration) / blinkDuration;
                    float wave = Mathf.Sin(t * Mathf.PI);
                    closure = wave * wave * maxBlinkWeight;
                }
            }
            for (int i = 0; i < ShapeCount; i++)
            {
                float w = Mathf.LerpUnclamped(clip.Weights[a * ShapeCount + i], clip.Weights[b * ShapeCount + i], u);
                if (eyelids.Contains(i))
                    w = Mathf.Min(Mathf.Max(100f, maxBlinkWeight), Mathf.Max(w, closure));
                if (Mathf.Abs(last[i] - w) < .0001f) continue;
                target.SetBlendShapeWeight(i, w);
                last[i] = w;
            }
        }

        internal Transform[] Bind(Dictionary<string, int> ids, Transform[] bones)
        {
            return Array.ConvertAll(tracks, t => bones[ids[t.Name]]);
        }

        internal void ValidateRig(SourceBone[] bones, string model)
        {
            HasFullPresentation = false;
            if (string.IsNullOrEmpty(SourceModel) || SourceModel != model)
                throw new InvalidDataException("A complete native body-motion stream is required for this model.");
            if (tracks.Length == 0)
            {
                ClassifiedBones = SecondaryRigClassifier.Classify(bones, Gfl2PhysicsCatalog.Find(SourceModel));
                secondaryMeta = Array.Empty<SecondaryMeta>();
                return;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(Array.ConvertAll(bones, b => b.Name), StringComparer.Ordinal);
            foreach (var track in tracks)
            {
                if (!seen.Add(track.Name)) throw new InvalidDataException("Repeated native motion bone: " + track.Name);
                if (!names.Contains(track.Name) || track.Mode == 1)
                    throw new InvalidDataException("Incomplete or incompatible native pose track: " + track.Name);
            }
            foreach (var bone in bones)
                if ((bone.Parent >= 0 || bone.Driver >= 0) &&
                    (bone.Name == null || !bone.Name.StartsWith("PhysRig_", StringComparison.Ordinal)) &&
                    !seen.Contains(bone.Name))
                    throw new InvalidDataException("Incomplete native body motion: " + bone.Name);

            BuildUprightSecondaryMetadata(bones);
            HasFullPresentation = true;
        }

        internal void RestoreGameplayBasis(Transform[] targets)
        {
            for (int i = 0; i < tracks.Length; i++)
                if (tracks[i].Mode == 2 || tracks[i].Mode == 4)
                {
                    targets[i].localPosition = tracks[i].RestPosition;
                    targets[i].localScale = trackRestScales != null && i < trackRestScales.Length
                        ? trackRestScales[i]
                        : Vector3.one;
                }
        }

        // Only pair consecutive writes on the private rig. Invalid data keeps
        // Unity's per-property validation and order, including partial updates.
        private static void WriteGameplayPose(Transform target, Vector3 p, Quaternion r)
        {
            float norm = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
            if (norm > .999f && norm < 1.001f &&
                Math.Abs(p.x) <= float.MaxValue && Math.Abs(p.y) <= float.MaxValue && Math.Abs(p.z) <= float.MaxValue)
            {
                target.SetLocalPositionAndRotation(p, r);
                return;
            }
            target.localPosition = p;
            target.localRotation = r;
        }

        private static bool UnderMount(Transform t, Transform attachment)
        {
            // The common case has no mount. Preserve Unity null semantics
            // for an actual wrapper and re-check ancestry on every use.
            return !ReferenceEquals(attachment, null) && attachment != null &&
                   (t == attachment || t.IsChildOf(attachment));
        }

        // Pre-IK pass: sets mode-4 finger/toe/prop rest tracks and HoldRest twist/breast tracks
        // BEFORE limb IK and JointDeformation.Apply() run.
        internal void ApplyPose(
            Transform[] targets,
            bool portrait,
            float time,
            bool layerHead,
            bool fullBody = false,
            Transform detachedAttachment = null,
            bool skipSecondary = false,
            float crouchBlend = 0f,
            bool settleDead = false)
        {
            if (tracks.Length == 0) return;
            if (!fullBody && !layerHead)
            {
                for (int k = 0; k < modeFourTracks.Length; k++)
                {
                    int i = modeFourTracks[k];
                    var t = targets[i];
                    if (UnderMount(t, detachedAttachment)) continue;
                    var track = tracks[i];
                    WriteGameplayPose(t, track.RestPosition, track.RestRotation);
                }

                if (secondaryMeta != null)
                {
                    for (int k = 0; k < secondaryMeta.Length; k++)
                    {
                        ref var meta = ref secondaryMeta[k];
                        if (!settleDead && !skipSecondary && meta.Role != SecondaryBoneRole.HoldRest)
                            continue;
                        var t = targets[meta.TrackIndex];
                        if (UnderMount(t, detachedAttachment)) continue;
                        WriteGameplayPose(t, meta.UnarmedPosition, meta.UnarmedRotation);
                        t.localScale = meta.CalmScale;
                    }
                }
                return;
            }

            var clip = portrait ? display : combat;
            Clock(clip, time, out int a, out int b, out float u);
            for (int i = 0; i < tracks.Length; i++)
            {
                var left = clip.Poses[a * tracks.Length + i];
                var right = clip.Poses[b * tracks.Length + i];
                var t = targets[i];
                var rot = Quaternion.SlerpUnclamped(left.Rotation, right.Rotation, u);
                if (detachedAttachment != null && (t == detachedAttachment || t.IsChildOf(detachedAttachment))) continue;
                var track = tracks[i];
                if (track.Mode == 4 && !fullBody)
                {
                    t.localPosition = track.RestPosition;
                    t.localRotation = track.RestRotation;
                }
                else if (track.Mode == 1)
                {
                    if (layerHead) t.localRotation = t.localRotation * rot;
                }
                else if (track.Mode == 2 && !fullBody)
                {
                    if (layerHead && (track.Name == "Head_M" || track.Name == "Neck_M" || track.Name == "Chest_M"))
                        t.localRotation = t.localRotation * Quaternion.Inverse(clip.Poses[i].Rotation) * rot;
                }
                else if (track.Mode == 3)
                {
                    if (fullBody)
                    {
                        t.localPosition += Vector3.LerpUnclamped(left.Position, right.Position, u) - track.RestPosition;
                        t.localRotation = t.localRotation * Quaternion.Inverse(track.RestRotation) * rot;
                    }
                }
                else
                {
                    t.localPosition = Vector3.LerpUnclamped(left.Position, right.Position, u);
                    t.localRotation = rot;
                    t.localScale = Vector3.LerpUnclamped(left.Scale, right.Scale, u);
                }
            }
        }

        // Post-IK / Post-JointDeformation pass: applies GFL2 BarrackIdle <-> slg_Idle garment poses
        // (sleeves, *_sec cardigan bridges, snug boleros/bodices/shoulder-caps, and split-cape root parting)
        // immediately before SecondaryPhysics.Step() runs, without overwriting JointDeformation twist/RBF!
        internal void ApplySecondaryPose(
            Transform[] targets,
            Transform detachedAttachment,
            float armBlendL,
            float armBlendR)
        {
            if (secondaryMeta == null || targets == null) return;
            float maxBlend = Mathf.Max(armBlendL, armBlendR);

            for (int k = 0; k < secondaryMeta.Length; k++)
            {
                ref var meta = ref secondaryMeta[k];
                if (meta.Role == SecondaryBoneRole.HoldRest) continue;

                var t = targets[meta.TrackIndex];
                if (t == null) continue;
                if (UnderMount(t, detachedAttachment)) continue;

                if (meta.Role == SecondaryBoneRole.FlowingChainChild)
                {
                    WriteGameplayPose(t, meta.UnarmedPosition, meta.UnarmedRotation);
                    t.localScale = meta.CalmScale;
                    continue;
                }

                float w = meta.ArmSide < 0 ? armBlendL : (meta.ArmSide > 0 ? armBlendR : maxBlend);
                if (w <= 0.001f)
                {
                    WriteGameplayPose(t, meta.UnarmedPosition, meta.UnarmedRotation);
                }
                else if (w >= 0.999f)
                {
                    WriteGameplayPose(t, meta.ArmedPosition, meta.ArmedRotation);
                }
                else
                {
                    t.localPosition = Vector3.Lerp(meta.UnarmedPosition, meta.ArmedPosition, w);
                    t.localRotation = Quaternion.Slerp(meta.UnarmedRotation, meta.ArmedRotation, w);
                }
                t.localScale = meta.CalmScale;
            }
        }
    }
}
