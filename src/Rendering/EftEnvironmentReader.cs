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
            else if(EFT.CameraControl.CameraManager.Exist){
                var rsMgr=EFT.CameraControl.CameraManager.Instance?.TryCast<EFT.CameraControl.CameraManagerRs>();
                var feats=rsMgr?._renderStack?._features?._features;
                if(feats!=null){
                    for(int i=0;i<feats.Count;i++){
                        var skyFeat=feats[i]?.TryCast<RenderStackStructure.PbrSkyStructure.ISky>();
                        if(skyFeat!=null){
                            float c=skyFeat.Cloudiness;
                            if(!float.IsNaN(c)&&!float.IsInfinity(c))lastCloud=Mathf.Clamp01(c);
                            break;
                        }
                    }
                }
            }
            return new EnvironmentSample{Hour=hour,Cloud=lastCloud,
                Interior=player!=null&&player.Environment==EnvironmentType.Indoor?1f:0f};
        }
    }
}
