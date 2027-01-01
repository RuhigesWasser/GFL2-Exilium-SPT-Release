using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Tarkov.CharacterRendering;

namespace Gfl2.Destroyer.Rendering
{
    // Incident light at a skinned receiver, shared by all parts and both cameras.
    internal sealed class ReceiverLights
    {
        internal readonly float[] Visible={1,1,1,1},Shoulder=new float[4];
        internal readonly bool[] DiffuseOnly=new bool[4];
        private readonly int[] owner=new int[4];
        private readonly float[] target=new float[4],energy=new float[4];
        private struct Sample {internal double At;internal Vector3 Position,Lamp;internal Quaternion Turn;internal float Reach,Peak,Head,Body;}
        private readonly Dictionary<int,Sample> estimates=new Dictionary<int,Sample>();
        private Transform receiverRoot;private double clock;
        private readonly Vector3[] samples=new Vector3[9];
        private readonly float[] incident=new float[9];
        private readonly float[] gains={1f,1f,1f,1f};
        private readonly float[] atHead=new float[4],atBody=new float[4];
        internal float Contribution(int i) => Visible[i]*gains[i];
        private static readonly System.Reflection.PropertyInfo slotPolicy=
            typeof(LocalLightSet).GetProperty("ResponsiveSelection");
        private bool responsive,firstPerson,escortLegs;
        internal int SkinColourMask {get;private set;}
        internal bool Responsive => responsive;
        private float cameraWhite;
        internal void Configure(LocalLightSet lights,bool enable,float limit){
            enable&=slotPolicy!=null;
            if(enable!=responsive){
                // Optional additive API. Mixed installations stay on the old path.
                slotPolicy.SetValue(lights,enable,null);
                responsive=enable;
                estimates.Clear();
            }
            cameraWhite=limit;
        }
        internal float AddHands(Vector3 center,float radius,Transform left,Transform right){
            firstPerson=responsive;
            if(!responsive || sampleCount!=7)return radius;
            if(left!=null){samples[sampleCount++]=left.position;radius=Mathf.Max(radius,(left.position-center).magnitude+.09f);}
            if(right!=null){samples[sampleCount++]=right.position;radius=Mathf.Max(radius,(right.position-center).magnitude+.09f);}
            return radius;
        }
        internal float AddEscortLegs(ICharacterRenderAnchor anchor,Vector3 center,float radius){
            if(!responsive || firstPerson || sampleCount!=7 || !(anchor is OriginalRig rig) ||
               !rig.TryGetProxyBoneByName("Knee_L",out var leftKnee) ||
               !rig.TryGetProxyBoneByName("Knee_R",out var rightKnee) ||
               !rig.TryGetProxyBoneByName("Ankle_L",out var leftAnkle) ||
               !rig.TryGetProxyBoneByName("Ankle_R",out var rightAnkle))return radius;
            // The two extrapolated points can fall between the legs. Sample the
            // actual shins and reuse the first-person hand slots for the ankles.
            samples[7]=leftAnkle.position;samples[8]=rightAnkle.position;
            samples[5]=(leftKnee.position+samples[7])*.5f;
            samples[6]=(rightKnee.position+samples[8])*.5f;
            sampleCount=9;escortLegs=true;
            for(int i=5;i<sampleCount;i++)radius=Mathf.Max(radius,(samples[i]-center).magnitude+.09f);
            return radius;
        }
        private int sampleCount=7;
        private readonly RaycastHit[] hits=new RaycastHit[32];
        private double last;
        private static int envBlockerMask = -1;
        private static int GetEnvBlockerMask()
        {
            if (envBlockerMask < 0)
            {
                int m = LayerMask.GetMask("LowPolyCollider", "HighPolyWithTerrainCollider", "Terrain", "Interactive");
                if (m == 0)
                    m = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Player", "HitCollider", "Deadbody", "Triggers");
                envBlockerMask = SunAperture.Occluders(m != 0 ? m : Physics.DefaultRaycastLayers);
            }
            return envBlockerMask;
        }
        internal bool Clear(Vector3 p,Light lamp,Transform self){
            bool distant=lamp.type==LightType.Directional;var delta=distant?-lamp.transform.forward:lamp.transform.position-p;
            float length=distant?Mathf.Max(QualitySettings.shadowDistance,50):delta.magnitude;
            if(length<=.04f)return true;
            Vector3 dir=delta.normalized;
            int count=Physics.RaycastNonAlloc(p+dir*.012f,dir,hits,length-.032f,GetEnvBlockerMask(),QueryTriggerInteraction.Ignore);
            RaidPerfProfiler.AddReceiverLightRay(count>=hits.Length);
            if(count==0)return true;
            Transform emitter=distant?null:responsive?lamp.transform:lamp.transform.root;
            for(int i=0;i<count;i++){
                var tr=hits[i].transform;if(tr==null || (self!=null&&tr.IsChildOf(self)))continue;
                // A whole floor of a building may share the lamp's scene root.
                if(emitter!=null && (tr==emitter || tr.IsChildOf(emitter)))continue;
                var collider=hits[i].collider;
                if(SunAperture.TransmitsCollider(collider))continue;
                // Match the real spotlight's near clipping plane. EFT intentionally
                // places some emitters behind their mounting wall; that wall can be
                // inside the clipped light volume even when it is not a lamp child.
                // Occluders beyond that plane still block the receiver normally.
                if(!distant && lamp.type==LightType.Spot && lamp.shadows!=LightShadows.None){
                    float axial=Vector3.Dot(lamp.transform.forward,hits[i].point-lamp.transform.position);
                    if(axial<Mathf.Max(.01f,lamp.shadowNearPlane))continue;
                }
                // Light origins can be inside their luminaire, in a sibling of the physical shell.
                if(!distant && length-hits[i].distance<=Mathf.Clamp(lamp.shadowNearPlane+.15f,.15f,.65f)){
                    var mount=lamp.transform;
                    if(responsive){
                        // A nearby wall is not part of the fixture just because it
                        // lives under the same room. Keep only a local, small shell.
                        var parent=mount.parent;
                        if(parent!=null && (tr==parent || tr.parent==parent) &&
                           length-hits[i].distance<.22f && collider.bounds.extents.sqrMagnitude<.5f)continue;
                    }else{
                        for(int k=0;k<3 && mount.parent!=null && mount.parent.childCount<=30;k++){
                            mount=mount.parent;if(tr==mount||tr.IsChildOf(mount))break;
                        }
                        if(tr==lamp.transform||lamp.transform.IsChildOf(tr)||tr==mount||tr.IsChildOf(mount))continue;
                    }
                }
                return false;
            }
            return count<hits.Length;
        }
        internal void Prepare(ICharacterRenderAnchor anchor,Transform self,double now,bool compact=false){
            firstPerson=false;escortLegs=false;
            receiverRoot=self;clock=now;var head=anchor.LightHead.position;var center=anchor.ShadowCenter;
            if(compact){
                sampleCount=2;
                samples[0]=head;samples[1]=center;
                return;
            }
            sampleCount=7;
            var side=anchor.LightHead.right*Mathf.Clamp(Vector3.Distance(head,center)*.27f,.10f,.23f);
            samples[0]=head;samples[1]=Vector3.Lerp(head,center,.45f);samples[2]=samples[1]+side;samples[3]=samples[1]-side;samples[4]=center;samples[5]=center+(center-head)*.4f;samples[6]=center+(center-head)*.8f;
        }
        internal float Reach(Light lamp) => Evaluate(lamp).Reach;
        // Closest point on the shin to a narrow beam's axis. Keep the second
        // ray separate from the ankle even at grazing angles.
        internal static Vector3 ShinPoint(Vector3 ankle,Vector3 midpoint,Vector3 origin,Vector3 axis){
            var shin=(midpoint-ankle)*2f;
            var across=shin-axis*Vector3.Dot(shin,axis);
            float span=across.sqrMagnitude;
            if(span<.0001f)return midpoint;
            float t=Vector3.Dot(origin-ankle,across)/span;
            return ankle+shin*Mathf.Clamp(t,.15f,1f);
        }
        private Sample Evaluate(Light lamp){
            long rlStart=RaidPerfProfiler.Begin();
            int id=lamp.GetInstanceID();var lt=lamp.transform;var pos=lt.position;var turn=lt.rotation;
            bool narrow=lamp.type==LightType.Spot && lamp.spotAngle<=90f;
            bool legSpot=escortLegs && narrow;
            bool close=legSpot || (responsive && sampleCount>=7 && (samples[0]-pos).sqrMagnitude<16f);
            // A door or another movable occluder can cross an otherwise stationary
            // beam. For nearby receivers reuse the query within one update only.
            double cacheWindow=narrow?.03:.12;
            if(estimates.TryGetValue(id,out var old) && (close ? clock==old.At : clock-old.At<cacheWindow) &&
               (samples[0]-old.Position).sqrMagnitude<.012f && (pos-old.Lamp).sqrMagnitude<.012f &&
               Quaternion.Angle(turn,old.Turn)<1f){RaidPerfProfiler.AddReceiverLightEval(close,true);RaidPerfProfiler.EndReceiverLightEval(rlStart);return old;}
            RaidPerfProfiler.AddReceiverLightEval(close,false);
            float open=0,total=0,peak=0;int clear=0;
            Vector3 left=default,right=default;
            if(legSpot){
                var axis=lt.forward;
                left=ShinPoint(samples[7],samples[5],pos,axis);
                right=ShinPoint(samples[8],samples[6],pos,axis);
            }
            Vector3 Point(int index) => legSpot && index==5 ? left : legSpot && index==6 ? right : samples[index];
            for(int i=0;i<sampleCount;i++){
                float power=LocalLightSet.Falloff(lamp,Point(i));
                incident[i]=power;total+=power;peak=Mathf.Max(peak,power);
            }
            // Even a faint cone hit must respect its own blocker. When the beam
            // passes between samples, retain the silhouette fallback.
            bool weighted=legSpot ? total>0f : total>.0001f;
            for(int i=0;i<sampleCount;i++){
                if(weighted && incident[i]<=0)continue;
                if(Clear(Point(i),lamp,receiverRoot)){open+=incident[i];clear++;}
            }
            if(estimates.Count>384)estimates.Clear();
            var result=new Sample{At=clock,Position=samples[0],Lamp=pos,Turn=turn,Peak=peak,
                Head=incident[0],Body=incident[sampleCount==2?1:4],
                Reach=weighted?open/total:clear/(float)sampleCount};
            estimates[id]=result;
            RaidPerfProfiler.EndReceiverLightEval(rlStart);
            return result;
        }
        internal void Update(LocalLightSet set,ICharacterRenderAnchor anchor,Transform self,float white,double now){
            double dt=now-last;
            float total=0,t=TemporalResponse.Fraction(dt,.09f),tSpot=TemporalResponse.Fraction(dt,.025f);last=now;
            for(int i=0;i<4;i++){
                var slot=set[i];var lamp=slot.Source;energy[i]=0;Shoulder[i]=0;gains[i]=1f;DiffuseOnly[i]=false;
                atHead[i]=atBody[i]=0;
                if(lamp==null||slot.Weight<=0){if(responsive){owner[i]=0;Visible[i]=0;}continue;}
                int id=lamp.GetInstanceID();bool fresh=owner[i]!=id;
                if(fresh)SkinColourMask=SkinLightColour.Mark(SkinColourMask,i,lamp);
                bool isTacSpot=lamp.type==LightType.Spot && lamp.spotAngle<=90f;
                var sample=Evaluate(lamp);
                target[i]=sample.Reach;owner[i]=id;
                Visible[i]=fresh?target[i]:Mathf.LerpUnclamped(Visible[i],target[i],isTacSpot?tSpot:t);
                // A vertex-light setting is also used by real ceiling spots and glow sticks.
                // Only explicitly marked bounce sources supply omnidirectional fill.
                DiffuseOnly[i]=set[i].Bounce;
                float peak=sample.Peak;
                atHead[i]=sample.Head;
                atBody[i]=sample.Body;
                if(sample.At!=clock){
                    peak=0;
                    for(int s=0;s<sampleCount;s++){
                        float a=LocalLightSet.Falloff(lamp,samples[s]);
                        peak=Mathf.Max(peak,a);
                        if(s==0)atHead[i]=a;
                        if(s==(sampleCount==2?1:4))atBody[i]=a;
                    }
                }
                energy[i]=Mathf.Max(slot.Color.x,Mathf.Max(slot.Color.y,slot.Color.z))*slot.Weight*Visible[i]*peak;
                if(!DiffuseOnly[i])total+=energy[i];
            }
            int incidentCount=0;
            float exposure=cameraWhite>0?Mathf.Sqrt(Mathf.Clamp(cameraWhite/.22f,.55f,4f)):1.35f;
            float unit=Mathf.Max(.01f,white)*exposure;
            float pointCeiling=Mathf.Max(.01f,white*0.52f);
            float spotCeiling=Mathf.Max(1.15f,white*1.45f);
            for(int i=0;i<4;i++){
                if(set[i].Weight<=0||Visible[i]<=0||DiffuseOnly[i])continue;
                var srcLamp=set[i].Source;
                float effCeiling=(srcLamp!=null && srcLamp.type==LightType.Spot && srcLamp.spotAngle<=90f)?spotCeiling:pointCeiling;
                var c=set[i].Color;float peak=Mathf.Max(c.x,Mathf.Max(c.y,c.z))*set[i].Weight*Visible[i];
                Shoulder[i]=Mathf.Max(0.65f,peak/effCeiling*(energy[i]>.00001f?Mathf.Max(1f,total/energy[i]):1f));
                // A second knee calibrated to bright faces also affects the reflection
                // budget. Keep both direct and indirect first-person terms on the
                // original shoulder, even when only a palm sees the cone.
                if(responsive && !firstPerson && srcLamp!=null && srcLamp.type!=LightType.Directional){
                    gains[i]=ExposureGain(set[i],Visible[i],Shoulder[i],unit);
                    incidentCount++;
                }else atHead[i]=atBody[i]=0;
            }
            if(incidentCount>2){
                // Measure actual overlap at each location, never the sum of unrelated
                // maxima. A common gain preserves the colour balance of the group.
                float scale=Mathf.Min(GroupGain(set,atHead,unit),GroupGain(set,atBody,unit));
                for(int i=0;i<4;i++)if(atHead[i]>0 || atBody[i]>0)gains[i]*=scale;
            }
        }
        private float GroupGain(LocalLightSet set,float[] falloff,float unit){
            float sum=0,first=0,second=0;
            for(int i=0;i<4;i++){
                var slot=set[i];float a=falloff[i];
                if(slot.Weight<=0 || a<=0 || Visible[i]<=0 || DiffuseOnly[i])continue;
                var c=slot.Color;
                float y=(.2126f*c.x+.7152f*c.y+.0722f*c.z)*slot.Weight*Contribution(i);
                float incidentY=y*a/(1f+a*Shoulder[i]);
                sum+=incidentY;
                second=Mathf.Max(second,Mathf.Min(first,incidentY));
                first=Mathf.Max(first,incidentY);
            }
            float over=sum-unit*.086f;
            if(over<=0)return 1f;
            // Zero for a pair of lights. Gradually reserve highlight headroom
            // only when the third and fourth sources supply appreciable fill.
            float share=Mathf.SmoothStep(0,1,(sum-first-second)/(sum*.42f));
            return 1f-share*over*over/((unit*.046f+over)*sum);
        }
        // Estimate the brightest reachable cone before the original film curve.
        // A single scalar follows the lamp, so RGB ratios and the projected
        // pattern remain intact even as the beam sweeps over an edge.
        private float ExposureGain(LocalLightSet.Slot slot,float visibility,float shoulder,float unit){
            var lamp=slot.Source;
            var pos=lamp.transform.position;
            float d2=float.MaxValue;
            for(int j=0;j<sampleCount;j++)d2=Mathf.Min(d2,(samples[j]-pos).sqrMagnitude);
            var c=slot.Color;
            float peak=Mathf.Max(c.x,Mathf.Max(c.y,c.z));
            float y=.2126f*c.x+.7152f*c.y+.0722f*c.z;
            float power=Mathf.LerpUnclamped(y,peak,.13f)*slot.Weight*visibility;
            float range2=Mathf.Max(.0001f,lamp.range*lamp.range);
            // Match the range substitution baked into battle-surfaces.bundle and
            // LocalLightSet.Falloff. Use the cone's peak (1), not the moving edge:
            // the projector and its cookie still modulate each fragment once.
            float k=d2/range2;
            float attenuation=Mathf.Clamp01((1f-k)/.36f)/(1f+25f*k);
            // Meter halfway in log space between the closest sample and the core
            // of the source. Applying the knee to the exact distance twice would
            // flatten the beam along its entire approach. The shader still uses
            // the full per-pixel distance, cone angle and cookie.
            float metered=Mathf.Sqrt(attenuation);
            float irradiance=power*metered/(1f+shoulder*metered);
            float knee=unit*.065f;
            if(irradiance<=knee)return 1f;
            float span=unit*(.005f+.0115f*Mathf.Log(1f+Mathf.Min(128f,power),2f));
            float over=irradiance-knee;
            // Unit tangent at the knee, slight positive slope at high intensity.
            float mapped=knee+over*(span+.016f*over)/(span+over);
            return Mathf.Clamp01(mapped/irradiance);
        }
        internal void AddDiffuse(LocalLightSet set,Vector3 position,float referenceWhite,ref SphericalHarmonicsL2 sh){
            Color sum=Color.clear;
            for(int i=0;i<4;i++){
                var l=set[i];if(!DiffuseOnly[i]||l.Source==null||Visible[i]<=0)continue;
                sum+=(Color)l.Color*(l.Weight*Visible[i]*LocalLightSet.Falloff(l.Source,position));
            }
            if(sum.maxColorComponent>0)sh.AddAmbientLight(sum*(.25f/(1+sum.maxColorComponent/Mathf.Max(.01f,referenceWhite))));
        }
    }
}
