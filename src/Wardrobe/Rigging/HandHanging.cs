using System;
using System.Collections.Generic;
using UnityEngine;
using static Gfl2.Destroyer.FirstPersonHandShape;

namespace Gfl2.Destroyer
{
    internal sealed partial class FirstPersonHandShape
    {
        internal struct HangingPiece
        {
            internal int Parent;
            internal Vector3 Pivot,Direction;
        }
        internal readonly List<HangingPiece> Hanging=new List<HangingPiece>(2);
        private sealed partial class PartBuilder
        {
            private readonly List<int> sourceVertexBone=new List<int>();
            // Only detached, elongated accessories that continue past the wrist.
            // Reject anything that has a finger influence or is connected to
            // the hand, upper arm or costume body.
            private void BindHangingPieces(FirstPersonHandShape shape,SourceBone[] original,int[] map)
            {
                for(int side=0;side<2;side++)
                {
                    int first=side*SideCount,wrist=first+Wrist;
                    var origin=shape.Rest[wrist];
                    var axis=(shape.Rest[first+Elbow]-origin).normalized;
                    var groupsToCheck=new HashSet<int>();
                    for(int i=0;i<pos.Count;i++)
                    {
                        if(!loose[i] || !separateSleeve[i])continue;
                        int joint=weights[i].boneIndex0-first;
                        if(joint>=Elbow && joint<=Wrist && Vector3.Dot(pos[i]-origin,axis)<-.09f)
                            groupsToCheck.Add(component[i]);
                    }
                    foreach(var island in groupsToCheck)
                    {
                        var vertices=new List<int>(128);
                        var anchors=new HashSet<int>();
                        float low=float.MaxValue,high=float.MinValue;
                        int hanging=0;
                        bool safe=true;
                        for(int i=0;i<pos.Count;i++)
                        {
                            if(component[i]!=island)continue;
                            var w=weights[i];
                            bool Outside(int id,float x)=>x>.00001f && (id<first+Elbow || id>wrist);
                            if(Outside(w.boneIndex0,w.weight0) || Outside(w.boneIndex1,w.weight1) ||
                               Outside(w.boneIndex2,w.weight2) || Outside(w.boneIndex3,w.weight3)){safe=false;break;}
                            var delta=pos[i]-origin;
                            float u=Vector3.Dot(delta,axis);
                            if((delta-axis*u).sqrMagnitude>.28f*.28f){safe=false;break;}
                            low=Mathf.Min(low,u);high=Mathf.Max(high,u);
                            if(loose[i]){anchors.Add(sourceVertexBone[i]);hanging++;}
                            vertices.Add(i);
                        }
                        if(!safe || vertices.Count<12 || hanging*2<vertices.Count || high-low<.095f)continue;
                        int chosen=-1;
                        float closest=.03f;
                        foreach(int source in anchors)
                        {
                            int parent=map[source]-first;
                            if(parent<Elbow || parent>Wrist)continue;
                            Vector3 offset=(Vector3)original[source].Rest.GetColumn(3)-origin;
                            float distance=Mathf.Abs(Vector3.Dot(offset,axis)-high);
                            if(distance<closest){chosen=source;closest=distance;}
                        }
                        if(chosen<0)continue;
                        Vector3 anchor=original[chosen].Rest.GetColumn(3);
                        var tail=Vector3.zero;
                        int count=0;
                        foreach(int i in vertices)
                            if(Vector3.Dot(pos[i]-origin,axis)<low+.016f){tail+=pos[i];count++;}
                        if(count==0)continue;
                        var direction=tail/count-anchor;
                        if(direction.sqrMagnitude<.075f*.075f)continue;
                        int jointIndex=Total+shape.Hanging.Count;
                        shape.Hanging.Add(new HangingPiece{Parent=map[chosen],Pivot=anchor,Direction=direction.normalized});
                        foreach(int i in vertices)weights[i]=new BoneWeight{boneIndex0=jointIndex,weight0=1};
                    }
                }
            }
        }
    }
    internal sealed partial class FirstPersonHandPose
    {
        private void PoseHanging(Camera camera)
        {
            for(int n=0;n<shape.Hanging.Count;n++)
            {
                var link=shape.Hanging[n];
                int parent=link.Parent;
                var pos=p[parent]+q[parent]*(link.Pivot-shape.Rest[parent]);
                var rotation=q[parent];
                if(camera)
                {
                    var eye=camera.transform;
                    var away=parent<SideCount?-eye.right:eye.right;
                    var down=Vector3.ProjectOnPlane(Vector3.down,eye.forward);
                    if(Vector3.Dot(down,-eye.up)<.45f)down=-eye.up;
                    var target=(down.normalized+away*.27f+eye.forward*.06f).normalized;
                    var direction=rotation*link.Direction;
                    var restSide=Vector3.Cross(direction,eye.forward);
                    if(restSide.sqrMagnitude<.00001f)restSide=away;
                    var toward=Quaternion.FromToRotation(direction,target);
                    if(Vector3.Dot(direction,target)<-.985f)
                        toward=Quaternion.FromToRotation(restSide.normalized,target)*
                            Quaternion.FromToRotation(direction,restSide.normalized);
                    rotation=toward*rotation;
                }
                Palette[Total+n].SetPositionAndRotation(pos,rotation);
            }
        }
    }
}
