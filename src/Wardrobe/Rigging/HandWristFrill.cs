using System;
using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly int[] FrillStart={-1,-1};
        internal readonly float[] FrillSlide=new float[2];
        internal string CuffName(int bone)
        {
            for(int side=0;side<2;side++)
            {
                var start=FrillStart[side];
                if(start>=0 && bone>=start && bone<start+3)
                    return "Cuff_Frill_"+(bone-start)+(side==0?"_L":"_R");
            }
            return bone==CuffPivot[0]?"Cuff_L":"Cuff_R";
        }

        private sealed partial class PartBuilder
        {
            private bool[] frill;
            // Some outfits have an independent flared fabric ring beyond the
            // wrist. Keep its original three influences on a sliding palette
            // so the folds do not shear when the thumb moves.
            private void FindFrill(FirstPersonHandShape shape)
            {
                int n=pos.Count;
                var shell=new HashSet<int>();
                var reject=new HashSet<int>();
                for(int j=0;j<groups.Count;j++)
                {
                    string label=Materials[j]?Materials[j].name:"";
                    bool doubleSided=label.IndexOf("double",StringComparison.OrdinalIgnoreCase)>=0;
                    bool protect=label.IndexOf("skin",StringComparison.OrdinalIgnoreCase)>=0 ||
                                 label.IndexOf("zhijia",StringComparison.OrdinalIgnoreCase)>=0;
                    if(!doubleSided && !protect)continue;
                    foreach(int i in groups[j])
                        if(protect)reject.Add(component[i]);else shell.Add(component[i]);
                }
                frill=new bool[n];
                shell.ExceptWith(reject);
                if(shell.Count==0)return;
                var candidates=new Dictionary<int,List<int>>();
                for(int i=0;i<n;i++)
                {
                    int id=component[i];
                    if(!shell.Contains(id))continue;
                    if(!candidates.TryGetValue(id,out var group))candidates[id]=group=new List<int>();
                    group.Add(i);
                }
                foreach(var g in candidates.Values)
                {
                    if(g.Count<24)continue;
                    int side=weights[g[0]].boneIndex0/SideCount;
                    if(side>1)continue;
                    int s=SideCount*side,wrist=s+Wrist;
                    bool Allowed(int bone,float mass)=>mass<.000001f || bone>=wrist && bone<=wrist+2;
                    var root=shape.Rest[wrist];
                    var axis=(root-shape.Rest[s+Elbow]).normalized;
                    float width=Vector3.Distance(shape.Rest[s+11],shape.Rest[s+20]);
                    float low=1,high=-1,size=0;bool anchored=false,valid=true;
                    foreach(int i in g)
                    {
                        var w=weights[i];
                        if(!Allowed(w.boneIndex0,w.weight0) || !Allowed(w.boneIndex1,w.weight1) ||
                           !Allowed(w.boneIndex2,w.weight2) || !Allowed(w.boneIndex3,w.weight3))
                        {valid=false;break;}
                        anchored|=w.boneIndex0==wrist;
                        var delta=pos[i]-root;
                        float u=Vector3.Dot(delta,axis);
                        low=Mathf.Min(low,u);high=Mathf.Max(high,u);
                        size=Mathf.Max(size,(delta-axis*u).magnitude);
                    }
                    if(!valid || !anchored || low<-.012f || low>.030f || high<.042f || high>.092f || size<width*1.10f)continue;
                    shape.FrillSlide[side]=Mathf.Clamp(.5f*(low+high),.016f,.048f);
                    foreach(int i in g)frill[i]=true;
                }
            }
            private void BindFrill(FirstPersonHandShape shape,ref Matrix4x4[] bind)
            {
                for(int side=0;side<2;side++)
                {
                    if(shape.FrillSlide[side]<=0)continue;
                    int wrist=side*SideCount+Wrist;
                    int next=shape.FrillStart[side]=bind.Length;
                    Array.Resize(ref bind,next+3);
                    for(int k=0;k<3;k++)bind[next+k]=bind[wrist+k];
                    for(int i=0;i<frill.Length;i++)
                    {
                        if(!frill[i])continue;
                        var w=weights[i];
                        if(w.boneIndex0/SideCount!=side)continue;
                        int Copy(int j)=>j>=wrist && j<=wrist+2?next+j-wrist:j;
                        w.boneIndex0=Copy(w.boneIndex0);w.boneIndex1=Copy(w.boneIndex1);
                        w.boneIndex2=Copy(w.boneIndex2);w.boneIndex3=Copy(w.boneIndex3);
                        weights[i]=w;
                    }
                }
                shape.PaletteSize=bind.Length;
            }
        }
    }
    internal sealed partial class FirstPersonHandPose
    {
        private void FollowFrill(int side)
        {
            int start=shape.FrillStart[side];
            if(start<0)return;
            int s=SideCount*side,wrist=s+Wrist;
            float hold=Mathf.SmoothStep(0,1,confidence[side])*(side==0?1-lastGestureBlend:1);
            var axis=q[wrist]*(shape.Rest[s+Elbow]-shape.Rest[wrist]).normalized;
            var bend=Quaternion.FromToRotation(axis,(p[s+Elbow]-p[wrist]).normalized);
            var turn=Quaternion.Slerp(Quaternion.identity,bend,hold*.52f);
            float slide=shape.FrillSlide[side];
            if(targets[side].Paired && targetArt[side]!=null)
                slide*=1+.42f*Mathf.SmoothStep(0,1,raiseMix);
            var move=axis*(hold*slide);
            for(int i=0;i<3;i++)
                Palette[start+i].SetPositionAndRotation(p[wrist]+turn*(p[wrist+i]-p[wrist]+move),turn*q[wrist+i]);
        }
    }
}
