using System;
using System.IO;
using System.Text;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // If an accessory collapses only one of its bones, the combined
        // rest position cannot be inverted by the per-bone bind matrices.
        // Restore the native, verified local vertices only on this instance.
        private sealed class ContactFit:IDisposable
        {
            private SkinnedMeshRenderer _target;
            private Mesh _before,_rebound;
            internal static ContactFit For(SpawnedDollActor actor,string model,string directory){
                string path=Path.Combine(directory,"Motions",model+".fit");
                if(!File.Exists(path))return null;
                var fix=new ContactFit();
                try{fix.Install(actor,path);return fix;}
                catch{fix.Dispose();throw;}
            }
            private static Vector3 V(BinaryReader f)=>new Vector3(f.ReadSingle(),f.ReadSingle(),f.ReadSingle());
            private void Install(SpawnedDollActor actor,string path){
                using(var f=new BinaryReader(File.OpenRead(path))){
                    if(Encoding.ASCII.GetString(f.ReadBytes(8))!="BFIT2701")throw new InvalidDataException("Face skin revision");
                    int part=f.ReadInt32(),start=f.ReadInt32(),n=f.ReadInt32(),count=f.ReadInt32();
                    if((uint)part>=2||count<=0||count>128)throw new InvalidDataException("Mask palette");
                    _target=actor.Slots[part];_before=_target.sharedMesh;
                    if(start<0||n<1||start>_before.vertexCount-n)throw new InvalidDataException("Mask vertex range");
                    var positions=_before.vertices;var normals=_before.normals;var tangents=_before.tangents;
                    var palette=_target.bones;var bind=_before.bindposes;var weights=_before.boneWeights;
                    var permitted=new bool[bind.Length];
                    for(int j=0;j<count;j++){
                        var name=Encoding.UTF8.GetString(f.ReadBytes(f.ReadUInt16()));
                        var ix=Array.IndexOf(palette,actor.Joints[actor.JointIndex[name]]);
                        if((uint)ix>=bind.Length||permitted[ix])throw new InvalidDataException("Missing accessory bone "+name);
                        var mat=new Matrix4x4();
                        for(int y=0;y<4;y++)for(int x=0;x<4;x++)mat[y,x]=f.ReadSingle();
                        bind[ix]=mat;permitted[ix]=true;
                    }
                    for(int j=0;j<weights.Length;j++){
                        var value=weights[j];bool want=j>=start&&j<start+n;
                        if(permitted[value.boneIndex0]!=want ||
                            value.weight1>0&&permitted[value.boneIndex1]!=want ||
                            value.weight2>0&&permitted[value.boneIndex2]!=want ||
                            value.weight3>0&&permitted[value.boneIndex3]!=want)
                            throw new InvalidDataException("Unexpected accessory blend");
                    }
                    for(int i=start;i<start+n;i++){
                        if((positions[i]-V(f)).sqrMagnitude>1e-10f)throw new InvalidDataException("Accessory order changed");
                        positions[i]=V(f);normals[i]=V(f);var axis=V(f);tangents[i]=new Vector4(axis.x,axis.y,axis.z,f.ReadSingle());
                    }
                    if(f.BaseStream.Position!=f.BaseStream.Length)throw new InvalidDataException("Accessory payload length");
                    _rebound=Object.Instantiate(_before);
                    _rebound.name="Bridge performance local bind";
                    _rebound.vertices=positions;_rebound.normals=normals;_rebound.tangents=tangents;
                    _rebound.bindposes=bind;
                    _target.sharedMesh=_rebound;
                    Plugin.Log.LogInfo("[Contact] Native accessory binds "+actor.ChoiceId+" verified vertices="+n);
                }
            }
            public void Dispose(){
                if(_rebound){
                    if(_target&&_target.sharedMesh==_rebound)_target.sharedMesh=_before;
                    Object.Destroy(_rebound);_rebound=null;
                }
            }
        }
    }
}
