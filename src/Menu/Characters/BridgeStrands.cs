using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The selected mesh blends the nape between two collapsed joint
        // origins. Both must expand about the same head frame. Keep the
        // neck's bind separation so a small head tilt cannot magnify the
        // distance a hundredfold. Only this instance's hair palette changes.
        private static void FitNape(SkinnedMeshRenderer renderer,Transform[] palette,Transform head,Transform neck){
            if(!head||!neck||!renderer||!renderer.sharedMesh)return;
            var first=Array.IndexOf(palette,head);var second=Array.IndexOf(palette,neck);
            if(first<0||second<0)return;
            var bind=renderer.sharedMesh.bindposes;
            if(first>=bind.Length||second>=bind.Length)return;
            var ratio=bind[first].inverse.lossyScale.x;
            if(!(ratio>.001f&&ratio<.025f)||Mathf.Abs(bind[second].inverse.lossyScale.x-ratio)>.0001f)return;
            var offset=bind[first]*bind[second].inverse;
            var hinge=new GameObject("Bridge.Nape").transform;
            hinge.SetParent(head,false);
            hinge.localPosition=(Vector3)offset.GetColumn(3)*ratio;
            hinge.localRotation=offset.rotation;
            palette[second]=hinge;
            renderer.bones=palette;
        }

        // Alternate hair geometry can have five joints where the animated
        // branch has four. Transfer directions along each strand, never its
        // segment lengths. Every sample starts from an absolute authored pose.
        private sealed class StrandPair
        {
            internal Transform[] Mesh,Driver;
            internal void Follow(){
                Vector3 Segment(int i)=>(Driver[i+1].position-Driver[i].position).normalized;
                int count=Mesh.Length-1,end=Driver.Length-1;
                for(int j=0;j<count;j++){
                    float f=Mathf.Clamp((j+.5f)*end/count-.5f,0,end-1);
                    int i=(int)f;
                    var target=Vector3.Lerp(Segment(i),Segment(Mathf.Min(i+1,end-1)),f-i);
                    var current=Mesh[j+1].position-Mesh[j].position;
                    if(current.sqrMagnitude>.00000001f && target.sqrMagnitude>.5f)
                        Mesh[j].rotation=Quaternion.FromToRotation(current,target)*Mesh[j].rotation;
                }
            }
        }

        // Match the topology at bind time by the rig's strand prefixes and
        // sibling order. Secondary side locks do not share the same indices.
        private static StrandPair[] PairStyles(Transform head,Dictionary<string,int> ids,Transform[] proxy,List<Transform> roots){
            var result=new List<StrandPair>();
            Dictionary<string,List<Transform[]>> Chains(string branch){
                var groups=new Dictionary<string,List<Transform[]>>();
                var ordered=new List<string>(ids.Keys);
                ordered.Sort(StringComparer.Ordinal);
                foreach(var key in ordered){
                    if(!key.StartsWith("Hair"+branch+"_",StringComparison.Ordinal) &&
                       !key.StartsWith("Bangs"+branch+"_",StringComparison.Ordinal))continue;
                    if((uint)ids[key]>=proxy.Length)continue;
                    var t=proxy[ids[key]];
                    if(!t || t.parent!=head || (branch=="Fight"&&!roots.Contains(t)))continue;
                    int digit=key.Length;
                    while(digit>0&&char.IsDigit(key[digit-1]))digit--;
                    if(digit==key.Length)continue;
                    var name=key.Substring(0,digit);
                    var group=name.Replace(branch,"");
                    var line=new List<Transform>{t};
                    while(line.Count<32){
                        Transform next=null;
                        foreach(var child in ordered){
                            if(child.Length<=digit||!child.StartsWith(name,StringComparison.Ordinal)||!char.IsDigit(child[digit]))continue;
                            if((uint)ids[child]>=proxy.Length)continue;
                            var node=proxy[ids[child]];
                            if(node && node.parent==line[line.Count-1]){
                                next=node;break;
                            }
                        }
                        if(!next)break;
                        line.Add(next);
                    }
                    if(!groups.TryGetValue(group,out var list))groups[group]=list=new List<Transform[]>();
                    list.Add(line.ToArray());
                }
                return groups;
            }
            var draw=Chains("Fight");var motion=Chains("Dorm");
            foreach(var group in draw){
                if(!motion.TryGetValue(group.Key,out var target)||group.Value.Count!=target.Count)continue;
                for(int j=0;j<target.Count;j++){
                    var hair=group.Value[j];
                    if(hair.Length>=2&&target[j].Length>=2)
                        result.Add(new StrandPair{Mesh=hair,Driver=target[j]});
                }
            }
            return result.ToArray();
        }
    }
}
