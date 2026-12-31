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

        public string PrepareRaidEchelon(MongoId session, EchelonPrepareRequest request)
        {
            try
            {
                var sptProfile = GetRealPlayerProfile(session);
                var pmc = sptProfile?.CharacterData?.PmcData;
                if (pmc == null)
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = "profile not ready", members = Array.Empty<EchelonGeneratedMember>() });

                int demoTier = Gfl2.Destroyer.DemoEscortRoster.NormalizeTier(request?.demoTier ?? Gfl2.Destroyer.DemoEscortRoster.DefaultTier);
                if (request?.slots == null || request.slots.Length == 0)
                {
                    activeSessionEscorts.TryRemove(session.ToString(), out _);
                    return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, demoTier, members = Array.Empty<EchelonGeneratedMember>() });
                }

                string playerSide = string.Equals(pmc.Info?.Side, "Bear", StringComparison.OrdinalIgnoreCase) ? "Bear" : "Usec";
                string botRole = playerSide == "Bear" ? "pmcBEAR" : "pmcUSEC";
                int playerLevel = Math.Clamp(pmc.Info?.Level ?? 30, 20, 79);
                string location = string.IsNullOrWhiteSpace(request.location) ? "factory4_day" : request.location;

                var generated = new List<EchelonGeneratedMember>(4);
                var syncPreviews = new List<EscortPreview>(4);
                var seenSeats = new HashSet<int>();

                foreach (var slot in request.slots.OrderBy(s => s.seat))
                {
                    if (slot == null || slot.seat < 1 || slot.seat > 4 || !seenSeats.Add(slot.seat))
                        continue;
                    if (string.IsNullOrWhiteSpace(slot.dollId) || slot.dollId == "$original")
                        continue;

                    var details = new BotGenerationDetails
                    {
                        IsPmc = true,
                        Role = botRole,
                        RoleLowercase = botRole.ToLowerInvariant(),
                        Side = playerSide,
                        PlayerLevel = playerLevel,
                        BotLevel = playerLevel,
                        BotCountToGenerate = 1,
                        BotDifficulty = "hard",
                        Location = location,
                        ClearBotContainerCacheAfterGeneration = true
                    };

                    BotBase bot = botGenerator.PrepareAndGenerateBot(session, details);
                    MongoId freshBotId = new MongoId();
                    int dollAid = 8829100 + slot.seat;
                    bot.Id = freshBotId;
                    bot.Aid = dollAid;

                    string displayNick = string.IsNullOrWhiteSpace(slot.nickname) ? ("外勤人形 #" + slot.seat) : slot.nickname.Trim();
                    if (bot.Info != null)
                    {
                        bot.Info.Nickname = displayNick;
                        bot.Info.MainProfileNickname = pmc.Info?.Nickname ?? "";
                        bot.Info.Side = playerSide;
                        bot.Info.Level = playerLevel;
                        bot.Info.MemberCategory = (SPTarkov.Server.Core.Models.Enums.MemberCategory)2; // EMemberCategory.UniqueId (Black-edge gold crown)
                        bot.Info.SelectedMemberCategory = (SPTarkov.Server.Core.Models.Enums.MemberCategory)2;
                    }

                    CustomizeDollInventory(bot, slot, sptProfile!, session,
                        demoTier,
                        out string[] packItemIds, out bool allowPackSelfUse, out bool resolvedSigWpn);

                    try { botCache.CacheBot(bot); }
                    catch (Exception ce) { log.Warning($"[GFL2-Echelon] Non-fatal CacheBot warning: {ce.Message}"); }

                    string eqId = bot.Inventory?.Equipment?.ToString() ?? "";
                    var packIdSet = new HashSet<string>(packItemIds, StringComparer.Ordinal);
                    string[] initialIds = bot.Inventory?.Items != null
                        ? bot.Inventory.Items.Select(i => i.Id.ToString()).Where(id => !packIdSet.Contains(id)).Distinct(StringComparer.Ordinal).ToArray()
                        : Array.Empty<string>();

                    string botJson = jsonUtil.Serialize(bot) ?? "";
                    if (string.IsNullOrEmpty(botJson))
                        continue;

                    generated.Add(new EchelonGeneratedMember
                    {
                        seat = slot.seat,
                        aid = dollAid,
                        profileId = freshBotId.ToString(),
                        equipmentId = eqId,
                        dollId = slot.dollId,
                        nickname = displayNick,
                        profileJson = botJson,
                        initialItemIds = initialIds,
                        persistentPackItemIds = packItemIds,
                        allowPackAiSelfUse = allowPackSelfUse,
                        resolvedSignatureWeapon = resolvedSigWpn
                    });
                    syncPreviews.Add(new EscortPreview(freshBotId.ToString(), eqId, displayNick, slot.seat));
                }

                EscortPmcChatFilter.Remember(session, generated);
                activeSessionEscorts[session.ToString()] = syncPreviews.ToArray();
                log.Info($"[GFL2-Echelon] Prepared {generated.Count} tactical doll companion(s) for session {session}.");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, demoTier, members = generated.ToArray() });
            }
            catch (Exception e)
            {
                log.Error($"[GFL2-Echelon] PrepareRaidEchelon failed: {e}");
                return System.Text.Json.JsonSerializer.Serialize(new { protocol = 1, error = e.Message, members = Array.Empty<EchelonGeneratedMember>() });
            }
        }

        private void CustomizeDollInventory(
            BotBase bot,
            EchelonSlotRequest slot,
            SptProfile playerProfile,
            MongoId session,
            int demoTier,
            out string[] persistentPackItemIds,
            out bool allowPackAiSelfUse,
            out bool resolvedSignatureWeapon)
        {
            persistentPackItemIds = Array.Empty<string>();
            allowPackAiSelfUse = true;
            resolvedSignatureWeapon = true;
            if (bot.Inventory?.Items == null || bot.Inventory.Equipment == null)
                return;

            string eqId = bot.Inventory.Equipment.Value.ToString();
            var items = bot.Inventory.Items;
            string? preferredBagTpl = PickFirstValidTemplate(PreferredBackpacks);
            ReplaceEquipmentSlotWithSingleItem(items, eqId, "Backpack", preferredBagTpl);
            ApplySignatureLoadoutToInventory(session, slot.dollId, items, eqId,
                demoTier,
                out resolvedSignatureWeapon);
            TopUpAllItems(items);
            PrepareEscortScabbard(items, eqId, slot.dollId);
            return;
        }

        private void ApplySignatureLoadoutToInventory(
            MongoId session,
            string? dollId,
            List<Item> items,
            string eqId,
            int demoTier,
            out bool resolvedSignatureWeapon)
        {
            var slug = ExtractDollSlug(dollId ?? "");
            // A blade escort never needs a firearm record. Keep its loadout valid even if a
            // mod replaces the donor weapons or the signature database cannot initialize.
            bool isMeleeOnly = IsMeleeDoll(dollId);
            var spec = isMeleeOnly ? null : ExiliumSignatureWeaponDatabase.Instance?.ResolveEscortSignatureLoadout(slug, eqId, demoTier);
            if (isMeleeOnly || spec != null)
            {
                if (isMeleeOnly)
                {
                    // The scabbard is prepared after the supply pass.
                    RemoveSlotSubtree(items, eqId, "FirstPrimaryWeapon");
                    RemoveSlotSubtree(items, eqId, "SecondPrimaryWeapon");
                    RemoveSlotSubtree(items, eqId, "Holster");
                    PopulateRigAndMedSupplies(items, eqId, null, null, 0, 1, 2, placeMags: false, forceRigFitForMags: false);
                    resolvedSignatureWeapon = true;
                    return;
                }

                // Only the blade path above can enter this block without a firearm record.
                if (spec!.TryGetValue("weaponItems", out var wiObj) && wiObj is List<Item> sigWeaponTree && sigWeaponTree.Count > 0)
                {
                    string magTplStr = spec.TryGetValue("magTpl", out var mt) ? mt as string ?? "" : "";
                    string ammoTplStr = spec.TryGetValue("ammoTpl", out var at) ? at as string ?? "" : "";
                    int magCap = spec.TryGetValue("magCapacity", out var mc) && mc is int mci ? mci : 30;
                    int mw = spec.TryGetValue("magWidth", out var mwObj) && mwObj is int mwi ? Math.Max(1, mwi) : 1;
                    int mh = spec.TryGetValue("magHeight", out var mhObj) && mhObj is int mhi ? Math.Max(1, mhi) : 2;

                    // Validate entire signature weapon package BEFORE mutating bot inventory; abort atomically on any missing template.
                    bool validMag = !string.IsNullOrEmpty(magTplStr) && templates.Items.ContainsKey(new MongoId(magTplStr));
                    bool validAmmo = !string.IsNullOrEmpty(ammoTplStr) && templates.Items.ContainsKey(new MongoId(ammoTplStr));
                    bool validTree = sigWeaponTree.All(it => it != null && templates.Items.ContainsKey(it.Template));

                    if (validMag && validAmmo && validTree)
                    {
                        RemoveSlotSubtree(items, eqId, "FirstPrimaryWeapon");
                        RemoveSlotSubtree(items, eqId, "SecondPrimaryWeapon");
                        RemoveSlotSubtree(items, eqId, "Holster");
                        items.AddRange(sigWeaponTree);

                        PopulateRigAndMedSupplies(
                            items, eqId, new MongoId(magTplStr), new MongoId(ammoTplStr),
                            magCap, mw, mh, placeMags: true, forceRigFitForMags: true);
                        resolvedSignatureWeapon = true;
                        return;
                    }

                    log.Warning($"[GFL2-Echelon] Signature weapon package incomplete for '{dollId}' (tree={validTree}, mag={validMag}, ammo={validAmmo}); falling back to vanilla firearm.");
                }
            }

            resolvedSignatureWeapon = false;
            if (!TryInstallDemoBackup(items, eqId, slug.Trim().ToLowerInvariant()))
                log.Warning($"[GFL2-Echelon] No usable same-class preset for '{dollId}'; retaining generated PMC loadout.");
        }

        private static void PrepareEscortScabbard(List<Item> items, string eqId, string? dollId)
        {
            if (!IsMeleeDoll(dollId))
            {
                RemoveSlotSubtree(items, eqId, "Scabbard");
                return;
            }
            // Captured kits and generated PMCs need not include a knife. Give only
            // empty melee slots a standard ER bayonet so ChangeToMelee can succeed.
            if (items.Any(i => i.ParentId == eqId && string.Equals(i.SlotId, "Scabbard", StringComparison.OrdinalIgnoreCase))) return;
            items.Add(new Item
            {
                Id = new MongoId(),
                Template = new MongoId("54491bb74bdc2d09088b4567"),
                ParentId = eqId,
                SlotId = "Scabbard"
            });
        }

        // Match CommanderCategory.FromClass, including DMRs and assault carbines.
        private static string? DemoWeaponFamily(string? source) => source switch
        {
            "pistol" => "HG",
            "smg" => "SMG",
            "marksmanRifle" or "sniperRifle" => "RF",
            "assaultCarbine" or "assaultRifle" => "AR",
            "machinegun" => "MG",
            "shotgun" => "SG",
            _ => null
        };

        private bool TryInstallDemoBackup(List<Item> items, string eqId, string slug)
        {
            string family = Gfl2.Destroyer.DemoEscortRoster.Lookup(slug).WeaponClass;
            if (string.IsNullOrEmpty(family) || family == "BLADE" || globals.ItemPresets == null) return false;
            var preferred = DemoBackupWeapons(slug, family);
            var candidates = new List<(int Priority, Preset Preset)>();
            foreach (var preset in globals.ItemPresets.Values)
            {
                if (preset?.Items == null || preset.Items.Count < 2) continue;
                var root = preset.Items.FirstOrDefault(i => i?.Id == preset.Parent);
                if (root == null || !templates.Items.TryGetValue(root.Template, out var tpl) ||
                    DemoWeaponFamily(tpl.Properties?.WeapClass) != family ||
                    tpl.Properties?.IsStationaryWeapon == true) continue;
                int rank = Array.IndexOf(preferred, root.Template.ToString());
                candidates.Add((rank < 0 ? preferred.Length : rank, preset));
            }

            // Try other builds of the same gun before the next template. A missing
            // mod or unusable ammo supply cannot consume or strip the donor kit.
            foreach (var entry in candidates.OrderBy(x => x.Priority)
                .ThenBy(x => x.Preset.ChangeWeaponName)
                .ThenBy(x => x.Preset.Id.ToString(), StringComparer.Ordinal))
            {
                var preset = entry.Preset;
                if (preset.Items.Any(i => i == null || !templates.Items.ContainsKey(i.Template))) continue;
                var tree = CloneSubtreeForSlot(preset.Items, preset.Parent.ToString(), eqId,
                    family == "HG" ? "Holster" : "FirstPrimaryWeapon");
                if (tree == null || tree.Count != preset.Items.Count ||
                    !IsWeaponSubtreeCompleteAndUsable(tree, out _) ||
                    !TryDemoSupply(tree, out var mag, out var ammo)) continue;

                RemoveSlotSubtree(items, eqId, "FirstPrimaryWeapon");
                RemoveSlotSubtree(items, eqId, "SecondPrimaryWeapon");
                RemoveSlotSubtree(items, eqId, "Holster");
                items.AddRange(tree);
                PopulateMatchingMagazinesAndAmmo(items, eqId, tree, mag, ammo);
                return true;
            }
            return false;
        }

        private bool TryDemoSupply(List<Item> tree, out MongoId magId, out MongoId ammoId)
        {
            magId = ammoId = default;
            var gun = tree[0];
            var weapon = templates.Items[gun.Template].Properties!;
            var well = weapon.Slots?.FirstOrDefault(s => s?.Name == "mod_magazine");
            var allowedMags = well?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (allowedMags == null || allowedMags.Count == 0) return false;
            var chamber = weapon.Chambers?.FirstOrDefault(c => c?.Name == "patron_in_weapon");
            var chamberAmmo = chamber?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (chamber != null && (chamberAmmo == null || chamberAmmo.Count == 0)) return false;
            var attached = tree.FirstOrDefault(i => i.ParentId == gun.Id.ToString() && i.SlotId == "mod_magazine");
            if (attached != null && !allowedMags.Contains(attached.Template)) return false;

            // Empty magwells can be filled, but never push an incompatible
            // cartridge into a chamber because it fits the detachable magazine.
            IEnumerable<MongoId> choices = attached != null ? [attached.Template] :
                allowedMags.OrderBy(id => id.ToString(), StringComparer.Ordinal);
            foreach (var id in choices)
            {
                if (!templates.Items.TryGetValue(id, out var mag)) continue;
                // A G36 well or M700 chassis can narrow the receiver's allowed magazines.
                // Either side can declare the conflict. Loaded rounds are replaced below.
                if (tree.Any(part => !ReferenceEquals(part, attached) &&
                    part.SlotId is not ("cartridges" or "patron_in_weapon") &&
                    (mag.Properties?.ConflictingItems?.Contains(part.Template) == true ||
                     templates.Items[part.Template].Properties?.ConflictingItems?.Contains(id) == true))) continue;
                var cartridge = mag.Properties?.Cartridges?.FirstOrDefault();
                if (!(cartridge?.MaxCount >= 1)) continue;
                var rounds = cartridge.Properties?.Filters?.FirstOrDefault()?.Filter;
                if (rounds == null) continue;
                var ammo = rounds
                    .Where(a => (chamberAmmo == null || chamberAmmo.Contains(a)) &&
                        templates.Items.TryGetValue(a, out var tpl) && tpl.Properties?.Damage > 20 &&
                        tpl.Properties.Caliber == weapon.AmmoCaliber)
                    .OrderByDescending(a =>
                    {
                        var power = templates.Items[a].Properties!.PenetrationPower ?? 20;
                        return power <= 62 ? power : 55;
                    })
                    .ThenBy(a => a.ToString(), StringComparer.Ordinal)
                    .FirstOrDefault();
                if (ammo == default) continue;
                magId = id;
                ammoId = ammo;
                return true;
            }
            return false;
        }

        private void LogMissingSnapshotTemplates(EchelonSlotRequest slot, string sourceKind, IEnumerable<Item> items)
        {
            if (items == null) return;
            var itemDb = templates.Items;
            var missing = items
                .Where(i => i != null && !itemDb.ContainsKey(i.Template))
                .Select(i => $"{i.SlotId ?? "item"}:{i.Template}")
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (missing.Count > 0)
            {
                log.Warning($"[GFL2-Echelon] Slot #{slot.seat} ({sourceKind}) references {missing.Count} missing/removed mod template(s): [{string.Join(", ", missing)}].");
            }
        }

        private bool IsWeaponSubtreeCompleteAndUsable(List<Item> weaponTree, out string missingRequiredSlot)
        {
            missingRequiredSlot = "";
            if (weaponTree == null || weaponTree.Count == 0)
            {
                missingRequiredSlot = "weapon_root";
                return false;
            }

            var itemDb = templates.Items;
            var byParent = weaponTree
                .Where(i => !string.IsNullOrEmpty(i.ParentId))
                .GroupBy(i => i.ParentId!)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            foreach (var it in weaponTree)
            {
                if (!itemDb.TryGetValue(it.Template, out var tpl))
                {
                    missingRequiredSlot = it.SlotId ?? it.Template.ToString();
                    return false;
                }
                byParent.TryGetValue(it.Id.ToString(), out var children);
                // Reject corrupt presets even when all TPLs exist. Chamber and
                // magazine contents are replaced by the validated supply below.
                if (children != null)
                {
                    var occupied = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var child in children)
                    {
                        var name = child.SlotId;
                        if ((name == "patron_in_weapon" && ReferenceEquals(it, weaponTree[0])) ||
                            (name == "cartridges" && it.SlotId == "mod_magazine")) continue;
                        var slot = tpl.Properties?.Slots?.FirstOrDefault(s => s?.Name == name);
                        if (string.IsNullOrEmpty(name) || !occupied.Add(name) ||
                            slot?.Properties?.Filters?.Any(f => f?.Filter?.Contains(child.Template) == true) != true)
                        {
                            missingRequiredSlot = name ?? "attachment";
                            return false;
                        }
                    }
                }
                if (tpl.Properties?.Slots == null) continue;
                foreach (var s in tpl.Properties.Slots)
                {
                    if (s == null || s.Required != true || string.IsNullOrEmpty(s.Name))
                        continue;
                    // Magazine can be auto-populated by PopulateMatchingMagazinesAndAmmo if at least one valid mag template exists
                    if (string.Equals(s.Name, "mod_magazine", StringComparison.Ordinal))
                    {
                        bool hasMagChild = children != null && children.Any(c => string.Equals(c.SlotId, "mod_magazine", StringComparison.Ordinal));
                        if (!hasMagChild)
                        {
                            var filter = s.Properties?.Filters?.FirstOrDefault()?.Filter;
                            bool anyValidMagTpl = filter != null && filter.Any(id => itemDb.ContainsKey(id));
                            if (!anyValidMagTpl)
                            {
                                missingRequiredSlot = "mod_magazine";
                                return false;
                            }
                        }
                        continue;
                    }
                    bool filled = children != null && children.Any(c => string.Equals(c.SlotId, s.Name, StringComparison.Ordinal));
                    if (!filled)
                    {
                        missingRequiredSlot = s.Name;
                        return false;
                    }
                }
            }
            return true;
        }

        private static List<Item> CloneSubtreeInPlaceView(List<Item> allItems, string rootId)
        {
            var result = new List<Item>();
            var set = new HashSet<string>(StringComparer.Ordinal) { rootId };
            var root = allItems.FirstOrDefault(i => i.Id.ToString() == rootId);
            if (root == null) return result;
            result.Add(root);
            bool added = true;
            while (added)
            {
                added = false;
                foreach (var it in allItems)
                {
                    if (!string.IsNullOrEmpty(it.ParentId) && set.Contains(it.ParentId) && set.Add(it.Id.ToString()))
                    {
                        result.Add(it);
                        added = true;
                    }
                }
            }
            return result;
        }

        private static void RestoreMissingSlots(List<Item> rebuilt, string equipment, List<Item> original, string oldEquipment)
        {
            foreach (string slot in new[] { "Pockets", "SecuredContainer", "Scabbard" })
            {
                if (rebuilt.Any(i => i.ParentId == equipment && string.Equals(i.SlotId, slot, StringComparison.OrdinalIgnoreCase)))
                    continue;
                rebuilt.AddRange(ExtractSubtreeWithNewIds(original, oldEquipment, slot, equipment));
            }
        }

        private bool TryApplyCapturedKitSnapshot(BotBase bot, List<Item> snapItems)
        {
            var itemDb = templates.Items;
            var valid = snapItems.Where(i => i != null && itemDb.ContainsKey(i.Template)).ToList();
            var rootItem = valid.FirstOrDefault(i => string.IsNullOrEmpty(i.ParentId));
            if (rootItem == null) return false;

            string rootOldId = rootItem.Id.ToString();
            var idMap = valid.ToDictionary(x => x.Id.ToString(), _ => new MongoId(), StringComparer.Ordinal);
            var rebuilt = new List<Item>(valid.Count + 16);
            foreach (var it in valid)
            {
                var next = it with { Id = idMap[it.Id.ToString()] };
                if (!string.IsNullOrEmpty(it.ParentId) && idMap.TryGetValue(it.ParentId, out var mappedParent))
                    next.ParentId = mappedParent.ToString();
                else if (it.Id.ToString() == rootOldId)
                    next.ParentId = null;
                rebuilt.Add(next);
            }

            string oldEqId = bot.Inventory!.Equipment!.Value.ToString();
            MongoId newEqId = idMap[rootOldId];
            RestoreMissingSlots(rebuilt, newEqId.ToString(), bot.Inventory.Items!, oldEqId);

            bot.Inventory.Equipment = newEqId;
            bot.Inventory.Items = rebuilt;
            return true;
        }

        private bool TryApplyEquipmentBuild(BotBase bot, EquipmentBuild eqBuild)
        {
            var itemDb = templates.Items;
            string rootOldId = eqBuild.Root.ToString();
            var valid = eqBuild.Items.Where(i => i != null && itemDb.ContainsKey(i.Template)).ToList();
            var rootItem = valid.FirstOrDefault(i => i.Id.ToString() == rootOldId);
            if (rootItem == null) return false;

            var blockedSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SecuredContainer", "Scabbard", "Dogtag" };
            var idMap = new Dictionary<string, MongoId>(StringComparer.Ordinal);
            foreach (var it in valid) idMap[it.Id.ToString()] = new MongoId();

            var excludedRoots = new HashSet<string>(StringComparer.Ordinal);
            foreach (var it in valid)
            {
                if (it.ParentId == rootOldId && it.SlotId != null && blockedSlots.Contains(it.SlotId))
                    excludedRoots.Add(it.Id.ToString());
            }

            bool IsUnderExcluded(Item item)
            {
                string? cur = item.Id.ToString();
                int guard = 0;
                while (!string.IsNullOrEmpty(cur) && guard++ < 24)
                {
                    if (excludedRoots.Contains(cur)) return true;
                    var parent = valid.FirstOrDefault(x => x.Id.ToString() == cur)?.ParentId;
                    cur = parent;
                }
                return false;
            }

            var rebuilt = new List<Item>(valid.Count);
            foreach (var it in valid)
            {
                if (IsUnderExcluded(it)) continue;
                var next = it with { Id = idMap[it.Id.ToString()] };
                if (!string.IsNullOrEmpty(it.ParentId) && idMap.TryGetValue(it.ParentId, out var mappedParent))
                    next.ParentId = mappedParent.ToString();
                else if (it.Id.ToString() == rootOldId)
                    next.ParentId = null;
                rebuilt.Add(next);
            }

            string oldEqId = bot.Inventory!.Equipment!.Value.ToString();
            MongoId newEqId = idMap[rootOldId];
            RestoreMissingSlots(rebuilt, newEqId.ToString(), bot.Inventory.Items!, oldEqId);

            bot.Inventory.Equipment = newEqId;
            bot.Inventory.Items = rebuilt;
            return true;
        }

        private List<Item>? TryBuildWeaponFromGlobalPreset(string weaponTpl, string equipmentId, string targetSlot)
        {
            if (globals.ItemPresets == null || !templates.Items.ContainsKey(new MongoId(weaponTpl)))
                return null;

            Preset? best = null;
            foreach (var p in globals.ItemPresets.Values)
            {
                if (p?.Items == null || p.Items.Count < 3) continue;
                var root = p.Items.FirstOrDefault(i => i.Id == p.Parent);
                if (root == null || root.Template.ToString() != weaponTpl) continue;
                if (p.Items.Any(i => !templates.Items.ContainsKey(i.Template))) continue;
                if (best == null || (p.ChangeWeaponName == false && best.ChangeWeaponName == true) || p.Items.Count > best.Items.Count)
                    best = p;
            }
            if (best == null) return null;
            return CloneSubtreeForSlot(best.Items, best.Parent.ToString(), equipmentId, targetSlot);
        }

        private List<Item>? CloneSubtreeForSlot(IList<Item> srcItems, string rootOldId, string newParentId, string newSlotId)
        {
            var itemDb = templates.Items;
            var valid = srcItems.Where(i => i != null && itemDb.ContainsKey(i.Template)).ToList();
            if (valid.All(i => i.Id.ToString() != rootOldId)) return null;

            var childrenByParent = valid.Where(i => !string.IsNullOrEmpty(i.ParentId))
                .GroupBy(i => i.ParentId!)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            var subset = new List<Item>();
            var queue = new Queue<string>();
            queue.Enqueue(rootOldId);
            var visited = new HashSet<string>(StringComparer.Ordinal) { rootOldId };
            var rootObj = valid.First(i => i.Id.ToString() == rootOldId);
            subset.Add(rootObj);

            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (!childrenByParent.TryGetValue(cur, out var kids)) continue;
                foreach (var k in kids)
                {
                    if (visited.Add(k.Id.ToString()))
                    {
                        subset.Add(k);
                        queue.Enqueue(k.Id.ToString());
                    }
                }
            }

            var idMap = new Dictionary<string, MongoId>(StringComparer.Ordinal);
            foreach (var it in subset) idMap[it.Id.ToString()] = new MongoId();

            var result = new List<Item>(subset.Count);
            foreach (var it in subset)
            {
                var clone = it with { Id = idMap[it.Id.ToString()] };
                if (it.Id.ToString() == rootOldId)
                {
                    clone.ParentId = newParentId;
                    clone.SlotId = newSlotId;
                    clone.Location = null;
                    clone.Upd = (clone.Upd ?? new Upd()) with
                    {
                        Repairable = new UpdRepairable { Durability = 100, MaxDurability = 100 },
                        Foldable = clone.Upd?.Foldable != null ? new UpdFoldable { Folded = false } : null
                    };
                }
                else if (!string.IsNullOrEmpty(it.ParentId) && idMap.TryGetValue(it.ParentId, out var np))
                {
                    clone.ParentId = np.ToString();
                }
                result.Add(clone);
            }
            return result;
        }

        private void PopulateMatchingMagazinesAndAmmo(List<Item> allItems, string eqId, List<Item> weaponTree, MongoId? magTplId, MongoId bestAmmo)
        {
            var weaponRoot = weaponTree.FirstOrDefault(i => i.ParentId == eqId &&
                (i.SlotId == "FirstPrimaryWeapon" || i.SlotId == "Holster" || i.SlotId == "SecondPrimaryWeapon"));
            if (weaponRoot == null || !templates.Items.TryGetValue(weaponRoot.Template, out var wTpl))
                return;

            var attachedMag = weaponTree.FirstOrDefault(i => i.ParentId == weaponRoot.Id.ToString() && i.SlotId == "mod_magazine");

            if (magTplId.HasValue && magTplId.Value != default && templates.Items.TryGetValue(magTplId.Value, out var magItemTpl))
            {
                int magCap = Math.Max(1, (int)(magItemTpl.Properties?.Cartridges?.FirstOrDefault()?.MaxCount ?? 30));
                if (attachedMag == null)
                {
                    attachedMag = new Item
                    {
                        Id = new MongoId(),
                        Template = magTplId.Value,
                        ParentId = weaponRoot.Id.ToString(),
                        SlotId = "mod_magazine"
                    };
                    allItems.Add(attachedMag);
                }
                else
                {
                    RemoveChildrenRecursive(allItems, attachedMag.Id.ToString());
                }
                allItems.Add(new Item
                {
                    Id = new MongoId(),
                    Template = bestAmmo,
                    ParentId = attachedMag.Id.ToString(),
                    SlotId = "cartridges",
                    Location = ItemPlacement.Wrap(0),
                    Upd = new Upd { StackObjectsCount = magCap }
                });

                if (wTpl.Properties?.Chambers != null && wTpl.Properties.Chambers.Any(c => c.Name == "patron_in_weapon"))
                {
                    RemoveSlotSubtree(allItems, weaponRoot.Id.ToString(), "patron_in_weapon");
                    allItems.Add(new Item
                    {
                        Id = new MongoId(),
                        Template = bestAmmo,
                        ParentId = weaponRoot.Id.ToString(),
                        SlotId = "patron_in_weapon",
                        Upd = new Upd { StackObjectsCount = 1 }
                    });
                }

                int mw = Math.Max(1, magItemTpl.Properties?.Width ?? 1);
                int mh = Math.Max(1, magItemTpl.Properties?.Height ?? 2);
                bool isInternalMag = string.Equals(magItemTpl.Properties?.ReloadMagType?.ToString(), "InternalMagazine", StringComparison.OrdinalIgnoreCase);
                isInternalMag |= string.Equals(wTpl.Properties?.ReloadMode?.ToString(), "InternalMagazine", StringComparison.OrdinalIgnoreCase);
                PopulateRigAndMedSupplies(allItems, eqId, magTplId.Value, bestAmmo, magCap, mw, mh, placeMags: !isInternalMag, forceRigFitForMags: true);
                return;
            }

            PopulateRigAndMedSupplies(allItems, eqId, null, bestAmmo, 0, 1, 2, placeMags: false, forceRigFitForMags: false);
        }

        private void PopulateRigAndMedSupplies(
            List<Item> allItems,
            string eqId,
            MongoId? magTplId,
            MongoId? ammoTplId,
            int magCap,
            int mw,
            int mh,
            bool placeMags,
            bool forceRigFitForMags)
        {
            bool hasStandaloneBodyArmor = allItems.Any(i => i.ParentId == eqId && i.SlotId == "ArmorVest");
            var existingRig = allItems.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "TacticalVest");
            Item? rigItem = null;
            TemplateItem? rigTemplate = null;

            TemplateItem? exRigTpl = null;
            bool existingRigValid = existingRig != null &&
                templates.Items.TryGetValue(existingRig.Template, out exRigTpl) &&
                exRigTpl.Properties?.Grids != null && exRigTpl.Properties.Grids.Any();
            bool existingRigFits = existingRigValid && exRigTpl != null &&
                (!placeMags || CountRigMagCapacity(exRigTpl, mw, mh) >= 2 ||
                 (!forceRigFitForMags && exRigTpl.Properties?.Slots != null && exRigTpl.Properties.Slots.Any()));

            if (!hasStandaloneBodyArmor && existingRigFits && exRigTpl != null)
            {
                var gridNames = new HashSet<string>(
                    exRigTpl!.Properties!.Grids!.Select(g => g.Name ?? "").Where(n => n.Length > 0),
                    StringComparer.Ordinal);
                RemoveGridChildrenRecursive(allItems, existingRig!.Id.ToString(), gridNames);
                rigItem = existingRig;
                rigTemplate = exRigTpl;
            }
            else
            {
                string[] rigPool = (placeMags && (mw >= 2 || mh >= 3)) ? PreferredHeavyDrumRigs : PreferredStandardRigs;
                string? rigTplId = placeMags
                    ? (PickBestRigForMag(mw, mh, rigPool) ?? PickFirstValidTemplate(rigPool))
                    : PickFirstValidTemplate(PreferredStandardRigs);
                if (!string.IsNullOrEmpty(rigTplId) && templates.Items.TryGetValue(new MongoId(rigTplId), out var newRigTpl) && newRigTpl.Properties?.Grids != null)
                {
                    rigItem = ReplaceEquipmentSlotWithSingleItem(allItems, eqId, "TacticalVest", rigTplId);
                    rigTemplate = newRigTpl;
                }
            }

            int magsPlaced = 0;
            const int targetSpareMags = 4;
            bool medPlaced = false;
            if (rigItem != null && rigTemplate?.Properties?.Grids != null)
            {
                var grids = rigTemplate.Properties.Grids.ToList();
                foreach (var g in grids)
                {
                    if (string.IsNullOrEmpty(g.Name)) continue;
                    int gh = g.Properties?.CellsH ?? 0;
                    int gv = g.Properties?.CellsV ?? 0;
                    if (gh <= 0 || gv <= 0) continue;

                    if (placeMags && magTplId.HasValue && ammoTplId.HasValue &&
                        magsPlaced < targetSpareMags &&
                        TryPickMagOrientationForGrid(gh, gv, mw, mh, out int effW, out int effH, out ItemRotation rot, out int cols, out int rows))
                    {
                        for (int cy = 0; cy < rows && magsPlaced < targetSpareMags; cy++)
                        {
                            for (int cx = 0; cx < cols && magsPlaced < targetSpareMags; cx++)
                            {
                                AddFilledSpareMag(allItems, rigItem.Id.ToString(), g.Name, cx * effW, cy * effH, rot, magTplId.Value, ammoTplId.Value, magCap);
                                magsPlaced++;
                            }
                        }
                    }
                    else if (!medPlaced && gh >= 1 && gv >= 2 && templates.Items.ContainsKey(new MongoId("544fb45d4bdc2dee738b4568")))
                    {
                        allItems.Add(new Item
                        {
                            Id = new MongoId(),
                            Template = new MongoId("544fb45d4bdc2dee738b4568"),
                            ParentId = rigItem.Id.ToString(),
                            SlotId = g.Name,
                            Location = ItemPlacement.Wrap(new ItemLocation { X = 0, Y = 0, R = ItemRotation.Horizontal, IsSearched = true }),
                            Upd = new Upd { MedKit = new UpdMedKit { HpResource = 400 } }
                        });
                        medPlaced = true;
                    }
                }
            }

            // Overflow remaining spare mags into Backpack main grid so drum/box-mag dolls ALWAYS carry >= 4 spare mags
            if (placeMags && magTplId.HasValue && ammoTplId.HasValue && magsPlaced < targetSpareMags)
            {
                var bp = allItems.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "Backpack");
                if (bp != null && templates.Items.TryGetValue(bp.Template, out var bpTpl) && bpTpl.Properties?.Grids != null)
                {
                    var mainGrid = bpTpl.Properties.Grids.FirstOrDefault(g => !string.IsNullOrEmpty(g.Name));
                    int bgh = mainGrid?.Properties?.CellsH ?? 0;
                    int bgv = mainGrid?.Properties?.CellsV ?? 0;
                    if (mainGrid != null && !string.IsNullOrEmpty(mainGrid.Name) &&
                        TryPickMagOrientationForGrid(bgh, bgv, mw, mh, out int effW, out int effH, out ItemRotation rot, out int cols, out int rows))
                    {
                        for (int cy = 0; cy < rows && magsPlaced < targetSpareMags; cy++)
                        {
                            for (int cx = 0; cx < cols && magsPlaced < targetSpareMags; cx++)
                            {
                                AddFilledSpareMag(allItems, bp.Id.ToString(), mainGrid.Name, cx * effW, cy * effH, rot, magTplId.Value, ammoTplId.Value, magCap);
                                magsPlaced++;
                            }
                        }
                    }
                }
            }

            // Guarantee a 1x1 heavy-bleed-capable MedKit (AFAK 400 HP, fallback IFAK 300 HP) in an empty Pockets grid,
            // since EFT's BotFirstAid only scans TacticalVest/Pockets/SecuredContainer and rigs can be filled by spare mags.
            var pocketsItem = allItems.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "Pockets");
            if (pocketsItem != null && templates.Items.TryGetValue(pocketsItem.Template, out var pocketsTpl) && pocketsTpl.Properties?.Grids != null)
            {
                var afakTpl = new MongoId("60098ad7c2240c0fe85c570a");
                var ifakTpl = new MongoId("590c678286f77426c9660122");
                MongoId? pocketMedTpl = templates.Items.ContainsKey(afakTpl) ? afakTpl
                                      : templates.Items.ContainsKey(ifakTpl) ? ifakTpl : (MongoId?)null;
                int pocketMedHp = pocketMedTpl == afakTpl ? 400 : 300;
                string pocketsId = pocketsItem.Id.ToString();
                bool hasPocketMed = pocketMedTpl.HasValue && allItems.Any(i =>
                    i.ParentId == pocketsId && (i.Template == afakTpl || i.Template == ifakTpl));
                if (pocketMedTpl.HasValue && !hasPocketMed)
                {
                    foreach (var g in pocketsTpl.Properties.Grids)
                    {
                        if (string.IsNullOrEmpty(g.Name)) continue;
                        if ((g.Properties?.CellsH ?? 0) < 1 || (g.Properties?.CellsV ?? 0) < 1) continue;
                        if (allItems.Any(i => i.ParentId == pocketsId && i.SlotId == g.Name)) continue;
                        allItems.Add(new Item
                        {
                            Id = new MongoId(),
                            Template = pocketMedTpl.Value,
                            ParentId = pocketsId,
                            SlotId = g.Name,
                            Location = ItemPlacement.Wrap(new ItemLocation { X = 0, Y = 0, R = ItemRotation.Horizontal, IsSearched = true }),
                            Upd = new Upd { MedKit = new UpdMedKit { HpResource = pocketMedHp } }
                        });
                        break;
                    }
                }
            }

            if (ammoTplId.HasValue && templates.Items.TryGetValue(ammoTplId.Value, out var ammoTplObj))
            {
                var secContainer = allItems.FirstOrDefault(i => i.ParentId == eqId && i.SlotId == "SecuredContainer");
                if (secContainer != null && templates.Items.TryGetValue(secContainer.Template, out var secTpl) && secTpl.Properties?.Grids != null)
                {
                    var firstSecGrid = secTpl.Properties.Grids.FirstOrDefault();
                    string? secGridName = firstSecGrid?.Name;
                    int secW = firstSecGrid?.Properties?.CellsH ?? 0;
                    int secH = firstSecGrid?.Properties?.CellsV ?? 0;
                    if (!string.IsNullOrEmpty(secGridName) && secW >= 1 && secH >= 1)
                    {
                        RemoveChildrenRecursive(allItems, secContainer.Id.ToString());
                        // Loose shells obey the donor stack limit (25 for both tier-three shotguns).
                        int stackMax = Math.Max(1, ammoTplObj.Properties?.StackMaxSize ?? 60);
                        int stacksToPlace = Math.Min(2, secW);
                        for (int sx = 0; sx < stacksToPlace; sx++)
                        {
                            allItems.Add(new Item
                            {
                                Id = new MongoId(),
                                Template = ammoTplId.Value,
                                ParentId = secContainer.Id.ToString(),
                                SlotId = secGridName,
                                Location = ItemPlacement.Wrap(new ItemLocation { X = sx, Y = 0, R = ItemRotation.Horizontal, IsSearched = true }),
                                Upd = new Upd { StackObjectsCount = stackMax }
                            });
                        }
                    }
                }
            }
        }

        private void EnsureLargeEmptyBackpackIfMissing(List<Item> items, string eqId)
        {
            if (items.Any(i => i.ParentId == eqId && i.SlotId == "Backpack")) return;
            ReplaceEquipmentSlotWithSingleItem(items, eqId, "Backpack", PickFirstValidTemplate(PreferredBackpacks));
        }

        private Item? ReplaceEquipmentSlotWithSingleItem(List<Item> items, string eqId, string slotId, string? tplId)
        {
            RemoveSlotSubtree(items, eqId, slotId);
            if (string.IsNullOrEmpty(tplId) || !templates.Items.ContainsKey(new MongoId(tplId)))
                return null;
            var created = new Item
            {
                Id = new MongoId(),
                Template = new MongoId(tplId),
                ParentId = eqId,
                SlotId = slotId
            };
            items.Add(created);
            return created;
        }

        private static void RemoveSlotSubtree(List<Item> items, string parentId, string slotId)
        {
            var roots = items.Where(i => i.ParentId == parentId && string.Equals(i.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                             .Select(i => i.Id.ToString()).ToList();
            if (roots.Count == 0) return;

            var toRemove = new HashSet<string>(roots, StringComparer.Ordinal);
            bool added = true;
            while (added)
            {
                added = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var p = items[i].ParentId;
                    if (!string.IsNullOrEmpty(p) && toRemove.Contains(p) && toRemove.Add(items[i].Id.ToString()))
                        added = true;
                }
            }
            items.RemoveAll(i => toRemove.Contains(i.Id.ToString()));
        }

        private static List<Item> ExtractSubtreeWithNewIds(List<Item> items, string oldParentId, string slotId, string newParentId)
        {
            var root = items.FirstOrDefault(i => i.ParentId == oldParentId && i.SlotId == slotId);
            if (root == null) return new List<Item>();

            var collected = new List<Item> { root };
            var set = new HashSet<string>(StringComparer.Ordinal) { root.Id.ToString() };
            bool added = true;
            while (added)
            {
                added = false;
                foreach (var it in items)
                {
                    if (!string.IsNullOrEmpty(it.ParentId) && set.Contains(it.ParentId) && set.Add(it.Id.ToString()))
                    {
                        collected.Add(it);
                        added = true;
                    }
                }
            }

            var map = collected.ToDictionary(x => x.Id.ToString(), _ => new MongoId(), StringComparer.Ordinal);
            var outList = new List<Item>(collected.Count);
            foreach (var it in collected)
            {
                var next = it with { Id = map[it.Id.ToString()] };
                next.ParentId = it.Id == root.Id ? newParentId : map[it.ParentId!].ToString();
                outList.Add(next);
            }
            return outList;
        }

        private void TopUpAllItems(List<Item> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!templates.Items.TryGetValue(it.Template, out var tpl) || tpl.Properties == null)
                    continue;
                if (tpl.Properties.MaxDurability.HasValue && tpl.Properties.MaxDurability.Value > 0)
                {
                    double maxD = tpl.Properties.MaxDurability.Value;
                    it.Upd = (it.Upd ?? new Upd()) with { Repairable = new UpdRepairable { Durability = maxD, MaxDurability = maxD } };
                }
                if (tpl.Properties.MaxHpResource.HasValue && tpl.Properties.MaxHpResource.Value > 0)
                {
                    double maxHp = tpl.Properties.MaxHpResource.Value;
                    it.Upd = (it.Upd ?? new Upd()) with { MedKit = new UpdMedKit { HpResource = maxHp } };
                }
            }
        }

        private static void RemoveChildrenRecursive(List<Item> items, string parentId)
        {
            var roots = items.Where(i => i.ParentId == parentId).Select(i => i.Id.ToString()).ToList();
            if (roots.Count == 0) return;

            var toRemove = new HashSet<string>(roots, StringComparer.Ordinal);
            bool added = true;
            while (added)
            {
                added = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var p = items[i].ParentId;
                    if (!string.IsNullOrEmpty(p) && toRemove.Contains(p) && toRemove.Add(items[i].Id.ToString()))
                        added = true;
                }
            }
            items.RemoveAll(i => toRemove.Contains(i.Id.ToString()));
        }

        private static void RemoveGridChildrenRecursive(List<Item> items, string containerId, HashSet<string> gridNames)
        {
            var roots = items.Where(i => i.ParentId == containerId && i.SlotId != null && gridNames.Contains(i.SlotId))
                             .Select(i => i.Id.ToString()).ToList();
            if (roots.Count == 0) return;

            var toRemove = new HashSet<string>(roots, StringComparer.Ordinal);
            bool added = true;
            while (added)
            {
                added = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var p = items[i].ParentId;
                    if (!string.IsNullOrEmpty(p) && toRemove.Contains(p) && toRemove.Add(items[i].Id.ToString()))
                        added = true;
                }
            }
            items.RemoveAll(i => toRemove.Contains(i.Id.ToString()));
        }

        private static bool TryPickMagOrientationForGrid(
            int gh, int gv, int mw, int mh,
            out int effW, out int effH, out ItemRotation rot, out int cols, out int rows)
        {
            int normalCols = (gh >= mw && gv >= mh) ? (gh / mw) : 0;
            int normalRows = (gh >= mw && gv >= mh) ? (gv / mh) : 0;
            int normalCap = normalCols * normalRows;

            int rotCols = (gh >= mh && gv >= mw) ? (gh / mh) : 0;
            int rotRows = (gh >= mh && gv >= mw) ? (gv / mw) : 0;
            int rotCap = rotCols * rotRows;

            if (normalCap <= 0 && rotCap <= 0)
            {
                effW = effH = cols = rows = 0;
                rot = ItemRotation.Horizontal;
                return false;
            }
            if (rotCap > normalCap)
            {
                effW = mh;
                effH = mw;
                rot = ItemRotation.Vertical;
                cols = rotCols;
                rows = rotRows;
                return true;
            }
            effW = mw;
            effH = mh;
            rot = ItemRotation.Horizontal;
            cols = normalCols;
            rows = normalRows;
            return true;
        }

        private static int CountRigMagCapacity(TemplateItem rigTpl, int mw, int mh)
        {
            if (rigTpl?.Properties?.Grids == null) return 0;
            int total = 0;
            foreach (var g in rigTpl.Properties.Grids)
            {
                int gh = g.Properties?.CellsH ?? 0;
                int gv = g.Properties?.CellsV ?? 0;
                if (TryPickMagOrientationForGrid(gh, gv, mw, mh, out _, out _, out _, out int cols, out int rows))
                    total += cols * rows;
            }
            return total;
        }

        private string? PickBestRigForMag(int mw, int mh, string[] candidates)
        {
            string? bestId = null;
            int bestCap = 0;
            foreach (var c in candidates)
            {
                if (!templates.Items.TryGetValue(new MongoId(c), out var tpl)) continue;
                if (tpl.Properties?.Slots != null && tpl.Properties.Slots.Any()) continue;
                int cap = CountRigMagCapacity(tpl, mw, mh);
                if (cap >= 4) return c;
                if (cap > bestCap)
                {
                    bestCap = cap;
                    bestId = c;
                }
            }
            return bestId;
        }

        private static void AddFilledSpareMag(
            List<Item> allItems,
            string containerId,
            string gridName,
            int x,
            int y,
            ItemRotation rot,
            MongoId magTpl,
            MongoId ammoTpl,
            int magCap)
        {
            var spareMag = new Item
            {
                Id = new MongoId(),
                Template = magTpl,
                ParentId = containerId,
                SlotId = gridName,
                Location = ItemPlacement.Wrap(new ItemLocation { X = x, Y = y, R = rot, IsSearched = true })
            };
            allItems.Add(spareMag);
            allItems.Add(new Item
            {
                Id = new MongoId(),
                Template = ammoTpl,
                ParentId = spareMag.Id.ToString(),
                SlotId = "cartridges",
                Location = ItemPlacement.Wrap(0),
                Upd = new Upd { StackObjectsCount = magCap }
            });
        }

        private string? PickFirstValidTemplate(string[] candidates)
        {
            foreach (var c in candidates)
            {
                if (templates.Items.TryGetValue(new MongoId(c), out var tpl) &&
                    (tpl.Properties?.Slots == null || !tpl.Properties.Slots.Any()))
                {
                    return c;
                }
            }
            return null;
        }
    }
}
