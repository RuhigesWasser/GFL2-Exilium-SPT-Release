using System;
using System.Collections.Generic;

namespace Gfl2.MainMenu
{
    /// <summary>
    /// Public, zero-dependency Extension & Interop API for external community mods and sibling GFL2 modules.
    /// External plugins can call these static methods either via direct reference or pure Reflection
    /// (Type.GetType("Gfl2.MainMenu.ElmoMainMenuApi, Gfl2MainMenuOverhaul")) without hard coupling.
    /// </summary>
    public static partial class ElmoMainMenuApi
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

        private static readonly List<CustomDeckEntry> _deckEntries = new List<CustomDeckEntry>();
        private static readonly List<CustomUtilityEntry> _utilityEntries = new List<CustomUtilityEntry>();
        private static readonly Dictionary<string, Func<string>> _sectorBadges =
            new Dictionary<string, Func<string>>(StringComparer.OrdinalIgnoreCase);

        public static event Action OnRegistryChanged;
        public static event Action<bool> OnBridgeVisibilityChanged;
        public static event Action<bool> OnHoloMapModeChanged;

        public static IReadOnlyList<CustomDeckEntry> DeckEntries => _deckEntries;
        public static IReadOnlyList<CustomUtilityEntry> UtilityEntries => _utilityEntries;

        /// <summary>
        /// Registers a custom action card into the Scheme A Command Deck / Mod Extension Dock.
        /// </summary>
        public static void RegisterDeckAction(
            string id,
            string codeTag,
            string title,
            Func<string> subtitleProvider,
            Action onClick,
            int order = 100)
        {
            if (string.IsNullOrEmpty(id) || onClick == null) return;
            _deckEntries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            _deckEntries.Add(new CustomDeckEntry
            {
                Id = id,
                CodeTag = codeTag ?? "MOD",
                Title = title ?? id,
                SubtitleProvider = subtitleProvider,
                OnClick = onClick,
                Order = order
            });
            _deckEntries.Sort((a, b) => a.Order.CompareTo(b.Order));
            NotifyRegistry();
        }

        /// <summary>
        /// Registers a utility action reachable through the top Mod/Fika button.
        /// </summary>
        public static void RegisterTopUtilityButton(
            string id,
            string label,
            Func<string> badgeProvider,
            Action onClick,
            int order = 100)
        {
            if (string.IsNullOrEmpty(id) || onClick == null) return;
            _utilityEntries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            _utilityEntries.Add(new CustomUtilityEntry
            {
                Id = id,
                Label = label ?? id,
                BadgeProvider = badgeProvider,
                OnClick = onClick,
                Order = order
            });
            _utilityEntries.Sort((a, b) => a.Order.CompareTo(b.Order));
            NotifyRegistry();
        }

        /// <summary>
        /// Registers an optional tactical badge provider for a map location ID (e.g. "bigmap", "Lighthouse", "Terminal")
        /// rendered on the 3D Holographic Sandtable sector card.
        /// </summary>
        public static void RegisterHoloSectorBadge(string locationId, Func<string> badgeProvider)
        {
            if (string.IsNullOrEmpty(locationId)) return;
            if (badgeProvider == null) _sectorBadges.Remove(locationId);
            else _sectorBadges[locationId] = badgeProvider;
            NotifyRegistry();
        }

        public static void RegisterHoloSectorBadge(string locationId, string staticBadgeText)
        {
            if (string.IsNullOrEmpty(locationId)) return;
            if (string.IsNullOrEmpty(staticBadgeText)) _sectorBadges.Remove(locationId);
            else _sectorBadges[locationId] = () => staticBadgeText;
            NotifyRegistry();
        }

        public static string TryGetSectorBadge(string locationId)
        {
            if (string.IsNullOrEmpty(locationId)) return null;
            if (_sectorBadges.TryGetValue(locationId, out var fn) && fn != null)
            {
                try { return fn(); } catch { return null; }
            }
            return null;
        }

        public static void Unregister(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            int removed = _deckEntries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            removed += _utilityEntries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            if (ReleaseMusicSlot(id)) removed++;
            if (removed > 0) NotifyRegistry();
        }

        // A faulty subscriber must not prevent later plugins from seeing a
        // transition, or unwind into EFT's screen manager.
        private static void NotifyRegistry()
        {
            var callbacks=OnRegistryChanged;
            if(callbacks==null)return;
            foreach(Action callback in callbacks.GetInvocationList())
                try { callback(); } catch(Exception ex){ Report(callback,ex); }
        }

        private static void Report(Delegate callback,Exception ex)
        {
            Plugin.Log?.LogWarning("[Bridge] Extension "+callback.Method.DeclaringType?.FullName+" failed: "+ex.Message);
        }

        private static void Notify(Action<bool> callbacks,bool value)
        {
            if(callbacks==null)return;
            foreach(Action<bool> callback in callbacks.GetInvocationList())
                try { callback(value); } catch(Exception ex){ Report(callback,ex); }
        }

        internal static void NotifyBridgeVisibility(bool visible)=>Notify(OnBridgeVisibilityChanged,visible);
        internal static void NotifyHoloMapMode(bool active)=>Notify(OnHoloMapModeChanged,active);
    }
}
