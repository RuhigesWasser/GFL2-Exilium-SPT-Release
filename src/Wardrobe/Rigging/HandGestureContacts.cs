using System.Collections.Generic;
using EFT;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly Vector3[][] Ends=new Vector3[5][];
        internal readonly Bounds[] TipBounds=new Bounds[5];
        internal Vector3[] Thenar;
        internal Vector3[] ThumbRim,IndexRim;
        internal Vector3 ThumbCenter,IndexCenter;
        internal float PalmRadius;

        // Bound the amount of work per hand independently of cosmetic detail.
        // Each sample is in bind space relative to its owner joint.
        private void MeasureGesture(List<Vector3> pos,List<BoneWeight> skin)
        {
            float breadth=Vector3.Distance(Rest[11],Rest[20]);
            var along=Rest[14]-Rest[Wrist];
            var inward=-Vector3.Cross(along,Rest[11]-Rest[20]).normalized;
            PalmRadius=Mathf.Clamp(breadth*.148f,.005f,.011f);
            var palm=new List<Vector3>(96);
            var thumb=new List<Vector3>(192);var index=new List<Vector3>(192);
            var tips=new List<Vector3>[5];
            for(int i=0;i<5;i++)tips[i]=new List<Vector3>(80);
            for(int v=0;v<pos.Count;v++)
            {
                var w=skin[v];int bone=w.boneIndex0;
                if(bone<Wrist || bone>=SideCount)continue;
                var p=pos[v]-Rest[bone];
                if(bone==Wrist)
                {
                    var length=Vector3.Dot(p,along)/Mathf.Max(1e-6f,along.sqrMagnitude);
                    float lateral=Vector3.Dot(p,inward);
                    if(length<.18f || length>1.04f || lateral<.001f || lateral>breadth*.50f)continue;
                    p-=inward*PalmRadius;
                    AddSample(palm,p,.52f*PalmRadius,96);
                }
                else if((bone-Digits)%3==2 && w.weight0>.63f)
                {
                    int finger=(bone-Digits)/3;
                    if(p.sqrMagnitude<.0025f)
                    {
                        if(finger==0 && thumb.Count<512){thumb.Add(p);ThumbCenter+=p;}
                        if(finger==1 && index.Count<512){index.Add(p);IndexCenter+=p;}
                    }
                    if(p.sqrMagnitude<.11f*.11f)TipBounds[finger].Encapsulate(p);
                    float projected=Vector3.Dot(p,FingerAxis[bone].normalized);
                    if(projected<0 || projected>FingerAxis[bone].magnitude+FingerPad[bone]*1.55f ||
                        Vector3.Cross(p,FingerAxis[bone].normalized).magnitude>FingerPad[bone]*1.85f)continue;
                    AddSample(tips[finger],p,.28f*FingerPad[bone],96);
                }
            }
            Thenar=palm.ToArray();
            ThumbRim=thumb.ToArray();IndexRim=index.ToArray();
            if(thumb.Count>0)ThumbCenter/=thumb.Count;
            if(index.Count>0)IndexCenter/=index.Count;
            for(int i=0;i<5;i++)Ends[i]=tips[i].ToArray();
        }
        private static void AddSample(List<Vector3> cloud,Vector3 p,float tolerance,int limit)
        {
            if(cloud.Count>=limit)return;
            float min=tolerance*tolerance;
            for(int k=0;k<cloud.Count;k++)if((cloud[k]-p).sqrMagnitude<min)return;
            cloud.Add(p);
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private readonly Vector3[] thumbPatch=new Vector3[96];
        private readonly Vector3[] indexPatch=new Vector3[96];

        private void Turn(int first,int end,Vector3 point,Vector3 shift,float degrees)
        {
            var axis=point-p[first];
            if(axis.sqrMagnitude<1e-8f || shift.sqrMagnitude<1e-10f)return;
            var target=axis+shift;
            if(target.sqrMagnitude<1e-8f)return;
            var rotation=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(axis,target),degrees);
            for(int j=first;j<=end;j++)
            {
                q[j]=rotation*q[j];
                if(j<end)p[j+1]=p[j]+q[j]*shape.FingerAxis[j];
            }
        }

        private float NearestTips(out Vector3 thumb,out Vector3 index)
        {
            var a=shape.Ends[0];var b=shape.Ends[1];
            float best=.04f*.04f;
            thumb=index=default;
            for(int i=0;i<a.Length;i++)thumbPatch[i]=p[10]+q[10]*a[i];
            for(int i=0;i<b.Length;i++)indexPatch[i]=p[13]+q[13]*b[i];
            for(int i=0;i<a.Length;i++)
            {
                var x=thumbPatch[i];
                for(int j=0;j<b.Length;j++)
                {
                    var y=indexPatch[j];
                    float d=(x-y).sqrMagnitude;
                    if(d>=best)continue;
                    best=d;thumb=x;index=y;
                }
            }
            return Mathf.Sqrt(best);
        }

        private void CircleGesture(float weight,float span)
        {
            // Only close the final gap when the animation requests a pinch.
            // Use the character's own glove outline instead of a fixed point.
            for(int pass=0;pass<4;pass++)
            {
                float separation=NearestTips(out var origin,out var target);
                if(separation<.00045f || separation>=.0399f)break;
                if(pass==0)weight*=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.185f*span,.47f*span,separation));
                if(weight<.01f)break;
                int link=pass%2;
                Vector3 shift=(target-origin)*weight*Mathf.Max(0,1-.00035f/separation);
                Turn(8+link,10,origin,.53f*shift,5f*weight);
                Turn(11+link,13,target,-.54f*shift,5f*weight);
            }
        }
        private void ProtectCircle(float weight)
        {
            var a=shape.ThumbRim;var b=shape.IndexRim;
            if(a.Length<4 || b.Length<4)return;
            // A small vertex-to-vertex gap can conceal intersecting faces.
            // Refine a separating plane between the two distal surfaces. The
            // search is restricted to an already forming contact.
            var direction=(p[13]+q[13]*shape.IndexCenter)-(p[10]+q[10]*shape.ThumbCenter);
            if(direction.sqrMagnitude>.0015f || direction.sqrMagnitude<1e-9f)return;
            var best=direction.normalized;
            float gap=-1f;
            Vector3 first=default,second=default;
            var ia=Quaternion.Inverse(q[10]);var ib=Quaternion.Inverse(q[13]);
            void Examine(Vector3 axis)
            {
                var x=ia*axis;var y=ib*axis;
                float high=-1f,low=1f;
                Vector3 t=default,i=default;
                foreach(var d in a)
                {
                    float h=Vector3.Dot(d,x);
                    if(h>high){t=d;high=h;}
                }
                foreach(var d in b)
                {
                    float h=Vector3.Dot(d,y);
                    if(h<low){i=d;low=h;}
                }
                float clearance=Vector3.Dot(p[13]-p[10],axis)+low-high;
                if(clearance>gap){gap=clearance;best=axis;first=t;second=i;}
            }
            Examine(best);
            float span=.38f;
            for(int pass=0;pass<4 && gap<.00016f;pass++,span*=.47f)
            {
                var n=best;
                var u=Vector3.Cross(n,Mathf.Abs(n.y)<.84f?Vector3.up:Vector3.right).normalized;
                var v=Vector3.Cross(n,u);
                for(int j=-1;j<=1;j++)for(int k=-1;k<=1;k++)
                    if(k!=0 || j!=0)Examine((n+span*(u*j+v*k)).normalized);
            }
            if(gap>=.00016f)return;
            Vector3 shift=best*(Mathf.Min(.0038f,.00023f-gap)*weight);
            Turn(8,10,p[10]+q[10]*first,-.63f*shift,3.5f);
            Turn(11,13,p[13]+q[13]*second,.63f*shift,3.5f);
        }

        private void CheckFingerSurface(int digit,Vector3 inward,float strength,bool includeThumb)
        {
            int end=10+digit*3;
            var cloud=shape.Ends[digit];
            if(cloud.Length==0)return;
            var inv=Quaternion.Inverse(q[7]);
            Vector3 local=inv*inward;
            float depth=0;
            var point=Vector3.zero;
            // Sweep the distal skin against the palm. A rounded fingertip is
            // not a sphere, particularly in a glove with a contrasting cuff.
            for(int i=0;i<cloud.Length;i++)
            {
                var world=p[end]+q[end]*cloud[i];
                var at=inv*(world-p[7]);
                float radius=shape.PalmRadius+.00042f;
                float amount=0;
                for(int j=0;j<shape.Thenar.Length;j++)
                {
                    var delta=at-shape.Thenar[j];
                    float side=Vector3.Dot(delta,local);
                    if(side<-.006f || side>radius)continue;
                    float value=radius*radius+side*side-delta.sqrMagnitude;
                    if(value>0)amount=Mathf.Max(amount,Mathf.Sqrt(value)-side);
                }
                if(includeThumb && digit<=2)
                {
                    for(int j=8;j<=9;j++)
                    {
                        Vector3 bone=p[j+1]-p[j];
                        var delta=world-p[j];
                        var diff=delta-bone*Mathf.Clamp01(Vector3.Dot(delta,bone)/Mathf.Max(1e-7f,bone.sqrMagnitude));
                        float r=shape.FingerPad[j]*(j==8?.94f:1.06f);
                        float front=Vector3.Dot(inward,diff);
                        if(front<-.003f || front>r)continue;
                        float value=r*r+front*front-diff.sqrMagnitude;
                        if(value>0)amount=Mathf.Max(amount,Mathf.Sqrt(value)-front);
                    }
                }
                if(amount>depth){point=world;depth=amount;}
            }
            if(depth<.00028f)return;
            var shift=inward*(Mathf.Min(.008f,depth)*strength);
            Turn(end-1,end,point,shift,10f*strength);
            Turn(end-2,end,p[end]+q[end]*shape.FingerAxis[end],shift*.31f,3f*strength);
        }
        private void ResolveFist(float weight,Vector3 inward,float span)
        {
            // A closing fingertip can tuck into a glove as the knuckles flex.
            // Limit its penetration against the character's palm in wrist space.
            var inv=Quaternion.Inverse(q[Wrist]);
            var inner=inv*inward;
            var along=shape.Rest[14]-shape.Rest[7];
            float length2=along.sqrMagnitude;
            float radius=shape.PalmRadius;
            if(length2<.00001f)return;
            bool thumbOutside=gesture==EInteraction.RockGesture || gesture==EInteraction.ScissorGesture ||
                gesture==EInteraction.HoldGesture;
            for(int i=1;i<5;i++)
            {
                int end=10+i*3;
                var tip=p[end]+q[end]*shape.FingerAxis[end];
                var sample=inv*(tip-p[7]);
                float fraction=Vector3.Dot(sample,along)/length2;
                if(fraction>=1.18f || fraction<0)continue;
                float pad=shape.FingerPad[end]*.94f;
                float pressure=0;
                for(int j=0;j<shape.Thenar.Length;j++)
                {
                    var v=sample-shape.Thenar[j];
                    float length=Vector3.Dot(inner,v);
                    float shell=radius+pad;
                    if(length>shell || length<-.008f)continue;
                    float outside=v.sqrMagnitude-length*length;
                    if(outside>=shell*shell)continue;
                    pressure=Mathf.Max(pressure,Mathf.Sqrt(shell*shell-outside)-length);
                }
                if(!thumbOutside)
                {
                    for(int j=8;j<=9;j++)
                    {
                        var a=p[j];var b=p[j+1]-a;
                        var v=tip-a;
                        var offset=v-b*Mathf.Clamp01(Vector3.Dot(v,b)/Mathf.Max(b.sqrMagnitude,1e-6f));
                        pressure=Mathf.Max(pressure,pad+shape.FingerPad[j]-offset.magnitude);
                    }
                }
                float fade=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.78f,1.18f,fraction));
                if(pressure>.0004f)
                {
                    var delta=inward*(Mathf.Min(pressure,span*.22f)*weight*fade);
                    Turn(end-1,end,tip,delta,12f*weight);
                    Turn(end-2,end,p[end]+q[end]*shape.FingerAxis[end],delta*.28f,4f*weight);
                }
                if(fade*weight>.01f)CheckFingerSurface(i,inward,fade*weight,!thumbOutside);
            }
            if(!thumbOutside)return;
            var thumb=p[10]+q[10]*shape.FingerAxis[10];
            float shift=0;
            for(int j=11;j<SideCount;j++)
            {
                var bone=q[j]*shape.FingerAxis[j];
                var delta=thumb-p[j];
                var v=delta-bone*Mathf.Clamp01(Vector3.Dot(delta,bone)/Mathf.Max(1e-6f,bone.sqrMagnitude));
                float margin=shape.FingerPad[j]+shape.FingerPad[10];
                if(v.sqrMagnitude>margin*margin)continue;
                float advance=Vector3.Dot(inward,v);
                float lateral=v.sqrMagnitude-advance*advance;
                shift=Mathf.Max(shift,Mathf.Sqrt(Mathf.Max(0,margin*margin-lateral))-advance);
            }
            if(shift>.0005f)
            {
                var delta=inward*(Mathf.Min(span*.27f,shift)*weight);
                Turn(8,10,thumb,delta,10*weight);
                Turn(9,10,p[10]+q[10]*shape.FingerAxis[10],.25f*delta,5*weight);
            }
        }
        private float openHandTurn;
        private void PresentOpenHand(Camera camera)
        {
            if(gesture!=EInteraction.PaperGesture || lastGestureBlend<.001f)
            {
                openHandTurn=0;return;
            }
            // At the reveal the original motion presents a different-sized
            // hand almost edge-on. Ease in a whole-hand turn only as all four
            // fingers unfold. The count-in, closed hand and return stay free.
            var along=(p[14]-p[Wrist]).normalized;
            var back=Vector3.Cross(along,p[11]-p[20]).normalized;
            var view=(camera.transform.position-p[14]).normalized;
            if(back.sqrMagnitude<.9f || view.sqrMagnitude<.9f)return;
            if(updateFrame!=Time.frameCount)
            {
                float straight=0;
                for(int k=11;k<=20;k+=3)
                    straight+=Vector3.Dot(along,(p[k+2]-p[k]).normalized)*.25f;
                float show=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.38f,.84f,straight))*
                    Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.28f,.18f,Vector3.Dot(back,view)));
                openHandTurn=Mathf.MoveTowards(openHandTurn,show,PoseStep*8f);
            }
            if(openHandTurn<.001f)return;
            float angle=Mathf.Clamp(Vector3.Angle(back,view)-41f,0,35f);
            float degrees=angle*openHandTurn*lastGestureBlend;
            var turn=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(back,view),degrees);
            for(int k=Wrist;k<SideCount;k++)q[k]=turn*q[k];
            RebuildFingers(0);
        }

        private void ArticulateGesture()
        {
            float weight=Mathf.SmoothStep(0,1,lastGestureBlend)*(1-confidence[0]);
            if(weight<.01f)return;
            float breadth=Vector3.Distance(shape.Rest[11],shape.Rest[20]);
            if(gesture==EInteraction.AllRightGesture)
            {
                CircleGesture(weight,breadth);
                ProtectCircle(weight);
                RefinePinch(weight);
            }
            else
            {
                var normal=-Vector3.Cross(p[14]-p[Wrist],p[11]-p[20]).normalized;
                ResolveFist(weight,normal,breadth);
                SettleFist(weight,normal);
            }
        }
    }
}
