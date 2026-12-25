using System;
using System.IO;

namespace Gfl2.ElmoAudio;

internal sealed class Packets
{
	internal readonly Asset Item;

	internal readonly byte[] Data;

	internal readonly int Pre;

	internal readonly int[] Offset;

	internal Packets(Asset item)
	{
		Item = item;
		byte[] array = (Data = item.Load());
		if (array.Length < 30 || BitConverter.ToUInt64(array, 0) != 3554278334341663813L || BitConverter.ToInt32(array, 8) != item.AudioId || BitConverter.ToInt32(array, 12) != item.Frames || BitConverter.ToInt32(array, 16) != item.LoopStart)
		{
			throw new InvalidDataException("Record header " + item.AudioId);
		}
		int num = BitConverter.ToInt32(array, 24);
		Pre = BitConverter.ToInt32(array, 20);
		if (Pre < 0 || Pre >= 960 || num != (item.Frames + Pre + 959) / 960 || 28 + 2 * num >= array.Length)
		{
			throw new InvalidDataException("Frame count " + item.AudioId);
		}
		Offset = new int[num + 1];
		int num2 = 28 + num * 2;
		for (int i = 0; i < num; i++)
		{
			int num3 = BitConverter.ToUInt16(array, 28 + i * 2);
			if (num3 < 1 || num3 > 1275 || num2 + num3 > array.Length)
			{
				throw new InvalidDataException("Packet " + i);
			}
			Offset[i] = num2;
			num2 += num3;
		}
		Offset[num] = num2;
		if (num2 != array.Length)
		{
			throw new InvalidDataException("Trailing bytes");
		}
	}
}
