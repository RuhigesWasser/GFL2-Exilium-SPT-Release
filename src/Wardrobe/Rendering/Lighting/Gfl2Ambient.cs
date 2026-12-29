using System;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // One byref view, never shared between subjects. The probe stays in the caller's
    // storage, so Evaluate, AddDirectionalLight and writes through this view see the
    // same coefficients. Validate both directions on a private value once, not a rig.
    internal readonly ref struct ProbeRows501
    {
        private readonly Span<SphericalHarmonicsL2> probe;
        private readonly Span<float> rows;
        internal static readonly bool Direct;

        static ProbeRows501()
        {
            try
            {
                SphericalHarmonicsL2 test = default;
                var one = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref test, 1);
                if (System.Runtime.InteropServices.MemoryMarshal.AsBytes(one).Length != 27 * sizeof(float)) return;
                var raw = System.Runtime.InteropServices.MemoryMarshal.Cast<SphericalHarmonicsL2, float>(one);
                for (int i = 0; i < 27; i++) test[i / 9, i % 9] = i + 1;
                for (int i = 0; i < 27; i++) if (raw[i] != i + 1) return;
                for (int i = 0; i < 27; i++) raw[i] = -i - 0.25f;
                for (int i = 0; i < 27; i++) if (test[i / 9, i % 9] != -i - 0.25f) return;
                Direct = true;
            }
            catch (Exception) { Direct = false; }
        }

        internal ProbeRows501(ref SphericalHarmonicsL2 sh)
        {
            probe = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref sh, 1);
            rows = Direct ? System.Runtime.InteropServices.MemoryMarshal.Cast<SphericalHarmonicsL2, float>(probe) : default;
        }

        internal float this[int channel, int coefficient]
        {
            get
            {
                if (Direct && (uint)channel < 3u && (uint)coefficient < 9u)
                    return rows[9 * channel + coefficient];
                return probe[0][channel, coefficient];
            }
            set
            {
                if (Direct && (uint)channel < 3u && (uint)coefficient < 9u)
                    rows[9 * channel + coefficient] = value;
                else
                    probe[0][channel, coefficient] = value;
            }
        }
    }
    // The scene contributes a single energy measurement. All colour ratios
    // and directional coefficients stay those of the blended source probes.
    internal static class Gfl2Ambient
    {
        internal static float Luminance(SphericalHarmonicsL2 sh)
        {
            var rows = new ProbeRows501(ref sh);
            return rows[0,0]*.2126f+rows[1,0]*.7152f+rows[2,0]*.0722f;
        }

        internal static void AddProbe(ref SphericalHarmonicsL2 result,float[] a,float[] b,float t,float weight)
        {
            var resultRows=new ProbeRows501(ref result);
            for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                int k=9*c+j;
                resultRows[c,j]+=(a[k]+(b[k]-a[k])*t)*weight;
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
            var sourceRows=new ProbeRows501(ref source);
            var removedRows=new ProbeRows501(ref removed);
            if(delta>0f)
                for(int c=0;c<3;c++)for(int j=0;j<9;j++)removedRows[c,j]=sourceRows[c,j]*delta;
            for(int c=0;c<3;c++)for(int j=0;j<9;j++)sourceRows[c,j]*=gain;
            return source;
        }
    }
}
