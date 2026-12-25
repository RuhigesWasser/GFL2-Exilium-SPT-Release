using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal readonly int[] CuffChannel={-1,-1};
        internal readonly bool[] SeparateRim=new bool[2];
        internal bool SupportCuff;
        internal int HemChannel=-1;
        internal struct HemPoint
        {
            internal BoneWeight Skin;
            internal Vector3 Position,Delta;
        }
        internal HemPoint[] InnerHem;

        private sealed partial class PartBuilder
        {
            private int[] welded,component;
            private bool[] separateSleeve,thumbOpening,knitBand,skinBand;
            private readonly bool[] hasOpening=new bool[2];
            private void FindSleeveIslands()
            {
                int n=pos.Count;
                var seen=new Dictionary<Vector3Int,int>();
                component=new int[n];welded=new int[n];
                for(int i=0;i<n;i++)
                {
                    var key=Vector3Int.RoundToInt(pos[i]*100000);
                    if(!seen.TryGetValue(key,out int first))seen.Add(key,first=i);
                    component[i]=welded[i]=first;
                }
                int Find(int v)
                {
                    while(component[v]!=v)
                    {
                        component[v]=component[component[v]];
                        v=component[v];
                    }
                    return v;
                }
                void Join(int i,int j)
                {
                    int a=Find(i),b=Find(j);
                    if(a!=b)component[Math.Max(a,b)]=Math.Min(a,b);
                }
                foreach(var triangles in groups)
                    for(int i=0;i<triangles.Count;i+=3)
                    {
                        Join(triangles[i],triangles[i+1]);Join(triangles[i],triangles[i+2]);
                    }
                var sleeve=new bool[n];var glove=new bool[n];
                for(int i=0;i<n;i++)
                {
                    int id=component[i]=Find(i);
                    int bone=weights[i].boneIndex0%SideCount;
                    sleeve[id]|=bone>=Elbow && bone<Wrist;
                    glove[id]|=bone>=Digits;
                }
                // Some flares touch a glove at the material seam. Track
                // those as a separate shell only if the material spans the
                // forearm and wrist but has no dominant finger weights.
                var shellMaterial=new bool[n];
                foreach(var faces in groups)
                {
                    bool forearm=false,wrist=false,fingers=false;
                    foreach(int i in faces)
                    {
                        int k=weights[i].boneIndex0%SideCount;
                        forearm|=k>=Elbow && k<Wrist;
                        wrist|=k==Wrist;
                        fingers|=k>=Digits;
                    }
                    if(!fingers && forearm && wrist)
                        foreach(int i in faces)shellMaterial[i]=true;
                }
                separateSleeve=new bool[n];
                for(int i=0;i<n;i++)
                    separateSleeve[i]=sleeve[component[i]] &&
                        (!glove[component[i]] || shellMaterial[i]);
                // A mitten can end in a thumb opening. The cloth around it
                // shares proximal thumb weights, including at a stitched edge.
                // Keep that panel distinct from any skin, glove or fingertip
                // on the same UV seam, even when they were exported together.
                thumbOpening=new bool[n];knitBand=new bool[n];skinBand=new bool[n];
                var anchor=new bool[n];var baseThumb=new bool[n];
                var pinned=new bool[n];var fabric=new bool[n];
                for(int j=0;j<groups.Count;j++)
                {
                    string label=Materials[j]?Materials[j].name:"";
                    bool woven=label.IndexOf("cloth",StringComparison.OrdinalIgnoreCase)>=0 ||
                               label.IndexOf("cuff",StringComparison.OrdinalIgnoreCase)>=0 ||
                               label.IndexOf("sleeve",StringComparison.OrdinalIgnoreCase)>=0;
                    bool epidermis=label.IndexOf("skin",StringComparison.OrdinalIgnoreCase)>=0 ||
                                   label.IndexOf("zhijia",StringComparison.OrdinalIgnoreCase)>=0;
                    foreach(int i in groups[j])
                    {
                        int id=component[i],k=weights[i].boneIndex0%SideCount;
                        anchor[id]|=k==Wrist;
                        baseThumb[id]|=k==Digits || k==Digits+1;
                        pinned[id]|=k>=Digits+2 || epidermis;
                        fabric[id]|=woven;
                        knitBand[welded[i]]|=woven && !epidermis;
                        skinBand[welded[i]]|=epidermis;
                    }
                }
                for(int i=0;i<n;i++)
                {
                    int id=component[i];
                    if(sleeve[id] && anchor[id] && baseThumb[id] && fabric[id] && !pinned[id])
                    {
                        thumbOpening[i]=true;
                        hasOpening[weights[i].boneIndex0/SideCount]=true;
                    }
                }
            }
            // Smooth the change of forearm roll along the knitted band.
            // Preserve the original thumb contribution. An ordinary rigid
            // cuff instead uses the separate pivot during contact.
            private void ConditionOpening(FirstPersonHandShape shape)
            {
                for(int side=0;side<2;side++)
                {
                    if(!hasOpening[side])continue;
                    int s=side*SideCount;
                    var wrist=shape.Rest[s+Wrist];
                    var axis=(shape.Rest[s+Elbow]-wrist).normalized;
                    var slots=new int[4];var mass=new float[4];
                    for(int i=0;i<pos.Count;i++)
                    {
                        if(!thumbOpening[i])continue;
                        var w=weights[i];
                        if(w.boneIndex0/SideCount!=side)continue;
                        float u=Vector3.Dot(pos[i]-wrist,axis);
                        if(u<-.019f || u>.054f)continue;
                        slots[0]=w.boneIndex0;slots[1]=w.boneIndex1;slots[2]=w.boneIndex2;slots[3]=w.boneIndex3;
                        mass[0]=w.weight0;mass[1]=w.weight1;mass[2]=w.weight2;mass[3]=w.weight3;
                        float fore=0;
                        int hand=-1,empty=-1,roll=-1;
                        for(int j=0;j<4;j++)
                            if(mass[j]<=.000001f)empty=j;
                            else if(slots[j]==s+Wrist)hand=j;
                            else if(slots[j]>=s+Elbow && slots[j]<s+Wrist){fore+=mass[j];roll=j;}
                        if(hand<0 && roll<0 || (hand<0 || roll<0) && empty<0)continue;
                        if(hand<0){hand=empty;slots[hand]=s+Wrist;mass[hand]=0;}
                        if(roll<0){roll=empty;slots[roll]=s+5;mass[roll]=0;}
                        float sum=fore+mass[hand];
                        float fade=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.019f,.038f,u));
                        float target=Mathf.Lerp(fore,sum*fade,.83f);
                        if(fore<.000001f)mass[roll]=target;
                        else for(int j=0;j<4;j++)
                            if(slots[j]>=s+Elbow && slots[j]<s+Wrist)mass[j]*=target/fore;
                        mass[hand]=sum-target;
                        for(int j=0;j<3;j++)for(int k=j+1;k<4;k++)
                            if(mass[k]>mass[j])
                            {
                                int b=slots[j];slots[j]=slots[k];slots[k]=b;
                                float a=mass[j];mass[j]=mass[k];mass[k]=a;
                            }
                        weights[i]=new BoneWeight{boneIndex0=slots[0],boneIndex1=slots[1],boneIndex2=slots[2],boneIndex3=slots[3],
                            weight0=mass[0],weight1=mass[1],weight2=mass[2],weight3=mass[3]};
                    }
                }
            }

            private struct Edge
            {
                internal int A,B;
                internal float Limit;
            }

            // A view-only compression fold for wide sleeves, made once in
            // character bind space. The hand and glove stay pinned. Only
            // genuine cloth islands can have a mobile thumb opening.
            internal void FoldSleeve(FirstPersonHandShape shape,Mesh mesh,int side)
            {
                float spread=shape.CuffSpread[side];
                bool onlyAtHandle=spread<.08f && !hasOpening[side];
                if(onlyAtHandle && side!=0)return;
                int s=side*SideCount,n=pos.Count;
                var wrist=shape.Rest[s+Wrist];
                var axis=shape.Rest[s+Elbow]-wrist;
                float length=axis.magnitude;
                if(length<.05f)return;
                axis/=length;
                float scale=Mathf.Clamp(Vector3.Distance(shape.Rest[s+11],shape.Rest[s+20])/.048f,.94f,1.18f);
                var inward=Vector3.Cross(shape.Rest[s+14]-wrist,shape.Rest[s+11]-shape.Rest[s+20]).normalized*
                    (side==0?-1:1);
                if(onlyAtHandle)
                {
                    // A dense narrow wrist ornament can outnumber every
                    // vertex on a flared inner hem. Require a real area of
                    // fabric past the palm, not a single hanging vertex.
                    int exposed=0;
                    float edge=Mathf.Max(.039f,.038f*scale);
                    for(int i=0;i<n;i++)
                    {
                        if(welded[i]!=i || !knitBand[i])continue;
                        var w=weights[i];int k=w.boneIndex0;
                        if(k<Elbow || k>Wrist || (!separateSleeve[i] && k!=Wrist) ||
                           Held(w.boneIndex1,w.weight1) || Held(w.boneIndex2,w.weight2) ||
                           Held(w.boneIndex3,w.weight3))continue;
                        var v=pos[i]-wrist;
                        float at=Vector3.Dot(v,axis);
                        if(at<-.052f || at>.041f || Vector3.Dot(v,inward)<edge)continue;
                        if(++exposed>=8)break;
                    }
                    if(exposed<8)return;
                    spread=.64f;
                }
                var amount=new float[n];
                var representative=welded;
                var rim=new float[n];
                var shellCenters=new List<float>();
                var underneath=new List<float>();
                for(int i=0;i<n;i++)
                {
                    int k=weights[i].boneIndex0-s;
                    if(k<Elbow || k>Wrist)continue;
                    var v=pos[i]-wrist;
                    float u=Vector3.Dot(v,axis);
                    if(u>=.119f || u<=-.06f)continue;
                    float r=(v-u*axis).magnitude;
                    if(!separateSleeve[i])
                    {
                        if(k<Wrist && u>.003f && u<.112f)underneath.Add(r);
                        continue;
                    }
                    shellCenters.Add(u);
                    int island=component[i];
                    rim[island]=Mathf.Max(rim[island],Mathf.Clamp(r-.029f*scale,0,.071f));
                }
                // The inner and outer rings can overlap. A thick underlayer
                // on the elbow side needs both layers to travel together.
                shellCenters.Sort();
                underneath.Sort();
                float lining=underneath.Count>16 ? underneath[underneath.Count*85/100] : 0;
                float depth=shellCenters.Count>0?shellCenters[shellCenters.Count/2]:0;
                float thick=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.054f,.068f,lining));
                float overlap=thick*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.017f,.048f,depth));
                var pocket=new bool[n];
                var edges=new List<Edge>();
                bool Held(int bone,float influence) => influence>.00001f && bone>=s+Digits && bone<s+SideCount;
                for(int i=0;i<n;i++)
                {
                    var weight=weights[i];
                    float press=0;
                    int k=weight.boneIndex0-s;
                    if(k>=Elbow && (separateSleeve[i]?k<=Wrist:k<Wrist && thick>0) &&
                       !Held(weight.boneIndex1,weight.weight1) && !Held(weight.boneIndex2,weight.weight2) &&
                       !Held(weight.boneIndex3,weight.weight3))
                    {
                        var v=pos[i]-wrist;
                        float u=Vector3.Dot(v,axis);
                        float influence=Mathf.SmoothStep(0,1,(u+.104f)/.055f)*
                            (1-Mathf.SmoothStep(0,1,(u/length-.23f)/.65f));
                        float border=.024f*scale+.055f*Mathf.Max(0,u);
                        float excess=Mathf.Max(0,(v-u*axis).magnitude-border);
                        press=Mathf.Min(.098f,excess*excess/(.007f*scale+excess));
                        if(separateSleeve[i])
                            press=Mathf.Max(press,rim[component[i]])*influence*(1-.53f*overlap);
                        else
                        {
                            // Only the part of a connected sleeve well beyond
                            // the wrist may gather. Keep all glove vertices.
                            float radial=(v-u*axis).magnitude;
                            press=Mathf.Clamp(radial-.037f*scale,0,.045f)*thick*influence*
                                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.002f,.026f,u));
                        }
                    }
                    if(thumbOpening[i] && k>=Elbow && k<=Digits+1)
                    {
                        // Let only the inside hem retreat under contact. A
                        // long falloff at the side seam avoids a sharp kink
                        // and leaves the outer fabric and all skin unscaled.
                        var v=pos[i]-wrist;
                        float distal=-Vector3.Dot(v,axis);
                        float inset=Vector3.Dot(v,inward);
                        float front=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.034f,.056f,distal));
                        float inner=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.022f,.027f*scale,inset));
                        // Gathering this hem can move the visible thumb
                        // long after the grip was fitted. Pin all phalanges
                        // and taper the fold to zero before the opening.
                        float joint=0;
                        if(Held(weight.boneIndex0,weight.weight0))joint+=weight.weight0;
                        if(Held(weight.boneIndex1,weight.weight1))joint+=weight.weight1;
                        if(Held(weight.boneIndex2,weight.weight2))joint+=weight.weight2;
                        if(Held(weight.boneIndex3,weight.weight3))joint+=weight.weight3;
                        float mobile=k>=Digits?0:1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.015f,.32f,joint));
                        press=.021f*scale*front*Mathf.Lerp(.14f,1,inner)*mobile;
                    }
                    int rep=representative[i];
                    // A single contiguous cuff and glove needs a narrower
                    // fold. Restrict it to the part of a woven inner lip
                    // outside the anatomical palm with no finger influence.
                    if(k==Wrist && knitBand[rep] && !separateSleeve[i] && !thumbOpening[i] &&
                       !Held(weight.boneIndex1,weight.weight1) && !Held(weight.boneIndex2,weight.weight2) &&
                       !Held(weight.boneIndex3,weight.weight3))
                    {
                        var v=pos[i]-wrist;
                        float u=Vector3.Dot(v,axis);
                        float inner=Vector3.Dot(v,inward);
                        float excess=(v-u*axis).magnitude-.023f*scale;
                        float envelope=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.068f,-.042f,u))*
                            Mathf.SmoothStep(0,1,Mathf.InverseLerp(.021f,-.015f,u));
                        float inwardReach=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.017f*scale,.030f*scale,inner));
                        press=Mathf.Clamp(excess,0,.021f)*envelope*inwardReach;
                        pocket[rep]|=press>.00001f;
                    }
                    amount[rep]=rep==i ? press : Mathf.Min(amount[rep],press);
                }
                void Connect(int a,int b)
                {
                    int x=representative[a],y=representative[b];
                    if(x==y || (amount[x]==0 && amount[y]==0))return;
                    float strain=thumbOpening[a] || thumbOpening[b] ? .52f : .86f;
                    edges.Add(new Edge{A=x,B=y,Limit=strain*Vector3.Distance(pos[a],pos[b])});
                }
                foreach(var faces in groups)
                    for(int j=0;j<faces.Count;j+=3)
                    {
                        Connect(faces[j],faces[j+1]);Connect(faces[j+1],faces[j+2]);Connect(faces[j+2],faces[j]);
                    }
                // Bound the relative displacement of adjacent vertices. This
                // also carries the pin at a seam across duplicated UV vertices.
                for(int pass=0;pass<24;pass++)
                {
                    bool changed=false;
                    foreach(var e in edges)
                    {
                        float a=amount[e.A],b=amount[e.B];
                        if(a>b+e.Limit){amount[e.A]=b+e.Limit;changed=true;}
                        else if(b>a+e.Limit){amount[e.B]=a+e.Limit;changed=true;}
                    }
                    if(!changed)break;
                }
                var delta=new Vector3[n];
                float maximum=0;
                float factor=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.64f,spread));
                for(int i=0;i<n;i++)
                {
                    float d=amount[representative[i]]*(thumbOpening[i]?1:factor);
                    if(d<=.000001f)continue;
                    var v=pos[i]-wrist;
                    var radial=Vector3.ProjectOnPlane(v,axis);
                    float tighten=separateSleeve[i]?Mathf.Lerp(.49f,.20f,overlap):.45f;
                    float taper=Mathf.Min(Mathf.Max(0,radial.magnitude-.024f*scale)*.76f,d*tighten);
                    delta[i]=thumbOpening[i]?d*axis:pocket[representative[i]]?
                        d*(.52f*axis-.84f*inward):.87f*d*axis-taper*radial.normalized;
                    maximum=Mathf.Max(d,maximum);
                }
                if(maximum<.002f)return;
                // Identify a sleeve-only fold from its actual output weights.
                // Cloth at a thumb hole can share a material with a full
                // bell sleeve. A material name alone cannot distinguish it.
                bool free=true;
                for(int i=0;i<n && free;i++)
                {
                    if(delta[i].sqrMagnitude<1e-12f)continue;
                    var w=weights[i];
                    if(thumbOpening[i] || Held(w.boneIndex0,w.weight0) || Held(w.boneIndex1,w.weight1) ||
                       Held(w.boneIndex2,w.weight2) || Held(w.boneIndex3,w.weight3) ||
                       skinBand[representative[i]] && w.boneIndex0==s+Wrist)free=false;
                }
                shape.SeparateRim[side]=free;
                var oldSurface=new Vector3[n];var folded=new Vector3[n];
                foreach(var faces in groups)
                    for(int j=0;j<faces.Count;j+=3)
                    {
                        int a=faces[j],b=faces[j+1],c=faces[j+2];
                        var u=pos[b]-pos[a];var v=pos[c]-pos[a];
                        var src=Vector3.Cross(u,v);
                        var dst=Vector3.Cross(u+delta[b]-delta[a],v+delta[c]-delta[a]);
                        oldSurface[a]+=src;oldSurface[b]+=src;oldSurface[c]+=src;
                        folded[a]+=dst;folded[b]+=dst;folded[c]+=dst;
                    }
                for(int i=0;i<n;i++)
                {
                    var turn=Quaternion.identity;
                    if(delta[i].sqrMagnitude>0 && oldSurface[i].sqrMagnitude>1e-12f && folded[i].sqrMagnitude>1e-12f)
                        turn=Quaternion.RotateTowards(Quaternion.identity,
                            Quaternion.FromToRotation(oldSurface[i]*10000,folded[i]*10000),56);
                    oldSurface[i]=turn*normals[i]-normals[i];
                    Vector3 tangent=tangents[i];
                    folded[i]=turn*tangent-tangent;
                }
                if(side==0){heldSleeve=delta;shape.SupportCuff=onlyAtHandle;}
                shape.CuffChannel[side]=mesh.blendShapeCount;
                mesh.AddBlendShapeFrame(side==0?"Wristroom_L":"Wristroom_R",100,delta,oldSurface,folded);
            }
            // The ordinary sleeve fold translates the rim up the arm.
            // A broad, flared inner edge can still touch a long accessory.
            // Give only that fabric an additional radial fold, controlled
            // by the actual post-IK contact in PoseSleeves below.
            internal void BuildHandleHem(FirstPersonHandShape shape,Mesh mesh)
            {
                int n=pos.Count;
                var wrist=shape.Rest[Wrist];
                var axis=(shape.Rest[Elbow]-wrist).normalized;
                var inside=-Vector3.Cross(shape.Rest[14]-wrist,shape.Rest[11]-shape.Rest[20]).normalized;
                bool Eligible(int i)
                {
                    var w=weights[i];
                    // CuffPivot is a remapping of the wrist on fabric only.
                    // Do not discard an entire panel for a partial cuff weight.
                    bool Clear(int k,float f)=>f<=0 || k>=Elbow && k<=Wrist || k==shape.CuffPivot[0];
                    return knitBand[welded[i]] && !skinBand[welded[i]] && !thumbOpening[i] && !frill[i] &&
                        (w.boneIndex0>=Elbow && w.boneIndex0<Wrist || w.boneIndex0==shape.CuffPivot[0]) &&
                        Clear(w.boneIndex1,w.weight1) && Clear(w.boneIndex2,w.weight2) && Clear(w.boneIndex3,w.weight3);
                }
                Vector3 Local(int i)=>pos[i]-wrist+(heldSleeve==null?Vector3.zero:heldSleeve[i]);
                Vector3 Fold(int i)
                {
                    var v=Local(i);
                    float t=Vector3.Dot(v,axis);
                    if(t<-.043f || t>.123f)return default;
                    var radial=v-t*axis;
                    float reach=radial.magnitude;
                    if(reach<.046f)return default;
                    float facing=Vector3.Dot(radial,inside);
                    float press=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.016f,.043f,facing));
                    float edge=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.043f,-.009f,t))*
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(.123f,.038f,t));
                    float move=Mathf.Min(.025f,(reach-.046f)*.82f);
                    return -radial*(press*edge*move/reach);
                }
                bool any=false;
                for(int i=0;i<n;i++)if(Eligible(i) && Fold(i).sqrMagnitude>.000081f){any=true;break;}
                if(!any)return;
                var delta=new Vector3[n];
                for(int i=0;i<n;i++)
                {
                    int root=welded[i];
                    if(!Eligible(i)){delta[root]=default;continue;}
                    var move=Fold(i);
                    if(i==root || move.sqrMagnitude<delta[root].sqrMagnitude)delta[root]=move;
                }
                // Limit the relative displacement across an edge and pin
                // welded seams to the most restrictive adjacent material.
                bool changed=false;
                void Pair(int a,int b)
                {
                    var x=welded[a];var y=welded[b];
                    var diff=delta[x]-delta[y];float sq=diff.sqrMagnitude;
                    if(sq<1e-10f)return;
                    float limit=Vector3.Distance(pos[a],pos[b])*.69f;
                    if(sq<=limit*limit+.000000001f)return;
                    if(delta[x].sqrMagnitude>delta[y].sqrMagnitude)delta[x]=delta[y]+diff.normalized*limit;
                    else delta[y]=delta[x]-diff.normalized*limit;
                    changed=true;
                }
                for(int pass=0;pass<10;pass++)
                {
                    changed=false;
                    foreach(var faces in groups)
                    for(int j=0;j<faces.Count;j+=3)
                    {
                        Pair(faces[j],faces[j+1]);Pair(faces[j+1],faces[j+2]);Pair(faces[j+2],faces[j]);
                    }
                    if(!changed)break;
                }
                var points=new List<HemPoint>();
                for(int i=0;i<n;i++)
                {
                    delta[i]=delta[welded[i]];
                    if(welded[i]!=i || delta[i].sqrMagnitude<.000001f)continue;
                    points.Add(new HemPoint{Skin=weights[i],Position=Local(i)+wrist,Delta=delta[i]});
                }
                if(points.Count==0)return;
                shape.HemChannel=mesh.blendShapeCount;shape.InnerHem=points.ToArray();
                mesh.AddBlendShapeFrame("SupportHem_L",100,delta,null,null);
            }
        }
    }
    internal sealed partial class FirstPersonHandPose
    {
        private float hemWeight,hemStart;
        private int hemTick=-1;
        private void FitHandleHem(SkinnedMeshRenderer renderer)
        {
            if(hemTick!=Time.frameCount){hemStart=hemWeight;hemTick=Time.frameCount;}
            float contact=0;
            var section=sections[0];
            if(activeArt==null && targetArt[0]==null && targets[0].Column && !targets[0].Paired &&
               confidence[0]>.05f && section!=null && section.HasTravel && nativePivots[0])
            {
                var sample=section.CoordinatesIn(nativePivots[0]);
                foreach(var v in shape.InnerHem)
                {
                    Vector3 center=default,fold=default;
                    void Add(int k,float weight)
                    {
                        if(weight<=0)return;
                        bool cuff=k==shape.CuffPivot[0];
                        var rotation=cuff?Palette[k].rotation:q[k];
                        var origin=cuff?Palette[k].position:p[k];
                        center+=weight*(origin+rotation*(v.Position-shape.Rest[cuff?FirstPersonHandShape.Wrist:k]));
                        fold+=weight*(rotation*v.Delta);
                    }
                    var w=v.Skin;
                    Add(w.boneIndex0,w.weight0);Add(w.boneIndex1,w.weight1);
                    Add(w.boneIndex2,w.weight2);Add(w.boneIndex3,w.weight3);
                    var point=sample.MultiplyPoint3x4(center);
                    float hit=section.SignedOverlap(point);
                    if(hit<.00025f)continue;
                    var move=sample.MultiplyVector(fold);
                    if(move.x>-.0005f)continue;
                    contact=Mathf.Max(contact,Mathf.Clamp01((hit+2*Mathf.Max(0,point.x)+.001f)/-move.x));
                }
                contact*=Mathf.SmoothStep(0,1,confidence[0])*(1-lastGestureBlend)*section.Blend;
            }
            hemWeight=Mathf.MoveTowards(hemStart,contact,HandStep*8f);
            if(Mathf.Abs(renderer.GetBlendShapeWeight(shape.HemChannel)-100*hemWeight)>.01f)
                renderer.SetBlendShapeWeight(shape.HemChannel,100*hemWeight);
        }
        internal void PoseSleeves(SkinnedMeshRenderer renderer)
        {
            if((shape.CuffChannel[0]<0 && shape.CuffChannel[1]<0 && shape.HemChannel<0) ||
               !renderer || renderer.sharedMesh!=shape.Mesh)return;
            if(shape.HemChannel>=0)FitHandleHem(renderer);
            for(int i=0;i<2;i++)
            {
                int channel=shape.CuffChannel[i];
                if(channel<0)continue;
                float weight=Mathf.SmoothStep(0,1,confidence[i]);
                if(i==0)
                {
                    weight*=1-lastGestureBlend;
                    if(shape.SupportCuff && (activeArt!=null || targetArt[0]!=null ||
                       !targets[0].Column || targets[0].Paired))weight=0;
                }
                // A cuff may gather along the forearm independently. Preserve
                // the calibrated glove and its thumb opening in a paired grip.
                if(targets[i].Paired && HasTwoHandFit() &&
                   (!shape.SeparateRim[i] || shape.CuffPivot[i]<FirstPersonHandShape.Total))weight=0;
                float percent=weight*100;
                if(Mathf.Abs(renderer.GetBlendShapeWeight(channel)-percent)>.01f)
                    renderer.SetBlendShapeWeight(channel,percent);
            }
        }
    }
}
