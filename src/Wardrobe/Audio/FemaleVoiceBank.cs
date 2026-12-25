using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class FemaleVoiceBank : IDisposable
{
	[Serializable]
	private sealed class Index
	{
		public int version;

		public long bytes;

		public Entry[] entries;
	}

	[Serializable]
	internal sealed class Entry
	{
		public string name;

		public string[] events;

		public long offset;

		public int frames;

		public int rate;

		public int channels;
	}

	private readonly Dictionary<string, Dictionary<string, Entry>> byEvent = new Dictionary<string, Dictionary<string, Entry>>();

	private readonly Dictionary<string, List<Entry>> choices = new Dictionary<string, List<Entry>>();

	private readonly FileStream pcm;

	private static readonly string[] CleanBreathSprint = new string[4] { "bear2_breath_sprint", "bear1_breath_sprint", "usec1_breath_sprint_01", "usec6_breath_sprint" };

	private static readonly string[] CleanBreathHurt = new string[2] { "usec1_breath_hurt_01", "Vitaly_brath_hurt" };

	private static readonly string[] CleanBreathDeath = new string[3] { "bear2_breath_death", "bear1_breath_death", "Vitaly_breath_death" };

	private static readonly string[] CleanBreathOk = new string[4] { "usec2_breath_ok", "usec4_breath_ok", "bear1_breath_ok", "usec6_breath_ok" };

	internal FemaleVoiceBank(string directory)
	{
		Index index = JsonConvert.DeserializeObject<Index>(File.ReadAllText(Path.Combine(directory, "native-female.json")));
		string text = Path.Combine(directory, "native-female.pcm");
		if (index == null || index.version != 1 || index.entries == null || index.entries.Length == 0 || new FileInfo(text).Length != index.bytes)
		{
			throw new InvalidDataException("Incomplete female PMC audio bank");
		}
		Entry[] entries = index.entries;
		foreach (Entry entry in entries)
		{
			if (entry == null || string.IsNullOrEmpty(entry.name) || entry.frames < 1 || entry.rate < 8000 || entry.rate > 96000 || entry.channels < 1 || entry.channels > 2 || entry.offset < 0 || entry.offset + 2L * (long)entry.frames * entry.channels > index.bytes || entry.events == null || entry.events.Length == 0)
			{
				throw new InvalidDataException("Invalid female voice record");
			}
			string[] events = entry.events;
			foreach (string key in events)
			{
				if (!byEvent.TryGetValue(key, out var value))
				{
					value = (byEvent[key] = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase));
					choices[key] = new List<Entry>();
				}
				value.Add(entry.name, entry);
				choices[key].Add(entry);
			}
		}
		pcm = new FileStream(text, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
	}

	private static string FallbackEvent(string trigger)
	{
		switch (trigger)
		{
		case "LocateHostiles":
		case "LowKarmaAttack":
		case "Toxic":
		case "Provocation":
		case "OnSwitchToMeleeWeapon":
			return "OnFight";
		case "UnderFire":
			return "GetInCover";
		case "StartHeal":
			return "HurtLight";
		case "Greetings":
			return "Cooperation";
		case "Warning":
		case "Mine":
			return "Stop";
		case "MumblePhrase":
			return "OnMutter";
		case "OnWeaponMisfired":
			return "OnWeaponJammed";
		default:
			return null;
		}
	}

	private Entry ResolveCleanBreath(Dictionary<string, Entry> names, TaggedClip original)
	{
		string text = ((original?.Clip != null) ? original.Clip.name : string.Empty);
		string text2 = text.ToLowerInvariant();
		string[] array = (text2.Contains("sprint") ? CleanBreathSprint : ((!text2.Contains("death") && !text2.Contains("agony")) ? ((!text2.Contains("hurt") && !text2.Contains("heavy") && !text2.Contains("cough") && !text2.Contains("caugh")) ? CleanBreathOk : CleanBreathHurt) : CleanBreathDeath));
		for (int i = 0; i < array.Length; i++)
		{
			if (string.Equals(array[i], text, StringComparison.OrdinalIgnoreCase) && names.TryGetValue(array[i], out var value))
			{
				return value;
			}
		}
		uint num = (uint)(original?.NetId ?? 0);
		if (num == 0 && !string.IsNullOrEmpty(text))
		{
			num = (uint)text.GetHashCode();
		}
		for (int j = 0; j < array.Length; j++)
		{
			string key = array[(uint)((int)num + j) % (uint)array.Length];
			if (names.TryGetValue(key, out var value2))
			{
				return value2;
			}
		}
		string[] cleanBreathOk = CleanBreathOk;
		foreach (string key2 in cleanBreathOk)
		{
			if (names.TryGetValue(key2, out var value3))
			{
				return value3;
			}
		}
		return null;
	}

	internal Entry Resolve(string trigger, TaggedClip original)
	{
		if (!byEvent.TryGetValue(trigger, out var value))
		{
			string text = FallbackEvent(trigger);
			if (text == null || !byEvent.TryGetValue(text, out value))
			{
				return null;
			}
			trigger = text;
		}
		if (string.Equals(trigger, "OnBreath", StringComparison.Ordinal))
		{
			Entry entry = ResolveCleanBreath(value, original);
			if (entry != null)
			{
				return entry;
			}
		}
		if (original.Clip != null && value.TryGetValue(original.Clip.name, out var value2))
		{
			return value2;
		}
		List<Entry> list = choices[trigger];
		return list[(int)((uint)original.NetId % (uint)list.Count)];
	}

	internal AudioClip Read(Entry e, int maxDurationSec = 0)
	{
		int num = e.frames;
		bool flag = false;
		if (maxDurationSec > 0 && num > e.rate * maxDurationSec)
		{
			num = e.rate * maxDurationSec;
			flag = true;
		}
		byte[] array = new byte[checked(num * e.channels * 2)];
		pcm.Position = e.offset;
		int num2;
		for (int i = 0; i < array.Length; i += num2)
		{
			num2 = pcm.Read(array, i, array.Length - i);
			if (num2 <= 0)
			{
				throw new EndOfStreamException("Incomplete female voice sample");
			}
		}
		if (flag)
		{
			int num3 = Math.Min(num / 4, Math.Max(1, e.rate / 8));
			int num4 = num - num3;
			for (int j = 0; j < num3; j++)
			{
				float num5 = 1f - (float)(j + 1) / (float)num3;
				int num6 = (num4 + j) * e.channels;
				for (int k = 0; k < e.channels; k++)
				{
					int num7 = (num6 + k) * 2;
					short num8 = (short)Mathf.RoundToInt((float)(short)(array[num7] | (array[num7 + 1] << 8)) * num5);
					array[num7] = (byte)(num8 & 0xFF);
					array[num7 + 1] = (byte)((num8 >> 8) & 0xFF);
				}
			}
		}
		return CharacterAudio.CreatePcm("PMC female " + e.name, array, e.channels, e.rate);
	}

	public void Dispose()
	{
		pcm.Dispose();
	}
}
