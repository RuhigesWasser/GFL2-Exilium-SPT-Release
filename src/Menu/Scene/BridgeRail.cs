using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Batch 003 shares its texture set with many unrelated consoles.
        // Only the two probe groups on the command dais need a machined edge.
        private static bool DaisRail(SurfaceEntry item,int key)
        {
            return item.name=="Batch_003_s_Aimo_machine_01" && (key==6 || key==40);
        }

        // UV3.xyz interpolates distances (metres) to the three physical creases.
        // Welding is for adjacency only: preserve the seam normals, authored UVs,
        // original triangles and lightmap. A coplanar diagonal has no bevel.
        private void PrepareRoomVertices(SurfaceEntry item,Mesh mesh,Mesh part,Dictionary<int,List<int>> buckets)
        {
            var channel=new List<Vector4>(mesh.vertexCount);
            bool calibrated=item.irradiance!=null && item.irradiance.Length==mesh.vertexCount;
            bool ambient=item.ambient!=null && item.ambient.Length==mesh.vertexCount;
            for(int i=0;i<mesh.vertexCount;i++)
                channel.Add(new Vector4(calibrated?item.irradiance[i]:0,calibrated?1:0,0,ambient?1f-item.ambient[i]/255f:0f));

            if (item.name=="Batch_003_s_Aimo_machine_01" && !calibrated)
            {
                var pos=new List<Vector3>(mesh.vertices);
                var nrm=new List<Vector3>(mesh.normals);
                var tan=new List<Vector4>(mesh.tangents);
                var uv=new List<Vector2>(mesh.uv);
                var lm=new List<Vector2>(mesh.uv2);
                var col=new List<Color>(mesh.colors);
                bool colors=col.Count==pos.Count;
                var weld=new Dictionary<Vector3Int,int>();
                var adjacency=new Dictionary<long,Vector3>();
                var ids=new List<int>();
                var groups=new List<List<int>>();
                foreach(var entry in buckets) if(DaisRail(item,entry.Key)) {
                    ids.AddRange(entry.Value);
                    groups.Add(entry.Value);
                }
                int Vertex(int i)
                {
                    var tag=Vector3Int.RoundToInt(pos[i]*100000f);
                    if (!weld.TryGetValue(tag,out int k)) weld[tag]=k=weld.Count;
                    return k;
                }
                long Edge(int a,int b)
                {
                    int i=Vertex(a),j=Vertex(b);
                    return ((long)Math.Min(i,j)<<32)|(uint)Math.Max(i,j);
                }
                Vector3 Face(int i)
                {
                    var a=pos[ids[i]];
                    return Vector3.Cross(pos[ids[i+1]]-a,pos[ids[i+2]]-a).normalized;
                }
                for(int k=0;k<ids.Count;k+=3){
                    var n=Face(k);
                    for(int t=0;t<3;t++){
                        var edge=Edge(ids[k+t],ids[k+(t+1)%3]);
                        adjacency.TryGetValue(edge,out var other);
                        adjacency[edge]=n+other;
                    }
                }
                int offset=0;
                foreach(var indices in groups){
                    for(int k=0;k<indices.Count;k+=3){
                        int j=offset+k;
                        Vector3 face=Face(j);
                        var enabled=Vector3.zero;
                        var heights=Vector3.zero;
                        for(int t=0;t<3;t++){
                            int a=ids[j+(t+1)%3],b=ids[j+(t+2)%3];
                            var other=adjacency[Edge(a,b)]-face;
                            var tangent=(pos[b]-pos[a]).normalized;
                            var third=pos[ids[j+t]]-pos[a];
                            bool crease=Vector3.Dot(face,other)<.91f && Vector3.Dot(other,third)<.00005f;
                            heights[t]=Vector3.Cross(third,tangent).magnitude;
                            if (crease && heights[t]>.0001f)enabled[t]=1;
                        }
                        for(int t=0;t<3;t++){
                            int src=ids[j+t];
                            var d=Vector3.one-enabled;
                            if(enabled[t]>0)d[t]=heights[t];
                            indices[k+t]=pos.Count;
                            pos.Add(pos[src]);nrm.Add(nrm[src]);tan.Add(tan[src]);uv.Add(uv[src]);lm.Add(lm[src]);
                            if(colors)col.Add(col[src]);
                            channel.Add(new Vector4(d.x,d.y,d.z,channel[src].w));
                        }
                    }
                    offset+=indices.Count;
                }
                if(pos.Count>65535)part.indexFormat=IndexFormat.UInt32;
                part.subMeshCount=buckets.Count;
                part.SetVertices(Il2CppBridge.ToIl2CppList(pos));part.SetNormals(Il2CppBridge.ToIl2CppList(nrm));
                part.SetTangents(Il2CppBridge.ToIl2CppList(tan));
                part.SetUVs(0,Il2CppBridge.ToIl2CppList(uv));part.SetUVs(1,Il2CppBridge.ToIl2CppList(lm));
                if(colors)part.SetColors(Il2CppBridge.ToIl2CppList(col));
                _log?.LogInfo("[Bridge] Dais rail triangles with physical edge attributes: "+ids.Count/3);
            }
            part.SetUVs(2,Il2CppBridge.ToIl2CppList(channel));
        }
    }
}
