using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    [Serializable] internal sealed class JointResponseProfile { public int version; public string model; public CollarRange[] collars; public JointResponse[] responses; }
    [Serializable] internal sealed class CollarRange { public string bone, child; public float[] axis, up; public float yawMin, yawMax, pitchMin, pitchMax; }
    [Serializable] internal sealed class JointResponse { public string bone, driver; public bool keepRestRotation, sampledRotation, sampledScale; public float[] driverRestRotation, restPosition, restRotation; public JointResponseSample[] samples; }
    [Serializable] internal sealed class JointResponseSample { public float[] q, p, r, s; }

    // General topological pose-space joint twist & C1 compact-support RBF volume/garment solver:
    // - 100% axial upper-arm twist conservation (28% Shoulder + 72% ShoulderPart1 in worn-gear mode; 0% elbow seam step).
    // - Clean forearm twist pre-clear (`ResetForearmChainToRest`) + 50% calf twist distribution (`KneePart1_L/R`).
    // - Supports arbitrary authored corrective/cloth/gear response pairs (e.g. 30 bones on CommanderMale)
    //   using an 8-NN cubic Hermite C1 window with zero step-cache discontinuities.
    internal sealed class JointDeformation
    {
        private const int MaxNeighbors = 8;

        private sealed class Arm
        {
            internal int SideIndex; // 0 = L, 1 = R
            internal int Shoulder, UpperTwist, Elbow, Wrist;
            internal int[] Forearm;
            internal Quaternion ShoulderRestRot;
            internal Quaternion InvShoulderRestRot;
            internal Vector3 UpperTwistAxis;
            internal Quaternion NeutralWristLocalRot;
            internal float[] ForearmPartWeights;
            internal Vector3[] ForearmPosInElbow;
            internal Quaternion[] ForearmRotInElbow;
            internal bool[] ForearmNeedsParentPos;
        }

        private sealed class LegTwist
        {
            internal int Knee, KneePart1, Ankle;
            internal Quaternion NeutralAnkleLocalRot;
            internal Quaternion KneePartLocalRot;
        }

        private struct CorrectiveBinding
        {
            internal int Bone;
            internal int Driver;
            internal int Depth;
            internal bool IsUpperSleeveVolume;
            internal bool DirectChild;
            internal Quaternion InvDriverRestRot;
            internal Vector3 OriginalPos;
            internal Quaternion OriginalRot;
            internal JointResponse Response;
        }

        private readonly SourceBone[] source;
        private readonly Transform[] bones;
        private readonly Dictionary<string, int> ids;
        private readonly bool keepPartialShoulderTwist;
        private readonly Vector3[] localRestPos;
        private readonly Quaternion[] localRestRot;
        private readonly List<Arm> arms = new List<Arm>(2);
        private readonly List<LegTwist> legs = new List<LegTwist>(2);
        private readonly CorrectiveBinding[] correctives;
        private readonly bool shareLocalSamples;
        private readonly bool[] drivenCorrectiveMask;
        private readonly float[] distances = new float[MaxNeighbors];
        private readonly int[] nearest = new int[MaxNeighbors];

        internal JointDeformation(SourceBone[] definitions, Transform[] transforms, Dictionary<string, int> lookup, JointResponseProfile profile, bool wearTarkovGear = false)
        {
            source = definitions;
            bones = transforms;
            ids = lookup;
            keepPartialShoulderTwist = wearTarkovGear;
            drivenCorrectiveMask = new bool[source.Length];
            localRestPos = new Vector3[source.Length];
            localRestRot = new Quaternion[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                Matrix4x4 loc = Local(i);
                localRestPos[i] = Position(loc);
                localRestRot[i] = loc.rotation;
            }

            // 1. Arm upper-twist & forearm serial/parallel twist chains
            for (int sIdx = 0; sIdx < 2; sIdx++)
            {
                string side = sIdx == 0 ? "L" : "R";
                if (!ids.TryGetValue("Shoulder_" + side, out int shoulder) ||
                    !ids.TryGetValue("Elbow_" + side, out int elbow) ||
                    !ids.TryGetValue("Wrist_" + side, out int wrist))
                    continue;

                int upper = -1;
                if (ids.TryGetValue("ShoulderPart1_" + side, out int uCand) && source[uCand].Parent == shoulder && source[elbow].Parent == uCand)
                    upper = uCand;

                var chain = new List<int>();
                int at = source[wrist].Parent;
                while (at >= 0 && at != elbow) { chain.Add(at); at = source[at].Parent; }
                if (at != elbow) chain.Clear();
                else chain.Reverse();

                string exactElbowTwist = "Elbow_" + side + "_Twist";
                string partSuffix = "_" + side;
                for (int b = 0; b < source.Length; b++)
                {
                    if (source[b].Driver >= 0 || chain.Contains(b)) continue;
                    int bp = source[b].Parent;
                    if (bp != elbow && bp != shoulder) continue;
                    string bn = source[b].Name ?? string.Empty;
                    if (bn.Length == 0) continue;
                    if (bn.IndexOf("Armor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("Sleeve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("Cloth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("_Fix", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("_Sec", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    bool isParallelForeTwist =
                        (bn.IndexOf("ForeTwist", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         ((side == "L" && (bn.IndexOf(" L ", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                          (side == "R" && (bn.IndexOf(" R ", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("_R", StringComparison.OrdinalIgnoreCase) >= 0)))) ||
                        string.Equals(bn, exactElbowTwist, StringComparison.OrdinalIgnoreCase) ||
                        (bp == elbow && bn.StartsWith("ElbowPart", StringComparison.OrdinalIgnoreCase) && bn.EndsWith(partSuffix, StringComparison.OrdinalIgnoreCase));
                    if (isParallelForeTwist)
                        chain.Add(b);
                }

                if (upper >= 0 || chain.Count > 0)
                {
                    var forearmArr = chain.ToArray();
                    float span = (Position(source[wrist].Rest) - Position(source[elbow].Rest)).magnitude;
                    float invSpan = 1f / Mathf.Max(.0001f, span);
                    var partWeights = new float[forearmArr.Length];
                    var posInElbow = new Vector3[forearmArr.Length];
                    var rotInElbow = new Quaternion[forearmArr.Length];
                    var needsPos = new bool[forearmArr.Length];
                    for (int fk = 0; fk < forearmArr.Length; fk++)
                    {
                        int fb = forearmArr[fk];
                        float distFromElbow = (Position(source[fb].Rest) - Position(source[elbow].Rest)).magnitude;
                        partWeights[fk] = distFromElbow < 0.005f ? 0.40f : Mathf.Clamp01(distFromElbow * invSpan);
                        Matrix4x4 inElb = source[elbow].Bind * source[fb].Rest;
                        posInElbow[fk] = Position(inElb);
                        rotInElbow[fk] = inElb.rotation;
                        needsPos[fk] = source[fb].Parent != elbow && source[fb].Parent == shoulder;
                    }
                    arms.Add(new Arm
                    {
                        SideIndex = sIdx,
                        Shoulder = shoulder,
                        UpperTwist = upper,
                        Elbow = elbow,
                        Wrist = wrist,
                        Forearm = forearmArr,
                        ShoulderRestRot = localRestRot[shoulder],
                        InvShoulderRestRot = Quaternion.Inverse(localRestRot[shoulder]),
                        UpperTwistAxis = upper >= 0 ? localRestPos[upper].normalized : Vector3.right,
                        NeutralWristLocalRot = (source[elbow].Bind * source[wrist].Rest).rotation,
                        ForearmPartWeights = partWeights,
                        ForearmPosInElbow = posInElbow,
                        ForearmRotInElbow = rotInElbow,
                        ForearmNeedsParentPos = needsPos
                    });
                }

                // 2. Calf axial twist helper (KneePart1_L/R)
                if (ids.TryGetValue("Knee_" + side, out int knee) &&
                    ids.TryGetValue("KneePart1_" + side, out int kneePart) &&
                    ids.TryGetValue("Ankle_" + side, out int ankle) &&
                    source[kneePart].Parent == knee)
                {
                    legs.Add(new LegTwist
                    {
                        Knee = knee,
                        KneePart1 = kneePart,
                        Ankle = ankle,
                        NeutralAnkleLocalRot = (source[knee].Bind * source[ankle].Rest).rotation,
                        KneePartLocalRot = (source[knee].Bind * source[kneePart].Rest).rotation
                    });
                }
            }

            // 3. Enroll all authored pose-space responses + fallback analytic Shoulder_*_Fix
            var corrList = new List<CorrectiveBinding>(32);
            if (profile?.responses != null)
            {
                for (int i = 0; i < profile.responses.Length; i++)
                {
                    var r = profile.responses[i];
                    if (r == null || string.IsNullOrEmpty(r.bone) || string.IsNullOrEmpty(r.driver)) continue;
                    if (!ids.TryGetValue(r.bone, out int bIdx) || !ids.TryGetValue(r.driver, out int dIdx)) continue;
                    if (source[bIdx].Parent < 0 || source[dIdx].Parent < 0 || drivenCorrectiveMask[bIdx]) continue;
                    // Never allow a bone to be driven by itself or one of its own descendants (e.g. Cup_R <- RingFinger1_R)!
                    if (IsSelfOrDescendant(dIdx, bIdx)) continue;
                    drivenCorrectiveMask[bIdx] = true;
                    Matrix4x4 orig = source[dIdx].Bind * source[bIdx].Rest;
                    corrList.Add(new CorrectiveBinding
                    {
                        Bone = bIdx,
                        Driver = dIdx,
                        Depth = ComputeDepth(bIdx),
                        IsUpperSleeveVolume = r.bone.StartsWith("Shoulder", StringComparison.OrdinalIgnoreCase) ||
                                              r.bone.StartsWith("Arm_", StringComparison.OrdinalIgnoreCase),
                        DirectChild = source[bIdx].Parent == dIdx,
                        InvDriverRestRot = Quaternion.Inverse(localRestRot[dIdx]),
                        OriginalPos = Position(orig),
                        OriginalRot = orig.rotation,
                        Response = r
                    });
                }
            }

            foreach (string side in new[] { "L", "R" })
            {
                if (ids.TryGetValue("Shoulder_" + side + "_Fix", out int sFix) &&
                    ids.TryGetValue("Shoulder_" + side, out int sh) &&
                    source[sFix].Parent >= 0 && source[sh].Parent >= 0 &&
                    !drivenCorrectiveMask[sFix])
                {
                    drivenCorrectiveMask[sFix] = true;
                    Matrix4x4 orig = source[sh].Bind * source[sFix].Rest;
                    corrList.Add(new CorrectiveBinding
                    {
                        Bone = sFix,
                        Driver = sh,
                        Depth = ComputeDepth(sFix),
                        IsUpperSleeveVolume = true,
                        DirectChild = source[sFix].Parent == sh,
                        InvDriverRestRot = Quaternion.Inverse(localRestRot[sh]),
                        OriginalPos = Position(orig),
                        OriginalRot = orig.rotation,
                        Response = null
                    });
                }
            }

            corrList.Sort((a, b) =>
            {
                int cmp = a.Depth.CompareTo(b.Depth);
                return cmp != 0 ? cmp : a.Bone.CompareTo(b.Bone);
            });
            correctives = corrList.ToArray();
            int indirect = 0;
            for (int i = 0; i < correctives.Length; i++)
                if (!correctives[i].DirectChild && ++indirect == 2)
                {
                    shareLocalSamples = true;
                    break;
                }
        }

        private int ComputeDepth(int idx)
        {
            int d = 0;
            for (int cur = source[idx].Parent; cur >= 0 && d < 256; cur = source[cur].Parent)
                d++;
            return d;
        }

        private bool IsSelfOrDescendant(int candidateDescendant, int ancestor)
        {
            int guard = 0;
            for (int cur = candidateDescendant; cur >= 0 && guard < 256; cur = source[cur].Parent, guard++)
            {
                if (cur == ancestor) return true;
            }
            return false;
        }

        internal bool IsDrivenCorrective(int boneIndex)
        {
            return drivenCorrectiveMask != null && boneIndex >= 0 && boneIndex < drivenCorrectiveMask.Length && drivenCorrectiveMask[boneIndex];
        }

        // Clears EFT RForearm1..3 twist on serial forearm bones BEFORE unarmed Wrist local rotation is applied.
        internal void ResetForearmChainToRest(int sideIndex, float weight = 1f)
        {
            if (weight <= 0.0001f) return;
            for (int i = 0; i < arms.Count; i++)
            {
                var arm = arms[i];
                if (arm.SideIndex != sideIndex || arm.Forearm == null) continue;
                for (int k = 0; k < arm.Forearm.Length; k++)
                {
                    int b = arm.Forearm[k];
                    if (weight >= 0.9999f)
                    {
                        bones[b].SetLocalPositionAndRotation(localRestPos[b], localRestRot[b]);
                    }
                    else
                    {
                        bones[b].SetLocalPositionAndRotation(
                            Vector3.Lerp(bones[b].localPosition, localRestPos[b], weight),
                            Quaternion.Slerp(bones[b].localRotation, localRestRot[b], weight));
                    }
                }
            }
        }

        private Matrix4x4 Local(int i)
        {
            int p = source[i].Parent;
            return p < 0 ? source[i].Rest : source[p].Bind * source[i].Rest;
        }

        // This scratch table lives only inside one corrective sweep. A miss or slot
        // collision always samples the live local transform. Never retain a native handle.
        private const int LocalSlots = 32;
        private struct SampledLocal
        {
            internal IntPtr Owner;
            internal Matrix4x4 Value;
        }

        private static int Slot(IntPtr owner)
        {
            long key = owner.ToInt64();
            return (int)(((key >> 4) ^ (key >> 10)) & (LocalSlots - 1));
        }

        private static Matrix4x4 ReadCurrent(Transform t)
        {
            t.GetLocalPositionAndRotation(out var position, out var rotation);
            return Matrix4x4.TRS(position, rotation, t.localScale);
        }

        private Matrix4x4 ReadLocalMatrix(int index, Span<SampledLocal> locals)
        {
            var t = bones[index];
            if (locals.IsEmpty) return ReadCurrent(t);
            IntPtr owner = t.Pointer;
            ref var slot = ref locals[Slot(owner)];
            if (slot.Owner == owner && owner != IntPtr.Zero) return slot.Value;
            slot.Value = ReadCurrent(t);
            slot.Owner = owner;
            return slot.Value;
        }

        private static void InvalidateLocal(Transform fix, Span<SampledLocal> locals)
        {
            if (locals.IsEmpty) return;
            IntPtr owner = fix.Pointer;
            ref var slot = ref locals[Slot(owner)];
            if (slot.Owner == owner) slot.Owner = IntPtr.Zero;
        }

        private Matrix4x4 RelativeInRig(int a, int b, Span<SampledLocal> locals)
        {
            // The two paths overlap above their first common source bone. Read each shared
            // TRS once for this one correction only. A previous correction may have moved it.
            int delta = 0;
            for (int i = a; i >= 0; i = source[i].Parent) delta++;
            for (int i = b; i >= 0; i = source[i].Parent) delta--;
            var left = Matrix4x4.identity;
            var right = Matrix4x4.identity;
            while (delta > 0)
            {
                left = ReadLocalMatrix(a, locals) * left;
                a = source[a].Parent;
                delta--;
            }
            while (delta < 0)
            {
                right = ReadLocalMatrix(b, locals) * right;
                b = source[b].Parent;
                delta++;
            }
            while (a >= 0 && a != b)
            {
                left = ReadLocalMatrix(a, locals) * left;
                right = ReadLocalMatrix(b, locals) * right;
                a = source[a].Parent;
                b = source[b].Parent;
            }
            // Keep both products in leaf-to-root order, even for mirrored/non-uniform scale.
            for (; a >= 0; a = source[a].Parent)
            {
                var common = ReadLocalMatrix(a, locals);
                left = common * left;
                right = common * right;
            }
            return left.inverse * right;
        }

        private static Vector3 Position(Matrix4x4 m) { return m.GetColumn(3); }

        private static Quaternion Twist(Quaternion rotation, Vector3 axis)
        {
            if (axis.sqrMagnitude < 1e-8f) return Quaternion.identity;
            axis.Normalize();
            var vector = new Vector3(rotation.x, rotation.y, rotation.z);
            float dot = Vector3.Dot(vector, axis);
            var q = new Quaternion(axis.x * dot, axis.y * dot, axis.z * dot, rotation.w);
            float length = Mathf.Sqrt(Quaternion.Dot(q, q));
            if (length < .00001f) return Quaternion.identity;
            q = new Quaternion(q.x / length, q.y / length, q.z / length, q.w / length);
            return q.w < 0 ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q;
        }

        private Vector3 SourceOffset(JointResponse response, Quaternion joint, Vector3 fallback, out Quaternion correction, out Vector3 stretch)
        {
            correction = Quaternion.identity;
            stretch = Vector3.one;
            var samples = response?.samples;
            if (samples == null || samples.Length == 0) return fallback;
            if (joint.w < 0f) joint = new Quaternion(-joint.x, -joint.y, -joint.z, -joint.w);

            int kCount = Mathf.Min(MaxNeighbors, samples.Length);
            for (int i = 0; i < kCount; i++) { distances[i] = float.PositiveInfinity; nearest[i] = -1; }

            for (int i = 0; i < samples.Length; i++)
            {
                var a = samples[i].q;
                float dot = joint.x * a[0] + joint.y * a[1] + joint.z * a[2] + joint.w * a[3];
                float d = Mathf.Max(0f, 1f - dot * dot);
                if (d >= distances[kCount - 1]) continue;
                int n = 0;
                while (n < kCount && d >= distances[n]) n++;
                if (n == kCount) continue;
                for (int k = kCount - 1; k > n; k--) { distances[k] = distances[k - 1]; nearest[k] = nearest[k - 1]; }
                distances[n] = d;
                nearest[n] = i;
            }

            if (nearest[0] < 0) return fallback;
            if (distances[0] < 1e-7f)
            {
                var s0 = samples[nearest[0]];
                if (response.sampledRotation && s0.r != null)
                    correction = new Quaternion(s0.r[0], s0.r[1], s0.r[2], s0.r[3]).normalized;
                if (response.sampledScale && s0.s != null)
                    stretch = new Vector3(s0.s[0], s0.s[1], s0.s[2]);
                return new Vector3(s0.p[0], s0.p[1], s0.p[2]);
            }

            float dCut = kCount >= 4 && nearest[kCount - 1] >= 0 ? (distances[kCount - 1] + 1e-5f) : 2.0f;
            Vector3 sum = Vector3.zero, scales = Vector3.zero;
            Vector4 angular = Vector4.zero;
            Vector4 refRot = Vector4.zero;
            float total = 0f;

            for (int i = 0; i < kCount && nearest[i] >= 0; i++)
            {
                float di = distances[i];
                float u = kCount >= 4 ? Mathf.Clamp01(1f - di / dCut) : 1f;
                float window = u * u * (3f - 2f * u);
                float dAdj = di + 0.00025f;
                float weight = window / (dAdj * Mathf.Sqrt(dAdj));
                if (weight <= 1e-8f) continue;

                var smp = samples[nearest[i]];
                sum += new Vector3(smp.p[0], smp.p[1], smp.p[2]) * weight;
                total += weight;

                if (response.sampledScale && smp.s != null)
                    scales += new Vector3(smp.s[0], smp.s[1], smp.s[2]) * weight;

                if (response.sampledRotation && smp.r != null)
                {
                    var ori = new Vector4(smp.r[0], smp.r[1], smp.r[2], smp.r[3]);
                    if (refRot.sqrMagnitude < 0.5f)
                        refRot = ori.w < 0f ? -ori : ori;
                    angular += (Vector4.Dot(refRot, ori) < 0f ? -ori : ori) * weight;
                }
            }

            if (total <= 1e-8f) return fallback;
            if (response.sampledRotation && angular.sqrMagnitude > 1e-8f)
            {
                angular.Normalize();
                correction = new Quaternion(angular.x, angular.y, angular.z, angular.w);
            }
            if (response.sampledScale) stretch = scales / total;
            return sum / total;
        }

        internal void Apply(bool skipRbf = false, float pauldronSleeveSuppress = 0f)
        {
            // 1. Upper-arm & forearm axial twist distribution (precomputed rest matrices!)
            for (int ai = 0; ai < arms.Count; ai++)
            {
                var arm = arms[ai];
                var shoulder = bones[arm.Shoulder];
                var elbow = bones[arm.Elbow];
                var wrist = bones[arm.Wrist];
                var elbowRotation = elbow.rotation;
                var wristRotation = wrist.rotation;

                if (arm.UpperTwist >= 0)
                {
                    var upper = bones[arm.UpperTwist];
                    var delta = arm.InvShoulderRestRot * shoulder.localRotation;
                    var twist = Twist(delta, arm.UpperTwistAxis);
                    var upperRotation = upper.rotation;
                    if (keepPartialShoulderTwist)
                    {
                        var removedTwist = Quaternion.Slerp(Quaternion.identity, twist, 0.72f);
                        shoulder.localRotation = arm.ShoulderRestRot * delta * Quaternion.Inverse(removedTwist);
                        upper.rotation = upperRotation;
                        elbow.rotation = elbowRotation;
                    }
                    else
                    {
                        shoulder.localRotation = arm.ShoulderRestRot * delta * Quaternion.Inverse(twist);
                        upper.rotation = upperRotation;
                        elbow.rotation = elbowRotation;
                    }
                }

                if (arm.Forearm.Length > 0)
                {
                    var neutralWrist = elbow.rotation * arm.NeutralWristLocalRot;
                    Vector3 forearmVec = wrist.position - elbow.position;
                    if (forearmVec.sqrMagnitude > 1e-6f)
                    {
                        var forearmAxis = forearmVec.normalized;
                        var roll = Twist(wristRotation * Quaternion.Inverse(neutralWrist), forearmAxis);
                        Quaternion elbRot = elbow.rotation;
                        for (int fk = 0; fk < arm.Forearm.Length; fk++)
                        {
                            int bone = arm.Forearm[fk];
                            var basis = elbRot * arm.ForearmRotInElbow[fk];
                            Quaternion targetRot = Quaternion.Slerp(Quaternion.identity, roll, arm.ForearmPartWeights[fk]) * basis;
                            if (arm.ForearmNeedsParentPos[fk])
                                bones[bone].SetPositionAndRotation(elbow.TransformPoint(arm.ForearmPosInElbow[fk]), targetRot);
                            else
                                bones[bone].rotation = targetRot;
                        }
                        wrist.rotation = wristRotation;
                    }
                }
            }

            // 2. Calf axial twist distribution (KneePart1_L/R)
            for (int li = 0; li < legs.Count; li++)
            {
                var leg = legs[li];
                var knee = bones[leg.Knee];
                var kp = bones[leg.KneePart1];
                var ankle = bones[leg.Ankle];
                var ankleRotation = ankle.rotation;
                Vector3 calfVec = ankle.position - knee.position;
                if (calfVec.sqrMagnitude > 1e-6f)
                {
                    Quaternion kneeRot = knee.rotation;
                    var neutralAnkle = kneeRot * leg.NeutralAnkleLocalRot;
                    var calfRoll = Twist(ankleRotation * Quaternion.Inverse(neutralAnkle), calfVec.normalized);
                    var basis = kneeRot * leg.KneePartLocalRot;
                    kp.rotation = Quaternion.Slerp(Quaternion.identity, calfRoll, 0.50f) * basis;
                    ankle.rotation = ankleRotation;
                }
            }

            // 3. Topological pose-space corrective, garment & gear volume solver
            Span<SampledLocal> locals = shareLocalSamples ? stackalloc SampledLocal[LocalSlots] : default;
            locals.Clear();
            for (int ci = 0; ci < correctives.Length; ci++)
            {
                ref var c = ref correctives[ci];
                var fix = bones[c.Bone];
                var joint = c.InvDriverRestRot * bones[c.Driver].localRotation;
                if (joint.w < 0f) joint = new Quaternion(-joint.x, -joint.y, -joint.z, -joint.w);

                var counter = (c.Response != null && c.Response.keepRestRotation)
                    ? Quaternion.identity
                    : Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(joint), 0.5f);

                Vector3 position;
                Quaternion correction;
                Vector3 stretch;
                if (skipRbf || c.Response?.samples == null || c.Response.samples.Length == 0)
                {
                    position = counter * c.OriginalPos;
                    correction = Quaternion.identity;
                    stretch = Vector3.one;
                }
                else
                {
                    position = SourceOffset(c.Response, joint, counter * c.OriginalPos, out correction, out stretch);
                }

                var rotation = counter * c.OriginalRot * correction;
                if (c.IsUpperSleeveVolume && pauldronSleeveSuppress > 0.001f)
                {
                    position = Vector3.Lerp(position, c.OriginalPos, pauldronSleeveSuppress);
                    rotation = Quaternion.Slerp(rotation, c.OriginalRot, pauldronSleeveSuppress);
                    stretch = Vector3.Lerp(stretch, Vector3.one, pauldronSleeveSuppress);
                }
                if (c.DirectChild)
                {
                    fix.SetLocalPositionAndRotation(position, rotation);
                    if (c.Response?.sampledScale == true) fix.localScale = stretch;
                }
                else
                {
                    var relative = RelativeInRig(source[c.Bone].Parent, c.Driver, locals);
                    fix.SetLocalPositionAndRotation(relative.MultiplyPoint3x4(position), relative.rotation * rotation);
                    if (c.Response?.sampledScale == true)
                        fix.localScale = (relative * Matrix4x4.TRS(position, rotation, stretch)).lossyScale;
                }
                // Only this bone's local TRS changed. Ancestor and descendant local
                // values remain valid. Native identity also covers duplicate wrappers.
                InvalidateLocal(fix, locals);
            }
        }
    }
}
