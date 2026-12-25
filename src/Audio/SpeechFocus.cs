using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.ElmoAudio
{
    // Only dedicated dialogue emitters are registered. Never read a shared UI
    // bus, tap the listener, or change the volume of a speaker.
    internal sealed class SpeechFocus
    {
        const float Attack=.12f,Hold=.24f,Release=.60f;
        const float Floor=.7079458f; // -3 dB
        readonly List<AudioSource> voices=new List<AudioSource>(8);
        float hold,amount;
        internal float Gain{get;private set;}=1f;
        internal bool Watch(AudioSource source)
        {
            if(!source)return false;
            for(int i=0;i<voices.Count;i++)
                if(voices[i]&&voices[i].Pointer==source.Pointer)return true;
            voices.Add(source);
            return true;
        }
        internal bool Forget(AudioSource source)
        {
            if(ReferenceEquals(source,null))return false;
            var ptr=source.Pointer;
            for(int i=voices.Count-1;i>=0;i--){
                var v=voices[i];
                if(!ReferenceEquals(v,null)&&v.Pointer==ptr){voices.RemoveAt(i);return true;}
            }
            return false;
        }

        internal void Tick(NativeMix mix,float delta,bool inMenu)
        {
            if(!inMenu){Reset();return;}
            bool talking=false;
            for(int i=voices.Count-1;i>=0;i--){
                var src=voices[i];
                if(!src){voices.RemoveAt(i);continue;}
                if(talking||!src.isActiveAndEnabled||!src.isPlaying||src.mute||src.volume<=.0001f||
                   ElmoAudioBool.AudioSourceIsVirtual(src)||(!ElmoAudioBool.AudioSourceIgnoreListenerPause(src)&&ElmoAudioBool.AudioListenerPause())||mix.SilentGroup(src))continue;
                // PlayDelayed/PlayScheduled also report playing while waiting.
                if(src.clip&&src.timeSamples==0)continue;
                talking=true;
            }
            Advance(talking,delta);
        }

        // One envelope per client, independent of scene, playlist, channel
        // count and the current crossfade. Natural pauses keep the last level.
        internal void Advance(bool talking,float delta)
        {
            if(delta<=0)return;
            if(talking){
                hold=Hold;
                amount=Mathf.Min(1f,amount+delta/Attack);
            }else{
                float held=Mathf.Min(delta,hold);
                hold-=held;
                amount=Mathf.Max(0f,amount-(delta-held)/Release);
            }
            float smooth=amount*amount*(3f-2f*amount);
            Gain=1f-(1f-Floor)*smooth;
        }
        internal void Reset(){hold=amount=0;Gain=1f;}
        internal void Clear(){voices.Clear();Reset();}
    }
}
