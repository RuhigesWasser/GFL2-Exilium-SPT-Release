using System;
using System.IO;
using UnityEngine;
using Il2CppInterop.Runtime;

namespace Tarkov.CharacterRendering
{
    // All consumers of this ABI share the same loaded Unity bundle on the render thread.
    public sealed class SharedRenderShaders : IDisposable
    {
        private static AssetBundle bundle;
        private static Shader world,add,cube,preview,probeVisibility,energy,prefilter,meter,occlusion,edges,scene,mark,restore,solar,layered,stencilReset,scopedScene;
        private static int users;
        private bool released;
        public Shader WorldComposite {get{return world;}}
        public Shader GlobalProbeEnergy {get{return energy??(energy=Read("energy"));}}
        public Shader GlobalProbeFilter {get{return prefilter??(prefilter=Read("prefilter"));}}
        public Shader ProbeVisibility {get{return probeVisibility??(probeVisibility=Read("visibility"));}}
        public Shader PreviewComposite {get{return preview??(preview=Read("preview"));}}
        public Shader CharacterOcclusion {get{return occlusion??(occlusion=Read("characterAO"));}}
        public Shader SolarConfidence {get{return solar??(solar=Read("solarConfidence"));}}
        public Shader LayeredSolar {get{return layered??(layered=Read("layeredSolar"));}}
        public Shader ResetCharacterStencil {get{return stencilReset??(stencilReset=Read("resetStencil"));}}
        public Shader MarkReceiver {get{return mark??(mark=Read("markReceiver"));}}
        public Shader RestoreReceiver {get{return restore??(restore=Read("restoreReceiver"));}}
        public Shader ScopedSceneIrradiance {get{return scopedScene??(scopedScene=Read("scopedSceneLight"));}}
        public Shader SceneIrradiance {get{return scene??(scene=Read("sceneLight"));}}
        public Shader ShadowEdgeHistory {get{return edges??(edges=Read("edges"));}}
        public Shader ExposureHeadroom {get{return meter??(meter=Read("meter"));}}
        public Shader AddColor {get{return add;}}
        public Shader CubemapBlend {get{return cube;}}
        public SharedRenderShaders(string bundlePath)
        {
            if(users==0){
                bundle=AssetBundle.LoadFromFile(bundlePath);
                if(bundle==null)throw new InvalidDataException("Unable to load the character-render host utilities.");
                try{world=Read("world");add=Read("add");cube=Read("cube");}
                catch{bundle.Unload(true);bundle=null;throw;}
            }
            users++;
        }
        private static Shader Read(string name){
            var sh=bundle.LoadAsset("assets/character-render/"+name+".shader",Il2CppType.Of<Shader>())?.TryCast<Shader>();
            if(sh==null||!sh.isSupported)throw new NotSupportedException("Unsupported character-render utility "+name);
            return sh;
        }
        public void Dispose(){
            if(released)return;released=true;
            if(--users>0)return;
            if(bundle!=null)bundle.Unload(true);
            bundle=null;
            world=add=cube=preview=probeVisibility=energy=prefilter=meter=occlusion=edges=scene=mark=restore=solar=layered=stencilReset=scopedScene=null;
        }
    }
}
