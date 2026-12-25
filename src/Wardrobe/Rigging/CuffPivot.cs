using System;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly int[] CuffPivot={-1,-1};
        internal readonly float[] CuffTakeUp=new float[2];
        internal int PaletteSize=Total;

        private sealed partial class PartBuilder
        {
            // A wide rim can be authored on the wrist even though it belongs
            // to the forearm. Preserve the original bind pose. Only the cuff
            // portion of the wrist weight may follow the forearm when held.
            private void BindCuffPivots(FirstPersonHandShape shape,ref Matrix4x4[] bind)
            {
                shape.PaletteSize=bind.Length;
                for(int side=0;side<2;side++)
                {
                    if(shape.CuffSpread[side]<.12f)continue;
                    int s=SideCount*side,wrist=s+Wrist;
                    var origin=shape.Rest[wrist];
                    var axis=(shape.Rest[s+Elbow]-origin).normalized;
                    float width=Vector3.Distance(shape.Rest[s+11],shape.Rest[s+20]);
                    float scale=Mathf.Clamp(width/.049f,.93f,1.16f);
                    var response=new float[pos.Count];
                    int wide=0;
                    float extremity=0;
                    bool IsFinger(int joint,float value) =>
                        value>.00001f && joint>=s+Digits && joint<s+SideCount;
                    for(int i=0;i<pos.Count;i++)
                    {
                        var w=weights[i];
                        if(thumbOpening[i] || frill[i])continue;
                        if(w.boneIndex0!=wrist && w.boneIndex1!=wrist && w.boneIndex2!=wrist && w.boneIndex3!=wrist)continue;
                        if(IsFinger(w.boneIndex0,w.weight0) || IsFinger(w.boneIndex1,w.weight1) ||
                           IsFinger(w.boneIndex2,w.weight2) || IsFinger(w.boneIndex3,w.weight3))continue;
                        Vector3 v=pos[i]-origin;
                        float u=Vector3.Dot(v,axis);
                        float radius=(v-u*axis).magnitude;
                        if(u>.12f || u<-.08f)continue;
                        // Guard the anatomical palm even on a single continuous
                        // sleeve/hand material. Only the broad outer rim qualifies.
                        float a=separateSleeve[i] ? 1f :
                            Mathf.SmoothStep(0,1,Mathf.InverseLerp(.033f*scale,.056f*scale,radius))*
                            Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.054f,-.016f,u));
                        if(a<.025f)continue;
                        response[i]=a;
                        if(radius>.047f*scale && a>.32f)
                        {
                            wide++;extremity=Mathf.Max(extremity,radius);
                        }
                    }
                    if(wide<8)continue;
                    // A vertex may have no digit weight and still form the
                    // edge of the thumb web. Pin the one-ring of a dominant
                    // digit to the glove, including duplicated UV vertices.
                    var neighbor=new int[pos.Count];
                    void Protect(int point,int source)
                    {
                        if(response[point]<=0)return;
                        var candidate=weights[source];
                        if(candidate.weight0<=.5f || !IsFinger(candidate.boneIndex0,candidate.weight0))return;
                        int id=welded[point],found=neighbor[id]-1;
                        if(found<0 || (pos[point]-pos[source]).sqrMagnitude<(pos[point]-pos[found]).sqrMagnitude)
                            neighbor[id]=source+1;
                    }
                    foreach(var faces in groups)
                        for(int j=0;j<faces.Count;j+=3)
                        {
                            int a=faces[j],b=faces[j+1],c=faces[j+2];
                            Protect(a,b);Protect(a,c);Protect(b,a);Protect(b,c);Protect(c,a);Protect(c,b);
                        }
                    int next=shape.PaletteSize++;
                    shape.CuffPivot[side]=next;
                    shape.CuffTakeUp[side]=Mathf.Clamp((extremity-.047f*scale)*.38f,.003f,.015f);
                    Array.Resize(ref bind,shape.PaletteSize);
                    bind[next]=Matrix4x4.Translate(-origin);
                    for(int i=0;i<pos.Count;i++)
                    {
                        float alpha=response[i];
                        if(alpha<=0)continue;
                        var w=weights[i];
                        float amount=0;
                        int nearby=neighbor[welded[i]]-1;
                        if(nearby>=0 && w.weight3>.00001f)continue;
                        void Transfer(ref int joint,ref float value)
                        {
                            if(joint!=wrist || value<=0)return;
                            if(alpha>=.975f || w.weight3>.00001f)
                            {
                                if(alpha>=.5f)joint=next;
                            }
                            else{amount+=value*alpha;value*=1-alpha;}
                        }
                        int i0=w.boneIndex0,i1=w.boneIndex1,i2=w.boneIndex2,i3=w.boneIndex3;
                        float w0=w.weight0,w1=w.weight1,w2=w.weight2,w3=w.weight3;
                        if(nearby>=0)
                        {
                            // The small intermediate strip follows both sides
                            // instead of shearing between two rigid transforms.
                            float mix=Mathf.Min(.27f,.5f*weights[nearby].weight0);
                            i3=weights[nearby].boneIndex0;
                            w0*=1-mix;w1*=1-mix;w2*=1-mix;w3=mix;
                        }
                        else
                        {
                            Transfer(ref i0,ref w0);Transfer(ref i1,ref w1);
                            Transfer(ref i2,ref w2);Transfer(ref i3,ref w3);
                        }
                        if(amount>0){i3=next;w3=amount;}
                        void Order(ref int a,ref float wa,ref int b,ref float wb)
                        {
                            if(wb<=wa)return;
                            int id=a;a=b;b=id;float v=wa;wa=wb;wb=v;
                        }
                        Order(ref i0,ref w0,ref i1,ref w1);Order(ref i2,ref w2,ref i3,ref w3);
                        Order(ref i0,ref w0,ref i2,ref w2);Order(ref i1,ref w1,ref i3,ref w3);
                        Order(ref i1,ref w1,ref i2,ref w2);
                        weights[i]=new BoneWeight{boneIndex0=i0,boneIndex1=i1,boneIndex2=i2,boneIndex3=i3,
                            weight0=w0,weight1=w1,weight2=w2,weight3=w3};
                    }
                }
            }
        }
    }
    internal sealed partial class FirstPersonHandPose
    {
        private void FollowCuff(int side)
        {
            int id=shape.CuffPivot[side];if(id<0)return;
            int s=side*SideCount,wrist=s+Wrist;
            float amount=Mathf.SmoothStep(0,1,confidence[side]);
            if(side==0)amount*=1-lastGestureBlend;
            var direction=p[s+Elbow]-p[wrist];
            var aligned=Aligned(q[wrist],shape.Rest[s+Elbow]-shape.Rest[wrist],direction);
            var pos=p[wrist]+direction.normalized*(shape.CuffTakeUp[side]*amount);
            Palette[id].SetPositionAndRotation(pos,Quaternion.Slerp(q[wrist],aligned,amount));
        }
    }
}
