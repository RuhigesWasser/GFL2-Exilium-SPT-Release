using System;
using System.IO;
using TMPro;
using UnityEngine;

internal static partial class ExiliumLanguage
{
    private static TMP_FontAsset heading, detail;
    private static bool headingFailed, detailFailed;

    private static TMP_FontAsset BridgeFont(ref TMP_FontAsset face, ref bool failed, string file, TMP_FontAsset original)
    {
        if (face || failed) return face;
        Font source = null;
        TMP_FontAsset candidate = null;
        try
        {
            var path = Path.Combine(Folder, "fonts", file);
            if (!File.Exists(path)) throw new FileNotFoundException(file);
            source = new Font(path);
            candidate = TMP_FontAsset.CreateFontAsset(source);
            if (!candidate || !candidate.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 /&.-", out _))
                throw new InvalidDataException("Missing glyphs in " + file);
            candidate.name = "Exilium " + file;
            if (original)
            {
                candidate.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                candidate.fallbackFontAssetTable.Add(original);
            }
            UnityEngine.Object.DontDestroyOnLoad(source);
            UnityEngine.Object.DontDestroyOnLoad(candidate);
            face = candidate;
        }
        catch (Exception e)
        {
            failed = true;
            if (candidate) UnityEngine.Object.Destroy(candidate);
            if (source) UnityEngine.Object.Destroy(source);
            Debug.LogWarning("[ExiliumLanguage] Keeping existing bridge font: " + e.Message);
        }
        return face;
    }

    internal static void MenuFace(TextMeshProUGUI label, bool title = false)
    {
        if (!Active || !label) return;
        var face = title
            ? BridgeFont(ref heading, ref headingFailed, "Tomorrow-Bold.ttf", label.font)
            : BridgeFont(ref detail, ref detailFailed, "BarlowSemiCondensed-SemiBold.ttf", label.font);
        if (!face) return;
        label.font = face;
        label.fontStyle &= ~FontStyles.Bold;
    }
}
