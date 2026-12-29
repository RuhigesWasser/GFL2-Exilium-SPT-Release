using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        internal bool HasWorldCosmeticSubject(Camera camera)
        {
            var pass=ActiveAppearance;
            if (pass?.Output==null || pass.Source!=camera) return false;
            for (int i=0;i<pass.Views.Count;++i)
                if (!pass.Views[i].FirstPerson) return true;
            return false;
        }

        internal void RegisterWorldCosmeticShadows(Camera camera, Rendering.NativeLayer layer)
        {
            var pass=ActiveAppearance;
            if (pass?.Output==null || pass.Source!=camera || QualitySettings.shadows==ShadowQuality.Disable) return;
            for (int i = 0; i < pass.Views.Count; ++i)
            {
                var view = pass.Views[i];
                if (view.FirstPerson || !view.WorldModel || !view.WorldModel.isActiveAndEnabled || !view.OwnerBody ||
                    !originals.TryGetValue(view.OwnerBody.GetInstanceID(),out var rig)) continue;
                if (!layer.ShadowMaterials(rig,out var back,out var both)) continue;
                view.WorldModel.SubmitOpaqueShadows(camera,back,both);
            }
        }

        // Host caster bias can exceed the gap between an accessory and a sleeve.
        // Merge unbiased depth into the character tile, never into the scene camera.
        // The same nearest-surface test handles overlapping world and item depth.
        internal void RecordWorldCosmeticDepth(CommandBuffer commands, Camera camera, int mask)
        {
            var pass=ActiveAppearance;
            if (pass?.Output==null || pass.Source!=camera) return;
            for (int i = 0; i < pass.Views.Count; ++i)
            {
                var view = pass.Views[i];
                if (view.FirstPerson || !view.WorldModel || !view.WorldModel.isActiveAndEnabled ||
                    (mask & (1 << view.WorldModel.gameObject.layer)) == 0) continue;
                view.WorldModel.Draw(commands, -1);
            }
        }
    }
}
