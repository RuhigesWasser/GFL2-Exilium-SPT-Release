using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ElmoAudio
{
    internal sealed partial class AudioLinks
    {
        // Never patch AudioSource globally. Only these three wardrobe
        // producers create private direct voices and apply a static slider.
        const string DirectSpeech="PlayLocalDirectVoiceClip";
        const string DeathSpeech="PlayPersistentLocalDeathClip";
        const string SquadRadio="PlaySquadRadioEarpieceAssist";

        void InstallOutputs()
        {
            var voice=Find("Gfl2.Destroyer.CharacterAudio");
            bool direct=RouteVoice(voice,DirectSpeech);
            bool death=RouteVoice(voice,DeathSpeech);
            bool radio=RouteVoice(voice,SquadRadio);
            var face=Find("Gfl2.MainMenu.BridgeSceneStage+FaceMedia");
            var ctor=face?.GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
                .FirstOrDefault(c=>c.GetParameters().Length==3&&c.GetParameters()[0].ParameterType==typeof(Transform));
            bool contact=face!=null&&Hook(ctor,null,nameof(BridgeContact));
            plugin.LoggerNote("EFT volume: player="+direct+" death="+death+" earpiece="+radio+" contact="+contact);
        }
        bool RouteVoice(Type type,string name)
        {
            if(type==null)return false;
            try{
                var method=AccessTools.DeclaredMethod(type,name);
                if(method==null||method.IsStatic||method.ReturnType!=typeof(void))throw new MissingMethodException(name);
                hooks.Patch(method,transpiler:new HarmonyMethod(typeof(AudioLinks),nameof(UseVoiceBus)));
                return true;
            }catch(Exception ex){plugin.Warn("Voice output "+name+": "+ex.GetBaseException().Message);return false;}
        }
        static IEnumerable<CodeInstruction> UseVoiceBus(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            var name=__originalMethod.Name;
            if(name!=DirectSpeech&&name!=DeathSpeech&&name!=SquadRadio)throw new InvalidOperationException(name);
            var list=new List<CodeInstruction>(instructions);
            var slider=AccessTools.DeclaredMethod(__originalMethod.DeclaringType,"GetOverallVolumeScale",Type.EmptyTypes);
            var play=AccessTools.Method(typeof(AudioSource),nameof(AudioSource.Play),Type.EmptyTypes);
            if(slider==null||slider.IsStatic||slider.ReturnType!=typeof(float)||play==null||
                list.Count(i=>i.Calls(slider))!=1||list.Count(i=>i.Calls(play))!=1)
                throw new InvalidOperationException("Unexpected volume/play instructions in "+name);
            // Replace both calls as a unit. Preserve the original .85 level,
            // radio distance function, slot management and all timing.
            var gain=AccessTools.Method(typeof(AudioLinks),nameof(VoiceBaseGain));
            var start=AccessTools.Method(typeof(AudioLinks),name==SquadRadio?nameof(PlayEarpiece):nameof(PlayPlayer));
            foreach(var op in list){
                if(op.Calls(slider)){op.opcode=OpCodes.Call;op.operand=gain;}
                else if(op.Calls(play)){op.opcode=OpCodes.Call;op.operand=start;}
            }
            return list;
        }
        static float VoiceBaseGain(object owner)=>self==null?0f:1f;
        static void EnableVoiceProcessing(AudioSource source)
        {
            // Clear the original direct-play bypass flags only on our own
            // four voice channels. Retain the authored 2D and reverb policy.
            if(source.outputAudioMixerGroup)return;
            if(source.bypassEffects)source.bypassEffects=false;
            if(source.bypassListenerEffects)source.bypassListenerEffects=false;
            if(source.ignoreListenerVolume)source.ignoreListenerVolume=false;
        }
        static void PlayPlayer(AudioSource s)=>PlayBound(s,OutputBus.PlayerSpeech);
        static void PlayEarpiece(AudioSource s)=>PlayBound(s,OutputBus.Earpiece);
        static void PlayBound(AudioSource s,OutputBus bus)
        {
            var x=self;if(x==null||!s)return;
            EnableVoiceProcessing(s);
            x.plugin.Outputs.Attach(s,bus);
            s.Play();
        }
        static void BridgeContact(AudioSource[] ____voices)
        {
            var x=self;if(x==null||____voices==null)return;
            foreach(var src in ____voices)x.plugin.Outputs.Attach(src,OutputBus.UI);
        }
    }
}
