using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

[HarmonyPatch(typeof(HBAO_Core), "GetFinalPass")]
internal static class CharacterOcclusionHook
{
	private static readonly List<NativeLayer> receivers = new List<NativeLayer>();

	internal static void Register(NativeLayer l)
	{
		if (!receivers.Contains(l))
		{
			receivers.Add(l);
		}
	}

	internal static void Remove(NativeLayer l)
	{
		receivers.Remove(l);
	}

	private static void Postfix(HBAO_Core __instance, Camera ____hbaoCamera, Material ____hbaoMaterial)
	{
		if (____hbaoCamera == null || ____hbaoMaterial == null)
		{
			return;
		}
		CommandBuffer queue = ((__instance == BufferedOcclusion.Owner) ? BufferedOcclusion.Commands : null);
		foreach (NativeLayer receiver in receivers)
		{
			receiver.ProtectSurfaceAO(____hbaoCamera, ____hbaoMaterial, queue);
		}
	}
}
