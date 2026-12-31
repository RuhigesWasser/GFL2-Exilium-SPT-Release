using System.Runtime.CompilerServices;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering
{
    // Measure incident daylight, never the current framebuffer or the
    // instantaneous shadow at one bone. Leaves must not pump the entire rig.
    internal static class DaylightResponse
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float Strength(SubjectEnvironment scene)
        {
            if(!RaidWorldReady.IsBattleRaid || scene==null)return 0f;
            float white=Mathf.Max(.01f,scene.ReferenceWhite);
            float solar=RaidRelight.Positive(scene.MainColor.grayscale)/white;
            float open=RaidRelight.Band(.18f,.70f,scene.Sky);
            float key=RaidRelight.Band(.055f,.192f,solar)*RaidRelight.Band(.085f,.46f,scene.Direction.y);
            float indirect=RaidRelight.Band(.085f,.36f,scene.IndirectSupport);
            float lamps=1f-RaidRelight.Band(.012f,.130f,RaidRelight.Positive(scene.LocalBudget)/white);
            return key*open*indirect*lamps*RaidRelight.Unit(BattleLighting.Definition*1.25f);
        }

        // The face dose is paired with the authored shadow field.
        // Hair and cloth are resolved per pixel from receiver albedo.
        internal static float MaterialKey(NativeLibrary.Surface part,bool face,float weight)
        {
            if(weight<=0f || part.IsEye || part.Glint || part.IsPhysicalAccessory)return 1f;
            if(face)return 1f-.300f*weight;
            if(part.UsesStocking)return 1f-.065f*weight;
            if(part.UsesBodySkin)return 1f-.115f*weight;
            return 1f;
        }

        // The face LUT is angular. Preserve the sign of the light in the
        // actor's horizontal frame, including a true on-axis zero. Do not
        // rotate the shadow map, the iris or the fringe projection with it.
        internal static Vector3 FaceAxis(Vector3 light,Vector3 head,float amount)
        {
            if(!(amount>0f))return light;
            float h2=head.x*head.x+head.z*head.z;
            float l2=light.x*light.x+light.z*light.z;
            if(h2<.01f || l2<.0025f)return light;
            float dot=(light.x*head.x+light.z*head.z)/h2;
            if(dot<=0f)return light;
            // Do not drive an already lateral light through the centre
            // seam of the mirrored shadow map. Fade the extra direction
            // continuously to zero before the native side-lit poses.
            float facing=dot*Mathf.Sqrt(h2/l2);
            float lateral=.64f*amount*RaidRelight.Band(.0025f,.080f,l2)*
                RaidRelight.Band(.62f,.99f,facing);
            var x=light.x+(light.x-dot*head.x)*lateral;
            var z=light.z+(light.z-dot*head.z)*lateral;
            float scale=Mathf.Sqrt(l2/(x*x+z*z));
            return new Vector3(x*scale,light.y,z*scale);
        }
    }
}
