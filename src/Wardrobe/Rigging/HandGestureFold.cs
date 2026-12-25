using System.Collections.Generic;
using EFT;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        // Reuse the visible left-hand surfaces in the gesture solver and
        // for the final thumb/index clearance check on a raised contact.
        internal sealed class FoldMesh
        {
            internal SurfacePoint[] Vertices;
            internal int[] Palm, Fingers, Pinch, ThumbFaces, IndexFaces;
            internal readonly int[][] Tips=new int[5][];
            internal FoldMesh(List<Vector3> pos,List<BoneWeight> weights,List<List<int>> parts,bool[] cloth)
            {
                var tips=new List<int>[5];
                for(int i=0;i<5;i++)tips[i]=new List<int>();
                var map=new int[pos.Count];
                var points=new List<SurfacePoint>();
                var palm=new List<int>();var fingers=new List<int>();
                var thumb=new List<int>();var index=new List<int>();var pinch=new List<int>();
                bool Valid(int bone,float w)=>w<.000001f || (bone>=Wrist && bone<SideCount);
                for(int i=0;i<map.Length;i++)
                {
                    var w=weights[i];int k=w.boneIndex0;
                    map[i]=-1;
                    if(k<Wrist || k>=SideCount || cloth[i] ||
                       !Valid(w.boneIndex1,w.weight1) || !Valid(w.boneIndex2,w.weight2) || !Valid(w.boneIndex3,w.weight3))continue;
                    if(k==9 || k==8 && w.weight0>=.75f)continue;
                    if(k>=Digits && (k-Digits)%3==2 && w.weight0>.63f &&
                        tips[(k-10)/3].Count<512)
                        tips[(k-10)/3].Add(points.Count);
                    if(k==10 || k==13)pinch.Add(points.Count);
                    map[i]=points.Count;
                    points.Add(new SurfacePoint{Local=pos[i],Weight=w});
                }
                int Part(int i)
                {
                    if(map[i]<0)return -1;
                    var w=weights[i];int k=w.boneIndex0;
                    return k==Wrist || k==Digits && w.weight0<.75f?0:k>=11?1:-1;
                }
                foreach(var idx in parts)
                    for(int i=0;i<idx.Count;i+=3)
                    {
                        int a=idx[i],b=idx[i+1],c=idx[i+2],kind=Part(a);
                        int k=weights[a].boneIndex0;
                        if((k==10 || k==13) && weights[b].boneIndex0==k && weights[c].boneIndex0==k &&
                           map[a]>=0 && map[b]>=0 && map[c]>=0)
                        {
                            var cap=k==10?thumb:index;
                            cap.Add(map[a]);cap.Add(map[b]);cap.Add(map[c]);
                        }
                        if(kind<0 || kind!=Part(b) || kind!=Part(c))continue;
                        var t=kind==0?palm:fingers;
                        t.Add(map[a]);t.Add(map[b]);t.Add(map[c]);
                    }
                for(int i=0;i<5;i++)Tips[i]=tips[i].ToArray();
                Pinch=pinch.ToArray();ThumbFaces=thumb.ToArray();IndexFaces=index.ToArray();
                Palm=palm.ToArray();Fingers=fingers.ToArray();Vertices=points.ToArray();
            }
        }
        internal FoldMesh Fold;
    }

    internal sealed partial class FirstPersonHandPose
    {
        private Vector3[] foldSpace;
        private readonly Matrix4x4[] foldPalette=new Matrix4x4[SideCount];
        private Quaternion foldFrameRotation;
        private void PrepareFoldMatrix(int k)
        {
            var r=foldFrameRotation*q[k];
            var t=foldFrameRotation*(p[k]-p[Wrist])-r*shape.Rest[k];
            foldPalette[k]=Matrix4x4.TRS(t,r,Vector3.one);
        }
        private Vector3 FoldPosition(int index)
        {
            var point=shape.Fold.Vertices[index];
            var w=point.Weight;
            var v=foldPalette[w.boneIndex0].MultiplyPoint3x4(point.Local);
            if(w.weight0>.999999f)return v;
            v*=w.weight0;
            if(w.weight1>0)v+=foldPalette[w.boneIndex1].MultiplyPoint3x4(point.Local)*w.weight1;
            if(w.weight2>0)v+=foldPalette[w.boneIndex2].MultiplyPoint3x4(point.Local)*w.weight2;
            if(w.weight3>0)v+=foldPalette[w.boneIndex3].MultiplyPoint3x4(point.Local)*w.weight3;
            return v;
        }
        // Rotate through the arc that closes the normal distance. Projecting
        // a translation onto a nearly straight finger leaves a persistent gap.
        private void FoldContact(int first,int end,Vector3 point,Vector3 normal,float travel,float limit)
        {
            var lever=point-p[first];
            var axis=Vector3.Cross(lever,normal);
            if(axis.sqrMagnitude<.000001f)return;
            float height=Vector3.Dot(lever,normal),r=lever.magnitude;
            float arc=Mathf.Asin(Mathf.Clamp((height+travel)/r,-1,1))-Mathf.Asin(Mathf.Clamp(height/r,-1,1));
            var rotation=Quaternion.AngleAxis(Mathf.Clamp(arc*Mathf.Rad2Deg,-limit,limit),axis.normalized);
            for(int k=first;k<=end;k++)
            {
                q[k]=rotation*q[k];
                PrepareFoldMatrix(k);
                if(k<end)p[k+1]=p[k]+q[k]*shape.FingerAxis[k];
            }
        }
        // Bucket the projected tip samples so dense armoured gloves need
        // only a few barycentric tests for each nearby triangle.
        private const int FoldCells=10;
        private readonly int[] foldHeads=new int[FoldCells*FoldCells];
        private readonly int[] foldNext=new int[512];
        private float FoldDistance(int finger,out Vector3 spot,int[] faces=null,bool flip=false)
        {
            var mesh=shape.Fold;
            var indices=mesh.Tips[finger];
            int anchor=-1;
            float gap=.026f;
            float lowX=1,lowY=1,highX=-1,highY=-1;
            spot=default;
            if(indices.Length<3)return gap;
            foreach(int i in indices)
            {
                var v=foldSpace[i]=FoldPosition(i);
                lowX=Mathf.Min(lowX,v.x);lowY=Mathf.Min(lowY,v.y);
                highX=Mathf.Max(highX,v.x);highY=Mathf.Max(highY,v.y);
            }
            float sx=(FoldCells-.001f)/Mathf.Max(.0001f,highX-lowX);
            float sy=(FoldCells-.001f)/Mathf.Max(.0001f,highY-lowY);
            for(int i=0;i<foldHeads.Length;i++)foldHeads[i]=-1;
            for(int i=0;i<indices.Length;i++)
            {
                var v=foldSpace[indices[i]];
                int cell=(int)((v.x-lowX)*sx)+FoldCells*(int)((v.y-lowY)*sy);
                foldNext[i]=foldHeads[cell];foldHeads[cell]=i;
            }
            var tris=faces??(finger==0?mesh.Fingers:mesh.Palm);
            for(int f=0;f<tris.Length;f+=3)
            {
                var a=foldSpace[tris[f]];var b=foldSpace[tris[f+1]];var c=foldSpace[tris[f+2]];
                if(a.x<lowX && b.x<lowX && c.x<lowX || a.x>highX && b.x>highX && c.x>highX ||
                   a.y<lowY && b.y<lowY && c.y<lowY || a.y>highY && b.y>highY && c.y>highY)continue;
                int x0=(int)((Mathf.Min(a.x,Mathf.Min(b.x,c.x))-lowX)*sx);
                int y0=(int)((Mathf.Min(a.y,Mathf.Min(b.y,c.y))-lowY)*sy);
                int x1=(int)((Mathf.Max(a.x,Mathf.Max(b.x,c.x))-lowX)*sx);
                int y1=(int)((Mathf.Max(a.y,Mathf.Max(b.y,c.y))-lowY)*sy);
                if(x0<0)x0=0;if(y0<0)y0=0;
                if(x1>=FoldCells)x1=FoldCells-1;if(y1>=FoldCells)y1=FoldCells-1;
                b-=a;c-=a;
                float det=b.x*c.y-b.y*c.x;
                if(Mathf.Abs(det)<1e-8f)continue;
                float inv=1f/det;
                for(int row=y0;row<=y1;row++)
                for(int col=x0;col<=x1;col++)
                for(int i=foldHeads[row*FoldCells+col];i>=0;i=foldNext[i])
                {
                    int id=indices[i];
                    var point=foldSpace[id];
                    float x=point.x-a.x,y=point.y-a.y;
                    float t=(x*c.y-y*c.x)*inv;
                    if(t<0 || t>1)continue;
                    float u=(b.x*y-b.y*x)*inv;
                    if(u<0 || t+u>1)continue;
                    float d=point.z-a.z-t*b.z-u*c.z;
                    if(flip)d=-d;
                    if(d<gap && d>-.018f){gap=d;anchor=id;}
                }
            }
            if(anchor>=0)spot=ProbePosition(mesh.Vertices[anchor]);
            return gap;
        }
        // A single convex separation plane overestimates contact at armour
        // seams. Check both distal surfaces in the closing direction. The
        // existing pose stays unchanged if there is already a small gap.
        private void RefinePinch(float weight)
        {
            var mesh=shape.Fold;
            if(weight<.85f || mesh==null || mesh.ThumbFaces.Length==0 || mesh.IndexFaces.Length==0)return;
            var dir=(p[10]+q[10]*shape.ThumbCenter)-(p[13]+q[13]*shape.IndexCenter);
            if(dir.sqrMagnitude>.0015f || dir.sqrMagnitude<1e-8f)return;
            var axis=dir.normalized;
            var up=Vector3.Cross(axis,p[11]-p[8]);
            if(up.sqrMagnitude<1e-8f)return;
            if(foldSpace==null)foldSpace=new Vector3[mesh.Vertices.Length];
            foldFrameRotation=Quaternion.Inverse(Quaternion.LookRotation(axis,up));
            for(int j=Wrist;j<SideCount;j++)PrepareFoldMatrix(j);
            foreach(int i in mesh.Pinch)foldSpace[i]=FoldPosition(i);
            float a=FoldDistance(0,out var first,mesh.IndexFaces);
            float b=FoldDistance(1,out var second,mesh.ThumbFaces,true);
            float d=Mathf.Min(a,b);
            if(d>.0038f || d<-.0028f || (d>=.00011f && d<=.00060f))return;
            float fade=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.0024f,.0038f,d));
            float travel=Mathf.Clamp(d-.00034f,-.0018f,.002f)*.47f*weight*fade;
            var pivot=a<b?first:second;
            FoldContact(8,10,pivot,axis,-travel,1.25f);
            FoldContact(11,13,pivot,axis,travel,1.25f);
        }

        // Skin queries are local to a hand. Carry only the small joint
        // correction across frames. The host animation is still sampled
        // every frame, even when a closed fist is held motionless.
        private void ClearTouchingTips(HandSurface frame)
        {
            var mesh=shape.Fold;
            if(mesh==null || mesh.ThumbFaces.Length==0 || mesh.IndexFaces.Length==0)return;
            var direction=(p[10]+q[10]*shape.ThumbCenter)-(p[13]+q[13]*shape.IndexCenter);
            if(direction.sqrMagnitude>.0025f)return;
            var away=(-frame.Axis+.52f*frame.Across+.09f*frame.Right).normalized;
            var normal=(.52f*away+.48f*direction.normalized).normalized;
            if(normal.sqrMagnitude<.9f || Vector3.Cross(normal,frame.Across).sqrMagnitude<.001f)return;
            if(foldSpace==null)foldSpace=new Vector3[mesh.Vertices.Length];
            foldFrameRotation=Quaternion.Inverse(Quaternion.LookRotation(normal,frame.Across));
            for(int j=Wrist;j<SideCount;j++)PrepareFoldMatrix(j);
            // The two fingertips are actual skinned surfaces, including
            // seams, nails and padding. A distance between bone centres
            // can miss a crossing by several millimetres on thick gloves.
            for(int pass=0;pass<3;pass++)
            {
                foreach(int i in mesh.Pinch)foldSpace[i]=FoldPosition(i);
                float a=FoldDistance(0,out _,mesh.IndexFaces);
                float b=FoldDistance(1,out _,mesh.ThumbFaces,true);
                float d=Mathf.Min(a,b);
                if(d>.00028f)return;
                var nail=q[10];
                FoldContact(8,10,p[10],normal,Mathf.Min(.009f,.00060f-d),pass==0?10:6);
                // Move the end joint, retaining the angle of the nail.
                q[10]=nail;
                PrepareFoldMatrix(10);
            }
        }

        private readonly Quaternion[] foldPose=new Quaternion[SideCount];
        private readonly Quaternion[] foldReading=new Quaternion[SideCount];
        private readonly Quaternion[] foldTarget=new Quaternion[SideCount];
        private readonly Quaternion[] foldTurn=new Quaternion[SideCount];
        private int foldFrame=-5;
        private float nextFoldTest,lastFoldWeight;
        private EInteraction foldAction;
        private void SettleFist(float weight,Vector3 inward)
        {
            var mesh=shape.Fold;
            if(mesh==null || weight<.01f)return;
            bool scissors=gesture==EInteraction.ScissorGesture;
            if(!scissors && gesture!=EInteraction.RockGesture && gesture!=EInteraction.PaperGesture &&
               gesture!=EInteraction.HoldGesture)return;
            if(foldFrame!=Time.frameCount)
            {
                bool fresh=foldFrame!=Time.frameCount-1 || gesture!=foldAction;
                foldAction=gesture;
                foldFrame=Time.frameCount;
                var inv=Quaternion.Inverse(q[Wrist]);
                bool changed=fresh || Mathf.Abs(lastFoldWeight-weight)>.035f;
                if(!changed && Time.unscaledTime>=nextFoldTest)
                    for(int i=Digits;i<SideCount;i++)
                    {
                        if(Mathf.Abs(Quaternion.Dot(foldReading[i],inv*q[i]))>.999992f)continue;
                        changed=true;break;
                    }
                if(changed && (fresh || Time.unscaledTime>=nextFoldTest))
                {
                    for(int i=Digits;i<SideCount;i++)
                    {
                        foldPose[i]=q[i];
                        foldReading[i]=inv*q[i];
                    }
                    ApplyFoldSample(mesh,scissors,weight,inward);
                    for(int i=Digits;i<SideCount;i++)
                    {
                        foldTarget[i]=Quaternion.Inverse(foldPose[i])*q[i];
                        q[i]=foldPose[i];
                    }
                    lastFoldWeight=weight;
                    nextFoldTest=Time.unscaledTime+.025f;
                }
                float limit=185f*PoseStep;
                for(int i=Digits;i<SideCount;i++)
                    foldTurn[i]=Quaternion.RotateTowards(fresh?Quaternion.identity:foldTurn[i],foldTarget[i],limit);
            }
            for(int i=Digits;i<SideCount;i++)q[i]*=foldTurn[i];
            RebuildFingers(0);
        }
        private void ApplyFoldSample(FoldMesh mesh,bool scissors,float weight,Vector3 inward)
        {
            var foldV=(p[14]-p[Wrist]).normalized;
            float curled=0;
            for(int i=14;i<=20;i+=3)
                curled+=Vector3.Dot((p[i+1]-p[i+2]).normalized,foldV);
            float engage=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.34f,.76f,curled/3));
            if(scissors)engage=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.34f,.76f,
                Vector3.Dot((p[18]-p[19]).normalized,foldV)));
            if(engage<.001f)return;
            foldFrameRotation=Quaternion.Inverse(Quaternion.LookRotation(inward,foldV));
            for(int j=Wrist;j<SideCount;j++)PrepareFoldMatrix(j);
            if(foldSpace==null)foldSpace=new Vector3[mesh.Vertices.Length];
            for(int i=0;i<foldSpace.Length;i++)
                if(mesh.Vertices[i].Weight.boneIndex0<=8)foldSpace[i]=FoldPosition(i);
            for(int finger=1;finger<=5;finger++)
            {
                int id=finger%5,end=10+id*3;
                float active=engage*weight;
                if(id!=0)
                {
                    float curl=Vector3.Dot((p[end-1]-p[end]).normalized,foldV);
                    active*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.48f,.82f,curl));
                }
                else
                {
                    for(int i=0;i<foldSpace.Length;i++)
                        if(mesh.Vertices[i].Weight.boneIndex0>=11)foldSpace[i]=FoldPosition(i);
                }
                if(active<.001f)continue;
                for(int pass=0;pass<2;pass++)
                {
                    float gap=FoldDistance(id,out var hit);
                    if(gap>.022f || Mathf.Abs(gap-.0006f)<.00023f)break;
                    float mix=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.013f,.022f,gap));
                    float travel=Mathf.Clamp(.0006f-gap,-.012f,.009f)*active*mix;
                    FoldContact(id==0?8:end-1,end,hit,inward,travel,(pass==0?14f:6f)*active);
                    if(Mathf.Abs(travel)<.0013f)break;
                }
            }
        }
    }
}
