using System;
using System.Collections.Generic;
using BepInEx.Configuration;

internal static partial class ExiliumLanguage
{
    // F12 reads public fields on tags named ConfigurationManagerAttributes each time
    // the window opens. Null fields preserve the plugin's original metadata.
    private sealed class ConfigurationManagerAttributes
    {
        internal string section, key;
        public string Description;
        public string Category;
        public string DispName;

        internal void Apply(bool english)
        {
            Description = Category = DispName = null;
            if (!english) return;
            var text = settings.Value;
            text.TryGetValue(section + "/" + key, out Description);
            text.TryGetValue("section/" + section, out Category);
            text.TryGetValue("label/" + section + "/" + key, out DispName);
        }
    }

    private static readonly Lazy<Dictionary<string, string>> settings =
        new Lazy<Dictionary<string, string>>(() => Load("config-50"));
    private static readonly List<ConfigurationManagerAttributes> configLabels = new List<ConfigurationManagerAttributes>();
    private static bool configEnglish;

    // The game initializes its locale after plugin binding. Update only the
    // presentation tags when that locale changes, leaving saved keys intact.
    internal static void RefreshSettings()
    {
        bool next = Active;
        if (next == configEnglish) return;
        configEnglish = next;
        foreach (var label in configLabels) label.Apply(next);
    }

    internal static ConfigEntry<T> BindLocalized<T>(this ConfigFile file, string section, string key, T value, string description) =>
        file.BindLocalized(section, key, value, new ConfigDescription(description));

    internal static ConfigEntry<T> BindLocalized<T>(this ConfigFile file, string section, string key, T value, ConfigDescription description)
    {
        if (file.TryGetEntry<T>(section, key, out var existing)) return existing;
        description ??= ConfigDescription.Empty;
        var label = new ConfigurationManagerAttributes { section = section, key = key };
        label.Apply(configEnglish);
        var original = description.Tags ?? Array.Empty<object>();
        var tags = new object[original.Length + 1];
        original.CopyTo(tags, 0);
        tags[original.Length] = label;
        var entry = file.Bind(section, key, value, new ConfigDescription(description.Description, description.AcceptableValues, tags));
        configLabels.Add(label);
        return entry;
    }
}
