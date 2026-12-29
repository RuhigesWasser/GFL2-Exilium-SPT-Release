using System;
using System.Linq;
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
        private float squadPositionBeforeSearch;

        private void ResetDollSearch()
        {
            dollSearchField = null;
            dollSearchText = dollSearchQuery = "";
            dollSearchEndFrame = dollSearchEditFrame = -1;
            dollSearchCompositionFrame = -2;
            squadBeforeSearch = null;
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
            return doll != null && ExiliumLanguage.MatchesDollSearch(dollSearchQuery, doll.id, doll.name,
                ExiliumLanguage.Term("doll/" + doll.id, doll.name));
        }

        private bool CanDispatchSearchChoice => dollSearchQuery.Length == 0 ||
            pickerCardsV5.Any(card => card.Character == loungeChoice?.Character);

        private void RefreshFriendlyDollSearch()
        {
            // Start globally, then let the player narrow the results by squad.
            if (dollSearchQuery.Length != 0 && squadBeforeSearch == null)
            {
                squadBeforeSearch = selectedSquadFilter ?? "all";
                squadPositionBeforeSearch = pickerSquadScroll.Content.anchoredPosition.y;
                selectedSquadFilter = "all";
                pickerSquadScroll.Top();
                SyncPickerSpineActiveVisuals();
            }
            else if (dollSearchQuery.Length == 0 && squadBeforeSearch != null)
            {
                selectedSquadFilter = squadBeforeSearch;
                squadBeforeSearch = null;
                pickerSquadScroll.Scroll.StopMovement();
                pickerSquadScroll.Content.anchoredPosition = new Vector2(0f, squadPositionBeforeSearch);
                SyncPickerSpineActiveVisuals();
            }
            pickerStaggerElapsed = 0f;
            RebuildPickerRosterGridV5(keepScroll: false);
        }

        private void PreviewSinglePickerResult()
        {
            if (pickerCardsV5.Count != 1) return;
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
            field = Input(parent, "搜索人形", x, y, width, height, dollSearchText, true, value =>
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
                    preview();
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
            V5Label(list.Content, "NoMatchingDolls", "未找到匹配的人形", 0f, 56f, width, 26f,
                14, Muted, TextAnchor.MiddleCenter, true);
            ActionButton(list.Content, "清空搜索", (width - 128f) * 0.5f, 96f, 128f, 32f, () =>
            {
                if (dollSearchField != null) dollSearchField.text = "";
            });
        }
    }
}
