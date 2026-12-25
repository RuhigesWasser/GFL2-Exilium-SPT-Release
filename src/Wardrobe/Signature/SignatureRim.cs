using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class SignatureVisual
    {
        // The baker only marks edges belonging to confirmed circular bands.
        // Split the actual mesh once at load, keeping UV islands and hard seams
        // separate. The authored mesh is still used by the closed/preview state.
        private sealed class RimSubdivision
        {
            private readonly Vector3 axis,normal;
            private readonly List<Vector3> p,n,radial;
            private readonly List<Vector2> uv;
            private readonly List<Vector4> tangent;
            private readonly List<Color> colors;
            private readonly Dictionary<ulong,int> halves=new Dictionary<ulong,int>();
            private readonly List<int>[] triangles;
            private readonly int count;
            private bool overflow;

            internal RimSubdivision(Mesh mesh,int[] runs,Vector3 axis,Vector3 normal)
            {
                this.axis=axis;
                this.normal=normal;
                p=new List<Vector3>(mesh.vertices);
                n=new List<Vector3>(mesh.normals);
                uv=new List<Vector2>(mesh.uv);
                tangent=new List<Vector4>(mesh.tangents);
                colors=new List<Color>(mesh.colors);
                count=p.Count;
                if(count>=48000 || n.Count!=count || uv.Count!=count || tangent.Count!=count) return;
                radial=new List<Vector3>(new Vector3[count]);
                for(int i=0;i<runs.Length;i+=2)
                {
                    int start=runs[i],end=start+runs[i+1];
                    if(start<0 || end>count) throw new InvalidOperationException("Stale circular band data.");
                    for(int j=start;j<end;j++)
                    {
                        var delta=p[j]-axis;
                        radial[j]=(delta-normal*Vector3.Dot(normal,delta)).normalized;
                    }
                }
                triangles=new List<int>[mesh.subMeshCount];
                for(int i=0;i<triangles.Length;i++)
                {
                    var input=mesh.GetTriangles(i);
                    var output=triangles[i]=new List<int>(input.Length);
                    for(int j=0;j<input.Length && !overflow;j+=3)
                        Refine(output,input[j],input[j+1],input[j+2],0);
                    if(overflow)return;
                }
                if(p.Count==count)return;
                mesh.SetVertices(p);
                mesh.SetNormals(n);
                mesh.SetUVs(0,uv);
                mesh.SetTangents(tangent);
                if(colors.Count==p.Count)mesh.SetColors(colors);
                for(int i=0;i<triangles.Length;i++)mesh.SetTriangles(triangles[i],i,false);
            }

            private float Span(int a,int b)
            {
                float d=Vector3.Dot(radial[a],radial[b]);
                // Restrict refinement to adjacent angles. Leave diametric
                // support spokes and the artist's deliberate bevels alone.
                return d>.895f && d<.9965f ? 1-d : 0f;
            }

            private int Middle(int a,int b)
            {
                ulong key=((ulong)(uint)Math.Min(a,b)<<32)|(uint)Math.Max(a,b);
                if(halves.TryGetValue(key,out int i))return i;
                var ea=p[a]-axis;
                var eb=p[b]-axis;
                float da=Vector3.Dot(normal,ea),db=Vector3.Dot(normal,eb);
                float radius=((ea-normal*da).magnitude+(eb-normal*db).magnitude)*.5f;
                var dir=(radial[a]+radial[b]).normalized;
                i=p.Count;
                p.Add(axis+normal*((da+db)*.5f)+dir*radius);
                radial.Add(dir);
                uv.Add((uv[a]+uv[b])*.5f);
                var sum=n[a]+n[b];
                n.Add(sum.sqrMagnitude>1e-6f?sum.normalized:n[a]);
                var t=tangent[a]+tangent[b];
                Vector3 xyz=new Vector3(t.x,t.y,t.z).normalized;
                tangent.Add(new Vector4(xyz.x,xyz.y,xyz.z,tangent[a].w));
                if(colors.Count==i)colors.Add((colors[a]+colors[b])*.5f);
                halves.Add(key,i);
                return i;
            }

            private void Refine(List<int> dst,int a,int b,int c,int level)
            {
                if(overflow)return;
                if(level>14 || p.Count>=60000 || p.Count>count+24000 || dst.Count>480000)
                { overflow=true;return; }
                float ab=Span(a,b),bc=Span(b,c),ca=Span(c,a);
                if(ab+bc+ca<=0)
                {
                    dst.Add(a);dst.Add(b);dst.Add(c);
                    return;
                }
                // Cyclic permutations preserve the original winding.
                if(bc>ab && bc>=ca){int old=a;a=b;b=c;c=old;}
                else if(ca>ab && ca>bc){int old=c;c=b;b=a;a=old;}
                int mid=Middle(a,b);
                Refine(dst,a,mid,c,level+1);
                Refine(dst,mid,b,c,level+1);
            }
        }
    }
}
