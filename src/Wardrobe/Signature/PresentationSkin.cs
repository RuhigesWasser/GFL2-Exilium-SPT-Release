using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Barracks animations drive the original skeleton. The secondary solver is off
    // during playback, so weights mapped to its extra bones would stay in bind pose
    // while adjacent ornaments, seams and ribbons follow the authored tracks.
    internal sealed partial class AppearancePack
    {
        internal string PresentationVariant { get; set; }
        internal PresentationSkin ActivePresentation { get; private set; }

        // Hair and presentation tables describe the packaged vertex stream. Verify
        // the ordered original positions and the generated lining independently.
        private uint sockLiningStamp;

        private bool MatchesBindingGeometry(int slot, int count, uint hash)
        {
            Mesh mesh = parts[slot].Mesh;
            if (!mesh) return false;
            var lining = slot == 1 ? sockLiningSources : null;
            if (lining != null && count != sockSourceCount) return false;
            if (mesh.vertexCount - (lining?.Length ?? 0) != count) return false;
            Vector3[] points = mesh.vertices;
            return PresentationSkin.Stamp(points, 0, count) == hash &&
                (lining == null || PresentationSkin.Stamp(points, count, lining.Length) == sockLiningStamp);
        }

        // Extra transfers performed at load time are absent from the packaged
        // mesh. Retain only changed vertices, never a second copy of every outfit.
        private readonly Dictionary<int, BoneWeight>[] simulationTransfers = new Dictionary<int, BoneWeight>[3];

        private void RememberBeforeSimulation(int slot, int vertex, BoneWeight weight)
        {
            var dst = simulationTransfers[slot] ?? (simulationTransfers[slot] = new Dictionary<int, BoneWeight>());
            if (!dst.ContainsKey(vertex)) dst.Add(vertex, weight);
        }

        // The bridge and lounge both play keyed poses on their own rigs. They
        // can show the same costume simultaneously with the refit preview.
        // Only those three renderers belong to this lease. The caller owns
        // grounding, visibility masks, gaze and clip selection.
        internal IDisposable BindResidentSkin(OriginalRig rig, SkinnedMeshRenderer[] slots, float[] face)
        {
            if (rig == null || slots == null || slots.Length != 3) return null;
            for (int i = 0; i < slots.Length; ++i)
                if (!slots[i] || slots[i].sharedMesh != parts[i].Mesh) return null;

            var skin = PresentationSkin.ReadResident(this, rig);
            if (skin == null) return null;
            try
            {
                for (int i = 0; i < slots.Length; ++i)
                    skin.Attach(slots[i], i, i == 2 ? face : null);
                return skin;
            }
            catch
            {
                skin.Dispose();
                throw;
            }
        }

        internal sealed class PresentationSkin : IDisposable
        {
            private readonly AppearancePack pack;
            private readonly Transform holder;
            private readonly Mesh[] meshes = new Mesh[3];
            private readonly Transform[][] targets = new Transform[3][];
            private readonly List<Restoration> changes = new List<Restoration>(3);
            private bool moved;
            private Vector3 resting;
            private struct Restoration
            {
                public SkinnedMeshRenderer Renderer;
                public Mesh Before, After;
                public Transform[] Bones;
                public float[] Face;
            }

            internal int VertexCorrections { get; private set; }
            internal float StandingGap { get; private set; }
            internal Mesh MeshAt(int slot) => slot >= 0 && slot < meshes.Length ? meshes[slot] : null;

            private PresentationSkin(AppearancePack owner, OriginalRig rig)
            {
                pack = owner;
                holder = rig.Holder;
            }

            internal static PresentationSkin Load(AppearancePack owner, OriginalRig rig)
            {
                if (owner == null || !rig.FullPresentation || owner.ActivePresentation != null) return null;
                return ReadSkin(owner, rig, true);
            }

            internal static PresentationSkin ReadResident(AppearancePack owner, OriginalRig rig)
            {
                return ReadSkin(owner, rig, false);
            }

            private static PresentationSkin ReadSkin(AppearancePack owner, OriginalRig rig, bool refit)
            {
                string model = rig.RefitModelName;
                if (owner.IsEnemyPack || string.IsNullOrEmpty(model) || Path.GetFileName(model) != model ||
                    owner.Motion?.SourceModel != model)
                    return null;

                string path = Path.Combine(owner.commonDirectory, "SignatureMotion", "Presentation", model + ".bin");
                if (!File.Exists(path)) return null;
                var result = new PresentationSkin(owner, rig);
                try
                {
                    using (var stream = CompressedStream.OpenRead(path))
                    using (var file = new BinaryReader(stream))
                        result.Read(file, rig);
                    if (!refit) return result;
                    if (result.StandingGap > 0f)
                    {
                        result.resting = result.holder.localPosition;
                        // One fixed displacement in the original model's units. The
                        // whole rig, including its separately animated attachments,
                        // shares it. No per-frame foot snapping or root accumulation.
                        result.holder.localPosition = result.resting - Vector3.up *
                            (result.StandingGap * result.holder.localScale.y);
                        result.moved = true;
                    }
                    owner.ActivePresentation = result;
                    return result;
                }
                catch
                {
                    result.Dispose();
                    throw;
                }
            }

            [StructLayout(LayoutKind.Explicit)]
            private struct FloatBits
            {
                [FieldOffset(0)] internal float Value;
                [FieldOffset(0)] internal uint Bits;
            }

            // Check the ordered position buffer in addition to names, slot, vertex
            // count and variant. Equal-size clothing variants are not interchangeable.
            internal static uint Stamp(Vector3[] points, int start, int count)
            {
                uint sum = 0, factor = 1;
                FloatBits word = default;
                unchecked
                {
                    for (int i = start; i < start + count; i++)
                    {
                        word.Value = points[i].x; sum += word.Bits * factor++;
                        word.Value = points[i].y; sum += word.Bits * factor++;
                        word.Value = points[i].z; sum += word.Bits * factor++;
                    }
                }
                return sum;
            }

            private void Read(BinaryReader file, OriginalRig rig)
            {
                if (Encoding.ASCII.GetString(file.ReadBytes(8)) != "GF2PV002" ||
                    Text(file) != rig.RefitModelName)
                    throw new InvalidDataException("Wrong presentation model");
                var source = rig.SourceBones;
                int n = Count(file, 1, 2048);
                if (n != source.Length) throw new InvalidDataException("Skeleton size changed");
                for (int i = 0; i < n; i++)
                    if (Text(file) != source[i].Name) throw new InvalidDataException("Skeleton order changed");

                var wanted = new Dictionary<int, int>(3);
                bool found = false;
                int variants = Count(file, 1, 4096);
                for (int v = 0; v < variants; v++)
                {
                    bool use = string.Equals(Text(file), pack.PresentationVariant, StringComparison.OrdinalIgnoreCase);
                    float floor = file.ReadSingle(), gap = file.ReadSingle();
                    if (use)
                    {
                        if (found || !(gap >= 0f && gap <= .15f) || !(Mathf.Abs(floor - pack.bodyBootFloorY) <= .0005f))
                            throw new InvalidDataException("Unexpected sole reference");
                        StandingGap = gap;
                        found = true;
                    }
                    for (int slot = 0; slot < 3; slot++)
                    {
                        int count = file.ReadInt32();
                        uint hash = file.ReadUInt32();
                        int index = file.ReadInt32();
                        if (!use) continue;
                        if (!pack.MatchesBindingGeometry(slot, count, hash))
                            throw new InvalidDataException("Geometry changed at slot " + slot);
                        if (index >= 0) wanted.Add(index, slot);
                    }
                }
                if (!found) throw new InvalidDataException("No matching presentation variant " + pack.PresentationVariant);
                int blocks = Count(file, 0, 12288);
                for (int i = 0; i < blocks; i++)
                {
                    int changes = Count(file, 0, 400000);
                    if (!wanted.TryGetValue(i, out int slot))
                    {
                        file.BaseStream.Seek(changes * 20L, SeekOrigin.Current);
                        continue;
                    }
                    wanted.Remove(i);
                    if (changes > 0) ReadPart(file, rig, slot, changes);
                }
                for (int slot = 0; slot < meshes.Length; ++slot)
                    if (!meshes[slot] && pack.simulationTransfers[slot] != null)
                        ReadPart(file, rig, slot, 0);
                // The contact palette belongs only to simulated poses. A slot
                // without a patched mesh still needs its original palette here.
                if (rig.HasOrnaments)
                    for (int slot = 0; slot < 2; slot++)
                        if (targets[slot] == null) targets[slot] = rig.Palette(pack.parts[slot].Bones);
                if (wanted.Count != 0 || file.BaseStream.Position != file.BaseStream.Length)
                    throw new InvalidDataException("Presentation data length mismatch");
            }

            private void ReadPart(BinaryReader file, OriginalRig rig, int slot, int count)
            {
                var piece = pack.parts[slot];
                var src = rig.SourceBones;
                var palette = new List<int>(piece.Bones);
                var bind = new List<Matrix4x4>(piece.Mesh.bindposes);
                var weights = piece.Mesh.boneWeights;
                var lining = slot == 1 ? pack.sockLiningSources : null;
                int originalCount = lining == null ? weights.Length : pack.sockSourceCount;
                if (bind.Count != palette.Count || weights.Length != piece.Mesh.vertexCount || count > originalCount)
                    throw new InvalidDataException("Invalid presentation mesh");
                if (pack.simulationTransfers[slot] != null)
                    foreach (var saved in pack.simulationTransfers[slot]) weights[saved.Key] = saved.Value;
                var remap = new int[src.Length];
                for (int j = 0; j < palette.Count; j++) remap[palette[j]] = j + 1;
                int Match(int bone, int weight)
                {
                    if (weight == 0) return 0;
                    if (bone >= src.Length || src[bone].Name.StartsWith("PhysRig_", StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected motion binding");
                    if (remap[bone] == 0)
                    {
                        palette.Add(bone);
                        bind.Add(src[bone].Bind);
                        remap[bone] = palette.Count;
                    }
                    return remap[bone] - 1;
                }
                int last = -1;
                for (int j = 0; j < count; j++)
                {
                    int v = file.ReadInt32();
                    if (v <= last || v >= originalCount) throw new InvalidDataException("Bad vertex index");
                    last = v;
                    int a = file.ReadUInt16(), b = file.ReadUInt16(), c = file.ReadUInt16(), d = file.ReadUInt16();
                    int x = file.ReadUInt16(), y = file.ReadUInt16(), z = file.ReadUInt16(), w = file.ReadUInt16();
                    int total = x + y + z + w;
                    if (total < 65532 || total > 65538) throw new InvalidDataException("Bad influence sum");
                    float factor = 1f / total;
                    weights[v] = new BoneWeight
                    {
                        boneIndex0 = Match(a, x), weight0 = x * factor,
                        boneIndex1 = Match(b, y), weight1 = y * factor,
                        boneIndex2 = Match(c, z), weight2 = z * factor,
                        boneIndex3 = Match(d, w), weight3 = w * factor
                    };
                }
                if (lining != null)
                    for (int i = 0; i < lining.Length; i++)
                        weights[originalCount + i] = weights[lining[i]];
                Mesh local = meshes[slot] = Object.Instantiate(piece.Mesh);
                local.name = piece.Mesh.name + " (Presentation)";
                local.bindposes = bind.ToArray();
                local.boneWeights = weights;
                targets[slot] = rig.Palette(palette.ToArray());
                VertexCorrections += count;
            }

            private static void InvalidateFace(float[] previous)
            {
                if (previous == null) return;
                for (int i = 0; i < previous.Length; i++) previous[i] = float.NaN;
            }

            internal void Attach(SkinnedMeshRenderer renderer, int slot, float[] face)
            {
                if (slot < 0 || slot >= targets.Length || targets[slot] == null ||
                    !renderer || renderer.sharedMesh != pack.parts[slot].Mesh) return;
                var mesh = meshes[slot] ? meshes[slot] : renderer.sharedMesh;
                changes.Add(new Restoration
                {
                    Renderer = renderer, Before = renderer.sharedMesh, After = mesh,
                    Bones = renderer.bones, Face = face
                });
                renderer.bones = targets[slot];
                if (mesh != renderer.sharedMesh) renderer.sharedMesh = mesh;
                InvalidateFace(face);
            }

            internal void Restore(SkinnedMeshRenderer target)
            {
                for (int i = changes.Count - 1; i >= 0; --i)
                {
                    var rec = changes[i];
                    if (!Gfl2Ref.Same(target, rec.Renderer)) continue;
                    if (target && target.sharedMesh == rec.After)
                    {
                        if (rec.Before != rec.After) target.sharedMesh = rec.Before;
                        target.bones = rec.Bones;
                        InvalidateFace(rec.Face);
                    }
                    changes.RemoveAt(i);
                }
            }

            public void Dispose()
            {
                if (moved && holder) holder.localPosition = resting;
                moved = false;
                while (changes.Count != 0) Restore(changes[changes.Count - 1].Renderer);
                if (pack.ActivePresentation == this) pack.ActivePresentation = null;
                foreach (var mesh in meshes) if (mesh) Object.Destroy(mesh);
            }
        }
    }
}
