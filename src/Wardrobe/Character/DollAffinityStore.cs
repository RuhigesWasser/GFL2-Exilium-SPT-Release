using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class DollAffinityStore
{
	internal const string CommanderCharId = "gfl2.commandermale.cn29186";

	internal static readonly DollAffinityStore Instance = new DollAffinityStore();

	internal static bool IsPlayableDollId(string charId)
	{
		if (!string.IsNullOrEmpty(charId) && !string.Equals(charId, "gfl2.commandermale.cn29186", StringComparison.Ordinal))
		{
			return !charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal);
		}
		return false;
	}

	internal int GetLevel(string id)
	{
		return 1;
	}

	internal int GetXp(string id)
	{
		return 0;
	}

	internal bool IsVowed(string id)
	{
		return false;
	}

	internal bool IsHighAffinity(string id)
	{
		return false;
	}

	internal void GetLevelProgress(string id, out int level, out int xp, out int need, out float n, out bool vowed)
	{
		level = 1;
		xp = 0;
		need = 200;
		n = 0f;
		vowed = false;
	}

	internal static string DescribeLevel(int level, bool vowed = false)
	{
		switch (Mathf.Clamp(level, 1, 5))
		{
		case 1:
			return "Lv.1 · 初识同僚";
		case 2:
			return "Lv.2 · 可靠战友";
		case 3:
			return "Lv.3 · 默契搭档";
		case 4:
			return "Lv.4 · 深度信赖（高好感）";
		default:
			if (!vowed)
			{
				return "Lv.5 · 满额契合（可缔结铭契）";
			}
			return "Lv.5 · 唯一铭契（已缔约）";
		}
	}

	internal static string ShortBadge(int level)
	{
		int num = Mathf.Clamp(level, 1, 5);
		if (num < 4)
		{
			return "Lv." + num + " 标准";
		}
		return "Lv." + num + " 铭契";
	}

	internal SquadAffinityState EvaluateSquadConsistency(IList<string> dollCharIds)
	{
		if (dollCharIds == null || dollCharIds.Count == 0)
		{
			return SquadAffinityState.None;
		}
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < dollCharIds.Count; i++)
		{
			string text = dollCharIds[i];
			if (IsPlayableDollId(text))
			{
				if (IsHighAffinity(text))
				{
					num++;
				}
				else
				{
					num2++;
				}
			}
		}
		if (num == 0 && num2 == 0)
		{
			return SquadAffinityState.None;
		}
		if (num > 0 && num2 == 0)
		{
			return SquadAffinityState.AllHigh;
		}
		if (num2 > 0 && num == 0)
		{
			return SquadAffinityState.AllLow;
		}
		return SquadAffinityState.MixedMismatch;
	}
}
