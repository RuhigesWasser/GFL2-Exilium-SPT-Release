using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class IconRenderScope
{
	internal static void Install(Harmony patches)
	{
		MethodInfo[] array = (from m in typeof(ItemIconCreator).BaseType?.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			where m.ReturnType == typeof(Texture2D) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(IntVec2).MakeByRefType()
			select m).ToArray();
		if (array == null || array.Length != 1)
		{
			Plugin.Log.LogWarning("[Bridge] Unrecognized icon factory. Keeping native capture.");
		}
		else
		{
			patches.Patch(array[0], null, null, new HarmonyMethod(typeof(IconRenderScope), "SaveBeforeBlit"));
		}
	}

	private static IEnumerable<CodeInstruction> SaveBeforeBlit(IEnumerable<CodeInstruction> input)
	{
		List<CodeInstruction> list = input.ToList();
		MethodInfo blit = AccessTools.Method(typeof(Graphics), "Blit", new Type[2]
		{
			typeof(Texture),
			typeof(RenderTexture)
		});
		MethodInfo method = AccessTools.PropertyGetter(typeof(RenderTexture), "active");
		MethodInfo method2 = AccessTools.PropertySetter(typeof(RenderTexture), "active");
		int num = list.FindIndex((CodeInstruction c) => c.Calls(blit));
		if (num < 2 || num + 4 >= list.Count || !list[num - 2].IsLdloc() || !list[num - 1].IsLdloc() || !list[num + 1].Calls(method) || !list[num + 2].IsStloc() || !list[num + 3].IsLdloc() || !list[num + 4].Calls(method2) || list.GetRange(num - 2, 5).Any((CodeInstruction c) => c.labels.Count != 0 || c.blocks.Count != 0))
		{
			Plugin.Log.LogWarning("[Bridge] Icon capture order changed. No instructions moved.");
			return list;
		}
		List<CodeInstruction> range = list.GetRange(num + 1, 2);
		list.RemoveRange(num + 1, 2);
		list.InsertRange(num - 2, range);
		return list;
	}
}
