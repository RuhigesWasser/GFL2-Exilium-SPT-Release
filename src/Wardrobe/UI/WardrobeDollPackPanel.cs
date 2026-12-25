using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.UI;
using static Gfl2.Destroyer.LockerDraw;

namespace Gfl2.Destroyer
{
    [Serializable]
    internal sealed class DollPackItemDto
    {
        public string id = "";
        public string tpl = "";
        public string name = "";
        public string shortName = "";
        public string category = "other";
        public int width = 1;
        public int height = 1;
        public int stack = 1;
        public float hp;
        public float maxHp;
        public int ammoCount;
        public float weightKg;
        public bool fir;
    }

    [Serializable]
    internal sealed class DollPackBagOptionDto
    {
        public string tpl = "";
        public string label = "";
        public int width;
        public int height;
    }

    [Serializable]
    internal sealed class DollPackStateDto
    {
        public int protocol;
        public bool ok;
        public string error = "";
        public string dollKey = "";
        public string bagTplId = "";
        public string bagName = "";
        public int gridW;
        public int gridH;
        public int usedCells;
        public int totalCells;
        public float totalWeightKg;
        public bool allowAiSelfUse = true;
        public bool protectPackOnMia;
        public DollPackItemDto[] items;
        public DollPackBagOptionDto[] bagOptions;
    }

    [Serializable]
    internal sealed class DollPackMutationResponseDto
    {
        public int protocol;
        public bool ok;
        public string error = "";
        public int placedX;
        public int placedY;
        public int placedR;
        public string itemsJson = "";
        public DollPackStateDto pack;
    }

    internal sealed partial class WardrobePage
    {
        private sealed class StashPackCandidate
        {
            public Item Item;
            public string Id;
            public string Tpl;
            public string DisplayName;
            public string Category;
            public string DetailTag;
            public float WeightKg;
            public int SortPriority;
        }

        private static readonly (string Key, string Label)[] PackStashFilterSpecs =
        {
            ("all", "全部"),
            ("med", "医疗"),
            ("ammo", "弹药/弹匣"),
            ("grenade", "投掷物"),
            ("food", "饮食"),
            ("stim", "针剂"),
            ("other", "其他")
        };

        private string packStashCategory = "all";
        private string loadedPackDollKey = "";
        private DollPackStateDto cachedDollPack;
        private bool packRequestInFlight;
        private Task<string> pendingPackTask;
        private Action<string> pendingPackContinuation;
        private LockerList packLeftScroll;
        private LockerList packRightScroll;
        private RectTransform packSubpageRoot;

        private void ResetDollPackCachedRefs()
        {
            packLeftScroll = null;
            packRightScroll = null;
            packSubpageRoot = null;
        }

        private bool PollDollPackAsync()
        {
            if (pendingPackTask == null || !pendingPackTask.IsCompleted) return false;
            var task = pendingPackTask;
            var cont = pendingPackContinuation;
            pendingPackTask = null;
            pendingPackContinuation = null;
            packRequestInFlight = false;

            string raw = "";
            try
            {
                if (!task.IsFaulted && !task.IsCanceled)
                    raw = task.Result ?? "";
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Pack] Async HTTP error: " + e.GetBaseException().Message);
            }

            try { cont?.Invoke(raw); }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Pack] Async handler error: " + e.Message);
            }
            return true;
        }

        private void StartPackHttp(string route, object payload, Action<string> onComplete)
        {
            if (packRequestInFlight) return;
            packRequestInFlight = true;
            pendingPackContinuation = onComplete;
            string json = JsonConvert.SerializeObject(payload);
            pendingPackTask = RequestHandler.PostJsonAsync(route, json);
        }

        private static string ResolvePackDollKey(WardrobeChoice choice)
        {
            string raw = choice?.Character?.id ?? choice?.Id ?? "";
            if (string.IsNullOrEmpty(raw)) return "default";
            string[] parts = raw.Split('.');
            return (parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase) ? parts[1] : parts[0]).ToLowerInvariant();
        }

        private void RequestRefreshCurrentDollPack(bool force)
        {
            if (loungeChoice == null) return;
            string key = ResolvePackDollKey(loungeChoice);
            if (!force && cachedDollPack != null && string.Equals(loadedPackDollKey, key, StringComparison.OrdinalIgnoreCase))
                return;
            if (packRequestInFlight) return;

            StartPackHttp("/character-appearance/v1/echelon/pack/get", new { protocol = 1, dollId = key }, raw =>
            {
                var dto = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<DollPackStateDto>(raw);
                if (dto != null && dto.ok)
                {
                    cachedDollPack = dto;
                    loadedPackDollKey = key;
                    if (screenState == RefitScreen.L2_DollHub && hubTab == DollHubTab.Pack)
                        RebuildDollPackSubpageContent(keepScroll: true);
                }
            });
        }

        private void BuildLoungePackSubpage(RectTransform subpage, float viewW, float viewH)
        {
            packSubpageRoot = subpage;
            if (loungeChoice?.Character == null) return;

            string key = ResolvePackDollKey(loungeChoice);
            if (cachedDollPack == null || !string.Equals(loadedPackDollKey, key, StringComparison.OrdinalIgnoreCase))
            {
                cachedDollPack = null;
                loadedPackDollKey = "";
                RequestRefreshCurrentDollPack(force: true);
            }

            RebuildDollPackSubpageContent(keepScroll: false);
        }

        private void RebuildDollPackSubpageContent(bool keepScroll)
        {
            if (packSubpageRoot == null || loungeChoice?.Character == null) return;
            float savedLeftNorm = (keepScroll && packLeftScroll != null) ? packLeftScroll.Scroll.verticalNormalizedPosition : 1f;
            float savedRightNorm = (keepScroll && packRightScroll != null) ? packRightScroll.Scroll.verticalNormalizedPosition : 1f;

            Clear(packSubpageRoot);
            packLeftScroll = null;
            packRightScroll = null;

            const float padX = 32f;
            const float topY = 10f;
            const float gapX = 16f;
            const float leftW = 556f;
            const float rightW = 572f; // 32 + 556 + 16 + 572 + 32 = 1208
            const float bodyH = 710f;

            BuildDollPackLeftColumn(packSubpageRoot, padX, topY, leftW, bodyH);
            BuildDollPackRightStashColumn(packSubpageRoot, padX + leftW + gapX, topY, rightW, bodyH);

            if (keepScroll)
            {
                if (packLeftScroll != null) packLeftScroll.Scroll.verticalNormalizedPosition = Mathf.Clamp01(savedLeftNorm);
                if (packRightScroll != null) packRightScroll.Scroll.verticalNormalizedPosition = Mathf.Clamp01(savedRightNorm);
            }
        }

        private void BuildDollPackLeftColumn(RectTransform parent, float x, float y, float w, float h)
        {
            var col = Chamfer(parent, "DollPackLeftCol", x, y, w, h,
                C(17, 13, 12, 224), C(11, 9, 9, 240), C(214, 174, 122, 48), 6f, 6f, 1f).rectTransform;

            string charName = loungeChoice.Character.name ?? "战术人形";
            var pack = cachedDollPack;

            // Header strip
            V5Label(col, "Title", charName + " · 专属战术携行包", 16f, 12f, 290f, 24f, 15, C(246, 232, 210), TextAnchor.MiddleLeft, true);
            string statStr = pack != null
                ? $"容量 {pack.usedCells}/{pack.totalCells} 格 · {pack.totalWeightKg:F2} kg"
                : "正在同步艾莫号军械库数据...";
            V5Label(col, "Stats", statStr, w - 236f, 12f, 220f, 24f, 12, C(228, 186, 122), TextAnchor.MiddleRight, true, tech: true);
            Image(col, "Rule1", 14f, 42f, w - 28f, 1f, new Color(0.84f, 0.68f, 0.45f, 0.18f));

            // Bag selector + refresh bar
            float cy = 50f;
            string bagTitle = pack != null ? $"配发包型：{pack.bagName} ({pack.gridW}×{pack.gridH})" : "配发包型：读取中...";
            var bagBtnBox = Chamfer(col, "BagCycleBtn", 14f, cy, 316f, 30f,
                C(28, 22, 19, 235), C(18, 14, 12, 245), C(214, 174, 122, 72), 4f, 4f, 1f, null, true).rectTransform;
            V5Label(bagBtnBox, "Lbl", bagTitle, 10f, 0f, 260f, 30f, 11, C(236, 218, 194), TextAnchor.MiddleLeft, true);
            V5Label(bagBtnBox, "Sw", "切换 ▸", 254f, 0f, 54f, 30f, 10, AccentBright, TextAnchor.MiddleRight, true);
            var bagBtn = Button(bagBtnBox, C(54, 40, 30, 220), false);
            bagBtn.onClick.AddListener(CycleDollPackBagType);

            var refBtnBox = Chamfer(col, "RefreshBtn", w - 102f, cy, 88f, 30f,
                C(26, 24, 28, 225), C(16, 15, 18, 240), C(180, 194, 214, 56), 4f, 4f, 1f, null, true).rectTransform;
            V5Label(refBtnBox, "Lbl", "↻ 刷新", 0, 0, 88f, 30f, 11, C(214, 224, 238), TextAnchor.MiddleCenter, true);
            var refBtn = Button(refBtnBox, Row, false);
            refBtn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.60f);
                RequestRefreshCurrentDollPack(force: true);
            });

            // Behavior toggle pills (AI Self-Use + Casual MIA Protection)
            cy += 38f;
            bool allowSelf = pack == null || pack.allowAiSelfUse;
            bool protectMia = pack != null && pack.protectPackOnMia;

            BuildPackToggleChip(col, "ToggleSelfUse", 14f, cy, 258f, 28f,
                allowSelf ? "☑ 允许人形战时自用包内医疗/投雷" : "☐ 仅限指挥官调取/呼叫投送",
                allowSelf,
                () => UpdateDollPackFlags(allowAiSelfUse: !allowSelf, protectPackOnMia: null));

            BuildPackToggleChip(col, "ToggleMiaProtect", 280f, cy, 262f, 28f,
                protectMia ? "☑ 阵亡/撤离失败保留携行物资" : "☐ 硬核模式（阵亡清空携行包）",
                protectMia,
                () => UpdateDollPackFlags(allowAiSelfUse: null, protectPackOnMia: !protectMia));

            // Usage tip
            cy += 36f;
            V5Label(col, "Tip", "✦ 局外真仓实扣 · 局内按 [F] 存取或按 Y 呼喊「需要医疗/弹药/手雷/武器」由人形亲送脚边",
                14f, cy, w - 28f, 20f, 10, new Color(0.84f, 0.74f, 0.58f, 0.72f), TextAnchor.MiddleLeft, false);

            // Recessed scrollable pack items well
            cy += 26f;
            float listH = h - cy - 14f;
            Chamfer(col, "PackWell", 12f, cy - 2f, w - 24f, listH + 4f,
                C(10, 8, 8, 232), C(8, 6, 6, 245), C(202, 166, 116, 36), 5f, 5f, 1f);
            packLeftScroll = new LockerList(col, "DollPackItemsList", 16f, cy, w - 32f, listH);

            if (pack == null)
            {
                V5Label(packLeftScroll.Content, "Loading", "正在从服务端读取人形携行包...", 0f, 40f, w - 42f, 28f, 12, C(196, 178, 156), TextAnchor.MiddleCenter, false);
                packLeftScroll.SetHeight(100f);
                return;
            }

            var items = pack.items ?? Array.Empty<DollPackItemDto>();
            if (items.Length == 0)
            {
                V5Label(packLeftScroll.Content, "Empty", "当前携行包为空\n请从右侧【指挥官仓库】点击物品一键装入", 12f, 64f, w - 54f, 56f, 12, C(170, 154, 138), TextAnchor.MiddleCenter, false);
                packLeftScroll.SetHeight(160f);
                return;
            }

            const float rowH = 54f;
            float rowW = w - 44f;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                float ry = i * (rowH + 4f) + 2f;
                var row = Chamfer(packLeftScroll.Content, "PackRow_" + i, 0f, ry, rowW, rowH,
                    C(22, 17, 15, 224), C(14, 11, 10, 238), C(206, 168, 118, 42), 4f, 4f, 1f, null, true).rectTransform;

                BuildPackItemIconBox(row, 6f, 5f, 44f, 44f, it.tpl, it.shortName);

                string locName = ResolveLocalizedItemName(it.tpl, it.name);
                string badge = CategoryLabelZh(it.category);
                V5Label(row, "Nm", locName, 58f, 6f, rowW - 170f, 22f, 12, C(246, 232, 212), TextAnchor.MiddleLeft, true);

                string meta = $"[{badge}] {it.width}×{it.height}";
                if (it.ammoCount > 0) meta += $" · 装弹 {it.ammoCount}";
                else if (it.stack > 1) meta += $" · ×{it.stack}";
                if (it.maxHp > 0.1f) meta += $" · 耐久 {it.hp:F0}/{it.maxHp:F0}";
                meta += $" · {it.weightKg:F2}kg";
                V5Label(row, "Meta", meta, 58f, 29f, rowW - 170f, 18f, 10, C(186, 166, 144), TextAnchor.MiddleLeft, false, tech: true);

                var outBox = Chamfer(row, "WithdrawBtn", rowW - 102f, 12f, 94f, 30f,
                    C(48, 32, 26, 235), C(32, 20, 16, 245), C(228, 162, 108, 92), 4f, 4f, 1f, null, true).rectTransform;
                V5Label(outBox, "Txt", "取出 → 仓库", 0, 0, 94f, 30f, 10, C(248, 224, 194), TextAnchor.MiddleCenter, true);
                var outBtn = Button(outBox, C(76, 46, 34, 235), false);
                string capId = it.id;
                string capName = locName;
                outBtn.onClick.AddListener(() => WithdrawItemFromDollPack(capId, capName));
            }
            packLeftScroll.SetHeight(items.Length * (rowH + 4f) + 10f);
        }

        private void BuildDollPackRightStashColumn(RectTransform parent, float x, float y, float w, float h)
        {
            var col = Chamfer(parent, "DollPackRightCol", x, y, w, h,
                C(14, 17, 24, 224), C(10, 12, 18, 240), C(142, 168, 204, 48), 6f, 6f, 1f).rectTransform;

            V5Label(col, "Title", "指挥官仓库 · 补给快速装填", 16f, 12f, 270f, 24f, 15, C(226, 236, 248), TextAnchor.MiddleLeft, true);

            // One-click tactical kit preset button
            var presetBox = Chamfer(col, "QuickKitBtn", w - 166f, 10f, 152f, 28f,
                C(18, 62, 48, 235), C(12, 40, 32, 245), C(72, 212, 154, 118), 4f, 4f, 1f, null, true).rectTransform;
            V5Label(presetBox, "Txt", "⚡ 装入基础补给", 0, 0, 152f, 28f, 11, C(196, 250, 226), TextAnchor.MiddleCenter, true);
            var presetBtn = Button(presetBox, C(26, 92, 68, 235), false);
            presetBtn.onClick.AddListener(QuickDepositStarterSupply);

            Image(col, "Rule1", 14f, 42f, w - 28f, 1f, new Color(0.62f, 0.72f, 0.86f, 0.18f));

            // Category filter tabs
            float fy = 50f;
            float tabW = (w - 28f - (PackStashFilterSpecs.Length - 1) * 4f) / PackStashFilterSpecs.Length;
            for (int i = 0; i < PackStashFilterSpecs.Length; i++)
            {
                var spec = PackStashFilterSpecs[i];
                bool act = packStashCategory == spec.Key;
                var chip = Chamfer(col, "Cat_" + spec.Key, 14f + i * (tabW + 4f), fy, tabW, 28f,
                    act ? C(48, 72, 106, 240) : C(20, 24, 34, 220),
                    act ? C(32, 48, 74, 248) : C(14, 17, 24, 235),
                    act ? C(122, 186, 252, 160) : C(132, 148, 174, 48), 4f, 4f, 1f, null, true).rectTransform;
                V5Label(chip, "Txt", spec.Label, 0, 0, tabW, 28f, 11,
                    act ? Color.white : C(184, 198, 218), TextAnchor.MiddleCenter, act);
                var btn = Button(chip, Row, false);
                string capKey = spec.Key;
                btn.onClick.AddListener(() =>
                {
                    if (packStashCategory == capKey) return;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.55f);
                    packStashCategory = capKey;
                    RebuildDollPackSubpageContent(keepScroll: false);
                });
            }

            // Live Stash item list
            float listY = fy + 36f;
            float listH = h - listY - 14f;
            Chamfer(col, "StashWell", 12f, listY - 2f, w - 24f, listH + 4f,
                C(9, 11, 16, 232), C(7, 9, 13, 245), C(138, 162, 196, 36), 5f, 5f, 1f);
            packRightScroll = new LockerList(col, "CommanderStashPackList", 16f, listY, w - 32f, listH);

            var candidates = CollectCommanderStashCandidates(packStashCategory);
            if (candidates.Count == 0)
            {
                V5Label(packRightScroll.Content, "EmptyStash", "当前分类下仓库暂无可装填物品", 12f, 64f, w - 54f, 36f, 12, C(148, 164, 186), TextAnchor.MiddleCenter, false);
                packRightScroll.SetHeight(140f);
                return;
            }

            int showCount = Mathf.Min(candidates.Count, 120);
            const float rowH = 52f;
            float rowW = w - 44f;
            for (int i = 0; i < showCount; i++)
            {
                var c = candidates[i];
                float ry = i * (rowH + 4f) + 2f;
                var row = Chamfer(packRightScroll.Content, "StashRow_" + i, 0f, ry, rowW, rowH,
                    C(18, 23, 32, 224), C(12, 16, 23, 238), C(136, 162, 198, 42), 4f, 4f, 1f, null, true).rectTransform;

                BuildPackItemIconBox(row, 6f, 4f, 44f, 44f, c.Tpl, c.DisplayName);

                V5Label(row, "Nm", c.DisplayName, 58f, 6f, rowW - 156f, 22f, 12, C(232, 240, 250), TextAnchor.MiddleLeft, true);
                V5Label(row, "Meta", c.DetailTag, 58f, 28f, rowW - 156f, 18f, 10, C(152, 170, 196), TextAnchor.MiddleLeft, false, tech: true);

                var inBox = Chamfer(row, "DepositBtn", rowW - 92f, 11f, 84f, 30f,
                    C(24, 54, 78, 235), C(16, 36, 54, 245), C(102, 188, 248, 105), 4f, 4f, 1f, null, true).rectTransform;
                V5Label(inBox, "Txt", "← 装入", 0, 0, 84f, 30f, 11, C(214, 240, 255), TextAnchor.MiddleCenter, true);
                var inBtn = Button(inBox, C(36, 78, 112, 235), false);
                var capCand = c;
                inBtn.onClick.AddListener(() => DepositStashCandidateToDollPack(capCand));
            }
            packRightScroll.SetHeight(showCount * (rowH + 4f) + 10f);
        }

        private void BuildPackToggleChip(RectTransform parent, string name, float x, float y, float w, float h, string text, bool active, Action onClick)
        {
            var box = Chamfer(parent, name, x, y, w, h,
                active ? C(28, 48, 36, 225) : C(22, 18, 18, 220),
                active ? C(18, 32, 24, 240) : C(14, 12, 12, 235),
                active ? C(92, 212, 148, 110) : C(168, 146, 122, 48), 4f, 4f, 1f, null, true).rectTransform;
            V5Label(box, "Txt", text, 8f, 0f, w - 16f, h, 10, active ? C(208, 248, 224) : C(196, 178, 160), TextAnchor.MiddleLeft, true);
            var btn = Button(box, Row, false);
            btn.onClick.AddListener(() =>
            {
                PlayUiSfx(ElmoSfx.PickerTick, 0.58f);
                onClick();
            });
        }

        private void BuildPackItemIconBox(RectTransform parent, float x, float y, float w, float h, string tplId, string fallbackLabel)
        {
            var well = Chamfer(parent, "IconWell", x, y, w, h,
                C(26, 22, 20, 195), C(16, 13, 12, 210), C(208, 170, 122, 34), 4f, 4f, 1f).rectTransform;
            var sp = RefitV3MetaStore.GetOrLoadEftGiftSprite(tplId);
            if (sp != null)
            {
                var img = Box(well, "Sprite", 3f, 3f, w - 6f, h - 6f).gameObject.AddComponent<Image>();
                img.sprite = sp;
                img.preserveAspect = true;
                img.raycastTarget = false;
            }
            else
            {
                string shortNm = !string.IsNullOrEmpty(fallbackLabel) && fallbackLabel.Length > 4
                    ? fallbackLabel.Substring(0, 4)
                    : (fallbackLabel ?? "物品");
                V5Label(well, "Fallback", shortNm, 2f, 0f, w - 4f, h, 9, C(214, 196, 174), TextAnchor.MiddleCenter, true);
            }
        }

        private static string CategoryLabelZh(string cat)
        {
            switch (cat)
            {
                case "med": return "医疗";
                case "stim": return "针剂";
                case "ammo": return "弹药/弹匣";
                case "grenade": return "投掷物";
                case "food": return "饮食";
                default: return "物资";
            }
        }

        private static string ResolveLocalizedItemName(string tplId, string fallback)
        {
            if (!string.IsNullOrEmpty(tplId))
            {
                try
                {
                    string key = tplId + " Name";
                    string loc = key.Localized();
                    if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, key, StringComparison.OrdinalIgnoreCase))
                        return loc.Trim();
                }
                catch { }
            }
            return string.IsNullOrEmpty(fallback) ? tplId : fallback;
        }

        private static string ClassifyClientStashItem(Item it, out int sortPriority)
        {
            if (Gfl2Cast.Is<Stimulator>(it)) { sortPriority = 1; return "stim"; }
            if (Gfl2Cast.Is<Meds>(it) || Gfl2Cast.Is<MedKit>(it) || Gfl2Cast.Is<Medical>(it) || Gfl2Cast.Is<Drugs>(it)) { sortPriority = 0; return "med"; }
            if (Gfl2Cast.Is<Magazine>(it) || Gfl2Cast.Is<Ammo>(it)) { sortPriority = 2; return "ammo"; }
            if (Gfl2Cast.Is<ThrowWeap>(it)) { sortPriority = 3; return "grenade"; }
            if (Gfl2Cast.Is<FoodDrink>(it) || Gfl2Cast.Is<Food>(it) || Gfl2Cast.Is<Drink>(it)) { sortPriority = 4; return "food"; }
            sortPriority = 5;
            return "other";
        }

        private List<StashPackCandidate> CollectCommanderStashCandidates(string filterCat)
        {
            var result = new List<StashPackCandidate>(64);
            var pmcProfile = WardrobeUI.Current?.CurrentPmcProfile ?? plugin.CurrentProfile();
            var stash = pmcProfile?.Inventory?.Stash;
            if (stash == null) return result;

            try
            {
                foreach (var it in stash.GetAllItems())
                {
                    if (it == null || Gfl2Ref.Same(it, stash)) continue;
                    // Skip items nested inside other magazines/weapons; only show top-level stash items or items inside stash containers
                    if (Gfl2Cast.Is<Magazine>(it.Parent?.Container?.ParentItem) || Gfl2Cast.Is<Weapon>(it.Parent?.Container?.ParentItem))
                        continue;
                    // Skip non-empty bags/cases/rigs (loaded magazines are allowed!)
                    if (!Gfl2Cast.Is<Magazine>(it) && Gfl2Cast.Is<CompoundItem>(it, out var comp) && comp.GetAllItems().Skip(1).Any())
                        continue;

                    string cat = ClassifyClientStashItem(it, out int prio);
                    if (filterCat != "all" && !string.Equals(cat, filterCat, StringComparison.Ordinal))
                        continue;

                    string tpl = it.TemplateId.ToString();
                    string disp = ResolveLocalizedItemName(tpl, it.ShortName.Localized());
                    var sz = it.CalculateCellSize();
                    string detail = $"[{CategoryLabelZh(cat)}] {sz.X}×{sz.Y}";
                    if (Gfl2Cast.Is<Magazine>(it, out var mag))
                        detail += $" · {mag.Count}/{mag.MaxCount} 发";
                    else if (it.StackObjectsCount > 1)
                        detail += $" · ×{it.StackObjectsCount}";
                    var medComp = it.GetItemComponent<MedKitComponent>();
                    if (medComp != null && medComp.MaxHpResource > 0)
                        detail += $" · {medComp.HpResource:F0}/{medComp.MaxHpResource}";
                    if (Gfl2Cast.Is<Ammo>(it, out var ammo) && !string.IsNullOrEmpty(ammo.Caliber))
                        detail += $" · 穿甲 {ammo.PenetrationPower}";
                    detail += $" · {it.TotalWeight:F2}kg";

                    result.Add(new StashPackCandidate
                    {
                        Item = it,
                        Id = it.Id,
                        Tpl = tpl,
                        DisplayName = disp,
                        Category = cat,
                        DetailTag = detail,
                        WeightKg = it.TotalWeight,
                        SortPriority = prio
                    });
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Pack] CollectCommanderStashCandidates warning: " + e.Message);
            }

            result.Sort((a, b) =>
            {
                int cmp = a.SortPriority.CompareTo(b.SortPriority);
                return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal);
            });
            return result;
        }

        private void DepositStashCandidateToDollPack(StashPackCandidate cand)
        {
            if (cand?.Item == null || loungeChoice == null || packRequestInFlight) return;
            string dollKey = ResolvePackDollKey(loungeChoice);
            StartPackHttp("/character-appearance/v1/echelon/pack/deposit",
                new { protocol = 1, dollId = dollKey, itemId = cand.Id },
                raw =>
                {
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<DollPackMutationResponseDto>(raw);
                    if (resp == null || !resp.ok)
                    {
                        PlayEftSound(EUISoundType.ErrorMessage);
                        EnqueueSystemToast("装填失败", resp?.error ?? "服务端拒绝存入", "", "muted");
                        return;
                    }

                    // Mirror removal in local client Stash immediately so EFT Stash stays 100% synced
                    RemoveClientStashItemImmediate(cand.Item);
                    if (resp.pack != null)
                    {
                        cachedDollPack = resp.pack;
                        loadedPackDollKey = dollKey;
                    }
                    PlayUiSfx(ElmoSfx.PickerTick, 0.74f);
                    EnqueueSystemToast("已装入携行包", cand.DisplayName, $"{loungeChoice.Character?.name} 携行包已更新", "ok");
                    RebuildDollPackSubpageContent(keepScroll: true);
                });
        }

        private void WithdrawItemFromDollPack(string itemId, string itemName)
        {
            if (string.IsNullOrEmpty(itemId) || loungeChoice == null || packRequestInFlight) return;
            string dollKey = ResolvePackDollKey(loungeChoice);
            StartPackHttp("/character-appearance/v1/echelon/pack/withdraw",
                new { protocol = 1, dollId = dollKey, itemId = itemId },
                raw =>
                {
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<DollPackMutationResponseDto>(raw);
                    if (resp == null || !resp.ok)
                    {
                        PlayEftSound(EUISoundType.ErrorMessage);
                        EnqueueSystemToast("取出失败", resp?.error ?? "指挥官仓库空间不足", "", "muted");
                        return;
                    }

                    TryMirrorWithdrawIntoClientStash(resp);
                    if (resp.pack != null)
                    {
                        cachedDollPack = resp.pack;
                        loadedPackDollKey = dollKey;
                    }
                    PlayUiSfx(ElmoSfx.PickerTick, 0.68f);
                    EnqueueSystemToast("已退回指挥官仓库", itemName, "已安全归还至仓库空闲格位", "accent");
                    RebuildDollPackSubpageContent(keepScroll: true);
                });
        }

        private void CycleDollPackBagType()
        {
            if (cachedDollPack?.bagOptions == null || cachedDollPack.bagOptions.Length < 2 || loungeChoice == null || packRequestInFlight)
                return;
            var opts = cachedDollPack.bagOptions;
            int idx = 0;
            for (int i = 0; i < opts.Length; i++)
            {
                if (string.Equals(opts[i].tpl, cachedDollPack.bagTplId, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            var next = opts[(idx + 1) % opts.Length];
            string dollKey = ResolvePackDollKey(loungeChoice);
            StartPackHttp("/character-appearance/v1/echelon/pack/set-bag",
                new { protocol = 1, dollId = dollKey, bagTplId = next.tpl },
                raw =>
                {
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<DollPackMutationResponseDto>(raw);
                    if (resp == null || !resp.ok)
                    {
                        PlayEftSound(EUISoundType.ErrorMessage);
                        EnqueueSystemToast("切换包型失败", resp?.error ?? "当前物资超出新背包容量", "", "muted");
                        return;
                    }
                    if (resp.pack != null) cachedDollPack = resp.pack;
                    PlayUiSfx(ElmoSfx.PickerTick, 0.70f);
                    EnqueueSystemToast("携行包已更换", next.label, "", "accent");
                    RebuildDollPackSubpageContent(keepScroll: true);
                });
        }

        private void UpdateDollPackFlags(bool? allowAiSelfUse, bool? protectPackOnMia)
        {
            if (loungeChoice == null || packRequestInFlight) return;
            string dollKey = ResolvePackDollKey(loungeChoice);
            StartPackHttp("/character-appearance/v1/echelon/pack/set-bag",
                new { protocol = 1, dollId = dollKey, allowAiSelfUse, protectPackOnMia },
                raw =>
                {
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<DollPackMutationResponseDto>(raw);
                    if (resp != null && resp.ok && resp.pack != null)
                    {
                        cachedDollPack = resp.pack;
                        RebuildDollPackSubpageContent(keepScroll: true);
                    }
                });
        }

        private void QuickDepositStarterSupply()
        {
            if (loungeChoice == null || packRequestInFlight) return;
            var all = CollectCommanderStashCandidates("all");
            if (all.Count == 0)
            {
                PlayEftSound(EUISoundType.ErrorMessage);
                EnqueueSystemToast("无可装补给", "仓库中未找到可用医疗/投掷/饮食补给", "", "muted");
                return;
            }
            // Pick one high-value practical supply not yet over-represented: Med -> Grenade -> Food -> Stim -> Ammo
            var existingCats = new HashSet<string>(
                (cachedDollPack?.items ?? Array.Empty<DollPackItemDto>()).Select(x => x.category),
                StringComparer.OrdinalIgnoreCase);
            string[] order = { "med", "grenade", "food", "stim", "ammo" };
            StashPackCandidate pick = null;
            for (int i = 0; i < order.Length; i++)
            {
                if (existingCats.Contains(order[i])) continue;
                pick = all.FirstOrDefault(c => c.Category == order[i]);
                if (pick != null) break;
            }
            pick = pick ?? all.FirstOrDefault(c => c.Category == "med" || c.Category == "grenade" || c.Category == "food" || c.Category == "stim") ?? all[0];
            DepositStashCandidateToDollPack(pick);
        }

        private static void RemoveClientStashItemImmediate(Item target)
        {
            try
            {
                var container = target?.CurrentAddress?.Container;
                if (container == null) return;
                var rem = container.GetType().GetMethod("Remove",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(Item), typeof(bool) }, null)
                    ?? container.GetType().GetMethod("Remove",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(Item) }, null);
                if (rem != null)
                {
                    var pars = rem.GetParameters();
                    rem.Invoke(container, pars.Length == 2 ? new object[] { target, false } : new object[] { target });
                }
            }
            catch { }
        }

        private void TryMirrorWithdrawIntoClientStash(DollPackMutationResponseDto resp)
        {
            if (resp == null || string.IsNullOrEmpty(resp.itemsJson)) return;
            try
            {
                var pmcProfile = WardrobeUI.Current?.CurrentPmcProfile ?? plugin.CurrentProfile();
                var stash = pmcProfile?.Inventory?.Stash;
                var grid = stash?.Grids != null && stash.Grids.Length > 0 ? stash.Grids[0] : null;
                var itemFactory = Singleton<ItemFactory>.Instantiated ? Singleton<ItemFactory>.Instance : null;
                if (grid == null || itemFactory == null) return;

                var flat = WardrobeIl2CppCompat.ParseEftJson<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<JsonType.FlatItem>>(resp.itemsJson);
                if (flat == null || flat.Length == 0) return;

                var tree = itemFactory.FlatItemsToTree(flat, true, null);
                Item created = null;
                if (tree.Items != null && tree.Items.TryGetValue(flat[0]._id, out var found))
                    created = found;
                if (created == null)
                    created = itemFactory.CreateItem(flat[0]._id, flat[0]._tpl, flat[0].upd);
                if (created == null) return;

                var loc = new LocationInGrid(resp.placedX, resp.placedY, resp.placedR == 1 ? ItemRotation.Vertical : ItemRotation.Horizontal);
                var addRes = grid.AddItemWithoutRestrictions(created, loc);
                if (addRes.Failed)
                    grid.AddAnywhere(created, EErrorHandlingType.Ignore);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Pack] Client stash mirror note: " + e.Message);
            }
        }
    }
}
