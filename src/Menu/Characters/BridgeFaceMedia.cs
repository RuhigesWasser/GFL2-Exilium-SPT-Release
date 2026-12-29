using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.UI;
using EFT.Settings;
using EFT.Settings.Sound;
using UnityEngine;
using UnityEngine.Audio;
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private sealed class FaceMedia:IDisposable
        {
            private readonly FaceCue[] _events;
            private readonly AudioSource[] _voices;
            private readonly AudioClip[] _clips;
            private readonly bool[] _fired;
            private bool _disposed;
            private readonly MethodInfo _release;
            private AudioMixer _master;
            private AudioMixerGroup _ui;
            private float _retryUiAt;
            internal int Triggered { get;private set; }
            internal int Audible { get;private set; }
            internal int Expected=>_events.Length;
            private static AudioClip Decode(string dir,FaceCue cue){
                if(Path.GetFileName(cue.file)!=cue.file)throw new InvalidDataException("Invalid audio reference");
                using(var f=new BinaryReader(File.OpenRead(Path.Combine(dir,"Audio",cue.file)))){
                    if(f.ReadUInt32()!=0x37324350)throw new InvalidDataException("Audio magic");
                    int count=f.ReadInt32(),hz=f.ReadInt32(),channels=f.ReadInt32();
                    if(!(count>0&&hz>=8000&&hz<=96000&&count<40*hz&&channels>=1&&channels<=2&&
                        f.BaseStream.Length==16+count*channels*2L))throw new InvalidDataException("Bad contact sound");
                    var pcm=f.ReadBytes(count*channels*2);
                    var samples=new float[count*channels];
                    for(int i=0;i<samples.Length;i++)samples[i]=(short)(pcm[i*2]|pcm[2*i+1]<<8)/32768f;
                    var clip=AudioClip.Create("Bridge performance "+cue.id,count,channels,hz,false);
                    try{
                        if(!clip||!clip.SetData(samples,0))throw new InvalidDataException("Audio data "+cue.id);
                        return clip;
                    }catch{
                        if(clip)Object.Destroy(clip);
                        throw;
                    }
                }
            }
            private static Type MusicApi(){
                foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()){
                    var t=assembly.GetType("Gfl2.ElmoAudio.ElmoMusicApi",false);if(t!=null)return t;
                }
                return null;
            }
            private static void Signal(MethodInfo callback,AudioSource source){
                if(callback==null||!source)return;
                try{callback.Invoke(null,new object[]{source});}
                catch(Exception e){Plugin.Log.LogWarning("[Contact] Speech bus: "+e.GetBaseException().Message);}
            }
            internal FaceMedia(Transform group,FaceInfo track,string directory){
                _events=track.cues;
                _voices=new AudioSource[_events.Length];_clips=new AudioClip[_events.Length];_fired=new bool[_events.Length];
                Type api=MusicApi();
                var speech=api?.GetMethod("RegisterSpeechSource",new[]{typeof(AudioSource)});
                _release=api?.GetMethod("UnregisterSpeechSource",new[]{typeof(AudioSource)});
                try{
                    for(int i=0;i<_events.Length;i++){
                        var ev=_events[i];var source=_voices[i]=group.gameObject.AddComponent<AudioSource>();
                        source.playOnAwake=false;source.loop=false;source.spatialBlend=0;
                        source.ignoreListenerPause=true;source.priority=ev.voice?12:42;
                        source.volume=0f;
                        _clips[i]=Decode(directory,ev);
                        source.clip=_clips[i];
                        if(ev.voice)Signal(speech,source);
                    }
                }catch{Dispose();throw;}
            }
            // The contact performance also runs without the optional music plugin.
            // Use the current EFT interface channel for speech and its timed sound cues.
            private AudioMixerGroup ResolveInterfaceGroup(){
                var master=SoundSettingsController.MasterMixer;
                if(!master)return null;
                if(_master!=master){_master=master;_ui=null;_retryUiAt=0;}
                var gui=Singleton<GUISounds>.Instantiated?Singleton<GUISounds>.Instance:null;
                var current=gui?gui.UIMixerGroup:null;
                if(current&&current.audioMixer==master&&current.name=="UI")return _ui=current;
                if(_ui)return _ui;
                if(Time.unscaledTime<_retryUiAt)return null;
                _retryUiAt=Time.unscaledTime+.1f;
                var matches=master.FindMatchingGroups("UI");
                if(matches!=null)foreach(var group in matches)
                    if(group&&group.audioMixer==master&&group.name=="UI")return _ui=group;
                return null;
            }
            internal void Step(float t){
                if(_disposed)return;
                var controls=Singleton<SettingsManager>.Instantiated?Singleton<SettingsManager>.Instance?.Sound?.Settings:null;
                var group=ResolveInterfaceGroup();
                bool zero=!group||controls==null||controls.OverallVolume.Value<=0||controls.InterfaceVolume.Value<=0;
                for(int i=0;i<_events.Length;i++){
                    var s=_voices[i];var ev=_events[i];
                    if(!s||t<ev.time||!_clips[i]||s.clip!=_clips[i]||(_fired[i]&&!s.isPlaying))continue;
                    if(group&&s.outputAudioMixerGroup!=group)s.outputAudioMixerGroup=group;
                    float gain=zero||s.outputAudioMixerGroup!=group?0f:(ev.voice?1f:.81f);
                    if(s.volume!=gain)s.volume=gain;
                    if(_fired[i])continue;
                    _fired[i]=true;Triggered++;
                    float length=_clips[i].length;
                    if(t-ev.time>=length)continue;
                    if(t-ev.time>.026f)s.time=Mathf.Min(t-ev.time,length-.002f);
                    s.Play();
                    if(s.isPlaying)Audible++;
                }
            }
            public void Dispose(){
                if(_disposed)return;
                _disposed=true;
                for(int i=0;i<_voices.Length;i++){
                    // Unity can destroy or rebind a source before the actor is retired.
                    // The take owns exactly the decoded clip, never a replacement.
                    var src=_voices[i];var clip=_clips[i];
                    _voices[i]=null;_clips[i]=null;
                    try{
                        if(src&&_events[i].voice)Signal(_release,src);
                        if(src&&clip&&src.clip==clip){src.Stop();src.clip=null;}
                    }catch(Exception e){
                        Plugin.Log?.LogWarning("[Contact] Source cleanup "+_events[i].id+": "+e.GetBaseException().Message);
                    }finally{
                        if(clip)Object.Destroy(clip);
                    }
                }
            }
        }
    }
}
