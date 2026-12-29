using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
#pragma warning disable 0649

namespace Gfl2.CharacterAppearance.Server
{
    public sealed partial class EchelonServerService
    {

        public string CapturePlayerCurrentLoadout(MongoId session, EchelonCaptureRequest request)
        {
            try
            {
                var profile = GetRealPlayerProfile(session);
                var pmc = profile?.CharacterData?.PmcData;
                var inv = pmc?.Inventory;
                if (inv?.Items == null || inv.Equipment == null)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "未读取到指挥官当前档案装备" });

                string eqId = inv.Equipment.Value.ToString();
                var all = inv.Items.Where(i => i != null && templates.Items.ContainsKey(i.Template)).ToList();
                string kind = string.Equals(request?.kind, "kit", StringComparison.OrdinalIgnoreCase) ? "kit" : "weapon";

                if (kind == "weapon")
                {
                    var wRoot = all.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "FirstPrimaryWeapon")
                             ?? all.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "SecondPrimaryWeapon");
                    if (wRoot == null)
                        return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "当前主武器栏为空，请先在【装备】页穿戴一把主武器后再录入" });

                    var cloned = CloneSubtreeForSlot(all, wRoot.Id.ToString(), "__EQ_ROOT__", "FirstPrimaryWeapon");
                    if (cloned == null || cloned.Count == 0)
                        return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "主武器配件树读取失败" });

                    // Strip loose ammo stacks inside magazine so PopulateMatchingMagazinesAndAmmo fills clean top AP rounds
                    var mag = cloned.FirstOrDefault(i => i.SlotId == "mod_magazine");
                    if (mag != null)
                        RemoveChildrenRecursive(cloned, mag.Id.ToString());
                    RemoveSlotSubtree(cloned, cloned[0].Id.ToString(), "patron_in_weapon");

                    string wName = ResolveItemShortName(wRoot.Template);
                    int modCount = Math.Max(0, cloned.Count - 1);
                    string summary = modCount > 0 ? $"{wName}（含 {modCount} 件改装件）" : wName;
                    string snapJson = jsonUtil.Serialize(cloned) ?? "";
                    return System.Text.Json.JsonSerializer.Serialize(new
                    {
                        protocol = 1,
                        kind = "weapon",
                        summary,
                        modCount,
                        tplIds = new[] { wRoot.Template.ToString() },
                        itemsJson = snapJson
                    });
                }
                else
                {
                    var eqRoot = all.FirstOrDefault(i => i.Id.ToString() == eqId);
                    if (eqRoot == null)
                        return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "未找到指挥官装备根节点" });

                    var allowedTopSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster",
                        "ArmorVest", "TacticalVest", "Headwear", "Earpiece", "FaceCover", "Eyewear"
                    };

                    var collected = new List<Item> { eqRoot with { ParentId = null, SlotId = null, Location = null } };
                    var summaryParts = new List<string>();
                    var summaryTplIds = new List<string>();

                    foreach (var top in all.Where(i => i.ParentId == eqId && i.SlotId != null && allowedTopSlots.Contains(i.SlotId)))
                    {
                        var sub = CloneSubtreeForSlot(all, top.Id.ToString(), eqRoot.Id.ToString(), top.SlotId!);
                        if (sub == null || sub.Count == 0) continue;

                        if (string.Equals(top.SlotId, "TacticalVest", StringComparison.OrdinalIgnoreCase) &&
                            templates.Items.TryGetValue(top.Template, out var rTpl) && rTpl.Properties?.Grids != null)
                        {
                            var gNames = new HashSet<string>(rTpl.Properties.Grids.Select(g => g.Name ?? "").Where(n => n.Length > 0), StringComparer.Ordinal);
                            RemoveGridChildrenRecursive(sub, sub[0].Id.ToString(), gNames);
                        }
                        collected.AddRange(sub);

                        if (top.SlotId == "FirstPrimaryWeapon" || top.SlotId == "ArmorVest" || top.SlotId == "TacticalVest" || top.SlotId == "Headwear")
                        {
                            summaryParts.Add(ResolveItemShortName(top.Template));
                            summaryTplIds.Add(top.Template.ToString());
                        }
                    }

                    if (collected.Count <= 1)
                        return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "当前身上未穿戴可录入的武器或护甲装具" });

                    string summary = summaryParts.Count > 0 ? string.Join(" + ", summaryParts.Take(3)) : "指挥官作战装具快照";
                    string snapJson = jsonUtil.Serialize(collected) ?? "";
                    return System.Text.Json.JsonSerializer.Serialize(new
                    {
                        protocol = 1,
                        kind = "kit",
                        summary,
                        tplIds = summaryTplIds.Take(3).ToArray(),
                        itemsJson = snapJson
                    });
                }
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Echelon] CapturePlayerCurrentLoadout failed: {e.Message}");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = e.Message });
            }
        }

        public string ListPlayerBuilds(MongoId session)
        {
            try
            {
                var profile = GetRealPlayerProfile(session);
                var builds = profile?.UserBuildData;
                var list = new List<EchelonBuildSummary>();
                if (builds?.WeaponBuilds != null)
                {
                    foreach (var wb in builds.WeaponBuilds)
                    {
                        if (wb == null || string.IsNullOrWhiteSpace(wb.Name)) continue;
                        list.Add(new EchelonBuildSummary { id = wb.Id.ToString(), name = wb.Name, kind = "weapon" });
                    }
                }
                if (builds?.EquipmentBuilds != null)
                {
                    foreach (var eb in builds.EquipmentBuilds)
                    {
                        if (eb == null || string.IsNullOrWhiteSpace(eb.Name)) continue;
                        list.Add(new EchelonBuildSummary { id = eb.Id.ToString(), name = eb.Name, kind = "equipment" });
                    }
                }
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, builds = list.ToArray() });
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Echelon] Failed to list player builds: {e.Message}");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = e.Message, builds = Array.Empty<EchelonBuildSummary>() });
            }
        }

        private static string LootReturnMessage(EchelonSettleRequest request, int rootCount)
        {
            if (request.englishMail)
            {
                var carriers = string.Join(", ", (request.escortNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)));
                string squad = carriers.Length == 0 ? "your squad" : carriers;
                string items = rootCount == 1 ? "1 item" : $"{rootCount} items";
                return $"[Elmo · Refit Room] Commander, I've checked in the supplies brought back by {squad}. You'll find {items} attached. — Mayling";
            }
            string names = request.escortNames != null && request.escortNames.Length > 0
                ? string.Join("、", request.escortNames.Where(n => !string.IsNullOrWhiteSpace(n)))
                : "外勤小队";
            return $"【艾莫号·整备室】指挥官，外勤小队（{names}）携行的 {rootCount} 件物资，美玲已经帮您清点入库啦，请查收附件~";
        }

        // A top-level item may still reference the carrier's bag, which is not
        // being returned. A parent present in this batch must survive validation.
        private List<Item> SelectLootAttachments(List<Item> parsed)
        {
            var db = templates.Items;
            var present = new HashSet<string>(StringComparer.Ordinal);
            var hadChildren = new HashSet<string>(StringComparer.Ordinal);
            var unique = new Dictionary<string, Item>(StringComparer.Ordinal);
            foreach (var item in parsed)
            {
                if (item == null) continue;
                string id = item.Id.ToString();
                present.Add(id);
                if (!string.IsNullOrEmpty(item.ParentId)) hadChildren.Add(item.ParentId);
                if (db.ContainsKey(item.Template)) unique.TryAdd(id, item);
            }

            // Each ID has one parent. Walk from external roots so cycles and the
            // descendants of discarded items can never turn into new rewards.
            var children = unique.Values.ToLookup(it => it.ParentId ?? "", StringComparer.Ordinal);
            var roots = unique.Values.Where(it => string.IsNullOrEmpty(it.ParentId) || !present.Contains(it.ParentId));
            var pending = new Stack<Item>(roots.Reverse());
            var accepted = new List<Item>(unique.Count);
            var next = new List<Item>();
            while (pending.TryPop(out var parent))
            {
                string parentId = parent.Id.ToString();
                var template = db[parent.Template];
                var props = template?.Properties;
                HashSet<string>? occupied = null;
                next.Clear();
                foreach (var child in children[parentId])
                {
                    // SPT treats these as mail roots even when a parent is set.
                    string? slot = child.SlotId;
                    if (string.IsNullOrWhiteSpace(slot) || slot == "hideout") continue;
                    // Grids and indexed ammo stacks can share a name. Only a
                    // single attachment slot on this exact parent is exclusive.
                    if (child.Location == null
                        && props?.Slots?.Any(s => s?.Name == slot && s.IsPatronSlot != true
                            && !(s.MaxCount > 1) && !(s.Properties?.MaxStackCount > 1)) == true
                        && props.Grids?.Any(g => g?.Name == slot) != true
                        && props.Cartridges?.Any(c => c?.Name == slot) != true
                        && props.StackSlots?.Any(s => s?.Name == slot) != true)
                    {
                        occupied ??= new HashSet<string>(StringComparer.Ordinal);
                        if (!occupied.Add(slot)) continue;
                    }
                    next.Add(child);
                }
                // The native mailer fills empty ammo boxes. Never have it
                // regenerate a stack we just rejected.
                if (next.Count == 0 && hadChildren.Contains(parentId)
                    && template?.Parent == SPTarkov.Server.Core.Models.Enums.BaseClasses.AMMO_BOX) continue;
                accepted.Add(parent);
                // Return each parent first, keeping the original sibling order.
                for (int i = next.Count - 1; i >= 0; --i) pending.Push(next[i]);
            }
            return accepted;
        }

        public string SettleCarriedLoot(MongoId session, EchelonSettleRequest request)
        {
            try
            {
                if (request == null || string.IsNullOrWhiteSpace(request.itemsJson))
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, count = 0 });

                // Do not consume the raid on a decoding error. Once delivery
                // begins the server may have committed the mail even if it throws.
                var parsed = jsonUtil.Deserialize<List<Item>>(request.itemsJson);
                if (parsed == null)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "Invalid items", count = 0 });
                var validItems = SelectLootAttachments(parsed);
                PruneSettledRaids();
                if (!string.IsNullOrWhiteSpace(request.raidId))
                {
                    string dedupKey = session + ":" + request.raidId;
                    if (!settledRaidIds.TryAdd(dedupKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
                        return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, count = 0, duplicate = true });
                }

                if (validItems.Count == 0)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, count = 0 });

                var idMap = new Dictionary<string, MongoId>(StringComparer.Ordinal);
                foreach (var it in validItems)
                    idMap[it.Id.ToString()] = new MongoId();

                var remapped = new List<Item>(validItems.Count);
                int rootCount = 0;
                foreach (var src in validItems)
                {
                    var clone = src with { Id = idMap[src.Id.ToString()] };
                    if (!string.IsNullOrEmpty(src.ParentId) && idMap.TryGetValue(src.ParentId, out var newParent))
                    {
                        clone.ParentId = newParent.ToString();
                    }
                    else
                    {
                        clone.ParentId = null;
                        clone.SlotId = null;
                        clone.Location = null;
                        rootCount++;
                    }
                    remapped.Add(clone);
                }

                if (remapped.Count == 0 || rootCount == 0)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, count = 0 });

                mailService.SendSystemMessageToPlayer(session, LootReturnMessage(request, rootCount), remapped, 604800L);
                log.Info($"[GFL2-Echelon] Delivered {rootCount} root item(s) ({remapped.Count} total nodes) via system mail to {session}.");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, count = rootCount });
            }
            catch (Exception e)
            {
                log.Error($"[GFL2-Echelon] SettleCarriedLoot failed: {e}");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = e.Message, count = 0 });
            }
        }

        public string ConsumeStashGift(MongoId session, EchelonConsumeGiftRequest request)
        {
            try
            {
                string tpl = request?.tplId?.Trim() ?? "";
                if (string.IsNullOrEmpty(tpl))
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "invalid tplId" });

                var profile = GetRealPlayerProfile(session);
                var inv = profile?.CharacterData?.PmcData?.Inventory;
                if (inv?.Items == null || inv.Stash == null)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "stash unavailable" });

                string stashRootId = inv.Stash.Value.ToString();
                var items = inv.Items;
                var byId = new Dictionary<string, Item>(items.Count, StringComparer.Ordinal);
                var parentHasChildren = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null) continue;
                    byId[it.Id.ToString()] = it;
                    if (!string.IsNullOrEmpty(it.ParentId))
                        parentHasChildren.Add(it.ParentId);
                }

                bool IsInsideStash(Item item)
                {
                    string? cur = item.ParentId;
                    int guard = 0;
                    while (!string.IsNullOrEmpty(cur) && guard++ < 24)
                    {
                        if (string.Equals(cur, stashRootId, StringComparison.Ordinal))
                            return true;
                        if (!byId.TryGetValue(cur, out var p) || p == null)
                            return false;
                        cur = p.ParentId;
                    }
                    return false;
                }

                Item? target = null;
                string reqItemId = request?.itemId?.Trim() ?? "";
                if (!string.IsNullOrEmpty(reqItemId) && byId.TryGetValue(reqItemId, out var exact) &&
                    exact != null && string.Equals(exact.Template.ToString(), tpl, StringComparison.OrdinalIgnoreCase) &&
                    !parentHasChildren.Contains(exact.Id.ToString()) && IsInsideStash(exact))
                {
                    target = exact;
                }

                if (target == null)
                {
                    target = items.FirstOrDefault(it =>
                        it != null &&
                        string.Equals(it.Template.ToString(), tpl, StringComparison.OrdinalIgnoreCase) &&
                        !parentHasChildren.Contains(it.Id.ToString()) &&
                        IsInsideStash(it));
                }

                if (target == null)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, ok = false, error = "item not in stash" });

                double stack = target.Upd?.StackObjectsCount ?? 1.0;
                if (stack > 1.0 && target.Upd != null)
                {
                    target.Upd.StackObjectsCount = stack - 1.0;
                }
                else
                {
                    items.Remove(target);
                }

                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, ok = true });
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-Echelon] ConsumeStashGift failed: {e.Message}");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, ok = false, error = e.Message });
            }
        }

        private void PruneSettledRaids()
        {
            if (settledRaidIds.Count < 128) return;
            long cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 7200;
            foreach (var kv in settledRaidIds)
            {
                if (kv.Value < cutoff) settledRaidIds.TryRemove(kv.Key, out _);
            }
        }
    }
}
