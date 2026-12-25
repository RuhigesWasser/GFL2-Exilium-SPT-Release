using System;
using System.Reflection;
using BepInEx.Logging;
using EFT;
using EFT.InputSystem;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal static class RecordPanelLink
{
	private const string Provider = "com.gfl2.demo.records";

	private static Type bridge;

	private static bool registered;

	private static readonly Func<RectTransform, Action> Attach = RecordPanel.AttachBridge;

	private static readonly Action<bool> Visibility = Visible;

	private static void Visible(bool visible)
	{
		if (!visible && RecordPanel.InBridge)
		{
			RecordPanel.Close();
		}
	}

	private static bool MenuCommand(ECommand __0, ref InputNode.ETranslateResult __result)
	{
		if (!RecordPanel.InBridge && (!RecordPanel.Closing || __0 != ECommand.Escape))
		{
			return true;
		}
		if (__0 == ECommand.Escape && RecordPanel.InBridge)
		{
			RecordPanel.Close();
		}
		__result = InputNode.ETranslateResult.BlockAll;
		return false;
	}

	private static bool AllowMenuDispatch()
	{
		return !RecordPanel.InBridge;
	}

	internal static void Connect(Harmony patch)
	{
		if (registered)
		{
			return;
		}
		bridge = Type.GetType("Gfl2.MainMenu.ElmoMainMenuApi, Gfl2MainMenuOverhaul", throwOnError: false);
		if (bridge == null)
		{
			return;
		}
		try
		{
			MethodInfo method = bridge.GetMethod("RegisterMusicEntry", BindingFlags.Static | BindingFlags.Public);
			if (method == null)
			{
				return;
			}
			object obj = method.Invoke(null, new object[2] { "com.gfl2.demo.records", Attach });
			if (!(obj is bool) || !(bool)obj)
			{
				return;
			}
			registered = true;
			Type[] array = new Type[2]
			{
				typeof(MenuScreen),
				typeof(MenuTaskBar)
			};
			for (int i = 0; i < array.Length; i++)
			{
				MethodInfo method2 = array[i].GetMethod("TranslateCommand", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(ECommand) }, null);
				if (method2?.ReturnType == typeof(InputNode.ETranslateResult))
				{
					patch.Patch(method2, new HarmonyMethod(typeof(RecordPanelLink), "MenuCommand")
					{
						priority = 800
					});
				}
			}
			MethodInfo[] methods = typeof(MainMenuShowOperation).GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				ParameterInfo[] parameters = methodInfo.GetParameters();
				if (methodInfo.Name == "ShowScreen" && methodInfo.ReturnType == typeof(void) && parameters.Length != 0 && parameters[0].ParameterType == typeof(EMenuType))
				{
					patch.Patch(methodInfo, new HarmonyMethod(typeof(RecordPanelLink), "AllowMenuDispatch"));
				}
			}
			bridge.GetEvent("OnBridgeVisibilityChanged")?.AddEventHandler(null, Visibility);
			BepInEx.Logging.Logger.CreateLogSource("Bridge records")?.LogInfo("[RecordPanel] Mounted native record control on the bridge.");
		}
		catch (Exception ex)
		{
			BepInEx.Logging.Logger.CreateLogSource("Bridge records")?.LogWarning("[RecordPanel] Bridge mount: " + ex.GetBaseException().Message);
		}
	}

	internal static void Disconnect()
	{
		RecordPanel.Close();
		if (registered)
		{
			try
			{
				bridge.GetEvent("OnBridgeVisibilityChanged")?.RemoveEventHandler(null, Visibility);
				bridge.GetMethod("Unregister")?.Invoke(null, new object[1] { "com.gfl2.demo.records" });
			}
			catch (Exception ex)
			{
				BepInEx.Logging.Logger.CreateLogSource("Bridge records")?.LogWarning("[RecordPanel] Detach: " + ex.Message);
			}
		}
		registered = false;
		bridge = null;
		BridgeRecords.Unload();
	}
}
