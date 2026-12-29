using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static Gfl2.Destroyer.LockerDraw;

#pragma warning disable 0649
namespace Gfl2.Destroyer
{
    [Serializable]
    internal sealed class RefitV3SquadSpec
    {
        public string key = "";
        public string name = "";
        public string shortName = "";
        public string en = "";
        public string logo = "Img_CampLogo_ElmoG";
        public string sub = "";
        public bool selfOnlySquad;
    }

    [Serializable]
    internal sealed class RefitV3GiftSpec
    {
        public string id = "";
        public string tplId = "";
        public string tpl = "";
        public int tier = 1;
        public string cat = "战区物资";
        public string rarity = "blue";
        public string name = "";
        public string eftShort = "";
        public int rub = 18000;
        public int xp = 15;
        public int favXp = 25;

        internal string EffectiveTplId => !string.IsNullOrEmpty(tplId) ? tplId : (tpl ?? "");
    }

    [Serializable]
    internal sealed class RefitV3CharacterMeta
    {
        public string squad = "";
        public string squadKey = "";
        public string squadName = "";
        public string logoKey = "";
        public string[] favs = Array.Empty<string>();

        internal string EffectiveSquadKey => !string.IsNullOrEmpty(squad) ? squad : (squadKey ?? "");
    }

    [Serializable]
    internal sealed class RefitV3EnemyIntel
    {
        public string intelBrief = "";
        public string radioFilter = "";
    }

    [Serializable]
    internal sealed class RefitV3MetaDocument
    {
        public int version = 2;
        public RefitV3SquadSpec[] squads = Array.Empty<RefitV3SquadSpec>();
        public RefitV3GiftSpec[] gifts = Array.Empty<RefitV3GiftSpec>();
        public Dictionary<string, RefitV3CharacterMeta> characters =
            new Dictionary<string, RefitV3CharacterMeta>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, RefitV3EnemyIntel> enemyIntel =
            new Dictionary<string, RefitV3EnemyIntel>(StringComparer.OrdinalIgnoreCase);
    }

    // Loads WardrobeUI/refit-v3-meta.json + connects 100% native Escape from Tarkov items,
    // live Tarkov Chinese localized names, 3D item icons (ItemViewFactory), and real Stash consumption!
    internal static class RefitV3MetaStore
    {
        private static RefitV3MetaDocument doc;
        private static string loadedRoot;
        private static readonly Dictionary<string, RefitV3SquadSpec> SquadByKey =
            new Dictionary<string, RefitV3SquadSpec>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Item> CachedGiftItems =
            new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ItemIcon> CachedItemIcons =
            new Dictionary<string, ItemIcon>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> SubscribedIcons =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static event Action OnAnyGiftIconReady;

        internal static RefitV3MetaDocument EnsureLoaded(string rootDir)
        {
            if (doc != null && string.Equals(loadedRoot, rootDir, StringComparison.OrdinalIgnoreCase))
                return doc;

            loadedRoot = rootDir ?? "";
            SquadByKey.Clear();
            doc = null;
            if (!string.IsNullOrEmpty(rootDir))
            {
                try
                {
                    string p = Path.Combine(rootDir, "WardrobeUI", "refit-v3-meta.json");
                    if (File.Exists(p))
                        doc = JsonConvert.DeserializeObject<RefitV3MetaDocument>(File.ReadAllText(p));
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-RefitV3] Failed reading refit-v3-meta.json: " + e.Message);
                }
            }

            if (doc == null)
                doc = new RefitV3MetaDocument();

            if (doc.squads != null)
            {
                for (int i = 0; i < doc.squads.Length; i++)
                {
                    var s = doc.squads[i];
                    if (s != null && !string.IsNullOrEmpty(s.key))
                    {
                        if (string.IsNullOrEmpty(s.shortName))
                            s.shortName = s.name;
                        SquadByKey[s.key] = s;
                    }
                }
            }
            return doc;
        }

        internal static RefitV3SquadSpec GetCharacterSquad(string rootDir, string charId)
        {
            var meta = EnsureLoaded(rootDir);
            if (!string.IsNullOrEmpty(charId) && meta.characters != null &&
                meta.characters.TryGetValue(charId, out var cm) && cm != null)
            {
                string sqKey = cm.EffectiveSquadKey;
                if (!string.IsNullOrEmpty(sqKey) && SquadByKey.TryGetValue(sqKey, out var sq) && sq != null)
                    return sq;
                if (!string.IsNullOrEmpty(cm.squadName))
                {
                    return new RefitV3SquadSpec
                    {
                        key = !string.IsNullOrEmpty(sqKey) ? sqKey : "elmo_ce",
                        name = cm.squadName,
                        shortName = cm.squadName,
                        logo = !string.IsNullOrEmpty(cm.logoKey) ? cm.logoKey : "Img_CampLogo_ElmoG"
                    };
                }
            }
            if (SquadByKey.TryGetValue("elmo_ce", out var defSq) && defSq != null)
                return defSq;
            return new RefitV3SquadSpec
            {
                key = "elmo_ce",
                name = "艾莫号·综合小队",
                shortName = "艾莫号·综合",
                logo = "Img_CampLogo_ElmoG",
                sub = "驻车于艾莫号的跨职能精锐人形序列。"
            };
        }

        internal static string GetEnemyIntelBrief(string rootDir, string enemyKey)
        {
            var meta = EnsureLoaded(rootDir);
            if (!string.IsNullOrEmpty(enemyKey) && meta.enemyIntel != null &&
                meta.enemyIntel.TryGetValue(enemyKey, out var info) && !string.IsNullOrEmpty(info?.intelBrief))
            {
                return info.intelBrief;
            }
            return null;
        }

        internal static bool IsFavoriteGift(string rootDir, string charId, string giftId)
        {
            if (string.IsNullOrEmpty(charId) || string.IsNullOrEmpty(giftId)) return false;
            var meta = EnsureLoaded(rootDir);
            if (meta.characters != null && meta.characters.TryGetValue(charId, out var cm) && cm?.favs != null)
            {
                for (int i = 0; i < cm.favs.Length; i++)
                    if (string.Equals(cm.favs[i], giftId, StringComparison.OrdinalIgnoreCase))
                        return true;
            }
            return false;
        }

        internal static string ResolveNativeGiftName(RefitV3GiftSpec gift)
        {
            if (gift == null) return "";
            string tpl = gift.EffectiveTplId;
            if (!string.IsNullOrEmpty(tpl))
            {
                try
                {
                    string key = tpl + " Name";
                    string loc = key.Localized();
                    if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, key, StringComparison.OrdinalIgnoreCase))
                        return loc.Trim();
                }
                catch { }
            }
            return gift.name ?? "";
        }

        internal static string ResolveNativeGiftShortName(RefitV3GiftSpec gift)
        {
            if (gift == null) return "";
            string tpl = gift.EffectiveTplId;
            if (!string.IsNullOrEmpty(tpl))
            {
                try
                {
                    string key = tpl + " ShortName";
                    string loc = key.Localized();
                    if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, key, StringComparison.OrdinalIgnoreCase))
                        return loc.Trim();
                }
                catch { }
            }
            return !string.IsNullOrEmpty(gift.eftShort) ? gift.eftShort : (gift.name ?? "");
        }

        internal static Sprite GetOrLoadEftGiftSprite(string tplId)
        {
            if (string.IsNullOrEmpty(tplId)) return null;
            if (CachedItemIcons.TryGetValue(tplId, out var existing) && existing != null)
            {
                if (existing.Sprite != null)
                    return existing.Sprite;
            }

            try
            {
                if (!Singleton<ItemFactory>.Instantiated)
                    return null;
                if (!CachedGiftItems.TryGetValue(tplId, out var tempItem) || tempItem == null)
                {
                    tempItem = Singleton<ItemFactory>.Instance.CreateItem(MongoID.Generate(true), tplId, null);
                    if (tempItem == null)
                        return null;
                    CachedGiftItems[tplId] = tempItem;
                }
                if (!CachedItemIcons.TryGetValue(tplId, out var icon) || icon == null)
                {
                    icon = ItemViewFactory.LoadItemIcon(tempItem, 1, false);
                    if (icon == null)
                        return null;
                    CachedItemIcons[tplId] = icon;
                }
                if (icon.Sprite == null && icon.Changed != null && SubscribedIcons.Add(tplId))
                {
                    icon.Changed.Bind(() =>
                    {
                        try { OnAnyGiftIconReady?.Invoke(); } catch { }
                    });
                }
                return icon.Sprite;
            }
            catch
            {
                return null;
            }
        }

        internal static Dictionary<string, int> CountStashGifts(Profile pmcProfile, RefitV3GiftSpec[] gifts)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (pmcProfile?.Inventory?.Stash == null || gifts == null || gifts.Length == 0)
                return counts;

            var wantedTpls = new HashSet<string>(
                gifts.Where(g => g != null && !string.IsNullOrEmpty(g.EffectiveTplId)).Select(g => g.EffectiveTplId),
                StringComparer.OrdinalIgnoreCase);
            try
            {
                var allStashItems = pmcProfile.Inventory.Stash.GetAllItems();
                foreach (var it in allStashItems)
                {
                    if (it == null) continue;
                    string tpl = it.TemplateId.ToString();
                    if (!wantedTpls.Contains(tpl)) continue;

                    if (Gfl2Cast.Is<CompoundItem>(it, out var comp) && comp.GetAllItems().Skip(1).Any())
                        continue;

                    int stack = Mathf.Max(1, it.StackObjectsCount);
                    counts.TryGetValue(tpl, out int prev);
                    counts[tpl] = prev + stack;
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-RefitV3] CountStashGifts skipped: " + e.Message);
            }
            return counts;
        }

        internal static bool TryConsumeOneStashGift(Profile pmcProfile, string tplId, bool devFreeMode)
        {
            if (devFreeMode)
                return true;
            if (pmcProfile?.Inventory?.Stash == null || string.IsNullOrEmpty(tplId))
                return false;

            try
            {
                Item target = null;
                foreach (var it in pmcProfile.Inventory.Stash.GetAllItems())
                {
                    if (it == null) continue;
                    if (!string.Equals(it.TemplateId.ToString(), tplId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (Gfl2Cast.Is<CompoundItem>(it, out var comp) && comp.GetAllItems().Skip(1).Any())
                        continue;
                    target = it;
                    break;
                }
                if (target == null)
                    return false;

                string consumedItemId = target.Id;
                if (target.StackObjectsCount > 1)
                {
                    target.StackObjectsCount -= 1;
                }
                else
                {
                    var addr = target.CurrentAddress;
                    if (addr != null)
                    {
                        var container = addr.Container;
                        if (container != null)
                        {
                            var remMethod = container.GetType().GetMethod("Remove",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                                null, new[] { typeof(Item), typeof(bool) }, null)
                                ?? container.GetType().GetMethod("Remove",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                                null, new[] { typeof(Item) }, null);
                            if (remMethod != null)
                            {
                                var pars = remMethod.GetParameters();
                                remMethod.Invoke(container, pars.Length == 2 ? new object[] { target, false } : new object[] { target });
                            }
                        }
                    }
                }

                try
                {
                    string payload = JsonConvert.SerializeObject(new { protocol = 1, tplId = tplId, itemId = consumedItemId });
                    RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/consume-gift", payload);
                }
                catch { }

                return true;
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-RefitV3] ConsumeStashGift client error: " + e.Message);
                return false;
            }
        }
    }

    // Shared 9-sliced CNC plate sprites, crisp shadows, warm-ceramic squad headers, and hollow GFL2 numbered emblems
    internal sealed partial class WardrobePage
    {
        private readonly Dictionary<string, Sprite> slicedThemeSprites =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private void DisposeSlicedThemeSprites()
        {
            foreach (var sp in slicedThemeSprites.Values)
            {
                if (sp != null) Object.Destroy(sp);
            }
            slicedThemeSprites.Clear();
        }

        private Sprite GetOrCreateSlicedThemeSprite(string themeName, Vector4 border, float ppu)
        {
            string cacheKey = themeName + ":" + border.x + "," + border.y + "," + border.z + "," + border.w + ":" + ppu;
            if (slicedThemeSprites.TryGetValue(cacheKey, out var cached) && cached != null)
                return cached;

            var tex = ThemeTexture(themeName);
            if (tex == null) return null;

            float bx = Mathf.Clamp(border.x, 0f, tex.width - 2f);
            float bz = Mathf.Clamp(border.z, 0f, Mathf.Max(0f, tex.width - bx - 2f));
            float by = Mathf.Clamp(border.y, 0f, tex.height - 2f);
            float bw = Mathf.Clamp(border.w, 0f, Mathf.Max(0f, tex.height - by - 2f));

            var sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                ppu,
                0,
                SpriteMeshType.FullRect,
                new Vector4(bx, by, bz, bw));
            slicedThemeSprites[cacheKey] = sp;
            return sp;
        }

        private Sprite GetOrCreateV4SlicedSprite(string v4Stem, Vector4 borderLBRT, float ppu = 100f)
        {
            return GetOrCreateSlicedThemeSprite(Path.Combine("V4", v4Stem), borderLBRT, ppu);
        }

        private UnityEngine.UI.Image V4SlicedImage(Transform parent, string name, float x, float y, float w, float h,
            string v4Stem, Vector4 borderLBRT, float ppuMultiplier = 1f, bool raycast = false)
        {
            var box = Box(parent, name, x, y, w, h);
            var img = box.gameObject.AddComponent<UnityEngine.UI.Image>();
            var sp = GetOrCreateV4SlicedSprite(v4Stem, borderLBRT, 100f);
            if (sp != null)
            {
                img.sprite = sp;
                img.type = UnityEngine.UI.Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = ppuMultiplier;
                img.color = Color.white;
            }
            else
            {
                img.color = Panel;
            }
            img.raycastTarget = raycast;
            return img;
        }

        private RawImage V4Raw(Transform parent, string name, float x, float y, float w, float h,
            string v4Stem, Color tint, bool raycast = false)
        {
            var raw = Box(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
            raw.texture = V4Texture(v4Stem);
            raw.color = raw.texture != null ? tint : Color.clear;
            raw.raycastTarget = raycast;
            return raw;
        }

        internal static void AddCrispShadow(Graphic g, Color shadowCol, float dx = 1f, float dy = -1f)
        {
            if (g == null) return;
            var sh = g.gameObject.GetComponent<Shadow>() ?? g.gameObject.AddComponent<Shadow>();
            sh.effectColor = shadowCol;
            sh.effectDistance = new Vector2(dx, dy);
            sh.useGraphicAlpha = true;
        }

        internal static void AddCrispOutline(Graphic g, Color outlineCol, float dist = 1f)
        {
            if (g == null) return;
            var ol = g.gameObject.GetComponent<Outline>() ?? g.gameObject.AddComponent<Outline>();
            ol.effectColor = outlineCol;
            ol.effectDistance = new Vector2(dist, -dist);
            ol.useGraphicAlpha = true;
        }

        // 9-Sliced GFL2 CNC Tab Plate (`v3_sculpted_tab_active` / `v3_sculpted_tab_idle`) — preserves sharp 45° bevels!
        internal RectTransform SculptedTabPlate(Transform parent, string name, float x, float y, float w, float h, bool active, bool hostileRed = false)
        {
            var box = Box(parent, name, x, y, w, h);
            string texKey = active ? "v3_sculpted_tab_active" : "v3_sculpted_tab_idle";
            var sp = GetOrCreateSlicedThemeSprite(texKey, new Vector4(176f, 22f, 30f, 22f), 340f);
            if (sp != null)
            {
                var img = Box(box, "SculptedPlate", 0, 0, w, h).gameObject.AddComponent<UnityEngine.UI.Image>();
                img.sprite = sp;
                img.type = UnityEngine.UI.Image.Type.Sliced;
                float neededMult = w < 108f ? Mathf.Clamp(108f / Mathf.Max(48f, w), 1f, 2.2f) : 1f;
                img.pixelsPerUnitMultiplier = neededMult;
                img.raycastTarget = false;
                img.color = (active && hostileRed) ? new Color(1f, 0.90f, 0.90f, 1f) : Color.white;
            }
            else
            {
                Chamfer(box, "Fallback", 0, 0, w, h,
                    active ? C(236, 232, 224) : C(34, 40, 52),
                    active ? C(214, 208, 198) : C(20, 24, 34),
                    active ? (hostileRed ? Red : Accent) : Border, 7f, 5f, 1.2f);
            }

            if (active)
            {
                Image(box, "ActiveNotch", 8f, h - 2.5f, Mathf.Max(14f, w - 16f), 2.5f, hostileRed ? Red : Accent);
            }
            return box;
        }

        // Prototype-faithful `.squad-index-tab` warm-ceramic beveled section header (`prototype_v38_clean.html` lines 1581-1596)
        internal float BuildSquadIndexSectionHeader(RectTransform parent, float x, float y, float w, string squadName, string logoKey, int count)
        {
            const float h = 30f;
            var row = Box(parent, "SquadHdr_" + squadName, x, y, w, h);

            float tabW = Mathf.Clamp(EstimateTextWidth(squadName, 12) + 84f, 148f, Mathf.Min(310f, w - 24f));
            var tab = Chamfer(row, "CeramicIndexTab", 0, 1f, tabW, h - 2f,
                C(238, 236, 230), C(216, 212, 203), C(190, 184, 174), 9f, 0f, 1f).rectTransform;
            Image(tab, "LeftOrangeEdge", 0, 0, 4f, h - 2f, Accent);

            float lx = 10f;
            var lg = !string.IsNullOrEmpty(logoKey) ? ThemeTexture(logoKey) : null;
            if (lg != null)
            {
                RawIcon(tab, "SqCrest", lg, lx, 4f, 20f, 20f, C(28, 25, 23, 235));
                lx += 24f;
            }

            Label(tab, "SqName", squadName, lx, 0, tabW - lx - 34f, h - 2f, 12, C(23, 25, 33), TextAnchor.MiddleLeft, true);
            Label(tab, "SqCnt", count.ToString(), tabW - 34f, 0, 24f, h - 2f, 11, C(194, 65, 12), TextAnchor.MiddleRight, true);

            if (tabW + 10f < w)
                Image(row, "Rule", tabW + 8f, h * 0.5f, w - tabW - 8f, 1f, C(255, 255, 255, 32));

            return h + 6f;
        }

        // Lossless 32-bit RGBA Covenant Ring Emblem (`badge_covenant_ring.png`) + centered `01`~`05` numeral
        internal RectTransform DrawNumberedAffinityBadge(Transform parent, string charId, float x, float y, float size = 34f, bool twoDigits = true)
        {
            if (plugin.Affinity == null || !DollAffinityStore.IsPlayableDollId(charId))
                return null;

            int lv = Mathf.Clamp(plugin.Affinity.GetLevel(charId), 1, 5);
            bool vowed = plugin.Affinity.IsVowed(charId);

            var root = Box(parent, "CovenantRing_" + lv, x, y, size, size);
            var ringTex = ThemeTexture("badge_covenant_ring") ?? V4Texture("badge_covenant_ring_lossless");
            if (ringTex != null)
            {
                RawIcon(root, "Ring", ringTex, 0, 0, size, size,
                    vowed ? new Color(1f, 0.96f, 0.90f, 1f) : Color.white);
            }
            else
            {
                float inset = Mathf.Round(size * 0.16f);
                float coreSz = Mathf.Max(8f, size - inset * 2f);
                Chamfer(root, "FallbackDisc", inset, inset, coreSz, coreSz,
                    C(62, 53, 42, 244), C(28, 24, 20, 246), Gold, coreSz * 0.22f, coreSz * 0.22f, 0.8f);
            }

            string numStr = twoDigits ? lv.ToString("00") : lv.ToString();
            int numFont = Mathf.Max(9, Mathf.RoundToInt(size * (twoDigits ? 0.34f : 0.42f)));
            var numLbl = Label(root, "LvNum", numStr, 0, 0.5f, size, size, numFont,
                C(255, 250, 240), TextAnchor.MiddleCenter, true);
            numLbl.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddCrispOutline(numLbl, new Color(0.14f, 0.08f, 0.04f, 0.92f), 1f);
            return root;
        }
    }
}
