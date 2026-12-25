#if !CHECK_ONLY
#error Replace this compile-only contract with the corresponding generated table.
#endif
namespace Gfl2.Destroyer;

internal static class RaidRigProfile
{
    internal const int MaxWarmCue = 0;

    internal static void GazeGains(string model, out float neck, out float eye)
    {
        neck = eye = default;
    }

    internal static bool WarmEnvelope(int cue, string who, out float begin, out float peakAt,
        out float last, out float end, out float amount)
    {
        begin = peakAt = last = end = amount = default;
        return false;
    }
}
