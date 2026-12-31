using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        private SignatureBook.Doll signatureDoll;
        private SignatureBook.Look signatureLook, signatureSaved;
        private SignatureBook.Socket[] signatureSlots;
        private SignatureBook.Socket signatureSlot;
        private SignatureViewer signatureViewer;
        private RectTransform signatureControls;
        private int signaturePage;
        private bool signaturePreviewReady;
        private Action pendingSignatureOpen;
        private int signatureOpenFrame;
        private bool? pendingSignatureReset;
        private bool? pendingSignatureInspection;
        private const int FinishesPerPage = 7;
        private bool SignatureDirty => screenState == RefitScreen.L2_Signature &&
            (IsCommanderSignature ? !commanderPlan.Same(commanderSaved) :
             signatureLook != null && !signatureLook.Same(signatureSaved));

        private void OpenSignature(string slotKey, WardrobeChoice choice)
        {
            if (choice?.Character == null) return;
            if (choice.Character.selfOnly || slotKey == SelfKey || slotKey == "self.scav") return;
            signatureOpenFrame = Time.frameCount;
            pendingSignatureOpen = () => EnterSignatureStudio(slotKey, choice);
        }

        private void EnterSignatureStudio(string slotKey, WardrobeChoice choice)
        {
            ClearCommanderSession();
            commanderQuery=""; browseFilter=0; commanderPickBase=false;
            var book = plugin.Signatures;
            var doll = book?.Find(choice.Character.id);
            if (doll == null)
            {
                EnqueueSystemToast("专武外观", "尚未安装该人形的外观目录", choice.Display, "muted");
                return;
            }
            StopVoiceAudition();
            activeSlotKey = slotKey;
            loungeChoice = choice;
            signatureDoll = doll;
            signatureSlots = book.Slots(doll);
            signatureSlot = null;
            signatureSaved = book.Read(doll);
            signatureLook = signatureSaved.Copy();
            screenState = RefitScreen.L2_Signature;
            PlayUiSfx(ElmoSfx.PickerTick, .72f);
            try { plugin.PreviewWardrobeChoice(choice.Id); }
            catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Refit portrait: " + e.Message); }
            FocusSelectedFinish();
            RenderCurrentScreen(false, true, 18f, 0f);
        }

        private bool SaveSignature()
        {
            if (IsCommanderSignature) return SaveCommanderSignature();
            if (!signaturePreviewReady)
            {
                EnqueueSystemToast("专武外观", "无法保存未加载的模型", "请检查外观资源", "muted");
                return false;
            }
            try
            {
                plugin.Signatures.Save(signatureDoll, signatureLook);
                signatureSaved = signatureLook.Copy();
                PlayEftSound(EFT.UI.EUISoundType.TacticalClothingApply);
                EnqueueSystemToast("专武外观", ExiliumLanguage.Choice("已应用到","Applied to ") + ExiliumLanguage.Display(signatureDoll.name), ExiliumLanguage.Active ? CommanderTitle(plugin.Signatures.Skin(signatureLook.skin)) : plugin.Signatures.Skin(signatureLook.skin).name, "ok");
                RefreshTopGantryState();
                return true;
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Signature appearance save: " + e.Message);
                EnqueueSystemToast("专武外观", "保存失败，已保留当前预览", "请检查外观资源和配置目录", "muted");
                return false;
            }
        }

        private void ReleaseSignatureViews()
        {
            pendingSignatureOpen = null;
            pendingSignatureReset = null;
            pendingSignatureInspection = null;
            signaturePreviewReady = false;
            studioWires.Clear();
            signatureViewer?.Dispose();
            signatureViewer = null;
        }

        private void TickSignatureViews()
        {
            if (pendingSignatureOpen == null || Time.frameCount == signatureOpenFrame) return;
            var open = pendingSignatureOpen;
            pendingSignatureOpen = null;
            if (screenState != RefitScreen.L1_Friendly) return;
            try { open(); }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Signature studio: " + e);
                if (screenState == RefitScreen.L2_Signature) ReturnToFriendlyL1();
                EnqueueSystemToast("专武外观", "外观加载失败，请重新选择", "", "muted");
            }
        }

        private void RefreshSignaturePreview(bool reset)
        {
            // Keep only the latest look. Changing the weapon also resets the camera
            // if another attachment is selected before the next draw.
            signaturePreviewReady = false;
            pendingSignatureInspection = null;
            pendingSignatureReset = reset || pendingSignatureReset == true;
        }

        private void QueueSignatureMotion(SignatureViewer viewer, bool inspect)
        {
            if (viewer == signatureViewer && signaturePreviewReady) pendingSignatureInspection = inspect;
        }

        // Called by the studio's own SignatureSpin.LateUpdate, outside button callbacks.
        private void LateTickSignatureViews()
        {
            var viewer = signatureViewer;
            if (screenState != RefitScreen.L2_Signature || viewer == null) return;
            bool changed = pendingSignatureReset.HasValue;
            try
            {
                if (changed)
                {
                    bool reset = pendingSignatureReset.Value;
                    pendingSignatureReset = null;
                    bool ready = viewer.RenderLook(plugin.Signatures, signatureLook, reset);
                    if (signatureViewer != viewer || pendingSignatureReset.HasValue) return;
                    signaturePreviewReady = ready;
                }
                else viewer.Tick();
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Signature viewer: " + e);
                if (signatureViewer != viewer || pendingSignatureReset.HasValue) return;
                signaturePreviewReady = false;
                changed = true;
            }
            if (changed)
            {
                if (!signaturePreviewReady) viewer.Clear();
                if (IsCommanderSignature) MarkCommanderPreview(signaturePreviewReady);
                else if (signaturePreviewReady) plugin.PreviewSignature(signatureDoll.id, signatureLook.Copy());
                else plugin.PreviewSignature(null, null);
                DrawSignatureControls();
                RefreshTopGantryState();
            }
            else if (signatureViewer == viewer)
            {
                TickStudioWires();
                if (!pendingSignatureInspection.HasValue) return;
                bool inspect = pendingSignatureInspection.Value;
                pendingSignatureInspection = null;
                try
                {
                    if (!plugin.PlaySignatureMotion(signatureDoll.id, inspect) && inspect)
                        EnqueueSystemToast("人形检视", "该人形暂无可用的检视动作", "", "muted");
                }
                catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Signature motion: " + e); }
            }
        }

        private SignatureBook.Finish[] SignatureOptions()
        {
            var book = plugin.Signatures;
            var options = IsCommanderSignature ? book.Options(commanderType, signatureSlot) : book.Options(signatureDoll, signatureSlot);
            if (signatureSlot==null && browseFilter==1) options=options.Where(p=>p.weaponId>0);
            if (signatureSlot==null && browseFilter==2) options=options.Where(p=>p.weaponId<=0);
            if (!string.IsNullOrWhiteSpace(commanderQuery))
            {
                var query = commanderQuery.Trim();
                options = options.Where(p => p.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || CommanderTitle(p).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (signatureSlot != null)
            {
                var model = book.Skin(signatureLook.skin).model;
                options = options.Where(p => SignatureVisual.Supports(model, signatureSlot.slot, p.model));
            }
            return options.ToArray();
        }

        private void FocusSelectedFinish()
        {
            int id = SelectedSignatureFinish;
            int pos = Array.FindIndex(SignatureOptions(), item => item.id == id);
            signaturePage = Math.Max(0, pos) / FinishesPerPage;
        }

        private void ChooseSignatureFinish(int id)
        {
            var book = plugin.Signatures;
            var slot = signatureSlot?.slot ?? 0;
            if (IsCommanderSignature)
            {
                if (slot == 0)
                {
                    var skin = book.Skin(id);
                    if (skin?.type != commanderType || (commanderPickBase && skin.weaponId <= 0) || !book.Installed(skin)) return;
                    if (skin.weaponId > 0) CommanderEntry.baseSkin = id;
                }
                else if (id != 0 && !book.AllowsPart(commanderType, slot, id)) return;
            }
            if (slot>0 && id>0 && (!book.AllowsPart(book.Skin(signatureLook.skin).type,slot,id) ||
                !SignatureVisual.Supports(book.Skin(signatureLook.skin).model,slot,book.Part(id).model))) return;
            if (!IsCommanderSignature && slot==0 && (book.Skin(id)?.type!=signatureDoll.type || !book.Installed(book.Skin(id))))return;
            if (signatureLook.At(slot) == id)
            {
                if (!signaturePreviewReady) RefreshSignaturePreview(true);
                DrawSignatureControls(); RefreshTopGantryState();
                return;
            }
            signatureLook.Select(slot, id);
            if (slot == 0)
            {
                // A finish can omit a socket. Only reset the incompatible overrides.
                var model = book.Skin(id).model;
                bool cleared = false;
                foreach (var s in signatureSlots)
                {
                    int value = signatureLook.At(s.slot);
                    if (value != 0 && !SignatureVisual.Supports(model, s.slot, value < 0 ? null : book.Part(value)?.model))
                    {
                        signatureLook.Select(s.slot, 0);
                        cleared = true;
                    }
                }
                if (cleared) EnqueueSystemToast("专武外观", "不兼容的配件已恢复为随皮肤显示", "", "muted");
            }
            PlayUiSfx(ElmoSfx.PickerTick, .65f);
            RefreshSignaturePreview(slot == 0);
        }

        private int SelectedSignatureFinish => signatureLook.At(signatureSlot?.slot ?? 0);
    }
}
