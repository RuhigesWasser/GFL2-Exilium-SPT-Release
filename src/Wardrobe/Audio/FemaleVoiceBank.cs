using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Scopes joins by trigger as well as asset name: USEC 6 has two differently
    // recorded injury lines with the same name, length, sample rate and channels.
    internal sealed class FemaleVoiceBank : IDisposable
    {
        [Serializable] private sealed class Index {public int version;public long bytes;public Entry[] entries;}
        [Serializable] internal sealed class Entry {public string name;public string[] events;public long offset;public int frames,rate,channels;}
        private readonly Dictionary<string,Dictionary<string,Entry>> byEvent=new Dictionary<string,Dictionary<string,Entry>>();
        private readonly Dictionary<string,List<Entry>> choices=new Dictionary<string,List<Entry>>();
        private readonly FileStream pcm;

        internal FemaleVoiceBank(string directory){
            var index=Newtonsoft.Json.JsonConvert.DeserializeObject<Index>(File.ReadAllText(Path.Combine(directory,"native-female.json")));
            var path=Path.Combine(directory,"native-female.pcm");
            if(index==null||index.version!=1||index.entries==null||index.entries.Length==0||new FileInfo(path).Length!=index.bytes)
                throw new InvalidDataException("Incomplete female PMC audio bank");
            foreach(var e in index.entries){
                if(e==null||string.IsNullOrEmpty(e.name)||e.frames<1||e.rate<8000||e.rate>96000||e.channels<1||e.channels>2||
                   e.offset<0||e.offset+2L*e.frames*e.channels>index.bytes||e.events==null||e.events.Length==0)
                    throw new InvalidDataException("Invalid female voice record");
                foreach(var trigger in e.events){
                    if(!byEvent.TryGetValue(trigger,out var names)){
                        byEvent[trigger]=names=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
                        choices[trigger]=new List<Entry>();
                    }
                    names.Add(e.name,e);choices[trigger].Add(e);
                }
            }
            pcm=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,8192,FileOptions.RandomAccess);
        }

        private static string FallbackEvent(string trigger){
            switch(trigger){
                case "Toxic":
                case "Provocation":
                case "LowKarmaAttack":
                case "LocateHostiles":
                case "OnSwitchToMeleeWeapon":
                    return "OnFight";
                case "UnderFire":
                    return "GetInCover";
                case "StartHeal":
                    return "HurtLight";
                case "Greetings":
                    return "Cooperation";
                case "Warning":
                case "Mine":
                    return "Stop";
                case "MumblePhrase":
                    return "OnMutter";
                case "OnWeaponMisfired":
                    return "OnWeaponJammed";
                default:
                    return null;
            }
        }

        // Ear-verified 100% clean female / dry-airflow OnBreath tracks in native-female.pcm
        // (excludes the ~30 unconverted deep male PMC breath/cough leaks such as Rob_breath_near_death).
        private static readonly string[] CleanBreathSprint = { "bear2_breath_sprint", "bear1_breath_sprint", "usec1_breath_sprint_01", "usec6_breath_sprint" };
        private static readonly string[] CleanBreathHurt = { "usec1_breath_hurt_01", "Vitaly_brath_hurt" };
        private static readonly string[] CleanBreathDeath = { "bear2_breath_death", "bear1_breath_death", "Vitaly_breath_death" };
        private static readonly string[] CleanBreathOk = { "usec2_breath_ok", "usec4_breath_ok", "bear1_breath_ok", "usec6_breath_ok" };

        private Entry ResolveCleanBreath(Dictionary<string,Entry> names,TaggedClip original){
            string clipName=original?.Clip!=null?original.Clip.name:string.Empty;
            string low=clipName.ToLowerInvariant();
            string[] bucket;
            if(low.Contains("sprint"))bucket=CleanBreathSprint;
            else if(low.Contains("death")||low.Contains("agony"))bucket=CleanBreathDeath;
            else if(low.Contains("hurt")||low.Contains("heavy")||low.Contains("cough")||low.Contains("caugh"))bucket=CleanBreathHurt;
            else bucket=CleanBreathOk;

            // Keep exact match only when it belongs to our ear-verified clean female bucket
            for(int i=0;i<bucket.Length;i++)
                if(string.Equals(bucket[i],clipName,StringComparison.OrdinalIgnoreCase)&&names.TryGetValue(bucket[i],out var exact))
                    return exact;

            uint seed=original!=null?(uint)original.NetId:0u;
            if(seed==0u&&!string.IsNullOrEmpty(clipName))seed=(uint)clipName.GetHashCode();
            for(int attempt=0;attempt<bucket.Length;attempt++){
                string pick=bucket[(int)((seed+(uint)attempt)%(uint)bucket.Length)];
                if(names.TryGetValue(pick,out var entry))return entry;
            }
            foreach(string fallback in CleanBreathOk)
                if(names.TryGetValue(fallback,out var okEntry))return okEntry;
            return null;
        }

        internal Entry Resolve(string trigger,TaggedClip original){
            if(!byEvent.TryGetValue(trigger,out var names)){
                string fb=FallbackEvent(trigger);
                if(fb==null || !byEvent.TryGetValue(fb,out names))return null;
                trigger=fb;
            }
            if(string.Equals(trigger,"OnBreath",StringComparison.Ordinal)){
                var clean=ResolveCleanBreath(names,original);
                if(clean!=null)return clean;
            }
            if(original.Clip!=null&&names.TryGetValue(original.Clip.name,out var exact))return exact;
            // Custom voices may add variants to an existing native event. Prefer a
            // confirmed take of the same function instead of an unrelated utterance.
            var candidates=choices[trigger];
            return candidates[(int)((uint)original.NetId%(uint)candidates.Count)];
        }

        internal AudioClip Read(Entry e, int maxDurationSec = 0){
            int frames = e.frames;
            bool trimmed = false;
            if (maxDurationSec > 0 && frames > e.rate * maxDurationSec)
            {
                frames = e.rate * maxDurationSec;
                trimmed = true;
            }
            int samples=checked(frames*e.channels);
            var data=new byte[checked(samples*2)];
            pcm.Position=e.offset;
            for(int i=0;i<data.Length;){
                int count=pcm.Read(data,i,data.Length-i);
                if(count<=0)throw new EndOfStreamException("Incomplete female voice sample");
                i+=count;
            }
            if (trimmed)
            {
                int fadeFrames = Math.Min(frames / 4, Math.Max(1, e.rate / 8));
                int startFrame = frames - fadeFrames;
                for (int f = 0; f < fadeFrames; f++)
                {
                    float gain = 1f - (float)(f + 1) / fadeFrames;
                    int baseIdx = (startFrame + f) * e.channels;
                    for (int c = 0; c < e.channels; c++)
                    {
                        int byteIdx = (baseIdx + c) * 2;
                        short s = (short)(data[byteIdx] | (data[byteIdx + 1] << 8));
                        short faded = (short)Mathf.RoundToInt(s * gain);
                        data[byteIdx] = (byte)(faded & 0xFF);
                        data[byteIdx + 1] = (byte)((faded >> 8) & 0xFF);
                    }
                }
            }
            return CharacterAudio.CreatePcm("PMC female "+e.name,data,e.channels,e.rate);
        }
        public void Dispose(){pcm.Dispose();}
    }
}
