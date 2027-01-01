using System;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed partial class WardrobePage
{
	private bool pickerPreviewPending;
	private float nextPickerMotionTime;
	private bool PickerPageReady => screenState == RefitScreen.L2_CharPicker && plugin &&
		WardrobeUI.Current?.IsOpen == true && pickerScopeValueLabel && pickerScopeValueLabel.gameObject.activeInHierarchy;

	private static string PickerMotionLabel(bool inspect) => inspect
		? ExiliumLanguage.Choice("人形检视", "Inspect Doll")
		: ExiliumLanguage.Choice("重播出场", "Replay Intro");

	private void BuildPickerMotionControls(RectTransform bar, RectTransform spine, float height)
	{
		string scope = ExiliumLanguage.Choice("检索范围：全部所属小队", "Search: All squads");
		if (!IsEscortPreview || !activeSlotKey.StartsWith("escort.", StringComparison.Ordinal))
		{
			pickerScopeValueLabel = V5Label(bar, "ScopeVal", scope, 876f, 0f, 266f, 42f, 12,
				LockerDraw.C(196, 208, 226), TextAnchor.MiddleRight, bold: true);
			V5Label(spine, "SpineFoot", "滚轮切换全部所属编制", 12f, height - 22f, 240f, 18f, 10,
				LockerDraw.C(110, 124, 146), TextAnchor.MiddleLeft, false, false, 0);
			return;
		}

		// The original search field ends at 866. Keep the current squad visible
		// beneath the left list, including when its contents change after search.
		pickerScopeValueLabel = V5Label(spine, "ScopeVal", scope, 12f, height - 22f, 240f, 18f, 11,
			LockerDraw.C(196, 208, 226), TextAnchor.MiddleLeft);
		FitLine(pickerScopeValueLabel, 240f, 11, 9);
		nextPickerMotionTime = 0;
		ConsoleButton(bar, "Replay", "secondary", 876f, 5f, 128f, 32f, "refresh", PickerMotionLabel(false),
			() => PlayPickerMotion(false), 13);
		ConsoleButton(bar, "Inspect", "secondary", 1012f, 5f, 128f, 32f, "eye", PickerMotionLabel(true),
			() => PlayPickerMotion(true), 13);
	}

	private bool TryPickerPreview(WardrobeChoice next)
	{
		if (next?.Character == null || next.Skin == null || next.Variant == null || !PickerPageReady || pickerPreviewPending)
			return false;
		string seat = activeSlotKey;
		var pageLabel = pickerScopeValueLabel;
		pickerPreviewPending = true;
		try
		{
			// Clicking the current card a second time confirms the assignment.
			// Publish the next card only after the preview request succeeds.
			plugin.PreviewWardrobeChoice(next.Id);
			if (!PickerPageReady || activeSlotKey != seat || pickerScopeValueLabel != pageLabel) return false;
			loungeChoice = next;
			nextPickerMotionTime = 0;
			return true;
		}
		catch (Exception ex)
		{
			Rendering.Plugin.Log?.LogWarning("[Refit] Preview failed for " + seat + " / " + next.Id + ": " + ex.Message);
			if (PickerPageReady && activeSlotKey == seat && pickerScopeValueLabel == pageLabel)
				EnqueueSystemToast(ExiliumLanguage.Choice("人形预览", "Doll Preview"),
					ExiliumLanguage.Choice("预览加载失败，请重新选择", "Preview failed. Select the Doll again."), "", "muted");
			return false;
		}
		finally { pickerPreviewPending = false; }
	}

	private void PlayPickerMotion(bool inspect)
	{
		if (!PickerPageReady || pickerPreviewPending || !IsEscortPreview || Time.unscaledTime < nextPickerMotionTime) return;
		nextPickerMotionTime = Time.unscaledTime + .18f;
		// The buttons outlive card changes. Resolve the current choice here.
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
			PlayUiSfx(ElmoSfx.PickerTick, .65f);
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
		if (choice?.Character == null || choice.Skin == null || choice.Variant == null ||
			wardrobePreviewId != choice.Id || wardrobe == null || catalog == null)
			return PickerMotionResult.NotReady;
		if (signatureChecked && signatureBook?.Find(choice.Character.id) == null)
			return PickerMotionResult.Unavailable;

		// The portrait can still belong to the previous card for one pose tick.
		// Match the live body, character, outfit and revision before touching it.
		var rig = signatureRig;
		if (rig == null || !rig.Alive || !rig.Active || appliedSignatureRevision != signatureRevision ||
			signatureBoundOwner != choice.Character.id ||
			!originals.TryGetValue(rig.PreviewBodyId, out var bound) || bound != rig ||
			!bodies.TryGetValue(rig.PreviewBodyId, out var owner) || owner == null || !owner.Portrait ||
			owner.BoundCharacterId != choice.Character.id || !wardrobe.IsEscortRefitBody(owner.Body) ||
			!bodyPacks.TryGetValue(rig.PreviewBodyId, out var pack) || pack == null ||
			!catalog.TryGetLoaded(choice.Id, out var expected) || expected != pack)
			return PickerMotionResult.NotReady;
		if (!signatureReady || !rig.CanReplayEntrance) return PickerMotionResult.Unavailable;
		if (inspect) return rig.InspectSignature() ? PickerMotionResult.Playing : PickerMotionResult.Unavailable;
		rig.ReplaySignature();
		return PickerMotionResult.Playing;
	}
}

internal sealed partial class OriginalRig
{
	internal int PreviewBodyId => ownerBodyId;
	internal bool CanReplayEntrance => signatureActive && signatureMotion != null;
}
