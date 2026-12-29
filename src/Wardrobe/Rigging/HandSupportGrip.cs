using System;
using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal Vector3[] Heel,HandleRim,HandlePalm;
        internal SurfacePoint[] PrimaryWeb,PrimaryPalm;
        internal readonly SurfacePoint[][] BearingPads=new SurfacePoint[4][];
        internal readonly float[] BoundSleeve=new float[2];
        internal int WristWear=-1;

        private sealed partial class PartBuilder
        {
            private Vector3[] heldSleeve;
            // Sample the actual held cuff after the cloth blend and
            // accessory remapping. A bracelet or a fold can be the part
            // that touches the rear surface before the bare palm does.
            private void BindWristWear(FirstPersonHandShape owner,ref Matrix4x4[] bind)
            {
                // A raised fabric edge or a rigid bracelet can sit on the
                // inside of the wrist. Test every connected component.
                // A component with any finger, skin, nail or independent
                // joint influence must stay on its existing bones.
                var origin=owner.Rest[Wrist];
                var direction=(owner.Rest[Elbow]-origin).normalized;
                var inside=-Vector3.Cross(owner.Rest[14]-origin,owner.Rest[11]-owner.Rest[20]).normalized;
                var protect=new HashSet<int>();
                var fabric=new HashSet<int>();
                var exposed=new Dictionary<int,int>();
                for(int j=0;j<groups.Count;j++)
                {
                    string label=Materials[j]?Materials[j].name:"";
                    bool rigid=label.IndexOf("cloth",StringComparison.OrdinalIgnoreCase)>=0 ||
                        label.IndexOf("sleeve",StringComparison.OrdinalIgnoreCase)>=0 ||
                        label.IndexOf("cuff",StringComparison.OrdinalIgnoreCase)>=0;
                    bool skin=label.IndexOf("skin",StringComparison.OrdinalIgnoreCase)>=0 ||
                        label.IndexOf("zhijia",StringComparison.OrdinalIgnoreCase)>=0;
                    if(!rigid && !skin)continue;
                    foreach(var i in groups[j])
                    {
                        if(skin)protect.Add(component[i]);else fabric.Add(component[i]);
                    }
                }
                for(int i=0;i<pos.Count;i++)
                {
                    var w=weights[i];int island=component[i];
                    bool Other(int b,float amount)=>amount>.00001f && b>Wrist;
                    if(thumbOpening[i] || frill[i] || Other(w.boneIndex0,w.weight0) ||
                        Other(w.boneIndex1,w.weight1) || Other(w.boneIndex2,w.weight2) || Other(w.boneIndex3,w.weight3))
                    {protect.Add(island);continue;}
                    if(w.boneIndex0!=Wrist || !fabric.Contains(island))continue;
                    var v=pos[i]-origin;
                    float depth=Vector3.Dot(v,direction);
                    if(depth<-.059f || depth>.026f || Vector3.Dot(v,inside)<.034f)continue;
                    exposed.TryGetValue(island,out int count);
                    exposed[island]=count+1;
                }
                var move=new HashSet<int>();
                foreach(var cloud in exposed)
                    if(cloud.Value>=12 && !protect.Contains(cloud.Key))move.Add(cloud.Key);
                if(move.Count==0)return;
                // A small metal link may share its attachment with a
                // neighbouring piece but have its own vertex split.
                // Carry the entire wrist-only ornament with it.
                for(int j=0;j<groups.Count;j++)
                {
                    if(!groups[j].Exists(i=>move.Contains(component[i])))continue;
                    var attachments=new HashSet<int>();
                    foreach(var i in groups[j])
                    {
                        int island=component[i];
                        if(protect.Contains(island) || !fabric.Contains(island) || weights[i].boneIndex0!=Wrist)continue;
                        if((pos[i]-origin).sqrMagnitude<.0064f)attachments.Add(island);
                    }
                    foreach(var island in attachments)move.Add(island);
                }
                int next=bind.Length;
                Array.Resize(ref bind,next+1);bind[next]=bind[Wrist];
                owner.PaletteSize=bind.Length;
                owner.WristWear=next;
                for(int i=0;i<pos.Count;i++)
                {
                    if(!move.Contains(component[i]))continue;
                    var w=weights[i];
                    if(w.boneIndex0==Wrist)w.boneIndex0=next;
                    if(w.boneIndex1==Wrist && w.weight1>0)w.boneIndex1=next;
                    if(w.boneIndex2==Wrist && w.weight2>0)w.boneIndex2=next;
                    if(w.boneIndex3==Wrist && w.weight3>0)w.boneIndex3=next;
                    weights[i]=w;
                }
            }

            private void FindHeel(FirstPersonHandShape owner)
            {
                var wrist=owner.Rest[Wrist];
                var along=(owner.Rest[14]-wrist).normalized;
                var heel=new List<Vector3>();
                var rim=new List<Vector3>();
                var palm=new List<Vector3>();
                var web=new List<SurfacePoint>();
                var primary=new List<SurfacePoint>();
                var bearing=new List<SurfacePoint>[4];
                for(int n=0;n<4;n++)bearing[n]=new List<SurfacePoint>();
                for(int i=0;i<pos.Count;i++)
                {
                    int k=weights[i].boneIndex0;
                    if(k>=Wrist && k<=Digits+2)
                    {
                        var skin=weights[i];
                        bool Hand(int b,float a)=>a<.000001f || b>=Wrist && b<SideCount;
                        if(Hand(skin.boneIndex1,skin.weight1) && Hand(skin.boneIndex2,skin.weight2) &&
                           Hand(skin.boneIndex3,skin.weight3))
                        {
                            var point=pos[i]+(heldSleeve==null?Vector3.zero:heldSleeve[i]);
                            if(k!=Wrist || Vector3.Dot(point-wrist,along)>.012f)
                                bearing[k-Wrist].Add(new SurfacePoint{Local=point,Weight=skin});
                        }
                    }
                    if(k>=0 && k<Total && k%SideCount<Elbow && weights[i].weight0>.48f)
                    {
                        int s=k/SideCount*SideCount;
                        var link=owner.Rest[s+Elbow]-owner.Rest[s];
                        var delta=pos[i]-owner.Rest[s];
                        float u=Mathf.Clamp01(Vector3.Dot(delta,link)/Mathf.Max(.0001f,link.sqrMagnitude));
                        float wide=(delta-u*link).magnitude;
                        if(wide<.128f)owner.BoundSleeve[s/SideCount]=Mathf.Max(owner.BoundSleeve[s/SideCount],wide);
                    }
                    if(k>=SideCount+Wrist && k<=SideCount+Digits+1)
                    {
                        // A loose glove panel may share three bones.
                        // A dominant-joint sample misses both sides of
                        // that seam, so retain its full skin weights.
                        var w=weights[i];
                        bool Inside(int b,float v)=>v<.000001f || b>=SideCount+Wrist && b<Total;
                        if(!Inside(w.boneIndex1,w.weight1)||!Inside(w.boneIndex2,w.weight2)||!Inside(w.boneIndex3,w.weight3))continue;
                        float Part(int b)=>(w.boneIndex0==b?w.weight0:0)+(w.boneIndex1==b?w.weight1:0)+
                            (w.boneIndex2==b?w.weight2:0)+(w.boneIndex3==b?w.weight3:0);
                        if(k==SideCount+Wrist && w.weight0>.51f &&
                           (pos[i]-owner.Rest[SideCount+Wrist]).sqrMagnitude<.010f)
                            primary.Add(new SurfacePoint{Local=pos[i],Weight=w});
                        if(Part(SideCount+Wrist)>.11f && Part(SideCount+Digits)+Part(SideCount+Digits+1)>.12f)
                            web.Add(new SurfacePoint{Local=pos[i],Weight=w});
                        continue;
                    }
                    if(k<Elbow || k>Wrist || weights[i].weight0<.48f)continue;
                    var v=pos[i]-wrist;
                    if(heldSleeve!=null)v+=heldSleeve[i];
                    float depth=Vector3.Dot(v,along);
                    if(k!=Wrist)
                    {
                        if(depth>=-.038f && depth<.024f && v.sqrMagnitude<.0064f && (k>=Wrist-2 || knitBand[welded[i]]))
                            AddSample(rim,v,.003f,144);
                        continue;
                    }
                    if(depth>.05f && v.sqrMagnitude<.009f)
                        AddSample(palm,v,.0035f,160);
                    if(depth>=-.022f && depth<=.056f && v.sqrMagnitude<.005625f)
                        AddSample(heel,v,.003f,240);
                }
                for(int n=0;n<4;n++)owner.BearingPads[n]=bearing[n].ToArray();
                owner.PrimaryWeb=web.ToArray();owner.PrimaryPalm=primary.ToArray();
                owner.Heel=heel.ToArray();owner.HandleRim=rim.ToArray();owner.HandlePalm=palm.ToArray();
            }
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        // The attachment slot can contain a rail, an angled pad or an
        // actual handle. Compare the carried knuckle arc with the renderer
        // in weapon space. A magazine or the primary grip cannot own it.
        private static bool SupportBranch(Transform t,Transform root)
        {
            for(;t && t!=root;t=t.parent)
            {
                string name=t.name;
                if(name=="mod_foregrip" || name.StartsWith("mod_foregrip_",StringComparison.Ordinal))return true;
            }
            return false;
        }

        // Some stocks and lower receivers include the primary grip in
        // the same mesh. The full renderer cannot be treated as one big
        // handle. Require a closed host hand, find the part straddling
        // the inside of its curl, then sample only that local section.
        private bool FindJoinedGrip(Matrix4x4 rig,out int chosenPart,out Vector3 at,out Vector3 size)
        {
            chosenPart=-1;at=size=default;
            Vector3 Joint(int j)=>rig.MultiplyPoint3x4(driver[SideCount+j].position);
            for(int k=8;k<=22;k++)if(!driver[SideCount+k])return false;
            var a=(Joint(14)+Joint(17))*.5f;
            var b=(Joint(15)+Joint(18))*.5f;
            var tip=(Joint(16)+Joint(19))*.5f;
            var thumb=Joint(9);
            if(a.x<.021f || a.x-b.x<.019f || Mathf.Abs(b.x)>.021f || tip.x>-.004f ||
               a.z-Joint(20).z<.018f || thumb.z<a.z+.01f)return false;
            float span=Mathf.Clamp((a.x-tip.x)*.21f,.011f,.019f);
            float height=Joint(14).z;
            float mid=-Joint(15).y-span-.011f;
            if(mid<.025f || mid>.47f)return false;
            float lowest=float.MaxValue;
            for(int j=0;j<surfaces.Count;j++)
            {
                var part=surfaces[j];
                if(!part || !part.enabled || !part.gameObject.activeInHierarchy || !part.transform.IsChildOf(referenceFrame))continue;
                var bounds=part.localBounds;var m=rig*part.transform.localToWorldMatrix;
                var center=m.MultiplyPoint3x4(bounds.center);
                if(Mathf.Abs(center.x)>.015f)continue;
                var e=bounds.extents;
                float Ext(int n)=>Mathf.Abs(m[n,0])*e.x+Mathf.Abs(m[n,1])*e.y+Mathf.Abs(m[n,2])*e.z;
                float x=Ext(0),y=Ext(1),z=Ext(2);
                float rear=y-Mathf.Abs(center.y+mid);
                float tall=z-Mathf.Abs(center.z-height);
                if(x<.009f || x>.037f || y<.042f || z<.030f || rear<.011f || tall<.015f)continue;
                float score=Mathf.Abs(center.x)+Mathf.Abs(x-span)-.40f*Mathf.Min(rear,.052f)-.64f*Mathf.Min(tall,.045f);
                if(score>=lowest)continue;
                lowest=score;chosenPart=j;
                at=new Vector3(Mathf.Clamp(center.x,-.003f,.003f),height,mid);
                size=new Vector3(Mathf.Clamp(x,.011f,span+.0025f),.046f,span+.0035f);
            }
            return chosenPart>=0;
        }

        // A full-length stock can continue under the hand. Its rear
        // section makes the whole bounds much taller than the fore-end.
        // Do not mistake a narrow barrel above it for the supporting face.
        private bool FindIntegralSupport(Matrix4x4 rig,Vector3 hand,int current,Vector3 oldSize,
            out int index,out Vector3 center,out Vector3 extent)
        {
            index=-1;center=extent=default;
            bool Slot(MeshRenderer part,string key)
            {
                for(var node=part.transform;node && node!=referenceFrame;node=node.parent)
                    if(node.name==key)return true;
                return false;
            }
            if(current>=0 && (!surfaces[current] || !Slot(surfaces[current],"mod_barrel") ||
               Slot(surfaces[current],"mod_handguard")))return false;
            float thumb=rig.MultiplyPoint3x4(driver[10].position).z;
            float under=rig.MultiplyPoint3x4((driver[12].position+driver[15].position+driver[18].position)/3f).z;
            float radius=Mathf.Clamp(.5f*(thumb-under)+.002f,.013f,.029f);
            float rise=under+radius+.012f;
            float best=0;
            for(int i=0;i<surfaces.Count;i++)
            {
                var part=surfaces[i];
                if(!part || !part.enabled || !part.gameObject.activeInHierarchy)continue;
                var b=part.localBounds;var m=rig*part.transform.localToWorldMatrix;
                var c=m.MultiplyPoint3x4(b.center);
                if(Mathf.Abs(c.x)>.02f || c.y<hand.y+.027f || c.z>=rise)continue;
                float Ext(int n)=>Mathf.Abs(m[n,0])*b.extents.x+Mathf.Abs(m[n,1])*b.extents.y+Mathf.Abs(m[n,2])*b.extents.z;
                float length=Ext(1),width=Ext(0),height=Ext(2);
                if(length<.115f || width<.014f || width>.043f || width<oldSize.x+.002f ||
                   length-Mathf.Abs(c.y-hand.y)<.028f || Mathf.Abs(c.z-rise)>height+.008f ||
                   !Slot(part,"mod_stock"))continue;
                float coverage=length-Mathf.Abs(c.y-hand.y);
                if(coverage<=best)continue;
                best=coverage;index=i;
                center=new Vector3(c.x,rise,-hand.y);
                extent=new Vector3(width,radius,length);
            }
            return index>=0;
        }

        // An overhand animation can wrap an outboard handle. Its axis
        // need not coincide with either the barrel or the attachment root.
        // Locate the patch inside the curl of the observed fingers, then
        // require a separate active mesh spanning that same patch.
        private bool FindOffsetSupport(Matrix4x4 rig,Vector3 hand,out int index,out Vector3 center,out Vector3 extent)
        {
            index=-1;center=extent=default;
            if(Mathf.Abs(hand.x)<.048f)return false;
            Vector3 At(int k)=>rig.MultiplyPoint3x4(driver[k].position);
            var start=(At(11)+At(14)+At(17))/3f;
            var top=(At(12)+At(15)+At(18))/3f;
            var end=(At(13)+At(16)+At(19))/3f;
            var bottom=At(10);
            float side=Mathf.Sign(hand.x);
            if(side*At(Wrist).x<.074f || side*(start.x-top.x)<.018f || top.z-end.z<.008f)return false;
            var axis=Vector3.Lerp((top+end)*.5f,start,.26f);
            axis.z=Mathf.Lerp(bottom.z,top.z,.43f);
            if(Mathf.Abs(axis.x)<.04f)return false;
            float best=float.PositiveInfinity;
            for(int i=0;i<surfaces.Count;i++)
            {
                var v=surfaces[i];
                if(!v || !v.enabled || !v.gameObject.activeInHierarchy || !v.transform.IsChildOf(referenceFrame))continue;
                var b=v.localBounds;var m=rig*v.transform.localToWorldMatrix;
                var c=m.MultiplyPoint3x4(b.center);
                if(c.x*side<.027f || Mathf.Abs(c.y-axis.y)>.088f)continue;
                float Ext(int j)=>Mathf.Abs(m[j,0])*b.extents.x+Mathf.Abs(m[j,1])*b.extents.y+Mathf.Abs(m[j,2])*b.extents.z;
                float w=Ext(0),length=Ext(1),h=Ext(2);
                if(w<.008f || w>.078f || h<.007f || h>.057f || length<.024f ||
                   Mathf.Abs(c.x-axis.x)>w+.004f || Mathf.Abs(c.y-axis.y)>length-.012f ||
                   Mathf.Abs(c.z-axis.z)>h+.002f)continue;
                float error=(c-axis).sqrMagnitude;
                if(error>=best)continue;
                index=i;best=error;
                center=new Vector3(axis.x,axis.z,-axis.y);
                float radius=Mathf.Clamp(.5f*(top.z-bottom.z),.010f,.021f);
                extent=new Vector3(Mathf.Min(w,radius),Mathf.Min(h,radius),length);
            }
            return index>=0;
        }

        // The native overhand animation curls around an outboard handle.
        // The wrist and knuckles retain that plane. Lay successive links
        // tangent to the section below each finger, respecting the actual
        // skin's widths and lengths. The thumb travels around the underside.
        private void SeatOffsetSupport(HandSurface frame)
        {
            var section=sections[0];var pivot=nativePivots[0];
            bool measured=section!=null && section.HasTravel && pivot;
            float blend=measured?section.Blend:0;
            var local=measured?section.CoordinatesIn(pivot):default;
            var side=Vector3.Dot(p[Wrist]-frame.Center,frame.Right)<0?frame.Right:-frame.Right;
            var up=frame.Across;var normal=Vector3.Cross(up,side).normalized;
            var middle=p[14]-frame.Center;
            float pad=shape.FingerPad[14];
            float radius=Mathf.Min(frame.Horizontal,frame.Vertical);
            float start=-(radius+pad*.78f+shape.FingerAxis[14].magnitude*.18f+Mathf.Max(0,.0095f-pad));
            float height=radius*.63f;
            var move=side*Mathf.Clamp(start-Vector3.Dot(middle,side),-.036f,.028f)+
                     up*Mathf.Clamp(height-Vector3.Dot(middle,up),-.024f,.020f);
            float tipEdge=Vector3.Dot(p[20]-frame.Center,frame.Axis);
            move-=frame.Axis*Mathf.Clamp(tipEdge-radius*1.69f,0,.004f);
            for(int k=Wrist;k<SideCount;k++)p[k]+=move;
            for(int i=Digits;i<SideCount;i+=3)
            {
                bool thumb=i==Digits;
                float sign=thumb?-1:1;
                Vector3 prior=default;
                for(int j=i;j<i+3;j++)
                {
                    if(!shape.CanBend[j])break;
                    var axis=j==i+2?shape.DistalCap[j]:shape.FingerAxis[j];
                    float step=axis.magnitude;
                    if(step<.001f)break;
                    var center=frame.Center;float r=radius;
                    if(measured && section.LoopAt(local.MultiplyPoint3x4(p[j]).z,out var cut))
                    {
                        center+=blend*(cut.x*frame.Right+cut.y*up);
                        r=Mathf.Lerp(r,cut.z,blend);
                    }
                    var delta=p[j]-center;
                    float x=Vector3.Dot(delta,side),y=sign*Vector3.Dot(delta,up);
                    float length=Mathf.Sqrt(x*x+y*y);
                    if(length<.001f)break;
                    float thickness=shape.FingerPad[j];
                    if(j<i+2)thickness=Mathf.Lerp(thickness,shape.FingerPad[j+1],.40f);
                    float limit=r+thickness+(thumb?.0008f:j==i?-.0007f:.00175f);
                    float sweep=length>limit?Mathf.Acos(limit/length):
                        -Mathf.Min(.36f,(limit-length)*1.5f/step);
                    float theta=Mathf.Atan2(y,x)-sweep;
                    var tangent=side*Mathf.Sin(theta)-sign*up*Mathf.Cos(theta);
                    // Preserve the index-to-little spacing from the palm.
                    // Only the drift along the handle follows the clip.
                    float travel=j==i+2?0:Vector3.Dot(driver[j+1].position-driver[j].position,frame.Axis);
                    if(thumb)travel+=step*.087f;
                    float lean=Mathf.Clamp(travel/step,thumb?-.33f:-.16f,thumb?.55f:.16f);
                    var goal=(tangent+frame.Axis*lean).normalized;
                    var hinge=normal*sign;
                    if(j>i)
                    {
                        float angle=Vector3.SignedAngle(prior,goal,hinge);
                        float max=thumb?(j==i+1?50f:68f):(j==i+1?102f:78f);
                        if(angle>max || angle<0)goal=Quaternion.AngleAxis(Mathf.Clamp(angle,0,max),hinge)*prior;
                    }
                    var target=Quaternion.LookRotation(goal,hinge)*Quaternion.Inverse(shape.DigitFrame[j]);
                    if(thumb)target=Aligned(q[j],axis,goal);
                    q[j]=Quaternion.RotateTowards(q[j],target,thumb?41f:64f);
                    prior=(q[j]*axis).normalized;
                    if(j<i+2)p[j+1]=p[j]+q[j]*axis;
                }
            }
            ConstrainDigits(0);
            if(!measured)return;
            for(int i=Digits;i<SideCount;i+=3)
                SeatHandleDigit(i,local,section,i==Digits?up:side,up,blend);
            // The thumb stays under the loop. Separate its pads only
            // after the neighbouring fingers have reached their own seats.
        }

        // A terminal pad can touch a small handle while the middle
        // phalanx still floats over it. Refine the three links together
        // against the actual glove. Only called on the acquisition of a
        // measured side handle. No joint length or skin weight is changed.
        private readonly Vector3[] distalReach=new Vector3[3*48];
        private void WrapOffsetFinger(int first,Matrix4x4 local,NativeHandSection section)
        {
            if(!shape.CanBend[first] || !shape.CanBend[first+1] || !shape.CanBend[first+2])return;
            var start=p[first];var middle=p[first+1]-start;var end=p[first+2]-start;
            var transform=local*Matrix4x4.Translate(start);
            int n=0,n1=0,n2=0;
            for(int k=0;k<3;k++)
            {
                if(k==1)n1=n;
                if(k==2)n2=n;
                foreach(var item in shape.Crease[first+k])
                {
                    var delta=ProbePosition(item)-start;
                    if(delta.sqrMagnitude<.00013f || n>=gripPoints.Length)continue;
                    var w=item.Weight;
                    float Influence(int i)=>(w.boneIndex0==i?w.weight0:0)+(w.boneIndex1==i?w.weight1:0)+
                        (w.boneIndex2==i?w.weight2:0)+(w.boneIndex3==i?w.weight3:0);
                    float tip=Influence(first+2);
                    var a=(delta-middle)*(tip+Influence(first+1));
                    var b=(delta-end)*tip;
                    gripPoints[n]=delta-a;gripReach[n]=a-b;distalReach[n]=b;n++;
                }
            }
            if(n1<2 || n2-n1<2 || n-n2<2)return;
            var baseFrame=q[first]*shape.DigitFrame[first];
            var midFrame=q[first+1]*shape.DigitFrame[first+1];
            var tipFrame=q[first+2]*shape.DigitFrame[first+2];
            float Bend(Quaternion x,Quaternion y)
            {
                var v=Quaternion.Inverse(x)*(y*Vector3.forward);
                return Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg;
            }
            var rootAxis=baseFrame*Vector3.up;
            var midAxis=midFrame*Vector3.up;
            float hinge=Bend(baseFrame,midFrame),tipFlex=Bend(midFrame,tipFrame);
            var best=Vector3.zero;float cost=float.MaxValue;
            void Test(float root,float flex,float cap)
            {
                if(root< -18 || root>26 || flex+hinge<0 || flex+hinge>108 ||
                   cap+tipFlex<0 || cap+tipFlex>83)return;
                float energy=3e-10f*(root*root+.34f*flex*flex+.25f*cap*cap);
                if(energy>=cost)return;
                var pose=Quaternion.AngleAxis(root,rootAxis);
                var at=transform*Matrix4x4.Rotate(pose);
                var bend=Quaternion.AngleAxis(flex,rootAxis);
                var terminal=Quaternion.AngleAxis(cap,midAxis);
                float d0=-.013f,d1=d0,d2=d0;
                for(int j=0;j<n;j++)
                {
                    var v=gripPoints[j]+bend*(gripReach[j]+terminal*distalReach[j]);
                    float depth=section.SignedOverlap(at.MultiplyPoint3x4(v));
                    if(depth>0 && energy+depth*depth*2>=cost)return;
                    if(j<n1)d0=Mathf.Max(d0,depth);
                    else if(j<n2)d1=Mathf.Max(d1,depth);
                    else d2=Mathf.Max(d2,depth);
                }
                float Loss(float d)=>d>0?d*d*2.1f:.18f*d*d;
                energy+=Loss(d0)+Loss(d1)+Loss(d2);
                if(energy<cost){cost=energy;best=new Vector3(root,flex,cap);}
            }
            Test(0,0,0);
            if(cost<.0000012f)return;
            for(int a=-12;a<=24;a+=6)
            for(int b=-48;b<=24;b+=12)
            for(int c=-36;c<=24;c+=12)Test(a,b,c);
            for(int step=3;step>=1;step-=2)
            {
                var v=best;
                for(int a=-1;a<=1;a++)
                for(int b=-1;b<=1;b++)
                for(int c=-1;c<=1;c++)Test(v.x+a*step,v.y+2*b*step,v.z+2*c*step);
            }
            var rootTurn=Quaternion.AngleAxis(best.x,rootAxis);
            var second=rootTurn*Quaternion.AngleAxis(best.y,rootAxis);
            var last=second*Quaternion.AngleAxis(best.z,midAxis);
            q[first]=rootTurn*q[first];q[first+1]=second*q[first+1];q[first+2]=last*q[first+2];
            p[first+1]=p[first]+q[first]*shape.FingerAxis[first];
            p[first+2]=p[first+1]+q[first+1]*shape.FingerAxis[first+1];
        }

        // GetComponentsInChildren can reorder IL2CPP wrappers when a magazine
        // is reparented. Compare native IDs and roles without relying on order.
        private HashSet<(int Id,bool Handle)> supportParts=new HashSet<(int,bool)>();
        private HashSet<(int Id,bool Handle)> nextSupportParts=new HashSet<(int,bool)>();
        private bool hasHandle;
        private int b25Surface=-1;
        private void TrackSupportGeometry(Transform root)
        {
            nextSupportParts.Clear();
            hasHandle=false;
            b25Surface=-1;
            for(int i=0;i<surfaces.Count;i++)
            {
                var part=surfaces[i];
                if(!part || !part.enabled || !part.gameObject.activeInHierarchy || !SupportBranch(part.transform,root))continue;
                hasHandle=true;
                nextSupportParts.Add((part.GetInstanceID(),true));
                if(part.name.StartsWith("foregrip_all_zenit_b25u_rk_1_LOD",StringComparison.OrdinalIgnoreCase))
                    b25Surface=i;
            }
            // A handguard can finish loading after the receiver has already
            // been sampled. Invalidate that provisional seat, including its
            // motion history, but keep it across mere renderer reordering.
            foreach(var part in foreEnds)
                if(part && part.enabled && part.gameObject.activeInHierarchy)
                    nextSupportParts.Add((part.GetInstanceID(),false));
            if(supportParts.SetEquals(nextSupportParts))return;
            var previous=supportParts;
            supportParts=nextSupportParts;
            nextSupportParts=previous;
            retainedSurface[0]=null;sections[0]=null;chosen[0]=-1;preparedGrip[0]=default;
            consecutive[0]=0;nativeLocal[0]=default;
            haveShape[0]=false;settledPose[0]=default;neutralContact[0]=default;
        }

        // RK-1 on B-25U combines the rail adapter and the 45-degree handle
        // in one mesh. Both EFT hand poses wrap the shaft 65 mm from the
        // mount origin. Use the attachment root since the LOD origins differ.
        private static Vector3 B25Seat(Matrix4x4 mount,ref Matrix4x4 rig,out Vector3 right,out Vector3 up,out Vector3 front)
        {
            var center=mount.MultiplyPoint3x4(new Vector3(.05110f,.04082f,-.00340f));
            up=mount.MultiplyVector(new Vector3(-1,-1,0)).normalized;
            right=Vector3.Cross(up,Vector3.down).normalized;
            front=Vector3.Cross(right,up).normalized;
            // NativeHandSection reads columns in (x,-y,z). Rotate its
            // triangle samples into the very same frame as the hand.
            var align=Matrix4x4.identity;
            align.SetRow(0,right);
            align.SetRow(1,-front);
            align.SetRow(2,up);
            rig=align*rig;
            var point=align.MultiplyPoint3x4(center);
            return new Vector3(point.x,point.z,-point.y);
        }

        private bool FindSupportGeometry(Matrix4x4 rig,Vector3 hand,out int found,out Vector3 center,out Vector3 extent)
        {
            found=-1;center=extent=default;
            if(!hasHandle)return false;
            Vector3 knuckles=rig.MultiplyVector(driver[11].position-driver[20].position);
            if(knuckles.z<.019f || knuckles.z<Mathf.Abs(knuckles.y)*.67f)return false;
            var middle=rig.MultiplyPoint3x4(driver[14].position);
            float best=float.MaxValue;
            for(int i=0;i<surfaces.Count;i++)
            {
                var v=surfaces[i];
                if(!v || !v.enabled || !v.gameObject.activeInHierarchy)continue;
                var b=v.localBounds;
                var m=rig*v.transform.localToWorldMatrix;
                var c=m.MultiplyPoint3x4(b.center);
                if(c.z>-.022f || Mathf.Abs(c.x)>.035f || Mathf.Abs(c.y-hand.y)>.092f)continue;
                var e=b.extents;
                float Ext(int j)=>Mathf.Abs(m[j,0])*e.x+Mathf.Abs(m[j,1])*e.y+Mathf.Abs(m[j,2])*e.z;
                float h=Ext(2),w=Ext(0),l=Ext(1);
                if(h<.010f || h>.094f || l<.009f || l>.092f || w<.007f || w>.040f ||
                   Mathf.Abs(c.z-middle.z)>h+.028f || Mathf.Abs(c.y-middle.y)>l+.031f ||
                   !SupportBranch(v.transform,referenceFrame))continue;
                float score=Mathf.Abs(middle.z-c.z)+Mathf.Abs(hand.y-c.y)+Mathf.Abs(w-.015f)*.5f;
                if(score>=best)continue;
                best=score;found=i;
                center=new Vector3(c.x,Mathf.Clamp(middle.z,c.z-h*.48f,c.z+h*.48f),-c.y);
                extent=new Vector3(w,h,l);
            }
            return found>=0;
        }

        // A supporting hand already has a usable palm orientation and a
        // thumb travelling up the side of the handguard. Fit the visible
        // knuckles to the live handle instead of wrapping all five digits
        // around the barrel or around the same circular cross section.
        private void SeatSupportHandle(HandSurface frame)
        {
            var section=sections[0];
            var pivot=nativePivots[0];
            var right=frame.Right;
            var forward=frame.Across;
            // Local fingers may be shorter than the host's. Leave the
            // proximal arc against the near side of the real grip.
            var root=p[14];
            float x=Vector3.Dot(root-frame.Center,right);
            float pad=Mathf.Max(shape.FingerPad[14],shape.PalmDepth[0]*.55f);
            float fromEdge=frame.Horizontal+pad+.003f;
            var shift=-right*Mathf.Clamp(x+fromEdge,-.009f,.012f);
            float y=Vector3.Dot(driver[14].position-root,frame.Axis);
            shift+=frame.Axis*Mathf.Clamp(y,-.012f,.012f);
            for(int k=Wrist;k<SideCount;k++)p[k]+=shift;

            // The proximal links follow their real joint directions. In
            // this rig the driver hierarchy includes camera compression.
            // Match its directions while walking the skin's own lengths.
            for(int k=Digits;k<=10;k++)
            {
                var axis=k==10?shape.DistalCap[k]:shape.FingerAxis[k];
                var near=k==10?driver[k].rotation*Vector3.left:driver[k+1].position-driver[k].position;
                if(axis.sqrMagnitude>1e-9f && near.sqrMagnitude>1e-9f)
                    q[k]=Quaternion.RotateTowards(q[k],Aligned(q[k],axis,near),30f);
                if(k<10)p[k+1]=p[k]+q[k]*axis;
            }
            var thumb=p[10]-p[8];
            var goal=driver[10].position-p[8];
            if(thumb.sqrMagnitude>.0001f && goal.sqrMagnitude>.0001f)
            {
                var turn=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(thumb,goal),19f);
                for(int k=8;k<=10;k++)q[k]=turn*q[k];
                p[9]=p[8]+q[8]*shape.FingerAxis[8];
                p[10]=p[9]+q[9]*shape.FingerAxis[9];
            }
            // A short metacarpal can leave the thumb base too low even
            // when its tip touches the correct surface. Roll around the
            // loaded middle knuckle. Retain the curl of the other fingers
            // in world space and reseat them on the measured patch below.
            var direction=driver[10].position-driver[8].position;
            float travel=Vector3.Dot(direction,forward);
            float extension=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.020f,.036f,travel))*
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.038f,.018f,Mathf.Abs(Vector3.Dot(direction,right))));
            float low=Vector3.Dot(driver[9].position-p[9],frame.Axis);
            if(low>.003f && extension>.001f)
            {
                float lever=Mathf.Max(.038f,Vector3.Dot(p[14]-p[9],forward));
                float pitch=Mathf.Min(24f,Mathf.Atan2(low*.95f,lever)*Mathf.Rad2Deg)*extension;
                // A full rotation of the palm also swings the little
                // knuckle into the back face. Divide the lift between
                // the wrist and the thumb's base, leaving its IP joint alone.
                float body=Mathf.Min(4.5f,pitch*.28f);
                var raise=Quaternion.AngleAxis(body,right);
                p[Wrist]=p[14]+raise*(p[Wrist]-p[14])+frame.Axis*Mathf.Min(.004f,low*.18f)*extension;
                q[Wrist]=raise*q[Wrist];
                var reach=Quaternion.AngleAxis(pitch,right);
                for(int k=8;k<=10;k++)q[k]=reach*q[k];
                RebuildFingers(0);
            }
            if(section==null || !section.HasTravel || !pivot)return;
            var local=section.CoordinatesIn(pivot);
            float blend=section.Blend;
            // A wide cuff or a thick palm can skim the back of the
            // handle. Pivot about the knuckles so the heel moves clear
            // without walking the resting fingertips away from the grip.
            float pressure=0;
            foreach(var point in shape.Heel)
            {
                var test=p[Wrist]+q[Wrist]*point;
                var v=local.MultiplyPoint3x4(test);
                float overlap=section.SignedOverlap(v);
                if(overlap>-.0002f)pressure=Mathf.Max(pressure,overlap+2*Mathf.Max(0,v.x)+.0004f);
            }
            // The wrist and forearm roll helpers are solved after the
            // palm. Use their folded envelope with a margin for the roll;
            // keep the correction bounded and pivot about the finger bases.
            float rim=0;
            foreach(var point in shape.HandleRim)
            {
                var v=local.MultiplyPoint3x4(p[Wrist]+q[Wrist]*point);
                float inside=section.SignedOverlap(v);
                if(inside>0)rim=Mathf.Max(rim,inside+2*Mathf.Max(0,v.x));
            }
            pressure=Mathf.Max(pressure,Mathf.Clamp((rim-.006f)*.95f,0,.0135f));
            if(pressure>.0003f)
            {
                var fulcrum=(p[11]+p[20])*.5f;
                var lever=p[Wrist]-fulcrum;
                var move=-right*(Mathf.Min(.017f,pressure*1.24f)*blend);
                var turn=Quaternion.RotateTowards(Quaternion.identity,
                    Quaternion.FromToRotation(lever,lever+move),12f);
                p[Wrist]=fulcrum+turn*lever+move*.19f;
                for(int j=Wrist;j<SideCount;j++)q[j]=turn*q[j];
                RebuildFingers(0);
            }
            float nearPad=0;
            foreach(var point in shape.HandlePalm)
            {
                var v=local.MultiplyPoint3x4(p[Wrist]+q[Wrist]*point);
                if(v.x<0)nearPad=Mathf.Max(nearPad,section.TravelDepth(v));
            }
            if(nearPad>.0006f)
            {
                var takeUp=right*(Mathf.Min(.0038f,nearPad-.0003f)*blend);
                for(int i=Wrist;i<SideCount;i++)p[i]-=takeUp;
            }
            // Keep relative joint poses fixed during contact refinement.
            // Moving a pad by forcing the terminal joint would undo the
            // limits, especially on a small hand or a fingerless glove.
            ConstrainDigits(0);
            for(int first=Digits;first<SideCount;first+=3)
                SeatHandleDigit(first,local,section,right,forward,blend);
        }

        private readonly Vector3[] gripPoints=new Vector3[3*48];
        private readonly Vector3[] gripReach=new Vector3[3*48];

        // A wrist interpolation can still skim the bevel of an attached
        // handle after the contact solve. Check the complete pad, including
        // seam vertices, and pivot the entire thumb away from the near wall.
        private bool ClearNativeThumb()
        {
            var surface=targets[0];var section=sections[0];
            bool cradle=!surface.Column && !surface.Overhand && !surface.Joined;
            if((!surface.Column && !cradle) || surface.Paired || surface.OffsetLoop || activeArt!=null ||
               (cradle && (confidence[0]<.995f || section==null || section.Moving)) ||
               section==null || !section.HasTravel || !nativePivots[0] || confidence[0]<.17f ||
               lastGestureBlend>.01f || supportAway || wristAway)return false;
            var local=section.CoordinatesIn(nativePivots[0]);
            var cap=p[10]+q[10]*shape.DistalCap[10];
            var tangent=Vector3.Cross(cap-p[8],-surface.Right);
            if(tangent.sqrMagnitude<.0004f)return false;
            tangent.Normalize();
            float clearance=0;
            foreach(var pad in shape.OuterThumbPads)
            {
                var point=ProbePosition(pad);
                var coordinates=local.MultiplyPoint3x4(point);
                if(coordinates.x>.0004f)continue;
                // On a horizontal fore-end measure the nearest wall, not the
                // width of the entire stock at a bevel. Rotate the whole thumb
                // around its base only for an actual intersection.
                float pressure=cradle ? section.BearingDistance(coordinates) :
                    section.SignedOverlap(coordinates)+.00059f;
                if(cradle)
                {
                    if(pressure<.0003f)continue;
                    pressure+=.00035f;
                }
                if(pressure<=0)continue;
                float gain=-local.MultiplyVector(Vector3.Cross(tangent,point-p[8])).x;
                if(gain>(cradle?.018f:.023f))clearance=Mathf.Max(clearance,pressure/gain);
            }
            if(clearance<.00048f)return false;
            var turn=Quaternion.AngleAxis(Mathf.Min(cradle?10f:5.2f,Mathf.Rad2Deg*clearance),tangent);
            for(int i=8;i<=10;i++)
            {
                q[i]=turn*q[i];
                if(i<10)p[i+1]=p[i]+q[i]*shape.FingerAxis[i];
            }
            if(cradle && motion!=SignatureAction.Inspect && !interacting && clearance>.012f)
                RestThumbOnWall(surface,section,local,Mathf.Min(10f,Mathf.Rad2Deg*clearance));
            return true;
        }

        // Clearing the thicker base of a layered fore-end can lift the
        // whole thumb off the side. Let the two outer links close as a unit
        // around the MCP, without changing IP flexion or moving the palm.
        private void RestThumbOnWall(HandSurface surface,NativeHandSection section,Matrix4x4 local,float opening)
        {
            if(!shape.CanBend[8] || !shape.CanBend[9] || !shape.CanBend[10])return;
            var axis=Vector3.Cross(p[10]-p[9],surface.Right);
            if(axis.sqrMagnitude<.0001f)return;
            axis.Normalize();
            var baseFrame=Quaternion.Inverse(q[8]*shape.DigitFrame[8]);
            var mid=q[9];var tip=q[10];var end=p[10];
            float score=float.MaxValue;
            Quaternion best=Quaternion.identity;
            int count=0;
            float limit=Mathf.Min(14f,opening*1.6f);
            for(int k=0;k<=8;k++)
            {
                float degrees=limit*k/8f;
                var turn=Quaternion.AngleAxis(degrees,axis);
                if(k!=0 && BendInPlane(baseFrame*turn*mid*shape.DigitFrame[9],true,false,out _))continue;
                q[9]=turn*mid;q[10]=turn*tip;
                p[10]=p[9]+turn*(end-p[9]);
                float pressure=0,nearest=-.016f;
                count=0;
                foreach(var pad in shape.OuterThumbPads)
                {
                    var point=local.MultiplyPoint3x4(ProbePosition(pad));
                    if(point.x>0)continue;
                    float d=section.BearingDistance(point);
                    pressure=Mathf.Max(pressure,d);
                    if(pad.Weight.boneIndex0==10){nearest=Mathf.Max(nearest,d);count++;}
                }
                if(k==0 && (count<3 || nearest>-.002f))break;
                if(count<3)continue;
                float gap=Mathf.Min(0f,nearest+.0008f);
                float loss=gap*gap+12f*pressure*pressure+degrees*degrees*1e-9f;
                if(k>0 && pressure>.00075f)continue;
                if(loss<score){score=loss;best=turn;}
            }
            q[9]=best*mid;q[10]=best*tip;
            p[10]=p[9]+best*(end-p[9]);
        }

        private Vector3[] triggerBase,triggerSpan,triggerTail;

        // A separate pistol grip ends below the trigger opening. A fit to
        // that mesh alone can fold the index beneath the receiver. Probe
        // the guard as a separate shape and use the native distal knuckle
        // to select the side on which the finger belongs.
        private void KeepTriggerOpening(HandSurface f,NativeHandSection section,Matrix4x4 local)
        {
            const int first=SideCount+11;
            if(!driver[first+2] || !shape.CanBend[first] || !f.Column || f.Joined)return;
            var skin=shape.PrimaryDigits[1];
            if(skin==null || skin.Points.Length<3)return;
            var pivot=p[first];
            var end=p[first+2]-pivot;
            var departure=Vector3.Cross(end,f.Axis);
            if(departure.sqrMagnitude<.00004f)return;
            departure.Normalize();
            var target=driver[first+2].position-pivot;
            var higher=Vector3.Dot(target-end,f.Axis);
            if(higher<.002f || target.sqrMagnitude>.0225f)return;
            int total=0;
            float original=-.05f;
            if(triggerBase==null || triggerBase.Length<skin.Points.Length)
            {
                triggerBase=new Vector3[skin.Points.Length];
                triggerSpan=new Vector3[skin.Points.Length];
                triggerTail=new Vector3[skin.Points.Length];
            }
            var middle=p[first+1]-pivot;
            foreach(var site in skin.Points)
            {
                var vertex=ProbePosition(site);
                original=Mathf.Max(original,section.HousingDepth(local.MultiplyPoint3x4(vertex)));
                if((vertex-pivot).sqrMagnitude<.000085f)continue;
                var b=site.Weight;
                Vector3 Part(int k,float w)=>w>.000001f && k>=first && k<=first+2?
                    w*(p[k]-pivot+q[k]*(site.Local-shape.Rest[k])):Vector3.zero;
                var travel=Part(b.boneIndex0,b.weight0)+Part(b.boneIndex1,b.weight1)+
                    Part(b.boneIndex2,b.weight2)+Part(b.boneIndex3,b.weight3);
                Vector3 Tail(int k,float w)=>w>.000001f && k>first && k<=first+2?
                    w*(p[k]-p[first+1]+q[k]*(site.Local-shape.Rest[k])):Vector3.zero;
                triggerBase[total]=vertex-travel;
                triggerSpan[total]=travel;
                triggerTail[total++]=Tail(b.boneIndex0,b.weight0)+Tail(b.boneIndex1,b.weight1)+
                    Tail(b.boneIndex2,b.weight2)+Tail(b.boneIndex3,b.weight3);
            }
            if(original<.00085f || total==0)return;
            var basis=q[first]*shape.DigitFrame[first];
            var home=Quaternion.Inverse(q[SideCount+Wrist]*shape.DigitFrame[first]);
            var best=Quaternion.identity;
            var flex=Quaternion.identity;
            var hinge=basis*Vector3.up;
            var incoming=Quaternion.Inverse(basis)*(q[first+1]*shape.DigitFrame[first]*Vector3.forward);
            float curl=Mathf.Atan2(incoming.x,incoming.z)*Mathf.Rad2Deg;
            var at=Vector3.zero;
            float minCost=float.MaxValue;
            float worst=float.MaxValue;
            void Test(float lift,float yaw,float opening=0)
            {
                float turn=lift*lift+yaw*yaw;
                if(lift<0 || lift>24 || Mathf.Abs(yaw)>13 || turn>648)return;
                var rot=Quaternion.AngleAxis(yaw,f.Axis)*Quaternion.AngleAxis(lift,departure);
                if(turn>.001f && OutsideKnuckleLimits(home*(rot*basis),1))return;
                if(opening>18 || opening< -7 || curl-opening<5 || curl-opening>105)return;
                var bend=Quaternion.AngleAxis(-opening,hinge);
                var difference=rot*(middle+bend*(end-middle))-target;
                float price=2.7e-9f*turn+3.3e-9f*opening*opening+.009f*difference.sqrMagnitude;
                if(price>=minCost)return;
                float peak=0,sum=0;
                for(int i=0;i<total;i++)
                {
                    var d=triggerSpan[i]+bend*triggerTail[i]-triggerTail[i];
                    var point=local.MultiplyPoint3x4(triggerBase[i]+rot*d);
                    float overlap=Mathf.Max(section.SignedOverlap(point),section.HousingDepth(point));
                    float excess=Mathf.Max(0,overlap-.00055f);
                    peak=Mathf.Max(peak,excess);
                    sum+=excess*excess;
                    if(price+peak*peak>=minCost)return;
                }
                price+=peak*peak+3*sum/total;
                if(price>=minCost)return;
                best=rot;flex=bend;at=new Vector3(lift,yaw,opening);minCost=price;worst=peak;
            }
            Test(0,0);
            for(int dy=0;dy<=24;dy+=4)
            for(int dx=-12;dx<=12;dx+=4)Test(dy,dx);
            for(float step=2;step>.4f;step*=.5f)
            {
                var prev=at;
                for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)Test(prev.x+i*step,prev.y+j*step);
            }
            if(worst>.00055f && curl>12)
            {
                var reference=at;
                for(int opening=-6;opening<=18;opening+=6)
                for(int y=-5;y<=5;y+=5)
                for(int x=-4;x<=4;x+=4)
                    Test(reference.x+y,reference.y+x,opening);
                for(float s=2;s>=.5f;s*=.5f)
                {
                    var chosen=at;
                    for(int a=-1;a<=1;a++)
                    for(int b=-1;b<=1;b++)
                        Test(chosen.x+s*a,chosen.y+s*b,chosen.z);
                    var current=at;
                    Test(current.x,current.y,current.z+2*s);
                    Test(current.x,current.y,current.z-2*s);
                }
            }
            if(Mathf.Abs(best.w)>.9999999f && Mathf.Abs(flex.w)>.9999999f)return;
            for(int i=first;i<=first+2;i++)
            {
                q[i]=best*(i==first?q[i]:flex*q[i]);
                if(i<first+2)p[i+1]=p[i]+q[i]*shape.FingerAxis[i];
            }
        }

        private void SeatHandleDigit(int first,Matrix4x4 local,NativeHandSection section,
            Vector3 right,Vector3 forward,float blend)
        {
            bool primary=first>=SideCount;
            bool limited=primary && !targets[1].Joined;
            bool thumb=first%SideCount==Digits;
            var origin=p[first];
            int n=0;
            var middle=p[first+1]-origin;
            for(int j=first;j<first+3;j++)
            foreach(var pad in shape.Crease[j])
            {
                var d=ProbePosition(pad)-origin;
                if(d.sqrMagnitude<(thumb?.0009f:.00008f) || n==gripPoints.Length)continue;
                var w=pad.Weight;
                float Part(int b,float f)=>b==first+1 || b==first+2?f:0;
                float tail=Part(w.boneIndex0,w.weight0)+Part(w.boneIndex1,w.weight1)+
                           Part(w.boneIndex2,w.weight2)+Part(w.boneIndex3,w.weight3);
                gripReach[n]=tail*(d-middle);
                gripPoints[n++]=d;
            }
            if(n<3)return;
            Vector3 ray=thumb?p[first+2]+q[first+2]*shape.DistalCap[first+2]-origin:right;
            Vector3 normal=Vector3.Cross(ray,thumb?right:forward).normalized;
            if(normal.sqrMagnitude<.5f)return;
            var baseFrame=q[first]*shape.DigitFrame[first];
            var hinge=baseFrame*Vector3.up;
            var next=Quaternion.Inverse(baseFrame)*(q[first+1]*shape.DigitFrame[first+1]*Vector3.forward);
            float maxOpen=thumb?0:Mathf.Clamp(Mathf.Atan2(next.x,next.z)*Mathf.Rad2Deg-8f,0,52f);
            // A bent finger can escape a narrow mesh by folding back
            // around the near face. That local minimum lies across the
            // handle and is invalid for a digit that started on its front.
            bool wraps=!primary && !thumb && targets[0].Column && !targets[0].Paired;
            var endpoint=p[first+2]+q[first+2]*shape.DistalCap[first+2]-origin;
            float span=wraps?Mathf.Min(.026f,.55f*(shape.FingerAxis[first].magnitude+
                shape.FingerAxis[first+1].magnitude+shape.DistalCap[first+2].magnitude)):0;
            float best=float.MaxValue,bestAngle=0,bestOpen=0,bestDepth=0;
            void Consider(float angle,float open=0)
            {
                if(open<0 || open>maxOpen || Mathf.Abs(angle)>(limited?17f:37f))return;
                float cost=angle*angle*(thumb?2e-9f:4e-9f)+open*open*1.6e-9f;
                if(cost>=best)return;
                var turn=Quaternion.AngleAxis(angle,normal);
                var basis=local*Matrix4x4.TRS(origin,turn,Vector3.one);
                var straighten=Quaternion.AngleAxis(-open,hinge);
                if(wraps)
                {
                    float across=Vector3.Dot(turn*(middle+straighten*(endpoint-middle)),right);
                    float shortfall=Mathf.Max(0,span-across);
                    cost+=shortfall*shortfall*.73f;
                    if(cost>=best)return;
                }
                float top=-.025f,penalty=0;
                for(int i=0;i<n;i++)
                {
                    var v=gripPoints[i];
                    if(open>0)v+=straighten*gripReach[i]-gripReach[i];
                    float d=section.SignedOverlap(basis.MultiplyPoint3x4(v));
                    top=Mathf.Max(top,d);
                    if(d>0)penalty+=d*d;
                    if(top>0 && cost+top*top>=best)return;
                }
                if(top>0)cost+=top*top+2f*penalty/n;
                else if(top<-.00035f)cost+=.34f*(top+.00035f)*(top+.00035f);
                if(cost<best){best=cost;bestAngle=angle;bestOpen=open;bestDepth=top;}
            }
            Consider(0);
            if(best<1.5e-7f || primary && bestDepth<.00085f &&
                (first%SideCount<=11 || bestDepth>=-.0016f))return;
            for(int a=4;a<=(limited?16:32);a+=4)
            {
                Consider(a);
                if(!thumb || a<=12)Consider(-a);
            }
            float centre=bestAngle;
            for(int a=-3;a<=3;a++)if(a!=0)Consider(centre+a);
            if(limited)maxOpen=Mathf.Min(maxOpen,16f);
            if(maxOpen>2f && (bestDepth>.00065f || wraps && best>2.5e-6f))
            {
                // A short distal arc may hit the near wall whichever way
                // the whole digit rotates. Let the middle joint open in
                // its own plane; test the blended skin for each proposal.
                for(int i=1;i<=4;i++)
                {
                    float open=maxOpen*i*.25f;
                    for(int j=-15;j<=(limited?15:35);j+=5)Consider(j,open);
                }
                float x=bestAngle,y=bestOpen;
                for(int i=-2;i<=2;i++)
                for(int j=-2;j<=2;j++)Consider(x+i,y+3*j);
            }
            if(Mathf.Abs(bestAngle)+bestOpen<.01f)return;
            var change=Quaternion.AngleAxis(bestAngle*blend,normal);
            var bend=Quaternion.AngleAxis(-bestOpen*blend,hinge);
            q[first+1]=bend*q[first+1];q[first+2]=bend*q[first+2];
            for(int j=first;j<first+3;j++)
            {
                q[j]=change*q[j];
                if(j<first+2)p[j+1]=p[j]+q[j]*shape.FingerAxis[j];
            }
        }
    }

    internal sealed partial class FirstPersonHandShape
    {
        // The loose oversleeve is a complete disconnected surface. Keep the
        // weights on all five original arm bones, including the wrist. A
        // plain wrist remap alone shears the fabric onto the stock.
        internal int OuterStart=-1;
        private sealed partial class PartBuilder
        {
            private void BindOuterSleeve(FirstPersonHandShape owner,ref Matrix4x4[] bind)
            {
                if(owner.WristWear<Total || owner.CuffPivot[1]>=Total)return;
                int start=SideCount, wrist=start+Wrist;
                var forbid=new HashSet<int>();var sleeves=new HashSet<int>();
                var wide=new Dictionary<int,int>();
                for(int j=0;j<groups.Count;j++)
                {
                    string mat=Materials[j]?Materials[j].name:"";
                    bool cloth=mat.IndexOf("cloth",StringComparison.OrdinalIgnoreCase)>=0 ||
                        mat.IndexOf("sleeve",StringComparison.OrdinalIgnoreCase)>=0 ||
                        mat.IndexOf("cuff",StringComparison.OrdinalIgnoreCase)>=0;
                    bool skin=mat.IndexOf("skin",StringComparison.OrdinalIgnoreCase)>=0 ||
                        mat.IndexOf("zhijia",StringComparison.OrdinalIgnoreCase)>=0;
                    if(!skin && !cloth)continue;
                    foreach(int i in groups[j])
                        if(skin)forbid.Add(component[i]);else sleeves.Add(component[i]);
                }
                var center=owner.Rest[wrist];var axis=(owner.Rest[start+Elbow]-center).normalized;
                bool Outside(int id,float weight)=>weight>0 && (id<start || id>wrist);
                for(int i=0;i<pos.Count;i++)
                {
                    int part=component[i];
                    if(!sleeves.Contains(part))continue;
                    var b=weights[i];
                    if(Outside(b.boneIndex0,b.weight0)||Outside(b.boneIndex1,b.weight1)||
                       Outside(b.boneIndex2,b.weight2)||Outside(b.boneIndex3,b.weight3))
                    {forbid.Add(part);continue;}
                    if(b.boneIndex0!=wrist)continue;
                    var v=pos[i]-center;
                    float along=Vector3.Dot(v,axis);
                    if(along<=-.046f || along>=.07f || (v-along*axis).sqrMagnitude<=.046f*.046f)continue;
                    wide.TryGetValue(part,out int n);wide[part]=n+1;
                }
                sleeves.RemoveWhere(k=>forbid.Contains(k)|| !wide.TryGetValue(k,out int n)||n<12);
                if(sleeves.Count==0)return;
                int baseIndex=owner.OuterStart=bind.Length;
                Array.Resize(ref bind,baseIndex+Wrist+1);
                for(int k=0;k<=Wrist;k++)bind[baseIndex+k]=bind[start+k];
                owner.PaletteSize=bind.Length;
                for(int i=0;i<weights.Count;i++)
                {
                    if(!sleeves.Contains(component[i]))continue;
                    var w=weights[i];
                    if(w.weight0>0)w.boneIndex0+=baseIndex-start;
                    if(w.weight1>0)w.boneIndex1+=baseIndex-start;
                    if(w.weight2>0)w.boneIndex2+=baseIndex-start;
                    if(w.weight3>0)w.boneIndex3+=baseIndex-start;
                    weights[i]=w;
                }
            }
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private float outerWeight;
        private void PoseOuterSleeve()
        {
            int index=shape.OuterStart;
            if(index<Total)return;
            int start=SideCount;
            var center=p[start+Wrist];
            var shift=Vector3.zero;var roll=Quaternion.identity;
            var grip=targets[1];
            if(gloveIndex==115 && activeArt!=null)
            {
                if(grip.Paired && meetingArc>0 && activeArt.GripVisual=="FlorenceSR01_WL")
                {
                    shift=meetingArc*(.00181f*grip.Right-.00279f*grip.Axis-.01841f*grip.Across);
                }
                else if(!grip.Paired && outerWeight>0 && OuterApproach(activeArt.GripVisual,out var move,out float angle))
                {
                    shift=outerWeight*(move.x*grip.Right+move.y*grip.Axis+move.z*grip.Across);
                    roll=Quaternion.AngleAxis(angle*outerWeight,p[start]-center);
                }
            }
            for(int k=0;k<=Wrist;k++)
            {
                var position=center+shift+roll*(p[start+k]-center);
                Palette[index+k].SetPositionAndRotation(position,roll*q[start+k]);
            }
        }

        private static bool OuterApproach(string model,out Vector3 move,out float degrees)
        {
            move=Vector3.zero;degrees=0;
            switch(model)
            {
                case "MitylSSR01_WL":move=new Vector3(-0.006669f,-0.007233f,0.004427f);degrees=-2.551374f;return true;
                case "LiushihSR01_WL":move=new Vector3(0.037713f,-0.02011f,-0.003081f);degrees=-17.688614f;return true;
                case "LiushihSSR01_WL":move=new Vector3(0.03909f,-0.024056f,-0.000577f);degrees=-21.950292f;return true;
                case "MosinnagantR01_WL":move=new Vector3(0.035479f,-0.024409f,-0.003493f);degrees=-20.800557f;return true;
                case "MosinnagantSR01_WL":move=new Vector3(0.034893f,-0.021931f,-0.005522f);degrees=-21.186479f;return true;
                case "RF_SSR_Set004_WL":move=new Vector3(-0.005882f,-0.000178f,0.002868f);degrees=-7.138949f;return true;
                case "RF_SR_Cla_B033_WL":move=new Vector3(0.03825f,-0.022573f,-0.006276f);degrees=-16.699749f;return true;
                case "RF_SR_Cla_C013_WL":move=new Vector3(0.03488f,-0.022741f,-0.004962f);degrees=-20.541475f;return true;
                case "RF_SSR_Cla_Liushih_WL":move=new Vector3(0.037714f,-0.02357f,-0.003505f);degrees=-16.399877f;return true;
                case "RF_SSR_Cla_Mosinnagant_WL":move=new Vector3(0.034675f,-0.024541f,-0.005842f);degrees=-19.769439f;return true;
                case "RF_SSR_Cla_S006_WL":move=new Vector3(0.03706f,0.00874f,-0.002892f);degrees=13.566838f;return true;
                case "RF_SSR_Set015_WL":move=new Vector3(0.036386f,-0.026246f,-0.004857f);degrees=-20.322769f;return true;
                default:return false;
            }
        }
    }
}
