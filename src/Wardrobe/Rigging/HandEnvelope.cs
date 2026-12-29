using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // A small side silhouette of the selected first-person body, sampled once
    // while the source vertices are in CPU memory. Does not retain the mesh.
    internal sealed partial class HandEnvelope
    {
        private const float Step=.008f;
        private const int Columns=124,Rows=57;
        private const float Back=-.50f,Bottom=-.316f;
        private readonly float[] heights=new float[Columns*Rows];
        private Vector3[] scratch;
        // A finer, sided silhouette for the pads. Unlike the elbow sweep it
        // keeps both sides separately. One byte per side is enough here.
        private const int Detail=3;
        private const int NX=Columns*Detail,NY=Rows*Detail;
        private const float Unit=.0006f;
        private readonly byte[] positive=new byte[NX*NY],negative=new byte[NX*NY];
        private byte[] fittingsFront,fittingsBack;
        private bool ownContact;
        private void Record(Vector3 a,Vector3 b,Vector3 c)
        {
            a.x*=Detail;a.y*=Detail;b.x*=Detail;b.y*=Detail;c.x*=Detail;c.y*=Detail;
            int x0=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));
            int x1=Mathf.Min(NX-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
            int y0=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));
            int y1=Mathf.Min(NY-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
            if(x0>x1 || y0>y1)return;
            var ab=b-a;var ac=c-a;
            float det=ab.x*ac.y-ab.y*ac.x;
            if(Mathf.Abs(det)<1e-7f)return;
            float inv=1/det;
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                float u=((x-a.x)*ac.y-(y-a.y)*ac.x)*inv;
                float v=(ab.x*(y-a.y)-ab.y*(x-a.x))*inv;
                if(u<0 || v<0 || u+v>1)continue;
                float z=a.z+ab.z*u+ac.z*v;
                var layer=ownContact ? (z>=0?fittingsFront:fittingsBack) : (z>=0?positive:negative);
                int k=x+y*NX;
                byte d=(byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(z)/Unit),0,255);
                if(layer[k]<d)layer[k]=d;
            }
        }
        private float Sample(Vector3 p,bool includeContact=false)
        {
            float x=(p.x-Back)*(Detail/Step),y=(p.y-Bottom)*(Detail/Step);
            if(x<0 || y<0 || x>=NX-1 || y>=NY-1)return -1;
            int i=(int)x,j=(int)y,k=j*NX+i;
            x-=i;y-=j;
            var map=p.z>=0?positive:negative;
            float a=map[k]+x*(map[k+1]-map[k]);
            float b=map[k+NX]+x*(map[k+NX+1]-map[k+NX]);
            float level=a+y*(b-a);
            if(includeContact && fittingsFront!=null)
            {
                var second=p.z>=0?fittingsFront:fittingsBack;
                a=second[k]+x*(second[k+1]-second[k]);
                b=second[k+NX]+x*(second[k+NX+1]-second[k+NX]);
                level=Mathf.Max(level,a+y*(b-a));
            }
            return level*Unit-Mathf.Abs(p.z);
        }

        internal struct Contact
        {
            internal float Inside(Vector3 world)
            {
                if(Section!=null)return Section.TravelDepth(ToLocal.MultiplyPoint3x4(world));
                if(Hull==null)return 0;
                float overlap=Hull.Sample(ToLocal.MultiplyPoint3x4(world),true)*Depth;
                if(Surface.Length>.001f)
                {
                    var u=Surface.Coordinates(world);
                    float shortSide=Mathf.Min(Surface.Horizontal,Surface.Vertical);
                    float dx=u.x/Surface.Horizontal,dy=u.y/Surface.Vertical;
                    float rim=(1-Mathf.Sqrt(dx*dx+dy*dy))*shortSide;
                    float top=Surface.Length-Mathf.Abs(Vector3.Dot(world-Surface.Center,Surface.Axis));
                    overlap=Mathf.Max(overlap,Mathf.Min(rim,top));
                }
                return Mathf.Max(0,overlap);
            }
            internal HandEnvelope Hull;
            internal NativeHandSection Section;
            internal HandSurface Surface;
            internal bool Active=>Hull!=null || Section!=null && Section.Ready;
            internal Matrix4x4 ToLocal;
            internal bool MotionSpace;
            internal float Depth;
            private float SupportPressure(Vector3 origin,Vector3 direction,float limit)
            {
                if(Surface.Length<=.001f)return 0;
                float z=Vector3.Dot(origin-Surface.Center,Surface.Axis);
                if(Mathf.Abs(z)>=Surface.Length)return 0;
                Vector2 a=Surface.Coordinates(origin);
                Vector2 radius=new Vector2(Surface.Horizontal,Surface.Vertical);
                a.x/=radius.x;a.y/=radius.y;
                if(a.sqrMagnitude>=1)return 0;
                var d=new Vector2(Vector3.Dot(direction,Surface.Right)/radius.x,Vector3.Dot(direction,Surface.Across)/radius.y);
                float along=Vector2.Dot(a,d),len2=d.sqrMagnitude;
                if(len2<.001f)return 0;
                return Mathf.Min(limit,(Mathf.Sqrt(along*along+len2*(1-a.sqrMagnitude))-along)/len2);
            }
            // Distance to the outside face on the free hand's side.
            // Account for an entire fingertip crossing the centre plane.
            internal float Outside(Vector3 world)
            {
                if(Hull==null)return 0;
                var v=ToLocal.MultiplyPoint3x4(world);
                float d=Hull.Sample(v);
                if(d*Depth<.00085f)return 0;
                float side=v.z;
                if(side<0){v.z=0;d=Hull.Sample(v)-side;}
                return Mathf.Clamp(d*Depth,0,.048f);
            }
            internal float Pressure(Vector3 world,Vector3 direction,float limit)
            {
                float support=SupportPressure(world,direction,limit);
                if(Section!=null)return MotionSpace?Section.MovingPressure(ToLocal,world,direction,limit):Section.Pressure(Surface,world,direction,limit);
                var local=ToLocal.MultiplyPoint3x4(world);
                float overlap=Hull.Sample(local);
                if(overlap<.0002f)return support;
                Vector3 step=ToLocal.MultiplyVector(direction);
                if(Mathf.Abs(step.z)*Depth>.998f && step.z*local.z>0)
                    return Mathf.Max(support,Mathf.Min(overlap*Depth,limit));
                float lower=0,upper=limit;
                for(int i=0;i<4;i++)
                {
                    float test=(lower+upper)*.5f;
                    if(Hull.Sample(local+step*test)>0)lower=test;
                    else upper=test;
                }
                return Mathf.Max(support,(lower+upper)*.5f);
            }
        }


        private readonly string bodyMesh;
        private readonly Quaternion undo;
        private bool mainPart;
        internal HandEnvelope(string digest,Quaternion basis)
        {
            bodyMesh=digest;
            undo=Quaternion.Inverse(basis);
        }
        // All contact geometry uses the root's authoring coordinates. A
        // replacement part is authored in its socket space. Build its
        // contribution only if selected and visible in this presentation.
        internal bool BeginPart(string id,Vector3[] vertices,Transform part,Transform root,bool separate)
        {
            mainPart=id==bodyMesh;
            if(!mainPart && !part)return false;
            // The independent contact has a local analytic surface and its
            // own release path. Keep it out of the body's dynamic sweep, or
            // the hand is corrected twice while coming back into position.
            ownContact=separate && !mainPart;
            if(ownContact && fittingsFront==null)
            {
                fittingsFront=new byte[NX*NY];fittingsBack=new byte[NX*NY];
            }
            var local=part && part!=root?root.worldToLocalMatrix*part.localToWorldMatrix:Matrix4x4.identity;
            scratch=new Vector3[vertices.Length];
            for(int i=0;i<vertices.Length;i++)
            {
                var v=undo*local.MultiplyPoint3x4(vertices[i]);
                var g=new Vector3((v.x-Back)/Step,(v.y-Bottom)/Step,Mathf.Clamp(v.z,-.15f,.15f));
                scratch[i]=g;
                if(mainPart)Set(Mathf.RoundToInt(g.x),Mathf.RoundToInt(g.y),g.z);
            }
            return true;
        }
        private void Set(int x,int y,float z)
        {
            if((uint)x>=Columns || (uint)y>=Rows)return;
            int k=y*Columns+x;
            if(z>heights[k])heights[k]=z;
        }
        internal void Add(int[] indices)
        {
            for(int k=0;k<indices.Length;k+=3)
            {
                var a=scratch[indices[k]];var b=scratch[indices[k+1]];var c=scratch[indices[k+2]];
                Record(a,b,c);
                if(!mainPart || a.z<=0 && b.z<=0 && c.z<=0)continue;
                int minX=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));
                int maxX=Mathf.Min(Columns-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
                int minY=Mathf.Max(0,Mathf.CeilToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));
                int maxY=Mathf.Min(Rows-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
                if(minX>maxX || minY>maxY)continue;
                var ab=b-a;var ac=c-a;
                float det=ab.x*ac.y-ab.y*ac.x;
                if(Mathf.Abs(det)<1e-7f)continue;
                for(int y=minY;y<=maxY;y++)
                for(int x=minX;x<=maxX;x++)
                {
                    float u=((x-a.x)*ac.y-(y-a.y)*ac.x)/det;
                    float v=(ab.x*(y-a.y)-ab.y*(x-a.x))/det;
                    if(u>=0 && v>=0 && u+v<=1)Set(x,y,a.z+ab.z*u+ac.z*v);
                }
            }
        }
        internal void Complete(){scratch=null;}
        internal float Height(Vector3 p,Vector3 scale,float radius)
        {
            float peak=0;
            float cx=(p.x-Back)/Step,cy=(p.y-Bottom)/Step;
            float dx=Step*scale.x,dy=Step*scale.y;
            int x0=Mathf.Max(0,Mathf.CeilToInt(cx-radius/dx));
            int x1=Mathf.Min(Columns-1,Mathf.FloorToInt(cx+radius/dx));
            int y0=Mathf.Max(0,Mathf.CeilToInt(cy-radius/dy));
            int y1=Mathf.Min(Rows-1,Mathf.FloorToInt(cy+radius/dy));
            for(int y=y0;y<=y1;y++)
            {
                float dv=(y-cy)*dy;
                float rest=radius*radius-dv*dv;
                for(int x=x0;x<=x1;x++)
                {
                    float height=heights[y*Columns+x];
                    if(height<=.001f)continue;
                    float du=(x-cx)*dx,depth=rest-du*du;
                    if(depth>0)peak=Mathf.Max(peak,height*scale.z+Mathf.Sqrt(depth));
                }
            }
            return peak;
        }
    }

    internal sealed partial class CommanderView
    {
        internal static HandEnvelope BodyEnvelope(string owner)
        {
            return !string.IsNullOrEmpty(owner) && ArtSurfaces.TryGetValue(owner,out var entry) &&
                entry.PrimarySize.x>0 ? new HandEnvelope(entry.Digest,SignatureVisual.ViewerBasis(owner)):null;
        }

        private bool ElbowSpace(out HandEnvelope hull,out Matrix4x4 toModel,out Vector3 scale,bool pairedDigit=false)
        {
            hull=movingLease?movingLease.HandHull:null;
            toModel=default;scale=default;
            if(hull==null || !Root || !FirstPerson || Type==1 && !pairedDigit)return false;
            var t=Root.transform;
            toModel=Matrix4x4.Rotate(Quaternion.Inverse(authorFrame))*t.worldToLocalMatrix;
            scale=new Vector3(t.TransformVector(authorFrame*Vector3.right).magnitude,
                t.TransformVector(authorFrame*Vector3.up).magnitude,t.TransformVector(authorFrame*Vector3.forward).magnitude);
            return scale.x>.10f && scale.y>.10f && scale.z>.10f;
        }
        internal HandEnvelope.Contact TouchMap(bool pairedDigit=false)
        {
            if(!ElbowSpace(out var hull,out var inverse,out var scale,pairedDigit))return default;
            return new HandEnvelope.Contact{Hull=hull,ToLocal=inverse,Depth=scale.z};
        }
        internal float ClearanceYaw(HandSurface patch)
        {
            if(!ElbowSpace(out var hull,out var inv,out var scale))return 0;
            var at=inv.MultiplyPoint3x4(patch.Center);
            float extra=0;
            // Anticipate wide side pieces directly behind the palm. Turn the
            // wrist around the contact rather than translating it off the prop.
            for(int j=0;j<6;j++)
            {
                at.x-=.013f/scale.x;
                float depth=hull.Height(at,scale,.013f);
                extra=Mathf.Max(extra,(depth-.012f)*Mathf.Lerp(1,.70f,j/5f));
            }
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.023f,.045f,extra));
        }
    }
}
