using Comfort.Common;
using EFT;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Tarkov.CharacterRendering
{
    public struct EnvironmentSample {public float Hour,Cloud,Interior;}

    public interface IEnvironmentInput {EnvironmentSample Read();}

    public sealed class EftEnvironmentReader : IEnvironmentInput
    {
        private TOD_Sky sky;
        private float nextScan,lastCloud=.5f;
        public EnvironmentSample Read(){
            var world=Singleton<GameWorld>.Instantiated?Singleton<GameWorld>.Instance:null;
            var player=world!=null?world.MainPlayer:null;
            if((world==null||world.GameDateTime==null)&&sky==null&&Time.unscaledTime>=nextScan){sky=Object.FindObjectOfType<TOD_Sky>();nextScan=Time.unscaledTime+1f;}
            float hour=world!=null&&world.GameDateTime!=null?(float)world.GameDateTime.Calculate().TimeOfDay.TotalHours:
                sky!=null&&sky.Cycle!=null?sky.Cycle.Hour:player!=null?player.CurrentHour:12f;
            var weather=EFT.Weather.WeatherController.Instance;
            var curve=weather!=null?weather.WeatherCurve:null;
            if(curve!=null){
                // EFT WeatherController feeds this normalized density to its cloud remap.
                float raw=curve.Cloudiness;
                if(!float.IsNaN(raw)&&!float.IsInfinity(raw))lastCloud=Mathf.Clamp01((raw+1f)*.5f);
            }
            return new EnvironmentSample{Hour=hour,Cloud=lastCloud,
                Interior=player!=null&&player.Environment==EnvironmentType.Indoor?1f:0f};
        }
    }
}
