using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        #pragma warning disable 0649 // Deserialized from bridge_surfaces.json
        private sealed class SurfaceGroup
        {
            public string probe;
            public float gain;
            public bool spot;
            public float[] smo;
            public int rail,deck;
        }
        private sealed class SurfaceEntry
        {
            public string name, material;
            public int mesh, triangles;
            public int[] runs;
            public float[] irradiance;
            public byte[] ambient;
        }
        private sealed class SurfaceResponse
        {
            public float slope;
            public float[] bias;
        }
        private sealed class SurfaceBindings
        {
            public SurfaceGroup[] groups;
            public SurfaceEntry[] instances;
            public Dictionary<string,SurfaceResponse> response;
        }

        #pragma warning restore 0649

        // Recover per-draw reflection/lighting selection lost when the scene was batched.
        // Adjacent triangles with the same material, probe and light list share one submesh.
        private void ApplySurfaceBindings(Transform room,Mesh[] meshLibrary)
        {
            string file=Path.Combine(_assetsDir,"bridge_surfaces.json");
            if (!File.Exists(file)||!_shaders.TryGetValue("ElmoLounge/RoomBakedGI_BridgeMeasured",out Shader shader)
                || !shader.isSupported) { _log?.LogWarning("[Bridge] Using legacy material bindings.");return; }
            var rules=Il2CppBridge.DeserializeJson<SurfaceBindings>(File.ReadAllText(file));
            Texture2D spotDepth=null;
            string path=Path.Combine(_assetsDir,"bridge_spot.r16");
            long bytes=File.Exists(path)?new FileInfo(path).Length:0;
            if ((bytes==2048*2048*2 || bytes==2048*6144*2 || bytes==2048*8192*2) && SystemInfo.SupportsTextureFormat(TextureFormat.RHalf))
            {
                spotDepth=new Texture2D(2048,(int)(bytes/4096),TextureFormat.RHalf,false,true)
                {name="Bridge.SpotDepth",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                Il2CppBridge.LoadRawBytes(spotDepth,File.ReadAllBytes(path));
                spotDepth.Apply(false,true);
                _textures[spotDepth.name]=spotDepth;
            }
            Texture2D display=null;
            string calibration=Path.Combine(_assetsDir,"bridge_color.bin");
            if (File.Exists(calibration) && new FileInfo(calibration).Length==64*4096*4)
            {
                display=new Texture2D(64,4096,TextureFormat.RGBA32,false,true)
                {name="Bridge.HDRResponse",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                Il2CppBridge.LoadRawBytes(display,File.ReadAllBytes(calibration));
                display.Apply(false,true);
                _textures[display.name]=display;
                if(_tableLinear!=null)_tableLinear.SetTexture(RampMapId,display);
            }
            var linearScreen=GetOrLoadTexture("BridgeMonitorLinear.rawtex");
            Texture2D detail=null;
            string detailPath=Path.Combine(_assetsDir,"bridge_contact.r8");
            if(File.Exists(detailPath) && new FileInfo(detailPath).Length==4096*4096 &&
                SystemInfo.SupportsTextureFormat(TextureFormat.R8) && shader!=null){
                detail=new Texture2D(4096,4096,TextureFormat.R8,true,true)
                    {name="Bridge.CabinContact",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,anisoLevel=4};
                Il2CppBridge.LoadCabinContact(detail,File.ReadAllBytes(detailPath));
                detail.Apply(true,true);_textures[detail.name]=detail;
            }
            void BindMonitor(Material m) {
                if(linearScreen!=null && m.GetTexture(BaseMapId)?.name=="s_aimo_console_02_d_76392.rawtex") {
                    linearScreen.anisoLevel=9;
                    m.SetTexture(BaseMapId,linearScreen);
                    m.SetFloat(UseGiFlattenId,3f);
                }
            }
            int batches=0,assigned=0,unmatched=0;
            foreach(var item in rules.instances)
            {
                var node=room.Find(item.name);
                if (node==null || item.mesh<0 || item.mesh>=meshLibrary.Length)continue;
                var mesh=meshLibrary[item.mesh];
                var mf=node.GetComponent<MeshFilter>();
                var mr=node.GetComponent<MeshRenderer>();
                if (mf==null||mr==null||mf.sharedMesh!=mesh||mesh.subMeshCount!=1||
                    mesh.GetIndexCount(0)!=item.triangles*3||mr.sharedMaterial==null)continue;
                Material original=mr.sharedMaterial;
                if(!original.name.StartsWith(item.material,StringComparison.OrdinalIgnoreCase))continue;
                int[] indices=mesh.GetTriangles(0);
                var buckets=new Dictionary<int,List<int>>();
                for(int k=0;k<item.runs.Length;k+=2)
                {
                    int start=item.runs[k],id=item.runs[k+1];
                    int end=k+2<item.runs.Length?item.runs[k+2]:item.triangles;
                    if(!buckets.TryGetValue(id,out var bucket))buckets[id]=bucket=new List<int>();
                    for(int j=start*3;j<end*3;j++)bucket.Add(indices[j]);
                }
                if(buckets.Sum(x=>x.Value.Count)!=indices.Length)continue;
                var part=Instantiate(mesh);
                _meshes.Add(part);
                _finalizeStaticMeshes?.Add(part);
                part.name=mesh.name+"_perProbe";
                part.subMeshCount=buckets.Count;
                PrepareRoomVertices(item,mesh,part,buckets);
                var variant=new Material[buckets.Count];
                int s=0;
                foreach(var batch in buckets)
                {
                    part.SetTriangles(batch.Value.ToArray(),s,false);
                    variant[s]=original;
                    if(batch.Key>=0)
                    {
                        SurfaceGroup group=rules.groups[batch.Key];
                        Cubemap cube=GetOrLoadCubemap(group.probe);
                        if(cube!=null)
                        {
                            var mat=new Material(original){shader=shader,name=item.material+"@"+batch.Key};
                            _materials.Add(mat);
                            mat.SetTexture("_SourceReflection",cube);
                            if(detail!=null && mat.HasProperty("_SourceIrradiance"))mat.SetTexture("_SourceIrradiance",detail);
                            if(spotDepth!=null)mat.SetTexture("_SourceSunDepth",spotDepth);
                            SurfaceResponse response=null;
                            rules.response?.TryGetValue(mat.name,out response);
                            mat.SetFloat(TutorialId,response?.slope ?? 1f);
                            mat.SetVector(OnHitColorId,ToVec3(response?.bias,Vector3.zero));
                            Vector3 root=StageRoot.transform.position;
                            mat.SetVector(TutorialColorId,new Vector4(root.x,root.y,root.z,0));
                            mat.SetVector(FinalTintId,new Vector4(group.smo[2],group.smo[1],group.smo[3],.5f));
                            var a=mat.GetVector(AoeSelectColorId);a.w=group.smo[0];mat.SetVector(AoeSelectColorId,a);
                            bool isConsole=item.material=="s_Aimo_console_02";
                            bool isPanel=item.material=="s_Aimo_fencel_02";
                            bool tableTop=item.material=="s_Aimo_table_01" && batch.Key==14 && display!=null;
                            mat.SetFloat(UseGiFlattenId,isConsole?2f:(isPanel||group.rail!=0)?1f:0f);
                            if(tableTop)
                            {
                                mat.SetTexture("_SourceColorLut",display);
                                mat.SetFloat(UseGiFlattenId,6f);
                            }
                            if (isConsole) BindMonitor(mat);
                            mat.SetFloat(ConcealLerpId,item.material=="s_Aimo_machine_01"?1f:0f);
                            mat.SetFloat(HoloIntensityId,group.gain);
                            mat.SetFloat(HoloWidthId,group.spot?1f:0f);
                            foreach(int id in new[]{BaseMapId,BumpMapId,RampMapId}){
                                var tex=mat.GetTexture(id);
                                if(tex!=null)tex.anisoLevel=9;
                            }
                            if(isPanel || isConsole || group.rail!=0)
                            {
                                mat.SetFloat(EnableHoloScanId,1f);
                                if(display!=null)mat.SetTexture("_SourceColorLut",display);
                                foreach(int id in new[]{BaseMapId,BumpMapId,RampMapId,RmoTexId})
                                {
                                    Texture tex=mat.GetTexture(id);
                                    if(tex!=null) tex.anisoLevel=9;
                                }
                            }
                            else mat.SetFloat(EnableHoloScanId,.11f);
                            mat.SetFloat(EmissiveIntensityId,.72f);
                            mat.SetVector(HoloColorId,new Vector4(.88f,1f,1.04f,1f));
                            if(item.material=="s_Aimo_floor_01a")
                            {
                                // Upper deck receives very little direct light under the canopy.
                                mat.SetFloat(HoloIntensityId,group.gain*.016f);
                                mat.SetFloat(EmissiveIntensityId,.33f);
                                mat.SetFloat(EnableHoloScanId,.02f);
                                mat.SetVector(HoloColorId,new Vector4(1.02f,.96f,.92f,1f));
                            }
                            if(item.material=="s_Aimo_floor_01")
                            {
                                mat.SetFloat(EmissiveIntensityId,.66f);
                                mat.SetFloat(EnableHoloScanId,.24f);
                            }
                            if (group.deck!=0)
                            {
                                // Keep the original material response keys for a direct switchback.
                                var key=item.material+"@"+17;
                                mat.name=item.material+"@"+group.deck;
                                if (rules.response.TryGetValue(key,out var k))
                                {
                                    mat.SetFloat(TutorialId,k.slope);
                                    mat.SetVector(OnHitColorId,ToVec3(k.bias,Vector3.zero));
                                }
                                mat.SetTexture("_SourceColorLut",display);
                                mat.SetFloat(UseGiFlattenId,4f);
                                mat.SetFloat(EnableHoloScanId,1f);
                            }
                            if(DaisRail(item,batch.Key))
                            {
                                mat.SetFloat(UseGiFlattenId,batch.Key==40?8f:7f);
                                if(display!=null)mat.SetTexture("_SourceColorLut",display);
                                foreach(int id in new[]{BaseMapId,BumpMapId,RampMapId})
                                {
                                    Texture map=mat.GetTexture(id);
                                    if(map!=null)map.anisoLevel=12;
                                }
                            }
                            float planar=original.GetVector(DissolveTexStId).x;
                            if(planar>.005f) _floorMaterials.Add(new BridgeFloorMaterialEntry{Mat=mat,Weight=.93f});
                            variant[s]=mat;
                            assigned+=batch.Value.Count/3;
                        }
                    }
                    if(variant[s]==original)unmatched+=batch.Value.Count/3;
                    s++;
                }
                mf.sharedMesh=part;
                mr.sharedMaterials=variant;
                batches++;
            }
            // Frame 16834 EID 3993. The small unbaked monitor has its own
            // environment probe and must not inherit the console atlas binding.
            var screen=room.Find("BR_0113_s_Aimo_fencel_05_01");
            var monitor=screen!=null ? screen.GetComponent<MeshRenderer>() : null;
            if(monitor!=null && monitor.sharedMaterial!=null && monitor.sharedMaterial.name=="s_Aimo_console_02")
            {
                var cube=GetOrLoadCubemap("ReflectionProbe-0.rawcube");
                if(cube!=null)
                {
                    var panel=new Material(monitor.sharedMaterial){shader=shader,name="Bridge.Monitor"};
                    _materials.Add(panel);
                    panel.SetTexture("_SourceReflection",cube);
                    if(display!=null)panel.SetTexture("_SourceColorLut",display);
                    panel.SetVector(TutorialColorId,StageRoot.transform.position);
                    panel.SetFloat(UseGiFlattenId,2f);
                    BindMonitor(panel);
                    panel.SetFloat(HoloIntensityId,.39312321f);
                    panel.SetFloat(HoloWidthId,1f);
                    panel.SetFloat(EnableHoloScanId,1f);
                    panel.SetVector(AoeSelectColorId,new Vector4(0,.43053007f,1,1));
                    panel.SetVector(FinalTintId,Vector4.one);
                    if(spotDepth!=null)panel.SetTexture("_SourceSunDepth",spotDepth);
                    monitor.sharedMaterial=panel;
                    _log?.LogInfo("[Bridge] Console monitor on unbaked SMOE path.");
                }
            }
            _log?.LogInfo($"[Bridge] Per-draw lighting: {batches} batches, {assigned} matched and {unmatched} fallback triangles.");
        }
    }
}
