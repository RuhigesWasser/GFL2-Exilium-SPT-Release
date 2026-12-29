using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    internal sealed partial class OriginalRig
    {
        // A separately animated prop may be visible while the primary weapon
        // anchor is intentionally parked. Both render in the same depth pass.
        internal SignatureHeldModel PerformanceLayer;
        internal float EntranceDuration => signatureMotion?.Duration ?? 0f;
    }

    internal static partial class SignatureVisual
    {
        private static BinaryReader SceneTexture(string directory, string id, bool mesh = false)
        {
            if (id == null || id.Length != 64 || !IsDigest(id))
                throw new InvalidDataException("Invalid presentation map");
            if (mesh) directory = Path.Combine(Path.GetDirectoryName(directory), "Meshes");
            return new BinaryReader(File.OpenRead(Path.Combine(directory, id + ".bin")));
        }

        internal static void BindExistingCue(string key, Transform anchor, SignatureVisualLease lease,
            List<ParticleSystem> timeline)
        {
            if (Path.GetFileName(key) != key) throw new InvalidDataException("Invalid cue name");
            var path = Path.Combine(Root, "events", key + ".json");
            var data = JsonConvert.DeserializeObject<Model>(File.ReadAllText(path));
            if (data?.name != key || data.effects == null || data.effects.Length == 0)
                throw new InvalidDataException("Missing prop cue");
            PlayEffects(anchor, data.effects, null, lease, timeline);
        }

        internal static void BindPerformanceEmitters(Transform anchor, string json, SignatureVisualLease lease,
            List<ParticleSystem> timeline)
        {
            var entries = JsonConvert.DeserializeObject<Effect[]>(json);
            if (entries == null || entries.Length > 64) throw new InvalidDataException("Invalid prop emitters");
            PlayEffects(anchor, entries, null, lease, timeline);
        }

        internal static Material ReadPerformanceSurface(string json, SignatureVisualLease lease)
        {
            var surface = JsonConvert.DeserializeObject<Surface>(json);
            if (surface == null || string.IsNullOrEmpty(surface.name) || surface.overlay || surface.maps == null)
                throw new InvalidDataException("Invalid performance surface");
            return MaterialAsset(surface, lease);
        }
    }

    internal sealed partial class AppearancePack
    {
        internal sealed partial class PerformanceProps
        {
            internal void OpenScene(string path, OriginalRig owner, int layer)
            {
                var instance = new PerformanceScene();
                try
                {
                    using (var input = new BinaryReader(CompressedStream.OpenRead(path)))
                        instance.Read(input, owner, Path.GetDirectoryName(path), layer, OriginalLayer(owner));
                    scene = instance;
                }
                catch (Exception e)
                {
                    instance.Dispose();
                    Rendering.Plugin.Log?.LogWarning("Performance scene skipped for " + owner.RefitModelName + ": " + e.Message);
                }
            }

            private static bool OriginalLayer(OriginalRig owner) => owner.HeldAppearance && SignatureHeldLayer.Supported;

            internal bool OwnsEntranceCue => scene?.Redirected == true;

            private sealed class PerformanceScene : IDisposable
            {
                private readonly List<Part> meshes = new List<Part>();
                private OriginalRig rig;
                private GameObject root;
                private SignatureHeldModel appearance;
                private Transform[] nodes;
                private float[][] tracks;
                internal bool Redirected { get; private set; }
                private int frames;
                private float seconds, lastSample = -1f;
                private readonly List<ParticleSystem> emitters = new List<ParticleSystem>();
                private static Vector3 V(float[] f, int i) => new Vector3(f[i], f[i+1], f[i+2]);
                private static Quaternion Q(float[] f, int i) => new Quaternion(f[i+3],f[i+4],f[i+5],f[i+6]).normalized;

                // Read only the selected prefab's geometry and keyed transforms.
                // No original MonoBehaviours, cameras, colliders or audio objects.
                internal void Read(BinaryReader f, OriginalRig owner, string path, int layer, bool held)
                {
                    string format = Encoding.ASCII.GetString(f.ReadBytes(8));
                    bool redirect = format == "GFCUE801";
                    if ((!redirect && format != "GFSCN802") || Name(f) != owner.RefitModelName)
                        throw new InvalidDataException("Wrong entrance scene");
                    rig = owner;
                    frames = Limit(f.ReadInt32(), 2, 3601);
                    seconds = f.ReadSingle();
                    if (!(seconds > 0f && Mathf.Abs(owner.EntranceDuration - seconds) < .001f))
                        throw new InvalidDataException("Entrance clock mismatch");
                    root = new GameObject("Refit entrance scene") { layer = layer };
                    // Give the lease an active lifetime before it inherits a hidden
                    // preview. Even a failed read then runs its destruction callback.
                    var lease = root.AddComponent<SignatureVisualLease>();
                    root.transform.SetParent(owner.Holder, false);
                    lease.Held = lease.LinearTarget = held;
                    if (redirect)
                    {
                        string socket = Name(f);
                        int joint = Array.FindIndex(owner.SourceBones, b => b.Name == socket);
                        float factor = f.ReadSingle();
                        if (joint < 0 || !(factor > 0f && factor < 10f)) throw new InvalidDataException("Invalid cue socket");
                        root.transform.SetParent(owner.Palette(new[]{joint})[0], false);
                        root.transform.localScale = Vector3.one * factor;
                        SignatureVisual.BindExistingCue(Name(f), root.transform, lease, emitters);
                        if (emitters.Count == 0) throw new InvalidDataException("Empty prop cue");
                        tracks = Array.Empty<float[]>();
                        Redirected = true;
                    }
                    else
                    {
                        lease.SceneTextures = Path.Combine(path, "Textures");
                        ReadContent(f, lease, layer);
                    }
                    if (f.BaseStream.Position != f.BaseStream.Length) throw new InvalidDataException("Bad entrance length");
                    if (held)
                    {
                        appearance = root.AddComponent<SignatureHeldModel>();
                        rig.PerformanceLayer = appearance;
                    }
                    root.SetActive(false);
                }

                private void ReadContent(BinaryReader f, SignatureVisualLease lease, int layer)
                {
                    int count = Limit(f.ReadUInt16(), 1, 1024);
                    nodes = new Transform[count];
                    tracks = new float[count][];
                    for (int i = 0; i < count; ++i)
                    {
                        int parent = Limit(f.ReadInt16(), -1, i - 1);
                        var node = nodes[i] = new GameObject("Prop joint " + i) { layer = layer }.transform;
                        node.SetParent(parent < 0 ? root.transform : nodes[parent], false);
                        var keys = Floats(f, f.ReadBoolean() ? frames * 10 : 10);
                        if (keys.Length == 10)
                        {
                            node.localPosition = V(keys, 0);
                            node.localRotation = Q(keys, 0);
                            node.localScale = V(keys, 7);
                        }
                        else tracks[i] = keys;
                    }
                    var lookup = new Dictionary<string,Material>(StringComparer.Ordinal);
                    int materials = Limit(f.ReadUInt16(), 1, 128);
                    for (int i = 0; i < materials; ++i)
                    {
                        int length = Limit(f.ReadInt32(), 1, 262144);
                        var m = SignatureVisual.ReadPerformanceSurface(Encoding.UTF8.GetString(f.ReadBytes(length)), lease);
                        lookup.Add(m.name, m);
                    }
                    int parts = Limit(f.ReadUInt16(), 1, 64);
                    for (int i = 0; i < parts; ++i)
                    {
                        var part = new Part();
                        meshes.Add(part);
                        string name = Name(f);
                        int joints = Limit(f.ReadUInt16(), 1, 255);
                        var bind = new Matrix4x4[joints];
                        var bones = new Transform[joints];
                        for (int j = 0; j < joints; ++j)
                        {
                            bones[j] = nodes[Limit(f.ReadUInt16(), 0, nodes.Length-1)];
                            var bp = Floats(f, 16);
                            for (int k = 0; k < 16; ++k) bind[j][k/4,k%4] = bp[k];
                        }
                        ReadGeometry(f, part, name, bind, bones, k => lookup[k], root.transform, layer);
                        part.Skin.enabled = true;
                    }
                    int groups = Limit(f.ReadUInt16(), 0, 64);
                    for (int i = 0; i < groups; i++)
                    {
                        int parent = Limit(f.ReadInt16(), -1, nodes.Length-1);
                        int size = Limit(f.ReadInt32(), 1, 2097152);
                        string json = Encoding.UTF8.GetString(f.ReadBytes(size));
                        SignatureVisual.BindPerformanceEmitters(parent < 0 ? root.transform : nodes[parent], json, lease, emitters);
                    }
                }

                internal void Sample(bool entrance, float phase)
                {
                    if (!root) return;
                    if (root.activeSelf != entrance) root.SetActive(entrance);
                    if (!entrance) { lastSample = -1f; return; }
                    phase = Mathf.Clamp01(phase);
                    float time = seconds * phase;
                    if (time == lastSample) return;
                    float at = phase * (frames - 1);
                    int left = Mathf.Min((int)at, frames - 2);
                    int a = left * 10, b = a + 10;
                    float u = at - left;
                    for (int i = 0; i < tracks.Length; ++i)
                    {
                        var f = tracks[i];
                        if (f == null) continue;
                        var node = nodes[i];
                        var x = V(f,a); var y = V(f,b);
                        var sa = V(f,a+7); var sb = V(f,b+7);
                        // The casing and its projectile vanish on a one-frame
                        // cut. Never interpolate them across the intervening space.
                        bool cut = (x-y).sqrMagnitude > 1f || (sa.sqrMagnitude < .001f) != (sb.sqrMagnitude < .001f);
                        float blend = cut ? (u < .5f ? 0f : 1f) : u;
                        node.localPosition = Vector3.LerpUnclamped(x,y,blend);
                        node.localRotation = Quaternion.SlerpUnclamped(Q(f,a),Q(f,b),blend);
                        node.localScale = Vector3.LerpUnclamped(sa,sb,blend);
                    }
                    // The native prop's own emitters share its playback clock,
                    // including manual replay, stall, and cancellation.
                    bool restart = lastSample < 0 || time < lastSample;
                    float delta = restart ? time : time - lastSample;
                    for (int i = 0; i < emitters.Count; ++i)
                        if (emitters[i]) emitters[i].Simulate(delta, false, restart, false);
                    lastSample = time;
                }

                public void Dispose()
                {
                    if (rig != null && ReferenceEquals(rig.PerformanceLayer, appearance)) rig.PerformanceLayer = null;
                    var retired = root;
                    root = null;
                    try { if (retired) retired.SetActive(false); }
                    catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("Performance scene disable: " + ex.Message); }
                    emitters.Clear();
                    ReleaseParts(meshes);
                    try { if (retired) Object.Destroy(retired); }
                    catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("Performance scene cleanup: " + ex.Message); }
                }
            }
        }
    }
}
