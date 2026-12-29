namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        private static string PickerMotionLabel(bool inspect) => inspect
            ? ExiliumLanguage.Choice("人形检视", "Inspect Doll")
            : ExiliumLanguage.Choice("重播出场", "Replay Intro");

        private void PlayPickerMotion(bool inspect)
        {
            if (screenState != RefitScreen.L2_CharPicker || !IsEscortPreview) return;

            // The picker stays open while the selection changes. Read it at click time.
            var choice = loungeChoice;
            string label = PickerMotionLabel(inspect);
            if (choice?.Character == null || choice.Character.selfOnly || WardrobeCatalog.IsEnemyChoice(choice))
            {
                EnqueueSystemToast(label, ExiliumLanguage.Choice("请先选择护航人形", "Select an escort Doll first."), "", "muted");
                return;
            }

            var result = plugin.PlayEscortPreview(choice, inspect);
            if (result == PickerMotionResult.Playing)
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.65f);
                return;
            }

            string message = result == PickerMotionResult.NotReady
                ? ExiliumLanguage.Choice("人形预览尚未就绪，请稍后重试", "Preview not ready. Try again shortly.")
                : inspect
                    ? ExiliumLanguage.Choice("该人形暂无可用的检视动作", "No inspection animation available.")
                    : ExiliumLanguage.Choice("该人形暂无可用的出场动作", "No intro animation available.");
            EnqueueSystemToast(label, message, "", "muted");
        }
    }

    internal enum PickerMotionResult { NotReady, Unavailable, Playing }

    public sealed partial class DestroyerAppearance
    {
        internal PickerMotionResult PlayEscortPreview(WardrobeChoice choice, bool inspect)
        {
            // A selection can change before the next pose update binds its left-hand portrait.
            var rig = signatureRig;
            if (choice.Skin == null || choice.Variant == null || wardrobePreviewId != choice.Id ||
                wardrobe == null || catalog == null)
                return PickerMotionResult.NotReady;
            if (signatureChecked && signatureBook?.Find(choice.Character.id) == null)
                return PickerMotionResult.Unavailable;
            if (rig == null || !rig.Alive || !rig.Active || appliedSignatureRevision != signatureRevision ||
                !originals.TryGetValue(rig.PreviewBodyId, out var bound) || bound != rig ||
                !bodies.TryGetValue(rig.PreviewBodyId, out var owner) || owner == null || !owner.Portrait ||
                owner.BoundCharacterId != choice.Character.id || !wardrobe.IsEscortRefitBody(owner.Body) ||
                !bodyPacks.TryGetValue(rig.PreviewBodyId, out var pack) ||
                !catalog.TryGetLoaded(choice.Id, out var expected) || expected != pack)
                return PickerMotionResult.NotReady;
            if (!signatureReady || !rig.CanReplayEntrance)
                return PickerMotionResult.Unavailable;

            if (inspect)
                return InspectSignature() ? PickerMotionResult.Playing : PickerMotionResult.Unavailable;
            ReplaySignature();
            return PickerMotionResult.Playing;
        }
    }

    internal sealed partial class OriginalRig
    {
        internal int PreviewBodyId => ownerBodyId;
        // An active presentation can be idle-only when the entrance clip was not installed.
        internal bool CanReplayEntrance => signatureActive && signatureMotion != null;
    }
}
