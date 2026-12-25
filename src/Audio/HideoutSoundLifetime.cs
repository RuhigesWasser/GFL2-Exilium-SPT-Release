using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using EFT.Hideout;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ElmoAudio
{
    internal sealed partial class AudioLinks
    {
        // Native HideoutAudioBackground enables before any facility has
        // registered its weights. Its own Play()/OnEnable()/volume updates
        // recompute the blend when the data is ready. No mixer output,
        // mute flag, area progress or seasonal switch is owned here.
        private void InstallHideoutAudioGuard()
        {
            try{
                var update=AccessTools.DeclaredMethod(typeof(HideoutAudioBackground),"UpdateSounds",Type.EmptyTypes);
                if(update==null||update.ReturnType!=typeof(void))
                    throw new MissingMethodException("HideoutAudioBackground.UpdateSounds");
                hooks.Patch(update,
                    prefix:new HarmonyMethod(typeof(AudioLinks),nameof(CanMixBackground)));
            }
            catch(Exception ex){plugin.Warn("Native background guard unavailable: "+ex.Message);}
        }

        private static bool CanMixBackground(HideoutAudioBackground __instance)
        {
            if(!__instance)return false;
            float max=__instance._maxTotalValue;
            float cur=__instance._currentTotalValue;
            float vol=__instance._masterVolume;
            return max>0 && !float.IsInfinity(max) &&
                !float.IsNaN(cur) && !float.IsInfinity(cur) &&
                !float.IsNaN(vol) && !float.IsInfinity(vol);
        }
    }
}
