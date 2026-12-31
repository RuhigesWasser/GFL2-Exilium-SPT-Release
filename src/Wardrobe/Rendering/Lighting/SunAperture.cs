using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // Visibility of incident sunlight along parallel rays through this actor's volume.
    // The engine's own material shadow still supplies cutout and animated silhouette detail.
    internal sealed class SunAperture : IDisposable
    {
        private const int Fine=32, Coarse=16, Depth=24, MaxHits=4;
        private static int envRayMask = -1;
        // Map boundary boxes are gameplay barriers. They do not participate
        // in EFT's visible sunlight. Leave physics and camera masks untouched.
        private static readonly int LevelBorderMask=LayerMask.GetMask("LevelBorder");
        internal static int Occluders(int mask) => mask & ~LevelBorderMask;
        internal static int GetSkyBlockerMask()
        {
            if (envRayMask < 0)
            {
                int skip = LayerMask.GetMask("Player", "HitCollider", "Deadbody", "Triggers", "TransparentCollider", "Loot", "Water");
                int m = Physics.DefaultRaycastLayers & ~skip;
                envRayMask = Occluders(m != 0 ? m : Physics.DefaultRaycastLayers);
            }
            return envRayMask;
        }
        private readonly Dictionary<int,bool> opaque=new Dictionary<int,bool>();
        // On IL2CPP, NativeArray<T> is a reference wrapper class that also overloads op_Inequality
        // (which calls Equals -> Il2CppObjectBaseToPtrNotNull and throws NRE when compared to null).
        private static bool IsAllocated<T>(NativeArray<T> arr) where T : unmanaged =>
            !object.ReferenceEquals(arr, null) && arr.IsCreated;
        private NativeArray<RaycastCommand> rays;
        private NativeArray<RaycastHit> hits;
        private JobHandle job;
        private Texture3D texture;
        private readonly byte[] valuesFine=new byte[Fine*Fine*Depth];
        private readonly byte[] valuesCoarse=new byte[Coarse*Coarse*Depth];
        private readonly byte[][] volumeCpu=new byte[2][];
        private readonly Texture3D[] volumes=new Texture3D[2];
        private Grid prior;
        private Texture3D previous;
        private byte[] shownCpu,previousCpu;
        private double changedAt,blendTime;
        private bool discontinuity;
        private Vector3 requestCenter;
        private int activeSlot;
        private int scheduledFrame=-1;
        private bool pending,valid;
        private double checkedAt;
        private struct Grid {internal Vector3 Center,Right,Up,Light;internal float Radius;internal int Width;}
        private Grid shown,scheduled;
        private Transform owner;
        internal Texture3D Texture {get{return valid?texture:null;}}
        internal Texture3D Previous {get{return previous!=null?previous:texture;}}
        internal float OpenFraction {get;private set;}
        private float Blend {get{return previous==null?1f:Mathf.SmoothStep(0,1,Mathf.Clamp01((float)((Time.unscaledTimeAsDouble-changedAt)/blendTime)));}}
        internal float At(Vector3 point){
            if(!valid)return 1f;
            float result=Sample(texture,shownCpu,shown,point);float t=Blend;
            return t>=1?result:Mathf.LerpUnclamped(Sample(previous,previousCpu,prior,point),result,t);
        }
        private static float SampleCpu(byte[] data,int w,float u,float v,float z){
            float fx=Mathf.Clamp(u*w-0.5f,0f,w-1f);
            float fy=Mathf.Clamp(v*w-0.5f,0f,w-1f);
            float fz=Mathf.Clamp(z*Depth-0.5f,0f,Depth-1f);
            int x0=(int)fx,y0=(int)fy,z0=(int)fz;
            int x1=Math.Min(x0+1,w-1),y1=Math.Min(y0+1,w-1),z1=Math.Min(z0+1,Depth-1);
            float tx=fx-x0,ty=fy-y0,tz=fz-z0;
            int slice=w*w;
            float c000=data[z0*slice+y0*w+x0],c100=data[z0*slice+y0*w+x1];
            float c010=data[z0*slice+y1*w+x0],c110=data[z0*slice+y1*w+x1];
            float c001=data[z1*slice+y0*w+x0],c101=data[z1*slice+y0*w+x1];
            float c011=data[z1*slice+y1*w+x0],c111=data[z1*slice+y1*w+x1];
            float c00=c000+(c100-c000)*tx,c10=c010+(c110-c010)*tx;
            float c01=c001+(c101-c001)*tx,c11=c011+(c111-c011)*tx;
            float c0=c00+(c10-c00)*ty,c1=c01+(c11-c01)*ty;
            return (c0+(c1-c0)*tz)*(1f/255f);
        }
        private static float Sample(Texture3D field,byte[] cpuData,Grid grid,Vector3 point){
            Vector3 d=(point-grid.Center)*(.5f/grid.Radius);
            float u=.5f+Vector3.Dot(d,grid.Right),v=.5f+Vector3.Dot(d,grid.Up),w=.5f+Vector3.Dot(d,grid.Light);
            float val=(cpuData!=null && cpuData.Length>=grid.Width*grid.Width*Depth)
                ? SampleCpu(cpuData,grid.Width,u,v,w)
                : (WardrobeIl2CppCompat.HasTex3DGetPixelBilinear && field!=null ? field.GetPixelBilinear(u,v,w).r : 1f);
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.40f,.60f,val));
        }
        private static readonly Dictionary<int,bool> colliderTransmits=new Dictionary<int,bool>(2048);
        internal static bool TransmitsCollider(Collider c){
            if(c==null)return false;
            int id=c.GetInstanceID();
            if(colliderTransmits.TryGetValue(id,out bool cached))return cached;
            if(colliderTransmits.Count>8192)colliderTransmits.Clear();
            var pm=c.sharedMaterial;
            bool transmits=Transmits(c.name) || (pm!=null && Transmits(pm.name));
            colliderTransmits[id]=transmits;
            return transmits;
        }
        internal static bool Transmits(string name){
            if(string.IsNullOrEmpty(name))return false;
            return name.IndexOf("glass",StringComparison.OrdinalIgnoreCase)>=0 || name.IndexOf("chainfence",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("chainlink",StringComparison.OrdinalIgnoreCase)>=0 || name.IndexOf("grate",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("foliage",StringComparison.OrdinalIgnoreCase)>=0;
        }
        private bool Blocks(Collider c){
            if(c==null)return false;
            int id=c.GetInstanceID();if(opaque.TryGetValue(id,out bool value))return value;
            if(opaque.Count>4096)opaque.Clear();
            value=!(owner!=null&&c.transform.IsChildOf(owner)) && !Transmits(c.name) && !(c.sharedMaterial!=null&&Transmits(c.sharedMaterial.name));
            var surface=c.GetComponent<Renderer>();
            if(value && surface!=null && surface.enabled && surface.sharedMaterial!=null){
                var mat=surface.sharedMaterial;value=surface.shadowCastingMode!=UnityEngine.Rendering.ShadowCastingMode.Off &&
                    !string.Equals(mat.GetTag("RenderType",false,""),"Transparent",StringComparison.OrdinalIgnoreCase);
            }
            opaque[id]=value;return value;
        }
        private Grid Basis(Vector3 center,Vector3 light,float radius,int width){
            Vector3 refAxis=Mathf.Abs(light.y)<.96f?Vector3.up:Vector3.forward;
            var right=valid?Vector3.ProjectOnPlane(shown.Right,light):Vector3.zero;
            if(right.sqrMagnitude<.05f)right=Vector3.Cross(refAxis,light);
            right.Normalize();var up=Vector3.Cross(light,right).normalized;
            float cell=2*radius/width;
            float x=Vector3.Dot(center,right),y=Vector3.Dot(center,up),z=Vector3.Dot(center,light);
            center+=right*(Mathf.Round(x/cell)*cell-x)+up*(Mathf.Round(y/cell)*cell-y)+light*(Mathf.Round(z/(2*radius/Depth))*(2*radius/Depth)-z);
            return new Grid{Center=center,Right=right,Up=up,Light=light,Radius=radius,Width=width};
        }
        // A carried volume must not outlive the camera/actor that sampled it.
        // Dispose/rebuild is unnecessary when primary ownership changes.
        internal void Suspend(){
            CompletePendingDiscard();
            valid=false;
            previous=null;
        }
        internal void CompletePendingDiscard(){
            if(!pending)return;
            job.Complete();pending=false;scheduledFrame=-1;
        }
        internal void CompleteIfStale(int currentFrame){
            if(!pending)return;
            if(scheduledFrame<0 || currentFrame-scheduledFrame>=3){
                if(job.IsCompleted && (ReferenceEquals(owner,null) || owner!=null))Finish();
                else CompletePendingDiscard();
            }
        }
        internal void Update(Vector3 position,float radius,Light sun,Vector3 direction,Transform self,double now,bool reducedRes=false){
            if(sun==null || !sun.isActiveAndEnabled || sun.intensity<=0 || direction.sqrMagnitude<.5f){CompletePendingDiscard();valid=false;return;}
            if(pending && (job.IsCompleted || (scheduledFrame>=0 && Time.frameCount-scheduledFrame>=2)))Finish();
            bool moved=!valid || (position-requestCenter).sqrMagnitude>.10f*.10f || Vector3.Dot(shown.Light,direction)<.99998f;
            bool jump=!valid || (position-shown.Center).sqrMagnitude>1.5f*1.5f || Vector3.Dot(shown.Light,direction)<.97f;
            // Avoid synchronous Finish() during the first two frames so worker threads finish asynchronously;
            // bounded completion at >=2 frames (or >=3 in CompleteIfStale) keeps RaycastCommand's internal
            // JobTempAlloc inside Unity's 4-frame lifetime.
            if(pending)return;
            double moveInterval=reducedRes?.24:.16;
            double idleInterval=reducedRes?.80:.60;
            if(!jump && now-checkedAt<(moved?moveInterval:idleInterval))return;
            if(self!=owner){opaque.Clear();owner=self;}
            if(!IsAllocated(rays)){
                rays=new NativeArray<RaycastCommand>(2*Fine*Fine,Allocator.Persistent);
                hits=new NativeArray<RaycastHit>(2*Fine*Fine*MaxHits,Allocator.Persistent);

            }
            if(!jump && previous!=null && Blend<1f)return;
            int width=reducedRes?Coarse:Fine;discontinuity=jump;requestCenter=position;
            scheduled=Basis(position,direction.normalized,Mathf.Clamp(radius,1.55f,2.2f),width);checkedAt=now;
            float r=scheduled.Radius;var extent=scheduled.Light*r;
            float distance=Mathf.Max(80,QualitySettings.shadowDistance);
            var query=new QueryParameters(GetSkyBlockerMask(),false,QueryTriggerInteraction.Ignore,true);
            for(int y=0;y<width;y++)for(int x=0;x<width;x++){
                int i=y*width+x;var p=scheduled.Center+scheduled.Right*((2*x+1-width)*r/width)+scheduled.Up*((2*y+1-width)*r/width)+extent;
                rays[2*i]=new RaycastCommand(p,scheduled.Light,query,distance);
                rays[2*i+1]=new RaycastCommand(p,-scheduled.Light,query,2*r);
            }
            int commands=2*width*width;
            job=RaycastCommand.ScheduleBatch(rays.GetSubArray(0,commands),hits.GetSubArray(0,commands*MaxHits),32,MaxHits,default(JobHandle));pending=true;scheduledFrame=Time.frameCount;
            JobHandle.ScheduleBatchedJobs();
        }
        private void Finish(){
            job.Complete();
            pending=false;scheduledFrame=-1;float radius=scheduled.Radius;int opens=0,width=scheduled.Width,columns=width*width,level=1-activeSlot;
            byte[] values=width==Coarse?valuesCoarse:valuesFine;
            for(int i=0;i<columns;i++){
                float blocker=-radius-.1f;
                for(int k=0;k<MaxHits;k++){
                    var hit=hits[(2*i)*MaxHits+k];if(hit.collider==null)break;
                    if(Blocks(hit.collider)){blocker=radius+.1f;break;}
                }
                if(blocker<radius)for(int k=0;k<MaxHits;k++){
                    var hit=hits[(2*i+1)*MaxHits+k];if(hit.collider==null)break;
                    if(Blocks(hit.collider))blocker=Mathf.Max(blocker,Vector3.Dot(hit.point-scheduled.Center,scheduled.Light));
                }
                if(blocker<0)opens++;
                for(int z=0;z<Depth;z++){
                    float pos=(2*z+1-Depth)*radius/Depth;
                    values[z*columns+i]=(byte)(pos>=blocker?255:0);
                }
            }
            if(volumes[level]!=null && volumes[level].width!=width){
                if(Gfl2Ref.Same(previous,volumes[level])){previous=null;previousCpu=null;}
                Object.Destroy(volumes[level]);volumes[level]=null;
            }
            if(volumes[level]==null)volumes[level]=new Texture3D(width,width,Depth,TextureFormat.R8,false){name="Character sunlight through scene geometry",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            var candidate=volumes[level];
            if(!Gfl2Bool.Texture3DSetPixelData(candidate,values,0)){
                OpenFraction=opens/(float)columns;
                return;
            }
            candidate.Apply(false,false);
            previous=valid&&!discontinuity?texture:null;previousCpu=valid&&!discontinuity?shownCpu:null;prior=shown;activeSlot=level;
            double now=Time.unscaledTimeAsDouble;blendTime=Math.Min(.16,Math.Max(.075,now-changedAt));changedAt=now;
            int expectedLen=width*width*Depth;
            if(volumeCpu[level]==null || volumeCpu[level].Length!=expectedLen)volumeCpu[level]=new byte[expectedLen];
            Buffer.BlockCopy(values,0,volumeCpu[level],0,expectedLen);
            shownCpu=volumeCpu[level];
            texture=candidate;shown=scheduled;valid=true;OpenFraction=opens/(float)columns;
        }
        internal void Write(Vector4[] data,Matrix4x4 toWorld,bool use){
            data[28]=Vector4.zero;if(!use||!valid)return;
            WriteGrid(data,24,shown,toWorld);
            WriteGrid(data,29,previous!=null?prior:shown,toWorld);
            data[27]=new Vector4(0,0,0,1);data[28]=new Vector4(1,Blend,0,0);
        }
        private static void WriteGrid(Vector4[] data,int offset,Grid grid,Matrix4x4 toWorld){
            Matrix4x4 m=Matrix4x4.identity;float inv=.5f/grid.Radius;
            for(int i=0;i<3;i++){Vector3 v=(i==0?grid.Right:i==1?grid.Up:grid.Light)*inv;m.SetRow(i,new Vector4(v.x,v.y,v.z,.5f-Vector3.Dot(v,grid.Center)));}
            var mapping=m*toWorld;for(int i=0;i<3;i++)data[offset+i]=mapping.GetRow(i);
        }
        public void Dispose(){
            CompletePendingDiscard();if(IsAllocated(rays))rays.Dispose();if(IsAllocated(hits))hits.Dispose();
            foreach(var v in volumes)if(v!=null)Object.Destroy(v);
        }
    }
}

