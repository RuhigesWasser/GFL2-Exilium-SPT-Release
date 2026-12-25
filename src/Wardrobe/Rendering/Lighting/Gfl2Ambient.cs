using System;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // The scene contributes a single energy measurement. All colour ratios
    // and directional coefficients stay those of the blended source probes.
    internal static class Gfl2Ambient
    {
        internal static float Luminance(SphericalHarmonicsL2 sh) =>
            sh[0,0]*.2126f+sh[1,0]*.7152f+sh[2,0]*.0722f;

        internal static void AddProbe(ref SphericalHarmonicsL2 result,float[] a,float[] b,float t,float weight)
        {
            for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                int k=9*c+j;
                result[c,j]+=(a[k]+(b[k]-a[k])*t)*weight;
            }
        }

        private static bool Finite(float x)=>!float.IsNaN(x) && !float.IsInfinity(x);
        private static float Smooth(float x)
        {
            x=Math.Max(0f,Math.Min(1f,x));
            return x*x*(3f-2f*x);
        }

        // The source path never samples the L1 screen field. Approximate its
        // dark response once, before local lamps, using each rig's EFT inputs.
        internal static float RoomEnergy(float mapped,float? localProbe,bool available,
            float interior,float openness,float white)
        {
            if(!(interior>0f) || !(openness<.35f) || !(mapped>0f) || !Finite(white) || !(white>0f))return mapped;
            float shelter=Math.Min(1f,interior)*(1f-Smooth(openness/.35f));
            float limit=Math.Max(.0001f,.016f*white);
            // Baked probes already contain occlusion. Recover their original
            // value before sky compensation, including a valid black probe.
            // With only a global sky, retain a fraction of its lower hemisphere.
            float room=localProbe.HasValue && Finite(localProbe.Value) ? Math.Min(mapped,Math.Max(0f,localProbe.Value))
                : .55f*(available?mapped:Math.Min(mapped,limit));
            // WardrobeLighting.LowLightResponse and Blend's open-sky correction.
            float gain=.23f+.77f*Smooth(room/limit);
            gain+=(1f-gain)*.72f*Math.Max(0f,openness);
            return mapped+(room*gain-mapped)*shelter;
        }

        internal static SphericalHarmonicsL2 MatchEnergy(SphericalHarmonicsL2 source,float measured,
            bool available,float openness,float indoorFloor,float interior=0f,float white=1.5f,float? localProbe=null)
            => MatchEnergy(source,measured,available,openness,indoorFloor,interior,white,localProbe,out _);

        internal static SphericalHarmonicsL2 MatchEnergy(SphericalHarmonicsL2 source,float measured,
            bool available,float openness,float indoorFloor,float interior,float white,float? localProbe,
            out SphericalHarmonicsL2 removed)
        {
            removed=default;
            float y=Luminance(source);
            if(!(y>.00001f) || float.IsInfinity(y))return default;
            if(!Finite(openness))openness=0f;
            if(!available || !Finite(measured)){
                // Missing measurements must not flash a sheltered rig to outdoor
                // brightness. A real zero reading, by contrast, stays black.
                float low=Math.Min(y,indoorFloor);
                measured=low+(y-low)*Math.Max(0f,Math.Min(1f,openness));
                available=false;
                localProbe=null;
            }
            measured=Math.Max(0f,measured);
            float gain=RoomEnergy(measured,localProbe,available,interior,openness,white)/y;
            float delta=measured/y-gain;
            if(delta>0f)
                for(int c=0;c<3;c++)for(int j=0;j<9;j++)removed[c,j]=source[c,j]*delta;
            for(int c=0;c<3;c++)for(int j=0;j<9;j++)source[c,j]*=gain;
            return source;
        }
    }
}
