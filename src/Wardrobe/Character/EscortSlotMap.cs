using System;
using System.Collections.Generic;

namespace Gfl2.Destroyer;

internal sealed class EscortSlotMap
{
	private readonly Dictionary<string, int> previous = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly Dictionary<string, int> current = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly string[] reserved = new string[5];

	internal void Clear()
	{
		previous.Clear();
		current.Clear();
	}

	internal int Get(string id)
	{
		if (!current.TryGetValue(id, out var value))
		{
			return 0;
		}
		return value;
	}

	internal void Update(List<EscortSeatRequest> members)
	{
		current.Clear();
		Array.Clear(reserved, 0, reserved.Length);
		foreach (EscortSeatRequest member in members)
		{
			int serviceSeat = member.ServiceSeat;
			if (serviceSeat > 0 && serviceSeat < reserved.Length && (reserved[serviceSeat] == null || string.CompareOrdinal(member.Id, reserved[serviceSeat]) < 0))
			{
				reserved[serviceSeat] = member.Id;
			}
		}
		for (int i = 1; i < reserved.Length; i++)
		{
			if (reserved[i] != null)
			{
				current[reserved[i]] = i;
			}
		}
		foreach (EscortSeatRequest member2 in members)
		{
			if (member2.ServiceSeat <= 0 && previous.TryGetValue(member2.Id, out var value) && reserved[value] == null)
			{
				reserved[value] = member2.Id;
				current[member2.Id] = value;
			}
		}
		foreach (EscortSeatRequest member3 in members)
		{
			if (member3.ServiceSeat <= 0 && !current.ContainsKey(member3.Id))
			{
				int num = Array.IndexOf(reserved, null, 1);
				if (num >= 0)
				{
					reserved[num] = member3.Id;
					current[member3.Id] = num;
				}
			}
		}
		previous.Clear();
		foreach (KeyValuePair<string, int> item in current)
		{
			previous.Add(item.Key, item.Value);
		}
	}
}
