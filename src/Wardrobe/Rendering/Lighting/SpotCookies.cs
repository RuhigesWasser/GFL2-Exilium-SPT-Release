using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    internal sealed class SpotCookies : IDisposable
    {
        private const int Size=256;
        private readonly Texture[] sources=new Texture[4];
        private readonly uint[] stamps=new uint[4];
        internal RenderTexture Atlas{get;private set;}
        internal bool Set(int slot,Light lamp){
            var t=lamp!=null&&lamp.type==LightType.Spot?lamp.cookie:null;
            if(t==null||t.dimension!=TextureDimension.Tex2D||!SystemInfo.supports2DArrayTextures){sources[slot]=null;return false;}
            if(Atlas==null){
                Atlas=new RenderTexture(Size,Size,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                    name="Nearby projected light cookies",dimension=TextureDimension.Tex2DArray,volumeDepth=4,
                    filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                if(!Atlas.Create()){Object.Destroy(Atlas);Atlas=null;return false;}
            }
            if(t==sources[slot]&&t.updateCount==stamps[slot])return true;
            var copy=RenderTexture.GetTemporary(Size,Size,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var old=RenderTexture.active;
            try{Graphics.Blit(t,copy);Graphics.CopyTexture(copy,0,0,Atlas,slot,0);}
            finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(copy);}
            sources[slot]=t;stamps[slot]=t.updateCount;return true;
        }
        public void Dispose(){if(Atlas!=null){Atlas.Release();Object.Destroy(Atlas);Atlas=null;}}
    }
}

