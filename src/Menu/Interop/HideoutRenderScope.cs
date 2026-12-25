using System;
using Comfort.Common;
using EFT;
using EFT.UI.Screens;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // A warm hideout can finish the FPS camera's blood-effect prewarm
    // without a subsequent world-camera pass. Both writers then leave
    // their private displacement map bound through the next menu.
    internal static class HideoutRenderScope
    {
        private struct Caller
        {
            internal bool Captured;
            internal RenderTexture Target;
        }

        internal static void Install(Harmony patches)
        {
            var t=typeof(BloodOnScreen);
            var capture=AccessTools.DeclaredMethod(t,"OnBloodImageRendered",new[]{typeof(RenderTexture)});
            var fade=AccessTools.DeclaredMethod(t,"FadeDrops",Type.EmptyTypes);
            if(capture==null||fade==null){
                Plugin.Log.LogWarning("[Bridge] Unknown hideout camera layout. Retaining native render targets.");
                return;
            }
            var before=new HarmonyMethod(typeof(HideoutRenderScope),nameof(Enter));
            var after=new HarmonyMethod(typeof(HideoutRenderScope),nameof(Restore));
            patches.Patch(capture,prefix:before,postfix:after);
        }

        private static void Enter(BloodOnScreen __instance,out Caller __state)
        {
            __state=default;
            if(Singleton<GameWorld>.Instantiated){
                if(Singleton<GameWorld>.Instance.TryCast<HideoutGameWorld>()==null)return;
            }else{
                // Early loading can precede creation of the world singleton.
                if(!__instance||__instance.gameObject.scene.name!="bunker_2")return;
            }
            __state.Target=RenderTexture.active;
            __state.Captured=true;
        }

        private static void Restore(BloodOnScreen __instance,Caller __state)
        {
            var duDv=__instance?__instance._duDvMap:null;
            if(!__state.Captured||!duDv||__state.Target==duDv)return;
            if(RenderTexture.active==duDv)
                RenderTexture.active=__state.Target?__state.Target:null;
        }
    }
}
