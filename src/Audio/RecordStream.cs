using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Gfl2.ElmoAudio;

internal sealed class RecordStream : IDisposable
{
	private readonly Packets file;

	private readonly object gate = new object();

	private readonly float[] pcm = new float[1920];

	private IntPtr state;

	private int pkt;

	private int used;

	private int cursor;

	private const int Join = 96;

	private readonly float firstLeft;

	private readonly float firstRight;

	private readonly bool soften;

	internal volatile bool Failed;

	internal int Wraps;

	internal int Cursor => Volatile.Read(ref cursor);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr opus_decoder_create(int rate, int channels, out int err);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern int opus_decoder_init(IntPtr state, int rate, int channels);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern void opus_decoder_destroy(IntPtr state);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private unsafe static extern int opus_decode_float(IntPtr state, byte* data, int bytes, float* pcm, int size, int fec);

	internal RecordStream(Packets file, int start)
	{
		this.file = file;
		state = opus_decoder_create(48000, 2, out var err);
		if (state == IntPtr.Zero || err != 0)
		{
			Dispose();
			throw new InvalidOperationException("Opus decoder " + err);
		}
		try
		{
			Asset item = file.Item;
			if (item.Loop && item.Frames - item.LoopStart > 192)
			{
				if (!Seek(item.LoopStart))
				{
					throw new InvalidDataException("Invalid loop entry");
				}
				firstLeft = pcm[used * 2];
				firstRight = pcm[used * 2 + 1];
				if (!Seek(item.Frames - 1))
				{
					throw new InvalidDataException("Invalid loop end");
				}
				soften = Math.Abs(firstLeft - pcm[used * 2]) > 0.02f || Math.Abs(firstRight - pcm[used * 2 + 1]) > 0.02f;
			}
			if (!Seek(file.Item.Clamp(start)))
			{
				throw new InvalidDataException("Bad start packet");
			}
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private unsafe bool Next()
	{
		if (pkt + 1 >= file.Offset.Length)
		{
			return false;
		}
		int num = file.Offset[pkt];
		int bytes = file.Offset[++pkt] - num;
		used = 0;
		fixed (byte* data = file.Data)
		{
			fixed (float* ptr = pcm)
			{
				return opus_decode_float(state, data + num, bytes, ptr, 960, 0) == 960;
			}
		}
	}

	private bool Seek(int frame)
	{
		if (opus_decoder_init(state, 48000, 2) != 0)
		{
			return false;
		}
		int num = frame + file.Pre;
		int num2 = num / 960;
		pkt = Math.Max(0, num2 - 6);
		while (pkt <= num2)
		{
			if (!Next())
			{
				return false;
			}
		}
		used = num % 960;
		cursor = frame;
		return true;
	}

	internal void Read(float[] buffer)
	{
		lock (gate)
		{
			int num = 0;
			try
			{
				while (state != IntPtr.Zero && !Failed && num + 1 < buffer.Length)
				{
					if (cursor >= file.Item.Frames)
					{
						if (!file.Item.Loop)
						{
							break;
						}
						if (!Seek(file.Item.LoopStart))
						{
							Failed = true;
							break;
						}
						Wraps++;
					}
					if (used == 960 && !Next())
					{
						Failed = true;
						break;
					}
					int num2 = Math.Min((buffer.Length - num) / 2, Math.Min(file.Item.Frames - cursor, 960 - used));
					Buffer.BlockCopy(pcm, used * 8, buffer, num * 4, num2 * 8);
					if (soften && cursor + num2 > file.Item.Frames - 96)
					{
						int num3 = file.Item.Frames - 96 - cursor;
						for (int i = Math.Max(num3, 0); i < num2; i++)
						{
							float num4 = (float)(i - num3 + 1) / 96f;
							num4 = num4 * num4 * (3f - 2f * num4);
							int num5 = num + 2 * i;
							buffer[num5] += (firstLeft - buffer[num5]) * num4;
							buffer[num5 + 1] += (firstRight - buffer[num5 + 1]) * num4;
						}
					}
					num += num2 * 2;
					used += num2;
					cursor += num2;
				}
			}
			catch
			{
				Failed = true;
			}
			if (num < buffer.Length)
			{
				Array.Clear(buffer, num, buffer.Length - num);
			}
		}
	}

	public void Dispose()
	{
		lock (gate)
		{
			if (!(state == IntPtr.Zero))
			{
				opus_decoder_destroy(state);
				state = IntPtr.Zero;
			}
		}
	}
}
