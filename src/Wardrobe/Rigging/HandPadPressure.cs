using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly SurfacePoint[][] Crease=new SurfacePoint[Total][];
        private void MeasureCreases(List<Vector3> pos,List<BoneWeight> weights,bool[] cloth)
        {
            var groups=new List<SurfacePoint>[Total];
            for(int i=0;i<Total;i++)groups[i]=new List<SurfacePoint>(32);
            for(int i=0;i<pos.Count;i++)
            {
                var w=weights[i];
                int k=w.boneIndex0,s=k/SideCount*SideCount;
                if(k>=Total || k-s<Digits || cloth[i] || w.weight0<.32f)continue;
                bool OnHand(int b,float t)=>t<=.000001f || b>=s+Wrist && b<s+SideCount;
                if(!OnHand(w.boneIndex1,w.weight1) || !OnHand(w.boneIndex2,w.weight2) || !OnHand(w.boneIndex3,w.weight3))continue;
                var points=groups[k];
                if(points.Count>=48)continue;
                var local=pos[i]-Rest[k];
                var axis=FingerAxis[k].normalized;
                float t=Vector3.Dot(local,axis);
                if(t<-.65f*FingerPad[k] || t>FingerAxis[k].magnitude+FingerPad[k]*1.6f ||
                    (local-t*axis).sqrMagnitude>FingerPad[k]*FingerPad[k]*3.8f)continue;
                bool duplicate=false;
                for(int j=0;j<points.Count;j++)
                    if((points[j].Local-pos[i]).sqrMagnitude<.000009f){duplicate=true;break;}
                if(!duplicate)points.Add(new SurfacePoint{Local=pos[i],Weight=w});
            }
            for(int k=0;k<Total;k++)Crease[k]=groups[k].ToArray();
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private Vector3 ProbePosition(SurfacePoint sample)
        {
            var local=sample.Local;var w=sample.Weight;var rest=shape.Rest;
            Vector3 Point(int i)=>p[i]+q[i]*(local-rest[i]);
            var x=w.weight0*Point(w.boneIndex0);
            if(w.weight1>0)x+=w.weight1*Point(w.boneIndex1);
            if(w.weight2>0)x+=w.weight2*Point(w.boneIndex2);
            if(w.weight3>0)x+=w.weight3*Point(w.boneIndex3);
            return x;
        }

        // Tighten the final pose against actual blended knuckle positions.
        // Distribute an outward correction over the joints that can move the
        // sample. A near-axial motion may need the neighbouring link instead.
        // This only runs when acquiring a pose, never for the Y animation.
        private void RelaxCreases(int start,HandEnvelope.Contact map,HandSurface frame,Vector2 radii,Vector2 normal,float weight=1)
        {
            for(int first=start+Digits;first<start+SideCount;first+=3)
            for(int pass=0;pass<2;pass++)
            {
                float pressure=.00065f;int contact=-1;
                Vector3 at=default,direction=default;
                for(int k=first;k<first+3;k++)
                {
                    var axis=q[k]*shape.FingerAxis[k];
                    var u=Normal(frame.Coordinates(p[k]+axis*.46f),radii,normal);
                    var n=frame.Vector(u);
                    foreach(var sample in shape.Crease[k])
                    {
                        var x=ProbePosition(sample);
                        float depth=map.Pressure(x,n,.009f);
                        if(depth<=pressure)continue;
                        pressure=depth;contact=k;direction=n;at=x;
                    }
                }
                if(contact<0)break;
                if(pressure>.003f)
                {
                    // On a wide, flat part the nearest exit can be sideways
                    // even when the analytic normal points lengthwise.
                    var xy=frame.Coordinates(at);
                    float best=map.Pressure(at,direction,.016f);
                    void Prefer(Vector3 n)
                    {
                        if(Vector3.Dot(n,direction)<-.05f)return;
                        float d=map.Pressure(at,n,.016f);
                        if(d<.0005f || d>best-.001f)return;
                        best=d;direction=n;
                    }
                    Prefer(frame.Right*Mathf.Sign(xy.x));
                    Prefer(frame.Across*Mathf.Sign(xy.y));
                    pressure=Mathf.Min(.010f,best);
                }
                float leverage=.000028f;
                for(int k=first;k<=contact;k++)leverage+=Vector3.Cross(at-p[k],direction).sqrMagnitude;
                float angle=(pressure-.00018f)*Mathf.Rad2Deg/leverage;
                for(int k=contact;k>=first;k--)
                {
                    var turn=Vector3.Cross(at-p[k],direction);
                    float span=turn.magnitude;
                    if(span<.001f)continue;
                    var rotation=Quaternion.AngleAxis(weight*Mathf.Min(span*angle,pass==0?7f:5f),turn/span);
                    for(int child=k;child<first+3;child++)q[child]=rotation*q[child];
                }
                for(int k=first;k<first+2;k++)p[k+1]=p[k]+q[k]*shape.FingerAxis[k];
            }
        }
    }
}
