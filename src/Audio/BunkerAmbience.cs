using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.Hideout;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Gfl2.ElmoAudio
{
    // The vanilla bunker, drydock and lounge share a Unity scene and the Hideout
    // mixer. Only the original bunker emitters should be quiet outside the bunker.
    internal sealed class BunkerAmbience
    {

        readonly AudioPlugin plugin;
        struct SavedSource { internal AudioSource Source; internal bool WasMuted; }
        readonly Dictionary<IntPtr,SavedSource> saved=new Dictionary<IntPtr,SavedSource>(320);
        readonly List<IntPtr> retired=new List<IntPtr>();
        Behaviour owner;
        HideoutAudioBackground bed;
        FieldInfo hideoutField;
        int zone;
        float retry,verify;
        bool warned;
        internal BunkerAmbience(AudioPlugin plugin){this.plugin=plugin;}

        internal void Bind(Type controller)
        {
            hideoutField=AccessTools.Field(controller,"_hideoutController");
        }

        // Level 161 identities. Never select by mixer name alone. In particular,
        // "Spatial cue", the station, player audio and the UI share this scene.
        internal static bool StockRoot(string root)
        {
            switch(root){
                case "AmbianceController":case "--_HalloweenIllumination":
                case "00_vents":case "01_security":case "02_water_closet":case "03_stash":
                case "04_generator":case "05_heating":case "06_water_collector":case "07_med_station":
                case "08_kitchen":case "09_rest_space":case "10_workbench":case "11_intelligence_center":
                case "12_shooting_range":case "13_library":case "14_scav_case":case "15_illumination":
                case "16_place_of_fame":case "17_air_filtering_unit":case "18_solar_power":case "19_booze_generator":
                case "20_bitcoin_farm":case "21_christmas_illumination":case "22_emergency_wall":case "23_gym":
                case "24_weapon_stand":case "25_weapon_stand_secondary":case "26_equipment_presets_stand":
                case "27_Cultist_Room":return true;
                default:return false;
            }
        }
        internal static bool StockEmitter(string root,string node,string parent,string clip)
        {
            if(!StockRoot(root))return false;
            if(root=="AmbianceController")return node=="InhabitedAudio"||node=="HollowAudio";
            if(root=="--_HalloweenIllumination")return node=="HalloweenInhabitedAudio";
            if(node=="AudioAmbiance"||parent=="AudioAmbiance"||clip=="amb_point_gaslamp")return true;
            switch(root){
                case "01_security":return node=="WindSound";
                case "04_generator":return node=="SwitchboardAudio"||node=="SwitchboardAudio1"||node=="SwitchboardAudio2";
                case "05_heating":return node=="StoveAudio";
                case "07_med_station":return node=="MedicalFridgeAudio";
                case "08_kitchen":return node=="FridgeAudio"||node=="PotAudio";
                case "09_rest_space":return node=="PSAudio"||node=="BoomboxAudio"||
                    (node=="Audio Source"&&parent=="TV_LCD_only_TV");
                case "11_intelligence_center":return node=="RadioAudio"||node=="ComputerAudio"||node=="HardDriveAudio";
                case "23_gym":return node=="BoomboxAudio";
                case "27_Cultist_Room":return node=="CircleLoop"||node=="CirclePhrases";
                default:return false;
            }
        }

        void Hold(AudioSource source)
        {
            if(!source||saved.ContainsKey(source.Pointer))return;
            bool wasMuted=source.mute;
            saved.Add(source.Pointer,new SavedSource{Source=source,WasMuted=wasMuted});
            if(!wasMuted)source.mute=true;
        }
        void ReadBed()
        {
            if(!bed)return;
            Hold(bed._hollowAudioSource);
            var layers=bed._inhabitedAudioSources;
            if(layers!=null){
                for(int i=0;i<layers.Count;i++)Hold(layers[i]);
            }
        }
        void Scan(Scene scene)
        {
            if(!scene.IsValid()||!scene.isLoaded)return;
            var roots=scene.GetRootGameObjects();
            if(roots==null)return;
            for(int i=0;i<roots.Length;i++){
                var go=roots[i];
                if(!go)continue;
                string root=go.name;
                if(!StockRoot(root))continue;
                var scratch=go.GetComponentsInChildren<AudioSource>(true);
                if(scratch==null)continue;
                for(int j=0;j<scratch.Length;j++){
                    var s=scratch[j];
                    if(!s)continue;
                    var group=s.outputAudioMixerGroup;
                    if(group&&group.name!="Hideout")continue;
                    var parent=s.transform.parent;
                    var clip=s.clip;
                    if(StockEmitter(root,s.name,parent?parent.name:null,clip?clip.name:null))Hold(s);
                }
            }
        }
        void Capture()
        {
            var ctrl=ElmoAudioCast.As<HideoutController>(hideoutField?.GetValue(owner));
            var manager=ctrl?ctrl._ambianceController:null;
            bed=manager?manager._audioBackground:null;
            if(!bed)bed=Object.FindAnyObjectByType<HideoutAudioBackground>();
            ReadBed();
            if(ctrl)Scan(ctrl.gameObject.scene);
            if(bed&&(!ctrl||bed.gameObject.scene!=ctrl.gameObject.scene))Scan(bed.gameObject.scene);
            if(!ctrl&&!bed)Scan(owner.gameObject.scene);
        }

        internal void Update(Behaviour controller,int currentZone)
        {
            if(!controller||!controller.isActiveAndEnabled||(currentZone!=1&&currentZone!=2)){
                if(zone!=0)Release();
                return;
            }
            if(owner!=controller)Release();
            float now=Time.unscaledTime;
            bool entering=zone==0;
            bool changed=zone!=currentZone;
            owner=controller;zone=currentZone;
            try{
                if(changed||now>=retry){
                    int count=saved.Count;
                    Capture();
                    // An additional check after the scene has settled. Unchanged
                    // zones do not repeatedly traverse the scene.
                    retry=saved.Count==0?now+1f:changed?now+1.25f:float.PositiveInfinity;
                    if(entering||count!=saved.Count)
                        plugin.LoggerNote("Bunker ambience held: "+saved.Count+" sources, zone "+zone);
                }
                if(changed||now>=verify){
                    verify=now+.25f;
                    ReadBed();
                    foreach(var kv in saved){
                        var s=kv.Value.Source;
                        if(!s)retired.Add(kv.Key);
                        else if(!s.mute)s.mute=true;
                    }
                    if(retired.Count!=0){
                        foreach(var s in retired)saved.Remove(s);
                        retired.Clear();retry=now;
                    }
                }
            }catch(Exception ex){
                retry=now+2f;
                if(!warned){warned=true;plugin.Warn("Bunker ambience: "+ex.Message);}
            }
        }

        internal void Release()
        {
            foreach(var kv in saved){
                var s=kv.Value.Source;
                if(s&&s.mute!=kv.Value.WasMuted)s.mute=kv.Value.WasMuted;
            }
            saved.Clear();retired.Clear();
            owner=null;bed=null;zone=0;retry=verify=0;warned=false;
        }
    }
}
