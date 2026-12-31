using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;

namespace Gfl2.Destroyer
{
    // Shared Navigation, Slot State, Assignment & Enemy Codename Helpers for WardrobePage
    internal sealed partial class WardrobePage
    {
        private const string SelfKey = "self";

        private static readonly string[] EnemyCategoryIcons =
        {
            "Img_CampLogo_Varjager", // Scav 与中立
            "Img_CampLogo_BRIEF",    // 西方阵营
            "Img_CampLogo_DEFY",     // 俄系与雇佣兵
            "Img_CampLogo_POL03",    // 世俗首领与帮派
            "Img_CampLogo_Paradeus", // 仪式与灯塔
            "Img_CampLogo_ELID"      // 疗养院与感染
        };

        private static readonly string[] HostileSectorCodes =
        {
            "CLOUD SECTOR 01 // SCAV & NEUTRAL",
            "CLOUD SECTOR 02 // WESTERN TASK FORCE",
            "CLOUD SECTOR 03 // BEAR & RUAF",
            "CLOUD SECTOR 04 // BOSSES & GUARDS",
            "CLOUD SECTOR 05 // CULTISTS & LIGHTHOUSE",
            "CLOUD SECTOR 06 // SANITAR & INFECTED"
        };

        internal bool HasUnsavedHubOutfit =>
            screenState == RefitScreen.L2_DollHub &&
            loungeChoice != null &&
            (activeSlotKey == WardrobeAssignments.RemotePlayer
                ? !string.Equals(loungeChoice.Id, plugin.Assignments.GetRawRule(activeSlotKey), StringComparison.Ordinal)
                : committedHubChoice != null && !string.Equals(loungeChoice.Id, committedHubChoice.Id, StringComparison.Ordinal));

        internal void ReturnToFriendlyL1()
        {
            StopVoiceAudition();
            hl2MimicOverlayOpen = false;
            bool wasHostile = IsHostileScreen(screenState);
            screenState = RefitScreen.L1_Friendly;
            activeSlotKey = SelfKey;
            if (!wasHostile)
                PlayUiSfx(ElmoSfx.HangarOpen, 0.64f);
            string selfPreview = plugin.AppearanceEnabled ? plugin.ChoiceId : WardrobeAssignments.Original;
            try { plugin.PreviewWardrobeChoice(selfPreview); } catch { }
            RenderCurrentScreen(keepScroll: true, animatePane: true, dirX: 0f, dirY: -8f);
        }

        internal void OpenHostileL1Screen(int? explicitCategory = null)
        {
            StopVoiceAudition();
            hl2MimicOverlayOpen = false;
            if (explicitCategory.HasValue)
                selectedEnemyCategory = Math.Max(0, Math.Min(WardrobeAssignments.EnemyCategories.Length - 1, explicitCategory.Value));
            screenState = RefitScreen.L1_Hostile;

            var curTarget = plugin.Assignments.FindTarget(activeSlotKey);
            string activeCatName = WardrobeAssignments.EnemyCategories[selectedEnemyCategory];
            var focusEn = (curTarget != null && curTarget.IsEnemy && curTarget.Category == activeCatName)
                ? curTarget
                : (plugin.Assignments.EnemyTargets.FirstOrDefault(t => t.Category == activeCatName)
                   ?? plugin.Assignments.EnemyTargets.FirstOrDefault());
            if (focusEn != null)
            {
                activeSlotKey = focusEn.Key;
                PreviewEnemyTargetOnStage(focusEn);
            }
            RenderCurrentScreen(keepScroll: false, animatePane: true, dirX: 20f, dirY: 0f);
        }

        internal void ReturnToHostileL1()
        {
            StopVoiceAudition();
            hl2MimicOverlayOpen = false;
            PlayUiSfx(ElmoSfx.CloudSectorSwap, 0.66f);
            screenState = RefitScreen.L1_Hostile;
            var curTarget = plugin.Assignments.FindTarget(activeSlotKey);
            if (curTarget != null && curTarget.IsEnemy)
                PreviewEnemyTargetOnStage(curTarget);
            RenderCurrentScreen(keepScroll: true, animatePane: true, dirX: -16f, dirY: 0f);
        }

        internal void OpenCharacterPicker(string slotKey)
        {
            StopVoiceAudition();
            PlayUiSfx(ElmoSfx.PickerTick, 0.72f);
            activeSlotKey = slotKey ?? SelfKey;
            screenState = RefitScreen.L2_CharPicker;
            selectedSquadFilter = "all";
            ResetDollSearch();

            var cur = ResolveCurrentEquippedChoiceForSlot(activeSlotKey);
            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            var initial = cur ?? (allowSelfOnly
                ? (plugin.Catalog.FindPlayable(plugin.ChoiceId) ?? plugin.Catalog.FirstPlayable)
                : plugin.Catalog.PlayableCharacters
                    .Where(c => c != null && !c.selfOnly && c.skins != null && c.skins.Length > 0)
                    .Select(c => FirstVariantChoice(c, c.skins[0]))
                    .FirstOrDefault());
            loungeChoice = null;
            TryPickerPreview(initial);
            committedHubChoice = cur ?? loungeChoice;

            RenderCurrentScreen(keepScroll: false, animatePane: true, dirX: 0f, dirY: 10f);
        }

        internal void OpenDollHub(string slotKey, WardrobeChoice focusChoice, DollHubTab initialTab, RefitScreen returnTo)
        {
            if (focusChoice == null) return;
            StopVoiceAudition();
            activeSlotKey = slotKey ?? SelfKey;
            loungeChoice = focusChoice;
            committedHubChoice = ResolveCurrentEquippedChoiceForSlot(activeSlotKey) ?? focusChoice;
            auditionSelectedChoiceId = focusChoice.Id;
            hubTab = initialTab;
            if (hubTab == DollHubTab.Gift || hubTab == DollHubTab.Pack)
                hubTab = DollHubTab.Outfit;
            if (hubTab == DollHubTab.Gift && !DollAffinityStore.IsPlayableDollId(focusChoice.Character?.id))
                hubTab = DollHubTab.Archive;
            hubReturnScreen = returnTo;
            screenState = RefitScreen.L2_DollHub;

            PlayUiSfx(hubTab == DollHubTab.Archive ? ElmoSfx.DossierPaper : ElmoSfx.LoungeEnter, 0.74f);
            try { plugin.PreviewWardrobeChoice(focusChoice.Id); } catch { }
            RenderCurrentScreen(keepScroll: false, animatePane: true, dirX: 0f, dirY: 10f);
        }

        internal void CommitCurrentHubOutfit(bool silentReturn)
        {
            if (loungeChoice == null) return;
            PlayUiSfx(ElmoSfx.DispatchConfirm, 0.78f);
            PlayEftSound(EUISoundType.TacticalClothingApply);
            bool allowSelfOnly = activeSlotKey == SelfKey || activeSlotKey == WardrobeAssignments.OwnScav;
            ApplyChoiceToSlot(activeSlotKey, loungeChoice, allowSelfOnly, suppressToast: true);
            committedHubChoice = loungeChoice;
            RefreshTopGantryState();
            if (!silentReturn)
                SyncWardrobeAccordionVisualsOnly();
        }

        internal void PreviewEnemyTargetOnStage(WardrobeTarget target)
        {
            if (target == null) return;
            var mode = plugin.Assignments.GetEnemyMode(target.Key);
            if (mode == EnemyAssignmentMode.Original)
            {
                try { plugin.PreviewVanillaEnemyRole(target.Key); } catch { }
                return;
            }
            var rep = ResolveEnemyRepresentativeChoice(target, mode);
            try { plugin.PreviewWardrobeChoice(rep != null ? rep.Id : WardrobeAssignments.Original); } catch { }
        }

        internal string DescribeSlotDisplayName(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey) || slotKey == SelfKey) return "本人 · PMC";
            if (slotKey == WardrobeAssignments.OwnScav) return "潜伏 · Scav";
            if (slotKey == WardrobeAssignments.RemotePlayer) return "联机协战队友";
            var t = plugin.Assignments.FindTarget(slotKey);
            return t != null ? t.Name : slotKey;
        }

        internal WardrobeChoice ResolveCurrentEquippedChoiceForSlot(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey) || slotKey == SelfKey)
                return plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null;

            if (slotKey == WardrobeAssignments.OwnScav)
            {
                var sm = plugin.Assignments.GetOwnScavMode();
                if (sm == OwnScavMode.Original) return null;
                if (sm == OwnScavMode.SyncWithPmc)
                    return plugin.AppearanceEnabled ? plugin.Catalog.FindPlayable(plugin.ChoiceId) : null;
                var p = plugin.Assignments.GetCustomPool(WardrobeAssignments.OwnScav);
                return p.Length > 0 ? plugin.Catalog.FindPlayable(p[0]) : null;
            }

            var target = plugin.Assignments.FindTarget(slotKey);
            if (target != null && target.IsEnemy)
            {
                var em = plugin.Assignments.GetEnemyMode(slotKey);
                return ResolveEnemyRepresentativeChoice(target, em);
            }

            var cPool = plugin.Assignments.GetCustomPool(slotKey);
            return cPool.Length > 0 ? plugin.Catalog.FindNonSelfPlayable(cPool[0]) : null;
        }

        // Ensures escort seats 1..4 always have a default preview/fallback doll for the 5-column showcase even if unassigned yet
        internal WardrobeChoice ResolveEscortSeatDisplayChoice(int seat, out bool isAssigned)
        {
            string key = "escort." + seat;
            var pool = plugin.Assignments.GetCustomPool(key);
            if (pool != null && pool.Length > 0)
            {
                var c = plugin.Catalog.FindNonSelfPlayable(pool[0]);
                if (c != null)
                {
                    isAssigned = true;
                    return c;
                }
            }
            isAssigned = false;
            var nonSelf = plugin.Catalog.PlayableCharacters
                .Where(c => c != null && !c.selfOnly && c.skins != null && c.skins.Length > 0)
                .ToList();
            if (nonSelf.Count == 0) return null;
            var pick = nonSelf[(seat - 1) % nonSelf.Count];
            return FirstVariantChoice(pick, pick.skins[0]);
        }

        internal void ApplyChoiceToSlot(string slotKey, WardrobeChoice choice, bool allowSelfOnly, bool suppressToast = false)
        {
            if (choice == null || (choice.Character.selfOnly && !allowSelfOnly)) return;
            var slotTarget = (!string.IsNullOrEmpty(slotKey) && slotKey != SelfKey && slotKey != WardrobeAssignments.OwnScav)
                ? plugin.Assignments?.FindTarget(slotKey)
                : null;
            if (slotTarget != null && slotTarget.IsEnemy && plugin.Assignments != null)
            {
                string coercedId = plugin.Assignments.CoerceEnemyMaskedVariant(choice.Id);
                if (coercedId != choice.Id)
                    choice = plugin.Catalog.FindNonSelfPlayable(coercedId) ?? choice;
            }
            try { plugin.PreviewWardrobeChoice(choice.Id); } catch { }

            if (string.IsNullOrEmpty(slotKey) || slotKey == SelfKey)
            {
                plugin.SelectAppearance(choice.Id, true);
                if (!suppressToast)
                    EnqueueSystemToast("主战席更新", ExiliumLanguage.Choice("本人 PMC · ", "My PMC · ") + ExiliumLanguage.Display(choice.Character.name), ExiliumLanguage.Clothing(choice.Character.id + "/" + choice.Skin.id, choice.Skin.name), "ok");
                return;
            }

            if (slotKey == WardrobeAssignments.OwnScav)
            {
                plugin.Assignments.Assign(WardrobeAssignments.OwnScav, choice.Id);
                if (!suppressToast)
                    EnqueueSystemToast("潜伏预设", ExiliumLanguage.Choice("Scav 独立指定 · ", "Scav · ") + ExiliumLanguage.Display(choice.Character.name), ExiliumLanguage.Clothing(choice.Character.id + "/" + choice.Skin.id, choice.Skin.name), "ok");
                return;
            }

            var target = plugin.Assignments.FindTarget(slotKey);
            if (target == null) return;

            if (target.IsEnemy && target.AllowCustomPool)
            {
                var pool = plugin.Assignments.GetCustomPool(target.Key).ToList();
                int idx = pool.FindIndex(id => plugin.Catalog.FindNonSelfPlayable(id)?.Character == choice.Character);
                if (idx >= 0)
                {
                    pool[idx] = choice.Id;
                    plugin.Assignments.AssignPool(target.Key, pool);
                }
                else
                {
                    plugin.Assignments.Assign(target.Key, choice.Id);
                }
            }
            else
            {
                bool wasEmptyEscort = target.Key.StartsWith("escort.", StringComparison.Ordinal) &&
                                      plugin.Assignments.GetCustomPool(target.Key).Length == 0;
                plugin.Assignments.Assign(target.Key, choice.Id);
                if (wasEmptyEscort && int.TryParse(target.Key.Substring(7), out int escortSeat) &&
                    escortSeat >= 1 && escortSeat <= WardrobeAssignments.EscortSeats)
                {
                    var sc = EchelonSettings.GetSlot(escortSeat);
                    sc.DeployEnabled = true;
                    EchelonSettings.Current.MasterEnabled = true;
                    EchelonSettings.Save();
                }
            }
            if (!suppressToast)
                EnqueueSystemToast("席位调遣", ExiliumLanguage.Display(target.Name) + " · " + ExiliumLanguage.Display(choice.Character.name), ExiliumLanguage.Clothing(choice.Character.id + "/" + choice.Skin.id, choice.Skin.name), "ok");
        }

        internal WardrobeChoice ResolveEnemyRepresentativeChoice(WardrobeTarget target, EnemyAssignmentMode mode)
        {
            if (target == null || mode == EnemyAssignmentMode.Original) return null;
            if (mode == EnemyAssignmentMode.Custom)
            {
                var pool = plugin.Assignments.GetCustomPool(target.Key);
                if (pool.Length > 0) return plugin.Catalog.FindNonSelfPlayable(pool[0]);
            }
            var defPool = plugin.Assignments.GetDefaultPool(target.Key);
            return defPool.Length > 0 ? plugin.Catalog.Find(defPool[0]) : null;
        }

        internal WardrobeChoice ResolveEnemyPortraitChoiceAlways(WardrobeTarget target)
        {
            if (target == null) return null;
            var defPool = plugin.Assignments.GetDefaultPool(target.Key);
            return defPool.Length > 0 ? plugin.Catalog.Find(defPool[0]) : null;
        }

        internal void FormatHostileCardCopy(WardrobeTarget target, out string cnTitle, out string enCallsign, out string gflCodename)
        {
            // Parentheses, case and punctuation may be part of the EFT name, e.g. Glukhar Guard (Assault).
            cnTitle = target?.Name ?? "";
            enCallsign = "";
            gflCodename = "";
            if (target == null) return;
            var names = new List<string>();
            foreach (var id in plugin.Assignments.GetDefaultPool(target.Key))
            {
                var choice = plugin.Catalog.Find(id);
                var name = WardrobeAssignments.EnemySurfaceName(choice);
                if (choice != null) name = ExiliumLanguage.Term("enemy/" + choice.Character?.id + "/" + choice.Skin?.id, ExiliumLanguage.Display(name));
                if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
            }
            if (names.Count == 0) return;
            gflCodename = names.Count == 1 ? names[0] :
                          names.Count == 2 ? string.Join(" / ", names) : names[0] + ExiliumLanguage.Choice("等 " + names.Count + " 种", " + " + (names.Count - 1) + " more");
        }

        internal WardrobeChoice FirstVariantChoice(WardrobeCharacter character, WardrobeSkin skin)
        {
            if (character == null || skin?.variants == null || skin.variants.Length == 0) return null;
            return plugin.Catalog.Find(character.id + "." + skin.id + "." + skin.variants[0].id);
        }

        internal static WardrobeVariant FindMatchingVariant(WardrobeSkin skin, WardrobeVariant current, int groupIdx, int optionIdx)
        {
            if (skin?.variants == null) return null;
            WardrobeVariant fallback = null;
            int bestScore = -1;
            foreach (var v in skin.variants)
            {
                if (v?.parts == null || groupIdx >= v.parts.Length || v.parts[groupIdx] != optionIdx) continue;
                int score = 0;
                if (current?.parts != null)
                {
                    for (int i = 0; i < v.parts.Length && i < current.parts.Length; i++)
                        if (i != groupIdx && v.parts[i] == current.parts[i]) score++;
                }
                if (score > bestScore) { bestScore = score; fallback = v; }
            }
            return fallback;
        }
    }
}
