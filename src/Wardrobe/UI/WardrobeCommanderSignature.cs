using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        // GunWeaponTypeData (CN). These IDs select cosmetic lists only.
        private static readonly string[] CommanderCategories =
            { "", "手枪", "冲锋枪", "狙击枪", "突击步枪", "机枪", "霰弹枪", "刀" };

        private CommanderLooks commanderStore;
        private CommanderLooks.Plan commanderPlan, commanderSaved;
        private int[] commanderTypes;
        private int commanderType;
        private bool commanderPickBase;
        private string commanderQuery = "";
        private RectTransform commanderGrid;
        private readonly HashSet<int> commanderPreviewErrors = new HashSet<int>();
        private bool IsCommanderSignature => commanderPlan != null;
        private CommanderLooks.Entry CommanderEntry => commanderPlan.For(commanderType);
        private static string CategoryName(int type) => type > 0 && type < CommanderCategories.Length
            ? ExiliumLanguage.Display(CommanderCategories[type]) : "类别 " + type;
        private static string CommanderTitle(SignatureBook.Finish item) =>
            ExiliumLanguage.Finish(item.id, item.name.StartsWith("涂装·",StringComparison.Ordinal) ? item.name.Substring(3) : item.name);

        private void OpenCommanderSignature()
        {
            var book = plugin.Signatures;
            if (book == null)
            {
                EnqueueSystemToast("指挥官幻化", "请先安装专武外观资源", "", "muted");
                return;
            }
            try
            {
                commanderStore = plugin.CommanderPlans;
                commanderTypes = commanderStore.Types;
                commanderSaved = commanderStore.Load();
                commanderPlan = commanderSaved.Copy();
            }
            catch (Exception e)
            {
                ClearCommanderSession();
                Rendering.Plugin.Log?.LogWarning("Commander appearance: " + e);
                EnqueueSystemToast("指挥官幻化", "无法读取幻化方案", "请检查专武目录和本地配置", "muted");
                return;
            }
            StopVoiceAudition();
            activeSlotKey = SelfKey;
            signatureDoll = null;
            signatureSaved = null;
            commanderPreviewErrors.Clear();
            screenState = RefitScreen.L2_Signature;
            PlayUiSfx(ElmoSfx.PickerTick,.72f);
            PreviewCommanderOwner();
            SetCommanderCategory(commanderPlan.lastType, false);
            RenderCurrentScreen(false,true,18f,0f);
        }

        private void PreviewCommanderOwner()
        {
            // Keep the equipped variant when the commander is already assigned.
            // Previewing the commander never assigns a different player appearance.
            var current = plugin.Catalog.FindPlayable(plugin.ChoiceId);
            var owner = plugin.Catalog.PlayableCharacters.FirstOrDefault(d => d.selfOnly);
            var commander = current?.Character?.selfOnly == true ? current :
                owner != null ? FirstVariantChoice(owner,owner.skins[0]) : null;
            plugin.PreviewSignature(null,null);
            try { plugin.PreviewWardrobeChoice(commander?.Id ?? WardrobeAssignments.Original); }
            catch (Exception ex) { Rendering.Plugin.Log?.LogWarning("Commander preview: " + ex.Message); }
        }

        private void ClearCommanderSession()
        {
            commanderStore = null;
            commanderPlan = commanderSaved = null;
            commanderGrid = null;
            commanderQuery = "";
            commanderPickBase = false;
            commanderPreviewErrors.Clear();
        }

        private void SetCommanderCategory(int type, bool refresh = true)
        {
            if (commanderPlan.For(type) == null) return;
            commanderType = commanderPlan.lastType = type;
            signatureLook = CommanderEntry.look;
            signatureSlots = plugin.Signatures.Slots(type);
            commanderPickBase = false;
            signatureSlot = null;
            browseFilter=0;
            commanderQuery = "";
            FocusSelectedFinish();
            if (!refresh) return;
            PlayUiSfx(ElmoSfx.PickerTick,.65f);
            RefreshSignaturePreview(true);
            DrawSignatureControls();
        }

        private void MarkCommanderPreview(bool ready)
        {
            if (ready || CommanderEntry.Same(commanderSaved.For(commanderType))) commanderPreviewErrors.Remove(commanderType);
            else commanderPreviewErrors.Add(commanderType);
        }

        private string CommanderChanges()
        {
            return ExiliumLanguage.Choice("指挥官 · ","Commander · ") + CategoryName(commanderType) + "    " + CommanderImpact();
        }

        private bool SaveCommanderSignature()
        {
            if (!signaturePreviewReady || commanderPreviewErrors.Count != 0)
            {
                EnqueueSystemToast("指挥官幻化", "部分外观未能加载",
                    "请重新选择或撤销更改  /  " + string.Join("、", commanderPreviewErrors.Select(CategoryName)), "muted");
                return false;
            }
            try
            {
                // One explicit Apply both saves the preview and enables the selected category.
                // Keep the draft separate until the store commits, even when disk I/O fails.
                var committed=commanderPlan.Copy();
                committed.enabled=true;
                committed.For(commanderType).enabled=true;
                commanderStore.Save(committed);
                CommanderEntry.enabled=commanderPlan.enabled=true;
                plugin.RefreshCommanderAppearance();
                commanderSaved = commanderPlan.Copy();
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Commander save: " + e);
                EnqueueSystemToast("指挥官幻化", "保存失败，已保留所有调整", "请检查外观资源与配置目录", "muted");
                return false;
            }
            PlayEftSound(EFT.UI.EUISoundType.TacticalClothingApply);
            EnqueueSystemToast("指挥官幻化", CategoryName(commanderType)+ExiliumLanguage.Choice("幻化已启用"," skins enabled"), CommanderSummary(), "ok");
            RefreshTopGantryState();
            return true;
        }

        private string CommanderSummary()
        {
            int total = commanderTypes.Count(t => commanderPlan.For(t).enabled);
            if (!commanderPlan.enabled) return ExiliumLanguage.Display("总开关已关闭，保留各类搭配");
            return total == 0 ? ExiliumLanguage.Display("尚未启用类别") : total + " / " + commanderTypes.Length + ExiliumLanguage.Choice(" 类已启用"," classes active");
        }
    }
}
