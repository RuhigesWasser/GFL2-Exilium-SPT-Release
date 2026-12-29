using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // The bridge and the lounge are independently deployable. Their scene files store
    // tightly packed float vectors (or 32-bit indices) in native Windows byte order.
    internal static class SceneArrayReader
    {
        [ThreadStatic] private static byte[] scratch;

        internal static T[] Read<T>(BinaryReader reader, uint count, int stride) where T : unmanaged
        {
            int size = checked((int)count * stride);
            if (size == 0) return Array.Empty<T>();
            if (stride != Layout<T>.Size || !BitConverter.IsLittleEndian)
                throw new InvalidDataException("Unexpected scene element layout for " + typeof(T).Name);
            var input = reader.BaseStream;
            if (input.CanSeek && size > input.Length - input.Position)
                throw new EndOfStreamException("Incomplete scene array");

            var result = new T[count];
            var buffer = scratch ?? (scratch = new byte[128 * 1024]);
            var pin = GCHandle.Alloc(result, GCHandleType.Pinned);
            try
            {
                IntPtr dest = pin.AddrOfPinnedObject();
                int offset = 0;
                while (offset < size)
                {
                    int n = reader.Read(buffer, 0, Math.Min(size - offset, buffer.Length));
                    if (n <= 0) throw new EndOfStreamException("Incomplete scene array");
                    Marshal.Copy(buffer, 0, IntPtr.Add(dest, offset), n);
                    offset += n;
                }
            }
            finally { pin.Free(); }
            return result;
        }


        // The Mono player pays per fragment for NativeArray.Copy. Let Unity
        // take one upload from a reusable, length-delimited source. Keep only
        // a weak reference between loads so a dormant scene cannot retain it.
        [ThreadStatic] private static WeakReference<byte[]> pixelScratch;

        internal static void ReadPixels(BinaryReader reader, Texture2D texture, int size)
        {
            try
            {
                var input = reader.BaseStream;
                if (size <= 0 || (input.CanSeek && size > input.Length - input.Position))
                    throw new EndOfStreamException("Incomplete scene texture");
                byte[] buffer;
                if (pixelScratch == null || !pixelScratch.TryGetTarget(out buffer) || buffer.Length < size)
                {
                    buffer = new byte[size];
                    if (size <= 24 * 1024 * 1024)
                        pixelScratch = new WeakReference<byte[]>(buffer);
                }
                int offset = 0;
                while (offset != size)
                {
                    int n = reader.Read(buffer, offset, size - offset);
                    if (n <= 0) throw new EndOfStreamException("Incomplete scene texture");
                    offset += n;
                }

                // LoadRawTextureData synchronously copies the bytes into the
                // texture. A larger scratch buffer must never change mip data.
                var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try { texture.LoadRawTextureData(pin.AddrOfPinnedObject(), size); }
                finally { pin.Free(); }
            }
            catch
            {
                UnityEngine.Object.Destroy(texture);
                throw;
            }
        }

        private static class Layout<T> where T : unmanaged
        {
            internal static readonly int Size = Marshal.SizeOf(typeof(T));
        }
    }
}
