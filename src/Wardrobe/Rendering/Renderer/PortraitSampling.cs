using UnityEngine;

namespace Gfl2.Destroyer
{
    // Pixel count here is for the character camera, before the Canvas samples it.
    // Never use the raid's internal resolution or an inventory tab as a quality setting.
    internal static class PortraitSampling
    {
        // 2160 is the default value already written by the previous client.
        // Other configured edges still cap the longest dimension, including manual low presets.
        internal const int Automatic = 2160;

        internal static Vector2Int Size(float width, float height, float uvWidth, float uvHeight,
            int configured, int hardwareEdge, int memoryMiB, bool multi)
        {
            float w = width / Mathf.Clamp(Mathf.Abs(uvWidth), .0625f, 1f);
            float h = height / Mathf.Clamp(Mathf.Abs(uvHeight), .0625f, 1f);
            int cap;
            float area;
            if (PerformanceProfile.Initialized)
            {
                cap = configured == Automatic ? PerformanceProfile.PortraitAutoEdge : configured;
                area = PerformanceProfile.PortraitArea;
                if (multi) area = Mathf.Min(area, PerformanceProfile.PortraitMultiArea);
            }
            else
            {
                bool high = memoryMiB >= 15000;
                bool mid = memoryMiB >= 11264;
                cap = configured == Automatic ? (high ? 4096 : mid ? 2560 : 1920) : configured;
                area = high ? 8294400f : mid ? 3686400f : 2073600f;
                if (multi) area = Mathf.Min(area, high ? 3686400f : mid ? 2304000f : 1474560f);
            }
            cap = Mathf.Min(cap, hardwareEdge > 0 ? hardwareEdge : 4096);
            float limit = Mathf.Min(cap / Mathf.Max(w,h), Mathf.Sqrt(area / (w*h)));
            float scale = Mathf.Min(2f,limit);
            int x = Mathf.Max(1,Mathf.RoundToInt(w*scale));
            int y = Mathf.Max(1,Mathf.RoundToInt(h*scale));
            return new Vector2Int(x,y);
        }
    }
}
