using System;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        private bool displayImageRegistered;

        // Some post-processing paths draw the native lens via an explicit
        // command even if the normal Renderer is disabled. This is separate
        // from production of the native scene texture. Leave all the native
        // post-processing steps in place, including mode-specific effects.
        private void EnsureDisplayImagePass()
        {
            if(displayImageRegistered || ambientPatch==null)return;
            displayImageRegistered=true;
            try
            {
                var transform=AccessTools.Method(typeof(EFT.CameraControl.OpticRetrice),"UpdateTransform",
                    new[]{typeof(EFT.CameraControl.OpticSight)});
                if(transform!=null)
                    ambientPatch.Patch(transform,prefix:new HarmonyMethod(typeof(DestroyerAppearance),nameof(ValidateReticle)));
            }
            catch(Exception error)
            {
                WarnOnce("refit-reticle","Reticle guard unavailable: "+error.Message);
            }
            try
            {
                var type=AccessTools.TypeByName("SSAAPropagator");
                if(type==null || AccessTools.Field(type,"_opticLensRenderer")?.FieldType!=typeof(Renderer) ||
                    AccessTools.Field(type,"_collimatorRenderer")?.FieldType!=typeof(Renderer))return;
                var pre=new HarmonyMethod(typeof(DestroyerAppearance),nameof(EnterDisplayImage));
                var end=new HarmonyMethod(typeof(DestroyerAppearance),nameof(LeaveDisplayImage));
                foreach(var method in AccessTools.GetDeclaredMethods(type))
                {
                    if(method.IsStatic || (method.Name!="OnRenderImage" && method.Name!="FillCommandBuffer"))continue;
                    ambientPatch.Patch(method,prefix:pre,finalizer:end);
                }
            }
            catch(Exception error)
            {
                WarnOnce("refit-image-composition","Native post effects still active: "+error.Message);
            }
        }

        // A secondary mode may still report CanUpdate from the magnified mode.
        // Do not feed its empty reticle to the native transform code or swap in
        // a reticle from a different scope.
        private static bool ValidateReticle(EFT.CameraControl.OpticRetrice __instance,
            EFT.CameraControl.OpticSight __0)
        {
            return __instance && __instance.Renderer && __0 && __0.ScopeData && __0.ScopeData.Reticle;
        }

        private struct ImagePresentation
        {
            internal Renderer optic,overlay;
        }

        private static void EnterDisplayImage(ref Renderer ____opticLensRenderer,ref Renderer ____collimatorRenderer,
                                               out ImagePresentation __state)
        {
            __state=default;
            var plugin=Instance;
            if(!plugin || !plugin.isActiveAndEnabled || !____opticLensRenderer ||
               plugin.commanderView==null || !plugin.commanderView.ReplacesImage(____opticLensRenderer))return;
            __state.optic=____opticLensRenderer;
            __state.overlay=____collimatorRenderer;
            ____opticLensRenderer=null;
            ____collimatorRenderer=null;
        }

        // A finalizer also runs on a failed pass. Do not overwrite a new native
        // selection made during the callback or revive a destroyed renderer.
        private static void LeaveDisplayImage(ref Renderer ____opticLensRenderer,ref Renderer ____collimatorRenderer,
                                               ImagePresentation __state)
        {
            if(ReferenceEquals(__state.optic,null) || !ReferenceEquals(____opticLensRenderer,null))return;
            if(__state.optic) ____opticLensRenderer=__state.optic;
            if(ReferenceEquals(____collimatorRenderer,null) && __state.overlay) ____collimatorRenderer=__state.overlay;
        }
    }

    internal sealed partial class CommanderView
    {
        private Renderer deliveredLayer;
        private int deliveredFrame=-1;
        internal bool ReplacesImage(Renderer r)
        {
            if (!FirstPerson || Parked || !Root || !Root.activeInHierarchy || !fitted ||
                !HasOriginalWindow || !Current())return false;
            if (deliveredFrame==Time.frameCount)
                return deliveredLayer==r && currentImage && currentImage.IsCreated();

            // PostProcessLayer records FillCommandBuffer before the main
            // onPreCull handler. Do not use a previous draw or an enabled
            // background camera. Resolve the current animation state again.
            var a=player.ProceduralWeaponAnimation;
            var view=SelectedView(a);
            if (view==null || !view.Bone || !view.Bone.IsChildOf(tree) ||
                !view.BoneRelatesToOptics || !view.ScopePrefabCache ||
                !string.IsNullOrEmpty(view.Mod?.CustomAimPlane)) return false;
            var cache=view.ScopePrefabCache;
            int index=cache.CurrentModeId;
            var modes=cache._scopeModeInfos;
            if (modes==null || (uint)index>=(uint)modes.Length || modes[index]==null ||
                modes[index].IgnoreOpticsForCameraPlane) return false;
            var active=modes[index].OpticSight;
            if (!active || active.LensRenderer!=r || !active.isActiveAndEnabled ||
                !EFT.CameraControl.CameraManager.Exist) return false;
            var manager=EFT.CameraControl.CameraManager.Instance.OpticCameraManager;
            if(manager==null || manager.CurrentOpticSight!=active || !manager.Camera ||
               !manager.Camera.isActiveAndEnabled || !manager._renderTexture ||
               !manager._renderTexture.IsCreated())return false;
            float weight=ReadBlend!=null ? ReadBlend(a) : a.IsAiming ? 1f : 0f;
            return weight>.12f && SignatureVisual.RefitShader("HeldViewImage");
        }
    }
}
