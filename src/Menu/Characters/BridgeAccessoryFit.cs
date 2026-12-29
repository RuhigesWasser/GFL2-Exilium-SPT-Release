#pragma warning disable 0649
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Some rigs skin an armband to Shoulder_L but key its radio directly
        // under Chest_M. When the supporting arm is released from a weapon the
        // independent key is still compensating for the weapon pose. Capture
        // the local socket on the live resident, then transport it with the
        // actual handoff. Never move the host joint, pin the hand or reparent.
        private sealed class AccessoryFit
        {
            private sealed class Link{public string bone,socket;}
            private sealed class Plan{public string model,clip,hands;public Link[] parts;public Cable cable;}
            // Where hair crosses the lead, let the sleeve roll with the
            // existing movement and flex only the line guide. The shoulder
            // and elbow are read-only. Map times are seconds on the source
            // clip, distances millimetres on its rig, angles in degrees.
            private sealed class Cable
            {
                public string unit,cord,arm,joint;
                public float[] window,turn,offset;
                public float roll,drop;
                private Transform radio,wire,shoulder,elbow;
                private Vector3 axis,bend;
                internal void Bind(string[] names,Transform[] bones,List<Carrier> fit){
                    radio=bones[Array.IndexOf(names,unit)];
                    wire=bones[Array.IndexOf(names,cord)];
                    shoulder=bones[Array.IndexOf(names,arm)];
                    elbow=bones[Array.IndexOf(names,joint)];
                    if(!fit.Exists(c=>c.Part==radio&&c.Seat==shoulder)||wire.parent!=radio||
                       !elbow.IsChildOf(shoulder)||window.Length!=4||
                       !(window[0]<window[1]&&window[1]<=window[2]&&window[2]<window[3]))
                        throw new InvalidDataException("Bad radio attachment");
                    axis=Pos27(turn,0);bend=Pos27(offset,0)*.001f;
                }
                internal void Route(float t){
                    if(t<=window[0]||t>=window[3])return;
                    float ease=EaseSelection(Mathf.InverseLerp(window[0],window[1],t))*
                        (1-EaseSelection(Mathf.InverseLerp(window[2],window[3],t)));
                    var tangent=(elbow.position-shoulder.position).normalized;
                    var wrap=Quaternion.AngleAxis(roll*ease,tangent);
                    var at=shoulder.position+wrap*(radio.position-shoulder.position)
                        +tangent*(ease*drop*.001f*shoulder.lossyScale.x);
                    radio.SetPositionAndRotation(at,wrap*radio.rotation*Quaternion.AngleAxis(axis.magnitude*ease,axis));
                    wire.localPosition+=bend*ease;
                }
            }
            private struct Carrier
            {
                public int Index;
                public Transform Part,Seat;
                public Vector3 Offset;
                public Quaternion Rotation;
            }
            private readonly Carrier[] _links;
            private readonly Cable _lead;
            private AccessoryFit(Carrier[] links,Cable lead){_links=links;_lead=lead;}
            internal static AccessoryFit Bind(Transform[] bones,FaceTrack track,ResidentOutfit wardrobe,string directory)
            {
                var entry=track.PassageData;
                if(entry==null)return null;
                try{
                    var file=Path.Combine(directory,"resident-attachments.json");
                    if(!File.Exists(file))return null;
                    var all=Il2CppBridge.DeserializeJson<Dictionary<string,Plan>>(File.ReadAllText(file));
                    var data=track.Info;
                    if(!all.TryGetValue(entry.Binding,out var row))return null;
                    if(row.model!=data.model||row.clip!=data.clip || row.parts==null || string.IsNullOrEmpty(row.hands))
                        throw new InvalidDataException("Wrong recorded appearance");
                    foreach(var side in row.hands){
                        int shoulder=Array.IndexOf(data.joints,"Scapula_"+side);
                        if(shoulder<0 || !entry.Authored(shoulder))return null;
                    }
                    var plan=new List<Carrier>();
                    foreach(var part in row.parts){
                        int i=Array.IndexOf(data.joints,part.bone),j=Array.IndexOf(data.joints,part.socket);
                        if(i<0||j<0||!bones[i]||!bones[j]||bones[j].IsChildOf(bones[i])||
                           entry.Authored(i)||wardrobe.Stowed(part.bone)||wardrobe.Stowed(part.socket)||
                           Array.IndexOf(wardrobe.Protected,i)>=0)
                            throw new InvalidDataException("Incompatible socket "+part.bone);
                        plan.Add(new Carrier{Index=i,Part=bones[i],Seat=bones[j]});
                    }
                    // A clasp and its hanging chain may have separate bindings.
                    // The parent is written first, independent of JSON order.
                    plan.Sort((a,b)=>a.Index.CompareTo(b.Index));
                    row.cable?.Bind(data.joints,bones,plan);
                    return new AccessoryFit(plan.ToArray(),row.cable);
                }catch(Exception e){
                    Plugin.Log?.LogWarning("[Contact] Costume fit skipped "+entry.Binding+" "+e.Message);
                    return null;
                }
            }

            internal void Capture(){
                for(int k=0;k<_links.Length;k++){
                    ref var item=ref _links[k];
                    item.Offset=item.Seat.InverseTransformPoint(item.Part.position);
                    item.Rotation=Quaternion.Inverse(item.Seat.rotation)*item.Part.rotation;
                }
            }
            internal void Apply(RestJoint[] resident,float clock){
                for(int k=0;k<_links.Length;k++){
                    ref var item=ref _links[k];
                    if(item.Part.parent==item.Seat){
                        resident[item.Index].Restore(item.Part);
                        continue;
                    }
                    item.Part.SetPositionAndRotation(item.Seat.TransformPoint(item.Offset),item.Seat.rotation*item.Rotation);
                    item.Part.localScale=resident[item.Index].Scale;
                }
                _lead?.Route(clock);
            }
        }
    }
}
