using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Source-space data shared by users of an outfit. Keep the original view
    // mesh as a fail-safe. Its vertex positions were already retargeted by the
    // old baker and cannot be used as a rest pose for the new hand.
    internal sealed partial class FirstPersonHandShape
    {
        internal const int SideCount=23,Total=46;
        internal const int Shoulder=0,Elbow=2,Wrist=7,Digits=8;
        internal readonly Vector3[] Rest=new Vector3[Total];
        internal readonly string[] SourceNames=new string[Total];
        internal readonly string[] DriverNames=new string[Total];
        internal readonly Quaternion[] FromDriver=new Quaternion[Total];
        internal readonly bool[] Required=new bool[Total];
        internal readonly float[] Along=new float[Total];
        internal Mesh Mesh;
        internal Material[] Materials;
        private static readonly string[] prefixes={
            "Shoulder","ShoulderPart1","Elbow","ElbowPart1","ElbowPart2","ElbowPart3","ElbowPart4","Wrist",
            "ThumbFinger1","ThumbFinger2","ThumbFinger3","IndexFinger1","IndexFinger2","IndexFinger3",
            "MiddleFinger1","MiddleFinger2","MiddleFinger3","RingFinger1","RingFinger2","RingFinger3",
            "PinkyFinger1","PinkyFinger2","PinkyFinger3"};

        internal FirstPersonHandShape(SourceBone[] source,NativeBone[] native,OutfitPart[] parts,Func<int,Material[]> materials)
        {
            var byId=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<source.Length;i++) byId[source[i].Name]=i;
            var joint=new int[source.Length];
            for(int i=0;i<joint.Length;i++)joint[i]=-1;
            for(int s=0;s<2;s++)
            {
                int a=s*SideCount;
                for(int j=0;j<SideCount;j++)
                {
                    int k=a+j;
                    string name=prefixes[j]+(s==0?"_L":"_R");
                    SourceNames[k]=name;
                    Required[k]=j==Shoulder || j==Elbow || j>=Wrist;
                    if(!byId.TryGetValue(name,out int id))
                    {
                        if(Required[k])throw new InvalidDataException("Missing hand joint "+name);
                        continue;
                    }
                    joint[id]=k;
                    var b=source[id];
                    Rest[k]=b.Rest.GetColumn(3);
                    if(b.Driver<0 || b.Driver>=native.Length)
                    {
                        if(Required[k])throw new InvalidDataException("Missing hand animation reference "+name);
                        continue;
                    }
                    DriverNames[k]=native[b.Driver].Name;
                    FromDriver[k]=(b.Correction*Quaternion.Inverse(b.Rest.rotation)).normalized;
                }
                for(int j=1;j<Wrist;j++)
                {
                    if(j==Elbow)continue;
                    int start=j<Elbow?a:a+Elbow;
                    int end=j<Elbow?a+Elbow:a+Wrist;
                    var edge=Rest[end]-Rest[start];
                    if(!byId.ContainsKey(SourceNames[a+j]))
                    {
                        // The optional roll helper has no weighted vertices.
                        // Keep its palette entry on the limb, even when absent.
                        Along[a+j]=(float)(a+j-start)/(end-start);
                        Rest[a+j]=Rest[start]+edge*Along[a+j];
                        continue;
                    }
                    Along[a+j]=Mathf.Clamp01(Vector3.Dot(Rest[a+j]-Rest[start],edge)/Mathf.Max(1e-9f,edge.sqrMagnitude));
                }
            }
            // Follow actual ancestry for Cup, sleeve and wrist helpers. Never
            // reassign a part merely because another material has the same name.
            var arm=new bool[source.Length];
            var drape=new bool[source.Length];
            for(int i=0;i<source.Length;i++)
            {
                var name=source[i].Name;
                bool helper=joint[i]<0;
                bool region=name.Contains("Shoulder") || name.Contains("Elbow") ||
                    name.Contains("Finger") || name.Contains("Wrist") || name.Contains("Cup_") || name.Contains("Arm_");
                if(joint[i]<0)
                    for(int at=source[i].Parent,n=0;at>=0 && n<source.Length;n++,at=source[at].Parent)
                        if(joint[at]>=0){joint[i]=joint[at];break;}
                // Sleeves and bracelets often use secondary cloth bones. The
                // wrist can also parent props or emitters, which stay excluded.
                if(!region && joint[i]>=0)
                {
                    var label=name.ToLowerInvariant();
                    int parent=joint[i]%SideCount;
                    bool fabric=label.Contains("cloth") || label.Contains("sleeve") ||
                        label.Contains("cuff") || label.Contains("slvee");
                    bool worn=label.Contains("bracelet") || label.Contains("jewelry") ||
                        label.Contains("armor") || label.Contains("watch") || label.Contains("handtape") ||
                        label.Contains("handbow") || label.Contains("bow_hand") || label.Contains("knot_") ||
                        label.Contains("hand_l_ctrl") || label.Contains("hand_r_ctrl");
                    region=fabric || (parent>=Elbow && worn);
                }
                arm[i]=region && joint[i]>=0;
                if(arm[i] && helper && joint[i]%SideCount<=3)
                {
                    var part=name.ToLowerInvariant();
                    drape[i]=part.Contains("cloth") || part.Contains("bow") || part.Contains("sleeve") ||
                        part.Contains("knot") || part.Contains("jewelry");
                }
            }

            Proportions=ReadProportions(source,byId);
            var builder=new PartBuilder();
            for(int s=0;s<=1;s++)builder.Add(parts[s],materials(s),arm,joint,drape);
            var mesh=builder.Build(this,source,joint);
            Materials=builder.Materials.ToArray();
            Mesh=mesh;
        }

        private sealed partial class PartBuilder
        {
            private readonly List<Vector3> pos=new List<Vector3>(),normals=new List<Vector3>();
            private readonly List<Vector4> tangents=new List<Vector4>();
            private readonly List<Vector2> uv=new List<Vector2>(),uv2=new List<Vector2>();
            private readonly List<Color> colors=new List<Color>();
            private readonly List<BoneWeight> weights=new List<BoneWeight>();
            private readonly List<bool> loose=new List<bool>();
            internal readonly List<Material> Materials=new List<Material>();
            private readonly List<List<int>> groups=new List<List<int>>();
            private readonly bool[] fingerSeen=new bool[Total];

            private static BoneWeight Remap(BoneWeight w,int[] joint)
            {
                int a=joint[w.boneIndex0],b=joint[w.boneIndex1],c=joint[w.boneIndex2],d=joint[w.boneIndex3];
                int k=a>=0?a:b>=0?b:c>=0?c:d;
                if(k<0)throw new InvalidDataException("No active arm weight");
                int start=k/SideCount*SideCount;
                w.boneIndex0=a<0?start:a;w.boneIndex1=b<0?start:b;
                w.boneIndex2=c<0?start:c;w.boneIndex3=d<0?start:d;
                return w;
            }

            internal void Add(OutfitPart part,Material[] mats,bool[] region,int[] map,bool[] drape)
            {
                if(part?.Mesh==null)return;
                var mesh=part.Mesh;
                var palette=part.Bones;
                var joint=new int[palette.Length];
                var mask=new bool[palette.Length];
                for(int i=0;i<joint.Length;i++){joint[i]=map[palette[i]];mask[i]=region[palette[i]];}
                var w=mesh.boneWeights;
                int count=mesh.vertexCount;
                if(w.Length!=count || mats.Length!=mesh.subMeshCount)throw new InvalidDataException("Incomplete hand source");
                var lookup=new int[count];
                bool any=false;
                for(int i=0;i<count;i++)
                {
                    var v=w[i];
                    float sum=(mask[v.boneIndex0]?v.weight0:0)+(mask[v.boneIndex1]?v.weight1:0)+
                              (mask[v.boneIndex2]?v.weight2:0)+(mask[v.boneIndex3]?v.weight3:0);
                    if(sum>.84995f){lookup[i]=-1;any=true;}
                    else lookup[i]=-2;
                }
                if(!any)return;
                var p=mesh.vertices;var n=mesh.normals;var t=mesh.tangents;
                var f=mesh.uv;var h=mesh.uv2;var col=mesh.colors;
                int Include(int v)
                {
                    if(lookup[v]>=0)return lookup[v];
                    int index=pos.Count;
                    pos.Add(p[v]);normals.Add(n[v]);tangents.Add(t.Length==count?t[v]:new Vector4(1,0,0,1));
                    uv.Add(f.Length==count?f[v]:Vector2.zero);uv2.Add(h.Length==count?h[v]:Vector2.zero);
                    colors.Add(col.Length==count?col[v]:Color.white);
                    var skin=Remap(w[v],joint);weights.Add(skin);
                    sourceVertexBone.Add(palette[w[v].boneIndex0]);
                    loose.Add(drape[palette[w[v].boneIndex0]]);
                    if(skin.weight0>.05f)fingerSeen[skin.boneIndex0]=true;
                    if(skin.weight1>.05f)fingerSeen[skin.boneIndex1]=true;
                    return lookup[v]=index;
                }
                for(int sub=0;sub<mats.Length;sub++)
                {
                    if(!mats[sub])continue;
                    var faces=mesh.GetTriangles(sub);
                    List<int> output=null;
                    for(int j=0;j<faces.Length;j+=3)
                    {
                        int a=faces[j],b=faces[j+1],c=faces[j+2];
                        if(lookup[a]==-2||lookup[b]==-2||lookup[c]==-2 || a==b||a==c||b==c)continue;
                        if(output==null)
                        {
                            int k=Materials.IndexOf(mats[sub]);
                            if(k<0){Materials.Add(mats[sub]);groups.Add(new List<int>());k=groups.Count-1;}
                            output=groups[k];
                        }
                        output.Add(Include(a));output.Add(Include(b));output.Add(Include(c));
                    }
                }
            }

            internal Mesh Build(FirstPersonHandShape owner,SourceBone[] source,int[] map)
            {
                var rest=owner.Rest;
                if(pos.Count<50 || Materials.Count==0)throw new InvalidDataException("No original first-person vertices");
                for(int s=0;s<2;s++)
                {
                    int digits=0;
                    for(int j=Digits;j<SideCount;j++)if(fingerSeen[j+s*SideCount])digits++;
                    if(digits<5)throw new InvalidDataException("Incomplete finger coverage");
                }
                ConditionWeights(0,rest);
                ConditionWeights(SideCount,rest);
                FindSleeveIslands();
                FindFrill(owner);
                ConditionOpening(owner);
                BindHangingPieces(owner,source,map);
                var pressureMask=(bool[])separateSleeve.Clone();
                for(int i=0;i<pressureMask.Length;i++)pressureMask[i]|=thumbOpening[i] || frill[i];
                owner.MeasurePads(pos,weights,loose,separateSleeve,pressureMask);
                owner.MeasureGesture(pos,weights);
                owner.Fold=new FoldMesh(pos,weights,groups,pressureMask);
                var bp=new Matrix4x4[Total+owner.Hanging.Count];
                // Vertices are already in the character's shared bind space.
                // Pose bones carry a rigid delta from that space, never a scale.
                for(int k=0;k<Total;k++)bp[k]=Matrix4x4.Translate(-rest[k]);
                for(int i=0;i<owner.Hanging.Count;i++)bp[Total+i]=Matrix4x4.Translate(-owner.Hanging[i].Pivot);
                var output=new Mesh{name="Destroyer_Hands_Source",hideFlags=HideFlags.HideAndDontSave};
                try
                {
                    if(pos.Count>65535)output.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
                    output.SetVertices(pos);output.SetNormals(normals);output.SetTangents(tangents);
                    output.SetUVs(0,uv);output.SetUVs(1,uv2);output.SetColors(colors);
                    output.subMeshCount=groups.Count;
                    for(int j=0;j<groups.Count;j++)output.SetTriangles(groups[j],j,false);
                    FoldSleeve(owner,output,0);
                    FoldSleeve(owner,output,1);
                    BindCuffPivots(owner,ref bp);
                    BindFrill(owner,ref bp);
                    BindWristWear(owner,ref bp);
                    owner.MeasureFingerSkin(pos,weights,groups,Materials);
                    FindHeel(owner);
                    BuildHandleHem(owner,output);
                    owner.MeasureUpperSleeves(pos,weights,loose);
                    BindOuterSleeve(owner,ref bp);
                    output.bindposes=bp;output.boneWeights=weights.ToArray();
                    output.RecalculateBounds();
                    return output;
                }
                catch{Object.Destroy(output);throw;}
            }
        }
    }
}
