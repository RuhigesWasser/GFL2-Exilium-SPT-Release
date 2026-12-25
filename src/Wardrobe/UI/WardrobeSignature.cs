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
        private Text signatureTitle, signatureHint;
        private int signaturePage;
        private bool signaturePreviewReady;
        private sealed class PendingSignatureOpen
        {
            internal bool Commander;
            internal string SlotKey;
            internal WardrobeChoice Choice;
            internal int Frame;
        }
        private PendingSignatureOpen pendingSignatureOpen;
        private const int FinishesPerPage = 7;
        private bool SignatureDirty => screenState == RefitScreen.L2_Signature &&
            (IsCommanderSignature ? !commanderPlan.Same(commanderSaved) :
             signatureLook != null && !signatureLook.Same(signatureSaved));

        private void OpenSignature(string slotKey, WardrobeChoice choice)
        {
            if (choice?.Character == null) return;
            if (choice.Character.selfOnly) { OpenCommanderSignature(); return; }
            var book = plugin.Signatures;
            var doll = book?.Find(choice.Character.id);
            if (doll == null)
            {
                EnqueueSystemToast("专武外观", "尚未安装该人形的外观目录", choice.Display, "muted");
                return;
            }
            // Defer heavy studio build + rendering out of Button.onClick (StandaloneInputModule.Process)
            // onto the next main-loop frame to avoid re-entrant UI-event stack nesting on SPT 5.0.
            pendingSignatureOpen = new PendingSignatureOpen
            {
                Commander = false,
                SlotKey = slotKey,
                Choice = choice,
                Frame = Time.frameCount
            };
        }

        private void ExecuteOpenSignature(string slotKey, WardrobeChoice choice)
        {
            if (choice?.Character == null) return;
            if (choice.Character.selfOnly) { ExecuteOpenCommanderSignature(); return; }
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

        private void FlushPendingSignatureOpen()
        {
            var req = pendingSignatureOpen;
            if (req == null || Time.frameCount <= req.Frame) return;
            pendingSignatureOpen = null;
            if (req.Commander) ExecuteOpenCommanderSignature();
            else ExecuteOpenSignature(req.SlotKey, req.Choice);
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
                EnqueueSystemToast("专武外观", ExiliumLanguage.Display("已应用到") + ExiliumLanguage.Display(signatureDoll.name), ExiliumLanguage.Finish(signatureLook.skin, plugin.Signatures.Skin(signatureLook.skin).name), "ok");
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
            studioWires.Clear();
            signatureViewer?.Dispose();
            signatureViewer = null;
        }

        private void TickSignatureViews()
        {
            if (screenState == RefitScreen.L2_Signature)
            {
                try { signatureViewer?.Tick(); TickStudioWires(); }
                catch (Exception e)
                {
                    signatureViewer?.Dispose();
                    signatureViewer = null;
                    signaturePreviewReady = false;
                    if(signatureHint)signatureHint.text = ExiliumLanguage.Display("模型预览不可用");
                    DrawSignatureControls();
                    Rendering.Plugin.Log?.LogWarning("Signature viewer: " + e);
                }
            }
        }

        private void LateTickSignatureViews()
        {
            if (screenState == RefitScreen.L2_Signature)
            {
                try { signatureViewer?.LateTick(); TickStudioWires(); }
                catch (Exception e)
                {
                    signatureViewer?.Dispose();
                    signatureViewer = null;
                    signaturePreviewReady = false;
                    if(signatureHint)signatureHint.text = ExiliumLanguage.Display("模型预览不可用");
                    DrawSignatureControls();
                    Rendering.Plugin.Log?.LogWarning("Signature viewer (late): " + e);
                }
            }
        }

        private void RefreshSignaturePreview(bool reset)
        {
            var book = plugin.Signatures;
            var skin = book.Skin(signatureLook.skin);
            if(signatureTitle)signatureTitle.text=CommanderTitle(book.Skin(IsCommanderSignature?CommanderEntry.baseSkin:signatureDoll.skinId)??skin);
            bool ready = false;
            try { ready = signatureViewer?.Show(book, signatureLook, reset) == true; }
            catch (Exception e) { Rendering.Plugin.Log?.LogWarning("Signature model " + skin.model + ": " + e); }
            signaturePreviewReady = ready;
            if (IsCommanderSignature) MarkCommanderPreview(ready);
            else if (ready) plugin.PreviewSignature(signatureDoll.id, signatureLook.Copy());
            if(signatureHint)signatureHint.text=ExiliumLanguage.Display(ready?"拖动旋转   /   滚轮缩放":"外观未能加载，请重新选择");
            RefreshTopGantryState();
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
                options = options.Where(p => p.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (ExiliumLanguage.Active && CommanderTitle(p).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));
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
            DrawSignatureControls();
        }

        private int SelectedSignatureFinish => signatureLook.At(signatureSlot?.slot ?? 0);
    }
}
