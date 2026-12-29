using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gfl2.Destroyer;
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

namespace Gfl2.CharacterAppearance.Server
{
    public sealed class EchelonEmptyRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
    }

    public sealed class EchelonCaptureRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string kind { get; set; } = "weapon"; // weapon | kit
    }

    public sealed class EchelonSlotRequest
    {
        public int seat { get; set; }
        public string dollId { get; set; } = "";
        public string nickname { get; set; } = "";
        public string loadoutMode { get; set; } = "signature"; // signature | armory | captured_weapon | captured_kit
        public string buildId { get; set; } = "";
        public string armoryTpl { get; set; } = "";
        public string snapshotJson { get; set; } = "";
    }

    public sealed class EchelonPrepareRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string location { get; set; } = "factory4_day";
        // One setting for the whole sortie. Older clients omit it, and slot overrides are ignored.
        [JsonConverter(typeof(DemoTierConverter))]
        public int demoTier { get; set; } = DemoEscortRoster.DefaultTier;
        public EchelonSlotRequest[]? slots { get; set; }
    }

    // Reject malformed tier values locally without dropping the rest of a valid preparation request.
    internal sealed class DemoTierConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int tier))
                return DemoEscortRoster.NormalizeTier(tier);
            reader.Skip();
            return DemoEscortRoster.DefaultTier;
        }

        public override void Write(Utf8JsonWriter writer, int tier, JsonSerializerOptions options) =>
            writer.WriteNumberValue(DemoEscortRoster.NormalizeTier(tier));
    }

    public sealed class EchelonSettleRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string raidId { get; set; } = "";
        public string[]? escortNames { get; set; }
        public bool englishMail { get; set; }
        public string itemsJson { get; set; } = "";
    }

    public sealed class EchelonConsumeGiftRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string tplId { get; set; } = "";
        public string itemId { get; set; } = "";
    }

    public sealed class EchelonEnemyPreviewRequest : IRequestData
    {
        public int protocol { get; set; } = 1;
        public string roleKey { get; set; } = "";
    }

    public sealed class EchelonBuildSummary
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public string kind { get; set; } = "";
    }

    public sealed class EchelonGeneratedMember
    {
        public int seat { get; set; }
        public int aid { get; set; }
        public string profileId { get; set; } = "";
        public string equipmentId { get; set; } = "";
        public string dollId { get; set; } = "";
        public string nickname { get; set; } = "";
        public string profileJson { get; set; } = "";
        public string[] initialItemIds { get; set; } = Array.Empty<string>();
        public string[] persistentPackItemIds { get; set; } = Array.Empty<string>();
        public bool allowPackAiSelfUse { get; set; } = true;
        public bool resolvedSignatureWeapon { get; set; } = true;
    }

    [Injectable(InjectionType.Singleton)]
    public sealed partial class EchelonServerService
    {
        private static readonly string[] PreferredBackpacks =
        {
            "5df8a4d786f77412672a1e3b",
            "5ab8ebf186f7742d8b372e80",
            "59e763f286f7742ee57895da"
        };

        private static readonly string[] PreferredStandardRigs =
        {
            "5ca20abf86f77418567a43f2",
            "592c2d1a86f7746dbe2af32a",
            "59e7643b86f7742cbf2c109a"
        };

        private static readonly string[] PreferredHeavyDrumRigs =
        {
            "5e9db13186f7742f845ee9d3", // LBT-1961A Bearing (2x 2x2 + 4x 1x2)
            "592c2d1a86f7746dbe2af32a", // ANA Tactical Alpha (4x 1x3 + 1x 2x2 + 2x 1x2)
            "5ca20abf86f77418567a43f2", // BlackRock (1x 2x2 + 5x 1x2)
            "5d5d87f786f77427997cfaef"  // Velocity Systems MPPV
        };

        private static bool IsMeleeDoll(string? dollId)
        {
            var slug = ExtractDollSlug(dollId ?? "").Trim().ToLowerInvariant();
            return Gfl2.Destroyer.DemoEscortRoster.Lookup(slug).WeaponClass == "BLADE";
        }

        private static readonly Dictionary<string, string[]> DollSignatureWeapons = new(StringComparer.OrdinalIgnoreCase)
        {
            ["clukay"]               = new[] { "5bb2475ed4351e00853264e3", "5447a9cd4bdc2dbd208b4567" },
            ["groza"]                = new[] { "57c44b372459772d2b39b8ce", "6499849fc93611967b034949" },
            ["ots14"]                = new[] { "57c44b372459772d2b39b8ce", "6499849fc93611967b034949" },
            ["tololo"]               = new[] { "6499849fc93611967b034949", "5ac66cb05acfc40198510a10" },
            ["qiongjiu"]             = new[] { "606587252535c57a13424cfd", "5ac66d2e5acfc43b321d4b53" },
            ["daiyan"]               = new[] { "5fbcc1d9016cce60e8341ab3", "5447a9cd4bdc2dbd208b4567" },
            ["jiangyu"]              = new[] { "5fbcc1d9016cce60e8341ab3", "5bb2475ed4351e00853264e3" },
            ["centaureissi"]         = new[] { "623063e994fc3f7b302a9696", "5bb2475ed4351e00853264e3" },
            ["mishty"]               = new[] { "623063e994fc3f7b302a9696", "5bb2475ed4351e00853264e3" },
            ["mechty"]               = new[] { "623063e994fc3f7b302a9696", "5bb2475ed4351e00853264e3" },
            ["sharkry"]              = new[] { "5dcbd56fdbd3d91b3e5468d5", "5447a9cd4bdc2dbd208b4567" },
            ["andoris"]              = new[] { "623063e994fc3f7b302a9696", "5dcbd56fdbd3d91b3e5468d5" },
            ["biyoca"]               = new[] { "623063e994fc3f7b302a9696", "5bb2475ed4351e00853264e3" },
            ["belka"]                = new[] { "623063e994fc3f7b302a9696", "5bb2475ed4351e00853264e3" },
            ["soppo"]                = new[] { "5447a9cd4bdc2dbd208b4567", "5c07c60e0db834002330051f" },
            ["robella"]              = new[] { "5926bb2186f7744b1c6c6e60", "5447a9cd4bdc2dbd208b4567" },
            ["alva"]                 = new[] { "6499849fc93611967b034949", "5ac66d9b5acfc4001633997a" },
            ["yoohee"]               = new[] { "5447a9cd4bdc2dbd208b4567", "5dcbd56fdbd3d91b3e5468d5" },
            ["sakura"]               = new[] { "5447a9cd4bdc2dbd208b4567", "5ac66cb05acfc40198510a10" },
            ["loreley"]              = new[] { "5bb2475ed4351e00853264e3", "623063e994fc3f7b302a9696" },
            ["asteria"]              = new[] { "5fbcc1d9016cce60e8341ab3", "5bb2475ed4351e00853264e3" },
            ["faelynn"]              = new[] { "5dcbd56fdbd3d91b3e5468d5", "5447a9cd4bdc2dbd208b4567" },
            ["mityl"]                = new[] { "6499849fc93611967b034949", "5ac66d9b5acfc4001633997a" },
            ["eagletta"]             = new[] { "5bb2475ed4351e00853264e3", "5447a9cd4bdc2dbd208b4567" },
            ["cecilia"]              = new[] { "623063e994fc3f7b302a9696", "5447a9cd4bdc2dbd208b4567" },
            ["agent"]                = new[] { "5bb2475ed4351e00853264e3", "5fc3f2d5900b1d5091531e57" },

            ["leva"]                 = new[] { "5fc3e272f8b6a877a729eac5", "58948c8e86f77409493f7266" },
            ["lenna"]                = new[] { "5fc3e272f8b6a877a729eac5", "5926bb2186f7744b1c6c6e60" },
            ["lene"]                 = new[] { "5fc3e272f8b6a877a729eac5", "5ba26383d4351e00334c93d9" },
            ["suomi"]                = new[] { "5ea03f7400685063ec28bfa8", "59984ab886f7743e98271174" },
            ["papasha"]              = new[] { "5ea03f7400685063ec28bfa8", "59984ab886f7743e98271174" },
            ["vector"]               = new[] { "5fc3f2d5900b1d5091531e57", "5fb64bc92b1b027b1f50bcf2" },
            ["cheeta"]               = new[] { "5926bb2186f7744b1c6c6e60", "5ba26383d4351e00334c93d9" },
            ["peri"]                 = new[] { "5926bb2186f7744b1c6c6e60", "58948c8e86f77409493f7266" },
            ["zhaohui"]              = new[] { "58948c8e86f77409493f7266", "5fb64bc92b1b027b1f50bcf2" },
            ["harpsy"]               = new[] { "5ba26383d4351e00334c93d9", "5cc82d76e24e8d00134b4b83" },
            ["ullrid"]               = new[] { "5ba26383d4351e00334c93d9", "58948c8e86f77409493f7266" },
            ["charolic"]             = new[] { "5ac66d9b5acfc4001633997a", "5ba26383d4351e00334c93d9" },
            ["krolik"]               = new[] { "5ac66d9b5acfc4001633997a", "5ba26383d4351e00334c93d9" },
            ["colphne"]              = new[] { "5ba26383d4351e00334c93d9", "5926bb2186f7744b1c6c6e60" },
            ["colphnedoppelgaenger"] = new[] { "5ba26383d4351e00334c93d9", "5fc3f2d5900b1d5091531e57" },
            ["ksenia"]               = new[] { "59984ab886f7743e98271174", "5ac66d9b5acfc4001633997a" },
            ["nagant"]               = new[] { "59984ab886f7743e98271174", "5ea03f7400685063ec28bfa8" },
            ["faye"]                 = new[] { "5ba26383d4351e00334c93d9", "58948c8e86f77409493f7266" },
            ["welrod"]               = new[] { "57c44b372459772d2b39b8ce", "5ba26383d4351e00334c93d9" },
            ["florence"]             = new[] { "5cc82d76e24e8d00134b4b83", "5ba26383d4351e00334c93d9" },
            ["basti"]                = new[] { "5cc82d76e24e8d00134b4b83", "5fb64bc92b1b027b1f50bcf2" },
            ["phaetusa"]             = new[] { "5ba26383d4351e00334c93d9", "5ac66d9b5acfc4001633997a" },

            ["macqiato"]             = new[] { "5df8ce05b11454561e39243b", "5c46fbd72e2216398b5a8c9c" },
            ["makiatto"]             = new[] { "5df8ce05b11454561e39243b", "5c46fbd72e2216398b5a8c9c" },
            ["springfield"]          = new[] { "5aafa857e5b5b00018480968", "5df8ce05b11454561e39243b" },
            ["mosinnagant"]          = new[] { "5ae08f0a5acfc408fb1398a1", "5c46fbd72e2216398b5a8c9c" },
            ["mosin"]                = new[] { "5ae08f0a5acfc408fb1398a1", "5c46fbd72e2216398b5a8c9c" },
            ["nemesis"]              = new[] { "5df8ce05b11454561e39243b", "5bfeaa0f0db834001b734927" },
            ["nemesisgnosis"]        = new[] { "5df8ce05b11454561e39243b", "5bfeaa0f0db834001b734927" },
            ["dusevnyj"]             = new[] { "5c46fbd72e2216398b5a8c9c", "5df8ce05b11454561e39243b" },
            ["nikketa"]              = new[] { "57838ad32459774a17445cd2", "5c46fbd72e2216398b5a8c9c" },
            ["cheyanne"]             = new[] { "5bfea6e90db834001b7347f3", "5df8ce05b11454561e39243b" },
            ["liushih"]              = new[] { "5c46fbd72e2216398b5a8c9c", "5aafa857e5b5b00018480968" },
            ["sextans"]              = new[] { "5ba26383d4351e00334c93d9", "5ac66d9b5acfc4001633997a" },
            ["igla"]                 = new[] { "5ba26383d4351e00334c93d9", "5ac66d9b5acfc4001633997a" },

            ["voymastina"]           = new[] { "64637076203536ad5600c990", "5beed0f50db834001c062b12" },
            ["peritya"]              = new[] { "64637076203536ad5600c990", "5beed0f50db834001c062b12" },
            ["littara"]              = new[] { "5beed0f50db834001c062b12", "6499849fc93611967b034949" },
            ["lewis"]                = new[] { "64637076203536ad5600c990", "5beed0f50db834001c062b12" },
            ["balthilde"]            = new[] { "5beed0f50db834001c062b12", "64637076203536ad5600c990" },
            ["destroyer"]            = new[] { "64637076203536ad5600c990", "576165642459773c7a400233" },
            ["sabrina"]              = new[] { "576165642459773c7a400233", "5e848cc2988a8701445df1e8" },
            ["lotta"]                = new[] { "576165642459773c7a400233", "60db29ce99594040e04c4a27" },
            ["vepley"]               = new[] { "576165642459773c7a400233", "5ac66d9b5acfc4001633997a" },
            ["qiuhua"]               = new[] { "576165642459773c7a400233", "5e848cc2988a8701445df1e8" },
            ["lind"]                 = new[] { "576165642459773c7a400233", "5e848cc2988a8701445df1e8" },
            ["helen"]                = new[] { "5e848cc2988a8701445df1e8", "576165642459773c7a400233" },
            ["koleda"]               = new[] { "576165642459773c7a400233", "5beed0f50db834001c062b12" }
        };

        private readonly SaveServer saves;
        private readonly TemplateTable templates;
        private readonly GlobalTable globals;
        private readonly BotTable botTable;
        private readonly BotGenerator botGenerator;
        private readonly MatchBotDetailsCacheService botCache;
        private readonly MailSendService mailService;
        private readonly JsonUtil jsonUtil;
        private readonly ISptLogger<EchelonServerService> log;

        private readonly ConcurrentDictionary<string, EscortPreview[]> activeSessionEscorts = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, long> settledRaidIds = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, string> cachedEnemyPreviewJson = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string[]> EnemyPreviewRoleFallbacks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["assaultGroup"]           = new[] { "assaultGroup", "assault" },
            ["civilian"]               = new[] { "civilian", "assault" },
            ["peacefullZryachiyEvent"] = new[] { "peacefullZryachiyEvent", "peacemaker", "followerZryachiy", "usec" },
            ["untar"]                  = new[] { "untar", "followeruntar", "peacemaker", "usec" },
            ["followeruntar"]          = new[] { "followeruntar", "untar", "peacemaker", "usec" },
            ["bossuntarlead"]          = new[] { "bossuntarlead", "bossuntarofficer", "peacemaker", "exUsec" },
            ["blackdiv"]               = new[] { "blackDivAssault", "blackDivLead", "blackdiv", "exUsec" },
            ["blackdivboss"]           = new[] { "bossWedge", "blackdivboss", "bossKnight" },
            ["ruaf"]                   = new[] { "ruafRifleman", "ruaf", "bear", "pmcBot" },
            ["rfarmy"]                 = new[] { "ruafRifleman", "remnantRifleman", "rfarmy", "bear", "pmcBot" },
            ["arenaFighter"]           = new[] { "arenaFighter", "arenaFighterEvent", "pmcBot" },
            ["followerGluharSnipe"]    = new[] { "followerGluharSnipe", "followerGluharScout", "marksman" },
            ["followerTagilla"]        = new[] { "followerTagilla", "tagillaHelperAgro", "assault" },
            ["sectantPriestEvent"]     = new[] { "sectactPriestEvent", "sectantPriestEvent", "sectantPriest" },
            ["pmcUSEC"]                = new[] { "pmcUSEC", "usec" },
            ["pmcBEAR"]                = new[] { "pmcBEAR", "bear" }
        };

        private static readonly HashSet<string> CivilianStripSlotIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Scabbard",
            "Headwear", "Earpiece", "FaceCover", "ArmorVest", "TacticalVest", "Backpack"
        };

        public EchelonServerService(
            SaveServer saveServer,
            TemplateTable templateTable,
            GlobalTable globalTable,
            BotTable bots,
            BotGenerator botGen,
            MatchBotDetailsCacheService matchBotCache,
            MailSendService mailSendService,
            JsonUtil json,
            ISptLogger<EchelonServerService> logger)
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
                string rawKey = (request?.roleKey ?? "").Trim();
                if (rawKey.StartsWith("role.", StringComparison.OrdinalIgnoreCase))
                    rawKey = rawKey.Substring(5);
                if (string.IsNullOrWhiteSpace(rawKey))
                    rawKey = "assault";

                if (cachedEnemyPreviewJson.TryGetValue(rawKey, out string? hitJson) && !string.IsNullOrEmpty(hitJson))
                {
                    return System.Text.Json.JsonSerializer.Serialize(new
                    {
                        protocol = 1,
                        roleKey = rawKey,
                        profileJson = hitJson
                    });
                }

                var candidates = new List<string>(6);
                if (EnemyPreviewRoleFallbacks.TryGetValue(rawKey, out var mapped))
                    candidates.AddRange(mapped);
                else
                    candidates.Add(rawKey);
                if (!candidates.Any(c => string.Equals(c, "assault", StringComparison.OrdinalIgnoreCase)))
                    candidates.Add("assault");

                var botTypes = botTable?.Types;
                var sptProfile = GetRealPlayerProfile(session);
                int playerLevel = Math.Clamp(sptProfile?.CharacterData?.PmcData?.Info?.Level ?? 35, 20, 79);

                BotBase? generatedBot = null;
                string resolvedCandidate = "";

                foreach (string cand in candidates)
                {
                    string candLower = cand.ToLowerInvariant();
                    if (botTypes != null)
                    {
                        if (!botTypes.TryGetValue(candLower, out var bt) ||
                            bt?.BotAppearance?.Body == null ||
                            bt.BotAppearance.Body.Count == 0)
                        {
                            continue;
                        }
                    }

                    bool isPmc = candLower == "pmcusec" || candLower == "pmcbear";
                    string side = (candLower == "pmcbear" || candLower == "bear")
                        ? "Bear"
                        : ((candLower == "pmcusec" || candLower == "usec") ? "Usec" : "Savage");

                    foreach (string diff in new[] { "normal", "hard", "easy", "impossible" })
                    {
                        try
                        {
                            var details = new BotGenerationDetails
                            {
                                IsPmc = isPmc,
                                Role = cand,
                                RoleLowercase = candLower,
                                Side = side,
                                PlayerLevel = playerLevel,
                                BotLevel = playerLevel,
                                BotCountToGenerate = 1,
                                BotDifficulty = diff,
                                Location = "bigmap",
                                ClearBotContainerCacheAfterGeneration = true
                            };
                            generatedBot = botGenerator.PrepareAndGenerateBot(session, details);
                            if (generatedBot != null)
                            {
                                resolvedCandidate = cand;
                                break;
                            }
                        }
                        catch
                        {
                            // Try next difficulty or fallback role candidate
                        }
                    }

                    if (generatedBot != null)
                        break;
                }

                if (generatedBot == null)
                {
                    return System.Text.Json.JsonSerializer.Serialize(new
                    {
                        protocol = 1,
                        error = "failed to generate vanilla enemy preview",
                        roleKey = rawKey,
                        profileJson = ""
                    });
                }

                generatedBot.Id = new MongoId();
                generatedBot.Aid = 8990000 + Math.Abs(rawKey.GetHashCode() % 9000);

                // If previewing `civilian` via `assault` fallback, strip combat gear/weapons so it looks like an unarmed civilian
                if (string.Equals(rawKey, "civilian", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(resolvedCandidate, "assault", StringComparison.OrdinalIgnoreCase) &&
                    generatedBot.Inventory?.Items != null &&
                    generatedBot.Inventory.Equipment != null)
                {
                    string eqRoot = generatedBot.Inventory.Equipment.Value.ToString();
                    var blockedRoots = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var it in generatedBot.Inventory.Items)
                    {
                        if (it != null && it.ParentId?.ToString() == eqRoot &&
                            !string.IsNullOrEmpty(it.SlotId) && CivilianStripSlotIds.Contains(it.SlotId))
                        {
                            blockedRoots.Add(it.Id.ToString());
                        }
                    }
                    if (blockedRoots.Count > 0)
                    {
                        bool added;
                        do
                        {
                            added = false;
                            foreach (var it in generatedBot.Inventory.Items)
                            {
                                if (it != null && it.ParentId != null &&
                                    blockedRoots.Contains(it.ParentId.ToString()) &&
                                    blockedRoots.Add(it.Id.ToString()))
                                {
                                    added = true;
                                }
                            }
                        } while (added);
                        generatedBot.Inventory.Items.RemoveAll(it => it != null && blockedRoots.Contains(it.Id.ToString()));
                    }
                }

                string botJson = jsonUtil.Serialize(generatedBot) ?? "";
                if (!string.IsNullOrEmpty(botJson))
                    cachedEnemyPreviewJson[rawKey] = botJson;

                return System.Text.Json.JsonSerializer.Serialize(new
                {
                    protocol = 1,
                    roleKey = rawKey,
                    resolvedRole = resolvedCandidate,
                    profileJson = botJson
                });
            }
            catch (Exception e)
            {
                log.Warning($"[GFL2-CharacterAppearance] Vanilla enemy preview generation failed for '{request?.roleKey}': {e.Message}");
                return System.Text.Json.JsonSerializer.Serialize(new
                {
                    protocol = 1,
                    error = e.Message,
                    roleKey = request?.roleKey ?? "",
                    profileJson = ""
                });
            }
        }

        internal EscortPreview[] GetActiveSessionEscorts(MongoId session)
        {
            return activeSessionEscorts.TryGetValue(session.ToString(), out var list) && list != null
                ? list
                : Array.Empty<EscortPreview>();
        }

        private SptProfile? GetRealPlayerProfile(MongoId session)
        {
            if (!saves.ProfileExists(session)) return null;
            var actual = saves.GetProfile(session);
            if (actual?.CharacterData?.PmcData?.Id?.ToString() != session.ToString())
                saves.GetProfiles().TryGetValue(session, out actual);
            return actual;
        }

        private string ResolveItemShortName(MongoId tplId)
        {
            if (templates.Items.TryGetValue(tplId, out var t))
            {
                if (!string.IsNullOrWhiteSpace(t.Properties?.ShortName)) return t.Properties.ShortName;
                if (!string.IsNullOrWhiteSpace(t.Name)) return t.Name;
            }
            return tplId.ToString();
        }

        private static string ExtractDollSlug(string dollId)
        {
            if (string.IsNullOrEmpty(dollId)) return "";
            string[] parts = dollId.Split('.');
            return parts.Length >= 2 && string.Equals(parts[0], "gfl2", StringComparison.OrdinalIgnoreCase)
                ? parts[1]
                : parts[0];
        }
    }

    [Injectable(InjectionType.Singleton)]
    public sealed class EchelonRouter : StaticRouter
    {
        public EchelonRouter(JsonUtil json, EchelonServerService service) : base(json, new RouteAction[]
        {
            new RouteAction<EchelonPrepareRequest>("/character-appearance/v1/echelon/prepare-raid",
                (url, request, session, output, cancellation) => new ValueTask<string>(service.PrepareRaidEchelon(session, request))),
            new RouteAction<EchelonSettleRequest>("/character-appearance/v1/echelon/settle-loot",
                (url, request, session, output, cancellation) => new ValueTask<string>(service.SettleCarriedLoot(session, request))),
            new RouteAction<EchelonEnemyPreviewRequest>("/character-appearance/v1/echelon/preview-enemy",
                (url, request, session, output, cancellation) => new ValueTask<string>(service.PreviewVanillaEnemy(session, request)))
        })
        {
        }
    }
}
