using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu;

public static class ElmoMainMenuApi
{
	public sealed class CustomDeckEntry
	{
		public string Id;

		public string CodeTag;

		public string Title;

		public Func<string> SubtitleProvider;

		public Action OnClick;

		public int Order;
	}

	public sealed class CustomUtilityEntry
	{
		public string Id;

		public string Label;

		public Func<string> BadgeProvider;

		public Action OnClick;

		public int Order;
	}

	private static string musicOwner;

	private static readonly List<CustomDeckEntry> _deckEntries = new List<CustomDeckEntry>();

	private static readonly List<CustomUtilityEntry> _utilityEntries = new List<CustomUtilityEntry>();

	private static readonly Dictionary<string, Func<string>> _sectorBadges = new Dictionary<string, Func<string>>(StringComparer.OrdinalIgnoreCase);

	internal static Func<RectTransform, Action> MusicEntry { get; private set; }

	public static IReadOnlyList<CustomDeckEntry> DeckEntries => _deckEntries;

	public static IReadOnlyList<CustomUtilityEntry> UtilityEntries => _utilityEntries;

	public static event Action OnRegistryChanged;

	public static event Action<bool> OnBridgeVisibilityChanged;

	public static event Action<bool> OnHoloMapModeChanged;

	public static bool RegisterMusicEntry(string id, Func<RectTransform, Action> mount)
	{
		if (string.IsNullOrWhiteSpace(id) || mount == null)
		{
			return false;
		}
		if (musicOwner != null && !string.Equals(musicOwner, id, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (MusicEntry == mount)
		{
			return true;
		}
		musicOwner = id;
		MusicEntry = mount;
		NotifyRegistry();
		return true;
	}

	private static bool ReleaseMusicSlot(string id)
	{
		if (musicOwner == null || !string.Equals(musicOwner, id, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		musicOwner = null;
		MusicEntry = null;
		return true;
	}

	public static void RegisterDeckAction(string id, string codeTag, string title, Func<string> subtitleProvider, Action onClick, int order = 100)
	{
		if (!string.IsNullOrEmpty(id) && onClick != null)
		{
			_deckEntries.RemoveAll((CustomDeckEntry e) => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
			_deckEntries.Add(new CustomDeckEntry
			{
				Id = id,
				CodeTag = (codeTag ?? "MOD"),
				Title = (title ?? id),
				SubtitleProvider = subtitleProvider,
				OnClick = onClick,
				Order = order
			});
			_deckEntries.Sort((CustomDeckEntry a, CustomDeckEntry b) => a.Order.CompareTo(b.Order));
			NotifyRegistry();
		}
	}

	public static void RegisterTopUtilityButton(string id, string label, Func<string> badgeProvider, Action onClick, int order = 100)
	{
		if (!string.IsNullOrEmpty(id) && onClick != null)
		{
			_utilityEntries.RemoveAll((CustomUtilityEntry e) => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
			_utilityEntries.Add(new CustomUtilityEntry
			{
				Id = id,
				Label = (label ?? id),
				BadgeProvider = badgeProvider,
				OnClick = onClick,
				Order = order
			});
			_utilityEntries.Sort((CustomUtilityEntry a, CustomUtilityEntry b) => a.Order.CompareTo(b.Order));
			NotifyRegistry();
		}
	}

	public static void RegisterHoloSectorBadge(string locationId, Func<string> badgeProvider)
	{
		if (!string.IsNullOrEmpty(locationId))
		{
			if (badgeProvider == null)
			{
				_sectorBadges.Remove(locationId);
			}
			else
			{
				_sectorBadges[locationId] = badgeProvider;
			}
			NotifyRegistry();
		}
	}

	public static void RegisterHoloSectorBadge(string locationId, string staticBadgeText)
	{
		if (string.IsNullOrEmpty(locationId))
		{
			return;
		}
		if (string.IsNullOrEmpty(staticBadgeText))
		{
			_sectorBadges.Remove(locationId);
		}
		else
		{
			_sectorBadges[locationId] = () => staticBadgeText;
		}
		NotifyRegistry();
	}

	public static string TryGetSectorBadge(string locationId)
	{
		if (string.IsNullOrEmpty(locationId))
		{
			return null;
		}
		if (_sectorBadges.TryGetValue(locationId, out var value) && value != null)
		{
			try
			{
				return value();
			}
			catch
			{
				return null;
			}
		}
		return null;
	}

	public static void Unregister(string id)
	{
		if (!string.IsNullOrEmpty(id))
		{
			int num = _deckEntries.RemoveAll((CustomDeckEntry e) => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
			num += _utilityEntries.RemoveAll((CustomUtilityEntry e) => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
			if (ReleaseMusicSlot(id))
			{
				num++;
			}
			if (num > 0)
			{
				NotifyRegistry();
			}
		}
	}

	private static void NotifyRegistry()
	{
		Action onRegistryChanged = ElmoMainMenuApi.OnRegistryChanged;
		if (onRegistryChanged == null)
		{
			return;
		}
		Delegate[] invocationList = onRegistryChanged.GetInvocationList();
		for (int i = 0; i < invocationList.Length; i++)
		{
			Action action = (Action)invocationList[i];
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Report(action, ex);
			}
		}
	}

	private static void Report(Delegate callback, Exception ex)
	{
		Plugin.Log?.LogWarning("[Bridge] Extension " + callback.Method.DeclaringType?.FullName + " failed: " + ex.Message);
	}

	private static void Notify(Action<bool> callbacks, bool value)
	{
		if (callbacks == null)
		{
			return;
		}
		Delegate[] invocationList = callbacks.GetInvocationList();
		for (int i = 0; i < invocationList.Length; i++)
		{
			Action<bool> action = (Action<bool>)invocationList[i];
			try
			{
				action(value);
			}
			catch (Exception ex)
			{
				Report(action, ex);
			}
		}
	}

	internal static void NotifyBridgeVisibility(bool visible)
	{
		Notify(ElmoMainMenuApi.OnBridgeVisibilityChanged, visible);
	}

	internal static void NotifyHoloMapMode(bool active)
	{
		Notify(ElmoMainMenuApi.OnHoloMapModeChanged, active);
	}
}
