using System;
using HarmonyLib;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

[HarmonyPatch(typeof(HBAO), "RenderHBAO")]
internal static class BufferedOcclusion
{
	private struct Previous
	{
		internal HBAO Owner;

		internal CommandBuffer Commands;
	}

	[ThreadStatic]
	internal static HBAO Owner;

	[ThreadStatic]
	internal static CommandBuffer Commands;

	private static void Prefix(HBAO __instance, bool ___useTriangleBlit, CommandBuffer ____cmdBuf, out Previous __state)
	{
		__state = new Previous
		{
			Owner = Owner,
			Commands = Commands
		};
		Owner = __instance;
		Commands = (___useTriangleBlit ? ____cmdBuf : null);
	}

	private static void Finalizer(Previous __state)
	{
		Owner = __state.Owner;
		Commands = __state.Commands;
	}
}
