using System;
using System.IO;
using System.Security.Cryptography;
using TMPro;
using UnityEngine.TextCore.LowLevel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

// Owned dynamic face only. This version of the Windows TTC uses a flat,
// horizontal 'kern' table and has no GPOS lookups or mark adjustments.
// Keep TMP's shaping, atlas, scaling, feature table and update queue intact.
internal sealed class SubtitlePairs
{
    private readonly byte[] table;
    private readonly int[] rank = new int[961];
    private readonly long[] order = new long[1173];
    private readonly TMP_FontAsset owner;
    private readonly UnityEngine.Font source;
    private SubtitlePairs(byte[] bytes, TMP_FontAsset face)
    {
        table = bytes;
        owner = face;
        source = face.sourceFontFile;
    }
    private static int U16(byte[] p, int at) => p[at] << 8 | p[at+1];
    private static uint U32(byte[] p, int at) => ((uint)U16(p, at) << 16) | (uint)U16(p, at+2);

    private static byte[] Read(Stream f, long pos, int size)
    {
        if (pos < 0 || size < 0 || f.Length - pos < size) throw new InvalidDataException();
        var block = new byte[size];
        f.Position = pos;
        int count = 0;
        while (count < size)
        {
            int n = f.Read(block, count, size - count);
            if (n == 0) throw new EndOfStreamException();
            count += n;
        }
        return block;
    }
    private static string Digest(byte[] buffer)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(buffer)).Replace("-", "");
    }
    internal static SubtitlePairs TryOpen(TMP_FontAsset face, string path)
    {
        try
        {
            if (!face || face.faceInfo.faceIndex != 0 || face.faceInfo.unitsPerEM != 2048 ||
                Path.GetFileName(path) != "msyhbd.ttc") return null;
            using var f = File.OpenRead(path);
            byte[] header = Read(f, 0, 16);
            if (U32(header, 0) != 0x74746366u || U32(header, 8) != 2) return null;
            long start = U32(header, 12);
            var font = Read(f, start, 12);
            int n = U16(font, 4);
            if (n < 5 || n > 96) return null;
            var dir = Read(f, start + 12, n * 16);
            byte[] pairs = null;
            bool noPositioning = false, verticalOnly = false;
            for (int i = 0; i < dir.Length; i += 16)
            {
                uint tag = U32(dir, i), pos = U32(dir, i+8), size = U32(dir, i+12);
                if (tag == 0x47504F53u) // GPOS
                {
                    if (noPositioning || size != 56 || Digest(Read(f,pos,56)) !=
                        "4CF66B54BC6C9FD80E17D4199F92CFED22CF78DD60D2E9EE0B7A31C69FD2167A") return null;
                    noPositioning = true;
                }
                if (tag == 0x47535542u) // GSUB
                {
                    if (verticalOnly || size != 414 || Digest(Read(f,pos,414)) !=
                        "E758BBA92F0336BC2AAF0E6DAAB7339EFBEDF0737550E772C725A63C77A7996B") return null;
                    verticalOnly = true;
                }
                if (tag == 0x6B65726Eu) // kern
                {
                    if (pairs != null || size != 7056) return null;
                    pairs = Read(f, pos, 7056);
                    if (Digest(pairs) != "2CA1CDECDDE76A2DE54FCD950E1CF0D9F0BDD1DA83C77DD03F7F298C65B54A16")
                        return null;
                }
            }
            return noPositioning && verticalOnly && pairs != null ? new SubtitlePairs(pairs, face) : null;
        }
        catch { return null; }
    }

    internal int Apply(TMP_FontAsset font)
    {
        if (!font || !owner || font != owner || !source || font.sourceFontFile != source ||
            !font.getFontFeatures || !TMP_Settings.getFontFeaturesAtRuntime ||
            TMP_FontAsset.k_FontAssets_FontFeaturesUpdateQueue.Count != 1 ||
            !TMP_FontAsset.k_FontAssets_FontFeaturesUpdateQueue.Contains(font)) return -1;
        var pending = font.m_GlyphIndexListNewlyAdded;
        int n = pending.Count;
        if (n == 0) return 0;
        Array.Clear(rank, 0, rank.Length);
        bool any = false;
        for (int i=0; i<n; i++)
        {
            uint id=pending[i];
            if (id>=29956 || id==0) return -1;
            if (id < rank.Length && rank[id] == 0) { rank[id] = i + 1; any = true; }
        }
        int count=0;
        if (any)
        {
            // Match the engine's first occurrence in (other glyph, pending
            // order, left then right). The table offset fits in 15 bits.
            for (int k=18; k<table.Length; k+=6)
            {
                int a=U16(table,k), b=U16(table,k+2);
                long left = rank[b] == 0 ? long.MaxValue : ((long)a << 48) | ((long)rank[b] << 16);
                long right = rank[a] == 0 ? long.MaxValue : ((long)b << 48) | ((long)rank[a] << 16) | 0x8000L;
                long first = Math.Min(left, right);
                if (first != long.MaxValue) order[count++] = first | (ushort)k;
            }
            if(count!=0)
            {
                Array.Sort(order,0,count);
                var matches = new Il2CppStructArray<GlyphPairAdjustmentRecord>(count);
                for(int j=0;j<count;j++)
                {
                    int k=(int)(order[j] & 0x7fffL);
                    int left = U16(table,k), right = U16(table,k+2);
                    float units = unchecked((short)U16(table,k+4));
                    var first = new GlyphAdjustmentRecord((uint)left, new GlyphValueRecord(0, 0, units, 0));
                    var second = new GlyphAdjustmentRecord((uint)right, default);
                    matches[j] = new GlyphPairAdjustmentRecord(first, second);
                }
                font.AddPairAdjustmentRecords(matches);
            }
        }
        pending.Clear();
        return count;
    }
}
