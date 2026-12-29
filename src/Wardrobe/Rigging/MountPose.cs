using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed class MountPose
    {
        private struct Joint
        {
            internal string Name;
            internal Vector3 Position;
            internal Quaternion Rotation;
        }
        private readonly Joint[] joints;
        internal string RootName {get{return joints[0].Name;}}

        public MountPose(string file)
        {
            using(var stream=File.OpenRead(file))
            using(var r=new BinaryReader(stream))
            {
                if(Encoding.ASCII.GetString(r.ReadBytes(8))!="DSTMT001")throw new InvalidDataException("Unknown combat mount pose.");
                int count=r.ReadInt32();
                if(count<3 || count>180)throw new InvalidDataException("Invalid mount joint count.");
                joints=new Joint[count];
                var names=new HashSet<string>(StringComparer.Ordinal);
                for(int i=0;i<count;i++)
                {
                    int length=r.ReadUInt16();
                    if(length==0 || length>150)throw new InvalidDataException("Invalid mount joint name.");
                    string name=Encoding.UTF8.GetString(r.ReadBytes(length));
                    if(!names.Add(name))throw new InvalidDataException("Repeated mount joint "+name);
                    var pos=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    var rot=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    float norm=Quaternion.Dot(rot,rot);
                    if(!(norm>.999f && norm<1.001f) || !(pos.sqrMagnitude<9f))throw new InvalidDataException("Invalid mount transform "+name);
                    joints[i]=new Joint{Name=name,Position=pos,Rotation=rot.normalized};
                }
                if(joints[0].Name!="Weapon_MB01" || stream.Position!=stream.Length)throw new InvalidDataException("Incomplete combat mount pose.");
            }
        }

        public void Apply(Transform frame, Dictionary<string,int> ids, Transform[] bones)
        {
            int rootId;
            if(!ids.TryGetValue(joints[0].Name,out rootId))throw new InvalidDataException("Missing combat mount root.");
            var root=bones[rootId];
            foreach(var j in joints)
            {
                int id;
                if(!ids.TryGetValue(j.Name,out id) || (bones[id]!=root && !bones[id].IsChildOf(root)))
                    throw new InvalidDataException("Invalid combat mount joint "+j.Name);
            }
            root.SetParent(frame,false);
            foreach(var j in joints)
            {
                var b=bones[ids[j.Name]];
                b.localPosition=j.Position;
                b.localRotation=j.Rotation;
            }
        }
    }
}

