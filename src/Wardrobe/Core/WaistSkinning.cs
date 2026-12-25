using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack
    {
        // Some panels cross the Body/Feet cut. A single transition range must span both
        // copies of the edge, even when only the Body submesh contains the sewn waist.
        private sealed class WaistSkinning
        {
            private readonly SourceBone[] source;
            private readonly int pelvis, spine;
            private readonly float level, unit;
            private readonly List<Section> sections = new List<Section>(2);
            private readonly Dictionary<string, float> start = new Dictionary<string, float>(StringComparer.Ordinal);
            private readonly Dictionary<int, string> materials = new Dictionary<int, string>();
            private const float Range = .044f;
            private const float Voxel = .012f;
            private sealed class Section
            {
                internal Mesh Mesh;
                internal Vector3[] Points;
                internal BoneWeight[] Weights;
                internal int[] Palette;
                internal int Root, Spine;
                internal string[] Grid;
                internal bool[] Pivot, Surface, Hanging;
                internal List<KeyValuePair<int, int[]>> Panels = new List<KeyValuePair<int, int[]>>();
            }

            private Section current;
            private readonly string[] gridNames;
            private readonly HashSet<string> mixedFlares = new HashSet<string>(StringComparer.Ordinal);
            private readonly bool[] leaf;
            internal static WaistSkinning Create(SourceBone[] source)
            {
                int root = -1, spine = -1;
                bool hasGrid = false;
                for (int i = 0; i < source.Length; i++)
                {
                    string n = source[i].Name;
                    if (n == "Root_M")
                        root = i;
                    if (n == "Spine1_M")
                        spine = i;
                    if (IsGrid(n))
                        hasGrid = true;
                }

                if (!hasGrid || root < 0 || spine < 0)
                    return null;
                return new WaistSkinning(source, root, spine);
            }

            private static bool IsGrid(string n)
            {
                return n != null && n.StartsWith("PhysRig_", StringComparison.Ordinal) && n.IndexOf("_C", StringComparison.Ordinal) >= 0 && n.IndexOf("_R", StringComparison.Ordinal) >= 0;
            }

            private WaistSkinning(SourceBone[] skeleton, int root, int first)
            {
                source = skeleton;
                pelvis = root;
                spine = first;
                level = source[pelvis].EffectiveRest.m13;
                unit = Mathf.Clamp(level, .8f, 1.24f);
                gridNames = new string[source.Length];
                leaf = new bool[source.Length];
                for (int i = 0; i < source.Length; i++)
                    leaf[i] = true;
                for (int i = 0; i < source.Length; i++)
                    if (source[i].Parent >= 0)
                        leaf[source[i].Parent] = false;
                for (int i = 0; i < source.Length; i++)
                {
                    string n = source[i].Name;
                    if (!IsGrid(n))
                        continue;
                    int column = n.LastIndexOf("_C", StringComparison.Ordinal);
                    if (column < 1)
                        continue;
                    if (source[i].Parent < 0)
                        continue;
                    gridNames[i] = n.Substring(0, column);
                }
            }

            private sealed class GridProfile
            {
                internal float Height, Reach, WidthSum;
                internal int Roots, Count;
                internal bool Fits, Hinged, Flared;
            }

            // A stiff flared hem, an armoured overskirt and a thigh-hugging panel can
            // use exactly the same naming convention. Work from the actual weighted shape.
            private bool[] usedSource;
            internal void Classify(bool[] used)
            {
                if (used == null || used.Length != source.Length)
                    return;
                usedSource = used;
                int hip = -1, knee = -1;
                var groups = new Dictionary<string, GridProfile>(StringComparer.Ordinal);
                for (int i = 0; i < source.Length; i++)
                {
                    if (source[i].Name == "Hip_L")
                        hip = i;
                    if (source[i].Name == "Knee_L")
                        knee = i;
                    string name = gridNames[i];
                    if (name == null)
                        continue;
                    if (!groups.TryGetValue(name, out var g))
                        groups[name] = g = new GridProfile();
                    int parent = source[i].Parent;
                    float h = source[i].EffectiveRest.m13 - level;
                    if (parent >= 0 && gridNames[parent] == null)
                    {
                        g.Height += h;
                        g.Roots++;
                        if (parent == spine || source[parent].Name == "Spine2_M")
                            g.Hinged = true;
                    }

                    if (used[i])
                        g.Reach = Mathf.Max(g.Reach, -h);
                }

                if (hip < 0 || knee < 0)
                {
                    start.Clear();
                    return;
                }

                float thigh = Vector3.Distance(source[hip].EffectiveRest.GetColumn(3), source[knee].EffectiveRest.GetColumn(3));
                if (thigh < .10f)
                {
                    start.Clear();
                    return;
                }

                for (int i = 0; i < source.Length; i++)
                {
                    string name = gridNames[i];
                    if (name == null || !used[i])
                        continue;
                    var g = groups[name];
                    Vector3 p = (Vector3)source[i].EffectiveRest.GetColumn(3) - (Vector3)source[pelvis].EffectiveRest.GetColumn(3);
                    if (-p.y < .65f * g.Reach)
                        continue;
                    g.WidthSum += p.x * p.x + p.z * p.z;
                    g.Count++;
                }

                foreach (var item in groups)
                {
                    var g = item.Value;
                    // Long slits can hang along the calf while spreading a little more
                    // than a short hem. Compare RMS radius to this doll's thigh length.
                    float width = thigh * (g.Reach > thigh * .9f ? .45f : .39f);
                    g.Fits = g.Roots > 0 && g.Count > 0 && g.Reach >= thigh * .30f && g.Height <= thigh * .38f * g.Roots && g.WidthSum <= g.Count * width * width;
                    g.Flared = g.Roots > 0 && g.Count > 0 && g.Reach > thigh * .75f && g.WidthSum > g.Count * .53f * .53f * thigh * thigh;
                    if (!g.Fits || !g.Hinged)
                        start.Remove(item.Key);
                }
                FindCentreStrips(hip, thigh);

                for (int i = 0; i < source.Length; i++)
                    if (gridNames[i] != null)
                    {
                        source[i].FittedPanel = groups[gridNames[i]].Fits;
                        source[i].FlaredPanel = groups[gridNames[i]].Flared;
                        source[i].SewnWaist = start.ContainsKey(gridNames[i]);
                    }

                int ankle = Array.FindIndex(source, b => b.Name == "Ankle_L");
                if (ankle >= 0)
                    MeasureFolds(source[hip].EffectiveRest.GetColumn(3), source[knee].EffectiveRest.GetColumn(3), source[ankle].EffectiveRest.GetColumn(3), thigh);
            }

            // Colliding the grid nodes alone misses the inward folds of a pleat.
            // Measure the cloth surface against the weighted centre of its own nodes.
            private void MeasureFolds(Vector3 hip, Vector3 knee, Vector3 ankle, float thigh)
            {
                Vector3 lower = ankle - knee, upper = knee - hip;
                float lo = lower.sqrMagnitude, hi = upper.sqrMagnitude;
                if (lo < .01f || hi < .01f)
                    return;
                float Radius(Vector3 p)
                {
                    p.x = -Mathf.Abs(p.x);
                    Vector3 rel = p.y < knee.y ? p - knee : p - hip;
                    Vector3 span = p.y < knee.y ? lower : upper;
                    float t = Vector3.Dot(rel, span) / (p.y < knee.y ? lo : hi);
                    return (rel - span * Mathf.Clamp01(t)).magnitude;
                }

                foreach (var s in sections)
                {
                    for (int i = 0; i < s.Points.Length; i++)
                    {
                        Vector3 p = s.Points[i];
                        if (p.y > level - .61f * thigh)
                            continue;
                        ref var w = ref s.Weights[i];
                        int first = s.Palette[w.boneIndex0];
                        if (!source[first].FittedPanel || w.weight0 < .35f)
                            continue;
                        Vector3 centre = Vector3.zero;
                        float sum = 0f;
                        for (int k = 0; k < 4; k++)
                        {
                            float f = Weight(w, k);
                            if (f <= 0f)
                                continue;
                            int index = s.Palette[Index(w, k)];
                            if (gridNames[index] != gridNames[first])
                                continue;
                            centre += f * (Vector3)source[index].EffectiveRest.GetColumn(3);
                            sum += f;
                        }

                        if (sum < .98f)
                            continue;
                        float inset = Mathf.Min(.024f, Radius(centre / sum) - Radius(p));
                        source[first].InnerFold = Mathf.Max(source[first].InnerFold, inset);
                    }
                }
            }

            internal void Begin(int slot, Mesh mesh, int[] palette, Vector3[] points, BoneWeight[] weights)
            {
                current = null;
                if (slot > 1)
                    return;
                int root = Array.IndexOf(palette, pelvis);
                var s = new Section
                {
                    Mesh = mesh,
                    Palette = palette,
                    Points = points,
                    Weights = weights,
                    Root = root,
                    Spine = Array.IndexOf(palette, spine),
                    Grid = new string[palette.Length],
                    Pivot = new bool[palette.Length],
                    Surface = new bool[palette.Length]
                };
                for (int j = 0; j < palette.Length; j++)
                {
                    int i = palette[j];
                    s.Grid[j] = gridNames[i];
                    s.Pivot[j] = i == pelvis || i == spine;
                    string name = source[i].Name ?? "";
                    s.Surface[j] = s.Pivot[j] || name == "Spine2_M" || name == "Hip_L" || name == "Hip_R" || name.StartsWith("Butt_", StringComparison.Ordinal);
                }

                sections.Add(s);
                current = s;
            }

            internal void Include(int materialId, string name, int[] triangles)
            {
                var s = current;
                if (s == null || string.IsNullOrEmpty(name))
                    return;
                if (name.IndexOf("cloth", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("skirt", StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("dress", StringComparison.OrdinalIgnoreCase) < 0)
                    return;
                s.Panels.Add(new KeyValuePair<int, int[]>(materialId, triangles));
                int mixed = 0;
                float lo = .15f, hi = -.15f;
                string group = null;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (Mathf.Abs(s.Points[a].y - level) > .145f * unit)
                        continue;
                    Inspect(a, b);
                    Inspect(b, c);
                    Inspect(c, a);
                }

                if (group == null)
                    return;
                materials[materialId] = group;
                if (mixed >= 12 && hi - lo > .046f && lo < .036f && hi > -.004f)
                {
                    float y = Mathf.Clamp(lo, -.085f, .015f);
                    for (int i = 0; i < triangles.Length; i++)
                    {
                        int v = triangles[i];
                        string g = s.Grid[s.Weights[v].boneIndex0];
                        if (g != null && (!start.TryGetValue(g, out float prev) || y < prev))
                            start[g] = y;
                    }
                }

                void Inspect(int a, int b)
                {
                    ref var u = ref s.Weights[a];
                    ref var v = ref s.Weights[b];
                    string key = s.Grid[u.boneIndex0];
                    if (key == null || !s.Pivot[v.boneIndex0] || u.weight0 < .54f || v.weight0 < .54f)
                        return;
                    if ((s.Points[a] - s.Points[b]).sqrMagnitude > .0016f * unit * unit)
                        return;
                    float y = (s.Points[a].y - level) / unit;
                    mixed++;
                    lo = Mathf.Min(lo, y);
                    hi = Mathf.Max(hi, y);
                    group = key;
                }
            }

            private static float Fade(float a, float b, float value)
            {
                float t = Mathf.Clamp01((value - a) / (b - a));
                return t * t * (3f - 2f * t);
            }

            private struct Example
            {
                internal Vector3 Point;
                internal BoneWeight Weights;
                internal int Next, Count;
            }

            private int[] cells;
            private List<Example> samples;
            private Dictionary<Vector3Int, int> clusters;
            private List<Example> points;
            private int[] ids;
            private float[] shares;
            private int count;
            private const int Pitch = 20;
            private static int Cell(Vector3 p)
            {
                return (Pitch / 2) * (1 + Pitch * (1 + Pitch)) + Mathf.FloorToInt(p.x / Range) + Pitch * (Mathf.FloorToInt(p.y / Range) + Pitch * Mathf.FloorToInt(p.z / Range));
            }

            private static int Index(in BoneWeight w, int k)
            {
                return k == 0 ? w.boneIndex0 : k == 1 ? w.boneIndex1 : k == 2 ? w.boneIndex2 : w.boneIndex3;
            }

            private static float Weight(in BoneWeight w, int k)
            {
                return k == 0 ? w.weight0 : k == 1 ? w.weight1 : k == 2 ? w.weight2 : w.weight3;
            }

            private void Prepare(Section target)
            {
                Array.Clear(cells, 0, cells.Length);
                samples.Clear();
                clusters.Clear();
                points.Clear();
                int[] remap = new int[source.Length];
                for (int i = 0; i < target.Palette.Length; i++)
                    remap[target.Palette[i]] = i + 1;
                foreach (var part in sections)
                {
                    var map = new int[part.Palette.Length];
                    for (int j = 0; j < map.Length; j++)
                        map[j] = part.Surface[j] ? remap[part.Palette[j]] - 1 : -1;
                    for (int i = 0; i < part.Points.Length; i++)
                    {
                        Vector3 p = part.Points[i];
                        if (Mathf.Abs(p.y - level) > .20f * unit || Mathf.Abs(p.x) > .24f * unit)
                            continue;
                        BoneWeight b = part.Weights[i];
                        if (map[b.boneIndex0] < 0 || (b.weight1 > 0f && map[b.boneIndex1] < 0) || (b.weight2 > 0f && map[b.boneIndex2] < 0) || (b.weight3 > 0f && map[b.boneIndex3] < 0))
                            continue;
                        b.boneIndex0 = map[b.boneIndex0];
                        b.boneIndex1 = Math.Max(0, map[b.boneIndex1]);
                        b.boneIndex2 = Math.Max(0, map[b.boneIndex2]);
                        b.boneIndex3 = Math.Max(0, map[b.boneIndex3]);
                        if (Mathf.Abs(p.z) > .32f)
                            continue;
                        p.y = (p.y - level) * 1.3f;
                        var key = Vector3Int.RoundToInt(p / Voxel);
                        clusters.TryGetValue(key, out int head);
                        points.Add(new Example { Point = p, Weights = b, Next = head });
                        clusters[key] = points.Count;
                    }
                }

                ids = new int[target.Palette.Length];
                shares = new float[ids.Length];
                foreach (var pair in clusters)
                {
                    Vector3 center = Vector3.zero;
                    int size = 0;
                    count = 0;
                    for (int i = pair.Value; i > 0;)
                    {
                        var sample = points[i - 1];
                        i = sample.Next;
                        center += sample.Point;
                        size++;
                        Mix(sample.Weights, 1);
                    }

                    center /= size;
                    int cell = Cell(center);
                    samples.Add(new Example { Point = center, Weights = Finish(), Next = cells[cell], Count = size });
                    cells[cell] = samples.Count;
                }
            }

            private void Add(int bone, float value)
            {
                if (value <= 0f)
                    return;
                if (shares[bone] == 0f)
                    ids[count++] = bone;
                shares[bone] += value;
            }

            private void Mix(in BoneWeight w, float f)
            {
                Add(w.boneIndex0, w.weight0 * f);
                Add(w.boneIndex1, w.weight1 * f);
                Add(w.boneIndex2, w.weight2 * f);
                Add(w.boneIndex3, w.weight3 * f);
            }

            private BoneWeight Fitted(Vector3 p, BoneWeight original, float fade)
            {
                if (Mathf.Abs(p.z) > .32f || Mathf.Abs(p.x) > .32f)
                    return original;
                p.y = (p.y - level) * 1.3f;
                float best = Range * Range, total = 0;
                count = 0;
                int cell = Cell(p);
                for (int k = -1; k <= 1; k++)
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            int at = cells[cell + i + Pitch * (j + Pitch * k)];
                            while (at > 0)
                            {
                                Example s = samples[at - 1];
                                at = s.Next;
                                float sq = (s.Point - p).sqrMagnitude;
                                if (sq >= Range * Range)
                                    continue;
                                best = Mathf.Min(best, sq);
                                float w = 1f - sq / (Range * Range);
                                w = s.Count * w * w * w / (.005f * .005f + sq);
                                Mix(s.Weights, w);
                                total += w;
                            }
                        }

                float influence = fade * (1f - Fade(.80f * Range, Range, Mathf.Sqrt(best)));
                if (influence < .0001f || total <= 0f)
                {
                    for (int i = 0; i < count; i++)
                        shares[ids[i]] = 0f;
                    return original;
                }

                Mix(original, total * ((1f - influence) / influence));
                return Finish();
            }

            private BoneWeight Finish()
            {
                BoneWeight result = default;
                float sum = 0;
                for (int i = 0; i < Math.Min(4, count); i++)
                {
                    int top = i;
                    for (int j = i + 1; j < count; j++)
                        if (shares[ids[j]] > shares[ids[top]])
                            top = j;
                    int k = ids[top];
                    ids[top] = ids[i];
                    ids[i] = k;
                    float w = shares[k];
                    sum += w;
                    if (i == 0)
                    {
                        result.boneIndex0 = k;
                        result.weight0 = w;
                    }
                    else if (i == 1)
                    {
                        result.boneIndex1 = k;
                        result.weight1 = w;
                    }
                    else if (i == 2)
                    {
                        result.boneIndex2 = k;
                        result.weight2 = w;
                    }
                    else
                    {
                        result.boneIndex3 = k;
                        result.weight3 = w;
                    }
                }

                for (int i = 0; i < count; i++)
                    shares[ids[i]] = 0;
                result.weight0 /= sum;
                result.weight1 /= sum;
                result.weight2 /= sum;
                result.weight3 /= sum;
                return result;
            }

            // If a mesh was transferred to a skirt grid only in part, a single triangle
            // can have two unrelated animation sources. Work on connected material islands.
            // Never join slits, fit skin or use a different garment as the weight donor.
            private readonly struct GarmentBone
            {
                internal readonly Vector3 Rest;
                internal readonly bool Grid, Fabric, Rigid;
                internal GarmentBone(SourceBone b, string grid, bool pendant)
                {
                    Rest = b.EffectiveRest.GetColumn(3);
                    string n = b.Name ?? "";
                    Grid = grid != null && grid.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) < 0;
                    Rigid = pendant && !Grid && b.Driver < 0;
                    Fabric = b.Driver < 0 && (n.StartsWith("Cloth", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Skirt", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Coat", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Jacket", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Bag_", StringComparison.OrdinalIgnoreCase));
                }
            }

            private static int Find(int[] parent, int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }

                return i;
            }

            private bool RepairTransferredEdges(Section s, ref BoneWeight[] dest)
            {
                if (s.Panels.Count == 0)
                    return false;
                int n = s.Weights.Length;
                var map = new GarmentBone[s.Palette.Length];
                for (int i = 0; i < map.Length; i++)
                    map[i] = new GarmentBone(source[s.Palette[i]], s.Grid[i], leaf[s.Palette[i]] && source[s.Palette[i]].Parent == pelvis);
                var visited = new int[n];
                int[] parent = null;
                bool changed = false;
                ids = new int[map.Length];
                shares = new float[ids.Length];
                for (int j = 0; j < s.Panels.Count; j++)
                {
                    int[] triangles = s.Panels[j].Value;
                    int auxiliary = 0, grid = 0, prop = 0, total = 0, key = -1;
                    bool single = true;
                    for (int i = 0; i < triangles.Length; i++)
                    {
                        int v = triangles[i];
                        if (visited[v] == j + 1)
                            continue;
                        visited[v] = j + 1;
                        total++;
                        ref var w = ref s.Weights[v];
                        int a = w.boneIndex0;
                        if (map[a].Fabric)
                            auxiliary++;
                        if (map[a].Rigid)
                        {
                            if (key >= 0 && a != key)
                                single = false;
                            key = a;
                            prop++;
                        }

                        if (!map[a].Grid)
                            continue;
                        grid++;
                        // A transfer at the open end of a grid can pick up the opposite
                        // column. Only remove it when that same grid has a local donor.
                        Vector3 p = s.Points[v];
                        if (w.weight1 < .001f || Mathf.Abs(p.x) < .055f || p.y > level + .08f)
                            continue;
                        bool far = false, near = false;
                        count = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float f = Weight(w, k);
                            if (f <= 0)
                                continue;
                            int b = Index(w, k);
                            Vector3 r = map[b].Rest;
                            if (s.Grid[b] == s.Grid[a])
                            {
                                float sq = (r - p).sqrMagnitude;
                                if (r.x * p.x < -.004f && sq > .22f * .22f)
                                {
                                    far = true;
                                    continue;
                                }

                                if (sq < .105f * .105f && f > .10f)
                                    near = true;
                            }

                            Add(b, f);
                        }

                        if (far && near)
                        {
                            if (dest == null)
                                dest = (BoneWeight[])s.Weights.Clone();
                            dest[v] = Finish();
                            changed = true;
                        }
                        else
                            for (int k = 0; k < count; k++)
                                shares[ids[k]] = 0;
                    }

                    if (grid == 0)
                        continue;
                    // A small accessory entirely shared with one unbranched rigid
                    // waist joint must move as one piece. Keep its original attachment.
                    if (prop > 0 && single && grid + prop == total && prop * 2 >= total)
                    {
                        if (dest == null)
                            dest = (BoneWeight[])s.Weights.Clone();
                        bool local = true;
                        foreach (int v in triangles)
                            if ((s.Points[v] - map[key].Rest).sqrMagnitude > .0625f)
                            {
                                local = false;
                                break;
                            }

                        if (!local)
                            continue;
                        var fixedWeight = new BoneWeight
                        {
                            boneIndex0 = key,
                            weight0 = 1f
                        };
                        foreach (int v in triangles)
                            dest[v] = fixedWeight;
                        changed = true;
                        continue;
                    }

                    if (auxiliary == 0)
                        continue;
                    // Split only material subsets containing a conflicting edge.
                    bool clash = false;
                    for (int t = 0; t < triangles.Length && !clash; t += 3)
                    {
                        int a = s.Weights[triangles[t]].boneIndex0;
                        int b = s.Weights[triangles[t + 1]].boneIndex0;
                        int c = s.Weights[triangles[t + 2]].boneIndex0;
                        clash = (map[a].Fabric || map[b].Fabric || map[c].Fabric) && (map[a].Grid || map[b].Grid || map[c].Grid);
                    }

                    if (!clash)
                        continue;
                    if (parent == null)
                        parent = new int[n];
                    foreach (int i in triangles)
                        parent[i] = i;
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        int a = Find(parent, triangles[t]);
                        parent[Find(parent, triangles[t + 1])] = a;
                        parent[Find(parent, triangles[t + 2])] = a;
                    }

                    var parts = new Dictionary<int, List<int>>();
                    foreach (int v in triangles)
                    {
                        if (visited[v] != j + 1)
                            continue;
                        visited[v] = 0;
                        int at = Find(parent, v);
                        if (!parts.TryGetValue(at, out var part))
                            parts[at] = part = new List<int>();
                        part.Add(v);
                    }

                    foreach (var part in parts.Values)
                    {
                        string family = null;
                        bool valid = true;
                        int missing = 0;
                        foreach (int v in part)
                        {
                            int a = s.Weights[v].boneIndex0;
                            if (s.Points[v].y > level - .012f * unit)
                            {
                                valid = false;
                                break;
                            }

                            if (map[a].Grid)
                            {
                                if (family != null && s.Grid[a] != family)
                                {
                                    valid = false;
                                    break;
                                }

                                family = s.Grid[a];
                            }
                            else if (map[a].Fabric)
                                missing++;
                            else
                            {
                                valid = false;
                                break;
                            }
                        }

                        if (!valid || missing == 0 || family == null || missing + 2 > part.Count)
                            continue;
                        if (missing * 10 > part.Count && source[s.Palette[Array.IndexOf(s.Grid, family)]].FlaredPanel)
                        {
                            // A second load-bearing skirt in a bell-shaped lining needs
                            // its own anchor. Do not rebind the island to the outer shell.
                            mixedFlares.Add(family);
                            continue;
                        }

                        var candidates = new List<int>();
                        for (int b = 0; b < map.Length; b++)
                            if (s.Grid[b] == family && usedSource[s.Palette[b]])
                                candidates.Add(b);
                        if (candidates.Count == 0)
                            continue;
                        var attach = new List<KeyValuePair<int, BoneWeight>>(missing);
                        foreach (int v in part)
                        {
                            if (!map[s.Weights[v].boneIndex0].Fabric)
                                continue;
                            Vector3 p = s.Points[v];
                            count = 0;
                            foreach (int b in candidates)
                            {
                                float sq = (p - map[b].Rest).sqrMagnitude;
                                if (sq > .22f * .22f)
                                    continue;
                                float f = .0006f + sq;
                                Add(b, 1f / (f * f));
                            }

                            if (count == 0)
                            {
                                valid = false;
                                break;
                            }

                            attach.Add(new KeyValuePair<int, BoneWeight>(v, Finish()));
                        }

                        if (!valid)
                            continue;
                        if (dest == null)
                            dest = (BoneWeight[])s.Weights.Clone();
                        foreach (var row in attach)
                            dest[row.Key] = row.Value;
                        changed = true;
                    }
                }

                return changed;
            }

            // A suspended centre strip can bridge both hips without belonging to either
            // leg. Surface fitting it to the nearest thigh on each side pulls the trim
            // apart during a stride. Use its own dynamics below the sewn edge instead.
            private float halfHip;
            private Vector3 waistOrigin;
            private HashSet<string> centreGrids;

            private void FindCentreStrips(int hip, float thigh)
            {
                waistOrigin = source[pelvis].EffectiveRest.GetColumn(3);
                halfHip = Mathf.Abs(source[hip].EffectiveRest.m03 - waistOrigin.x);
                if (halfHip < .01f || start.Count == 0) return;
                foreach (string name in start.Keys)
                {
                    bool left = false, right = false, outside = false;
                    for (int i = 0; i < source.Length; ++i)
                    {
                        if (gridNames[i] != name) continue;
                        Vector3 p = (Vector3)source[i].EffectiveRest.GetColumn(3) - waistOrigin;
                        if (p.y < -.30f * thigh || p.y > .15f * thigh) continue;
                        if (Mathf.Abs(p.x) >= halfHip || p.z > -halfHip)
                        {
                            outside = true;
                            break;
                        }
                        left |= p.x < 0f;
                        right |= p.x > 0f;
                    }
                    if (!outside && left && right)
                        (centreGrids ?? (centreGrids = new HashSet<string>(StringComparer.Ordinal))).Add(name);
                }
            }

            // Match through the Body / Feet cut on exact positions of the same
            // material. A nearby lining with the same shader is a different surface.
            private void MarkCentreStrips()
            {
                if (centreGrids == null) return;
                var candidates = new HashSet<int>();
                foreach (var s in sections)
                foreach (var part in s.Panels)
                foreach (int v in part.Value)
                {
                    string name = s.Grid[s.Weights[v].boneIndex0];
                    if (name == null || !centreGrids.Contains(name)) continue;
                    candidates.Add(part.Key);
                    break;
                }
                foreach (int key in candidates)
                {
                    var nodes = new Dictionary<Vector3, int>();
                    var parents = new List<int>();
                    var hem = new HashSet<int>();
                    int Node(Section s, int v)
                    {
                        Vector3 at = s.Points[v];
                        if (nodes.TryGetValue(at, out int i)) return i;
                        nodes.Add(at, i = parents.Count);
                        parents.Add(i);
                        if (at.y < level - halfHip * 1.5f && at.z < waistOrigin.z - halfHip)
                        {
                            string name = s.Grid[s.Weights[v].boneIndex0];
                            if (name != null && centreGrids.Contains(name)) hem.Add(i);
                        }
                        return i;
                    }
                    int Root(int i)
                    {
                        while (i != parents[i])
                        {
                            parents[i] = parents[parents[i]];
                            i = parents[i];
                        }
                        return i;
                    }
                    foreach (var s in sections)
                    foreach (var part in s.Panels)
                    {
                        if (part.Key != key) continue;
                        int[] t = part.Value;
                        for (int k = 0; k < t.Length; k += 3)
                        {
                            int a = Root(Node(s,t[k])), b = Root(Node(s,t[k+1])), c = Root(Node(s,t[k+2]));
                            parents[b] = parents[c] = a;
                        }
                    }
                    var hung = new HashSet<int>();
                    foreach (int i in hem) hung.Add(Root(i));
                    foreach (var s in sections)
                    foreach (var part in s.Panels)
                    {
                        if (part.Key != key) continue;
                        foreach (int v in part.Value)
                        {
                            Vector3 p = s.Points[v];
                            if (Mathf.Abs(p.y - level) > 3f * halfHip || !hung.Contains(Root(nodes[p]))) continue;
                            if (s.Hanging == null) s.Hanging = new bool[s.Points.Length];
                            s.Hanging[v] = true;
                        }
                    }
                }
            }

            private BoneWeight FitCentreStrip(Section s, int v, BoneWeight original, BoneWeight fitted)
            {
                Vector3 p = (s.Points[v] - waistOrigin) / halfHip;
                float drop = -p.y;
                float strength = Fade(-.7f, .1f, drop) * (1f - Fade(2.35f, 2.95f, drop))
                    * (1f - Fade(.92f, 1.32f, Mathf.Abs(p.x))) * Fade(.75f, 1.22f, -p.z);
                if (strength <= .0001f) return fitted;

                // One vertical hand-over across both material slots. Preserve the
                // original simulation palette and cap the mix at four influences.
                float swing = Fade(.20f, 2.05f, drop);
                count = 0;
                Mix(fitted, 1f - strength);
                Add(s.Root, strength * (1f - swing));
                Mix(original, strength * swing);
                return Finish();
            }


            // Keyed poses must not inherit simulation-only fitting, even when
            // both the input and output use ordinary pelvis/hip bones. Packaged grid
            // vertices already have authored entries in the presentation table.
            // The normal outfit still uses exactly the same fitted weights.
            private void SaveTransferredVertices(AppearancePack pack, Section section, BoneWeight[] fitted)
            {
                bool Grid(BoneWeight b) =>
                    section.Grid[b.boneIndex0] != null ||
                    (b.weight1 > 0f && section.Grid[b.boneIndex1] != null) ||
                    (b.weight2 > 0f && section.Grid[b.boneIndex2] != null) ||
                    (b.weight3 > 0f && section.Grid[b.boneIndex3] != null);

                if (pack.isEnemyPack) return;
                int slot = section.Mesh == pack.parts[0].Mesh ? 0 : 1;
                if (section.Mesh != pack.parts[slot].Mesh) return;
                for (int i = 0; i < fitted.Length; i++)
                    if (!Grid(section.Weights[i]) && !section.Weights[i].Equals(fitted[i]))
                        pack.RememberBeforeSimulation(slot, i, section.Weights[i]);
            }

            internal void Fit(AppearancePack pack)
            {
                if (usedSource == null)
                    return;
                foreach (var section in sections)
                {
                    BoneWeight[] fitted = null;
                    if (RepairTransferredEdges(section, ref fitted))
                    {
                        SaveTransferredVertices(pack, section, fitted);
                        section.Weights = fitted;
                        section.Mesh.boneWeights = fitted;
                    }
                }

                for (int i = 0; i < source.Length; i++)
                    if (source[i].FlaredPanel)
                        source[i].FlaredPanel = mixedFlares.Contains(gridNames[i]);
                // Short floating shirt hems and split skirts lack the hinged
                // centre strip. Only transfer weights near the body surface.
                bool shirt=!pack.isEnemyPack && Array.IndexOf(gridNames,"PhysRig_PmxShirt")>=0;
                bool slit=!pack.isEnemyPack && Array.IndexOf(gridNames,"PhysRig_PmxBSkirt")>=0 &&
                    Array.IndexOf(gridNames,"PhysRig_PmxFSkirt")>=0;
                if (start.Count == 0 && !shirt && !slit)
                    return;
                MarkCentreStrips();
                cells = new int[Pitch * Pitch * Pitch];
                samples = new List<Example>(640);
                clusters = new Dictionary<Vector3Int, int>(640);
                points = new List<Example>(1024);
                foreach (var s in sections)
                {
                    if (s.Root < 0)
                        continue;
                    bool changed = false;
                    var seen = new bool[s.Weights.Length];
                    var fitted = (BoneWeight[])s.Weights.Clone();
                    Prepare(s);
                    foreach (var panel in s.Panels)
                    {
                        materials.TryGetValue(panel.Key, out string material);
                        // This cropped variant starts at 0.124 pelvis heights and finishes above the long-shirt blend.
                        bool cropped = shirt && pack.descriptions[panel.Key].Name == "c_FaelynnSSR0101_slg_P3_cloth1_double_uber";
                        foreach (int v in panel.Value)
                        {
                            if (seen[v])
                                continue;
                            seen[v] = true;
                            ref var w = ref s.Weights[v];
                            string group = s.Grid[w.boneIndex0] ?? material;
                            float h = (s.Points[v].y - level) / unit;
                            float strength;
                            if (shirt && s.Grid[w.boneIndex0]=="PhysRig_PmxShirt")
                                strength = cropped
                                    ? .94f * (1f - Fade(.143f, .195f, h))
                                    : .94f * Fade(-.02f,.026f,h)*(1f-Fade(.088f,.158f,h));
                            else if (slit && (s.Grid[w.boneIndex0]=="PhysRig_PmxBSkirt" ||
                                              s.Grid[w.boneIndex0]=="PhysRig_PmxFSkirt"))
                                strength=.92f*Fade(-.134f,-.049f,h)*(1f-Fade(.105f,.155f,h));
                            else if (group!=null && start.TryGetValue(group,out float lo))
                                strength=Fade(lo-.095f,lo-.003f,h)*(1f-Fade(.105f,.155f,h));
                            else continue;
                            bool hanging = s.Hanging != null && s.Hanging[v];
                            if (strength < .001f && !hanging)
                                continue;
                            float core = 0;
                            for (int k = 0; k < 4; k++)
                            {
                                int j = Index(w, k);
                                if (s.Surface[j] || s.Grid[j] != null)
                                    core += Weight(w, k);
                            }

                            if (core < .999f)
                                continue;
                            BoneWeight blend = strength < .001f ? w : Fitted(s.Points[v], w, strength);
                            fitted[v] = hanging ? FitCentreStrip(s, v, w, blend) : blend;
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        SaveTransferredVertices(pack, s, fitted);
                        s.Mesh.boneWeights = fitted;
                    }
                }
            }
        }
    }
}
