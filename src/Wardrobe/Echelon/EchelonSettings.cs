using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BepInEx;
using EFT;
using Newtonsoft.Json;
using SPT.Common.Http;
using UnityEngine;

#pragma warning disable 0649
namespace Gfl2.Destroyer
{
    public sealed class ElmoArmoryPreset
    {
        public readonly string Id;
        public readonly string Name;
        public readonly string Caliber;
        public readonly string WeaponClass; // ar | smg | rf | mg | sg

        public ElmoArmoryPreset(string id, string name, string caliber, string weaponClass)
        {
            Id = id;
            Name = name;
            Caliber = caliber;
            WeaponClass = weaponClass;
        }
    }

    [Serializable]
    public sealed class EchelonSlotConfig
    {
        public bool DeployEnabled = true;
        // Self-contained modes: "signature" | "armory" | "captured_weapon" | "captured_kit"
        // (Legacy "weapon_build" / "equipment_build" fall back cleanly if encountered)
        public string LoadoutMode = "signature";
        public string BuildId = "";
        public string BuildName = "";
        public string ArmoryWeaponTpl = "";
        public string ArmoryWeaponLabel = "";
        public string CapturedWeaponJson = "";
        public string CapturedWeaponSummary = "";
        public string CapturedKitJson = "";
        public string CapturedKitSummary = "";
    }

    [Serializable]
    public sealed class EchelonConfigFile
    {
        public int Version = 4;
        [System.Text.Json.Serialization.JsonConverter(typeof(DemoTierConverter))]
        public int DemoTier = DemoEscortRoster.DefaultTier;

        // A malformed preset must not invalidate assignments, custom kits or the rescue preference.
        private sealed class DemoTierConverter : System.Text.Json.Serialization.JsonConverter<int>
        {
            public override int Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options)
            {
                if (reader.TokenType == System.Text.Json.JsonTokenType.Number && reader.TryGetInt32(out int parsed))
                    return parsed;
                reader.Skip();
                return 0;
            }

            public override void Write(System.Text.Json.Utf8JsonWriter writer, int value, System.Text.Json.JsonSerializerOptions options) =>
                writer.WriteNumberValue(DemoEscortRoster.NormalizeTier(value));
        }
        public bool MasterEnabled = true;
        public bool YieldToMcsWhenActive = true;
        public bool RecoverLootFromDownedDolls = true;
        public bool EnableMutualRescue = true;
        public float DollBleedoutSeconds = 120f;
        public float CommanderBleedoutSeconds = 90f;
        public int MaxCommanderRevivesPerRaid = 3;
        public int MaxDollRevivesPerRaid = 3;
        public EchelonSlotConfig[] Slots =
        {
            new EchelonSlotConfig(),
            new EchelonSlotConfig(),
            new EchelonSlotConfig(),
            new EchelonSlotConfig()
        };
    }

    [Serializable]
    public sealed class EchelonBuildEntry
    {
        public string id = "";
        public string name = "";
        public string kind = "";
    }

    [Serializable]
    internal sealed class EchelonBuildsResponse
    {
        public int protocol;
        public string error;
        public EchelonBuildEntry[] builds;
    }

    [Serializable]
    internal sealed class EchelonCaptureResponse
    {
        public int protocol;
        public string error;
        public string kind;
        public string summary;
        public int modCount;
        public string[] tplIds;
        public string itemsJson;
    }

    internal static class EchelonSettings
    {
        private static readonly object Gate = new object();
        private static string configPath;
        private static EchelonConfigFile data;
        private static Task<string> pendingBuildsTask;
        private static double nextBuildFetchAllowed;

        private static Task<string> pendingCaptureTask;
        private static int pendingCaptureSeat;
        private static string pendingCaptureKind;
        private static Action<bool, string> pendingCaptureCallback;

        // 12 Curated Elmo Refitting Room Armory Presets (100% self-contained inside our Mod panel!)
        internal static readonly ElmoArmoryPreset[] ArmoryCatalog =
        {
            new ElmoArmoryPreset("5bb2475ed4351e00853264e3", "HK 416A5 突击步枪", "5.56x45", "ar"),
            new ElmoArmoryPreset("65290f395ae2ae97b80fdf2d", "MCX SPEAR 重型步枪", "6.8x51", "ar"),
            new ElmoArmoryPreset("5447a9cd4bdc2dbd208b4567", "M4A1 SOPMOD 步枪", "5.56x45", "ar"),
            new ElmoArmoryPreset("6499849fc93611967b034949", "AK-12 制式突击步枪", "5.45x39", "ar"),
            new ElmoArmoryPreset("606587252535c57a13424cfd", "CMMG Mk47 突击步枪", "7.62x39", "ar"),
            new ElmoArmoryPreset("57c44b372459772d2b39b8ce", "AS VAL 微声特种步枪", "9x39", "ar"),
            new ElmoArmoryPreset("5ba26383d4351e00334c93d9", "HK MP7A1 单兵自卫枪", "4.6x30", "smg"),
            new ElmoArmoryPreset("5fc3f2d5900b1d5091531e57", "KRISS Vector 冲锋枪", ".45 ACP", "smg"),
            new ElmoArmoryPreset("5df8ce05b11454561e39243b", "Knight SR-25 精确步枪", "7.62x51", "rf"),
            new ElmoArmoryPreset("5c46fbd72e2216398b5a8c9c", "SVDS 精确射手步枪", "7.62x54R", "rf"),
            new ElmoArmoryPreset("64637076203536ad5600c990", "RPD 班用轻机枪", "7.62x39", "mg"),
            new ElmoArmoryPreset("576165642459773c7a400233", "Saiga-12K 战术霰弹枪", "12/70", "sg")
        };

        private static readonly Dictionary<string, (string Gun, string ClassKey)> SignatureDisplayMap =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["clukay"]               = ("HK 416A5 满改突击", "ar"),
                ["groza"]                = ("OTs-14 / AS VAL 特战", "ar"),
                ["ots14"]                = ("OTs-14 / AS VAL 特战", "ar"),
                ["tololo"]               = ("AK-12 战术步枪", "ar"),
                ["qiongjiu"]             = ("Mk47 重火突击", "ar"),
                ["daiyan"]               = ("SIG MCX 突击步枪", "ar"),
                ["jiangyu"]              = ("SIG MCX 突击步枪", "ar"),
                ["centaureissi"]         = ("HK G36 制式步枪", "ar"),
                ["mishty"]               = ("HK G36 突击步枪", "ar"),
                ["mechty"]               = ("HK G36 突击步枪", "ar"),
                ["sharkry"]              = ("DT MDR 5.56 步枪", "ar"),
                ["andoris"]              = ("HK G36K 防卫步枪", "ar"),
                ["biyoca"]               = ("HK G36 机动步枪", "ar"),
                ["belka"]                = ("HK G36 机动步枪", "ar"),
                ["soppo"]                = ("M4A1 SOPMOD II", "ar"),
                ["robella"]              = ("HK MP5 / M4A1", "smg"),
                ["alva"]                 = ("AK-12 战术突击", "ar"),
                ["yoohee"]               = ("M4A1 精确突击", "ar"),
                ["sakura"]               = ("M4A1 制式步枪", "ar"),
                ["loreley"]              = ("HK 416A5 战术步枪", "ar"),
                ["asteria"]              = ("SIG MCX 战术步枪", "ar"),
                ["faelynn"]              = ("DT MDR 战术步枪", "ar"),
                ["mityl"]                = ("AK-12 制式步枪", "ar"),
                ["eagletta"]             = ("HK 416A5 突击步枪", "ar"),
                ["cecilia"]              = ("HK G36 战术步枪", "ar"),
                ["agent"]                = ("HK 416A5 特勤步枪", "ar"),
                ["leva"]                 = ("UMP-45 战术冲锋枪", "smg"),
                ["lenna"]                = ("UMP / MP5 冲锋枪", "smg"),
                ["lene"]                 = ("UMP / MP7A1 冲锋枪", "smg"),
                ["suomi"]                = ("PPSh-41 弹鼓冲锋枪", "smg"),
                ["papasha"]              = ("PPSh-41 弹鼓冲锋枪", "smg"),
                ["vector"]               = ("KRISS Vector .45", "smg"),
                ["cheeta"]               = ("HK MP5 / MP7A1", "smg"),
                ["peri"]                 = ("HK MP5 压制冲锋枪", "smg"),
                ["zhaohui"]              = ("SIG MPX 战术冲锋枪", "smg"),
                ["harpsy"]               = ("HK MP7A1 高速冲锋", "smg"),
                ["ullrid"]               = ("HK MP7A1 突袭配装", "bld"),
                ["charolic"]             = ("AK-105 突袭步枪", "bld"),
                ["krolik"]               = ("AK-105 突袭步枪", "bld"),
                ["colphne"]              = ("HK MP7A1 支援自卫", "hg"),
                ["colphnedoppelgaenger"] = ("MP7A1 特勤配装", "smg"),
                ["ksenia"]               = ("PP-19-01 勇士冲锋", "hg"),
                ["nagant"]               = ("PP-19-01 警务配装", "hg"),
                ["faye"]                 = ("HK MP7A1 近战配装", "hg"),
                ["welrod"]               = ("AS VAL 消音特勤", "hg"),
                ["florence"]             = ("FN P90 高容冲锋枪", "hg"),
                ["basti"]                = ("FN P90 战术冲锋枪", "smg"),
                ["phaetusa"]             = ("MP7A1 机动配装", "bld"),
                ["macqiato"]             = ("SR-25 精确射手步枪", "rf"),
                ["makiatto"]             = ("SR-25 精确射手步枪", "rf"),
                ["springfield"]          = ("M1A 精确射手步枪", "rf"),
                ["mosinnagant"]          = ("莫辛纳甘 狙击步枪", "rf"),
                ["mosin"]                = ("莫辛纳甘 狙击步枪", "rf"),
                ["nemesis"]              = ("SR-25 重型狙击配装", "rf"),
                ["nemesisgnosis"]        = ("SR-25 重型狙击配装", "rf"),
                ["dusevnyj"]             = ("SVDS 狙击步枪", "rf"),
                ["nikketa"]              = ("VSS 微声狙击步枪", "rf"),
                ["cheyanne"]             = ("M700 栓动狙击步枪", "rf"),
                ["liushih"]              = ("SVDS 精确步枪", "rf"),
                ["sextans"]              = ("MP7A1 机动配装", "bld"),
                ["igla"]                 = ("MP7A1 机动配装", "bld"),
                ["voymastina"]           = ("RPD 重装压制机枪", "mg"),
                ["peritya"]              = ("RPD 重型班用机枪", "mg"),
                ["littara"]              = ("RPK-16 轻机枪", "mg"),
                ["lewis"]                = ("RPD 弹鼓重机枪", "mg"),
                ["balthilde"]            = ("RPK-16 压制机枪", "mg"),
                ["destroyer"]            = ("RPD 重火力配装", "mg"),
                ["sabrina"]              = ("Saiga-12K 防卫霰弹", "sg"),
                ["lotta"]                = ("Saiga-12K 破门霰弹", "sg"),
                ["vepley"]               = ("Saiga-12K 突击霰弹", "sg"),
                ["qiuhua"]               = ("Saiga-12K 近战霰弹", "sg"),
                ["lind"]                 = ("Saiga-12K 连发霰弹", "sg"),
                ["helen"]                = ("M590A1 重装霰弹枪", "sg"),
                ["koleda"]               = ("Saiga-12K 重锤霰弹", "sg")
            };

        internal static (string GunLabel, string ClassIconKey) DescribeDollSignature(string dollIdOrCharId)
        {
            if (string.IsNullOrEmpty(dollIdOrCharId))
                return ("制式突击配装", "icon_wpn_ar");
            string[] parts = dollIdOrCharId.Split('.');
            string slug = parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase)
                ? parts[1]
                : parts[0];
            if (SignatureDisplayMap.TryGetValue(slug, out var info))
                return (info.Gun, "icon_wpn_" + info.ClassKey);
            return ("烙印专属满改武器", "icon_wpn_ar");
        }

        internal static string DescribeSlotLoadoutShort(int seat, string dollId)
        {
            var slot = GetSlot(seat);
            string mode = (slot.LoadoutMode ?? "signature").Trim().ToLowerInvariant();
            if (mode == "armory" && !string.IsNullOrEmpty(slot.ArmoryWeaponLabel))
                return "军械库 · " + slot.ArmoryWeaponLabel;
            if (mode == "captured_weapon")
                return !string.IsNullOrEmpty(slot.CapturedWeaponSummary) ? ("复刻枪 · " + slot.CapturedWeaponSummary) : "复刻指挥官主武器";
            if (mode == "captured_kit")
                return !string.IsNullOrEmpty(slot.CapturedKitSummary) ? ("全套复刻 · " + slot.CapturedKitSummary) : "复刻指挥官全套穿戴";
            var sig = DescribeDollSignature(dollId);
            return "专武 · " + sig.GunLabel;
        }

        internal static List<EchelonBuildEntry> CachedWeaponBuilds { get; } = new List<EchelonBuildEntry>();
        internal static List<EchelonBuildEntry> CachedEquipmentBuilds { get; } = new List<EchelonBuildEntry>();
        internal static bool BuildsLoaded { get; private set; }
        internal static bool IsCapturePending => pendingCaptureTask != null;

        internal static EchelonConfigFile Current
        {
            get
            {
                EnsureLoaded();
                return data;
            }
        }

        internal static void EnsureLoaded()
        {
            bool migrated = false;
            lock (Gate)
            {
                if (data != null) return;
                try
                {
                    configPath = Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.echelon.json");
                    if (File.Exists(configPath))
                    {
                        var loaded = JsonConvert.DeserializeObject<EchelonConfigFile>(File.ReadAllText(configPath));
                        if (loaded != null)
                        {
                            if (loaded.Version < 3)
                            {
                                loaded.Version = 3;
                                loaded.MasterEnabled = true;
                                if (loaded.Slots != null)
                                {
                                    for (int i = 0; i < loaded.Slots.Length; i++)
                                        if (loaded.Slots[i] != null)
                                            loaded.Slots[i].DeployEnabled = true;
                                }
                                migrated = true;
                            }
                            // Version 3 Demo always wrote false, even if the user selected true.
                            // Only migrate once. Respect an explicit opt-out in subsequent saves.
                            if (loaded.Version < 4)
                            {
                                loaded.Version = 4;
                                loaded.EnableMutualRescue = true;
                                migrated = true;
                            }
                            int tier = DemoEscortRoster.NormalizeTier(loaded.DemoTier);
                            if (loaded.DemoTier != tier)
                            {
                                loaded.DemoTier = tier;
                                migrated = true;
                            }
                            data = loaded;
                        }
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Failed reading echelon config, using defaults: " + e.Message);
                }

                if (data == null) data = new EchelonConfigFile();
                // Wardrobe assignments live in a separate file. Keep each valid seat in
                // place and never activate an old assignment just to fill a missing entry.
                if (data.Slots == null || data.Slots.Length < WardrobeAssignments.EscortSeats)
                    Array.Resize(ref data.Slots, WardrobeAssignments.EscortSeats);
                for (int i = 0; i < WardrobeAssignments.EscortSeats; i++)
                    data.Slots[i] ??= new EchelonSlotConfig { DeployEnabled = false };
            }

            if (migrated)
                Save();
        }

        internal static EchelonSlotConfig GetSlot(int seatOneBased)
        {
            EnsureLoaded();
            int idx = Mathf.Clamp(seatOneBased - 1, 0, WardrobeAssignments.EscortSeats - 1);
            return data.Slots[idx];
        }

        internal static void Save()
        {
            lock (Gate)
            {
                if (data == null) return;
                try
                {
                    if (string.IsNullOrEmpty(configPath))
                        configPath = Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.echelon.json");
                    string tmp = configPath + ".tmp";
                    File.WriteAllText(tmp, JsonConvert.SerializeObject(data, Formatting.Indented));
                    if (File.Exists(configPath)) File.Delete(configPath);
                    File.Move(tmp, configPath);
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Failed saving echelon config: " + e.Message);
                }
            }
        }

        internal static void RequestCaptureCurrentLoadout(int seatOneBased, string kind, Action<bool, string> onDone)
        {
            try
            {
                if (pendingCaptureTask != null) return;
                pendingCaptureSeat = Mathf.Clamp(seatOneBased, 1, WardrobeAssignments.EscortSeats);
                pendingCaptureKind = string.Equals(kind, "kit", StringComparison.OrdinalIgnoreCase) ? "kit" : "weapon";
                pendingCaptureCallback = onDone;
                string req = JsonConvert.SerializeObject(new { protocol = 1, kind = pendingCaptureKind });
                pendingCaptureTask = RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/capture-loadout", req);
            }
            catch (Exception e)
            {
                pendingCaptureTask = null;
                pendingCaptureCallback = null;
                onDone?.Invoke(false, "无法连接本地整备服务：" + e.Message);
            }
        }

        private static string BuildLocalizedCaptureSummary(EchelonCaptureResponse resp)
        {
            try
            {
                if (resp?.tplIds != null && resp.tplIds.Length > 0)
                {
                    var names = new List<string>(resp.tplIds.Length);
                    for (int i = 0; i < resp.tplIds.Length; i++)
                    {
                        string tid = resp.tplIds[i];
                        if (string.IsNullOrEmpty(tid)) continue;
                        string key = tid + " ShortName";
                        string loc = key.Localized(null);
                        if (!string.IsNullOrEmpty(loc) && loc != key)
                            names.Add(loc.Trim());
                    }
                    if (names.Count > 0)
                    {
                        if (resp.kind == "weapon")
                            return resp.modCount > 0 ? (names[0] + "（含 " + resp.modCount + " 件改装件）") : names[0];
                        return string.Join(" + ", names);
                    }
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(resp?.summary)) return resp.summary;
            return resp?.kind == "kit" ? "指挥官全套作战穿戴" : "指挥官主武器改装";
        }

        internal static void RequestRefreshBuilds()
        {
            try
            {
                double now = Time.unscaledTimeAsDouble;
                if (pendingBuildsTask != null || now < nextBuildFetchAllowed) return;
                nextBuildFetchAllowed = now + 2.5;
                pendingBuildsTask = RequestHandler.PostJsonAsync("/character-appearance/v1/echelon/builds", "{\"protocol\":1}");
            }
            catch
            {
                pendingBuildsTask = null;
            }
        }

        internal static bool PollBuilds()
        {
            bool anyCompleted = false;

            if (pendingCaptureTask != null && pendingCaptureTask.IsCompleted)
            {
                var cb = pendingCaptureCallback;
                int seat = pendingCaptureSeat;
                string kind = pendingCaptureKind;
                var task = pendingCaptureTask;
                pendingCaptureTask = null;
                pendingCaptureCallback = null;

                try
                {
                    string raw = task.GetAwaiter().GetResult();
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<EchelonCaptureResponse>(raw);
                    if (resp != null && string.IsNullOrEmpty(resp.error) && !string.IsNullOrEmpty(resp.itemsJson))
                    {
                        var slot = GetSlot(seat);
                        string localizedSummary = BuildLocalizedCaptureSummary(resp);
                        if (kind == "kit")
                        {
                            slot.CapturedKitJson = resp.itemsJson;
                            slot.CapturedKitSummary = localizedSummary;
                            slot.LoadoutMode = "captured_kit";
                        }
                        else
                        {
                            slot.CapturedWeaponJson = resp.itemsJson;
                            slot.CapturedWeaponSummary = localizedSummary;
                            slot.LoadoutMode = "captured_weapon";
                        }
                        Save();
                        cb?.Invoke(true, "已录入整备室：" + localizedSummary);
                    }
                    else
                    {
                        cb?.Invoke(false, !string.IsNullOrEmpty(resp?.error) ? resp.error : "当前角色身上未检测到可录入的对应装备");
                    }
                }
                catch (Exception e)
                {
                    cb?.Invoke(false, "录入装备失败：" + e.Message);
                }
                anyCompleted = true;
            }

            if (pendingBuildsTask != null && pendingBuildsTask.IsCompleted)
            {
                try
                {
                    string raw = pendingBuildsTask.GetAwaiter().GetResult();
                    var resp = string.IsNullOrEmpty(raw) ? null : JsonConvert.DeserializeObject<EchelonBuildsResponse>(raw);
                    CachedWeaponBuilds.Clear();
                    CachedEquipmentBuilds.Clear();
                    if (resp?.builds != null)
                    {
                        for (int i = 0; i < resp.builds.Length; i++)
                        {
                            var b = resp.builds[i];
                            if (b == null || string.IsNullOrEmpty(b.id) || string.IsNullOrEmpty(b.name)) continue;
                            if (string.Equals(b.kind, "equipment", StringComparison.OrdinalIgnoreCase))
                                CachedEquipmentBuilds.Add(b);
                            else
                                CachedWeaponBuilds.Add(b);
                        }
                    }
                    BuildsLoaded = true;
                    pendingBuildsTask = null;
                    anyCompleted = true;
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Could not fetch user builds: " + e.Message);
                    pendingBuildsTask = null;
                }
            }

            return anyCompleted;
        }
    }
}
