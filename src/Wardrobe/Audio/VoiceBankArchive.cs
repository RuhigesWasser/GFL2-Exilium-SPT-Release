using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using NativeSamples = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Indexed dual-codec voice & footstep archive reader (`Audio/Banks/vbank-index.bin` + `*.vbank`):
    /// - `Codec 0` (`IMA-ADPCM 4-bit`): <0.05ms instant decode for footsteps & legacy clips.
    /// - `Codec 1` (`Opus 48kHz VBR` via EFT's native `Plugins/x86_64/opus.dll`): transparent studio-grade
    ///   voice compression encoded directly from lossless 48kHz PCM WAV masters, decoded synchronously in memory.
    /// </summary>
    internal sealed class VoiceBankArchive : IDisposable
    {
        private const string IndexMagicV1 = "GFLVBI01";
        private const string IndexMagicV2 = "GFLVBI02";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpFileName);

        [DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr opus_decoder_create(int Fs, int channels, out int error);

        [DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
        private static extern int opus_decoder_init(IntPtr st, int Fs, int channels);

        [DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
        private static extern void opus_decoder_destroy(IntPtr st);

        [DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
        private static extern int opus_decode_float(IntPtr st, byte[] data, int len, float[] pcm, int frame_size, int decode_fec);

        private sealed class PooledOpusDecoder
        {
            public IntPtr Handle;
            public int Rate;
            public int Channels;
            public float[] PktPcm;
            public byte[] PktBuf;
        }

        private static bool opusLoaded;
        private static string cachedDataPath;
        private static readonly object opusLock = new object();
        private static readonly object opusPoolLock = new object();
        private static readonly List<PooledOpusDecoder> opusPool = new List<PooledOpusDecoder>(4);

        private static PooledOpusDecoder RentOpusDecoder(int decodeRate, int channels)
        {
            PooledOpusDecoder slot = null;
            lock (opusPoolLock)
            {
                for (int i = opusPool.Count - 1; i >= 0; i--)
                {
                    var cand = opusPool[i];
                    if (cand.Rate == decodeRate && cand.Channels == channels)
                    {
                        slot = cand;
                        opusPool.RemoveAt(i);
                        break;
                    }
                }
            }
            if (slot != null)
            {
                if (opus_decoder_init(slot.Handle, decodeRate, channels) == 0)
                    return slot;
                try { opus_decoder_destroy(slot.Handle); } catch { }
            }
            IntPtr dec = opus_decoder_create(decodeRate, channels, out int err);
            if (dec == IntPtr.Zero || err != 0)
                return null;
            int maxFrameSize = (decodeRate / 50) * 6;
            return new PooledOpusDecoder
            {
                Handle = dec,
                Rate = decodeRate,
                Channels = channels,
                PktPcm = new float[maxFrameSize * channels],
                PktBuf = new byte[4096]
            };
        }

        private static void ReturnOpusDecoder(PooledOpusDecoder slot)
        {
            if (slot == null || slot.Handle == IntPtr.Zero) return;
            bool kept = false;
            lock (opusPoolLock)
            {
                if (opusPool.Count < 4)
                {
                    opusPool.Add(slot);
                    kept = true;
                }
            }
            if (!kept)
            {
                try { opus_decoder_destroy(slot.Handle); } catch { }
                slot.Handle = IntPtr.Zero;
            }
        }

        private static void EnsureOpusLoaded()
        {
            if (opusLoaded) return;
            lock (opusLock)
            {
                if (opusLoaded) return;
                try
                {
                    string dataPath = cachedDataPath;
                    if (!string.IsNullOrEmpty(dataPath))
                    {
                        string pluginDll = Path.Combine(dataPath, "Plugins", "x86_64", "opus.dll");
                        if (File.Exists(pluginDll))
                            LoadLibraryW(pluginDll);
                    }
                }
                catch { }
                opusLoaded = true;
            }
        }

        private struct Entry
        {
            public ushort BankId;
            public long Offset;
            public int ByteLength;
            public int SampleFrames;
            public int SampleRate;
            public byte Channels;
            public byte Codec; // 0 = IMA-ADPCM, 1 = Opus 48kHz framed packets
        }

        private static readonly int[] ImaStepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
            19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
            50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
            337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
            876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
            2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
            5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        private static readonly int[] ImaIndexTable =
        {
            -1, -1, -1, -1, 2, 4, 6, 8,
            -1, -1, -1, -1, 2, 4, 6, 8
        };

        private struct WarmSamples
        {
            public float[] Samples;
            public int SampleFrames;
            public int Channels;
            public int SampleRate;
            public int Bytes;
        }

        private readonly string banksDir;
        private readonly string[] bankFiles;
        private readonly FileStream[] streams;
        private readonly Dictionary<string, Entry> entries;
        private readonly object ioLock = new object();
        private readonly object warmLock = new object();
        private readonly Dictionary<string, WarmSamples> warmCache = new Dictionary<string, WarmSamples>(64, StringComparer.OrdinalIgnoreCase);
        private long warmBytes;
        private int warmEpoch;
        // Only keys from the current bounded squad list, never arbitrary playback history.
        private HashSet<string> warmPending;
        private volatile bool disposed;

        private VoiceBankArchive(string dir, string[] files, Dictionary<string, Entry> map)
        {
            banksDir = dir;
            bankFiles = files;
            streams = new FileStream[files.Length];
            entries = map;
            try { if (string.IsNullOrEmpty(cachedDataPath)) cachedDataPath = Application.dataPath; } catch { }
        }

        internal static VoiceBankArchive TryOpen(string audioRoot)
        {
            try
            {
                string banksDir = Path.Combine(audioRoot, "Banks");
                string idxPath = Path.Combine(banksDir, "vbank-index.bin");
                if (!File.Exists(idxPath))
                    return null;

                using (var fs = File.OpenRead(idxPath))
                using (var r = new BinaryReader(fs))
                {
                    string magic = Encoding.ASCII.GetString(r.ReadBytes(8));
                    bool isV2 = magic == IndexMagicV2;
                    if (!isV2 && magic != IndexMagicV1)
                        return null;

                    int bankCount = r.ReadInt32();
                    if (bankCount <= 0 || bankCount > 4096)
                        return null;

                    var files = new string[bankCount];
                    for (int i = 0; i < bankCount; i++)
                    {
                        int n = r.ReadUInt16();
                        files[i] = Encoding.UTF8.GetString(r.ReadBytes(n));
                    }

                    int entryCount = r.ReadInt32();
                    if (entryCount <= 0 || entryCount > 200000)
                        return null;

                    var map = new Dictionary<string, Entry>(entryCount, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < entryCount; i++)
                    {
                        int kLen = r.ReadUInt16();
                        string relKey = NormalizeKey(Encoding.UTF8.GetString(r.ReadBytes(kLen)));
                        map[relKey] = new Entry
                        {
                            BankId = r.ReadUInt16(),
                            Offset = r.ReadInt64(),
                            ByteLength = r.ReadInt32(),
                            SampleFrames = r.ReadInt32(),
                            SampleRate = r.ReadInt32(),
                            Channels = r.ReadByte(),
                            Codec = isV2 ? r.ReadByte() : (byte)0
                        };
                    }

                    Rendering.Plugin.Log?.LogInfo($"[GFL2-Audio] Mounted {bankCount} indexed .vbank containers ({entryCount} voice/foley clips, format={magic}).");
                    return new VoiceBankArchive(banksDir, files, map);
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Audio] VoiceBankArchive open skipped: " + e.Message);
                return null;
            }
        }

        internal static string NormalizeKey(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return "";
            return rel.Replace('\\', '/').TrimStart('/');
        }

        internal bool Contains(string relativePath)
        {
            return entries.ContainsKey(NormalizeKey(relativePath));
        }

        internal void ClearWarmCache()
        {
            lock (warmLock)
            {
                warmEpoch++;
                warmPending = null;
                warmCache.Clear();
                warmBytes = 0;
            }
        }

        internal void PrewarmAsync(List<string> relativePaths, long maxBytes)
        {
            if (disposed || relativePaths == null || relativePaths.Count == 0 || maxBytes <= 0) return;
            var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in relativePaths) pending.Add(NormalizeKey(path));
            int myEpoch;
            lock (warmLock)
            {
                if (disposed) return;
                myEpoch = ++warmEpoch;
                warmPending = pending;
                warmCache.Clear();
                warmBytes = 0;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { DecodeBatch(); }
                finally
                {
                    lock (warmLock)
                    {
                        if (warmEpoch == myEpoch) warmPending = null;
                    }
                }
            });

            void DecodeBatch()
            {
                for (int i = 0; i < relativePaths.Count; i++)
                {
                    if (disposed) return;
                    lock (warmLock)
                    {
                        if (warmEpoch != myEpoch || warmBytes >= maxBytes) return;
                    }
                    string key = NormalizeKey(relativePaths[i]);
                    if (string.IsNullOrEmpty(key) || !entries.TryGetValue(key, out var meta)) continue;
                    long estBytes = (long)meta.SampleFrames * meta.Channels * 4L;
                    if (estBytes <= 0 || estBytes > maxBytes) continue;
                    lock (warmLock)
                    {
                        if (warmEpoch != myEpoch || warmBytes >= maxBytes) return;
                        if (!pending.Contains(key) || warmBytes + estBytes > maxBytes) continue;
                    }
                    try
                    {
                        if (!TryDecodeSamplesRaw(key, out var samples, out int frames, out int ch, out int rate,
                            out var envelope, out var spectrum, myEpoch) || samples == null)
                            continue;
                        int bytes = samples.Length * 4;
                        lock (warmLock)
                        {
                            if (disposed || warmEpoch != myEpoch) return;
                            if (warmBytes + bytes > maxBytes || !pending.Remove(key)) continue;
                            // Only the accepted batch may publish. Analysis ran outside the lock.
                            if (envelope != null) FacialLipSyncEnvelope.PublishPrepared(key, envelope, spectrum);
                            warmCache[key] = new WarmSamples { Samples = samples, SampleFrames = frames, Channels = ch, SampleRate = rate, Bytes = bytes };
                            warmBytes += bytes;
                        }
                    }
                    catch { }
                }
            }
        }

        internal bool TryDecodeSamples(string relativePath, out float[] samples, out int sampleFrames, out int channels, out int sampleRate)
            => TryDecodeSamplesCore(NormalizeKey(relativePath), out samples, out sampleFrames, out channels, out sampleRate, out _, false, out _);

        private bool TryDecodeSamplesCore(string key, out float[] samples, out int sampleFrames, out int channels, out int sampleRate,
            out int? pendingEpoch, bool directClip, out NativeSamples upload)
        {
            upload = null;
            pendingEpoch = null;
            samples = null;
            sampleFrames = 0;
            channels = 0;
            sampleRate = 0;
            if (disposed) return false;
            lock (warmLock)
            {
                if (warmCache.TryGetValue(key, out var hit))
                {
                    warmCache.Remove(key);
                    warmBytes = Math.Max(0L, warmBytes - hit.Bytes);
                    samples = hit.Samples;
                    sampleFrames = hit.SampleFrames;
                    channels = hit.Channels;
                    sampleRate = hit.SampleRate;
                    return true;
                }
                if (warmPending != null && warmPending.Contains(key)) pendingEpoch = warmEpoch;
            }
            return TryDecodeSamplesRawTarget(key, out samples, out sampleFrames, out channels, out sampleRate, out _, out _, directClip, out upload);
        }

        private bool StillPending(string key, int epoch)
        {
            lock (warmLock)
                return !disposed && epoch == warmEpoch && warmPending != null && warmPending.Contains(key);
        }

        private bool TryDecodeSamplesRaw(string key, out float[] samples, out int sampleFrames, out int channels, out int sampleRate,
            out byte[] envelope, out byte[] spectrum, int? requestedEpoch = null)
            => TryDecodeSamplesRawTarget(key, out samples, out sampleFrames, out channels, out sampleRate,
                out envelope, out spectrum, false, out _, requestedEpoch);

        // Background prefetch and DSP readers retain their own exact managed arrays.
        private bool TryDecodeSamplesRawTarget(string key, out float[] samples, out int sampleFrames, out int channels, out int sampleRate,
            out byte[] envelope, out byte[] spectrum, bool directClip, out NativeSamples upload, int? requestedEpoch = null)
        {
            upload = null;
            envelope = spectrum = null;
            samples = null;
            sampleFrames = 0;
            channels = 0;
            sampleRate = 0;
            if (disposed || !entries.TryGetValue(key, out var e))
                return false;
            if (e.BankId >= bankFiles.Length || e.ByteLength < 4 || e.SampleFrames <= 0 || e.Channels < 1 || e.Channels > 2)
                return false;

            byte[] raw;
            lock (ioLock)
            {
                if (disposed) return false;
                var stream = streams[e.BankId];
                if (stream == null)
                {
                    string path = Path.Combine(banksDir, bankFiles[e.BankId]);
                    if (!File.Exists(path)) return false;
                    stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
                    streams[e.BankId] = stream;
                }
                raw = new byte[e.ByteLength];
                stream.Position = e.Offset;
                int read = 0;
                while (read < e.ByteLength)
                {
                    int n = stream.Read(raw, read, e.ByteLength - read);
                    if (n <= 0) throw new EndOfStreamException("Incomplete vbank entry " + key);
                    read += n;
                }
            }

            // An in-flight read can finish after cancellation or a foreground commit.
            if (requestedEpoch.HasValue && !StillPending(key, requestedEpoch.Value)) return false;
            if (e.Codec == 2)
                raw = DecompressDeflateRaw(raw);

            samples = e.Codec == 1
                ? DecodeOpusFramed(raw, e.SampleFrames, e.Channels, e.SampleRate, directClip, out upload)
                : DecodeImaAdpcm(raw, e.SampleFrames, e.Channels);
            if (samples == null && ReferenceEquals(upload, null))
                return false;

            sampleFrames = e.SampleFrames;
            channels = e.Channels;
            sampleRate = e.SampleRate;
            if (!key.StartsWith("shoes/", StringComparison.OrdinalIgnoreCase))
            {
                // A cancelled decode should not start a new analysis in the shared facial cache.
                if (requestedEpoch.HasValue && !StillPending(key, requestedEpoch.Value)) return false;
                if (requestedEpoch.HasValue)
                    envelope = FacialLipSyncEnvelope.Prepare(key, samples, sampleFrames, channels, sampleRate, out spectrum);
                else
                if (!ReferenceEquals(upload, null))
                    FacialLipSyncEnvelope.ComputeAndCacheClip(key, upload.AsSpan(), sampleFrames, channels, sampleRate);
                else
                    FacialLipSyncEnvelope.ComputeAndCache(key, samples, sampleFrames, channels, sampleRate);
            }
            return true;
        }

        internal bool TryLoadClip(string relativePath, out AudioClip clip)
        {
            clip = null;
            string key = NormalizeKey(relativePath);
            NativeSamples upload = null;
            int? pendingEpoch;
            bool loaded;
            try
            {
                if (!TryDecodeSamplesCore(key, out var samples, out int sampleFrames, out int channels, out int sampleRate,
                    out pendingEpoch, true, out upload))
                    return false;

                clip = AudioClip.Create("GF2 " + key, sampleFrames, channels, sampleRate, false);
                clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
                loaded = ReferenceEquals(upload, null) ? clip.SetData(samples, 0) : clip.SetData(upload, 0);
            }
            finally
            {
                // An unmanaged span alone does not root its IL2CPP owner. This
                // extends through decode, facial analysis, upload and exceptions.
                GC.KeepAlive(upload);
            }
            if (!loaded)
            {
                UnityEngine.Object.Destroy(clip);
                clip = null;
                return false;
            }
            // Only a successful clip supersedes a prefetch. Raw DSP callers mutate their PCM.
            if (pendingEpoch.HasValue)
            {
                lock (warmLock)
                {
                    if (warmEpoch == pendingEpoch.Value)
                    {
                        warmPending?.Remove(key);
                        // The worker may have published while SetData was in progress.
                        if (warmCache.TryGetValue(key, out var late))
                        {
                            warmCache.Remove(key);
                            warmBytes -= late.Bytes;
                        }
                    }
                }
            }
            return true;
        }

        private static byte[] DecompressDeflateRaw(byte[] comp)
        {
            using (var inMs = new MemoryStream(comp, 0, comp.Length, writable: false))
            using (var def = new DeflateStream(inMs, CompressionMode.Decompress))
            using (var outMs = new MemoryStream(comp.Length * 2))
            {
                byte[] buf = new byte[8192];
                int n;
                while ((n = def.Read(buf, 0, buf.Length)) > 0)
                    outMs.Write(buf, 0, n);
                return outMs.ToArray();
            }
        }

        private static float[] DecodeOpusFramed(byte[] raw, int targetFrames, int channels, int sampleRate,
            bool directClip, out NativeSamples upload)
        {
            upload = null;
            if (raw.Length < 4) return null;
            EnsureOpusLoaded();

            int preSkipFrames = raw[0] | (raw[1] << 8);
            int decodeRate = (sampleRate == 8000 || sampleRate == 12000 || sampleRate == 16000 || sampleRate == 24000 || sampleRate == 48000)
                ? sampleRate
                : 48000;
            // P2-3: Reuse pooled native OpusDecoder* + scratch PCM/packet buffers (eliminates malloc/free & 28KB GC per voice line!)
            var slot = RentOpusDecoder(decodeRate, channels);
            if (slot == null)
                return null;

            try
            {
                IntPtr dec = slot.Handle;
                int totalNeededSamples = targetFrames * channels;
                // Decode to the exact array SetData would normally create by
                // implicit conversion. Keep the old path for unexpected sizes.
                if (directClip && totalNeededSamples > 0 && totalNeededSamples <= 1024 * 1024)
                    upload = new NativeSamples(totalNeededSamples);
                float[] output = ReferenceEquals(upload, null) ? new float[totalNeededSamples] : null;
                Span<float> destination = ReferenceEquals(upload, null) ? default : upload.AsSpan();
                int maxFrameSize = (decodeRate / 50) * 6; // up to 120ms Opus packet
                float[] pktPcm = slot.PktPcm;
                byte[] pktBuf = slot.PktBuf;

                int pos = 2;
                int skipRemainingSamples = preSkipFrames * channels;
                int outPos = 0;

                while (pos + 2 <= raw.Length && outPos < totalNeededSamples)
                {
                    int pktLen = raw[pos] | (raw[pos + 1] << 8);
                    pos += 2;
                    if (pktLen <= 0 || pos + pktLen > raw.Length)
                        break;
                    if (pktLen > pktBuf.Length)
                    {
                        pktBuf = new byte[pktLen];
                        slot.PktBuf = pktBuf;
                    }
                    Buffer.BlockCopy(raw, pos, pktBuf, 0, pktLen);
                    pos += pktLen;

                    int decodedFrames = opus_decode_float(dec, pktBuf, pktLen, pktPcm, maxFrameSize, 0);
                    if (decodedFrames <= 0)
                        break;

                    int decodedSamples = decodedFrames * channels;
                    int srcOffset = 0;
                    if (skipRemainingSamples > 0)
                    {
                        int skipNow = Math.Min(skipRemainingSamples, decodedSamples);
                        srcOffset += skipNow;
                        skipRemainingSamples -= skipNow;
                    }
                    int avail = decodedSamples - srcOffset;
                    if (avail > 0)
                    {
                        int copyNow = Math.Min(avail, totalNeededSamples - outPos);
                        if (!ReferenceEquals(upload, null))
                            pktPcm.AsSpan(srcOffset, copyNow).CopyTo(destination.Slice(outPos, copyNow));
                        else
                            Array.Copy(pktPcm, srcOffset, output, outPos, copyNow);
                        outPos += copyNow;
                    }
                }
                // Match managed new float[] on incomplete or rejected packets.
                if (outPos < totalNeededSamples && !ReferenceEquals(upload, null))
                    destination.Slice(outPos).Clear();
                return output;
            }
            finally
            {
                ReturnOpusDecoder(slot);
            }
        }

        private static float[] DecodeImaAdpcm(byte[] raw, int frames, int channels)
        {
            var output = new float[frames * channels];
            if (channels == 1)
            {
                int pred = (short)(raw[0] | (raw[1] << 8));
                int stepIdx = Mathf.Clamp(raw[2], 0, 88);
                output[0] = pred / 32768f;
                int outIdx = 1;
                int bytePos = 4;
                while (outIdx < frames && bytePos < raw.Length)
                {
                    byte b = raw[bytePos++];
                    pred = StepNibble(b & 0x0F, pred, ref stepIdx);
                    output[outIdx++] = pred / 32768f;
                    if (outIdx < frames)
                    {
                        pred = StepNibble((b >> 4) & 0x0F, pred, ref stepIdx);
                        output[outIdx++] = pred / 32768f;
                    }
                }
            }
            else
            {
                int predL = (short)(raw[0] | (raw[1] << 8));
                int stepL = Mathf.Clamp(raw[2], 0, 88);
                int predR = (short)(raw[4] | (raw[5] << 8));
                int stepR = Mathf.Clamp(raw[6], 0, 88);
                output[0] = predL / 32768f;
                output[1] = predR / 32768f;
                int frame = 1;
                int bytePos = 8;
                while (frame < frames && bytePos < raw.Length)
                {
                    byte b = raw[bytePos++];
                    predL = StepNibble(b & 0x0F, predL, ref stepL);
                    predR = StepNibble((b >> 4) & 0x0F, predR, ref stepR);
                    output[frame * 2] = predL / 32768f;
                    output[frame * 2 + 1] = predR / 32768f;
                    frame++;
                }
            }
            return output;
        }

        private static int StepNibble(int nibble, int predictor, ref int stepIndex)
        {
            int step = ImaStepTable[stepIndex];
            int diff = step >> 3;
            if ((nibble & 1) != 0) diff += step >> 2;
            if ((nibble & 2) != 0) diff += step >> 1;
            if ((nibble & 4) != 0) diff += step;
            if ((nibble & 8) != 0) predictor -= diff;
            else predictor += diff;

            if (predictor > 32767) predictor = 32767;
            else if (predictor < -32768) predictor = -32768;

            stepIndex += ImaIndexTable[nibble];
            if (stepIndex < 0) stepIndex = 0;
            else if (stepIndex > 88) stepIndex = 88;
            return predictor;
        }

        public void Dispose()
        {
            disposed = true;
            ClearWarmCache();
            lock (ioLock)
            {
                for (int i = 0; i < streams.Length; i++)
                {
                    try { streams[i]?.Dispose(); } catch { }
                    streams[i] = null;
                }
            }
            lock (opusPoolLock)
            {
                for (int i = 0; i < opusPool.Count; i++)
                {
                    var slot = opusPool[i];
                    if (slot != null && slot.Handle != IntPtr.Zero)
                    {
                        try { opus_decoder_destroy(slot.Handle); } catch { }
                        slot.Handle = IntPtr.Zero;
                    }
                }
                opusPool.Clear();
            }
        }
    }
}
