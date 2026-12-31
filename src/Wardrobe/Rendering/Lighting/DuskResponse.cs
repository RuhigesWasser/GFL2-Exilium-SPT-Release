using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    // Scene-linear, per-receiver. No colour added after shading, no history
    // shared between actors. Direct light, tactical lamps and sensors keep
    // their own visibility, and never contribute to the adaptation meter.
    internal static class DuskResponse
    {
        internal static float Band(float low,float high,float x) => RaidRelight.Band(low,high,x);

        internal static float Track(float from,float target,double seconds,float up,float down)
        {
            if(!(seconds>=0) || seconds>.8)return target;
            return Mathf.LerpUnclamped(from,target,TemporalResponse.Fraction(seconds,target>from?up:down));
        }

        // A second bounce through an opening supplies diffuse light, never
        // proof that the sun can be seen from inside. Two time constants let
        // the field recover faster than it fades when crossing a threshold.
        internal static float Aperture(SubjectEnvironment a)
            => Mathf.Clamp01(Mathf.Max(a.Sky,.78f*a.Opening));

        // Smooth toe with a fixed white point. Dim signals retain the dye and
        // full darkness remains zero. Deadband above .024 scene-linear.
        internal static float Toe(float level)
        {
            if(!(level>0f) || float.IsInfinity(level))return 0;
            return level + (.0044f+.0046f*(1f-Band(.0008f,.009f,level)))*(level/(.00040f+level))*(1f-Band(.004f,.024f,level));
        }

        internal static float BaseLevel(float ambient,float skySource)
        {
            float v=Mathf.Clamp(ambient,0,.026f);
            // A small adaptation allowance follows actual scene illumination.
            // Do not mistake a missing sky source for a white environment.
            float low=.00130f*Band(0f,.00095f,skySource);
            return Mathf.Max(.76f*v,low);
        }

        // Apply the same dim-field policy in the SH fallback. Add only the
        // missing DC, never multiply the directional coefficients or lamp term.
        internal static void Probe(ref SphericalHarmonicsL2 sh,SubjectEnvironment subject)
        {
            float dc=RaidRelight.Y(sh);
            float baseY=BaseLevel(subject.IncidentAmbient,subject.DuskSky);
            float amount=Toe(Mathf.Max(baseY,dc))-dc;
            if(!(amount>0f) || float.IsInfinity(amount))return;
            for(int c=0;c<3;c++){
                float chroma=Mathf.Clamp(sh[c,0]/Mathf.Max(.0001f,dc),.58f,1.46f);
                float tint=Mathf.Lerp(1f,chroma,.52f*Band(0,.004f,dc));
                sh[c,0]+=amount*tint;
            }
        }

        private static float Luma(Color c) => c.r*.2126f+c.g*.7152f+c.b*.0722f;

        // The broad lobe of a bounce follows the measured sky, not the camera
        // or the muzzle. Bound it to one third of the added DC on every normal.
        internal static Vector3 RoomDirection(Color dx,Color dy,Color dz,float sky)
        {
            if(!(sky>1e-6f))return Vector3.zero;
            var v=new Vector3(Luma(dx),Luma(dy),Luma(dz))*(.5f/sky);
            float n=v.sqrMagnitude;
            if(!(n>0f) || float.IsInfinity(n))return Vector3.zero;
            return n>1f/9f ? v*(1f/(3f*Mathf.Sqrt(n))) : v;
        }

        // A world weapon has no screen diffuse texture. Use the same character
        // probe, bounce budget, and same-zone Field as the body. The only proxy
        // here is the neutral receiver itself: MeasureRoomBounce already took
        // the lower hemisphere, so do not attenuate it by .32 again indoors.
        internal static float WeaponProbe(ref SphericalHarmonicsL2 sh,SubjectEnvironment subject,out float roomSupport)
        {
            roomSupport=0f;
            if(subject==null)return 0f;
            Probe(ref sh,subject);
            float white=Mathf.Max(.01f,subject.ReferenceWhite);
            Color bounce=subject.SceneRoomBounce;
            float roomY=RaidRelight.Positive(Luma(bounce));
            float dc=RaidRelight.Y(sh);
            float incident=RaidRelight.Positive(subject.IncidentAmbient);
            float aperture=Aperture(subject);
            float covered=1f-Band(.01f,.37f,aperture);
            // Fade to the previous open-air response before either daylight
            // or a well-lit probe owns the surface. Zero incident light and
            // zero bounce can never activate this path.
            float dim=1f-Band(.016f,.052f,Mathf.Max(dc,incident)/white);
            float roomMix=roomY>1e-6f || incident>0f ? covered*dim : 0f;
            float mappedRoom=0f;
            float receiverY=dc;
            float source=incident;
            if(roomY>1e-6f){
                float yRoom=Mathf.Min(white*.026f,roomY*.32f);
                float support=Band(0f,Mathf.Max(.0001f,.016f*white),yRoom);
                float yLow=yRoom*(.23f+.77f*support);
                float shelter=(subject.DuskEscort?.76f:.55f)*covered;
                mappedRoom=Toe(yLow*(1f-shelter));
                source=Mathf.Max(incident,mappedRoom);
                if(roomMix>0f){
                    // Match LowLightResponse and DuskField before applying Toe.
                    // Do not stack two estimates of the same indirect energy.
                    var field=Field(subject,0f,subject.Sky);
                    float receiver=Mathf.Min(white*.026f,roomY);
                    float supported=Band(0f,Mathf.Max(.0001f,.016f*white),receiver);
                    float gain=Mathf.Lerp(.23f+.77f*supported,1f,.72f*Mathf.Clamp01(subject.Sky));
                    float fill=Mathf.Lerp(subject.LocalSupport,1f,supported*supported);
                    float extra=Mathf.Min(receiver,RaidRelight.Positive(Luma(subject.RaidBounce)));
                    float neutral=receiver*gain+extra*fill;
                    float target=Mathf.Max(field.g,Mathf.Lerp(neutral,field.b,field.a));
                    float recovered=Toe(target);
                    receiverY=Mathf.Max(dc,recovered);
                    mappedRoom=Mathf.Lerp(mappedRoom,Mathf.Max(mappedRoom,recovered),roomMix);
                }
            }
            float missing=mappedRoom-dc;
            if(missing>0f && !float.IsInfinity(missing) && roomY>1e-6f){
                float tr=Mathf.Clamp(bounce.r/roomY,.58f,1.46f);
                float tg=Mathf.Clamp(bounce.g/roomY,.58f,1.46f);
                float tb=Mathf.Clamp(bounce.b/roomY,.58f,1.46f);
                float ty=Mathf.Max(.001f,tr*.2126f+tg*.7152f+tb*.0722f);
                var axis=subject.SceneRoomDirection*roomMix;
                AddBounce(ref sh,0,missing*(tr/ty),axis);
                AddBounce(ref sh,1,missing*(tg/ty),axis);
                AddBounce(ref sh,2,missing*(tb/ty),axis);
            }
            if(!(roomMix>0f))return source;
            // The cubemap already carries the room's dim exposure. Only ease
            // the second attenuation up to what this same sky can supply at
            // the edge of shelter. As the aperture opens, measured incident
            // replaces the remaining estimate instead of fading twice.
            float edge=incident+(.37f-aperture)*subject.SceneSkyAmbient;
            float reflected=Mathf.Max(source,Mathf.Min(edge,receiverY));
            float signal=RaidRelight.Support(reflected/white);
            roomSupport=Mathf.Min(RaidRelight.Support(edge/white),Mathf.Lerp(signal,Mathf.Sqrt(signal),dim));
            return reflected;
        }

        // Operate on the weapon's private SH copy only. Leave the deepest
        // values intact and trim the excess proportionally in every band,
        // preserving tint and normal contrast. Return the environment specular
        // gain separately so a lamp reaching the weapon still wins at full strength.
        internal static float WeaponShade(ref SphericalHarmonicsL2 sh,SubjectEnvironment a)
        {
            if(a==null || a.IsPortrait || !(a.IsLocal || a.DuskEscort) || !(a.LastInterior>0f))return 1f;
            float white=Mathf.Max(.01f,a.ReferenceWhite);
            float dc=RaidRelight.Y(sh)/white;
            float level=Mathf.Max(dc,RaidRelight.Positive(a.IncidentAmbient)/white);
            float shade=Mathf.Clamp01(a.LastInterior)*(1f-Band(.015f,.30f,Aperture(a)))*
                        (1f-Band(.012f,.048f,level));
            if(!(shade>0f))return 1f;
            const float toe=.0005f;
            if(dc>toe){
                float gain=1f-.15f*shade*(1f-toe/dc);
                for(int c=0;c<3;c++)for(int i=0;i<9;i++)sh[c,i]*=gain;
            }
            return 1f-.20f*shade;
        }

        private static void AddBounce(ref SphericalHarmonicsL2 sh,int c,float amount,Vector3 axis)
        {
            sh[c,0]+=amount;
            // Same X/Y/Z ordering as PackSH. Do not rescale direct lamps or
            // the existing higher bands and never replace measured direction.
            sh[c,3]+=amount*axis.x;
            sh[c,1]+=amount*axis.y;
            sh[c,2]+=amount*axis.z;
        }

        // The measured SH and screen receiver describe the same environment.
        // Never sum them. Near an opening keep the directional screen term
        // and taper its authority continuously when the camera changes zone.
        internal static Color Field(SubjectEnvironment a,float day,float cameraSky)
        {
            float zone=Band(.18f,.55f,Mathf.Abs(a.Sky-cameraSky));
            float covered=1f-Band(.01f,.37f,Aperture(a));
            float probe=Mathf.Clamp(RaidRelight.Y(a.CharacterProbe),0,.075f);
            float floor=BaseLevel(a.IncidentAmbient,a.DuskSky);
            float amount=a.DuskEscort ? 1f-(1f-zone)*(1f-.76f*covered) : 0f;
            return new Color(day,floor,probe,amount);
        }

        // Apply the extra hair guard only when there is no spatial proof of
        // direct visibility. The fallback also has its own sun coefficient.
        internal static float Hair(SubjectEnvironment a,bool spatial)
        {
            if(spatial)return 1f;
            float evidence=Mathf.Max(Aperture(a)/.38f,a.DirectVisibility/.53f);
            return Mathf.Lerp(.48f,1f,Band(.015f,1f,evidence));
        }
        internal static float Lamp(float cameraFactor,float support,SubjectEnvironment a)
        {
            float shelter=1f-Band(.05f,.48f,Aperture(a));
            return Mathf.Lerp(cameraFactor,EscortIndoorLight.HairLamp(cameraFactor,support),shelter);
        }
    }
}
