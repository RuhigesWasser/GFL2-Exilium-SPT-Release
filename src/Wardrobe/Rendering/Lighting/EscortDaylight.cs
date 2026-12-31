using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{

    // The head receives the same indirect term via either the L1 receiver or the
    // world probe. Do not change the camera, the scene sun or its visibility mask.
    internal static class EscortDaylight
    {
        internal static bool Winter => Singleton<GameWorld>.Instantiated &&
            Singleton<GameWorld>.Instance?.SeasonsController is ISeasonsController seasons &&
            seasons.Status == ESeasonStatus.Winter;

        private static float Ramp(float value, float low, float high)
        {
            float t = Mathf.Clamp01((value - low) / (high - low));
            return t*t*(3f-2f*t);
        }

        internal static Color Evaluate(SphericalHarmonicsL2 source, Vector3 forward,
            float sun, float visible, float sky, float interior, float facing,
            float ambient, bool winter, float strength)
        {
            // Require independent evidence of both skylight and direct daylight.
            float gate = strength * Ramp(sky,.35f,.70f) * Ramp(sun,.075f,.30f)
                * Ramp(visible,.12f,.87f) * (1f-Ramp(interior,.05f,.70f))
                * (1f-Ramp(facing,-.35f,.55f));
            float y = source[0,0]*.2126f + source[1,0]*.7152f + source[2,0]*.0722f;
            if (!(gate>0f && y>.00001f && ambient>0f) || float.IsInfinity(y)) return default;

            // Preserve the authored sky tint and broad direction. Limit the first
            // band to avoid introducing a second sharp shadow on the face.
            float Channel(int c)
            {
                float first = source[c,3]*forward.x + source[c,1]*forward.y + source[c,2]*forward.z;
                return Mathf.Clamp((source[c,0]+.4f*first)/y,.55f,1.45f);
            }
            var tint = new Color(Channel(0),Channel(1),Channel(2),0f);
            float energy = Mathf.Min(.055f, Mathf.Min(ambient*1.1f, sun*(winter ? .135f : .085f)));
            float scale = gate * energy / (tint.r*.2126f+tint.g*.7152f+tint.b*.0722f);
            return scale>0f && !float.IsInfinity(scale) ? tint*scale : default;
        }

        internal static Color ForHead(SubjectEnvironment state, bool winter, float strength)
        {
            if (strength<=0f || state.IsLocal || !state.WorldInitialized ||
                !EchelonRuntime.TryGetMember(state.ProfileId, out _)) return default;
            Vector3 forward = state.Anchor.Direction(Vector3.forward).normalized;
            var sh = state.SH;
            return Evaluate(state.DaylightSource, forward, state.PaintedSun.grayscale,
                state.DirectVisibility, state.Sky, state.LastInterior, Vector3.Dot(forward,state.Direction),
                sh[0,0]*.2126f+sh[1,0]*.7152f+sh[2,0]*.0722f, winter, strength);
        }
    }
}
