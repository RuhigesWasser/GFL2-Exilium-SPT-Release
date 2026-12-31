using System;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering
{
    // Per-material copies of *incident* linear light. No albedo, ambient,
    // key, shadow, range, exposure, cookie, alpha or light registry writes.
    internal static class SkinLightColour
    {
        // Called only when a receiver acquires a different lamp in this slot.
        // Native muzzle flashes may also appear in the Unity light registry.
        // Do not reject the whole weapon tree: its tactical lamp is legitimate.
        internal static int Mark(int bits,int slot,Light light)
        {
            int bit=1<<slot;
            bits&=~bit;
            if(!light || (light.type!=LightType.Point && light.type!=LightType.Spot))return bits;
            if(light.GetComponentInParent<MuzzleLight>() ||
               light.GetComponentInParent<MuzzleParticleLight>() ||
               light.GetComponentInParent<MuzzleFlash>())return bits;
            var manager=light.GetComponentInParent<MuzzleManager>();
            if(manager && manager.Light){
                var sources=manager.Light.Lights;
                if(sources!=null)for(int i=0;i<sources.Length;i++)
                    if(light==sources[i])return bits;
            }
            return bits|bit;
        }

        // Nearby can replace a real light with an instantaneous pulse.
        // Check the final occupants, not just the actor's original light set.
        internal static int Active(int bits,Light[] chosen,Vector4[] positions,int count)
        {
            int active=0;
            for(int i=0;i<count;i++){
                int bit=1<<i;
                if((bits&bit)!=0 && positions[i].w>0f && chosen[i])active|=bit;
            }
            return active;
        }

        private static float Smooth(float x)
        {
            if(!(x>0f))return 0f;
            if(x>=1f)return 1f;
            return x*x*(3f-2f*x);
        }

        // Lerp toward an equal-luminance neutral. Scaling the RGB differences
        // by one positive factor preserves hue; the Y of the input is a fixed
        // point of the interpolation. The amount is independent of intensity.
        internal static Vector4 Limit(Vector4 light)
        {
            float r=light.x,g=light.y,b=light.z;
            if(!(r>=0f && g>=0f && b>=0f))return light;
            float hi=Math.Max(r,Math.Max(g,b));
            if(!(hi>0f) || float.IsInfinity(hi))return light;
            float chroma=hi-Math.Min(r,Math.Min(g,b));
            float saturation=chroma/hi;
            if(!(saturation>.58f))return light;

            // Hue distance to red in turns. Outside the two red sectors
            // (R is largest), the cool-colour curve is already at full weight.
            float hueDistance=r==hi ? Math.Abs(g-b)/chroma*(1f/6f) : 1f/6f;
            float cap=.70f-.35f*Smooth((hueDistance-.05f)*10f);
            float excess=saturation-cap;
            if(!(excess>0f))return light;
            float drop=.40f*excess*Smooth((saturation-.58f)/.39f)*Smooth(excess/.10f);
            float y=.2126f*r+.7152f*g+.0722f*b;
            if(!(y>0f) || float.IsInfinity(y))return light;
            // Solve S' = (1-a)*chroma / ((1-a)*hi + a*Y). A smooth
            // ceiling on a keeps a pure blue lamp recognisably blue.
            float a=drop/(drop+(saturation-drop)*(y/hi));
            if(a>.25f){
                float over=a-.25f;
                a=.25f+.15f*over/(.15f+over);
            }
            light.x=r+(y-r)*a;
            light.y=g+(y-g)*a;
            light.z=b+(y-b)*a;
            return light;
        }

        // Caller owns a separate scratch array. Preserve all four entries,
        // including holes, inactive slots and W. Never reuse the input array.
        internal static Vector4[] Apply(Vector4[] input,Vector4[] scratch,int bits)
        {
            if(bits==0 || ReferenceEquals(input,scratch))return input;
            for(int i=0;i<4;i++)
                scratch[i]=(bits&(1<<i))!=0 ? Limit(input[i]) : input[i];
            return scratch;
        }
    }
}
