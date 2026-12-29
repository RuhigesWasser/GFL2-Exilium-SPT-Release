using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static class BundleLease
    {
        private sealed class Lease
        {
            internal string Path;
            internal AssetBundle Bundle;
            internal int Count, ClosedFrame;
            internal bool OutfitOnly, Queued;
        }
        private static readonly Queue<Lease> retired = new Queue<Lease>();
        private static readonly Dictionary<string, Lease> open = new Dictionary<string, Lease>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> pinned = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        internal static AssetBundle Open(string path) => Acquire(path, false);

        // Only call this for outfit materials and their maps, whose users are
        // tracked by AppearancePack. A general or pinned user always takes priority.
        internal static AssetBundle OpenOutfit(string path) => Acquire(path, true);

        private static AssetBundle Acquire(string path, bool outfit)
        {
            path = Path.GetFullPath(path);
            if (open.TryGetValue(path, out var lease) && lease.Bundle != null)
            {
                lease.Count++;
                lease.OutfitOnly &= outfit;
                return lease.Bundle;
            }
            var bundle = AssetBundle.LoadFromFile(path);
            if (bundle != null) open[path] = new Lease { Path = path, Bundle = bundle, Count = 1, OutfitOnly = outfit };
            return bundle;
        }

        internal static AssetBundle OpenPinned(string path)
        {
            path = Path.GetFullPath(path);
            var bundle = Open(path);
            if (bundle != null && pinned.Add(path))
                open[path].Count++;
            return bundle;
        }

        internal static void ShutdownPinned()
        {
            foreach (var path in new List<string>(pinned))
            {
                if (open.TryGetValue(path, out var lease) && lease.Bundle != null)
                    Close(lease.Bundle);
            }
            pinned.Clear();
            // No more updates after plugin shutdown. Do not invalidate late users.
            while (retired.Count > 0)
            {
                var lease = retired.Dequeue();
                lease.Queued = false;
                if (lease.Count != 0 || !open.TryGetValue(lease.Path, out var cur) || cur != lease) continue;
                open.Remove(lease.Path);
                if (lease.Bundle != null) lease.Bundle.Unload(false);
            }
        }

        // Wait for the old Unity renderers and material clones to be destroyed.
        // Reacquiring the same file during a swap cancels its pending unload.
        // Reclaim at most one retired bundle per update to bound the frame cost.
        internal static void ReleaseRetired()
        {
            while (retired.Count > 0)
            {
                var lease = retired.Peek();
                if (lease.Count == 0 && unchecked(Time.frameCount - lease.ClosedFrame) < 2) return;
                retired.Dequeue();
                lease.Queued = false;
                if (lease.Count != 0 || !open.TryGetValue(lease.Path, out var cur) || cur != lease) continue;
                open.Remove(lease.Path);
                if (lease.Bundle == null) continue;
                lease.Bundle.Unload(lease.OutfitOnly);
                break;
            }
        }

        internal static void Close(AssetBundle bundle)
        {
            if (bundle == null) return;
            foreach (var pair in open)
            {
                if (pair.Value.Bundle != bundle) continue;
                var lease = pair.Value;
                if (lease.Count <= 0 || --lease.Count > 0) return;
                if (lease.OutfitOnly)
                {
                    lease.ClosedFrame = Time.frameCount;
                    if (!lease.Queued)
                    {
                        lease.Queued = true;
                        retired.Enqueue(lease);
                    }
                    return;
                }
                open.Remove(pair.Key);
                bundle.Unload(false);
                return;
            }
            bundle.Unload(false);
        }
    }

    /// <summary>
    /// Transparently opens either a raw binary stream or a lossless Deflate-compressed ("GFLZ") stream.
    /// </summary>
    internal static class CompressedStream
    {
        internal static Stream OpenRead(string path)
        {
            var fs = File.OpenRead(path);
            try
            {
                if (fs.Length >= 8)
                {
                    byte b0 = (byte)fs.ReadByte();
                    byte b1 = (byte)fs.ReadByte();
                    byte b2 = (byte)fs.ReadByte();
                    byte b3 = (byte)fs.ReadByte();
                    if (b0 == (byte)'G' && b1 == (byte)'F' && b2 == (byte)'L' && b3 == (byte)'Z')
                    {
                        byte[] lenBuf = new byte[4];
                        if (fs.Read(lenBuf, 0, 4) != 4)
                            throw new EndOfStreamException("Truncated GFLZ header.");
                        int rawLen = lenBuf[0] | (lenBuf[1] << 8) | (lenBuf[2] << 16) | (lenBuf[3] << 24);
                        if (rawLen < 0 || rawLen > 512 * 1024 * 1024)
                            throw new InvalidDataException("Invalid GFLZ uncompressed size: " + rawLen);
                        byte[] raw = new byte[rawLen];
                        using (var deflate = new DeflateStream(fs, CompressionMode.Decompress, leaveOpen: false))
                        {
                            int pos = 0;
                            while (pos < rawLen)
                            {
                                int n = deflate.Read(raw, pos, rawLen - pos);
                                if (n <= 0) throw new EndOfStreamException("Unexpected EOF in GFLZ stream.");
                                pos += n;
                            }
                        }
                        return new MemoryStream(raw, 0, rawLen, writable: false, publiclyVisible: true);
                    }
                }
                fs.Position = 0;
                return fs;
            }
            catch
            {
                fs.Dispose();
                throw;
            }
        }
    }
}
