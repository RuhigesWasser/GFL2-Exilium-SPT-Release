using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // Tables contain no text, samples or playback instructions. The actual speaker
        // and the final relative path selected by the audio system are both required.
        readonly struct LinePart
        {
            internal readonly string Name;
            internal readonly LineTone Tone;
            internal readonly NativeFaceTake Take;
            internal readonly bool Eyes;
            internal readonly float Gain, X, Y, BrowL, BrowR, Left, Right, Wet;

            internal LinePart(BinaryReader r)
            {
                Name = LineTags[r.ReadByte()];
                Tone = (LineTone)r.ReadByte();
                Take = (NativeFaceTake)r.ReadByte();
                byte gain = r.ReadByte();
                Eyes = (gain & 128) != 0;
                Gain = (gain & 127) * .01f;
                X = r.ReadSByte() * .01f; Y = r.ReadSByte() * .01f;
                BrowL = r.ReadSByte() * .01f; BrowR = r.ReadSByte() * .01f;
                Left = r.ReadByte() * .01f; Right = r.ReadByte() * .01f; Wet = r.ReadByte() * .01f;
            }
            internal bool Bright => Tone == LineTone.Play || Tone == LineTone.Bright || Tone == LineTone.Shy ||
                Tone == LineTone.Proud || Tone == LineTone.Smile || Tone == LineTone.Relief;
            internal bool Urgent => Tone == LineTone.Alert || Tone == LineTone.Startle;
            internal bool Gesture => Left > .86f || Right > .86f;
        }

        sealed class SpokenLine
        {
            internal readonly string Actor;
            internal readonly float Duration, Start, Tail, Turn, FirstAccent, SecondAccent, EyeDelay, Pace;
            internal readonly LinePart First, Last;
            readonly byte flags;
            internal bool Selected => (flags & 1) != 0;
            internal bool Rescue => (flags & 2) != 0;
            internal bool Conflicting => (flags & 4) != 0;
            internal bool ShortRemark => (flags & 16) != 0;
            internal bool Alarm => (flags & 32) != 0;
            internal SpokenLine(BinaryReader r, string id)
            {
                Actor = id;
                Duration = r.ReadUInt16() * .001f;
                Start = r.ReadUInt16() * .001f;
                Tail = r.ReadUInt16() * .001f;
                Turn = r.ReadUInt16() * .001f;
                FirstAccent = r.ReadUInt16() * .001f;
                SecondAccent = r.ReadUInt16() * .001f;
                EyeDelay = r.ReadUInt16() * .001f;
                flags = r.ReadByte();
                Pace = r.ReadSByte() * .01f;
                First = new LinePart(r);
                if (Turn > 0f) Last = new LinePart(r);
            }
        }

        static class SpokenLines
        {
            // One decompression per speaker at first actual playback. No scene polling
            // or subtitle lookup and no allocations in the face update loop.
            static readonly Dictionary<string, Dictionary<string, SpokenLine>> pages =
                new Dictionary<string, Dictionary<string, SpokenLine>>(StringComparer.Ordinal);

            static Dictionary<string, SpokenLine> Read(string actor)
            {
                string page = LineSheet(actor);
                if (string.IsNullOrEmpty(page)) return null;
                using (var bits = new MemoryStream(Convert.FromBase64String(page), false))
                using (var inflater = new DeflateStream(bits, CompressionMode.Decompress))
                using (var decoded = new MemoryStream(40960))
                using (var r = new BinaryReader(decoded, Encoding.UTF8))
                {
                    // Inflate in blocks. Avoid a native zlib call for every small
                    // field on the first spoken line of an actor on the Unity thread.
                    inflater.CopyTo(decoded, 8192);
                    decoded.Position = 0;
                    if (r.ReadUInt32() != 0x3130564c) throw new InvalidDataException();
                    int count = r.ReadUInt16();
                    var lines = new Dictionary<string, SpokenLine>(count, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < count; ++i)
                    {
                        int n = r.ReadUInt16();
                        if (n == 0 || n > 512) throw new InvalidDataException();
                        string path = Encoding.UTF8.GetString(r.ReadBytes(n));
                        lines.Add(path, new SpokenLine(r, actor));
                    }
                    return lines;
                }
            }

            internal static SpokenLine Find(string actor, string path, float seconds)
            {
                if (string.IsNullOrEmpty(actor) || string.IsNullOrEmpty(path) || !(seconds > 0f)) return null;
                if (!pages.TryGetValue(actor, out var lines))
                {
                    try { lines = Read(actor); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                         ex is FormatException || ex is ArgumentException || ex is IndexOutOfRangeException)
                    { lines = null; }
                    pages[actor] = lines;
                }
                if (lines == null || !lines.TryGetValue(path, out var take)) return null;
                // A future replacement under an old filename with a substantially different
                // duration must not replay an old wink or punchline at the wrong time.
                return Math.Abs(seconds - take.Duration) <= Math.Max(.060f, take.Duration * .015f) ? take : null;
            }
        }
    }
}
