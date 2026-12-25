using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly Vector3[] FingerAxis=new Vector3[Total];
        internal readonly float[] FingerPad=new float[Total];
        internal readonly float[] PalmDepth=new float[2];
        internal readonly float[] PalmPad=new float[2];
        internal float Sleeve,InsideSleeve;
        internal readonly float[] CuffSpread=new float[2];
        // Mixed skin weights matter at the thumb web and the junction
        // between two finger links. Keep a bounded set of surface samples
        // rather than treating these small regions as a single rigid joint.
        internal struct SurfacePoint
        {
            internal BoneWeight Weight;
            internal Vector3 Local;
        }
        internal readonly SurfacePoint[][] Web=new SurfacePoint[2][];
        private void MeasureWeb(List<Vector3> points,List<BoneWeight> weights,bool[] cloth)
        {
            for(int side=0;side<2;side++)
            {
                var pads=new List<SurfacePoint>(128);
                int s=side*SideCount;
                var along=Rest[s+14]-Rest[s+Wrist];var wide=Rest[s+11]-Rest[s+20];
                var normal=Vector3.Cross(along,wide).normalized*(s==0?-1:1);
                bool Match(int joint,float amount)=>amount<=.000001f || joint>=s+Wrist && joint<s+SideCount;
                for(int i=0;i<points.Count && pads.Count<128;i++)
                {
                    var w=weights[i];int b=w.boneIndex0-s;
                    if(b<Wrist || b>Digits+1 || cloth[i])continue;
                    if(!Match(w.boneIndex1,w.weight1) || !Match(w.boneIndex2,w.weight2) || !Match(w.boneIndex3,w.weight3))continue;
                    var v=points[i]-Rest[s+Wrist];
                    float u=Vector3.Dot(v,along)/along.sqrMagnitude;
                    float depth=Vector3.Dot(v,normal);
                    if(u<.20f || u>1.08f || depth<.009f || depth>.62f*wide.magnitude)continue;
                    if(Mathf.Abs(Vector3.Dot(v,wide))>wide.sqrMagnitude*.82f)continue;
                    if(b!=Wrist && w.boneIndex1!=s+Wrist && w.boneIndex2!=s+Wrist && w.boneIndex3!=s+Wrist)continue;
                    bool duplicate=false;
                    for(int j=0;j<pads.Count;j++)
                        if((pads[j].Local-points[i]).sqrMagnitude<.00000625f){duplicate=true;break;}
                    if(!duplicate)pads.Add(new SurfacePoint{Weight=w,Local=points[i]});
                }
                Web[side]=pads.ToArray();
            }
        }

        internal readonly Vector3[][] ContactPad=new Vector3[Total][];
        internal readonly Vector3[] ThumbSurface=new Vector3[2];
        internal float RingAllowance;
        private void BindPressurePads(List<Vector3> points,List<BoneWeight> weights,bool[] cloth)
        {
            var pads=new List<Vector3>[Total];
            int leftCaps=0,rightCaps=0;
            for(int i=0;i<Total;i++)pads[i]=new List<Vector3>();
            for(int i=0;i<points.Count;i++)
            {
                BoneWeight bw=weights[i];
                int k=bw.boneIndex0;
                if(k>=Total || cloth[i])continue;
                if(k==SideCount+19 && bw.weight0>.56f)
                {
                    float reach=Vector3.Distance(points[i],Rest[k]);
                    if(reach<.05f)RingAllowance=Mathf.Max(RingAllowance,reach);
                }
                if((k==10 || k==SideCount+10) && bw.weight0>.56f)
                {
                    var offset=points[i]-Rest[k];
                    if(offset.sqrMagnitude<.0025f)
                    {
                        ThumbSurface[k/SideCount]+=offset;
                        if(k==10)leftCaps++;else rightCaps++;
                    }
                }
                if(bw.weight0<.58f)continue;
                int j=k%SideCount,s=k-j;
                if(j<Wrist)continue;
                var local=points[i]-Rest[k];
                if(j==Wrist)
                {
                    var along=Rest[s+14]-Rest[k];
                    var wide=Rest[s+11]-Rest[s+20];
                    float inset=Vector3.Dot(Vector3.Cross(along,wide).normalized*(s==0?-1:1),local);
                    if(inset<.009f || inset>wide.magnitude*.61f)continue;
                    float u=Vector3.Dot(local,along)/Mathf.Max(.00001f,along.sqrMagnitude);
                    if(u<.16f || u>1.08f || Mathf.Abs(Vector3.Dot(local,wide))>wide.sqrMagnitude*.74f)continue;
                    AddSample(pads[k],local,.004f,72);
                }
                else
                {
                    var axis=FingerAxis[k].normalized;
                    float depth=Vector3.Dot(local,axis);
                    float radial=Vector3.ProjectOnPlane(local,axis).magnitude;
                    if(depth<-.001f || depth>FingerAxis[k].magnitude+FingerPad[k]*1.4f ||
                       radial>FingerPad[k]*1.7f)continue;
                    AddSample(pads[k],local,.0045f,j<11?36:20);
                }
            }
            RingAllowance=Mathf.Clamp(RingAllowance-.50f*Vector3.Distance(Rest[11],Rest[20]),0,.012f);
            ThumbSurface[0]=leftCaps>0?ThumbSurface[0]/leftCaps:FingerAxis[10]*.68f;
            ThumbSurface[1]=rightCaps>0?ThumbSurface[1]/rightCaps:FingerAxis[33]*.68f;
            for(int i=0;i<Total;i++)ContactPad[i]=pads[i].ToArray();
        }


        // Measure the skin around each phalanx, including costume gloves.
        // Small loose ornaments must not determine a whole finger's radius.
        private void MeasurePads(List<Vector3> points,List<BoneWeight> skin,List<bool> loose,bool[] sleeveOnly,bool[] pressureMask)
        {
            var samples=new List<float>(128);
            var core=new List<float>(128);
            var rim=new List<float>(128);
            for(int side=0;side<2;side++)
            {
                int s=side*SideCount;
                var origin=Rest[s+Wrist];
                var along=Rest[s+Digits+6]-origin;
                var width=Rest[s+Digits+3]-Rest[s+Digits+12];
                var inside=Vector3.Cross(along,width).normalized*(side==0?-1:1);
                float breadth=width.magnitude;
                samples.Clear();
                for(int i=0;i<points.Count;i++)
                {
                    if(skin[i].boneIndex0!=s+Wrist || pressureMask[i])continue;
                    var d=points[i]-origin;
                    float phase=Vector3.Dot(d,along)/Mathf.Max(.000001f,along.sqrMagnitude);
                    float depth=Vector3.Dot(inside,d);
                    if(phase>.26f && phase<.91f && Mathf.Abs(depth)<breadth*.56f &&
                       Mathf.Abs(Vector3.Dot(d,width))<breadth*breadth*.74f)samples.Add(depth);
                }
                samples.Sort();
                var inner=samples.Count>6?samples[samples.Count*91/100]:breadth*.29f;
                PalmDepth[side]=Mathf.Clamp(inner,breadth*.224f,breadth*.38f);
                // The thenar mound and glove seam sit above the flat palm.
                // A trimmed upper percentile keeps small ornaments from
                // displacing the whole hand while protecting this region.
                float rimDepth=samples.Count>10?samples[(samples.Count-1)*98/100]:inner;
                PalmPad[side]=Mathf.Clamp(rimDepth,breadth*.37f,breadth*.51f);
            }
            for(int side=0;side<2;side++)
            {
                int s=side*SideCount;
                var arm=Rest[s+Elbow]-Rest[s+Wrist];
                var axisArm=arm.normalized;
                core.Clear();rim.Clear();
                samples.Clear();
                for(int i=0;i<points.Count;i++)
                {
                    var j=skin[i].boneIndex0-s;
                    if(j<Elbow || j>Wrist)continue;
                    var d=points[i]-Rest[s+Wrist];
                    float u=Vector3.Dot(d,axisArm);
                    float dist=(d-u*axisArm).magnitude;
                    if(sleeveOnly[i] && u>-.079f && u<.029f)rim.Add(dist);
                    if(u<.017f || u>arm.magnitude*.68f)continue;
                    samples.Add(dist);
                    if(!loose[i])core.Add(dist);
                }
                samples.Sort();
                float radius=samples.Count>=5?samples[samples.Count*73/100]:.035f;
                core.Sort();
                float fitted=core.Count>=8?core[core.Count*73/100]:radius;
                // Hanging trim can be much wider than the fitted sleeve.
                // It gets framing room, but never dictates the collision radius.
                if(side==0)Sleeve=Mathf.Clamp(fitted,.025f,.053f);
                else InsideSleeve=Mathf.Clamp(fitted,.025f,.046f);
                float sleeve=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.035f,.057f,fitted));
                float accent=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.041f,.070f,radius));
                // A flared edge sometimes lies forward of the wrist and
                // will be missed by measurements taken along the forearm.
                rim.Sort();
                float edge=rim.Count>24 ? Mathf.SmoothStep(0,1,
                    Mathf.InverseLerp(.040f,.071f,rim[rim.Count*78/100])) : 0;
                CuffSpread[side]=Mathf.Max(sleeve,Mathf.Max(.91f*accent,edge));
            }
            for(int k=0;k<Total;k++)
            {
                int s=k/SideCount*SideCount;
                if(k-s<Digits)continue;
                int j=(k-s-Digits)%3;
                int digit=(k-s-Digits)/3;
                float breadth=Vector3.Distance(Rest[s+11],Rest[s+20]);
                float basePad=breadth*(digit==0?.17f:digit==4?.119f:.135f);
                bool last=j==2;
                var bone=last?Rest[k]-Rest[k-1]:Rest[k+1]-Rest[k];
                var axis=bone.normalized;
                samples.Clear();
                float length=0;
                for(int v=0;v<points.Count;v++)
                {
                    if(skin[v].boneIndex0!=k)continue;
                    var delta=points[v]-Rest[k];
                    float along=Vector3.Dot(axis,delta);
                    float width=(delta-axis*along).magnitude;
                    if(width>basePad*2.35f || along < -basePad)continue;
                    samples.Add(width);
                    length=Mathf.Max(length,along);
                }
                float radius=basePad;
                if(samples.Count>=5)
                {
                    samples.Sort();
                    float measured=samples[samples.Count*3/5];
                    radius=Mathf.Clamp(measured,basePad*.67f,basePad*(j==0?1.42f:1.18f));
                }
                FingerPad[k]=radius;
                FingerAxis[k]=last ? axis*Mathf.Clamp(length>0?length-.74f*radius:bone.magnitude*.8f,
                    .45f*bone.magnitude,1.3f*bone.magnitude) : bone;
                BuildDigitFrame(k,points,skin,pressureMask,samples);
            }
            BindPressurePads(points,skin,pressureMask);
            MeasureWeb(points,skin,pressureMask);
            MeasureCreases(points,skin,pressureMask);
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private readonly Vector3[] innerSamples=new Vector3[45];
        private readonly float[] innerPads=new float[45];
        private float pairSpace;
        private float PalmRoom(HandSurface frame,Vector3 wrist)
        {
            if(!frame.Paired || !targets[1].Paired || confidence[1]<.65f)return 0;
            if(haveShape[0] && shapeOwner[0]==targetArt[0] && confidence[0]>.995f)return pairSpace;
            // The palm covering the other hand must sit outside its curled
            // fingertips. Project the actual pads across the paired pose,
            // before wrapping the outer fingers. This also separates thumbs
            // in gloves whose knuckles are far thicker than their fingers.
            var normal=-frame.Right;
            float need=0,next=0;
            int count=0;
            for(int j=SideCount+Digits;j<Total;j++)
            {
                var span=q[j]*shape.FingerAxis[j];
                for(int t=0;t<3;t++)
                {
                    var pt=p[j]+span*((t+.35f)/3);
                    if(Vector3.Dot(pt-frame.Center,normal)<.003f)continue;
                    innerSamples[count]=pt;
                    innerPads[count++]=shape.FingerPad[j];
                }
            }
            foreach(var pad in shape.ContactPad[Wrist])
            {
                var at=wrist+q[Wrist]*pad;
                float envelope=0;
                for(int j=0;j<count;j++)
                {
                    var v=at-innerSamples[j];
                    float front=Vector3.Dot(v,normal);
                    float r=innerPads[j]+.0006f;
                    if(front>r || front<-.019f)continue;
                    float d2=v.sqrMagnitude-front*front;
                    if(d2>=r*r)continue;
                    envelope=Mathf.Max(envelope,Mathf.Sqrt(r*r-d2)-front);
                }
                if(envelope>need){next=need;need=envelope;}
                else if(envelope>next)next=envelope;
            }
            float breadth=Vector3.Distance(shape.Rest[11],shape.Rest[20]);
            // A sparse glove panel can leave the deepest region between
            // vertices. Reserve the profile of at least one curled fingertip.
            float fingertip=Mathf.Max(shape.FingerPad[SideCount+16],shape.FingerPad[SideCount+19]);
            float floor=Mathf.Min(breadth*.19f,fingertip*1.28f);
            pairSpace=Mathf.Clamp(.58f*need+.42f*next+.061f*breadth,floor,breadth*.365f);
            return pairSpace;
        }

        private void ClearThumbs(HandSurface frame)
        {
            var outside=-frame.Right;
            for(int pass=0;pass<2;pass++)
            {
                float amount=0;
                Vector3 point=default;
                for(int i=9;i<=10;i++)
                for(int j=31;j<=33;j++)
                {
                    var edge=q[j]*shape.FingerAxis[j];
                    var v=p[i]-p[j];
                    var delta=v-edge*Mathf.Clamp01(Vector3.Dot(edge,v)/Mathf.Max(.000001f,edge.sqrMagnitude));
                    float radius=shape.FingerPad[i]+shape.FingerPad[j]+.0005f;
                    float along=Vector3.Dot(delta,outside);
                    if(along>radius || along<-.005f)continue;
                    float dist2=delta.sqrMagnitude-along*along;
                    if(dist2>=radius*radius)continue;
                    float correction=Mathf.Sqrt(radius*radius-dist2)-along;
                    if(correction>amount){amount=correction;point=p[i];}
                }
                if(amount<.0004f)break;
                Turn(8,10,point,outside*amount,7f);
            }
        }


        private void SeparatePair(HandSurface frame)
        {
            if(confidence[1]<.65f || !targets[1].Paired)return;
            ClearThumbs(frame);
            int count=0;
            for(int i=SideCount+Digits+3;i<Total;i++)
            {
                var segment=q[i]*shape.FingerAxis[i];
                for(int j=0;j<3;j++)
                {
                    innerSamples[count]=p[i]+segment*((j+.32f)/3);
                    innerPads[count++]=shape.FingerPad[i];
                }
            }
            // Maintain the outer layer over the moving inner fingertips. Work
            // along the surface normal even if a tip has already passed inside.
            var normal=frame.Across;
            float Need(Vector3 vertex,float pad)
            {
                float amount=0;
                for(int i=0;i<count;i++)
                {
                    var v=vertex-innerSamples[i];
                    float ahead=Vector3.Dot(v,normal);
                    float radius=pad+innerPads[i];
                    if(ahead>=radius || ahead<-.024f)continue;
                    float lateral=v.sqrMagnitude-ahead*ahead;
                    if(lateral>=radius*radius)continue;
                    amount=Mathf.Max(amount,Mathf.Sqrt(radius*radius-lateral)-ahead);
                }
                return amount;
            }
            for(int rootJoint=Digits+3;rootJoint<SideCount;rootJoint+=3)
            {
                int end=rootJoint+2;
                for(int pass=0;pass<2;pass++)
                for(int k=rootJoint;k<=end;k++)
                {
                    float best=0;
                    Vector3 lever=Vector3.zero;
                    // Spread a distal correction over more than one knuckle.
                    for(int j=k;j<=end;j++)
                    {
                        var segment=q[j]*shape.FingerAxis[j];
                        for(int t=1;t<=2;t++)
                        {
                            Vector3 x=p[j]+segment*(.5f*t);
                            float amount=Need(x,shape.FingerPad[j]);
                            if(amount>best){best=amount;lever=x-p[k];}
                        }
                    }
                    if(best<.00016f || lever.sqrMagnitude<1e-8f)continue;
                    var turn=Quaternion.FromToRotation(lever,lever+normal*(best+.00035f));
                    turn=Quaternion.RotateTowards(Quaternion.identity,turn,k==rootJoint?9f:16f);
                    for(int z=k;z<=end;z++)
                    {
                        q[z]=turn*q[z];
                        if(z<end)p[z+1]=p[z]+q[z]*shape.FingerAxis[z];
                    }
                }
            }
        }
    }
}
