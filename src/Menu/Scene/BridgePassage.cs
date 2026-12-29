#pragma warning disable 0649
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // These two short clips have their own clock. Time zero, authored
        // scene animation, voices and native camera remain on the old track.
        // A model can have no extension. The default path is unchanged.
        private sealed class Passage
        {
            private sealed class Header
            {
                public string model,cue;
                public string[] bones;
                public float lead,tail,rate;
                public int inside,outside,armFrames;
                public float armStart;
                public int[] arm;
            }
            readonly Header h;
            readonly int width;
            readonly float[] posture,animation,current,nativeArm;
            internal bool Authored(int index)=>Array.BinarySearch(h.arm,index)>=0;
            internal string Binding{get;private set;}
            internal void ReleaseArm(float t,Transform[] joints){
                // The head, interacting hand, camera and sound remain on their
                // original take. Only animate a naturally free supporting arm.
                int n=h.arm.Length;
                float sample=Mathf.Clamp((t-h.armStart)*h.rate,0,h.armFrames-1);
                int f=Math.Min((int)sample,h.armFrames-2);
                float phase=sample-f;
                for(int j=0;j<n;j++){
                    int a=(n*f+j)*10,b=a+n*10;
                    var joint=joints[h.arm[j]];
                    joint.SetLocalPositionAndRotation(
                        Vector3.LerpUnclamped(Pos27(nativeArm,a),Pos27(nativeArm,b),phase),
                        Quaternion.SlerpUnclamped(Rot27(nativeArm,a+3),Rot27(nativeArm,b+3),phase));
                    joint.localScale=Vector3.LerpUnclamped(Pos27(nativeArm,a+7),Pos27(nativeArm,b+7),phase);
                }
            }
            internal float Lead=>h.lead;
            internal float Tail=>h.tail;
            internal float Body=>current[0];
            internal float Flight=>current[1];
            internal float Face(string key){
                if(key.StartsWith("Eyes_",StringComparison.Ordinal))return current[3];
                if(key.StartsWith("Brow_",StringComparison.Ordinal))return current[4];
                if(key.StartsWith("Mouth_",StringComparison.Ordinal))return current[5];
                return current[2];
            }
            internal static Passage Open(string path,FaceInfo info){
                if(!File.Exists(path))return null;
                try{return new Passage(path,info);}
                catch(Exception e){
                    Plugin.Log?.LogWarning("[Contact] Standalone handoff skipped "+info.model+" "+e.Message);
                    return null;
                }
            }
            private static float[] Read(BinaryReader stream,int count){
                if(count==0)return Array.Empty<float>();
                var data=stream.ReadBytes(count*4);
                if(data.Length!=4*count)throw new EndOfStreamException();
                var result=new float[count];
                Buffer.BlockCopy(data,0,result,0,data.Length);
                foreach(var value in result)if(float.IsNaN(value)||float.IsInfinity(value))throw new InvalidDataException("Invalid handoff sample");
                return result;
            }
            private Passage(string path,FaceInfo info){
                Binding=Path.GetFileNameWithoutExtension(path);
                using(var src=File.OpenRead(path))
                using(var data=new BinaryReader(src)){
                    if(Encoding.ASCII.GetString(data.ReadBytes(8))!="BRDGK273")throw new InvalidDataException("Handoff magic");
                    int bytes=data.ReadInt32();
                    if(bytes<64||bytes>12*1024*1024)throw new InvalidDataException("Handoff size");
                    using(var inflate=new DeflateStream(src,CompressionMode.Decompress))
                    using(var b=new BinaryReader(inflate)){
                        int size=b.ReadInt32();
                        if(size<1||size>96*1024)throw new InvalidDataException("Header size");
                        h=Il2CppBridge.DeserializeJson<Header>(Encoding.UTF8.GetString(b.ReadBytes(size)));
                        int n=info.joints.Length;
                        if(h==null || h.model!=info.model || h.cue!=info.clip || h.bones==null||h.bones.Length!=n||
                            h.rate!=60 || !(h.lead>.5f&&h.lead<4f&&h.tail>.5f&&h.tail<4f) ||
                            h.inside!=1+Mathf.RoundToInt(h.lead*h.rate)||h.outside!=1+Mathf.RoundToInt(h.tail*h.rate))
                            throw new InvalidDataException("Handoff binding");
                        for(int j=0;j<n;j++)if(h.bones[j]!=info.joints[j])throw new InvalidDataException("Handoff joint order");
                        if(h.arm==null||h.arm.Length>n||h.armStart!=info.start||
                            h.armFrames!=1+Mathf.RoundToInt((info.duration-h.armStart)*h.rate))
                            throw new InvalidDataException("Supporting arm");
                        int preceding=-1;
                        foreach(var joint in h.arm){
                            if(joint<=preceding||joint>=n||h.bones[joint]=="Head_M"||h.bones[joint]=="Root_M")
                                throw new InvalidDataException("Invalid arm track");
                            preceding=joint;
                        }
                        width=6+11*n;
                        int armValues=h.armFrames*h.arm.Length*10;
                        int count=(h.inside+h.outside)*width;
                        if(bytes!=4+size+4*(10*n+count+armValues))throw new InvalidDataException("Handoff shape");
                        posture=Read(b,10*n);
                        animation=Read(b,count);
                        nativeArm=Read(b,armValues);
                        current=new float[width];
                    }
                }
            }
            // No state-dependent dynamics or last-frame feedback. Sampling
            // the same time twice gives the same keys even at a low frame rate.
            internal bool Sample(float time,float duration){
                bool leaving=time>duration;
                if(!leaving && time>=0)return false;
                int last=(leaving?h.outside:h.inside)-1;
                float frame=Mathf.Clamp(leaving?(time-duration)*h.rate:last+time*h.rate,0,last);
                int low=Math.Min(last-1,(int)frame);
                float t=frame-low;
                int offset=((leaving?h.inside:0)+low)*width;
                for(int i=0;i<width;i++){
                    float a=animation[offset+i];
                    current[i]=a+t*(animation[offset+i+width]-a);
                }
                return true;
            }
            internal void Put(int j,Transform joint,RestJoint live,bool absolute,Transform frame){
                int p=10*j,m=6+11*j;
                float residue=1f-Mathf.Clamp01(current[m+10]);
                Vector3 pos=live.Position;
                Quaternion q=live.Turn;
                Vector3 scale=live.Scale;
                float factor=1;
                if(absolute){
                    var parent=joint.parent;
                    factor=parent.TransformVector(Vector3.right).magnitude/Mathf.Max(1e-6f,frame.lossyScale.x);
                    pos=frame.InverseTransformPoint(parent.TransformPoint(pos));
                    q=Quaternion.Inverse(frame.rotation)*(parent.rotation*q);
                    scale*=factor;
                }
                // Keys are authored against one real dormitory pose. Carry
                // the *difference* to this frame's actual breath and gaze in
                // each joint's own basis. The remainder reaches zero only once.
                var add=Quaternion.SlerpUnclamped(Quaternion.identity,q*Quaternion.Inverse(Rot27(posture,p+3)),residue);
                var point=Pos27(current,m)+(pos-Pos27(posture,p))*residue;
                var rot=add*Rot27(current,m+3);
                var size=Pos27(current,m+7)+(scale-Pos27(posture,p+7))*residue;
                if(absolute)joint.SetPositionAndRotation(frame.TransformPoint(point),frame.rotation*rot);
                else joint.SetLocalPositionAndRotation(point,rot);
                joint.localScale=size/factor;
            }
        }
    }
}
