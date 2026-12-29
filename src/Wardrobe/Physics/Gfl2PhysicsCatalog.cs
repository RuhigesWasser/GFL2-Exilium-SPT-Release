using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class Gfl2PhysicsCatalog
    {
        internal struct ColliderDef
        {
            public byte Shape;          // 0 = Sphere, 1 = Capsule, 2 = Box (OBB)
            public string BoneName;
            public Vector3 Center;      // Scaled to pack model units
            public float Radius;        // Scaled to pack model units
            public float Height;        // Scaled to pack model units (full capsule height)
            public byte Direction;      // 0 = X, 1 = Y, 2 = Z
            public Vector3 HalfExtents; // Scaled half-size for Shape == 2 (Box)
        }

        internal sealed class ModelPhysics
        {
            public string Model;
            public Dictionary<string, Vector3> LeafTips;
            public ColliderDef[] Colliders;
        }

#pragma warning disable 0649
        [Serializable]
        private sealed class RawDoc
        {
            public int version;
            public float unitScale;
            public RawModel[] models;
        }

        [Serializable]
        private sealed class RawModel
        {
            public string m;
            public RawCol[] cols;
            public RawTip[] tips;
        }

        [Serializable]
        private sealed class RawCol
        {
            public int t;
            public string b;
            public float[] c;
            public float r;
            public float h;
            public int d;
            public float[] s;
        }

        [Serializable]
        private sealed class RawTip
        {
            public string b;
            public float[] o;
        }
#pragma warning restore 0649

        private static Dictionary<string, ModelPhysics> byModel =
            new Dictionary<string, ModelPhysics>(StringComparer.OrdinalIgnoreCase);

        internal static void Load(string pluginDirectory)
        {
            var next = new Dictionary<string, ModelPhysics>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(pluginDirectory, "gfl2-physics.json");
                if (!File.Exists(path))
                {
                    byModel = next;
                    return;
                }

                var doc = JsonConvert.DeserializeObject<RawDoc>(File.ReadAllText(path));
                if (doc == null || doc.models == null)
                {
                    byModel = next;
                    return;
                }

                float scale = doc.unitScale > 0.1f ? doc.unitScale : 1.17396257f;
                for (int i = 0; i < doc.models.Length; i++)
                {
                    var rm = doc.models[i];
                    if (rm == null || string.IsNullOrEmpty(rm.m)) continue;

                    var tips = new Dictionary<string, Vector3>(
                        rm.tips != null ? rm.tips.Length : 0,
                        StringComparer.Ordinal);
                    if (rm.tips != null)
                    {
                        for (int k = 0; k < rm.tips.Length; k++)
                        {
                            var rt = rm.tips[k];
                            if (rt == null || string.IsNullOrEmpty(rt.b) || rt.o == null || rt.o.Length < 3)
                                continue;
                            if (!tips.ContainsKey(rt.b))
                                tips.Add(rt.b, new Vector3(rt.o[0], rt.o[1], rt.o[2]) * scale);
                        }
                    }

                    var cols = new List<ColliderDef>(rm.cols != null ? rm.cols.Length : 0);
                    if (rm.cols != null)
                    {
                        for (int k = 0; k < rm.cols.Length; k++)
                        {
                            var rc = rm.cols[k];
                            if (rc == null || string.IsNullOrEmpty(rc.b)) continue;
                            string boneTrim = rc.b.Trim();
                            if (boneTrim.Length == 0) continue;
                            Vector3 center = (rc.c != null && rc.c.Length >= 3)
                                ? new Vector3(rc.c[0], rc.c[1], rc.c[2]) * scale
                                : Vector3.zero;
                            byte shape = (byte)Mathf.Clamp(rc.t, 0, 2);
                            if (shape == 2)
                            {
                                if (rc.s == null || rc.s.Length < 3) continue;
                                Vector3 half = new Vector3(
                                    Mathf.Abs(rc.s[0]),
                                    Mathf.Abs(rc.s[1]),
                                    Mathf.Abs(rc.s[2])) * (0.5f * scale);
                                if (half.sqrMagnitude < 1e-6f) continue;
                                cols.Add(new ColliderDef
                                {
                                    Shape = 2,
                                    BoneName = boneTrim,
                                    Center = center,
                                    HalfExtents = half
                                });
                            }
                            else
                            {
                                float rad = Mathf.Max(0f, rc.r) * scale;
                                if (rad <= 0.002f) continue;
                                cols.Add(new ColliderDef
                                {
                                    Shape = shape,
                                    BoneName = boneTrim,
                                    Center = center,
                                    Radius = rad,
                                    Height = Mathf.Max(0f, rc.h) * scale,
                                    Direction = (byte)Mathf.Clamp(rc.d, 0, 2)
                                });
                            }
                        }
                    }

                    next[rm.m] = new ModelPhysics
                    {
                        Model = rm.m,
                        LeafTips = tips,
                        Colliders = cols.ToArray()
                    };
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Could not load gfl2-physics.json: " + e.Message);
            }

            byModel = next;
        }

        internal static ModelPhysics Find(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return null;
            byModel.TryGetValue(modelName, out var found);
            return found;
        }
    }
}
