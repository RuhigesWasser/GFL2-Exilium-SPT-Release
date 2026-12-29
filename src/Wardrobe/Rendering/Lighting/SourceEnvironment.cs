using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Comfort.Common;
using EFT;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
#pragma warning disable 0649 // Field values are supplied by Unity's JsonUtility.
    [Serializable] internal sealed class SourceEnvironmentSet { public float[] clock; public SourceEnvironment[] scenes; public EnvironmentSchedule schedule; }
    [Serializable] internal sealed class SourceEnvironment { public string id,scene; public AuthoredLight lighting; public AuthoredPost post; }
    [Serializable] internal sealed class AuthoredLight { public float[] dir,color; public float key,shadowStrength; public bool characterOnly;public int sampleCount; public SourceProbe[] samples; }
    [Serializable] internal sealed class SourceProbe { public int index; public float[] position,sh; public string cube; public float gain; }
    [Serializable] internal sealed class AuthoredPost
    {
        public string name,lookup;public int tone,bloomType,aoScale,taaQuality;
        public float[] film,filter,vignette,vignetteColor,bloomTints,fogColor,fogScatter,shaftTint;
        public float shaftIntensity,shaftThreshold,shaftDepth,shaftMax,shaftBase,shaftDistance;public int shaftSamples,shaftScale;
        public float contrast,saturation,hue,exposure,lookupStrength,bloom,threshold,bloomClamping,bloomExposure,bloomContrast,bloomSourceMix,bloomMix;
        public float ao,aoRadius,aoPower,aoFalloff,taaSharp,fogNear,fogFar,fogDensity,fogHeight,fogFalloff,fogSecondDensity,fogSecondFalloff,fogHeightOffset,fogMax,fogStart,fogCutoff;
        public bool rounded,whiteCapable,taa,taaAlpha,bloomHigh,toon,fogLinear,fogHeightEnabled;public string[] active;
    }

#pragma warning restore 0649
    internal sealed class SourceEnvironments : IDisposable
    {
        internal readonly Shader Uber,Opaque,Final,Bloom,Temporal,LutBuilder,Shaft;
        internal readonly ComputeShader Gtao;
        private readonly AssetBundle assets;
        private readonly Dictionary<string,SourceEnvironment> scenes=new Dictionary<string,SourceEnvironment>();
        private readonly Dictionary<string,Texture> textures=new Dictionary<string,Texture>();
        internal readonly SourceEnvironment[] Profiles;
        internal readonly int[] GradeIndices;
        internal readonly List<SourceEnvironment> Grades=new List<SourceEnvironment>();
        internal readonly EnvironmentSchedule Schedule;
        internal AuthoredPost WorldSampling {get{return string.IsNullOrEmpty(Schedule.bands[0].outside)?Profiles[0].post:scenes[Schedule.bands[0].outside].post;}}
        private readonly string[] ids;
        internal IEnvironmentInput WorldReader=new EftEnvironmentReader();
        internal SourceEnvironment Preview {get{return scenes[Schedule.preview];}}
        internal EnvironmentMixer NewMixer(){return new EnvironmentMixer(ids,Schedule);}


        internal SourceEnvironments(string folder)
        {
            var set=Newtonsoft.Json.JsonConvert.DeserializeObject<SourceEnvironmentSet>(File.ReadAllText(Path.Combine(folder,"source-environments.json")));
            if(set==null||set.scenes==null||set.scenes.Length==0)throw new InvalidDataException("No source lighting profiles");
            Schedule=set.schedule??LegacySchedule(set.clock);
            Profiles=set.scenes;ids=new string[Profiles.Length];GradeIndices=new int[Profiles.Length];
            for(int i=0;i<Profiles.Length;i++){
                var scene=Profiles[i];
                if(scene.lighting==null||scene.lighting.samples==null||scene.lighting.samples.Length==0||
                    scene.post==null||scene.post.film==null||scene.post.film.Length!=5)throw new InvalidDataException("Incomplete lighting profile "+scene.id);
                scenes.Add(scene.id,scene);ids[i]=scene.id;
                int group=Grades.FindIndex(g=>SameGrade(g.post,scene.post));
                if(group<0){group=Grades.Count;Grades.Add(scene);}
                GradeIndices[i]=group;
            }
            NewMixer(); // Validate foreign keys before taking ownership of any Unity resources.
            assets=AssetBundle.LoadFromFile(Path.Combine(folder,"source-camera.bundle"));
            if(assets==null)throw new InvalidDataException("Native PC camera assets could not be opened");
            try{
                Uber=LoadShader("uber");Opaque=LoadShader("opaque");Final=LoadShader("final");Bloom=LoadShader("bloom");
                Temporal=LoadShader("taa");LutBuilder=LoadShader("lut");Shaft=LoadShader("shaft");
                Gtao=assets.LoadAsset<ComputeShader>("assets/destroyer/native-scene/gtao.compute");
                ReadImages(Path.Combine(folder,"source-images.bin"));
                foreach(var scene in scenes.Values){
                    foreach(var probe in scene.lighting.samples)RequireImage(probe.cube);
                    RequireImage(scene.post.lookup);
                }
            }catch{Dispose();throw;}
        }
        private Shader LoadShader(string key){
            var s=assets.LoadAsset<Shader>("assets/destroyer/native-scene/"+key+".shader");
            if(s==null||!s.isSupported)throw new InvalidDataException("Missing original camera shader "+key);
            return s;
        }
        private void RequireImage(string key){
            if(!string.IsNullOrEmpty(key)&&!textures.ContainsKey(key))throw new InvalidDataException("Missing source image "+key);
        }
        private void ReadImages(string path){
            using(var file=File.OpenRead(path))using(var r=new BinaryReader(file)){
                if(Encoding.ASCII.GetString(r.ReadBytes(8))!="DSENV001")throw new InvalidDataException("Unknown environment image pack");
                int count=r.ReadInt32();
                if(count<1||count>128)throw new InvalidDataException("Invalid source image count");
                for(int i=0;i<count;i++){
                    int n=r.ReadUInt16();if(n<1||n>192)throw new InvalidDataException("Invalid image identifier");
                    string key=Encoding.UTF8.GetString(r.ReadBytes(n));
                    int faces=r.ReadByte(),w=r.ReadInt32(),h=r.ReadInt32(),mips=r.ReadInt32();
                    var format=(TextureFormat)r.ReadInt32();bool linear=r.ReadInt32()==0;
                    var filter=(FilterMode)r.ReadInt32();var wrapU=(TextureWrapMode)r.ReadInt32();var wrapV=(TextureWrapMode)r.ReadInt32();
                    int aniso=r.ReadInt32();float bias=r.ReadSingle();int size=r.ReadInt32();
                    if(w<1||h<1||w>4096||h>4096||mips<1||mips>13||size<1||size>64*1024*1024||size>file.Length-file.Position||textures.ContainsKey(key))
                        throw new InvalidDataException("Invalid source image "+key);
                    var data=r.ReadBytes(size);Texture tex;
                    if(faces==6 && format==TextureFormat.BC6H && w==h){
                        if(!SystemInfo.SupportsTextureFormat(format))throw new NotSupportedException("The map reflection requires BC6H");
                        var cube=new Cubemap(w,format,mips>1);textures.Add(key,cube);
                        if(cube.mipmapCount!=mips)throw new InvalidDataException("Cubemap mip count: "+key);
                        // Unity 6000.5 strips Cubemap.ApplyImpl_Injected; upload each face via Texture2D + GPU CopyTexture.
                        int faceBytes=0;
                        for(int level=0;level<mips;level++){int side=Mathf.Max(1,w>>level),blocks=(side+3)/4;faceBytes+=blocks*blocks*16;}
                        if(faceBytes*6!=size)throw new InvalidDataException("Cubemap size mismatch: "+key);
                        var faceTex=new Texture2D(w,w,format,mips>1,true);
                        var faceBuf=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(faceBytes);
                        try{
                            for(int face=0;face<6;face++){
                                int fOff=face*faceBytes;
                                for(int bi=0;bi<faceBytes;bi++)faceBuf[bi]=data[fOff+bi];
                                faceTex.LoadRawTextureData(faceBuf);
                                faceTex.Apply(false,false);
                                for(int level=0;level<mips;level++)
                                    Graphics.CopyTexture(faceTex,0,level,cube,face,level);
                            }
                        }finally{UnityEngine.Object.Destroy(faceTex);}
                        tex=cube;
                    }else if(faces==1 && format==TextureFormat.RGB24 && mips==1 && size==w*h*3){
                        var table=new Texture2D(w,h,format,false,linear);textures.Add(key,table);
                        table.LoadRawTextureData(data);table.Apply(false,true);tex=table;
                    }else throw new InvalidDataException("Unexpected native surface format for "+key);
                    tex.name=key;tex.filterMode=filter;tex.wrapModeU=wrapU;tex.wrapModeV=wrapV;tex.anisoLevel=aniso;tex.mipMapBias=bias;
                }
                if(file.Position!=file.Length)throw new InvalidDataException("Trailing source-image data");
            }
        }
        internal Texture TextureFor(string key){Texture t;return !string.IsNullOrEmpty(key)&&textures.TryGetValue(key,out t)?t:null;}
        internal SourceEnvironment Get(string id){return scenes[id];}
        internal static Vector3 Vec(float[] a){return new Vector3(a[0],a[1],a[2]);}
        internal static Color Rgb(float[] a){return new Color(a[0],a[1],a[2],1);}
        internal static Color LinearKey(AuthoredLight l){return Rgb(l.color).linear*l.key;}
        private static EnvironmentSchedule LegacySchedule(float[] clock)
        {
            if(clock==null||clock.Length!=3)throw new InvalidDataException("Missing original scene clock");
            return new EnvironmentSchedule{preview="studio",halfLife=.55f,bands=new[]{
                new EnvironmentBand{hour=clock[0],transitionHours=1f,outside="day",overcast="cloud",inside="inside"},
                new EnvironmentBand{hour=clock[1],transitionHours=.8f,outside="dusk",inside="inside"},
                new EnvironmentBand{hour=clock[2],transitionHours=.8f,outside="night",inside="insideNight"}}};
        }
        private static bool Equal(float[] a,float[] b){
            if(a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
            return true;
        }
        private static bool SameGrade(AuthoredPost a,AuthoredPost b){
            return a.tone==b.tone && a.exposure==b.exposure && a.hue==b.hue && a.saturation==b.saturation && a.contrast==b.contrast &&
                a.lookup==b.lookup && a.lookupStrength==b.lookupStrength && Equal(a.film,b.film) && Equal(a.filter,b.filter);
        }
        internal void ProbePair(int profile,float openness,out SourceProbe a,out SourceProbe b,out float u)
        {
            var samples=Profiles[profile].lighting.samples;
            float f=Mathf.Clamp01(openness)*(samples.Length-1);int lo=Mathf.FloorToInt(f);
            a=samples[lo];b=samples[Mathf.Min(lo+1,samples.Length-1)];u=f-lo;
        }
        public void Dispose(){
            foreach(var tex in textures.Values)if(tex!=null)Object.Destroy(tex);
            textures.Clear();if(assets!=null)assets.Unload(true);
        }
    }
}
