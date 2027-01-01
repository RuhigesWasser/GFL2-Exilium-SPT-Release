using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace Gfl2.CharacterAppearance.Server;

[Injectable(InjectionType.Singleton, int.MaxValue)]
public sealed partial class EchelonServerService
{
	private readonly SaveServer saves;

	private readonly TemplateTable templates;

	private readonly GlobalTable globals;

	private readonly BotTable botTable;

	private readonly BotGenerator botGenerator;

	private readonly MatchBotDetailsCacheService botCache;

	private readonly MailSendService mailService;

	private readonly JsonUtil jsonUtil;

	private readonly ISptLogger<EchelonServerService> log;

	private readonly ConcurrentDictionary<string, long> activeOwnerTimes = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

	private readonly ConcurrentDictionary<string, EscortPreview[]> activeSessionEscorts = new ConcurrentDictionary<string, EscortPreview[]>(StringComparer.Ordinal);

	private readonly ConcurrentDictionary<string, long> settledRaidIds = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

	private readonly ConcurrentDictionary<string, string> cachedEnemyPreviewJson = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	public string PrepareRaidEchelon(MongoId session, EchelonPrepareRequest request)
	{
		try
		{
			PmcData pmcData = GetRealPlayerProfile(session)?.CharacterData?.PmcData;
			if (pmcData == null)
			{
				return JsonSerializer.Serialize(new
				{
					protocol = 1,
					error = "profile not ready",
					members = Array.Empty<EchelonGeneratedMember>()
				});
			}
			if (request?.slots == null || request.slots.Length == 0)
			{
				activeSessionEscorts.TryRemove(session.ToString(), out EscortPreview[] _);
				return JsonSerializer.Serialize(new
				{
					protocol = 1,
					members = Array.Empty<EchelonGeneratedMember>()
				});
			}
			string text = (string.Equals(pmcData.Info?.Side, "Bear", StringComparison.OrdinalIgnoreCase) ? "Bear" : "Usec");
			string text2 = ((text == "Bear") ? "pmcBEAR" : "pmcUSEC");
			int num = Math.Clamp(pmcData.Info?.Level ?? 30, 20, 79);
			string location = (string.IsNullOrWhiteSpace(request.location) ? "factory4_day" : request.location);
			int demoTier = request.demoTier == 5 ? 5 : 3;
			List<EchelonGeneratedMember> list = new List<EchelonGeneratedMember>(4);
			List<EscortPreview> list2 = new List<EscortPreview>(4);
			HashSet<int> hashSet = new HashSet<int>();
			foreach (EchelonSlotRequest item in from s in request.slots
				where s != null
				orderby s.seat
				select s)
			{
				if (item != null && item.seat >= 1 && item.seat <= 4 && hashSet.Add(item.seat) && !string.IsNullOrWhiteSpace(item.dollId) && item.dollId.StartsWith("gfl2.", StringComparison.Ordinal) && item.dollId.Length <= 128 && !item.dollId.Any((char c) => !char.IsAsciiLetterOrDigit(c) && c != '.' && c != '_' && c != '-'))
				{
					BotGenerationDetails botGenerationDetails = new BotGenerationDetails
					{
						IsPmc = true,
						Role = text2,
						RoleLowercase = text2.ToLowerInvariant(),
						Side = text,
						PlayerLevel = num,
						BotLevel = num,
						BotCountToGenerate = 1,
						BotDifficulty = "hard",
						Location = location,
						ClearBotContainerCacheAfterGeneration = true
					};
					BotBase botBase = botGenerator.PrepareAndGenerateBot(session, botGenerationDetails);
					MongoId value2 = new MongoId();
					int num2 = 8829100 + item.seat;
					botBase.Id = value2;
					botBase.Aid = num2;
					string nickname = (string.IsNullOrWhiteSpace(item.nickname) ? ("外勤人形 #" + item.seat) : item.nickname.Trim());
					if (botBase.Info != null)
					{
						botBase.Info.Nickname = nickname;
						botBase.Info.MainProfileNickname = pmcData.Info?.Nickname ?? "";
						botBase.Info.Side = text;
						botBase.Info.Level = num;
						botBase.Info.MemberCategory = MemberCategory.UniqueId;
						botBase.Info.SelectedMemberCategory = MemberCategory.UniqueId;
					}
					bool resolved = CustomizeDollInventory(botBase, item, demoTier);
					try
					{
						botCache.CacheBot(botBase);
					}
					catch (Exception ex)
					{
						log.Warning("[GFL2-Echelon] Non-fatal CacheBot warning: " + ex.Message);
					}
					string equipmentId = botBase.Inventory?.Equipment?.ToString() ?? "";
					string[] initialItemIds = ((botBase.Inventory?.Items != null) ? botBase.Inventory.Items.Select((Item i) => i.Id.ToString()).Distinct<string>(StringComparer.Ordinal).ToArray() : Array.Empty<string>());
					string text3 = jsonUtil.Serialize(botBase) ?? "";
					if (!string.IsNullOrEmpty(text3))
					{
						list.Add(new EchelonGeneratedMember
						{
							seat = item.seat,
                            resolvedSignatureWeapon = resolved,
							aid = num2,
							profileId = value2.ToString(),
							equipmentId = equipmentId,
							dollId = item.dollId,
							nickname = nickname,
							profileJson = text3,
							initialItemIds = initialItemIds
						});
						list2.Add(new EscortPreview(value2.ToString(), equipmentId, nickname, item.seat, item.dollId));
					}
				}
			}
			activeOwnerTimes[session.ToString()] = Environment.TickCount64;
			activeSessionEscorts[session.ToString()] = list2.ToArray();
			log.Info($"[GFL2-Echelon] Prepared {list.Count} tactical doll companion(s) for session {session}.");
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				demoTier,
				members = list.ToArray()
			});
		}
		catch (Exception ex2)
		{
			log.Error($"[GFL2-Echelon] PrepareRaidEchelon failed: {ex2}");
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = ex2.Message,
				members = Array.Empty<EchelonGeneratedMember>()
			});
		}
	}

    private bool CustomizeDollInventory(BotBase bot, EchelonSlotRequest slot, int demoTier)
    {
        if (bot.Inventory?.Items == null || !bot.Inventory.Equipment.HasValue) return false;
        var items = bot.Inventory.Items;
        string equipment = bot.Inventory.Equipment.Value.ToString();
        // Commit a prepared loadout only after both the weapon tree and its supplies are valid.
        var candidate = new List<Item>(items);
        bool melee = IsMeleeDoll(slot.dollId);
        try
        {
            ReplaceEquipmentSlotWithSingleItem(candidate, equipment, "Backpack", PickFirstValidTemplate(PreferredBackpacks));
            ApplySignatureLoadoutToInventory(slot.dollId, candidate, equipment, demoTier, out bool resolved);
            PrepareEscortScabbard(candidate, equipment, slot.dollId);
            TopUpAllItems(candidate);
            items.Clear();
            items.AddRange(candidate);
            return resolved;
        }
        catch (Exception ex) when (!melee)
        {
            log.Warning($"[GFL2-Echelon] Retained original equipment for seat {slot.seat}: {ex.Message}");
            return false;
        }
    }

        private void ApplySignatureLoadoutToInventory(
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
            Dictionary<string, object?>? spec = null;
            try
            {
                if (!isMeleeOnly) spec = Gfl2.ExiliumProgression.Server.ExiliumSignatureWeaponDatabase.Instance?.ResolveDemoLoadout(slug, eqId, demoTier);
            }
            catch (Exception ex) { log.Warning($"[GFL2-Echelon] {slug} signature unavailable: {ex.Message}"); }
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
            string? family = Gfl2.ExiliumProgression.Server.ExiliumSignatureWeaponDatabase.DemoFamily(slug);
            if (string.IsNullOrEmpty(family) || family == "BLADE" || globals.ItemPresets == null) return false;
            var preferred = DollSignatureWeapons.TryGetValue(slug, out var ids) ? ids : Array.Empty<string>();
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

	private static void PrepareEscortScabbard(List<Item> items, string eqId, string? dollId)
	{
		if (!IsMeleeDoll(dollId))
		{
			RemoveSlotSubtree(items, eqId, "Scabbard");
		}
		else if (!items.Any((Item i) => i.ParentId == eqId && string.Equals(i.SlotId, "Scabbard", StringComparison.OrdinalIgnoreCase)))
		{
			items.Add(new Item
			{
				Id = new MongoId(),
				Template = new MongoId("54491bb74bdc2d09088b4567"),
				ParentId = eqId,
				SlotId = "Scabbard"
			});
		}
	}

	private List<Item>? CloneSubtreeForSlot(IList<Item> srcItems, string rootOldId, string newParentId, string newSlotId)
	{
		Dictionary<MongoId, TemplateItem> itemDb = templates.Items;
		List<Item> source = srcItems.Where((Item i) => i != null && itemDb.ContainsKey(i.Template)).ToList();
		if (source.All((Item i) => i.Id.ToString() != rootOldId))
		{
			return null;
		}
		Dictionary<string, List<Item>> dictionary = (from i in source
			where !string.IsNullOrEmpty(i.ParentId)
			group i by i.ParentId).ToDictionary<IGrouping<string, Item>, string, List<Item>>((IGrouping<string, Item> g) => g.Key, (IGrouping<string, Item> g) => g.ToList(), StringComparer.Ordinal);
		List<Item> list = new List<Item>();
		Queue<string> queue = new Queue<string>();
		queue.Enqueue(rootOldId);
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal) { rootOldId };
		Item item = source.First((Item i) => i.Id.ToString() == rootOldId);
		list.Add(item);
		while (queue.Count > 0)
		{
			string key = queue.Dequeue();
			if (!dictionary.TryGetValue(key, out var value))
			{
				continue;
			}
			foreach (Item item3 in value)
			{
				if (hashSet.Add(item3.Id.ToString()))
				{
					list.Add(item3);
					queue.Enqueue(item3.Id.ToString());
				}
			}
		}
		Dictionary<string, MongoId> dictionary2 = new Dictionary<string, MongoId>(StringComparer.Ordinal);
		foreach (Item item4 in list)
		{
			dictionary2[item4.Id.ToString()] = new MongoId();
		}
		List<Item> list2 = new List<Item>(list.Count);
		foreach (Item item5 in list)
		{
			Item item2 = item5 with
			{
				Id = dictionary2[item5.Id.ToString()]
			};
			MongoId value2;
			if (item5.Id.ToString() == rootOldId)
			{
				item2.ParentId = newParentId;
				item2.SlotId = newSlotId;
				item2.Location = null;
				Upd? obj = item2.Upd ?? new Upd();
				item2.Upd = obj with
				{
					Repairable = new UpdRepairable
					{
						Durability = 100.0,
						MaxDurability = 100.0
					},
					Foldable = ((item2.Upd?.Foldable != null) ? new UpdFoldable
					{
						Folded = false
					} : null)
				};
			}
			else if (!string.IsNullOrEmpty(item5.ParentId) && dictionary2.TryGetValue(item5.ParentId, out value2))
			{
				item2.ParentId = value2.ToString();
			}
			list2.Add(item2);
		}
		return list2;
	}

    private void PopulateMatchingMagazinesAndAmmo(List<Item> allItems, string eqId, List<Item> weaponTree,
        MongoId? mongoId, MongoId mongoId2)
    {
        var weaponRoot = weaponTree[0];
        var item = weaponTree.FirstOrDefault(i => i.ParentId == weaponRoot.Id.ToString() && i.SlotId == "mod_magazine");
        var value = templates.Items[weaponRoot.Template];
		if (mongoId.HasValue && mongoId.Value != default(MongoId) && templates.Items.TryGetValue(mongoId.Value, out TemplateItem value3))
		{
			int num = Math.Max(1, (int)(value3.Properties?.Cartridges?.FirstOrDefault()?.MaxCount ?? 30.0));
			if (item == null)
			{
				item = new Item
				{
					Id = new MongoId(),
					Template = mongoId.Value,
					ParentId = weaponRoot.Id.ToString(),
					SlotId = "mod_magazine"
				};
				allItems.Add(item);
			}
			else
			{
				RemoveChildrenRecursive(allItems, item.Id.ToString());
			}
			allItems.Add(new Item
			{
				Id = new MongoId(),
				Template = mongoId2,
				ParentId = item.Id.ToString(),
				SlotId = "cartridges",
				Location = 0,
				Upd = new Upd
				{
					StackObjectsCount = num
				}
			});
			if (value.Properties?.Chambers != null && value.Properties.Chambers.Any((Slot c) => c.Name == "patron_in_weapon"))
			{
				RemoveSlotSubtree(allItems, weaponRoot.Id.ToString(), "patron_in_weapon");
				allItems.Add(new Item
				{
					Id = new MongoId(),
					Template = mongoId2,
					ParentId = weaponRoot.Id.ToString(),
					SlotId = "patron_in_weapon",
					Upd = new Upd
					{
						StackObjectsCount = 1.0
					}
				});
			}
			int mw = Math.Max(1, value3.Properties?.Width ?? 1);
			int mh = Math.Max(1, value3.Properties?.Height ?? 2);
			bool flag = string.Equals(value3.Properties?.ReloadMagType?.ToString(), "InternalMagazine", StringComparison.OrdinalIgnoreCase);
			PopulateRigAndMedSupplies(allItems, eqId, mongoId.Value, mongoId2, num, mw, mh, !flag, forceRigFitForMags: false);
		}
		else
		{
			PopulateRigAndMedSupplies(allItems, eqId, null, mongoId2, 0, 1, 2, placeMags: false, forceRigFitForMags: false);
		}
	}

	private void PopulateRigAndMedSupplies(List<Item> allItems, string eqId, MongoId? magTplId, MongoId? ammoTplId, int magCap, int mw, int mh, bool placeMags, bool forceRigFitForMags)
	{
		bool num = allItems.Any((Item i) => i.ParentId == eqId && i.SlotId == "ArmorVest");
		Item item = allItems.FirstOrDefault((Item i) => i.ParentId == eqId && i.SlotId == "TacticalVest");
		Item item2 = null;
		TemplateItem templateItem = null;
		TemplateItem value = null;
		bool flag = item != null && templates.Items.TryGetValue(item.Template, out value) && value.Properties?.Grids != null && value.Properties.Grids.Any() && value != null && (!placeMags || CountRigMagCapacity(value, mw, mh) >= 2 || (!forceRigFitForMags && value.Properties?.Slots != null && value.Properties.Slots.Any()));
		if (!num && flag && value != null)
		{
			HashSet<string> gridNames = new HashSet<string>(from grid3 in value.Properties.Grids
				select grid3.Name ?? "" into n
				where n.Length > 0
				select n, StringComparer.Ordinal);
			RemoveGridChildrenRecursive(allItems, item.Id.ToString(), gridNames);
			item2 = item;
			templateItem = value;
		}
		else
		{
			string[] candidates = ((placeMags && (mw >= 2 || mh >= 3)) ? PreferredHeavyDrumRigs : PreferredStandardRigs);
			string text = (placeMags ? (PickBestRigForMag(mw, mh, candidates) ?? PickFirstValidTemplate(candidates)) : PickFirstValidTemplate(PreferredStandardRigs));
			if (!string.IsNullOrEmpty(text) && templates.Items.TryGetValue(new MongoId(text), out TemplateItem value2) && value2.Properties?.Grids != null)
			{
				item2 = ReplaceEquipmentSlotWithSingleItem(allItems, eqId, "TacticalVest", text);
				templateItem = value2;
			}
		}
		int num2 = 0;
		bool flag2 = false;
		if (item2 != null && templateItem?.Properties?.Grids != null)
		{
			foreach (Grid item6 in templateItem.Properties.Grids.ToList())
			{
				if (string.IsNullOrEmpty(item6.Name))
				{
					continue;
				}
				int valueOrDefault = (item6.Properties?.CellsH).GetValueOrDefault();
				int valueOrDefault2 = (item6.Properties?.CellsV).GetValueOrDefault();
				if (valueOrDefault <= 0 || valueOrDefault2 <= 0)
				{
					continue;
				}
				if (placeMags && magTplId.HasValue && ammoTplId.HasValue && num2 < 4 && TryPickMagOrientationForGrid(valueOrDefault, valueOrDefault2, mw, mh, out var effW, out var effH, out var rot, out var cols, out var rows))
				{
					for (int num3 = 0; num3 < rows; num3++)
					{
						if (num2 >= 4)
						{
							break;
						}
						for (int num4 = 0; num4 < cols; num4++)
						{
							if (num2 >= 4)
							{
								break;
							}
							AddFilledSpareMag(allItems, item2.Id.ToString(), item6.Name, num4 * effW, num3 * effH, rot, magTplId.Value, ammoTplId.Value, magCap);
							num2++;
						}
					}
				}
				else if (!flag2 && valueOrDefault >= 1 && valueOrDefault2 >= 2 && templates.Items.ContainsKey(new MongoId("544fb45d4bdc2dee738b4568")))
				{
					allItems.Add(new Item
					{
						Id = new MongoId(),
						Template = new MongoId("544fb45d4bdc2dee738b4568"),
						ParentId = item2.Id.ToString(),
						SlotId = item6.Name,
						Location = new ItemLocation
						{
							X = 0,
							Y = 0,
							R = ItemRotation.Horizontal,
							IsSearched = true
						},
						Upd = new Upd
						{
							MedKit = new UpdMedKit
							{
								HpResource = 400.0
							}
						}
					});
					flag2 = true;
				}
			}
		}
		if (placeMags && magTplId.HasValue && ammoTplId.HasValue && num2 < 4)
		{
			Item item3 = allItems.FirstOrDefault((Item i) => i.ParentId == eqId && i.SlotId == "Backpack");
			if (item3 != null && templates.Items.TryGetValue(item3.Template, out TemplateItem value3) && value3.Properties?.Grids != null)
			{
				Grid grid = value3.Properties.Grids.FirstOrDefault((Grid grid3) => !string.IsNullOrEmpty(grid3.Name));
				int valueOrDefault3 = (grid?.Properties?.CellsH).GetValueOrDefault();
				int valueOrDefault4 = (grid?.Properties?.CellsV).GetValueOrDefault();
				if (grid != null && !string.IsNullOrEmpty(grid.Name) && TryPickMagOrientationForGrid(valueOrDefault3, valueOrDefault4, mw, mh, out var effW2, out var effH2, out var rot2, out var cols2, out var rows2))
				{
					for (int num5 = 0; num5 < rows2; num5++)
					{
						if (num2 >= 4)
						{
							break;
						}
						for (int num6 = 0; num6 < cols2; num6++)
						{
							if (num2 >= 4)
							{
								break;
							}
							AddFilledSpareMag(allItems, item3.Id.ToString(), grid.Name, num6 * effW2, num5 * effH2, rot2, magTplId.Value, ammoTplId.Value, magCap);
							num2++;
						}
					}
				}
			}
		}
		Item item4 = allItems.FirstOrDefault((Item i) => i.ParentId == eqId && i.SlotId == "Pockets");
		if (item4 != null && templates.Items.TryGetValue(item4.Template, out TemplateItem value4) && value4.Properties?.Grids != null)
		{
			MongoId afakTpl = new MongoId("60098ad7c2240c0fe85c570a");
			MongoId ifakTpl = new MongoId("590c678286f77426c9660122");
			MongoId? mongoId = (templates.Items.ContainsKey(afakTpl) ? new MongoId?(afakTpl) : (templates.Items.ContainsKey(ifakTpl) ? new MongoId?(ifakTpl) : ((MongoId?)null)));
			int num7 = ((mongoId == afakTpl) ? 400 : 300);
			string pocketsId = item4.Id.ToString();
			bool flag3 = mongoId.HasValue && allItems.Any((Item i) => i.ParentId == pocketsId && (i.Template == afakTpl || i.Template == ifakTpl));
			if (mongoId.HasValue && !flag3)
			{
				foreach (Grid g in value4.Properties.Grids)
				{
					if (!string.IsNullOrEmpty(g.Name) && (g.Properties?.CellsH).GetValueOrDefault() >= 1 && (g.Properties?.CellsV).GetValueOrDefault() >= 1 && !allItems.Any((Item i) => i.ParentId == pocketsId && i.SlotId == g.Name))
					{
						allItems.Add(new Item
						{
							Id = new MongoId(),
							Template = mongoId.Value,
							ParentId = pocketsId,
							SlotId = g.Name,
							Location = new ItemLocation
							{
								X = 0,
								Y = 0,
								R = ItemRotation.Horizontal,
								IsSearched = true
							},
							Upd = new Upd
							{
								MedKit = new UpdMedKit
								{
									HpResource = num7
								}
							}
						});
						break;
					}
				}
			}
		}
		if (!ammoTplId.HasValue || !templates.Items.TryGetValue(ammoTplId.Value, out TemplateItem value5))
		{
			return;
		}
		Item item5 = allItems.FirstOrDefault((Item i) => i.ParentId == eqId && i.SlotId == "SecuredContainer");
		if (!(item5 != null) || !templates.Items.TryGetValue(item5.Template, out TemplateItem value6) || value6.Properties?.Grids == null)
		{
			return;
		}
		Grid? grid2 = value6.Properties.Grids.FirstOrDefault();
		string text2 = grid2?.Name;
		int valueOrDefault5 = (grid2?.Properties?.CellsH).GetValueOrDefault();
		int valueOrDefault6 = (grid2?.Properties?.CellsV).GetValueOrDefault();
		if (!string.IsNullOrEmpty(text2) && valueOrDefault5 >= 1 && valueOrDefault6 >= 1)
		{
			RemoveChildrenRecursive(allItems, item5.Id.ToString());
			int num8 = Math.Max(30, value5.Properties?.StackMaxSize ?? 60);
			int num9 = Math.Min(2, valueOrDefault5);
			for (int num10 = 0; num10 < num9; num10++)
			{
				allItems.Add(new Item
				{
					Id = new MongoId(),
					Template = ammoTplId.Value,
					ParentId = item5.Id.ToString(),
					SlotId = text2,
					Location = new ItemLocation
					{
						X = num10,
						Y = 0,
						R = ItemRotation.Horizontal,
						IsSearched = true
					},
					Upd = new Upd
					{
						StackObjectsCount = num8
					}
				});
			}
		}
	}

	private void EnsureLargeEmptyBackpackIfMissing(List<Item> items, string eqId)
	{
		if (!items.Any((Item i) => i.ParentId == eqId && i.SlotId == "Backpack"))
		{
			ReplaceEquipmentSlotWithSingleItem(items, eqId, "Backpack", PickFirstValidTemplate(PreferredBackpacks));
		}
	}

	private Item? ReplaceEquipmentSlotWithSingleItem(List<Item> items, string eqId, string slotId, string? tplId)
	{
		RemoveSlotSubtree(items, eqId, slotId);
		if (string.IsNullOrEmpty(tplId) || !templates.Items.ContainsKey(new MongoId(tplId)))
		{
			return null;
		}
		Item item = new Item
		{
			Id = new MongoId(),
			Template = new MongoId(tplId),
			ParentId = eqId,
			SlotId = slotId
		};
		items.Add(item);
		return item;
	}

	private static void RemoveSlotSubtree(List<Item> items, string parentId, string slotId)
	{
		List<string> list = (from i in items
			where i.ParentId == parentId && string.Equals(i.SlotId, slotId, StringComparison.OrdinalIgnoreCase)
			select i.Id.ToString()).ToList();
		if (list.Count == 0)
		{
			return;
		}
		HashSet<string> toRemove = new HashSet<string>(list, StringComparer.Ordinal);
		bool flag = true;
		while (flag)
		{
			flag = false;
			for (int num = 0; num < items.Count; num++)
			{
				string parentId2 = items[num].ParentId;
				if (!string.IsNullOrEmpty(parentId2) && toRemove.Contains(parentId2) && toRemove.Add(items[num].Id.ToString()))
				{
					flag = true;
				}
			}
		}
		items.RemoveAll((Item i) => toRemove.Contains(i.Id.ToString()));
	}

	private static List<Item> ExtractSubtreeWithNewIds(List<Item> items, string oldParentId, string slotId, string newParentId)
	{
		Item item = items.FirstOrDefault((Item i) => i.ParentId == oldParentId && i.SlotId == slotId);
		if (item == null)
		{
			return new List<Item>();
		}
		List<Item> list = new List<Item> { item };
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal) { item.Id.ToString() };
		bool flag = true;
		while (flag)
		{
			flag = false;
			foreach (Item item3 in items)
			{
				if (!string.IsNullOrEmpty(item3.ParentId) && hashSet.Contains(item3.ParentId) && hashSet.Add(item3.Id.ToString()))
				{
					list.Add(item3);
					flag = true;
				}
			}
		}
		Dictionary<string, MongoId> dictionary = list.ToDictionary<Item, string, MongoId>((Item x) => x.Id.ToString(), (Item _) => new MongoId(), StringComparer.Ordinal);
		List<Item> list2 = new List<Item>(list.Count);
		foreach (Item item4 in list)
		{
			Item item2 = item4 with
			{
				Id = dictionary[item4.Id.ToString()]
			};
			item2.ParentId = ((item4.Id == item.Id) ? newParentId : dictionary[item4.ParentId].ToString());
			list2.Add(item2);
		}
		return list2;
	}

	private void TopUpAllItems(List<Item> items)
	{
		for (int i = 0; i < items.Count; i++)
		{
			Item item = items[i];
			if (templates.Items.TryGetValue(item.Template, out TemplateItem value) && !(value.Properties == null))
			{
				if (value.Properties.MaxDurability.HasValue && value.Properties.MaxDurability.Value > 0.0)
				{
					double value2 = value.Properties.MaxDurability.Value;
					Upd? obj = item.Upd ?? new Upd();
					item.Upd = obj with
					{
						Repairable = new UpdRepairable
						{
							Durability = value2,
							MaxDurability = value2
						}
					};
				}
				if (value.Properties.MaxHpResource.HasValue && value.Properties.MaxHpResource.Value > 0)
				{
					double value3 = value.Properties.MaxHpResource.Value;
					Upd? obj2 = item.Upd ?? new Upd();
					item.Upd = obj2 with
					{
						MedKit = new UpdMedKit
						{
							HpResource = value3
						}
					};
				}
			}
		}
	}

	private static void RemoveChildrenRecursive(List<Item> items, string parentId)
	{
		List<string> list = (from i in items
			where i.ParentId == parentId
			select i.Id.ToString()).ToList();
		if (list.Count == 0)
		{
			return;
		}
		HashSet<string> toRemove = new HashSet<string>(list, StringComparer.Ordinal);
		bool flag = true;
		while (flag)
		{
			flag = false;
			for (int num = 0; num < items.Count; num++)
			{
				string parentId2 = items[num].ParentId;
				if (!string.IsNullOrEmpty(parentId2) && toRemove.Contains(parentId2) && toRemove.Add(items[num].Id.ToString()))
				{
					flag = true;
				}
			}
		}
		items.RemoveAll((Item i) => toRemove.Contains(i.Id.ToString()));
	}

	private static void RemoveGridChildrenRecursive(List<Item> items, string containerId, HashSet<string> gridNames)
	{
		List<string> list = (from i in items
			where i.ParentId == containerId && i.SlotId != null && gridNames.Contains(i.SlotId)
			select i.Id.ToString()).ToList();
		if (list.Count == 0)
		{
			return;
		}
		HashSet<string> toRemove = new HashSet<string>(list, StringComparer.Ordinal);
		bool flag = true;
		while (flag)
		{
			flag = false;
			for (int num = 0; num < items.Count; num++)
			{
				string parentId = items[num].ParentId;
				if (!string.IsNullOrEmpty(parentId) && toRemove.Contains(parentId) && toRemove.Add(items[num].Id.ToString()))
				{
					flag = true;
				}
			}
		}
		items.RemoveAll((Item i) => toRemove.Contains(i.Id.ToString()));
	}

	private static bool TryPickMagOrientationForGrid(int gh, int gv, int mw, int mh, out int effW, out int effH, out ItemRotation rot, out int cols, out int rows)
	{
		int num = ((gh >= mw && gv >= mh) ? (gh / mw) : 0);
		int num2 = ((gh >= mw && gv >= mh) ? (gv / mh) : 0);
		int num3 = num * num2;
		int num4 = ((gh >= mh && gv >= mw) ? (gh / mh) : 0);
		int num5 = ((gh >= mh && gv >= mw) ? (gv / mw) : 0);
		int num6 = num4 * num5;
		if (num3 <= 0 && num6 <= 0)
		{
			effW = (effH = (cols = (rows = 0)));
			rot = ItemRotation.Horizontal;
			return false;
		}
		if (num6 > num3)
		{
			effW = mh;
			effH = mw;
			rot = ItemRotation.Vertical;
			cols = num4;
			rows = num5;
			return true;
		}
		effW = mw;
		effH = mh;
		rot = ItemRotation.Horizontal;
		cols = num;
		rows = num2;
		return true;
	}

	private static int CountRigMagCapacity(TemplateItem rigTpl, int mw, int mh)
	{
		if (rigTpl?.Properties?.Grids == null)
		{
			return 0;
		}
		int num = 0;
		foreach (Grid grid in rigTpl.Properties.Grids)
		{
			int valueOrDefault = (grid.Properties?.CellsH).GetValueOrDefault();
			int valueOrDefault2 = (grid.Properties?.CellsV).GetValueOrDefault();
			if (TryPickMagOrientationForGrid(valueOrDefault, valueOrDefault2, mw, mh, out var _, out var _, out var _, out var cols, out var rows))
			{
				num += cols * rows;
			}
		}
		return num;
	}

	private string? PickBestRigForMag(int mw, int mh, string[] candidates)
	{
		string result = null;
		int num = 0;
		foreach (string text in candidates)
		{
			if (templates.Items.TryGetValue(new MongoId(text), out TemplateItem value) && (value.Properties?.Slots == null || !value.Properties.Slots.Any()))
			{
				int num2 = CountRigMagCapacity(value, mw, mh);
				if (num2 >= 4)
				{
					return text;
				}
				if (num2 > num)
				{
					num = num2;
					result = text;
				}
			}
		}
		return result;
	}

	private static void AddFilledSpareMag(List<Item> allItems, string containerId, string gridName, int x, int y, ItemRotation rot, MongoId magTpl, MongoId ammoTpl, int magCap)
	{
		Item item = new Item
		{
			Id = new MongoId(),
			Template = magTpl,
			ParentId = containerId,
			SlotId = gridName,
			Location = new ItemLocation
			{
				X = x,
				Y = y,
				R = rot,
				IsSearched = true
			}
		};
		allItems.Add(item);
		allItems.Add(new Item
		{
			Id = new MongoId(),
			Template = ammoTpl,
			ParentId = item.Id.ToString(),
			SlotId = "cartridges",
			Location = 0,
			Upd = new Upd
			{
				StackObjectsCount = magCap
			}
		});
	}

	private string? PickFirstValidTemplate(string[] candidates)
	{
		foreach (string text in candidates)
		{
			if (templates.Items.TryGetValue(new MongoId(text), out TemplateItem value) && (value.Properties?.Slots == null || !value.Properties.Slots.Any()))
			{
				return text;
			}
		}
		return null;
	}

	private List<Item> SelectLootAttachments(List<Item> parsed)
	{
		var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var hadChildren = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var unique = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
		foreach (var item in parsed)
		{
			if (item == null) continue;
			string id = item.Id.ToString();
			present.Add(id);
			if (!string.IsNullOrEmpty(item.ParentId)) hadChildren.Add(item.ParentId);
			if (!item.Id.IsEmpty && templates.Items.ContainsKey(item.Template))
				unique.TryAdd(id, item);
		}

		// The carrier's bag is normally absent. An in-batch parent that failed
		// validation must not turn its children into independent mail rewards.
		var children = unique.Values.ToLookup(item => item.ParentId ?? "", StringComparer.OrdinalIgnoreCase);
		var pending = new Queue<Item>(unique.Values.Where(item =>
			string.IsNullOrEmpty(item.ParentId) || !present.Contains(item.ParentId)));
		var accepted = new List<Item>(unique.Count);
		while (pending.TryDequeue(out var parent))
		{
			string parentId = parent.Id.ToString();
			var template = templates.Items[parent.Template];
			var props = template.Properties;
			HashSet<string>? occupied = null;
			bool hasChildren = false;
			foreach (var child in children[parentId])
			{
				string? slot = child.SlotId;
				if (string.IsNullOrWhiteSpace(slot) || slot == "hideout") continue;
				// Only a single attachment point is exclusive. 4.1.6 uses Location
				// for both indexed ammo stacks and grid positions.
				if (child.Location == null &&
					props?.Slots?.Any(s => s?.Name == slot && !(s.MaxCount > 1) && !(s.Properties?.MaxStackCount > 1)) == true &&
					props.Grids?.Any(g => g?.Name == slot) != true &&
					props.Cartridges?.Any(c => c?.Name == slot) != true &&
					props.StackSlots?.Any(s => s?.Name == slot) != true)
				{
					occupied ??= new HashSet<string>(StringComparer.Ordinal);
					if (!occupied.Add(slot)) continue;
				}
				pending.Enqueue(child);
				hasChildren = true;
			}
			// SPT refills an empty box. Do not regenerate rejected ammunition.
			if (!hasChildren && hadChildren.Contains(parentId) && template.Parent == BaseClasses.AMMO_BOX)
				continue;
			accepted.Add(parent);
		}
		return accepted;
	}

	public string SettleCarriedLoot(MongoId session, EchelonSettleRequest request)
	{
		try
		{
			if (request == null || string.IsNullOrWhiteSpace(request.itemsJson))
			{
				return JsonSerializer.Serialize(new
				{
					protocol = 1,
					count = 0
				});
			}
			var parsed = jsonUtil.Deserialize<List<Item>>(request.itemsJson);
			if (parsed == null)
				return JsonSerializer.Serialize(new { protocol = 1, count = 0, error = "Invalid items" });
			var accepted = SelectLootAttachments(parsed);
			if (accepted.Count == 0)
				return JsonSerializer.Serialize(new { protocol = 1, count = 0 });

			// The traversal emits parents before their children, so remap in one pass.
			var idMap = new Dictionary<string, MongoId>(StringComparer.OrdinalIgnoreCase);
			var attachments = new List<Item>(accepted.Count);
			int rootCount = 0;
			foreach (var original in accepted)
			{
				var item = original with { Id = new MongoId() };
				idMap.Add(original.Id.ToString(), item.Id);
				if (!string.IsNullOrEmpty(original.ParentId) && idMap.TryGetValue(original.ParentId, out var parent))
				{
					item.ParentId = parent.ToString();
				}
				else
				{
					item.ParentId = null;
					item.SlotId = null;
					item.Location = null;
					rootCount++;
				}
				attachments.Add(item);
			}
			string carriers = ((request.escortNames != null && request.escortNames.Length != 0) ? string.Join("、", request.escortNames.Where((string n) => !string.IsNullOrWhiteSpace(n))) : "外勤小队");
			string message = request.englishMail ? $"[Elmo · Refitting Room] Commander, your squad ({carriers}) brought back {rootCount} item(s). They are attached to this message." : $"【艾莫号·整备室】指挥官，外勤小队（{carriers}）携行的 {rootCount} 件物资，美玲已经帮您清点入库啦，请查收附件~";
			// Invalid requests may be retried. Once delivery starts, even an exception
			// does not prove the mail wasn't committed.
			PruneSettledRaids();
			if (!string.IsNullOrWhiteSpace(request.raidId) &&
				!settledRaidIds.TryAdd(session + ":" + request.raidId, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
				return JsonSerializer.Serialize(new { protocol = 1, count = 0, duplicate = true });
			mailService.SendSystemMessageToPlayer(session, message, attachments, 604800L);
			log.Info($"[GFL2-Echelon] Delivered {rootCount} root item(s) ({attachments.Count} total nodes) via system mail to {session}.");
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				count = rootCount
			});
		}
		catch (Exception ex)
		{
			log.Error($"[GFL2-Echelon] SettleCarriedLoot failed: {ex}");
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = ex.Message,
				count = 0
			});
		}
	}

	private void PruneSettledRaids()
	{
		if (settledRaidIds.Count < 128)
		{
			return;
		}
		long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 7200;
		foreach (KeyValuePair<string, long> settledRaidId in settledRaidIds)
		{
			if (settledRaidId.Value < num)
			{
				settledRaidIds.TryRemove(settledRaidId.Key, out var _);
			}
		}
	}

	private static bool IsMeleeDoll(string? dollId)
	{
		string text = ExtractDollSlug(dollId ?? "");
		if (!string.IsNullOrEmpty(text))
		{
			return MeleeRoleDollSlugs.Contains(text);
		}
		return false;
	}

	public EchelonServerService(SaveServer saveServer, TemplateTable templateTable, GlobalTable globalTable, BotTable bots, BotGenerator botGen, MatchBotDetailsCacheService matchBotCache, MailSendService mailSendService, JsonUtil json, ISptLogger<EchelonServerService> logger)
	{
		saves = saveServer;
		templates = templateTable;
		globals = globalTable;
		botTable = bots;
		botGenerator = botGen;
		botCache = matchBotCache;
		mailService = mailSendService;
		jsonUtil = json;
		log = logger;
	}

	public string PreviewVanillaEnemy(MongoId session, EchelonEnemyPreviewRequest request)
	{
		try
		{
			string text = (request?.roleKey ?? "").Trim();
			if (text.StartsWith("role.", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(5);
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				text = "assault";
			}
			if (text.Length > 64)
			{
				goto IL_00a3;
			}
			if (!EnemyPreviewRoleFallbacks.ContainsKey(text))
			{
				BotTable obj = botTable;
				if (((object)obj == null || obj.Types?.ContainsKey(text.ToLowerInvariant()) != true) && text != "civilian")
				{
					goto IL_00a3;
				}
			}
			goto IL_00a9;
			IL_00a3:
			text = "assault";
			goto IL_00a9;
			IL_00a9:
			if (cachedEnemyPreviewJson.TryGetValue(text, out string value) && !string.IsNullOrEmpty(value))
			{
				return JsonSerializer.Serialize(new
				{
					protocol = 1,
					roleKey = text,
					profileJson = value
				});
			}
			List<string> list = new List<string>(6);
			if (EnemyPreviewRoleFallbacks.TryGetValue(text, out string[] value2))
			{
				list.AddRange(value2);
			}
			else
			{
				list.Add(text);
			}
			if (!list.Any((string c) => string.Equals(c, "assault", StringComparison.OrdinalIgnoreCase)))
			{
				list.Add("assault");
			}
			Dictionary<string, BotType> dictionary = botTable?.Types;
			int num = Math.Clamp(GetRealPlayerProfile(session)?.CharacterData?.PmcData?.Info?.Level ?? 35, 20, 79);
			BotBase botBase = null;
			string text2 = "";
			foreach (string item in list)
			{
				string text3 = item.ToLowerInvariant();
				if (dictionary != null && (!dictionary.TryGetValue(text3, out var value3) || value3?.BotAppearance?.Body == null || value3.BotAppearance.Body.Count == 0))
				{
					continue;
				}
				bool isPmc = text3 == "pmcusec" || text3 == "pmcbear";
				object obj2;
				switch (text3)
				{
				default:
					obj2 = "Savage";
					break;
				case "pmcusec":
				case "usec":
					obj2 = "Usec";
					break;
				case "pmcbear":
				case "bear":
					obj2 = "Bear";
					break;
				}
				string side = (string)obj2;
				string[] array = new string[4] { "normal", "hard", "easy", "impossible" };
				foreach (string botDifficulty in array)
				{
					try
					{
						BotGenerationDetails botGenerationDetails = new BotGenerationDetails
						{
							IsPmc = isPmc,
							Role = item,
							RoleLowercase = text3,
							Side = side,
							PlayerLevel = num,
							BotLevel = num,
							BotCountToGenerate = 1,
							BotDifficulty = botDifficulty,
							Location = "bigmap",
							ClearBotContainerCacheAfterGeneration = true
						};
						botBase = botGenerator.PrepareAndGenerateBot(session, botGenerationDetails);
						if (botBase != null)
						{
							text2 = item;
							break;
						}
					}
					catch
					{
					}
				}
				if (botBase != null)
				{
					break;
				}
			}
			if (botBase == null)
			{
				return JsonSerializer.Serialize(new
				{
					protocol = 1,
					error = "failed to generate vanilla enemy preview",
					roleKey = text,
					profileJson = ""
				});
			}
			botBase.Id = new MongoId();
			botBase.Aid = 8990000 + Math.Abs(text.GetHashCode() % 9000);
			if (string.Equals(text, "civilian", StringComparison.OrdinalIgnoreCase) && string.Equals(text2, "assault", StringComparison.OrdinalIgnoreCase) && botBase.Inventory?.Items != null && botBase.Inventory.Equipment.HasValue)
			{
				string text4 = botBase.Inventory.Equipment.Value.ToString();
				HashSet<string> blockedRoots = new HashSet<string>(StringComparer.Ordinal);
				foreach (Item item2 in botBase.Inventory.Items)
				{
					if (item2 != null && item2.ParentId?.ToString() == text4 && !string.IsNullOrEmpty(item2.SlotId) && CivilianStripSlotIds.Contains(item2.SlotId))
					{
						blockedRoots.Add(item2.Id.ToString());
					}
				}
				if (blockedRoots.Count > 0)
				{
					bool flag;
					do
					{
						flag = false;
						foreach (Item item3 in botBase.Inventory.Items)
						{
							if (item3 != null && item3.ParentId != null && blockedRoots.Contains(item3.ParentId.ToString()) && blockedRoots.Add(item3.Id.ToString()))
							{
								flag = true;
							}
						}
					}
					while (flag);
					botBase.Inventory.Items.RemoveAll((Item it) => it != null && blockedRoots.Contains(it.Id.ToString()));
				}
			}
			string text5 = jsonUtil.Serialize(botBase) ?? "";
			if (!string.IsNullOrEmpty(text5))
			{
				cachedEnemyPreviewJson[text] = text5;
			}
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				roleKey = text,
				resolvedRole = text2,
				profileJson = text5
			});
		}
		catch (Exception ex)
		{
			log.Warning("[GFL2-CharacterAppearance] Vanilla enemy preview generation failed for '" + request?.roleKey + "': " + ex.Message);
			return JsonSerializer.Serialize(new
			{
				protocol = 1,
				error = ex.Message,
				roleKey = (request?.roleKey ?? ""),
				profileJson = ""
			});
		}
	}

	internal EscortPreview[] GetActiveSessionEscorts(MongoId session)
	{
		string owner = session.ToString();
		long tickCount = Environment.TickCount64;
		activeOwnerTimes[owner] = tickCount;
		foreach (KeyValuePair<string, long> activeOwnerTime in activeOwnerTimes)
		{
			if (tickCount - activeOwnerTime.Value > 180000 && activeOwnerTimes.TryRemove(activeOwnerTime.Key, out var _))
			{
				activeSessionEscorts.TryRemove(activeOwnerTime.Key, out EscortPreview[] _);
			}
		}
		return activeSessionEscorts.SelectMany<KeyValuePair<string, EscortPreview[]>, EscortPreview>((KeyValuePair<string, EscortPreview[]> pair) => (!(pair.Key == owner)) ? pair.Value.Select((EscortPreview x) => x with
		{
			nickname = "",
			peer = true
		}) : pair.Value).ToArray();
	}

	private SptProfile? GetRealPlayerProfile(MongoId session)
	{
		if (!saves.ProfileExists(session))
		{
			return null;
		}
		SptProfile value = saves.GetProfile(session);
		if (value?.CharacterData?.PmcData?.Id?.ToString() != session.ToString())
		{
			saves.GetProfiles().TryGetValue(session, out value);
		}
		return value;
	}

	private string ResolveItemShortName(MongoId tplId)
	{
		if (templates.Items.TryGetValue(tplId, out TemplateItem value))
		{
			if (!string.IsNullOrWhiteSpace(value.Properties?.ShortName))
			{
				return value.Properties.ShortName;
			}
			if (!string.IsNullOrWhiteSpace(value.Name))
			{
				return value.Name;
			}
		}
		return tplId.ToString();
	}

	private static string ExtractDollSlug(string dollId)
	{
		if (string.IsNullOrEmpty(dollId))
		{
			return "";
		}
		string[] array = dollId.Split('.');
		if (array.Length < 2 || !string.Equals(array[0], "gfl2", StringComparison.OrdinalIgnoreCase))
		{
			return array[0];
		}
		return array[1];
	}
}
