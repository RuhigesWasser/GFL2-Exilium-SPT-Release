using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Settings;
using EFT.Settings.Sound;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;
using Object=UnityEngine.Object;

namespace Gfl2.ElmoAudio
{
    // All three layers feed the game's mixer. Do not write any exposed mixer
    // parameters or sliders. Native music ownership and speech gain are separate.
    internal sealed class NativeMix:IDisposable
    {
        readonly GameObject host;
        readonly Catalog db;
        readonly AudioPlugin owner;
        GUISounds lastGui;
        internal GUISounds Menu=>lastGui;
        AudioSource native;
        readonly Dictionary<IntPtr, KeyValuePair<AudioSource, bool>> heldMusic = new Dictionary<IntPtr, KeyValuePair<AudioSource, bool>>();
        bool ownsMenu;
        AudioMixer lastMaster;
        AudioMixerGroup ambient;
        sealed class Route {internal AudioSource Source;internal AudioMixerGroup Group;internal bool Spatial,Music,Held;}
        readonly Dictionary<IntPtr,Route> linked=new Dictionary<IntPtr,Route>();
        readonly List<IntPtr> gone=new List<IntPtr>();
        float nextPrune;
        bool restoreOnResolve;
        internal bool HasRoutes=>linked.Count>0;
        readonly Dictionary<int,AudioClip> cues=new Dictionary<int,AudioClip>();
        readonly Dictionary<int,float> gain=new Dictionary<int,float>();
        readonly AudioSource[] fx=new AudioSource[4];
        AudioSource hoverFx;
        AudioSource cabin;
        int next,lastFrame=-1,lastKey,lastHoverFrame=-1;
        float lastTime,lastHoverTime;
        internal AudioMixerGroup Music,UI;
        internal AudioMixerGroup MenuAmbient;
        internal bool MenuAmbientZero=true;
        internal float MusicScale=>owner?.MusicLoudnessScale!=null?Mathf.Clamp(owner.MusicLoudnessScale.Value,0f,6.0f):4.5f;
        internal float BedScale=>owner?.CabinAmbienceScale!=null?Mathf.Clamp(owner.CabinAmbienceScale.Value,0f,5.0f):2.0f;
        bool loggedMix,loggedNativeReady;
        float nextAmbientRetry;
        internal bool MusicZero=true,InterfaceZero=true,Results;
        bool hideoutZero;
        internal bool Valid=>Music && lastGui;
        internal bool Claimed=>ownsMenu;
        internal bool MenuFading{
            get{
                if(AudibleLevel(native))return true;
                if(lastGui&&AudibleLevel(lastGui._shopMusicAudioSource))return true;
                var mp=lastGui?lastGui._musicPlayer:null;
                return mp!=null&&(AudibleLevel(mp._sourceA)||AudibleLevel(mp._sourceB)||
                       AudibleLevel(mp._currentSource)||AudibleLevel(mp._nextSource));
            }
        }
        static bool AudibleLevel(AudioSource s)=>s&&s.isPlaying&&s.volume>0f;
        internal int ClickCount,LastClick;
        internal bool CabinOn=>cabin&&cabin.isPlaying;
        internal NativeMix(GameObject host,Catalog db,AudioPlugin owner)
        {
            this.host=host;this.db=db;this.owner=owner;
        }
        // EFT initializes its sound device after the chainloader. Runtime
        // clips created during Awake can remain non-null but never start.
        void EnsureCues()
        {
            if(cues.Count!=0||!UI)return;
            foreach(var a in db.Sounds){
                try{
                    if(!a.Available||a.Frames>480000||(a.Channels!=1&&a.Channels!=2)||a.Bytes!=a.Frames*a.Channels*2)
                        throw new InvalidOperationException("Wave header "+a.AudioId);
                    var raw=a.Load();var data=new float[raw.Length/2];
                    float norm=a.AudioId==1020292?4f:1f;
                    for(int i=0;i<data.Length;i++)data[i]=Mathf.Clamp((short)(raw[2*i]|(raw[2*i+1]<<8))*(norm/32768f),-1f,1f);
                    var clip=AudioClip.Create("Elmo.UI."+a.AudioId,a.Frames,a.Channels,48000,false);
                    if(clip)clip.hideFlags=HideFlags.DontUnloadUnusedAsset;
                    if(!clip||!clip.SetData(data,0)){if(clip)Object.Destroy(clip);throw new Exception("Cannot create cue "+a.AudioId);}
                    cues.Add(a.AudioId,clip);gain.Add(a.AudioId,a.Gain);
                }catch(Exception e){owner.Warn("Skipping UI "+a.AudioId+" "+e.Message);}
            }
        }
        internal bool Resolve()
        {
            var gui=Singleton<GUISounds>.Instantiated?Singleton<GUISounds>.Instance:null;
            var master=SoundSettingsController.MasterMixer;
            var settings=Singleton<SettingsManager>.Instantiated?Singleton<SettingsManager>.Instance?.Sound?.Settings:null;
            bool wasMusicZero=MusicZero,wasUiZero=InterfaceZero,wasHideoutZero=hideoutZero;
            MusicZero=settings==null||settings.OverallVolume.Value<=0||settings.MusicVolume.Value<=0;
            MusicZero|=MusicScale<=0f;
            InterfaceZero=settings==null||settings.OverallVolume.Value==0||settings.InterfaceVolume.Value==0;
            MenuAmbientZero=settings==null||settings.OverallVolume.Value==0||settings.MenuAmbientVolume.Value==0;
            hideoutZero=settings==null||settings.OverallVolume.Value==0||settings.HideoutVolume.Value==0;
            restoreOnResolve|=wasMusicZero!=MusicZero||wasUiZero!=InterfaceZero||wasHideoutZero!=hideoutZero;
            Results=settings!=null&&settings.MusicOnRaidEnd.Value;
            bool change=false;
            if(gui!=lastGui||master!=lastMaster||!Valid||!UI||(!MenuAmbient&&Time.unscaledTime>=nextAmbientRetry)){
                var prev=native;
                var prevMusic=Music;var prevUi=UI;
                var prevMenuAmb=MenuAmbient;
                if(lastMaster!=master){restoreOnResolve=true;ambient=null;}
                native=gui?gui._backgroundMusicAudioSource:null;
                Music=gui?gui.MusicMixerGroup:null;
                if(!Matches(Music,master,"Music")&&native)Music=native.outputAudioMixerGroup;
                if(!Matches(Music,master,"Music"))Music=FindGroup(master,"Music");

                UI=gui?gui.UIMixerGroup:null;
                if(!Matches(UI,master,"UI")&&gui)UI=gui.GetCommonSoundsMixerGroup();
                if(!Matches(UI,master,"UI"))UI=FindGroup(master,"UI");

                MenuAmbient=gui?gui._menuAmbientMixerGroup:null;
                if(!Matches(MenuAmbient,master,"MenuAmbient"))MenuAmbient=FindGroup(master,"MenuAmbient");
                if(!MenuAmbient)nextAmbientRetry=Time.unscaledTime+.25f;
                if(prev!=native||prevMusic!=Music){
                    // The boot prefix can already own this very source before
                    // the first LateUpdate resolves the mixer.
                    if(Claimed)HoldMenuMusic(gui);
                    change=true;
                }
                if(prevUi!=UI||prevMenuAmb!=MenuAmbient){
                    Silence();
                    if(cabin&&MenuAmbient)cabin.outputAudioMixerGroup=MenuAmbient;
                    foreach(var s in fx)if(s)s.outputAudioMixerGroup=UI;
                    if(hoverFx)hoverFx.outputAudioMixerGroup=UI;
                }
                if(!loggedMix && Music && UI){
                    loggedMix=true;
                    float mDb=float.NaN,uDb=float.NaN,aDb=float.NaN;
                    try{if(master){master.GetFloat("MusicVolume",out mDb);master.GetFloat("UIVolume",out uDb);master.GetFloat("MenuAmbientVolume",out aDb);}}catch{}
                    owner.LoggerNote($"Mix resolved: music={Music.name} ui={UI.name} menuAmb={(MenuAmbient?MenuAmbient.name:"none")} musicScale={MusicScale:F2} bedScale={BedScale:F2} nativeVol={(native?native.volume:-1f):F2} dB=({mDb:F1}/{uDb:F1}/{aDb:F1})");
                }
                restoreOnResolve|=prevMusic!=Music||prevUi!=UI;
                lastGui=gui;lastMaster=master;
            }
            // GUISounds.Init() populates _backgroundMusicAudioSource asynchronously after Awake.
            if(!native && gui && gui._backgroundMusicAudioSource){
                native=gui._backgroundMusicAudioSource;
                if(Claimed)HoldMenuMusic(gui);
            }
            if(!loggedNativeReady && native && master){
                loggedNativeReady=true;
                float mDb=float.NaN,uDb=float.NaN,aDb=float.NaN,bm=1f;
                try{
                    master.GetFloat("MusicVolume",out mDb);master.GetFloat("UIVolume",out uDb);master.GetFloat("MenuAmbientVolume",out aDb);
                    if(settings!=null)bm=settings.GetBackendVolumeMultiplier(SoundSettingsGroup.MUSIC_VOLUME_KEY);
                }catch{}
                owner.LoggerNote($"Mix post-init: nativeVol={native.volume:F2} backendMult={bm:F2} musicScale={MusicScale:F2} dB=({mDb:F1}/{uDb:F1}/{aDb:F1})");
            }
            if(linked.Count>0&&(restoreOnResolve||Time.unscaledTime>=nextPrune)){
                nextPrune=Time.unscaledTime+3f;
                restoreOnResolve=false;
                foreach(var pair in linked){
                    var src=pair.Value.Source;var r=pair.Value;
                    if(!src){gone.Add(pair.Key);continue;}
                    var current=src.outputAudioMixerGroup;
                    if(current&&current!=r.Group){
                        // The owning module explicitly moved this source. Leave it alone.
                        HoldRoute(src,r,false);gone.Add(pair.Key);continue;
                    }
                    Bind(src,r);
                }
                foreach(var src in gone)linked.Remove(src);
                gone.Clear();
            }
            bool muted=InterfaceZero||!UI;
            bool bedMuted=BedScale<=0f||!MenuAmbient||MenuAmbientZero;
            if(cabin&&cabin.mute!=bedMuted)cabin.mute=bedMuted;
            for(int i=0;i<fx.Length;i++)if(fx[i]&&fx[i].mute!=muted)fx[i].mute=muted;
            if(hoverFx&&hoverFx.mute!=muted)hoverFx.mute=muted;
            return change;
        }
        internal bool SilentGroup(AudioSource src)
        {
            var group=src.outputAudioMixerGroup;
            return group&&((InterfaceZero&&group==UI)||(hideoutZero&&Matches(group,lastMaster,"Hideout")));
        }
        // Only attach otherwise ungrouped emitters created by the existing
        // lounge/arcade. Keep their clips, attenuation, timing and volume intact.
        internal void RouteExisting(AudioSource source,bool spatial=false,bool music=false)
        {
            if(!source||source.outputAudioMixerGroup)return;
            if(!linked.TryGetValue(source.Pointer,out var route))linked.Add(source.Pointer,route=new Route{Source=source});
            route.Music=music;route.Spatial=spatial;
            Bind(source,route);
        }
        static bool Matches(AudioMixerGroup group,AudioMixer master,string name)
            =>master&&group&&group.audioMixer==master&&group.name==name;
        static AudioMixerGroup FindGroup(AudioMixer master,string name)
        {
            if(!master)return null;
            var matches=master.FindMatchingGroups(name);
            if(matches!=null)foreach(var group in matches)
                if(Matches(group,master,name))return group;
            return null;
        }
        static void HoldRoute(AudioSource source,Route route,bool hold)
        {
            if(hold){
                if(!source.mute){source.mute=true;route.Held=true;}
            }else if(route.Held){
                source.mute=false;route.Held=false;
            }
        }
        void Bind(AudioSource source,Route route)
        {
            // These two 5.0 pools still create ungrouped sources. Keep a valid
            // group while EFT replaces the mixer, never route a live clip to null.
            if(route.Spatial&&!ambient)ambient=FindGroup(lastMaster,"Hideout");
            var group=route.Music?Music:route.Spatial?ambient:UI;
            if(!group||!lastMaster||group.audioMixer!=lastMaster){
                HoldRoute(source,route,true);
                nextPrune=Mathf.Min(nextPrune,Time.unscaledTime+.1f);
                return;
            }
            if(source.outputAudioMixerGroup!=group)source.outputAudioMixerGroup=group;
            route.Group=group;
            bool pending=source.outputAudioMixerGroup!=group;
            if(pending)nextPrune=Mathf.Min(nextPrune,Time.unscaledTime+.1f);
            HoldRoute(source,route,pending||(route.Music?MusicZero:route.Spatial?hideoutZero:InterfaceZero));
        }
        internal void DeviceReset(bool keepClaim=false)
        {
            if(!keepClaim)Release();
            restoreOnResolve=true;Silence();ambient=null;
            if(cabin)Object.Destroy(cabin);
            cabin=null;
            for(int i=0;i<fx.Length;i++){if(fx[i])Object.Destroy(fx[i]);fx[i]=null;}
            if(hoverFx)Object.Destroy(hoverFx);
            hoverFx=null;
            foreach(var sound in cues.Values)if(sound)Object.Destroy(sound);
            gain.Clear();cues.Clear();
            lastGui=null;native=null;lastMaster=null;Music=UI=null;
            MenuAmbient=null;loggedMix=false;loggedNativeReady=false;
        }
        internal void Claim()
        {
            HoldMenuMusic(lastGui);
        }
        // Shop pools and menu resets can swap sources while the outgoing
        // player is still fading. Keep ownership until our record has stopped.
        internal void HoldMenuMusic(GUISounds gui)
        {
            ownsMenu=true;
            if(gui){
                Remember(gui._backgroundMusicAudioSource);
                Remember(gui._shopMusicAudioSource);
                var mp=gui._musicPlayer;
                if(mp!=null){
                    Remember(mp._sourceA);
                    Remember(mp._sourceB);
                    Remember(mp._currentSource);
                    Remember(mp._nextSource);
                }
                // Keep the existing cabin replacement separate from all UI and speech sources.
                var ap=gui._ambientPlayer;
                if(ap!=null){
                    Remember(ap._sourceA);
                    Remember(ap._sourceB);
                }
            }
            foreach(var pair in heldMusic){
                var src=pair.Value.Key;
                if(!src)gone.Add(pair.Key);
                else if(!src.mute)src.mute=true;
            }
            foreach(var id in gone)heldMusic.Remove(id);
            gone.Clear();
        }
        void Remember(AudioSource src)
        {
            if(!src)return;
            // EFT can unmute a previously silent source inside Play/Resume.
            // Preserve that intent when we eventually hand it back.
            if(!heldMusic.TryGetValue(src.Pointer,out var saved)||!saved.Key||(saved.Value&&!src.mute))
                heldMusic[src.Pointer]=new KeyValuePair<AudioSource,bool>(src,src.mute);
        }
        internal void Release()
        {
            ownsMenu=false;
            foreach(var kv in heldMusic){
                var s=kv.Value.Key;
                if(s && s.mute)s.mute=kv.Value.Value;
            }
            heldMusic.Clear();
        }
        internal void Bed(bool on,bool dim=false,bool cut=false)
        {
            const int id=90022;
            if(!on&&(!cabin||!cabin.isPlaying))return;
            if(on&&!cut)EnsureCues();
            // Never let a device reset put the cabin onto the 5.0 UI slider.
            var bedGroup=MenuAmbient;
            bool bedZero=MenuAmbientZero;
            if(!bedGroup||!cues.TryGetValue(id,out var clip)||cut||BedScale<=0f){
                if(cabin){cabin.Stop();cabin.volume=0;}
                return;
            }
            if(!cabin){
                cabin=AudioPlugin.MakeSource(host,bedGroup);
                cabin.loop=true;cabin.volume=0;cabin.clip=clip;
            }
            else if(cabin.outputAudioMixerGroup!=bedGroup)cabin.outputAudioMixerGroup=bedGroup;
            cabin.mute=bedZero;
            if(on&&!cabin.isPlaying)cabin.Play();
            // Half the music reduction in dB, only for our own 90022 bed.
            float baseGain=Mathf.Clamp01(gain[id]*BedScale);
            float wanted=on?baseGain*(dim ? .5f:1f)*Mathf.Sqrt(owner.Speech.Gain):0;
            float step=Mathf.Max(gain[id],baseGain)*Time.unscaledDeltaTime/(on ? .62f:.22f);
            cabin.volume=Mathf.MoveTowards(cabin.volume,wanted,step);
            if(!on&&cabin.volume==0)cabin.Stop();
        }
        internal void Click(int id)
        {
            EnsureCues();
            if(!UI||!cues.TryGetValue(id,out var clip)||!clip)return;
            int frame=Time.frameCount;float now=Time.unscaledTime;
            if(lastFrame==frame || (id==lastKey&&now-lastTime<(id==1020282 ? .12f:id==1020004 ? .6f:.055f)))return;
            lastKey=id;lastTime=now;lastFrame=frame;
            // The four projected blades have one dedicated voice; regular
            // feedback may overlap the short decay of the preceding control.
            int slot=id==1020282?3:(next++%3);
            var s=fx[slot];if(!s)fx[slot]=s=AudioPlugin.MakeSource(host,UI);
            s.Stop();s.mute=InterfaceZero;s.clip=clip;s.volume=gain[id];s.loop=false;s.Play();
            LastClick=id;ClickCount++;
        }
        internal void Hover()
        {
            if(owner?.HoverSoundEnabled!=null&&!owner.HoverSoundEnabled.Value)return;
            EnsureCues();
            const int id=1020292;
            if(!UI||InterfaceZero||!cues.TryGetValue(id,out var clip)||!clip)return;
            int frame=Time.frameCount;float now=Time.unscaledTime;
            if(lastHoverFrame==frame||now-lastHoverTime<.055f)return;
            lastHoverFrame=frame;lastHoverTime=now;
            if(!hoverFx)hoverFx=AudioPlugin.MakeSource(host,UI);
            hoverFx.Stop();hoverFx.mute=InterfaceZero;hoverFx.clip=clip;hoverFx.volume=gain[id];hoverFx.loop=false;hoverFx.Play();
        }
        internal void Silence()
        {
            if(cabin){cabin.Stop();cabin.volume=0;}
            foreach(var s in fx)if(s)s.Stop();
            if(hoverFx)hoverFx.Stop();
        }
        public void Dispose()
        {
            foreach(var pair in linked){
                var source=pair.Value.Source;
                if(source&&source.outputAudioMixerGroup)HoldRoute(source,pair.Value,false);
            }
            DeviceReset();linked.Clear();
        }
    }
}
