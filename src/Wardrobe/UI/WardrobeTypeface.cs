using UnityEngine;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Unity UI and IMGUI cannot use a TMP atlas. Keep one regular dynamic
    // font with an explicit fallback list for both the wardrobe and raid HUD.
    internal static class WardrobeTypeface
    {
        private static Font regular;
        private static bool unavailable;
        private static bool ownsRegular;
        private static Font CreateRegularCandidate() => Font.CreateDynamicFontFromOSFont(new[] {
            "Microsoft YaHei UI", "Microsoft YaHei", "DengXian", "Microsoft JhengHei",
            "SimHei", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC", "Segoe UI Symbol", "Segoe UI", "Arial"
        }, 18);

        // Leave scene fallback selection to the ordinary first HUD/UI lookup.
        internal static Font OwnedRegular
        {
            get
            {
                if (regular || unavailable) return ownsRegular ? regular : null;
                Font candidate = null;
                try
                {
                    candidate = CreateRegularCandidate();
                    if (!CoversLabels(candidate)) return null;
                    Object.DontDestroyOnLoad(candidate);
                    regular = candidate;
                    ownsRegular = true;
                    candidate = null;
                    return regular;
                }
                finally
                {
                    if (candidate) Object.Destroy(candidate);
                }
            }
        }

        private static bool CoversLabels(Font candidate)
        {
            if (!candidate || !candidate.dynamic) return false;
            foreach (char c in "整备室翡图萨电子机护航救援Aa09")
                if (!candidate.HasCharacter(c)) return false;
            return true;
        }

        internal static Font Regular
        {
            get
            {
                if (regular || unavailable) return regular;
                ownsRegular = false;
                Font candidate = null;
                try
                {
                    candidate = CreateRegularCandidate();
                    if (CoversLabels(candidate))
                    {
                        Object.DontDestroyOnLoad(candidate);
                        ownsRegular = true;
                        return regular = candidate;
                    }
                    foreach (var loaded in Resources.FindObjectsOfTypeAll<Font>())
                    {
                        if (loaded == candidate || !CoversLabels(loaded)) continue;
                        if (candidate) Object.Destroy(candidate);
                        return regular = loaded;
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("[Wardrobe] UI font setup: " + ex.Message);
                }
                // Keep a usable OS font on systems without the optional CJK pack.
                if (candidate) Object.DontDestroyOnLoad(candidate);
                unavailable = !candidate;
                return regular = candidate;
            }
        }

        internal static Font ForLabel(string text, Font preferred, Font fallback)
        {
            if (!preferred) return fallback;
            // The condensed face is for telemetry. Do not split mixed-language
            // names and values between a Latin face and an arbitrary OS fallback.
            if (text != null)
                foreach (char c in text)
                    if (c > 127 && c != '·') return fallback ? fallback : preferred;
            return preferred;
        }
    }
}
