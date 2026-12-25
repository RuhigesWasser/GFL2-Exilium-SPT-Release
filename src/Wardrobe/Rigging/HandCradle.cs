using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandPose
    {
        private HandBodyPose BodyPose=>HandBodyPose.For(shape.Proportions.Group,shape.Proportions.Arm);

        // The animated contact is a region, not an immutable fingertip
        // coordinate. Keep the same finger side and the same approach
        // plane. Allow shorter arms to cradle a little farther back only
        // along an uninterrupted bearing surface.
        private float BearingRoom(HandSurface frame,HandBodyPose profile,float reference)
        {
            float desired=Mathf.Min(.036f,profile.Rear);
            if(desired<.0001f || frame.Column || frame.Overhand || frame.Paired)return 0;
            var section=sections[0];
            if(!nativePivots[0] || section==null || !section.HasTravel)return desired;
            var local=section.CoordinatesIn(nativePivots[0]);
            float width=Mathf.Min(.008f,frame.Horizontal*.42f);
            float clear=0;
            for(int i=0;i<=6;i++)
            {
                float back=desired*i/6;
                var seat=frame.Center+frame.Axis*(reference-back-.35f*profile.Breadth);
                var v=local.MultiplyPoint3x4(seat);
                if(section.SignedOverlap(v)<width)break;
                clear=back;
            }
            return Mathf.Lerp(desired,clear,section.Blend);
        }

        private bool PlaceCradle(HandSurface frame,Vector3 length,Vector3 width,float strength)
        {
            var profile=BodyPose;
            if(profile.Palm<.02f || strength<.10f || frame.Overhand || frame.Column || frame.Paired ||
               activeArt!=null || !driver[14] || !driver[Wrist])return false;
            var rest=shape.Rest;
            var source=Quaternion.LookRotation(length,width);
            var palm=Quaternion.LookRotation(rest[14]-rest[Wrist],rest[11]-rest[20]);
            var target=source*Quaternion.Inverse(palm);
            var tilt=Quaternion.AngleAxis(-profile.Pitch,frame.Right);
            var roll=Quaternion.AngleAxis(profile.Roll,frame.Axis);
            var yaw=Quaternion.AngleAxis(profile.Yaw,frame.Across);
            var rotation=roll*yaw*tilt*target;
            var local=Vector3.Dot(driver[14].position-frame.Center,frame.Axis);
            float along=Mathf.Clamp(local,-profile.Breadth*.55f,profile.Breadth*.55f);
            float back=BearingRoom(frame,profile,along);
            float rise=frame.Vertical+shape.FingerPad[14]+profile.Drop;
            var knuckle=frame.Center+frame.Axis*(along-back)+frame.Right*(frame.Horizontal*profile.Side)-frame.Across*rise;
            var wrist=knuckle-rotation*(rest[14]-rest[Wrist]);
            // Starting with the driver's directions leaves the web and
            // finger bases on the same side as the actual action. The
            // pressure pass only refines this already coherent grasp.
            float mix=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.10f,.86f,strength));
            p[Wrist]=Vector3.Lerp(p[Wrist],wrist,mix);
            q[Wrist]=Quaternion.Slerp(q[Wrist],rotation,mix);
            for(int k=Digits;k<SideCount;k++)
                if(driver[k])q[k]=Quaternion.Slerp(q[k],driver[k].rotation*shape.FromDriver[k],mix);
            RebuildFingers(0);
            return true;
        }

        // In an open cradle the thumb lies along the near face. Use a
        // broad web and a forward distal link instead of reaching a single
        // spot at the top with the nail. Each proposed link still has its
        // original length and must pass the local joint limits.
        private void RestCradleThumb(HandSurface f,float weight)
        {
            float width=f.Horizontal,height=f.Vertical;
            var pad=shape.FingerPad;
            for(int i=8;i<=10;i++)
            {
                var link=i<10?shape.FingerAxis[i]:shape.DistalCap[i];
                float length=link.magnitude;
                if(length<.001f)return;
                var from=f.Coordinates(p[i]);
                float x=-(width+(i==8?pad[9]+.0015f:i==9?pad[10]*1.22f:pad[10]+.0012f));
                float y=i==8?-.86f*height:i==9?-.18f*height:height*.18f;
                var cross=Vector2.ClampMagnitude(new Vector2(x,y)-from,length*(i==8?.91f:i==9?.78f:.43f));
                float along=Mathf.Sqrt(Mathf.Max(0,length*length-cross.sqrMagnitude));
                var goal=f.Vector(cross)+f.Axis*along;
                var change=Quaternion.FromToRotation(q[i]*link,goal);
                var rotation=Quaternion.RotateTowards(Quaternion.identity,change,weight*(i==8?26f:23f));
                for(int k=i;k<=10;k++)q[k]=rotation*q[k];
                if(i<10)p[i+1]=p[i]+q[i]*link;
            }
        }

        // The near wall and the underside carry the hand together.
        // Test the actual thenar region, palm, middle and end of the
        // thumb. A fingertip alone must not count as a supported grasp.
        private const int PatchPoints=16;
        private readonly Vector3[] bearingBase=new Vector3[4*PatchPoints];
        private readonly Vector3[] bearingTurn=new Vector3[4*PatchPoints];
        private readonly float[] bearingRank=new float[4*PatchPoints];
        private readonly int[] bearingCount=new int[4];

        private void SeatBearing(HandSurface f,NativeHandSection section,Matrix4x4 local)
        {
            if(f.Paired || f.Overhand || f.Column || f.Horizontal<.011f || !section.HasTravel)return;
            var pivot=p[Digits];
            var ray=p[10]+q[10]*shape.DistalCap[10]*.74f-pivot;
            var axis=Vector3.Cross(ray,f.Right);
            if(axis.sqrMagnitude<.0001f)return;
            axis.Normalize();
            for(int k=0;k<4;k++)
            {
                int count=0,first=k*PatchPoints;
                foreach(var pad in shape.BearingPads[k])
                {
                    var current=ProbePosition(pad);
                    var v=local.MultiplyPoint3x4(current);
                    if(k!=0 && v.x>.003f)continue;
                    float d=section.BearingDistance(v);
                    if(d<=-.0155f || count==PatchPoints && d<=bearingRank[first+count-1])continue;
                    var skin=pad.Weight;
                    Vector3 Moving(int b,float w)=>w>0 && b>=8 && b<=10?
                        (p[b]-pivot+q[b]*(pad.Local-shape.Rest[b]))*w:Vector3.zero;
                    var move=Moving(skin.boneIndex0,skin.weight0)+Moving(skin.boneIndex1,skin.weight1)+
                             Moving(skin.boneIndex2,skin.weight2)+Moving(skin.boneIndex3,skin.weight3);
                    int j=first+Mathf.Min(count,PatchPoints-1);
                    while(j>first && bearingRank[j-1]<d)
                    {
                        bearingRank[j]=bearingRank[j-1];bearingBase[j]=bearingBase[j-1];bearingTurn[j]=bearingTurn[j-1];j--;
                    }
                    bearingRank[j]=d;bearingBase[j]=v-local.MultiplyVector(move);bearingTurn[j]=move;
                    if(count<PatchPoints)count++;
                }
                bearingCount[k]=count;
            }
            if(bearingCount[0]<2 || bearingCount[2]<2 || bearingCount[3]<2)return;
            float best=float.MaxValue;
            Vector3 choice=default;
            float limit=Mathf.Clamp(.165f*BodyPose.Breadth,.006f,.009f);
            void Test(float right,float up,float angle)
            {
                if(Mathf.Abs(angle)>13 || right<-.0015f || right>limit || up<-.002f || up>.0045f)return;
                var correction=Quaternion.AngleAxis(angle,axis);
                var shift=local.MultiplyVector(f.Right*right+f.Across*up);
                var rotate=local*Matrix4x4.Rotate(correction);
                float cost=(right*right+up*up)*.017f+angle*angle*.0000000018f;
                for(int k=0;k<4;k++)
                {
                    if(bearingCount[k]==0)continue;
                    float peak=-.016f,pressure=0;
                    int j=k*PatchPoints;
                    for(int n=0;n<bearingCount[k];n++,j++)
                    {
                        float d=section.BearingDistance(bearingBase[j]+rotate.MultiplyVector(bearingTurn[j])+shift);
                        if(d>0)
                        {
                            pressure+=d*d;
                            if(cost+3*d*d>best)return;
                        }
                        peak=Mathf.Max(peak,d);
                    }
                    float gap=Mathf.Min(0,peak+(k==1?.0006f:.00015f));
                    float touch=Mathf.Max(0,peak);
                    cost+=touch*touch*3.4f+pressure/bearingCount[k]+gap*gap*(k==2?1.7f:k==1?.48f:.82f);
                    if(cost>best)return;
                }
                if(cost>=best)return;
                best=cost;choice=new Vector3(right,up,angle);
            }
            Test(0,0,0);
            if(best<.00000045f)return;
            for(int i=0;i<=4;i++)
            {
                float x=limit*i*.25f;
                float turn=-Mathf.Atan2(x,ray.magnitude)*Mathf.Rad2Deg;
                for(int j=0;j<=3;j++)
                for(int a=-1;a<=1;a++)Test(x,.0014f*j,turn+a*3);
            }
            for(int step=2;step>=1;step--)
            {
                var v=choice;
                for(int i=-1;i<=1;i++)
                for(int j=-1;j<=1;j++)
                for(int a=-1;a<=1;a++)Test(v.x+.0005f*step*i,v.y+.0004f*step*j,v.z+step*a);
            }
            var change=f.Right*choice.x+f.Across*choice.y;
            p[Wrist]+=change;
            var turn0=Quaternion.AngleAxis(choice.z,axis);
            for(int j=8;j<=10;j++)q[j]=turn0*q[j];
            RebuildFingers(0);
            if(change.sqrMagnitude>.00000024f)
                for(int j=11;j<SideCount;j+=3)SeatHandleDigit(j,local,section,f.Right,f.Across,1);
        }

        // On a joined rear stock a thumb cannot always cross behind the
        // grip. Test the whole relaxed thumb against the wood or receiver,
        // searching both the open side and the crest of the stock.
        private void FitJoinedThumb(int start,HandSurface frame,NativeHandSection section,Matrix4x4 local)
        {
            int first=start+Digits,last=first+2;
            var root=p[first];var ray=p[last]+q[last]*shape.DistalCap[last]-root;
            if(ray.sqrMagnitude<.0004f || !driver[first] || !driver[last])return;
            int n=0;
            for(int i=first;i<=last;i++)
                foreach(var point in shape.Crease[i])
                {
                    var v=ProbePosition(point)-root;
                    if(v.sqrMagnitude<.00010f || n==gripPoints.Length)continue;
                    gripPoints[n++]=v;
                }
            if(n<4)return;
            var natural=(driver[last].position-driver[first].position).normalized;
            bool solid=section.SignedOverlap(local.MultiplyPoint3x4(
                frame.Center-.039f*frame.Across+.006f*frame.Axis))>.005f;
            if(solid)natural=(frame.Across*.92f+frame.Axis*.29f-frame.Right*.23f).normalized;
            var rootSpace=local*Matrix4x4.Translate(root);
            var final=Quaternion.identity;
            float least=float.MaxValue;
            void Consider(Vector3 direction)
            {
                var turn=Quaternion.FromToRotation(ray,direction);
                float cost=(1-Vector3.Dot(direction,natural))*.000012f+
                    (1-Mathf.Abs(turn.w))*.000011f;
                if(solid)
                {
                    float opposite=Mathf.Max(0,frame.Horizontal*.75f-Vector3.Dot(root+turn*ray-frame.Center,frame.Right));
                    cost+=opposite*opposite*.12f;
                    var pad=root+turn*(p[last]+q[last]*shape.DistalCap[last]*.55f-root);
                    float high=Vector3.Dot(pad-frame.Center,frame.Axis);
                    float excess=Mathf.Max(0,high-frame.Horizontal*1.37f);
                    cost+=excess*excess*.16f;
                }
                if(cost>least)return;
                var matrix=rootSpace*Matrix4x4.Rotate(turn);
                float peak=-.016f,sum=0;
                for(int i=0;i<n;i++)
                {
                    float d=section.SignedOverlap(matrix.MultiplyPoint3x4(gripPoints[i]));
                    peak=Mathf.Max(peak,d);
                    if(d>0){sum+=d*d;if(cost+peak*peak*2>least)return;}
                }
                cost+=peak>0?peak*peak*2+sum*3/n:.18f*peak*peak;
                if(cost>=least)return;
                least=cost;final=turn;
            }
            Consider(ray.normalized);
            if(least<.0000009f)return;
            for(int z=-2;z<=7;z++)
            for(int x=-5;x<=8;x++)
            {
                var rise=z*11f*Mathf.Deg2Rad;
                var around=x*11f*Mathf.Deg2Rad;
                var run=frame.Across*Mathf.Sin(around)-frame.Right*Mathf.Cos(around);
                Consider((run*Mathf.Cos(rise)+frame.Axis*Mathf.Sin(rise)).normalized);
            }
            for(int step=4;step>=1;step/=2)
            {
                var d=final*ray.normalized;
                for(int j=-1;j<=1;j++)
                for(int k=-1;k<=1;k++)
                    Consider(Quaternion.AngleAxis(step*j,frame.Across)*Quaternion.AngleAxis(step*k,frame.Axis)*d);
            }
            for(int i=first;i<=last;i++)
            {
                q[i]=final*q[i];
                if(i<last)p[i+1]=p[i]+q[i]*shape.FingerAxis[i];
            }
        }

        // A continuous stock has no empty space behind a separate grip.
        // Look for an adjacent free arc in the native hand's curl plane.
        // Reject a move through either neighbour or past a knuckle stop.
        private void ClearJoinedFinger(int first,HandSurface f,NativeHandSection section,Matrix4x4 local)
        {
            if(!shape.CanBend[first])return;
            Vector3 pivot=p[first];
            int n=0;
            for(int i=first;i<first+3;i++)
                foreach(var sample in shape.Crease[i])
                {
                    var v=ProbePosition(sample)-pivot;
                    if(v.sqrMagnitude<.0001f || n==gripPoints.Length)continue;
                    gripPoints[n++]=v;
                }
            if(n<4)return;
            var surface=local*Matrix4x4.Translate(pivot);
            var inv=Quaternion.Inverse(q[SideCount+Wrist]*shape.DigitFrame[first]);
            var root=q[first]*shape.DigitFrame[first];
            var forward=root*Vector3.forward;
            var next=driver[first+1].position-driver[first].position;
            float span=first==SideCount+11?35:30;
            float best=float.MaxValue,current=0;
            Vector2 params0=default;
            Quaternion choice=Quaternion.identity;
            var pole=Vector3.Cross(forward,f.Axis);
            if(pole.sqrMagnitude<.03f)pole=f.Across;
            var ca=p[first+1]-pivot;
            var cb=p[first+2]-pivot;
            var cc=cb+q[first+2]*shape.DistalCap[first+2]*.72f;
            float Collision(Vector3 a,int joint,int other)
            {
                var sa=shape.FingerPad[joint];
                float worst=0;
                for(int k=other+1;k<=other+2;k++)
                {
                    float d=sa+shape.FingerPad[k]+.0003f;
                    worst=Mathf.Max(worst,d-Vector3.Distance(a,p[k]));
                }
                var tip=p[other+2]+q[other+2]*shape.DistalCap[other+2]*.72f;
                return Mathf.Max(worst,sa+shape.FingerPad[other+2]+.0003f-Vector3.Distance(a,tip));
            }
            void Try(float a,float b)
            {
                var turn=Quaternion.AngleAxis(b,pole)*Quaternion.AngleAxis(a,f.Axis);
                if(Mathf.Abs(turn.w)<.84f)return;
                var dir=inv*(turn*forward);
                float flex=Mathf.Atan2(dir.x,dir.z)*Mathf.Rad2Deg;
                if(a!=0 || b!=0)
                    if(flex< -22.8f || flex>102.8f || Mathf.Abs(dir.y)>Mathf.Sin(span*Mathf.Deg2Rad))return;
                float cost=(a*a+b*b)*2e-9f+(1-Vector3.Dot(turn*forward,next.normalized))*2e-6f;
                if(cost>best)return;
                var test=surface*Matrix4x4.Rotate(turn);
                float peak=-.016f,sum=0;
                for(int i=0;i<n;i++)
                {
                    float overlap=section.SignedOverlap(test.MultiplyPoint3x4(gripPoints[i]));
                    peak=Mathf.Max(peak,overlap);
                    if(overlap>0)
                    {
                        sum+=overlap*overlap;
                        if(cost+peak*peak>best)return;
                    }
                }
                if(a==0 && b==0)current=peak;
                if(peak>0)cost+=peak*peak+2*sum/n;
                else cost+=.23f*peak*peak;
                if(cost>best)return;
                for(int k=SideCount+Digits;k<Total;k+=3)
                {
                    if(k==first)continue;
                    var x=Collision(pivot+turn*ca,first+1,k);
                    var y=Collision(pivot+turn*cb,first+2,k);
                    var z=Collision(pivot+turn*cc,first+2,k);
                    cost+=1.6f*(x*x+y*y+z*z);
                    if(cost>best)return;
                }
                if(cost>=best)return;
                best=cost;choice=turn;params0=new Vector2(a,b);
            }
            Try(0,0);
            if(current<.001f && current>-.004f && best<.000006f)return;
            for(int a=-48;a<=48;a+=8)
            for(int b=-32;b<=32;b+=8)Try(a,b);
            for(int step=4;step>=1;step/=2)
            {
                var v=params0;
                for(int a=-1;a<=1;a++)
                for(int b=-1;b<=1;b++)Try(v.x+a*step,v.y+b*step);
            }
            for(int j=first;j<first+3;j++)
            {
                q[j]=choice*q[j];
                if(j<first+2)p[j+1]=p[j]+q[j]*shape.FingerAxis[j];
            }
        }

        // Solve each arm from the occupied palm. The source upper arm is
        // a direction cue; its larger skeleton is not a reach constraint.
        // A fixed wrist can still have a relaxed elbow by using the full
        // forearm sphere and reconstructing the virtual shoulder last.
        private void BracePairedArm(int start,float upper,float fore)
        {
            int side=start==0?0:1;
            if(!targets[side].Paired || !HasTwoHandFit() || confidence[side]<.18f ||
               !driver[start] || !driver[start+Elbow] || !driver[start+Wrist])return;
            var wrist=p[start+Wrist];
            var palm=(p[start+14]-wrist).normalized;
            var normal=Vector3.Cross(palm,p[start+11]-p[start+20]).normalized;
            if(normal.sqrMagnitude<.95f)return;
            var across=Vector3.Cross(normal,palm);
            var rawElbow=driver[start+Elbow].position;
            var rawUpper=rawElbow-driver[start].position;
            var rawFore=driver[start+Wrist].position-rawElbow;
            if(rawFore.sqrMagnitude<.001f || rawUpper.sqrMagnitude<.001f)return;
            var current=(wrist-p[start+Elbow]).normalized;
            var upperDirection=(p[start+Elbow]-p[start]).normalized;
            var hint=Vector3.Slerp(current,(wrist-rawElbow).normalized,side==0?.64f:.44f).normalized;
            float axis=Mathf.Max(.08f,Vector3.Dot(palm,hint));
            float flex=Vector3.Dot(hint,normal)/axis;
            float lateral=Vector3.Dot(hint,across)/axis;
            float forwardLimit=side==0?1.24f:.86f;
            float sideLimit=side==0?.52f:.42f;
            var next=(palm+normal*Mathf.Clamp(flex,-forwardLimit,forwardLimit)+
                across*Mathf.Clamp(lateral,-sideLimit,sideLimit)).normalized;
            float load=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.18f,.96f,confidence[side]));
            if(start==0)load*=1-lastGestureBlend;
            var lower=Vector3.Slerp(current,next,load).normalized;
            var joint=wrist-lower*fore;
            var parent=Vector3.Slerp(upperDirection,rawUpper.normalized,.48f);
            var tangent=Vector3.ProjectOnPlane(parent,lower);
            if(tangent.sqrMagnitude<.001f)return;
            float natural=Vector3.Angle(rawUpper,rawFore);
            float hinge=Mathf.Clamp(Vector3.Angle(parent,lower),Mathf.Clamp(natural-17f,45f,124f),
                Mathf.Max(53f,Mathf.Min(141f,natural+16f)))*Mathf.Deg2Rad;
            var preferred=lower*Mathf.Cos(hinge)+tangent.normalized*Mathf.Sin(hinge);
            p[start+Elbow]=joint;
            p[start]=joint-Vector3.Slerp(upperDirection,preferred,load).normalized*upper;
        }

        // Keep both bind lengths. Follow the recorded elbow plane only
        // as far as the actual wrist direction and visible sleeve permit.
        // The wrist already holds the measured surface. When a projecting
        // sleeve overlaps a box or the stock, steer the forearm about the
        // planted wrist. The hand, finger rotations and grip are unchanged.
        private readonly bool[] turnRim=new bool[2];
        private readonly Quaternion[] rimPose=new Quaternion[2];
        private readonly Vector3[] rimSlide=new Vector3[2];
        private void FollowApproachRim(int side)
        {
            int id=shape.CuffPivot[side];
            if(!turnRim[side] || id<Total || id>=Palette.Length || !Palette[id])return;
            Palette[id].SetPositionAndRotation(Palette[id].position+rimSlide[side],rimPose[side]);
        }

        private void ApproachAroundStock(int start)
        {
            int side=start==0?0:1;
            turnRim[side]=false;
            if(side==1)outerWeight=0;
            if(activeArt==null || gloveIndex<0 || confidence[side]<=.12f ||
               targets[side].Paired || targetArt[side]!=activeArt)return;
            if(!SupportProfiles.ArmEntry(activeArt.GripVisual,2*gloveIndex+side,
                out var neutral,out var approach,out float roll,out float gather))return;
            int wrist=start+Wrist,elbow=start+Elbow;
            var f=targets[side];
            var basis=f.Column?Quaternion.LookRotation(f.Across,f.Axis):Quaternion.LookRotation(f.Axis,f.Across);
            var origin=p[wrist];
            var arm=p[elbow]-origin;
            if(arm.sqrMagnitude<.001f)return;
            var dir=arm.normalized;
            var expected=basis*neutral;
            float weight=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,.99f,confidence[side]));
            // Release smoothly when the source leaves the contact plane.
            weight*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.40f,.96f,(dir-expected).magnitude));
            if(side==0)weight*=1-lastGestureBlend;
            if(weight<.0001f)return;
            // Keep the occupied side of the drum fixed in grip space while
            // seated. Carry residual elbow motion only in the approach.
            if(side==1)outerWeight=weight;
            var goal=(basis*approach+(dir-expected)*(.32f*(1-weight))).normalized;
            var next=Vector3.Slerp(dir,goal,weight).normalized;
            var palm=(p[start+11]+p[start+14]+p[start+17]+p[start+20])*.25f-origin;
            var originalBend=Vector3.Angle(-dir,palm);
            var change=Vector3.Angle(-next,palm)-originalBend;
            if(change>.1f)
            {
                float allowed=Mathf.Max(0,64f-originalBend);
                if(change>allowed)next=Vector3.Slerp(dir,next,allowed/change).normalized;
            }
            var turn=Quaternion.AngleAxis(weight*roll,next)*Quaternion.FromToRotation(dir,next);
            if(shape.CuffPivot[side]>=Total)
            {
                // The normal cuff alignment uses the neutral wrist. Carry
                // its existing independent rim pivot through the same roll
                // as the forearm, without moving the wrist or fingers.
                var aligned=Aligned(q[wrist],shape.Rest[elbow]-shape.Rest[wrist],arm);
                float cloth=Mathf.SmoothStep(0,1,confidence[side])*(side==0?1-lastGestureBlend:1);
                rimPose[side]=turn*Quaternion.Slerp(q[wrist],aligned,cloth);
                rimSlide[side]=next*(gather*weight);
                turnRim[side]=true;
            }
            var shift=turn*arm-arm;
            for(int j=start;j<elbow;j++)p[j]+=shift;
            for(int j=elbow;j<wrist;j++)
            {
                p[j]=origin+turn*(p[j]-origin);
                q[j]=turn*q[j];
            }
        }

        private void SupportArm(int s,Camera camera,float upper,float fore)
        {
            int side=s==0?0:1;
            if(!camera || !driver[s] || !driver[s+Elbow] || !driver[s+Wrist] ||
               !referenceFrame || confidence[side]<.08f)return;
            var f=targets[side];var profile=BodyPose;
            if(f.Horizontal<=0 || profile.Palm<.02f || s==0 && lastGestureBlend>.01f)return;
            if(s!=0 && activeArt==null && f.Joined)return;
            var wrist=p[s+Wrist];
            var origin=driver[s].position;
            var forward=driver[s+Wrist].position-origin;
            float adjust=Mathf.Clamp((profile.Upper+profile.Forearm-.531f)*.32f,-.012f,.052f);
            origin-=forward.normalized*adjust;
            var line=wrist-origin;
            float distance=line.magnitude;
            if(distance<=Mathf.Abs(upper-fore)+.014f || distance>=upper+fore-.012f)return;
            var axis=line/distance;
            var pole=Vector3.ProjectOnPlane(driver[s+Elbow].position-origin,axis);
            if(pole.sqrMagnitude<.0004f)return;
            float d=(upper*upper-fore*fore+distance*distance)/(distance*2);
            var elbow=origin+axis*d+pole.normalized*Mathf.Sqrt(Mathf.Max(0,upper*upper-d*d));
            var newDirection=elbow-wrist;
            var hand=p[s+14]-wrist;
            float bend=Vector3.Angle(-newDirection,hand);
            float hold=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.96f,confidence[side]));
            // A fixed grip and a paired support have less latitude than
            // the open fore-end. Keep the real attachment locked, placing
            // the elbow on the same side of the shaft as the animation.
            if(f.Paired)hold*=.32f;
            else if(s!=0)hold*=.46f;
            else if(f.Column || f.Overhand || activeArt!=null)hold*=.72f;
            hold*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(51f,63f,bend));
            hold*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.90f,.985f,distance/(upper+fore)));
            float k=Vector3.Angle(newDirection,p[s+Elbow]-wrist);
            hold*=Mathf.Min(1,28f/Mathf.Max(k,.02f));
            if(hold<.002f)return;
            var lower=Vector3.Slerp(p[s+Elbow]-wrist,newDirection,hold).normalized;
            var parent=Vector3.Slerp(p[s]-p[s+Elbow],origin-elbow,hold).normalized;
            p[s+Elbow]=wrist+lower*fore;
            p[s]=p[s+Elbow]+parent*upper;
        }
    }
}
