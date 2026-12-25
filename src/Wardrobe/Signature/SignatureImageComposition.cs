using System;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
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
               !manager.Camera.isActiveAndEnabled || !manager.RenderTarget ||
               !manager.RenderTarget.IsCreated())return false;
            float weight=ReadBlend!=null ? ReadBlend(a) : a.IsAiming ? 1f : 0f;
            return weight>.12f && SignatureVisual.RefitShader("HeldViewImage");
        }
    }
}
