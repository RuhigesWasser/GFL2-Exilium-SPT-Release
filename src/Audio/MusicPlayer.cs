using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.ElmoAudio
{
    // The only music owner for bridge, lounge and the two arcade games.
    // A paused record is a sample bookmark, not another audible source.
    internal sealed class MusicPlayer:IDisposable
    {
        internal const string Home="bridge",Room="lounge",Try="preview",Mini="arcade";
        readonly AudioPlugin plugin;
        readonly NativeMix mix;
        readonly GameObject host;
        readonly Catalog library;
        readonly Dictionary<string,Mark> marks=new Dictionary<string,Mark>();
        struct Mark{public int id,position;}
        RecordVoice live,tail;
        Packets cache,cache2;
        LoadJob work;
        float seconds=.35f;
        float missingMixerAt=-1f;
        int finished;
        long passBaseline;
        double stoppedAt=-1, nextRecovery;
        string lastContext="";
        internal int Wanted{get;private set;}
        internal int Current=>live==null?0:live.Track.AudioId;
        internal int Pending=>Wanted!=Current&&Wanted!=finished?Wanted:0;
        internal double Elapsed=>live==null?0:live.Position(AudioSettings.dspTime)/(double)live.Track.Rate;
        internal double Duration=>live==null?0:live.Track.Frames/(double)live.Track.Rate;
        internal bool Running=>live!=null&&live.Source&&live.Source.isPlaying;
        internal int SwapCount;
        internal bool EndReached{get;private set;}
        internal MusicPlayer(AudioPlugin plugin,GameObject host,NativeMix mix)
        {
            this.plugin=plugin;this.host=host;this.mix=mix;library=plugin.Library;
        }
        static bool SameSong(int a,int b)=>a==b||(a==30027||a==30028)&&(b==30027||b==30028);
        void Save(RecordVoice v)
        {
            if(v==null||(v.Context!=Home&&v.Context!=Room))return;
            marks[v.Context]=new Mark{id=v.Track.AudioId,position=v.Position(AudioSettings.dspTime)};
        }
        internal void Forget(string context)=>marks.Remove(context);
        // Retain exclusive ownership of the menu sources until the old record
        // has reached zero. A new selection can cancel the fade on the next tick.
        internal bool FadingOut()
        {
            if(live==null || !live.Source || live.Level<=0f || !mix.Valid || mix.MusicZero)return false;
            mix.Claim();
            live.Apply(Mathf.MoveTowards(live.Level,0f,Time.unscaledDeltaTime/.15f),
                false,plugin.Speech.Gain,mix.MusicScale);
            return live.Level>0f;
        }
        internal void FinishPreview(string area,int id)
        {
            if(live!=null&&live.Context==Try&&Current==id)live.Context=area;
        }
        internal void Halt(bool keep,bool dropCache=false,bool holdMenu=false)
        {
            stoppedAt=-1;
            if(!holdMenu)missingMixerAt=-1f;
            if(keep)Save(live);
            bool changed=live!=null||Wanted!=0;
            live?.Dispose();live=null;
            tail?.Dispose();tail=null;
            if(dropCache){cache=cache2=null;work=null;}
            finished=Wanted=0;passBaseline=0;EndReached=false;lastContext="";
            // The loader also needs silence. Never briefly restore a running
            // Tarkov record just because our streaming voice has stopped.
            if(holdMenu)mix.Claim();else mix.Release();
            if(changed)plugin.Changed();
        }
        void Defect(Asset a,string why)
        {
            a.Available=false;plugin.Warn("Record "+a.AudioId+" disabled: "+why);
            if(live!=null&&live.Track==a)Halt(false,holdMenu:TarkovDisc.IsTrack(a.AudioId));
            plugin.Failed(a.AudioId);
        }
        Packets Read(int id)
        {
            if(work!=null&&work.Done){
                var j=work;work=null;
                if(j.Packets==null)Defect(j.Item,j.Error);
                else{cache2=cache;cache=j.Packets;}
            }
            if(cache!=null&&cache.Item.AudioId==id)return cache;
            if(cache2!=null&&cache2.Item.AudioId==id)return cache2;
            if(work==null&&library.Available(id))work=new LoadJob(library.Scores[id]);
            return null;
        }
        void Preload(int id)
        {
            if(id<=0||id==TarkovDisc.Off||TarkovDisc.IsTrack(id)||!library.Available(id))return;
            if((cache!=null&&cache.Item.AudioId==id)||(cache2!=null&&cache2.Item.AudioId==id))return;
            if(work!=null){
                if(!work.Done)return;
                var j=work;work=null;
                if(j.Packets==null)Defect(j.Item,j.Error);
                else{cache2=cache;cache=j.Packets;}
                if((cache!=null&&cache.Item.AudioId==id)||(cache2!=null&&cache2.Item.AudioId==id))return;
            }
            work=new LoadJob(library.Scores[id]);
        }
        void Start(Asset song,Packets packet,string context)
        {
            bool phase=live!=null&&live.Context==context&&SameSong(Current,song.AudioId);
            int frame=0;
            double when=AudioSettings.dspTime+.055;
            if(phase)frame=live.Position(when);
            else if((context==Home||context==Room)&&marks.TryGetValue(context,out var m)&&SameSong(m.id,song.AudioId))frame=m.position;
            bool quick=context==Mini||live?.Context==Mini||context==Try||live?.Context==Try;
            seconds=phase ? .9f:quick ? .19f:context=="result" ? .1f:live==null ? .8f:.7f;
            var fresh=new RecordVoice(host,mix.Music,song,packet,context,frame,when);
            if(!phase)Save(live);
            // The replacement is scheduled at zero gain. Retire the old source
            // before allowing the new one to fade in, even on rapid previews.
            live?.Dispose();
            live=fresh;stoppedAt=-1;passBaseline=0;EndReached=false;SwapCount++;
            mix.Claim();plugin.Changed();
        }
        // Only recover our own looping menu voice. Pause preserves Unity's
        // carrier cursor, whereas a stopped stream resets it to zero.
        bool LostMenuStream(double now)
        {
            if(live==null || live.Context!=Home || !live.Track.Loop ||
               !live.Started(now) || live.Source.isPlaying || ElmoAudioBool.AudioListenerPause() ||
               mix.MusicZero || !live.Source.isActiveAndEnabled || live.Source.timeSamples!=0){
                stoppedAt=-1;
                return false;
            }
            if(stoppedAt<0)stoppedAt=now;
            if(now-stoppedAt<.3 || now<nextRecovery)return false;
            nextRecovery=now+3;
            return true;
        }

        internal void Tick(int id,string context,bool autoAdvance=false,int preloadId=0)
        {
            EndReached=false;
            if(id==TarkovDisc.Off){
                if(FadingOut())return;
                // No silent placeholder clip. Keep only the stock menu
                // source muted, without touching any exposed mixer gain.
                if(live!=null||tail!=null||Wanted!=0)Halt(true,holdMenu:true);
                else mix.Claim();
                return;
            }
            // A device reset can temporarily invalidate every mixer group.
            // Preserve the saved cursor and ownership through that brief gap,
            // but allow native fallback if the mixer never comes back.
            if(!mix.Valid&&mix.Claimed&&id!=0&&library.Available(id)){
                if(missingMixerAt<0f)missingMixerAt=Time.unscaledTime;
                if(Time.unscaledTime-missingMixerAt<.75f){
                    if(live!=null||tail!=null||Wanted!=0)Halt(true,holdMenu:true);
                    else mix.Claim();
                    return;
                }
            }else missingMixerAt=-1f;
            if(!mix.Valid||id==0||!library.Available(id)){
                if(FadingOut())return;
                if(live!=null||tail!=null||Wanted!=0||mix.Claimed)Halt(true);
                return;
            }
            if(id!=Wanted||context!=lastContext){
                Wanted=id;lastContext=context;finished=0;plugin.Changed();
            }
            if(finished==id){mix.Claim();return;}
            if(live?.Decoder?.Failed==true){Defect(live.Track,"audio packet");return;}
            if(live!=null&&TarkovDisc.IsTrack(Current)&&live.Source){
                var playing=live.Source.clip;
                if(!playing||!library.Scores.TryGetValue(Current,out var active)||active.NativeClip!=playing){
                    Halt(true,holdMenu:true);return;
                }
                if(playing.loadState==AudioDataLoadState.Failed){Defect(active,"native clip");return;}
            }
            if(live!=null&&(!live.Source||live.Source.outputAudioMixerGroup!=mix.Music||
                LostMenuStream(AudioSettings.dspTime))){
                // The requested track is valid. Do not expose the native song
                // for a frame while replacing a lost source.
                Halt(true,holdMenu:true);
                return;
            }
            if(live!=null&&id==Current&&live.Context!=context){
                // Identical tracks in the arcade and in the player's selection
                // are different sessions. A preview of an already playing
                // selection can share its playback head without losing the mark.
                if(context==Try || live.Context==Try){
                    Save(live);live.Context=context;plugin.Changed();
                }else if(context!=Mini&&live.Context!=Mini&&context!=Room&&live.Context!=Room){
                    live.Context=context;
                }
            }
            if(live==null||id!=Current||live.Context!=context){
                // Keep the stock song out while reading a cold record after
                // a loader. A missing/invalid track still uses the exit above.
                if(live==null)mix.Claim();
                bool builtIn=TarkovDisc.IsTrack(id);
                var item=library.Scores[id];
                var p=builtIn?null:Read(id);
                if(builtIn||p!=null){
                    if(FadingOut())return;
                    try{Start(item,p,context);}
                    catch(Exception ex){Defect(item,ex.Message);return;}
                }
            }
            if(live==null)return;
            mix.Claim();
            double now=AudioSettings.dspTime;
            float speech=plugin.Speech.Gain;
            float scale=mix.MusicScale;
            if(!live.Started(now)){
                return;
            }
            // Observe Unity's carrier wrap even with both frontends closed.
            // A later preview must resume after the intro, not at a wrapped
            // carrier timestamp inside the intro.
            if(live.Track.Loop)live.Position(now);
            if(live.Complete(now)){
                finished=Current;EndReached=autoAdvance;live.Dispose();live=null;tail?.Dispose();tail=null;plugin.Changed();return;
            }
            if(autoAdvance){
                double rem=live.RemainingSeconds(now);
                long pass=live.PassCount(now);
                if(preloadId!=0&&preloadId!=Current&&rem<=3.5)Preload(preloadId);
                double len=live.Track.Frames/(double)Math.Max(1,live.Track.Rate);
                if(pass>passBaseline||(len>=2.0&&rem<=.18)){
                    EndReached=true;
                }
            }else if(live.Track.Loop){
                passBaseline=live.PassCount(now);
            }
            float f=Mathf.Min(1f,live.Level+Math.Min(Time.unscaledDeltaTime,.08f)/seconds);
            live.Apply(f,mix.MusicZero,speech,scale);
        }
        public void Dispose(){Halt(false,true);marks.Clear();}
    }
}
