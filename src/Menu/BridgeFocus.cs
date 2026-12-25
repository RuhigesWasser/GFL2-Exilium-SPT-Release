using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InputSystem;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu;

internal static class BridgeFocus
{
	private static SchemeADeckHud _hud;

	private static MenuScreen _menu;

	private static bool _performing;

	private static bool _tookCursor;

	private static bool _forced;

	private static bool _savedVisible;

	private static CursorLockMode _savedMode;

	private static int _handBack = -1;

	private static int _lastView = -1;

	private static int _installedSync;

	private static bool _syncChecked;

	private static bool OwnsMenu
	{
		get
		{
			if ((bool)_hud && _hud.isActiveAndEnabled && Plugin.IsBridgeActive)
			{
				return BridgeNavigation.OwnsMenu(_menu);
			}
			return false;
		}
	}

	private static bool Movie
	{
		get
		{
			if (_performing)
			{
				return OwnsMenu;
			}
			return false;
		}
	}

	private static bool InResidence
	{
		get
		{
			if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance is HideoutGameWorld)
			{
				EftScreenManager instance = EftScreenManager.Instance;
				if (instance == null)
				{
					return false;
				}
				return instance.CurrentScreenController?.ScreenType == EEftScreenType.BattleUI;
			}
			return false;
		}
	}

	internal static bool CanOrbit
	{
		get
		{
			if (!_forced && Application.isFocused && Plugin.CfgEnableOverhaul.Value)
			{
				return InResidence;
			}
			return false;
		}
	}

	internal static void Install(Harmony patch)
	{
		MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(MenuScreen), "ShouldLockCursor");
		if (methodInfo != null && methodInfo.ReturnType == typeof(ECursorResult))
		{
			patch.Patch(methodInfo, null, new HarmonyMethod(typeof(BridgeFocus), "MenuCursor"));
		}
		MethodInfo methodInfo2 = AccessTools.DeclaredMethod(typeof(InputManager), "Update", Type.EmptyTypes);
		if (methodInfo2 == null || AccessTools.Field(typeof(InputManager), "_shouldLockCursor")?.FieldType != typeof(ECursorResult) || AccessTools.Field(typeof(InputManager), "_forceShowCursor")?.FieldType != typeof(bool))
		{
			Plugin.Log.LogWarning("[Bridge] Native cursor contract unavailable. Keeping local focus only.");
		}
		else
		{
			patch.Patch(methodInfo2, new HarmonyMethod(typeof(BridgeFocus), "BeforeInput"), new HarmonyMethod(typeof(BridgeFocus), "AfterInput"));
		}
	}

	private static void MenuCursor(MenuScreen __instance, ref ECursorResult __result)
	{
		if ((UnityEngine.Object)(object)__instance == (UnityEngine.Object)(object)_menu && Movie && !_forced && Application.isFocused)
		{
			__result = ECursorResult.LockCursor;
		}
	}

	private static void BeforeInput(ref ECursorResult ____shouldLockCursor, bool ____forceShowCursor, out ECursorResult __state)
	{
		__state = ____shouldLockCursor;
		_forced = ____forceShowCursor;
		if (Movie && !_forced && Application.isFocused)
		{
			____shouldLockCursor = ECursorResult.LockCursor;
		}
		else if ((_performing || Time.frameCount <= _handBack) && OwnsMenu)
		{
			____shouldLockCursor = ECursorResult.ShowCursor;
		}
	}

	private static void AfterInput(ECursorResult ____shouldLockCursor, bool ____forceShowCursor, ECursorResult __state)
	{
		_forced = ____forceShowCursor;
		_lastView = ((!_forced && ____shouldLockCursor == ECursorResult.LockCursor) ? Time.frameCount : (-1));
		if (_lastView == Time.frameCount && __state == ECursorResult.ShowCursor && Cursor.visible && CanOrbit)
		{
			Cursor.visible = false;
		}
		RepairView();
	}

	private static void RepairView()
	{
		if (_lastView == Time.frameCount && !_forced && Application.isFocused && Plugin.CfgEnableOverhaul.Value && !Cursor.visible && Cursor.lockState != CursorLockMode.Locked)
		{
			Cursor.lockState = CursorLockMode.Locked;
		}
	}

	internal static void Hold(SchemeADeckHud owner, MenuScreen screen, bool performing)
	{
		if (_hud != owner)
		{
			Clear();
			_hud = owner;
			_menu = screen;
		}
		_handBack = -1;
		if (OwnsMenu)
		{
			BeginSync();
			if (performing && !_performing)
			{
				_performing = true;
				_savedVisible = Cursor.visible;
				_savedMode = Cursor.lockState;
				ApplyMovie();
			}
		}
	}

	private static void ApplyMovie()
	{
		if (Movie && !_forced && Application.isFocused)
		{
			if (Cursor.lockState != CursorLockMode.Locked)
			{
				Cursor.lockState = CursorLockMode.Locked;
			}
			if (Cursor.visible)
			{
				Cursor.visible = false;
			}
			_tookCursor = true;
		}
	}

	internal static void Late()
	{
		if (_performing)
		{
			ApplyMovie();
		}
		else
		{
			RepairView();
		}
		if (_handBack >= 0 && Time.frameCount > _handBack)
		{
			_hud = null;
			_menu = null;
			_handBack = -1;
		}
	}

	internal static void OnFocus(bool focused)
	{
		_lastView = -1;
		if (!focused)
		{
			if (_installedSync != 0 && QualitySettings.vSyncCount == _installedSync)
			{
				EndSync();
			}
			if (_tookCursor && (Cursor.lockState == CursorLockMode.Locked || !Cursor.visible))
			{
				Cursor.lockState = CursorLockMode.None;
				Cursor.visible = true;
			}
			_tookCursor = false;
		}
		else if (Movie)
		{
			BeginSync();
			ApplyMovie();
		}
	}

	internal static void Release(SchemeADeckHud owner)
	{
		if (owner != _hud)
		{
			return;
		}
		if (_performing)
		{
			_handBack = Time.frameCount + 1;
			_lastView = -1;
			if (_tookCursor && !_forced && (Cursor.lockState == CursorLockMode.Locked || !Cursor.visible))
			{
				Cursor.lockState = _savedMode;
				Cursor.visible = _savedVisible;
			}
		}
		if (!_performing)
		{
			_hud = null;
			_menu = null;
			_handBack = -1;
		}
		_performing = (_tookCursor = false);
		EndSync();
	}

	internal static void Clear()
	{
		Release(_hud);
		_hud = null;
		_menu = null;
		_handBack = -1;
	}

	internal static int Interval(double hz, int target)
	{
		if (!(hz > 0.0) || !(hz < 1000.0) || target <= 0)
		{
			return 1;
		}
		int num = Math.Max(1, Math.Min(4, (int)Math.Round(hz / (double)target)));
		if (!(Math.Abs(hz / (double)num - (double)target) <= (double)target * 0.012))
		{
			return 1;
		}
		return num;
	}

	private static void BeginSync()
	{
		if (!_syncChecked && Application.isFocused)
		{
			_syncChecked = true;
			if (QualitySettings.vSyncCount == 0)
			{
				_installedSync = (QualitySettings.vSyncCount = Interval(Screen.currentResolution.refreshRateRatio.value, Application.targetFrameRate));
			}
		}
	}

	private static void EndSync()
	{
		if (_installedSync != 0 && QualitySettings.vSyncCount == _installedSync)
		{
			QualitySettings.vSyncCount = 0;
		}
		_syncChecked = false;
		_installedSync = 0;
	}
}
