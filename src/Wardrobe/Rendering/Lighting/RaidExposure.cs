using System;

namespace Gfl2.Destroyer.Rendering
{
    internal static class RaidExposure
    {
        // RenderStack can move the 74% crossing far below the studio white.
        // Adapt only dark-range response, not the energy of sky or local lights.
        internal static float ResponseWhite(float studio,float knee)
        {
            return knee>.01f ? Math.Min(studio,Math.Max(.35f,2.2f*knee)) : studio;
        }

        // Shared/Blend.hlsl PSMeter samples a strip ending at 2.0. The shader
        // decodes its input with the sRGB transfer function in Gamma projects.
        private static readonly float GammaEnd=(float)Math.Pow((2.0+.055)/1.055,2.4);

        internal static bool TryResolve(float knee,float measuredWhite,bool gamma,out float white)
        {
            // A zero second channel means that the 96% crossing is outside the
            // strip. Keep the observed 74% crossing and bound only the white point.
            float end=gamma?GammaEnd:2f;
            white=measuredWhite==0f?end:measuredWhite;
            return knee>0f && white>knee+.0001f && white<=end+.0001f;
        }
    }
}
