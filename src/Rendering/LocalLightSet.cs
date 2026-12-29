using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarkov.CharacterRendering
{
    // The native material has four slots. Preserve their identity across frames and
    // retire their radiance before a competing light takes the same slot.
    public sealed class LocalLightSet
    {
        private static readonly Dictionary<int,bool> bounceCache=new Dictionary<int,bool>(512);
        public sealed class Slot
        {
            public Light Source {get;internal set;}
            internal int Id;
            public bool Bounce {get;private set;}
            internal void SetSource(Light lamp){
                Source=lamp;Id=lamp.GetInstanceID();
                if(!bounceCache.TryGetValue(Id,out bool isBounce)){
                    if(bounceCache.Count>4096)bounceCache.Clear();
                    if(lamp.type==LightType.Point){
                        string n=lamp.name;
                        isBounce=n.Equals("GI",StringComparison.OrdinalIgnoreCase) ||
                            n.StartsWith("GI_",StringComparison.OrdinalIgnoreCase) || n.EndsWith("PointGI",StringComparison.OrdinalIgnoreCase) ||
                            n.IndexOf("bounce",StringComparison.OrdinalIgnoreCase)>=0 || n.IndexOf("indirect",StringComparison.OrdinalIgnoreCase)>=0;
                    }else isBounce=false;
                    bounceCache[Id]=isBounce;
                }
                Bounce=isBounce;
            }
            public float Weight {get;internal set;}
            public Vector4 Position {get;private set;}
            public Vector4 Color {get;private set;}
            public Vector4 Attenuation {get;private set;}
            public Vector4 Direction {get;private set;}
            internal void Read(Light l){
                bool distant=l.type==LightType.Directional;var dir=-l.transform.forward;var p=distant?dir:l.transform.position;
                Position=new Vector4(p.x,p.y,p.z,distant?0:1);Direction=dir;Color=LinearLight(l);
                float scale=0,offset=1;
                if(l.type==LightType.Spot){
                    float outer=Mathf.Cos(l.spotAngle*.5f*Mathf.Deg2Rad),inner=Mathf.Cos(l.innerSpotAngle*.5f*Mathf.Deg2Rad);
                    scale=1f/Mathf.Max(.001f,inner-outer);offset=-outer*scale;
                }
                Attenuation=new Vector4(distant?0:1f/Mathf.Max(.0001f,l.range*l.range),distant?1:2.7777778f,scale,offset);
            }
        }
        public Slot this[int index]{get{return Slots[index];}}
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private delegate byte LightsTempIcallDelegate();
        private static LightsTempIcallDelegate _lightsTempIcall;
        private static bool _lightsTempResolved;
        private static bool LightsUseColorTemperature()
        {
            if (!_lightsTempResolved)
            {
                _lightsTempResolved = true;
                IntPtr ptr = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Rendering.GraphicsSettings::get_lightsUseColorTemperature");
                if (ptr != IntPtr.Zero)
                    _lightsTempIcall = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<LightsTempIcallDelegate>(ptr);
            }
            return _lightsTempIcall != null && _lightsTempIcall() != 0;
        }
        private static Color LinearLight(Light l)
        {
            // The EFT light's scalar is an intensity. Transfer the colour to the
            // source material's linear domain independently of that scalar.
            Color c=l.color.linear*l.intensity;
            if(l.useColorTemperature && LightsUseColorTemperature())c*=Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature);
            c.a=1f;return c;
        }
        public static float Falloff(Light l,Vector3 p){
            if(l.type==LightType.Directional)return 1;
            var v=p-l.transform.position;float d=v.sqrMagnitude;
            float k=d/Mathf.Max(.0001f,l.range*l.range);
            float attenuation=Mathf.Clamp01((1-k)/.36f)/(1+25*k);
            if(l.type!=LightType.Spot||d<.000001f)return attenuation;
            float outer=Mathf.Cos(l.spotAngle*.5f*Mathf.Deg2Rad),inner=Mathf.Cos(l.innerSpotAngle*.5f*Mathf.Deg2Rad);
            float cone=Mathf.Clamp01((Vector3.Dot(l.transform.forward,v/Mathf.Sqrt(d))-outer)/Mathf.Max(.001f,inner-outer));
            return attenuation*cone*cone;
        }
        public Func<Light,float> ReceiverVisibility {get;set;}
        private Vector3 boundsCenter;private float boundsRadius;
        public void SetReceiverBounds(Vector3 center,float radius){boundsCenter=center;boundsRadius=Mathf.Max(0,radius);}
        private float CoverageFalloff(Light l,Vector3 anchor){
            if(boundsRadius<=0 || l.type==LightType.Directional)return Falloff(l,anchor);
            var delta=boundsCenter-l.transform.position;float d=delta.magnitude,near=Mathf.Max(0,d-boundsRadius);
            float k=near*near/Mathf.Max(.0001f,l.range*l.range);
            float possible=Mathf.Clamp01((1-k)/.36f)/(1+25*k);
            if(l.type!=LightType.Spot||possible<=0||d<=boundsRadius)return possible;
            // A cone can reach the arm or boots without reaching the head anchor.
            float axis=Mathf.Acos(Mathf.Clamp(Vector3.Dot(delta/d,l.transform.forward),-1,1));
            float angle=Mathf.Max(0,axis-Mathf.Asin(Mathf.Clamp01(boundsRadius/d)));
            float outer=Mathf.Cos(l.spotAngle*.5f*Mathf.Deg2Rad),inner=Mathf.Cos(l.innerSpotAngle*.5f*Mathf.Deg2Rad);
            float cone=Mathf.Clamp01((Mathf.Cos(angle)-outer)/Mathf.Max(.001f,inner-outer));
            return possible*cone*cone;
        }
        // Opt-in for the wardrobe adapter. Other clients keep the legacy fades.
        // A light that no longer reaches a receiver must not reserve a GPU slot.
        public bool ResponsiveSelection {get;set;}
        private readonly float[] outgoingEnergy=new float[4];
        private readonly Slot[] Slots={new Slot(),new Slot(),new Slot(),new Slot()};
        private readonly Light[] desired=new Light[4];
        private readonly float[] rank=new float[4];
        private int frame=-1;
        private double time;
        private bool Contains(int id){foreach(var slot in Slots)if(slot.Id==id)return true;return false;}
        public void Update(Light[] available,Light main,Vector3 center,int receiverMask,int frameNumber,double now){
            Update((IList<Light>)available,main,center,receiverMask,frameNumber,now);
        }
        public void Update(IList<Light> available,Light main,Vector3 center,int receiverMask,int frameNumber,double now){
            if(frame==frameNumber)return;
            double dt=now-time;
            bool first=frame<0;float follow=first?1:TemporalResponse.Fraction(dt,.095f);
            float spotFollow=first?1:TemporalResponse.Fraction(dt,.025f);
            time=now;frame=frameNumber;Array.Clear(desired,0,4);Array.Clear(rank,0,4);
            bool responsive=ResponsiveSelection;
            if(responsive)Array.Clear(outgoingEnergy,0,4);
            int availCount=available!=null?available.Count:0;
            for(int idx=0;idx<availCount;idx++){
                var l=available[idx];
                if(l==null||l==main||!l.isActiveAndEnabled||l.intensity<=0||(l.cullingMask&receiverMask)==0)continue;
                bool distant=l.type==LightType.Directional;
                if(!distant && l.type!=LightType.Point && l.type!=LightType.Spot)continue;
                if(!distant){
                    float maxReach=l.range+boundsRadius;
                    Vector3 refPoint=boundsRadius>0?boundsCenter:center;
                    if((refPoint-l.transform.position).sqrMagnitude>=maxReach*maxReach)continue;
                }
                if(l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType==LightmapBakeType.Baked)continue;

                int id=l.GetInstanceID();
                float score=l.intensity*l.color.maxColorComponent*CoverageFalloff(l,center)*(Contains(id)?1.12f:1f);
                if(!(score>0) || (desired[3]!=null && score<rank[3]))continue;
                if(ReceiverVisibility!=null)score*=ReceiverVisibility(l);
                if(!(score>0) || (responsive && Array.IndexOf(desired,l)>=0))continue;int k=0;
                while(k<4 && desired[k]!=null && (rank[k]>score || (rank[k]==score && desired[k].GetInstanceID()<id)))k++;
                if(k==4)continue;
                for(int j=3;j>k;j--){rank[j]=rank[j-1];desired[j]=desired[j-1];}
                rank[k]=score;desired[k]=l;
            }
            for(int s=0;s<Slots.Length;s++){
                var slot=Slots[s];
                if(slot.Id==0)continue;
                bool wanted=slot.Source!=null && Array.IndexOf(desired,slot.Source)>=0;
                bool isTacSpot=slot.Source!=null && slot.Source.type==LightType.Spot && slot.Source.spotAngle<=90f;
                float fStep=isTacSpot?spotFollow:follow;
                if(wanted){slot.Read(slot.Source);slot.Weight=Mathf.LerpUnclamped(slot.Weight,1,fStep);}
                else if(responsive){
                    // Apply the new visible set in the same update. Do not leave
                    // positive colour data when intensity, mask or eligibility is zero.
                    var old=slot.Source;
                    if(desired[3]!=null && old!=null && old.isActiveAndEnabled && old.intensity>0 &&
                       (old.cullingMask&receiverMask)!=0){
                        float peak=Mathf.Max(slot.Color.x,Mathf.Max(slot.Color.y,slot.Color.z));
                        outgoingEnergy[s]=Mathf.Max(0,peak*slot.Weight);
                    }
                    slot.Id=0;slot.Weight=0;slot.Source=null;
                }else{
                    if(slot.Source==null || !slot.Source.isActiveAndEnabled || (ReceiverVisibility!=null && ReceiverVisibility(slot.Source)<=.001f) || CoverageFalloff(slot.Source,center)<=0)slot.Weight=0;
                    else slot.Weight*=1-fStep;
                    if(slot.Weight<.005f){slot.Id=0;slot.Weight=0;slot.Source=null;}
                }
            }
            foreach(var l in desired){
                if(l==null||Contains(l.GetInstanceID()))continue;
                bool isTacSpot=l.type==LightType.Spot && l.spotAngle<=90f;
                for(int i=0;i<Slots.Length;i++){
                    var slot=Slots[i];if(slot.Id!=0)continue;
                    slot.SetSource(l);slot.Read(l);
                    float start=isTacSpot?Mathf.Max(0.75f,spotFollow):follow;
                    // Preserve part of a displaced lamp's energy, never its direction,
                    // cookie or colour. The entry hysteresis remains unchanged.
                    if(responsive && outgoingEnergy[i]>0){
                        float peak=Mathf.Max(slot.Color.x,Mathf.Max(slot.Color.y,slot.Color.z));
                        start=Mathf.Max(start,Mathf.Min(1f,outgoingEnergy[i]/Mathf.Max(.0001f,peak)));
                    }
                    slot.Weight=start;break;
                }
            }
        }
    }
}
