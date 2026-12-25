#pragma warning disable 0169, 0414, 0649
using System;
using BepInEx.Configuration;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Standard BepInEx ConfigurationManager metadata class matched by field name via reflection.
    /// Keeps F12 presentation rich without adding a compile-time dependency on ConfigurationManager.dll.
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? Browsable;
        public string Category;
        public Action<ConfigEntryBase> CustomDrawer;
        public string Description;
        public string DispName;
        public bool? HideDefaultButton;
        public bool? HideSettingName;
        public bool? IsAdvanced;
        public int? Order;
        public bool? ReadOnly;
    }
}
