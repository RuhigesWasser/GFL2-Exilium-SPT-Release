using System;
using System.IO;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

public static partial class ExiliumLanguage
{
    static readonly Dictionary<string,string> Archive = Load("archive");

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

    static TMP_FontAsset heading, detail;
    static bool headingFailed, detailFailed;
    static TMP_FontAsset LoadBridgeFace(ref TMP_FontAsset face, ref bool failed, string file, TMP_FontAsset original)
    {
        if (face || failed) return face;
        Font source = null;
        TMP_FontAsset candidate = null;
        try {
            var path=Path.Combine(Folder,"fonts",file);
            if (!File.Exists(path)) throw new FileNotFoundException(file);
            // V4SpriteBank has already initialized the EFT TMP shader at this point.
            source=new Font(path);
            candidate=TMP_FontAsset.CreateFontAsset(source);
            if (!candidate || !candidate.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 /&.-",out string missing))
                throw new InvalidDataException("Missing menu glyphs in "+file);
            candidate.name="Exilium "+file;
            if (original) candidate.fallbackFontAssetTable=new List<TMP_FontAsset>{original};
            UnityEngine.Object.DontDestroyOnLoad(source);
            UnityEngine.Object.DontDestroyOnLoad(candidate);
            face=candidate;
            Debug.Log("[ExiliumLanguage] Menu font loaded: "+file);
        } catch (Exception ex) {
            failed=true;
            if(candidate) UnityEngine.Object.Destroy(candidate);
            if(source) UnityEngine.Object.Destroy(source);
            Debug.LogWarning("[ExiliumLanguage] Keeping current menu font: "+ex.Message);
        }
        return face;
    }

    public static TextMeshProUGUI MenuFace(TextMeshProUGUI label, bool title)
    {
        if (!label || !Active) return label;
        var face=title ? LoadBridgeFace(ref heading,ref headingFailed,"Tomorrow-Bold.ttf",label.font)
                       : LoadBridgeFace(ref detail,ref detailFailed,"BarlowSemiCondensed-SemiBold.ttf",label.font);
        if (face) {
            label.font=face;
            label.fontStyle &= ~FontStyles.Bold;
        }
        return label;
    }
    public static float MenuSpacing(float original) { return Active && heading ? 0.35f : original; }
}
