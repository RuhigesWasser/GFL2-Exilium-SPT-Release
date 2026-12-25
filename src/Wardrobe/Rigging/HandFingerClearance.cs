using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        // A trigger guard can split neighbouring fingers around the frame.
        // The pads alone cannot describe which skins meet on the far side.
        internal sealed class FingerSkin
        {
            internal SurfacePoint[] Points;
            internal int[] Faces;
        }

        internal readonly FingerSkin[] PrimaryDigits=new FingerSkin[5];
        internal readonly FingerSkin[] SupportDigits=new FingerSkin[5];
        internal readonly SurfacePoint[][] PalmSkin=new SurfacePoint[2][];
        internal SurfacePoint[] OuterThumbPads=System.Array.Empty<SurfacePoint>();

        private void MeasureFingerSkin(List<Vector3> positions,List<BoneWeight> weights,
                                       List<List<int>> groups,List<Material> materials)
        {
            var map=new Dictionary<int,int>();
            var points=new List<SurfacePoint>();
            var faces=new List<int>();
            int Map(int i)
            {
                if(map.TryGetValue(i,out var value))return value;
                int n=points.Count;
                points.Add(new SurfacePoint{Local=positions[i],Weight=weights[i]});
                map.Add(i,n);
                return n;
            }
            for(int i=0;i<weights.Count;i++)
            {
                var w=weights[i];
                if(w.boneIndex0<9 || w.boneIndex0>10 || w.weight0<.38f ||
                   w.weight1>0 && w.boneIndex1>=Total || w.weight2>0 && w.boneIndex2>=Total ||
                   w.weight3>0 && w.boneIndex3>=Total)continue;
                points.Add(new SurfacePoint{Local=positions[i],Weight=w});
            }
            OuterThumbPads=points.ToArray();
            for(int side=0;side<2;side++)
            {
                int start=side*SideCount;
                points.Clear();
                var direction=Rest[start+14]-Rest[start+Wrist];
                float reach=direction.magnitude;
                direction.Normalize();
                for(int i=0;i<weights.Count;i++)
                {
                    var w=weights[i];int joint=w.boneIndex0-start;
                    // A web vertex can be shared evenly among three bones.
                    // Require all its influences to move with this hand.
                    if(joint<Wrist || joint>Digits+1 || w.weight0<=0)continue;
                    bool Fixed(int k,float v)=>v<=0 || (k>=start+Wrist && k<start+SideCount);
                    if(!Fixed(w.boneIndex1,w.weight1) || !Fixed(w.boneIndex2,w.weight2) ||
                       !Fixed(w.boneIndex3,w.weight3))continue;
                    float at=Vector3.Dot(positions[i]-Rest[start+Wrist],direction);
                    if(at<-.01f || at>1.12f*reach)continue;
                    points.Add(new SurfacePoint{Local=positions[i],Weight=w});
                }
                PalmSkin[side]=points.ToArray();
            }
            for(int finger=0;finger<10;finger++)
            {
                int first=(finger<5?SideCount:0)+Digits+(finger%5)*3;
                map.Clear();points.Clear();faces.Clear();
                bool Part(BoneWeight v)=>v.boneIndex0>=first && v.boneIndex0<=first+2 &&
                    v.weight0>.38f && (v.weight1==0 || v.boneIndex1<Total) &&
                    (v.weight2==0 || v.boneIndex2<Total) && (v.weight3==0 || v.boneIndex3<Total);
                for(int n=0;n<groups.Count;n++)
                {
                    if(materials[n] && materials[n].name.IndexOf("ShadowProxy",System.StringComparison.OrdinalIgnoreCase)>=0)continue;
                    var tris=groups[n];
                    for(int i=0;i+2<tris.Count;i+=3)
                    {
                        int a=tris[i],b=tris[i+1],c=tris[i+2];
                        var x=weights[a];var y=weights[b];var z=weights[c];
                        if(!Part(x) || !Part(y) || !Part(z))continue;
                        // The fingers share skin at the web in the bind mesh.
                        if(x.boneIndex0==first && y.boneIndex0==first && z.boneIndex0==first)continue;
                        faces.Add(Map(a));faces.Add(Map(b));faces.Add(Map(c));
                    }
                }
                (finger<5?PrimaryDigits:SupportDigits)[finger%5]=new FingerSkin{Points=points.ToArray(),Faces=faces.ToArray()};
            }
        }
    }

    internal sealed partial class FirstPersonHandPose
    {
        private sealed class FingerBounds
        {
            internal readonly FingerSkin Skin;
            internal readonly Vector3[] V,Low,High;
            internal Vector3 Lower,Upper;

            internal FingerBounds(FingerSkin skin)
            {
                Skin=skin;
                V=new Vector3[skin.Points.Length];
                Low=new Vector3[skin.Faces.Length/3];
                High=new Vector3[Low.Length];
            }

            internal void Project(FirstPersonHandPose owner)
            {
                var lo=Vector3.positiveInfinity;
                var hi=Vector3.negativeInfinity;
                for(int j=0;j<V.Length;j++)
                {
                    var x=owner.ProbePosition(Skin.Points[j]);
                    V[j]=x;lo=Vector3.Min(lo,x);hi=Vector3.Max(hi,x);
                }
                Lower=lo;Upper=hi;
                var tris=Skin.Faces;
                for(int j=0;j<Low.Length;j++)
                {
                    var a=V[tris[3*j]];var b=V[tris[3*j+1]];var c=V[tris[3*j+2]];
                    Low[j]=Vector3.Min(Vector3.Min(a,b),c);
                    High[j]=Vector3.Max(Vector3.Max(a,b),c);
                }
            }

            private static bool Disjoint(Vector3 lower,Vector3 upper,Vector3 l,Vector3 h)=>
                lower.x>h.x || l.x>upper.x || lower.y>h.y || l.y>upper.y || lower.z>h.z || l.z>upper.z;

            private static bool Edge(Vector3 a,Vector3 b,Vector3 p,Vector3 u,Vector3 v,out Vector3 hit)
            {
                hit=default;
                var d=b-a;
                var h=Vector3.Cross(d,v);
                float det=Vector3.Dot(u,h);
                if(Mathf.Abs(det)<1e-13f)return false;
                float inv=1/det;
                var r=a-p;
                float x=Vector3.Dot(r,h)*inv;
                if(x<0 || x>1)return false;
                var cross=Vector3.Cross(r,u);
                float y=Vector3.Dot(d,cross)*inv;
                if(y<0 || x+y>1)return false;
                float t=Vector3.Dot(v,cross)*inv;
                if(t<=0 || t>=1)return false;
                hit=a+t*d;
                return true;
            }

            internal bool Touches(FingerBounds other,out Vector3 hit)
            {
                hit=default;
                if(Disjoint(Lower,Upper,other.Lower,other.Upper))return false;
                int[] tri=Skin.Faces,opp=other.Skin.Faces;
                for(int i=0;i<Low.Length;i++)
                {
                    var lo=Low[i];var hi=High[i];
                    if(Disjoint(lo,hi,other.Lower,other.Upper))continue;
                    for(int j=0;j<other.Low.Length;j++)
                    {
                        if(Disjoint(lo,hi,other.Low[j],other.High[j]))continue;
                        var a=V[tri[3*i]];var b=V[tri[3*i+1]];var c=V[tri[3*i+2]];
                        var u=other.V[opp[3*j]];var v=other.V[opp[3*j+1]];var w=other.V[opp[3*j+2]];
                        if(Edge(a,b,u,v-u,w-u,out hit) || Edge(b,c,u,v-u,w-u,out hit) ||
                           Edge(c,a,u,v-u,w-u,out hit) || Edge(u,v,a,b-a,c-a,out hit) ||
                           Edge(v,w,a,b-a,c-a,out hit) || Edge(w,u,a,b-a,c-a,out hit))return true;
                    }
                }
                return false;
            }
        }

        private readonly FingerBounds[] primarySkin=new FingerBounds[5],supportSkin=new FingerBounds[5];
        // Only run at contact acquisition. Leave an already separated
        // hand strictly unchanged, including all its animation channels.
        private void CheckFingerSkin(int start,HandSurface f,CommanderView display,HandEnvelope.Contact scene,
                                     NativeHandSection section,Matrix4x4 local)
        {
            bool cosmetic=display!=null;
            var fingerSkin=start==0?supportSkin:primarySkin;
            var samples=start==0?shape.SupportDigits:shape.PrimaryDigits;
            if(cosmetic && (!scene.Active || scene.Hull==null) || !cosmetic && section==null)return;
            for(int i=0;i<5;i++)
            {
                if(samples[i]==null)return;
                if(fingerSkin[i]==null)fingerSkin[i]=new FingerBounds(samples[i]);
                fingerSkin[i].Project(this);
            }
            float Pressure(Vector3 x)=>cosmetic?scene.Hull.SkinDepth(scene.ToLocal.MultiplyPoint3x4(x))*scene.Depth:
                section.SignedOverlap(local.MultiplyPoint3x4(x));
            Vector3 AxisPoint(int digit,Vector3 hit)
            {
                int first=start+Digits+3*digit;
                Vector3 near=p[first];float best=float.MaxValue;
                for(int i=first;i<=first+2;i++)
                {
                    var line=q[i]*(i==first+2?shape.DistalCap[i]:shape.FingerAxis[i]);
                    float t=Mathf.Clamp01(Vector3.Dot(hit-p[i],line)/Mathf.Max(1e-8f,line.sqrMagnitude));
                    var test=p[i]+line*t;float sq=(test-hit).sqrMagnitude;
                    if(sq<best){best=sq;near=test;}
                }
                return near;
            }
            if(cosmetic)ClearOnReceiver(start,f,scene,fingerSkin);
            int changed=0;
            for(int a=0;a<4;a++)
            for(int b=a+1;b<5;b++)
            {
                if(!fingerSkin[a].Touches(fingerSkin[b],out var hit))continue;
                var separation=AxisPoint(a,hit)-AxisPoint(b,hit);
                if(separation.sqrMagnitude<1e-8f)separation=f.Axis;
                float best=float.MaxValue;
                int chosen=-1;var choice=Quaternion.identity;
                void Search(int digit,Vector3 correction)
                {
                    int first=start+Digits+3*digit;
                    if(!shape.CanBend[first] || (first==Digits && HasOuterThumb(f)))return;
                    var skin=fingerSkin[digit];
                    var ray=(hit-p[first]).normalized;
                    var x=Vector3.Cross(ray,correction.normalized);
                    if(x.sqrMagnitude<.001f)x=Vector3.Cross(ray,f.Axis);
                    if(x.sqrMagnitude<.001f)return;
                    x.Normalize();
                    var y=Vector3.Cross(ray,x);
                    var palm=Quaternion.Inverse(q[start+Wrist]*shape.DigitFrame[first]);
                    var basis=q[first]*shape.DigitFrame[first];
                    var q0=q[first];var q1=q[first+1];var q2=q[first+2];
                    var p1=p[first+1];var p2=p[first+2];
                    float before=-.015f;
                    for(int i=0;i<skin.V.Length;i++)before=Mathf.Max(before,Pressure(skin.V[i]));
                    float allowed=Mathf.Max(.00115f,before+.00018f);
                    for(int radius=1;radius<=20;radius+=radius<6?1:2)
                    {
                        float penalty=radius*radius*(digit==0?1.1f:1f);
                        if(penalty>=best)break;
                        for(int k=0;k<7;k++)
                        {
                            float angle=((k+1)/2)*(k%2==1?1:-1)*.59f;
                            var axis=x*Mathf.Cos(angle)+y*Mathf.Sin(angle);
                            var turn=Quaternion.AngleAxis(radius,axis);
                            if(digit!=0)
                            {
                                var dir=palm*(turn*basis);
                                if(OutsideKnuckleLimits(dir,digit))continue;
                            }
                            q[first]=turn*q0;q[first+1]=turn*q1;q[first+2]=turn*q2;
                            p[first+1]=p[first]+turn*(p1-p[first]);p[first+2]=p[first]+turn*(p2-p[first]);
                            skin.Project(this);
                            bool free=true;
                            for(int i=0;i<5;i++)
                                if(i!=digit && skin.Touches(fingerSkin[i],out _)){free=false;break;}
                            if(!free)continue;
                            float peak=-.015f;
                            for(int i=0;i<skin.V.Length && peak<=allowed;i++)
                                peak=Mathf.Max(peak,Pressure(skin.V[i]));
                            if(peak>allowed)continue;
                            float gap=Mathf.Clamp(before-peak-.001f,0,.01f);
                            float cost=penalty+Mathf.Max(0,peak)*Mathf.Max(0,peak)*7e6f+gap*gap*1e6f;
                            if(cost<best){best=cost;choice=turn;chosen=digit;}
                        }
                    }
                    q[first]=q0;q[first+1]=q1;q[first+2]=q2;
                    p[first+1]=p1;p[first+2]=p2;
                    skin.Project(this);
                }
                Search(a,separation);
                Search(b,-separation);
                if(chosen<0)continue;
                int index=start+Digits+chosen*3;
                for(int i=index;i<=index+2;i++)q[i]=choice*q[i];
                RebuildFingers(start);
                for(int i=0;i<5;i++)fingerSkin[i].Project(this);
                if(++changed>=4)return;
            }
        }


        // The pose is acquired in the visible model's frame. A finger-only
        // correction cannot remove a seam of palm inside a thicker receiver.
        // All candidate offsets are rigid. Keep knuckles, cloth holes and
        // finger length together, and seat the digits after this test.
        private readonly Vector3[] palmTests=new Vector3[320];
        private void SeatDisplayPalm(int start,HandSurface f,HandEnvelope.Contact map)
        {
            if(map.Hull==null)return;
            var skin=shape.PalmSkin[start/SideCount];
            if(skin==null || skin.Length==0)return;
            int count=0;
            float peak=-.2f;
            int step=Mathf.Max(1,(skin.Length+255)/256);
            var fixedSamples=palmTests;
            for(int i=0;i<skin.Length;i++)
            {
                var point=ProbePosition(skin[i]);
                float d=map.Hull.SkinDepth(map.ToLocal.MultiplyPoint3x4(point))*map.Depth;
                peak=Mathf.Max(peak,d);
                if((i%step==0 || d>.0008f) && count<fixedSamples.Length)
                    fixedSamples[count++]=point;
            }
            if(count==0 || peak<.0012f)return;
            var side=start==0?-f.Right:f.Right;
            var normal=f.Column?f.Across:f.Axis;
            var up=f.Column?f.Axis:f.Across;
            var winner=Vector3.zero;
            float best=float.MaxValue;
            void Try(Vector3 offset)
            {
                float cost=.063f*offset.sqrMagnitude;
                if(cost>=best)return;
                float pressure=0,sum=0;
                for(int j=0;j<count;j++)
                {
                    float d=map.Hull.SkinDepth(map.ToLocal.MultiplyPoint3x4(fixedSamples[j]+offset))*map.Depth;
                    float extra=Mathf.Max(0,d-.00048f);
                    pressure=Mathf.Max(pressure,extra);
                    sum+=extra*extra;
                    if(cost+pressure*pressure>=best)return;
                }
                cost+=pressure*pressure+3.6f*sum/count;
                if(cost>=best)return;
                best=cost;winner=offset;
            }
            Try(Vector3.zero);
            for(float stride=.0055f;stride>.0006f;stride*=.5f)
            {
                var current=winner;
                for(int x=-1;x<=1;x++)
                for(int y=-1;y<=1;y++)
                for(int z=-1;z<=1;z++)
                {
                    if(x==0 && y==0 && z==0)continue;
                    var offset=current+stride*(x*side+y*normal+z*up);
                    if(offset.sqrMagnitude>.000073f || Vector3.Dot(offset,side)<-.0035f)continue;
                    Try(offset);
                }
            }
            if(winner.sqrMagnitude<.00000016f)return;
            for(int i=start+Wrist;i<start+SideCount;i++)p[i]+=winner;
            for(int first=start+Digits;first<start+SideCount;first+=3)
            {
                if(first==Digits && HasOuterThumb(f))continue;
                var pad=p[first+2]+q[first+2]*shape.DistalCap[first+2]*.55f;
                Turn(first,first+2,pad,-winner*.76f,6.8f);
            }
            ConstrainDigits(start);
        }

        private void ClearOnReceiver(int start,HandSurface f,HandEnvelope.Contact map,FingerBounds[] skin)
        {
            if(map.Hull==null)return;
            float Pressure(Vector3 point)
            {
                float h=map.Hull.SkinDepth(map.ToLocal.MultiplyPoint3x4(point))*map.Depth;
                if(start==0 && f.Length>.001f)h=Mathf.Max(h,map.Inside(point));
                return h;
            }
            for(int digit=0;digit<5;digit++)
            {
                int first=start+Digits+digit*3;
                if(!shape.CanBend[first] || first==Digits && HasOuterThumb(f))continue;
                var target=skin[digit];
                var pt=target.V;
                float initial=-1;
                for(int i=0;i<pt.Length;i++)initial=Mathf.Max(initial,Pressure(pt[i]));
                if(initial<.00124f)continue;
                var pivot=p[first];
                var reach=(p[first+2]+q[first+2]*shape.DistalCap[first+2]-pivot).normalized;
                var up=f.Column?f.Axis:f.Across;
                var across=Vector3.Cross(reach,up);
                if(across.sqrMagnitude<.025f)across=Vector3.Cross(reach,f.Right);
                if(across.sqrMagnitude<.002f)continue;
                across.Normalize();
                var lateral=Vector3.Cross(across,reach);
                var home=Quaternion.Inverse(q[start+Wrist]*shape.DigitFrame[first]);
                var basis=q[first]*shape.DigitFrame[first];
                var q0=q[first];var q1=q[first+1];var q2=q[first+2];
                var p1=p[first+1]-pivot;var p2=p[first+2]-pivot;
                var choice=Quaternion.identity;
                float best=(initial-.00055f)*(initial-.00055f);
                float span=digit==0?11f:digit==1?17f:13f;
                var centre=Vector2.zero;
                void Try(float x,float y)
                {
                    float amount=x*x+y*y;
                    float error=amount*3e-9f;
                    if(amount>span*span || error>=best || amount<.1f)return;
                    var turn=Quaternion.AngleAxis(x,across)*Quaternion.AngleAxis(y,lateral);
                    if(digit!=0 && OutsideKnuckleLimits(home*(turn*basis),digit))return;
                    q[first]=turn*q0;q[first+1]=turn*q1;q[first+2]=turn*q2;
                    p[first+1]=pivot+turn*p1;p[first+2]=pivot+turn*p2;
                    float peak=-.02f;
                    for(int i=0;i<pt.Length;i++)
                    {
                        var pos=ProbePosition(target.Skin.Points[i]);
                        peak=Mathf.Max(peak,Pressure(pos));
                        float h=Mathf.Max(0,peak-.00055f);
                        if(error+h*h>=best)return;
                    }
                    float residual=Mathf.Max(0,peak-.00055f);
                    error+=residual*residual;
                    float gap=Mathf.Max(0,-peak-.00135f);
                    error+=.16f*gap*gap;
                    if(error>=best)return;
                    target.Project(this);
                    for(int j=0;j<5;j++)
                        if(j!=digit && target.Touches(skin[j],out _))return;
                    best=error;choice=turn;centre=new Vector2(x,y);
                }
                for(int i=-2;i<=2;i++)
                for(int j=-2;j<=2;j++)Try(i*.48f*span,j*.48f*span);
                for(float step=.24f*span;step>=.45f;step*=.5f)
                {
                    var mid=centre;
                    for(int i=-1;i<=1;i++)
                    for(int j=-1;j<=1;j++)Try(mid.x+i*step,mid.y+j*step);
                }
                q[first]=choice*q0;q[first+1]=choice*q1;q[first+2]=choice*q2;
                p[first+1]=pivot+choice*p1;p[first+2]=pivot+choice*p2;
                target.Project(this);
            }
        }

        private static bool OutsideKnuckleLimits(Quaternion pose,int digit)
        {
            var d=pose*Vector3.forward;
            float curl=Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
            float roll=Mathf.Atan2((pose*Vector3.right).y,(pose*Vector3.up).y)*Mathf.Rad2Deg;
            return curl< -22.9f || curl>102.9f || Mathf.Abs(d.y)>(digit==1?.572f:.499f) || Mathf.Abs(roll)>57.9f;
        }
    }
}
