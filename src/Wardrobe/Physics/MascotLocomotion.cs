using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Lightweight offline-sampled GFL2 Idle + Walk clip player for non-humanoid mascots (e.g. mascot_greenmew).
    // Binary format "MSCTLOC1":
    //   int32 boneCount
    //   for each bone: uint16 nameLen, utf8 name
    //   Clip 0 (Idle): float fps, int32 frames, [frames * boneCount] of (px,py,pz, qx,qy,qz,qw)
    //   Clip 1 (Walk): float fps, int32 frames, [frames * boneCount] of (px,py,pz, qx,qy,qz,qw)
    internal sealed class MascotLocomotion
    {
        private struct ClipData
        {
            public float Fps;
            public int Frames;
            public Vector3[] Positions;
            public Quaternion[] Rotations;
        }

        private readonly string[] boneNames;
        private readonly ClipData idle;
        private readonly ClipData walk;

        private MascotLocomotion(string[] names, ClipData idleClip, ClipData walkClip)
        {
            boneNames = names;
            idle = idleClip;
            walk = walkClip;
        }

        internal static MascotLocomotion TryLoad(string directory)
        {
            if (string.IsNullOrEmpty(directory)) return null;
            string path = Path.Combine(directory, "mascot-locomotion.bin");
            if (!File.Exists(path)) return null;
            try
            {
                using (var fs = File.OpenRead(path))
                using (var r = new BinaryReader(fs))
                {
                    if (fs.Length < 24) return null;
                    string magic = Encoding.ASCII.GetString(r.ReadBytes(8));
                    if (magic != "MSCTLOC1") return null;
                    int boneCount = r.ReadInt32();
                    if (boneCount <= 0 || boneCount > 128) return null;
                    var names = new string[boneCount];
                    for (int i = 0; i < boneCount; i++)
                    {
                        int len = r.ReadUInt16();
                        if (len <= 0 || len > 200) return null;
                        names[i] = Encoding.UTF8.GetString(r.ReadBytes(len));
                    }
                    ClipData ReadClip()
                    {
                        float fps = r.ReadSingle();
                        int frames = r.ReadInt32();
                        if (fps <= 0.5f || fps > 240f || frames <= 0 || frames > 2000)
                            throw new InvalidDataException("Invalid mascot clip header.");
                        int total = frames * boneCount;
                        var pos = new Vector3[total];
                        var rot = new Quaternion[total];
                        for (int k = 0; k < total; k++)
                        {
                            pos[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                            rot[k] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()).normalized;
                        }
                        return new ClipData { Fps = fps, Frames = frames, Positions = pos, Rotations = rot };
                    }
                    var idleClip = ReadClip();
                    var walkClip = ReadClip();
                    return new MascotLocomotion(names, idleClip, walkClip);
                }
            }
            catch
            {
                return null;
            }
        }

        internal int[] Bind(Dictionary<string, int> lookup)
        {
            if (lookup == null) return Array.Empty<int>();
            var map = new int[boneNames.Length];
            for (int i = 0; i < boneNames.Length; i++)
                map[i] = lookup.TryGetValue(boneNames[i], out int idx) ? idx : -1;
            return map;
        }

        private static void SampleClip(in ClipData clip, int boneCount, int trackIdx, float timeSec, out Vector3 pos, out Quaternion rot)
        {
            if (clip.Frames <= 1)
            {
                pos = clip.Positions[trackIdx];
                rot = clip.Rotations[trackIdx];
                return;
            }
            float totalFrames = clip.Frames;
            float f = (timeSec * clip.Fps) % totalFrames;
            if (f < 0f) f += totalFrames;
            int f0 = Mathf.Clamp((int)f, 0, clip.Frames - 1);
            int f1 = (f0 + 1) % clip.Frames;
            float t = f - f0;
            int i0 = f0 * boneCount + trackIdx;
            int i1 = f1 * boneCount + trackIdx;
            pos = Vector3.Lerp(clip.Positions[i0], clip.Positions[i1], t);
            rot = Quaternion.Slerp(clip.Rotations[i0], clip.Rotations[i1], t);
        }

        internal void Apply(Transform[] proxy, int[] boundIndices, int actorRoot, int sourceRoot, Quaternion sourceRootRestLocalRot, Transform holder, float horizSpeed, float idleTime, float walkTime)
        {
            if (proxy == null || boundIndices == null || boundIndices.Length != boneNames.Length) return;
            float walkBlend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.InverseLerp(0.08f, 1.35f, horizSpeed)));
            int bc = boneNames.Length;
            for (int t = 0; t < bc; t++)
            {
                int bi = boundIndices[t];
                if (bi < 0 || bi >= proxy.Length || proxy[bi] == null) continue;
                if (bi == actorRoot && actorRoot != sourceRoot) continue;
                SampleClip(in idle, bc, t, idleTime, out Vector3 pIdle, out Quaternion rIdle);
                Vector3 pOut = pIdle;
                Quaternion rOut = rIdle;
                if (walkBlend > 0.001f)
                {
                    SampleClip(in walk, bc, t, walkTime, out Vector3 pWalk, out Quaternion rWalk);
                    pOut = Vector3.Lerp(pIdle, pWalk, walkBlend);
                    rOut = Quaternion.Slerp(rIdle, rWalk, walkBlend);
                }
                if (bi == sourceRoot)
                {
                    // Preserve EFT horizontal world position & heading while layering vertical paw-hop & body waddle tilt!
                    float restY = idle.Positions[t].y;
                    float dy = pOut.y - restY;
                    if (Mathf.Abs(dy) > 0.0001f && holder != null)
                        proxy[bi].position += holder.up * (dy * holder.lossyScale.y);
                    Quaternion animDelta = Quaternion.Inverse(sourceRootRestLocalRot) * rOut;
                    proxy[bi].rotation = proxy[bi].rotation * animDelta;
                }
                else
                {
                    proxy[bi].localPosition = pOut;
                    proxy[bi].localRotation = rOut;
                }
            }
        }
    }
}
