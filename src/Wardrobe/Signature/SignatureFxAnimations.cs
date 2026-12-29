using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        private static void PlayAnimations(Transform parent, JArray animations)
        {
            if (animations == null || animations.Count == 0) return;
            SignatureFxAnimator player = null;
            foreach (var input in animations)
            {
                try
                {
                    var name = input["target"]?.Value<string>();
                    if (string.IsNullOrEmpty(name)) continue;
                    var target = parent.Find(name);
                    // A replaceable part may have been deliberately omitted by the selected finish.
                    if (!target) continue;
                    float duration = F(input,"duration");
                    if (!(duration > 0 && duration < 600)) continue;
                    if (!player) player = parent.gameObject.AddComponent<SignatureFxAnimator>();
                    if (input["frames"] is JArray frames && frames.Count > 1)
                        player.Animate(target,duration,frames.ToObject<float[][]>());
                    if (!(input["properties"] is JObject props) || !target.TryGetComponent<Renderer>(out var renderer)) continue;
                    string material = input["material"]?.Value<string>();
                    foreach (var layer in renderer.sharedMaterials)
                    {
                        if (!layer || (!string.IsNullOrEmpty(material) && layer.name != material)) continue;
                        foreach (var property in props.Properties())
                        {
                            if (!(property.Value is JArray keys) || keys.Count < 2) continue;
                            if (property.Name == "_MainColor" || property.Name == "_Dissolve")
                                player.Animate(layer,duration,property.Name,keys.ToObject<float[][]>());
                        }
                    }
                }
                catch (Exception ex) { Warn("Cosmetic animation skipped. " + ex.Message); }
            }
            if (player) player.Sample(0);
        }
    }

    // Imported tracks act on rigidly skinned submeshes or per-instance material
    // constants. Captured poses are relative to the same bind-space as MeshAsset.
    internal sealed class SignatureFxAnimator : MonoBehaviour
    {
        public SignatureFxAnimator(IntPtr ptr) : base(ptr) { }
        private sealed class Track
        {
            internal Transform node;
            internal Material material;
            internal int property;
            internal Vector4 baseValue;
            internal float duration;
            internal float[][] keys;
        }
        private readonly List<Track> tracks = new List<Track>();
        private static readonly int Tint = Shader.PropertyToID("_BaseColor");
        private static readonly int Dissolve = Shader.PropertyToID("_InsideBaseColor");
        private float start;
        private void OnEnable() { start = Time.unscaledTime; }

        private static bool Matches(float[][] values, int width)
        {
            if (values == null || values.Length < 2) return false;
            foreach (var row in values)
            {
                if (row == null || row.Length < width) return false;
                foreach (var v in row)
                    if (float.IsInfinity(v) || float.IsNaN(v)) return false;
            }
            return true;
        }

        internal void Animate(Transform target, float duration, float[][] frames)
        {
            if (Matches(frames,10)) tracks.Add(new Track { node=target, duration=duration, keys=frames });
        }

        internal void Animate(Material layer,float duration,string source,float[][] frames)
        {
            int id = source == "_MainColor" ? Tint : Dissolve;
            if (Matches(frames,id == Tint ? 4 : 1))
                tracks.Add(new Track { material=layer, property=id, baseValue=layer.GetVector(id), duration=duration, keys=frames });
        }

        private static Vector3 V3(float[] row,int at) => new Vector3(row[at],row[at+1],row[at+2]);
        private static Quaternion Q(float[] row) => new Quaternion(row[3],row[4],row[5],row[6]).normalized;
        private void LateUpdate() => Sample(Time.unscaledTime-start);

        internal void Sample(float elapsed)
        {
            foreach (var track in tracks)
            {
                float position = Mathf.Repeat(elapsed,track.duration)/track.duration*(track.keys.Length-1);
                int index = Mathf.Min((int)position, track.keys.Length-2);
                float u = position-index;
                var a = track.keys[index];
                var b = track.keys[index+1];
                if (track.node)
                {
                    track.node.localPosition = Vector3.LerpUnclamped(V3(a,0),V3(b,0),u);
                    track.node.localRotation = Quaternion.SlerpUnclamped(Q(a),Q(b),u);
                    track.node.localScale = Vector3.LerpUnclamped(V3(a,7),V3(b,7),u);
                }
                else if (track.material)
                {
                    var result = track.baseValue;
                    int width = track.property == Tint ? 4 : 1;
                    for (int j=0;j<width;j++)
                    {
                        float value = Mathf.LerpUnclamped(a[j],b[j],u);
                        // Animation curves store display-space colour. Capture 34355
                        // E1505: (2.419,1.708,3.094) -> (6.984,3.246,12.002).
                        result[j] = track.property == Tint && j < 3 ? Mathf.GammaToLinearSpace(value) : value;
                    }
                    track.material.SetVector(track.property,result);
                }
            }
        }
    }
}
