using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // The directional fallback caches scene geometry. Spotlights reuse the host shadow map,
    // which already includes the host's caster rules and the character geometry.
    internal sealed class SourceShadowAtlas : IDisposable
    {
        internal static int DirMaxSize = 2048;
        internal static int SpotSize = 1024;
        internal static bool AllowNear2x = true;
        private sealed class Capture
        {
            internal RenderTexture Depth,NativeImage;
            internal Light NativeLight;internal CommandBuffer NativeCopy;
            internal readonly MaterialPropertyBlock NativeArguments=new MaterialPropertyBlock();
            internal Matrix4x4 View,Projection,WorldToShadow;
            internal Vector3 Position,Direction;
            internal Quaternion Rotation;
            internal float Radius,Near,Far,Fov;
            internal double Expires;
            internal int Mask,Frame=-1;
            internal readonly MaterialPropertyBlock Copy=new MaterialPropertyBlock();
        }
        private readonly Capture sun=new Capture();
        private readonly Capture[] spots={new Capture(),new Capture(),new Capture(),new Capture()};
        private readonly Light[] owners=new Light[4];
        private readonly bool[] used=new bool[4];
        private readonly Matrix4x4[] spotMatrices=new Matrix4x4[4];
        private Camera camera,host;
        private readonly Shader replacement=Shader.Find("Hidden/Internal-DepthNormalsTexture");
        private readonly Material copy;
        private readonly Mesh triangle;
        private RenderTexture directional,atlas;
        private bool useSun;
        private SourceShadowAtlas worldSource;
        private Matrix4x4 toWorld=Matrix4x4.identity;
        internal bool HasSun {get{return useSun && sun.Depth!=null && sun.Depth.IsCreated();}}
        internal int SpotCount {get{return spotCount;}}
        private int spotCount;
        private Action<CommandBuffer,Vector3,int> drawActor;
        private Action<bool> excludeActor;
        internal Matrix4x4 WorldToSun {get{return worldSource==null?sun.WorldToShadow:worldSource.sun.WorldToShadow*toWorld;}}
        internal RenderTexture Sun {get{return directional;}}
        internal RenderTexture LocalMap {get{return atlas;}}
        internal bool Available {get{return replacement!=null&&SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap);}}
        internal SourceShadowAtlas(Shader depthCopy,Mesh triangle){copy=new Material(depthCopy);this.triangle=triangle;}

        internal void Begin(Camera observer,Action<CommandBuffer,Vector3,int> draw,Action<bool> exclude){
            worldSource=null;toWorld=Matrix4x4.identity;host=observer;drawActor=draw;excludeActor=exclude;
            Array.Clear(used,0,used.Length);spotCount=0;useSun=false;
            if(camera!=null||!Available)return;
            var go=new GameObject("Destroyer map shadow capture"){hideFlags=HideFlags.HideAndDontSave};
            camera=go.AddComponent<Camera>();camera.enabled=false;camera.cameraType=CameraType.Reflection;
            camera.renderingPath=RenderingPath.Forward;camera.clearFlags=CameraClearFlags.Depth;camera.allowHDR=false;
            camera.allowMSAA=false;camera.depthTextureMode=DepthTextureMode.None;camera.useOcclusionCulling=false;camera.aspect=1;
        }
        internal void BeginPreview(Camera observer,SourceShadowAtlas from,Matrix4x4 worldFromPreview,Action<CommandBuffer,Vector3,int> draw){
            worldSource=from;toWorld=worldFromPreview;host=observer;drawActor=draw;useSun=from!=null&&from.HasSun;
            Array.Clear(used,0,used.Length);spotCount=0;
            if(useSun)DepthTarget(ref directional,from.sun.Depth.width,true,"Destroyer preview directional comparison");
        }
        private static RenderTexture DepthTarget(ref RenderTexture value,int size,bool comparison,string name){
            if(value!=null&&value.width==size&&value.IsCreated())return value;
            Free(ref value);
            var desc=new RenderTextureDescriptor(size,size,RenderTextureFormat.Shadowmap,24){
                shadowSamplingMode=comparison?ShadowSamplingMode.CompareDepths:ShadowSamplingMode.RawDepth,msaaSamples=1};
            value=new RenderTexture(desc){name=name,filterMode=comparison?FilterMode.Bilinear:FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            if(!value.Create())throw new InvalidOperationException("Could not allocate "+name);
            return value;
        }
        private void Render(Capture c,int size){
            var old=RenderTexture.active;var dst=DepthTarget(ref c.Depth,size,false,"Destroyer cached map depth");
            try{
                camera.targetTexture=dst;camera.ResetProjectionMatrix();c.View=camera.worldToCameraMatrix;c.Projection=camera.projectionMatrix;
                var uv=Matrix4x4.identity;uv.m00=.5f;uv.m03=.5f;uv.m11=Gfl2Bool.GraphicsUVStartsAtTop()?-.5f:.5f;uv.m13=.5f;
                c.WorldToShadow=uv*GL.GetGPUProjectionMatrix(c.Projection,true)*c.View;
                excludeActor(true);camera.RenderWithShader(replacement,"RenderType");
                c.Copy.SetTexture("_MainTex",dst,RenderTextureSubElement.Depth);c.Frame=Time.frameCount;
                c.Mask=camera.cullingMask;c.Expires=Time.unscaledTimeAsDouble+.10;
            }finally{excludeActor(false);camera.targetTexture=null;RenderTexture.active=old;}
        }

        private void NativeSpot(Capture c,Light lamp,int size,bool updateMatrix){
            // Read the host's actual spotlight shadow, including its custom caster
            // passes and shadow-only geometry. Keep the snapshot when Unity caches it.
            var depth=DepthTarget(ref c.Depth,size,false,"Character host spotlight depth");
            bool freshBind=c.NativeLight!=lamp || c.NativeCopy==null || c.NativeImage==null || !c.NativeImage.IsCreated() || c.NativeImage.width!=size || c.NativeImage.height!=size;
            if(freshBind){
                ReleaseNative(c);
                c.NativeLight=lamp;
                c.NativeImage=new RenderTexture(size,size,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear){
                    name="Character native spotlight input",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                if(!c.NativeImage.Create())throw new InvalidOperationException("Could not allocate native spotlight input");
                var old=RenderTexture.active;
                try{RenderTexture.active=c.NativeImage;GL.Clear(false,true,Gfl2Bool.UsesReversedZBuffer()?Color.black:Color.white);}
                finally{RenderTexture.active=old;}
                c.NativeCopy=new CommandBuffer{name="Character native spotlight snapshot"};
                c.NativeArguments.SetTexture("_MainTex",c.NativeImage);
                c.NativeCopy.SetShadowSamplingMode(BuiltinRenderTextureType.CurrentActive,ShadowSamplingMode.RawDepth);
                c.NativeCopy.Blit(BuiltinRenderTextureType.CurrentActive,c.NativeImage);
                c.NativeCopy.SetRenderTarget(depth);c.NativeCopy.SetViewport(new Rect(0,0,size,size));
                c.NativeCopy.DrawMesh(triangle,Matrix4x4.identity,copy,0,0,c.NativeArguments);
                lamp.AddCommandBuffer(LightEvent.AfterShadowMap,c.NativeCopy);
                // The first native shadow draw happens later in this same camera.
                // Until then the local depth texture contains an unobstructed map.
                var init=new CommandBuffer{name="Initialize spotlight snapshot"};
                try{init.SetRenderTarget(depth);init.SetViewport(new Rect(0,0,size,size));init.DrawMesh(triangle,Matrix4x4.identity,copy,0,0,c.NativeArguments);Graphics.ExecuteCommandBuffer(init);}
                finally{init.Release();RenderTexture.active=old;}
            }
            if(freshBind || updateMatrix){
                c.Copy.SetTexture("_MainTex",depth,RenderTextureSubElement.Depth);
                var saved=camera.targetTexture;
                try {
                    camera.targetTexture=depth;camera.ResetProjectionMatrix();
                    c.View=camera.worldToCameraMatrix;c.Projection=camera.projectionMatrix;
                    var uv=Matrix4x4.identity;uv.m00=.5f;uv.m03=.5f;uv.m11=Gfl2Bool.GraphicsUVStartsAtTop()?-.5f:.5f;uv.m13=.5f;
                    c.WorldToShadow=uv*GL.GetGPUProjectionMatrix(c.Projection,true)*c.View;
                } finally {camera.targetTexture=saved;}
            }
            c.Frame=Time.frameCount;c.Mask=lamp.cullingMask;c.Expires=double.PositiveInfinity;
        }
        private static void ReleaseNative(Capture c){
            if(c.NativeLight!=null && c.NativeCopy!=null)c.NativeLight.RemoveCommandBuffer(LightEvent.AfterShadowMap,c.NativeCopy);
            if(c.NativeCopy!=null)c.NativeCopy.Release();c.NativeCopy=null;c.NativeLight=null;
            Free(ref c.NativeImage);
        }
        private int ComparisonSize(Vector3 center,float radius,int size){
            if(!AllowNear2x)return size;
            // Near a face the skinned caster needs more samples than the cached map.
            // Keep the map capture at its original cost and rasterize the actor at its screen footprint.
            float distance=Mathf.Max(.25f,Vector3.Dot(center-host.transform.position,host.transform.forward));
            float pixelWorld=host.orthographic?2*host.orthographicSize/Mathf.Max(1,host.pixelHeight):
                2*distance*Mathf.Tan(.5f*host.fieldOfView*Mathf.Deg2Rad)/Mathf.Max(1,host.pixelHeight);
            float ratio=(2*radius/size)/Mathf.Max(.0001f,pixelWorld);
            bool near=directional!=null&&directional.width>size?ratio>1.4f:ratio>2.2f;
            return near?Mathf.Min(SystemInfo.maxTextureSize,Mathf.Min(size*2,4096)):size;
        }
        internal void CaptureSun(Vector3 center,float radius,Vector3 dir,int mask){
            useSun=true;float far=Mathf.Max(15f,Mathf.Min(QualitySettings.shadowDistance,100f));
            int dirCap=Mathf.Clamp(DirMaxSize,512,2048);
            int size=Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(radius*4096f/15f)),512,dirCap);
            int characterSize=ComparisonSize(center,radius,size);
            DepthTarget(ref directional,characterSize,true,"Destroyer directional comparison");
            if(sun.Frame>=0 && sun.Depth.IsCreated() && sun.Depth.width==size && sun.Mask==mask && Mathf.Abs(sun.Radius-radius)<.001f &&
                Mathf.Abs(sun.Far-far)<.01f && Time.unscaledTimeAsDouble<sun.Expires && (center-sun.Position).sqrMagnitude<.0256f &&
                Vector3.Dot(dir,sun.Direction)>.99996f)return;
            camera.cullingMask=mask;camera.orthographic=true;camera.orthographicSize=radius;
            camera.nearClipPlane=.05f;camera.farClipPlane=far+2f*radius;
            Vector3 up=sun.Frame>=0?sun.Rotation*Vector3.up:Vector3.up;
            if(Vector3.Cross(up,dir).sqrMagnitude<.0001f)up=Mathf.Abs(dir.z)<.9f?Vector3.forward:Vector3.right;
            var rot=Quaternion.LookRotation(-dir,up);Vector3 right=rot*Vector3.right,vertical=rot*Vector3.up;
            float texel=2*radius/size,x=Vector3.Dot(center,right),y=Vector3.Dot(center,vertical);
            var snapped=center+right*(Mathf.Round(x/texel)*texel-x)+vertical*(Mathf.Round(y/texel)*texel-y);
            camera.transform.SetPositionAndRotation(snapped+dir*(far+radius),rot);
            sun.Position=center;sun.Rotation=rot;sun.Direction=dir;sun.Radius=radius;sun.Far=far;Render(sun,size);
        }
        internal int Spot(Light l,bool exact){
            if(!Available||l==null||!l.isActiveAndEnabled||l.type!=LightType.Spot||l.shadows==LightShadows.None||l.shadowStrength<=0||QualitySettings.shadows==ShadowQuality.Disable)return -1;
            if(worldSource!=null){
                int donor=Array.IndexOf(worldSource.owners,l);
                if(donor<0||!worldSource.used[donor]||worldSource.spots[donor].Depth==null)return -1;
                if(!used[donor]){used[donor]=true;spotCount++;spotMatrices[donor]=worldSource.spotMatrices[donor]*toWorld;}
                int previewTile = worldSource.atlas != null ? worldSource.atlas.width / 2 : Mathf.Clamp(SpotSize, 256, 1024);
                DepthTarget(ref atlas,previewTile*2,true,"Destroyer preview spotlight comparison");return donor;
            }
            int index=Array.IndexOf(owners,l);
            if(index>=0&&used[index])return index;
            if(index<0){
                for(int j=0;j<4;j++)if(!used[j] && (index<0 || spots[j].Frame<spots[index].Frame))index=j;
                if(index<0)return -1;ReleaseNative(spots[index]);owners[index]=l;spots[index].Frame=-1;
            }
            int spotRes=Mathf.Clamp(SpotSize,256,1024);
            var c=spots[index];used[index]=true;spotCount++;DepthTarget(ref atlas,spotRes*2,true,"Destroyer four-light comparison");
            float near=Mathf.Max(.01f,l.shadowNearPlane),far=Mathf.Max(near+.01f,l.range);var tr=l.transform;
            // Host shadow maps use this frame's transform. A centimetre of cached pose
            // error spans dozens of texels at close range. Keep scene geometry cached,
            // but invalidate the projection independently from the depth allocation.
            var position=tr.position;var rotation=tr.rotation;float fov=l.spotAngle;
            bool lampChanged=c.Frame<0 || (exact
                ? !position.Equals(c.Position) || !rotation.Equals(c.Rotation) || fov!=c.Fov || near!=c.Near || far!=c.Far
                : (position-c.Position).sqrMagnitude>0.0001f || Quaternion.Angle(rotation,c.Rotation)>0.05f ||
                    Mathf.Abs(fov-c.Fov)>0.01f || Mathf.Abs(near-c.Near)>0.001f || Mathf.Abs(far-c.Far)>0.01f);
            if(lampChanged){
                c.Near=near;c.Far=far;c.Fov=fov;c.Position=position;c.Rotation=rotation;c.Direction=-tr.forward;
                camera.cullingMask=l.cullingMask;camera.orthographic=false;camera.fieldOfView=c.Fov;camera.nearClipPlane=near;camera.farClipPlane=far;
                camera.transform.SetPositionAndRotation(c.Position,c.Rotation);
            }
            NativeSpot(c,l,spotRes,lampChanged);
            var tile=Matrix4x4.identity;tile.m00=tile.m11=.5f;tile.m03=(index&1)*.5f;tile.m13=(index>>1)*.5f;spotMatrices[index]=tile*c.WorldToShadow;
            return index;
        }
        internal bool ProbeMap(bool main,Light l,out RenderTexture depth,out Matrix4x4 matrix){
            depth=null;matrix=Matrix4x4.identity;
            if(main){if(!HasSun)return false;depth=sun.Depth;matrix=sun.WorldToShadow;return true;}
            if(l==null)return false;int k=Array.IndexOf(owners,l);if(k<0||!used[k])return false;
            depth=spots[k].Depth;matrix=spots[k].WorldToShadow;return depth!=null;
        }
        internal int FindActiveSpot(Light l){
            if(!Available||l==null)return -1;
            int index=Array.IndexOf(owners,l);
            return index>=0 && used[index] ? index : -1;
        }
        internal Matrix4x4 MatrixFor(int i){return spotMatrices[i];}
        private void Compose(CommandBuffer cb,Capture c,Rect viewport,int slot,bool worldDepth=false){
            cb.SetViewport(viewport);cb.DrawMesh(triangle,Matrix4x4.identity,copy,0,0,c.Copy);
            if(c.NativeLight==null){cb.SetViewProjectionMatrices(c.View*toWorld,c.Projection);drawActor(cb,worldSource==null?c.Direction:toWorld.inverse.MultiplyVector(c.Direction).normalized,slot);}
            // Add the moving silhouette after the cached map. Updating it does
            // not require a new scene capture or a second lighting pass.
            if(worldDepth && worldSource==null && DestroyerAppearance.Instance){
                cb.SetViewProjectionMatrices(c.View,c.Projection);
                DestroyerAppearance.Instance.RecordWorldCosmeticDepth(cb,host,c.Mask);
            }
        }
        internal void Assemble(CommandBuffer cb,bool worldDepth){
            if(!useSun&&spotCount==0)return;
            if(useSun){
                cb.SetRenderTarget(directional);cb.ClearRenderTarget(true,false,Color.clear);
                Compose(cb,worldSource==null?sun:worldSource.sun,new Rect(0,0,directional.width,directional.height),0,worldDepth);
            }
            if(spotCount>0){
                int tile=atlas.width/2;
                cb.SetRenderTarget(atlas);cb.ClearRenderTarget(true,false,Color.clear);
                for(int i=0;i<4;i++)if(used[i])Compose(cb,worldSource==null?spots[i]:worldSource.spots[i],new Rect((i&1)*tile,(i>>1)*tile,tile,tile),i+1,worldDepth);
            }
            cb.SetViewProjectionMatrices(host.worldToCameraMatrix,host.projectionMatrix);
        }
        private static void Free(ref RenderTexture t){if(t!=null){t.Release();Object.Destroy(t);t=null;}}
        public void Dispose(){
            if(camera!=null)Object.Destroy(camera.gameObject);Object.Destroy(copy);Free(ref directional);Free(ref atlas);
            Free(ref sun.Depth);foreach(var c in spots){ReleaseNative(c);Free(ref c.Depth);}
        }
    }
}
