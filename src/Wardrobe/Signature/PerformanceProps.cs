using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        internal void SamplePerformanceProps(AppearancePack.PerformanceProps props)
        {
            if (props == null || !signatureActive) return;
            var clip = CurrentSignature;
            if (clip == null) return;
            clip.SampleProps(props, playingInspection, signatureTime);
        }
    }

    internal sealed partial class SignatureMotion
    {
        internal void SampleProps(AppearancePack.PerformanceProps props, bool inspection, float seconds)
        {
            if (seconds < Duration)
                props.Sample(inspection ? 2 : 0, seconds / Duration);
            else
                props.Sample(1, Mathf.Repeat(seconds - Duration, loopDuration) / loopDuration);
        }
    }

    internal sealed partial class AppearancePack
    {
        // A prop belongs to one performance. Never modify the shared outfit or
        // its battle, shadow, first-person, or dormitory bone palette.
        internal PerformanceProps OpenPerformanceProps(OriginalRig rig, int layer, bool contact)
        {
            string model = rig?.RefitModelName;
            if (IsEnemyPack || string.IsNullOrEmpty(model) || model != Motion?.SourceModel ||
                Path.GetFileName(model) != model || !rig.Holder) return null;
            string file = Path.Combine(commonDirectory, "SignatureMotion", "Props", model + ".bin");
            string scene = contact ? null : Path.Combine(commonDirectory, "SignatureMotion", "Props", "Scenes", model + ".bin");
            PerformanceProps lease = null;
            if (File.Exists(file))
            {
                lease = new PerformanceProps();
                try
                {
                    using (var input = new BinaryReader(CompressedStream.OpenRead(file)))
                        lease.Read(input, this, rig, model, layer, contact);
                }
                catch (Exception e)
                {
                    lease.Dispose();
                    Rendering.Plugin.Log?.LogWarning("Performance props skipped for " + model + ": " + e.Message);
                }
            }
            if (scene != null && File.Exists(scene))
            {
                if (lease == null) lease = new PerformanceProps();
                lease.OpenScene(scene, rig, layer);
            }
            if (lease != null && lease.HasParts) return lease;
            lease?.Dispose();
            return null;
        }

        internal sealed partial class PerformanceProps : IDisposable
        {
            private sealed class Part
            {
                internal SkinnedMeshRenderer Skin;
                internal Mesh Mesh;
                internal GameObject Owner;
                internal Rendering.NativeLayer Native;
                internal readonly int[][] Windows = new int[4][];
                internal readonly int[] Last = new int[4];

                internal void Sample(int phase, float position)
                {
                    if (!Skin) return;
                    bool visible = false;
                    var windows = Windows[phase];
                    int frame = Mathf.RoundToInt(Mathf.Clamp01(position) * Last[phase]);
                    for (int i = 0; i < windows.Length; i += 2)
                    {
                        if (frame < windows[i]) break;
                        if (frame < windows[i + 1]) { visible = true; break; }
                    }
                    if (Skin.enabled != visible) Skin.enabled = visible;
                }

                internal void Release()
                {
                    try
                    {
                        if (Skin) { Skin.enabled = false; Native?.Unregister(Skin); }
                    }
                    finally
                    {
                        try { if (Owner) Object.Destroy(Owner); }
                        finally { if (Mesh) Object.Destroy(Mesh); }
                    }
                }
            }

            private static void ReleaseParts(List<Part> parts)
            {
                // Camera teardown can invalidate a native command buffer while
                // the rest of a costume still has independent objects to release.
                foreach (var part in parts)
                {
                    try { part.Release(); }
                    catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("Performance part cleanup: " + ex.Message); }
                }
                parts.Clear();
            }

            private readonly List<Part> pieces = new List<Part>();
            private readonly HashSet<string> animated = new HashSet<string>(StringComparer.Ordinal);

            private PerformanceScene scene;
            internal bool HasParts => pieces.Count != 0 || scene != null;

            internal void Sample(int phase, float position)
            {
                foreach (var p in pieces) p.Sample(phase, position);
                scene?.Sample(phase == 0, position);
            }

            // Camera_Look/Aroud uses the original clip's 60 Hz clock. The bridge
            // supplies its own entry and exit blend, independent of refit playback.
            internal void SampleContact(float seconds, bool posed)
            {
                foreach (var p in pieces)
                {
                    // A transition may keep the camera moving after releasing
                    // the pose. The first and last authored frames can be visible.
                    if (posed) p.Sample(3, seconds < 0f ? 0f : seconds * 60f / p.Last[3]);
                    else if (p.Skin && p.Skin.enabled) p.Skin.enabled = false;
                }
            }

            internal ICollection<string> PerformanceJoints => animated;

            private static int Limit(int n, int lo, int hi)
            {
                if (n < lo || n > hi) throw new InvalidDataException("Invalid prop count");
                return n;
            }

            private static string Name(BinaryReader f)
            {
                int n = Limit(f.ReadUInt16(), 1, 512);
                var data = f.ReadBytes(n);
                if (data.Length != n) throw new EndOfStreamException();
                return Encoding.UTF8.GetString(data);
            }

            private static float[] Floats(BinaryReader f, int count)
            {
                int n = checked(count * 4);
                var bytes = f.ReadBytes(n);
                if (bytes.Length != n) throw new EndOfStreamException();
                var data = new float[count];
                Buffer.BlockCopy(bytes, 0, data, 0, n);
                for (int i = 0; i < count; i++)
                    if (float.IsNaN(data[i]) || float.IsInfinity(data[i]))
                        throw new InvalidDataException("Non-finite prop data");
                return data;
            }

            internal void Read(BinaryReader f, AppearancePack pack, OriginalRig rig, string model, int layer, bool contact)
            {
                if (Encoding.ASCII.GetString(f.ReadBytes(8)) != "GFSTG801" || Name(f) != model)
                    throw new InvalidDataException("Mismatched performance model");
                int count = Limit(f.ReadUInt16(), 1, 64);
                var byName = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < rig.SourceBones.Length; ++i) byName[rig.SourceBones[i].Name] = i;
                for (int i = 0; i < count; ++i)
                {
                    byte route = f.ReadByte();
                    int length = Limit(f.ReadInt32(), 1, 16777216);
                    long end = f.BaseStream.Position + length;
                    if (end > f.BaseStream.Length || route < 1 || route > 3)
                        throw new InvalidDataException("Invalid prop block");
                    if ((route & (contact ? 2 : 1)) == 0) { f.BaseStream.Position = end; continue; }
                    var part = new Part();
                    pieces.Add(part);
                    ReadPart(f, part, pack, rig, byName, layer, contact);
                    if (f.BaseStream.Position != end) throw new InvalidDataException("Invalid prop block length");
                }
                if (f.BaseStream.Position != f.BaseStream.Length) throw new InvalidDataException("Trailing prop data");
            }

            private void ReadPart(BinaryReader f, Part part, AppearancePack pack, OriginalRig rig,
                Dictionary<string, int> byName, int layer, bool contact)
            {
                string title = Name(f);
                int n = Limit(f.ReadUInt16(), 1, 255);
                var palette = new int[n];
                var bind = new Matrix4x4[n];
                for (int j = 0; j < n; ++j)
                {
                    string key = Name(f);
                    if (!byName.TryGetValue(key, out palette[j]) || key.StartsWith("PhysRig_", StringComparison.Ordinal))
                        throw new InvalidDataException("Wrong prop joint " + key);
                    if (contact)
                    {
                        // A parent (for example the rope pivot) may have no direct vertex weights.
                        for (int at = palette[j]; at >= 0 && rig.SourceBones[at].Driver < 0; at = rig.SourceBones[at].Parent)
                        {
                            if (!animated.Add(rig.SourceBones[at].Name)) break;
                        }
                    }
                    var m = Floats(f, 16);
                    for (int r = 0; r < 4; ++r)
                        for (int c = 0; c < 4; ++c) bind[j][r, c] = m[4 * r + c];
                }
                var bones = rig.Palette(palette);
                ReadGeometry(f, part, title, bind, bones, pack.FindMaterialByName, rig.Holder, layer);
                for (int phase = 0; phase < 4; ++phase)
                {
                    int last = part.Last[phase] = Limit(f.ReadUInt16(), 2, 3601) - 1;
                    int runs = Limit(f.ReadUInt16(), 0, (last + 2) / 2);
                    var frames = part.Windows[phase] = new int[runs * 2];
                    for (int j = 0; j < frames.Length; j++)
                        frames[j] = Limit(f.ReadUInt16(), j == 0 ? 0 : frames[j-1] + 1, last + 1);
                }
                part.Native = pack.OriginalLibrary?.Layer;
                part.Native?.Register(part.Skin, rig, 0, true, null, rig.Holder, false, null, performanceProp: true);
            }

            private static void ReadGeometry(BinaryReader f, Part part, string title, Matrix4x4[] bind,
                Transform[] bones, Func<string, Material> material, Transform parent, int layer)
            {
                int n = bones.Length;
                int size = Limit(f.ReadInt32(), 3, 65535);
                var v = Floats(f, size * 18);
                var pos = new Vector3[size]; var normal = new Vector3[size]; var tangent = new Vector4[size];
                var uv = new Vector2[size]; var uv2 = new Vector2[size]; var color = new Color[size];
                var joints = f.ReadBytes(size * 4);
                var weights = Floats(f, size * 4);
                var skin = new BoneWeight[size];
                for (int i = 0; i < size; i++)
                {
                    int k = i * 18, o = i * 4;
                    pos[i] = new Vector3(v[k], v[k+1], v[k+2]);
                    normal[i] = new Vector3(v[k+3], v[k+4], v[k+5]);
                    tangent[i] = new Vector4(v[k+6], v[k+7], v[k+8], v[k+9]);
                    uv[i] = new Vector2(v[k+10], v[k+11]);
                    uv2[i] = new Vector2(v[k+12], v[k+13]);
                    color[i] = new Color(v[k+14], v[k+15], v[k+16], v[k+17]);
                    float total = 0;
                    for (int j = o; j < o + 4; j++)
                    {
                        if (weights[j] < 0f || joints[j] >= n) throw new InvalidDataException("Invalid prop weight");
                        total += weights[j];
                    }
                    if (Mathf.Abs(total - 1f) > .001f) throw new InvalidDataException("Invalid prop weight sum");
                    skin[i] = new BoneWeight
                    {
                        boneIndex0 = joints[o], boneIndex1 = joints[o+1], boneIndex2 = joints[o+2], boneIndex3 = joints[o+3],
                        weight0 = weights[o], weight1 = weights[o+1], weight2 = weights[o+2], weight3 = weights[o+3]
                    };
                }
                int groups = Limit(f.ReadUInt16(), 1, 64);
                var mats = new Material[groups];
                var mesh = part.Mesh = new Mesh { name = "Performance " + title };
                mesh.vertices = pos; mesh.normals = normal; mesh.tangents = tangent;
                mesh.uv = uv; mesh.uv2 = uv2; mesh.colors = color;
                mesh.bindposes = bind; mesh.boneWeights = skin; mesh.subMeshCount = groups;
                for (int i = 0; i < groups; i++)
                {
                    string key = Name(f);
                    mats[i] = material(key);
                    if (!mats[i]) throw new InvalidDataException("Missing prop surface " + key);
                    int count = Limit(f.ReadInt32(), 3, 1500000);
                    if (count % 3 != 0) throw new InvalidDataException("Invalid prop faces");
                    var tri = new int[count];
                    for (int j = 0; j < count; ++j) tri[j] = Limit(f.ReadUInt16(), 0, size - 1);
                    mesh.SetTriangles(tri, i, false);
                }
                mesh.RecalculateBounds();
                var go = part.Owner = new GameObject(mesh.name) { layer = layer };
                go.transform.SetParent(parent, false);
                var body = part.Skin = go.AddComponent<SkinnedMeshRenderer>();
                body.enabled = false;
                body.quality = SkinQuality.Bone4;
                body.sharedMesh = mesh;
                body.rootBone = parent;
                body.bones = bones;
                body.sharedMaterials = mats;
                body.updateWhenOffscreen = true;
                body.skinnedMotionVectors = false;
                body.lightProbeUsage = LightProbeUsage.Off;
                body.reflectionProbeUsage = ReflectionProbeUsage.Off;
                body.shadowCastingMode = ShadowCastingMode.Off;
                body.receiveShadows = false;
                body.localBounds = new Bounds(Vector3.up, Vector3.one * 6f);
            }

            public void Dispose()
            {
                scene?.Dispose();
                scene = null;
                ReleaseParts(pieces);
                animated.Clear();
            }
        }
    }
}
