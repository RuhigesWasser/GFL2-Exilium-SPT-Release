using System;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT.Airdrop;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class CompassAirdropBridge
{
	internal const string PluginGuid = "com.kmyuhkyuk.GamePanelHUDCompass";

	[ThreadStatic]
	private static AirdropSynchronizableObject landing;

	private static MethodInfo getModel;

	private static FieldInfo showStatic;

	internal static void Install(Harmony harmony)
	{
		if (!Chainloader.PluginInfos.TryGetValue("com.kmyuhkyuk.GamePanelHUDCompass", out var value) || value?.Instance == null)
		{
			return;
		}
		try
		{
			InstallFor(harmony, value.Instance.GetType());
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[Echelon/Compass] " + ex.GetBaseException().Message);
		}
	}

	internal static void InstallFor(Harmony harmony, Type compass)
	{
		MethodInfo methodInfo = AccessTools.DeclaredMethod(compass, "RaycastGround", new Type[1] { typeof(AirdropSynchronizableObject) });
		if (!(methodInfo == null) && methodInfo.IsStatic && !(methodInfo.GetParameters()[0].Name != "___airdropSynchronizableObject_0") && !(AccessTools.Field(typeof(ClientAirDrop), "airdropSynchronizableObject_0") != null))
		{
			MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeof(ClientAirDrop), "CheckSurface", Type.EmptyTypes);
			Type type = compass.Assembly.GetType("GamePanelHUDCompass.Models.CompassStaticHUDModel", throwOnError: true);
			getModel = AccessTools.PropertyGetter(type, "Instance");
			showStatic = AccessTools.Field(type, "ShowStatic");
			if (methodInfo2 == null || getModel == null || showStatic == null || AccessTools.Field(typeof(ClientAirDrop), "_syncObject")?.FieldType != typeof(AirdropSynchronizableObject))
			{
				throw new MissingMemberException("Unsupported airdrop or compass binding");
			}
			harmony.Patch(methodInfo, new HarmonyMethod(typeof(CompassAirdropBridge), "PrepareMarker"));
			harmony.Patch(methodInfo2, new HarmonyMethod(typeof(CompassAirdropBridge), "BeginLanding"), null, null, new HarmonyMethod(typeof(CompassAirdropBridge), "EndLanding"), null);
		}
	}

	private static void BeginLanding(AirdropSynchronizableObject ____syncObject, out AirdropSynchronizableObject __state)
	{
		__state = landing;
		landing = ____syncObject;
	}

	private static void EndLanding(AirdropSynchronizableObject __state)
	{
		landing = __state;
	}

	private static bool PrepareMarker(ref AirdropSynchronizableObject __0)
	{
		if (__0 == null)
		{
			__0 = landing;
		}
		if ((UnityEngine.Object)(object)__0 == null)
		{
			return false;
		}
		LootableContainer componentInChildren = ((Component)(object)__0).GetComponentInChildren<LootableContainer>();
		if (componentInChildren == null || !(componentInChildren.ItemOwner?.RootItem is SearchableItem))
		{
			return false;
		}
		object obj = getModel.Invoke(null, null);
		if (obj != null)
		{
			return showStatic.GetValue(obj) is Delegate;
		}
		return false;
	}
}
