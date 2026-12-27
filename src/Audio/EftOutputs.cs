using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT.Settings;
using EFT.Settings.Sound;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.ElmoAudio
{
    // Only sources supplied by the owning mod methods enter this table.
    // The game owns the volume curves. Guard missing groups and hard zero
    // without multiplying a slider already handled by the source's parent.
    internal enum OutputBus { UI, PlayerSpeech, Earpiece }

    internal sealed class EftOutputs:IDisposable
    {
        static readonly string[] Names={"UI","ClientPlayerSpeech","NonspatialBypass"};
        readonly AudioMixerGroup[] groups=new AudioMixerGroup[Names.Length];
        readonly Dictionary<AudioSource,Binding> sources=new Dictionary<AudioSource,Binding>();
        readonly List<AudioSource> stale=new List<AudioSource>();
        readonly AudioPlugin plugin;
        sealed class Binding
        {
            internal OutputBus Bus;
            internal bool Held;
        }
        AudioMixer master;
        int zeros=-1;
        bool pending,refresh,reported,hadMaster;
        float next;
        internal EftOutputs(AudioPlugin owner){plugin=owner;}
        internal int Count=>sources.Count;

        int ZeroMask()
        {
            var settings=Singleton<SettingsManager>.Instantiated?Singleton<SettingsManager>.Instance?.Sound?.Settings:null;
            if(settings==null||settings.OverallVolume.Value<=0)return -1;
            int mask=0;
            if(settings.InterfaceVolume.Value<=0)mask|=1<<(int)OutputBus.UI;
            return mask;
        }
        bool State(bool force)
        {
            var active=SoundSettingsController.MasterMixer;
            int mask=ZeroMask();
            bool changed=force||active!=master||hadMaster!=(bool)active;
            if(changed){
                hadMaster=active;
                master=active;Array.Clear(groups,0,groups.Length);
            }
            changed|=mask!=zeros;
            zeros=mask;
            return changed;
        }
        AudioMixerGroup Resolve(OutputBus key)
        {
            if(!master)return null;
            int i=(int)key;
            if(groups[i])return groups[i];
            var matches=master.FindMatchingGroups(Names[i]);
            if(matches!=null)foreach(var g in matches){
                if(g&&g.audioMixer==master&&g.name==Names[i])return groups[i]=g;
            }
            return null;
        }
        static void Hold(AudioSource s,Binding binding,bool hold)
        {
            // Never undo somebody else's mute, including a muted NPC layer.
            if(hold){
                if(!s.mute){s.mute=true;binding.Held=true;}
            }else if(binding.Held){
                if(s.mute)s.mute=false;
                binding.Held=false;
            }
        }
        void UpdateOne(AudioSource s,Binding binding)
        {
            var group=Resolve(binding.Bus);
            if(!group){
                Hold(s,binding,true);pending=true;
                return;
            }
            if(s.outputAudioMixerGroup!=group)s.outputAudioMixerGroup=group;
            bool ready=s.outputAudioMixerGroup==group;
            if(!ready)pending=true;
            Hold(s,binding,!ready||(zeros&(1<<(int)binding.Bus))!=0);
        }
        void Failed(Exception error)
        {
            pending=true;
            if(reported)return;
            reported=true;
            plugin.Warn("Native output unavailable, holding affected sources: "+error.Message);
        }
        internal void Attach(AudioSource source,OutputBus bus)
        {
            if(!source)return;
            if(!sources.TryGetValue(source,out var binding)){
                binding=new Binding();
                sources.Add(source,binding);
            }
            binding.Bus=bus;
            try{
                // Playback can start before LateUpdate or while the jukebox
                // option is off. Validate this exact source before Play().
                if(State(false))refresh=true;
                UpdateOne(source,binding);
                if(pending)next=0;
            }catch(Exception ex){
                Hold(source,binding,true);refresh=true;Failed(ex);
            }
        }

        internal void Tick(bool deviceChanged)
        {
            if(sources.Count==0)return;
            try{
                bool changed=State(deviceChanged);
                float now=Time.unscaledTime;
                if(!changed&&!refresh&&now<next)return;
                refresh=false;pending=false;
                foreach(var pair in sources){
                    var s=pair.Key;
                    if(!s){stale.Add(s);continue;}
                    try{UpdateOne(s,pair.Value);}
                    catch(Exception ex){if(s)Hold(s,pair.Value,true);Failed(ex);}
                }
                foreach(var s in stale)sources.Remove(s);
                stale.Clear();next=now+(pending ? .1f:1f);
                if(!pending)reported=false;
            }catch(Exception ex){
                foreach(var pair in sources)if(pair.Key)Hold(pair.Key,pair.Value,true);
                refresh=true;Failed(ex);
            }
        }
        public void Dispose()
        {
            // Never unroute a playing clip into Unity's independent output.
            foreach(var p in sources){
                var s=p.Key;
                if(s&&s.outputAudioMixerGroup&&s.outputAudioMixerGroup.audioMixer==master)
                    Hold(s,p.Value,false);
            }
            sources.Clear();stale.Clear();Array.Clear(groups,0,groups.Length);master=null;
        }
    }
}
