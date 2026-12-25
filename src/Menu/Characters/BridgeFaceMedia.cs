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
using Object=UnityEngine.Object;

namespace Gfl2.MainMenu
{
    internal sealed partial class BridgeSceneStage
    {
        private sealed class FaceMedia:IDisposable
        {
            private readonly FaceCue[] _events;
            private readonly AudioSource[] _voices;
            private readonly bool[] _fired;
            private readonly MethodInfo _release;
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
                    if(!clip||!clip.SetData(samples,0)){
                        if(clip)Object.Destroy(clip);
                        throw new InvalidDataException("Audio data "+cue.id);
                    }
                    return clip;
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
                _voices=new AudioSource[_events.Length];_fired=new bool[_events.Length];
                Type api=MusicApi();
                var speech=api?.GetMethod("RegisterSpeechSource",new[]{typeof(AudioSource)});
                _release=api?.GetMethod("UnregisterSpeechSource",new[]{typeof(AudioSource)});
                try{
                    // The bridge carries the lounge outfit throughout the shot.
                    // Nothing from the refit loadout is acquired, even off camera.
                    var gui=Singleton<GUISounds>.Instantiated?Singleton<GUISounds>.Instance:null;
                    var mixer=gui==null?null:gui.GetCommonSoundsMixerGroup();
                    for(int i=0;i<_events.Length;i++){
                        var ev=_events[i];var source=_voices[i]=group.gameObject.AddComponent<AudioSource>();
                        source.playOnAwake=false;source.loop=false;source.spatialBlend=0;
                        source.ignoreListenerPause=true;source.priority=ev.voice?12:42;
                        if(mixer)source.outputAudioMixerGroup=mixer;
                        source.clip=Decode(directory,ev);
                        if(ev.voice)Signal(speech,source);
                    }
                }catch{Dispose();throw;}
            }
            internal void Step(float t){
                var controls=Singleton<SettingsManager>.Instantiated?Singleton<SettingsManager>.Instance?.Sound?.Settings:null;
                bool zero=controls!=null&&(controls.OverallVolume.Value==0||controls.InterfaceVolume.Value==0);
                for(int i=0;i<_events.Length;i++){
                    var s=_voices[i];var ev=_events[i];
                    if(!s)continue;
                    s.volume=zero?0:(ev.voice?1:.81f);
                    if(_fired[i]||t<ev.time)continue;
                    _fired[i]=true;Triggered++;
                    if(t-ev.time>=s.clip.length)continue;
                    if(t-ev.time>.026f)s.time=Mathf.Min(t-ev.time,s.clip.length-.002f);
                    s.Play();
                    if(s.isPlaying)Audible++;
                }
            }
            public void Dispose(){
                for(int i=0;i<_voices.Length;i++){
                    var src=_voices[i];if(!src)continue;
                    if(_events[i].voice)Signal(_release,src);
                    var clip=src.clip;src.Stop();src.clip=null;if(clip)Object.Destroy(clip);
                }
            }
        }
    }
}
