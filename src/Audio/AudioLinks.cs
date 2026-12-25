using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using EFT;
using EFT.UI;
using EFT.UI.SessionEnd;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Gfl2.ElmoAudio
{
    // Minimal IPointerEnterHandler-only listener so hovering never intercepts
    // ScrollRect wheel/drag events or interferes with Button / OpticalButton.
    internal sealed class HoverCue:MonoBehaviour,IPointerEnterHandler
    {
        public HoverCue(IntPtr ptr):base(ptr){}
        internal AudioLinks Links;
        internal Button Owner;
        public void OnPointerEnter(PointerEventData eventData)
        {
            if(Links==null||!Owner||!Owner.IsInteractable())return;
            Links.Hover();
        }
    }
    // Keep existing art, controllers and navigation intact. Optional host types
    // are late-bound so updates to one module do not duplicate another's DLL.
    internal sealed partial class AudioLinks:IDisposable
    {
        readonly AudioPlugin plugin;
        readonly Harmony hooks=new Harmony(AudioPlugin.Id);
        static AudioLinks self;
        Func<bool> active;
        ConfigEntry<bool> menuOption;
        EventInfo mapEvent,bridgeEvent;
        Type hudType;
        PropertyInfo dockInstance,zone,rec;
        FieldInfo dutyKey,location,time,ready;
        FieldInfo score,waves,waveBank,voiceIndex;
        PropertyInfo dutyOpen;
        object lastTeam;
        int picking=-1;
        bool openingDuty;
        Component hud;
        GameObject drawer;
        bool drawerUp;
        readonly List<KeyValuePair<Button,UnityAction>> attached=new List<KeyValuePair<Button,UnityAction>>();
        readonly List<HoverCue> hoverCues=new List<HoverCue>();
        float nextHoverScan;
        internal bool Holo,Refit;
        internal bool BridgeActive=>active!=null&&active();
        internal bool MenuEnabled=>active!=null && (menuOption==null||menuOption.Value);
        internal readonly BunkerAmbience Bunker;
        int CurrentZone(out Behaviour ctrl)
        {
            ctrl=ElmoAudioCast.As<Behaviour>(dockInstance?.GetValue(null,null));
            return ctrl&&ctrl.isActiveAndEnabled&&zone!=null?Convert.ToInt32(zone.GetValue(ctrl,null)):0;
        }
        internal bool InLounge=>CurrentZone(out _)==2;
        internal int SyncBunker(bool outsideHideout)
        {
            Behaviour ctrl=null;
            int current=outsideHideout?0:CurrentZone(out ctrl);
            Bunker.Update(ctrl,current);
            return current;
        }
        internal bool ArcadeOpen{
            get{
                var ctrl=ElmoAudioCast.As<Behaviour>(dockInstance?.GetValue(null,null));
                return ctrl&&rec!=null&&(bool)rec.GetValue(ctrl,null);
            }
        }
        internal AudioLinks(AudioPlugin p){plugin=p;Bunker=new BunkerAmbience(p);self=this;}
        bool Hook(MethodBase target,string pre,string post)
        {
            if(target==null){plugin.Warn("Missing optional integration "+(pre??post));return false;}
            try{
                hooks.Patch(target,pre==null?null:new HarmonyMethod(typeof(AudioLinks),pre),post==null?null:new HarmonyMethod(typeof(AudioLinks),post));
                return true;
            }catch(Exception ex){plugin.Warn(target.Name+" hook: "+ex.Message);return false;}
        }
        void HudHook(string method,string pre=null,string post=null)=>Hook(AccessTools.Method(hudType,method),pre,post);
        static Type Find(string full)
        {
            foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
                var t=a.GetType(full,false);
                if(t!=null)return t;
            }
            return null;
        }
        internal void Install()
        {
            InstallHideoutAudioGuard();
            InstallLoading();
            InstallTarkovDisc();
            var pluginType=Find("Gfl2.MainMenu.Plugin");
            hudType=Find("Gfl2.MainMenu.SchemeADeckHud");
            var api=Find("Gfl2.MainMenu.ElmoMainMenuApi");
            if(pluginType!=null&&hudType!=null&&api!=null){
                var get=AccessTools.PropertyGetter(pluginType,"IsBridgeActive");
                if(get!=null)active=(Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),get);
                menuOption=AccessTools.Field(pluginType,"CfgEnableOverhaul")?.GetValue(null)as ConfigEntry<bool>;
                mapEvent=api.GetEvent("OnHoloMapModeChanged");bridgeEvent=api.GetEvent("OnBridgeVisibilityChanged");
                mapEvent?.AddEventHandler(null,new Action<bool>(Map));
                bridgeEvent?.AddEventHandler(null,new Action<bool>(Shown));
                dutyKey=AccessTools.Field(hudType,"_dutyKey");
                dutyOpen=AccessTools.Property(hudType,"DutyOpen");
                location=AccessTools.Field(hudType,"_selectedLocationId");
                time=AccessTools.Field(hudType,"_selectedDateTime");
                ready=AccessTools.Field(hudType,"_confirmHolo");
                HudHook("Setup",null,nameof(Setup));
                HudHook("ToggleAdjutantModal",nameof(BeginDuty),nameof(EndDuty));
                HudHook("SelectTeam",null,nameof(Team));
                HudHook("PreviewDuty",nameof(BeforePreview),nameof(AfterPreview));
                HudHook("CloseDuty",nameof(BeforeClose),nameof(AfterClose));
                HudHook("SetPureView",null,nameof(Pure));
                HudHook("SelectHoloLocation",nameof(BeforeSite),nameof(AfterSite));
                HudHook("SelectHoloDateTime",nameof(BeforeTime),nameof(AfterTime));
                var mm=Find("Gfl2.MainMenu.MatchmakerFlowBridge");
                if(mm!=null)Hook(AccessTools.Method(mm,"Open"),null,nameof(Deployment));
            }
            var dock=Find("Gfl2HideoutExpansion.ElmoDrydockController");
            var station=Find("Gfl2HideoutExpansion.RecRoomSound");
            if(dock!=null){
                Bunker.Bind(dock);
                dockInstance=AccessTools.Property(dock,"Instance");zone=AccessTools.Property(dock,"CurrentZone");
                rec=AccessTools.Property(dock,"RecOpen");
                if(station!=null&&rec!=null){
                    Hook(AccessTools.Method(station,"Music",new[]{typeof(int)}),nameof(Ruby),null);
                    Hook(AccessTools.Constructor(station,new[]{typeof(string),typeof(GameObject)}),null,nameof(CabinetOutput));
                }
                var spatial=Find("Gfl2HideoutExpansion.LoungeAudio");
                if(spatial!=null){
                    var prepare=AccessTools.Method(spatial,"Prepare");
                    score=AccessTools.Field(spatial,"score");
                    if(score!=null)waves=AccessTools.Field(score.FieldType,"waves");
                    if(waves!=null&&waves.FieldType.IsArray)waveBank=AccessTools.Field(waves.FieldType.GetElementType(),"bank");
                    if(prepare!=null&&prepare.GetParameters().Length>0)
                        voiceIndex=AccessTools.Field(prepare.GetParameters()[0].ParameterType,"index");
                    Hook(prepare,null,nameof(SpatialOutput));
                }
            }
            var merchant=Find("Gfl2AnimatedTraders.FlorenceDestroyerBridge");
            var wardrobe=Find("Gfl2.Destroyer.WardrobePage");
            var lip=Find("Cutscene.LipSyncPlayer");
            var npc=Find("Audio.NPC.NPCAudioSourceSpatializeController");
            bool shop=merchant!=null&&Hook(AccessTools.Method(merchant,"MuteRussianVoiceAndSetupFlorenceAudio"),null,nameof(MerchantVoice));
            bool refit=wardrobe!=null&&Hook(AccessTools.Method(wardrobe,"EnsureAuditionAudioSource"),null,nameof(AuditionVoice));
            bool dialog=lip!=null&&Hook(AccessTools.Method(lip,"PlayAudioSource"),null,nameof(DialogVoice));
            bool speech=npc!=null&&Hook(AccessTools.Method(npc,"Awake"),null,nameof(NpcVoice));
            plugin.LoggerNote("Speech sources: trader="+shop+" wardrobe="+refit+" dialog="+dialog+" npc="+speech);
            var method=typeof(SessionResultExitStatus).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
                .FirstOrDefault(m=>m.Name=="Show"&&m.GetParameters().Length>3&&m.GetParameters()[3].ParameterType==typeof(ExitStatus));
            if(method!=null)Hook(method,null,nameof(Completed));
            plugin.LoggerNote("Signals: bridge="+(active!=null)+" map="+(mapEvent!=null)+" lounge="+(zone!=null)+
                " arcade="+(rec!=null&&station!=null)+" result="+(method!=null));
        }
        // The trader's UI mixer also carries props and stage ambience. Use
        // only its dedicated voice field. A leading '_' needs four in Harmony.
        static void MerchantVoice(AudioSource ____florenceVoiceSource)=>self?.plugin.Speech.Watch(____florenceVoiceSource);
        static void AuditionVoice(AudioSource __result)=>self?.plugin.Speech.Watch(__result);
        static void DialogVoice(Cutscene.LipSyncPlayer __instance)=>self?.plugin.Speech.Watch(__instance?__instance.audioSource:null);
        static void NpcVoice(Audio.NPC.NPCAudioSourceSpatializeController __instance)=>self?.plugin.Speech.Watch(__instance?__instance._speechSource:null);
        bool IsDialogue(object emitter,object slot)
        {
            // LoungeAudio calls every spatial sound a Voice, even doors. Only
            // original speech banks qualify, never a room or a music bank.
            if(waveBank==null||voiceIndex==null||slot==null)return false;
            var catalog=score.GetValue(emitter);
            if(catalog==null||!(waves.GetValue(catalog) is Array list)||
               !(voiceIndex.GetValue(slot) is int n)||(uint)n>=(uint)list.Length)return false;
            var wave=list.GetValue(n);
            string bank=wave==null?null:waveBank.GetValue(wave)as string;
            return bank!=null&&(bank.StartsWith("VO_",StringComparison.OrdinalIgnoreCase)||
                                bank.StartsWith("tkv_vo_",StringComparison.OrdinalIgnoreCase));
        }
        static void SpatialOutput(object __instance,object __0,AudioSource __result)
        {
            var x=self;
            if(x==null||!__result)return;
            try{
                // The pool reuses the same sources for unrelated sound effects.
                x.plugin.Speech.Forget(__result);
                if(x.plugin.Active)x.plugin.Mix.RouteExisting(__result,true);
                if(x.IsDialogue(__instance,__0))x.plugin.Speech.Watch(__result);
            }catch(Exception e){x.plugin.Warn("Spatial group "+e.Message);}
        }
        static void CabinetOutput(AudioSource ___bg,AudioSource ___fx,AudioSource ___voice)
        {
            self?.plugin.Speech.Watch(___voice);
            if(self==null||!self.plugin.Active)return;
            try{
                var m=self.plugin.Mix;
                m.RouteExisting(___bg,false,true);m.RouteExisting(___fx);m.RouteExisting(___voice);
            }catch(Exception e){self.plugin.Warn("Arcade group "+e.Message);}
        }
        static bool Ruby(int __0,AudioSource ___bg)
        {
            var x=self;
            if(x==null||!x.plugin.Active)return true;
            try{
                var m=x.plugin.Mix;
                if(___bg&&m.Valid)m.RouteExisting(___bg,false,true);
                var handled=x.plugin.HandleGame(__0);
                if(__0>0&&!m.Valid)handled=true;
                if(handled&&___bg&&___bg.isPlaying)___bg.Stop();
                return !handled;
            }catch(Exception ex){
                x.plugin.Warn("Arcade music: "+ex.Message);
                return __0==0||(___bg&&___bg.outputAudioMixerGroup);
            }
        }
        static void Completed(ExitStatus __3)=>self?.plugin.Result(__3);
        void Shown(bool visible)
        {
            if(visible)Refit=false;
            else Holo=false;
        }
        void Map(bool visible)
        {
            if(Holo==visible)return;
            Holo=visible;
            if(visible&&hud)BindHovers(hud);
            if(plugin.Active&&BridgeActive)Sound(visible?1020021:1020009);
        }
        void Sound(int id)
        {
            if(!plugin.Active||plugin.Mix==null)return;
            try{plugin.Mix.Click(id);}catch(Exception e){plugin.Warn("Interface: "+e.Message);}
        }
        internal void Hover()
        {
            if(!plugin.Active||!BridgeActive||plugin.Mix==null)return;
            try{plugin.Mix.Hover();}catch(Exception e){plugin.Warn("Hover: "+e.Message);}
        }
        internal static int ButtonSound(string key)
        {
            switch(key){
                case "Blade_01_Stash":case "Blade_02_Wardrobe":case "Blade_03_Hideout":case "Blade_04_Traders":
                    return 1020282;
                case "SubChip_Flea":case "SubChip_Presets":case "SubChip_Handbook":case "SubChip_Mail":
                case "Pill_Profile":case "Pill_Season":case "Pill_Settings":case "Pill_Exit":case "Merchant_Flea":case "VanillaTaskBarToggle":
                    return 1020103;
                case "Pill_Mail":return 1020278;
                case "Pill_Adjutant":return 1020016;
                default:return 0;
            }
        }
        void Detach()
        {
            foreach(var item in attached)if(item.Key)item.Key.onClick.RemoveListener(item.Value);
            attached.Clear();
            foreach(var cue in hoverCues)if(cue)Object.Destroy(cue);
            hoverCues.Clear();
            drawer=null;drawerUp=false;hud=null;lastTeam=null;nextHoverScan=0f;
        }
        void BindHovers(Component root)
        {
            if(!root)return;
            foreach(var b in root.GetComponentsInChildren<Button>(true)){
                if(!b)continue;
                var existing=b.GetComponent<HoverCue>();
                if(existing){existing.Links=this;existing.Owner=b;continue;}
                var cue=b.gameObject.AddComponent<HoverCue>();
                cue.Links=this;cue.Owner=b;
                hoverCues.Add(cue);
            }
        }
        void Attach(Component view)
        {
            Detach();hud=view;Holo=false;
            drawer=ElmoAudioCast.As<GameObject>(AccessTools.Field(hudType,"_modDockModal")?.GetValue(hud));
            foreach(var b in view.GetComponentsInChildren<Button>(true)){
                string k=b.name;int id=ButtonSound(k);if(id==0)continue;
                UnityAction action=(UnityAction)(Action)(()=>{
                    if(!b||!b.interactable||!plugin.Active)return;
                    if(k=="Blade_02_Wardrobe")Refit=true;
                    else if(k=="Blade_01_Stash"||k=="Pill_Profile")Refit=false;
                    Sound(id);
                });
                b.onClick.AddListener(action);
                attached.Add(new KeyValuePair<Button,UnityAction>(b,action));
            }
            BindHovers(view);
            nextHoverScan=Time.unscaledTime+.6f;
        }
        internal void PollHud()
        {
            if(hud&&BridgeActive&&Time.unscaledTime>=nextHoverScan){
                nextHoverScan=Time.unscaledTime+.6f;
                BindHovers(hud);
            }
            bool open=drawer&&drawer.activeSelf;
            if(open==drawerUp)return;
            drawerUp=open;
            if(open&&hud)BindHovers(hud);
            if(hud&&BridgeActive)Sound(open?1020016:1020017);
        }
        static void Setup(object __instance)
        {
            if(self==null)return;
            try{var comp=ElmoAudioCast.As<Component>(__instance);if(comp!=null)self.Attach(comp);}catch(Exception e){self.plugin.Warn("UI binding: "+e.Message);}
        }
        static void BeginDuty(){if(self!=null)self.openingDuty=true;}
        static void EndDuty(){if(self!=null){self.openingDuty=false;if(self.hud)self.BindHovers(self.hud);}}
        static void Team(object __0)
        {
            var x=self;if(x==null||ReferenceEquals(x.lastTeam,__0))return;
            x.lastTeam=__0;
            if(!x.openingDuty&&x.BridgeActive)x.Sound(1020294);
        }
        static void BeforePreview(object __instance,out string __state)=>__state=self?.dutyKey?.GetValue(__instance)as string;
        static void AfterPreview(object __instance,string __state)
        {
            var x=self;if(x==null||!x.BridgeActive||x.openingDuty)return;
            if(__state!=(x.dutyKey?.GetValue(__instance)as string))x.Sound(1020294);
        }
        static void BeforeClose(object __instance,out bool __state)=>__state=self!=null&&self.BridgeActive&&self.dutyOpen?.GetValue(__instance,null)is bool b&&b;
        static void AfterClose(bool __0,bool __state){if(__state)self?.Sound(__0?1020020:1020019);}
        static void Pure(){if(self!=null&&self.BridgeActive)self.Sound(1020007);}
        static void BeforeSite(object __instance,out string __state)
        {
            __state=self?.location?.GetValue(__instance)as string;
            if(self!=null)self.picking=Time.frameCount;
        }
        static void AfterSite(object __instance,string __state)
        {
            var x=self;if(x==null||!x.Holo||!x.BridgeActive)return;
            var key=x.location?.GetValue(__instance)as string;
            if(string.IsNullOrEmpty(key)||key==__state)return;
            var btn=ElmoAudioCast.As<Button>(x.ready?.GetValue(__instance));
            x.Sound(btn&&!btn.interactable?1020004:1020010);
        }
        static void BeforeTime(object __instance,out object __state)=>__state=self?.time?.GetValue(__instance);
        static void AfterTime(object __instance,object __state)
        {
            var x=self;
            if(x!=null&&x.Holo&&x.BridgeActive&&x.picking!=Time.frameCount&&!Equals(__state,x.time?.GetValue(__instance)))x.Sound(1020294);
        }
        static void Deployment(bool __result){if(__result)self?.Sound(1020003);}
        public void Dispose()
        {
            self=null;
            opening=entering=null;
            hideoutCover=null;startupCover=null;
            Bunker.Release();
            mapEvent?.RemoveEventHandler(null,new Action<bool>(Map));
            bridgeEvent?.RemoveEventHandler(null,new Action<bool>(Shown));
            Detach();hooks.UnpatchSelf();
        }
    }
}
