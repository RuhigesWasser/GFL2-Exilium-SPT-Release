using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    internal sealed partial class WardrobePage
    {
        private string dollSearchText = "";
        private string dollSearchQuery = "";
        private InputField dollSearchField;
        private int dollSearchEndFrame = -1;
        private int dollSearchEditFrame = -1;
        private int dollSearchCompositionFrame = -2;
        private string squadBeforeSearch;
        private bool mimicSearching;
        private float squadPositionBeforeSearch, gridPositionBeforeSearch;
        private WardrobeChoice choiceBeforeSearch;

        private void ResetDollSearch()
        {
            dollSearchField = null;
            dollSearchText = dollSearchQuery = "";
            dollSearchEndFrame = dollSearchEditFrame = -1;
            dollSearchCompositionFrame = -2;
            squadBeforeSearch = null;
            choiceBeforeSearch = null;
            mimicSearching = false;
        }

        private bool DollSearchActive => screenState == RefitScreen.L2_CharPicker || hl2MimicOverlayOpen;

        // Escape / Enter may have already ended the edit when EFT dispatches the
        // corresponding command later in the same frame.
        internal bool IsDollSearchTyping => DollSearchActive && dollSearchField != null &&
            dollSearchField.isActiveAndEnabled && (dollSearchField.isFocused || dollSearchEndFrame == Time.frameCount);

        private void TickDollSearch()
        {
            if (IsDollSearchTyping && !string.IsNullOrEmpty(UnityEngine.Input.compositionString))
                dollSearchCompositionFrame = Time.frameCount;
        }

        private bool DollMatchesSearch(WardrobeCharacter doll)
        {
            return doll != null && ExiliumLanguage.MatchesDollSearch(dollSearchQuery, doll.id, doll.name);
        }

        private bool CanDispatchSearchChoice => !pickerPreviewPending && (dollSearchQuery.Length == 0 ||
            pickerCardsV5.Any(card => card.Character == loungeChoice?.Character));

        private void RefreshFriendlyDollSearch()
        {
            if (!PickerPageReady || pickerPreviewPending) return;
            // Start globally, then let the player narrow the results by squad.
            bool restore = dollSearchQuery.Length == 0 && squadBeforeSearch != null;
            if (dollSearchQuery.Length != 0 && squadBeforeSearch == null)
            {
                squadBeforeSearch = selectedSquadFilter ?? "all";
                choiceBeforeSearch = loungeChoice;
                gridPositionBeforeSearch = pickerGridScroll.Content.anchoredPosition.y;
                squadPositionBeforeSearch = pickerSquadScroll.Content.anchoredPosition.y;
                selectedSquadFilter = "all";
                pickerSquadScroll.Top();
                SyncPickerSpineActiveVisuals();
            }
            else if (restore)
            {
                selectedSquadFilter = squadBeforeSearch;
                squadBeforeSearch = null;
                var previous = choiceBeforeSearch;
                choiceBeforeSearch = null;
                if (loungeChoice != previous)
                {
                    var page = pickerScopeValueLabel;
                    if (previous == null) loungeChoice = null;
                    else TryPickerPreview(previous);
                    if (!PickerPageReady || page != pickerScopeValueLabel) return;
                }
                pickerSquadScroll.Scroll.StopMovement();
                pickerSquadScroll.Content.anchoredPosition = new Vector2(0f, squadPositionBeforeSearch);
                SyncPickerSpineActiveVisuals();
            }
            pickerStaggerElapsed = 0f;
            RebuildPickerRosterGridV5(keepScroll: false);
            if (restore) pickerGridScroll.Content.anchoredPosition = new Vector2(0f, gridPositionBeforeSearch);
        }

        private void RefreshMimicDollSearch(WardrobeTarget target, List<WardrobeCharacter> dolls, WardrobeCharacter focus, float width)
        {
            var scroll = mimicryAvatarScroll;
            bool restore = dollSearchQuery.Length == 0;
            if (!restore && !mimicSearching)
            {
                mimicSearching = true;
                gridPositionBeforeSearch = scroll.Content.anchoredPosition.y;
            }
            if (restore) mimicSearching = false;
            scroll.Top();
            LockerDraw.Clear(scroll.Content);
            DrawMimicCards(target, dolls.Where(DollMatchesSearch).ToList(), focus, width, restore ? gridPositionBeforeSearch : 0f);
        }

        private void PreviewSinglePickerResult()
        {
            if (!PickerPageReady || pickerPreviewPending || pickerCardsV5.Count != 1) return;
            var doll = pickerCardsV5[0].Character;
            // Clicking a selected portrait a second time dispatches it. Enter is preview only.
            if (doll == null || loungeChoice?.Character == doll) return;
            var equipped = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
            OnPickerCardClickedV5(doll, equipped?.Character == doll ? equipped.Skin : null);
        }

        private void BuildDollSearch(RectTransform parent, float x, float y, float width, Action refresh, Action preview)
        {
            const float height = 32f;
            RectTransform clear = null;
            InputField field = null;
            bool Current() => ReferenceEquals(field, dollSearchField) && field != null &&
                field.isActiveAndEnabled && DollSearchActive;
            field = Input(parent, ExiliumLanguage.Choice("搜索人形", "Search Dolls"), x, y, width, height, dollSearchText, true, value =>
            {
                if (!Current() || (field.wasCanceled && UnityEngine.Input.GetKeyDown(KeyCode.Escape))) return;
                dollSearchEditFrame = Time.frameCount;
                dollSearchText = value ?? "";
                if (clear != null) clear.gameObject.SetActive(dollSearchText.Length != 0);
                var query = ExiliumLanguage.NormalizeDollSearch(dollSearchText);
                if (query == dollSearchQuery) return;
                dollSearchQuery = query;
                field.ForceLabelUpdate();
                refresh();
            });
            dollSearchField = field;
            field.placeholder.color = ConsoleSoft;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.textComponent.supportRichText = false;
            field.contentType = InputField.ContentType.Standard;
            field.lineType = InputField.LineType.SingleLine;
            field.onEndEdit.AddListener(_ =>
            {
                if (!Current()) return;
                dollSearchEndFrame = Time.frameCount;
                if (field.wasCanceled) field.SetTextWithoutNotify(dollSearchText);
            });
            field.onSubmit.AddListener(_ =>
            {
                if (!Current() || field.wasCanceled || dollSearchQuery.Length == 0 || dollSearchEditFrame == Time.frameCount ||
                    !string.IsNullOrEmpty(UnityEngine.Input.compositionString) ||
                    Time.frameCount - dollSearchCompositionFrame <= 1) return;
                if (UnityEngine.Input.GetKeyDown(KeyCode.Return) || UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    dollSearchEndFrame = Time.frameCount;
                    preview?.Invoke();
                }
            });
            clear = Box(parent, "ClearDollSearch", x + width - 30f, y + 1f, 30f, 30f);
            Mark(clear, "close", 6f, 6f, 18f, ConsoleSoft);
            ConsoleTap(clear, () =>
            {
                if (!Current()) return;
                field.text = "";
                field.Select();
                field.ActivateInputField();
            });
            clear.gameObject.SetActive(dollSearchText.Length != 0);
        }

        private void DrawDollSearchEmpty(LockerList list, float width)
        {
            V5Label(list.Content, "NoMatchingDolls", ExiliumLanguage.Choice("未找到匹配的人形", "No matching Dolls"), 0f, 56f, width, 26f,
                14, Muted, TextAnchor.MiddleCenter, true);
            ActionButton(list.Content, ExiliumLanguage.Choice("清空搜索", "Clear search"), (width - 128f) * 0.5f, 96f, 128f, 32f, () =>
            {
                if (dollSearchField != null) dollSearchField.text = "";
            });
        }
    }
}
