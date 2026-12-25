using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        private sealed partial class PartBuilder
        {
            // One-time weight cleanup. Do not rescale, merge or move any vertices.
            // Transfer forearm roll off the thumb root, then spread discontinuities
            // across short connected edges only. Coincident seams share a solution.
            private void ConditionWeights(int start,Vector3[] rest)
            {
                var nodes=new Dictionary<Vector3Int,int>();
                var index=new int[pos.Count];
                var point=new List<Vector3>();
                var palm=rest[start+Wrist];
                var along=(rest[start+Digits+6]-palm).normalized;
                float breadth=Vector3.Distance(rest[start+Digits+3],rest[start+Digits+12]);
                if(breadth<.01f || along.sqrMagnitude<.5f)return;
                for(int v=0;v<pos.Count;v++)
                {
                    index[v]=-1;
                    var w=weights[v];
                    int k=w.boneIndex0-start;
                    if(k<Elbow || k>=SideCount)continue;
                    bool Same(int id,float amount)=>amount<=0 || id>=start && id<start+SideCount;
                    if(!Same(w.boneIndex1,w.weight1)||!Same(w.boneIndex2,w.weight2)||!Same(w.boneIndex3,w.weight3))continue;
                    if(k<Wrist && (pos[v]-palm).sqrMagnitude>breadth*breadth*3f)continue;
                    var p=Vector3Int.RoundToInt(pos[v]*100000);
                    if(!nodes.TryGetValue(p,out int j))
                    {
                        nodes.Add(p,j=point.Count);
                        point.Add(pos[v]);
                    }
                    index[v]=j;
                }
                int count=point.Count;
                if(count==0)return;
                var a=new float[count*SideCount];
                var b=new float[a.Length];
                var mass=new float[count];
                for(int v=0;v<pos.Count;v++)
                {
                    int j=index[v];
                    if(j<0)continue;
                    var w=weights[v];
                    void Add(int k,float amount){if(amount>0)a[j*SideCount+k-start]+=amount;}
                    Add(w.boneIndex0,w.weight0);Add(w.boneIndex1,w.weight1);
                    Add(w.boneIndex2,w.weight2);Add(w.boneIndex3,w.weight3);
                    mass[j]++;
                }
                for(int j=0;j<count;j++)
                {
                    int k=j*SideCount;
                    float fingers=0;
                    for(int i=0;i<SideCount;i++)
                    {
                        a[k+i]/=mass[j];
                        if(i>=Digits)fingers+=a[k+i];
                    }
                    float longitudinal=Vector3.Dot(point[j]-palm,along)/breadth;
                    float blend=Mathf.SmoothStep(0,1,Mathf.Max((longitudinal+.26f)/.51f,fingers/.12f));
                    for(int i=Elbow;i<Wrist;i++)
                    {
                        float d=a[k+i]*blend;
                        a[k+Wrist]+=d;
                        a[k+i]-=d;
                    }
                    mass[j]=0;
                }
                var edges=new HashSet<long>();
                var links=new List<Link>();
                float radius=Mathf.Clamp(breadth*.14f,.005f,.0085f);
                void LinkEdge(int u,int v)
                {
                    int x=index[u],y=index[v];
                    if(x<0||y<0||x==y)return;
                    if(x>y){var swap=x;x=y;y=swap;}
                    float d2=(point[x]-point[y]).sqrMagnitude;
                    if(d2>=radius*radius || !edges.Add(((long)x<<32)|(uint)y))return;
                    float w=Mathf.Pow(1-Mathf.Sqrt(d2)/radius,1.3f);
                    mass[x]+=w;mass[y]+=w;
                    links.Add(new Link{A=x*SideCount,B=y*SideCount,Weight=w});
                }
                foreach(var tris in groups)
                {
                    for(int j=0;j<tris.Count;j+=3)
                    {
                        LinkEdge(tris[j],tris[j+1]);LinkEdge(tris[j+1],tris[j+2]);LinkEdge(tris[j+2],tris[j]);
                    }
                }
                for(int pass=0;pass<2;pass++)
                {
                    Array.Clear(b,0,b.Length);
                    foreach(var e in links)
                        for(int i=0;i<SideCount;i++)
                        {
                            float change=e.Weight*(a[e.B+i]-a[e.A+i]);
                            b[e.A+i]+=change;b[e.B+i]-=change;
                        }
                    for(int j=0;j<count;j++)
                    {
                        float factor=.55f/Mathf.Max(.75f,mass[j]);
                        for(int i=j*SideCount;i<(j+1)*SideCount;i++)a[i]+=factor*b[i];
                    }
                }
                var conditioned=new BoneWeight[count];
                for(int j=0;j<count;j++)
                {
                    int Take(out float picked)
                    {
                        int best=0,offset=j*SideCount;
                        for(int i=1;i<SideCount;i++)if(a[offset+i]>a[offset+best])best=i;
                        picked=a[offset+best];a[offset+best]=0;
                        return start+best;
                    }
                    int i0=Take(out float w0),i1=Take(out float w1),i2=Take(out float w2),i3=Take(out float w3);
                    float sum=w0+w1+w2+w3;
                    if(sum<.001f)throw new InvalidOperationException("Empty original arm skin weight.");
                    conditioned[j]=new BoneWeight{boneIndex0=i0,boneIndex1=i1,boneIndex2=i2,boneIndex3=i3,
                        weight0=w0/sum,weight1=w1/sum,weight2=w2/sum,weight3=w3/sum};
                }
                for(int v=0;v<pos.Count;v++)if(index[v]>=0)weights[v]=conditioned[index[v]];
            }
            private struct Link{internal int A,B;internal float Weight;}
        }
    }
}
