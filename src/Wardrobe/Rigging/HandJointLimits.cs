using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        // Frame z is the physical link towards the next joint or nail, y
        // is the driver's flexion axis in this particular skin's bind space.
        // The same construction gives the correct signs on the mirrored hand.
        internal readonly Quaternion[] DigitFrame=new Quaternion[Total];
        internal readonly Vector3[] DistalCap=new Vector3[Total];
        internal readonly bool[] CanBend=new bool[Total];

        private void BuildDigitFrame(int k,List<Vector3> vertices,List<BoneWeight> skin,bool[] exclude,List<float> scratch)
        {
            int finger=k%SideCount-Digits;
            bool end=finger%3==2;
            Vector3 axis=FingerAxis[k];
            float length=axis.magnitude;
            if(length<.001f)return;
            var direction=axis/length;
            if(end)
            {
                // There is no fourth joint. The baked transform of the last
                // phalanx inherits the preceding link's alignment. Measure the
                // cap of the actual skinned finger, not the glove's bounding box.
                float radius=FingerPad[k]*1.75f;
                scratch.Clear();
                float Depth(int i,out Vector3 v)
                {
                    v=default;
                    if(exclude[i] || skin[i].boneIndex0!=k || skin[i].weight0<.58f)return -1;
                    v=vertices[i]-Rest[k];
                    float t=Vector3.Dot(direction,v);
                    if(t<.003f || t>1.65f*length || (v-direction*t).sqrMagnitude>radius*radius)return -1;
                    return t;
                }
                for(int i=0;i<skin.Count;i++)
                {
                    float t=Depth(i,out _);
                    if(t>0)scratch.Add(t);
                }
                if(scratch.Count>=3)
                {
                    scratch.Sort();
                    float near=scratch[Mathf.CeilToInt(.85f*(scratch.Count-1))];
                    Vector3 sum=default;
                    int n=0;
                    for(int i=0;i<skin.Count;i++)
                        if(Depth(i,out var point)>=near){sum+=point;n++;}
                    if(n>0 && Vector3.Dot(sum.normalized,direction)>.921f)axis=sum/n;
                }
                DistalCap[k]=axis;
            }
            var hinge=Quaternion.Inverse(FromDriver[k])*Vector3.forward;
            if(Vector3.Cross(hinge,axis.normalized).sqrMagnitude<.10f)return;
            DigitFrame[k]=Quaternion.LookRotation(axis,hinge);
            CanBend[k]=true;
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        // Angles here are local to an articulated finger. A world-space
        // angular budget per contact point cannot prevent the tip from
        // rotating backwards when its parent is also steered.
        private static bool BendInPlane(Quaternion relative,bool thumb,bool distal,out Quaternion safe)
        {
            var f=relative*Vector3.forward;
            var u=relative*Vector3.up;
            var r=relative*Vector3.right;
            float flex=Mathf.Atan2(f.x,f.z)*Mathf.Rad2Deg;
            float spread=Mathf.Atan2(f.y,Mathf.Sqrt(f.x*f.x+f.z*f.z))*Mathf.Rad2Deg;
            float roll=Mathf.Atan2(r.y,u.y)*Mathf.Rad2Deg;
            float opening=thumb && !distal?18f:distal?7f:9f;
            float twist=thumb && !distal?23f:distal?10f:14f;
            float low=thumb?(distal?-6f:-9f):-6f;
            float high=thumb?(distal?76f:60f):(distal?84f:109f);
            if(flex>=low && flex<=high && Mathf.Abs(spread)<=opening && Mathf.Abs(roll)<=twist)
            {safe=relative;return false;}
            safe=Quaternion.Euler(-Mathf.Clamp(spread,-opening,opening),
                Mathf.Clamp(flex,low,high),Mathf.Clamp(roll,-twist,twist));
            return true;
        }

        // A broad two-handed contact can use up most of its curl at
        // the knuckle of a short finger. Transfer the excess along that
        // digit instead of folding its root back through the palm.
        private void LimitKnuckle(int first,int wrist)
        {
            var axis=shape.DigitFrame[first];
            var home=q[wrist]*axis;
            var current=q[first]*axis;
            var relative=Quaternion.Inverse(home)*current;
            var dir=relative*Vector3.forward;
            float flex=Mathf.Atan2(dir.x,dir.z)*Mathf.Rad2Deg;
            float side=Mathf.Atan2(dir.y,Mathf.Sqrt(dir.x*dir.x+dir.z*dir.z))*Mathf.Rad2Deg;
            float twist=Mathf.Atan2((relative*Vector3.right).y,(relative*Vector3.up).y)*Mathf.Rad2Deg;
            float span=first-wrist==4?35f:30f;
            if(flex>=-23f && flex<=103f && Mathf.Abs(side)<=span && Mathf.Abs(twist)<=58f)return;
            float desired=Mathf.Clamp(flex,-23f,103f);
            var result=home*Quaternion.Euler(-Mathf.Clamp(side,-span,span),desired,Mathf.Clamp(twist,-58f,58f));
            var correction=result*Quaternion.Inverse(current);
            var middle=q[first+1]*shape.DigitFrame[first+1];
            var link=Quaternion.Inverse(current)*(middle*Vector3.forward);
            float bend=Mathf.Atan2(link.x,link.z)*Mathf.Rad2Deg;
            float more=Mathf.Clamp((flex-desired)*1.3f,-6f-bend,109f-bend);
            var close=correction*Quaternion.AngleAxis(more,current*Vector3.up);
            q[first]=correction*q[first];
            q[first+1]=close*q[first+1];
            q[first+2]=close*q[first+2];
            p[first+1]=p[first]+q[first]*shape.FingerAxis[first];
            p[first+2]=p[first+1]+q[first+1]*shape.FingerAxis[first+1];
        }

        private void ConstrainDigits(int side)
        {
            var basis=shape.DigitFrame;
            var axes=shape.FingerAxis;
            var valid=shape.CanBend;
            for(int i=side+Digits;i<side+SideCount;i+=3)
            {
                int j=i+1,k=i+2;
                if(!valid[i] || !valid[j] || !valid[k])continue;
                bool thumb=i==side+Digits;
                var a=q[i]*basis[i];var b=q[j]*basis[j];var c=q[k]*basis[k];
                bool first=BendInPlane(Quaternion.Inverse(a)*b,thumb,false,out var ab);
                bool second=BendInPlane(Quaternion.Inverse(b)*c,thumb,true,out var bc);
                if(!first && !second){if(!thumb)LimitKnuckle(i,side+Wrist);continue;}
                var distal=shape.DistalCap[k];
                var baseLink=q[i]*axes[i];
                var oldMid=q[j]*axes[j];var oldEnd=q[k]*distal;
                var next=first?a*ab:b;
                var mid=(next*Quaternion.Inverse(basis[j])).normalized;
                var tip=(next*bc*Quaternion.Inverse(basis[k])).normalized;
                // Redistribute the change from the root. Aim the whole
                // corrected chain towards the former pad contact. Never
                // resize a link, drag an isolated joint or move the driver.
                var target=baseLink+oldMid+oldEnd*.82f;
                var reach=baseLink+mid*axes[j]+tip*distal*.82f;
                var turn=Quaternion.identity;
                if(target.sqrMagnitude>.0001f && reach.sqrMagnitude>.0001f)
                    turn=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(reach,target),thumb?22f:18f);
                q[i]=turn*q[i];q[j]=turn*mid;q[k]=turn*tip;
                p[j]=p[i]+q[i]*axes[i];
                p[k]=p[j]+q[j]*axes[j];
                if(!thumb)LimitKnuckle(i,side+Wrist);
            }
        }

        // Solve neighbouring fingers together. Matching each one to a
        // cross section independently lets their distal arcs cross even
        // with individually correct joint angles. Work in the plane of
        // the current support and share the correction at the knuckles.
        private const int Sites=11;
        private readonly Vector3[] padCentres=new Vector3[5*Sites];
        private readonly float[] padWidths=new float[5*Sites];
        private readonly Quaternion[] padMotion=new Quaternion[5];
        private readonly Vector3[] padOrigin=new Vector3[5];

        private void MeasureGrip(int start)
        {
            for(int k=0;k<5;k++)
            {
                int i=start+Digits+k*3;
                padOrigin[k]=p[i];padMotion[k]=Quaternion.identity;
                for(int n=0;n<Sites;n++)
                {
                    int link=System.Math.Min(2,n/3),j=i+link;
                    float u=n%3==0?.2f:n%3==1?.54f:.86f;
                    if(link==0)u=.4f+(n%3)*.25f;
                    if(link==2)u=n==10?.93f:n==9?.81f:.22f+(n%3)*.235f;
                    var v=q[j]*(link<2?shape.FingerAxis[j]:shape.DistalCap[j]);
                    int a=k*Sites+n;
                    padCentres[a]=p[j]-p[i]+v*u;
                    float width=Mathf.Lerp(shape.FingerPad[j],shape.FingerPad[System.Math.Min(j+1,i+2)],u*.7f);
                    padWidths[a]=width*(n==0?.93f:n==10?.52f:n==9?.82f:n==8?.97f:n>=3 && n<=6?1.04f:1)+.00048f;
                }
            }
        }

        private void PivotPads(int k,Vector3 step)
        {
            float magnitude=step.magnitude;
            if(magnitude<.00001f)return;
            var turn=Quaternion.AngleAxis(magnitude*Mathf.Rad2Deg,step/magnitude);
            padMotion[k]=Quaternion.RotateTowards(Quaternion.identity,turn*padMotion[k],k==0?13f:25f);
        }

        private float SpreadPair(int first,int next,Vector3 along,bool thumb)
        {
            var start=padOrigin[first]-padOrigin[next];
            int a=first*Sites,b=next*Sites;
            float worst=.00012f;
            Vector3 arm=default,other=default,direction=default;
            for(int i=a;i<a+Sites;i++)
            {
                if(thumb && i<a+2)continue;
                var x=padMotion[first]*padCentres[i];
                for(int j=b;j<b+Sites;j++)
                {
                    var y=padMotion[next]*padCentres[j];
                    var d=start+x-y;
                    float radius=padWidths[i]+padWidths[j];
                    if(d.sqrMagnitude>(radius+.001f)*(radius+.001f))continue;
                    float gap=radius-d.magnitude;
                    if(!thumb)
                    {
                        float axial=Vector3.Dot(d,along);
                        if(axial<0)gap=radius-axial;
                    }
                    if(gap<=worst)continue;
                    worst=gap;arm=x;other=y;
                    direction=thumb?(d.normalized+along*.32f).normalized:(along*4f+d.normalized).normalized;
                }
            }
            if(direction.sqrMagnitude<.5f)return 0;
            var left=Vector3.Cross(arm,direction);
            var right=Vector3.Cross(other,direction);
            float share=thumb?.35f:1f;
            float take=.81f*Mathf.Min(worst,.0065f)/Mathf.Max(.0008f,left.sqrMagnitude+share*right.sqrMagnitude);
            PivotPads(first,left*take);
            PivotPads(next,-right*(take*share));
            return worst;
        }

        // The cached orientation is the last pose after spacing and
        // limits. A neighbouring finger may have cleared another by
        // moving toward the stock. Look for a small rigid arc that is
        // simultaneously clear of both the physical face and its neighbour.
        private void CheckBearingPads(int start,HandSurface f,CommanderView art,
            HandEnvelope.Contact scene,NativeHandSection section,Matrix4x4 local)
        {
            bool display=art!=null;
            if(display && (!scene.Active || scene.Hull==null) || !display && !f.Joined)return;
            MeasureGrip(start);
            float Height(Vector3 v)
            {
                if(!display)return section.SignedOverlap(local.MultiplyPoint3x4(v));
                float across=scene.Hull.SkinDepth(scene.ToLocal.MultiplyPoint3x4(v))*scene.Depth;
                if(f.Length>.001f)return Mathf.Max(across,scene.Inside(v));
                return across;
            }
            for(int finger=0;finger<5;finger++)
            {
                int first=start+Digits+finger*3;
                bool thumb=finger==0;
                if(first==Digits && HasOuterThumb(f))continue;
                var origin=p[first];
                float peak=-.03f;
                int count=0;
                for(int i=first;i<=first+2;i++)
                    foreach(var pad in shape.Crease[i])
                    {
                        var pos=ProbePosition(pad);
                        var v=pos-origin;
                        if(v.sqrMagnitude<.00008f || count>=gripPoints.Length)continue;
                        var skin=pad.Weight;
                        Vector3 Moving(int k,float w)=>w>0 && k>=first && k<=first+2?
                            (p[k]+q[k]*(pad.Local-shape.Rest[k])-origin)*w:Vector3.zero;
                        var move=Moving(skin.boneIndex0,skin.weight0)+Moving(skin.boneIndex1,skin.weight1)+
                                 Moving(skin.boneIndex2,skin.weight2)+Moving(skin.boneIndex3,skin.weight3);
                        gripReach[count]=move;gripPoints[count]=pos-move;
                        count++;
                        peak=Mathf.Max(peak,Height(pos));
                    }
                bool loose=display && start==0 && thumb && !f.Column && peak<-.0033f;
                if(count<3 || !loose && peak<(display?.00125f:.0026f))continue;
                var ray=p[first+2]+q[first+2]*shape.DistalCap[first+2]-origin;
                if(ray.sqrMagnitude<.0001f)continue;
                var x=Vector3.Cross(ray,f.Right);
                if(x.sqrMagnitude<.00002f)x=Vector3.Cross(ray,f.Axis);
                if(x.sqrMagnitude<.00002f)continue;
                x.Normalize();
                var y=Vector3.Cross(ray,x).normalized;
                var home=Quaternion.Inverse(q[start+Wrist]*shape.DigitFrame[first]);
                var normal=q[first]*shape.DigitFrame[first]*Vector3.forward;
                var winner=Quaternion.identity;
                float best=float.MaxValue;
                var pair=Vector2.zero;
                float span=thumb?28f:16f;
                void Test(float a,float b)
                {
                    float swing=a*a+b*b;
                    if(swing>span*span)return;
                    float cost=swing*1.2e-9f;
                    if(cost>=best)return;
                    var turn=Quaternion.AngleAxis(a,x)*Quaternion.AngleAxis(b,y);
                    if(!thumb && swing>.01f)
                    {
                        var d=home*(turn*normal);
                        float flex=Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
                        if(flex< -23f || flex>103f || Mathf.Abs(d.y)>(finger==1?.572f:.499f))return;
                    }
                    float hit=-.014f,pressure=0;
                    for(int i=0;i<count;i++)
                    {
                        var v=gripPoints[i]+turn*gripReach[i];
                        float d=Height(v);
                        hit=Mathf.Max(hit,d);
                        if(d>0)
                        {
                            pressure+=d*d;
                            if(cost+d*d>best)return;
                        }
                    }
                    float excess=Mathf.Max(0,hit);
                    float gap=Mathf.Min(0,hit+.0006f);
                    cost+=excess*excess+pressure*1.8f/count+(loose?.42f:.085f)*gap*gap;
                    if(cost>=best)return;
                    for(int k=0;k<5;k++)
                    {
                        if(k==finger)continue;
                        float conflict=0;
                        for(int i=finger*Sites+1;i<(finger+1)*Sites;i+=2)
                        {
                            var u=origin+turn*padCentres[i]-padOrigin[k];
                            var before=origin+padCentres[i]-padOrigin[k];
                            for(int j=k*Sites;j<(k+1)*Sites;j+=2)
                            {
                                float width=padWidths[i]+padWidths[j]+.00035f;
                                var fixedPoint=padMotion[k]*padCentres[j];
                                float space=(u-fixedPoint).sqrMagnitude;
                                if(space>=width*width)continue;
                                float prior=Mathf.Min(width,(before-fixedPoint).magnitude);
                                conflict=Mathf.Max(conflict,prior-Mathf.Sqrt(space));
                            }
                        }
                        cost+=conflict*conflict*3;
                        if(cost>=best)return;
                    }
                    if(cost>=best)return;
                    best=cost;winner=turn;pair=new Vector2(a,b);
                }
                Test(0,0);
                for(int i=-4;i<=4;i++)
                for(int j=-4;j<=4;j++)Test(i*span*.25f,j*span*.25f);
                for(float step=span*.125f;step>=.48f;step*=.5f)
                {
                    var at=pair;
                    for(int i=-1;i<=1;i++)
                    for(int j=-1;j<=1;j++)Test(at.x+step*i,at.y+step*j);
                }
                padMotion[finger]=winner;
                for(int k=first;k<=first+2;k++)
                {
                    q[k]=winner*q[k];
                    if(k<first+2)p[k+1]=p[k]+q[k]*shape.FingerAxis[k];
                }
            }
        }

        // A clear thumb base does not prove that the tip follows the wall.
        // For a measured fore-end try bounded swings of the metacarpal and
        // proximal link. Keep the distal bend and the rest lengths unchanged.
        // Evaluate the final weighted pads, not a single reach marker.
        private void CloseForeEndThumb(HandSurface f, NativeHandSection section, Matrix4x4 local)
        {
            if(!section.HasTravel || section.Moving || !foreEnds.Contains(SelectedSurface(0)) ||
               !shape.CanBend[8] || !shape.CanBend[9] || !shape.CanBend[10] ||
               shape.OuterThumbPads.Length==0 || !driver[8] || !driver[10])return;
            var root=q[8];var mid=q[9];var tip=q[10];
            var a=p[8];var b=p[9];var c=p[10];
            var baseAxis=Vector3.Cross(b-a,f.Right).normalized;
            var distalAxis=Vector3.Cross(c-b,f.Right).normalized;
            var forwardAxis=Vector3.Cross(b-a,f.Axis).normalized;
            if(baseAxis.sqrMagnitude<.5f || distalAxis.sqrMagnitude<.5f)return;
            var axis=shape.DigitFrame;
            var start=Quaternion.Inverse(root*axis[8]);
            var native=(driver[10].position-driver[8].position).normalized;
            var bestRoot=Quaternion.identity;
            var bestMid=Quaternion.identity;
            float initial=0,best=float.PositiveInfinity,limit=.0008f;
            void TryArc(float origin,float bend,float forward=0)
            {
                bool baseline=origin==0 && bend==0 && forward==0;
                // The other loss terms are nonnegative and pressure only grows.
                // Skip unreachable winners before sampling the full glove.
                float angleCost=(origin*origin*1.7f+bend*bend+forward*forward)*1.8e-9f;
                if(angleCost>=best)return;
                var turn=Quaternion.AngleAxis(forward,forwardAxis)*Quaternion.AngleAxis(origin,baseAxis);
                var close=Quaternion.AngleAxis(bend,distalAxis);
                var rel=start*close*mid*axis[9];
                if(bend!=0f && BendInPlane(rel,true,false,out var limited))
                    close=root*axis[8]*limited*Quaternion.Inverse(mid*axis[9]);
                var distal=turn*close;
                var joint=a+turn*(b-a);
                var end=joint+distal*(c-b);
                if(Vector3.Dot(end-a,native)<0)return;
                q[8]=turn*root;q[9]=distal*mid;q[10]=distal*tip;
                p[9]=joint;p[10]=end;
                float peak=-.05f,pressure=0;
                int count=0;
                foreach(var pad in shape.OuterThumbPads)
                {
                    var point=local.MultiplyPoint3x4(ProbePosition(pad));
                    if(point.x>0)return;
                    float d=section.BearingDistance(point);
                    pressure=Mathf.Max(pressure,d);
                    if(!baseline && (pressure>limit || 18f*pressure*pressure+angleCost>=best))return;
                    if(pad.Weight.boneIndex0!=10)continue;
                    if(d<=-.0159f)d=Mathf.Min(d,section.SignedOverlap(point));
                    peak=Mathf.Max(peak,d);
                    count++;
                }
                if(count<3)return;
                if(baseline){initial=peak;limit=Mathf.Max(limit,pressure);}
                float gap=Mathf.Min(0,peak+.0012f);
                float loss=gap*gap+18f*pressure*pressure+angleCost;
                if(loss>=best || pressure>limit)return;
                best=loss;bestRoot=turn;bestMid=distal;
            }
            TryArc(0,0);
            if(initial<-.004f)
            {
                // At a short fore-end the web may be behind the rear edge.
                // Let the root sweep forward as well as inwards. Never
                // improve the tip by pressing the base deeper into the mesh.
                for(int i=-2;i<=4;i++)
                    for(int j=0;j<=6;j++)TryArc(i*4f,j*5f);
                if(initial<-.008f && forwardAxis.sqrMagnitude>.5f)
                    for(int k=1;k<=3;k++)
                        for(int i=-1;i<=4;i++)
                            for(int j=0;j<=6;j++)TryArc(i*4f,j*5f,k*6f);
            }
            q[8]=bestRoot*root;q[9]=bestMid*mid;q[10]=bestMid*tip;
            p[9]=a+bestRoot*(b-a);p[10]=p[9]+bestMid*(c-b);
        }

        private void SpaceGripFingers(int start,HandSurface frame,CommanderView art,bool preparing=false)
        {
            int side=start/SideCount;
            if(!haveShape[side] && !preparing)return;
            var section=sections[side];var pivot=nativePivots[side];
            if(art==null && (!pivot || section==null || !section.HasTravel))return;
            var axis=frame.Axis*(Vector3.Dot(frame.Axis,p[start+11]-p[start+20])<0?-1f:1f);
            var guide=frame.OffsetLoop?-frame.Across:axis;
            var scene=art!=null?art.TouchMap():default;
            if(start==0 && art!=null)scene.Surface=frame;
            var basis=Quaternion.LookRotation(frame.Axis,frame.Across);
            var inv=Quaternion.Inverse(basis);
            var local=art==null?section.CoordinatesIn(pivot):default;
            ConstrainDigits(start);
            if(start==SideCount && art==null && frame.Column)
            {
                if(frame.Joined)
                {
                    float touch=-.015f;
                    foreach(var sample in shape.PrimaryPalm)
                    {
                        var point=local.MultiplyPoint3x4(ProbePosition(sample));
                        if(point.x>.001f)touch=Mathf.Max(touch,section.SignedOverlap(point));
                    }
                    float settle=Mathf.Clamp(-touch-.001f,0,.010f);
                    if(settle>.00025f)
                        for(int k=start+Wrist;k<start+SideCount;k++)p[k]-=frame.Right*settle;
                }
                float peak=0;
                foreach(var pad in shape.PrimaryWeb)
                {
                    var point=local.MultiplyPoint3x4(ProbePosition(pad));
                    if(point.x<.001f)continue;
                    peak=Mathf.Max(peak,section.SignedOverlap(point));
                }
                if(peak>.00135f)
                {
                    var shift=frame.Right*Mathf.Min(.006f,peak-.00065f);
                    for(int j=start+Wrist;j<start+SideCount;j++)p[j]+=shift;
                    for(int j=start+Digits;j<start+SideCount;j+=3)
                    {
                        var end=p[j+2]+q[j+2]*shape.DistalCap[j+2]*.63f;
                        Turn(j,j+2,end,shift*(j==start+Digits?-.23f:-.92f),7);
                        SeatHandleDigit(j,local,section,-frame.Right,frame.Across,1);
                    }
                    ConstrainDigits(start);
                }
            }
            if(frame.Joined && art==null)FitJoinedThumb(start,frame,section,local);
            if(frame.OffsetLoop && art==null)
            {
                for(int i=start+11;i<start+SideCount;i+=3)WrapOffsetFinger(i,local,section);
                ConstrainDigits(start);
            }
            if(start==0 && art==null && !frame.Column && !frame.Overhand && BodyPose.Palm>.001f)
            {
                SeatBearing(frame,section,local);
                ConstrainDigits(start);
            }
            for(int outer=0;outer<3;outer++)
            {
                bool finish=outer==2;
                if(finish && frame.Joined && art==null)
                {
                    FitJoinedThumb(start,frame,section,local);
                    for(int j=start+11;j<start+SideCount;j+=3)ClearJoinedFinger(j,frame,section,local);
                    ConstrainDigits(start);
                }
                MeasureGrip(start);
                // The second contact pass may have brought two distal
                // pads together again. Leave a skin margin for the nail,
                // glove seam and cap when checking the final pose.
                if(finish)for(int j=0;j<padWidths.Length;j++)
                    padWidths[j]+=j<Sites?.00145f:.00094f;
                float any=0;
                for(int n=0;n<(finish?5:8);n++)
                {
                    float error=0;
                    for(int d=1;d<4;d++)
                    {
                        int k=n%2==0?d:4-d;
                        for(int j=k+1;j<5;j++)error=Mathf.Max(error,SpreadPair(k,j,axis,false));
                    }
                    for(int j=1;j<5;j++)error=Mathf.Max(error,SpreadPair(0,j,guide,true));
                    any=Mathf.Max(any,error);
                    if(error<.0002f)break;
                }
                if(any<.0002f)
                {
                    if(finish)break;
                    outer=1;continue;
                }
                for(int k=0;k<5;k++)
                {
                    int i=start+Digits+k*3;
                    var turn=padMotion[k];
                    if(finish)turn=Quaternion.RotateTowards(Quaternion.identity,turn,9f);
                    for(int j=i;j<i+3;j++)q[j]=turn*q[j];
                }
                RebuildFingers(start);
                ConstrainDigits(start);
                if(finish)break;
                for(int k=0;k<5;k++)
                {
                    if(Mathf.Abs(padMotion[k].w)>.9999998f)continue;
                    int i=start+Digits+k*3;
                    if(art==null)
                    {
                        Vector3 right=start==0?frame.Right:-frame.Right;
                        if(frame.OffsetLoop && k==0)right=frame.Across;
                        if(frame.Joined && k==0)FitJoinedThumb(start,frame,section,local);
                        else SeatHandleDigit(i,local,section,right,frame.Across,1);
                    }
                    else if(i==Digits && HasOuterThumb(frame))PlaceOuterThumb(frame,scene);
                    else if(scene.Active)ClearDisplayedFinger(i,frame,scene,basis,inv);
                }
                ConstrainDigits(start);
            }
            if(art!=null && !preparing && scene.Active && !frame.Paired)
                SeatDisplayPalm(start,frame,scene);
            if(art!=null || frame.Joined)
                CheckBearingPads(start,frame,art,scene,section,local);
            if(start==SideCount && art==null && section!=null && section.HasHousing && !frame.Paired)
                KeepTriggerOpening(frame,section,local);
            if(!frame.Paired && (start==SideCount || art!=null && !preparing))
                CheckFingerSkin(start,frame,art,scene,section,local);
            if(start==0)ClearNativeThumb();
            if(preparing)return;
            if(start==0 && art==null && !frame.Column && !frame.Paired && !frame.OffsetLoop &&
               !frame.Joined && !frame.Overhand && !interacting && confidence[0]>.995f)
                CloseForeEndThumb(frame,section,local);
            var baseRotation=Quaternion.Inverse(q[start+Wrist]);
            for(int j=start+Digits;j<start+SideCount;j++)heldShape[j]=baseRotation*q[j];
        }

    }
}
