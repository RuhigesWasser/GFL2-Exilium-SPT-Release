using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Tarkov.CharacterRendering
{
    // The shader is a small host utility. Sources may be light probes, baked
    // cubes or live render textures from any renderer. Keep the original mip chain.
    public sealed class ReflectionMixer : IDisposable
    {
        private sealed class Input
        {
            internal Texture image;
            internal Vector4 decode;
            internal float weight,energy,targetWeight,targetEnergy,lastDrawn;
            internal uint revision;
        }
        private readonly List<Input> sources=new List<Input>(8);
        private readonly Material blend;
        private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        private readonly CommandBuffer commands=new CommandBuffer{name="Character reflection blending"};
        private RenderTexture result;
        private double previousTime;
        private bool initialized;
        private double nextRefresh;
        private static readonly int ImageId=Shader.PropertyToID("_DST8_SpecCube0"),DecodeId=Shader.PropertyToID("_BaseColor"),OptionsId=Shader.PropertyToID("_FinalTint");
        public ReflectionMixer(Shader shader)
        {
            if(shader==null||!shader.isSupported)throw new ArgumentException("An RGB cubemap blend shader is required.");
            blend=new Material(shader);
        }
        public void Begin()
        {
            foreach(var s in sources){s.targetWeight=0;s.targetEnergy=0;}
        }
        public static Vector4 SanitizeDecode(Vector4 d)
        {
            float x=(float.IsNaN(d.x)||float.IsInfinity(d.x))?1f:Mathf.Clamp(d.x,0f,64f);
            float y=(float.IsNaN(d.y)||float.IsInfinity(d.y))?1f:Mathf.Clamp(d.y,0f,8f);
            float z=(float.IsNaN(d.z)||float.IsInfinity(d.z))?0f:d.z;
            float w=(float.IsNaN(d.w)||float.IsInfinity(d.w))?0f:Mathf.Clamp01(d.w);
            // Prevent GPU `exp2(log2(a) * decode.y)` from evaluating `-INF * 0 = NaN` when an RGBM
            // probe has w > 0, env.a == 0, and y == 0 (which turns pixels pure #000000 in PSPrepare).
            if(w>0.0001f && y<=0.001f){w=0f;y=1f;}
            else if(y<=0.001f){y=1f;}
            return new Vector4(x,y,z,w);
        }
        public void Add(Texture texture,Vector4 decode,float weight)
        {
            if(texture==null || texture.dimension!=TextureDimension.Cube || weight<=0 || float.IsNaN(weight) || float.IsInfinity(weight))return;
            decode=SanitizeDecode(decode);
            Input found=null;
            foreach(var input in sources)if(input.image==texture && input.decode.y==decode.y && input.decode.w==decode.w){found=input;break;}
            if(found==null){found=new Input{image=texture,decode=decode,lastDrawn=-1};sources.Add(found);}
            found.targetWeight+=weight;found.targetEnergy+=weight*Mathf.Max(0,decode.x);
        }
        public Texture Resolve(double now,out Vector4 decode)
        {
            return Resolve(now,out decode,null,128);
        }
        public Texture Resolve(double now,out Vector4 decode,CommandBuffer asyncTarget,int maxSize)
        {
            float t=initialized?TemporalResponse.Fraction(now-previousTime,.16f):1f;
            initialized=true;previousTime=now;float sum=0;int size=1;bool redraw=false;
            for(int i=sources.Count-1;i>=0;i--){
                var s=sources[i];s.weight=Mathf.LerpUnclamped(s.weight,s.targetWeight,t);s.energy=Mathf.LerpUnclamped(s.energy,s.targetEnergy,t);
                if(s.image==null || (s.targetWeight==0 && s.weight<.00005f)){
                    sources.RemoveAt(i);redraw=true;continue;
                }
                size=Mathf.Max(size,s.image.width);sum+=s.weight;
            }
            decode=new Vector4(1,1,0,0);
            if(sources.Count==0||sum<=0)return null;
            if(sources.Count==1){
                var s=sources[0];decode=s.decode;decode.x=s.energy/sum;decode=SanitizeDecode(decode);s.lastDrawn=-1;return s.image;
            }
            size=Mathf.Min(Mathf.Clamp(maxSize,32,128),size);
            if(result==null||result.width!=size||!result.IsCreated()){
                Drop();
                result=new RenderTexture(size,size,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){
                    name="Character blended reflection",dimension=TextureDimension.Cube,useMipMap=true,autoGenerateMips=false,
                    filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
                if(!result.Create())throw new NotSupportedException("Could not create the blended reflection cube");
                redraw=true;
            }
            foreach(var s in sources)
                redraw|=Mathf.Abs(s.energy/sum-s.lastDrawn)>.0006f || (s.image!=null && s.image.TryCast<RenderTexture>()!=null?now>=nextRefresh:s.image.updateCount!=s.revision);
            if(!redraw)return result;
            nextRefresh=now+.22;
            var cmd=asyncTarget??commands;
            if(asyncTarget==null)cmd.Clear();
            for(int face=0;face<6;face++)for(int mip=0;mip<result.mipmapCount;mip++){
                int extent=Mathf.Max(1,size>>mip);
                cmd.SetRenderTarget(result,mip,(CubemapFace)face);
                cmd.SetViewport(new Rect(0,0,extent,extent));cmd.ClearRenderTarget(false,true,Color.clear);
                foreach(var s in sources){
                    if(s.energy<=0)continue;
                    properties.SetTexture(ImageId,s.image);
                    properties.SetVector(DecodeId,new Vector4(1,s.decode.y,0,s.decode.w));
                    properties.SetVector(OptionsId,new Vector4(face,Mathf.Min(mip,s.image.mipmapCount-1),s.energy/sum,0));
                    cmd.DrawProcedural(Matrix4x4.identity,blend,0,MeshTopology.Triangles,3,1,properties);
                }
            }
            if(asyncTarget==null)Graphics.ExecuteCommandBuffer(commands);
            foreach(var s in sources){s.lastDrawn=s.energy/sum;s.revision=s.image.updateCount;}
            return result;
        }
        private void Drop(){if(result!=null){result.Release();Object.Destroy(result);result=null;}}
        public void Dispose(){Drop();commands.Release();Object.Destroy(blend);sources.Clear();}
    }
}
