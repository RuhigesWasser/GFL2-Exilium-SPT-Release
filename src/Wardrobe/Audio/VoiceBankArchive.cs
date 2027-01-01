using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Gfl2.Destroyer.Rendering;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class VoiceBankArchive : IDisposable
{
	private sealed class PooledOpusDecoder
	{
		public IntPtr Handle;

		public int Rate;

		public int Channels;

		public float[] PktPcm;

		public byte[] PktBuf;
	}

	private struct Entry
	{
		public ushort BankId;

		public long Offset;

		public int ByteLength;

		public int SampleFrames;

		public int SampleRate;

		public byte Channels;

		public byte Codec;
	}

	private struct WarmSamples
	{
		public float[] Samples;

		public int SampleFrames;

		public int Channels;

		public int SampleRate;

		public int Bytes;
	}

	private const string IndexMagicV1 = "GFLVBI01";

	private const string IndexMagicV2 = "GFLVBI02";

	private static bool opusLoaded;

	private static string cachedDataPath;

	private static readonly object opusLock = new object();

	private static readonly object opusPoolLock = new object();

	private static readonly List<PooledOpusDecoder> opusPool = new List<PooledOpusDecoder>(4);

	private static readonly int[] ImaStepTable = new int[89]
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

	private static readonly int[] ImaIndexTable = new int[16]
	{
		-1, -1, -1, -1, 2, 4, 6, 8, -1, -1,
		-1, -1, 2, 4, 6, 8
	};

	private readonly string banksDir;

	private readonly string[] bankFiles;

	private readonly FileStream[] streams;

	private readonly Dictionary<string, Entry> entries;

	private readonly object ioLock = new object();

	private readonly object warmLock = new object();

	private readonly Dictionary<string, WarmSamples> warmCache = new Dictionary<string, WarmSamples>(64, StringComparer.OrdinalIgnoreCase);

	private long warmBytes;

	private int warmEpoch;

	private volatile bool disposed;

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

	private static PooledOpusDecoder RentOpusDecoder(int decodeRate, int channels)
	{
		PooledOpusDecoder pooledOpusDecoder = null;
		lock (opusPoolLock)
		{
			for (int num = opusPool.Count - 1; num >= 0; num--)
			{
				PooledOpusDecoder pooledOpusDecoder2 = opusPool[num];
				if (pooledOpusDecoder2.Rate == decodeRate && pooledOpusDecoder2.Channels == channels)
				{
					pooledOpusDecoder = pooledOpusDecoder2;
					opusPool.RemoveAt(num);
					break;
				}
			}
		}
		if (pooledOpusDecoder != null)
		{
			if (opus_decoder_init(pooledOpusDecoder.Handle, decodeRate, channels) == 0)
			{
				return pooledOpusDecoder;
			}
			try
			{
				opus_decoder_destroy(pooledOpusDecoder.Handle);
			}
			catch
			{
			}
		}
		int error;
		IntPtr intPtr = opus_decoder_create(decodeRate, channels, out error);
		if (intPtr == IntPtr.Zero || error != 0)
		{
			return null;
		}
		int num2 = decodeRate / 50 * 6;
		return new PooledOpusDecoder
		{
			Handle = intPtr,
			Rate = decodeRate,
			Channels = channels,
			PktPcm = new float[num2 * channels],
			PktBuf = new byte[4096]
		};
	}

	private static void ReturnOpusDecoder(PooledOpusDecoder slot)
	{
		if (slot == null || slot.Handle == IntPtr.Zero)
		{
			return;
		}
		bool flag = false;
		lock (opusPoolLock)
		{
			if (opusPool.Count < 4)
			{
				opusPool.Add(slot);
				flag = true;
			}
		}
		if (!flag)
		{
			try
			{
				opus_decoder_destroy(slot.Handle);
			}
			catch
			{
			}
			slot.Handle = IntPtr.Zero;
		}
	}

	private static void EnsureOpusLoaded()
	{
		if (opusLoaded)
		{
			return;
		}
		lock (opusLock)
		{
			if (opusLoaded)
			{
				return;
			}
			try
			{
				string text = cachedDataPath;
				if (!string.IsNullOrEmpty(text))
				{
					string text2 = Path.Combine(text, "Plugins", "x86_64", "opus.dll");
					if (File.Exists(text2))
					{
						LoadLibraryW(text2);
					}
				}
			}
			catch
			{
			}
			opusLoaded = true;
		}
	}

	private VoiceBankArchive(string dir, string[] files, Dictionary<string, Entry> map)
	{
		banksDir = dir;
		bankFiles = files;
		streams = new FileStream[files.Length];
		entries = map;
		try
		{
			if (string.IsNullOrEmpty(cachedDataPath))
			{
				cachedDataPath = Application.dataPath;
			}
		}
		catch
		{
		}
	}

	internal static VoiceBankArchive TryOpen(string audioRoot)
	{
		try
		{
			string text = Path.Combine(audioRoot, "Banks");
			string path = Path.Combine(text, "vbank-index.bin");
			if (!File.Exists(path))
			{
				return null;
			}
			using FileStream input = File.OpenRead(path);
			using BinaryReader binaryReader = new BinaryReader(input);
			string text2 = Encoding.ASCII.GetString(binaryReader.ReadBytes(8));
			bool flag = text2 == "GFLVBI02";
			if (!flag && text2 != "GFLVBI01")
			{
				return null;
			}
			int num = binaryReader.ReadInt32();
			if (num <= 0 || num > 4096)
			{
				return null;
			}
			string[] array = new string[num];
			// Keep the shared index numbering intact, even if an old CN bank is still on disk.
			bool[] blocked = new bool[num];
			int mounted = num;
			for (int i = 0; i < num; i++)
			{
				int count = binaryReader.ReadUInt16();
				array[i] = Encoding.UTF8.GetString(binaryReader.ReadBytes(count));
				if (BlockedVoicePath(NormalizeKey(array[i])))
				{
					blocked[i] = true;
					mounted--;
				}
			}
			int num2 = binaryReader.ReadInt32();
			if (num2 <= 0 || num2 > 200000)
			{
				return null;
			}
			Dictionary<string, Entry> dictionary = new Dictionary<string, Entry>(num2, StringComparer.OrdinalIgnoreCase);
			for (int j = 0; j < num2; j++)
			{
				int count2 = binaryReader.ReadUInt16();
				string key = NormalizeKey(Encoding.UTF8.GetString(binaryReader.ReadBytes(count2)));
				var entry = new Entry
				{
					BankId = binaryReader.ReadUInt16(),
					Offset = binaryReader.ReadInt64(),
					ByteLength = binaryReader.ReadInt32(),
					SampleFrames = binaryReader.ReadInt32(),
					SampleRate = binaryReader.ReadInt32(),
					Channels = binaryReader.ReadByte(),
					Codec = (byte)(flag ? binaryReader.ReadByte() : 0)
				};
				if (entry.BankId < num && !blocked[entry.BankId] && !BlockedVoicePath(key))
					dictionary[key] = entry;
			}
			Plugin.Log?.LogInfo($"[GFL2-Audio] Mounted {mounted} indexed .vbank containers ({dictionary.Count} voice/foley clips, format={text2}).");
			return new VoiceBankArchive(text, array, dictionary);
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Audio] VoiceBankArchive open skipped: " + ex.Message);
			return null;
		}
	}

	// Input is slash-normalized. Block both the shared index and loose-file fallback.
	internal static bool BlockedVoicePath(string path) =>
		path.StartsWith("CN/", StringComparison.OrdinalIgnoreCase) ||
		path.IndexOf("/CN/", StringComparison.OrdinalIgnoreCase) >= 0 ||
		path.EndsWith("_CN.vbank", StringComparison.OrdinalIgnoreCase);

	internal static string NormalizeKey(string rel)
	{
		if (string.IsNullOrEmpty(rel))
		{
			return "";
		}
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
			warmCache.Clear();
			warmBytes = 0L;
		}
	}

	internal void PrewarmAsync(List<string> relativePaths, long maxBytes)
	{
		if (disposed || relativePaths == null || relativePaths.Count == 0 || maxBytes <= 0)
		{
			return;
		}
		int myEpoch;
		lock (warmLock)
		{
			myEpoch = ++warmEpoch;
			warmCache.Clear();
			warmBytes = 0L;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			for (int i = 0; i < relativePaths.Count && !disposed; i++)
			{
				lock (warmLock)
				{
					if (warmEpoch != myEpoch || warmBytes >= maxBytes)
					{
						break;
					}
				}
				string text = NormalizeKey(relativePaths[i]);
				if (!string.IsNullOrEmpty(text) && entries.TryGetValue(text, out var value))
				{
					long num = (long)value.SampleFrames * (long)value.Channels * 4;
					if (num > 0 && num <= maxBytes)
					{
						lock (warmLock)
						{
							if (warmEpoch != myEpoch || warmBytes >= maxBytes)
							{
								break;
							}
							if (!warmCache.ContainsKey(text) && warmBytes + num <= maxBytes)
							{
								goto IL_0145;
							}
						}
					}
				}
				continue;
				IL_0145:
				try
				{
					if (TryDecodeSamplesRaw(text, out var samples, out var sampleFrames, out var channels, out var sampleRate) && samples != null)
					{
						int num2 = samples.Length * 4;
						lock (warmLock)
						{
							if (disposed || warmEpoch != myEpoch)
							{
								break;
							}
							if (warmBytes + num2 <= maxBytes && !warmCache.ContainsKey(text))
							{
								warmCache[text] = new WarmSamples
								{
									Samples = samples,
									SampleFrames = sampleFrames,
									Channels = channels,
									SampleRate = sampleRate,
									Bytes = num2
								};
								warmBytes += num2;
							}
						}
					}
				}
				catch
				{
				}
			}
		});
	}

	internal bool TryDecodeSamples(string relativePath, out float[] samples, out int sampleFrames, out int channels, out int sampleRate)
	{
		samples = null;
		sampleFrames = 0;
		channels = 0;
		sampleRate = 0;
		if (disposed)
		{
			return false;
		}
		string key = NormalizeKey(relativePath);
		lock (warmLock)
		{
			if (warmCache.TryGetValue(key, out var value))
			{
				warmCache.Remove(key);
				warmBytes = Math.Max(0L, warmBytes - value.Bytes);
				samples = value.Samples;
				sampleFrames = value.SampleFrames;
				channels = value.Channels;
				sampleRate = value.SampleRate;
				return true;
			}
		}
		return TryDecodeSamplesRaw(key, out samples, out sampleFrames, out channels, out sampleRate);
	}

	private bool TryDecodeSamplesRaw(string key, out float[] samples, out int sampleFrames, out int channels, out int sampleRate)
	{
		samples = null;
		sampleFrames = 0;
		channels = 0;
		sampleRate = 0;
		if (disposed || !entries.TryGetValue(key, out var value))
		{
			return false;
		}
		if (value.BankId >= bankFiles.Length || value.ByteLength < 4 || value.SampleFrames <= 0 || value.Channels < 1 || value.Channels > 2)
		{
			return false;
		}
		byte[] array;
		lock (ioLock)
		{
			if (disposed)
			{
				return false;
			}
			FileStream fileStream = streams[value.BankId];
			if (fileStream == null)
			{
				string path = Path.Combine(banksDir, bankFiles[value.BankId]);
				if (!File.Exists(path))
				{
					return false;
				}
				fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
				streams[value.BankId] = fileStream;
			}
			array = new byte[value.ByteLength];
			fileStream.Position = value.Offset;
			int num;
			for (int i = 0; i < value.ByteLength; i += num)
			{
				num = fileStream.Read(array, i, value.ByteLength - i);
				if (num <= 0)
				{
					throw new EndOfStreamException("Incomplete vbank entry " + key);
				}
			}
		}
		if (value.Codec == 2)
		{
			array = DecompressDeflateRaw(array);
		}
		samples = ((value.Codec == 1) ? DecodeOpusFramed(array, value.SampleFrames, value.Channels, value.SampleRate) : DecodeImaAdpcm(array, value.SampleFrames, value.Channels));
		if (samples == null)
		{
			return false;
		}
		sampleFrames = value.SampleFrames;
		channels = value.Channels;
		sampleRate = value.SampleRate;
		if (!key.StartsWith("shoes/", StringComparison.OrdinalIgnoreCase))
		{
			FacialLipSyncEnvelope.ComputeAndCache(key, samples, sampleFrames, channels, sampleRate);
		}
		return true;
	}

	internal bool TryLoadClip(string relativePath, out AudioClip clip)
	{
		clip = null;
		if (!TryDecodeSamples(relativePath, out var samples, out var sampleFrames, out var channels, out var sampleRate))
		{
			return false;
		}
		string text = NormalizeKey(relativePath);
		clip = AudioClip.Create("GF2 " + text, sampleFrames, channels, sampleRate, stream: false);
		clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
		if (!clip.SetData(samples, 0))
		{
			UnityEngine.Object.Destroy(clip);
			clip = null;
			return false;
		}
		return true;
	}

	private static byte[] DecompressDeflateRaw(byte[] comp)
	{
		using MemoryStream stream = new MemoryStream(comp, 0, comp.Length, writable: false);
		using DeflateStream deflateStream = new DeflateStream(stream, CompressionMode.Decompress);
		using MemoryStream memoryStream = new MemoryStream(comp.Length * 2);
		byte[] array = new byte[8192];
		int count;
		while ((count = deflateStream.Read(array, 0, array.Length)) > 0)
		{
			memoryStream.Write(array, 0, count);
		}
		return memoryStream.ToArray();
	}

	private static float[] DecodeOpusFramed(byte[] raw, int targetFrames, int channels, int sampleRate)
	{
		if (raw.Length < 4)
		{
			return null;
		}
		EnsureOpusLoaded();
		int num = raw[0] | (raw[1] << 8);
		int num2 = ((sampleRate == 8000 || sampleRate == 12000 || sampleRate == 16000 || sampleRate == 24000 || sampleRate == 48000) ? sampleRate : 48000);
		PooledOpusDecoder pooledOpusDecoder = RentOpusDecoder(num2, channels);
		if (pooledOpusDecoder == null)
		{
			return null;
		}
		try
		{
			IntPtr handle = pooledOpusDecoder.Handle;
			int num3 = targetFrames * channels;
			float[] array = new float[num3];
			int frame_size = num2 / 50 * 6;
			float[] pktPcm = pooledOpusDecoder.PktPcm;
			byte[] array2 = pooledOpusDecoder.PktBuf;
			int num4 = 2;
			int num5 = num * channels;
			int num6 = 0;
			while (num4 + 2 <= raw.Length && num6 < num3)
			{
				int num7 = raw[num4] | (raw[num4 + 1] << 8);
				num4 += 2;
				if (num7 <= 0 || num4 + num7 > raw.Length)
				{
					break;
				}
				if (num7 > array2.Length)
				{
					array2 = (pooledOpusDecoder.PktBuf = new byte[num7]);
				}
				Buffer.BlockCopy(raw, num4, array2, 0, num7);
				num4 += num7;
				int num8 = opus_decode_float(handle, array2, num7, pktPcm, frame_size, 0);
				if (num8 <= 0)
				{
					break;
				}
				int num9 = num8 * channels;
				int num10 = 0;
				if (num5 > 0)
				{
					int num11 = Math.Min(num5, num9);
					num10 += num11;
					num5 -= num11;
				}
				int num12 = num9 - num10;
				if (num12 > 0)
				{
					int num13 = Math.Min(num12, num3 - num6);
					Array.Copy(pktPcm, num10, array, num6, num13);
					num6 += num13;
				}
			}
			return array;
		}
		finally
		{
			ReturnOpusDecoder(pooledOpusDecoder);
		}
	}

	private static float[] DecodeImaAdpcm(byte[] raw, int frames, int channels)
	{
		float[] array = new float[frames * channels];
		if (channels == 1)
		{
			int num = (short)(raw[0] | (raw[1] << 8));
			int stepIndex = Mathf.Clamp(raw[2], 0, 88);
			array[0] = (float)num / 32768f;
			int num2 = 1;
			int num3 = 4;
			while (num2 < frames && num3 < raw.Length)
			{
				byte b = raw[num3++];
				num = StepNibble(b & 0xF, num, ref stepIndex);
				array[num2++] = (float)num / 32768f;
				if (num2 < frames)
				{
					num = StepNibble((b >> 4) & 0xF, num, ref stepIndex);
					array[num2++] = (float)num / 32768f;
				}
			}
		}
		else
		{
			int num4 = (short)(raw[0] | (raw[1] << 8));
			int stepIndex2 = Mathf.Clamp(raw[2], 0, 88);
			int num5 = (short)(raw[4] | (raw[5] << 8));
			int stepIndex3 = Mathf.Clamp(raw[6], 0, 88);
			array[0] = (float)num4 / 32768f;
			array[1] = (float)num5 / 32768f;
			int i = 1;
			int num6 = 8;
			for (; i < frames; i++)
			{
				if (num6 >= raw.Length)
				{
					break;
				}
				byte num7 = raw[num6++];
				num4 = StepNibble(num7 & 0xF, num4, ref stepIndex2);
				num5 = StepNibble((num7 >> 4) & 0xF, num5, ref stepIndex3);
				array[i * 2] = (float)num4 / 32768f;
				array[i * 2 + 1] = (float)num5 / 32768f;
			}
		}
		return array;
	}

	private static int StepNibble(int nibble, int predictor, ref int stepIndex)
	{
		int num = ImaStepTable[stepIndex];
		int num2 = num >> 3;
		if ((nibble & 1) != 0)
		{
			num2 += num >> 2;
		}
		if ((nibble & 2) != 0)
		{
			num2 += num >> 1;
		}
		if ((nibble & 4) != 0)
		{
			num2 += num;
		}
		predictor = (((nibble & 8) == 0) ? (predictor + num2) : (predictor - num2));
		if (predictor > 32767)
		{
			predictor = 32767;
		}
		else if (predictor < -32768)
		{
			predictor = -32768;
		}
		stepIndex += ImaIndexTable[nibble];
		if (stepIndex < 0)
		{
			stepIndex = 0;
		}
		else if (stepIndex > 88)
		{
			stepIndex = 88;
		}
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
				try
				{
					streams[i]?.Dispose();
				}
				catch
				{
				}
				streams[i] = null;
			}
		}
		lock (opusPoolLock)
		{
			for (int j = 0; j < opusPool.Count; j++)
			{
				PooledOpusDecoder pooledOpusDecoder = opusPool[j];
				if (pooledOpusDecoder != null && pooledOpusDecoder.Handle != IntPtr.Zero)
				{
					try
					{
						opus_decoder_destroy(pooledOpusDecoder.Handle);
					}
					catch
					{
					}
					pooledOpusDecoder.Handle = IntPtr.Zero;
				}
			}
			opusPool.Clear();
		}
	}
}
