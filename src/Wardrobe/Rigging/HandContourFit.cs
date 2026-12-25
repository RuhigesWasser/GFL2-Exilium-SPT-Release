using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class CommanderView
    {
        private HandEnvelope measuredShell;
        private bool shelfValid;
        private float shelfOffset,shelfLift,sideClearance;
        private Vector3 shelfScale;
        // If a selected decoration occupies the underside of the support,
        // find an adjacent unobstructed span on the same visible surface.
        // Work in authoring space. Never move or reparent the game object.
        private void CheckShelf(ref HandSurface surface)
        {
            if(surface.Column || !ElbowSpace(out var shell,out var inverse,out var scale))return;
            if(!shelfValid || measuredShell!=shell || (shelfScale-scale).sqrMagnitude>.0001f)
            {
                measuredShell=shell;
                shelfScale=scale;
                var at=inverse.MultiplyPoint3x4(surface.Center);
                float bottom=surface.Vertical/scale.y;
                shelfOffset=shell.SupportShift(at,bottom,.031f/scale.x,out sideClearance,out shelfLift);
                shelfValid=true;
            }
            surface.Center+=surface.Axis*(shelfOffset*scale.x)+surface.Across*(shelfLift*scale.y);
            surface.Wide=sideClearance;
        }
    }
    internal sealed partial class HandEnvelope
    {
        internal float SupportShift(Vector3 center,float below,float span,out float clearance,out float elevation)
        {
            var pos=center;
            pos.z=0;
            float broad=0;
            for(int i=0;i<11;i++)
            {
                pos.x=center.x-span*(.95f+.33f*i);
                for(int j=0;j<5;j++)
                {
                    pos.y=center.y-below*(.5f+j*.6f);
                    broad=Mathf.Max(broad,Sample(pos));
                }
            }
            clearance=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.048f,.084f,broad));
            float Score(float move,float lift)
            {
                float peak=0,empty=0,rough=0;
                for(int j=-4;j<=4;j++)
                {
                    float bias=span*.25f*j;
                    pos.x=center.x+move+bias;
                    pos.y=center.y+lift-below-.004f;
                    float intrusion=0;
                    for(int n=0;n<8;n++)
                    {
                        if(Sample(pos,true)>.006f)intrusion=.004f+n*.0035f;
                        pos.y-=.0035f;
                    }
                    float first=.027f;
                    for(int n=0;n<6;n++)
                    {
                        pos.y=center.y+lift-below+.003f+n*.0045f;
                        if(Sample(pos,true)>.006f){first=.003f+n*.0045f;break;}
                    }
                    peak=Mathf.Max(peak,intrusion);
                    rough+=intrusion;
                    float weight=1-Mathf.Abs(j)*.18f;
                    empty+=weight*Mathf.Max(0,first-.006f);
                }
                return peak*1.3f+.29f*rough+.36f*empty+Mathf.Abs(move)*.31f+Mathf.Abs(lift)*.46f;
            }
            elevation=0;
            float start=Score(0,0);
            if(start<.034f)return 0;
            float best=start,offset=0;
            float height=0;
            for(int i=-19;i<=19;i++)
            for(int k=0;k<=7;k++)
            {
                float d=.004f*i,h=-.006f*k;
                float score=Score(d,h);
                if(score>=best)continue;
                best=score;offset=d;height=h;
            }
            if(start-best<=.008f)return 0;
            elevation=height;
            return offset;
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private readonly Vector3[] contourOffsets=new Vector3[144];
        private readonly Vector3[] contourBases=new Vector3[144];
        // Test a rotation of the actual skinned samples about the base
        // knuckle. Partially palm-weighted vertices travel a shorter arc.
        // This keeps each phalanx and all child offsets rigid, even when a
        // decorated thumb is longer than the palm used by the source clip.
        private struct ContourSample
        {
            internal CommanderView Model;
            internal int Frame;
            internal Vector3 Base,Middle,End,Tip;
            internal Quaternion Offset;
        }
        private readonly ContourSample[] adjustedChains=new ContourSample[Total];
        private void ClearDisplayedFinger(int joint,HandSurface frame,HandEnvelope.Contact map,Quaternion basis,Quaternion inv)
        {
            // Reuse only a contact-local pose. A change of display, a
            // release and motion of the original chain all invalidate it.
            ref var cache=ref adjustedChains[joint];
            var a=inv*(p[joint]-frame.Center);
            var b=inv*(p[joint+1]-frame.Center);
            var c=inv*(p[joint+2]-frame.Center);
            var t=c+inv*(q[joint+2]*shape.FingerAxis[joint+2]);
            const float threshold=.00000052f;
            Quaternion rotation;
            if(cache.Model==activeArt && cache.Frame>=Time.frameCount-1 &&
                (cache.Base-a).sqrMagnitude<threshold && (cache.Middle-b).sqrMagnitude<threshold &&
                (cache.End-c).sqrMagnitude<threshold && (cache.Tip-t).sqrMagnitude<threshold)
            {
                rotation=basis*cache.Offset*inv;
            }
            else
            {
                rotation=FitChain(joint,frame,map);
                cache.Model=activeArt;cache.Base=a;cache.Middle=b;cache.End=c;cache.Tip=t;
                cache.Offset=inv*rotation*basis;
            }
            cache.Frame=Time.frameCount;
            if(Mathf.Abs(rotation.w)>.9999999f)return;
            for(int child=joint;child<=joint+2;child++)
            {
                q[child]=rotation*q[child];
                if(child!=joint+2)p[child+1]=p[child]+q[child]*shape.FingerAxis[child];
            }
        }
        private Quaternion insideTurn=Quaternion.identity,initialInsideTurn=Quaternion.identity;
        private void ClearInsideThumb(HandSurface frame,float amount)
        {
            // During a paired inspection the inside thumb follows the
            // original animation, which can pass through a raised edge of
            // the displayed skin. Rotate all three links as a single arc.
            // The palm stays fixed and the outer hand sees the result.
            if(!frame.Paired || activeArt==null || amount<.01f)return;
            var map=activeArt.TouchMap(true);
            if(!map.Active)return;
            int first=SideCount+Digits;
            var correction=FitChain(first,frame,map);
            // Neighbouring triangles can exchange their order as the
            // glove rolls. Smooth only the small local contact adjustment.
            var basis=Quaternion.LookRotation(frame.Axis,frame.Across);
            var local=Quaternion.Inverse(basis)*correction*basis;
            insideTurn=Quaternion.Slerp(initialInsideTurn,local,1-Mathf.Exp(-HandStep*29f));
            if(Mathf.Abs(insideTurn.w)>.9999999f)return;
            var rotate=basis*Quaternion.Slerp(Quaternion.identity,insideTurn,amount)*Quaternion.Inverse(basis);
            for(int j=first;j<=first+2;j++)
            {
                q[j]=rotate*q[j];
                if(j<first+2)p[j+1]=p[j]+q[j]*shape.FingerAxis[j];
            }
        }
        private Quaternion FitChain(int joint,HandSurface frame,HandEnvelope.Contact map)
        {
            int samples=0;
            float initial=0;
            var pivot=p[joint];
            for(int child=joint;child<joint+3;child++)
            foreach(var sample in shape.Crease[child])
            {
                var v=ProbePosition(sample);
                initial=Mathf.Max(initial,map.Inside(v));
                var span=Vector3.zero;
                void Include(int index,float amount)
                {
                    if(index>=joint && index<joint+3 && amount>0)
                        span+=(p[index]-pivot+q[index]*(sample.Local-shape.Rest[index]))*amount;
                }
                var skin=sample.Weight;
                Include(skin.boneIndex0,skin.weight0);Include(skin.boneIndex1,skin.weight1);
                Include(skin.boneIndex2,skin.weight2);Include(skin.boneIndex3,skin.weight3);
                contourBases[samples]=v-span;
                contourOffsets[samples++]=span;
            }
            if(initial<.0021f)return Quaternion.identity;
            var baseAxis=frame.Column?frame.Axis:frame.Across;
            var handSide=joint<SideCount?-1f:1f;
            bool thumb=joint%SideCount==Digits;
            var finger=(p[joint+2]-pivot).normalized;
            var toward=Vector3.Cross(finger,baseAxis).normalized;
            if(toward.sqrMagnitude<.99f)toward=frame.Right;
            float best=float.PositiveInfinity;
            bool compact=frame.Paired && joint==SideCount+Digits;
            float lengthWeight=compact?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.056f,.067f,
                Vector3.Distance(shape.Rest[joint+2],shape.Rest[joint]))):0;
            float preferredTurn=0,preferredLift=0;
            var optimum=Quaternion.identity;
            void Test(float yaw,float rise)
            {
                if(compact && yaw*yaw+rise*rise>12f*12f)return;
                float cost=(yaw*yaw+rise*rise*1.22f)*(compact?.009f:.0075f);
                if(cost>=best)return;
                var turn=Quaternion.AngleAxis(yaw,baseAxis)*Quaternion.AngleAxis(rise,toward);
                if(compact && lengthWeight>.001f)
                {
                    // A thumb that spans the upper edge already has room
                    // behind the shell. Do not lift the distal link back
                    // into the display when clearing the middle joint.
                    float over=Mathf.Max(0,Vector3.Dot(turn*finger-finger,baseAxis));
                    cost+=lengthWeight*over*over*1680f;
                }
                if(thumb && handSide<0)
                {
                    var dir=turn*finger;
                    float back=Mathf.Max(0,-.15f-Vector3.Dot(dir,frame.Column?frame.Across:frame.Axis));
                    float under=Mathf.Max(0,-Vector3.Dot(dir,baseAxis));
                    cost+=41f*back*back+75f*under*under;
                }
                float peak=0,sum=0;
                for(int i=0;i<samples;i++)
                {
                    var world=contourBases[i]+turn*contourOffsets[i];
                    float hit=Mathf.Max(0,1000f*map.Inside(world)-.65f);
                    peak=Mathf.Max(hit,peak);
                    sum+=hit*hit;
                    if(cost+peak*peak>=best)return;
                }
                cost+=peak*peak+2f*sum/samples;
                if(cost>=best)return;
                best=cost;optimum=turn;
                preferredTurn=yaw;preferredLift=rise;
            }
            Test(0,0);
            // Use the actual sweep of this finger. In the vertical
            // convention positive yaw carries the front around to the
            // right, but the back around to the left.
            float outward=Mathf.Sign(handSide*Vector3.Dot(Vector3.Cross(baseAxis,finger),frame.Right));
            int last=compact?3:thumb?6:joint%SideCount==11?5:3;
            for(int i=1;i<=last;i++)
            {
                float arc=i*(compact?3f:9f);
                Test(outward*arc,0);Test(-outward*arc,0);
                if(i<=4){Test(0,-arc);Test(0,arc);}
                for(int side=-1;side<=1;side+=2)
                {
                    Test(outward*arc*side,-.55f*arc);
                    Test(outward*arc*side,.55f*arc);
                }
            }
            if(compact)
            {
                for(int y=-9;y<=9;y+=3)
                for(int r=-9;r<=9;r+=3)
                    if(y!=0 && r!=0)Test(y,r);
            }
            for(float step=compact?2f:5f;step>1;step*=.5f)
            {
                float x=preferredTurn,y=preferredLift;
                Test(x+step,y);Test(x-step,y);Test(x,y+step);Test(x,y-step);
            }
            return optimum;
        }
    }
}
