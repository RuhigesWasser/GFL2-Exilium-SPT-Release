using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack
    {
        private bool hemMeasured;
        private EnemyHem.Pattern hemPattern;

        // One immutable cut per mesh. The integrator, contact state and output pose belong
        // to the wearer, never to the cached Mesh or the recycled native player.
        internal EnemyHem.Pattern MeasureHem(int pelvis, int hipL, int hipR, int kl, int kr, int al, int ar)
        {
            if (hemMeasured) return hemPattern;
            hemMeasured = true;
            if (!isEnemyPack || pelvis < 0 || hipL < 0 || hipR < 0) return null;
            var cut = new EnemyHem.Pattern(originalRig, pelvis, hipL, hipR, kl, kr, al, ar);
            if (!cut.Scan()) return null;
            for (int slot = 0; slot < 2; slot++)
            {
                var part = parts[slot];
                if (part?.Mesh != null) cut.Weigh(part.Mesh.vertices, part.Mesh.boneWeights, part.Bones, part.Mesh);
            }
            if (cut.Finish(meshSeams)) hemPattern = cut;
            return hemPattern;
        }
    }

    internal sealed partial class SecondaryPhysics
    {
        private EnemyHem hem;
        internal void ConfigureEnemyCloth(AppearancePack pack, SecondaryBoneInfo[] classified)
        {
            // Older skeletons use the role alias Bip001 Head, not a literal Head_M.
            if (headIdx >= 0 && source[headIdx].Name != "Head_M")
            {
                for (int i = 0; i < classified.Length; i++)
                {
                    if (!classified[i].IsSimulated || classified[i].IsHairOrHead) continue;
                    for (int a = source[i].Parent; a >= 0; a = source[a].Parent)
                        if (a == headIdx) { classified[i].IsHairOrHead = true; break; }
                }
            }
            if (knLIdx < 0 || knRIdx < 0 || akLIdx < 0 || akRIdx < 0) return;
            var pattern = pack.MeasureHem(rootIdx, hipLIdx, hipRIdx, knLIdx, knRIdx, akLIdx, akRIdx);
            if (pattern == null) return;
            hem = new EnemyHem(pattern, knLIdx, knRIdx, akLIdx, akRIdx, bootFloorY);
            foreach (var b in pattern.Panels)
            {
                classified[b.Bone].IsSimulated = false;
                classified[b.Bone].Role = SecondaryBoneRole.HoldRest;
            }
        }

        internal void PoseDistantHem()
        {
            if (hem != null && holder != null)
                hem.Step(holder, proxy, solver, Mathf.Clamp(Time.deltaTime, 0f, .05f), true, false);
        }
    }

    // Sparse lower garments need their *weighted surface* kept on the outside of the
    // moving legs. Their joint pivots alone may be well above or inside that surface.
    internal sealed class EnemyHem
    {
        internal struct Panel
        {
            internal int Bone, Depth, Support, Anchor;
            internal Vector3 ParentLocal;
            internal Quaternion AttachmentRotation;
            internal int Reference;
            internal bool Train;
            internal Vector3 Center, Pivot, Base, Low, High;
            internal Quaternion BindRotation;
            internal float Free, Front, Outside, Side, End;
        }

        private sealed class Weights
        {
            internal Vector3 Sum;
            internal float Mass;
            internal Vector3 Min = Vector3.one * float.MaxValue, Max = Vector3.one * float.MinValue;
            internal void Add(Vector3 p, float w)
            {
                if (w < .065f) return;
                Sum += p * w;
                Mass += w;
                if (w < .17f) return;
                Min = Vector3.Min(Min, p);
                Max = Vector3.Max(Max, p);
            }
        }

        internal struct Seam
        {
            internal int I, J;
            internal float Flex, Mass;
            internal Vector3 Joint;
        }

        internal struct Sample
        {
            internal Vector3 V, Radial;
            internal int I, J, K, M;
            internal float A, B, C, D, Rest, Inv, Shrink;
        }

        internal sealed class Pattern
        {
            internal readonly int Root, L, R;
            internal readonly Quaternion RootBind;
            internal readonly Vector3 RestHip, RHip;
            internal readonly float Half;
            internal Panel[] Panels;
            internal Sample[] Skin, Floor;
            internal Seam[] Seams;
            internal float Radius, Calf, FootLength;
            internal Quaternion LeftFoot, RightFoot;
            internal Vector3 Heel, Toe;
            private Vector3 knee, ankle;
            private readonly int lK, rK, lA;
            private int[] foot;
            private List<Vector3> feet = new List<Vector3>(192);
            private List<float> legR = new List<float>(192), shinR = new List<float>(128);
            private List<Sample> samples = new List<Sample>(320);
            private SourceBone[] bones;
            private Weights[] weights;
            private Vector3 Pos(int i) => bones[i].EffectiveRest.GetColumn(3);
            internal Pattern(SourceBone[] source, int root, int left, int right, int kl, int kr, int al, int ar)
            {
                bones = source;
                Root = root;
                L = left;
                R = right;
                RootBind = Quaternion.Inverse(source[root].EffectiveRest.rotation);
                RestHip = (Pos(left) + Pos(right)) * .5f;
                RHip = Pos(right) - RestHip;
                Half = Mathf.Max(.04f, Mathf.Abs(RHip.x));
                lK = kl; rK = kr; lA = al;
                foot = new int[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    int a = i;
                    while (a >= 0 && a != al && a != ar) a = source[a].Parent;
                    foot[i] = a;
                }
                LeftFoot = Quaternion.Inverse(source[al].EffectiveRest.rotation);
                RightFoot = Quaternion.Inverse(source[ar].EffectiveRest.rotation);
                knee = Pos(kr) - RestHip;
                ankle = Pos(ar) - RestHip;
            }

            internal bool Scan()
            {
                bool any = false;
                weights = new Weights[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i].Driver >= 0 || Pos(i).y > RestHip.y + .36f) continue;
                    string name = bones[i].Name.ToLowerInvariant();
                    if (name.StartsWith("physrig_", StringComparison.Ordinal)) continue;
                    if (!(name.Contains("cloth") || name.Contains("skirt") || name.Contains("qunbai") ||
                          name.Contains("pifeng") || name.Contains("coat") ||
                          (name.Contains("ribbon") && Pos(i).z < RestHip.z - .064f))) continue;
                    int a = bones[i].Parent;
                    while (a >= 0 && bones[a].Driver < 0 && a != Root) a = bones[a].Parent;
                    if (a < 0) continue;
                    string owner = bones[a].Name;
                    if (a != Root && owner != "Hip_M" && owner != "Chest_M" &&
                        owner.IndexOf("Spine", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    weights[i] = new Weights();
                    any = true;
                }
                return any;
            }

            internal void Weigh(Vector3[] verts, BoneWeight[] skin, int[] palette, Mesh mesh)
            {
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p = verts[i] - RestHip;
                    BoneWeight w = skin[i];
                    int u = palette[w.boneIndex0], v = palette[w.boneIndex1], k = palette[w.boneIndex2], m = palette[w.boneIndex3];
                    if (p.y < .03f && (weights[u] != null || weights[v] != null || weights[k] != null || weights[m] != null))
                        samples.Add(new Sample { V = p, I = u, J = v, K = k, M = m,
                            A = w.weight0, B = w.weight1, C = w.weight2, D = w.weight3 });
                    if (p.y < .02f)
                    {
                        if (foot[u] >= 0)
                        {
                            Vector3 f = verts[i] - Pos(foot[u]);
                            if (foot[u] == lA) f.x = -f.x;
                            if (f.sqrMagnitude < .24f) feet.Add(f);
                        }
                        if (u == L || u == R || u == rK || u == lK || bones[u].Name.StartsWith("HipPart", StringComparison.Ordinal) || bones[u].Name.StartsWith("KneePart", StringComparison.Ordinal))
                        {
                            Vector3 rel = new Vector3(Mathf.Abs(p.x), p.y, p.z);
                            Measure(legR, RHip, knee, rel);
                            Measure(shinR, knee, ankle, rel);
                        }
                    }
                    weights[u]?.Add(p, w.weight0);
                    if (w.weight1 > .06f) weights[palette[w.boneIndex1]]?.Add(p, w.weight1);
                    if (w.weight2 > .06f) weights[palette[w.boneIndex2]]?.Add(p, w.weight2);
                    if (w.weight3 > .06f) weights[palette[w.boneIndex3]]?.Add(p, w.weight3);
                }
                SampleFaces(verts, skin, palette, mesh.triangles);
            }

            // A low-poly robe may have just one edge from waist to knee. Both
            // endpoints can clear a leg while the middle of the face cuts through it.
            private void SampleFaces(Vector3[] vertices, BoneWeight[] skin, int[] palette, int[] indices)
            {
                var mass = new float[bones.Length];
                var used = new int[12];
                int count = 0;
                void Add(int local, float value)
                {
                    if (value < .008f) return;
                    int id = palette[local];
                    if (mass[id] == 0) used[count++] = id;
                    mass[id] += value;
                }
                void AddVertex(int k)
                {
                    var w = skin[k];
                    Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1);
                    Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                }
                void SampleAt(int a, int b, int c)
                {
                    Vector3 point = vertices[a] + vertices[b];
                    if (c >= 0) point += vertices[c];
                    float inverse = c < 0 ? .5f : 1f/3f;
                    point = point * inverse - RestHip;
                    if (point.y >= -.015f) return;
                    AddVertex(a); AddVertex(b);
                    if (c >= 0) AddVertex(c);
                    Sample s = new Sample { V = point };
                    for (int i = 0; i < count; i++)
                    {
                        int bone = used[i];
                        float value = mass[bone] * inverse;
                        mass[bone] = 0;
                        if (weights[bone] == null) continue;
                        if (value > s.A) { s.D=s.C; s.M=s.K; s.C=s.B; s.K=s.J; s.B=s.A; s.J=s.I; s.A=value; s.I=bone; }
                        else if (value > s.B) { s.D=s.C; s.M=s.K; s.C=s.B; s.K=s.J; s.B=value; s.J=bone; }
                        else if (value > s.C) { s.D=s.C; s.M=s.K; s.C=value; s.K=bone; }
                        else if (value > s.D) { s.D=value; s.M=bone; }
                    }
                    if (s.A + s.B + s.C + s.D >= .59f) samples.Add(s);
                    count = 0;
                }

                for (int j = 0; j + 2 < indices.Length; j += 3)
                {
                    int a = indices[j], b = indices[j+1], c = indices[j+2];
                    if (vertices[a].y > RestHip.y + .12f || weights[palette[skin[a].boneIndex0]] == null) continue;
                    float x = (vertices[a]-vertices[b]).sqrMagnitude;
                    float y = (vertices[b]-vertices[c]).sqrMagnitude;
                    float z = (vertices[c]-vertices[a]).sqrMagnitude;
                    float longest = Mathf.Max(x, Mathf.Max(y,z));
                    if (longest < .0081f) continue;
                    SampleAt(a,b,c);
                    if (longest > .028f)
                    {
                        if (x >= y && x >= z) SampleAt(a,b,-1);
                        else if (y >= z) SampleAt(b,c,-1);
                        else SampleAt(c,a,-1);
                    }
                }
            }

            private static void Measure(List<float> values, Vector3 a, Vector3 b, Vector3 p)
            {
                Vector3 ab = b - a;
                float f = Vector3.Dot(ab, p - a) / Mathf.Max(1e-6f, ab.sqrMagnitude);
                if (f > .16f && f < .56f) values.Add((p - a - f * ab).magnitude);
            }

            private static float Size(List<float> v, float fallback, float lo, float hi)
            {
                if (v.Count < 12) return Mathf.Clamp(fallback, lo, hi);
                v.Sort();
                return Mathf.Clamp(v[(int)(v.Count * .92f)], lo, hi);
            }

            private void BuildSupport(MeshSeamEdge[] edges)
            {
                Radius = Size(legR, .051f + Half * .68f, .090f, Mathf.Min(.279f, .09f + .78f * Half));
                Calf = Size(shinR, Radius * .77f, .056f, .146f);
                Vector3 min = new Vector3(-.03f, -.06f, -.04f);
                Vector3 max = new Vector3(.03f, .03f, .10f);
                foreach (var p in feet) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                Heel = new Vector3(0f, min.y * .64f, min.z * .67f);
                Toe = new Vector3(0f, min.y * .7f, max.z * .78f);
                FootLength = Mathf.Clamp(.46f * (max.x - min.x), .045f, .10f);
                feet = null;
                foot = null;
                legR = shinR = null;

                var indices = new int[bones.Length];
                for (int i = 0; i < Panels.Length; i++) indices[Panels[i].Bone] = i + 1;
                var table = new Dictionary<int, Sample>(256);
                var floor = new List<Sample>();
                var seams = new Dictionary<int, Seam>();
                void Join(int a, int b, Vector3 v, float w)
                {
                    if (a < 0 || b < 0 || a == b || w < .045f) return;
                    if (b < a) { int c = b; b = a; a = c; }
                    int id = (a << 16) | b;
                    seams.TryGetValue(id, out var edge);
                    edge.I = a; edge.J = b;
                    edge.Joint += v * w; edge.Mass += w; seams[id] = edge;
                }
                foreach (var raw in samples)
                {
                    Sample s = raw;
                    s.I = indices[s.I] - 1; s.J = indices[s.J] - 1;
                    s.K = indices[s.K] - 1; s.M = indices[s.M] - 1;
                    if (s.I < 0) s.A = 0f;
                    if (s.J < 0) s.B = 0f;
                    if (s.K < 0) s.C = 0f;
                    if (s.M < 0) s.D = 0f;
                    float total = s.A + s.B + s.C + s.D;
                    if (total < .55f) continue;
                    s.A /= total; s.B /= total; s.C /= total; s.D /= total;
                    s.Inv = 1f / (s.A * s.A + s.B * s.B + s.C * s.C + s.D * s.D);
                    if (total > .75f) floor.Add(s);
                    Join(s.I, s.J, s.V, s.A * s.B);
                    Join(s.I, s.K, s.V, s.A * s.C);
                    Join(s.J, s.K, s.V, s.B * s.C);
                    Vector3 v = s.V;
                    Vector3 radial = new Vector3(v.x - Mathf.Clamp(v.x, -Half, Half), 0f, v.z);
                    s.Rest = radial.magnitude;
                    s.Shrink = .82f + .18f * Ramp(.005f, .055f, -s.V.y);
                    if (s.Rest < .032f) continue;
                    s.Radial = radial / s.Rest;
                    int col = Mathf.FloorToInt(Mathf.Atan2(v.x, v.z) * 3.82f + 12f);
                    int row = Mathf.FloorToInt((.03f - v.y) / .057f);
                    int cell = (row << 6) + col;
                    if (!table.TryGetValue(cell, out var old) || old.Rest > s.Rest) table[cell] = s;
                    if (!table.TryGetValue(~cell, out var edge) || edge.Rest < s.Rest) table[~cell] = s;
                }
                // Some very sparse hems bridge a pair of rigidly weighted vertices
                // with triangles, with no vertices shared by their two bones.
                foreach (var edge in edges)
                {
                    int u = indices[edge.BoneA] - 1, v = indices[edge.BoneB] - 1;
                    if (u < 0 || v < 0 || Panels[u].Train != Panels[v].Train) continue;
                    int id = (Mathf.Min(u, v) << 16) | Mathf.Max(u, v);
                    if (!seams.ContainsKey(id))
                        Join(u, v, .5f * (Panels[u].Center + Panels[v].Center), .25f);
                }
                var list = new List<Sample>(table.Count);
                foreach (var pair in table)
                {
                    if (pair.Key < 0 && table[~pair.Key].Rest + .018f > pair.Value.Rest) continue;
                    list.Add(pair.Value);
                }
                Skin = list.ToArray();
                Floor = floor.ToArray();
                var links = new List<Seam>(seams.Count);
                foreach (Seam v in seams.Values)
                {
                    if (v.Mass < .13f) continue;
                    var edge = v;
                    edge.Joint /= edge.Mass;
                    // A rigidly weighted bridge needs slightly more slack than a flexible seam.
                    float span = Vector3.Distance(Panels[edge.I].Center, Panels[edge.J].Center);
                    edge.Flex = .009f + span * Mathf.Lerp(.17f, .29f, Ramp(.24f, .45f, span));
                    links.Add(edge);
                }
                Seams = links.ToArray();
                samples = null;
            }

            internal bool Finish(MeshSeamEdge[] edges)
            {
                var list = new List<Panel>();
                for (int i = 0; i < weights.Length; i++)
                {
                    Weights w = weights[i];
                    if (w == null) continue;
                    bool train = bones[i].Name.IndexOf("ribbon", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (w.Mass < (train ? .35f : 1f) || w.Min.y > (train ? .024f : -.014f)) continue;
                    Vector3 c = w.Sum / w.Mass;
                    if (c.y > .14f || Mathf.Abs(c.x) > Mathf.Max(.35f, Half * 4.5f + .12f) ||
                        Mathf.Abs(c.x) > Half + .245f && Mathf.Abs(c.z) < .09f && c.y > -.07f) continue;
                    if (Mathf.Abs(c.x) > Half + .26f && c.y > -.16f && Mathf.Abs(c.z) < .19f) continue;
                    Vector3 origin = Pos(i) - RestHip;
                    int depth = 0;
                    for (int a = bones[i].Parent; a >= 0; a = bones[a].Parent) depth++;
                    float x = Mathf.Max(.025f, Mathf.Abs(c.x) - Half);
                    float facing = c.z / Mathf.Sqrt(x * x + c.z * c.z);
                    float side = Mathf.Clamp(c.x / (Half + .015f), -1f, 1f);
                    list.Add(new Panel
                    {
                        Bone = i, Depth = depth, Center = c, Low = w.Min, High = w.Max, Base = origin,
                        Train = train, Support = -1, Anchor = -1,
                        BindRotation = bones[i].EffectiveRest.rotation,
                        Free = Ramp(-.08f, .29f, -c.y), End = Ramp(-.012f, .31f, -w.Min.y),
                        Front = facing, Outside = x, Side = side,
                        Pivot = new Vector3(side * Half, .061f, Mathf.Clamp(c.z * .44f, -.066f, .076f))
                    });
                }
                list.Sort((a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.Bone.CompareTo(b.Bone));
                Panels = list.ToArray();
                // A trailing sash is carried by the panel directly underneath it. It
                // keeps an independent spring and has progressively more freedom past the hem.
                for (int i = 0; i < Panels.Length; i++)
                {
                    ref var sash = ref Panels[i];
                    if (!sash.Train)
                    {
                        int parent = bones[sash.Bone].Parent;
                        if (parent >= 0 && bones[parent].Driver < 0 && sash.Base.y > .036f && sash.Base.y < .125f &&
                            bones[parent].Parent >= 0 && bones[bones[parent].Parent].Driver >= 0 &&
                            Pos(parent).y > RestHip.y + .18f && !list.Exists(item => item.Bone == parent))
                        {
                            string n = bones[parent].Name.ToLowerInvariant();
                            if (n.Contains("cloth") || n.Contains("skirt") || n.Contains("coat"))
                            {
                                sash.Anchor = parent;
                                sash.Reference = bones[parent].Parent;
                                sash.AttachmentRotation = (bones[sash.Reference].EffectiveBind * bones[parent].EffectiveRest).rotation;
                                sash.ParentLocal = bones[parent].EffectiveBind.MultiplyPoint3x4(sash.Base + RestHip);
                            }
                        }
                        continue;
                    }
                    float best = .28f;
                    for (int j = 0; j < Panels.Length; j++)
                    {
                        ref var candidate = ref Panels[j];
                        if (candidate.Train || candidate.Front >= -.25f || candidate.Side * sash.Side < 0f) continue;
                        float delta = (sash.Center - candidate.Center).sqrMagnitude;
                        if (delta < best) { best = delta; sash.Support = j; }
                    }
                }
                BuildSupport(edges);
                weights = null;
                bones = null;
                return Panels.Length > 0;
            }
        }

        private static float Ramp(float a, float b, float x)
        {
            float u = Mathf.Clamp01((x - a) / (b - a));
            return u * u * (3f - 2f * u);
        }

        private struct Particle
        {
            internal Vector3 Previous, Velocity, Delta, Speed, Goal, Center;
            internal Vector3 Force, Contact;
            internal float Floor, Height;
            internal Vector3 FloorAxis;
            internal Matrix4x4 Frame;
            internal float Divisor;
            internal Quaternion Rotation;
        }

        private struct Leg
        {
            internal Vector3 Hip, Knee, Ankle, Axis, Shin, Heel, Toe;
            internal float Rear;
            internal Quaternion Swing;
            internal float Span, Length, Flex, Out, ShinFlex;
            internal Leg(Vector3 hip, Vector3 knee, Vector3 ankle, Quaternion foot, Pattern shape)
            {
                Hip = hip; Knee = knee; Ankle = ankle;
                Vector3 a = knee - hip, b = ankle - knee;
                Span = Mathf.Max(.01f, a.magnitude);
                Length = Mathf.Max(.01f, b.magnitude);
                Axis = a / Span;
                Shin = b / Length;
                Flex = Mathf.Clamp(Mathf.Atan2(Axis.z, -Axis.y), -1.24f, 2.17f);
                ShinFlex = Mathf.Clamp(Mathf.Atan2(Shin.z, -Shin.y), -1.52f, 1.72f);
                Out = Mathf.Clamp(Axis.x, -.81f, .81f);
                Swing = Quaternion.FromToRotation(Vector3.down, Axis);
                Heel = ankle + foot * shape.Heel;
                Toe = ankle + foot * shape.Toe;
                Rear = Mathf.Max(Pressure(Heel, shape.FootLength), Pressure(Toe, shape.FootLength));
            }

            private static float Pressure(Vector3 rear, float pad)
            {
                float threat = Ramp(-.412f, -.171f, rear.y) * Ramp(.075f, .17f, -rear.z);
                return threat * Mathf.Clamp(-rear.z + pad - .116f, 0f, .26f);
            }
        }

        private readonly Pattern cut;
        private readonly Particle[] particles;
        private readonly int kneeL, kneeR, ankleL, ankleR;
        private const int GroundLayers = (1 << 11) | (1 << 12) | (1 << 18) | (1 << 28);
        private Leg left, right;
        private float lastL, lastR, angleL, angleR, sideL, sideR;
        private bool initialized;
        private Quaternion pose;
        private Vector3 center, gravity, floorNormal;
        private float scale, floorDistance, settle, carryTime;
        private readonly float sole;

        internal EnemyHem(Pattern pattern, int kl, int kr, int al, int ar, float boot)
        {
            cut = pattern;
            sole = boot;
            particles = new Particle[cut.Panels.Length];
            kneeL = kl; kneeR = kr; ankleL = al; ankleR = ar;
        }

        internal void Reset() { initialized = false; carryTime = settle = 0f; }
        private Vector3 InFrame(Vector3 world) => Quaternion.Inverse(pose) * (world - center) / scale;
        private Vector3 InWorld(Vector3 local) => center + pose * (scale * local);

        internal void Step(Transform holder, Transform[] proxy, KawaiiPhysicsSolver solver, float dt, bool dead, bool live)
        {
            Vector3 l = proxy[cut.L].position, r = proxy[cut.R].position;
            center = .5f * (l + r);
            scale = Mathf.Max(.05f, Mathf.Abs(holder.lossyScale.y));
            pose = proxy[cut.Root].rotation * cut.RootBind;
            Quaternion inverse = Quaternion.Inverse(pose);
            Vector3 kl = InFrame(proxy[kneeL].position), kr = InFrame(proxy[kneeR].position);
            if (initialized && !live && !dead)
            {
                // For distant actors carry the last solved shape in the moving pelvis
                // frame. A large leg excursion forces an immediate contact refresh.
                carryTime += dt;
                if (carryTime < .031f && (kl - left.Knee).sqrMagnitude < .0036f &&
                    (kr - right.Knee).sqrMagnitude < .0036f)
                {
                    WritePose(proxy);
                    return;
                }
                dt = Mathf.Min(.05f, carryTime);
            }
            carryTime = 0f;
            left = new Leg(InFrame(l), kl, InFrame(proxy[ankleL].position), inverse * proxy[ankleL].rotation * cut.LeftFoot, cut);
            right = new Leg(InFrame(r), kr, InFrame(proxy[ankleR].position), inverse * proxy[ankleR].rotation * cut.RightFoot, cut);
            float poseBlend = !initialized ? 1f : 1f - Mathf.Exp(-dt * (dead ? 36f : 48f));
            float shoeBlend = !initialized ? 1f : 1f - Mathf.Exp(-dt * 25f);
            left.Rear = lastL = Mathf.LerpUnclamped(lastL, left.Rear, shoeBlend);
            right.Rear = lastR = Mathf.LerpUnclamped(lastR, right.Rear, shoeBlend);
            left.Flex = angleL = Mathf.LerpUnclamped(angleL, left.Flex, poseBlend);
            right.Flex = angleR = Mathf.LerpUnclamped(angleR, right.Flex, poseBlend);
            left.Out = sideL = Mathf.LerpUnclamped(sideL, left.Out, poseBlend);
            right.Out = sideR = Mathf.LerpUnclamped(sideR, right.Out, poseBlend);
            gravity = inverse * Vector3.down;
            floorNormal = -gravity;
            // A prone or kneeling character needs the sole plane before ragdoll takeover.
            // The measured surface replaces it as soon as the corpse is free to roll.
            Vector3 floorPoint = holder.TransformPoint(new Vector3(0, sole, 0));
            floorDistance = Mathf.Max(.035f, (center.y - floorPoint.y) / scale);
            settle = dead ? 1f - (1f - settle) * Mathf.Exp(-dt * 6f) : 0f;
            if (dead)
            {
                if (Physics.Raycast(center + Vector3.up * .32f, Vector3.down, out RaycastHit ground, 1.92f, GroundLayers, QueryTriggerInteraction.Ignore)
                    && ground.normal.y > .48f && ground.point.y <= center.y + .015f)
                {
                    floorNormal = inverse * ground.normal;
                    floorDistance = -Vector3.Dot(InFrame(ground.point), floorNormal);
                }
                else if (live && solver != null && solver.BoneCount > 0 && solver.Planes.Count > 1 && solver.Planes[1].Enabled)
                {
                    var plane = solver.Planes[1];
                    floorDistance = -Vector3.Dot(InFrame(holder.TransformPoint(plane.Point)), floorNormal);
                }
            }

            for (int i = 0; i < particles.Length; i++)
            {
                ref var b = ref cut.Panels[i];
                ref var p = ref particles[i];
                Goal(in b, ref p);
                Integrate(in b, ref p, dt, dead);
            }
            for (int i = 0; i < particles.Length; i++)
            {
                ref var b = ref cut.Panels[i];
                if (b.Support < 0) continue;
                ref var ribbon = ref particles[i];
                ref var cloth = ref particles[b.Support];
                Vector3 relative = b.Center - cut.Panels[b.Support].Center;
                float attached = .85f - .60f * Ramp(.08f, .36f, -relative.y);
                Vector3 draped = cloth.Center + cloth.Rotation * relative;
                ribbon.Goal = Vector3.LerpUnclamped(ribbon.Goal, draped, attached);
                ribbon.Center = ribbon.Goal + ribbon.Delta;
                ribbon.Rotation = Quaternion.SlerpUnclamped(ribbon.Rotation, cloth.Rotation, attached * .80f);
            }
            Stitch(false);
            if (live || dead) Stitch(true);
            Contact(dead || floorDistance < 1.10f, dt, live);
            LiftTrims();
            if (dead && floorDistance < 1.12f) GuardHemCorners();
            WritePose(proxy);
            initialized = true;
        }

        // The top of a sash lies over the final, collision-resolved fabric. Following
        // the pre-contact pose alone allows a raised skirt to sweep through a ribbon.
        private void LiftTrims()
        {
            for (int i = 0; i < particles.Length; i++)
            {
                ref var area = ref cut.Panels[i];
                if (area.Support < 0) continue;
                ref var sash = ref particles[i];
                ref var cloth = ref particles[area.Support];
                Vector3 r = area.Center - cut.Panels[area.Support].Center;
                Vector3 contact = cloth.Center + cloth.Rotation * r;
                Vector3 n = cloth.Rotation * new Vector3(.33f * area.Side, .36f, -.864f);
                float sewn = 1f - Ramp(.22f, .51f, -area.Center.y);
                float follow = .80f * sewn;
                sash.Center = Vector3.LerpUnclamped(sash.Center, contact, follow);
                sash.Rotation = Quaternion.LerpUnclamped(sash.Rotation, cloth.Rotation, follow);
                float clearance = Vector3.Dot(sash.Center - contact, n);
                float gap = .013f + .018f * Ramp(.14f, .38f, -area.Center.y);
                if (clearance < gap) sash.Center += n * ((gap - clearance) * sewn);
            }
        }

        private float HeightAt(int i, Vector3 vertex)
        {
            ref var p = ref particles[i];
            return p.Height + Vector3.Dot(p.FloorAxis, vertex);
        }

        // At rest a corner between the sparse probes can still meet the plane.
        // Test the actual weighted surface along one axis, without baking a Mesh.
        private void GuardHemCorners()
        {
            for (int i = 0; i < particles.Length; i++)
            {
                ref var p = ref particles[i];
                p.FloorAxis = Quaternion.Inverse(p.Rotation) * floorNormal;
                p.Height = floorDistance + Vector3.Dot(p.Center, floorNormal) -
                    Vector3.Dot(p.FloorAxis, cut.Panels[i].Center) - .004f;
                p.Floor = 0f;
            }
            for (int i = 0; i < cut.Floor.Length; i++)
            {
                ref var s = ref cut.Floor[i];
                float height = 0f;
                if (s.A > 0f) height += s.A * HeightAt(s.I, s.V);
                if (s.B > 0f) height += s.B * HeightAt(s.J, s.V);
                if (s.C > 0f) height += s.C * HeightAt(s.K, s.V);
                if (s.D > 0f) height += s.D * HeightAt(s.M, s.V);
                if (height >= 0f) continue;
                float lift = -height * s.Inv;
                if (s.A > 0f) particles[s.I].Floor = Mathf.Max(particles[s.I].Floor, lift * s.A);
                if (s.B > 0f) particles[s.J].Floor = Mathf.Max(particles[s.J].Floor, lift * s.B);
                if (s.C > 0f) particles[s.K].Floor = Mathf.Max(particles[s.K].Floor, lift * s.C);
                if (s.D > 0f) particles[s.M].Floor = Mathf.Max(particles[s.M].Floor, lift * s.D);
            }
            for (int i = 0; i < particles.Length; i++)
                particles[i].Center += floorNormal * particles[i].Floor;
        }

        private void WritePose(Transform[] proxy)
        {

            for (int i = 0; i < particles.Length; i++)
            {
                ref var b = ref cut.Panels[i];
                ref var p = ref particles[i];
                Vector3 point = p.Center + p.Rotation * (b.Base - b.Center);
                Vector3 world = InWorld(point);
                if (b.Anchor >= 0)
                {
                    // Share a sharp bend across the chest attachment and the first
                    // moving link instead of folding the whole coat at the waist.
                    Transform anchor = proxy[b.Anchor];
                    Quaternion basis = proxy[b.Reference].rotation * b.AttachmentRotation;
                    Vector3 desired = world - anchor.position;
                    Quaternion q = Quaternion.FromToRotation(basis * b.ParentLocal, desired);
                    q = Quaternion.SlerpUnclamped(Quaternion.identity, q, .74f);
                    anchor.rotation = Quaternion.RotateTowards(Quaternion.identity, q, 41f) * basis;
                }
                proxy[b.Bone].SetPositionAndRotation(world, pose * p.Rotation * b.BindRotation);
            }
        }

        // Only couple transforms connected by real faces or shared skin weights.
        private void Stitch(bool reverse)
        {
            for (int k = 0; k < cut.Seams.Length; k++)
            {
                ref var edge = ref cut.Seams[reverse ? cut.Seams.Length - 1 - k : k];
                ref var a = ref particles[edge.I];
                ref var b = ref particles[edge.J];
                ref var x = ref cut.Panels[edge.I];
                ref var y = ref cut.Panels[edge.J];
                Vector3 aArm = a.Rotation * (edge.Joint - x.Center);
                Vector3 bArm = b.Rotation * (edge.Joint - y.Center);
                Vector3 d = (b.Center + bArm) - (a.Center + aArm);
                float length = d.magnitude;
                if (length <= edge.Flex) continue;
                float share = (.18f + x.Free) / (.36f + x.Free + y.Free);
                d *= .53f * (1f - edge.Flex / length);
                if (reverse && length > .055f)
                {
                    if (aArm.sqrMagnitude > .0036f)
                        a.Rotation = Quaternion.FromToRotation(aArm, aArm + Vector3.ClampMagnitude(share * d * .51f, .028f)) * a.Rotation;
                    if (bArm.sqrMagnitude > .0036f)
                        b.Rotation = Quaternion.FromToRotation(bArm, bArm - Vector3.ClampMagnitude((1f-share) * d * .51f, .028f)) * b.Rotation;
                }
                a.Goal += share * d; a.Center += share * d;
                b.Goal -= (1f - share) * d; b.Center -= (1f - share) * d;
            }
        }

        private void Goal(in Panel b, ref Particle p)
        {
            Vector3 v = b.Center;
            float side = .5f + .5f * b.Side;
            float h = Mathf.Max(0f, -v.y);
            float a = Mathf.Lerp(left.Flex, right.Flex, side);
            float front = Ramp(-.16f, .72f, b.Front);
            float back = Ramp(.08f, .72f, -b.Front);
            float flank = 1f - Mathf.Max(front, back);
            float tilt = Mathf.Lerp(a, Mathf.Max(left.Flex, right.Flex), front * (1f - Mathf.Abs(b.Side)) * .88f);
            float span = Mathf.Lerp(left.Span, right.Span, side);
            float shin = Mathf.Lerp(left.ShinFlex, right.ShinFlex, side);
            float along = h + .061f;
            float fold = Ramp(span + .024f, span + .265f, along);
            float bias = Ramp(.153f, .24f, cut.Radius);
            float extra = Mathf.Max(0f, Mathf.Lerp(v.z, b.Low.z, .61f * bias) - cut.Radius - .014f);
            float slack = Mathf.Atan2(extra, .17f + h * .61f);
            float forward = Mathf.Max(0f, tilt - slack) + Mathf.Min(tilt, 0f) * .31f;
            float heel = Mathf.Lerp(left.Rear, right.Rear, side);
            heel = Mathf.Max(heel, .46f * Mathf.Max(left.Rear, right.Rear));
            float aft = Mathf.Min(0f, tilt) + Mathf.Max(0f, tilt - .16f) * .17f;
            float clear = Mathf.Max(0f, -v.z - .16f);
            float shoe = Mathf.Max(0f, heel - .56f * clear) * (1f - Ramp(.12f, .425f, b.Outside));
            aft = Mathf.Lerp(aft, -Mathf.Atan2(shoe, .205f + .27f * h), Ramp(0f, .089f, shoe));
            float lateral = a * .61f;
            float bend = front * forward + back * aft + flank * lateral;
            float weight = Ramp(-.052f, .079f, h - Mathf.Max(0f, v.y));
            bend *= Mathf.Lerp(.52f, 1f, weight) * Ramp(.125f, .014f, v.y);
            bend *= (1f - .38f * Ramp(.12f, .24f, b.Outside) * Ramp(.32f, .66f, h));
            float rotate = Mathf.Lerp(bend, Mathf.Min(bend, shin), fold * .66f * (1f - .79f * back));
            float outTravel = Mathf.Lerp(left.Out, right.Out, side);
            float splay = Mathf.Asin(outTravel) * (.77f - .51f * back) * weight;
            float margin = Mathf.Max(0f, cut.Radius + .038f - b.Outside) * (1f - back);
            float stride = Ramp(.12f, 1.12f, Mathf.Abs(tilt));
            Quaternion sideSwing = Quaternion.AngleAxis(splay * Mathf.Rad2Deg, Vector3.forward);
            Quaternion swing = Quaternion.AngleAxis(-bend * Mathf.Rad2Deg, Vector3.right) * sideSwing;
            Vector3 pivot = b.Pivot;
            pivot.z += (v.z * .56f - pivot.z) * bias;
            p.Goal = pivot + swing * (v - pivot);
            p.Goal.x += b.Side * margin * (.16f + .39f * stride) * weight;
            p.Goal.z -= back * shoe * (.28f * weight + .24f * bias);
            float heelCorner = shoe * Ramp(.03f, .235f, h) * flank * (1f - Ramp(.22f, .39f, b.Outside));
            p.Goal.x += b.Side * heelCorner * .47f;
            p.Goal.z -= heelCorner * .28f;
            p.Goal.x += b.Side * shoe * back * .37f * weight;
            float reach = (1f - Ramp(.28f, .68f, h)) * front * b.End;
            p.Goal.z += reach * (.044f * bias + .012f * stride);
            p.Goal.y += front * stride * Mathf.Max(0f, cut.Radius + .027f - v.z) * weight;
            float crease = (front + .78f * flank) * stride * (1f - Ramp(.04f, .23f, h)) * Ramp(-.058f, .027f, -v.y);
            p.Goal.x += b.Side * crease * .047f;
            p.Goal.y += crease * .033f;
            float lift = Ramp(.73f, 1.63f, tilt) * Ramp(-.065f, .02f, -v.y) * (1f - Ramp(.32f, .57f, h));
            p.Goal.x += b.Side * lift * (.015f + .019f * Ramp(.06f, .14f, b.Outside)) * (front + flank);
            p.Goal.y += front * lift * .020f;
            float outside = lift * Ramp(.028f, .10f, b.Outside);
            float opening = Ramp(.12f, .225f, Mathf.Abs(v.x)) * Ramp(.89f, 1.65f, tilt);
            p.Goal.x += b.Side * outside * (front + .42f * flank) * (.047f + .056f * opening);
            float foldRoom = Ramp(-.07f, .015f, -v.y) * (1f - Ramp(.19f, .35f, h)) * Ramp(.76f, 1.54f, tilt);
            p.Goal.y += foldRoom * (front + .31f * flank) * .033f;
            p.Rotation = Quaternion.AngleAxis(-rotate * Mathf.Rad2Deg, Vector3.right) * sideSwing;
            if (along > span)
            {
                float length = along - span;
                p.Goal += (p.Rotation * Vector3.down - swing * Vector3.down) * (length * .52f);
            }
        }

        private void Integrate(in Panel b, ref Particle p, float dt, bool dead)
        {
            if (dead)
            {
                Vector3 radius = p.Goal - b.Pivot;
                float length = radius.magnitude;
                float lever = Ramp(.085f, .58f, length) * (.5f + .5f * b.End);
                float sag = settle * lever * (b.Train ? .49f : .10f);
                Vector3 dropped = radius + (gravity - radius * (Vector3.Dot(gravity, radius) / Mathf.Max(.001f, length * length))) * (length * sag);
                if (length > .085f)
                {
                    var swing = Quaternion.FromToRotation(radius, dropped);
                    p.Goal = b.Pivot + swing * radius;
                    p.Rotation = swing * p.Rotation;
                }
            }
            // A plane must turn and spread a hanging panel at its waist before the
            // final vertex contacts. Translating its entire width into the thigh pinches
            // the near edge between the ground and the body on side impacts.
            if (floorDistance < .83f && b.Center.y < -.022f)
            {
                float gap = floorDistance + Vector3.Dot(floorNormal, p.Goal);
                float pad = Mathf.Clamp((b.High - b.Low).magnitude * .235f, .035f, .105f);
                if (gap < pad)
                {
                    Vector3 arm = p.Goal - b.Pivot;
                    float len = arm.magnitude;
                    Vector3 tangent = arm - floorNormal * Vector3.Dot(arm, floorNormal);
                    float h = pad - floorDistance - Vector3.Dot(b.Pivot, floorNormal);
                    float tangentLength = Mathf.Sqrt(Mathf.Max(0f, len * len - h * h));
                    if (tangent.sqrMagnitude > .001f && tangentLength > .035f)
                    {
                        Vector3 end = tangent.normalized * tangentLength + floorNormal * h;
                        Quaternion sweep = Quaternion.FromToRotation(arm, end);
                        sweep = Quaternion.RotateTowards(Quaternion.identity, sweep, 49f);
                        p.Goal = b.Pivot + sweep * arm;
                        p.Rotation = sweep * p.Rotation;
                    }
                }
            }
            Vector3 target = InWorld(p.Goal);
            if (!initialized || (target - p.Previous).sqrMagnitude > .49f)
            {
                p.Contact = p.Delta = p.Speed = p.Velocity = Vector3.zero;
                p.Previous = target;
            }
            else if (dt > .0002f)
            {
                Vector3 v = Vector3.ClampMagnitude((target - p.Previous) / dt, 8f);
                Vector3 a = Quaternion.Inverse(pose) * Vector3.ClampMagnitude((v - p.Velocity) / (scale * dt), 95f);
                p.Previous = target;
                p.Velocity = v;
                float free = b.Free * .68f + b.End * .32f;
                float w = Mathf.Lerp(37f, dead ? 15f : 17.5f, free);
                if (b.Train) w *= .76f;
                float damping = dead ? .93f : .56f;
                Vector3 drive = gravity * (dead ? 8.7f : 3.4f) - a * (dead ? .50f : .34f);
                if (b.Train) drive *= 1.18f;
                p.Speed = (p.Speed + (drive * free - w * w * p.Delta) * dt) /
                          (1f + dt * w * (2f * damping + w * dt));
                p.Delta = Vector3.ClampMagnitude(p.Delta + p.Speed * dt, (.006f + .071f * free));
            }
            p.Center = p.Goal + p.Delta;
            Vector3 span = p.Rotation * (b.Center - b.Pivot);
            if (span.sqrMagnitude > .007f)
                p.Rotation = Quaternion.FromToRotation(span, span + p.Delta * .86f) * p.Rotation;
        }

        // The three capsule bounds per leg are shared by all samples and projection passes.
        // Most samples are outside a bound, especially along an open coat or flared skirt.
        private struct Capsule
        {
            internal Vector3 Start, Axis, Min, Max;
            internal float Inv, Width, Taper;
            internal void Set(Vector3 a, Vector3 b, float ra, float rb)
            {
                Start = a; Axis = b - a;
                Inv = 1f / Mathf.Max(.0001f, Axis.sqrMagnitude);
                Width = ra; Taper = rb - ra;
                Vector3 pad = Vector3.one * Mathf.Max(ra, rb);
                Min = Vector3.Min(a, b) - pad;
                Max = Vector3.Max(a, b) + pad;
            }

            internal Vector3 Contact(in Vector3 p, in Vector3 radial, in Quaternion rotation, float shrink)
            {
                if (p.x < Min.x || p.x > Max.x || p.y < Min.y || p.y > Max.y || p.z < Min.z || p.z > Max.z)
                    return Vector3.zero;
                float x = p.x - Start.x, y = p.y - Start.y, z = p.z - Start.z;
                float f = (x * Axis.x + y * Axis.y + z * Axis.z) * Inv;
                f = f < 0f ? 0f : (f > 1f ? 1f : f);
                x -= Axis.x * f; y -= Axis.y * f; z -= Axis.z * f;
                float r = Width + Taper * f;
                if (shrink > 0f) r *= shrink;
                float d2 = x * x + y * y + z * z;
                if (d2 >= r * r) return Vector3.zero;
                Vector3 n = shrink > 0f ? rotation * radial : radial;
                float dot = x * n.x + y * n.y + z * n.z;
                float gap = r - Mathf.Sqrt(d2);
                float bias = Mathf.Min(1f, gap * (2.4f / r));
                float wrong = Mathf.Max(0f, -dot);
                float offset = (.09f + .23f * bias) * r + wrong * 1.6f;
                x += n.x * offset; y += n.y * offset; z += n.z * offset;
                float mag = x * x + y * y + z * z;
                if (mag < 1e-8f) return Vector3.zero;
                float amount = (gap + wrong * 1.45f * bias) / Mathf.Sqrt(mag);
                return new Vector3(x * amount, y * amount, z * amount);
            }
        }

        private struct Shell
        {
            internal Capsule Thigh, Calf, Shoe;
            internal Quaternion Swing;
            internal float Folded;
            internal void Place(in Leg leg, Pattern cut)
            {
                Swing = leg.Swing;
                Folded = Ramp(.012f, .103f, leg.Rear);
                Thigh.Set(leg.Hip, leg.Knee, 1.25f * cut.Radius + .011f, .76f * cut.Radius + .011f);
                Calf.Set(leg.Knee, leg.Ankle, 1.07f * cut.Calf + .008f, .75f * cut.Calf + .008f);
                Shoe.Set(leg.Heel, leg.Toe, cut.FootLength + .032f, cut.FootLength + .032f);
            }
            internal Vector3 OnLeg(in Vector3 p, in Sample s)
            {
                Vector3 d = Thigh.Contact(in p, in s.Radial, in Swing, s.Shrink);
                if (s.V.y > -.055f) return d;
                d += Calf.Contact(in p, in s.Radial, in Swing, 0f);
                if (Folded > .001f && s.Radial.z < -.07f && s.V.x * Shoe.Start.x > -.012f)
                {
                    // In a deep crouch the sole moves back *through* the rest surface.
                    // Constrain the original outside half-space even after it has crossed.
                    Vector3 relative = p - Shoe.Start;
                    float along = Mathf.Clamp01(Vector3.Dot(relative, Shoe.Axis) * Shoe.Inv);
                    Vector3 radius = relative - along * Shoe.Axis;
                    float normal = Vector3.Dot(radius, s.Radial);
                    float rr = Shoe.Width + .012f;
                    float distance = rr * rr - radius.sqrMagnitude + normal * normal;
                    if (distance > 0f && normal > -rr * 1.33f)
                    {
                        float deficit = Mathf.Sqrt(distance) - normal;
                        if (deficit > 0f)
                            return d + s.Radial * (deficit * Folded * Ramp(0f, .55f * rr * rr, distance));
                    }
                }
                return d + Shoe.Contact(in p, in s.Radial, in Swing, 0f);
            }
        }

        private Shell first, second;
        private static void AddPoint(ref Vector3 p, in Vector3 v, in Matrix4x4 m, float weight)
        {
            p.x += (m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03) * weight;
            p.y += (m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13) * weight;
            p.z += (m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23) * weight;
        }

        private void Accumulate(int i, Vector3 correction, float factor, float depth)
        {
            ref var p = ref particles[i];
            p.Force += correction * factor;
            p.Divisor += factor;
            if (depth > p.Floor) p.Floor = depth;
        }

        private void Contact(bool useFloor, float dt, bool live)
        {
            first.Place(in left, cut); second.Place(in right, cut);
            int count = live ? 3 : 1;
            for (int iter = 0; iter < count; iter++)
            {
                for (int i = 0; i < particles.Length; i++)
                {
                    ref var p = ref particles[i];
                    p.Force = Vector3.zero;
                    p.Divisor = p.Floor = 0f;
                    p.Frame = Matrix4x4.Rotate(p.Rotation);
                    p.Frame.SetColumn(3, p.Center - p.Rotation * cut.Panels[i].Center);
                }
                bool collided = false;
                for (int i = 0; i < cut.Skin.Length; i++)
                {
                    ref var s = ref cut.Skin[i];
                    Vector3 pt = Vector3.zero;
                    if (s.A > 0f) AddPoint(ref pt, in s.V, in particles[s.I].Frame, s.A);
                    if (s.B > 0f) AddPoint(ref pt, in s.V, in particles[s.J].Frame, s.B);
                    if (s.C > 0f) AddPoint(ref pt, in s.V, in particles[s.K].Frame, s.C);
                    if (s.D > 0f) AddPoint(ref pt, in s.V, in particles[s.M].Frame, s.D);
                    Vector3 push = first.OnLeg(in pt, in s) + second.OnLeg(in pt, in s);
                    float gap = useFloor ? .012f - floorDistance - Vector3.Dot(pt, floorNormal) : 0f;
                    float distance = push.sqrMagnitude;
                    if (distance < 1e-8f && gap < .0001f) continue;
                    collided = true;
                    float w = Mathf.Sqrt(distance);
                    if (s.A > 0f) Accumulate(s.I, push, s.A * w, gap * Mathf.Min(1.25f, s.A * s.Inv));
                    if (s.B > 0f) Accumulate(s.J, push, s.B * w, gap * Mathf.Min(1.25f, s.B * s.Inv));
                    if (s.C > 0f) Accumulate(s.K, push, s.C * w, gap * Mathf.Min(1.25f, s.C * s.Inv));
                    if (s.D > 0f) Accumulate(s.M, push, s.D * w, gap * Mathf.Min(1.25f, s.D * s.Inv));
                }
                if (!collided) break;
                for (int i = 0; i < particles.Length; i++)
                {
                    ref var p = ref particles[i];
                    ref var b = ref cut.Panels[i];
                    if (p.Divisor < .00001f && p.Floor <= 0f) continue;
                    Vector3 push = p.Force * (.85f / (.0035f + p.Divisor));
                    Vector3 shift = p.Center - p.Goal - p.Delta;
                    float slack = .021f + b.Free * .087f + b.End * .027f;
                    Vector3 result = Vector3.ClampMagnitude(shift + push, slack);
                    if (useFloor)
                    {
                        float d = p.Floor - Vector3.Dot(result - shift, floorNormal);
                        if (d > 0f && (p.Floor > 0f || Vector3.Dot(shift, floorNormal) > .015f)) result += floorNormal * d;
                    }
                    p.Center = p.Goal + p.Delta + result;
                }
            }
            float attack = initialized ? 1f - Mathf.Exp(-dt * 71f) : 1f;
            float release = initialized ? 1f - Mathf.Exp(-dt * 26f) : 1f;
            for (int i = 0; i < particles.Length; i++)
            {
                ref var p = ref particles[i];
                Vector3 now = p.Center - p.Goal - p.Delta;
                p.Contact = Vector3.LerpUnclamped(p.Contact, now, now.sqrMagnitude > p.Contact.sqrMagnitude ? attack : release);
                if (useFloor)
                {
                    float lag = Vector3.Dot(now - p.Contact, floorNormal);
                    if (lag > .004f) p.Contact += floorNormal * (lag - .004f);
                }
                p.Center = p.Goal + p.Delta + p.Contact;
            }
        }
    }
}
