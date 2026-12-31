using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
#pragma warning disable 0649

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack : IDisposable
    {

        public AppearancePack(string directory,string geometry=null,AppearancePack owner=null,string common=null,bool isEnemy=false)
        {
            this.directory=directory;commonDirectory=common??directory;MaterialOwner=owner??this;
            this.isEnemyPack=isEnemy || (!string.IsNullOrEmpty(directory) && (directory.IndexOf("\\Enemies\\",StringComparison.OrdinalIgnoreCase)>=0 || directory.IndexOf("/Enemies/",StringComparison.OrdinalIgnoreCase)>=0));
            try
            {
                string meshPath = geometry ?? Path.Combine(directory, "destroyer.mesh");
                using (var file = SkinMeshPack.TryOpenVariantStream(directory, meshPath) ?? CompressedStream.OpenRead(meshPath))
                using (var reader = new BinaryReader(file))
                {
                    string signature = Encoding.ASCII.GetString(reader.ReadBytes(8));
                    usesWideBoneIndices = signature == "DSTPMC05";
                    UsesNativeMaterials = signature == "DSTPMC04" || usesWideBoneIndices;
                    if (!UsesNativeMaterials && signature != "DSTPMC03")
                        throw new InvalidDataException("Unrecognised Destroyer mesh format.");
                    descriptions = new MaterialInfo[Count(reader, 1, 256)];
                    for (int i = 0; i < descriptions.Length; ++i)
                        descriptions[i] = new MaterialInfo { Name = Text(reader), Base = Text(reader),
                            Normal = Text(reader), Gloss = Text(reader), Style = reader.ReadByte() };
                    rig = new NativeBone[Count(reader, 1, 250)];
                    for (int i = 0; i < rig.Length; ++i)
                    {
                        var bone = new NativeBone { Name = Text(reader), Parent = reader.ReadInt32() };
                        if (bone.Parent < -1 || bone.Parent >= rig.Length) throw new InvalidDataException("Invalid bone parent.");
                        var matrix = new Matrix4x4();
                        for (int row = 0; row < 4; ++row)
                            for (int col = 0; col < 4; ++col) matrix[row, col] = reader.ReadSingle();
                        bone.Bind = matrix;
                        rig[i] = bone;
                    }
                    originalRig=new SourceBone[Count(reader,1,2048)];
                    weightedSourceBones=new bool[originalRig.Length];
                    for(int i=0;i<originalRig.Length;i++)
                    {
                        var bone=new SourceBone{Name=Text(reader),Parent=reader.ReadInt32(),Driver=reader.ReadInt32()};
                        if(bone.Parent < -1 || bone.Parent>=originalRig.Length || bone.Driver < -1 || bone.Driver>=rig.Length)
                            throw new InvalidDataException("Invalid original combat skeleton.");
                        var rest=new Matrix4x4();for(int row=0;row<4;row++)for(int col=0;col<4;col++)rest[row,col]=reader.ReadSingle();
                        bone.Rest=rest;bone.Bind=rest.inverse;
                        bone.EffectiveRest=rest;bone.EffectiveBind=bone.Bind;
                        bone.Correction=new Quaternion(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()).normalized;
                        originalRig[i]=bone;
                    }
                    if (Count(reader, 4, 4) != 4) throw new InvalidDataException();
                    var waist = WaistSkinning.Create(originalRig);
                    for (int i = 0; i < 4; ++i) ReadPart(reader, waist);
                    // Some enemy-only bodies have a legacy skirt driven by isolated
                    // chains, with no grid to support a different stride. Changing the leg
                    // targets alone drives the shin through that cloth. Keep the pair intact.
                    if (isEnemyPack && waist == null)
                    {
                        SourceBone root = null;
                        bool legacySkirt = false;
                        for (int i = 0; i < originalRig.Length; i++)
                        {
                            var bone = originalRig[i];
                            if (bone.Name == "Root_M") root = bone;
                            if (weightedSourceBones[i] && bone.Driver < 0 &&
                                bone.Name.IndexOf("skirt", StringComparison.OrdinalIgnoreCase) >= 0)
                                legacySkirt = true;
                        }
                        if (root != null) root.PreserveLowerRig = legacySkirt;
                    }
                    waist?.Classify(weightedSourceBones);
                    waist?.Fit(this);
                    if (UsesNativeMaterials && !isEnemyPack) FitSockLining(parts[1]);
                    if (file.Position != file.Length) throw new InvalidDataException("Unexpected mesh data.");
                }
                string poseFile = Path.Combine(directory, "mount-idle.pose");
                if (UsesNativeMaterials && File.Exists(poseFile)) mountPose = new MountPose(poseFile);
                var displayPose=Path.Combine(directory,"mount-display.pose");
                if(UsesNativeMaterials && File.Exists(displayPose))displayMount=new MountPose(displayPose);
                var expressionFile=Path.Combine(directory,"face-motion.bin");
                string variantPolicyFile=Path.ChangeExtension(meshPath,".policy.json");
                var policyFile=(!string.IsNullOrEmpty(variantPolicyFile)&&File.Exists(variantPolicyFile))
                    ? variantPolicyFile
                    : Path.Combine(directory,"rig-policy.json");
                if(File.Exists(policyFile)){
                    rigPolicy=WardrobeJson.FromJson<RigPolicy>(File.ReadAllText(policyFile));
                    bool validBoneCount = rigPolicy != null && rigPolicy.version == 1 && rigPolicy.sourceBoneCount <= originalRig.Length;
                    if (validBoneCount && rigPolicy.sourceBoneCount < originalRig.Length)
                    {
                        for (int bi = rigPolicy.sourceBoneCount; bi < originalRig.Length; bi++)
                        {
                            if (originalRig[bi].Name == null || !originalRig[bi].Name.StartsWith("PhysRig_", StringComparison.Ordinal))
                            {
                                validBoneCount = false;
                                break;
                            }
                        }
                    }
                    if (!validBoneCount) throw new InvalidDataException("Rig policy does not match its source skeleton.");
                }
                string responseFile=Path.Combine(directory,"joint-response.json");
                if(File.Exists(responseFile)){
                    jointResponse=WardrobeJson.FromJson<JointResponseProfile>(File.ReadAllText(responseFile));
                    if(jointResponse==null||jointResponse.version!=2||jointResponse.model!=rigPolicy?.model)throw new InvalidDataException("Joint response requires the matching geometry-coordinate profile.");
                    if(jointResponse.collars==null||jointResponse.collars.Length!=2)throw new InvalidDataException("Missing directional shoulder constraints.");
                    var collarNames=new HashSet<string>();
                    foreach(var range in jointResponse.collars){ValidateCollarRange(range);if(!collarNames.Add(range.bone))throw new InvalidDataException("Duplicate shoulder constraint.");}
                    foreach(var response in jointResponse.responses??Array.Empty<JointResponse>()){
                        if(response?.samples==null||response.samples.Length>2048)throw new InvalidDataException("Invalid joint response samples.");
                        ValidateJointFrame(response);
                        foreach(var sample in response.samples){
                            if(sample?.q==null||sample.q.Length!=4||sample.p==null||sample.p.Length!=3)throw new InvalidDataException("Invalid joint response record.");
                            if(response.sampledRotation)ResponseRotation(sample.r);
                            if(response.sampledScale && (sample.s==null||sample.s.Length!=3||Array.Exists(sample.s,v=>float.IsNaN(v)||float.IsInfinity(v)||Mathf.Abs(v)<1e-6f)))throw new InvalidDataException("Invalid corrective scale.");
                            foreach(float number in sample.q)if(float.IsNaN(number)||float.IsInfinity(number))throw new InvalidDataException("Nonfinite joint response.");
                            foreach(float number in sample.p)if(float.IsNaN(number)||float.IsInfinity(number))throw new InvalidDataException("Nonfinite joint offset.");
                        }
                    }
                }
                if(UsesNativeMaterials && File.Exists(expressionFile)){
                    Motion=new PresentationMotion(expressionFile,parts[2].Mesh);
                    if(!string.IsNullOrEmpty(Motion.SourceModel)&&(rigPolicy==null||Motion.SourceModel!=rigPolicy.model))throw new InvalidDataException("Expression and rig owners differ.");
                    Motion.ValidateRig(originalRig,rigPolicy?.model);
                }
                PruneCollapsedTriangles();
                MeasureHitboxEnvelopes();
                MeasureBustProfile();
                FinalizeMeshSeams();
                SecondaryMotion = SecondaryMotionLibrary.TryLoad(directory, rigPolicy?.model ?? Motion?.SourceModel);
                if (rigPolicy != null && rigPolicy.mascotMode)
                    MascotMotion = MascotLocomotion.TryLoad(directory);
                TryLoadGearFitCompanion();
            }
            catch { Dispose(); throw; }
        }

        private static int Count(BinaryReader r, int min, int max)
        {
            int n = r.ReadInt32();
            if (n < min || n > max) throw new InvalidDataException("Out-of-range mesh count: " + n);
            return n;
        }
        private static string Text(BinaryReader r)
        {
            int n = r.ReadUInt16();
            if (n > 300) throw new InvalidDataException("Invalid string.");
            byte[] bytes = r.ReadBytes(n);
            if (bytes.Length != n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(bytes);
        }
        private static void ReadBlock(BinaryReader reader,byte[] buffer,int length)
        {
            for(int at=0;at<length;){
                int read=reader.Read(buffer,at,length-at);if(read==0)throw new EndOfStreamException();at+=read;
            }
        }

        private void ReadPart(BinaryReader r, WaistSkinning waist)
        {
            int slot = Count(r, 0, 3);
            if (parts[slot] != null) throw new InvalidDataException("Duplicate body slot.");
            var data = new OutfitPart();
            parts[slot] = data;
            int maxBones=slot==3?rig.Length:originalRig.Length;
            int paletteLength = Count(r, 1, maxBones);
            data.Bones = new int[paletteLength];
            var matrices = new Matrix4x4[paletteLength];
            for (int i = 0; i < paletteLength; ++i)
            {
                int id = r.ReadUInt16();
                if (id >= maxBones) throw new InvalidDataException("Invalid palette index.");
                data.Bones[i] = id; matrices[i] = slot==3?rig[id].Bind:originalRig[id].Bind;
            }
            int n = Count(r, 1, 400000);
            var verts = new Vector3[n]; var normals = new Vector3[n]; var uv = new Vector2[n]; var weights = new BoneWeight[n];
            var colors=UsesNativeMaterials?null:new Color32[n];
            var nativeColors=UsesNativeMaterials?new Color[n]:null;
            var nativeUV2=UsesNativeMaterials?new Vector2[n]:null;
            var tangents=UsesNativeMaterials && slot!=3?new Vector4[n]:null;
            // Both pack formats store little-endian IEEE floats interleaved with four byte (DSTPMC04) or uint16 (DSTPMC05) bone IDs.
            int stride=UsesNativeMaterials?(usesWideBoneIndices?24:23):14;
            var words=new float[stride*512];var bytes=new byte[words.Length*4];
            for(int start=0;start<n;start+=512){
                int count=Math.Min(512,n-start),size=count*stride*4;
                ReadBlock(r,bytes,size);Buffer.BlockCopy(bytes,0,words,0,size);
                for(int j=0;j<count;j++){
                    int v=start+j,k=j*stride;
                    verts[v]=new Vector3(words[k],words[k+1],words[k+2]);normals[v]=new Vector3(words[k+3],words[k+4],words[k+5]);k+=6;
                    if(UsesNativeMaterials){
                        if(tangents!=null)tangents[v]=new Vector4(words[k],words[k+1],words[k+2],words[k+3]);
                        k+=4;
                    }
                    uv[v]=new Vector2(words[k],words[k+1]);k+=2;
                    if(UsesNativeMaterials){nativeUV2[v]=new Vector2(words[k],words[k+1]);k+=2;}
                    int bone=k*4;k+=usesWideBoneIndices?2:1;
                    var weight=usesWideBoneIndices
                        ? new BoneWeight{
                            boneIndex0=bytes[bone]|(bytes[bone+1]<<8),
                            boneIndex1=bytes[bone+2]|(bytes[bone+3]<<8),
                            boneIndex2=bytes[bone+4]|(bytes[bone+5]<<8),
                            boneIndex3=bytes[bone+6]|(bytes[bone+7]<<8),
                            weight0=words[k],weight1=words[k+1],weight2=words[k+2],weight3=words[k+3]}
                        : new BoneWeight{
                            boneIndex0=bytes[bone],boneIndex1=bytes[bone+1],boneIndex2=bytes[bone+2],boneIndex3=bytes[bone+3],
                            weight0=words[k],weight1=words[k+1],weight2=words[k+2],weight3=words[k+3]};
                    k+=4;
                    if(UsesNativeMaterials)nativeColors[v]=new Color(words[k],words[k+1],words[k+2],words[k+3]);
                    else{int c=k*4;colors[v]=new Color32(bytes[c],bytes[c+1],bytes[c+2],bytes[c+3]);}
                    if(weight.boneIndex0>=paletteLength || weight.boneIndex1>=paletteLength || weight.boneIndex2>=paletteLength ||
                       weight.boneIndex3>=paletteLength || Mathf.Abs(weight.weight0+weight.weight1+weight.weight2+weight.weight3-1f)>.001f)
                        throw new InvalidDataException("Invalid skin weights.");
                    weights[v]=weight;
                    if(slot!=3 && weightedSourceBones!=null){
                        if(weight.weight0>0.001f)weightedSourceBones[data.Bones[weight.boneIndex0]]=true;
                        if(weight.weight1>0.001f)weightedSourceBones[data.Bones[weight.boneIndex1]]=true;
                        if(weight.weight2>0.001f)weightedSourceBones[data.Bones[weight.boneIndex2]]=true;
                        if(weight.weight3>0.001f)weightedSourceBones[data.Bones[weight.boneIndex3]]=true;
                    }
                }
            }
            var mesh = new Mesh(); data.Mesh = mesh;
            mesh.name = "Destroyer_" + PartNames[slot]; mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv;
            if (UsesNativeMaterials)
            {
                mesh.uv2 = nativeUV2;
                mesh.colors = nativeColors;
                if (slot != 3) mesh.tangents = tangents;
            }
            else { mesh.uv2 = uv; mesh.colors32 = colors; }
            mesh.bindposes = matrices; mesh.boneWeights = weights;
            waist?.Begin(slot, mesh, data.Bones, verts, weights);
            int groups = Count(r, 1, descriptions.Length); mesh.subMeshCount = groups;
            data.MaterialIds = new int[groups];
            int[] domSecondaryBone = (slot == 0 || slot == 1 || slot == 2) && originalRig != null
                ? BuildDominantSecondaryBones(weights, data.Bones)
                : null;
            for (int g = 0; g < groups; ++g)
            {
                data.MaterialIds[g] = Count(r, 0, descriptions.Length - 1);
                var ids = new int[Count(r, 3, n * 12)];
                if (ids.Length % 3 != 0) throw new InvalidDataException("Invalid triangle list.");
                for(int at=0;at<ids.Length;){
                    int count=Math.Min(bytes.Length/4,ids.Length-at);ReadBlock(r,bytes,count*4);
                    Buffer.BlockCopy(bytes,0,ids,at*4,count*4);at+=count;
                }
                foreach(int id in ids)if((uint)id>=(uint)n)throw new InvalidDataException("Invalid triangle index.");
                if (domSecondaryBone != null)
                    AccumulateTriangleSeams(domSecondaryBone, ids);
                string subset=descriptions[data.MaterialIds[g]].Name;
                if(!UsesNativeMaterials && slot==2 && (subset=="face" || subset=="hair" || subset=="brows" || subset=="eyes"))
                {
                    // The source mesh contains open, single-sided pieces. The opaque
                    // stock toon pass culls back faces. Supply both orientations so
                    // nostrils, eyelid edges and the curved fringe survive rotation.
                    int length=ids.Length;Array.Resize(ref ids,length*2);
                    for(int i=0;i<length;i+=3){ids[length+i]=ids[i];ids[length+i+1]=ids[i+2];ids[length+i+2]=ids[i+1];}
                }
                waist?.Include(data.MaterialIds[g], subset, ids);
                mesh.SetTriangles(ids, g, false);
            }
            if (!UsesNativeMaterials || slot == 3) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            if (slot == 0 && originalRig != null && verts.Length > 0)
            {
                MeasureTorsoEnvelope(verts);
                MeasureBootFloor(verts, weights, data.Bones);
                MeasureBodySurface(slot, verts, weights, data.Bones);
            }
            else if (slot == 1 && originalRig != null && verts.Length > 0)
            {
                MeasureBootFloor(verts, weights, data.Bones);
                MeasureBodySurface(slot, verts, weights, data.Bones);
            }
            else if (slot == 2 && originalRig != null && verts.Length > 0)
            {
                MeasureBodySurface(slot, verts, weights, data.Bones);
            }
        }

        // The motion tables describe only the authored vertices. Track the exact
        // suffix appended after WaistSkinning finishes its original-size buffers.
        private int sockLiningVertexCount;

        private void FitSockLining(OutfitPart data)
        {
            int skin = -1, shell = -1;
            for (int g = 0; g < data.MaterialIds.Length; g++)
            {
                string name = descriptions[data.MaterialIds[g]].Name;
                if (name == "c_FaelynnSSR01_slg_body_skinuber") skin = g;
                if (name == "c_FaelynnSSR0101_slg_P1_body1_silkstock_ubertrans") shell = g;
            }
            if (skin < 0 || shell < 0) return;

            var mesh = data.Mesh;
            var verts = mesh.vertices; var normals = mesh.normals; var tangents = mesh.tangents;
            var uv = mesh.uv; var nativeUV2 = mesh.uv2; var nativeColors = mesh.colors; var weights = mesh.boneWeights;
            int originalCount = verts.Length;
            int[] inner = mesh.GetTriangles(skin);
            int added = ExtendSockLining(ref inner, mesh.GetTriangles(shell), ref verts,
                ref normals, ref tangents, ref uv, ref nativeUV2, ref nativeColors, ref weights);
            if (added == 0) return;
            mesh.vertices = verts; mesh.normals = normals; mesh.tangents = tangents;
            mesh.uv = uv; mesh.uv2 = nativeUV2; mesh.colors = nativeColors;
            mesh.boneWeights = weights;
            mesh.SetTriangles(inner, skin, false);
            mesh.RecalculateBounds();
            sockLiningVertexCount = verts.Length - originalCount;
        }

        // The skin stops at 268 mm. Keep its animated ankle indices and extend
        // only the inner surface to the toes, without touching the stocking.
        internal static int ExtendSockLining(ref int[] skin, int[] shell, ref Vector3[] v,
            ref Vector3[] normals, ref Vector4[] tangents, ref Vector2[] uv, ref Vector2[] uv2,
            ref Color[] colors, ref BoneWeight[] weights)
        {
            if (shell.Length != 7514 * 3) return 0;
            const float split = .280f, inset = .00094f;
            var rim = new HashSet<int>();
            foreach (int id in skin)
            {
                if (v[id].y >= split) continue;
                if (Mathf.Abs(v[id].y - .268f) > .001f || colors[id].a != 0f) return 0;
                rim.Add(id);
            }
            if (rim.Count != 38) return 0;

            var foot = new List<int>(4696 * 3);
            var lower = new HashSet<int>();
            var upper = new HashSet<int>();
            for (int i = 0; i < shell.Length; i += 3)
            {
                int a = shell[i], b = shell[i + 1], c = shell[i + 2];
                bool below = v[a].y < split && v[b].y < split && v[c].y < split;
                var side = below ? lower : upper;
                side.Add(a); side.Add(b); side.Add(c);
                if (below) { foot.Add(a); foot.Add(b); foot.Add(c); }
            }
            if (foot.Count != 4696 * 3 || lower.Count != 2496) return 0;
            upper.IntersectWith(lower);
            if (upper.Count != 38) return 0;

            // Each side has 18 positions but 19 UV indices at the seam.
            // The two feet occupy different U ranges on the stocking atlas.
            var positions = v;
            var tex = uv;
            int CompareRim(int a, int b)
            {
                int side = (positions[a].x > 0).CompareTo(positions[b].x > 0);
                return side != 0 ? side : tex[a].x.CompareTo(tex[b].x);
            }
            var outer = new List<int>(upper);
            var inner = new List<int>(rim);
            outer.Sort(CompareRim);
            inner.Sort(CompareRim);
            var remap = new Dictionary<int, int>(lower.Count);
            for (int i = 0; i < outer.Count; i++)
            {
                int a = outer[i], b = inner[i];
                if ((v[a].x > 0) != (i >= 19) || (v[b].x > 0) != (i >= 19) ||
                    (v[a] - normals[a].normalized * inset - v[b]).sqrMagnitude > .00015f * .00015f ||
                    Mathf.Abs(uv[b].y - .035f) > .0001f) return 0;
                remap.Add(a, b);
            }

            int first = skin.Length, size = v.Length;
            Array.Resize(ref skin, first + foot.Count);
            for (int i = 0; i < foot.Count; i++)
            {
                int src = foot[i];
                if (!remap.TryGetValue(src, out int dst)) remap.Add(src, dst = size++);
                skin[first + i] = dst;
            }
            Array.Resize(ref v, size); Array.Resize(ref normals, size); Array.Resize(ref tangents, size);
            Array.Resize(ref uv, size); Array.Resize(ref uv2, size); Array.Resize(ref colors, size);
            Array.Resize(ref weights, size);
            foreach (var pair in remap)
            {
                int id = pair.Key, i = pair.Value;
                if (i < positions.Length) continue;
                v[i] = v[id] - normals[id].normalized * inset;
                normals[i] = normals[id]; tangents[i] = tangents[id]; weights[i] = weights[id];
                uv2[i] = uv2[id]; colors[i] = colors[id]; colors[i].a = 0f;

                int start = v[id].x > 0 ? 19 : 0;
                float u = Mathf.InverseLerp(tex[outer[start]].x, tex[outer[start + 18]].x, tex[id].x);
                uv[i] = Vector2.Lerp(tex[inner[start]], tex[inner[start + 18]], u);
            }
            return foot.Count / 3;
        }

        private static Vector3[] ReadVec3Array(BinaryReader reader, int count)
        {
            var raw = reader.ReadBytes(count * 12);
            if (raw.Length != count * 12) throw new EndOfStreamException();
            var floats = new float[count * 3];
            Buffer.BlockCopy(raw, 0, floats, 0, raw.Length);
            var arr = new Vector3[count];
            for (int i = 0, k = 0; i < count; i++, k += 3)
                arr[i] = new Vector3(floats[k], floats[k + 1], floats[k + 2]);
            return arr;
        }

        private void TryLoadGearFitCompanion()
        {
            if (rigPolicy == null || !rigPolicy.wearTarkovGear) return;
            EnsureCommanderCollarBoneBalance();
            EnsureCommanderNeckSkinBoneBalance();
            string fitPath = Path.Combine(directory, "Geometry", "gear-fit.bin");
            if (!File.Exists(fitPath)) return;
            using (var fs = CompressedStream.OpenRead(fitPath))
            using (var br = new BinaryReader(fs))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                if (magic != "DSTFIT02" && magic != "DSTFIT03" && magic != "DSTFIT04" && magic != "DSTFIT05") return;
                bool v3 = magic == "DSTFIT03" || magic == "DSTFIT04" || magic == "DSTFIT05";
                bool v4 = magic == "DSTFIT04" || magic == "DSTFIT05";
                bool v5 = magic == "DSTFIT05";
                int s0Count = br.ReadInt32();
                if (parts[0]?.Mesh != null && s0Count == parts[0].Mesh.vertexCount)
                {
                    gearFitCinchedS0Pos = ReadVec3Array(br, s0Count);
                    gearFitCinchedS0Nrm = ReadVec3Array(br, s0Count);
                    if (v3)
                    {
                        gearFitArmbandS0Pos = ReadVec3Array(br, s0Count);
                        gearFitArmbandS0Nrm = ReadVec3Array(br, s0Count);
                        gearFitBothS0Pos = ReadVec3Array(br, s0Count);
                        gearFitBothS0Nrm = ReadVec3Array(br, s0Count);
                    }
                    if (v4)
                    {
                        gearFitPauldronS0Pos = ReadVec3Array(br, s0Count);
                        gearFitPauldronS0Nrm = ReadVec3Array(br, s0Count);
                    }
                    if (v5)
                    {
                        gearFitGorgetS0Pos = ReadVec3Array(br, s0Count);
                        gearFitGorgetS0Nrm = ReadVec3Array(br, s0Count);
                    }
                }
                else
                {
                    fs.Seek(s0Count * (v5 ? 120L : (v4 ? 96L : (v3 ? 72L : 24L))), SeekOrigin.Current);
                }
                int s2Count = br.ReadInt32();
                if (parts[2]?.Mesh != null && s2Count == parts[2].Mesh.vertexCount)
                {
                    gearFitHelmetS2Pos = ReadVec3Array(br, s2Count);
                    gearFitHelmetS2Nrm = ReadVec3Array(br, s2Count);
                    gearFitBalaS2Pos = ReadVec3Array(br, s2Count);
                    gearFitBalaS2Nrm = ReadVec3Array(br, s2Count);
                }
            }
        }

        private void EnsureCommanderCollarBoneBalance()
        {
            var bodyPart = parts[0];
            if (bodyPart?.Mesh == null || bodyPart.Bones == null || originalRig == null || descriptions == null) return;
            int chestPal = -1, neckPal = -1;
            var isHairTieBone = new bool[bodyPart.Bones.Length];
            for (int p = 0; p < bodyPart.Bones.Length; p++)
            {
                int bi = bodyPart.Bones[p];
                if ((uint)bi >= (uint)originalRig.Length) continue;
                string bn = originalRig[bi].Name ?? string.Empty;
                if (bn == "Chest_M") chestPal = p;
                else if (bn == "Neck_M") neckPal = p;
                else if (bn.StartsWith("Hair_", StringComparison.Ordinal) || bn == "Head_M") isHairTieBone[p] = true;
            }
            if (chestPal < 0 || neckPal < 0) return;

            var mesh = bodyPart.Mesh;
            var verts = mesh.vertices;
            var bws = mesh.boneWeights;
            if (verts == null || bws == null || verts.Length != bws.Length) return;

            var skinVert = new bool[verts.Length];
            if (bodyPart.MaterialIds != null)
            {
                int sc = Mathf.Min(mesh.subMeshCount, bodyPart.MaterialIds.Length);
                for (int g = 0; g < sc; g++)
                {
                    int mid = bodyPart.MaterialIds[g];
                    if ((uint)mid >= (uint)descriptions.Length) continue;
                    string mn = descriptions[mid].Name ?? string.Empty;
                    if (mn.IndexOf("skin", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var tris = mesh.GetTriangles(g);
                    if (tris == null) continue;
                    for (int t = 0; t < tris.Length; t++)
                    {
                        int vi = tris[t];
                        if ((uint)vi < (uint)skinVert.Length) skinVert[vi] = true;
                    }
                }
            }

            bool modified = false;
            for (int v = 0; v < verts.Length; v++)
            {
                if (skinVert[v]) continue;
                Vector3 p = verts[v];
                if (p.y < 1.495f) continue;
                float rNeck = Mathf.Sqrt(p.x * p.x + (p.z - 0.015f) * (p.z - 0.015f));
                // Preserve 100% of Neck_M on the inner welded turtleneck seam (r <= 0.056m);
                // anchor outer structured stand-up jacket collar & lapels (r >= 0.064m) to Chest_M (~80% Chest_M / <=20% Neck_M).
                if (rNeck <= 0.056f) continue;

                var bw = bws[v];
                int[] idxs = { bw.boneIndex0, bw.boneIndex1, bw.boneIndex2, bw.boneIndex3 };
                float[] wgts = { bw.weight0, bw.weight1, bw.weight2, bw.weight3 };
                float hairW = 0f;
                int neckSlot = -1, chestSlot = -1, minSlot = 0;
                for (int k = 0; k < 4; k++)
                {
                    if ((uint)idxs[k] < (uint)isHairTieBone.Length && isHairTieBone[idxs[k]]) hairW += wgts[k];
                    if (idxs[k] == neckPal) neckSlot = k;
                    else if (idxs[k] == chestPal) chestSlot = k;
                    if (wgts[k] < wgts[minSlot]) minSlot = k;
                }
                if (hairW > 0.05f || neckSlot < 0 || wgts[neckSlot] <= 0.24f) continue;

                float outerT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((rNeck - 0.056f) / 0.014f));
                float maxAllowedNeck = Mathf.Lerp(wgts[neckSlot], 0.20f, outerT);
                float transfer = wgts[neckSlot] - maxAllowedNeck;
                if (transfer <= 0.01f) continue;

                wgts[neckSlot] -= transfer;
                if (chestSlot >= 0)
                {
                    wgts[chestSlot] += transfer;
                }
                else
                {
                    float dropped = wgts[minSlot];
                    idxs[minSlot] = chestPal;
                    wgts[minSlot] = transfer + dropped;
                }
                // Sort descending and renormalize
                for (int a = 0; a < 3; a++)
                {
                    for (int b = a + 1; b < 4; b++)
                    {
                        if (wgts[b] > wgts[a])
                        {
                            float tw = wgts[a]; wgts[a] = wgts[b]; wgts[b] = tw;
                            int ti = idxs[a]; idxs[a] = idxs[b]; idxs[b] = ti;
                        }
                    }
                }
                float sum = wgts[0] + wgts[1] + wgts[2] + wgts[3];
                if (sum > 1e-5f)
                {
                    float inv = 1f / sum;
                    bws[v] = new BoneWeight
                    {
                        boneIndex0 = idxs[0], weight0 = wgts[0] * inv,
                        boneIndex1 = idxs[1], weight1 = wgts[1] * inv,
                        boneIndex2 = idxs[2], weight2 = wgts[2] * inv,
                        boneIndex3 = idxs[3], weight3 = wgts[3] * inv
                    };
                    modified = true;
                }
            }
            if (modified) mesh.boneWeights = bws;
        }

        private void EnsureCommanderNeckSkinBoneBalance()
        {
            var headPart = parts[2];
            if (headPart?.Mesh == null || headPart.Bones == null || headPart.MaterialIds == null || originalRig == null || descriptions == null)
                return;
            int headPal = -1, neckPal = -1, chestPal = -1;
            for (int p = 0; p < headPart.Bones.Length; p++)
            {
                int bi = headPart.Bones[p];
                if ((uint)bi >= (uint)originalRig.Length) continue;
                string bn = originalRig[bi].Name ?? string.Empty;
                if (bn == "Head_M") headPal = p;
                else if (bn == "Neck_M") neckPal = p;
                else if (bn == "Chest_M") chestPal = p;
            }
            if (headPal < 0 || neckPal < 0) return;

            var mesh = headPart.Mesh;
            var verts = mesh.vertices;
            var bws = mesh.boneWeights;
            if (verts == null || bws == null || verts.Length != bws.Length) return;

            var neckSkinVert = new bool[verts.Length];
            bool anyNeckSub = false;
            int sc = Mathf.Min(mesh.subMeshCount, headPart.MaterialIds.Length);
            for (int g = 0; g < sc; g++)
            {
                int mid = headPart.MaterialIds[g];
                if ((uint)mid >= (uint)descriptions.Length) continue;
                string mn = descriptions[mid].Name ?? string.Empty;
                if (!mn.EndsWith("_skinuber", StringComparison.OrdinalIgnoreCase)) continue;
                var tris = mesh.GetTriangles(g);
                if (tris == null) continue;
                for (int t = 0; t < tris.Length; t++)
                {
                    int vi = tris[t];
                    if ((uint)vi < (uint)neckSkinVert.Length) { neckSkinVert[vi] = true; anyNeckSub = true; }
                }
            }
            if (!anyNeckSub) return;

            bool modified = false;
            for (int v = 0; v < verts.Length; v++)
            {
                if (!neckSkinVert[v]) continue;
                Vector3 p = verts[v];
                if (p.y >= 1.645f) continue;

                // Restore Sunborn's natural cervical skin gradient: ~2% Head_M at y=1.575m base seam -> ~45% Head_M at y=1.640m jaw base
                float maxHeadW = Mathf.Lerp(0.02f, 0.45f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((p.y - 1.578f) / 0.062f)));
                var bw = bws[v];
                int[] idxs = { bw.boneIndex0, bw.boneIndex1, bw.boneIndex2, bw.boneIndex3 };
                float[] wgts = { bw.weight0, bw.weight1, bw.weight2, bw.weight3 };
                int headSlot = -1, neckSlot = -1, minSlot = 0;
                for (int k = 0; k < 4; k++)
                {
                    if (idxs[k] == headPal) headSlot = k;
                    else if (idxs[k] == neckPal) neckSlot = k;
                    if (wgts[k] < wgts[minSlot]) minSlot = k;
                }
                if (headSlot < 0 || wgts[headSlot] <= maxHeadW + 0.02f) continue;

                float transfer = wgts[headSlot] - maxHeadW;
                wgts[headSlot] = maxHeadW;
                if (neckSlot >= 0)
                {
                    wgts[neckSlot] += transfer;
                }
                else
                {
                    float dropped = wgts[minSlot];
                    idxs[minSlot] = neckPal;
                    wgts[minSlot] = transfer + dropped;
                }
                for (int a = 0; a < 3; a++)
                {
                    for (int b = a + 1; b < 4; b++)
                    {
                        if (wgts[b] > wgts[a])
                        {
                            float tw = wgts[a]; wgts[a] = wgts[b]; wgts[b] = tw;
                            int ti = idxs[a]; idxs[a] = idxs[b]; idxs[b] = ti;
                        }
                    }
                }
                float sum = wgts[0] + wgts[1] + wgts[2] + wgts[3];
                if (sum > 1e-5f)
                {
                    float inv = 1f / sum;
                    bws[v] = new BoneWeight
                    {
                        boneIndex0 = idxs[0], weight0 = wgts[0] * inv,
                        boneIndex1 = idxs[1], weight1 = wgts[1] * inv,
                        boneIndex2 = idxs[2], weight2 = wgts[2] * inv,
                        boneIndex3 = idxs[3], weight3 = wgts[3] * inv
                    };
                    modified = true;
                }
            }
            if (modified) mesh.boneWeights = bws;
        }

        internal CommanderReverseGearMapper GetOrCreateReverseGearMapper()
        {
            if (reverseGearMapper == null)
            {
                var matNames = new string[descriptions != null ? descriptions.Length : 0];
                for (int i = 0; i < matNames.Length; i++)
                    matNames[i] = descriptions[i]?.Name ?? string.Empty;
                reverseGearMapper = new CommanderReverseGearMapper(
                    parts[0]?.Mesh,
                    parts[0]?.Bones,
                    parts[0]?.MaterialIds,
                    parts[2]?.Mesh,
                    parts[2]?.MaterialIds,
                    matNames,
                    gearFitHelmetS2Pos,
                    originalRig);
            }
            return reverseGearMapper;
        }

        internal Mesh ResolveBodyGearMesh(bool hideShoulderHarness, bool hideHairTie = false, bool cinchArmBand = false)
        {
            if (parts[0]?.Mesh == null) return null;
            int key = (hideShoulderHarness ? 1 : 0) | (hideHairTie ? 2 : 0) | (cinchArmBand ? 4 : 0);
            if (key == 0) return parts[0].Mesh;
            if (bodyGearMeshes[key] != null) return bodyGearMeshes[key];

            // Strip optional unilateral harness / hair-tie first (while vertex indices match parts[0].Mesh),
            // then apply local 2-pass sleeve subdivision + crisp centered elastic tuck when wearing an ArmBand.
            var m = UnityEngine.Object.Instantiate(parts[0].Mesh);
            m.name = parts[0].Mesh.name + "_BodyClean" + key;
            if (hideShoulderHarness || hideHairTie)
                StripOptionalBodyTriangles(m, hideShoulderHarness, hideHairTie);
            if (cinchArmBand)
                ApplyTailoredArmBandSleeveCinch(m);
            m.RecalculateBounds();
            bodyGearMeshes[key] = m;
            return m;
        }

        private void ApplyTailoredArmBandSleeveCinch(Mesh m)
        {
            if (m == null || parts[0]?.Mesh == null) return;
            var matNames = new string[descriptions != null ? descriptions.Length : 0];
            for (int i = 0; i < matNames.Length; i++)
                matNames[i] = descriptions[i]?.Name ?? string.Empty;

            CommanderReverseGearMapper.BuildSubdividedCinchedSleeveData(
                m, parts[0].Bones, parts[0].MaterialIds, matNames, originalRig, true,
                out _, out _, out _, out _, out _);
        }

        private void StripOptionalBodyTriangles(Mesh m, bool stripShoulderHarness, bool stripHairTie)
        {
            if (m == null || parts[0]?.Mesh == null || m.subMeshCount < 1) return;
            Vector3[] rawPos = parts[0].Mesh.vertices;
            int vCount = rawPos != null ? rawPos.Length : 0;
            if (vCount <= 0) return;

            var dropVert = new bool[vCount];
            var palette = parts[0].Bones;
            var weights = parts[0].Mesh.boneWeights;
            if (palette != null && weights != null && originalRig != null && weights.Length == vCount)
            {
                var isDropBone = new bool[palette.Length];
                for (int p = 0; p < palette.Length; p++)
                {
                    int bi = palette[p];
                    if (bi >= 0 && bi < originalRig.Length && !string.IsNullOrEmpty(originalRig[bi].Name))
                    {
                        string bn = originalRig[bi].Name;
                        if (stripShoulderHarness && bn.StartsWith("Bag_L", StringComparison.Ordinal))
                            isDropBone[p] = true;
                        else if (stripHairTie && bn.StartsWith("Hair_MF", StringComparison.Ordinal))
                            isDropBone[p] = true;
                    }
                }
                for (int v = 0; v < vCount; v++)
                {
                    var bw = weights[v];
                    float w = (bw.boneIndex0 < isDropBone.Length && isDropBone[bw.boneIndex0] ? bw.weight0 : 0f) +
                              (bw.boneIndex1 < isDropBone.Length && isDropBone[bw.boneIndex1] ? bw.weight1 : 0f) +
                              (bw.boneIndex2 < isDropBone.Length && isDropBone[bw.boneIndex2] ? bw.weight2 : 0f) +
                              (bw.boneIndex3 < isDropBone.Length && isDropBone[bw.boneIndex3] ? bw.weight3 : 0f);
                    if (w > 0.05f) dropVert[v] = true;
                }
            }

            int subCount = m.subMeshCount;
            for (int sub = 0; sub < subCount; sub++)
            {
                int[] tris = m.GetTriangles(sub);
                if (tris == null || tris.Length < 3) continue;
                int triCount = tris.Length / 3;

                bool[] dropShell = null;
                int[] triShellIdx = null;
                if (stripShoulderHarness && sub == 0)
                {
                    // 0.2mm 3D position welding + connected components + right-side mirror check:
                    // Isolates unilateral floating left-shoulder harness/pouch/buckle shells (0 shared verts with jacket!).
                    var canonMap = new Dictionary<long, int>(vCount);
                    var canon = new int[vCount];
                    var uf = new int[vCount];
                    for (int v = 0; v < vCount; v++)
                    {
                        uf[v] = v;
                        Vector3 p = rawPos[v];
                        long qx = (long)Mathf.RoundToInt(p.x * 5000f) & 0xFFFFFL;
                        long qy = (long)Mathf.RoundToInt(p.y * 5000f) & 0xFFFFFL;
                        long qz = (long)Mathf.RoundToInt(p.z * 5000f) & 0xFFFFFL;
                        long qKey = (qx << 40) | (qy << 20) | qz;
                        if (!canonMap.TryGetValue(qKey, out int cv))
                        {
                            cv = v;
                            canonMap[qKey] = cv;
                        }
                        canon[v] = cv;
                    }

                    int Find(int x)
                    {
                        while (uf[x] != x)
                        {
                            uf[x] = uf[uf[x]];
                            x = uf[x];
                        }
                        return x;
                    }

                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        int ra = Find(canon[tris[t]]);
                        int rb = Find(canon[tris[t + 1]]);
                        int rc = Find(canon[tris[t + 2]]);
                        uf[rb] = ra;
                        uf[rc] = ra;
                    }

                    var shellIdToIdx = new Dictionary<int, int>(64);
                    var shellTriCounts = new List<int>(64);
                    var shellMin = new List<Vector3>(64);
                    var shellMax = new List<Vector3>(64);
                    triShellIdx = new int[triCount];

                    for (int ti = 0, t = 0; ti < triCount; ti++, t += 3)
                    {
                        int root = Find(canon[tris[t]]);
                        if (!shellIdToIdx.TryGetValue(root, out int si))
                        {
                            si = shellTriCounts.Count;
                            shellIdToIdx[root] = si;
                            shellTriCounts.Add(0);
                            shellMin.Add(new Vector3(float.MaxValue, float.MaxValue, float.MaxValue));
                            shellMax.Add(new Vector3(float.MinValue, float.MinValue, float.MinValue));
                        }
                        triShellIdx[ti] = si;
                        shellTriCounts[si] = shellTriCounts[si] + 1;
                        Vector3 mn = shellMin[si], mx = shellMax[si];
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 vp = rawPos[tris[t + k]];
                            if (vp.x < mn.x) mn.x = vp.x; if (vp.y < mn.y) mn.y = vp.y; if (vp.z < mn.z) mn.z = vp.z;
                            if (vp.x > mx.x) mx.x = vp.x; if (vp.y > mx.y) mx.y = vp.y; if (vp.z > mx.z) mx.z = vp.z;
                        }
                        shellMin[si] = mn;
                        shellMax[si] = mx;
                    }

                    int numShells = shellTriCounts.Count;
                    dropShell = new bool[numShells];
                    for (int si = 0; si < numShells; si++)
                    {
                        Vector3 mn = shellMin[si], mx = shellMax[si];
                        if (mx.x < -0.04f && mx.y > 1.34f)
                        {
                            int nt = shellTriCounts[si];
                            bool hasMirror = false;
                            for (int rj = 0; rj < numShells; rj++)
                            {
                                if (shellMin[rj].x <= 0.04f) continue;
                                if (Mathf.Abs(shellTriCounts[rj] - nt) <= 2 &&
                                    Mathf.Abs(shellMin[rj].x - (-mx.x)) < 0.015f &&
                                    Mathf.Abs(shellMax[rj].x - (-mn.x)) < 0.015f &&
                                    Mathf.Abs(shellMin[rj].y - mn.y) < 0.015f)
                                {
                                    hasMirror = true;
                                    break;
                                }
                            }
                            if (!hasMirror) dropShell[si] = true;
                        }
                    }
                }

                var kept = new List<int>(tris.Length);
                for (int ti = 0, t = 0; ti < triCount; ti++, t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((dropShell != null && dropShell[triShellIdx[ti]]) || dropVert[i0] || dropVert[i1] || dropVert[i2])
                        continue;
                    kept.Add(i0);
                    kept.Add(i1);
                    kept.Add(i2);
                }
                if (kept.Count > 0 && kept.Count < tris.Length)
                    m.SetTriangles(kept.ToArray(), sub, false);
            }
        }

        private void ApplyCoaxialPauldronBindposes(Mesh m)
        {
            if (m == null || parts[0]?.Bones == null || originalRig == null || rig == null) return;
            int shL = -1, shR = -1;
            for (int i = 0; i < originalRig.Length; i++)
            {
                if (originalRig[i].Name == "Shoulder_L") shL = i;
                else if (originalRig[i].Name == "Shoulder_R") shR = i;
            }
            if (shL < 0 || shR < 0) return;
            int drvL = originalRig[shL].Driver, drvR = originalRig[shR].Driver;
            if (drvL < 0 || drvL >= rig.Length || drvR < 0 || drvR >= rig.Length) return;

            Vector3 natPosL = rig[drvL].Bind.inverse.GetColumn(3);
            Vector3 cmdPosL = originalRig[shL].Rest.GetColumn(3);
            Vector3 dShL = natPosL - cmdPosL;

            Vector3 natPosR = rig[drvR].Bind.inverse.GetColumn(3);
            Vector3 cmdPosR = originalRig[shR].Rest.GetColumn(3);
            Vector3 dShR = natPosR - cmdPosR;

            Matrix4x4 invShiftL = Matrix4x4.Translate(-dShL);
            Matrix4x4 invShiftR = Matrix4x4.Translate(-dShR);

            var palette = parts[0].Bones;
            var bps = m.bindposes;
            if (bps == null || bps.Length != palette.Length) return;

            for (int p = 0; p < palette.Length; p++)
            {
                int bi = palette[p];
                for (int cur = bi; cur >= 0 && cur < originalRig.Length; cur = originalRig[cur].Parent)
                {
                    if (cur == shL) { bps[p] = originalRig[bi].Bind * invShiftL; break; }
                    if (cur == shR) { bps[p] = originalRig[bi].Bind * invShiftR; break; }
                }
            }
            m.bindposes = bps;
        }

        private int ResolveHeadAnchorVertex()
        {
            if (headAnchorVertex >= 0) return headAnchorVertex;
            headAnchorVertex = 0;
            var headPart = parts[2];
            if (headPart?.Mesh == null || headPart.Bones == null || originalRig == null) return 0;
            int headPalIdx = -1;
            for (int p = 0; p < headPart.Bones.Length; p++)
            {
                int bi = headPart.Bones[p];
                if (bi >= 0 && bi < originalRig.Length && originalRig[bi].Name == "Head_M")
                {
                    headPalIdx = p;
                    break;
                }
            }
            if (headPalIdx < 0) return 0;
            var weights = headPart.Mesh.boneWeights;
            if (weights == null) return 0;
            for (int v = 0; v < weights.Length; v++)
            {
                if (weights[v].boneIndex0 == headPalIdx && weights[v].weight0 >= 0.95f)
                {
                    headAnchorVertex = v;
                    break;
                }
            }
            return headAnchorVertex;
        }

        internal Mesh ResolveHeadGearMesh(int hairTier, bool hideBuiltInGlasses)
        {
            if (parts[2]?.Mesh == null) return null;
            hairTier = Mathf.Clamp(hairTier, 0, 2);
            int key = hairTier * 2 + (hideBuiltInGlasses ? 1 : 0);
            if (key == 0 || (gearFitHelmetS2Pos == null && !hideBuiltInGlasses)) return parts[2].Mesh;
            if (headGearMeshes[key] != null) return headGearMeshes[key];

            var m = UnityEngine.Object.Instantiate(parts[2].Mesh);
            m.name = parts[2].Mesh.name + "_GearTier" + hairTier + (hideBuiltInGlasses ? "_NoGlass" : "");
            if (hairTier == 1 && gearFitHelmetS2Pos != null)
            {
                m.vertices = gearFitHelmetS2Pos;
                m.normals = gearFitHelmetS2Nrm;
            }
            else if (hairTier == 2 && gearFitBalaS2Pos != null)
            {
                m.vertices = gearFitBalaS2Pos;
                m.normals = gearFitBalaS2Nrm;
            }
            if ((hairTier == 2 || hideBuiltInGlasses) && parts[2].MaterialIds != null)
            {
                int anchorV = ResolveHeadAnchorVertex();
                int[] microTri = { anchorV, anchorV, anchorV };
                int subCount = Mathf.Min(m.subMeshCount, parts[2].MaterialIds.Length);
                for (int g = 0; g < subCount; g++)
                {
                    int mid = parts[2].MaterialIds[g];
                    if (mid < 0 || mid >= descriptions.Length) continue;
                    string matName = descriptions[mid].Name ?? string.Empty;
                    bool isHair = matName.EndsWith("_hairuber", StringComparison.OrdinalIgnoreCase) ||
                                  matName.EndsWith("_fringeuber", StringComparison.OrdinalIgnoreCase);
                    bool isBuiltInGlasses = matName.EndsWith("_cloth1_ubertrans", StringComparison.OrdinalIgnoreCase);
                    if ((hairTier == 2 && isHair) || (hideBuiltInGlasses && isBuiltInGlasses))
                        m.SetTriangles(microTri, g, false);
                }
            }
            m.RecalculateBounds();
            headGearMeshes[key] = m;
            return m;
        }

        internal Mesh ResolveDynamicHeadGearMesh(
            long gearKey,
            int hairTier,
            bool hideBuiltInGlasses,
            List<Renderer> headwearRenderers,
            List<Renderer> earpieceRenderers,
            List<Renderer> faceCoverRenderers,
            List<Renderer> eyewearRenderers,
            Vector3 headWorldPos,
            Matrix4x4 worldToRestHead,
            Mesh reusableBakeMesh)
        {
            if (parts[2]?.Mesh == null) return null;
            hairTier = Mathf.Clamp(hairTier, 0, 2);
            bool hasLiveShell = (headwearRenderers != null && headwearRenderers.Count > 0) ||
                                (earpieceRenderers != null && earpieceRenderers.Count > 0) ||
                                (faceCoverRenderers != null && faceCoverRenderers.Count > 0) ||
                                (eyewearRenderers != null && eyewearRenderers.Count > 0);
            if (hairTier == 2 || !hasLiveShell)
                return ResolveHeadGearMesh(hairTier, hideBuiltInGlasses);

            if (dynamicHeadFitter == null)
            {
                var matNames = new string[descriptions != null ? descriptions.Length : 0];
                for (int i = 0; i < matNames.Length; i++) matNames[i] = descriptions[i].Name;
                dynamicHeadFitter = new CommanderDynamicHeadFitter(
                    parts[2].Mesh, parts[2].MaterialIds, matNames, ResolveHeadAnchorVertex());
            }
            return dynamicHeadFitter.ResolveOrBuild(
                gearKey, hairTier, hideBuiltInGlasses, gearFitHelmetS2Pos,
                headwearRenderers, earpieceRenderers, faceCoverRenderers, eyewearRenderers,
                headWorldPos, worldToRestHead, reusableBakeMesh);
        }

        internal Mesh ResolveSlotMesh(int slot, bool hideFirstPersonHands)
        {
            EnsureMaterialsReady();
            if (slot < 0 || slot >= parts.Length || parts[slot] == null) return null;
            if (slot != 1 || !hideFirstPersonHands) return parts[slot].Mesh;
            var feetPart = parts[1];
            if (!feetPart.FirstPersonChecked)
            {
                feetPart.FirstPersonChecked = true;
                feetPart.FirstPersonMesh = BuildFirstPersonFeetMesh(feetPart);
            }
            return feetPart.FirstPersonMesh != null ? feetPart.FirstPersonMesh : feetPart.Mesh;
        }

        // Builds a read-only First-Person companion mesh for Slot 1 (Feet) with 100% identical vertex buffers,
        // bone palette, bindposes, boneWeights, and submesh count — only omitting upper-limb (arm/wrist/finger)
        // triangles so looking down in 1st-person Hideout/Raid never shows disembodied floating hands.
        // Slot 0 (Body) and 3rd-person/Wardrobe Slot 1 remain 100% untouched.
        private Mesh BuildFirstPersonFeetMesh(OutfitPart feetPart)
        {
            if (originalRig == null || originalRig.Length == 0 || feetPart?.Mesh == null || feetPart.Bones == null)
                return null;

            int n = originalRig.Length;
            float pelvisY = 1.00f;
            for (int i = 0; i < n; i++)
            {
                if (originalRig[i].Name == "Root_M")
                {
                    pelvisY = originalRig[i].EffectiveRest.m13;
                    break;
                }
            }

            var isUpperLimbBone = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (originalRig[i].EffectiveRest.lossyScale.sqrMagnitude < 0.05f) continue;
                if (originalRig[i].Driver < 0 && originalRig[i].EffectiveRest.m13 < pelvisY + 0.04f)
                {
                    string low = (originalRig[i].Name ?? string.Empty).ToLowerInvariant();
                    if (low.Contains("coat") || low.Contains("cape") || low.Contains("skirt") || low.Contains("dress"))
                        continue;
                }

                int cur = i;
                while (cur >= 0)
                {
                    string cn = originalRig[cur].Name;
                    if (cn == "Wrist_L" || cn == "Wrist_R" ||
                        cn == "Elbow_L" || cn == "Elbow_R" ||
                        cn == "Shoulder_L" || cn == "Shoulder_R" ||
                        cn == "Scapula_L" || cn == "Scapula_R")
                    {
                        isUpperLimbBone[i] = true;
                        break;
                    }
                    cur = originalRig[cur].Parent;
                }
            }

            var feetPal = feetPart.Bones;
            var isFeetPalArm = new bool[feetPal.Length];
            bool anyArmInPalette = false;
            for (int p = 0; p < feetPal.Length; p++)
            {
                int bi = feetPal[p];
                if (bi >= 0 && bi < n && isUpperLimbBone[bi])
                {
                    isFeetPalArm[p] = true;
                    anyArmInPalette = true;
                }
            }
            if (!anyArmInPalette) return null;

            var fMesh = feetPart.Mesh;
            var fWeights = fMesh.boneWeights;
            if (fWeights == null || fWeights.Length == 0) return null;

            var isArmVert = new bool[fWeights.Length];
            bool anyArmVert = false;
            for (int v = 0; v < fWeights.Length; v++)
            {
                var bw = fWeights[v];
                float aw =
                    (bw.boneIndex0 < isFeetPalArm.Length && isFeetPalArm[bw.boneIndex0] ? bw.weight0 : 0f) +
                    (bw.boneIndex1 < isFeetPalArm.Length && isFeetPalArm[bw.boneIndex1] ? bw.weight1 : 0f) +
                    (bw.boneIndex2 < isFeetPalArm.Length && isFeetPalArm[bw.boneIndex2] ? bw.weight2 : 0f) +
                    (bw.boneIndex3 < isFeetPalArm.Length && isFeetPalArm[bw.boneIndex3] ? bw.weight3 : 0f);
                if (aw >= 0.50f)
                {
                    isArmVert[v] = true;
                    anyArmVert = true;
                }
            }
            if (!anyArmVert) return null;

            int subCount = fMesh.subMeshCount;
            bool anyDropped = false;
            for (int g = 0; g < subCount && !anyDropped; g++)
            {
                var tris = fMesh.GetTriangles(g);
                if (tris == null) continue;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    if (isArmVert[tris[t]] && isArmVert[tris[t + 1]] && isArmVert[tris[t + 2]])
                    {
                        anyDropped = true;
                        break;
                    }
                }
            }
            if (!anyDropped) return null;

            var fpMesh = UnityEngine.Object.Instantiate(fMesh);
            fpMesh.name = fMesh.name + "_FirstPerson";
            for (int g = 0; g < subCount; g++)
            {
                var tris = fMesh.GetTriangles(g);
                if (tris == null || tris.Length < 3) continue;
                int dropped = 0;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    if (isArmVert[tris[t]] && isArmVert[tris[t + 1]] && isArmVert[tris[t + 2]])
                        dropped++;
                }
                if (dropped == 0) continue;

                int keepCount = tris.Length - dropped * 3;
                if (keepCount <= 0)
                {
                    fpMesh.SetTriangles(Array.Empty<int>(), g, false);
                }
                else
                {
                    var kept = new int[keepCount];
                    int dst = 0;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        if (isArmVert[i0] && isArmVert[i1] && isArmVert[i2]) continue;
                        kept[dst++] = i0;
                        kept[dst++] = i1;
                        kept[dst++] = i2;
                    }
                    fpMesh.SetTriangles(kept, g, false);
                }
            }
            fpMesh.RecalculateBounds();
            return fpMesh;
        }
    }
}
