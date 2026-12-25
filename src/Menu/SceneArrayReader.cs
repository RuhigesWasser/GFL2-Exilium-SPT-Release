using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class SceneArrayReader
{
	private static class Layout<T> where T : unmanaged
	{
		internal static readonly int Size = Marshal.SizeOf(typeof(T));
	}

	[ThreadStatic]
	private static byte[] scratch;

	[ThreadStatic]
	private static WeakReference<byte[]> pixelScratch;

	internal static T[] Read<T>(BinaryReader reader, uint count, int stride) where T : unmanaged
	{
		int num = checked((int)count * stride);
		if (num == 0)
		{
			return Array.Empty<T>();
		}
		if (stride != Layout<T>.Size || !BitConverter.IsLittleEndian)
		{
			throw new InvalidDataException("Unexpected scene element layout for " + typeof(T).Name);
		}
		Stream baseStream = reader.BaseStream;
		if (baseStream.CanSeek && num > baseStream.Length - baseStream.Position)
		{
			throw new EndOfStreamException("Incomplete scene array");
		}
		T[] array = new T[count];
		byte[] array2 = scratch ?? (scratch = new byte[131072]);
		GCHandle gCHandle = GCHandle.Alloc(array, GCHandleType.Pinned);
		try
		{
			IntPtr pointer = gCHandle.AddrOfPinnedObject();
			int num2;
			for (int i = 0; i < num; i += num2)
			{
				num2 = reader.Read(array2, 0, Math.Min(num - i, array2.Length));
				if (num2 <= 0)
				{
					throw new EndOfStreamException("Incomplete scene array");
				}
				Marshal.Copy(array2, 0, IntPtr.Add(pointer, i), num2);
			}
			return array;
		}
		finally
		{
			gCHandle.Free();
		}
	}

	internal static void ReadPixels(BinaryReader reader, Texture2D texture, int size)
	{
		try
		{
			Stream baseStream = reader.BaseStream;
			if (size <= 0 || (baseStream.CanSeek && size > baseStream.Length - baseStream.Position))
			{
				throw new EndOfStreamException("Incomplete scene texture");
			}
			if (pixelScratch == null || !pixelScratch.TryGetTarget(out var target) || target.Length < size)
			{
				target = new byte[size];
				if (size <= 25165824)
				{
					pixelScratch = new WeakReference<byte[]>(target);
				}
			}
			int num;
			for (int i = 0; i != size; i += num)
			{
				num = reader.Read(target, i, size - i);
				if (num <= 0)
				{
					throw new EndOfStreamException("Incomplete scene texture");
				}
			}
			GCHandle gCHandle = GCHandle.Alloc(target, GCHandleType.Pinned);
			try
			{
				texture.LoadRawTextureData(gCHandle.AddrOfPinnedObject(), size);
			}
			finally
			{
				gCHandle.Free();
			}
		}
		catch
		{
			UnityEngine.Object.Destroy(texture);
			throw;
		}
	}
}
