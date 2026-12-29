using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json;

// Shared source for the three clients. Only presentation strings cross this boundary.
// Each assembly loads just the tables it actually uses, once per process.
internal static partial class ExiliumLanguage
{
    public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "DestroyerAppearance", "en");

    // EFT uses ch and jp. Also accept the corresponding language tags from
    // launchers that expose region or script variants (zh-Hant, ja_JP).
    public static bool English(string culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return false;
        culture = culture.Trim();
        if (culture.Length > 2 && culture[2] != '-' && culture[2] != '_') return true;
        return !culture.StartsWith("ch", StringComparison.OrdinalIgnoreCase)
            && !culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            && !culture.StartsWith("cn", StringComparison.OrdinalIgnoreCase)
            && !culture.StartsWith("jp", StringComparison.OrdinalIgnoreCase)
            && !culture.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
    }

    private static int languageFrame = -1;
    private static volatile int mainThread;
    private static volatile bool english;
    private static volatile int revision;
    private static bool preloadSubtitles;
    internal static void Initialize(bool loadSubtitles = false)
    {
        preloadSubtitles = loadSubtitles;
        mainThread = Environment.CurrentManagedThreadId;
    }
    private static void Refresh()
    {
        if (Environment.CurrentManagedThreadId != mainThread) return;
        int frame = UnityEngine.Time.frameCount;
        if (frame == languageFrame) return;
        languageFrame = frame;
        string culture;
        try { culture = EFT.LocalizationManager.Instance?.Culture; }
        catch { return; } // Manager may be unavailable while EFT changes screens.
        if (string.IsNullOrWhiteSpace(culture)) return;
        bool next = English(culture);
        if (next == english) return;
        english = next;
        revision++;
        if (next && preloadSubtitles && !lines.IsValueCreated)
            System.Threading.Tasks.Task.Run(() => lines.Value);
    }
    public static bool Active { get { Refresh(); return english; } }
    public static int Revision { get { Refresh(); return revision; } }

    private static readonly Lazy<bool> hasFolder = new Lazy<bool>(() =>
    {
        if (Directory.Exists(Folder)) return true;
        UnityEngine.Debug.LogWarning("[ExiliumLanguage] Missing language directory " + Folder);
        return false;
    });
    private static Dictionary<string,string> Load(params string[] names)
    {
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (!hasFolder.Value) return map;
        foreach (var name in names)
        {
            try
            {
                string path = Path.Combine(Folder, name + ".json");
                if (!File.Exists(path)) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
                });
                foreach (var pair in document.RootElement.EnumerateObject())
                {
                    if (pair.Value.ValueKind != JsonValueKind.String) continue;
                    var value = pair.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) map[pair.Name] = value;
                }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ExiliumLanguage] " + name + ": " + e.Message); }
        }
        return map;
    }

    private static readonly Lazy<Dictionary<string,string>> terms = new Lazy<Dictionary<string,string>>(
        () => Load("terms-extra", "demo", "personas", "enemy-files", "official"));
    private static readonly Lazy<Dictionary<string,string>> bindings = new Lazy<Dictionary<string,string>>(() => Load("bindings"));
    private static readonly Lazy<Dictionary<string,string>> ui = new Lazy<Dictionary<string,string>>(
        () => Load("bridge", "display", "ui-50", "archive-50", "music-50"));
    private static readonly Lazy<Dictionary<string,string>> archive = new Lazy<Dictionary<string,string>>(() => Load("archive"));
    private static readonly Lazy<Dictionary<string,string>> lines = new Lazy<Dictionary<string,string>>(
        () => Load("subtitle-batch", "subtitle-batch-extra", "subtitles-base", "orders",
                   "subtitles-extra", "subtitles", "subtitles-cn-50", "subtitles-lounge-50"));
    private static Dictionary<string,string> UI => ui.Value;
    private static Dictionary<string,string> Archive => archive.Value;

    public static string Display(string value) =>
        Active && !string.IsNullOrEmpty(value) && UI.TryGetValue(value, out var text) ? text : value;
    public static string Choice(string original, string englishText) => Active ? englishText : original;
    public static string Term(string key, string original) =>
        Active && key != null && terms.Value.TryGetValue(key, out var text) ? text : original;
    // The wardrobe and bridge both accept translated names, catalog names and IDs,
    // irrespective of the current UI language. Normalize the query once per edit.
    internal static string NormalizeDollSearch(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        try { value = value.Normalize(System.Text.NormalizationForm.FormKC); }
        catch (ArgumentException) { } // An IME can deliver incomplete Unicode text.
        var result = new System.Text.StringBuilder(value.Length);
        foreach (char c in value)
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c))
                result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    internal static bool MatchesDollSearch(string normalizedQuery, string id, string originalName, string localizedName)
    {
        if (string.IsNullOrEmpty(normalizedQuery)) return true;
        bool Matches(string value) => NormalizeDollSearch(value).Contains(normalizedQuery);
        if (Matches(originalName) || Matches(id) ||
            (localizedName != originalName && Matches(localizedName))) return true;
        return (!string.IsNullOrEmpty(id) && terms.Value.TryGetValue("doll/" + id, out var englishName) && Matches(englishName))
            || (!string.IsNullOrEmpty(originalName) && UI.TryGetValue(originalName, out var alias) && Matches(alias));
    }
    public static string Clothing(string key, string original) =>
        Active && key != null && bindings.Value.TryGetValue(key, out var id) ? Term(id, Display(original)) : Display(original);
    public static string Finish(int id, string original)
    {
        if (!Active) return original;
        string key = "weapon_skin/" + id;
        return Term(terms.Value.ContainsKey(key) ? key : "weapon_part/" + id, original);
    }
    internal static string VoiceKey(string path)
    {
        path = path.Replace('\\', '/').TrimStart('/');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path.Substring(2);
        if (path.StartsWith("voices/", StringComparison.OrdinalIgnoreCase)) path = path.Substring(7);
        while (path.Contains("//")) path = path.Replace("//", "/");
        return path.TrimStart('/');
    }
    public static string Subtitle(string path, string original) =>
        Active && !string.IsNullOrEmpty(path) && lines.Value.TryGetValue(VoiceKey(path), out var text) ? text : original;

    public static string VoiceLabel(string value, string fallback)
    {
        if (!Active || String.IsNullOrEmpty(value)) return value;
        if (Archive.TryGetValue(value, out var direct)) return direct;
        if (UI.TryGetValue(value, out direct)) return direct;

        // Resolve the source key before adding the take number or the affinity suffix.
        var key = Regex.Replace(value, @"（其(\d+)）$", " · $1");
        key = key.Replace("（标准好感）","").Replace("（铭契好感）","").Replace("（标准）","").Replace("（铭契）"," (Covenant)")
            .Replace(" · 其"," · ").Replace(" · 对话"," · ").Replace(" · 铭契"," · Covenant");
        if (Archive.TryGetValue(key, out direct)) return direct;
        var variant=Regex.Match(key, @"^(.+?)( (?:\(Covenant\)|· \d+)(?: · \d+)?)$");
        if(variant.Success) {
            var stem=variant.Groups[1].Value;
            if(Archive.TryGetValue(stem,out direct) || UI.TryGetValue(stem,out direct))
                return direct+variant.Groups[2].Value;
        }
        var parts = Regex.Split(key, @"( · | / | × |、| \(|\))");
        for (int i=0; i<parts.Length; i+=2)
        {
            var part=parts[i];
            if (part.Length==0) continue;
            if (Archive.TryGetValue(part,out direct) || UI.TryGetValue(part,out direct)) parts[i]=direct;
            else {
                var m=Regex.Match(part, @"^(.+?) (\d+)$");
                if(m.Success && (Archive.TryGetValue(m.Groups[1].Value,out direct) || UI.TryGetValue(m.Groups[1].Value,out direct)))
                    parts[i]=direct+" "+m.Groups[2].Value;
            }
        }
        var result=String.Concat(parts).Replace("、",", ");
        return Regex.IsMatch(result, @"[\u3400-\u9fff]") ? fallback : result;
    }

}
