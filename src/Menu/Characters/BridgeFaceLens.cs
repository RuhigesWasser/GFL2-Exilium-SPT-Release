using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        // Counterpart of the two keyed Volume channels on jingtou. Operates
        // on the completed bridge view, never on an EFT/raid post stack.
        private sealed class StudioLens:IDisposable
        {
            private sealed class Keys
            {
                public float rate,sensor,focus,aperture,focal;
                public float[] weight,chroma;
            }
            private readonly BridgeSceneStage _stage;
            private readonly Dictionary<string,Keys> _models;
            private readonly string _file;
            private AssetBundle _library;
            private CommandBuffer _command;
            private Material _material;
            private RenderTexture _copy,_target,_depth;
            internal bool Active=>_command!=null;
            internal float Amount,Spread;
            internal StudioLens(BridgeSceneStage stage,string dir){
                _stage=stage;
                _file=Path.Combine(dir,"contact-optics.bundle");
                _models=Il2CppBridge.DeserializeJson<Dictionary<string,Keys>>(File.ReadAllText(Path.Combine(dir,"lens.json")));
            }
            internal void Step(string model,float time){
                if(!_models.TryGetValue(model,out var k)||time<0 || time*k.rate>=k.weight.Length-1){
                    Clear();return;
                }
                var camera=_stage.StageCamera;
                float frame=time*k.rate;
                int a=(int)frame;
                Amount=Mathf.Clamp01(Mathf.Lerp(k.weight[a],k.weight[a+1],frame-a));
                Spread=Mathf.Clamp01(Mathf.Lerp(k.chroma[a],k.chroma[a+1],frame-a));
                if(Amount<=.0001f && Spread<=.0001f){Clear();return;}
                var displayed=_stage.StageDisplayTexture;
                var depth=_stage.StageRenderTexture;
                if(!displayed||!depth||!_stage._alphaSealQuadMesh||!camera){Clear();return;}
                if(!_library){
                    _library=AssetBundle.LoadFromFile(_file);
                    if(!_library)throw new InvalidDataException("Close lens assets");
                    var shader=Il2CppBridge.LoadAsset<Shader>(_library,"assets/bridge/faceoptics.shader");
                    if(!shader||!shader.isSupported)throw new InvalidDataException("Close lens pass");
                    _material=new Material(shader){name="Bridge.FaceOptics",hideFlags=HideFlags.HideAndDontSave};
                }
                if(!_material)return;
                if(_command!=null&&(_target!=displayed||_depth!=depth))Detach();
                if(_command==null){
                    _target=displayed;_depth=depth;
                    _copy=new RenderTexture(displayed.descriptor){name="Bridge.Look.OpticalCopy",filterMode=FilterMode.Bilinear};
                    _copy.Create();
                    _material.SetTexture(BaseMapId,_copy);
                    _material.SetTexture(BumpMapId,depth,RenderTextureSubElement.Depth);
                    _command=new CommandBuffer{name="Bridge.ProfileOptics"};
                    _material.SetFloat(ConcealLerpId,0);
                    _command.Blit(displayed,_copy);
                    _command.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.Ortho(-1,1,-1,1,-1,1));
                    _command.SetRenderTarget(displayed);
                    _command.SetViewport(new Rect(0,0,displayed.width,displayed.height));
                    _command.DrawMesh(_stage._alphaSealQuadMesh,Matrix4x4.identity,_material,0,0);
                    _command.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                    _command.SetViewProjectionMatrices(camera.worldToCameraMatrix,camera.projectionMatrix);
                    _command.SetViewport(camera.pixelRect);
                    camera.AddCommandBuffer(CameraEvent.AfterEverything,_command);
                }
                float far=1/camera.farClipPlane,near=1/camera.nearClipPlane;
                bool revZ=Il2CppBridge.UsesReversedZBuffer();
                float x=revZ?near-far:far-near;
                float y=revZ?far:near;
                float diameter=k.focal*k.focal/(k.aperture*(k.focus*1000-k.focal));
                _material.SetVector(FinalTintId,new Vector4(1f/displayed.width,1f/displayed.height,x,y));
                _material.SetVector(BaseColorId,new Vector4(Spread,Amount,k.focus,.5f*displayed.height*diameter/k.sensor));
            }
            private void Detach(){
                if(_command!=null){
                    if(_stage&&_stage.StageCamera)_stage.StageCamera.RemoveCommandBuffer(CameraEvent.AfterEverything,_command);
                    _command.Release();_command=null;
                }
                if(_copy){_copy.Release();Object.Destroy(_copy);_copy=null;}
                if(_material){
                    _material.SetTexture(BaseMapId,null);_material.SetTexture(BumpMapId,null);
                }
                _target=_depth=null;
            }
            internal void Clear(){
                Amount=Spread=0;
                if(_command!=null||_copy)Detach();
            }
            public void Dispose(){
                Clear();
                if(_material)Object.Destroy(_material);
                if(_library)_library.Unload(true);
            }
        }
        private StudioLens _cinematicLens;
    }
}
