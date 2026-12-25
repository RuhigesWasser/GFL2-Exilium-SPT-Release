using System;
using System.Collections.Generic;
using HarmonyLib;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class AppearancePack
    {
        private FirstPersonHandShape handShape;
        internal Binding BindOriginalHands(Dictionary<string,Transform> host,Player actor)
        {
            if(!actor || !UsesNativeMaterials || isEnemyPack || originalRig==null)return null;
            EnsureMaterialsReady();
            if(handShape==null)handShape=new FirstPersonHandShape(originalRig,rig,parts,Materials);
            var pose=new FirstPersonHandPose(handShape,host,actor);
            return new Binding{Mesh=handShape.Mesh,Materials=handShape.Materials,Bones=pose.Palette,Hand=pose};
        }
    }

    public sealed partial class DestroyerAppearance
    {
        private bool observedHandGestures;
        private Binding BindAppearanceSlot(PlayerBody body,AppearancePack pack,Dictionary<string,Transform> lookup,
            int slot,OriginalRig rig,bool local,string where)
        {
            if(slot!=3 || !local || where=="character screen" || !pack.UsesNativeMaterials || pack.IsEnemyPack)
                return pack.Bind(slot,lookup,rig);
            bool retry=false;
            if(!bodyPlayers.TryGetValue(body.GetInstanceID(),out var actor)||!actor)actor=body.GetComponentInParent<Player>();
            if(!actor)retry=true;
            else
            {
                if(!observedHandGestures && ambientPatch!=null)
                {
                    try
                    {
                        ambientPatch.Patch(AccessTools.Method(typeof(Player),"ShowGesture",new[]{typeof(EInteraction)}),
                            postfix:new HarmonyMethod(typeof(DestroyerAppearance),nameof(ObserveHandGesture)));
                        observedHandGestures=true;
                    }
                    catch(Exception e){WarnOnce("hand-gesture-hook","[Hands] gesture observer unavailable: "+e.Message);}
                }
                try
                {
                    var result=pack.BindOriginalHands(lookup,actor);
                    if(result!=null)
                    {
                        Logger.LogInfo("[Hands] bound original hand rig: "+result.Mesh.vertexCount+" vertices, "+result.Materials.Length+" surfaces");
                        return result;
                    }
                }
                catch(Exception error)
                {
                    retry=error is ArgumentException;
                    WarnOnce("hands-bind:"+error.Message,"[Hands] could not bind original hand rig: "+error);
                }
            }
            var safe=pack.Bind(slot,lookup,rig);
            // Do not pin the compatible mesh if only the host animation tree
            // was still being built. Re-evaluate on the normal wardrobe audit.
            if(retry && safe!=null)safe.RetryHandsAt=Time.unscaledTime+.5f;
            return safe;
        }
        private static void ObserveHandGesture(Player __instance,EInteraction __0)
        {
            var plugin=Instance;
            if(!plugin || !plugin.isActiveAndEnabled || !__instance)return;
            foreach(var c in plugin.changed.Values)
                if(c.Slot==3 && c.Owner==__instance.PlayerBody)c.Binding?.Hand?.BeginGesture(__instance,__0);
        }
        private void PoseFirstPersonHands(bool syncPose=false)
        {
            foreach(var c in changed.Values)
            {
                if(c.Slot!=3 || c.Binding?.Hand==null || !c.Renderer || !c.Owner ||
                   c.Owner.PointOfView==null || c.Owner.PointOfView.Value!=EPointOfView.FirstPerson)continue;
                try { c.Binding.Hand.Apply(syncPose); c.Binding.Hand.PoseSleeves(c.Renderer); }
                catch(Exception e){ WarnOnce("rig-hand:"+e.GetType().Name,"[Hands] retarget skipped: "+e); }
            }
        }
    }
}
