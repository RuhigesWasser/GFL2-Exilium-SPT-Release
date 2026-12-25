using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.UI.Screens;
using HarmonyLib;
using JsonType;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu;

internal static class MatchmakerFlowBridge
{
	private sealed class Visit
	{
		internal MatchMakerSideSelectionScreen.RaidSideSelectionScreenController Side;

		internal RaidSettings Settings;

		internal HoloSectorNode Node;

		internal EDateTime Window;

		internal bool SideShown;

		internal MatchMakerSelectionLocationScreen.SelectionLocationScreenController Map;

		internal MatchMakerSelectionLocationScreen Screen;

		internal LocationButton Button;

		internal LocationSettings.Location Bound;

		internal float Expiry;
	}

	private static Visit _opening;

	private static Visit _visit;

	private static GameObject _banner;

	private static bool _installed;

	private static readonly FieldInfo Locked = AccessTools.Field(typeof(LocationButton), "_lockedIcon");

	private static readonly FieldInfo Accept = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_acceptButton");

	private static readonly FieldInfo Selection = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_selectedLocation");

	private static readonly MethodInfo TimeChanged = AccessTools.Method(typeof(MatchMakerSelectionLocationScreen), "UpdateSelectedTime", new Type[1] { typeof(EDateTime) });

	public static bool HasPendingSector => _visit?.Node != null;

	internal static void InstallPatches(Harmony harmony, ManualLogSource log)
	{
		try
		{
			ConstructorInfo original = AccessTools.GetDeclaredConstructors(typeof(MatchMakerSideSelectionScreen.RaidSideSelectionScreenController)).Single((ConstructorInfo c) => !c.IsStatic);
			if (Accept == null || Locked == null || Selection == null || TimeChanged == null)
			{
				throw new MissingFieldException("Native location controls");
			}
			harmony.Patch(original, null, Patch("OnSideCreated"));
			harmony.Patch(AccessTools.Method(typeof(MatchMakerSideSelectionScreen), "Show", new Type[1] { typeof(MatchMakerSideSelectionScreen.RaidSideSelectionScreenController) }), Patch("BeforeSide"), Patch("AfterSide"));
			harmony.Patch(AccessTools.Method(typeof(MatchMakerSelectionLocationScreen), "Show", new Type[1] { typeof(MatchMakerSelectionLocationScreen.SelectionLocationScreenController) }), Patch("BeforeMap"), Patch("AfterMap"));
			harmony.Patch(AccessTools.Method(typeof(LocationButton), "Show"), null, Patch("ObserveButton"));
			_installed = true;
		}
		catch (Exception ex)
		{
			log.LogWarning("[Bridge] Falling back to native map selection: " + ex);
		}
		static HarmonyMethod Patch(string name)
		{
			return new HarmonyMethod(typeof(MatchmakerFlowBridge), name);
		}
	}

	internal static bool Open(MenuScreen menu, HoloSectorNode node = null, EDateTime window = EDateTime.CURR)
	{
		if (_opening != null || !Plugin.IsBridgeActive || !BridgeNavigation.OwnsMenu(menu) || !Plugin.Controls.CanForwardNative(menu, EMenuType.Play) || (node != null && node.Locked))
		{
			return false;
		}
		Cancel();
		Visit visit = new Visit
		{
			Node = node,
			Window = window
		};
		try
		{
			if (_installed)
			{
				_opening = visit;
			}
			BridgeNavigation.Open(menu, EMenuType.Play);
			return visit.Side != null || !BridgeNavigation.OwnsMenu(menu);
		}
		finally
		{
			_opening = null;
		}
	}

	private static void ClearSelection(RaidSettings settings)
	{
		if (settings != null && !settings.isInTransition)
		{
			settings.SelectedLocation = null;
			settings.SelectedDateTime = EDateTime.CURR;
			settings.KeyId = null;
		}
	}

	private static void OnSideCreated(MatchMakerSideSelectionScreen.RaidSideSelectionScreenController __instance)
	{
		Visit opening = _opening;
		if (opening != null && opening.Side == null && __instance.RaidSettings != null && !__instance.RaidSettings.isInTransition)
		{
			opening.Side = __instance;
			opening.Settings = __instance.RaidSettings;
			opening.Expiry = Time.unscaledTime + 15f;
			_visit = opening;
		}
	}

	private static void BeforeSide(MatchMakerSideSelectionScreen.RaidSideSelectionScreenController __0)
	{
		HideBanner();
		Visit visit = _visit;
		if (visit == null)
		{
			return;
		}
		if (visit.Side != __0 || visit.Settings != __0.RaidSettings)
		{
			Cancel();
			return;
		}
		ClearSelection(visit.Settings);
		if (!visit.SideShown)
		{
			visit.Settings.Side = ESideType.Pmc;
		}
		else
		{
			visit.Node = null;
			visit.Map = null;
			visit.Screen = null;
			visit.Button = null;
			visit.Bound = null;
		}
		visit.SideShown = true;
	}

	private static void AfterSide(MatchMakerSideSelectionScreen __instance, MatchMakerSideSelectionScreen.RaidSideSelectionScreenController __0)
	{
		Visit visit = _visit;
		if (visit?.Node == null || visit.Side != __0)
		{
			return;
		}
		try
		{
			HoloSectorNode node = visit.Node;
			string text = (node.DisabledForScav ? ExiliumLanguage.Display("    ·    仅 PMC") : (node.HasAccessKeyRequirement ? ExiliumLanguage.Display("    ·    需要凭证") : ""));
			string text2 = (node.TimeChoice ? ("    /    " + ((visit.Window == EDateTime.CURR) ? ExiliumLanguage.Display("时段 Ⅰ") : ExiliumLanguage.Display("时段 Ⅱ"))) : "");
			ShowBanner(((Component)(object)__instance).transform, node.LocalizedName + text2 + text);
		}
		catch (Exception ex)
		{
			Plugin.Log.LogWarning("[Bridge] Destination label: " + ex.Message);
		}
	}

	private static void BeforeMap(MatchMakerSelectionLocationScreen __instance, MatchMakerSelectionLocationScreen.SelectionLocationScreenController __0)
	{
		HideBanner();
		Visit visit = _visit;
		if (visit == null || !visit.SideShown)
		{
			return;
		}
		if (__0.RaidSettings != visit.Settings || __0.Session != visit.Side.Session)
		{
			Cancel();
			return;
		}
		if (visit.Map != null)
		{
			ClearSelection(visit.Settings);
			visit.Node = null;
		}
		visit.Map = __0;
		visit.Button = null;
		visit.Bound = null;
		visit.Screen = null;
	}

	private static void ObserveButton(LocationButton __instance, LocationSettings.Location __0)
	{
		Visit visit = _visit;
		if (visit?.Node != null && visit.Map != null && __0 != null && !(__0.Id != visit.Node.Id) && !(__0._Id != visit.Node.MongoId))
		{
			visit.Button = __instance;
			visit.Bound = __0;
		}
	}

	private static void AfterMap(MatchMakerSelectionLocationScreen __instance, MatchMakerSelectionLocationScreen.SelectionLocationScreenController __0)
	{
		Visit visit = _visit;
		if (visit?.Node != null && visit.Map == __0)
		{
			visit.Screen = __instance;
			visit.Expiry = Time.unscaledTime + 3f;
		}
	}

	internal static void ScreenChanged(EEftScreenType next)
	{
		Visit visit = _visit;
		if (visit == null)
		{
			return;
		}
		switch (next)
		{
		case EEftScreenType.None:
		case EEftScreenType.SelectRaidSide:
		case EEftScreenType.SelectLocation:
			return;
		case EEftScreenType.MainMenu:
			if (visit.SideShown)
			{
				ClearSelection(visit.Settings);
			}
			Cancel();
			return;
		}
		HideBanner();
		visit.Node = null;
		visit.Button = null;
		visit.Bound = null;
		visit.Screen = null;
		if (next != EEftScreenType.KeyAccess && next != EEftScreenType.MapPoints && next != EEftScreenType.Insurance && next != EEftScreenType.OfflineRaid && next != EEftScreenType.MatchMakerAccept)
		{
			Cancel();
		}
	}

	internal static void Cancel()
	{
		HideBanner();
		_visit = null;
	}

	private static void HideBanner()
	{
		if ((bool)_banner)
		{
			_banner.SetActive(value: false);
		}
	}

	private static void ShowBanner(Transform parent, string text)
	{
		if ((bool)_banner && _banner.transform.parent != parent)
		{
			UnityEngine.Object.Destroy(_banner);
		}
		if (!_banner || _banner.transform.parent != parent)
		{
			_banner = new GameObject("Bridge.Destination", typeof(RectTransform), typeof(Image));
			RectTransform rectTransform = (RectTransform)_banner.transform;
			rectTransform.SetParent(parent, worldPositionStays: false);
			Vector2 vector = (rectTransform.pivot = new Vector2(0.5f, 1f));
			Vector2 anchorMin = (rectTransform.anchorMax = vector);
			rectTransform.anchorMin = anchorMin;
			rectTransform.sizeDelta = new Vector2(480f, 38f);
			rectTransform.anchoredPosition = new Vector2(0f, -88f);
			Image component = _banner.GetComponent<Image>();
			component.color = new Color(0.025f, 0.073f, 0.101f, 0.9f);
			component.raycastTarget = false;
			TextMeshProUGUI component2 = new GameObject("Site", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
			component2.transform.SetParent(rectTransform, worldPositionStays: false);
			component2.rectTransform.anchorMin = Vector2.zero;
			component2.rectTransform.anchorMax = Vector2.one;
			component2.rectTransform.sizeDelta = Vector2.zero;
			if ((bool)Plugin.CachedChineseFont)
			{
				component2.font = Plugin.CachedChineseFont;
			}
			component2.fontSize = 18f;
			component2.alignment = TextAlignmentOptions.Center;
			component2.enableWordWrapping = false;
			component2.enableAutoSizing = true;
			component2.fontSizeMin = 13f;
			component2.fontSizeMax = 18f;
			component2.raycastTarget = false;
		}
		_banner.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true).text = ExiliumLanguage.Display(ExiliumLanguage.Display("<color=#72DFEC>沙盘</color>     ") + text);
		_banner.SetActive(value: true);
	}

	internal static void Tick()
	{
		Visit v = _visit;
		if (v == null)
		{
			return;
		}
		HoloSectorNode target;
		if (!v.SideShown && Time.unscaledTime > v.Expiry)
		{
			Cancel();
		}
		else
		{
			if (v.Node == null || !(UnityEngine.Object)(object)v.Screen)
			{
				return;
			}
			if (Time.unscaledTime > v.Expiry)
			{
				Cancel();
			}
			else
			{
				if (!((Behaviour)(object)v.Screen).isActiveAndEnabled || EftScreenManager.Instance.CurrentScreenController != v.Map || !CommunityModCompatManager.Permitted(((Component)(object)v.Screen).gameObject, null))
				{
					return;
				}
				target = v.Node;
				v.Node = null;
				try
				{
					LocationButton button = v.Button;
					LocationSettings.Location bound = v.Bound;
					if (bound != null && bound.Enabled && !bound.Locked && !v.Settings.isInTransition && (bool)(UnityEngine.Object)(object)button && ((Behaviour)(object)button).isActiveAndEnabled && ((Component)(object)button).transform.IsChildOf(((Component)(object)v.Screen).transform) && CommunityModCompatManager.Permitted(((Component)(object)button).gameObject, null) && !(Locked.GetValue(button) is GameObject { activeSelf: not false }) && (v.Settings.Side != ESideType.Savage || !bound.DisabledForScav))
					{
						Toggle componentInChildren = ((Component)(object)button).GetComponentInChildren<Toggle>(includeInactive: true);
						if ((object)componentInChildren != null && componentInChildren.isActiveAndEnabled && componentInChildren.IsInteractable())
						{
							if (v.Settings.SelectedLocation != null && !Matches(target, v.Settings.SelectedLocation))
							{
								return;
							}
							button.Select(value: true);
							if (Valid())
							{
								if (target.TimeChoice && v.Window != v.Settings.SelectedDateTime && LocationSettings.Location.NightTimeAllowedLocations.Contains(bound.Id))
								{
									TimeChanged.Invoke(v.Screen, new object[1] { v.Window });
								}
								if (Valid() && (!target.TimeChoice || v.Window == v.Settings.SelectedDateTime) && Accept.GetValue(v.Screen) is DefaultUIButton { isActiveAndEnabled: not false, Interactable: not false } defaultUIButton && CommunityModCompatManager.Permitted(((Component)(object)defaultUIButton).gameObject, null))
								{
									Plugin.Log.LogInfo("[Bridge] Table confirmed by native controls: " + v.Settings.Side.ToString() + " " + v.Settings.SelectedLocation.Id + " " + v.Settings.SelectedDateTime);
									defaultUIButton.OnClick.Invoke();
								}
							}
							return;
						}
					}
					ShowBanner(((Component)(object)v.Screen).transform, target.LocalizedName + ExiliumLanguage.Display("    ·    当前身份或进度受限，请重新选图"));
				}
				catch (Exception ex)
				{
					Plugin.Log?.LogWarning("[Bridge] Keeping native map selection: " + ex);
				}
				finally
				{
					v.Screen = null;
					v.Button = null;
					v.Bound = null;
				}
			}
		}
		bool Valid()
		{
			if (v == _visit && (bool)(UnityEngine.Object)(object)v.Screen && ((Behaviour)(object)v.Screen).isActiveAndEnabled && EftScreenManager.Instance.CurrentScreenController == v.Map && v.Settings.SelectedLocation == Selection.GetValue(v.Screen) && Matches(target, v.Settings.SelectedLocation))
			{
				return !v.Settings.SelectedLocation.Locked;
			}
			return false;
		}
	}

	private static bool Matches(HoloSectorNode target, LocationSettings.Location selected)
	{
		if (selected != null)
		{
			if ((!(selected.Id == target.Id) || !(selected._Id == target.MongoId)) && (!(target.Id == "factory4_day") || !(selected.Id == "factory4_night")))
			{
				if (target.Id == "Sandbox")
				{
					return selected.Id == "Sandbox_high";
				}
				return false;
			}
			return true;
		}
		return false;
	}
}
