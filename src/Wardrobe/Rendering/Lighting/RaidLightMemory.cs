using System;
using System.IO;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering
{
    [Serializable]
    internal sealed class RaidLightSample
    {
        public int version=1;public int surfaceResponse;public bool hasDisplayGrade,displayOwnsTone;
        public float hour, cloud, indoors, sky, visibility;public Vector2 highlightRange;
        public Vector3 key, direction,cast;
        public float[] irradiance=new float[27], weights;
        public Vector4[] position=new Vector4[4], color=new Vector4[4], attenuation=new Vector4[4], spotDirection=new Vector4[4];
    }

    // Store directions and light positions in the character's frame so a menu turntable
    // or the next game process can reconstruct the battlefield rig at its own origin.
    internal sealed class RaidLightMemory
    {
        internal RaidLightSample Value {get;private set;}
        private readonly string file;
        private readonly int count;
        private double nextCapture,nextWrite;
        private bool dirty,warned;

        internal RaidLightMemory(int count)
        {
            this.count=count;file=Path.Combine(BepInEx.Paths.CachePath,"gfl2-destroyer-raid-light-v1.json");
            try{if(File.Exists(file)){var saved=Newtonsoft.Json.JsonConvert.DeserializeObject<RaidLightSample>(File.ReadAllText(file));if(Usable(saved))Value=saved;}}
            catch(IOException){}catch(ArgumentException){}
        }
        private bool Usable(RaidLightSample v)
        {
            if(v==null||v.version!=1||v.irradiance?.Length!=27||v.weights?.Length!=count||v.position?.Length!=4||
               v.color?.Length!=4||v.attenuation?.Length!=4||v.spotDirection?.Length!=4||v.direction.sqrMagnitude<.001f)return false;
            float total=0;foreach(float w in v.weights){if(float.IsNaN(w)||w<0||w>1.001f)return false;total+=w;}
            return Mathf.Abs(total-1)<.005f && !float.IsNaN(v.key.sqrMagnitude);
        }
        internal static Quaternion Basis(ICharacterRenderAnchor a)
        {
            var r=a as OriginalRig;
            return r==null?a.LightHead.rotation:Quaternion.LookRotation(r.StageDirection(Vector3.forward),r.StageDirection(Vector3.up));
        }
        // L1 is a vector and L2 a symmetric traceless quadratic form.
        internal static SphericalHarmonicsL2 Rotate(SphericalHarmonicsL2 source,Quaternion rotation)
        {
            var result=new SphericalHarmonicsL2();
            var r=Matrix4x4.Rotate(rotation);
            for(int c=0;c<3;c++){
                result[c,0]=source[c,0];
                var linear=rotation*new Vector3(source[c,3],source[c,1],source[c,2]);
                result[c,3]=linear.x;result[c,1]=linear.y;result[c,2]=linear.z;
                float z=source[c,6],xy=source[c,8];var q=Matrix4x4.zero;
                q.m00=xy-z;q.m11=-xy-z;q.m22=2*z;
                q.m01=q.m10=source[c,4]*.5f;q.m12=q.m21=source[c,5]*.5f;q.m20=q.m02=source[c,7]*.5f;
                var m=r*q*r.transpose;
                result[c,4]=2*m.m01;result[c,5]=2*m.m12;result[c,6]=m.m22*.5f;result[c,7]=2*m.m20;result[c,8]=(m.m00-m.m11)*.5f;
            }
            return result;
        }
        internal void Capture(SubjectEnvironment state,EnvironmentSample env,double now,bool hasDisplayGrade,bool displayOwnsTone,Vector2 highlightRange)
        {
            if(now<nextCapture)return;nextCapture=now+.12;
            if(Value==null)Value=new RaidLightSample{weights=new float[count]};
            var v=Value;v.surfaceResponse=3;v.hasDisplayGrade=hasDisplayGrade;v.displayOwnsTone=displayOwnsTone;v.highlightRange=highlightRange;v.hour=env.Hour;v.cloud=env.Cloud;v.indoors=env.Interior;v.sky=state.Sky;bool measured=now-state.ReplayReadAt<2;v.visibility=measured?state.ReplayVisibility:state.DirectVisibility;
            if(state.Aperture!=null&&state.Aperture.Texture!=null){
                var head=state.Anchor.LightHead.position;var center=state.Anchor.ShadowCenter;
                float opening=(state.Aperture.At(head)+state.Aperture.At(Vector3.Lerp(head,center,.5f))+state.Aperture.At(center))/3f;
                v.visibility=Mathf.Min(v.visibility,opening);
            }
            var inv=Quaternion.Inverse(Basis(state.Anchor));v.key=new Vector3(state.MainColor.r,state.MainColor.g,state.MainColor.b);
            v.direction=inv*state.Direction;v.cast=inv*state.CastVector;
            var sh=Rotate(state.SH,inv);
            for(int i=0;i<count;i++)v.weights[i]=state.Mix[i];
            for(int c=0;c<3;c++)for(int j=0;j<9;j++)v.irradiance[c*9+j]=sh[c,j];
            for(int i=0;i<4;i++){
                var slot=state.LocalLights[i];var p=slot.Position;Vector3 rel=inv*((Vector3)p-(p.w==0?Vector3.zero:state.Anchor.ShadowCenter));
                v.position[i]=new Vector4(rel.x,rel.y,rel.z,p.w);v.color[i]=slot.Color*(state.LocalResponse.DiffuseOnly[i]?0:slot.Weight*state.LocalResponse.Contribution(i))*(measured && slot.Source!=null && slot.Source.GetInstanceID()==state.ReplayLightIds[i]?state.ReplayLocalVisibility[i]:1f);
                v.attenuation[i]=slot.Attenuation;v.attenuation[i].y=state.LocalResponse.Shoulder[i];v.spotDirection[i]=inv*(Vector3)slot.Direction;
            }
            dirty=true;if(now>=nextWrite){nextWrite=now+30;Save();}
        }
        internal void Save(bool synchronous = false)
        {
            if(!dirty||Value==null)return;
            try{
                byte[] bytes=System.Text.Encoding.UTF8.GetBytes(Newtonsoft.Json.JsonConvert.SerializeObject(Value));
                Action<Exception> onErr=e=>{if(!warned){warned=true;Plugin.Log.LogWarning("Unable to save the last raid lighting: "+e.Message);}};
                if(synchronous) AsyncFileReplace.FlushPathSync(file,bytes,onErr,"LightMemory");
                else AsyncFileReplace.Enqueue(file,bytes,onErr,"LightMemory");
                dirty=false;
            }catch(Exception e){if(!warned){warned=true;Plugin.Log.LogWarning("Unable to save the last raid lighting: "+e.Message);}}
        }
    }
}
