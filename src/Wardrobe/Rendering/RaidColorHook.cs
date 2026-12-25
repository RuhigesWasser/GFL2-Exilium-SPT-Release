using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering;

[HarmonyPatch(typeof(PrismEffects), "OnRenderImageInternal")]
internal static class RaidColorHook
{
	private static void Postfix(PrismEffects __instance, Material ___m_Material)
	{
		RaidCameraColor.Active?.Observe(__instance, ___m_Material);
	}
}
