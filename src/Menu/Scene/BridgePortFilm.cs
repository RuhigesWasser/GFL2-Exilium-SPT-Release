using System;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal sealed partial class SchemeADeckHud
    {
        // Static receivers are independent of the seven rigid projection
        // modules. No selection offsets, steering history or projector beam.
        private readonly EmissionPlate[] _portFilms=new EmissionPlate[3];
        private float _portClock;
        private void BindPortPlate(int i,Button key,Image plate,Image halo,Image icon,TextMeshProUGUI text){
            var sensor=key.gameObject.AddComponent<OpticalButton>();
            sensor.Film=new BridgeDiffraction(i==2,true);
            sensor.Sheet=new BridgeSheet();
            bool back=i==2;
            var edge=Art(key.transform,back?"port_key_edge":"port_edge",0,0,back?104:484,back?80:108);
            sensor.WarmEdge=edge;
            sensor.Init(key,halo,null,null);
            var layer=new EmissionPlate{Sensor=sensor};
            layer.Add(plate,i==2?5:0);
            layer.Add(halo,6);
            layer.Add(edge,2);
            layer.Add(icon,1);
            layer.Add(text,3);
            _portFilms[i]=layer;
        }
        private void UpdatePortFilm(float delta){
            if(!_stage)return;
            var shader=_stage.EmissionShader;
            if(!shader||!shader.isSupported)return;
            _portClock=Mathf.Repeat(_portClock+delta,1232);
            var canvas=_projectionCanvas;
            var cam=canvas&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
            for(int i=0;i<_portFilms.Length;i++){
                var p=_portFilms[i];
                if(p!=null)PumpPlate(p,shader,cam,_portClock,i==2?6:i,true);
            }
        }
        private static bool _portFallbackLogged;
        private static void PortCue(string control,bool back){
            // Use the very same voice pool, retrigger limit, mixer and mute
            // setting as AudioLinks.Attach. No dependency added to the DLL.
            // A future owner with a direct binding takes priority.
            try{
                if(IL2CPPChainloader.Instance.Plugins.TryGetValue("com.gfl2.elmoaudio",out var mod)&&mod.Instance!=null){
                    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
                    var links=mod.Instance.GetType().GetField("Links",flags)?.GetValue(mod.Instance);
                    if(links!=null){
                        var type=links.GetType();
                        var route=type.GetMethod("ButtonSound",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public,
                                null,new[]{typeof(string)},null);
                        if(route?.Invoke(null,new object[]{control}) is int wired && wired>0)return;
                        var sound=type.GetMethod("Sound",flags,null,new[]{typeof(int)},null);
                        if(sound!=null){
                            string sibling=back?"SubChip_Handbook":"Blade_03_Hideout";
                            int id=route?.Invoke(null,new object[]{sibling}) is int known && known>0?known:back?1020103:1020282;
                            sound.Invoke(links,new object[]{id});
                            return;
                        }
                    }
                }
                if(Singleton<GUISounds>.Instantiated)Singleton<GUISounds>.Instance.PlayUISound(EUISoundType.ButtonClick);
            }catch(Exception e){
                if(!_portFallbackLogged)Plugin.Log?.LogWarning("[Port] Interface sound unavailable: "+e.GetBaseException().Message);
                _portFallbackLogged=true;
            }
        }
    }
}
