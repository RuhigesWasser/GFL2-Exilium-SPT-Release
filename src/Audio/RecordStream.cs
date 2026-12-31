using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Audio;
using Object=UnityEngine.Object;

namespace Gfl2.ElmoAudio
{
    // One immutable compressed record per cache entry. Never open files on the audio thread.
    internal sealed class Packets
    {
        internal readonly Asset Item;
        internal readonly byte[] Data;
        internal readonly int Pre;
        internal readonly int[] Offset;
        internal Packets(Asset item)
        {
            Item=item;
            byte[] b=Data=item.Load();
            if(b.Length<30||BitConverter.ToUInt64(b,0)!=0x315355504f4d4c45UL||BitConverter.ToInt32(b,8)!=item.AudioId||
               BitConverter.ToInt32(b,12)!=item.Frames||BitConverter.ToInt32(b,16)!=item.LoopStart)
                throw new InvalidDataException("Record header "+item.AudioId);
            int n=BitConverter.ToInt32(b,24);Pre=BitConverter.ToInt32(b,20);
            if(Pre<0||Pre>=960||n!=(item.Frames+Pre+959)/960||28+2*n>=b.Length)
                throw new InvalidDataException("Frame count "+item.AudioId);
            Offset=new int[n+1];int pos=28+n*2;
            for(int i=0;i<n;i++){
                int bytes=BitConverter.ToUInt16(b,28+i*2);
                if(bytes<1||bytes>1275||pos+bytes>b.Length)throw new InvalidDataException("Packet "+i);
                Offset[i]=pos;pos+=bytes;
            }
            Offset[n]=pos;
            if(pos!=b.Length)throw new InvalidDataException("Trailing bytes");
        }
    }
    internal sealed class LoadJob
    {
        internal readonly Asset Item;
        internal volatile bool Done;
        internal Packets Packets;
        internal string Error;
        internal LoadJob(Asset item)
        {
            Item=item;
            ThreadPool.QueueUserWorkItem(_=>{
                try{Packets=new Packets(item);}
                catch(Exception ex){Error=ex.Message;}
                finally{Done=true;}
            });
        }
    }

    // Decode only the packets needed by Unity's streaming callback. The Opus ABI is supplied by EFT.
    internal sealed unsafe class RecordStream:IDisposable
    {
        static IntPtr _opusHandle;
        static RecordStream()
        {
            NativeLibrary.SetDllImportResolver(typeof(RecordStream).Assembly, (name, asm, searchPath) =>
            {
                if (string.Equals(name, "opus", StringComparison.OrdinalIgnoreCase))
                {
                    if (_opusHandle == IntPtr.Zero)
                    {
                        string path = Path.Combine(Application.dataPath, "Plugins", "x86_64", "opus.dll");
                        if (File.Exists(path)) NativeLibrary.TryLoad(path, out _opusHandle);
                    }
                    return _opusHandle;
                }
                return IntPtr.Zero;
            });
        }
        float[] il2cppBridge;
        [DllImport("opus",CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr opus_decoder_create(int rate,int channels,out int err);
        [DllImport("opus",CallingConvention=CallingConvention.Cdecl)]
        static extern int opus_decoder_init(IntPtr state,int rate,int channels);
        [DllImport("opus",CallingConvention=CallingConvention.Cdecl)]
        static extern void opus_decoder_destroy(IntPtr state);
        [DllImport("opus",CallingConvention=CallingConvention.Cdecl)]
        static extern int opus_decode_float(IntPtr state,byte* data,int bytes,float* pcm,int size,int fec);

        readonly Packets file;
        readonly object gate=new object();
        readonly float[] pcm=new float[1920];
        IntPtr state;
        int pkt,used,cursor;
        const int Join=96; // last 2 ms only, timeline and loop points stay unchanged
        readonly float firstLeft,firstRight;
        readonly bool soften;
        internal volatile bool Failed;
        internal int Cursor=>Volatile.Read(ref cursor);
        internal int Wraps;
        internal RecordStream(Packets file,int start)
        {
            this.file=file;
            state=opus_decoder_create(48000,2,out int err);
            if(state==IntPtr.Zero||err!=0){Dispose();throw new InvalidOperationException("Opus decoder "+err);}
            try{
                var m=file.Item;
                if(m.Loop&&m.Frames-m.LoopStart>2*Join){
                    if(!Seek(m.LoopStart))throw new InvalidDataException("Invalid loop entry");
                    firstLeft=pcm[used*2];firstRight=pcm[used*2+1];
                    if(!Seek(m.Frames-1))throw new InvalidDataException("Invalid loop end");
                    // Preserve already quiet joins. A few source regions were
                    // authored for CRI's loop treatment and can click on a raw wrap.
                    soften=Math.Abs(firstLeft-pcm[used*2])>.02f||Math.Abs(firstRight-pcm[used*2+1])>.02f;
                }
                if(!Seek(file.Item.Clamp(start)))throw new InvalidDataException("Bad start packet");
            }catch{Dispose();throw;}
        }
        bool Next()
        {
            if(pkt+1>=file.Offset.Length)return false;
            int off=file.Offset[pkt],size=file.Offset[++pkt]-off;
            used=0;
            fixed(byte* src=file.Data)
            fixed(float* dst=pcm)
                return opus_decode_float(state,src+off,size,dst,960,0)==960;
        }
        bool Seek(int frame)
        {
            if(opus_decoder_init(state,48000,2)!=0)return false;
            int raw=frame+file.Pre;
            int end=raw/960;
            // Prime at least 120 ms before a non-zero loop entry.
            pkt=Math.Max(0,end-6);
            while(pkt<=end)if(!Next())return false;
            used=raw%960;cursor=frame;
            return true;
        }
        internal void Read(float[] buffer)
        {
            lock(gate){
                int write=0;
                try{
                    while(state!=IntPtr.Zero&&!Failed&&write+1<buffer.Length){
                        if(cursor>=file.Item.Frames){
                            if(!file.Item.Loop)break;
                            if(!Seek(file.Item.LoopStart)){Failed=true;break;}
                            ++Wraps;
                        }
                        if(used==960&&!Next()){Failed=true;break;}
                        int count=Math.Min((buffer.Length-write)/2,Math.Min(file.Item.Frames-cursor,960-used));
                        Buffer.BlockCopy(pcm,used*8,buffer,write*4,count*8);
                        if(soften&&cursor+count>file.Item.Frames-Join){
                            int before=file.Item.Frames-Join-cursor;
                            for(int j=Math.Max(before,0);j<count;j++){
                                float k=(j-before+1)/(float)Join;
                                k=k*k*(3-2*k);
                                int p=write+2*j;
                                buffer[p]+=(firstLeft-buffer[p])*k;
                                buffer[p+1]+=(firstRight-buffer[p+1])*k;
                            }
                        }
                        write+=count*2;used+=count;cursor+=count;
                    }
                }catch{Failed=true;}
                if(write<buffer.Length)Array.Clear(buffer,write,buffer.Length-write);
            }
        }
        internal void ReadIl2Cpp(Il2CppStructArray<float> buffer)
        {
            if (buffer == null) return;
            int len = buffer.Length;
            if (len <= 0) return;
            if (il2cppBridge == null || il2cppBridge.Length != len) il2cppBridge = new float[len];
            Read(il2cppBridge);
            il2cppBridge.AsSpan(0, len).CopyTo(buffer.AsSpan());
        }
        public void Dispose()
        {
            lock(gate){
                if(state==IntPtr.Zero)return;
                opus_decoder_destroy(state);
                state=IntPtr.Zero;
            }
        }
    }

    internal sealed class RecordVoice:IDisposable
    {
        internal readonly Asset Track;
        internal readonly AudioSource Source;
        internal readonly RecordStream Decoder;
        readonly AudioClip clip;
        readonly AudioClip.PCMReaderCallback readerCallback;
        readonly bool borrowed;
        readonly int initial;
        readonly double dspStart;
        internal float Level;
        internal string Context;
        long laps;
        int previous;
        bool sampled;
        long RawCursor(double now)
        {
            if(!Started(now))return initial;
            if(Source && Source.isPlaying){
                int sample=Source.timeSamples;
                if(Track.Loop&&previous-sample>Track.Frames/2)laps+=Track.Frames;
                previous=sample;sampled=true;
                long ahead=(long)Math.Max(0,Math.Round((now-AudioSettings.dspTime)*Track.Rate));
                // The native clip has already been seeked. The Opus carrier
                // always starts at zero and its decoder owns the offset.
                return (borrowed?0L:initial)+laps+sample+ahead;
            }
            // A stopped or paused menu voice must resume from the last
            // reported sample, not from time spent without output.
            if(sampled&&Track.Loop&&Context==MusicPlayer.Home)return (borrowed?0L:initial)+laps+previous;
            return initial+(long)Math.Max(0,Math.Round((now-dspStart)*Track.Rate));
        }
        internal int Position(double now)=>Track.Clamp(RawCursor(now));
        internal long PassCount(double now)
        {
            long raw=RawCursor(now);
            if(raw<Track.Frames)return 0;
            if(!Track.Loop)return 1;
            long loopLen=Math.Max(1L,Track.Frames-Track.LoopStart);
            return 1L+(raw-Track.Frames)/loopLen;
        }
        internal double RemainingSeconds(double now)
        {
            if(Track.Rate<=0||Track.Frames<=0)return double.PositiveInfinity;
            long raw=RawCursor(now);
            long remaining;
            if(raw<Track.Frames)remaining=Track.Frames-raw;
            else if(!Track.Loop)remaining=0;
            else{
                long loopLen=Math.Max(1L,Track.Frames-Track.LoopStart);
                long mod=(raw-Track.Frames)%loopLen;
                remaining=loopLen-mod;
            }
            return remaining/(double)Track.Rate;
        }
        internal bool Complete(double now)=>!Track.Loop && Position(now)>=Track.Frames;
        internal bool Started(double now)=>now>=dspStart;
        internal RecordVoice(GameObject host,AudioMixerGroup group,Asset track,Packets data,string context,int position,double when)
        {
            if(!group)throw new InvalidOperationException("Music group not ready");
            Track=track;Context=context;initial=Track.Clamp(position);dspStart=when;
            borrowed=TarkovDisc.IsTrack(track.AudioId);
            try{
                if(borrowed){
                    clip=track.NativeClip;
                    if(!clip||clip.loadState==AudioDataLoadState.Failed)
                        throw new InvalidOperationException("Native menu clip unavailable");
                }else{
                    Decoder=new RecordStream(data,initial);
                    // Unity's clip loops are only a streaming carrier. The reader handles the exact repeat region.
                    readerCallback=(AudioClip.PCMReaderCallback)(Action<Il2CppStructArray<float>>)Decoder.ReadIl2Cpp;
                    clip=AudioClip.Create("Elmo.Record."+Track.AudioId,Track.Frames,2,48000,true,readerCallback);
                    if(!clip)throw new InvalidOperationException("Streaming clip creation failed");
                    clip.hideFlags=HideFlags.DontUnloadUnusedAsset;
                }
                Source=AudioPlugin.MakeSource(host,group);
                Source.volume=0;Source.loop=Track.Loop;Source.clip=clip;
                if(borrowed&&initial>0)Source.timeSamples=initial;
                Source.PlayScheduled(when);
            }catch{Dispose();throw;}
        }
        internal void Apply(float t,bool zero,float speech,float scale=1f)
        {
            Level=Mathf.Clamp01(t);
            if(Source){
                // Keep the fade position independent of speech and player settings.
                Source.volume=Mathf.Clamp01(Track.Gain*scale)*Mathf.Sin(Level*Mathf.PI*.5f)*speech;
                Source.mute=zero;
            }
        }
        public void Dispose()
        {
            if(Source){Source.Stop();Source.clip=null;Object.Destroy(Source);}
            if(!borrowed&&clip)Object.Destroy(clip);
            Decoder?.Dispose();
        }
    }
}
