using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class BridgeNavigation
{
	private sealed class PendingTab
	{
		public readonly Assembly Assembly;

		public readonly EInventoryTab Key;

		public WeakReference Controller;

		public bool ForceTab;

		public PendingTab(Assembly assembly, EInventoryTab key)
		{
			Assembly = assembly;
			Key = key;
		}
	}

	private const string WardrobeGuid = "local.gfl2.destroyerappearance";

	private static readonly FieldInfo Owner = AccessTools.Field(typeof(InventoryScreen), "ScreenController");

	private static readonly FieldInfo TabController = AccessTools.Field(typeof(Tab), "Controller");

	private static readonly FieldInfo MenuOwner = AccessTools.Field(typeof(MenuScreen), "ScreenController");

	private static bool _hooked;

	private static bool _dispatching;

	private static int _lastDispatch = -1;

	private static PendingTab _request;

	internal static bool OwnsMenu(MenuScreen screen)
	{
		if ((UnityEngine.Object)(object)screen == null || !((Behaviour)(object)screen).isActiveAndEnabled)
		{
			return false;
		}
		IScreenController<EEftScreenType> currentScreenController = EftScreenManager.Instance.CurrentScreenController;
		if (currentScreenController != null && currentScreenController.ScreenType == EEftScreenType.MainMenu)
		{
			if (!(MenuOwner == null))
			{
				return MenuOwner.GetValue(screen) == currentScreenController;
			}
			return true;
		}
		return false;
	}

	internal static void Install(Harmony harmony)
	{
		MethodInfo methodInfo = typeof(MainMenuShowOperation).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SingleOrDefault((MethodInfo m) => m.ReturnType == typeof(InventoryScreen.InventoryScreenController) && m.GetParameters().Length == 0);
		MethodInfo methodInfo2 = AccessTools.Method(typeof(InventoryScreen), "ShowWithTab", new Type[2]
		{
			typeof(EInventoryTab),
			typeof(bool)
		});
		if (methodInfo == null || methodInfo2 == null || Owner == null || TabController == null)
		{
			Plugin.Log.LogWarning("[Bridge] Inventory shortcut unavailable on this client. Using native inventory.");
			return;
		}
		harmony.Patch(methodInfo, null, new HarmonyMethod(typeof(BridgeNavigation), "CaptureController"));
		harmony.Patch(methodInfo2, new HarmonyMethod(typeof(BridgeNavigation), "ChooseInitialTab")
		{
			priority = 0
		});
		_hooked = true;
	}

	private static PendingTab WardrobeTarget()
	{
		try
		{
			if (!_hooked || !Chainloader.PluginInfos.TryGetValue("local.gfl2.destroyerappearance", out var value) || value.Instance == null || !value.Instance.isActiveAndEnabled)
			{
				return null;
			}
			Assembly assembly = value.Instance.GetType().Assembly;
			FieldInfo fieldInfo = assembly.GetType("Gfl2.Destroyer.WardrobeUI")?.GetField("TabId", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (fieldInfo == null || !fieldInfo.IsLiteral || fieldInfo.FieldType != typeof(EInventoryTab))
			{
				return null;
			}
			return new PendingTab(assembly, (EInventoryTab)Convert.ToInt32(fieldInfo.GetRawConstantValue()));
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("[Bridge] Optional wardrobe integration: " + ex.Message);
			return null;
		}
	}

	internal static void Open(MenuScreen menu, EMenuType destination, bool refit = false, EInventoryTab stashTab = EInventoryTab.Unchanged)
	{
		if (BridgeInput.Held || !Plugin.IsBridgeActive || !OwnsMenu(menu) || _dispatching || _lastDispatch == Time.frameCount)
		{
			return;
		}
		_lastDispatch = Time.frameCount;
		_dispatching = true;
		_request = null;
		try
		{
			if (destination == EMenuType.Player)
			{
				if (_hooked && (stashTab == EInventoryTab.Gear || stashTab == EInventoryTab.Notes || stashTab == EInventoryTab.Skills))
				{
					_request = new PendingTab(null, stashTab)
					{
						ForceTab = true
					};
				}
				else
				{
					_request = WardrobeTarget();
					if (_request != null)
					{
						_request.ForceTab = refit;
					}
					else if (refit)
					{
						Plugin.Log.LogInfo("[Bridge] No active refitting room provider. Opening native inventory.");
					}
				}
			}
			Plugin.Controls.ForwardNative(menu, destination);
		}
		catch (Exception ex)
		{
			_request = null;
			Plugin.Log.LogWarning("[Bridge] Menu action " + destination.ToString() + " failed: " + ex);
		}
		finally
		{
			_dispatching = false;
			if (_request?.Controller == null)
			{
				_request = null;
			}
		}
	}

	private static void CaptureController(InventoryScreen.InventoryScreenController __result)
	{
		if (!_dispatching || _request == null || _request.Controller != null || __result == null || (!(__result is InventoryScreen.LobbyInventoryScreenController) && !(__result is InventoryScreen.MatchmakingInventoryScreenController)))
		{
			return;
		}
		PendingTab request = _request;
		if (!request.ForceTab)
		{
			_request = null;
			if (__result.LastSelectedTab == request.Key)
			{
				__result.LastSelectedTab = EInventoryTab.Gear;
			}
		}
		else
		{
			request.Controller = new WeakReference(__result);
		}
	}

	internal static void ScreenChanged(EEftScreenType next)
	{
		if ((next != EEftScreenType.Inventory || _request == null || _request.Controller?.Target != EftScreenManager.Instance.CurrentScreenController) && (!_dispatching || next != EEftScreenType.None))
		{
			_request = null;
		}
	}

	internal static void Cancel()
	{
		_request = null;
	}

	private static void ChooseInitialTab(InventoryScreen __instance, ref EInventoryTab __0)
	{
		PendingTab request = _request;
		if (request == null || (UnityEngine.Object)(object)__instance == null || request.Controller == null)
		{
			return;
		}
		try
		{
			if (!(Owner.GetValue(__instance) is InventoryScreen.InventoryScreenController inventoryScreenController) || request.Controller.Target != inventoryScreenController)
			{
				return;
			}
			_request = null;
			// Show substitutes LastSelectedTab before calling ShowWithTab. An explicit
			// native shortcut must win even if the last page was Skills, Map, etc.
			if (Plugin.CfgEnableOverhaul.Value && !inventoryScreenController.InRaid && !inventoryScreenController.IsInventoryBlocked && inventoryScreenController == EftScreenManager.Instance.CurrentScreenController &&
				(request.Assembly == null || __0 == EInventoryTab.Gear || __0 == EInventoryTab.Unchanged))
			{
				IReadOnlyDictionary<EInventoryTab, Tab> tabDictionary = __instance._tabDictionary;
				if (tabDictionary == null || !tabDictionary.TryGetValue(request.Key, out var value) || value == null || !value.isActiveAndEnabled || !value.Interactable || (request.Assembly != null && (!(TabController.GetValue(value) is ITabController tabController) || tabController.GetType().Assembly != request.Assembly)))
				{
					Plugin.Log.LogInfo("[Bridge] Requested tab " + request.Key.ToString() + " unavailable. Keeping native selection.");
				}
				else
				{
					__0 = request.Key;
				}
			}
		}
		catch (Exception ex)
		{
			_request = null;
			Plugin.Log.LogWarning("[Bridge] Could not resolve the requested inventory tab: " + ex);
		}
	}
}
