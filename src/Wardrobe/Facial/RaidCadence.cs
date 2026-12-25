using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // Opt-in by verified actor AND matching native head rig. Commander and enemy
        // rigs never read cadence data or acquire a per-frame doll player.
        static bool PreviewActor(string actor) => !string.IsNullOrEmpty(actor) &&
            RaidCadenceData.Has(actor);

        static bool PreviewRig(string actor, string model) => PreviewActor(actor) &&
            !string.IsNullOrEmpty(model) && RaidLocalCues.Read(model) != null;

        private static BinaryReader OpenPerformance(string raw, int magic)
        {
            if (raw == null) throw new InvalidDataException("Missing expression data");
            return OpenPerformance(Convert.FromBase64String(raw), magic);
        }

        private static BinaryReader OpenPerformance(byte[] raw, int magic)
        {
            if (raw == null) throw new InvalidDataException("Missing expression data");
            using (var input = new MemoryStream(raw, false))
            using (var def = new DeflateStream(input, CompressionMode.Decompress))
            {
                var data = new MemoryStream();
                def.CopyTo(data,8192);
                data.Position = 0;
                var r = new BinaryReader(data, Encoding.UTF8);
                if (r.ReadInt32() != magic) { r.Dispose(); throw new InvalidDataException("Expression data"); }
                return r;
            }
        }

        struct SpeechBeat
        {
            internal LineTone Tone;
            internal float Start, End, Accent;
            internal SpeechBeat(BinaryReader r)
            {
                Tone = (LineTone)r.ReadByte();
                Start = r.ReadUInt16() * .001f; End = r.ReadUInt16() * .001f; Accent = r.ReadUInt16() * .001f;
                if (Start >= End || Accent < Start || Accent > End || (byte)Tone > (byte)LineTone.Proud)
                    throw new InvalidDataException("Beat order");
            }
        }
        sealed class Cadence
        {
            internal readonly SpokenLine Base;
            internal readonly SpeechBeat[] Beats;
            internal readonly int AccentType;
            internal readonly int WarmCue;
            internal bool Flush => WarmCue==1 || WarmCue==2;
            internal readonly float Clarity;
            internal readonly byte[] Lip;
            Cadence(BinaryReader r, string speaker)
            {
                Base = new SpokenLine(r, speaker);
                int count = r.ReadByte();
                AccentType = r.ReadByte(); WarmCue = r.ReadByte();
                if (WarmCue > RaidRigProfile.MaxWarmCue) throw new InvalidDataException("Cheek cue");
                Clarity = r.ReadByte() / 255f;
                if (count < 1 || count > 3) throw new InvalidDataException("Beat count");
                Beats = new SpeechBeat[count];
                for (int i = 0; i < count; ++i)
                {
                    Beats[i] = new SpeechBeat(r);
                    if (Beats[i].End > Base.Duration + .001f || i > 0 && Beats[i-1].End != Beats[i].Start)
                        throw new InvalidDataException("Beat offset");
                }
                int frames = r.ReadUInt16();
                Lip = r.ReadBytes(2 * frames);
                if (Lip.Length != frames * 2 || frames < 1 || Math.Abs(frames / 25f - Base.Duration) > .042f)
                    throw new InvalidDataException("Lip timing");
            }
            static readonly Dictionary<string, Dictionary<string, Cadence>> bySpeaker =
                new Dictionary<string, Dictionary<string, Cadence>>(StringComparer.Ordinal);

            static Dictionary<string, Cadence> Read(string speaker)
            {
                using (var r = OpenPerformance(RaidCadenceData.Read(speaker), 0x33354E46))
                {
                    int n = r.ReadUInt16();
                    var result = new Dictionary<string, Cadence>(n, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < n; ++i)
                    {
                        int len = r.ReadUInt16();
                        if (len < 1 || len > 512) throw new InvalidDataException("Voice key");
                        var name = Encoding.UTF8.GetString(r.ReadBytes(len));
                        result.Add(name, new Cadence(r, speaker));
                    }
                    if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Extra voice records");
                    return result;
                }
            }
            internal static Cadence Find(string speaker, string key, float length)
            {
                if (!PreviewActor(speaker) || string.IsNullOrEmpty(key) || !(length > 0)) return null;
                if (!bySpeaker.TryGetValue(speaker, out var sheet))
                {
                    try { sheet = Read(speaker); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                        ex is ArgumentException || ex is FormatException)
                    {
                        Debug.LogWarning("Skipped cadence for " + speaker + " (" + ex.Message + ")");
                        sheet = null;
                    }
                    bySpeaker[speaker] = sheet;
                }
                if (sheet == null || !sheet.TryGetValue(key, out var x)) return null;
                return Math.Abs(length - x.Base.Duration) <= .025f ? x : null;
            }
        }

        sealed class LocalCues
        {
            internal sealed class Record
            {
                readonly byte[] face;
                readonly int channels;
                internal readonly float Duration;
                internal Record(BinaryReader r, int channels)
                {
                    this.channels = channels;
                    int frames = r.ReadUInt16();
                    if (frames < 2 || frames > 1801) throw new InvalidDataException("Facial detail length");
                    Duration = (frames - 1) / 60f;
                    face = r.ReadBytes(frames * channels);
                    if (face.Length != frames * channels) throw new EndOfStreamException();
                }
                internal void Sample(float seconds, float[] dst)
                {
                    int frames = face.Length / channels;
                    float f = Mathf.Clamp(seconds * 60f, 0, frames - 1);
                    int a = Mathf.Min((int)f, frames - 2);
                    for (int j = 0, at = a * channels; j < channels; j++, at++)
                        dst[j] = Mathf.LerpUnclamped(face[at], face[at + channels], f - a) * (100f / 255f);
                }
            }
            readonly Record[] cues = new Record[64];
            readonly string[] names;
            static readonly Dictionary<string,LocalCues> pages = new Dictionary<string,LocalCues>();
            LocalCues(string model)
            {
                using (var r = OpenPerformance(RaidLocalCues.Read(model), 0x3335434C))
                {
                    if (r.ReadString() != model) throw new InvalidDataException("Face owner");
                    names = new string[r.ReadByte()];
                    for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
                    int count = r.ReadByte();
                    while (count-- > 0)
                    {
                        int i = r.ReadByte();
                        if (i >= cues.Length || cues[i] != null) throw new InvalidDataException("Face slot");
                        cues[i] = new Record(r,names.Length);
                    }
                    if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Face trailer");
                }
            }
            internal Record this[int i] => (uint)i < 64 ? cues[i] : null;
            internal static LocalCues For(RaidNativeFace bank)
            {
                string model = bank.Model;
                if (!pages.TryGetValue(model,out var a))
                {
                    try { a = new LocalCues(model); }
                    catch (Exception e) when (e is IOException || e is ArgumentException ||
                        e is FormatException || e is InvalidDataException)
                    { Debug.LogWarning("Skipped facial detail for " + model + ": " + e.Message); a = null; }
                    pages[model] = a;
                }
                if (a == null || a.names.Length != bank.Names.Length) return null;
                for (int i=0;i<a.names.Length;++i) if (a.names[i] != bank.Names[i]) return null;
                return a;
            }
        }
    }
}
