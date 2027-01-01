using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace Gfl2.ExiliumProgression.Server
{
    /// <summary>
    /// Registers fully self-contained, independent placeholder signature weapons, fixed-capacity magazines,
    /// zero-modifier skeleton parts, tier-calibrated barrels, and non-transferable signature ammo under
    /// reserved MongoId segments 69f20010..69f20014.
    ///
    /// Architecture:
    /// - Reuses vanilla EFT weapon/magazine/part Prefab.path skeletons for native animations, grip IK, and icons,
    ///   while isolating every template ID from vanilla items so third-party weapon/balance mods cannot perturb
    ///   escort stats and escort stats never pollute Commander, enemies, or loot pools.
    /// - All 14 groups x 6 tiers (84 entries) bake exact monotonic Ergo, Vertical/Horizontal Recoil, MOA, RPM,
    ///   fire modes, fixed magazine capacity, and tier-specific ammo properties directly into private templates.
    /// - Client WeaponSoundPlayer swaps gunshot SoundBanks to match each tier's actual ammo caliber.
    /// </summary>
    [Injectable(TypePriority = 196000)]
    public sealed partial class ExiliumSignatureWeaponDatabase : IOnLoad
    {
        public static ExiliumSignatureWeaponDatabase? Instance { get; private set; }

        private const string BarrelParentId = "555ef6e44bdc2de9068b457e";
        private const double MoaToCoiFactor = 2.9089 / 100.0;

        // 7 donor skeletons (vanilla EFT templates cloned for Prefab.path animations/rigging only)
        private const int SkelHg    = 1; // HK USP .45 (Holster, 30 RPM single)
        private const int SkelSmg   = 2; // HK MP7A1 (FirstPrimaryWeapon, 950 RPM auto)
        private const int SkelArStd = 3; // AK-12 (FirstPrimaryWeapon, 700 RPM auto)
        private const int SkelArVan = 4; // HK 416A5 (FirstPrimaryWeapon, 850 RPM auto)
        private const int SkelSg    = 5; // Saiga-12K FA (FirstPrimaryWeapon, 450 RPM auto)
        private const int SkelMg    = 6; // PKM (FirstPrimaryWeapon, 650 RPM auto)
        private const int SkelRf    = 7; // SV-98 (FirstPrimaryWeapon, 30 RPM bolt-action single)

        private sealed record SkeletonSpec(
            int Id,
            string Key,
            string DonorWeaponTpl,
            string TargetSlot,
            string[] FireModes,
            string DefaultFireMode);

        private sealed record AmmoSpec(string VanillaTpl, string DisplayName, double? OverrideDamage = null, int? OverridePen = null);

        private sealed record GroupSpec(
            int Index, // 1..14
            string Key,
            string DisplayName,
            int SkeletonId,
            int Rpm,
            int MagCapacity,
            string DonorMagTpl,
            int MagWidth,
            int MagHeight,
            double ErgoLv1, double ErgoLv6,
            double VRecLv1, double VRecLv6,
            double HRecLv1, double HRecLv6,
            double MoaLv1,  double MoaLv6,
            AmmoSpec[] Tiers);

        private sealed class PartBlueprintNode
        {
            public string OrigId = "";
            public string? OrigParentId;
            public string SlotId = "";
            public string OrigTpl = "";
            public string ClonedTpl = "";
            public bool IsBarrel;
            public bool IsMagazine;
        }

        private sealed class SkeletonRuntime
        {
            public SkeletonSpec Spec = null!;
            public string RootOrigId = "";
            public List<PartBlueprintNode> Nodes = new();
            public PartBlueprintNode? BarrelNode;
            public string? BarrelParentClonedTpl;
        }

        private sealed class TierWeaponRecord
        {
            public GroupSpec Group = null!;
            public int Tier;
            public string TargetSlot = "FirstPrimaryWeapon";
            public string DefaultFireMode = "fullauto";
            public string WeaponTpl = "";
            public string MagTpl = "";
            public string AmmoTpl = "";
            public string? BarrelTpl;
            public string Caliber = "";
        }

        private readonly QuestConfig quests;
        private readonly CustomItemService customItemService;
        private readonly TemplateTable templates;
        private readonly GlobalTable globals;
        private readonly LocaleTable locales;
        private readonly ISptLogger<ExiliumSignatureWeaponDatabase> log;

        private readonly Dictionary<int, SkeletonRuntime> skeletons = new();
        private readonly Dictionary<(string groupKey, int tier), TierWeaponRecord> tierRecords = new();
        private readonly Dictionary<string, string> zhLocaleOverrides = new(StringComparer.Ordinal);
        private Dictionary<MongoId, string> handbookParentByTpl = new();
        private volatile bool initialized;

        public ExiliumSignatureWeaponDatabase(
            QuestConfig questConfig,
            CustomItemService customItems,
            TemplateTable templateTable,
            GlobalTable globalTable,
            LocaleTable localeTable,
            ISptLogger<ExiliumSignatureWeaponDatabase> logger)
        {
            quests = questConfig;
            customItemService = customItems;
            templates = templateTable;
            globals = globalTable;
            locales = localeTable;
            log = logger;
            Instance = this;
        }

        private static string MakeTpl(int segment, int code) => $"69f2{segment:x4}00000000{code:x8}";
        private static string MakeAmmoTpl(int groupIndex, int tier)   => MakeTpl(0x0010, (groupIndex << 8) | tier);
        private static string MakePartTpl(int skeletonId, int partNo) => MakeTpl(0x0011, (skeletonId << 8) | partNo);
        private static string MakeMagTpl(int groupIndex, int tier)    => MakeTpl(0x0012, (groupIndex << 8) | tier);
        private static string MakeBarrelTpl(int groupIndex, int tier) => MakeTpl(0x0013, (groupIndex << 8) | tier);
        private static string MakeWeaponTpl(int groupIndex, int tier) => MakeTpl(0x0014, (groupIndex << 8) | tier);

        private static double Interp(double lv1, double lv6, int tier, int decimals)
        {
            double v = lv1 + (lv6 - lv1) * (tier - 1) / 5.0;
            return Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        }

        public Task OnLoadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            handbookParentByTpl = templates.Handbook?.Items?
                .Where(h => h != null && !string.IsNullOrEmpty(h.ParentId.ToString()))
                .GroupBy(h => h.Id)
                .ToDictionary(g => g.Key, g => g.First().ParentId.ToString())
                ?? new Dictionary<MongoId, string>();

            int partsCreated = 0;
            int ammoCreated = 0;
            int magsCreated = 0;
            int barrelsCreated = 0;
            int weaponsCreated = 0;

            // 1. Build private zero-modifier skeleton part blueprints for all 7 donor platforms
            foreach (var skel in SkeletonSpecs)
            {
                if (!BuildSkeletonParts(skel, ref partsCreated))
                    log.Warning($"[ExiliumSigWeapons] Failed to build donor skeleton '{skel.Key}' ({skel.DonorWeaponTpl}).");
            }

            // Collect per-skeleton nested barrel IDs (e.g. HK416A5 mod_reciever -> mod_barrel)
            var barrelIdsByParentPart = new Dictionary<string, HashSet<MongoId>>(StringComparer.Ordinal);

            // 2. Register all 14 groups x 6 tiers = 84 independent ammo / mag / barrel / weapon templates
            foreach (var grp in GroupSpecs)
            {
                if (!skeletons.TryGetValue(grp.SkeletonId, out var skelRt))
                    continue;

                for (int tier = 1; tier <= 6; tier++)
                {
                    var ammoSpec = grp.Tiers[tier - 1];
                    string ammoIdStr = MakeAmmoTpl(grp.Index, tier);
                    string magIdStr = MakeMagTpl(grp.Index, tier);
                    string wpnIdStr = MakeWeaponTpl(grp.Index, tier);

                    double targetErgo = Interp(grp.ErgoLv1, grp.ErgoLv6, tier, 2);
                    double targetVRec = Interp(grp.VRecLv1, grp.VRecLv6, tier, 2);
                    double targetHRec = Interp(grp.HRecLv1, grp.HRecLv6, tier, 2);
                    double targetMoa  = Interp(grp.MoaLv1,  grp.MoaLv6,  tier, 3);
                    double targetCoi  = Math.Round(targetMoa * MoaToCoiFactor, 6, MidpointRounding.AwayFromZero);

                    if (!CloneSignatureAmmo(ammoSpec, ammoIdStr, grp, tier, out string resolvedCaliber))
                        continue;
                    ammoCreated++;

                    if (!CloneSignatureMagazine(grp, tier, magIdStr, ammoIdStr))
                        continue;
                    magsCreated++;

                    string? tierBarrelIdStr = null;
                    if (skelRt.BarrelNode != null)
                    {
                        tierBarrelIdStr = MakeBarrelTpl(grp.Index, tier);
                        if (!CloneTierBarrel(skelRt, tierBarrelIdStr, grp, tier, targetCoi))
                            continue;
                        barrelsCreated++;

                        if (!string.IsNullOrEmpty(skelRt.BarrelParentClonedTpl))
                        {
                            if (!barrelIdsByParentPart.TryGetValue(skelRt.BarrelParentClonedTpl, out var set))
                            {
                                set = new HashSet<MongoId>();
                                barrelIdsByParentPart[skelRt.BarrelParentClonedTpl] = set;
                            }
                            set.Add(new MongoId(tierBarrelIdStr));
                        }
                    }

                    if (!CloneSignatureWeapon(skelRt, grp, tier, wpnIdStr, magIdStr, ammoIdStr, tierBarrelIdStr,
                            resolvedCaliber, targetErgo, targetVRec, targetHRec, targetCoi))
                        continue;
                    weaponsCreated++;

                    tierRecords[(grp.Key, tier)] = new TierWeaponRecord
                    {
                        Group = grp,
                        Tier = tier,
                        TargetSlot = skelRt.Spec.TargetSlot,
                        DefaultFireMode = skelRt.Spec.DefaultFireMode,
                        WeaponTpl = wpnIdStr,
                        MagTpl = magIdStr,
                        AmmoTpl = ammoIdStr,
                        BarrelTpl = tierBarrelIdStr,
                        Caliber = resolvedCaliber
                    };
                }
            }

            // 3. Patch nested receiver->barrel filters (e.g. HK416A5 mod_reciever accepts all 6 Vanguard AR barrels)
            foreach (var kv in barrelIdsByParentPart)
            {
                if (templates.Items.TryGetValue(new MongoId(kv.Key), out var parentTpl))
                    SetSlotFilter(parentTpl.Properties?.Slots, "mod_barrel", kv.Value);
            }

            // 4. Keep Chinese locale labels crisp when client fetches locale table
            foreach (string lang in new[] { "ch", "zh-cn" })
            {
                if (locales.Global.TryGetValue(lang, out var lazy) && lazy != null)
                {
                    lazy.AddTransformer(dict =>
                    {
                        if (dict == null) return dict;
                        foreach (var kv in zhLocaleOverrides)
                            dict[kv.Key] = kv.Value;
                        return dict;
                    });
                }
            }

            initialized = weaponsCreated > 0;
            log.Info($"[ExiliumSigWeapons] Independent signature arsenal ready: {weaponsCreated} weapons | {magsCreated} mags | {ammoCreated} ammo | {barrelsCreated} barrels | {partsCreated} skeleton parts.");
            return Task.CompletedTask;
        }

        private bool BuildSkeletonParts(SkeletonSpec spec, ref int partsCreated)
        {
            if (globals.ItemPresets == null || !templates.Items.ContainsKey(new MongoId(spec.DonorWeaponTpl)))
                return false;

            Preset? stock = null;
            foreach (var pr in globals.ItemPresets.Values)
            {
                if (pr?.Items == null || pr.Items.Count < 2) continue;
                var root = pr.Items.FirstOrDefault(i => i.Id == pr.Parent);
                if (root == null || root.Template.ToString() != spec.DonorWeaponTpl) continue;
                if (pr.Items.Any(i => !templates.Items.ContainsKey(i.Template))) continue;
                if (stock == null || (pr.ChangeWeaponName == false && stock.ChangeWeaponName == true) || pr.Items.Count > stock.Items.Count)
                    stock = pr;
            }
            if (stock?.Items == null)
                return false;

            var rt = new SkeletonRuntime
            {
                Spec = spec,
                RootOrigId = stock.Parent.ToString()
            };

            var nodesByOrigId = new Dictionary<string, PartBlueprintNode>(StringComparer.Ordinal);
            int partSeq = 1;
            foreach (var item in stock.Items)
            {
                if (item.Id == stock.Parent) continue;
                // Only clone the gun and its parts. The selected tier supplies ammunition.
                if (item.SlotId == "cartridges" || item.SlotId?.StartsWith("patron_in_weapon", StringComparison.Ordinal) == true) continue;
                string origTplStr = item.Template.ToString();
                if (!templates.Items.TryGetValue(item.Template, out var partItemTpl))
                    continue;

                bool isMag = string.Equals(item.SlotId, "mod_magazine", StringComparison.Ordinal);
                bool isBarrel = string.Equals(partItemTpl.Parent.ToString(), BarrelParentId, StringComparison.Ordinal) ||
                                string.Equals(item.SlotId, "mod_barrel", StringComparison.Ordinal);

                var node = new PartBlueprintNode
                {
                    OrigId = item.Id.ToString(),
                    OrigParentId = item.ParentId,
                    SlotId = item.SlotId ?? "",
                    OrigTpl = origTplStr,
                    IsBarrel = isBarrel,
                    IsMagazine = isMag
                };

                if (!isMag && !isBarrel)
                {
                    string clonedId = MakePartTpl(spec.Id, partSeq++);
                    if (!CloneZeroStatPart(origTplStr, clonedId, $"gfl2_sigpart_{spec.Key}_{partSeq - 1}", $"追放专武组件 ({spec.Key})"))
                        return false;
                    node.ClonedTpl = clonedId;
                    partsCreated++;
                }

                if (isBarrel)
                    rt.BarrelNode = node;

                rt.Nodes.Add(node);
                nodesByOrigId[node.OrigId] = node;
            }

            // Rewire parent->child slot filters between cloned skeleton parts (accumulating per parent+slot)
            var slotTargets = new Dictionary<(string parentTpl, string slotName), HashSet<MongoId>>();
            foreach (var node in rt.Nodes)
            {
                if (node.IsMagazine || string.IsNullOrEmpty(node.OrigParentId))
                    continue;
                if (string.Equals(node.OrigParentId, rt.RootOrigId, StringComparison.Ordinal))
                    continue;

                if (nodesByOrigId.TryGetValue(node.OrigParentId, out var parentNode))
                {
                    if (node.IsBarrel)
                    {
                        rt.BarrelParentClonedTpl = parentNode.ClonedTpl;
                        continue;
                    }
                    if (!parentNode.IsBarrel && !string.IsNullOrEmpty(parentNode.ClonedTpl) && !string.IsNullOrEmpty(node.ClonedTpl))
                    {
                        var key = (parentNode.ClonedTpl, node.SlotId);
                        if (!slotTargets.TryGetValue(key, out var set))
                        {
                            set = new HashSet<MongoId>();
                            slotTargets[key] = set;
                        }
                        set.Add(new MongoId(node.ClonedTpl));
                    }
                }
            }
            foreach (var kv in slotTargets)
            {
                if (templates.Items.TryGetValue(new MongoId(kv.Key.parentTpl), out var parentTpl))
                    SetSlotFilter(parentTpl.Properties?.Slots, kv.Key.slotName, kv.Value);
            }

            skeletons[spec.Id] = rt;
            return true;
        }

        private bool CloneZeroStatPart(string donorTplStr, string newTplStr, string internalName, string displayName)
        {
            var donorId = new MongoId(donorTplStr);
            if (!templates.Items.TryGetValue(donorId, out var donor))
                return false;

            var props = new TemplateItemProperties
            {
                Ergonomics = 0,
                Recoil = 0,
                Accuracy = 0,
                Velocity = 0,
                Loudness = 0,
                ExaminedByDefault = true,
                CanSellOnRagfair = false
            };

            if (!ClonePrivateItem(donorId, donor.Parent, newTplStr, internalName, displayName, "专武组件", "格里芬外勤人形独立专武结构占位部件。", props))
                return false;

            if (templates.Items.TryGetValue(new MongoId(newTplStr), out var created) && created.Properties != null)
            {
                created.Properties.ConflictingItems = new HashSet<MongoId>();
                created.Properties.Ergonomics = 0;
                created.Properties.Recoil = 0;
                created.Properties.Accuracy = 0;
                created.Properties.Velocity = 0;
                created.Properties.Loudness = 0;
                created.Properties.Foldable = false;
                created.Properties.FoldedSlot = "";
            }
            return true;
        }

        // SPT's FixShotgunDispersions only visits vanilla IDs. EFT reads both JSON
        // spellings into one field, so a cloned lowercase value can undo the fix.
        private static void SyncShotgunDispersion(GroupSpec grp, TemplateItemProperties clone)
        {
            if (grp.SkeletonId == SkelSg && clone.ShotgunDispersion.HasValue)
                clone.shotgunDispersion = clone.ShotgunDispersion;
        }

        private bool CloneTierBarrel(SkeletonRuntime skelRt, string newBarrelTplStr, GroupSpec grp, int tier, double targetCoi)
        {
            var barrelNode = skelRt.BarrelNode;
            if (barrelNode == null) return false;
            var donorId = new MongoId(barrelNode.OrigTpl);
            if (!templates.Items.TryGetValue(donorId, out var donor))
                return false;

            var props = new TemplateItemProperties
            {
                Ergonomics = 0,
                Recoil = 0,
                Accuracy = 0,
                Velocity = 0,
                Loudness = 0,
                CenterOfImpact = targetCoi,
                ExaminedByDefault = true,
                CanSellOnRagfair = false
            };

            string name = $"追放专武枪管 · {grp.DisplayName} Lv.{tier}";
            if (!ClonePrivateItem(donorId, donor.Parent, newBarrelTplStr, $"gfl2_sigbarrel_{grp.Key}_t{tier}", name, $"专武枪管 Lv.{tier}", "格里芬外勤人形素体定标枪管。", props))
                return false;

            if (templates.Items.TryGetValue(new MongoId(newBarrelTplStr), out var created) && created.Properties != null)
            {
                created.Properties.ConflictingItems = new HashSet<MongoId>();
                created.Properties.Ergonomics = 0;
                created.Properties.Recoil = 0;
                created.Properties.Accuracy = 0;
                created.Properties.Velocity = 0;
                created.Properties.Loudness = 0;
                created.Properties.Foldable = false;
                created.Properties.FoldedSlot = "";
                created.Properties.CenterOfImpact = targetCoi;
                SyncShotgunDispersion(grp, created.Properties);

                // Point barrel child slots (muzzle, gas block, etc.) to our private cloned children
                foreach (var child in skelRt.Nodes)
                {
                    if (string.Equals(child.OrigParentId, barrelNode.OrigId, StringComparison.Ordinal) && !string.IsNullOrEmpty(child.ClonedTpl))
                        SetSlotFilter(created.Properties.Slots, child.SlotId, new HashSet<MongoId> { new MongoId(child.ClonedTpl) });
                }
            }
            return true;
        }

        private bool CloneSignatureAmmo(AmmoSpec spec, string newAmmoTplStr, GroupSpec grp, int tier, out string caliber)
        {
            caliber = "";
            var donorId = new MongoId(spec.VanillaTpl);
            if (!templates.Items.TryGetValue(donorId, out var donor))
                return false;

            caliber = donor.Properties?.Caliber ?? "";
            var props = new TemplateItemProperties
            {
                ExaminedByDefault = true,
                CanSellOnRagfair = false,
                BackgroundColor = "yellow"
            };
            if (spec.OverrideDamage.HasValue) props.Damage = spec.OverrideDamage.Value;
            if (spec.OverridePen.HasValue) props.PenetrationPower = spec.OverridePen.Value;

            string dispName = $"专武弹药 · {spec.DisplayName}";
            string shortName = spec.DisplayName;
            string desc = $"艾莫号外勤人形专武配发弹药（{grp.DisplayName} 素体 Lv.{tier}），仅适配格里芬专武系统。";

            if (!ClonePrivateItem(donorId, donor.Parent, newAmmoTplStr, $"gfl2_sigammo_{grp.Key}_t{tier}", dispName, shortName, desc, props))
                return false;

            if (templates.Items.TryGetValue(new MongoId(newAmmoTplStr), out var created) && created.Properties != null)
            {
                created.Properties.CanSellOnRagfair = false;
                created.Properties.ExaminedByDefault = true;
                if (spec.OverrideDamage.HasValue) created.Properties.Damage = spec.OverrideDamage.Value;
                if (spec.OverridePen.HasValue) created.Properties.PenetrationPower = spec.OverridePen.Value;
            }
            return true;
        }

        private bool CloneSignatureMagazine(GroupSpec grp, int tier, string newMagTplStr, string ammoTplStr)
        {
            var donorId = new MongoId(grp.DonorMagTpl);
            if (!templates.Items.TryGetValue(donorId, out var donor))
                return false;

            var props = new TemplateItemProperties
            {
                Ergonomics = 0,
                LoadUnloadModifier = 0,
                CheckTimeModifier = 0,
                MalfFeedChance = 0,
                MalfMisfireChance = 0,
                Width = grp.MagWidth,
                Height = grp.MagHeight,
                ExaminedByDefault = true,
                CanSellOnRagfair = false,
                BackgroundColor = "yellow"
            };

            string dispName = $"专武弹匣 · {grp.DisplayName} ({grp.MagCapacity}发)";
            string shortName = $"{grp.MagCapacity}发专匣";
            string desc = $"格里芬外勤人形独立配发弹匣（{grp.DisplayName} Lv.{tier} · 容量 {grp.MagCapacity} 发）。";

            if (!ClonePrivateItem(donorId, donor.Parent, newMagTplStr, $"gfl2_sigmag_{grp.Key}_t{tier}", dispName, shortName, desc, props))
                return false;

            if (templates.Items.TryGetValue(new MongoId(newMagTplStr), out var created) && created.Properties != null)
            {
                created.Properties.ConflictingItems = new HashSet<MongoId>();
                created.Properties.Ergonomics = 0;
                created.Properties.LoadUnloadModifier = 0;
                created.Properties.CheckTimeModifier = 0;
                created.Properties.MalfFeedChance = 0;
                created.Properties.MalfMisfireChance = 0;
                created.Properties.Width = grp.MagWidth;
                created.Properties.Height = grp.MagHeight;

                var ammoSet = new HashSet<MongoId> { new MongoId(ammoTplStr) };
                if (created.Properties.Cartridges != null)
                {
                    foreach (var cart in created.Properties.Cartridges)
                    {
                        if (cart == null) continue;
                        cart.MaxCount = grp.MagCapacity;
                        if (cart.Properties?.Filters != null)
                        {
                            foreach (var flt in cart.Properties.Filters)
                            {
                                if (flt != null) flt.Filter = new HashSet<MongoId>(ammoSet);
                            }
                        }
                    }
                }
            }
            return true;
        }

        private bool CloneSignatureWeapon(
            SkeletonRuntime skelRt,
            GroupSpec grp,
            int tier,
            string newWpnTplStr,
            string magTplStr,
            string ammoTplStr,
            string? tierBarrelTplStr,
            string caliber,
            double targetErgo,
            double targetVRec,
            double targetHRec,
            double targetCoi)
        {
            var donorId = new MongoId(skelRt.Spec.DonorWeaponTpl);
            if (!templates.Items.TryGetValue(donorId, out var donor))
                return false;

            var ammoId = new MongoId(ammoTplStr);
            var magId = new MongoId(magTplStr);
            var fireModes = new HashSet<string>(skelRt.Spec.FireModes, StringComparer.OrdinalIgnoreCase);

            var props = new TemplateItemProperties
            {
                Ergonomics = targetErgo,
                RecoilForceUp = targetVRec,
                RecoilForceBack = targetHRec,
                CenterOfImpact = targetCoi,
                BFirerate = grp.Rpm,
                WeapFireType = fireModes,
                AmmoCaliber = string.IsNullOrEmpty(caliber) ? donor.Properties?.AmmoCaliber : caliber,
                DefAmmo = ammoId,
                DefMagType = magId,
                Foldable = false,
                FoldedSlot = "",
                AllowJam = false,
                AllowFeed = false,
                AllowMisfire = false,
                AllowSlide = false,
                AllowOverheat = false,
                CanUnloadAmmoByPlayer = false,
                ExaminedByDefault = true,
                CanSellOnRagfair = false,
                BackgroundColor = "yellow"
            };

            string ammoName = grp.Tiers[tier - 1].DisplayName;
            string dispName = $"追放专武 · {grp.DisplayName} Lv.{tier}";
            string shortName = $"{grp.DisplayName} Lv.{tier}";
            string desc = $"格里芬外勤人形独立定标专武（{grp.DisplayName} 素体 Lv.{tier} · {grp.Rpm} RPM · {grp.MagCapacity} 发 · {ammoName}）。";

            if (!ClonePrivateItem(donorId, donor.Parent, newWpnTplStr, $"gfl2_sigwpn_{grp.Key}_t{tier}", dispName, shortName, desc, props))
                return false;

            if (templates.Items.TryGetValue(new MongoId(newWpnTplStr), out var created) && created.Properties != null)
            {
                var cp = created.Properties;
                cp.ConflictingItems = new HashSet<MongoId>();
                cp.Ergonomics = targetErgo;
                cp.RecoilForceUp = targetVRec;
                cp.RecoilForceBack = targetHRec;
                cp.CenterOfImpact = targetCoi;
                SyncShotgunDispersion(grp, cp);
                cp.BFirerate = grp.Rpm;
                cp.WeapFireType = fireModes;
                if (!string.IsNullOrEmpty(caliber)) cp.AmmoCaliber = caliber;
                cp.DefAmmo = ammoId;
                cp.DefMagType = magId;
                cp.Foldable = false;
                cp.FoldedSlot = "";
                cp.AllowJam = false;
                cp.AllowFeed = false;
                cp.AllowMisfire = false;
                cp.AllowSlide = false;
                cp.AllowOverheat = false;
                cp.CanUnloadAmmoByPlayer = false;

                // Chamber filter -> private tier ammo only
                var ammoSet = new HashSet<MongoId> { ammoId };
                if (cp.Chambers != null)
                {
                    foreach (var ch in cp.Chambers)
                    {
                        if (ch?.Properties?.Filters == null) continue;
                        foreach (var flt in ch.Properties.Filters)
                        {
                            if (flt != null) flt.Filter = new HashSet<MongoId>(ammoSet);
                        }
                    }
                }

                // Magazine slot -> private tier magazine only
                SetSlotFilter(cp.Slots, "mod_magazine", new HashSet<MongoId> { magId });

                // Root part slots -> private skeleton parts (and tier barrel when attached directly to root)
                foreach (var node in skelRt.Nodes)
                {
                    if (node.IsMagazine) continue;
                    if (!string.Equals(node.OrigParentId, skelRt.RootOrigId, StringComparison.Ordinal))
                        continue;

                    string childTpl = node.IsBarrel && !string.IsNullOrEmpty(tierBarrelTplStr)
                        ? tierBarrelTplStr
                        : node.ClonedTpl;
                    if (!string.IsNullOrEmpty(childTpl))
                        SetSlotFilter(cp.Slots, node.SlotId, new HashSet<MongoId> { new MongoId(childTpl) });
                }
            }
            return true;
        }

        private bool ClonePrivateItem(
            MongoId donorTpl,
            MongoId parentId,
            string newTplStr,
            string internalName,
            string dispName,
            string shortName,
            string desc,
            TemplateItemProperties overrideProps)
        {
            handbookParentByTpl.TryGetValue(donorTpl, out string? hbParent);
            var details = new NewItemFromCloneDetails
            {
                ItemTplToClone = donorTpl,
                ParentId = parentId,
                NewId = new MongoId(newTplStr),
                NewItemName = internalName,
                OverrideProperties = overrideProps,
                AddToHandbook = !string.IsNullOrEmpty(hbParent),
                HandbookParentId = hbParent,
                HandbookPriceRoubles = 1,
                AddToFleaPriceDb = false,
                AddToWeaponShelf = false,
                Locales = new Dictionary<string, LocaleDetails>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ch"] = new LocaleDetails { Name = dispName, ShortName = shortName, Description = desc },
                    ["zh-cn"] = new LocaleDetails { Name = dispName, ShortName = shortName, Description = desc },
                    ["en"] = new LocaleDetails { Name = dispName, ShortName = shortName, Description = desc }
                }
            };

            try
            {
                var res = customItemService.CreateItemFromClone(details);
                if (!res.Success)
                {
                    log.Warning($"[ExiliumSigWeapons] Clone failed for {internalName}: {(res.Errors != null ? string.Join("; ", res.Errors) : "unknown")}");
                    return false;
                }
                // Keep registered squad equipment out of repeatable quest rewards and handovers.
                foreach (var group in quests.RepeatableQuests)
                    group.RewardBlacklist.Add(new MongoId(newTplStr));
                zhLocaleOverrides[newTplStr + " Name"] = dispName;
                zhLocaleOverrides[newTplStr + " ShortName"] = shortName;
                zhLocaleOverrides[newTplStr + " Description"] = desc;
                return true;
            }
            catch (Exception ex)
            {
                log.Warning($"[ExiliumSigWeapons] Clone exception for {internalName}: {ex.Message}");
                return false;
            }
        }

        private static void SetSlotFilter(IEnumerable<Slot>? slots, string slotName, HashSet<MongoId> allowed)
        {
            if (slots == null || string.IsNullOrEmpty(slotName)) return;
            foreach (var s in slots)
            {
                if (s == null || !string.Equals(s.Name, slotName, StringComparison.Ordinal))
                    continue;
                if (s.Properties?.Filters == null) continue;
                foreach (var flt in s.Properties.Filters)
                {
                    if (flt != null)
                        flt.Filter = new HashSet<MongoId>(allowed);
                }
            }
        }

        public static string? ResolveGroupKey(string tacticalClass, string weaponClass)
        {
            string tc = (tacticalClass ?? "").Trim().ToLowerInvariant();
            string wc = (weaponClass ?? "").Trim().ToUpperInvariant();
            if (tc == "vanguard_melee" || wc == "BLADE")
                return null;

            bool frontline = tc == "firepower" || tc == "vanguard_assault";
            return (tc, wc) switch
            {
                ("support_medic", "HG")  => "medic_hg",
                ("support_medic", "SMG") => "medic_smg",
                ("support_medic", "AR")  => "medic_ar",
                ("support_medic", "RF")  => "medic_rf",
                ("support_medic", "MG")  => "medic_mg",
                ("bulwark", "HG")        => "bulwark_hg",
                ("bulwark", "SMG")       => "bulwark_smg",
                ("bulwark", "AR")        => "bulwark_ar",
                ("bulwark", "SG")        => "bulwark_sg",
                ("sniper", "RF")         => "sniper_rf",
                _ when frontline && wc == "SMG" => "vanguard_smg",
                _ when frontline && wc == "AR"  => "vanguard_ar",
                _ when frontline && wc == "SG"  => "vanguard_sg",
                _ when frontline && wc == "MG"  => "vanguard_mg",
                _ => null
            };
        }

        public Dictionary<string, object?>? ResolveEscortSignatureLoadout(string slug, string equipmentId)
            => ResolveDemoLoadout(slug, equipmentId, 3);

        internal static string? DemoFamily(string slug) =>
            roster.TryGetValue(slug, out var meta) ? meta.weaponClass : null;

        internal Dictionary<string, object?>? ResolveDemoLoadout(string slug, string equipmentId, int tier)
        {
            int effFrameTier = tier == 5 ? 5 : 3;
            if (!initialized || !roster.TryGetValue(slug, out var meta)) return null;
            if (string.Equals(meta.tacticalClass, "vanguard_melee", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(meta.weaponClass, "BLADE", StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["progressionActive"] = true,
                    ["useSignatureWeapon"] = true,
                    ["isMeleeOnly"] = true,
                    ["effectiveFrameTier"] = effFrameTier
                };
            }

            string? groupKey = ResolveGroupKey(meta.tacticalClass, meta.weaponClass);
            if (string.IsNullOrEmpty(groupKey) || !tierRecords.TryGetValue((groupKey, effFrameTier), out var recTier))
                return null;

            var weaponItems = BuildWeaponTreeForRecord(recTier, equipmentId);
            if (weaponItems == null || weaponItems.Count == 0)
                return null;

            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["progressionActive"] = true,
                ["useSignatureWeapon"] = true,
                ["isMeleeOnly"] = false,
                ["groupKey"] = groupKey,
                ["effectiveFrameTier"] = effFrameTier,
                ["targetSlot"] = recTier.TargetSlot,
                ["weaponTpl"] = recTier.WeaponTpl,
                ["magTpl"] = recTier.MagTpl,
                ["ammoTpl"] = recTier.AmmoTpl,
                ["magCapacity"] = recTier.Group.MagCapacity,
                ["magWidth"] = recTier.Group.MagWidth,
                ["magHeight"] = recTier.Group.MagHeight,
                ["weaponItems"] = weaponItems
            };
        }

        private List<Item>? BuildWeaponTreeForRecord(TierWeaponRecord rec, string equipmentId)
        {
            if (!skeletons.TryGetValue(rec.Group.SkeletonId, out var skelRt))
                return null;

            var result = new List<Item>(skelRt.Nodes.Count + 4);
            var idMap = new Dictionary<string, MongoId>(StringComparer.Ordinal);
            var rootNewId = new MongoId();
            idMap[skelRt.RootOrigId] = rootNewId;

            result.Add(new Item
            {
                Id = rootNewId,
                Template = new MongoId(rec.WeaponTpl),
                ParentId = equipmentId,
                SlotId = rec.TargetSlot,
                Upd = new Upd
                {
                    Repairable = new UpdRepairable { Durability = 100, MaxDurability = 100 },
                    FireMode = new UpdFireMode { FireMode = rec.DefaultFireMode }
                }
            });

            // Assign fresh IDs for all non-magazine skeleton parts first so parent links resolve in any order
            foreach (var node in skelRt.Nodes)
            {
                if (node.IsMagazine) continue;
                idMap[node.OrigId] = new MongoId();
            }

            foreach (var node in skelRt.Nodes)
            {
                if (node.IsMagazine) continue;
                string tpl = node.IsBarrel && !string.IsNullOrEmpty(rec.BarrelTpl)
                    ? rec.BarrelTpl
                    : node.ClonedTpl;
                if (string.IsNullOrEmpty(tpl)) continue;
                if (string.IsNullOrEmpty(node.OrigParentId) || !idMap.TryGetValue(node.OrigParentId, out var parentNewId))
                    continue;

                result.Add(new Item
                {
                    Id = idMap[node.OrigId],
                    Template = new MongoId(tpl),
                    ParentId = parentNewId.ToString(),
                    SlotId = node.SlotId
                });
            }

            // Attach private fixed-capacity magazine filled with exact tier signature ammo
            var magNewId = new MongoId();
            result.Add(new Item
            {
                Id = magNewId,
                Template = new MongoId(rec.MagTpl),
                ParentId = rootNewId.ToString(),
                SlotId = "mod_magazine"
            });
            result.Add(new Item
            {
                Id = new MongoId(),
                Template = new MongoId(rec.AmmoTpl),
                ParentId = magNewId.ToString(),
                SlotId = "cartridges",
                Location = 0,
                Upd = new Upd { StackObjectsCount = rec.Group.MagCapacity }
            });

            // Chamber 1 private signature round
            if (templates.Items.TryGetValue(new MongoId(rec.WeaponTpl), out var wTpl) &&
                wTpl.Properties?.Chambers != null &&
                wTpl.Properties.Chambers.Any(c => string.Equals(c?.Name, "patron_in_weapon", StringComparison.Ordinal)))
            {
                result.Add(new Item
                {
                    Id = new MongoId(),
                    Template = new MongoId(rec.AmmoTpl),
                    ParentId = rootNewId.ToString(),
                    SlotId = "patron_in_weapon",
                    Upd = new Upd { StackObjectsCount = 1 }
                });
            }

            return result;
        }
    }
}
