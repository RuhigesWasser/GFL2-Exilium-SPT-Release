using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Indexed by the original renderer's ordered shape names. Each take contains only
    // native skinned-mesh curves. No transform, camera, bone or material keys are loaded.
    internal enum NativeFaceTake
    {
        Rest, LongRest, Happy, Angry, Sad, Shy, Surprise, Confused, Observe, Relax,
        Brace, Exert, Recover, Success, Setback,
        Cry, Grievance, Fear, Startle, Resolve, Flinch, Relief, Rare, Count
    }

    internal sealed class RaidNativeFace
    {
        internal sealed class Clip
        {
            internal readonly float Seconds;
            readonly int frames;
            readonly int[] indices;
            readonly byte[][] values;
            internal Clip(BinaryReader input, int shapes)
            {
                Seconds = input.ReadSingle();
                frames = input.ReadUInt16();
                int count = input.ReadByte();
                if (!(Seconds > 0 && Seconds < 180) || count > shapes || frames < 2 || frames > 10801)
                    throw new InvalidDataException("Invalid native face clip.");
                values = new byte[count][];
                indices = new int[count];
                for (int i = 0; i < count; ++i)
                {
                    int tag = input.ReadByte(), idx = tag & 127;
                    if (idx >= shapes || (i != 0 && idx <= indices[i - 1]))
                        throw new InvalidDataException("Invalid face curve order.");
                    int length = tag >= 128 ? 1 : frames;
                    indices[i] = idx;
                    values[i] = input.ReadBytes(length);
                    if (values[i].Length != length) throw new EndOfStreamException();
                }
            }

            internal void Add(float phase, float weight, float[] dst)
            {
                if (weight <= .0001f) return;
                float f = Mathf.Clamp01(phase) * (frames - 1);
                int a = Math.Min(frames - 2, (int)f);
                float u = f - a;
                float scale = weight * (100f / 255f);
                for (int j = 0; j < indices.Length; ++j)
                {
                    var curve = values[j];
                    float v = curve.Length == 1 ? curve[0] : curve[a] + (curve[a + 1] - curve[a]) * u;
                    dst[indices[j]] += scale * v;
                }
            }
            internal float Channel(int index, float phase)
            {
                if (index < 0) return 0;
                for (int j = 0; j < indices.Length; j++)
                {
                    if (indices[j] != index) continue;
                    var q = values[j];
                    if (q.Length == 1) return q[0] * (100f / 255f);
                    float f = Mathf.Clamp01(phase) * (frames - 1);
                    int a = Math.Min(frames - 2, (int)f);
                    return (q[a] + (q[a + 1] - q[a]) * (f - a)) * (100f / 255f);
                }
                return 0;
            }
        }

        private static readonly Dictionary<string, RaidNativeFace> banks =
            new Dictionary<string, RaidNativeFace>(StringComparer.Ordinal);
        internal readonly string Model;
        internal readonly bool Blink;
        internal readonly float Period;
        internal readonly bool WideAnger;
        internal readonly float Aperture;
        internal readonly string[] Names;
        internal readonly Clip[] Clips = new Clip[(int)NativeFaceTake.Count * 3];

        static string ReadName(BinaryReader input)
        {
            int length = input.ReadByte();
            if (length < 1 || length > 200) throw new InvalidDataException("Invalid face key.");
            return Encoding.UTF8.GetString(input.ReadBytes(length));
        }

        RaidNativeFace(string key, string encoded)
        {
            using (var data = new MemoryStream(Convert.FromBase64String(encoded), false))
            using (var inflater = new DeflateStream(data, CompressionMode.Decompress))
            using (var input = new BinaryReader(inflater, Encoding.UTF8))
            {
                if (input.ReadUInt32() != 0x34304652u || (Model = ReadName(input)) != key)
                    throw new InvalidDataException("Native face model mismatch.");
                int count = input.ReadByte();
                Blink = input.ReadBoolean();
                Period = input.ReadSingle();
                WideAnger = input.ReadBoolean();
                Aperture = input.ReadSingle();
                if (count < 1 || count > 127 || (Blink && !(Period > 0)))
                    throw new InvalidDataException("Invalid face schema.");
                Names = new string[count];
                for (int i = 0; i < count; i++) Names[i] = ReadName(input);
                int clips = input.ReadByte();
                for (int j = 0; j < clips; j++)
                {
                    int id = input.ReadByte();
                    if (id >= Clips.Length || Clips[id] != null)
                        throw new InvalidDataException("Invalid native take index.");
                    Clips[id] = new Clip(input, count);
                }
                if (inflater.ReadByte() != -1) throw new InvalidDataException("Extra data in face bank.");
            }
        }

        internal static RaidNativeFace For(string key, string[] names)
        {
            if (String.IsNullOrEmpty(key) || names == null) return null;
            if (!banks.TryGetValue(key, out var data))
            {
                string raw = RaidFaceData.For(key);
                if (raw != null)
                {
                    try { data = new RaidNativeFace(key, raw); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException)
                    {
                        Rendering.Plugin.Log?.LogWarning("Skipped invalid face bank for " + key + ": " + ex.Message);
                    }
                }
                banks[key] = data;
            }
            if (data == null || data.Names.Length != names.Length) return null;
            for (int i = 0; i < names.Length; ++i)
                if (!String.Equals(data.Names[i], names[i], StringComparison.Ordinal)) return null;
            return data;
        }

        internal Clip Take(NativeFaceTake kind, int stage = 1) => Clips[(int)kind * 3 + stage];
        internal bool Has(NativeFaceTake kind) => Take(kind) != null;
    }
}
