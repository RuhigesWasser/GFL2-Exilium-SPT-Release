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

namespace Gfl2.CharacterAppearance.Server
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
    public sealed class ExiliumSignatureWeaponDatabase : IOnLoad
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

        private static readonly SkeletonSpec[] SkeletonSpecs =
        {
            new(SkelHg,    "hg",     "6193a720f8ee7e52e42109ed", "Holster",            new[] { "single" },             "single"),
            new(SkelSmg,   "smg",    "5ba26383d4351e00334c93d9", "FirstPrimaryWeapon", new[] { "single", "fullauto" }, "fullauto"),
            new(SkelArStd, "ar_std", "6499849fc93611967b034949", "FirstPrimaryWeapon", new[] { "single", "fullauto" }, "fullauto"),
            new(SkelArVan, "ar_van", "5bb2475ed4351e00853264e3", "FirstPrimaryWeapon", new[] { "single", "fullauto" }, "fullauto"),
            new(SkelSg,    "sg",     "674fe9a75e51f1c47c04ec23", "FirstPrimaryWeapon", new[] { "single", "fullauto" }, "fullauto"),
            new(SkelMg,    "mg",     "64637076203536ad5600c990", "FirstPrimaryWeapon", new[] { "fullauto" },           "fullauto"),
            new(SkelRf,    "rf",     "55801eed4bdc2d89578b4588", "FirstPrimaryWeapon", new[] { "single" },             "single"),
        };

        // Ammo ladders (with Defender SG Lv.5 <-> Lv.6 flipped: Lv.5 20/70 Flechette -> Lv.6 12/70 Piranha,
        // and Med RF Lv.4 .308 ME LOKT natively cloned from TCW SP with Damage=96, Pen=24).
        private static readonly AmmoSpec[] AmmoHg =
        {
            new("573719762459775a626ccbc1", "9×18 PM P"),
            new("5737201124597760fc4431f1", "9×18 Pst"),
            new("573718ba2459775a75491131", "9×18 PM BZhT"),
            new("56d59d3ad2720bdb418b4577", "9×19 Pst"),
            new("5c925fa22e221601da359b7b", "9×19 AP 6.3"),
            new("5efb0da7a29a85116f6ea05f", "9×19 7N31 PBP"),
        };

        private static readonly AmmoSpec[] AmmoSupportSmg =
        {
            new("573719762459775a626ccbc1", "9×18 PM P"),
            new("5737201124597760fc4431f1", "9×18 Pst"),
            new("573718ba2459775a75491131", "9×18 PM BZhT"),
            new("56d59d3ad2720bdb418b4577", "9×19 Pst"),
            new("5c925fa22e221601da359b7b", "9×19 AP 6.3"),
            new("5cc80f38e4a949001152b560", "5.7×28 SS190"),
        };

        private static readonly AmmoSpec[] AmmoSupportAr =
        {
            new("56dff216d2720bbd668b4568", "5.45×39 HP"),
            new("56dff421d2720b5f5a8b4567", "5.45×39 SP"),
            new("59e68f6f86f7746c9f75e846", "5.56×45 M856"),
            new("56dff0bed2720bb0668b4567", "5.45×39 FMJ"),
            new("56dff3afd2720bba668b4567", "5.45×39 PS"),
            new("59e6906286f7746c9f75e847", "5.56×45 M856A1"),
        };

        private static readonly AmmoSpec[] AmmoMedicRf =
        {
            new("59e6658b86f77411d949b250", ".366 TKM Geksa"),
            new("5e023e88277cce2b522ff2b1", "7.62×51 Ultra Nosler"),
            new("59e6542b86f77411dc52a77a", ".366 TKM FMJ"),
            new("5e023e6e34d52a55c3304f71", ".308 ME LOKT", OverrideDamage: 96.0, OverridePen: 24),
            new("5e023e6e34d52a55c3304f71", "7.62×51 TCW SP"),
            new("5e023e53d4353e3302577c4c", "7.62×51 BPZ FMJ"),
        };

        private static readonly AmmoSpec[] AmmoMedicMg =
        {
            new("56dff216d2720bbd668b4568", "5.45×39 HP"),
            new("56dff338d2720bbd668b4569", "5.45×39 PRS"),
            new("56dff421d2720b5f5a8b4567", "5.45×39 SP"),
            new("56dff0bed2720bb0668b4567", "5.45×39 FMJ"),
            new("56dff3afd2720bba668b4567", "5.45×39 PS"),
            new("56dff2ced2720bb4668b4567", "5.45×39 PP"),
        };

        private static readonly AmmoSpec[] AmmoBulwarkSg =
        {
            new("5d6e6772a4b936088465b17c", "12/70 5.25mm 鹿弹"),
            new("5d6e6806a4b936088465b17e", "12/70 8.5mm Magnum"),
            new("5d6e67fba4b9361bc73bc779", "12/70 6.5mm Express"),
            new("560d5e524bdc2d25448b4571", "12/70 7mm 鹿弹"),
            new("6601380580e77cfd080e3418", "20/70 箭形弹 Flechette"),
            new("64b8ee384b75259c590fa89b", "12/70 食人鱼 Piranha"),
        };

        private static readonly AmmoSpec[] AmmoVanguardSmg =
        {
            new("5c3df7d588a4501f290594e5", "9×19 绿曳光 GT"),
            new("56d59d3ad2720bdb418b4577", "9×19 Pst"),
            new("5cc80f8fe4a949033b0224a2", "5.7×28 SS197SR"),
            new("5cc80f53e4a949000e1ea4f8", "5.7×28 L191"),
            new("5ba2678ad4351e44f824b344", "4.6×30 FMJ SX"),
            new("5ba26835d4351e0035628ff5", "4.6×30 AP SX"),
        };

        private static readonly AmmoSpec[] AmmoVanguardAr =
        {
            new("59e4d3d286f774176a36250a", "7.62×39 HP"),
            new("59e68f6f86f7746c9f75e846", "5.56×45 M856"),
            new("56dff3afd2720bba668b4567", "5.45×39 PS"),
            new("54527ac44bdc2d36668b4567", "5.56×45 M855A1"),
            new("59e690b686f7746c9f75e848", "5.56×45 M995"),
            new("5c0d5e4486f77478390952fe", "5.45×39 7N39 Igolnik"),
        };

        private static readonly AmmoSpec[] AmmoVanguardSg =
        {
            new("5d6e68d1a4b93622fe60e845", "12/70 SuperFormance"),
            new("5d6e6869a4b9361c140bcfde", "12/70 Grizzly 40"),
            new("5d6e6891a4b9361bd473feea", "12/70 Poleva-3"),
            new("5d6e68c4a4b9361b93413f79", "12/70 .50 BMG 独头"),
            new("660137d8481cc6907a0c5cda", "20/70 TSS 穿甲独头"),
            new("5d6e68a8a4b9360b6c0d54e2", "12/70 AP-20 穿甲独头"),
        };

        private static readonly AmmoSpec[] AmmoVanguardMg =
        {
            new("5e023e88277cce2b522ff2b1", "7.62×51 Ultra Nosler"),
            new("64b8f7c241772715af0f9c3d", "7.62×54R HP BT"),
            new("64b8f7968532cf95ee0a0dbf", "7.62×54R FMJ"),
            new("5887431f2459777e1612938f", "7.62×54R LPS"),
            new("560d61e84bdc2da74d8b4571", "7.62×54R SNB"),
            new("5e023d48186a883be655e551", "7.62×54R 7N37 BS"),
        };

        private static readonly AmmoSpec[] AmmoSniperRf =
        {
            new("64b8f7c241772715af0f9c3d", "7.62×54R HP BT"),
            new("64b8f7968532cf95ee0a0dbf", "7.62×54R FMJ"),
            new("59e77a2386f7742ee578960a", "7.62×54R 7N1 PS"),
            new("5fc275cf85fd526b824a571a", ".338 Lapua FMJ"),
            new("5fc382a9d724d907e2077dab", ".338 Lapua AP"),
            new("67dc2648ba5b79876906a166", ".50 BMG M903 SLAP"),
        };

        // 14 groups with monotonic Lv.1 -> Lv.6 stat endpoints (inverted PR #10 endpoints flipped; HG Ergo capped at 100).
        private static readonly GroupSpec[] GroupSpecs =
        {
            // Medic / Support (1..5)
            new(1,  "medic_hg",     "医疗手枪",   SkelHg,    30,  12,  "6193d338de3cdf1d2614a6fc", 1, 1, 91.0, 100.0, 302.0, 162.0, 252.0, 135.0, 11.690,  9.280, AmmoHg),
            new(2,  "medic_smg",    "医疗冲锋枪", SkelSmg,   950, 30,  "5ba2657ed4351e0035628ff2", 1, 2, 47.5,  72.5,  41.0,  38.0, 146.0, 134.0,  8.340,  8.340, AmmoSupportSmg),
            new(3,  "medic_ar",     "医疗步枪",   SkelArStd, 700, 30,  "649ec30cb013f04a700e60fb", 1, 2, 54.7,  67.5,  56.0,  53.0, 155.0, 148.0,  2.100,  2.100, AmmoSupportAr),
            new(4,  "medic_rf",     "医疗狙击枪", SkelRf,    30,  10,  "559ba5b34bdc2d1f1a8b4582", 1, 1, 49.5,  51.5,  59.0,  55.0, 312.0, 290.0,  0.760,  0.450, AmmoMedicRf),
            new(5,  "medic_mg",     "医疗机枪",   SkelMg,    650, 100, "646372518610c40fc20204e8", 2, 2, 57.8,  57.8,  68.0,  68.0, 202.0, 202.0,  1.640,  1.640, AmmoMedicMg),

            // Defender / Bulwark (6..9)
            new(6,  "bulwark_hg",   "防卫手枪",   SkelHg,    30,  12,  "6193d338de3cdf1d2614a6fc", 1, 1, 91.0, 100.0, 302.0, 162.0, 252.0, 135.0, 11.690,  9.280, AmmoHg),
            new(7,  "bulwark_smg",  "防卫冲锋枪", SkelSmg,   950, 30,  "5ba2657ed4351e0035628ff2", 1, 2, 47.5,  72.5,  41.0,  38.0, 146.0, 134.0,  8.340,  8.340, AmmoSupportSmg),
            new(8,  "bulwark_ar",   "防卫步枪",   SkelArStd, 700, 30,  "649ec30cb013f04a700e60fb", 1, 2, 54.7,  67.5,  56.0,  53.0, 155.0, 148.0,  2.100,  2.100, AmmoSupportAr),
            new(9,  "bulwark_sg",   "防卫霰弹枪", SkelSg,    450, 12,  "5a966f51a2750c00156aacf6", 1, 2, 57.6,  70.0, 189.0, 153.0, 334.0, 271.0, 20.470, 20.360, AmmoBulwarkSg),

            // Vanguard / Firepower (10..13; Destroyer temporarily uses Group 12 Vanguard SG)
            new(10, "vanguard_smg", "尖兵冲锋枪", SkelSmg,   950, 40,  "5ba26586d4351e44f824b340", 1, 2, 47.5,  72.5,  41.0,  38.0, 146.0, 134.0,  8.340,  8.340, AmmoVanguardSmg),
            new(11, "vanguard_ar",  "尖兵突击步枪",SkelArVan, 850, 60,  "544a37c44bdc2d25388b4567", 1, 2, 51.9,  57.0,  66.0,  65.0, 191.0, 189.0,  1.980,  1.300, AmmoVanguardAr),
            new(12, "vanguard_sg",  "尖兵霰弹枪", SkelSg,    450, 20,  "674fe8f6f34d761ab8020cc8", 2, 2, 57.6,  70.0, 189.0, 153.0, 334.0, 271.0, 20.470, 20.360, AmmoVanguardSg),
            new(13, "vanguard_mg",  "尖兵机枪",   SkelMg,    650, 100, "646372518610c40fc20204e8", 2, 2, 12.5,  17.5,  88.0,  55.0, 327.0, 203.0,  0.970,  0.960, AmmoVanguardMg),

            // Specialist Sniper (14)
            new(14, "sniper_rf",    "特种狙击枪", SkelRf,    30,  10,  "559ba5b34bdc2d1f1a8b4582", 1, 1, 24.0,  53.8, 309.0, 238.0, 664.0, 511.0,  0.570,  0.540, AmmoSniperRf),
        };

        private readonly CustomItemService customItemService;
        private readonly TemplateTable templates;
        private readonly GlobalTable globals;
        private readonly LocaleTable locales;
        private readonly QuestConfig quests;
        private readonly ISptLogger<ExiliumSignatureWeaponDatabase> log;

        private readonly Dictionary<int, SkeletonRuntime> skeletons = new();
        private readonly Dictionary<(string groupKey, int tier), TierWeaponRecord> tierRecords = new();
        private readonly Dictionary<string, string> zhLocaleOverrides = new(StringComparer.Ordinal);
        private Dictionary<MongoId, string> handbookParentByTpl = new();
        private volatile bool initialized;

        public ExiliumSignatureWeaponDatabase(
            CustomItemService customItems,
            TemplateTable templateTable,
            GlobalTable globalTable,
            LocaleTable localeTable,
            QuestConfig questConfig,
            ISptLogger<ExiliumSignatureWeaponDatabase> logger)
        {
            customItemService = customItems;
            templates = templateTable;
            globals = globalTable;
            locales = localeTable;
            quests = questConfig;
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
                // The 5.0 MP7A1 preset is already chambered. Loaded rounds are not
                // attachments. BuildWeaponTreeForRecord fills both slots with tier ammo.
                if (string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase) ||
                    item.SlotId?.StartsWith("patron_in_weapon", StringComparison.OrdinalIgnoreCase) == true)
                    continue;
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
                // SPT 5.0 checks this list for hand-in targets even when the
                // optional completion whitelist or blacklist is disabled.
                foreach (var group in quests.RepeatableQuests)
                    group.RewardBlacklist.Add(details.NewId);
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

        // Demo shares the weapon blueprints with Full, without reading a profile or growth state.
        internal Dictionary<string, object?>? ResolveEscortSignatureLoadout(string dollSlug, string equipmentId, int demoTier)
        {
            if (!initialized || string.IsNullOrWhiteSpace(dollSlug) || string.IsNullOrWhiteSpace(equipmentId))
                return null;
            int effFrameTier = Gfl2.Destroyer.DemoEscortRoster.NormalizeTier(demoTier);
            (string tacticalClass, string weaponClass) meta =
                Gfl2.Destroyer.DemoEscortRoster.Lookup(dollSlug.Trim().ToLowerInvariant());
            if (string.IsNullOrEmpty(meta.tacticalClass)) return null;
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
                Location = ItemPlacement.Wrap(0),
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
