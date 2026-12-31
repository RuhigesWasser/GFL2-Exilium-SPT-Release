using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // A radiometric budget, sampled once per actor. No map, time, camera
    // exposure or albedo inputs. The local-light list never grants room fill.
    internal static class RaidRelight
    {
        internal static float Positive(float v) => v>0f && !float.IsInfinity(v) ? v : 0f;
        internal static float Unit(float v) => Math.Min(1f,Positive(v));
        internal static float Band(float a,float b,float x)
        {
            float t=Unit((x-a)/(b-a));
            return t*t*(3f-2f*t);
        }
        internal static float Y(SphericalHarmonicsL2 sh) =>
            Positive(.2126f*sh[0,0]+.7152f*sh[1,0]+.0722f*sh[2,0]);

        // A sky reading is not evidence of light in a sealed room. Conversely,
        // a local black probe cannot cancel a measured open sky (unbaked maps).
        internal static float Incident(float local,float sky,float open)
        {
            float aperture=Unit(open);
            float window=Positive(sky)*aperture;
            return Math.Max(Positive(local),window);
        }

        // A continuous toe in linear scene units. The first interval removes
        // unsupported fill. The next two restore colour and then shaping.
        internal static float Support(float y) =>
            .18f*Band(.0004f,.009f,y)+.46f*Band(.006f,.028f,y)+.36f*Band(.019f,.052f,y);

        internal static float ProbeScale(float observed,float mapped,float support)
        {
            if (!(mapped>0f))return 0f;
            // Bound compensation, never scale a measured lamp. A true zero
            // cancels every order of the probe, including its directional lobes.
            float limit=Positive(observed)*(.32f+1.02f*Unit(support));
            return Unit(limit/mapped);
        }

        internal static float Shape(float y,float open,float solar,float local,float white)
        {
            // Authored fill (.7) is a colour and upper bound, not a constant
            // minimum. Damp in direct sun and saturated lamp light, keeping
            // projected visibility out of the meter so a leaf can't flash it.
            float sky=Unit(open);
            float ceiling=.7f*Math.Min(1f,Positive(white));
            float ambient=Positive(y);
            float shaping=ambient*(1.18f+1.65f*sky)*Support(ambient);
            float fallback=sky*Positive(solar)*.056f*Band(.045f,.27f,solar);
            float amount=shaping+fallback;
            if(!(amount>0f) || !(ceiling>0f))return 0f;
            float k=1f/(1f+Positive(solar)*1.22f+Positive(local)*2.6f);
            return ceiling*(amount/(amount+ceiling))*k;
        }

        // RenderStack's neutral screen irradiance resolves below the equivalent
        // 4.1.6 field in bright shade. Correct only the measured soft component.
        // Real lamps, dark rooms and strong open sunlight require no transfer.
        internal static float AmbientTransfer(float incident,float key,float sky,float local,float white)
        {
            float w=Math.Max(.01f,Positive(white));
            float ambient=Band(.002f,.010f,Positive(incident)/w);
            float daylight=Band(.02f,.14f,Positive(key)*Unit(sky));
            float lamps=Band(.012f,.085f,Positive(local)/w);
            return 1f+.55f*ambient*(1f-daylight)*(1f-lamps);
        }

        // Measure the angle of the key to the viewing axis, not the current
        // pixel or the actor's animation. The sun/sky term is intentionally
        // independent of leaf shadows, light switches and local strobes.
        // Keep an open front-lit subject at unity. Use the calibrated soft
        // light in backlight and under cover, with a smooth shoulder above
        // the measured range. This is per camera and never feeds the meter.
        internal static float ViewEnergy(float energy,float key,float sky,float front)
        {
            float facing=Band(-.18f,.56f,front)*Band(.04f,.16f,Positive(key)*Unit(sky));
            float x=Positive(energy)*(2.5f-1.5f*facing);
            if(x<=.12f)return x;
            float excess=x-.12f;
            return .12f+.09f*excess/(excess+.09f);
        }

        // In the dorm most of the face response is indirect or from a soft
        // frontal key. In raids the much stronger moving sun can spread the
        // same transition across an entire cheek. Narrow its angular width,
        // never the albedo or the measured visibility. Keep the authored
        // width at distance, in darkness and for dominant moving lamps.
        internal static float FaceTransition(float authored,float pixels,float indirect,
            float local,float white,float definition)
        {
            if(!(authored>.032f) || authored>1f)return authored;
            float coverage=Band(28f,95f,pixels);
            float visibility=Band(.01f,.20f,indirect);
            float lamp=Band(.015f,.12f,Positive(local)/Math.Max(.01f,Positive(white)));
            float weight=Unit(definition*1.25f)*coverage*visibility*(1f-lamp);
            float limit=Math.Max(.032f,.38f*authored);
            return authored+(limit-authored)*weight;
        }

        // Preserve the chromaticity of the scene. At high confidence recover
        // some of the source probe's vertical/side modelling, at identical DC.
        internal static SphericalHarmonicsL2 Map(SphericalHarmonicsL2 host,
            SphericalHarmonicsL2 profile,float measured,float trust,bool useProfile)
        {
            float dc=Y(host);
            float gain=ProbeScale(measured,dc,trust);
            float authored=useProfile?Y(profile):0f;
            float weight=authored>.00001f?.32f*trust:0f;
            float profileScale=weight>0f?dc/authored:0f;
            if(weight==0f && gain==1f)return host;
            for(int c=0;c<3;c++)for(int j=0;j<9;j++){
                float a=host[c,j];
                float b=weight>0f?profile[c,j]*profileScale:a;
                float f=(a+(b-a)*weight)*gain;
                host[c,j]=float.IsInfinity(f)||float.IsNaN(f)?0f:f;
            }
            return host;
        }
    }
}
