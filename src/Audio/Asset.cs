using System;
using System.IO;
using System.Security.Cryptography;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal sealed class Asset
{
	public int AudioId;

	public int Frames;

	public int LoopStart;

	public int Bytes;

	public int Channels;

	public bool Loop;

	public string Name;

	public string Sha256;

	public float Gain;

	[JsonIgnore]
	internal string File;

	[JsonIgnore]
	internal bool Available;

	[JsonIgnore]
	internal AudioClip NativeClip;

	[JsonIgnore]
	internal int Rate = 48000;

	internal byte[] Load()
	{
		byte[] array = System.IO.File.ReadAllBytes(File);
		if (array.Length != Bytes)
		{
			throw new InvalidDataException("Length " + AudioId);
		}
		using SHA256 sHA = SHA256.Create();
		if (!string.Equals(BitConverter.ToString(sHA.ComputeHash(array)).Replace("-", ""), Sha256, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Checksum " + AudioId);
		}
		return array;
	}

	internal int Clamp(long frame)
	{
		if (frame < 0)
		{
			return 0;
		}
		if (frame < Frames)
		{
			return (int)frame;
		}
		if (!Loop)
		{
			return Frames;
		}
		return LoopStart + (int)((frame - LoopStart) % (Frames - LoopStart));
	}
}
