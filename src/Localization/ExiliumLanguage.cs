using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

public static partial class ExiliumLanguage {
    static readonly string Folder = Path.Combine(Path.GetDirectoryName(typeof(ExiliumLanguage).Assembly.Location), "en");
    static readonly Dictionary<string,string> Terms = Load("provisional","demo","personas","enemy-files","official");
    static readonly Dictionary<string,string> UI = Load("bridge","display");
    static readonly Dictionary<string,string> Lines = Load(true,"subtitle-batch","subtitle-batch.provisional","subtitles.draft","orders","subtitles.provisional","subtitles");
    static Dictionary<string,string> Load(params string[] names) => Load(false, names);
    static Dictionary<string,string> Load(bool voicePaths, params string[] names) {
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names) {
            try {
                var path = Path.Combine(Folder,name+".json");
                if (!File.Exists(path)) continue;
                var pairs = JsonConvert.DeserializeObject<Dictionary<string,string>>(File.ReadAllText(path));
                if (pairs != null) foreach(var pair in pairs)
                    if (!String.IsNullOrWhiteSpace(pair.Value)) map[voicePaths ? VoiceKey(pair.Key) : pair.Key]=pair.Value;
            } catch(Exception e) { UnityEngine.Debug.LogWarning("ExiliumLanguage: "+name+" "+e.Message); }
        }
        return map;
    }
    public static bool English(string culture) {
        // EFT 4.1.6 uses "ch". Regional Chinese locales share the existing Chinese text.
        if (string.IsNullOrWhiteSpace(culture)) return false;
        culture = culture.Trim();
        if (culture.Length == 2 || (culture.Length > 2 && (culture[2] == '-' || culture[2] == '_')))
            return !culture.StartsWith("ch", StringComparison.OrdinalIgnoreCase)
                && !culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                && !culture.StartsWith("tw", StringComparison.OrdinalIgnoreCase)
                && !culture.StartsWith("cn", StringComparison.OrdinalIgnoreCase);
        return !culture.Equals("cht", StringComparison.OrdinalIgnoreCase)
            && !culture.Equals("chs", StringComparison.OrdinalIgnoreCase);
    }
    public static bool Active {
        get { try { return English(EFT.LocalizationManager.Instance?.Culture); } catch { return false; } }
    }
    static string Find(Dictionary<string,string> data, string key, string original) {
        string s;
        return key!=null && data.TryGetValue(key,out s) && Active ? s : original;
    }
    public static string Display(string value) { return Find(UI,value,value); }
    public static string Choice(string chinese,string english) { return Active ? english : chinese; }
    public static string Term(string key,string original) { return Find(Terms,key,original); }
    public static string NormalizeDollSearch(string value) {
        if (String.IsNullOrWhiteSpace(value)) return "";
        var clean = new System.Text.StringBuilder(value.Length);
        // Search is independent of the active UI language. Fold accents and separators in names.
        // uGUI can truncate pasted text between a surrogate pair at the character limit.
        try { value = value.Normalize(System.Text.NormalizationForm.FormD); }
        catch (ArgumentException) { }
        foreach (char c in value)
            if (Char.IsLetterOrDigit(c)) clean.Append(Char.ToLowerInvariant(c));
        return clean.ToString();
    }
    public static bool MatchesDollSearch(string query,string id,string name) {
        if (String.IsNullOrEmpty(query)) return true;
        if (NormalizeDollSearch(name).Contains(query)) return true;
        if (Terms.TryGetValue("doll/"+id,out var english) && NormalizeDollSearch(english).Contains(query)) return true;
        if (name!=null && UI.TryGetValue(name,out var label) && label!=english && NormalizeDollSearch(label).Contains(query)) return true;
        if (String.IsNullOrEmpty(id)) return false;
        // The middle segment of gfl2.charolic.cn29186 is a useful alias for Krolik.
        int start = id.StartsWith("gfl2.",StringComparison.OrdinalIgnoreCase) ? 5 : 0;
        int end = id.IndexOf('.', start);
        return NormalizeDollSearch(end<0 ? id.Substring(start) : id.Substring(start,end-start)).Contains(query);
    }
    public static string Finish(int id,string original) {
        string key="weapon_skin/"+id;
        return Find(Terms,Terms.ContainsKey(key)?key:"weapon_part/"+id,original);
    }
    // Normalize both the 416 caption catalog and optional English dictionaries.
    // All comparisons remain relative to Audio/voices. Never rewrite playback paths.
    public static string VoiceKey(string path) {
        if (String.IsNullOrEmpty(path)) return "";
        path = path.Replace('\\','/').TrimStart('/');
        while (path.Contains("//")) path = path.Replace("//","/");
        while (path.StartsWith("./",StringComparison.Ordinal)) path = path.Substring(2);
        if (path.StartsWith("voices/",StringComparison.OrdinalIgnoreCase)) path = path.Substring(7);
        return path;
    }
    public static string Subtitle(string path,string original) {
        if (String.IsNullOrEmpty(path) || !Active) return original;
        string key = VoiceKey(path);
        return Lines.TryGetValue(key, out var caption) ? caption : original;
    }
    public static void StyleBridgeTool(TMPro.TextMeshProUGUI label, UnityEngine.UI.Image icon, string glyph) {
        if (!Active || !label) return;
        MenuFace(label, false);
        label.fontSizeMax = 19f;
        if (glyph != "system") return;
        // The right edge of the Settings plate slopes inward below the baseline.
        icon.rectTransform.anchoredPosition += UnityEngine.Vector2.left * 7f;
        label.rectTransform.anchoredPosition += UnityEngine.Vector2.left * 10f;
    }

    // Keep the illuminated strip, but move the seam above the baked Chinese title.
    // The existing lower Image already uses a matching blank plate.
    public static float DeployPlateFill(float original, bool top) {
        if (!Active) return original;
        const float strip = 54f / 224f;
        return top ? strip : 1f - strip;
    }

    public static void DecorateDeploy(TMPro.TextMeshProUGUI hint) {
        if (!Active || !hint) return;
        UnityEngine.GameObject panel = null;
        try {
            MenuFace(hint, false);
            hint.fontSizeMin = 16f;
            hint.fontSizeMax = 22.5f;
            hint.enableAutoSizing = true;
            // Anchoring to DirectHint also hides the heading on reconnect.
            panel = new UnityEngine.GameObject("DeployTitleEN",typeof(UnityEngine.RectTransform));
            var box = (UnityEngine.RectTransform)panel.transform;
            box.SetParent(hint.rectTransform,false);
            // Hint is (66,132,288,34) from top left. Title spans y=61..127.
            box.anchorMin = new UnityEngine.Vector2(0f,39f/34f);
            box.anchorMax = new UnityEngine.Vector2(242f/288f,105f/34f);
            box.offsetMin = box.offsetMax = UnityEngine.Vector2.zero;
            var title = panel.AddComponent<TMPro.TextMeshProUGUI>();
            title.raycastTarget = false;
            title.font = hint.font;
            title.fontStyle = TMPro.FontStyles.Bold;
            title.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
            title.enableWordWrapping = false;
            title.fontSizeMin = 28f;
            title.fontSizeMax = 48f;
            title.enableAutoSizing = true;
            title.characterSpacing = 1.5f;
            title.color = new UnityEngine.Color32(236,244,249,255);
            title.text = "DEPLOY";
            MenuFace(title,true);
        } catch (Exception e) {
            if (panel) UnityEngine.Object.Destroy(panel);
            UnityEngine.Debug.LogWarning("ExiliumLanguage deploy title: "+e.Message);
        }
    }
}
