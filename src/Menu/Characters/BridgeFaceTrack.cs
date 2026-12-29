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
        // All times are seconds relative to the director's playhead. Root
        // channels include the transforms of any parent missing from the PMX.
        private sealed class FaceCue
        {
            public int id;
            public bool voice;
            public string file;
            public float time,seconds;
        }
        private sealed class EffectCue
        {
            public string asset,bone,clip;
            public int[] route;
            public int seed,slot;
            public float start,duration,offset,speed;
            public bool active;
            public float[] pos,rot,scale,attachment;
        }
        private sealed class FaceInfo
        {
            public string model,suit,clip;
            public float duration,start,rate,factor;
            public float[] pivot;
            public string[] joints,channels;
            public int[] top;
            public FaceCue[] cues;
            public EffectCue[] scenes,sockets,controls,curves;
        }
        private sealed class FaceTrack
        {
            internal readonly FaceInfo Info;
            internal readonly Passage PassageData;
            internal readonly float[] Value;
            private readonly float[] basis,step,full;
            private readonly ushort[] index,wide,sparse;
            private readonly int frames;
            private readonly float[] _entryLens;
            internal bool UsesEntryLens=>_entryLens!=null;
            // Skip the archived ten-value prop track without decoding it into a scene object.
            internal int Lens=>Info.joints.Length*10+Info.channels.Length+10;
            private static T[] Data<T>(BinaryReader r,int n,int bytes)where T:struct{
                var data=r.ReadBytes(checked(n*bytes));
                if(data.Length!=n*bytes)throw new EndOfStreamException();
                var result=new T[n];Buffer.BlockCopy(data,0,result,0,data.Length);return result;
            }
            internal FaceTrack(string path,string model,string handoff){
                using(var src=File.OpenRead(path))
                using(var head=new BinaryReader(src)){
                    if(Encoding.ASCII.GetString(head.ReadBytes(8))!="BRTCH270")throw new InvalidDataException("Bridge performance version");
                    int raw=head.ReadInt32();
                    if(raw<256||raw>32*1024*1024)throw new InvalidDataException("Bridge performance size");
                    using(var ds=new DeflateStream(src,CompressionMode.Decompress))
                    using(var reader=new BinaryReader(ds)){
                        int len=reader.ReadInt32();
                        if(len<=0||len>raw||len>256*1024)throw new InvalidDataException("Performance manifest");
                        Info=Il2CppBridge.DeserializeJson<FaceInfo>(Encoding.UTF8.GetString(reader.ReadBytes(len)));
                        if(Info==null||Info.model!=model||Info.joints.Length==0||Info.channels==null||
                           !(Info.duration>0&&Info.duration<40&&Info.start<=0&&Info.rate>0))throw new InvalidDataException("Performance binding");
                        frames=reader.ReadInt32();
                        int width=reader.ReadInt32(),n=reader.ReadInt32(),w=reader.ReadInt32();
                        if(frames<2||frames>4096||width!=Lens+8||width>32768||n<0||w<0||
                            n>width||w>width||n+w>width||20L+len+width*4L+n*6L+w*2L+(2L*n+4L*w)*frames!=raw)
                            throw new InvalidDataException("Performance dimensions");
                        Value=new float[width];basis=Data<float>(reader,width,4);
                        index=Data<ushort>(reader,n,2);step=Data<float>(reader,n,4);
                        wide=Data<ushort>(reader,w,2);sparse=Data<ushort>(reader,n*frames,2);full=Data<float>(reader,w*frames,4);
                        var seen=new bool[width];
                        foreach(int i in index){if(i>=width||seen[i])throw new InvalidDataException("Track index");seen[i]=true;}
                        foreach(int i in wide){if(i>=width||seen[i])throw new InvalidDataException("Large track index");seen[i]=true;}
                    }
                }
                PassageData=Passage.Open(handoff,Info);
                if(PassageData!=null&&Info.start<0){
                    // A few takes include a second, very short dolly from
                    // the wardrobe camera to a locked composition just before
                    // t=0. BlendLens already performs that move from the cabin.
                    // Leave continuous shots alone, including the approved
                    // poses whose cameras keep moving into the first action.
                    Sample(Info.start);
                    var original=Pos27(Value,Lens);
                    Sample(0f);
                    var dock=Pos27(Value,Lens);
                    if((original-dock).sqrMagnitude>.10f*.10f){
                        var target=new float[8];
                        Array.Copy(Value,Lens,target,0,target.Length);
                        bool parked=true;
                        for(int frame=1;frame<=3&&parked;frame++){
                            Sample(frame/Info.rate);
                            parked=(Pos27(Value,Lens)-dock).sqrMagnitude<.0002f*.0002f &&
                                Mathf.Abs(Quaternion.Dot(Rot27(target,3),Rot27(Value,Lens+3)))>.9999998f &&
                                Mathf.Abs(Value[Lens+7]-target[7])<.0002f;
                        }
                        if(parked)_entryLens=target;
                    }
                    Array.Clear(Value,0,Value.Length);
                }
            }
            internal void Sample(float time){
                float at=Mathf.Clamp((time-Info.start)*Info.rate,0f,frames-1);
                int a=Math.Min(frames-2,(int)at);float f=at-a;
                Array.Copy(basis,Value,basis.Length);
                for(int j=0,i=a;j<index.Length;j++,i+=frames)
                    Value[index[j]]+=step[j]*(sparse[i]+(sparse[i+1]-sparse[i])*f);
                for(int j=0,i=a;j<wide.Length;j++,i+=frames){
                    float x=full[i],y=full[i+1];
                    Value[wide[j]]=Mathf.Abs(y-x)>3.5f?(f<.5f?x:y):x+f*(y-x);
                }
                // The approach can change its destination, never the body,
                // the director's non-negative samples or the release camera.
                if(time<0&&_entryLens!=null)Array.Copy(_entryLens,0,Value,Lens,8);
            }
        }
        private static Vector3 Pos27(float[] v,int j=0)=>new Vector3(v[j],v[j+1],v[j+2]);
        private static Quaternion Rot27(float[] v,int j)=>new Quaternion(v[j],v[j+1],v[j+2],v[j+3]).normalized;
        private static void Place27(Transform t,float[] v,int i){
            t.SetLocalPositionAndRotation(Pos27(v,i),Rot27(v,i+3));
            t.localScale=Pos27(v,i+7);
        }
    }
}
