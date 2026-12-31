using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    // HBAO publishes the filtered visibility texture immediately before choosing its
    // final color-combine pass. Only its alpha is visibility in EFT 0.16.9's shader.
    [HarmonyPatch(typeof(HBAO),"RenderHBAO")]
    internal static class BufferedOcclusion
    {
        [System.ThreadStatic] internal static HBAO Owner;
        [System.ThreadStatic] internal static CommandBuffer Commands;
        private struct Previous {internal HBAO Owner;internal CommandBuffer Commands;}
        private static void Prefix(HBAO __instance,out Previous __state){
            __state=new Previous{Owner=Owner,Commands=Commands};Owner=__instance;Commands=__instance!=null&&__instance.useTriangleBlit?__instance._cmdBuf:null;
        }
        private static void Finalizer(Previous __state){Owner=__state.Owner;Commands=__state.Commands;}
    }
    // IL2CPP inlines GetFinalPass. Observe the renderer once it has recorded
    // this camera's AO, without detouring by-value RenderTargetIdentifier calls.
    [HarmonyPatch(typeof(RenderStackStructure.HbaoStructure.HbaoRenderer),"RenderHbao")]
    internal static class RenderStackOcclusionHook
    {
        private static bool warned;
        private static void Postfix(RenderStackStructure.HbaoStructure.HbaoRenderer __instance, bool __runOriginal)
        {
            if(!__runOriginal || __instance==null)return;
            try
            {
                if(__instance._wasEnabled)
                    NativeLayer.OnRenderStackOcclusion(__instance._camera,__instance._cmdBuf);
            }
            catch(System.Exception ex)
            {
                if(warned)return;
                warned=true;
                Plugin.Log?.LogWarning("[GFL2-RsHook] AO observation unavailable: "+ex.Message);
            }
        }
    }
    [HarmonyPatch(typeof(HBAO_Core),"GetFinalPass")]
    internal static class CharacterOcclusionHook
    {
        private static readonly List<NativeLayer> receivers=new List<NativeLayer>();
        internal static void Register(NativeLayer l){if(!receivers.Contains(l))receivers.Add(l);}
        internal static void Remove(NativeLayer l){receivers.Remove(l);}
        internal static bool NotifyProtect(Camera cam,Material mat,CommandBuffer queued,RenderTexture explicitTarget=null){
            bool applied=false;
            for(int i=0;i<receivers.Count;i++)applied|=receivers[i].ProtectSurfaceAO(cam,mat,queued,explicitTarget);
            return applied;
        }
        private static void Postfix(HBAO_Core __instance){
            if(__instance==null)return;
            var cam=__instance._hbaoCamera;var mat=__instance._hbaoMaterial;
            if(cam==null||mat==null)return;
            var queued=WardrobeIl2CppCompat.SameNative(__instance,BufferedOcclusion.Owner)?BufferedOcclusion.Commands:null;
            NotifyProtect(cam,mat,queued);
        }
    }

    internal sealed class CharacterOcclusion : System.IDisposable
    {
        private readonly Material material;
        private readonly MaterialPropertyBlock input=new MaterialPropertyBlock();
        private readonly CommandBuffer commands=new CommandBuffer{name="Character coverage in battlefield AO"};
        private static readonly int Map=Shader.PropertyToID("_HBAOTex"),Scale=Shader.PropertyToID("_TargetScale");
        internal CharacterOcclusion(Shader shader){material=new Material(shader);}
        internal bool Apply(Material effect,RenderTexture coverage,CommandBuffer queued,RenderTexture explicitTarget=null){
            var target=explicitTarget!=null&&explicitTarget.IsCreated()?explicitTarget:Shader.GetGlobalTexture(Map)?.TryCast<RenderTexture>();
            if(target==null||!target.IsCreated()||coverage==null||!coverage.IsCreated())return false;
            var scale=effect.HasProperty(Scale)?effect.GetVector(Scale):Vector4.one;
            int w=scale.z>0&&scale.z<=1.001f?Mathf.Clamp(Mathf.RoundToInt(target.width*scale.z),1,target.width):target.width;
            int h=scale.w>0&&scale.w<=1.001f?Mathf.Clamp(Mathf.RoundToInt(target.height*scale.w),1,target.height):target.height;
            input.SetTexture("_MainTex",coverage);input.SetVector("_FinalTint",new Vector4(w,h,0,0));
            // The triangle path has only *recorded* AO generation here. The mask
            // must follow those commands and precede the native combine in that same queue.
            var buffer=queued??commands;if(queued==null)buffer.Clear();
            buffer.SetRenderTarget(target,RenderBufferLoadAction.Load,RenderBufferStoreAction.Store);
            buffer.SetViewport(new Rect(0,0,w,h));buffer.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,input);
            if(queued!=null)return true;
            var previous=RenderTexture.active;
            try{Graphics.ExecuteCommandBuffer(commands);}finally{RenderTexture.active=previous;}
            return true;
        }
        public void Dispose(){commands.Release();Object.Destroy(material);}
    }
}
