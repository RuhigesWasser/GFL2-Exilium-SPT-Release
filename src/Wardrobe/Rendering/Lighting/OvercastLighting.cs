namespace Gfl2.Destroyer.Rendering
{
    // All radiance and irradiance inputs here are linear EFT measurements.
    // They do not depend on the character's albedo or on the observer's exposure.
    internal static class OvercastLighting
    {
        private static float Smooth(float a, float b, float x)
        {
            if (!(x > a)) return 0f;
            if (x >= b) return 1f;
            float t = (x - a) / (b - a);
            return t * t * (3f - 2f * t);
        }

        // A cloud removes the key, not the sky. Don't use DirectBudget (occluded
        // sunlight + local lamps), or use a bright indoor floor as sky evidence.
        internal static float Measure(float skyDc, float open, float interior, float key)
        {
            if (!(skyDc > 0f) || float.IsInfinity(skyDc) || !(key >= 0f) ||
                !(interior >= 0f && interior < 1f) || !(open > 0f && open <= 1f)) return 0f;
            return Smooth(.012f, .045f, skyDc) * Smooth(.15f, .72f, open) *
                   (1f - interior) * (1f - Smooth(.035f, .21f, key));
        }

        // Calibrated map only. At full sky exposure the metal/cloth response is
        // relative to measured irradiance, not to the raw HDR wetness coefficient.
        // Retain extinction at zero, bound the response and do not scale local HDR.
        internal static float MapGain(float wet, float probeGain, float receiverGain, float sky)
        {
            if (!(wet > 0f) || float.IsInfinity(wet)) return 0f;
            float raw = wet * probeGain;
            if (!(sky > 0f) || !(receiverGain > 0f)) return raw;
            float calibrated = 1.55f * (wet / (wet + .018f));
            float target = calibrated / receiverGain;
            return target > raw ? raw + (target - raw) * sky : raw;
        }

        internal static float Support(float lowLight, float sky)
        {
            return lowLight + (1f - lowLight) * sky;
        }
    }
}
