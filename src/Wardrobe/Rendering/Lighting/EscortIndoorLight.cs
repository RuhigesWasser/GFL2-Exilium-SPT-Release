using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{

    internal static class EscortIndoorLight
    {
        // In an enclosed area the screen receiver can read nearly zero while
        // the real world probe is valid. Keep both cameras on this actor's probe.
        // Separate thresholds avoid toggling at a doorway as one sky ray changes.
        internal static bool Sheltered(bool wasInside, float sky, float direct)
            => wasInside ? sky < .24f && direct < .36f : sky <= .09f && direct <= .12f;

        internal static float ScaleProbe(ref SphericalHarmonicsL2 sh)
        {
            float y = .2126f*sh[0,0] + .7152f*sh[1,0] + .0722f*sh[2,0];
            float scale = Mathf.SmoothStep(.48f, 1f, Mathf.InverseLerp(.004f, .045f, y));
            for (int c = 0; c < 3; ++c)
                for (int j = 0; j < 9; ++j)
                    sh[c,j] *= scale;
            return scale;
        }

        // Keep the authored warm key from outlining hair behind a concrete roof.
        // This only attenuates sunlight. Lamps are evaluated separately.
        internal static float HairSun(float sky, float direct)
            => Mathf.SmoothStep(.045f, 1f, Mathf.Clamp01(Mathf.Max(sky / .45f, direct / .6f)));

        internal static float HairLamp(float angularScale, float support)
        {
            // Near a ceiling light the view direction can reverse within a step.
            // Retain the beam and material response, but bound this view-only change.
            return Mathf.Lerp(.72f, .91f, support) * Mathf.Lerp(.78f, 1f, angularScale);
        }
    }
}
