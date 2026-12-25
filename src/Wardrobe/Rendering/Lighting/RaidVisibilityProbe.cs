using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // The offline replay keeps visibility from the renderer's map-depth capture.
    // Sampling a few points asynchronously avoids retaining a whole map or its shadow atlases.
    internal sealed class RaidVisibilityProbe : IDisposable
    {
        private readonly Material material;
        private readonly CommandBuffer cmd=new CommandBuffer{name="Remember battlefield light visibility"};
        private readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        private readonly float[] strength=new float[5];
        private readonly int[] ids=new int[4];
        private RenderTexture target;
        private SubjectEnvironment subject;
        private bool pending,disposed,disabled,mainMeasured;
        private double next;
        internal RaidVisibilityProbe(Shader shader){material=new Material(shader);}
        internal void Request(SubjectEnvironment state,SourceShadowAtlas atlas,double now){
            if(disposed||disabled||pending||now<next||!Gfl2Bool.SupportsAsyncGPUReadback()||!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))return;
            next=now+.75;
            mainMeasured=atlas.HasSun;
            if(!mainMeasured){
                bool hasLocal=false;
                for(int j=0;j<4;j++)if(atlas.ProbeMap(false,state.LocalLights[j].Source,out _,out _)){hasLocal=true;break;}
                if(!hasLocal)return;
            }
            var active=RenderTexture.active;
            try{
                if(target==null){target=new RenderTexture(15,1,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear){name="Battlefield probe comparisons"};if(!target.Create()){disabled=true;return;}}
                cmd.Clear();cmd.SetRenderTarget(target);cmd.ClearRenderTarget(false,true,Color.white);
                subject=state;
                for(int j=0;j<5;j++){
                    var l=j==0?null:state.LocalLights[j-1].Source;strength[j]=j==0?state.ShadowStrength:l!=null?l.shadowStrength:0;
                    if(j>0)ids[j-1]=l!=null?l.GetInstanceID():0;
                    if(!atlas.ProbeMap(j==0,l,out var depth,out var matrix))continue;
                    block.SetTexture("_MainTex",depth,RenderTextureSubElement.Depth);
                    for(int i=0;i<3;i++){
                        var point=Vector3.Lerp(state.Anchor.LightHead.position,state.Anchor.ShadowCenter,i*.5f);
                        Vector4 h=matrix*new Vector4(point.x,point.y,point.z,1);if(h.w<=.00001f)continue;
                        block.SetVector("_FinalTint",new Vector4(h.x/h.w,h.y/h.w,h.z/h.w,Gfl2Bool.UsesReversedZBuffer()?1:-1));
                        cmd.SetViewport(new Rect(j*3+i,0,1,1));cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,block);
                    }
                }
                Graphics.ExecuteCommandBuffer(cmd);
                pending=true;AsyncGPUReadback.Request(target,0,(Il2CppSystem.Action<AsyncGPUReadbackRequest>)Collect);
            }catch(Exception ex){
                pending=false;subject=null;disabled=true;
                Plugin.Log?.LogWarning("Battlefield visibility probe disabled: "+ex.Message);
            }finally{RenderTexture.active=active;}
        }
        private void Collect(AsyncGPUReadbackRequest result){
            pending=false;
            if(disposed||subject==null||subject.References==0||!Gfl2Bool.TryReadbackFloats(result,out var samples)||samples.Length!=15)return;
            for(int j=0;j<5;j++){
                float visibility=1-strength[j]*(1-Mathf.Clamp01((2*samples[j*3]+samples[j*3+1]+samples[j*3+2])*.25f));
                if(j==0){subject.ReplayVisibility=mainMeasured?visibility:subject.DirectVisibility;subject.ReplayReadAt=Time.unscaledTimeAsDouble;}
                else{subject.ReplayLightIds[j-1]=ids[j-1];subject.ReplayLocalVisibility[j-1]=visibility;}
            }
        }
        public void Dispose(){disposed=true;cmd.Release();Object.Destroy(material);if(target!=null){target.Release();Object.Destroy(target);}}
    }
}
