using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack
    {
        // Authored vertex indices stay unchanged. Only the appended inner surface
        // needs to follow a source vertex when a presentation remaps its weights.
        private int sockSourceCount;
        private int[] sockLiningSources;

        private static bool IsSockShell(MaterialInfo material) =>
            material.Name.EndsWith("_P1_body1_silkstock_ubertrans", StringComparison.OrdinalIgnoreCase);

        // This stocking has a continuous translucent foot, but its opaque skin stops
        // at the ankle. Extend the existing skin, leaving the shell and all passes intact.
        private void FitSockLining(int[] materials, int[][] groups, ref Vector3[] vertices,
            ref Vector3[] normals, ref Vector4[] tangents, ref Vector2[] uv, ref Vector2[] uv2,
            ref Color[] colors, ref BoneWeight[] weights)
        {
            int shell = -1, skin = -1;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = descriptions[materials[i]];
                if (IsSockShell(material))
                {
                    if (shell >= 0) return;
                    shell = i;
                }
                else if (material.Name.EndsWith("_body_skinuber", StringComparison.OrdinalIgnoreCase))
                {
                    if (skin >= 0) return;
                    skin = i;
                }
            }
            if (skin < 0 || shell < 0 || groups[shell].Length != 7514 * 3) return;

            // Measured layout: the ankle row is at 268 mm, with the adjacent
            // shell rows at 243 and 293 mm. Reject an already lined or changed rig.
            const float split = .280f, inset = .00094f;
            var skinRim = new HashSet<int>();
            foreach (int i in groups[skin])
            {
                if (vertices[i].y >= split) continue;
                if (Math.Abs(vertices[i].y - .268f) > .001f || colors[i].a != 0f) return;
                skinRim.Add(i);
            }
            if (skinRim.Count != 38) return;

            var sock = groups[shell];
            var foot = new List<int>(4696 * 3);
            var lower = new HashSet<int>();
            var upper = new HashSet<int>();
            for (int t = 0; t < sock.Length; t += 3)
            {
                int a = sock[t], b = sock[t + 1], c = sock[t + 2];
                bool below = vertices[a].y < split && vertices[b].y < split && vertices[c].y < split;
                var side = below ? lower : upper;
                side.Add(a); side.Add(b); side.Add(c);
                if (below) { foot.Add(a); foot.Add(b); foot.Add(c); }
            }
            if (foot.Count != 4696 * 3 || lower.Count != 2496) return;
            upper.IntersectWith(lower);
            if (upper.Count != 38) return;

            // Each ankle has 18 positions and 19 UV indices. Match both ends of the
            // UV seam separately and share the actual skin indices for animated poses.
            var p = vertices;
            var tex = uv;
            int CompareRim(int a, int b)
            {
                int side = (p[a].x > 0).CompareTo(p[b].x > 0);
                return side != 0 ? side : tex[a].x.CompareTo(tex[b].x);
            }
            var outer = new List<int>(upper);
            var inner = new List<int>(skinRim);
            outer.Sort(CompareRim);
            inner.Sort(CompareRim);
            var map = new Dictionary<int, int>(lower.Count);
            for (int j = 0; j < outer.Count; j++)
            {
                int a = outer[j], b = inner[j];
                if ((p[a].x > 0) != (j >= 19) || (p[b].x > 0) != (j >= 19) ||
                    (p[a] - normals[a].normalized * inset - p[b]).sqrMagnitude > .00015f * .00015f ||
                    Math.Abs(tex[b].y - .035f) > .0001f) return;
                map.Add(a, b);
            }

            int next = vertices.Length;
            foreach (int i in foot)
                if (!map.ContainsKey(i)) map.Add(i, next++);

            Array.Resize(ref vertices, next);
            Array.Resize(ref normals, next);
            Array.Resize(ref tangents, next);
            Array.Resize(ref uv, next);
            Array.Resize(ref uv2, next);
            Array.Resize(ref colors, next);
            Array.Resize(ref weights, next);
            sockSourceCount = p.Length;
            sockLiningSources = new int[next - p.Length];
            foreach (var pair in map)
            {
                int src = pair.Key, dst = pair.Value;
                if (dst < p.Length) continue;
                sockLiningSources[dst - p.Length] = src;
                vertices[dst] = p[src] - normals[src].normalized * inset;
                normals[dst] = normals[src];
                tangents[dst] = tangents[src];
                weights[dst] = weights[src];
                uv2[dst] = uv2[src];
                colors[dst] = colors[src];
                colors[dst].a = 0f; // covered skin, like the calf under this shell

                // Sample the skin's ankle strip, never the foot UVs of the stocking atlas.
                int start = p[src].x > 0 ? 19 : 0;
                float u = Mathf.InverseLerp(tex[outer[start]].x, tex[outer[start + 18]].x, tex[src].x);
                uv[dst] = Vector2.Lerp(tex[inner[start]], tex[inner[start + 18]], u);
            }
            int offset = groups[skin].Length;
            Array.Resize(ref groups[skin], offset + foot.Count);
            for (int i = 0; i < foot.Count; i++) groups[skin][offset + i] = map[foot[i]];
        }
    }
}
