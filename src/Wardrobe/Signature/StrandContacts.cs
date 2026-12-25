using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack
    {
        // A separate renderer can still reference the original braid after the
        // hair mesh itself has been transferred to several simulated segments.
        // These rules contain only contacts confirmed on the same source strand.
        internal sealed class HairContact
        {
            internal Vector3 Center;
            internal int[] Drivers, Owners, Pendants, Parents, Shared;
            internal float[] Blend;
        }

        private HairContact[] hairContacts;
        private bool contactsChecked;
        private int bodyPaletteLength;
        internal int HairLinkCount => hairContacts?.Length ?? 0;

        private void PrepareHairContacts()
        {
            if (contactsChecked) return;
            contactsChecked = true;
            string model = Motion?.SourceModel;
            if (isEnemyPack || string.IsNullOrEmpty(model) || Path.GetFileName(model) != model ||
                string.IsNullOrEmpty(PresentationVariant) || rigPolicy?.wearTarkovGear == true)
                return;
            string file = Path.Combine(commonDirectory, "CharacterMotion", "HairLinks", model + ".bin");
            if (!File.Exists(file)) return;
            try
            {
                HairContact[] found;
                using (var stream = File.OpenRead(file))
                using (var reader = new BinaryReader(stream))
                    found = ReadContacts(reader, model);
                if (found == null) return;
                bodyPaletteLength = parts[0].Bones.Length;
                SeparateSharedInfluences(found);
                hairContacts = found;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Wardrobe] Skipped hair contacts for " + model + " / " +
                    PresentationVariant + ": " + ex.Message);
            }
        }

        private HairContact[] ReadContacts(BinaryReader r, string model)
        {
            if (Encoding.ASCII.GetString(r.ReadBytes(8)) != "GF2HL001" || Text(r) != model ||
                Count(r, 1, 2048) != originalRig.Length)
                throw new InvalidDataException("Incompatible hair contact table");
            for (int j = 0; j < originalRig.Length; j++)
                if (Text(r) != originalRig[j].Name) throw new InvalidDataException("Hair skeleton changed");
            var stream = r.BaseStream;
            int n = Count(r, 1, 4096);
            HairContact[] result = null;
            for (int i = 0; i < n; i++)
            {
                string variant = Text(r);
                int size = Count(r, 28, 4194304);
                long end = stream.Position + size;
                if (end > stream.Length) throw new InvalidDataException("Truncated hair contact");
                if (!string.Equals(variant, PresentationVariant, StringComparison.OrdinalIgnoreCase))
                {
                    stream.Position = end;
                    continue;
                }
                if (result != null) throw new InvalidDataException("Duplicate variant");
                for (int slot = 0; slot < 3; slot++)
                {
                    var mesh = parts[slot].Mesh;
                    if (mesh.vertexCount != r.ReadInt32() || PresentationSkin.Stamp(mesh) != r.ReadUInt32())
                        throw new InvalidDataException("Hair geometry changed");
                }

                var taken = new HashSet<int>();
                result = new HairContact[Count(r, 1, 32)];
                for (int j = 0; j < result.Length; j++) result[j] = ReadContact(r, taken);
                if (stream.Position != end) throw new InvalidDataException("Invalid hair section length");
            }
            if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected hair data");
            return result;
        }

        private HairContact ReadContact(BinaryReader r, HashSet<int> taken)
        {
            int Bone() => Count(r, 0, originalRig.Length - 1);
            int Owner(bool child)
            {
                int b = Bone();
                string name = originalRig[b].Name;
                if (!taken.Add(b) || Array.IndexOf(parts[0].Bones, b) < 0 ||
                    name.StartsWith("PhysRig_", StringComparison.Ordinal) ||
                    (name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) < 0 &&
                     name.IndexOf("bang", StringComparison.OrdinalIgnoreCase) < 0 &&
                     name.IndexOf("braid", StringComparison.OrdinalIgnoreCase) < 0 &&
                     (!child || name.IndexOf("bow", StringComparison.OrdinalIgnoreCase) < 0)))
                    throw new InvalidDataException("Invalid hair ornament");
                return b;
            }

            var link = new HairContact { Center = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) };
            if (!(link.Center.sqrMagnitude < 16f)) throw new InvalidDataException("Invalid contact point");
            int n = Count(r, 1, 4);
            link.Drivers = new int[n];
            link.Blend = new float[n];
            float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                int b = link.Drivers[i] = Bone();
                float w = link.Blend[i] = r.ReadSingle();
                if (!originalRig[b].Name.StartsWith("PhysRig_PmxHair_", StringComparison.Ordinal) ||
                    Array.IndexOf(parts[2].Bones, b) < 0 || !(w > 0f && w <= 1f))
                    throw new InvalidDataException("Invalid strand driver");
                sum += w;
            }
            if (Mathf.Abs(sum - 1f) > .00001f) throw new InvalidDataException("Bad strand weights");
            link.Owners = new int[Count(r, 1, 32)];
            for (int i = 0; i < link.Owners.Length; i++) link.Owners[i] = Owner(false);
            link.Pendants = new int[Count(r, 0, 32)];
            link.Parents = new int[link.Pendants.Length];
            for (int i = 0; i < link.Pendants.Length; i++)
            {
                int child = link.Pendants[i] = Owner(true);
                int parent = link.Parents[i] = Bone();
                int at = originalRig[child].Parent;
                for (int t = 0; at >= 0 && at != parent && t < originalRig.Length; t++) at = originalRig[at].Parent;
                if (at != parent || Array.IndexOf(link.Owners, parent) < 0)
                    throw new InvalidDataException("Unknown ribbon parent");
            }
            link.Shared = new int[Count(r, 0, parts[0].Mesh.vertexCount)];
            for (int i = 0; i < link.Shared.Length; i++)
                link.Shared[i] = Count(r, i == 0 ? 0 : link.Shared[i - 1] + 1, parts[0].Mesh.vertexCount - 1);
            return link;
        }

        // Keep unrelated panels on the original transform when only part of
        // their palette overlaps a tie. No change to any weight or bind matrix.
        private void SeparateSharedInfluences(HairContact[] links)
        {
            if (!Array.Exists(links, x => x.Shared.Length != 0)) return;
            var body = parts[0];
            var indices = new List<int>(body.Bones);
            var binds = new List<Matrix4x4>(body.Mesh.bindposes);
            var weights = body.Mesh.boneWeights;
            foreach (var link in links)
            {
                if (link.Shared.Length == 0) continue;
                var copy = new Dictionary<int, int>();
                int Keep(int i, float w)
                {
                    if (w == 0 || i >= body.Bones.Length) return i;
                    int j = body.Bones[i];
                    if (Array.IndexOf(link.Owners, j) < 0 && Array.IndexOf(link.Pendants, j) < 0) return i;
                    if (copy.TryGetValue(i, out int target)) return target;
                    copy.Add(i, target = indices.Count);
                    indices.Add(j);
                    binds.Add(binds[i]);
                    return target;
                }
                foreach (int v in link.Shared)
                {
                    var b = weights[v];
                    b.boneIndex0 = Keep(b.boneIndex0, b.weight0);
                    b.boneIndex1 = Keep(b.boneIndex1, b.weight1);
                    b.boneIndex2 = Keep(b.boneIndex2, b.weight2);
                    b.boneIndex3 = Keep(b.boneIndex3, b.weight3);
                    weights[v] = b;
                }
            }
            var updated = indices.ToArray();
            body.Mesh.bindposes = binds.ToArray();
            body.Mesh.boneWeights = weights;
            body.Bones = updated;
        }
    }

    internal sealed partial class OriginalRig
    {
        // Render-only transforms under this rig's holder. The solver, its
        // hierarchy and the original animation channels are never overwritten.
        private sealed class Ornament
        {
            internal Transform Frame;
            internal AppearancePack.HairContact Contact;
            internal Vector3[] Points;
            internal Quaternion InverseRest;
        }

        private Ornament[] ornaments;
        private Dictionary<int, Transform> ornamentBones;
        private int primaryPaletteSize;

        internal bool HasOrnaments => ornaments != null;

        internal void ConfigureOrnaments(AppearancePack.HairContact[] links, int primaryCount)
        {
            if (links == null || ornaments != null) return;
            primaryPaletteSize = primaryCount;
            ornaments = new Ornament[links.Length];
            ornamentBones = new Dictionary<int, Transform>();
            Transform Child(int j, Transform parent)
            {
                var node = new GameObject("Ornament " + source[j].Name).transform;
                node.SetParent(parent, false);
                ornamentBones.Add(j, node);
                return node;
            }
            for (int i = 0; i < links.Length; i++)
            {
                var link = links[i];
                var frame = new GameObject("Hair contact").transform;
                frame.SetParent(Holder, false);
                var points = Array.ConvertAll(link.Drivers, j => source[j].Bind.MultiplyPoint3x4(link.Center));
                ornaments[i] = new Ornament
                {
                    Frame = frame, Contact = link, Points = points,
                    InverseRest = Quaternion.Inverse(source[link.Drivers[0]].Rest.rotation.normalized)
                };
                foreach (int j in link.Owners)
                {
                    var rest = source[j].Rest;
                    var node = Child(j, frame);
                    node.SetLocalPositionAndRotation(Position(rest) - link.Center, rest.rotation.normalized);
                    node.localScale = rest.lossyScale;
                }
                for (int j = 0; j < link.Pendants.Length; j++)
                    Child(link.Pendants[j], ornamentBones[link.Parents[j]]);
            }
            UpdateOrnaments();
        }

        internal Transform[] RenderPalette(int slot, int[] indices)
        {
            var palette = Palette(indices);
            if (ornamentBones == null || slot > 1) return palette;
            int n = slot == 0 ? Math.Min(primaryPaletteSize, palette.Length) : palette.Length;
            for (int i = 0; i < n; i++)
                if (ornamentBones.TryGetValue(indices[i], out var target)) palette[i] = target;
            return palette;
        }

        private void UpdateOrnaments()
        {
            if (ornaments == null) return;
            foreach (var item in ornaments)
            {
                var link = item.Contact;
                // A weighted center follows the strand across segment boundaries.
                // Use a single orientation, since blending deformation matrices
                // directly would flatten the sphere when the braid bends.
                Transform lead = proxy[link.Drivers[0]];
                Vector3 point = lead.TransformPoint(item.Points[0]);
                Vector3 center = point;
                for (int j = 1; j < item.Points.Length; j++)
                    center += (proxy[link.Drivers[j]].TransformPoint(item.Points[j]) - point) * link.Blend[j];
                item.Frame.SetPositionAndRotation(center, lead.rotation * item.InverseRest);
                for (int j = 0; j < link.Pendants.Length; j++)
                {
                    Transform parent = proxy[link.Parents[j]];
                    Transform tail = proxy[link.Pendants[j]];
                    ornamentBones[link.Pendants[j]].SetLocalPositionAndRotation(
                        parent.InverseTransformPoint(tail.position), Quaternion.Inverse(parent.rotation) * tail.rotation);
                }
            }
        }
    }
}
