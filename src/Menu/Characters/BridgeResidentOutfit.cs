#pragma warning disable 0649
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Hold only the branches whose visibility belongs to the resident
        // outfit. This is per take: two copies of the same person elsewhere
        // in the scene must never inherit the bridge's clothing decisions.
        private sealed class ResidentOutfit
        {
            private sealed class Rule
            {
                public string model;
                public string[] gear,hands;
            }
            private readonly HashSet<string> _stowed=new HashSet<string>(StringComparer.Ordinal);
            internal readonly int[] Protected;
            internal bool Stowed(string joint)=>_stowed.Contains(joint);
            internal ResidentOutfit(Transform[] joints,FaceTrack track,string directory,ICollection<string> props)
            {
                string file=Path.Combine(directory,"resident-equipment.json");
                Rule rule=null;
                var info=track.Info;
                if(File.Exists(file)){
                    try{
                        var all=Il2CppBridge.DeserializeJson<Dictionary<string,Rule>>(File.ReadAllText(file));
                        var name=info.model+(info.clip.EndsWith("_Aroud",StringComparison.Ordinal)?".around":"");
                        if(all.TryGetValue(name,out var row)&&row?.model==info.model)rule=row;
                    }catch(Exception e){Plugin.Log?.LogWarning("[Contact] Wardrobe hints unavailable: "+e.Message);}
                }
                var gear=new HashSet<string>(rule?.gear??Array.Empty<string>(),StringComparer.Ordinal);
                var held=new HashSet<string>(rule?.hands??Array.Empty<string>(),StringComparer.Ordinal);
                var hidden=new HashSet<Transform>();
                var keep=new HashSet<Transform>();
                for(int i=0;i<joints.Length;i++){
                    Transform joint=joints[i];string name=info.joints[i];
                    // Keep the native key only for a prop that actually loaded.
                    // This does not change the dominant arm or its grip.
                    if(props!=null&&props.Contains(name))continue;
                    var s=joint.localScale;
                    var p=joint.localPosition;
                    // Some costumes shrink firearm roots and others park
                    // them beyond the model. Never promote either state.
                    bool folded=Mathf.Max(Mathf.Abs(s.x),Mathf.Max(Mathf.Abs(s.y),Mathf.Abs(s.z)))<=.20f;
                    if(folded||(p.sqrMagnitude>4f && name!="Root_M")){
                        hidden.Add(joint);keep.Add(joint);
                    }
                    if(gear.Contains(name)||name.StartsWith("Weapon_",StringComparison.OrdinalIgnoreCase))keep.Add(joint);
                    // Only recorded constant grips are eligible. A reach
                    // toward the face is never inferred from a side name.
                    if(name=="Scapula_R"&&held.Contains("R")||name=="Scapula_L"&&held.Contains("L"))
                        if(track.PassageData==null||!track.PassageData.Authored(i))keep.Add(joint);
                }
                var indices=new List<int>();
                for(int i=0;i<joints.Length;i++){
                    bool retain=false;
                    for(var t=joints[i];t;t=t.parent){
                        if(keep.Contains(t))retain=true;
                        if(hidden.Contains(t)){_stowed.Add(info.joints[i]);break;}
                    }
                    if(retain)indices.Add(i);
                }
                Protected=indices.ToArray();
            }
            internal void Apply(Transform[] joints,RestJoint[] live){
                // Copy this frame's local dorm pose, not last frame's world
                // transform. The sleeve moves with the changing shoulder.
                foreach(int index in Protected)live[index].Restore(joints[index]);
            }
        }
    }
}
