using TMPro;

// The English bridge uses the same two typefaces as the P13 reference.
// Keep the original font as fallback for player names and untranslated text.
internal static partial class ExiliumLanguage
{
    private static TMP_FontAsset heading, detail;
    private static bool headingFailed, detailFailed;

    private static TMP_FontAsset BridgeFont(ref TMP_FontAsset face, ref bool failed, string file, TMP_FontAsset original)
    {
        if (failed || (face && original == face)) return face;
        face = ExiliumTypography.EnglishFont(face, file, original);
        failed = !face;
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
