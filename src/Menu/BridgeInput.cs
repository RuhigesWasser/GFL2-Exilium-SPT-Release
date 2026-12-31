using System;
using System.Reflection;
using EFT;
using EFT.InputSystem;
using EFT.UI;
using HarmonyLib;

namespace Gfl2.MainMenu;

internal static class BridgeInput
{
	private static SchemeADeckHud _owner;

	internal static bool Held
	{
		get
		{
			if ((bool)_owner && _owner.isActiveAndEnabled && Plugin.IsBridgeActive)
			{
				return _owner.HasScreenLease;
			}
			return false;
		}
	}

	internal static void Bind(SchemeADeckHud owner)
	{
		_owner = owner;
	}

	internal static void Release(SchemeADeckHud owner)
	{
		if (_owner == owner)
		{
			_owner = null;
		}
	}

	private static bool AllowDispatch()
	{
		return !Held;
	}

	private static bool MenuCommand(ECommand __0, ref InputNode.ETranslateResult __result)
	{
		SchemeADeckHud activeHud = Plugin.ActiveHud;
		if (activeHud && activeHud.EditingDutySearch)
		{
			__result = InputNode.ETranslateResult.BlockAll;
			return false;
		}
		if (__0 == ECommand.ToggleInventory)
		{
			if ((bool)activeHud && activeHud.BlocksInventoryShortcut)
			{
				__result = InputNode.ETranslateResult.Block;
				return false;
			}
		}
		if (!Held)
		{
			return true;
		}
		if (__0 == ECommand.Escape)
		{
			_owner.BackFromModal();
		}
		__result = InputNode.ETranslateResult.BlockAll;
		return false;
	}

	internal static void Install(Harmony patch)
	{
		Type[] array = new Type[2]
		{
			typeof(MenuScreen),
			typeof(MenuTaskBar)
		};
		for (int i = 0; i < array.Length; i++)
		{
			MethodInfo method = array[i].GetMethod("TranslateCommand", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(ECommand) }, null);
			if (method != null && method.ReturnType == typeof(InputNode.ETranslateResult))
			{
				patch.Patch(method, new HarmonyMethod(typeof(BridgeInput), "MenuCommand")
				{
					priority = 800
				});
			}
		}
		MethodInfo[] methods = typeof(MainMenuShowOperation).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		foreach (MethodInfo methodInfo in methods)
		{
			ParameterInfo[] parameters = methodInfo.GetParameters();
			if (!(methodInfo.Name != "ShowScreen") && parameters.Length != 0 && !(parameters[0].ParameterType != typeof(EMenuType)) && !(methodInfo.ReturnType != typeof(void)))
			{
				patch.Patch(methodInfo, new HarmonyMethod(typeof(BridgeInput), "AllowDispatch")
				{
					priority = 800
				});
			}
		}
	}
}
