using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarkov.CharacterRendering
{
    [Serializable]
    public sealed class EnvironmentBand
    {
        public float hour;
        public float transitionHours;
        public string outside, overcast, inside, insideOvercast;
    }

    [Serializable]
    public sealed class EnvironmentSchedule
    {
        public string preview;
        public float halfLife = .55f;
        public EnvironmentBand[] bands;
    }

    public interface ICharacterRenderAnchor
    {
        Transform LightHead { get; }
        Vector3 ShadowCenter { get; }
        Vector3 Direction(Vector3 bindDirection);
    }

    public sealed class TransformRenderAnchor : ICharacterRenderAnchor
    {
        private readonly Transform root;
        private readonly Vector3 localCenter;
        public Transform LightHead { get; private set; }
        public Vector3 ShadowCenter { get { return root.TransformPoint(localCenter); } }
        public TransformRenderAnchor(Transform root, Transform head, Vector3 localCenter)
        {
            if(root==null || head==null)throw new ArgumentException("A render root and lighting anchor are required.");
            this.root=root;LightHead=head;this.localCenter=localCenter;
        }
        public Vector3 Direction(Vector3 bindDirection){return LightHead.TransformDirection(bindDirection).normalized;}
    }

    public static class TemporalResponse
    {
        // A hitch cannot consume a whole transition in a single displayed frame.
        public static float Fraction(double elapsed, float halfLife)
        {
            double seconds=Math.Min(.12,Math.Max(0,elapsed));
            return (float)(1-Math.Exp(-.6931471805599453*seconds/Math.Max(.02,halfLife)));
        }
    }

    // The profile identifiers and the complete cyclic schedule belong to the caller.
    // This class has no dependency on a model, a material layout or an EFT camera.
    public sealed class EnvironmentMixer
    {
        private sealed class Band
        {
            internal float hour,halfWindow;
            internal int clear,cloud,inside,insideCloud;
        }
        private readonly Band[] bands;
        private readonly float[] weights,target;
        private readonly float halfLife;
        private readonly int preview;
        private double time;
        private bool initialized;
        public int Count {get {return weights.Length;}}
        public float this[int index] {get {return weights[index];}}

        public EnvironmentMixer(string[] profileIds, EnvironmentSchedule schedule)
        {
            if(profileIds==null || profileIds.Length==0 || schedule==null || schedule.bands==null || schedule.bands.Length==0)
                throw new ArgumentException("A nonempty environment schedule is required.");
            var ids=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<profileIds.Length;i++)ids.Add(profileIds[i],i);
            int Index(string id,string fallback) {return ids[string.IsNullOrEmpty(id)?(string.IsNullOrEmpty(fallback)?profileIds[0]:fallback):id];}
            preview=Index(schedule.preview,profileIds[0]);halfLife=Mathf.Max(.02f,schedule.halfLife);
            weights=new float[profileIds.Length];target=new float[profileIds.Length];bands=new Band[schedule.bands.Length];
            for(int i=0;i<bands.Length;i++){
                var s=schedule.bands[i];if(s==null||s.hour<0||s.hour>=24||float.IsNaN(s.hour)||s.transitionHours<0||float.IsNaN(s.transitionHours))throw new ArgumentException("Invalid time band");
                bands[i]=new Band{hour=s.hour,halfWindow=s.transitionHours*.5f,clear=Index(s.outside,profileIds[0]),cloud=Index(s.overcast,s.outside),
                    inside=Index(s.inside,s.outside),insideCloud=Index(s.insideOvercast,string.IsNullOrEmpty(s.inside)?s.outside:s.inside)};
            }
            Array.Sort(bands,(a,b)=>a.hour.CompareTo(b.hour));
            if(bands.Length>1)for(int i=0;i<bands.Length;i++){
                int prev=(i+bands.Length-1)%bands.Length,next=(i+1)%bands.Length;
                float left=Mathf.Repeat(bands[i].hour-bands[prev].hour,24f),right=Mathf.Repeat(bands[next].hour-bands[i].hour,24f);
                if(left<=0 || right<=0)throw new ArgumentException("Time bands must have different start times");
                bands[i].halfWindow=Mathf.Min(bands[i].halfWindow,.5f*Mathf.Min(left,right));
            }
        }

        public void Update(float hour, float overcast, float interior, double now, bool isPreview=false)
        {
            Array.Clear(target,0,target.Length);
            if(isPreview)target[preview]=1;
            else{
                hour=Mathf.Repeat(hour,24f);overcast=Mathf.Clamp01(overcast);interior=Mathf.Clamp01(interior);
                int active=bands.Length-1;
                for(int i=0;i<bands.Length&&bands[i].hour<=hour;i++)active=i;
                int next=(active+1)%bands.Length,prev=(active+bands.Length-1)%bands.Length;
                float since=Mathf.Repeat(hour-bands[active].hour,24f),until=Mathf.Repeat(bands[next].hour-hour,24f);
                if(bands.Length>1 && since<bands[active].halfWindow){
                    Cross(prev,active,.5f+.5f*since/bands[active].halfWindow,overcast,interior);
                }else if(bands.Length>1 && until<bands[next].halfWindow){
                    Cross(active,next,.5f-.5f*until/bands[next].halfWindow,overcast,interior);
                }else Add(active,1,overcast,interior);
            }
            if(!initialized || now<time){
                Array.Copy(target,weights,target.Length);initialized=true;
            }else{
                float blend=TemporalResponse.Fraction(now-time,halfLife),sum=0;
                for(int i=0;i<weights.Length;i++){
                    float value=Mathf.LerpUnclamped(weights[i],target[i],blend);
                    weights[i]=Mathf.Abs(value-target[i])<.00001f?target[i]:value;sum+=weights[i];
                }
                if(sum>0)for(int i=0;i<weights.Length;i++)weights[i]/=sum;
            }
            time=now;
        }
        public void RestoreWeights(float[] source,double now)
        {
            if(source==null||source.Length!=weights.Length)throw new ArgumentException("Invalid environment snapshot");
            float total=0;
            foreach(float v in source){if(v<0||float.IsNaN(v)||float.IsInfinity(v))throw new ArgumentException("Invalid environment weight");total+=v;}
            if(total<=0)throw new ArgumentException("Empty environment weights");
            for(int i=0;i<weights.Length;i++)weights[i]=source[i]/total;
            time=now;initialized=true;
        }
        private void Cross(int from,int to,float t,float cloud,float indoor)
        {
            t=t*t*(3f-2f*t);
            Add(from,1-t,cloud,indoor);Add(to,t,cloud,indoor);
        }
        private void Add(int index,float w,float cloud,float indoor)
        {
            var b=bands[index];
            target[b.clear]+=w*(1-indoor)*(1-cloud);target[b.cloud]+=w*(1-indoor)*cloud;
            target[b.inside]+=w*indoor*(1-cloud);target[b.insideCloud]+=w*indoor*cloud;
        }
        public Color BlendColors(Color[] profileValues)
        {
            if(profileValues==null||profileValues.Length!=Count)throw new ArgumentException("One colour per environment is required.");
            Color value=Color.clear;for(int i=0;i<Count;i++)value+=profileValues[i]*weights[i];return value;
        }
    }
}
