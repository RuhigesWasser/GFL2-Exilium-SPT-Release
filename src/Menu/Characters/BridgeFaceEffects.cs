#pragma warning disable 0649
using System;
using System.Collections;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using System.Text.Json.Nodes;
using Il2CppInterop.Runtime;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private FaceLibrary _faceAssets;
        private sealed class FaceLibrary:IDisposable
        {
            internal sealed class RenderSlot
            {
                public int[] route;
                public string[] mats;
                public bool custom;
                public string name;
            }
            internal sealed class Template
            {
                public string name;
                public RenderSlot[] surfaces;
            }
            internal readonly Dictionary<string,Template> Prefabs;
            private readonly JsonObject _surfaces;
            private readonly Type _surface,_lease;
            private readonly FieldInfo _textures;
            private readonly MethodInfo _make;
            private readonly AssetBundle _bundle;
            internal FaceLibrary(Assembly assembly,string dir){
                var visual=assembly.GetType("Gfl2.Destroyer.SignatureVisual",true);
                _surface=visual.GetNestedType("Surface",BindingFlags.NonPublic);
                _lease=assembly.GetType("Gfl2.Destroyer.SignatureVisualLease",true);
                _textures=_lease.GetField("Textures",AllFlags);
                _make=visual.GetMethod("EffectMaterial",AllFlags);
                if(_surface==null||_textures==null||_make==null)throw new InvalidDataException("The refit visual library is missing");
                Prefabs=Il2CppBridge.DeserializeJson<Dictionary<string,Template>>(File.ReadAllText(Path.Combine(dir,"templates.json")));
                _surfaces=JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"surfaces.json")))?.AsObject();
                _bundle=AssetBundle.LoadFromFile(Path.Combine(dir,"contact-stage.bundle"));
                if(!_bundle)throw new InvalidDataException("Cannot load native face effects");
            }
            internal T Asset<T>(string tag)where T:UnityEngine.Object{
                var obj=Il2CppBridge.LoadAsset<T>(_bundle,tag);
                if(!obj)throw new InvalidDataException("Missing effect asset "+tag);
                return obj;
            }
            internal Component Lease(GameObject group,bool layered){
                var owner=group.AddComponent(Il2CppType.From(_lease));
                if(layered){
                    _lease.GetField("Held",AllFlags).SetValue(owner,true);
                    _lease.GetField("LinearTarget",AllFlags).SetValue(owner,true);
                }
                return owner;
            }
            internal Material Make(Component lease,string tag){
                if(string.IsNullOrEmpty(tag))return null;
                var token=_surfaces?[tag]?.AsObject();if(token==null)throw new InvalidDataException("Missing surface "+tag);
                var input=Il2CppBridge.DeserializeJson(token.ToJsonString(),_surface);
                var map=(IDictionary)_textures.GetValue(lease);
                try{
                    // Clear borrowed bundle textures even if loading a later map fails.
                    var mapsObj=token["maps"]?.AsObject();
                    if(mapsObj!=null){
                        foreach(var child in mapsObj){
                            string id=child.Value?.GetValue<string>();
                            if(string.IsNullOrEmpty(id)||map.Contains(id))continue;
                            map.Add(id,Asset<Texture2D>(id));
                        }
                    }
                    bool isCustom=token["custom"]!=null && token["custom"].GetValue<bool>();
                    var mat=MainMenuCast.As<Material>(_make.Invoke(null,new object[]{input,lease,isCustom}));
                    if(!mat||!mat.shader||!mat.shader.isSupported)
                        throw new InvalidDataException("Refit effect shader unavailable "+tag);
                    return mat;
                }finally{map.Clear();}
            }
            private AssetBundle _light;
            internal AssetBundle Light(string directory){
                if(!_light)_light=AssetBundle.LoadFromFile(Path.Combine(directory,"contact-light.bundle"));
                if(!_light)throw new InvalidDataException("Missing contact-light");
                return _light;
            }
            public void Dispose(){
                if(_bundle)_bundle.Unload(true);
                if(_light)_light.Unload(true);
            }
        }

        private sealed class FaceEffects:IDisposable
        {
            private sealed class Gate
            {
                internal Transform Root;
                internal float Begin,End;
                internal ParticleSystem[] Emitters;
                internal bool Shown,Ever;
                internal void Set(float clock){
                    bool active=clock>=Begin&&clock<End;
                    if(!Root||active==Shown)return;
                    Shown=active;
                    Root.gameObject.SetActive(active);
                    if(!active)return;
                    Ever=true;
                    foreach(var ps in Emitters)if(ps&&ps.gameObject.activeInHierarchy&& !ps.name.StartsWith("SubEmitter",StringComparison.OrdinalIgnoreCase)){
                        ps.Play(false);
                        if(clock-Begin>.04f)ps.Simulate(Mathf.Min(clock-Begin,End-Begin),false,true,false);
                        if(!ps.isPlaying)ps.Play(false);
                    }
                }
            }
            private sealed class Animated
            {
                internal AnimationClip Curve;
                internal Vector3 Offset;
                internal Quaternion Facing=Quaternion.identity;
                private ParticleSystemRenderer[] _ribbons;
                private MaterialPropertyBlock _stream;
                internal void BindMist(Shader mist){
                    if(!mist||!mist.isSupported)return;
                    _ribbons=Target.GetComponentsInChildren<ParticleSystemRenderer>(true);
                    _stream=new MaterialPropertyBlock();
                    var channels=new List<ParticleSystemVertexStream>();
                    foreach(var renderer in _ribbons){
                        Il2CppBridge.GetParticleVertexStreams(renderer,channels);
                        if(!channels.Contains(ParticleSystemVertexStream.UV2)){
                            // The two split strokes need the distance along
                            // the drawn heart, packed into TEXCOORD0.zw.
                            int uv=channels.IndexOf(ParticleSystemVertexStream.UV);
                            if(uv>=0){
                                channels.Insert(uv+1,ParticleSystemVertexStream.UV2);
                                Il2CppBridge.SetParticleVertexStreams(renderer,channels);
                            }
                        }
                        channels.Clear();
                        var mat=renderer.sharedMaterial;
                        if(!mat||mat.shader==mist||!mat.shader.name.StartsWith("GFL2Refit/Held",StringComparison.Ordinal))continue;
                        var order=mat.renderQueue;
                        mat.shader=mist;mat.renderQueue=order;
                    }
                }
                internal void Sample(float time){
                    if(!Target||!Target.gameObject.activeInHierarchy)return;
                    Curve.SampleAnimation(Target.gameObject,Mathf.Min(time,Curve.length));
                    if(Offset!=Vector3.zero)
                        Target.SetLocalPositionAndRotation(Offset+Facing*Target.localPosition,Facing*Target.localRotation);
                    if(_ribbons==null)return;
                    foreach(var strip in _ribbons){
                        if(!strip)continue;
                        strip.GetPropertyBlock(_stream);
                        float key=_stream.GetFloat("_MaskVal");
                        _stream.SetVector("_OnHitColor",new Vector4(key,.05f,.18f,0));
                        strip.SetPropertyBlock(_stream);
                    }
                }
                internal Transform Target;
            }
            private readonly List<Gate> _gates=new List<Gate>();
            private readonly List<Animated> _animated=new List<Animated>();
            private readonly Dictionary<string,Material> _materials=new Dictionary<string,Material>();
            private readonly List<GameObject> _mounted=new List<GameObject>();
            private readonly Dictionary<string,Transform> _world=new Dictionary<string,Transform>();
            private readonly FaceCoverage _receiver;
            internal int Emitters,SurfaceCount,MissingShaders;
            internal int Gates=>_gates.Count;
            internal int Shown{get{int n=0;foreach(var g in _gates)if(g.Ever)n++;return n;}}
            private static Transform Child(Transform t,int[] route){
                foreach(int i in route)t=t.GetChild(i);
                return t;
            }
            internal FaceEffects(BridgeSceneStage stage,SpawnedDollActor actor,Transform group,FaceInfo info,string directory,bool layered,ResidentOutfit outfit){
                if(info.scenes.Length==0&&info.sockets.Length==0)return;
                var library=stage._faceAssets??(stage._faceAssets=new FaceLibrary(actor.RigInstance.GetType().Assembly,directory));
                var lease=library.Lease(group.gameObject,layered);
                _receiver=layered?FaceCoverage.Open(library,stage.StageCamera,actor,info,directory):null;
                Transform Spawn(string asset,Transform parent,int kind=0){
                    var prefab=library.Asset<GameObject>(asset);
                    var obj=Object.Instantiate(prefab,parent,false);
                    obj.SetActive(false);
                    var template=library.Prefabs[asset];obj.name=template.name;
                    SetLayerRecursively(obj.transform,BridgeLayer);
                    foreach(var slot in template.surfaces){
                        var t=Child(obj.transform,slot.route);
                        var renderer=t.GetComponent<Renderer>();
                        if(t.name!=slot.name||!renderer)throw new InvalidDataException("FX renderer order "+slot.name);
                        var mats=new Material[slot.mats.Length];
                        for(int i=0;i<slot.mats.Length;i++){
                            var key=slot.mats[i];if(string.IsNullOrEmpty(key))continue;
                            // An effect reused on a hand and a lens needs two
                            // material instances, even if both read one texture.
                            var id=kind==0?key:key+"."+kind;
                            if(!_materials.TryGetValue(id,out var mat)){
                                mat=library.Make(lease,key);
                                FaceCoverage.Project(_receiver,kind,mat);
                                _materials.Add(id,mat);
                            }
                            mats[i]=mat;
                            if(mat.shader.name=="Hidden/InternalErrorShader")MissingShaders++;
                        }
                        renderer.sharedMaterials=mats;
                        SurfaceCount++;
                    }
                    foreach(var ps in obj.GetComponentsInChildren<ParticleSystem>(true)){
                        var main=ps.main;
                        main.useUnscaledTime=true;
                        main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
                        main.stopAction=ParticleSystemStopAction.None;
                        Emitters++;
                    }
                    foreach(var light in obj.GetComponentsInChildren<Light>(true)){
                        light.cullingMask=1<<BridgeLayer;light.shadows=LightShadows.None;
                    }
                    return obj.transform;
                }
                void AddGate(Transform root,float begin,float duration,int seed){
                    root.gameObject.SetActive(false);
                    var ps=root.GetComponentsInChildren<ParticleSystem>(true);
                    if(seed>0)for(int i=0;i<ps.Length;i++){
                        ps[i].useAutoRandomSeed=false;ps[i].randomSeed=(uint)(seed+i);
                    }
                    _gates.Add(new Gate{Root=root,Begin=begin,End=begin+duration,Emitters=ps});
                }
                try{
                    foreach(var entry in info.scenes){
                        var frame=new GameObject("Bridge.Director"){layer=BridgeLayer}.transform;
                        frame.SetParent(group,false);frame.localScale=Vector3.one*info.factor;
                        var scene=Spawn(entry.asset,frame);
                        _world.Add(entry.asset,scene);
                    }
                    foreach(var e in info.controls)AddGate(Child(_world[e.asset],e.route),e.start,e.duration,e.seed);
                    foreach(var e in info.curves){
                        var root=Child(_world[e.asset],e.route);
                        var clip=library.Asset<AnimationClip>(e.clip);
                        // These directorial clips are non-legacy. Only their
                        // own VFX root can receive the authored curves. Using
                        // the resident animator would advance the body twice.
                        if(!clip.legacy&&!root.GetComponent<Animator>()){
                            var animator=root.gameObject.AddComponent<Animator>();
                            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                        }
                        // These two scene clips are authored within the lens
                        // carrier. Its recorded samples are already in bridge
                        // view space, so cancel the editor's half turn once.
                        var item=new Animated{Target=root,Curve=clip};
                        if(e.clip=="a1302d8dabf6cd52e0db3"){
                            // The authored infinite clip has its own transform
                            // track offset. It is not stored in AnimationClip.
                            item.Offset=new Vector3(-.071f,1.102f,.765f);
                            item.Facing=Quaternion.Euler(0,195.00032f,0);
                            _world[e.asset].localRotation=Quaternion.identity;
                        }else if(layered && e.clip=="aeb55463245094735c7a0"){
                            try{
                                var mist=Il2CppBridge.LoadAsset<Shader>(library.Light(directory),"assets/bridge/mist.shader");
                                if(mist&&mist.isSupported){
                                    item.BindMist(mist);
                                    _world[e.asset].localRotation=Quaternion.identity;
                                }
                            }catch(Exception ex){Plugin.Log?.LogWarning("[Contact] Lens mist unavailable: "+ex.Message);}
                        }
                        _animated.Add(item);
                    }
                    foreach(var e in info.scenes){
                        var scene=_world[e.asset];
                        if(!_gates.Exists(c=>c.Root==scene)&&e.active)AddGate(scene,0,info.duration,0);
                    }
                    foreach(var e in info.sockets){
                        if(outfit.Stowed(e.bone))continue;
                        if(!actor.JointIndex.TryGetValue(e.bone,out var index)||!actor.Joints[index])
                            throw new InvalidDataException("Missing effect target "+e.bone);
                        var mount=new GameObject("Bridge.Socket."+e.slot){layer=BridgeLayer};
                        _mounted.Add(mount);
                        mount.transform.SetParent(actor.Joints[index],false);Place27(mount.transform,e.attachment,0);
                        var form=Spawn(e.asset,mount.transform,FaceCoverage.Kind(e.bone));
                        form.SetLocalPositionAndRotation(Pos27(e.pos),Quaternion.Euler(Pos27(e.rot)));
                        form.localScale=Pos27(e.scale);
                        AddGate(form,e.start,e.duration,0);
                    }
                    _gates.Sort((l,r)=>l.Begin.CompareTo(r.Begin));
                }catch{Dispose();throw;}
            }
            internal void Step(float t){
                foreach(var g in _gates)g.Set(t);
                _receiver?.Step(t);
                if(t<0)return;
                foreach(var a in _animated)a.Sample(t);
                foreach(var it in _materials){
                    var mat=it.Value;
                    if(mat&&mat.HasProperty("_InsideHeightBias"))mat.SetFloat("_InsideHeightBias",t);
                }
            }
            public void Dispose(){
                // Socket objects belong to the persistent actor, outside the take's frame.
                try{_receiver?.Dispose();}
                catch(Exception ex){Plugin.Log?.LogWarning("[Contact] Receiver cleanup: "+ex.GetBaseException().Message);}
                foreach(var marker in _mounted){
                    if(!marker)continue;
                    try{
                        try{marker.SetActive(false);}
                        finally{Object.Destroy(marker);}
                    }catch(Exception ex){Plugin.Log?.LogWarning("[Contact] Socket cleanup: "+ex.GetBaseException().Message);}
                }
                _mounted.Clear();
            }
        }
    }
}
