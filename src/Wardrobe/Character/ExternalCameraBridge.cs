using System;
using System.Reflection;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class ExternalCameraBridge
{
	internal const string TerkoizFreecamGuid = "com.terkoiz.freecam";

	internal const string HollywoodCamGuid = "com.janky.hollywoodcam";

	private static bool installed;

	private static bool hasTerkoizFreecam;

	private static FieldInfo fcControllerInstanceField;

	private static FieldInfo fcScriptField;

	private static FieldInfo fcScriptIsActiveField;

	private static FieldInfo fcControlsToggledField;

	private static FieldInfo fcUiHiddenField;

	private static bool hasHollywoodCam;

	private static PropertyInfo hcSingletonInstanceProp;

	private static FieldInfo hcLocalPlayerField;

	private static FieldInfo hcThirdPersonEnabledField;

	private static PropertyInfo hcIsViewThirdPersonProp;

	private static int cachedStateFrame = -1;

	private static bool cachedExtFreecamActive;

	private static bool cachedExtUiHidden;

	private static bool cachedExtThirdPersonActive;

	private static bool cachedExtThirdPersonWanted;

	internal static bool IsExternalFreecamInstalled => hasTerkoizFreecam;

	internal static bool IsExternalThirdPersonInstalled => hasHollywoodCam;

	internal static bool IsExternalFreecamActive
	{
		get
		{
			if (!hasTerkoizFreecam)
			{
				return false;
			}
			EnsureFrameState();
			return cachedExtFreecamActive;
		}
	}

	internal static bool IsExternalUiHidden
	{
		get
		{
			if (!hasTerkoizFreecam)
			{
				return false;
			}
			EnsureFrameState();
			return cachedExtUiHidden;
		}
	}

	internal static bool IsExternalThirdPersonActive
	{
		get
		{
			if (!hasHollywoodCam)
			{
				return false;
			}
			EnsureFrameState();
			return cachedExtThirdPersonActive;
		}
	}

	internal static bool IsExternalThirdPersonWanted
	{
		get
		{
			if (!hasHollywoodCam)
			{
				return false;
			}
			EnsureFrameState();
			return cachedExtThirdPersonWanted;
		}
	}

	internal static bool IsAnyFreecamActive => IsExternalFreecamActive;

	internal static bool IsAnyUiHidden => IsExternalUiHidden;

	internal static void InvalidateCache()
	{
		cachedStateFrame = -1;
	}

	internal static void Install(Harmony harmony)
	{
		if (!installed && harmony != null)
		{
			installed = true;
			cachedStateFrame = -1;
			BindTerkoizFreecam(harmony);
			BindHollywoodCam(harmony);
		}
	}

	internal static void Reset()
	{
		installed = false;
		hasTerkoizFreecam = false;
		hasHollywoodCam = false;
		cachedStateFrame = -1;
		cachedExtFreecamActive = false;
		cachedExtUiHidden = false;
		cachedExtThirdPersonActive = false;
		cachedExtThirdPersonWanted = false;
		fcControllerInstanceField = null;
		fcScriptField = null;
		fcScriptIsActiveField = null;
		fcControlsToggledField = null;
		fcUiHiddenField = null;
		hcSingletonInstanceProp = null;
		hcLocalPlayerField = null;
		hcThirdPersonEnabledField = null;
		hcIsViewThirdPersonProp = null;
	}

	private static void BindTerkoizFreecam(Harmony harmony)
	{
		if (!Chainloader.PluginInfos.TryGetValue("com.terkoiz.freecam", out var value) || value?.Instance == null)
		{
			return;
		}
		try
		{
			Assembly assembly = value.Instance.GetType().Assembly;
			Type type = assembly.GetType("Terkoiz.Freecam.FreecamPlugin", throwOnError: false);
			Type type2 = assembly.GetType("Terkoiz.Freecam.FreecamController", throwOnError: false);
			Type type3 = assembly.GetType("Terkoiz.Freecam.Freecam", throwOnError: false);
			Type type4 = assembly.GetType("Terkoiz.Freecam.Patches.FreecamPatch", throwOnError: false);
			if (type == null || type2 == null || type3 == null)
			{
				return;
			}
			fcControllerInstanceField = AccessTools.Field(type, "FreecamControllerInstance");
			fcScriptField = AccessTools.Field(type2, "_freeCamScript");
			fcScriptIsActiveField = AccessTools.Field(type3, "IsActive");
			fcControlsToggledField = AccessTools.Field(type2, "_controlsToggled");
			fcUiHiddenField = AccessTools.Field(type2, "_uiHidden");
			if (fcControllerInstanceField == null || fcScriptField == null || fcScriptIsActiveField == null)
			{
				return;
			}
			if (type4 != null)
			{
				MethodInfo methodInfo = AccessTools.Method(type4, "PatchPostFix");
				if (methodInfo != null)
				{
					harmony.Patch(methodInfo, new HarmonyMethod(typeof(ExternalCameraBridge), "OnTerkoizFreecamPatchPrefix"));
				}
			}
			MethodInfo methodInfo2 = AccessTools.Method(type2, "SetPlayerToFreecamMode", new Type[1] { typeof(Player) });
			if (methodInfo2 != null)
			{
				harmony.Patch(methodInfo2, null, new HarmonyMethod(typeof(ExternalCameraBridge), "OnTerkoizEnterFreecamPostfix"));
			}
			MethodInfo methodInfo3 = AccessTools.Method(type2, "SetPlayerToFirstPersonMode", new Type[1] { typeof(Player) });
			if (methodInfo3 != null)
			{
				harmony.Patch(methodInfo3, null, new HarmonyMethod(typeof(ExternalCameraBridge), "OnTerkoizExitFreecamPostfix"));
			}
			hasTerkoizFreecam = true;
			Plugin.Log?.LogInfo("ExternalCameraBridge: Adapted Terkoiz.Freecam (v" + value.Metadata.Version?.ToString() + ") for GFL2 Wardrobe & HUD.");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("ExternalCameraBridge: Terkoiz.Freecam adaptation skipped: " + ex.GetBaseException().Message);
		}
	}

	private static void BindHollywoodCam(Harmony harmony)
	{
		if (!Chainloader.PluginInfos.TryGetValue("com.janky.hollywoodcam", out var value) || value?.Instance == null)
		{
			return;
		}
		try
		{
			Assembly assembly = value.Instance.GetType().Assembly;
			Type type = assembly.GetType("HollywoodCam.ThirdPersonView", throwOnError: false);
			Type type2 = assembly.GetType("HollywoodCam.Patches.GameWorldStartedPostfixPatch", throwOnError: false);
			if (type == null)
			{
				return;
			}
			hcSingletonInstanceProp = typeof(Singleton<>).MakeGenericType(type).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
			hcLocalPlayerField = AccessTools.Field(type, "localPlayer");
			hcThirdPersonEnabledField = AccessTools.Field(type, "_thirdPersonEnabled");
			hcIsViewThirdPersonProp = AccessTools.Property(type, "IsViewThirdPerson");
			if (type2 != null)
			{
				MethodInfo methodInfo = AccessTools.Method(type2, "Postfix", new Type[1] { typeof(GameWorld) });
				if (methodInfo != null)
				{
					harmony.Patch(methodInfo, new HarmonyMethod(typeof(ExternalCameraBridge), "OnHollywoodGameWorldStartedPrefix"));
				}
			}
			MethodInfo methodInfo2 = AccessTools.Method(type, "UpdateCamera");
			if (methodInfo2 != null)
			{
				harmony.Patch(methodInfo2, new HarmonyMethod(typeof(ExternalCameraBridge), "OnHollywoodUpdateCameraPrefix"));
			}
			MethodInfo methodInfo3 = AccessTools.Method(type, "DrawHud");
			if (methodInfo3 != null)
			{
				harmony.Patch(methodInfo3, new HarmonyMethod(typeof(ExternalCameraBridge), "OnHollywoodDrawHudPrefix"));
			}
			hasHollywoodCam = true;
			Plugin.Log?.LogInfo("ExternalCameraBridge: Adapted Janky-HollywoodCam (v" + value.Metadata.Version?.ToString() + ") for GFL2 Wardrobe & FreeCam coexistence.");
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("ExternalCameraBridge: HollywoodCam adaptation skipped: " + ex.GetBaseException().Message);
		}
	}

	private static void EnsureFrameState()
	{
		int frameCount = Time.frameCount;
		if (cachedStateFrame == frameCount)
		{
			return;
		}
		cachedStateFrame = frameCount;
		cachedExtFreecamActive = false;
		cachedExtUiHidden = false;
		cachedExtThirdPersonActive = false;
		cachedExtThirdPersonWanted = false;
		if (hasTerkoizFreecam && fcControllerInstanceField != null)
		{
			try
			{
				object value = fcControllerInstanceField.GetValue(null);
				if (value is UnityEngine.Object obj && obj != null)
				{
					object value2 = fcScriptField.GetValue(value);
					bool num = value2 is UnityEngine.Object obj2 && obj2 != null && (bool)fcScriptIsActiveField.GetValue(value2);
					bool flag = fcControlsToggledField != null && (bool)fcControlsToggledField.GetValue(value);
					cachedExtFreecamActive = num || flag;
					cachedExtUiHidden = fcUiHiddenField != null && (bool)fcUiHiddenField.GetValue(value);
				}
			}
			catch
			{
				cachedExtFreecamActive = false;
				cachedExtUiHidden = false;
			}
		}
		if (!hasHollywoodCam || !(hcSingletonInstanceProp != null))
		{
			return;
		}
		try
		{
			object value3 = hcSingletonInstanceProp.GetValue(null, null);
			if (!(value3 is UnityEngine.Object obj4) || !(obj4 != null))
			{
				return;
			}
			if (hcThirdPersonEnabledField != null)
			{
				cachedExtThirdPersonWanted = (bool)hcThirdPersonEnabledField.GetValue(value3);
			}
			Player player = ((hcLocalPlayerField != null) ? (hcLocalPlayerField.GetValue(value3) as Player) : null);
			if (player != null && player.PlayerBody != null && player.PlayerBody.PointOfView != null)
			{
				if (hcIsViewThirdPersonProp != null)
				{
					cachedExtThirdPersonActive = (bool)hcIsViewThirdPersonProp.GetValue(value3, null);
				}
				else
				{
					cachedExtThirdPersonActive = player.PlayerBody.PointOfView.Value == EPointOfView.ThirdPerson;
				}
			}
		}
		catch
		{
			cachedExtThirdPersonActive = false;
			cachedExtThirdPersonWanted = false;
		}
	}

	private static bool OnTerkoizFreecamPatchPrefix()
	{
		if (!Singleton<GameWorld>.Instantiated)
		{
			return false;
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null || instance is HideoutGameWorld || instance.MainPlayer == null)
		{
			return false;
		}
		return true;
	}

	private static bool OnHollywoodGameWorldStartedPrefix(GameWorld __0)
	{
		if (__0 == null || __0 is HideoutGameWorld || __0.MainPlayer == null)
		{
			return false;
		}
		return true;
	}

	private static bool OnHollywoodUpdateCameraPrefix()
	{
		if (IsAnyFreecamActive)
		{
			return false;
		}
		return true;
	}

	private static bool OnHollywoodDrawHudPrefix()
	{
		if (IsAnyFreecamActive || IsAnyUiHidden || WardrobeUI.IsBlockingInput())
		{
			return false;
		}
		return true;
	}

	private static void OnTerkoizEnterFreecamPostfix()
	{
		InvalidateCache();
		DestroyerAppearance.Instance?.ForceImmediateRefresh();
	}

	private static void OnTerkoizExitFreecamPostfix(object __instance, Player __0)
	{
		if (__instance != null && fcControlsToggledField != null)
		{
			try
			{
				fcControlsToggledField.SetValue(__instance, false);
			}
			catch
			{
			}
		}
		InvalidateCache();
		bool isExternalThirdPersonWanted = IsExternalThirdPersonWanted;
		bool flag = false;
		if (!isExternalThirdPersonWanted && !flag && __0 != null)
		{
			try
			{
				if (__0.PlayerBody?.PointOfView != null && __0.PlayerBody.PointOfView.Value != EPointOfView.FirstPerson)
				{
					__0.PlayerBody.PointOfView.Value = EPointOfView.FirstPerson;
					PlayerCameraController component = __0.GetComponent<PlayerCameraController>();
					if (component != null)
					{
						component.UpdatePointOfView();
					}
				}
			}
			catch
			{
			}
		}
		DestroyerAppearance.Instance?.ForceImmediateRefresh();
	}
}
