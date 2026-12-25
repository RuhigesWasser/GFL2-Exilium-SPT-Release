using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Tarkov.CharacterRendering
{
    // EFT's global capture is not a local reflection probe. Match its low-frequency
    // energy to the irradiance at the subject, prefilter high-resolution radiance
    // for mirror/metallic roughness levels, and synthesize directional emitter lobes indoors.
    public sealed class EnvironmentReflection : IDisposable
    {
        private static readonly Il2CppStructArray<Vector3> Axes = new Il2CppStructArray<Vector3>(new[] {Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back});
        private readonly Il2CppStructArray<Color> light = new Il2CppStructArray<Color>(6);
        private readonly Color[] previous = new Color[6];
        private Texture2D faceScratch;
        private readonly Il2CppStructArray<Color> diffusePixels = new Il2CppStructArray<Color>(SynthSize*SynthSize);
        private readonly Material balance,filter;
        private readonly MaterialPropertyBlock args=new MaterialPropertyBlock();
        private readonly CommandBuffer cb=new CommandBuffer{name="Character environment reflections"};
        private RenderTexture gains,output;
        private Cubemap diffuse;
        private const int SynthSize=16;
        private Vector3[] cachedFaceDirs;
        private Vector3 prevKeyDir;
        private Color prevKeyColor;
        private float prevLocalHash;
        private Texture lastSource;
        private float oldBottom;
        private double next,updated;
        private int sliceFaceCursor;
        private static Vector3 Face(int side,float x,float y){
            switch(side){case 0:return new Vector3(1,-y,-x);case 1:return new Vector3(-1,-y,x);case 2:return new Vector3(x,1,y);
                case 3:return new Vector3(x,-1,-y);case 4:return new Vector3(x,-y,1);default:return new Vector3(-x,-y,-1);}
        }
        public EnvironmentReflection(SharedRenderShaders sh){
            balance=new Material(sh.GlobalProbeEnergy);filter=new Material(sh.GlobalProbeFilter);
        }
        private Vector3[] EnsureFaceDirs(){
            if(cachedFaceDirs!=null)return cachedFaceDirs;
            cachedFaceDirs=new Vector3[6*SynthSize*SynthSize];
            for(int face=0;face<6;face++){
                int baseIdx=face*SynthSize*SynthSize;
                for(int y=0;y<SynthSize;y++){
                    float fy=1f-2f*(y+.5f)/SynthSize;
                    for(int x=0;x<SynthSize;x++){
                        float fx=2f*(x+.5f)/SynthSize-1f;
                        cachedFaceDirs[baseIdx+y*SynthSize+x]=Face(face,fx,fy).normalized;
                    }
                }
            }
            return cachedFaceDirs;
        }
        public Texture FromIrradiance(SphericalHarmonicsL2 sh,double now){
            return FromSceneRig(sh,Vector3.up,Color.clear,null,null,0,now);
        }
        public Texture FromSceneRig(
            SphericalHarmonicsL2 sh,
            Vector3 keyDir,
            Color keyColor,
            Vector4[] emitterDirs,
            Vector4[] emitterColors,
            int emitterCount,
            double now)
        {
            float localHash=0f;
            int validEmitters=emitterDirs!=null&&emitterColors!=null?Mathf.Min(emitterCount,Mathf.Min(emitterDirs.Length,emitterColors.Length)):0;
            for(int e=0;e<validEmitters;e++){
                Vector4 ec=emitterColors[e];
                Vector4 ed=emitterDirs[e];
                localHash+=(ec.x+ec.y*1.7f+ec.z*2.3f)*(1.5f+ed.x*0.3f+ed.y*0.5f+ed.z*0.7f);
            }
            bool fastTransient=Mathf.Abs(localHash-prevLocalHash)>0.45f;
            if(diffuse!=null && now<next && !fastTransient && lastSource==null)return diffuse;
            next=now+(fastTransient?0.18:0.42);lastSource=null;sh.Evaluate(Axes,light);
            bool dirty=diffuse==null||fastTransient||
                (keyDir-prevKeyDir).sqrMagnitude>0.008f||
                ((Vector4)(keyColor-prevKeyColor)).sqrMagnitude>1e-4f;
            for(int i=0;i<6;i++)dirty|=((Vector4)(light[i]-previous[i])).sqrMagnitude>4e-5f;
            if(!dirty)return diffuse;

            if(diffuse==null)diffuse=new Cubemap(SynthSize,TextureFormat.RGBAHalf,true){name="Scene specular+diffuse environment",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            var dirs=EnsureFaceDirs();
            var pixels=diffusePixels;
            bool hasKey=keyColor.maxColorComponent>0.0005f && keyDir.sqrMagnitude>0.001f;
            Vector3 kDir=hasKey?keyDir.normalized:Vector3.up;

            if(faceScratch==null)faceScratch=new Texture2D(SynthSize,SynthSize,TextureFormat.RGBAHalf,true,true){name="Scene reflection face scratch",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            for(int face=0;face<6;face++){
                int baseIdx=face*SynthSize*SynthSize;
                for(int idx=0;idx<SynthSize*SynthSize;idx++){
                    Vector3 n=dirs[baseIdx+idx];
                    Color c=light[n.x>=0?0:1]*(n.x*n.x)+light[n.y>=0?2:3]*(n.y*n.y)+light[n.z>=0?4:5]*(n.z*n.z);
                    float r=Mathf.Max(0f,c.r),g=Mathf.Max(0f,c.g),b=Mathf.Max(0f,c.b);
                    if(hasKey){
                        float kd=Mathf.Max(0f,Vector3.Dot(n,kDir));
                        if(kd>0.05f){
                            float k2=kd*kd,k4=k2*k2,k8=k4*k4,k24=k8*k8*k8;
                            float lobe=k24*0.85f+k4*kd*0.16f;
                            r+=keyColor.r*lobe;g+=keyColor.g*lobe;b+=keyColor.b*lobe;
                        }
                    }
                    for(int e=0;e<validEmitters;e++){
                        Vector4 ed4=emitterDirs[e];
                        Vector3 ed=new Vector3(ed4.x,ed4.y,ed4.z);
                        float d=Mathf.Max(0f,Vector3.Dot(n,ed));
                        if(d>0.05f){
                            float d2=d*d,d4=d2*d2,d8=d4*d4,d16=d8*d8;
                            float lobe=d16*d4*0.65f+d4*0.14f;
                            Vector4 ec=emitterColors[e];
                            r+=ec.x*lobe;g+=ec.y*lobe;b+=ec.z*lobe;
                        }
                    }
                    pixels[idx]=new Color(r,g,b,1f);
                }
                // Unity 6000.5 strips Cubemap.ApplyImpl_Injected; upload via Texture2D.Apply + GPU CopyTexture (with full mip chain).
                faceScratch.SetPixels(pixels);
                faceScratch.Apply(true,false);
                int mips=Mathf.Min(faceScratch.mipmapCount,diffuse.mipmapCount);
                for(int mip=0;mip<mips;mip++)
                    Graphics.CopyTexture(faceScratch,0,mip,diffuse,face,mip);
            }
            for(int i=0;i<6;i++)previous[i]=light[i];
            prevKeyDir=keyDir;prevKeyColor=keyColor;prevLocalHash=localHash;
            return diffuse;
        }
        public Texture FromGlobal(Texture map,Vector4 hdr,SphericalHarmonicsL2 sh,float bottom,double now){
            return FromGlobal(map,hdr,sh,bottom,now,null,128);
        }
        public Texture FromGlobal(Texture map,Vector4 hdr,SphericalHarmonicsL2 sh,float bottom,double now,CommandBuffer asyncTarget,int maxSize){
            if(map==null || map.dimension!=TextureDimension.Cube)return FromIrradiance(sh,now);
            int size=Mathf.Min(Mathf.Clamp(maxSize,32,128),map.width);
            bool fresh=map!=lastSource||output==null||output.width!=size||!output.IsCreated()||gains==null||!gains.IsCreated();
            if(!fresh && now<next && Mathf.Abs(bottom-oldBottom)<.02f)return output;
            float approach=fresh?1:TemporalResponse.Fraction(now-updated,.18f);
            // Time-slice 2 faces per steady-state refresh (full 6 faces on fresh) and queue onto asyncTarget
            // CommandBuffer when available to eliminate main-thread Graphics.ExecuteCommandBuffer GPU pipeline flushes!
            next=now+(fresh?0.32:0.24);updated=now;lastSource=map;oldBottom=bottom;sh.Evaluate(Axes,light);
            if(gains==null||!gains.IsCreated()){Free(ref gains);gains=new RenderTexture(6,1,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Global reflection irradiance ratios",filterMode=FilterMode.Point};gains.Create();}
            if(output==null||output.width!=size||!output.IsCreated()){
                Free(ref output);
                output=new RenderTexture(size,size,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Map reflection at character",dimension=TextureDimension.Cube,
                    useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};output.Create();
            }
            var cmd=asyncTarget??cb;
            if(asyncTarget==null)cmd.Clear();
            cmd.SetRenderTarget(gains,RenderBufferLoadAction.Load,RenderBufferStoreAction.Store);
            if(fresh)cmd.ClearRenderTarget(false,true,Color.white);
            args.Clear();args.SetTexture("_DST8_SpecCube0",map);
            args.SetVector("_BaseColor",new Vector4(hdr.x,hdr.y,approach,hdr.w));
            for(int face=0;face<6;face++){
                var c=light[face];float l=Mathf.Max(0,.2126f*c.r+.7152f*c.g+.0722f*c.b);
                args.SetVector("_AoeSelectColor",new Vector4(Mathf.Max(0f,c.r),Mathf.Max(0f,c.g),Mathf.Max(0f,c.b),1f));
                args.SetVector("_FinalTint",new Vector4(face,Mathf.Min(3,map.mipmapCount-1),l,bottom));
                cmd.SetViewport(new Rect(face,0,1,1));cmd.DrawProcedural(Matrix4x4.identity,balance,0,MeshTopology.Triangles,3,1,args);
            }
            args.SetTexture("_BaseMap",gains);
            int faceCount=fresh?6:2;
            int startFace=fresh?0:sliceFaceCursor;
            if(fresh)sliceFaceCursor=0;
            else sliceFaceCursor=(sliceFaceCursor+faceCount)%6;
            for(int fi=0;fi<faceCount;fi++){
                int face=(startFace+fi)%6;
                for(int mip=0;mip<output.mipmapCount;mip++){
                    int width=Mathf.Max(1,size>>mip);cmd.SetRenderTarget(output,mip,(CubemapFace)face);cmd.SetViewport(new Rect(0,0,width,width));
                    args.SetVector("_FinalTint",new Vector4(face,mip,map.width,bottom));cmd.DrawProcedural(Matrix4x4.identity,filter,0,MeshTopology.Triangles,3,1,args);
                }
            }
            if(asyncTarget==null){
                var prior=RenderTexture.active;try{Graphics.ExecuteCommandBuffer(cb);}finally{RenderTexture.active=prior;}
            }
            return output;
        }
        private static void Free(ref RenderTexture t){if(t!=null){t.Release();Object.Destroy(t);t=null;}}
        public void Dispose(){cb.Release();Object.Destroy(balance);Object.Destroy(filter);Free(ref gains);Free(ref output);if(diffuse!=null)Object.Destroy(diffuse);
            if(faceScratch!=null)Object.Destroy(faceScratch);
        }
    }
}
