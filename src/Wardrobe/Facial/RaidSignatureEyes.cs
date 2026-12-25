using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    /// <summary>Actor-local eyes. Call after the final face weights and gaze have been applied.</summary>
    internal sealed class RaidSignatureEyes
    {
        SkinnedMeshRenderer owner;
        Mesh mesh;
        string model;
        Transform root, red, blue, pivot, head;
        Vector3 redRest, blueRest, redRestScale, blueRestScale;
        Quaternion redRot, blueRot;
        bool redOn, wet, beaded;
        TearSurface water;
        Retry eyesRetry, waterRetry;
        int lastDraw = -1, redSlot = -1, blueSlot = -1;
        float wetAt, beadAt, waterTime;
        internal bool RedActive => redOn;
        internal int LastTearFrame => lastDraw;

        // An async swap can expose the renderer before its palette or materials.
        // Probe at most four times in an activation, never fetch bones each frame.
        struct Retry
        {
            int attempts, next;
            internal bool Due(int frame)
            {
                if (attempts >= 4 || frame < next) return false;
                attempts++;
                next = frame + (attempts == 1 ? 1 : attempts == 2 ? 5 : 15);
                return true;
            }
            internal bool Final => attempts == 4;
        }

        static Transform Find(Transform[] list, string name)
        {
            if (list == null) return null;
            string full = "GF2::" + name;
            for (int i = 0; i < list.Length; i++)
            {
                Transform t = list[i];
                if (t != null && (t.name == full || t.name == name)) return t;
            }
            return null;
        }

        // Unity may reorder colour groups or append shadow-only groups on load.
        // An empty red slot used to hide the blue eye with nothing to draw.
        static int ColourSlot(Mesh source, Material[] mats, string surface)
        {
            int limit = Math.Min(source.subMeshCount, mats.Length);
            for (int i = 0; i < limit; i++)
            {
                if (mats[i] == null || source.GetIndexCount(i) < 3) continue;
                string name = mats[i].name;
                int at = name.IndexOf(surface, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                int end = at + surface.Length;
                if (end == name.Length || name[end] == ' ' || name[end] == '(') return i;
            }
            return -1;
        }

        static bool ContainsIris(Mesh source, int slot, int bone, int pairedBone)
        {
            if (slot < 0 || bone < 0 || !source.isReadable || !Gfl2Bool.MeshHasBoneWeights(source)) return false;
            int[] triangles = source.GetTriangles(slot);
            // Both original iris patches consist of 72 triangles and 49 vertices.
            int patches = pairedBone >= 0 ? 2 : 1;
            if (triangles.Length < patches * 216) return false;
            Array.Sort(triangles);
            var counts = source.GetBonesPerVertex();
            var weights = source.GetAllBoneWeights();
            int entry = 0, next = 0, own = 0, paired = 0;
            for (int v = 0; v < counts.Length && next < triangles.Length; v++)
            {
                int n = counts[v];
                if (triangles[next] == v)
                {
                    if (n == 0 || entry >= weights.Length || weights[entry].weight < .999f) return false;
                    int index = weights[entry].boneIndex;
                    if (index == bone) own++;
                    else if (pairedBone >= 0 && index == pairedBone) paired++;
                    else return false;
                    do { next++; } while (next < triangles.Length && triangles[next] == v);
                }
                entry += n;
            }
            return next == triangles.Length && own == 49 && (pairedBone < 0 || paired == 49);
        }

        bool BindIris(Transform[] rig)
        {
            Transform a = Find(rig, "Face_Eye_L01"), b = Find(rig, "Face_Eye_L02");
            Transform r = Find(rig, "Face_Eye_R");
            if (head == null || a == null || b == null || r == null || a.parent == null ||
                a.parent != b.parent || !a.IsChildOf(head) || !r.IsChildOf(head) ||
                a.localScale.sqrMagnitude > .003f || b.localScale.sqrMagnitude < 1.5f) return false;
            var mats = owner.sharedMaterials;
            int left = ColourSlot(mesh, mats, "c_Faelynn_slg_L_eyenew");
            int normal = ColourSlot(mesh, mats, "c_Faelynn_slg_R_eyenew");
            if (!ContainsIris(mesh, left, Array.IndexOf(rig, a), -1) ||
                !ContainsIris(mesh, normal, Array.IndexOf(rig, b), Array.IndexOf(rig, r))) return false;
            redSlot = left; blueSlot = normal;
            red = a; blue = b; pivot = a.parent;
            redRest = red.localPosition; redRot = red.localRotation; redRestScale = red.localScale;
            blueRest = blue.localPosition; blueRot = blue.localRotation; blueRestScale = blue.localScale;
            return true;
        }

        bool IrisLive()
        {
            if (redSlot < 0 || blueSlot < 0 || red == null || blue == null || pivot == null || head == null ||
                red.parent != pivot || blue.parent != pivot || !pivot.IsChildOf(head)) return false;
            int n = mesh.subMeshCount;
            return redSlot < n && blueSlot < n && mesh.GetIndexCount(redSlot) >= 216 && mesh.GetIndexCount(blueSlot) >= 432;
        }

        internal void Update(SkinnedMeshRenderer face, float intensity, float tear, string sourceModel)
        {
            bool switchable = sourceModel == "FaelynnSSR01" || sourceModel == "FaelynnSSR0101";
            bool request = switchable && intensity >= (redOn ? .12f : .36f);
            bool wetNow = tear > .009f;
            if (!request && !wetNow)
            {
                RestoreIris();
                eyesRetry = default;
                EndWater();
                return;
            }
            if (face == null || face.sharedMesh == null) { Reset(); return; }
            if (owner != face || model != sourceModel)
            {
                Reset();
                owner = face;
                model = sourceModel;
            }
            // Root is usually Base HumanPelvis; the original armature is its sibling.
            // Do not require Head_M to be parented under the EFT pelvis.
            Transform currentRoot = face.rootBone;
            Mesh currentMesh = face.sharedMesh;
            if (root != currentRoot || mesh != currentMesh || currentRoot == null ||
                (!ReferenceEquals(head, null) && head == null))
            {
                DropBindings();
                mesh = currentMesh;
                root = currentRoot;
            }
            if (!wetNow) EndWater();
            else
            {
                float now = Time.unscaledTime;
                if (!wet || now < waterTime) { wetAt = now; wet = true; beaded = false; }
                waterTime = now;
                // A camera cut or an exchange of fire must not replay the same tear.
                // A fresh episode starts only after this film has dried or been reset.
                if (!beaded && tear > .49f) { beadAt = now; beaded = true; }
            }
            if (root == null) return;
            int frame = Time.frameCount;
            Transform[] rig = null;
            if (!request) { RestoreIris(); eyesRetry = default; }
            else
            {
                if (redSlot >= 0 && !IrisLive()) DropIris();
                if (redSlot < 0 && eyesRetry.Due(frame))
                {
                    try
                    {
                        rig = face.bones;
                        head = Find(rig, "Head_M");
                        if (!BindIris(rig) && eyesRetry.Final)
                            Debug.LogWarning("Native iris geometry unavailable for " + model + ". Keeping the default eyes.");
                    }
                    catch (Exception e)
                    {
                        if (eyesRetry.Final) Debug.LogWarning("Native eye binding skipped (" + e.GetType().Name + ").");
                    }
                }
                if (redSlot >= 0) ShowGuardEye();
            }
            if (!wetNow || !face.enabled || face.forceRenderingOff || !face.gameObject.activeInHierarchy ||
                face.shadowCastingMode == ShadowCastingMode.ShadowsOnly || lastDraw == frame) return;
            if (water != null && (head == null || !water.JointsLive(head))) DropWater();
            try
            {
                if (water == null)
                {
                    if (!waterRetry.Due(frame)) return;
                    if (rig == null) rig = face.bones;
                    head = Find(rig, "Head_M");
                    string data = RaidEyeData.For(model);
                    if (head == null || data == null) return;
                    water = new TearSurface();
                    water.Bind(data, mesh, rig, head);
                }
                water.Draw(face, head, Mathf.Clamp01(tear), waterTime - wetAt, beaded ? waterTime - beadAt : -1f);
                waterRetry = default;
                lastDraw = frame;
            }
            catch (Exception e)
            {
                if (water != null) { water.Dispose(); water = null; }
                if (waterRetry.Final)
                    Debug.LogWarning("Raid eye surface disabled for " + sourceModel + " (" + e.GetType().Name + ").");
            }
        }

        void ShowGuardEye()
        {
            // Both outfits use these exact local transforms in c_Faelynn*_slg_Idle,
            // frame 0. The small hidden iris belongs inside the head. Blending its
            // translation across the face would draw a moving spot over the cheek.
            red.SetLocalPositionAndRotation(new Vector3(.00000015307f, -.0000045318f, -.00011757462f), Quaternion.identity);
            red.localScale = Vector3.one;
            blue.SetLocalPositionAndRotation(new Vector3(.040595621f, -.053556226f, -.074816637f), Quaternion.identity);
            blue.localScale = Vector3.one * .01f;
            redOn = true;
        }

        void RestoreIris()
        {
            if (!redOn) return;
            if (red != null && pivot != null && red.parent == pivot)
            {
                red.SetLocalPositionAndRotation(redRest, redRot);
                red.localScale = redRestScale;
            }
            if (blue != null && pivot != null && blue.parent == pivot)
            {
                blue.SetLocalPositionAndRotation(blueRest, blueRot);
                blue.localScale = blueRestScale;
            }
            redOn = false;
        }

        void DropIris()
        {
            RestoreIris();
            red = blue = pivot = null;
            redSlot = blueSlot = -1;
            eyesRetry = default;
        }

        void DropWater()
        {
            if (water != null) { water.Dispose(); water = null; }
            waterRetry = default;
        }

        void DropBindings()
        {
            DropIris();
            DropWater();
            root = head = null;
            mesh = null;
        }

        void EndWater()
        {
            DropWater();
            wet = beaded = false;
            wetAt = beadAt = waterTime = 0f;
        }

        internal void Reset()
        {
            DropBindings();
            owner = null; model = null;
            wet = beaded = false;
            wetAt = beadAt = waterTime = 0f;
            lastDraw = -1;
        }

        // The two strips are sampled directly on the lower lid and cheek triangles
        // of this model in Head_M space. The first row moves with the lower lid.
        // Only the active channels and the weighted moments of extra skinning
        // joints are needed. No BakeMesh, readback or per-frame allocations.
        sealed class TearSurface
        {
            const int Rows = 8, Cols = 5, Count = 2 * Rows * Cols;
            const int FilmX = 5, FilmY = 4, TrackX = 3, TrackY = 8, DropX = 5, DropY = 5;
            const int Total = 2 * (FilmX * FilmY + TrackX * TrackY + DropX * DropY);
            static readonly float[] Dist = { .88f, 2.9f, 5f, 8.2f, 12.5f, 18f, 24f, 30f };
            Vector3[] sample, basis;
            Vector3[][] delta;
            int[] channel;
            float[] weight;
            Skin[] joints;
            sealed class Skin
            {
                internal Transform bone;
                internal Matrix4x4 relativeBind;
                internal float[] mass;
                internal Vector3[] moment, posed;
                internal Vector3[][] shifts;
            }
            readonly Vector3[] verts = new Vector3[Total];
            readonly Color32[] colours = new Color32[Total];
            Mesh surface;
            Material film;
            Texture2D water;
            int pointer;

            static BinaryReader Open(string s) => new BinaryReader(
                new DeflateStream(new MemoryStream(Convert.FromBase64String(s)), CompressionMode.Decompress));
            static Vector3[] Points(BinaryReader r)
            {
                var p = new Vector3[Count];
                for (int j = 0; j < Count; j++) p[j] = new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) * .00005f;
                return p;
            }
            static int Index(Transform[] list, Transform t)
            {
                int at = Array.IndexOf(list, t);
                if (at < 0 || t == null) throw new InvalidDataException("Missing facial joint");
                return at;
            }
            internal void Bind(string data, Mesh face, Transform[] rig, Transform head)
            {
                using (var r = Open(data))
                {
                    if (face.vertexCount != r.ReadInt32() || face.blendShapeCount != r.ReadByte())
                        throw new InvalidDataException("Head mismatch");
                    int n = r.ReadByte();
                    channel = new int[n]; weight = new float[n]; delta = new Vector3[n][];
                    basis = Points(r); sample = new Vector3[Count];
                    for (int i = 0; i < n; i++)
                    {
                        channel[i] = r.ReadByte();
                        string key = Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                        if (channel[i] >= face.blendShapeCount || face.GetBlendShapeName(channel[i]) != key)
                            throw new InvalidDataException("Lid mismatch");
                        delta[i] = Points(r);
                    }
                    joints = new Skin[r.ReadByte()];
                    if (joints.Length > 0)
                    {
                        Matrix4x4[] bind = face.bindposes;
                        Matrix4x4 headRest = bind[Index(rig, head)].inverse;
                        for (int j = 0; j < joints.Length; j++)
                        {
                            Skin skin = joints[j] = new Skin();
                            skin.bone = Find(rig, Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte())));
                            skin.relativeBind = bind[Index(rig, skin.bone)] * headRest;
                            skin.mass = new float[Count];
                            for (int i = 0; i < Count; i++) skin.mass[i] = r.ReadUInt16() / 65535f;
                            skin.moment = Points(r); skin.posed = new Vector3[Count];
                            skin.shifts = new Vector3[n][];
                            for (int i = 0; i < n; i++) skin.shifts[i] = Points(r);
                        }
                    }
                }
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null || !shader.isSupported) throw new InvalidOperationException("Unlit alpha unavailable");
                using (var r = Open(RaidEyeData.Water))
                {
                    byte[] pixels = r.ReadBytes(128 * 64 * 4);
                    if (pixels.Length != 128 * 64 * 4) throw new EndOfStreamException();
                    water = new Texture2D(128,64,TextureFormat.RGBA32,false,false)
                    {
                        name = "Native water highlights", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    water.LoadRawTextureData(pixels);
                    water.Apply(false, true);
                }
                film = new Material(shader) { name = "Native lower lid film", hideFlags = HideFlags.HideAndDontSave,
                    mainTexture = water, color = Color.white, renderQueue = 3002 };
                surface = new Mesh { name = "Native cheek highlights", hideFlags = HideFlags.HideAndDontSave };
                surface.MarkDynamic();
                var uv = new Vector2[Total];
                var tri = new int[2 * 6 * ((FilmX - 1) * (FilmY - 1) + (TrackX - 1) * (TrackY - 1) + (DropX - 1) * (DropY - 1))];
                int t = 0, k = 0;
                void Grid(int nx, int ny, bool bead)
                {
                    for (int iy = 0; iy < ny; iy++)
                        for (int ix = 0; ix < nx; ix++)
                        {
                            uv[k] = new Vector2(((bead ? 64.5f : .5f) + ix * (63f/(nx - 1))) / 128f,
                                (.5f + (ny - 1 - iy) * (63f/(ny - 1))) / 64f);
                            if (ix + 1 < nx && iy + 1 < ny)
                            {
                                tri[t++] = k; tri[t++] = k + 1; tri[t++] = k + nx;
                                tri[t++] = k + nx; tri[t++] = k + 1; tri[t++] = k + nx + 1;
                            }
                            k++;
                        }
                }
                for (int side = 0; side < 2; side++)
                {
                    Grid(FilmX, FilmY, false); Grid(TrackX, TrackY, false); Grid(DropX, DropY, true);
                }
                surface.vertices = verts; surface.uv = uv; surface.triangles = tri;
                surface.bounds = new Bounds(Vector3.zero, Vector3.one * .44f);
            }

            void Blend(Vector3[] result, Vector3[] p, Vector3[][] changes)
            {
                Array.Copy(p, result, Count);
                for (int j = 0; j < weight.Length; j++)
                {
                    float w = weight[j];
                    if (w <= 0f) continue;
                    var offsets = changes[j];
                    for (int i = 0; i < Count; i++) result[i] += offsets[i] * w;
                }
            }

            void Pose(SkinnedMeshRenderer face, Transform head)
            {
                for (int i = 0; i < weight.Length; i++)
                    weight[i] = Mathf.Clamp01(face.GetBlendShapeWeight(channel[i]) * .01f);
                Blend(sample, basis, delta);
                for (int i = 0; i < joints.Length; i++)
                {
                    Skin skin = joints[i];
                    if (skin.bone == null) continue;
                    Matrix4x4 relative = head.worldToLocalMatrix * skin.bone.localToWorldMatrix * skin.relativeBind;
                    Vector3 shift = relative.GetColumn(3);
                    Blend(skin.posed, skin.moment, skin.shifts);
                    for (int j = 0; j < Count; j++)
                        sample[j] += relative.MultiplyVector(skin.posed[j]) - skin.posed[j] + skin.mass[j] * shift;
                }
            }

            // Interpolate in cheek coordinates instead of moving a billboard through the face.
            Vector3 SurfacePoint(int side, float x, float depth)
            {
                int y = 0;
                while (y < Rows - 2 && depth > Dist[y + 1]) y++;
                float fx = Mathf.Clamp(2f + x / 4.5f, 0f, Cols - 1f);
                int i = Mathf.Min(Cols - 2, (int)fx), j = (side * Cols + i) * Rows + y;
                float a = fx - i, b = Mathf.Clamp((depth - Dist[y]) / (Dist[y+1] - Dist[y]), -.79f, 1f);
                return Vector3.LerpUnclamped(
                    Vector3.LerpUnclamped(sample[j], sample[j + Rows], a),
                    Vector3.LerpUnclamped(sample[j + 1], sample[j + Rows + 1], a), b);
            }

            void Vertex(int side, float x, float y, float alpha)
            {
                verts[pointer] = SurfacePoint(side, x, y);
                colours[pointer++] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha) * 255f + .5f));
            }
            static float Ramp(float x, float lo, float hi)
            {
                float t = Mathf.Clamp01((x - lo)/(hi - lo));
                return t*t*(3f-2f*t);
            }

            internal bool JointsLive(Transform head)
            {
                for (int i = 0; i < joints.Length; ++i)
                    if (joints[i].bone == null || !joints[i].bone.IsChildOf(head)) return false;
                return true;
            }

            internal void Draw(SkinnedMeshRenderer face, Transform head, float level, float age, float highAge)
            {
                bool running = highAge >= 0f;
                Pose(face, head);
                pointer = 0;
                for (int side = 0; side < 2; side++)
                {
                    float wet = Mathf.Clamp01(level * 1.57f) * Ramp(age, 0f, .18f) * (side == 0 ? .94f : 1f);
                    float radius = (5.8f + 3.1f * level) * (side == 0 ? 1f : .91f);
                    for (int y = 0; y < FilmY; y++)
                        for (int x = 0; x < FilmX; x++)
                            Vertex(side, (2f * x / (FilmX - 1) - 1f) * radius, -.58f + y * ((4.7f + 1.6f * level) / (FilmY - 1)), .74f * wet);
                    // One slow run per cheek. A sustained emotional hold keeps the waterline,
                    // without restarting a particle shower each frame or each syllable.
                    float at = highAge - (side == 0 ? .14f : .49f);
                    float bead = running ? Ramp(level, .45f, .76f) * Ramp(at, 0f, .26f) * (1f - Ramp(at, 1.32f, 1.91f)) : 0;
                    float run = Ramp(at, .17f, 1.54f);
                    float distance = 3.5f + run * run * (side == 0 ? 21.7f : 16.9f);
                    float x0 = side == 0 ? -1.7f : .65f;
                    float trail = running ? Ramp(level, .43f, .9f) * Ramp(run, 0f, .44f) * (1f - Ramp(at, 1.55f, 2.48f)) : 0;
                    for (int y = 0; y < TrackY; y++)
                        for (int x = 0; x < TrackX; x++)
                        {
                            float t = y / (TrackY - 1f);
                            Vertex(side, x0 + (x - 1) * 1.05f, 2f + t * (distance - 2f), trail * (.18f + .27f * t));
                        }
                    float size = 2.8f + bead * 1.9f;
                    for (int y = 0; y < DropY; y++)
                        for (int x = 0; x < DropX; x++)
                            Vertex(side, x0 + (2f * x / (DropX - 1) - 1f) * size * .83f,
                                distance + (2f * y / (DropY - 1) - 1f) * size, bead * .93f);
                }
                surface.vertices = verts;
                surface.colors32 = colours;
                Graphics.DrawMesh(surface, head.localToWorldMatrix, film, face.gameObject.layer, null, 0, null,
                    ShadowCastingMode.Off, false, null, LightProbeUsage.Off, null);
            }

            internal void Dispose()
            {
                if (surface != null) UnityEngine.Object.Destroy(surface);
                if (film != null) UnityEngine.Object.Destroy(film);
                if (water != null) UnityEngine.Object.Destroy(water);
                surface = null; film = null; water = null;
            }
        }
    }
}
