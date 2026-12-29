using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {

        private string DescribeSquadResonanceShort()
        {
            if (plugin.Affinity == null) return "";
            var dolls = new List<string>(5);
            var selfC = plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null;
            if (selfC?.Character != null && DollAffinityStore.IsPlayableDollId(selfC.Character.id))
                dolls.Add(selfC.Character.id);
            for (int s = 1; s <= WardrobeAssignments.EscortSeats; s++)
            {
                if (!EchelonSettings.GetSlot(s).DeployEnabled) continue;
                var p = plugin.Assignments.GetCustomPool("escort." + s);
                if (p.Length > 0)
                {
                    var c = plugin.Catalog.FindPlayable(p[0]);
                    if (c?.Character != null && DollAffinityStore.IsPlayableDollId(c.Character.id) && !dolls.Contains(c.Character.id))
                        dolls.Add(c.Character.id);
                }
            }
            var st = plugin.Affinity.EvaluateSquadConsistency(dolls);
            switch (st)
            {
                case SquadAffinityState.AllHigh: return "小队语音共振：全员高好感铭契分支";
                case SquadAffinityState.AllLow: return "小队语音共振：全员标准战术分支";
                case SquadAffinityState.MixedMismatch: return "小队语音共振：高低好感混编（仅基础战术句）";
                default: return "小队语音共振：待编入人形";
            }
        }

        // ===================== PROTOTYPE-FAITHFUL MODAL ROUTER (`prototype_v38_clean.html` lines 553-578, 656-685, 1528-1565) =====================
        private void RenderActiveModals()
        {
            if (modalHost == null) return;
            Clear(modalHost);
            activeModalCanvasGroup = null;
            activeModalDialogRect = null;

            if(frontAction!=null)
            {
                modalHost.gameObject.SetActive(true);
                activeModalCanvasGroup=modalHost.GetComponent<CanvasGroup>()??modalHost.gameObject.AddComponent<CanvasGroup>();
                activeModalCanvasGroup.alpha=0f;
                modalAnimElapsed=0;
                BuildFrontPopup();
                return;
            }

            if (pendingUnsavedDiscardAction != null)
            {
                modalHost.gameObject.SetActive(true);
                activeModalCanvasGroup = modalHost.GetComponent<CanvasGroup>() ?? modalHost.gameObject.AddComponent<CanvasGroup>();
                activeModalCanvasGroup.alpha = 0f;
                modalAnimElapsed = 0f;
                RenderUnsavedDraftModal();
                return;
            }

            if (growthGuideOpen)
            {
                modalHost.gameObject.SetActive(true);
                activeModalCanvasGroup = modalHost.GetComponent<CanvasGroup>() ?? modalHost.gameObject.AddComponent<CanvasGroup>();
                activeModalCanvasGroup.alpha = 0f;
                modalAnimElapsed = 0f;
                RenderGrowthGuideModal();
                return;
            }

            modalHost.gameObject.SetActive(false);
        }

        private void RenderUnsavedDraftModal()
        {
            bool hostile = IsHostileScreen(screenState);
            var scrim = Box(modalHost, "UnsavedScrim", 0, 0, width, height);
            var scrimBtn = Button(scrim, new Color(0.02f, 0.03f, 0.05f, 0.80f), false);
            scrimBtn.onClick.AddListener(() =>
            {
                pendingUnsavedDiscardAction = null;
                RenderActiveModals();
            });

            const float mw = 456f;
            const float mh = 160f;
            float mx = Mathf.Floor((width - mw) * 0.5f);
            float my = Mathf.Floor((height - mh) * 0.5f);

            Color accent = hostile ? Red : Accent;
            var dialog = Chamfer(modalHost, "UnsavedDraftDialog", mx, my, mw, mh,
                hostile ? C(34, 16, 22) : C(31, 36, 48),
                hostile ? C(16, 9, 13) : C(18, 22, 30),
                accent, 11f, 7f, 1.5f, accent, true).rectTransform;
            activeModalDialogRect = dialog;

            var bangTile = Chamfer(dialog, "BangTile", 18f, 18f, 34f, 34f,
                hostile ? C(220, 38, 56) : C(236, 234, 228),
                hostile ? C(168, 24, 38) : C(214, 210, 200),
                accent, 5f, 4f, 1f).rectTransform;
            Label(bangTile, "Bang", "!", 0, 0, 34f, 34f, 18, hostile ? Ink : C(24, 26, 34), TextAnchor.MiddleCenter, true);

            string hdrText = hostile ? "云机房覆写协议尚未归档，是否确认离开？" : "衣装配件修改尚未保存，是否确认离开？";
            if (SignatureDirty) hdrText = "当前为试用外观，是否应用？";
            string subInfo = hostile
                ? (ExiliumLanguage.Choice("当前编组：", "Group: ") + ExiliumLanguage.Display(DescribeSlotDisplayName(activeSlotKey)))
                : (loungeChoice != null ? (ExiliumLanguage.Display(loungeChoice.Character.name) + " · " +
                    ExiliumLanguage.Clothing(loungeChoice.Character.id + "/" + loungeChoice.Skin.id, loungeChoice.Skin.name)) : "");
            if (SignatureDirty) subInfo = IsCommanderSignature ? CommanderChanges() :
                ExiliumLanguage.Display(signatureDoll.name) + " · " +
                ExiliumLanguage.Finish(signatureLook.skin, plugin.Signatures.Skin(signatureLook.skin).name);
            Label(dialog, "Hdr", hdrText, 62f, 16f, mw - 80f, 22f, 14, Ink, TextAnchor.MiddleLeft, true);
            Label(dialog, "Sub", subInfo, 62f, 38f, mw - 80f, 18f, 12, Muted, TextAnchor.MiddleLeft);

            Image(dialog, "Divider", 18f, 66f, mw - 36f, 1f, C(255, 255, 255, 28));

            float by = mh - 48f;
            ActionButton(dialog, "继续调整", mw - 324f, by, 92f, 32f, () =>
            {
                PlayEftSound(EUISoundType.ButtonClick);
                pendingUnsavedDiscardAction = null;
                RenderActiveModals();
            }, false);

            ActionButton(dialog, "舍弃修改", mw - 224f, by, 92f, 32f, () =>
            {
                PlayEftSound(EUISoundType.MenuEscape);
                var cont = pendingUnsavedDiscardAction;
                pendingUnsavedDiscardAction = null;
                if (hostile)
                {
                    RevertHostileL2Draft();
                }
                else if (SignatureDirty)
                {
                    plugin.PreviewSignature(null, null);
                }
                else if (committedHubChoice != null)
                {
                    loungeChoice = committedHubChoice;
                    try { plugin.PreviewWardrobeChoice(committedHubChoice.Id); } catch { }
                }
                cont?.Invoke();
            }, false, null, true);

            string saveCaption = hostile ? "覆写并离开" : SignatureDirty ? "应用并继续" : "保存并离开";
            var saveBtn = Chamfer(dialog, "SaveAndLeaveBtn", mw - 124f, by, 106f, 32f,
                hostile ? C(220, 38, 56) : AccentBright,
                hostile ? C(180, 28, 44) : Accent,
                hostile ? RedInk : C(255, 200, 150), 6f, 4f, 1.2f, null, true).rectTransform;
            var sBtn = Button(saveBtn, hostile ? Red : Accent, true);
            var sLbl = Label(saveBtn, "Txt", saveCaption, 4f, 0, 98f, 32f, 12, Ink, TextAnchor.MiddleCenter, true);
            AddCrispShadow(sLbl, Color.black);
            sBtn.onClick.AddListener(() =>
            {
                var cont = pendingUnsavedDiscardAction;
                pendingUnsavedDiscardAction = null;
                if (hostile)
                    CommitHostileL2Draft(silentToast: false);
                else if (SignatureDirty)
                {
                    if (!SaveSignature()) { RenderActiveModals(); return; }
                }
                else
                    CommitCurrentHubOutfit(silentReturn: true);
                cont?.Invoke();
            });
        }

        // Exact `affinityTooltip` / Affinity Rules Card from `prototype_v38_clean.html` lines 167-212 & 656-685
        private void RenderGrowthGuideModal()
        {
            var scrim = Box(modalHost, "GuideScrim", 0, 0, width, height);
            var scrimBtn = Button(scrim, new Color(0.02f, 0.03f, 0.05f, 0.78f), false);
            scrimBtn.onClick.AddListener(() =>
            {
                growthGuideOpen = false;
                RenderActiveModals();
            });

            const float mw = 520f;
            const float mh = 296f;
            float mx = Mathf.Floor((width - mw) * 0.5f);
            float my = Mathf.Floor((height - mh) * 0.5f);

            var dialog = Chamfer(modalHost, "GrowthGuideDialog", mx, my, mw, mh,
                C(31, 36, 48), C(18, 22, 30), Accent, 11f, 7f, 1.5f, Accent, true).rectTransform;
            activeModalDialogRect = dialog;

            // Header with official GFL2 numbered emblem
            string badgeChar = plugin.Catalog.PlayableCharacters.FirstOrDefault(c => !c.selfOnly)?.id ?? "";
            if (!string.IsNullOrEmpty(badgeChar))
                DrawNumberedAffinityBadge(dialog, badgeChar, 18f, 16f, 36f);

            Label(dialog, "Hdr", "外勤小队 · 契合增长与铭契声明", 62f, 14f, mw - 150f, 22f, 15, Ink, TextAnchor.MiddleLeft, true);
            Label(dialog, "Sub", "随车出击与塔科夫仓库物资赠礼共鸣规则", 62f, 35f, mw - 150f, 18f, 11, AccentBright, TextAnchor.MiddleLeft);

            ActionButton(dialog, "关闭", mw - 82f, 16f, 64f, 30f, () =>
            {
                PlayEftSound(EUISoundType.ButtonClick);
                growthGuideOpen = false;
                RenderActiveModals();
            }, false);

            Image(dialog, "Div", 18f, 62f, mw - 36f, 1f, C(255, 255, 255, 26));

            string info =
                "• 战区随行共鸣：编入外勤席位并开启【协同出击】共同撤离或歼敌，自动提升契合度。\n\n" +
                "• 休息室赠礼（100% 塔科夫原生物资）：于【休息室 → 赠礼】直接消耗仓库内的塔科夫真实物资赠予人形；命中人形各档【偏爱】物资享额外契合加成。\n\n" +
                "• 唯一铭契解锁：契合度达 Lv.4 解锁专属高好感语音分支；达 Lv.5 可缔结【唯一铭契】，激活人形左腕无名指 3D 铭契光环与专属私语。\n\n" +
                "• 当前编队状态：" + DescribeSquadResonanceShort();

            Label(dialog, "Body", info, 20f, 74f, mw - 40f, mh - 88f, 12, C(224, 230, 240), TextAnchor.UpperLeft);
        }
    }
}
