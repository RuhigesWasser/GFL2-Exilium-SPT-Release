using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Reads deduplicated Deflate-compressed per-skin geometry archives (`skin.meshpack`):
    /// - `DSTMPK02`: 100% bit-exact FP32 vertices (used for Male Commander & legacy packs).
    /// - `DSTMPK03`: 100% bit-exact FP32 Position + BoneIndices with columnar FP16/UInt16 attributes,
    ///   reconstructing standard `DSTPMC04`/`DSTPMC05` streams in memory for zero-regression compatibility
    ///   with facial blendshapes (`face-motion.bin`) and gear fitting (`gear-fit.bin`).
    /// </summary>
    internal sealed class SkinMeshPack
    {
        public const string FileName = "skin.meshpack";
        private const string MagicV2 = "DSTMPK02";
        private const string MagicV3 = "DSTMPK03";

        internal static readonly float[] HalfToFloatTable = BuildHalfToFloatTable();

        private static float[] BuildHalfToFloatTable()
        {
            var tbl = new float[65536];
            byte[] tmp = new byte[4];
            for (int h = 0; h < 65536; h++)
            {
                uint sign = (uint)(h & 0x8000) << 16;
                int exp = (h >> 10) & 0x1F;
                uint mant = (uint)(h & 0x03FF);
                uint fBits;
                if (exp == 0)
                {
                    if (mant == 0)
                    {
                        fBits = sign;
                    }
                    else
                    {
                        exp = 1;
                        while ((mant & 0x0400u) == 0)
                        {
                            mant <<= 1;
                            exp--;
                        }
                        mant &= 0x03FFu;
                        fBits = sign | ((uint)(exp + (127 - 15)) << 23) | (mant << 13);
                    }
                }
                else if (exp == 31)
                {
                    fBits = sign; // Clamp Inf/NaN safely to signed zero
                }
                else
                {
                    fBits = sign | ((uint)(exp + (127 - 15)) << 23) | (mant << 13);
                }
                tmp[0] = (byte)fBits;
                tmp[1] = (byte)(fBits >> 8);
                tmp[2] = (byte)(fBits >> 16);
                tmp[3] = (byte)(fBits >> 24);
                tbl[h] = BitConverter.ToSingle(tmp, 0);
            }
            return tbl;
        }

        private sealed class SlotPool
        {
            public int Stride;
            public byte[] UniqueVertices;
            public byte[][] SubmeshBlobs;
        }

        private sealed class VariantSlotSlice
        {
            public byte[] PaletteBytes;
            public int PaletteCount;
            public int TotalVerts;
            public int[] RunStarts;
            public int[] RunLengths;
            public int[] SubmeshIds;
        }

        private sealed class VariantRecord
        {
            public int HeaderId;
            public int FormatGroup; // 0 = 92-byte stride (DSTPMC04), 1 = 96-byte stride (DSTPMC05)
            public readonly VariantSlotSlice[] Slots = new VariantSlotSlice[4];
        }

        private sealed class CacheEntry
        {
            public SkinMeshPack Pack;
            public long LastWriteTicks;
            public long FileLength;
            public long ApproxBytes;
        }

        private const int MaxCachedPacks = 8;
        internal static long MaxCachedBytes = 160L * 1024L * 1024L;
        private const int MaxConcurrentPrefetches = 2;

        private static readonly object cacheLock = new object();
        private static readonly Dictionary<string, HashSet<string>> manifestIndexCache =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CacheEntry> loadedPackCache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Task<CacheEntry>> inFlightLoads =
            new Dictionary<string, Task<CacheEntry>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> pendingPrefetchQueue = new Queue<string>(16);
        private static readonly HashSet<string> pendingPrefetchSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> lruOrder = new List<string>(MaxCachedPacks);
        private static long totalCachedBytes;
        private static int cacheEpoch;
        // Retired workers still occupy their slots, but a request with the same path
        // in a new raid must not be mistaken for an already scheduled request.
        private static int retiredLoads;

        private byte[][] headerPool;
        private readonly SlotPool[,] slotPools = new SlotPool[2, 4];
        private readonly Dictionary<string, VariantRecord> variants =
            new Dictionary<string, VariantRecord>(StringComparer.OrdinalIgnoreCase);
        private long approxBytes;

        internal static string NormalizeVariantKey(string relMesh)
        {
            if (string.IsNullOrEmpty(relMesh)) return "";
            return relMesh.Replace('\\', '/').TrimStart('/');
        }

        internal static bool HasVariant(string skinFolderPath, string variantMeshRel)
        {
            if (string.IsNullOrEmpty(skinFolderPath) || string.IsNullOrEmpty(variantMeshRel))
                return false;

            string packPath = Path.Combine(skinFolderPath, FileName);
            if (!File.Exists(packPath))
                return false;

            HashSet<string> names;
            lock (cacheLock)
            {
                manifestIndexCache.TryGetValue(packPath, out names);
            }
            if (names == null)
            {
                names = ReadVariantNamesHeaderOnly(packPath);
                lock (cacheLock)
                {
                    manifestIndexCache[packPath] = names;
                }
            }

            string key = NormalizeVariantKey(variantMeshRel);
            if (names.Contains(key)) return true;
            string leaf = Path.GetFileName(key);
            return !string.IsNullOrEmpty(leaf) && names.Contains(leaf);
        }

        private static HashSet<string> ReadVariantNamesHeaderOnly(string packPath)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var fs = File.OpenRead(packPath))
                using (var br = new BinaryReader(fs))
                {
                    if (fs.Length < 16) return set;
                    string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                    if (magic != MagicV2 && magic != MagicV3) return set;
                    int vCount = br.ReadInt32();
                    if (vCount <= 0 || vCount > 512) return set;
                    for (int i = 0; i < vCount; i++)
                    {
                        int n = br.ReadUInt16();
                        string rel = Encoding.UTF8.GetString(br.ReadBytes(n));
                        set.Add(NormalizeVariantKey(rel));
                        string leaf = Path.GetFileName(rel);
                        if (!string.IsNullOrEmpty(leaf)) set.Add(leaf);
                    }
                }
            }
            catch { }
            return set;
        }

        internal static Stream TryOpenVariantStream(string skinFolderPath, string meshPath)
        {
            if (File.Exists(meshPath))
                return CompressedStream.OpenRead(meshPath);

            string packPath = Path.Combine(skinFolderPath, FileName);
            if (!File.Exists(packPath))
                return null;

            string rel = meshPath;
            string prefix = Path.GetFullPath(skinFolderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullMesh = Path.GetFullPath(meshPath);
            if (fullMesh.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                rel = fullMesh.Substring(prefix.Length);

            var pack = GetOrLoad(packPath);
            return pack.BuildVariantStream(rel);
        }

        internal static void PruneCache()
        {
            lock (cacheLock)
            {
                cacheEpoch++;
                retiredLoads += inFlightLoads.Count;
                inFlightLoads.Clear();
                loadedPackCache.Clear();
                lruOrder.Clear();
                pendingPrefetchQueue.Clear();
                pendingPrefetchSet.Clear();
                totalCachedBytes = 0;
            }
        }

        internal static int TrimToBudget() => TrimToBudget(null, out _);

        internal static int TrimToBudget(long? overrideMaxBytes, out long freedBytes)
        {
            freedBytes = 0L;
            int evictedCount = 0;
            long target = overrideMaxBytes.HasValue
                ? Math.Max(16L * 1024L * 1024L, overrideMaxBytes.Value)
                : Math.Max(16L * 1024L * 1024L, System.Threading.Interlocked.Read(ref MaxCachedBytes));
            lock (cacheLock)
            {
                while (lruOrder.Count > 0 && (lruOrder.Count > MaxCachedPacks || totalCachedBytes > target))
                {
                    string oldest = lruOrder[0];
                    lruOrder.RemoveAt(0);
                    if (loadedPackCache.TryGetValue(oldest, out var evicted))
                    {
                        long sz = Math.Max(0L, evicted.ApproxBytes);
                        totalCachedBytes = Math.Max(0L, totalCachedBytes - sz);
                        loadedPackCache.Remove(oldest);
                        freedBytes += sz;
                        evictedCount++;
                    }
                }
                if (overrideMaxBytes.HasValue)
                {
                    pendingPrefetchQueue.Clear();
                    pendingPrefetchSet.Clear();
                }
            }
            return evictedCount;
        }

        private static bool TryReadFileStamp(string fullPackPath, out long lastWriteTicks, out long fileLength)
        {
            lastWriteTicks = 0;
            fileLength = 0;
            try
            {
                var fi = new FileInfo(fullPackPath);
                if (!fi.Exists) return false;
                lastWriteTicks = fi.LastWriteTimeUtc.Ticks;
                fileLength = fi.Length;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void StoreCacheEntryLocked(string fullPackPath, CacheEntry entry)
        {
            if (entry == null || entry.Pack == null) return;
            if (loadedPackCache.TryGetValue(fullPackPath, out var prev))
            {
                totalCachedBytes = Math.Max(0, totalCachedBytes - prev.ApproxBytes);
                lruOrder.Remove(fullPackPath);
            }
            long maxBytes = System.Math.Max(16L * 1024L * 1024L, System.Threading.Interlocked.Read(ref MaxCachedBytes));
            if (AdaptiveMemoryGovernor.IsRamEnforcedTight)
                maxBytes = System.Math.Min(maxBytes, AdaptiveMemoryGovernor.EmergencyMeshPackBudgetBytes);
            while (lruOrder.Count > 0 && (lruOrder.Count >= MaxCachedPacks || totalCachedBytes + entry.ApproxBytes > maxBytes))
            {
                string oldest = lruOrder[0];
                lruOrder.RemoveAt(0);
                if (loadedPackCache.TryGetValue(oldest, out var evicted))
                {
                    totalCachedBytes = Math.Max(0, totalCachedBytes - evicted.ApproxBytes);
                    loadedPackCache.Remove(oldest);
                }
            }
            loadedPackCache[fullPackPath] = entry;
            lruOrder.Add(fullPackPath);
            totalCachedBytes += entry.ApproxBytes;
        }

        private static void StartPrefetchLocked(string fullPackPath, long ticks, long len)
        {
            int myEpoch = cacheEpoch;
            Task<CacheEntry> selfTask = null;
            selfTask = Task.Run(() =>
            {
                CacheEntry result = null;
                try
                {
                    var loaded = LoadFromFile(fullPackPath);
                    result = new CacheEntry
                    {
                        Pack = loaded,
                        LastWriteTicks = ticks,
                        FileLength = len,
                        ApproxBytes = Math.Max(65536L, loaded.approxBytes)
                    };
                }
                catch
                {
                    result = null;
                }
                finally
                {
                    lock (cacheLock)
                    {
                        if (myEpoch != cacheEpoch)
                            retiredLoads--;
                        else if (inFlightLoads.TryGetValue(fullPackPath, out var cur) && ReferenceEquals(cur, selfTask))
                            inFlightLoads.Remove(fullPackPath);
                        if (myEpoch == cacheEpoch && result != null)
                            StoreCacheEntryLocked(fullPackPath, result);
                        // PruneCache discarded the old queue, not the workers. Their slots
                        // can now be used by requests submitted after the reset.
                        PumpPrefetchQueueLocked();
                    }
                }
                return result;
            });
            inFlightLoads[fullPackPath] = selfTask;
        }

        private static void PumpPrefetchQueueLocked()
        {
            while (inFlightLoads.Count + retiredLoads < MaxConcurrentPrefetches && pendingPrefetchQueue.Count > 0)
            {
                string nextPath = pendingPrefetchQueue.Dequeue();
                // Skip entries already claimed by foreground GetOrLoad() or deduplicated earlier!
                if (!pendingPrefetchSet.Remove(nextPath)) continue;
                if (inFlightLoads.ContainsKey(nextPath)) continue;
                if (!TryReadFileStamp(nextPath, out long t, out long l)) continue;
                if (loadedPackCache.TryGetValue(nextPath, out var existing) &&
                    existing.LastWriteTicks == t && existing.FileLength == l)
                    continue;
                StartPrefetchLocked(nextPath, t, l);
            }
        }

        /// <summary>
        /// L1: Asynchronously decompresses and unpacks pure managed byte pools for an upcoming skin.meshpack
        /// on a bounded background worker pool (Unity Mesh creation remains strictly on the main thread).
        /// </summary>
        internal static void PrefetchAsync(string skinFolderPath)
        {
            if (string.IsNullOrEmpty(skinFolderPath)) return;
            if (AdaptiveMemoryGovernor.IsRamEnforcedTight) return;
            string fullPackPath;
            try { fullPackPath = Path.GetFullPath(Path.Combine(skinFolderPath, FileName)); }
            catch { return; }

            if (!TryReadFileStamp(fullPackPath, out long ticks, out long len))
                return;

            lock (cacheLock)
            {
                if (loadedPackCache.TryGetValue(fullPackPath, out var existing) &&
                    existing.LastWriteTicks == ticks && existing.FileLength == len)
                {
                    return;
                }
                if (inFlightLoads.ContainsKey(fullPackPath) || pendingPrefetchSet.Contains(fullPackPath))
                    return;

                if (inFlightLoads.Count + retiredLoads < MaxConcurrentPrefetches)
                {
                    StartPrefetchLocked(fullPackPath, ticks, len);
                }
                else if (pendingPrefetchQueue.Count < 24)
                {
                    pendingPrefetchQueue.Enqueue(fullPackPath);
                    pendingPrefetchSet.Add(fullPackPath);
                }
            }
        }

        private static SkinMeshPack GetOrLoad(string packPath)
        {
            packPath = Path.GetFullPath(packPath);
            TryReadFileStamp(packPath, out long ticks, out long len);

            Task<CacheEntry> pendingTask = null;
            TaskCompletionSource<CacheEntry> ownedTcs = null;
            int myEpoch = 0;

            lock (cacheLock)
            {
                myEpoch = cacheEpoch;
                if (loadedPackCache.TryGetValue(packPath, out var existing) &&
                    existing.LastWriteTicks == ticks && existing.FileLength == len)
                {
                    lruOrder.Remove(packPath);
                    lruOrder.Add(packPath);
                    return existing.Pack;
                }
                if (!inFlightLoads.TryGetValue(packPath, out pendingTask))
                {
                    // Claim ownership in inFlightLoads AND remove from pendingPrefetchSet so no background
                    // worker can dequeue and double-decode the same pack while we decode it synchronously!
                    pendingPrefetchSet.Remove(packPath);
                    ownedTcs = new TaskCompletionSource<CacheEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
                    inFlightLoads[packPath] = ownedTcs.Task;
                }
            }

            if (pendingTask != null)
            {
                try
                {
                    var awaited = pendingTask.GetAwaiter().GetResult();
                    if (awaited?.Pack != null && awaited.LastWriteTicks == ticks && awaited.FileLength == len)
                    {
                        lock (cacheLock)
                        {
                            if (loadedPackCache.ContainsKey(packPath))
                            {
                                lruOrder.Remove(packPath);
                                lruOrder.Add(packPath);
                            }
                        }
                        return awaited.Pack;
                    }
                }
                catch { }
                // Awaited task failed or file stamp changed on disk; fall back to clean direct load.
                var fallback = LoadFromFile(packPath);
                var fbEntry = new CacheEntry
                {
                    Pack = fallback,
                    LastWriteTicks = ticks,
                    FileLength = len,
                    ApproxBytes = Math.Max(65536L, fallback.approxBytes)
                };
                lock (cacheLock)
                {
                    if (myEpoch == cacheEpoch)
                        StoreCacheEntryLocked(packPath, fbEntry);
                }
                return fallback;
            }

            CacheEntry entry = null;
            try
            {
                var loaded = LoadFromFile(packPath);
                entry = new CacheEntry
                {
                    Pack = loaded,
                    LastWriteTicks = ticks,
                    FileLength = len,
                    ApproxBytes = Math.Max(65536L, loaded.approxBytes)
                };
                return loaded;
            }
            finally
            {
                lock (cacheLock)
                {
                    if (myEpoch != cacheEpoch)
                        retiredLoads--;
                    else if (ownedTcs != null && inFlightLoads.TryGetValue(packPath, out var cur) && ReferenceEquals(cur, ownedTcs.Task))
                        inFlightLoads.Remove(packPath);
                    if (entry != null && myEpoch == cacheEpoch)
                        StoreCacheEntryLocked(packPath, entry);
                    PumpPrefetchQueueLocked();
                }
                ownedTcs?.TrySetResult(entry);
            }
        }

        private static byte[] UnpackColumnarV3Pool(BinaryReader pr, byte[] raw, int fg, int stride, int uniqueCount)
        {
            float u0Min = pr.ReadSingle();
            float u0Span = pr.ReadSingle();
            float v0Min = pr.ReadSingle();
            float v0Span = pr.ReadSingle();

            int boneIdxWidth = fg == 1 ? 8 : 4;
            // The eight columns are adjacent slices of this pack's decompressed payload.
            // Validate the complete range before accessing it, including the zero-vertex case.
            if (uniqueCount < 0 || (uniqueCount != 0 && stride != 88 + boneIdxWidth))
                throw new InvalidDataException("Invalid packed vertex layout");
            int start = checked((int)pr.BaseStream.Position);
            int length = checked(uniqueCount * (50 + boneIdxWidth));
            if (length > raw.Length - start) throw new EndOfStreamException("Incomplete packed vertex data");
            pr.BaseStream.Position = start + length;
            if (uniqueCount == 0) return Array.Empty<byte>();

            int nrmBase = start + uniqueCount * 12;
            int tanBase = nrmBase + uniqueCount * 6;
            int uv0Base = tanBase + uniqueCount * 8;
            int uv2Base = uv0Base + uniqueCount * 4;
            int boneBase = uv2Base + uniqueCount * 4;
            int weightBase = boneBase + uniqueCount * boneIdxWidth;
            int colorBase = weightBase + uniqueCount * 8;
            byte[] outBytes = new byte[checked(uniqueCount * stride)];
            var positions = MemoryMarshal.Cast<byte, int>(new ReadOnlySpan<byte>(raw, start, uniqueCount * 12));
            var indices = MemoryMarshal.Cast<byte, int>(new ReadOnlySpan<byte>(raw, boneBase, uniqueCount * boneIdxWidth));
            var floats = MemoryMarshal.Cast<byte, float>(outBytes.AsSpan());
            var words = MemoryMarshal.Cast<byte, int>(outBytes.AsSpan());
            int wordStride = stride / 4;
            float[] halfTbl = HalfToFloatTable;
            const float inv65535 = 1.0f / 65535.0f;

            for (int vi = 0; vi < uniqueCount; vi++)
            {
                int dst = vi * wordStride;
                // Copy positions and bone indices as opaque words, including the original float bit patterns.
                int pos = 3 * vi;
                words[dst] = positions[pos];
                words[dst + 1] = positions[pos + 1];
                words[dst + 2] = positions[pos + 2];

                // 12..23: Normal (3 floats, unit-normalized)
                int nOff = nrmBase + vi * 6;
                float nx = halfTbl[raw[nOff] | (raw[nOff + 1] << 8)];
                float ny = halfTbl[raw[nOff + 2] | (raw[nOff + 3] << 8)];
                float nz = halfTbl[raw[nOff + 4] | (raw[nOff + 5] << 8)];
                float nSq = nx * nx + ny * ny + nz * nz;
                if (nSq > 1e-12f)
                {
                    float invLen = 1.0f / (float)Math.Sqrt(nSq);
                    nx *= invLen; ny *= invLen; nz *= invLen;
                }

                // 24..39: Tangent (4 floats)
                int tOff = tanBase + vi * 8;
                float tx = halfTbl[raw[tOff] | (raw[tOff + 1] << 8)];
                float ty = halfTbl[raw[tOff + 2] | (raw[tOff + 3] << 8)];
                float tz = halfTbl[raw[tOff + 4] | (raw[tOff + 5] << 8)];
                float tw = halfTbl[raw[tOff + 6] | (raw[tOff + 7] << 8)];

                // 40..47: UV0 (UInt16 scaled -> 0.03px precision on 2048 maps)
                int u0Off = uv0Base + vi * 4;
                float u0 = u0Min + (raw[u0Off] | (raw[u0Off + 1] << 8)) * inv65535 * u0Span;
                float v0 = v0Min + (raw[u0Off + 2] | (raw[u0Off + 3] << 8)) * inv65535 * v0Span;

                // 48..55: UV2 (2 floats)
                int u2Off = uv2Base + vi * 4;
                float u2 = halfTbl[raw[u2Off] | (raw[u2Off + 1] << 8)];
                float v2 = halfTbl[raw[u2Off + 2] | (raw[u2Off + 3] << 8)];

                floats[dst + 3] = nx; floats[dst + 4] = ny; floats[dst + 5] = nz;
                floats[dst + 6] = tx; floats[dst + 7] = ty; floats[dst + 8] = tz; floats[dst + 9] = tw;
                floats[dst + 10] = u0; floats[dst + 11] = v0;
                floats[dst + 12] = u2; floats[dst + 13] = v2;
                int bone = fg == 1 ? vi * 2 : vi;
                words[dst + 14] = indices[bone];
                if (fg == 1) words[dst + 15] = indices[bone + 1];

                // 60..75 (fg=0) or 64..79 (fg=1): Bone Weights (guaranteed sum == 1.0f)
                int wOff = weightBase + vi * 8;
                int q0 = raw[wOff] | (raw[wOff + 1] << 8);
                int q1 = raw[wOff + 2] | (raw[wOff + 3] << 8);
                int q2 = raw[wOff + 4] | (raw[wOff + 5] << 8);
                int q3 = raw[wOff + 6] | (raw[wOff + 7] << 8);
                float w0 = q0 * inv65535;
                float w1 = q1 * inv65535;
                float w2 = q2 * inv65535;
                float w3 = q3 * inv65535;
                int maxIdx = 0; int maxQ = q0;
                if (q1 > maxQ) { maxIdx = 1; maxQ = q1; }
                if (q2 > maxQ) { maxIdx = 2; maxQ = q2; }
                if (q3 > maxQ) { maxIdx = 3; }
                if (maxIdx == 0) w0 = 1.0f - (w1 + w2 + w3);
                else if (maxIdx == 1) w1 = 1.0f - (w0 + w2 + w3);
                else if (maxIdx == 2) w2 = 1.0f - (w0 + w1 + w3);
                else w3 = 1.0f - (w0 + w1 + w2);

                // 76..91 (fg=0) or 80..95 (fg=1): Smooth Outline Normal / Vertex Color
                int cOff = colorBase + vi * 8;
                float cr = halfTbl[raw[cOff] | (raw[cOff + 1] << 8)];
                float cg = halfTbl[raw[cOff + 2] | (raw[cOff + 3] << 8)];
                float cb = halfTbl[raw[cOff + 4] | (raw[cOff + 5] << 8)];
                float ca = halfTbl[raw[cOff + 6] | (raw[cOff + 7] << 8)];

                int tail = dst + wordStride - 8;
                floats[tail] = w0; floats[tail + 1] = w1; floats[tail + 2] = w2; floats[tail + 3] = w3;
                floats[tail + 4] = cr; floats[tail + 5] = cg; floats[tail + 6] = cb; floats[tail + 7] = ca;
            }
            return outBytes;
        }

        private static SkinMeshPack LoadFromFile(string packPath)
        {
            using (var fs = File.OpenRead(packPath))
            using (var br = new BinaryReader(fs))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                bool isV3 = magic == MagicV3;
                if (!isV3 && magic != MagicV2)
                    throw new InvalidDataException("Invalid skin.meshpack magic in " + packPath);

                int tocCount = br.ReadInt32();
                for (int i = 0; i < tocCount; i++)
                {
                    int n = br.ReadUInt16();
                    fs.Position += n;
                }

                int rawLen = br.ReadInt32();
                if (rawLen <= 0 || rawLen > 512 * 1024 * 1024)
                    throw new InvalidDataException("Out-of-range skin.meshpack payload size: " + rawLen);

                byte[] raw = new byte[rawLen];
                using (var deflate = new DeflateStream(fs, CompressionMode.Decompress, leaveOpen: true))
                {
                    int pos = 0;
                    while (pos < rawLen)
                    {
                        int r = deflate.Read(raw, pos, rawLen - pos);
                        if (r <= 0) throw new EndOfStreamException("Unexpected EOF in skin.meshpack.");
                        pos += r;
                    }
                }

                using (var ms = new MemoryStream(raw, 0, rawLen, writable: false))
                using (var pr = new BinaryReader(ms))
                {
                    var pack = new SkinMeshPack();
                    int hdrCount = pr.ReadInt32();
                    pack.headerPool = new byte[hdrCount][];
                    for (int h = 0; h < hdrCount; h++)
                        pack.headerPool[h] = pr.ReadBytes(pr.ReadInt32());

                    for (int fg = 0; fg < 2; fg++)
                    {
                        bool present = pr.ReadByte() != 0;
                        if (!present) continue;
                        for (int s = 0; s < 4; s++)
                        {
                            int stride = pr.ReadInt32();
                            int uniqueCount = pr.ReadInt32();
                            byte[] uBytes = isV3
                                ? UnpackColumnarV3Pool(pr, raw, fg, stride, uniqueCount)
                                : pr.ReadBytes(uniqueCount * stride);
                            int subBlobCount = pr.ReadInt32();
                            var subBlobs = new byte[subBlobCount][];
                            for (int sb = 0; sb < subBlobCount; sb++)
                                subBlobs[sb] = pr.ReadBytes(pr.ReadInt32());

                            pack.slotPools[fg, s] = new SlotPool
                            {
                                Stride = stride,
                                UniqueVertices = uBytes,
                                SubmeshBlobs = subBlobs
                            };
                            if (uBytes != null) pack.approxBytes += uBytes.Length;
                            for (int sb = 0; sb < subBlobCount; sb++)
                                if (subBlobs[sb] != null) pack.approxBytes += subBlobs[sb].Length;
                        }
                    }

                    int varCount = pr.ReadInt32();
                    for (int v = 0; v < varCount; v++)
                    {
                        int nameLen = pr.ReadUInt16();
                        string vKey = NormalizeVariantKey(Encoding.UTF8.GetString(pr.ReadBytes(nameLen)));
                        var rec = new VariantRecord
                        {
                            HeaderId = pr.ReadInt32(),
                            FormatGroup = pr.ReadByte()
                        };
                        for (int s = 0; s < 4; s++)
                        {
                            int palCount = pr.ReadInt32();
                            byte[] palBytes = pr.ReadBytes(palCount * 2);
                            int totalVerts = pr.ReadInt32();
                            int runCount = pr.ReadInt32();
                            var starts = new int[runCount];
                            var lengths = new int[runCount];
                            for (int rIdx = 0; rIdx < runCount; rIdx++)
                            {
                                starts[rIdx] = pr.ReadInt32();
                                lengths[rIdx] = pr.ReadInt32();
                            }
                            int groupCount = pr.ReadInt32();
                            var subIds = new int[groupCount];
                            for (int g = 0; g < groupCount; g++)
                                subIds[g] = pr.ReadInt32();

                            rec.Slots[s] = new VariantSlotSlice
                            {
                                PaletteCount = palCount,
                                PaletteBytes = palBytes,
                                TotalVerts = totalVerts,
                                RunStarts = starts,
                                RunLengths = lengths,
                                SubmeshIds = subIds
                            };
                        }
                        pack.variants[vKey] = rec;
                        string leaf = Path.GetFileName(vKey);
                        if (!string.IsNullOrEmpty(leaf) && !pack.variants.ContainsKey(leaf))
                            pack.variants[leaf] = rec;
                    }
                    return pack;
                }
            }
        }

        private Stream BuildVariantStream(string variantRel)
        {
            string key = NormalizeVariantKey(variantRel);
            if (!variants.TryGetValue(key, out var rec))
            {
                string leaf = Path.GetFileName(key);
                if (string.IsNullOrEmpty(leaf) || !variants.TryGetValue(leaf, out rec))
                    throw new FileNotFoundException("Variant not found in skin.meshpack: " + variantRel);
            }

            return new VariantStream(headerPool[rec.HeaderId], rec, slotPools);
        }

        // BinaryReader only consumes the reconstructed stream. Keep the header,
        // vertex runs and submeshes in their existing immutable pack buffers.
        // The stream owns its cursor and 17 little-endian integers. Readers
        // remain independent even if the originating pack leaves the LRU.
        private sealed class VariantStream : Stream
        {
            private ArraySegment<byte>[] segments;
            private int used, cursor, offset;
            private long position, length;

            internal VariantStream(byte[] header, VariantRecord variant, SlotPool[,] slots)
            {
                int count = 18;
                foreach (var slice in variant.Slots)
                    count = checked(count + slice.RunStarts.Length + slice.SubmeshIds.Length);
                segments = new ArraySegment<byte>[count];
                var words = new byte[68];
                WriteInt(words, 0, 4);
                Add(header, 0, header.Length);
                Add(words, 0, 4);
                for (int i = 0; i < 4; ++i)
                {
                    var slice = variant.Slots[i];
                    var pool = slots[variant.FormatGroup, i];
                    int at = 4 + 16 * i;
                    WriteInt(words, at, i);
                    WriteInt(words, at + 4, slice.PaletteCount);
                    WriteInt(words, at + 8, slice.TotalVerts);
                    WriteInt(words, at + 12, slice.SubmeshIds.Length);
                    Add(words, at, 8);
                    Add(slice.PaletteBytes, 0, slice.PaletteBytes.Length);
                    Add(words, at + 8, 4);
                    for (int j = 0; j < slice.RunStarts.Length; ++j)
                        Add(pool.UniqueVertices, checked(slice.RunStarts[j] * pool.Stride),
                            checked(slice.RunLengths[j] * pool.Stride));
                    Add(words, at + 12, 4);
                    foreach (int sub in slice.SubmeshIds)
                    {
                        var blob = pool.SubmeshBlobs[sub];
                        Add(blob, 0, blob.Length);
                    }
                }
            }

            private static void WriteInt(byte[] into, int at, int value)
            {
                into[at] = (byte)value;
                into[at + 1] = (byte)(value >> 8);
                into[at + 2] = (byte)(value >> 16);
                into[at + 3] = (byte)(value >> 24);
            }

            private void Add(byte[] data, int start, int size)
            {
                if (size == 0) return;
                segments[used++] = new ArraySegment<byte>(data, start, size);
                length += size;
            }

            public override bool CanRead => segments != null;
            public override bool CanSeek => segments != null;
            public override bool CanWrite => false;
            private void CheckOpen()
            {
                if (segments == null) throw new ObjectDisposedException(nameof(VariantStream));
            }

            public override long Length { get { CheckOpen(); return length; } }
            public override long Position
            {
                get { CheckOpen(); return position; }
                set { if (value < 0) throw new ArgumentOutOfRangeException(nameof(value)); Seek(value, SeekOrigin.Begin); }
            }

            public override long Seek(long delta, SeekOrigin origin)
            {
                CheckOpen();
                long start;
                switch (origin)
                {
                    case SeekOrigin.Begin: start = 0; break;
                    case SeekOrigin.Current: start = position; break;
                    case SeekOrigin.End: start = length; break;
                    default: throw new ArgumentOutOfRangeException(nameof(origin));
                }
                long next = checked(start + delta);
                if (next < 0) throw new IOException("Before the beginning of the mesh stream.");
                if (position == next) return next;
                position = next;
                cursor = 0;
                while (cursor < used && next >= segments[cursor].Count)
                    next -= segments[cursor++].Count;
                offset = cursor < used ? (int)next : 0;
                return position;
            }

            public override int ReadByte()
            {
                CheckOpen();
                if (cursor >= used) return -1;
                var s = segments[cursor];
                int result = s.Array[s.Offset + offset++];
                if (offset == s.Count) { ++cursor; offset = 0; }
                ++position;
                return result;
            }

            public override int Read(byte[] buffer, int index, int count)
            {
                CheckOpen();
                if (buffer == null) throw new ArgumentNullException(nameof(buffer));
                if (index < 0 || count < 0 || index > buffer.Length - count)
                    throw new ArgumentOutOfRangeException();
                int copied = 0;
                while (copied < count && cursor < used)
                {
                    var s = segments[cursor];
                    int take = Math.Min(count - copied, s.Count - offset);
                    Buffer.BlockCopy(s.Array, s.Offset + offset, buffer, index + copied, take);
                    copied += take;
                    offset += take;
                    if (offset == s.Count) { ++cursor; offset = 0; }
                }
                position += copied;
                return copied;
            }

            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int index, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                segments = null;
                base.Dispose(disposing);
            }
        }
    }
}
