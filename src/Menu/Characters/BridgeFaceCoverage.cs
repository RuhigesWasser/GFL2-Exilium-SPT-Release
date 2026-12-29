using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // The refit stack composites its HDR particles onto a finished portrait.
        // A depth test on its own cannot separate a contact lens from the sclera,
        // and the near half of a flat cheek stamp can cut into a turning face.
        // Render the actual current submeshes, including blink shapes, once.
        private sealed class FaceCoverage:IDisposable
        {
            private const CameraEvent BeforeEye=CameraEvent.BeforeForwardOpaque;
            private static readonly int ReceiverId=Shader.PropertyToID("_SourceBridgeFace");
            private static readonly int ResponseId=Shader.PropertyToID("_OnHitColor");
            private static readonly int SizeId=Shader.PropertyToID("_TutorialColor");
            private readonly Camera _camera;
            private readonly SpawnedDollActor _actor;
            private readonly Shader _mask,_alpha,_add,_flush;
            private readonly bool _skin;
            private readonly List<Material> _draw=new List<Material>();
            private readonly List<Material> _pigments=new List<Material>();
            private readonly EffectCue[] _gates;
            private CommandBuffer _pass;
            private RenderTexture _coverage;
            private int _width,_height;
            private bool _on;
            internal static int Kind(string bone){
                if(bone=="Face_Eye_L"||bone=="Face_Eye_R")return 1;
                if(bone=="Head_M")return 2;
                return 0;
            }
            internal static FaceCoverage Open(FaceLibrary library,Camera camera,SpawnedDollActor actor,FaceInfo info,string directory){
                if(!camera||!actor.HeadRenderer || !Array.Exists(info.sockets,c=>Kind(c.bone)!=0))return null;
                try{return new FaceCoverage(library.Light(directory),camera,actor,info);}
                catch(Exception fault){
                    Plugin.Log?.LogWarning("[Contact] Receiver unavailable: "+fault.GetBaseException().Message);
                    return null;
                }
            }
            private FaceCoverage(AssetBundle library,Camera camera,SpawnedDollActor actor,FaceInfo info){
                Shader Require(string id){
                    var p=Il2CppBridge.LoadAsset<Shader>(library,"assets/bridge/"+id+".shader");
                    if(!p||!p.isSupported)throw new InvalidDataException("Missing receiver "+id);
                    return p;
                }
                _camera=camera;_actor=actor;
                _mask=Require("facemask");_alpha=Require("irisover");_add=Require("irisadd");_flush=Require("flush");
                _skin=Array.Exists(info.sockets,c=>Kind(c.bone)==2);
                _gates=Array.FindAll(info.sockets,c=>Kind(c.bone)!=0);
            }

            private static Vector3 Response(int kind,string name){
                if(kind==2)return new Vector3(3,.069f,0);
                switch(name){
                    // Wide fills and thresholded colour ramps have substantial
                    // HDR energy and are never allowed to replace eye pigment.
                    case "glow_2116": case "wb_glow_441":
                    case "glow_eye_7000":case "glow_add_7001":case "glow_add_7022":
                    case "wb_lewis_eye_401":case "glow010_201":case "glow_blend_7002":
                    case "wb_mask_429":case "wb_ramp_417":
                    case "glow_9102_as03":case "glow_9101_td":case "glow_9102_td":
                    case "glow_9102_as01":case "glow_9102_as02":case "glow_9100_td":
                    case "glow_9055":case "glow_9056":case "wb_glow_447":
                        return new Vector3(2,.28f,0);
                    // Rings, rolling sweeps and small coloured accents.
                    case "wb_heart_414":case "heart_003":
                        return new Vector3(1.35f,.39f,0);
                    case "yuan_mo_7000":case "ring_6007":case "eye_glow_ha_7001":
                    case "wb_saoguang_438":case "saoguang_9003":
                        return new Vector3(1,.40f,0);
                    case "glow_9102_as05":case "glow_9102_as04":
                    case "glow_9057":case "glow_9061":case "glow_9062":
                    case "WB_Turbulence_879":case "wb_line_7009":
                        return new Vector3(1,.58f,0);
                    case "star_9007":case "star_151":case "star_050":case "wb_Star423":
                    case "glow_5011_add":case "glow_5010_alpha":case "glow_5010_add":
                    case "glow_5034":case "wb_glow_400":case "glow010_c_201_203":
                        return new Vector3(-1,1,0);
                    default:return new Vector3(0,1,0);
                }
            }
            internal static void Project(FaceCoverage projection,int kind,Material m){
                if(!m||kind==0)return;
                var control=Response(kind,m.name);
                if(projection==null || (m.shader.name!="GFL2Refit/HeldFxLinearAlpha" &&
                    m.shader.name!="GFL2Refit/HeldFxLinearAdd")){
                    // Keep unsupported or modded renderers on their own shader.
                    if(control.x>=2 && m.HasProperty("_BaseColor")){
                        var tint=m.GetVector("_BaseColor");
                        tint.w*=control.x>=3?.036f:.012f;
                        m.SetVector("_BaseColor",tint);
                    }
                    return;
                }
                int queue=m.renderQueue;
                m.shader=kind==2?projection._flush:m.shader.name.EndsWith("Add",StringComparison.Ordinal)?projection._add:projection._alpha;
                m.renderQueue=queue;
                m.SetVector(ResponseId,control);
                projection._pigments.Add(m);
            }
            private Material CoverageMaterial(Color mask,Texture tex=null){
                var m=new Material(_mask){hideFlags=HideFlags.HideAndDontSave,name="Bridge.ContactMask"};
                m.SetVector("_BaseColor",mask);
                m.SetTexture("_BaseMap",tex?tex:Texture2D.whiteTexture);
                _draw.Add(m);
                return m;
            }
            private void Prepare(int width,int height){
                Clear();
                _width=width;_height=height;
                _coverage=new RenderTexture((width+1)/2,(height+1)/2,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                    name="Bridge.FacialCoverage",hideFlags=HideFlags.HideAndDontSave,
                    filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
                };
                if(!_coverage.Create())throw new InvalidOperationException("Facial coverage target");
                _pass=new CommandBuffer{name="Bridge · visible iris and skin"};
                _pass.SetRenderTarget(_coverage);
                _pass.SetViewport(new Rect(0,0,_coverage.width,_coverage.height));
                _pass.ClearRenderTarget(true,true,Color.clear);
                var blank=CoverageMaterial(Color.clear);
                var skin=CoverageMaterial(Color.green);
                foreach(var slot in _actor.Slots){
                    if(!slot || !slot.sharedMesh)continue;
                    bool head=slot==_actor.HeadRenderer;
                    if(!head && !_skin)continue;
                    var parts=slot.sharedMaterials;
                    for(int i=0;i<parts.Length&&i<slot.sharedMesh.subMeshCount;i++){
                        var material=parts[i];
                        if(!material)continue;
                        string n=material.name.ToLowerInvariant();
                        if(n.Contains("shadowproxy")||n.Contains("overlay_")||n.Contains("eyenewadd")||n.Contains("eyenewmul"))continue;
                        Material shade=blank;
                        if(head && n.Contains("eyenew")){
                            var map=material.HasProperty("_BaseMap")?material.GetTexture("_BaseMap"):null;
                            if(!map&&material.HasProperty("_MainTex"))map=material.GetTexture("_MainTex");
                            shade=CoverageMaterial(Color.red,map);
                        }else if(head && n.Contains("faceuber")&&!n.Contains("shetou"))shade=skin;
                        else if(head && !n.Contains("eyelash")&&!n.Contains("fringe")&&!n.Contains("hairuber"))continue;
                        _pass.DrawRenderer(slot,shade,i,0);
                    }
                }
                _pass.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                _pass.SetViewport(new Rect(0,0,width,height));
                foreach(var m in _pigments)if(m){
                    m.SetTexture(ReceiverId,_coverage);
                    m.SetVector(SizeId,new Vector4(1f/width,1f/height,0,0));
                }
            }
            internal void Step(float time){
                bool need=false;
                if(_camera&&_camera.targetTexture&&_pigments.Count!=0)
                    foreach(var cue in _gates)if(time>=cue.start&&time<cue.start+cue.duration){need=true;break;}
                if(need){
                    var target=_camera.targetTexture;
                    if(!_coverage || !_coverage.IsCreated()||_width!=target.width||_height!=target.height)
                        Prepare(target.width,target.height);
                }
                if(need==_on)return;
                if(need)_camera.AddCommandBuffer(BeforeEye,_pass);
                else if(_camera)_camera.RemoveCommandBuffer(BeforeEye,_pass);
                _on=need;
            }
            private void Clear(){
                if(_on&&_camera)_camera.RemoveCommandBuffer(BeforeEye,_pass);
                _on=false;
                _pass?.Release();_pass=null;
                if(_coverage){
                    foreach(var mat in _pigments)if(mat)mat.SetTexture(ReceiverId,null);
                    _coverage.Release();Object.Destroy(_coverage);
                }
                _coverage=null;
                foreach(var m in _draw)if(m)Object.Destroy(m);
                _draw.Clear();
            }
            public void Dispose(){Clear();_pigments.Clear();}
        }
    }
}
