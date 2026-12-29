using System;
using System.Linq;
using System.Reflection;
using Il2CppTask = Il2CppSystem.Threading.Tasks.Task;
using EFT;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ElmoAudio
{
    internal sealed partial class AudioLinks
    {
        GameObject startupCover;
        Behaviour hideoutCover;
        Il2CppTask opening,entering;

        // These are foreground operations. StartLoadHideoutMap is a background
        // preload, which must never interrupt the record on the bridge.
        internal bool StartupVisible{
            get{
                if(!PreloaderUI.Instantiated || PreloaderUI.Instance==null)return false;
                var loader=PreloaderUI.Instance._loader;
                return loader && loader.activeInHierarchy;
            }
        }
        internal bool LoadingHideout
        {
            get{
                if(opening!=null&&opening.IsCompleted)opening=null;
                if(entering!=null&&entering.IsCompleted)entering=null;
                if(opening!=null||entering!=null)return true;
                // The overlay component is pooled. It can stay enabled (with
                // both graphics at zero alpha) through overview, dock, menu,
                // inventory and a subsequent visit. Test the visible cover in
                // every zone, after both foreground tasks have actually ended.
                if(!hideoutCover||!hideoutCover.isActiveAndEnabled)return false;
                var ui=hideoutCover.TryCast<EFT.Hideout.HideoutLoadingScreen>();
                if(ui!=null)
                {
                    var background=ui._background;
                    var logo=ui._centerLogo;
                    if(background||logo)
                        return (background&&background.isActiveAndEnabled&&background.color.a>.001f)||
                               (logo&&logo.gameObject.activeInHierarchy&&logo.alpha>.001f);
                }
                return true;
            }
        }
        void InstallLoading()
        {
            var handler=Find("EFT.TarkovApplication+HideoutController");
            bool menu=true;
            // The trader pool and scheduled menu tracks can create or resume
            // their own sources after the last frame's music selection.
            // On IL2CPP PlayScheduledMenuTrack and PlayMusic inline their
            // calls to PlayNextMenuTrack and PlayCrossfadeSound respectively.
            foreach(var method in new[]{"PlayMenuAudio","PlayNextMenuTrack","PlayCrossfadeSound",
                    "ResumeMenuBackgroundMusic","PlayMusicPool",
                    "RestartMenuTrackIfPlaying","AudioEngineResetHandler"})
                menu &= Hook(AccessTools.Method(typeof(GUISounds),method),nameof(HoldStockMusic),nameof(HoldStockMusic));
            bool boot=true; // Read PreloaderUI.Instance._loader directly (SetLoaderStatus shares native body with MessagesContainer in IL2CPP).
            var openMethod=AccessTools.Method(typeof(MainMenuShowOperation),"TryOpenHideout");
            bool open=Hook(openMethod,null,nameof(HideoutRequest));
            bool selected=handler!=null&&Hook(AccessTools.Method(handler,"HideoutSelectedHandler"),nameof(BeforeEntry),nameof(HideoutEntry));
            bool cover=Hook(AccessTools.Method(typeof(EFT.Hideout.HideoutLoadingScreen),"Show",Type.EmptyTypes),nameof(HideoutShow),null);
            plugin.LoggerNote("Loading signals: music="+menu+" startup="+boot+" request="+open+" entry="+selected+" overlay="+cover);
        }
        static void HoldStockMusic(GUISounds __instance)
        {
            var x=self;
            if(x==null||!__instance||!x.plugin.OnMainThread||!x.plugin.Active)return;
            try{
                if(x.plugin.Mix.Claimed || (x.MenuEnabled && (x.plugin.LoadingMenu||x.LoadingHideout)))
                    x.plugin.Mix.HoldMenuMusic(__instance);
            }catch(Exception e){x.plugin.Warn("Menu music: "+e.Message);}
        }
        static void StartupOverlay(PreloaderUI __instance)
        {
            if(self!=null&&__instance)self.startupCover=__instance._loader;
        }
        static void HideoutRequest(Il2CppTask __result)
        {
            var x=self;if(x==null)return;
            x.opening=__result;
            if(__result!=null&&!__result.IsCompleted)x.SilenceForEntry();
        }
        static void BeforeEntry()=>self?.SilenceForEntry();
        static void HideoutEntry(Il2CppTask __result)
        {
            if(self!=null)self.entering=__result;
        }
        static void HideoutShow(Behaviour __instance)
        {
            var x=self;if(x==null)return;
            x.hideoutCover=__instance;
            // Synchronous prefix also covers a long frame waiting on assets.
            x.SilenceForEntry();
        }
        void SilenceForEntry()
        {
            if(!plugin.OnMainThread||!plugin.Active)return;
            try{plugin.HoldForLoad("hideout-load");}
            catch(Exception e){plugin.Warn("Hideout music: "+e.Message);}
        }
    }
}
