using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    internal sealed class ShadowTransitionHistory : IDisposable
    {
        private readonly Material material;
        private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        private readonly RenderTexture[] history=new RenderTexture[2], observations=new RenderTexture[2];
        private readonly RenderTargetIdentifier[] targets=new RenderTargetIdentifier[2];
        private static readonly int Motion=Shader.PropertyToID("_DstEdgeMotion"),CameraMotion=Shader.PropertyToID("_CameraMotionVectorsTexture");
        private Camera camera;
        private int frame=-1,write;
        private Vector2 head,body;
        private Vector3 cameraPosition,light,anchor;
        private Quaternion rotation;
        private float fov;
        private double recordedAt;
        private RenderTexture lastResult;
        internal ShadowTransitionHistory(Shader shader){material=new Material(shader);}
        private static Vector2 Uv(Camera cam,Vector3 p){var v=cam.WorldToViewportPoint(p);return new Vector2(v.x,1-v.y);}
        internal RenderTexture Record(CommandBuffer cb,Camera cam,RenderTexture input,SubjectEnvironment state){
            int w=input.width,h=input.height;double now=Time.unscaledTimeAsDouble;
            if(camera==cam && frame==Time.frameCount && lastResult!=null)return lastResult;
            var pos=cam.transform.position;var orient=cam.transform.rotation;var receiver=state.Anchor.ShadowCenter;
            var headUv=Uv(cam,state.Anchor.LightHead.position);var bodyUv=Uv(cam,receiver);
            var direct=new Vector3(state.MainColor.r,state.MainColor.g,state.MainColor.b);
            bool fresh=camera!=cam || frame!=Time.frameCount-1 || history[0]==null || history[0].width!=w || history[0].height!=h ||
                       (pos-cameraPosition).sqrMagnitude>1f || Quaternion.Angle(orient,rotation)>18f || Mathf.Abs(cam.fieldOfView-fov)>2 ||
                       (receiver-anchor).sqrMagnitude>.4f || (direct-light).magnitude>.25f+light.magnitude*.4f || now-recordedAt>.16;
            if(history[0]==null||history[0].width!=w||history[0].height!=h){
                ClearTargets();
                for(int i=0;i<2;i++){history[i]=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Character shadow edges "+i,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};history[i].Create();
                    observations[i]=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="Character raw lighting history "+i,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};observations[i].Create();}
            }
            write=1-write;
            {
                var dh=headUv-head;var db=bodyUv-body;
                properties.SetTexture("_MainTex",input);properties.SetTexture("_Specularmap",history[1-write]);
                properties.SetVector("_FinalTint",new Vector4(dh.x,dh.y,bodyUv.y,headUv.y));
                properties.SetFloat("_SpecularIntensity",db.x);properties.SetFloat("_CorneaParallax",db.y);
                float elapsed=(float)(now-recordedAt);
                float screenTravel=Mathf.Max(Vector2.Scale(dh,new Vector2(w,h)).magnitude,Vector2.Scale(db,new Vector2(w,h)).magnitude);
                float retention=Mathf.Clamp(Mathf.Exp(-elapsed/.045f),0,.80f);
                // A long capture frame does not imply motion. A well-reprojected,
                // stationary edge retains a small history contribution even at low FPS.
                float stationary=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.5f,3f,screenTravel));
                retention=Mathf.Max(retention,.30f*stationary* Mathf.Clamp01((.16f-elapsed)/.05f));
                properties.SetFloat("_SpecularParallax",fresh?0:retention);
                var map=(cam.depthTextureMode&DepthTextureMode.MotionVectors)!=0?Shader.GetGlobalTexture(CameraMotion)?.TryCast<RenderTexture>():null;
                bool hasMotion=map!=null && map.IsCreated() && map.width==w && map.height==h;
                properties.SetFloat("_ShadowIntensity",hasMotion?1:0);
                if(hasMotion)properties.SetTexture(Motion,map);
                properties.SetTexture("_DstEdgeSamples",observations[1-write]);
                cb.SetGlobalTexture("_DstEdgeDepth",BuiltinRenderTextureType.ResolvedDepth);
                targets[0]=history[write];targets[1]=observations[write];
                cb.SetRenderTarget(targets,BuiltinRenderTextureType.None);cb.SetViewport(new Rect(0,0,w,h));
                cb.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,properties);
            }
            camera=cam;frame=Time.frameCount;recordedAt=now;head=headUv;body=bodyUv;anchor=receiver;light=direct;rotation=orient;cameraPosition=pos;fov=cam.fieldOfView;
            return lastResult=history[write];
        }
        private void ClearTargets(){for(int i=0;i<history.Length;i++)if(history[i]!=null){history[i].Release();Object.Destroy(history[i]);history[i]=null;}for(int i=0;i<observations.Length;i++)if(observations[i]!=null){observations[i].Release();Object.Destroy(observations[i]);observations[i]=null;}lastResult=null;}
        public void Dispose(){ClearTargets();Object.Destroy(material);}
    }
}

