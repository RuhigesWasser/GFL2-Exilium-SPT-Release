using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Loads and blends genuine GFL2 offline-baked Maya nCloth 6-DOF secondary-bone locomotion clips
    // (0=Idle, 1=Walk, 2=Run, 3=Crouch) exported from the local GFL2 client (`secondary-motion.bin`, GF2SEC01).
    // 100% deterministic, 0.000mm jitter, preserving all authored 6-DOF cloth/cape/sleeve/hair curves.
    internal sealed class SecondaryMotionLibrary
    {
        internal struct TrackDef
        {
            public string Name;
            public byte SpaceMode; // 0=LocalDirect, 1=UprightChestYaw, 2=UprightHeadYaw, 3=UprightPelvisYaw
            public Vector3 RestPos;
            public Quaternion RestRot;
        }

        internal sealed class ClipData
        {
            public string Name;
            public float Rate;
            public float Duration;
            public int Frames;
            public float[] Data; // Flattened [Frames * TrackCount * 7]: px, py, pz, qx, qy, qz, qw
        }

        internal string Model { get; private set; }
        internal TrackDef[] Tracks { get; private set; }
        internal ClipData[] Clips { get; private set; } // [0]=Idle, [1]=Walk, [2]=Run, [3]=Crouch, [4]=ArmedIdle (optional)

        private SecondaryMotionLibrary() { }

        internal static SecondaryMotionLibrary TryLoad(string directory, string expectedModel)
        {
            if (string.IsNullOrEmpty(directory)) return null;
            string path = Path.Combine(directory, "secondary-motion.bin");
            if (!File.Exists(path)) return null;

            try
            {
                using (var fs = CompressedStream.OpenRead(path))
                using (var r = new BinaryReader(fs))
                {
                    string sig = Encoding.ASCII.GetString(r.ReadBytes(8));
                    bool isV2 = sig == "GF2SEC02";
                    if (!isV2 && sig != "GF2SEC01") return null;

                    string model = ReadText(r);
                    if (!string.IsNullOrEmpty(expectedModel) &&
                        !string.Equals(model, expectedModel, StringComparison.OrdinalIgnoreCase))
                        return null;

                    int trackCount = r.ReadInt32();
                    int clipCount = r.ReadInt32();
                    if (trackCount <= 0 || trackCount > 512 || clipCount <= 0 || clipCount > 8)
                        return null;

                    var tracks = new TrackDef[trackCount];
                    for (int i = 0; i < trackCount; i++)
                    {
                        int nameLen = r.ReadUInt16();
                        byte mode = r.ReadByte();
                        string name = Encoding.UTF8.GetString(r.ReadBytes(nameLen));
                        Vector3 rp = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        Quaternion rr = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()).normalized;
                        tracks[i] = new TrackDef
                        {
                            Name = name,
                            SpaceMode = mode,
                            RestPos = rp,
                            RestRot = rr
                        };
                    }

                    var clips = new ClipData[clipCount];
                    for (int c = 0; c < clipCount; c++)
                    {
                        string cname = ReadText(r);
                        float rate = r.ReadSingle();
                        float dur = r.ReadSingle();
                        int frames = r.ReadInt32();
                        if (frames < 2 || frames > 3601 || dur <= 1e-4f) return null;

                        int floatCount = frames * trackCount * 7;
                        var data = new float[floatCount];
                        if (isV2)
                        {
                            float[] halfTbl = SkinMeshPack.HalfToFloatTable;
                            int rowFloats = trackCount * 7;
                            byte[] f0Bytes = r.ReadBytes(rowFloats * 4);
                            if (f0Bytes.Length != rowFloats * 4) return null;
                            Buffer.BlockCopy(f0Bytes, 0, data, 0, f0Bytes.Length);
                            byte[] dBytes = r.ReadBytes((frames - 1) * rowFloats * 2);
                            if (dBytes.Length != (frames - 1) * rowFloats * 2) return null;
                            int dp = 0;
                            for (int fr = 1; fr < frames; fr++)
                            {
                                int prevOff = (fr - 1) * rowFloats;
                                int curOff = fr * rowFloats;
                                for (int k = 0; k < rowFloats; k++)
                                {
                                    data[curOff + k] = data[prevOff + k] + halfTbl[dBytes[dp] | (dBytes[dp + 1] << 8)];
                                    dp += 2;
                                }
                            }
                        }
                        else
                        {
                            byte[] rawBytes = r.ReadBytes(floatCount * 4);
                            if (rawBytes.Length != floatCount * 4) return null;
                            Buffer.BlockCopy(rawBytes, 0, data, 0, rawBytes.Length);
                        }

                        clips[c] = new ClipData
                        {
                            Name = cname,
                            Rate = rate,
                            Duration = dur,
                            Frames = frames,
                            Data = data
                        };
                    }

                    return new SecondaryMotionLibrary
                    {
                        Model = model,
                        Tracks = tracks,
                        Clips = clips
                    };
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Could not load secondary-motion.bin: " + e.Message);
                return null;
            }
        }

        private static string ReadText(BinaryReader r)
        {
            int len = r.ReadUInt16();
            if (len == 0 || len > 256) throw new InvalidDataException("Invalid text length");
            return Encoding.UTF8.GetString(r.ReadBytes(len));
        }

        internal int[] BindToSkeleton(Dictionary<string, int> ids)
        {
            var map = new int[Tracks.Length];
            for (int i = 0; i < Tracks.Length; i++)
                map[i] = ids != null && ids.TryGetValue(Tracks[i].Name, out int bi) ? bi : -1;
            return map;
        }

        private static void Clock(ClipData clip, float time, out int f0, out int f1, out float u)
        {
            float t = Mathf.Repeat(time, clip.Duration) / clip.Duration * (clip.Frames - 1);
            f0 = Mathf.Clamp(Mathf.FloorToInt(t), 0, clip.Frames - 2);
            f1 = f0 + 1;
            u = Mathf.Clamp01(t - f0);
        }

        private static void SampleTrack(ClipData clip, int trackCount, int trackIdx, int f0, int f1, float u, out Vector3 pos, out Quaternion rot)
        {
            int off0 = (f0 * trackCount + trackIdx) * 7;
            int off1 = (f1 * trackCount + trackIdx) * 7;
            float[] d = clip.Data;

            pos = new Vector3(
                d[off0] + (d[off1] - d[off0]) * u,
                d[off0 + 1] + (d[off1 + 1] - d[off0 + 1]) * u,
                d[off0 + 2] + (d[off1 + 2] - d[off0 + 2]) * u);

            float q0x = d[off0 + 3], q0y = d[off0 + 4], q0z = d[off0 + 5], q0w = d[off0 + 6];
            float q1x = d[off1 + 3], q1y = d[off1 + 4], q1z = d[off1 + 5], q1w = d[off1 + 6];
            if (q0x * q1x + q0y * q1y + q0z * q1z + q0w * q1w < 0f)
            {
                q1x = -q1x; q1y = -q1y; q1z = -q1z; q1w = -q1w;
            }
            float rx = q0x + (q1x - q0x) * u;
            float ry = q0y + (q1y - q0y) * u;
            float rz = q0z + (q1z - q0z) * u;
            float rw = q0w + (q1w - q0w) * u;
            float inv = 1f / Mathf.Max(1e-7f, Mathf.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw));
            rot = new Quaternion(rx * inv, ry * inv, rz * inv, rw * inv);
        }

        private static Quaternion UprightYawFrame(Transform bone, Quaternion boneRestRot, float liveTiltFollow)
        {
            // Canonical forward (+Z) of bone relative to its rest orientation
            Quaternion delta = bone.rotation * Quaternion.Inverse(boneRestRot);
            Vector3 fwd = delta * Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f)
            {
                fwd = delta * Vector3.up;
                fwd.y = 0f;
            }
            Quaternion uprightYaw = fwd.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(fwd.normalized, Vector3.up)
                : Quaternion.identity;

            if (liveTiltFollow <= 0.001f) return uprightYaw;
            return Quaternion.Slerp(uprightYaw, delta, liveTiltFollow).normalized;
        }

        internal void ApplyBlendedPose(
            Transform[] proxy,
            SourceBone[] source,
            int[] boundBoneIds,
            Transform detachedMountRoot,
            int chestIdx,
            int headIdx,
            int pelvisIdx,
            float idleClock,
            float walkClock,
            float runClock,
            float crouchClock,
            float wIdle,
            float wArmedIdle,
            float wWalk,
            float wRun,
            float wCrouch)
        {
            if (Clips == null || Clips.Length == 0 || boundBoneIds == null) return;

            int trackCount = Tracks.Length;
            int clipCount = Clips.Length;

            // Precompute clock indices for active states only
            int i0 = 0, i1 = 0, a0 = 0, a1 = 0, w0 = 0, w1 = 0, r0 = 0, r1 = 0, c0 = 0, c1 = 0;
            float iu = 0f, au = 0f, wu = 0f, ru = 0f, cu = 0f;
            bool hasArmed = clipCount > 4;
            if (!hasArmed)
            {
                wIdle += wArmedIdle;
                wArmedIdle = 0f;
            }
            bool useIdle = wIdle > 0.001f;
            bool useArmed = wArmedIdle > 0.001f && hasArmed;
            bool useWalk = wWalk > 0.001f && clipCount > 1;
            bool useRun = wRun > 0.001f && clipCount > 2;
            bool useCrouch = wCrouch > 0.001f && clipCount > 3;

            if (useIdle) Clock(Clips[0], idleClock, out i0, out i1, out iu);
            if (useArmed) Clock(Clips[4], idleClock, out a0, out a1, out au);
            if (useWalk) Clock(Clips[1], walkClock, out w0, out w1, out wu);
            if (useRun) Clock(Clips[2], runClock, out r0, out r1, out ru);
            if (useCrouch) Clock(Clips[3], crouchClock, out c0, out c1, out cu);

            // Compute EFT live gravity-aligned yaw frames once per frame
            Quaternion chestFrame = chestIdx >= 0
                ? UprightYawFrame(proxy[chestIdx], source[chestIdx].Rest.rotation, 0.22f)
                : Quaternion.identity;
            Quaternion headFrame = headIdx >= 0
                ? UprightYawFrame(proxy[headIdx], source[headIdx].Rest.rotation, 0.36f)
                : chestFrame;
            Quaternion pelvisFrame = pelvisIdx >= 0
                ? UprightYawFrame(proxy[pelvisIdx], source[pelvisIdx].Rest.rotation, 0.24f)
                : chestFrame;

            for (int t = 0; t < trackCount; t++)
            {
                int bIdx = boundBoneIds[t];
                if (bIdx < 0) continue;
                Transform bt = proxy[bIdx];
                if (bt == null) continue;
                if (detachedMountRoot != null && (bt == detachedMountRoot || bt.IsChildOf(detachedMountRoot)))
                    continue;

                Vector3 posSum = Vector3.zero;
                float qx = 0f, qy = 0f, qz = 0f, qw = 0f;
                float refX = 0f, refY = 0f, refZ = 0f, refW = 1f;
                bool hasRef = false;
                float totalW = 0f;

                void Accum(ClipData clip, int fa, int fb, float fu, float weight)
                {
                    SampleTrack(clip, trackCount, t, fa, fb, fu, out Vector3 sp, out Quaternion sq);
                    posSum += sp * weight;
                    if (!hasRef)
                    {
                        refX = sq.x; refY = sq.y; refZ = sq.z; refW = sq.w;
                        hasRef = true;
                    }
                    else if (sq.x * refX + sq.y * refY + sq.z * refZ + sq.w * refW < 0f)
                    {
                        sq.x = -sq.x; sq.y = -sq.y; sq.z = -sq.z; sq.w = -sq.w;
                    }
                    qx += sq.x * weight;
                    qy += sq.y * weight;
                    qz += sq.z * weight;
                    qw += sq.w * weight;
                    totalW += weight;
                }

                if (useIdle) Accum(Clips[0], i0, i1, iu, wIdle);
                if (useArmed) Accum(Clips[4], a0, a1, au, wArmedIdle);
                if (useWalk) Accum(Clips[1], w0, w1, wu, wWalk);
                if (useRun) Accum(Clips[2], r0, r1, ru, wRun);
                if (useCrouch) Accum(Clips[3], c0, c1, cu, wCrouch);

                if (totalW <= 1e-5f) continue;

                float invW = 1f / totalW;
                Vector3 finalPos = posSum * invW;
                float qLen = Mathf.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                Quaternion finalRot = qLen > 1e-6f
                    ? new Quaternion(qx / qLen, qy / qLen, qz / qLen, qw / qLen)
                    : Tracks[t].RestRot;

                bt.localPosition = finalPos;
                byte mode = Tracks[t].SpaceMode;
                if (mode == 0)
                {
                    bt.localRotation = finalRot;
                }
                else if (mode == 1)
                {
                    bt.rotation = (chestFrame * finalRot).normalized;
                }
                else if (mode == 2)
                {
                    bt.rotation = (headFrame * finalRot).normalized;
                }
                else
                {
                    bt.rotation = (pelvisFrame * finalRot).normalized;
                }
            }
        }
    }
}
