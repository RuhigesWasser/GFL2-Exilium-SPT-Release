using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Utils;

namespace Gfl2.CharacterAppearance.Server
{
    public sealed class EchelonPackGetRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string dollId { get; set; } = "";
    }

    public sealed class EchelonPackDepositRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string dollId { get; set; } = "";
        public string itemId { get; set; } = "";
    }

    public sealed class EchelonPackWithdrawRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string dollId { get; set; } = "";
        public string itemId { get; set; } = "";
    }

    public sealed class EchelonPackConfigRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string dollId { get; set; } = "";
        public string? bagTplId { get; set; }
        public bool? allowAiSelfUse { get; set; }
        public bool? protectPackOnMia { get; set; }
    }

    public sealed class DollPackRaidReport
    {
        public string dollId { get; set; } = "";
        public bool survived { get; set; }
        public string survivingItemsJson { get; set; } = "";
    }

    public sealed class EchelonPackSettleRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string raidId { get; set; } = "";
        public bool commanderExtracted { get; set; }
        public DollPackRaidReport[]? dolls { get; set; }
    }

    public sealed class DollPackRecord
    {
        public string dollKey { get; set; } = "";
        public string bagTplId { get; set; } = "5df8a4d786f77412672a1e3b";
        public bool allowAiSelfUse { get; set; } = true;
        public bool protectPackOnMia { get; set; } = false;
        public string itemsJson { get; set; } = "[]";
    }

    public sealed class DollPackProfileStore
    {
        public int version { get; set; } = 1;
        public Dictionary<string, DollPackRecord> packs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class DollPackItemSummary
    {
        public string id { get; set; } = "";
        public string tpl { get; set; } = "";
        public string name { get; set; } = "";
        public string shortName { get; set; } = "";
        public string category { get; set; } = "other";
        public int width { get; set; } = 1;
        public int height { get; set; } = 1;
        public int stack { get; set; } = 1;
        public double hp { get; set; }
        public double maxHp { get; set; }
        public int ammoCount { get; set; }
        public double weightKg { get; set; }
        public bool fir { get; set; }
    }

    public sealed class DollPackBagOption
    {
        public string tpl { get; set; } = "";
        public string label { get; set; } = "";
        public int width { get; set; }
        public int height { get; set; }
    }

    public sealed partial class EchelonServerService
    {
        private const string PackRootSentinel = "__PACK_ROOT__";
        private static readonly object PackFileGate = new();
        private static readonly Dictionary<string, DollPackProfileStore> PackStoreCache = new(StringComparer.Ordinal);

        private static DollPackProfileStore ClonePackStore(DollPackProfileStore src)
        {
            var copy = new DollPackProfileStore
            {
                version = src.version,
                packs = new Dictionary<string, DollPackRecord>(src.packs?.Count ?? 0, StringComparer.OrdinalIgnoreCase)
            };
            if (src.packs != null)
            {
                foreach (var kv in src.packs)
                {
                    if (kv.Value == null) continue;
                    copy.packs[kv.Key] = new DollPackRecord
                    {
                        dollKey = kv.Value.dollKey,
                        bagTplId = kv.Value.bagTplId,
                        allowAiSelfUse = kv.Value.allowAiSelfUse,
                        protectPackOnMia = kv.Value.protectPackOnMia,
                        itemsJson = kv.Value.itemsJson
                    };
                }
            }
            return copy;
        }
        private readonly ConcurrentDictionary<string, long> settledPackRaidIds = new(StringComparer.Ordinal);

        private static readonly (string Tpl, string Label)[] CuratedPackBags =
        {
            ("5df8a4d786f77412672a1e3b", "6SH118 突击包 (6×7)"),
            ("5ab8ebf186f7742d8b372e80", "SSO Attack 2 (5×7)"),
            ("59e763f286f7742ee57895da", "Pilgrim 徒步包 (5×7)"),
            ("545cdae64bdc2d39198b4568", "Camelbak Tri-Zip (5×6)"),
            ("5b44c6ae86f7742d1627baea", "Beta 2 战斗包 (5×6)")
        };

        private static readonly HashSet<string> MedParentIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "5448f39d4bdc2d0a728b4568", // MedKit
            "5448f3ac4bdc2dce718b4569", // Medical
            "5448f3a14bdc2d27728b4569", // Drugs
            "5448f3a64bdc2d60728b456a"  // Stimulator
        };

        private static string GetPackStorePath(MongoId session)
        {
            string baseDir = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            string dir = System.IO.Path.Combine(baseDir, "state", "packs");
            Directory.CreateDirectory(dir);
            return System.IO.Path.Combine(dir, session.ToString() + ".json");
        }

        private static string NormalizeDollPackKey(string? dollId)
        {
            string slug = ExtractDollSlug(dollId ?? "").Trim().ToLowerInvariant();
            return string.IsNullOrEmpty(slug) ? "default" : slug;
        }

        private DollPackProfileStore LoadPackStoreLocked(MongoId session, bool allowEmptyOnReadError = true)
        {
            string sessionKey = session.ToString();
            if (PackStoreCache.TryGetValue(sessionKey, out var cached))
                return ClonePackStore(cached);
            string path = GetPackStorePath(session);
            try
            {
                string raw = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<DollPackProfileStore>(raw) ?? new DollPackProfileStore();
                PackStoreCache[sessionKey] = parsed;
                return ClonePackStore(parsed);
            }
            catch (FileNotFoundException)
            {
                // Do not negative-cache a missing file; populate PackStoreCache on first successful save.
                return new DollPackProfileStore();
            }
            catch (DirectoryNotFoundException)
            {
                return new DollPackProfileStore();
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] Failed reading pack store {path}: {e.Message}");
                if (!allowEmptyOnReadError) throw;
                return new DollPackProfileStore();
            }
        }

        private void SavePackStoreLocked(MongoId session, DollPackProfileStore store)
        {
            string path = GetPackStorePath(session);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(store));
            File.Move(tmp, path, true);
            PackStoreCache[session.ToString()] = ClonePackStore(store);
        }

        private DollPackRecord GetOrCreatePackRecordLocked(DollPackProfileStore store, string dollKey)
        {
            if (!store.packs.TryGetValue(dollKey, out var rec) || rec == null)
            {
                rec = new DollPackRecord
                {
                    dollKey = dollKey,
                    bagTplId = PickFirstValidTemplate(PreferredBackpacks) ?? "5df8a4d786f77412672a1e3b",
                    allowAiSelfUse = true,
                    protectPackOnMia = false,
                    itemsJson = "[]"
                };
                store.packs[dollKey] = rec;
            }
            if (string.IsNullOrWhiteSpace(rec.bagTplId) || !templates.Items.ContainsKey(new MongoId(rec.bagTplId)))
                rec.bagTplId = PickFirstValidTemplate(PreferredBackpacks) ?? "5df8a4d786f77412672a1e3b";
            return rec;
        }

        private List<Item> DeserializePackItems(string? itemsJson)
        {
            if (string.IsNullOrWhiteSpace(itemsJson) || itemsJson.Trim() == "[]")
                return new List<Item>();
            try
            {
                var list = jsonUtil.Deserialize<List<Item>>(itemsJson);
                if (list == null) return new List<Item>();
                return list.Where(i => i != null && templates.Items.ContainsKey(i.Template)).ToList();
            }
            catch
            {
                return new List<Item>();
            }
        }

        private void GetGridDimensions(string tplId, out int gw, out int gh, out string gridName)
        {
            gw = 6;
            gh = 7;
            gridName = "main";
            if (!string.IsNullOrEmpty(tplId) && templates.Items.TryGetValue(new MongoId(tplId), out var tpl) &&
                tpl.Properties?.Grids != null)
            {
                var g = tpl.Properties.Grids.FirstOrDefault(x => !string.IsNullOrEmpty(x?.Name));
                if (g != null)
                {
                    gw = Math.Max(1, g.Properties?.CellsH ?? 6);
                    gh = Math.Max(1, g.Properties?.CellsV ?? 7);
                    gridName = g.Name ?? "main";
                }
            }
        }

        private void GetItemCellSize(Item item, out int w, out int h)
        {
            w = 1;
            h = 1;
            if (item != null && templates.Items.TryGetValue(item.Template, out var tpl))
            {
                w = Math.Max(1, tpl.Properties?.Width ?? 1);
                h = Math.Max(1, tpl.Properties?.Height ?? 1);
            }
        }

        private bool[,] BuildOccupancyMap(IEnumerable<Item> containerChildren, int gw, int gh)
        {
            var occ = new bool[gw, gh];
            foreach (var it in containerChildren)
            {
                if (it == null) continue;
                GetItemCellSize(it, out int iw, out int ih);
                int x = 0, y = 0;
                bool vertical = false;
                if (ItemPlacement.Unwrap(it) is ItemLocation loc)
                {
                    x = (int)(loc.X ?? 0);
                    y = (int)(loc.Y ?? 0);
                    vertical = loc.R == ItemRotation.Vertical;
                }
                int ew = vertical ? ih : iw;
                int eh = vertical ? iw : ih;
                for (int dy = 0; dy < eh; dy++)
                {
                    for (int dx = 0; dx < ew; dx++)
                    {
                        int cx = x + dx;
                        int cy = y + dy;
                        if (cx >= 0 && cx < gw && cy >= 0 && cy < gh)
                            occ[cx, cy] = true;
                    }
                }
            }
            return occ;
        }

        private static bool TryFindFreeSlotInMap(bool[,] occ, int gw, int gh, int iw, int ih, out int outX, out int outY, out ItemRotation outRot)
        {
            outX = 0;
            outY = 0;
            outRot = ItemRotation.Horizontal;

            bool CanPlace(int x, int y, int w, int h)
            {
                if (x + w > gw || y + h > gh) return false;
                for (int dy = 0; dy < h; dy++)
                    for (int dx = 0; dx < w; dx++)
                        if (occ[x + dx, y + dy]) return false;
                return true;
            }

            void Mark(int x, int y, int w, int h)
            {
                for (int dy = 0; dy < h; dy++)
                    for (int dx = 0; dx < w; dx++)
                        occ[x + dx, y + dy] = true;
            }

            for (int y = 0; y < gh; y++)
            {
                for (int x = 0; x < gw; x++)
                {
                    if (CanPlace(x, y, iw, ih))
                    {
                        Mark(x, y, iw, ih);
                        outX = x;
                        outY = y;
                        outRot = ItemRotation.Horizontal;
                        return true;
                    }
                    if (iw != ih && CanPlace(x, y, ih, iw))
                    {
                        Mark(x, y, ih, iw);
                        outX = x;
                        outY = y;
                        outRot = ItemRotation.Vertical;
                        return true;
                    }
                }
            }
            return false;
        }

        private string ClassifyTemplateCategory(MongoId tplId)
        {
            if (!templates.Items.TryGetValue(tplId, out var tpl)) return "other";
            string parent = tpl.Parent.ToString();
            if (string.Equals(parent, "5448f3a64bdc2d60728b456a", StringComparison.OrdinalIgnoreCase)) return "stim";
            if (MedParentIds.Contains(parent)) return "med";
            if (string.Equals(parent, "5485a8684bdc2da71d8b4567", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parent, "543be5cb4bdc2deb348b4568", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parent, "5448bc234bdc2d3c308b4569", StringComparison.OrdinalIgnoreCase))
                return "ammo";
            if (string.Equals(parent, "543be6564bdc2df4348b4568", StringComparison.OrdinalIgnoreCase)) return "grenade";
            if (string.Equals(parent, "5448e8d04bdc2ddf718b4569", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parent, "5448e8d64bdc2dce718b4568", StringComparison.OrdinalIgnoreCase))
                return "food";
            return "other";
        }

        private object BuildPackPayloadObject(DollPackRecord rec)
        {
            GetGridDimensions(rec.bagTplId, out int gw, out int gh, out _);
            var allItems = DeserializePackItems(rec.itemsJson);
            var roots = allItems.Where(i => string.Equals(i.ParentId, PackRootSentinel, StringComparison.Ordinal)).ToList();
            var childrenByParent = allItems
                .Where(i => !string.IsNullOrEmpty(i.ParentId))
                .GroupBy(i => i.ParentId!)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            int usedCells = 0;
            double totalWeight = 0.0;
            var summaries = new List<DollPackItemSummary>(roots.Count);

            foreach (var r in roots)
            {
                GetItemCellSize(r, out int iw, out int ih);
                usedCells += iw * ih;
                int stack = Math.Max(1, (int)(r.Upd?.StackObjectsCount ?? 1));
                double weight = 0.0;
                double maxHp = 0.0;
                double hp = 0.0;
                int ammoCount = 0;
                string name = ResolveItemShortName(r.Template);
                string shortName = name;

                if (templates.Items.TryGetValue(r.Template, out var tpl) && tpl?.Properties is { } properties)
                {
                    if (!string.IsNullOrWhiteSpace(properties.Name)) name = properties.Name;
                    if (!string.IsNullOrWhiteSpace(properties.ShortName)) shortName = properties.ShortName;
                    weight = properties.Weight * stack;
                    if (properties.MaxHpResource.HasValue && properties.MaxHpResource.Value > 0)
                    {
                        maxHp = properties.MaxHpResource.Value;
                        hp = r.Upd?.MedKit?.HpResource ?? maxHp;
                    }
                    else if (properties.MaxResource.HasValue && properties.MaxResource.Value > 0)
                    {
                        maxHp = properties.MaxResource.Value;
                        hp = r.Upd?.FoodDrink?.HpPercent ?? r.Upd?.Resource?.Value ?? maxHp;
                    }
                }

                if (childrenByParent.TryGetValue(r.Id.ToString(), out var kids))
                {
                    foreach (var k in kids)
                    {
                        int ks = Math.Max(1, (int)(k.Upd?.StackObjectsCount ?? 1));
                        if (string.Equals(k.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase))
                            ammoCount += ks;
                        if (templates.Items.TryGetValue(k.Template, out var kt))
                            weight += (kt.Properties?.Weight ?? 0.0) * ks;
                    }
                }

                totalWeight += weight;
                summaries.Add(new DollPackItemSummary
                {
                    id = r.Id.ToString(),
                    tpl = r.Template.ToString(),
                    name = name,
                    shortName = shortName,
                    category = ClassifyTemplateCategory(r.Template),
                    width = iw,
                    height = ih,
                    stack = stack,
                    hp = Math.Round(hp, 1),
                    maxHp = Math.Round(maxHp, 1),
                    ammoCount = ammoCount,
                    weightKg = Math.Round(weight, 2),
                    fir = r.Upd?.SpawnedInSession == true
                });
            }

            var bagOptions = new List<DollPackBagOption>(CuratedPackBags.Length);
            foreach (var (tpl, label) in CuratedPackBags)
            {
                if (!templates.Items.ContainsKey(new MongoId(tpl))) continue;
                GetGridDimensions(tpl, out int bw, out int bh, out _);
                bagOptions.Add(new DollPackBagOption { tpl = tpl, label = label, width = bw, height = bh });
            }

            return new
            {
                protocol = 1,
                ok = true,
                dollKey = rec.dollKey,
                bagTplId = rec.bagTplId,
                bagName = ResolveItemShortName(new MongoId(rec.bagTplId)),
                gridW = gw,
                gridH = gh,
                usedCells,
                totalCells = gw * gh,
                totalWeightKg = Math.Round(totalWeight, 2),
                allowAiSelfUse = rec.allowAiSelfUse,
                protectPackOnMia = rec.protectPackOnMia,
                items = summaries.ToArray(),
                bagOptions = bagOptions.ToArray()
            };
        }

        private string? ResolveConfiguredBagTpl(MongoId session, string? dollId)
        {
            string key = NormalizeDollPackKey(dollId);
            lock (PackFileGate)
            {
                var store = LoadPackStoreLocked(session);
                if (store.packs.TryGetValue(key, out var rec) && rec != null &&
                    !string.IsNullOrWhiteSpace(rec.bagTplId) &&
                    templates.Items.ContainsKey(new MongoId(rec.bagTplId)))
                {
                    return rec.bagTplId;
                }
            }
            return null;
        }

        private void InjectPersistentDollPack(
            MongoId session,
            string? dollId,
            List<Item> botItems,
            string eqId,
            out string[] persistentItemIds,
            out bool allowAiSelfUse)
        {
            persistentItemIds = Array.Empty<string>();
            allowAiSelfUse = true;

            string key = NormalizeDollPackKey(dollId);
            DollPackRecord? rec;
            lock (PackFileGate)
            {
                var store = LoadPackStoreLocked(session);
                store.packs.TryGetValue(key, out rec);
            }
            if (rec == null) return;
            allowAiSelfUse = rec.allowAiSelfUse;

            var stored = DeserializePackItems(rec.itemsJson);
            if (stored.Count == 0) return;

            var bp = botItems.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "Backpack");
            if (bp == null) return;

            GetGridDimensions(bp.Template.ToString(), out int gw, out int gh, out string gridName);
            var existingInBp = botItems.Where(i => i.ParentId == bp.Id.ToString() && i.SlotId == gridName).ToList();
            var occ = BuildOccupancyMap(existingInBp, gw, gh);

            var roots = stored.Where(i => string.Equals(i.ParentId, PackRootSentinel, StringComparison.Ordinal)).ToList();
            var injectedIds = new List<string>(stored.Count);

            foreach (var root in roots)
            {
                GetItemCellSize(root, out int iw, out int ih);
                if (!TryFindFreeSlotInMap(occ, gw, gh, iw, ih, out int fx, out int fy, out var rot))
                    continue;

                var subtree = CloneSubtreeInPlaceView(stored, root.Id.ToString());
                if (subtree.Count == 0) continue;

                var idMap = subtree.ToDictionary(x => x.Id.ToString(), _ => new MongoId(), StringComparer.Ordinal);
                foreach (var src in subtree)
                {
                    var clone = src with { Id = idMap[src.Id.ToString()] };
                    if (src.Id == root.Id)
                    {
                        clone.ParentId = bp.Id.ToString();
                        clone.SlotId = gridName;
                        clone.Location = ItemPlacement.Wrap(new ItemLocation { X = fx, Y = fy, R = rot, IsSearched = true });
                    }
                    else if (!string.IsNullOrEmpty(src.ParentId) && idMap.TryGetValue(src.ParentId, out var np))
                    {
                        clone.ParentId = np.ToString();
                    }
                    botItems.Add(clone);
                    injectedIds.Add(clone.Id.ToString());
                }
            }

            persistentItemIds = injectedIds.ToArray();
        }

        public string GetDollPack(MongoId session, EchelonPackGetRequest request)
        {
            try
            {
                string key = NormalizeDollPackKey(request?.dollId);
                lock (PackFileGate)
                {
                    var store = LoadPackStoreLocked(session);
                    var rec = GetOrCreatePackRecordLocked(store, key);
                    return JsonSerializer.Serialize(BuildPackPayloadObject(rec));
                }
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] GetDollPack failed: {e.Message}");
                return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        public string DepositToDollPack(MongoId session, EchelonPackDepositRequest request)
        {
            try
            {
                string key = NormalizeDollPackKey(request?.dollId);
                string itemId = request?.itemId?.Trim() ?? "";
                if (string.IsNullOrEmpty(itemId))
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "无效物品 ID" });

                var profile = GetRealPlayerProfile(session);
                var inv = profile?.CharacterData?.PmcData?.Inventory;
                if (inv?.Items == null || inv.Stash == null)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "未读取到指挥官仓库" });

                string stashRootId = inv.Stash.Value.ToString();
                var byId = inv.Items.Where(i => i != null).ToDictionary(i => i.Id.ToString(), i => i, StringComparer.Ordinal);
                if (!byId.TryGetValue(itemId, out var target) || target == null)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "仓库中未找到该物品（可能已移动）" });

                // Verify target is inside Stash (not equipped on PMC!)
                bool inStash = false;
                string? cur = target.ParentId;
                int guard = 0;
                while (!string.IsNullOrEmpty(cur) && guard++ < 24)
                {
                    if (string.Equals(cur, stashRootId, StringComparison.Ordinal)) { inStash = true; break; }
                    if (!byId.TryGetValue(cur, out var p) || p == null) break;
                    cur = p.ParentId;
                }
                if (!inStash)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "仅允许从指挥官仓库存入物品" });

                var subtree = CloneSubtreeInPlaceView(inv.Items, itemId);
                if (subtree.Count == 0)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "物品子树读取失败" });

                // Reject deeply nested containers (cases/backpacks with items inside); loaded mags & gun mods are allowed
                bool isMagOrWeapon = templates.Items.TryGetValue(target.Template, out var tTpl) &&
                                     (string.Equals(tTpl.Parent.ToString(), "5448bc234bdc2d3c308b4569", StringComparison.OrdinalIgnoreCase) ||
                                      tTpl.Properties?.Grids == null || !tTpl.Properties.Grids.Any());
                if (!isMagOrWeapon && subtree.Count > 1)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "请先清空容器内部物品后再存入人形携行包" });

                lock (PackFileGate)
                {
                    var store = LoadPackStoreLocked(session, allowEmptyOnReadError: false);
                    var rec = GetOrCreatePackRecordLocked(store, key);
                    var existing = DeserializePackItems(rec.itemsJson);
                    var existingRoots = existing.Where(i => string.Equals(i.ParentId, PackRootSentinel, StringComparison.Ordinal)).ToList();

                    GetGridDimensions(rec.bagTplId, out int gw, out int gh, out _);
                    var occ = BuildOccupancyMap(existingRoots, gw, gh);
                    GetItemCellSize(target, out int iw, out int ih);
                    if (!TryFindFreeSlotInMap(occ, gw, gh, iw, ih, out int fx, out int fy, out var rot))
                        return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "人形携行包剩余空间不足" });

                    // Atomically remove subtree from PMC Stash and append into DollPackRecord
                    var removeSet = new HashSet<string>(subtree.Select(x => x.Id.ToString()), StringComparer.Ordinal);
                    inv.Items.RemoveAll(i => i != null && removeSet.Contains(i.Id.ToString()));

                    foreach (var src in subtree)
                    {
                        var copy = src with { };
                        if (copy.Id == target.Id)
                        {
                            copy.ParentId = PackRootSentinel;
                            copy.SlotId = "main";
                            copy.Location = ItemPlacement.Wrap(new ItemLocation { X = fx, Y = fy, R = rot, IsSearched = true });
                        }
                        existing.Add(copy);
                    }

                    rec.itemsJson = jsonUtil.Serialize(existing) ?? "[]";
                    SavePackStoreLocked(session, store);
                    FlushPlayerProfileBestEffort(session);
                    return JsonSerializer.Serialize(new { protocol = 1, ok = true, pack = BuildPackPayloadObject(rec) });
                }
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] DepositToDollPack failed: {e.Message}");
                return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        public string WithdrawFromDollPack(MongoId session, EchelonPackWithdrawRequest request)
        {
            try
            {
                string key = NormalizeDollPackKey(request?.dollId);
                string itemId = request?.itemId?.Trim() ?? "";
                if (string.IsNullOrEmpty(itemId))
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "无效物品 ID" });

                var profile = GetRealPlayerProfile(session);
                var inv = profile?.CharacterData?.PmcData?.Inventory;
                if (inv?.Items == null || inv.Stash == null)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "未读取到指挥官仓库" });

                string stashRootId = inv.Stash.Value.ToString();
                var stashRootItem = inv.Items.FirstOrDefault(i => i != null && i.Id.ToString() == stashRootId);
                int stashW = 10, stashH = 68;
                if (stashRootItem != null && templates.Items.TryGetValue(stashRootItem.Template, out var sTpl) &&
                    sTpl.Properties?.Grids != null)
                {
                    var g = sTpl.Properties.Grids.FirstOrDefault();
                    if (g != null)
                    {
                        stashW = Math.Max(10, g.Properties?.CellsH ?? 10);
                        stashH = Math.Max(28, g.Properties?.CellsV ?? 68);
                    }
                }

                lock (PackFileGate)
                {
                    var store = LoadPackStoreLocked(session, allowEmptyOnReadError: false);
                    var rec = GetOrCreatePackRecordLocked(store, key);
                    var existing = DeserializePackItems(rec.itemsJson);
                    var target = existing.FirstOrDefault(i => i.Id.ToString() == itemId && string.Equals(i.ParentId, PackRootSentinel, StringComparison.Ordinal));
                    if (target == null)
                        return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "携行包中未找到该物品" });

                    var subtree = CloneSubtreeInPlaceView(existing, itemId);
                    var stashTopItems = inv.Items.Where(i => i != null && i.ParentId == stashRootId && i.SlotId == "hideout").ToList();
                    var occ = BuildOccupancyMap(stashTopItems, stashW, stashH);
                    GetItemCellSize(target, out int iw, out int ih);
                    if (!TryFindFreeSlotInMap(occ, stashW, stashH, iw, ih, out int sx, out int sy, out var srot))
                        return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "指挥官仓库剩余空间不足，请先整理仓库" });

                    // Atomically remove from DollPackRecord & move to PMC Stash
                    var removeSet = new HashSet<string>(subtree.Select(x => x.Id.ToString()), StringComparer.Ordinal);
                    existing.RemoveAll(i => removeSet.Contains(i.Id.ToString()));

                    var placedSubtree = new List<Item>(subtree.Count);
                    foreach (var src in subtree)
                    {
                        var moved = src with { };
                        if (moved.Id == target.Id)
                        {
                            moved.ParentId = stashRootId;
                            moved.SlotId = "hideout";
                            moved.Location = ItemPlacement.Wrap(new ItemLocation { X = sx, Y = sy, R = srot, IsSearched = true });
                        }
                        inv.Items.Add(moved);
                        placedSubtree.Add(moved);
                    }

                    rec.itemsJson = jsonUtil.Serialize(existing) ?? "[]";
                    SavePackStoreLocked(session, store);
                    FlushPlayerProfileBestEffort(session);
                    string placedJson = jsonUtil.Serialize(placedSubtree) ?? "[]";
                    return JsonSerializer.Serialize(new
                    {
                        protocol = 1,
                        ok = true,
                        placedX = sx,
                        placedY = sy,
                        placedR = srot == ItemRotation.Vertical ? 1 : 0,
                        itemsJson = placedJson,
                        pack = BuildPackPayloadObject(rec)
                    });
                }
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] WithdrawFromDollPack failed: {e.Message}");
                return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        public string SetDollPackConfig(MongoId session, EchelonPackConfigRequest request)
        {
            try
            {
                string key = NormalizeDollPackKey(request?.dollId);
                lock (PackFileGate)
                {
                    var store = LoadPackStoreLocked(session, allowEmptyOnReadError: false);
                    var rec = GetOrCreatePackRecordLocked(store, key);

                    if (!string.IsNullOrWhiteSpace(request?.bagTplId) &&
                        !string.Equals(request.bagTplId, rec.bagTplId, StringComparison.OrdinalIgnoreCase))
                    {
                        string nextTpl = request.bagTplId.Trim();
                        if (!templates.Items.ContainsKey(new MongoId(nextTpl)))
                            return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "无效背包模板" });

                        var items = DeserializePackItems(rec.itemsJson);
                        if (!TryRepackIntoBag(items, nextTpl, out var repacked))
                            return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "现有物资超出目标背包容量，请先取出部分物品" });

                        rec.bagTplId = nextTpl;
                        rec.itemsJson = jsonUtil.Serialize(repacked) ?? "[]";
                    }

                    if (request?.allowAiSelfUse.HasValue == true)
                        rec.allowAiSelfUse = request.allowAiSelfUse.Value;
                    if (request?.protectPackOnMia.HasValue == true)
                        rec.protectPackOnMia = request.protectPackOnMia.Value;

                    SavePackStoreLocked(session, store);
                    return JsonSerializer.Serialize(new { protocol = 1, ok = true, pack = BuildPackPayloadObject(rec) });
                }
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] SetDollPackConfig failed: {e.Message}");
                return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        private bool TryRepackIntoBag(List<Item> allItems, string bagTplId, out List<Item> repacked)
        {
            repacked = new List<Item>(allItems.Count);
            GetGridDimensions(bagTplId, out int gw, out int gh, out _);
            var occ = new bool[gw, gh];
            var roots = allItems.Where(i => string.Equals(i.ParentId, PackRootSentinel, StringComparison.Ordinal)).ToList();

            foreach (var r in roots)
            {
                GetItemCellSize(r, out int iw, out int ih);
                if (!TryFindFreeSlotInMap(occ, gw, gh, iw, ih, out int fx, out int fy, out var rot))
                    return false;
                var sub = CloneSubtreeInPlaceView(allItems, r.Id.ToString());
                foreach (var s in sub)
                {
                    var copy = s with { };
                    if (copy.Id == r.Id)
                    {
                        copy.ParentId = PackRootSentinel;
                        copy.SlotId = "main";
                        copy.Location = ItemPlacement.Wrap(new ItemLocation { X = fx, Y = fy, R = rot, IsSearched = true });
                    }
                    repacked.Add(copy);
                }
            }
            return true;
        }

        public string SettleDollPacks(MongoId session, EchelonPackSettleRequest request)
        {
            try
            {
                if (request == null || request.dolls == null || request.dolls.Length == 0)
                    return JsonSerializer.Serialize(new { protocol = 1, ok = true, updated = 0 });

                if (!string.IsNullOrWhiteSpace(request.raidId))
                {
                    string dedupKey = session + ":" + request.raidId;
                    if (!settledPackRaidIds.TryAdd(dedupKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
                        return JsonSerializer.Serialize(new { protocol = 1, ok = true, duplicate = true, updated = 0 });
                }

                int updated = 0;
                lock (PackFileGate)
                {
                    var store = LoadPackStoreLocked(session, allowEmptyOnReadError: false);
                    foreach (var d in request.dolls)
                    {
                        if (d == null || string.IsNullOrWhiteSpace(d.dollId)) continue;
                        string key = NormalizeDollPackKey(d.dollId);
                        if (!store.packs.TryGetValue(key, out var rec) || rec == null) continue;

                        if (request.commanderExtracted && d.survived)
                        {
                            var surviving = DeserializePackItems(d.survivingItemsJson);
                            var remapped = RemapSurvivingFlatItemsToPackRoots(surviving, rec.bagTplId);
                            rec.itemsJson = jsonUtil.Serialize(remapped) ?? "[]";
                            updated++;
                        }
                        else if (!rec.protectPackOnMia)
                        {
                            // Hardcore Tarkov economy: KIA or failed raid loses deployed pack contents
                            rec.itemsJson = "[]";
                            updated++;
                        }
                    }
                    if (updated > 0)
                        SavePackStoreLocked(session, store);
                }

                log.Info($"[GFL2-Pack] Settled persistent packs for {updated} doll(s) (extracted={request.commanderExtracted}).");
                return JsonSerializer.Serialize(new { protocol = 1, ok = true, updated });
            }
            catch (Exception e)
            {
                log.Error($"[GFL2-Pack] SettleDollPacks failed: {e}");
                return JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        private void FlushPlayerProfileBestEffort(MongoId session)
        {
            try
            {
                _ = saves.SaveProfileAsync(session);
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Pack] Non-fatal SaveProfileAsync warning: {e.Message}");
            }
        }

        private List<Item> RemapSurvivingFlatItemsToPackRoots(List<Item> rawFlat, string bagTplId)
        {
            if (rawFlat == null || rawFlat.Count == 0) return new List<Item>();
            var idSet = new HashSet<string>(rawFlat.Select(i => i.Id.ToString()), StringComparer.Ordinal);
            var idMap = rawFlat.ToDictionary(i => i.Id.ToString(), _ => new MongoId(), StringComparer.Ordinal);

            var normalized = new List<Item>(rawFlat.Count);
            foreach (var src in rawFlat)
            {
                var copy = src with { Id = idMap[src.Id.ToString()] };
                if (!string.IsNullOrEmpty(src.ParentId) && idSet.Contains(src.ParentId))
                {
                    copy.ParentId = idMap[src.ParentId].ToString();
                }
                else
                {
                    copy.ParentId = PackRootSentinel;
                    copy.SlotId = "main";
                }
                normalized.Add(copy);
            }

            return TryRepackIntoBag(normalized, bagTplId, out var repacked) ? repacked : normalized;
        }
    }
}
