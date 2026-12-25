using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class HideoutRenderScope
{
	private struct Caller
	{
		internal bool Captured;

		internal RenderTexture Target;
	}

	internal static void Install(Harmony patches)
	{
		Type typeFromHandle = typeof(BloodOnScreen);
		FieldInfo fieldInfo = AccessTools.Field(typeFromHandle, "_duDvMap");
		MethodInfo methodInfo = AccessTools.DeclaredMethod(typeFromHandle, "OnBloodImageRendered", new Type[1] { typeof(RenderTexture) });
		MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeFromHandle, "FadeDrops", Type.EmptyTypes);
		if (fieldInfo == null || fieldInfo.FieldType != typeof(RenderTexture) || methodInfo == null || methodInfo2 == null)
		{
			Plugin.Log.LogWarning("[Bridge] Unknown hideout camera layout. Retaining native render targets.");
			return;
		}
		HarmonyMethod prefix = new HarmonyMethod(typeof(HideoutRenderScope), "Enter");
		HarmonyMethod postfix = new HarmonyMethod(typeof(HideoutRenderScope), "Restore");
		patches.Patch(methodInfo, prefix, postfix);
		patches.Patch(methodInfo2, prefix, postfix);
	}

	private static void Enter(BloodOnScreen __instance, out Caller __state)
	{
		__state = default(Caller);
		if (Singleton<GameWorld>.Instantiated)
		{
			if (!(Singleton<GameWorld>.Instance is HideoutGameWorld))
			{
				return;
			}
		}
		else if (!__instance || __instance.gameObject.scene.name != "bunker_2")
		{
			return;
		}
		__state.Target = RenderTexture.active;
		__state.Captured = true;
	}

	private static void Restore(Caller __state, RenderTexture ____duDvMap)
	{
		if (__state.Captured && (bool)____duDvMap && !(__state.Target == ____duDvMap) && RenderTexture.active == ____duDvMap)
		{
			RenderTexture.active = (__state.Target ? __state.Target : null);
		}
	}
}
